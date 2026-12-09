using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// The host text measurer: real shaping through HarfBuzz against the
/// typeface FontResolver picks for the run's face, with FontFallback
/// segmentation for characters the face does not cover — the same
/// segmentation and shaping the painter uses, so measurement and painting
/// cannot drift. Line height and baseline come from the PRIMARY face's
/// metrics (the CSS strut convention), advances from the shaped segments.
/// </summary>
public sealed class HarfBuzzTextMeasurer : ITextMeasurer, IDisposable
{
    public const int DefaultCacheCapacity = 32768;
    private const int MaxCachedTextLength = 256;
    private readonly bool cacheEnabled;
    private readonly BoundedMeasurementCache<MeasurementKey, TextMeasure> cache;
    private readonly object generationGate = new();
    private long cacheGeneration = -1;
    private long excluded, computations;

    public HarfBuzzTextMeasurer(bool? cacheEnabled = null, int cacheCapacity = DefaultCacheCapacity)
    {
        this.cacheEnabled = cacheEnabled ?? Environment.GetEnvironmentVariable("NCT_TEXT_MEASURE_CACHE") != "0";
        cache = new(cacheCapacity);
    }

    private readonly struct TypefaceIdentity : IEquatable<TypefaceIdentity>
    {
        private readonly SKTypeface face;
        public TypefaceIdentity(SKTypeface face) => this.face = face;
        public bool Equals(TypefaceIdentity other) => ReferenceEquals(face, other.face);
        public override bool Equals(object? obj) => obj is TypefaceIdentity other && Equals(other);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(face);
    }

    // Doubles are keyed by their bits, including signed zero, and all face
    // spacing components are retained rather than just the computed sum.
    private readonly record struct MeasurementKey(string Text, long Size, string? Family, int Weight, bool Italic,
        long LetterPx, long LetterEm, long WordPx, long WordEm, TypefaceIdentity Typeface, long FontRevision);

    public (long Lookups, long Hits, long Evictions, int Count, long Excluded, long Computations) CacheStatistics
    {
        get { var s = cache.Statistics; return (s.Lookups, s.Hits, s.Evictions, s.Count,
            System.Threading.Interlocked.Read(ref excluded), System.Threading.Interlocked.Read(ref computations)); }
    }

    private void EnsureGeneration(long generation)
    {
        lock (generationGate)
        {
            if (cacheGeneration == generation) return;
            cache.Clear();
            cacheGeneration = generation;
        }
    }

    private static bool HasSingleResolvedFace(string text, SKTypeface primary)
    {
        // For ASCII whose every code point is covered, SegmentText's run-font
        // selection and per-character fallback both choose this same primary.
        // Anything else takes the exact uncached multi-run shaping path.
        if (text.Length > MaxCachedTextLength) return false;
        foreach (char c in text)
            if (c > 0x7f || primary.GetGlyph(c) == 0) return false;
        return true;
    }

    public TextMeasure Measure(string text, double fontSize) => Measure(text, fontSize, FontFace.Default);

    /// <summary>
    /// The line metrics every text consumer shares, following the
    /// browser rule (Blink's FontMetrics): ascent, descent and line gap
    /// come from the font's design metrics (hhea) and each is rounded to
    /// an integer at the layout scale, so line-height: normal =
    /// round(ascent) + round(descent) + round(gap) and the baseline sits
    /// at round(ascent). The raw design sum drifts a fraction of a pixel
    /// per line against browsers and the drift accumulates down the
    /// page; the design metrics themselves are what Skia returns
    /// (verified identical with and without linear metrics).
    /// </summary>
    public static (double Ascent, double Descent, double Height) LineMetrics(SKTypeface typeface, double fontSize)
    {
        using var font = new SKFont(typeface, (float)fontSize);
        var metrics = font.Metrics;
        double ascent = Math.Round(-metrics.Ascent, MidpointRounding.AwayFromZero);
        double descent = Math.Round(metrics.Descent, MidpointRounding.AwayFromZero);
        double gap = Math.Round(metrics.Leading, MidpointRounding.AwayFromZero);
        return (ascent, descent, ascent + descent + gap);
    }

    public TextMeasure Measure(string text, double fontSize, FontFace face)
    {
        if (!cacheEnabled || text is null || text.Length > MaxCachedTextLength || face.Family is { Length: > 256 })
        {
            System.Threading.Interlocked.Increment(ref excluded);
            System.Threading.Interlocked.Increment(ref computations);
            return MeasureUncached(text!, fontSize, face);
        }
        while (true)
        {
            var revision = FontResolver.RegistrationRevision;
            var primary = FontResolver.Resolve(face, text);
            if (revision != FontResolver.RegistrationRevision) continue;
            if (!HasSingleResolvedFace(text, primary))
            {
                System.Threading.Interlocked.Increment(ref excluded);
                System.Threading.Interlocked.Increment(ref computations);
                return MeasureUncached(text, fontSize, face);
            }
            EnsureGeneration(revision);
            var key = new MeasurementKey(text, BitConverter.DoubleToInt64Bits(fontSize), face.Family, face.Weight, face.Italic,
                BitConverter.DoubleToInt64Bits(face.LetterSpacingPx), BitConverter.DoubleToInt64Bits(face.LetterSpacingEm),
                BitConverter.DoubleToInt64Bits(face.WordSpacingPx), BitConverter.DoubleToInt64Bits(face.WordSpacingEm),
                new TypefaceIdentity(primary), revision);
            if (cache.TryGet(key, out var result))
            {
                if (revision == FontResolver.RegistrationRevision) return result;
                continue;
            }
            System.Threading.Interlocked.Increment(ref computations);
            result = MeasureUncached(text, fontSize, face);
            if (revision != FontResolver.RegistrationRevision) continue;
            cache.Put(key, result);
            return result;
        }
    }

    private static TextMeasure MeasureUncached(string text, double fontSize, FontFace face)
    {
        var primary = FontResolver.Resolve(face, text);
        var (ascent, descent, height) = LineMetrics(primary, fontSize);
        double baseline = ascent;
        if (string.IsNullOrEmpty(text)) return new(new Size(0, height), baseline, ascent + descent);
        double width = 0;
        double letterSpacing = face.LetterSpacingAt(fontSize), wordSpacing = face.WordSpacingAt(fontSize);
        foreach (var segment in FontFallback.SegmentText(text, face))
            width += FontFallback.ShapeWidth(segment.Text, segment.Typeface, fontSize, letterSpacing, wordSpacing);
        return new(new Size(width, height), baseline, ascent + descent);
    }

    /// <summary>The x-height of the face's primary typeface at the
    /// given size -- the ex unit's basis -- from the font's metrics
    /// through Skia; when the font carries no x-height, the CSS
    /// fallback of half the font size stands in.</summary>
    public double? XHeight(double fontSize, FontFace face)
    {
        var primary = FontResolver.Resolve(face);
        using var font = new SKFont(primary, (float)fontSize);
        var xHeight = font.Metrics.XHeight;
        return xHeight > 0 ? xHeight : fontSize * 0.5;
    }

    /// <summary>Per-character advances over the same fallback segmentation
    /// Measure uses, so cluster slices and whole-word widths agree.</summary>
    public IReadOnlyList<double>? ClusterAdvances(string text, double fontSize, FontFace face)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var result = new double[text.Length];
        int offset = 0;
        double letterSpacing = face.LetterSpacingAt(fontSize), wordSpacing = face.WordSpacingAt(fontSize);
        foreach (var segment in FontFallback.SegmentText(text, face))
        {
            var advances = FontFallback.ShapeClusters(segment.Text, segment.Typeface, fontSize, letterSpacing, wordSpacing);
            Array.Copy(advances, 0, result, offset, advances.Length);
            offset += segment.Text.Length;
        }
        return result;
    }

    /// <summary>Shapers and typefaces live in process-lifetime caches; there
    /// is nothing per-instance to release.</summary>
    public void Dispose() => cache.Clear();
}

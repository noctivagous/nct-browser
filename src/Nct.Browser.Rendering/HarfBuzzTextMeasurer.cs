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
    public TextMeasure Measure(string text, double fontSize) => Measure(text, fontSize, FontFace.Default);

    public TextMeasure Measure(string text, double fontSize, FontFace face)
    {
        var primary = FontResolver.Resolve(face);
        using var font = new SKFont(primary, (float)fontSize);
        var metrics = font.Metrics;
        double height = metrics.Descent - metrics.Ascent;
        double baseline = -metrics.Ascent;
        if (string.IsNullOrEmpty(text)) return new(new Size(0, height), baseline);
        double width = 0;
        foreach (var segment in FontFallback.SegmentText(text, face))
            width += FontFallback.Shape(segment.Text, segment.Typeface, (float)fontSize).Width;
        return new(new Size(width, height), baseline);
    }

    /// <summary>Shapers and typefaces live in process-lifetime caches; there
    /// is nothing per-instance to release.</summary>
    public void Dispose() { }
}

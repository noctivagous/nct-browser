using System.Text;
using Nct.Browser.Core.Text;
using Nct.Layout.Browser;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Nct.Browser.Rendering;

/// <summary>
/// Font fallback and shaping, shared by measurement and painting so the two
/// always agree. Fallback is SCRIPT-AWARE, the way browsers itemize text:
/// the text is split into runs by Unicode script (ICU's uscript), and each
/// run gets ONE font — the primary face when it covers the run's strong
/// characters, else the run script's preferred document font (see
/// PreferredFamilies), else the platform fallback for the run's first
/// strong character. Neutral characters (script Common/Inherited:
/// punctuation, digits, spaces, combining marks) cluster with the run
/// around them instead of being claimed by whichever face happens to
/// have them, so CJK punctuation takes the surrounding Han run's font
/// and its full-width advance.
///
/// Why not per-character platform fallback (SKFontManager.MatchCharacter)
/// alone: on Windows it answers with UI fonts — Yu Gothic UI for CJK —
/// whose punctuation and kana advances are proportional (U+3002 at
/// 10.62px and U+3042 at 13.06px at 16px, against 16.00 in the document
/// fonts Chrome selects, Microsoft YaHei / Yu Gothic), and it alternates
/// faces character by character inside one word (Yu Gothic UI /
/// Microsoft JhengHei UI). Measured with the CLI's fallbackprobe verb,
/// 2026-11-30. Per-character MatchCharacter remains the last resort for
/// characters the run font and the primary both lack.
///
/// Shaping is HarfBuzz per segment via a per-typeface shaper cache;
/// ligatures and kerning do not cross segment boundaries, matching how
/// browsers break runs at fallback boundaries too.
/// </summary>
public static class FontFallback
{
    private static readonly Dictionary<int, SKTypeface?> fallbackByCodepoint = new();
    private static readonly Dictionary<SKTypeface, SKShaper> shaperByTypeface = new();
    private static readonly Dictionary<(SKTypeface Primary, int Script, int FirstStrong, bool Japanese), SKTypeface> runFontCache = new();
    private static readonly Dictionary<(string Family, SKFontStyle Style), SKTypeface?> familyCache = new();
    private static readonly object gate = new();

    /// <summary>One coverage segment: a substring and the typeface that has
    /// glyphs for it (the primary face, or the run's fallback).</summary>
    public readonly record struct Segment(string Text, SKTypeface Typeface);

    public static List<Segment> SegmentText(string text, FontFace face)
    {
        var primary = FontResolver.Resolve(face);
        var segments = new List<Segment>();
        if (text.Length == 0) return segments;

        var runes = new List<Rune>();
        foreach (var rune in text.EnumerateRunes()) runes.Add(rune);
        var scripts = new int[runes.Count];
        for (var i = 0; i < runes.Count; i++) scripts[i] = ScriptOf(runes[i].Value);

        // Runs of one strong script; neutrals (Common/Inherited) attach
        // to the run in progress, leading neutrals to the first run.
        var runs = new List<(int Script, int Start, int Count)>();
        var runScript = -1;
        var runStart = 0;
        for (var i = 0; i < runes.Count; i++)
        {
            var s = scripts[i];
            if (s is UnicodeScript.Common or UnicodeScript.Inherited) continue;
            if (runScript == -1) { runScript = s; runStart = 0; }
            else if (s != runScript)
            {
                runs.Add((runScript, runStart, i - runStart));
                runScript = s;
                runStart = i;
            }
        }
        if (runScript == -1) runs.Add((UnicodeScript.Common, 0, runes.Count));
        else runs.Add((runScript, runStart, runes.Count - runStart));

        var current = new StringBuilder();
        SKTypeface? currentTypeface = null;

        void Flush()
        {
            if (current.Length > 0 && currentTypeface is not null)
                segments.Add(new Segment(current.ToString(), currentTypeface));
            current.Clear();
        }

        for (var r = 0; r < runs.Count; r++)
        {
            var (script, start, count) = runs[r];
            var japanese = script == UnicodeScript.Han
                && ((r > 0 && runs[r - 1].Script is UnicodeScript.Hiragana or UnicodeScript.Katakana)
                    || (r + 1 < runs.Count && runs[r + 1].Script is UnicodeScript.Hiragana or UnicodeScript.Katakana));
            var firstStrong = -1;
            for (var j = start; j < start + count; j++)
                if (scripts[j] == script && script != UnicodeScript.Common) { firstStrong = runes[j].Value; break; }
            var runFont = firstStrong >= 0 ? RunFont(primary, script, firstStrong, japanese) : primary;

            for (var j = start; j < start + count; j++)
            {
                var cp = runes[j].Value;
                SKTypeface typeface;
                if (runFont.GetGlyph(cp) != 0) typeface = runFont;
                else if (primary.GetGlyph(cp) != 0) typeface = primary;
                else if (FallbackFor(cp) is { } fallback) typeface = fallback;
                else typeface = runFont; // nobody has it: .notdef from the run font
                if (currentTypeface is not null && !ReferenceEquals(typeface, currentTypeface)) Flush();
                currentTypeface = typeface;
                current.Append(runes[j].ToString());
            }
        }
        Flush();
        return segments;
    }

    /// <summary>The script a codepoint itemizes under. CJK symbols and
    /// punctuation (U+3000–U+303F) and the fullwidth forms
    /// (U+FF00–U+FFEF) are script Common in ICU, but they are
    /// full-width by construction and take the Han run's font in
    /// browsers; left as neutrals they lose their context entirely
    /// when the engine's line breaking hands them over one character
    /// at a time (a lone "。" measured 9.3px through the platform
    /// fallback against Chrome's 14.0 through YaHei), so they
    /// itemize as Han.</summary>
    private static int ScriptOf(int codepoint)
    {
        var script = UnicodeScript.GetScript(codepoint);
        if (script == UnicodeScript.Common
            && (codepoint is >= 0x3000 and <= 0x303F || codepoint is >= 0xFF00 and <= 0xFFEF))
            return UnicodeScript.Han;
        return script;
    }

    /// <summary>The font for one script run: the primary when it covers
    /// the run's first strong character, else the script's preferred
    /// document font that covers it, else the platform fallback for
    /// that character.</summary>
    private static SKTypeface RunFont(SKTypeface primary, int script, int firstStrong, bool japanese)
    {
        if (primary.GetGlyph(firstStrong) != 0) return primary;
        lock (gate)
        {
            if (runFontCache.TryGetValue((primary, script, firstStrong, japanese), out var cached)) return cached;
        }
        SKTypeface? chosen = null;
        foreach (var family in PreferredFamilies(script, japanese))
        {
            var candidate = MatchFamily(family, primary.FontStyle);
            if (candidate is not null && candidate.GetGlyph(firstStrong) != 0) { chosen = candidate; break; }
        }
        chosen ??= FallbackFor(firstStrong) ?? primary;
        lock (gate) runFontCache[(primary, script, firstStrong, japanese)] = chosen;
        return chosen;
    }

    /// <summary>The document fonts browsers fall back to per script on
    /// Windows, in order. Deliberately short: a script is listed only
    /// where the platform fallback was measured choosing a UI font
    /// with different advances (CJK), or the choice is unambiguous
    /// (Hangul). Everything else keeps the platform fallback.</summary>
    private static string[] PreferredFamilies(int script, bool japanese)
    {
        if (script == UnicodeScript.Han)
            return japanese
                ? ["Yu Gothic", "Microsoft YaHei"]
                : ["Microsoft YaHei", "Microsoft JhengHei", "Yu Gothic"];
        if (script is UnicodeScript.Hiragana or UnicodeScript.Katakana)
            return ["Yu Gothic", "Microsoft YaHei"];
        if (script == UnicodeScript.Hangul)
            return ["Malgun Gothic"];
        return [];
    }

    private static SKTypeface? MatchFamily(string family, SKFontStyle style)
    {
        lock (gate)
        {
            if (!familyCache.TryGetValue((family, style), out var typeface))
            {
                typeface = SKFontManager.Default.MatchFamily(family, style);
                familyCache[(family, style)] = typeface;
            }
            return typeface;
        }
    }

    private static SKTypeface? FallbackFor(int codepoint)
    {
        lock (gate)
        {
            if (!fallbackByCodepoint.TryGetValue(codepoint, out var typeface))
            {
                typeface = SKFontManager.Default.MatchCharacter(codepoint);
                fallbackByCodepoint[codepoint] = typeface;
            }
            return typeface;
        }
    }

    /// <summary>The family name of the typeface that would actually shape
    /// the first segment of the text under the given face: the primary
    /// face when it shapes the text, the run's fallback otherwise. (The
    /// primary face's name alone misleads for fallback text — e.g. Han
    /// characters under a system-ui face are shaped by the fallback,
    /// not Segoe UI.)</summary>
    public static string FaceNameFor(string text, FontFace face)
    {
        var segments = SegmentText(text, face);
        return segments.Count > 0 ? segments[0].Typeface.FamilyName : FontResolver.Resolve(face).FamilyName;
    }

    // ------------------------------------------------------------------
    // Design-exact advances via raw HarfBuzz.
    //
    // SKShaper's advances come through Skia's scaler glue, which loses
    // exactly one design unit per glyph on fonts with a reduced hmtx
    // table (numberOfHMetrics < glyph count — Courier New has 3 metrics
    // for 3767 glyphs): every Courier advance reads 1228 units where
    // the font says 1229, so a 25-character line is accounted 0.25px
    // narrow at 20px and a wrap decision at exactly the container width
    // flips. Measured 2026-12-01 (fontprobe / hbprobe / the font's own
    // hmtx): raw HarfBuzz and SKFont.MeasureText both return the design
    // advances; only the SKShaper path deviates. Browsers account
    // design advances (Chrome's canvas measureText matches the hmtx
    // sums to full float precision), so measurement goes through raw
    // HarfBuzz at design scale. Painting still uses SKShaper's glyph
    // positions — its per-glyph origin error is the same ≤1 unit,
    // invisible at paint, and its RTL origin handling is proven.
    private static readonly Dictionary<SKTypeface, (HarfBuzzSharp.Font Font, int UnitsPerEm)?> hbFontByTypeface = new();
    private static readonly Dictionary<SKTypeface, SkiaSharp.SKData> hbDataByTypeface = new();

    private static (HarfBuzzSharp.Font Font, int UnitsPerEm)? HbFontFor(SKTypeface typeface)
    {
        lock (gate)
        {
            if (hbFontByTypeface.TryGetValue(typeface, out var cached)) return cached;
            (HarfBuzzSharp.Font Font, int UnitsPerEm)? found = null;
            try
            {
                using var stream = typeface.OpenStream();
                var data = SkiaSharp.SKData.Create(stream);
                var blob = new HarfBuzzSharp.Blob(data.Data, (int)data.Size, HarfBuzzSharp.MemoryMode.ReadOnly, null);
                // A typeface may live inside a TrueType collection; pick
                // the face whose glyph for a probe character is the
                // typeface's own glyph (glyph ids differ across a
                // collection's faces even when advances coincide).
                int[] probes = ['A', 'H', 0x3042, 0x6F22];
                for (int index = 0; index < 16; index++)
                {
                    HarfBuzzSharp.Face face;
                    try { face = new HarfBuzzSharp.Face(blob, index); }
                    catch { break; }
                    var candidate = new HarfBuzzSharp.Font(face);
                    candidate.SetScale(face.UnitsPerEm, face.UnitsPerEm);
                    bool match = false;
                    foreach (var cp in probes)
                    {
                        ushort own = typeface.GetGlyph(cp);
                        if (own == 0) continue;
                        using var probeBuffer = new HarfBuzzSharp.Buffer();
                        probeBuffer.AddUtf16(char.ConvertFromUtf32(cp));
                        probeBuffer.GuessSegmentProperties();
                        candidate.Shape(probeBuffer);
                        if (probeBuffer.Length > 0 && probeBuffer.GlyphInfos[0].Codepoint == own) { match = true; break; }
                    }
                    if (match)
                    {
                        found = (candidate, face.UnitsPerEm);
                        hbDataByTypeface[typeface] = data; // keeps the blob's memory alive
                        break;
                    }
                    candidate.Dispose();
                    if (index == 0 && face.GlyphCount == 0) break;
                }
                if (found is null) data.Dispose();
            }
            catch { found = null; }
            hbFontByTypeface[typeface] = found;
            return found;
        }
    }

    /// <summary>
    /// The shaped advance of a segment in CSS pixels, from raw HarfBuzz
    /// at design scale (kerning and ligatures applied, the way browsers
    /// account). Falls back to the SKShaper width when no HarfBuzz face
    /// could be built for the typeface.
    /// </summary>
    public static double ShapeWidth(string text, SKTypeface typeface, double fontSize)
    {
        var found = HbFontFor(typeface);
        if (found is null) return Shape(text, typeface, (float)fontSize).Width;
        var (font, upem) = found.Value;
        lock (gate)
        {
            using var buffer = new HarfBuzzSharp.Buffer();
            buffer.AddUtf16(text);
            buffer.GuessSegmentProperties();
            font.Shape(buffer);
            long units = 0;
            foreach (var pos in buffer.GlyphPositions) units += pos.XAdvance;
            return units * fontSize / upem;
        }
    }

    /// <summary>
    /// Per-character advances of a segment shaped as a whole, one entry
    /// per UTF-16 code unit in logical order: each glyph's advance is
    /// credited to its cluster's first character (a ligature's covered
    /// characters get 0). Falls back to crediting the whole width to the
    /// first character when no HarfBuzz face is available, which keeps
    /// range sums exact at the segment's edges.
    /// </summary>
    public static double[] ShapeClusters(string text, SKTypeface typeface, double fontSize)
    {
        var result = new double[text.Length];
        if (text.Length == 0) return result;
        var found = HbFontFor(typeface);
        if (found is null) { result[0] = Shape(text, typeface, (float)fontSize).Width; return result; }
        var (font, upem) = found.Value;
        lock (gate)
        {
            using var buffer = new HarfBuzzSharp.Buffer();
            buffer.AddUtf16(text);
            buffer.GuessSegmentProperties();
            font.Shape(buffer);
            var infos = buffer.GlyphInfos;
            var positions = buffer.GlyphPositions;
            for (int i = 0; i < infos.Length; i++)
            {
                int cluster = (int)infos[i].Cluster;
                if (cluster >= 0 && cluster < result.Length)
                    result[cluster] += positions[i].XAdvance * fontSize / upem;
            }
        }
        return result;
    }

    /// <summary>Shapes a segment with its typeface's cached HarfBuzz shaper.</summary>
    public static SKShaper.Result Shape(string text, SKTypeface typeface, float fontSize)
    {
        SKShaper shaper;
        lock (gate)
        {
            if (!shaperByTypeface.TryGetValue(typeface, out var cached))
            {
                cached = new SKShaper(typeface);
                shaperByTypeface[typeface] = cached;
            }
            shaper = cached;
        }
        using var font = new SKFont(typeface, fontSize);
        return shaper.Shape(text, font);
    }
}

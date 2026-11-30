using System.Text;
using Nct.Layout.Browser;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Nct.Browser.Rendering;

/// <summary>
/// Font fallback and shaping, shared by measurement and painting so the two
/// always agree. A run's primary face rarely covers every character (Segoe
/// UI has no Han glyphs; Chrome falls back to Microsoft YaHei there) — text
/// is segmented by coverage: characters the primary typeface has a glyph
/// for stay, the rest go to the platform fallback for that codepoint
/// (SKFontManager.MatchCharacter, the same system fallback DirectWrite
/// uses). Shaping is HarfBuzz per segment via a per-typeface shaper cache;
/// ligatures and kerning do not cross segment boundaries, matching how
/// browsers break runs at fallback boundaries too.
/// </summary>
public static class FontFallback
{
    private static readonly Dictionary<int, SKTypeface?> fallbackByCodepoint = new();
    private static readonly Dictionary<SKTypeface, SKShaper> shaperByTypeface = new();
    private static readonly object gate = new();

    /// <summary>One coverage segment: a substring and the typeface that has
    /// glyphs for it (the primary face, or the platform fallback).</summary>
    public readonly record struct Segment(string Text, SKTypeface Typeface);

    public static List<Segment> SegmentText(string text, FontFace face)
    {
        var primary = FontResolver.Resolve(face);
        var segments = new List<Segment>();
        var current = new StringBuilder();
        SKTypeface? currentTypeface = null;

        void Flush()
        {
            if (current.Length > 0 && currentTypeface is not null)
                segments.Add(new Segment(current.ToString(), currentTypeface));
            current.Clear();
        }

        foreach (var rune in text.EnumerateRunes())
        {
            SKTypeface typeface;
            if (primary.GetGlyph(rune.Value) != 0) typeface = primary;
            else if (FallbackFor(rune.Value) is { } fallback) typeface = fallback;
            else typeface = primary; // nobody has it: .notdef from the primary
            if (currentTypeface is not null && !ReferenceEquals(typeface, currentTypeface)) Flush();
            currentTypeface = typeface;
            current.Append(rune.ToString());
        }
        Flush();
        return segments;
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

    /// <summary>The family name of the typeface that would actually shape the
    /// first character of the text under the given face: the primary face
    /// when it has the glyph, the platform fallback otherwise. (The primary
    /// face's name alone misleads for fallback text — e.g. Han characters
    /// under a system-ui face are shaped by the fallback, not Segoe UI.)</summary>
    public static string FaceNameFor(string text, FontFace face)
    {
        var primary = FontResolver.Resolve(face);
        foreach (var rune in text.EnumerateRunes())
        {
            if (primary.GetGlyph(rune.Value) != 0) return primary.FamilyName;
            var fallback = SKFontManager.Default.MatchCharacter(rune.Value);
            return fallback?.FamilyName ?? primary.FamilyName;
        }
        return primary.FamilyName;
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

using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// Resolves a CSS font face (family list, weight, italic) to a platform
/// typeface through SKFontManager, the same resolution for measurement and
/// painting so the two can never drift apart. Generic families map the way
/// Chrome maps them on Windows: system-ui is the OS UI font (Segoe UI),
/// sans-serif is Arial, serif is Times New Roman, monospace is Consolas
/// (the reference Chrome's fixed-font default on Windows, measured).
/// A page that specifies no family at all gets the browser default — Times
/// New Roman, Chrome's default standard font. Resolved typefaces are cached
/// for the process lifetime (the set of faces a page uses is small).
/// </summary>
public static class FontResolver
{
    private static readonly Dictionary<(string Family, int Weight, bool Italic), SKTypeface> cache = new();
    private static readonly object gate = new();

    private static readonly IReadOnlyDictionary<string, string> GenericFamilies =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["system-ui"] = "Segoe UI",
            ["ui-sans-serif"] = "Segoe UI",
            ["-apple-system"] = "Segoe UI",
            ["sans-serif"] = "Arial",
            ["serif"] = "Times New Roman",
            ["ui-serif"] = "Times New Roman",
            ["monospace"] = "Consolas",
            ["ui-monospace"] = "Consolas",
            ["cursive"] = "Comic Sans MS",
            ["fantasy"] = "Impact",
            ["math"] = "Cambria Math",
        };

    public static SKTypeface Resolve(FontFace face) => Resolve(face.Family, face.Weight, face.Italic);

    public static SKTypeface Resolve(string? familyList, int weight = 400, bool italic = false)
    {
        var families = ParseFamilies(familyList);
        if (families.Count == 0) families.Add("Times New Roman");
        var key = (string.Join(",", families), Math.Clamp(weight, 1, 1000), italic);
        lock (gate)
        {
            if (cache.TryGetValue(key, out var cached)) return cached;
            SKTypeface? resolved = null;
            var style = new SKFontStyle((SKFontStyleWeight)key.Item2, SKFontStyleWidth.Normal,
                italic ? SKFontStyleSlant.Oblique : SKFontStyleSlant.Upright);
            foreach (var family in families)
            {
                var name = GenericFamilies.TryGetValue(family, out var mapped) ? mapped : family;
                resolved = SKFontManager.Default.MatchFamily(name, style);
                if (resolved is not null) break;
            }
            resolved ??= SKTypeface.Default;
            cache[key] = resolved;
            return resolved;
        }
    }

    /// <summary>Splits a CSS font-family list on top-level commas and strips
    /// the quotes around quoted family names.</summary>
    public static List<string> ParseFamilies(string? familyList)
    {
        var families = new List<string>();
        if (string.IsNullOrWhiteSpace(familyList)) return families;
        var current = new System.Text.StringBuilder();
        var quote = '\0';
        foreach (var c in familyList)
        {
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                else current.Append(c);
                continue;
            }
            if (c is '"' or '\'') { quote = c; continue; }
            if (c == ',')
            {
                if (current.ToString().Trim() is { Length: > 0 } name) families.Add(name);
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        if (current.ToString().Trim() is { Length: > 0 } last) families.Add(last);
        return families;
    }
}

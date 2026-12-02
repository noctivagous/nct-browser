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

    // ---- web fonts (@font-face) -------------------------------------------
    // Faces a page downloaded and registered, owned by its page
    // context and removed when that context is disposed. Resolution
    // consults this registry BEFORE the system match, per family in
    // list order: the first family with registered faces answers,
    // choosing by style tier (italic requests prefer italic, then
    // oblique, then upright; upright requests the reverse) and then
    // by weight-range distance. Two live contexts registering the
    // same family name share the first registration — a documented
    // limit; the registry is not the system cache and entries never
    // outlive their owner.

    private static readonly List<(object Owner, string Family, int WeightMin, int WeightMax, string Style, SKTypeface Face)> webFonts = [];

    public static void RegisterWebFont(object owner, string family, int weightMin, int weightMax, string style, SKTypeface face)
    {
        lock (gate)
        {
            webFonts.RemoveAll(w => ReferenceEquals(w.Owner, owner) && string.Equals(w.Family, family, StringComparison.OrdinalIgnoreCase) && w.WeightMin == weightMin && w.WeightMax == weightMax && w.Style == style);
            webFonts.Add((owner, family, weightMin, weightMax, style, face));
        }
    }

    public static void UnregisterWebFonts(object owner)
    {
        lock (gate)
        {
            foreach (var entry in webFonts.Where(w => ReferenceEquals(w.Owner, owner)).ToArray())
            {
                webFonts.Remove(entry);
                entry.Face.Dispose();
            }
        }
    }

    private static SKTypeface? ResolveWebFont(List<string> families, int weight, bool italic)
    {
        lock (gate)
        {
            foreach (var family in families)
            {
                var candidates = webFonts.Where(w => string.Equals(w.Family, family, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (candidates.Length == 0) continue;
                string[] tiers = italic ? ["italic", "oblique", "normal"] : ["normal", "oblique", "italic"];
                foreach (var tier in tiers)
                {
                    var inTier = candidates.Where(c => c.Style == tier).ToArray();
                    if (inTier.Length == 0) continue;
                    var covering = inTier.Where(c => weight >= c.WeightMin && weight <= c.WeightMax).ToArray();
                    if (covering.Length > 0) return covering[0].Face;
                    return inTier.OrderBy(c => weight < c.WeightMin ? c.WeightMin - weight : weight - c.WeightMax).First().Face;
                }
            }
        }
        return null;
    }

    public static SKTypeface Resolve(FontFace face) => Resolve(face.Family, face.Weight, face.Italic);

    public static SKTypeface Resolve(string? familyList, int weight = 400, bool italic = false)
    {
        var families = ParseFamilies(familyList);
        if (families.Count == 0) families.Add("Times New Roman");
        if (ResolveWebFont(families, Math.Clamp(weight, 1, 1000), italic) is { } web) return web;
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

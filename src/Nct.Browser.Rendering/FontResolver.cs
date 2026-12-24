using System.Globalization;
using System.Text;
using Nct.Browser.Core.Text;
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
    private static long registrationRevision;
    /// <summary>Changes whenever the web-font registry changes.</summary>
    public static long RegistrationRevision => System.Threading.Interlocked.Read(ref registrationRevision);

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
    // removed when that context is disposed. Resolution
    // consults this registry BEFORE the system match, per family in
    // list order: the first family with registered faces answers,
    // choosing by style tier (italic requests prefer italic, then
    // oblique, then upright; upright requests the reverse), then by
    // unicode-range coverage of the text being shaped, then by
    // weight-range distance. A family's subset faces (one @font-face
    // rule per unicode-range, the Google Fonts shape) are distinct
    // registrations: before section 276 the registry key carried no
    // range, so each subset registration REPLACED the previous one
    // and only the last subset survived -- Latin text on rust-lang
    // then shaped through the vietnamese subset's missing-glyph
    // fallback mix. Two live contexts registering the same family
    // name share the first registration -- a documented limit; the
    // registry is not the system cache and entries never outlive
    // their owner.

    private static readonly List<(object Owner, string Family, int WeightMin, int WeightMax, string Style, string RangeKey, (int Lo, int Hi)[] Ranges, SKTypeface Face)> webFonts = [];

    public static void RegisterWebFont(object owner, string family, int weightMin, int weightMax, string style, SKTypeface face, string? unicodeRange = null)
    {
        var ranges = ParseUnicodeRanges(unicodeRange);
        var rangeKey = unicodeRange is null ? "" : unicodeRange.Replace(" ", "").ToLowerInvariant();
        lock (gate)
        {
            webFonts.RemoveAll(w => ReferenceEquals(w.Owner, owner) && string.Equals(w.Family, family, StringComparison.OrdinalIgnoreCase) && w.WeightMin == weightMin && w.WeightMax == weightMax && w.Style == style && w.RangeKey == rangeKey);
            webFonts.Add((owner, family, weightMin, weightMax, style, rangeKey, ranges, face));
            System.Threading.Interlocked.Increment(ref registrationRevision);
        }
    }

    /// <summary>Parses a CSS unicode-range descriptor value
    /// (comma-separated U+XXXX, U+XXXX-YYYY and U+XX?? wildcard
    /// items) into codepoint ranges. A missing or unparseable
    /// descriptor means the full range, the descriptor's default.
    /// </summary>
    public static (int Lo, int Hi)[] ParseUnicodeRanges(string? descriptor)
    {
        if (string.IsNullOrWhiteSpace(descriptor)) return [(0, 0x10FFFF)];
        var ranges = new List<(int, int)>();
        foreach (var part in descriptor.Split(','))
        {
            var item = part.Trim();
            if (item.Length < 3 || (item[0] is not 'U' and not 'u') || item[1] != '+') continue;
            var body = item.AsSpan(2);
            int dash = body.IndexOf('-');
            if (dash >= 0)
            {
                if (int.TryParse(body[..dash], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var lo)
                    && int.TryParse(body[(dash + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hi)
                    && lo <= hi && hi <= 0x10FFFF)
                    ranges.Add((lo, hi));
            }
            else if (body.IndexOf('?') is var q && q >= 0)
            {
                // Wildcard form: each '?' spans one hex digit, so
                // U+4?? is U+0400-04FF.
                if (q == 0)
                {
                    ranges.Add((0, Math.Min((1 << (4 * body.Length)) - 1, 0x10FFFF)));
                }
                else if (int.TryParse(body[..q], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var prefix))
                {
                    int wild = body.Length - q;
                    int lo = prefix << (4 * wild);
                    int hi = lo + (1 << (4 * wild)) - 1;
                    if (hi <= 0x10FFFF) ranges.Add((lo, hi));
                }
            }
            else if (int.TryParse(body, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var single) && single <= 0x10FFFF)
                ranges.Add((single, single));
        }
        return ranges.Count > 0 ? ranges.ToArray() : [(0, 0x10FFFF)];
    }

    private static bool RangesContain((int Lo, int Hi)[] ranges, int codepoint)
    {
        foreach (var (lo, hi) in ranges)
            if (codepoint >= lo && codepoint <= hi) return true;
        return false;
    }

    /// <summary>The first codepoint of the text that carries its
    /// own script (not Common or Inherited, not whitespace): the
    /// character a unicode-range selection should be made for.
    /// Null when the text has no strong character (or ICU is
    /// unavailable), in which case selection keeps its historical
    /// first-registered behaviour.</summary>
    private static int? FirstStrongCodepoint(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune)) continue;
            int script = UnicodeScript.GetScript(rune.Value);
            if (script != UnicodeScript.Common && script != UnicodeScript.Inherited) return rune.Value;
        }
        return null;
    }

    public static void UnregisterWebFonts(object owner)
    {
        lock (gate)
        {
            foreach (var entry in webFonts.Where(w => ReferenceEquals(w.Owner, owner)).ToArray())
            {
                webFonts.Remove(entry);
                System.Threading.Interlocked.Increment(ref registrationRevision);
                entry.Face.Dispose();
            }
        }
        VariableFont.ClearCache();
    }

    private static SKTypeface? ResolveWebFont(List<string> families, int weight, bool italic, int? codepoint = null)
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
                    if (covering.Length > 0)
                    {
                        // Among the covering faces, the one whose
                        // unicode-range covers the text wins (CSS
                        // Fonts face selection); a face without a
                        // range covers everything, so unranged
                        // families behave exactly as before.
                        if (codepoint is int cp)
                            foreach (var candidate in covering)
                                if (RangesContain(candidate.Ranges, cp)) return candidate.Face;
                        return covering[0].Face;
                    }
                    return inTier.OrderBy(c => weight < c.WeightMin ? c.WeightMin - weight : weight - c.WeightMax).First().Face;
                }
            }
        }
        return null;
    }

    public static SKTypeface Resolve(FontFace face, string? text = null) => Resolve(face.Family, face.Weight, face.Italic, text);

    public static SKTypeface Resolve(string? familyList, int weight = 400, bool italic = false, string? text = null)
    {
        var families = ParseFamilies(familyList);
        if (families.Count == 0) families.Add("Times New Roman");
        // A variable webfont face always draws its default
        // instance unless pinned: instance it at the used weight
        // (VariableFont falls back to the face itself when it is
        // not variable or pinning fails).
        if (ResolveWebFont(families, Math.Clamp(weight, 1, 1000), italic, FirstStrongCodepoint(text)) is { } web)
            return VariableFont.ForWeight(web, Math.Clamp(weight, 1, 1000));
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

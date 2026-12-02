using System.Globalization;
using Nct.Layout.Browser;

namespace Nct.Browser.Rendering;

/// <summary>
/// The image source an &lt;img&gt; actually loads: &lt;picture&gt;/
/// &lt;source&gt; selection and srcset candidate selection (HTML's
/// "update the image data" in the shape this engine needs). The
/// first &lt;source&gt; in a &lt;picture&gt; whose media matches and
/// whose type is a supported image type supplies the candidates;
/// otherwise the img's own srcset; otherwise its src. Within a
/// srcset, width candidates are chosen against the sizes-derived
/// source size and density candidates against the target density —
/// in both cases the smallest candidate that meets the need, else
/// the largest available. A source whose srcset yields no valid
/// candidate is passed over (the next source, or the img itself,
/// gets its turn). Selection happens at snapshot time on the
/// caller's thread, against the view's current viewport.
/// </summary>
internal static class ImageSourceSelection
{
    /// <summary>The density the selection aims at. The app renders
    /// 1:1 today (every capture this programme made is DSF 1); a
    /// future device-scale factor belongs here.</summary>
    private const double TargetDensity = 1.0;

    private static readonly HashSet<string> SupportedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/gif", "image/webp", "image/avif",
        "image/svg+xml", "image/bmp", "image/x-icon", "image/vnd.microsoft.icon", "image/apng"
    };

    public static string? Select(BrowserDocument.Node img, double viewportWidth, double viewportHeight)
    {
        if (img.Parent is { } parent && string.Equals(parent.Name, "picture", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var child in parent.Children)
            {
                if (child.Id == img.Id) break;
                if (child.Kind != BrowserNodeKind.Element || !string.Equals(child.Name, "source", StringComparison.OrdinalIgnoreCase)) continue;
                if (child.GetAttribute("media") is { Length: > 0 } media && !MediaMatches(media, viewportWidth, viewportHeight)) continue;
                if (child.GetAttribute("type") is { Length: > 0 } type && !SupportedTypes.Contains(type.Split(';')[0].Trim())) continue;
                if (child.GetAttribute("srcset") is { Length: > 0 } sourceSrcset
                    && SelectFromSrcset(sourceSrcset, child.GetAttribute("sizes") ?? img.GetAttribute("sizes"), viewportWidth, viewportHeight) is { } fromSource)
                    return fromSource;
            }
        }
        if (img.GetAttribute("srcset") is { Length: > 0 } srcset
            && SelectFromSrcset(srcset, img.GetAttribute("sizes"), viewportWidth, viewportHeight) is { } own)
            return own;
        return img.GetAttribute("src") is { Length: > 0 } src ? src : null;
    }

    private static bool MediaMatches(string media, double viewportWidth, double viewportHeight) =>
        CssStylesheetParser.TryParseMediaCondition(media) is { } condition
        && new CssMediaContext(viewportWidth, viewportHeight).Matches(condition);

    private static string? SelectFromSrcset(string srcset, string? sizes, double viewportWidth, double viewportHeight)
    {
        var candidates = ParseSrcset(srcset);
        if (candidates.Count == 0) return null;
        if (candidates[0].Width is not null)
        {
            double needed = SourceSizePx(sizes, viewportWidth, viewportHeight) * TargetDensity;
            var ordered = candidates.OrderBy(c => c.Width!.Value).ToList();
            return (ordered.FirstOrDefault(c => c.Width!.Value >= needed) ?? ordered[^1]).Url;
        }
        var byDensity = candidates.Select(c => (Candidate: c, Density: c.Density ?? 1.0)).OrderBy(x => x.Density).ToList();
        foreach (var entry in byDensity)
            if (entry.Density >= TargetDensity) return entry.Candidate.Url;
        return byDensity[^1].Candidate.Url;
    }

    /// <summary>The layout size a width-descriptor srcset is chosen
    /// against: the sizes list's first matching item's length, its
    /// bare default length, or 100vw when there is no usable sizes.</summary>
    private static double SourceSizePx(string? sizes, double viewportWidth, double viewportHeight)
    {
        if (!string.IsNullOrWhiteSpace(sizes))
        {
            foreach (var rawItem in sizes.Split(','))
            {
                var item = rawItem.Trim();
                if (item.Length == 0) continue;
                int lastSpace = item.LastIndexOf(' ');
                if (lastSpace < 0)
                {
                    // A bare length: the default (valid only as the
                    // last item, but an early one ends the list in
                    // practice — use it).
                    if (TrySizeLength(item, viewportWidth, viewportHeight) is { } bare) return bare;
                    continue;
                }
                var condition = item[..lastSpace].Trim();
                var lengthToken = item[(lastSpace + 1)..].Trim();
                if (MediaMatches(condition, viewportWidth, viewportHeight)
                    && TrySizeLength(lengthToken, viewportWidth, viewportHeight) is { } matched)
                    return matched;
            }
        }
        return viewportWidth;
    }

    private static double? TrySizeLength(string token, double viewportWidth, double viewportHeight) =>
        CssCalc.TryParse(token, out var calc)
            ? calc.ResolveLength(new CssLengthContext(16, 16, viewportWidth, viewportWidth, viewportHeight))
            : null;

    private sealed record Candidate(string Url, int? Width, double? Density);

    /// <summary>Parses a srcset attribute into candidates. Follows
    /// the standard's tokenizer shape: a URL runs to the next
    /// whitespace (so data: URLs keep their commas), a URL token
    /// ending in commas has no descriptors, and descriptors run to
    /// the next comma. A candidate with an unknown or repeated
    /// descriptor, a non-positive width/density, or an h descriptor
    /// without a w is dropped; when any surviving candidate carries
    /// a width, candidates without one are dropped with it (a
    /// srcset does not mix descriptor kinds).</summary>
    private static List<Candidate> ParseSrcset(string srcset)
    {
        var result = new List<Candidate>();
        int i = 0, n = srcset.Length;
        while (true)
        {
            while (i < n && (char.IsWhiteSpace(srcset[i]) || srcset[i] == ',')) i++;
            if (i >= n) break;
            int urlStart = i;
            while (i < n && !char.IsWhiteSpace(srcset[i])) i++;
            var rawUrl = srcset[urlStart..i];
            bool urlEndedWithComma = rawUrl.EndsWith(',');
            var url = rawUrl.TrimEnd(',');
            if (url.Length == 0) continue;
            int? width = null;
            double? density = null;
            bool hasHeight = false, valid = true;
            if (!urlEndedWithComma)
            {
                while (true)
                {
                    while (i < n && char.IsWhiteSpace(srcset[i])) i++;
                    if (i >= n || srcset[i] == ',') break;
                    int dStart = i;
                    while (i < n && !char.IsWhiteSpace(srcset[i]) && srcset[i] != ',') i++;
                    var d = srcset[dStart..i];
                    if (d.Length < 2) { valid = false; continue; }
                    var numberPart = d[..^1];
                    switch (d[^1])
                    {
                        case 'w':
                            if (width is null && int.TryParse(numberPart, NumberStyles.None, CultureInfo.InvariantCulture, out var w) && w > 0) width = w;
                            else valid = false;
                            break;
                        case 'x':
                            if (density is null && double.TryParse(numberPart, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && x > 0) density = x;
                            else valid = false;
                            break;
                        case 'h':
                            if (int.TryParse(numberPart, NumberStyles.None, CultureInfo.InvariantCulture, out var h) && h > 0) hasHeight = true;
                            else valid = false;
                            break;
                        default: valid = false; break;
                    }
                }
            }
            if (i < n && srcset[i] == ',') i++;
            if (!valid || hasHeight && width is null) continue;
            result.Add(new(url, width, density));
        }
        if (result.Any(c => c.Width is not null)) result.RemoveAll(c => c.Width is null);
        return result;
    }
}

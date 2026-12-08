namespace Nct.Browser.Core;

// SVG coverage classes for the layout-compare instrument (Stage 2, R7).
// Census (j) found 197 of 1041 only-in-Chrome boxes are SVG-internal
// elements that Chrome's dump emits and NCT's dump does not. The
// instrument reports unpaired SVG-internal boxes as named coverage,
// counted separately from paired / only-in-Chrome / only-in-NCT, never
// silently folded into layout divergence. Pairing itself is unchanged:
// a class NCT boxes and Chrome boxes with matching geometry still
// pairs and compares like any other box (shapes, g-unions and
// boxable uses do on fixtures); only boxes left UNPAIRED are routed
// here, by tag.
//
// The three classes follow the (j) addendum's taxonomy:
// - text: text, tspan, textpath. NCT produces no box for these by
//   provider contract (SvgGeometry has no text case; getBBox is the
//   defined zero rect; the painter paints no SVG text), while
//   Chrome boxes them. No honest comparison exists.
// - use-shadow: use. A use whose referenced content NCT cannot
//   evaluate (text targets; symbol targets, whose viewBox scaling
//   NCT does not implement) has no stable Chrome counterpart:
//   Chrome boxes the shadow-rendered content, NCT boxes nothing
//   (or raw unscaled bounds). Boxable uses pair normally.
// - shape: svg, g, path, rect, polygon, polyline, circle, ellipse,
//   line. Geometry boxes both engines produce when the subtree is
//   boxable; an unpaired one (page-state absence, stroke-only
//   geometry, an unboxable subtree root) is named coverage, not
//   CSS-layout divergence.
public static class SvgCoverage
{
    public const string Text = "text";
    public const string UseShadow = "use-shadow";
    public const string Shape = "shape";

    // The coverage class for an unpaired box's tag, or null when the
    // tag is not SVG-internal (ordinary divergence). Case-insensitive:
    // NCT dumps uppercase tags, Chrome preserves SVG case.
    public static string? ClassFor(string? tagName) => tagName?.ToLowerInvariant() switch
    {
        "text" or "tspan" or "textpath" => Text,
        "use" => UseShadow,
        "svg" or "g" or "path" or "rect" or "polygon" or "polyline"
            or "circle" or "ellipse" or "line" => Shape,
        _ => null,
    };

    public sealed record SideCoverage(
        IReadOnlyList<string> Text,
        IReadOnlyList<string> UseShadow,
        IReadOnlyList<string> Shape,
        IReadOnlyList<string> Divergence);

    public sealed record CoveragePartition(SideCoverage Chrome, SideCoverage Nct);

    // Routes each side's unpaired (stableId, tag) boxes into the
    // per-class buckets; anything without a class stays divergence.
    // Order-preserving: bucket and divergence lists keep input order.
    public static CoveragePartition Partition(
        IEnumerable<(string StableId, string? Tag)> chromeUnpaired,
        IEnumerable<(string StableId, string? Tag)> nctUnpaired) => new(
        PartitionSide(chromeUnpaired),
        PartitionSide(nctUnpaired));

    private static SideCoverage PartitionSide(IEnumerable<(string StableId, string? Tag)> unpaired)
    {
        var text = new List<string>();
        var useShadow = new List<string>();
        var shape = new List<string>();
        var divergence = new List<string>();
        foreach (var (stableId, tag) in unpaired)
        {
            switch (ClassFor(tag))
            {
                case Text: text.Add(stableId); break;
                case UseShadow: useShadow.Add(stableId); break;
                case Shape: shape.Add(stableId); break;
                default: divergence.Add(stableId); break;
            }
        }
        return new SideCoverage(text, useShadow, shape, divergence);
    }
}

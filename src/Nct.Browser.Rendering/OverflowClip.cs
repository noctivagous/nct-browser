using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// Paint-stage overflow clipping (CSS Overflow 3), section 274.
/// Layout has always known which boxes overflow (the scrollable
/// overflow computation clamps fragment rects per axis for the
/// scroll range), but the painter never enforced a clip: content
/// painted past its overflow container's edges onto whatever lay
/// beyond (investigation (l) arm G2: a card's overflow-x:auto rail
/// painting past the card's right edge, in-band ink 0.079 against
/// Chrome's clipped 0.041).
///
/// The plan mirrors CssVisualEffects' shape -- built once per
/// paint from the document, the styles and the layout, with one
/// entry per fragment -- but the semantics are the fragment's OWN
/// ancestry, not a group: for each fragment, the clip paths of
/// every ancestor element whose overflow makes it a clip
/// container, intersected. A clip path is the element's padding
/// box rounded by its padding-edge radii (the border-radius
/// curve clips overflow too).
///
/// Which ancestors clip a given fragment follows the containing
/// block rules: an element's own background and border are never
/// clipped by its own overflow (only its content is), so a box
/// fragment skips its own element while a text fragment (whose
/// element is its parent) takes it. An absolutely positioned
/// descendant escapes the clips of ancestors ABOVE its containing
/// block: clips from the element's chain up to and including the
/// positioned element itself always apply; a strict ancestor
/// above the positioned element applies only when it is at or
/// above the containing block (the nearest positioned or
/// transformed ancestor for absolute positioning, the nearest
/// transformed ancestor for fixed; with no such ancestor the
/// containing block is the viewport and no strict ancestor above
/// the positioned element clips it).
///
/// Axis rules: overflow-x and overflow-y are read per axis (the
/// overflow shorthand supplies both when an axis property is
/// absent). A visible axis computes to auto when the other axis
/// is neither visible nor clip, so any element with a hidden,
/// scroll or auto axis clips on both axes. The one combination
/// that clips a single axis -- one axis clip, the other visible
/// -- clips to the padding box extended without limit along the
/// visible axis (a plain rect: the corner curve sits at the
/// extended ends, unobservably far away).
///
/// Propagation: the root element's overflow propagates to the
/// viewport (the canvas edge clips there already), and the
/// body's propagates when the root's is visible -- neither
/// establishes a paint clip of its own, the same exemption the
/// engine's scrollable-overflow walk applies.
///
/// The paths are PAGE-coordinate paths: each clip owner's
/// composed transform is baked into its path at plan time, and
/// the painter applies them outside the fragment's own transform
/// save. A clip lives in its owner's space, not in the space of
/// whatever it clips -- the first design applied the raw
/// layout-coordinate path inside the fragment's transform, so a
/// transformed descendant was clipped by its own matrix applied
/// to the container's box: Apple's hero image (an overflow:hidden
/// wrapper's absolutely positioned child, translate(-50%)) was
/// clipped to the 19px sliver where the shifted container box
/// still overlapped the viewport, and the image effectively
/// vanished (render-fixes batch 2, cluster L2).
/// </summary>
internal static class OverflowClip
{
    public sealed class Plan
    {
        public required SKPath[]?[] Clips { get; init; }
    }

    /// <summary>True when any computed style clips on either axis
    /// -- the gate that keeps overflow-free documents (the common
    /// case) off the plan builder entirely.</summary>
    public static bool UsesOverflow(IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        foreach (var (_, style) in styles)
        {
            if (Axis(style, "overflow-x") is not "visible" || Axis(style, "overflow-y") is not "visible")
                return true;
        }
        return false;
    }

    // A deliberately narrow proof: only a uniquely mapped, childless hr
    // with no pseudo-content or replaced/control payload can be ignored.
    // Unknown mappings and every other clipping element fail closed.
    internal static bool OnlyEmptyRules(BrowserDocument document, GeneratedBoxes boxes,
        IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        var clipping = styles.Where(p => Axis(p.Value, "overflow-x") != "visible" || Axis(p.Value, "overflow-y") != "visible")
            .Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        if (clipping.Count == 0) return true;
        var matches = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var box in boxes.All)
        {
            if (box.Value.SourceNodeId is not { } id || !clipping.Contains(id)) continue;
            matches[id] = matches.GetValueOrDefault(id) + 1;
            var data = box.Value;
            if (box.Children.Count != 0 || data.Kind != BoxKind.Block || data.Anonymous || data.Text is not null
                || data.Control is not null || data.ReplacedWidth is not null || data.ReplacedHeight is not null
                || data.ReplacedRatioOnly || data.SvgBounds is not null || data.SvgViewport is not null
                || data.MarkerText is not null || data.MarkerGlyph != ListMarkerGlyph.None) return false;
        }
        foreach (var id in clipping)
        {
            var node = document.GetById(id);
            if (node is null || !string.Equals(node.Name, "hr", StringComparison.OrdinalIgnoreCase)
                || node.Children.Count != 0 || !matches.TryGetValue(id, out var count) || count != 1) return false;
            foreach (var pseudo in new[] { "::before", "::after", "::marker" })
                if (styles.TryGetValue(id + pseudo, out var style)
                    && style.Get("content") is { } content
                    && !string.IsNullOrWhiteSpace(content)
                    && !content.Equals("none", StringComparison.OrdinalIgnoreCase)
                    && !content.Equals("normal", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }



    private static string Axis(ComputedStyle style, string property)
    {
        var raw = (style.Get(property) ?? style.Get("overflow"))?.Trim().ToLowerInvariant();
        return raw is "hidden" or "clip" or "scroll" or "auto" ? raw : "visible";
    }

    /// <summary>The per-axis clip decision for one element: (clip
    /// on x, clip on y) after the visible-computes-to-auto
    /// adjustment, or null when the element clips nothing.</summary>
    private static (bool X, bool Y)? ClipAxes(ComputedStyle style)
    {
        var ox = Axis(style, "overflow-x");
        var oy = Axis(style, "overflow-y");
        if (ox == "visible" && oy == "visible") return null;
        if (ox == "visible" && oy != "clip") ox = "auto";
        if (oy == "visible" && ox != "clip") oy = "auto";
        bool cx = ox != "visible", cy = oy != "visible";
        return cx || cy ? (cx, cy) : null;
    }

    public static Plan BuildPlan(BrowserDocument document, IReadOnlyDictionary<string, ComputedStyle> styles, LayoutResult layout, IReadOnlyDictionary<string, SKMatrix>? transforms)
    {
        var clips = new SKPath[]?[layout.Fragments.Count];

        // The clip geometry per element node id: the union of its
        // box fragments' padding boxes (BorderBox shrunk by the
        // border widths where layout carries no padding box), its
        // border-box union (the radius basis), its style.
        var boxes = new Dictionary<string, (SKRect Padding, SKRect Border, ComputedStyle Style)>();
        foreach (var fragment in layout.Fragments)
        {
            if (fragment.Text is not null || fragment.SourceNodeId is not { } nodeId) continue;
            if (!styles.TryGetValue(nodeId, out var style)) continue;
            var bb = fragment.BorderBox;
            var border = new SKRect((float)bb.X, (float)bb.Y, (float)(bb.X + bb.Width), (float)(bb.Y + bb.Height));
            SKRect padding;
            if (fragment.PaddingBox is { } pb)
                padding = new SKRect((float)pb.X, (float)pb.Y, (float)(pb.X + pb.Width), (float)(pb.Y + pb.Height));
            else
            {
                var widths = BorderPaint.Resolve(style);
                double l = widths[3].Width, t = widths[0].Width, r = widths[1].Width, b = widths[2].Width;
                padding = new SKRect((float)(bb.X + l), (float)(bb.Y + t), (float)(bb.X + bb.Width - r), (float)(bb.Y + bb.Height - b));
            }
            if (boxes.TryGetValue(nodeId, out var acc))
                boxes[nodeId] = (Union(acc.Padding, padding), Union(acc.Border, border), style);
            else
                boxes[nodeId] = (padding, border, style);
        }

        var rootElement = document.Descendants(document.DocumentNode)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element);
        var pathCache = new Dictionary<string, SKPath?>();
        SKPath? PathFor(string nodeId)
        {
            if (pathCache.TryGetValue(nodeId, out var cached)) return cached;
            SKPath? path = null;
            if (boxes.TryGetValue(nodeId, out var box) && ClipAxes(box.Style) is { } axes)
            {
                double fontSize = 16;
                var rawSize = box.Style.Get("font-size");
                if (rawSize is not null && CssCalc.TryParse(rawSize, out var sizeCalc))
                    fontSize = sizeCalc.ResolveLength(new CssLengthContext(16, 16, 16, 0, 0)) ?? 16;
                var radii = BorderRadius.Resolve(box.Style, box.Border, fontSize)
                    .Inset(box.Padding.Left - box.Border.Left, box.Padding.Top - box.Border.Top,
                           box.Border.Right - box.Padding.Right, box.Border.Bottom - box.Padding.Bottom);
                if (axes.X && axes.Y) path = radii.Path(box.Padding);
                else
                {
                    // Single-axis clip (the clip/visible pair): the
                    // padding box extended along the visible axis.
                    const float far = 1e6f;
                    var rect = axes.X
                        ? new SKRect(box.Padding.Left, -far, box.Padding.Right, far)
                        : new SKRect(-far, box.Padding.Top, far, box.Padding.Bottom);
                    path = new SKPath();
                    path.AddRect(rect);
                }
            }
            pathCache[nodeId] = path;
            return path;
        }

        // The same path in page coordinates: the clip owner's
        // composed transform baked in (see the class remarks). The
        // raw path stays cached untransformed; the baked copy is
        // cached per owner beside it.
        var paintPathCache = new Dictionary<string, SKPath?>();
        SKPath? PaintPathFor(string nodeId)
        {
            if (paintPathCache.TryGetValue(nodeId, out var cached)) return cached;
            SKPath? path = PathFor(nodeId);
            if (path is not null && transforms is not null && transforms.TryGetValue(nodeId, out var matrix))
            {
                var baked = new SKPath();
                path.Transform(matrix, baked);
                path = baked;
            }
            paintPathCache[nodeId] = path;
            return path;
        }

        bool Propagates(BrowserDocument.Node node)
        {
            // The root element's overflow goes to the viewport.
            if (rootElement is not null && node.Id == rootElement.Id) return true;
            // The body's goes to the viewport when the root's own
            // value is visible (or unset) on both axes.
            if (rootElement is not null && node.Parent is not null && node.Parent.Id == rootElement.Id
                && node.Name is "body"
                && styles.TryGetValue(rootElement.Id, out var rootStyle)
                && Axis(rootStyle, "overflow-x") == "visible" && Axis(rootStyle, "overflow-y") == "visible")
                return true;
            return false;
        }

        var chainMemo = new Dictionary<string, List<SKPath>?>();
        List<SKPath>? ChainFor(BrowserDocument.Node element, bool includeSelf)
        {
            // The clip list for a fragment whose element is
            // `element`: every clip-container ancestor's path,
            // outermost first (intersection is order-free, but a
            // stable order keeps the canvas state reproducible).
            var key = (includeSelf ? "s:" : "a:") + element.Id;
            if (chainMemo.TryGetValue(key, out var memo)) return memo;
            var result = Compute();
            chainMemo[key] = result;
            return result;

            List<SKPath>? Compute()
            {
                var ancestors = new List<BrowserDocument.Node>();
                for (var n = includeSelf ? element : element.Parent; n is not null; n = n.Parent)
                    if (n.Kind == BrowserNodeKind.Element) ancestors.Add(n);
                if (ancestors.Count == 0) return null;

                // The escape scan: the nearest positioned element
                // on the path from the fragment's element upward
                // (inclusive), and its containing block.
                BrowserDocument.Node? positioned = null;
                string positionedId = "";
                string positionKind = "";
                for (var n = element; n is not null; n = n.Parent)
                {
                    if (n.Kind != BrowserNodeKind.Element) continue;
                    if (styles.TryGetValue(n.Id, out var ns)
                        && (ns.Get("position")?.Trim().ToLowerInvariant() is { } pos && pos is "absolute" or "fixed"))
                    {
                        positioned = n;
                        positionedId = n.Id;
                        positionKind = pos;
                        break;
                    }
                }
                BrowserDocument.Node? containingBlock = null;
                string containingId = "";
                if (positioned is not null)
                {
                    for (var n = positioned.Parent; n is not null; n = n.Parent)
                    {
                        if (n.Kind != BrowserNodeKind.Element) continue;
                        bool transformed = transforms is not null && transforms.ContainsKey(n.Id);
                        bool isPositioned = styles.TryGetValue(n.Id, out var ns)
                            && (ns.Get("position")?.Trim().ToLowerInvariant() is { } pos && pos != "static");
                        if (positionKind == "fixed" ? transformed : transformed || isPositioned)
                        {
                            containingBlock = n;
                            containingId = n.Id;
                            break;
                        }
                    }
                }
                int positionedIndex = positioned is null ? -1 : ancestors.FindIndex(a => a.Id == positionedId);
                int containingIndex = containingBlock is null ? -1 : ancestors.FindIndex(a => a.Id == containingId);

                List<SKPath>? list = null;
                for (int i = ancestors.Count - 1; i >= 0; i--)
                {
                    var ancestor = ancestors[i];
                    bool applies;
                    if (positioned is null) applies = true;
                    else if (i <= positionedIndex) applies = true; // the segment up to and including the positioned element
                    else applies = containingBlock is not null && i >= containingIndex;
                    if (!applies) continue;
                    if (Propagates(ancestor)) continue;
                    if (PaintPathFor(ancestor.Id) is { } path) (list ??= new List<SKPath>()).Add(path);
                }
                return list;
            }
        }

        for (int fi = 0; fi < layout.Fragments.Count; fi++)
        {
            var fragment = layout.Fragments[fi];
            BrowserDocument.Node? element = null;
            bool includeSelf = false;
            if (fragment.Text is not null)
            {
                // A text fragment's element is its parent element.
                if (fragment.SourceNodeId is { } textId && document.GetById(textId)?.Parent is { Kind: BrowserNodeKind.Element } parent)
                {
                    element = parent;
                    includeSelf = true;
                }
            }
            else if (fragment.SourceNodeId is { } nodeId)
            {
                element = document.GetById(nodeId);
                includeSelf = false; // an element's own overflow never clips its own box
            }
            if (element is null) continue;
            if (ChainFor(element, includeSelf) is { } chain) clips[fi] = chain.ToArray();
        }
        return new Plan { Clips = clips };
    }

    private static SKRect Union(SKRect a, SKRect b) => new(
        Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top),
        Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));
}

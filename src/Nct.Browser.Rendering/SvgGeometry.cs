using System.Globalization;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// The SVG host geometry service (GEOMETRY-CONTRACT.md, class 2):
/// bounds for SVG-internal elements, computed in the paint layer from
/// the same DOM walk SvgPainter performs — the layout engine emits no
/// fragments for these elements, permanently, so this service is the
/// only geometry answer they have.
///
/// LocalBBox follows SVGGraphicsElement.getBBox(): the element's
/// geometry bounds in its own local coordinate space — geometry
/// attributes and descendants, with descendants' transforms applied
/// (they position the descendants in this space) but the element's
/// own transform attribute excluded. Fill geometry only, no stroke,
/// matching getBBox's default options. Elements the painter does not
/// paint (text, unknown leaves, hidden subtrees) have no bounds and
/// return null; script surfaces that null as the contract's defined
/// zero rect.
/// </summary>
public static class SvgGeometry
{
    public static (double X, double Y, double Width, double Height)? LocalBBox(
        BrowserDocument.Node node, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        var rect = Local(node, document, styles, depth: 0, new HashSet<string>());
        return rect is { } r ? (r.Left, r.Top, r.Width, r.Height) : null;
    }

    /// <summary>The same bounds for BOX GENERATION (the engine's
    /// ISvgGeometryProvider answer): identical to LocalBBox except
    /// that visibility does not suppress a box -- a browser boxes a
    /// visibility:hidden element (it occupies geometry; only
    /// display:none removes it), which the getBBox surface's
    /// paint-oriented rule got wrong for this consumer. A hidden
    /// ancestor hides nothing here either: the engine asks per
    /// element, and a hidden container's children are boxed in a
    /// browser too.</summary>
    public static (double X, double Y, double W, double H)? LocalBBoxForBoxes(
        BrowserDocument.Node node, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        var rect = Local(node, document, styles, depth: 0, new HashSet<string>(), forBoxes: true);
        return rect is { } r ? (r.Left, r.Top, r.Width, r.Height) : null;
    }

    private static SKRect? Local(BrowserDocument.Node node, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, int depth, HashSet<string> visitingUse, bool forBoxes = false)
    {
        if (node.Kind != BrowserNodeKind.Element || depth > 64) return null;
        var name = node.Name?.ToLowerInvariant() ?? "";
        if (name is "defs" or "title" or "desc" or "metadata" or "style" or "script") return null;
        if (styles.TryGetValue(node.Id, out var computed))
        {
            if (computed.Get("display") == "none") return null;
            if (!forBoxes && computed.Get("visibility") is "hidden" or "collapse") return null;
        }
        switch (name)
        {
            case "path":
            {
                if (node.GetAttribute("d") is not { Length: > 0 } d) return null;
                using var path = SvgPath.Parse(d);
                var bounds = path.TightBounds;
                return bounds.IsEmpty ? null : bounds;
            }
            case "rect":
            {
                var w = Num(node, "width"); var h = Num(node, "height");
                var x = Num(node, "x"); var y = Num(node, "y");
                return new SKRect((float)x, (float)y, (float)(x + Math.Max(0, w)), (float)(y + Math.Max(0, h)));
            }
            case "circle":
            {
                var r = Num(node, "r");
                if (r <= 0) return null;
                var cx = Num(node, "cx"); var cy = Num(node, "cy");
                return new SKRect((float)(cx - r), (float)(cy - r), (float)(cx + r), (float)(cy + r));
            }
            case "ellipse":
            {
                var rx = Num(node, "rx"); var ry = Num(node, "ry");
                if (rx <= 0 || ry <= 0) return null;
                var cx = Num(node, "cx"); var cy = Num(node, "cy");
                return new SKRect((float)(cx - rx), (float)(cy - ry), (float)(cx + rx), (float)(cy + ry));
            }
            case "line":
            {
                var x1 = Num(node, "x1"); var y1 = Num(node, "y1");
                var x2 = Num(node, "x2"); var y2 = Num(node, "y2");
                return new SKRect((float)Math.Min(x1, x2), (float)Math.Min(y1, y2),
                    (float)Math.Max(x1, x2), (float)Math.Max(y1, y2));
            }
            case "polyline" or "polygon":
            {
                if (node.GetAttribute("points") is not { Length: > 0 } points) return null;
                var numbers = ParseNumbers(points);
                SKRect? bounds = null;
                for (var i = 0; i + 1 < numbers.Count; i += 2)
                {
                    var point = new SKRect((float)numbers[i], (float)numbers[i + 1], (float)numbers[i], (float)numbers[i + 1]);
                    bounds = bounds is { } b ? Union(b, point) : point;
                }
                return bounds;
            }
            case "use":
            {
                var href = node.GetAttribute("href") ?? node.GetAttribute("xlink:href");
                if (href is not { Length: > 1 } || href[0] != '#') return null;
                if (document.GetElementById(href[1..]) is not { } target) return null;
                if (!visitingUse.Add(target.Id)) return null; // reference cycle
                var targetBounds = InParentSpace(target, document, styles, depth + 1, visitingUse, forBoxes);
                visitingUse.Remove(target.Id);
                if (targetBounds is not { } tb) return null;
                return SKMatrix.CreateTranslation((float)Num(node, "x"), (float)Num(node, "y")).MapRect(tb);
            }
            case "g" or "a" or "switch" or "svg":
                return UnionChildren(node, document, styles, depth, visitingUse, forBoxes);
            default:
                // Unknown container-ish elements still show their
                // children (the painter's rule); leaves have no bounds.
                return node.Children.Count > 0 ? UnionChildren(node, document, styles, depth, visitingUse, forBoxes) : null;
        }
    }

    /// <summary>The element's bounds in its parent's space: its local
    /// bounds mapped through its own transform attribute — and, for a
    /// nested svg, through its viewport mapping and x/y position,
    /// composed the way the painter composes them.</summary>
    private static SKRect? InParentSpace(BrowserDocument.Node node, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, int depth, HashSet<string> visitingUse, bool forBoxes = false)
    {
        var rect = Local(node, document, styles, depth, visitingUse, forBoxes);
        if (rect is not { } r) return null;
        if ((node.Name?.ToLowerInvariant() ?? "") == "svg")
        {
            var w = Num(node, "width", double.NaN); var h = Num(node, "height", double.NaN);
            if (!double.IsNaN(w) && !double.IsNaN(h) && w > 0 && h > 0)
                r = ViewBoxMatrix(node, w, h).MapRect(r);
            r = SKMatrix.CreateTranslation((float)Num(node, "x"), (float)Num(node, "y")).MapRect(r);
        }
        if (node.GetAttribute("transform") is { Length: > 0 } transform)
            r = SvgPainter.ParseTransform(transform).MapRect(r);
        return r;
    }

    private static SKRect? UnionChildren(BrowserDocument.Node node, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, int depth, HashSet<string> visitingUse, bool forBoxes = false)
    {
        SKRect? bounds = null;
        foreach (var child in node.Children)
        {
            if (InParentSpace(child, document, styles, depth + 1, visitingUse, forBoxes) is { } childBounds)
                bounds = bounds is { } b ? Union(b, childBounds) : childBounds;
        }
        return bounds;
    }

    private static SKRect Union(SKRect a, SKRect b) => new(
        Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top),
        Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));

    /// <summary>The viewBox → viewport matrix, composed exactly as
    /// SvgPainter.ApplyViewBox composes its canvas calls (translate by
    /// the alignment offset, scale, translate by the viewBox origin).</summary>
    private static SKMatrix ViewBoxMatrix(BrowserDocument.Node svg, double viewportWidth, double viewportHeight)
    {
        var viewBox = svg.GetAttribute("viewBox") is { Length: > 0 } raw ? ParseNumbers(raw) : null;
        if (viewBox is null || viewBox.Count < 4 || viewBox[2] <= 0 || viewBox[3] <= 0) return SKMatrix.Identity;
        var (minX, minY, vbW, vbH) = (viewBox[0], viewBox[1], viewBox[2], viewBox[3]);
        var align = "xMidYMid";
        var meet = true;
        if (svg.GetAttribute("preserveAspectRatio") is { Length: > 0 } par)
        {
            var parts = par.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0) align = parts[0];
            if (parts.Length > 1) meet = parts[1] != "slice";
        }
        // Compose outermost-first, the ParseTransform fold: each new
        // item wraps the accumulated matrix (PostConcat applies the
        // accumulated matrix first, so appending would reverse it).
        static SKMatrix Compose(params SKMatrix[] outermostFirst)
        {
            var result = SKMatrix.Identity;
            foreach (var next in outermostFirst) result = next.PostConcat(result);
            return result;
        }
        if (align == "none")
            return Compose(
                SKMatrix.CreateScale((float)(viewportWidth / vbW), (float)(viewportHeight / vbH)),
                SKMatrix.CreateTranslation((float)-minX, (float)-minY));
        var scale = meet ? Math.Min(viewportWidth / vbW, viewportHeight / vbH) : Math.Max(viewportWidth / vbW, viewportHeight / vbH);
        var extraX = viewportWidth - vbW * scale;
        var extraY = viewportHeight - vbH * scale;
        var alignX = align.Contains("xMid") ? extraX / 2 : align.Contains("xMax") ? extraX : 0;
        var alignY = align.Contains("YMid") ? extraY / 2 : align.Contains("YMax") ? extraY : 0;
        return Compose(
            SKMatrix.CreateTranslation((float)alignX, (float)alignY),
            SKMatrix.CreateScale((float)scale, (float)scale),
            SKMatrix.CreateTranslation((float)-minX, (float)-minY));
    }

    private static double Num(BrowserDocument.Node node, string attribute, double fallback = 0) =>
        node.GetAttribute(attribute) is { Length: > 0 } raw ? ParseNum(raw, fallback) : fallback;

    private static double ParseNum(string raw, double fallback)
    {
        var text = raw.Trim();
        if (text.EndsWith("px", StringComparison.OrdinalIgnoreCase)) text = text[..^2];
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    private static List<double> ParseNumbers(string source)
    {
        var numbers = new List<double>();
        var i = 0;
        while (i < source.Length)
        {
            var c = source[i];
            if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
            var start = i;
            if (c == '+' || c == '-') i++;
            var seenDot = false;
            while (i < source.Length)
            {
                var d = source[i];
                if (char.IsDigit(d)) { i++; continue; }
                if (d == '.' && !seenDot) { seenDot = true; i++; continue; }
                if ((d == 'e' || d == 'E') && i > start) { i++; if (i < source.Length && (source[i] == '+' || source[i] == '-')) i++; continue; }
                break;
            }
            if (i == start) { i++; continue; }
            if (double.TryParse(source.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                numbers.Add(value);
        }
        return numbers;
    }
}

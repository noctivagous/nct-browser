using System.Globalization;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// Paints an inline &lt;svg&gt; subtree into its replaced box. Box generation
/// gives the svg element a replaced box and makes no boxes for its children;
/// this painter walks the DOM subtree directly: path, rect, circle, ellipse,
/// line, polyline, polygon, g, nested svg, and use (by id, with cycle
/// guard). Presentation attributes and CSS properties both resolve, CSS
/// first (presentation attributes are the lowest cascade origin); fill,
/// stroke, stroke-width, fill-rule and color inherit down the tree;
/// currentColor resolves against the element's computed color; the viewBox
/// maps with preserveAspectRatio (xMidYMid meet by default); element
/// opacity becomes a layer alpha. Paint servers: a fill or stroke of
/// url(#id) resolves to the referenced linearGradient or radialGradient
/// (Checks section 221) -- stops with offset clamping and monotone
/// enforcement, stop-color / stop-opacity resolved like any other
/// property, spreadMethod as the shader tile mode, gradientTransform
/// composed inside the object-bounding-box map, and template
/// inheritance along the href chain; an unresolvable reference paints
/// its fallback colour when one follows the url(), else nothing.
/// Not in v1: patterns, markers, dash arrays, text in svg, filters,
/// masks and clipping paths.
/// </summary>
public static class SvgPainter
{
    /// <summary>Inherited presentation state, resolved per element.</summary>
    private sealed record Style(
        string Fill, string Stroke, double StrokeWidth, string FillRule,
        string Color, string LineCap, string LineJoin, double MiterLimit);

    /// <summary>The size of the nearest SVG viewport in the user units
    /// in effect inside it -- the percentage basis for userSpaceOnUse
    /// gradient coordinates. Established by an &lt;svg&gt; element's
    /// viewBox when it has one; a viewBox-less root takes it from
    /// its nearest svg ancestor (AncestorViewportSize), falling
    /// back to the caller's rect, and a nested &lt;svg&gt; without
    /// a viewBox leaves the basis unchanged (measured against
    /// Chrome 158, Checks 221).</summary>
    private readonly record struct ViewportSize(double Width, double Height);

    private static readonly Style Initial = new("black", "none", 1, "nonzero", "black", "butt", "miter", 4);

    public static void Paint(SKCanvas canvas, BrowserDocument.Node svg, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, SKRect viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0) return;
        var rootStyle = Resolve(svg, styles, Initial);
        var restore = canvas.Save();
        try
        {
            if (OpacityOf(svg, styles) is { } opacity && opacity < 1)
            {
                canvas.RestoreToCount(restore);
                restore = canvas.SaveLayer(new SKPaint { Color = new SKColor(255, 255, 255, (byte)Math.Round(opacity * 255)) });
            }
            canvas.ClipRect(viewport);
            canvas.Translate(viewport.Left, viewport.Top);
            ApplyViewBox(canvas, svg, viewport.Width, viewport.Height);
            var rootSize = ViewBoxSize(svg) ?? AncestorViewportSize(svg) ?? new ViewportSize(viewport.Width, viewport.Height);
            PaintChildren(canvas, svg, document, styles, rootStyle, depth: 0, rootSize);
        }
        finally { canvas.RestoreToCount(restore); }
    }

    private static void PaintChildren(SKCanvas canvas, BrowserDocument.Node parent, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, Style inherited, int depth, ViewportSize vp)
    {
        foreach (var child in parent.Children)
            PaintElement(canvas, child, document, styles, inherited, depth, vp);
    }

    private static void PaintElement(SKCanvas canvas, BrowserDocument.Node node, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, Style inherited, int depth, ViewportSize vp)
    {
        if (node.Kind != BrowserNodeKind.Element || depth > 64) return;
        var name = node.Name?.ToLowerInvariant() ?? "";
        if (name is "defs" or "title" or "desc" or "metadata" or "style" or "script") return;
        if (styles.TryGetValue(node.Id, out var computed))
        {
            if (computed.Get("display") == "none") return;
            if (computed.Get("visibility") is "hidden" or "collapse") return;
        }
        var style = Resolve(node, styles, inherited);
        var save = canvas.Save();
        try
        {
            if (OpacityOf(node, styles) is { } opacity && opacity < 1)
            {
                canvas.RestoreToCount(save);
                save = canvas.SaveLayer(new SKPaint { Color = new SKColor(255, 255, 255, (byte)Math.Round(opacity * 255)) });
            }
            if (node.GetAttribute("transform") is { Length: > 0 } transform)
                canvas.Concat(ParseTransform(transform));

            switch (name)
            {
                case "svg":
                {
                    var x = Num(node, "x"); var y = Num(node, "y");
                    var w = Num(node, "width", double.NaN); var h = Num(node, "height", double.NaN);
                    canvas.Save();
                    canvas.Translate((float)x, (float)y);
                    if (!double.IsNaN(w) && !double.IsNaN(h) && w > 0 && h > 0)
                        ApplyViewBox(canvas, node, w, h);
                    PaintChildren(canvas, node, document, styles, style, depth + 1, ViewBoxSize(node) ?? vp);
                    canvas.Restore();
                    break;
                }
                case "g" or "a" or "switch":
                    PaintChildren(canvas, node, document, styles, style, depth + 1, vp);
                    break;
                case "use":
                {
                    var href = node.GetAttribute("href") ?? node.GetAttribute("xlink:href");
                    if (href is { Length: > 1 } && href[0] == '#' && document.GetElementById(href[1..]) is { } target)
                    {
                        canvas.Save();
                        canvas.Translate((float)Num(node, "x"), (float)Num(node, "y"));
                        PaintElement(canvas, target, document, styles, style, depth + 1, vp);
                        canvas.Restore();
                    }
                    break;
                }
                case "path":
                    if (node.GetAttribute("d") is { Length: > 0 } d)
                    {
                        using var path = SvgPath.Parse(d);
                        Draw(canvas, path, style, document, styles, vp);
                    }
                    break;
                case "rect":
                {
                    var w = Num(node, "width"); var h = Num(node, "height");
                    if (w > 0 && h > 0)
                    {
                        var rect = new SKRect((float)Num(node, "x"), (float)Num(node, "y"), (float)(Num(node, "x") + w), (float)(Num(node, "y") + h));
                        var rx = Num(node, "rx", Num(node, "ry")); var ry = Num(node, "ry", Num(node, "rx"));
                        using var path = new SKPath();
                        if (rx > 0 || ry > 0) path.AddRoundRect(rect, (float)rx, (float)ry);
                        else path.AddRect(rect);
                        Draw(canvas, path, style, document, styles, vp);
                    }
                    break;
                }
                case "circle":
                {
                    var r = Num(node, "r");
                    if (r > 0)
                    {
                        using var path = new SKPath();
                        path.AddCircle((float)Num(node, "cx"), (float)Num(node, "cy"), (float)r);
                        Draw(canvas, path, style, document, styles, vp);
                    }
                    break;
                }
                case "ellipse":
                {
                    var rx = Num(node, "rx"); var ry = Num(node, "ry");
                    if (rx > 0 && ry > 0)
                    {
                        var cx = Num(node, "cx"); var cy = Num(node, "cy");
                        using var path = new SKPath();
                        path.AddOval(new SKRect((float)(cx - rx), (float)(cy - ry), (float)(cx + rx), (float)(cy + ry)));
                        Draw(canvas, path, style, document, styles, vp);
                    }
                    break;
                }
                case "line":
                {
                    using var path = new SKPath();
                    path.MoveTo((float)Num(node, "x1"), (float)Num(node, "y1"));
                    path.LineTo((float)Num(node, "x2"), (float)Num(node, "y2"));
                    Draw(canvas, path, style, document, styles, vp);
                    break;
                }
                case "polyline" or "polygon":
                {
                    if (node.GetAttribute("points") is { Length: > 0 } points)
                    {
                        var numbers = ParseNumbers(points);
                        using var path = new SKPath();
                        for (var i = 0; i + 1 < numbers.Count; i += 2)
                        {
                            if (i == 0) path.MoveTo((float)numbers[i], (float)numbers[i + 1]);
                            else path.LineTo((float)numbers[i], (float)numbers[i + 1]);
                        }
                        if (name == "polygon") path.Close();
                        Draw(canvas, path, style, document, styles, vp);
                    }
                    break;
                }
                default:
                    // Unknown container-ish elements still show their children.
                    if (node.Children.Count > 0) PaintChildren(canvas, node, document, styles, style, depth + 1, vp);
                    break;
            }
        }
        finally { canvas.RestoreToCount(save); }
    }

    private static void Draw(SKCanvas canvas, SKPath path, Style style, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, ViewportSize vp)
    {
        if (MakePaint(style.Fill, style.Color, SKPaintStyle.Fill, path, document, styles, vp) is { } fillPaint)
        {
            path.FillType = style.FillRule == "evenodd" ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
            using (fillPaint) canvas.DrawPath(path, fillPaint);
        }
        if (MakePaint(style.Stroke, style.Color, SKPaintStyle.Stroke, path, document, styles, vp) is { } strokePaint)
        {
            strokePaint.StrokeWidth = (float)style.StrokeWidth;
            strokePaint.StrokeCap = style.LineCap switch { "round" => SKStrokeCap.Round, "square" => SKStrokeCap.Square, _ => SKStrokeCap.Butt };
            strokePaint.StrokeJoin = style.LineJoin switch { "round" => SKStrokeJoin.Round, "bevel" => SKStrokeJoin.Bevel, _ => SKStrokeJoin.Miter };
            strokePaint.StrokeMiter = (float)style.MiterLimit;
            using (strokePaint) canvas.DrawPath(path, strokePaint);
        }
    }

    /// <summary>Builds the paint for one fill or stroke value: a solid
    /// colour, or -- for a url(#id) reference -- the referenced
    /// gradient's shader; a reference that resolves to no gradient
    /// paints the fallback colour written after the url(), if any,
    /// and nothing otherwise.</summary>
    private static SKPaint? MakePaint(string value, string color, SKPaintStyle kind, SKPath path,
        BrowserDocument document, IReadOnlyDictionary<string, ComputedStyle> styles, ViewportSize vp)
    {
        var (isUrl, id, fallback) = ParseUrlPaint(value);
        if (isUrl)
        {
            if (id is not null && BuildGradientShader(id, path, document, styles, vp) is { } shader)
                return new SKPaint { IsAntialias = true, Style = kind, Shader = shader };
            if (fallback is not null && ResolvePaintValue(fallback, color) is { } fallbackColor)
                return new SKPaint { IsAntialias = true, Style = kind, Color = fallbackColor };
            return null;
        }
        if (ResolvePaintValue(value, color) is { } solid)
            return new SKPaint { IsAntialias = true, Style = kind, Color = solid };
        return null;
    }

    /// <summary>Splits a paint value of the form url(...) [fallback]:
    /// the fragment id inside the url (null for a non-fragment
    /// reference) and the token after the closing parenthesis.</summary>
    private static (bool IsUrl, string? Id, string? Fallback) ParseUrlPaint(string value)
    {
        var text = value.Trim();
        if (!text.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) return (false, null, null);
        var close = text.IndexOf(')');
        if (close < 0) return (true, null, null);
        var inner = text[4..close].Trim().Trim('"', '\'').Trim();
        var rest = text[(close + 1)..].Trim();
        return (true, inner.StartsWith('#') ? inner[1..] : null, rest.Length > 0 ? rest : null);
    }

    private static SKColor? ResolvePaintValue(string value, string color)
    {
        if (value is "none" or "transparent") return null;
        // CSS keywords are case-insensitive: GOV.UK's logotype writes
        // fill="currentcolor" (lowercase), which the camelCase-only
        // compare missed, so every path inheriting that fill was
        // skipped and the crown never painted (render-fixes batch 2,
        // cluster H3).
        var raw = string.Equals(value, "currentColor", StringComparison.OrdinalIgnoreCase) ? color : value;
        if (CssColor.TryParse(raw, out var parsed))
            return ToSkColor(parsed, 1);
        return null;
    }

    private static SKColor ToSkColor(CssColor parsed, double alphaScale) => new(
        (byte)Math.Round(Math.Clamp(parsed.R, 0, 1) * 255),
        (byte)Math.Round(Math.Clamp(parsed.G, 0, 1) * 255),
        (byte)Math.Round(Math.Clamp(parsed.B, 0, 1) * 255),
        (byte)Math.Round(Math.Clamp(parsed.A * alphaScale, 0, 1) * 255));

    // ---- Gradients (Checks section 221) -------------------------------
    // The model, measured against Chrome 158 on the section's fixture
    // battery before the product code landed: the shader's points live
    // in GRADIENT space (object-bounding-box fractions, or userSpaceOnUse
    // user units with percentages resolved against the nearest viewBox
    // viewport) and the shader's local matrix carries the whole
    // gradient-to-user map -- for objectBoundingBox that is the bbox map
    // composed OUTSIDE gradientTransform (gradientTransform applies to
    // gradient-space points first), so the ramp parameter is evaluated
    // in gradient space: a diagonal axis on a non-square box reads its
    // midpoint grey at the box's top-right corner, not the user-space
    // projection. The object bounding box is the path's tight bounds.

    /// <summary>A gradient element's template attributes after the
    /// href chain has been walked: the first element in the chain to
    /// specify each attribute wins, and StopSource is the first chain
    /// element carrying &lt;stop&gt; children.</summary>
    private sealed class GradientTemplate
    {
        public string? Units, Spread, Transform;
        public string? X1, Y1, X2, Y2;
        public string? Cx, Cy, R, Fx, Fy, Fr;
        public BrowserDocument.Node? StopSource;
    }

    private static SKShader? BuildGradientShader(string id, SKPath path, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, ViewportSize vp)
    {
        var node = document.GetElementById(id);
        if (node is null) return null;
        var name = node.Name ?? "";
        var isLinear = name.Equals("linearGradient", StringComparison.OrdinalIgnoreCase);
        var isRadial = name.Equals("radialGradient", StringComparison.OrdinalIgnoreCase);
        if (!isLinear && !isRadial) return null;
        var template = ResolveTemplate(node, document);
        if (template.StopSource is null) return null;
        var stops = CollectStops(template.StopSource, styles);
        if (stops is null) return null;
        return isLinear
            ? BuildLinearShader(template, stops, path, vp)
            : BuildRadialShader(template, stops, path, vp);
    }

    private static GradientTemplate ResolveTemplate(BrowserDocument.Node first, BrowserDocument document)
    {
        var template = new GradientTemplate();
        var seen = new HashSet<string>();
        BrowserDocument.Node? node = first;
        for (var depth = 0; node is not null && depth < 32; depth++)
        {
            if (!seen.Add(node.Id)) break;
            var name = node.Name ?? "";
            var isLinear = name.Equals("linearGradient", StringComparison.OrdinalIgnoreCase);
            var isRadial = name.Equals("radialGradient", StringComparison.OrdinalIgnoreCase);
            if (!isLinear && !isRadial) break;
            template.Units ??= node.GetAttribute("gradientUnits");
            template.Spread ??= node.GetAttribute("spreadMethod");
            template.Transform ??= node.GetAttribute("gradientTransform");
            if (isLinear)
            {
                template.X1 ??= node.GetAttribute("x1");
                template.Y1 ??= node.GetAttribute("y1");
                template.X2 ??= node.GetAttribute("x2");
                template.Y2 ??= node.GetAttribute("y2");
            }
            if (isRadial)
            {
                template.Cx ??= node.GetAttribute("cx");
                template.Cy ??= node.GetAttribute("cy");
                template.R ??= node.GetAttribute("r");
                template.Fx ??= node.GetAttribute("fx");
                template.Fy ??= node.GetAttribute("fy");
                template.Fr ??= node.GetAttribute("fr");
            }
            if (template.StopSource is null)
            {
                foreach (var child in node.Children)
                {
                    if (child.Kind == BrowserNodeKind.Element
                        && (child.Name?.Equals("stop", StringComparison.OrdinalIgnoreCase) ?? false))
                    {
                        template.StopSource = node;
                        break;
                    }
                }
            }
            var href = node.GetAttribute("href") ?? node.GetAttribute("xlink:href");
            node = href is { Length: > 1 } && href[0] == '#' ? document.GetElementById(href[1..]) : null;
        }
        return template;
    }

    /// <summary>The ramp: each stop's offset clamped to [0,1] and
    /// raised to at least its predecessor's (out-of-order stops pile
    /// into a hard edge, as do duplicates); stop-color and
    /// stop-opacity resolve computed style first, then the
    /// presentation attribute, then the initial value (black, 1).</summary>
    private static List<(float Offset, SKColor Color)>? CollectStops(
        BrowserDocument.Node source, IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        var stops = new List<(float Offset, SKColor Color)>();
        foreach (var child in source.Children)
        {
            if (child.Kind != BrowserNodeKind.Element) continue;
            if (!(child.Name?.Equals("stop", StringComparison.OrdinalIgnoreCase) ?? false)) continue;
            styles.TryGetValue(child.Id, out var computed);
            string? Pick(string property) => computed?.Get(property) ?? child.GetAttribute(property);
            var (rawOffset, offsetPercent) = ParseCoord(Pick("offset"), 0);
            var offset = Math.Clamp(offsetPercent ? rawOffset / 100 : rawOffset, 0, 1);
            if (stops.Count > 0 && offset < stops[^1].Offset) offset = stops[^1].Offset;
            var opacity = Math.Clamp(ParseNum(Pick("stop-opacity") ?? "", 1), 0, 1);
            var color = CssColor.TryParse(Pick("stop-color") ?? "black", out var parsed)
                ? ToSkColor(parsed, opacity)
                : new SKColor(0, 0, 0, (byte)Math.Round(opacity * 255));
            stops.Add(((float)offset, color));
        }
        return stops.Count > 0 ? stops : null;
    }

    private static SKShader? BuildLinearShader(GradientTemplate template,
        List<(float Offset, SKColor Color)> stops, SKPath path, ViewportSize vp)
    {
        double x1, y1, x2, y2;
        SKMatrix local;
        if (IsUserSpace(template))
        {
            x1 = Coord(template.X1, "0%", vp.Width); y1 = Coord(template.Y1, "0%", vp.Height);
            x2 = Coord(template.X2, "100%", vp.Width); y2 = Coord(template.Y2, "0%", vp.Height);
            local = GradientTransformOf(template);
        }
        else
        {
            var bbox = path.ComputeTightBounds();
            if (bbox.Width <= 0 || bbox.Height <= 0) return null;
            x1 = Fraction(template.X1, "0%"); y1 = Fraction(template.Y1, "0%");
            x2 = Fraction(template.X2, "100%"); y2 = Fraction(template.Y2, "0%");
            local = GradientTransformOf(template).PostConcat(BBoxMatrix(bbox));
        }
        // A zero-length axis paints the last stop's colour everywhere.
        if (x1 == x2 && y1 == y2) return SKShader.CreateColor(stops[^1].Color);
        return SKShader.CreateLinearGradient(
            new SKPoint((float)x1, (float)y1), new SKPoint((float)x2, (float)y2),
            stops.Select(s => s.Color).ToArray(), stops.Select(s => s.Offset).ToArray(),
            TileModeOf(template), local);
    }

    private static SKShader? BuildRadialShader(GradientTemplate template,
        List<(float Offset, SKColor Color)> stops, SKPath path, ViewportSize vp)
    {
        double cx, cy, r, fx, fy, fr;
        SKMatrix local;
        if (IsUserSpace(template))
        {
            cx = Coord(template.Cx, "50%", vp.Width); cy = Coord(template.Cy, "50%", vp.Height);
            r = CoordDiagonal(template.R, "50%", vp);
            fx = Coord(template.Fx ?? template.Cx, "50%", vp.Width); fy = Coord(template.Fy ?? template.Cy, "50%", vp.Height);
            fr = CoordDiagonal(template.Fr, "0", vp);
            local = GradientTransformOf(template);
        }
        else
        {
            var bbox = path.ComputeTightBounds();
            if (bbox.Width <= 0 || bbox.Height <= 0) return null;
            cx = Fraction(template.Cx, "50%"); cy = Fraction(template.Cy, "50%");
            r = Fraction(template.R, "50%");
            fx = Fraction(template.Fx ?? template.Cx, "50%"); fy = Fraction(template.Fy ?? template.Cy, "50%");
            fr = Fraction(template.Fr, "0");
            local = GradientTransformOf(template).PostConcat(BBoxMatrix(bbox));
        }
        if (r <= 0) return SKShader.CreateColor(stops[^1].Color);
        var colors = stops.Select(s => s.Color).ToArray();
        var positions = stops.Select(s => s.Offset).ToArray();
        var tile = TileModeOf(template);
        if (fx == cx && fy == cy && fr == 0)
            return SKShader.CreateRadialGradient(new SKPoint((float)cx, (float)cy), (float)r, colors, positions, tile, local);
        // The general SVG radial is a two-point conical gradient: the
        // ramp's circles grow from the focal circle (fx, fy, fr) to
        // the end circle (cx, cy, r).
        return SKShader.CreateTwoPointConicalGradient(
            new SKPoint((float)fx, (float)fy), (float)fr, new SKPoint((float)cx, (float)cy), (float)r,
            colors, positions, tile, local);
    }

    private static bool IsUserSpace(GradientTemplate template) =>
        string.Equals(template.Units, "userSpaceOnUse", StringComparison.OrdinalIgnoreCase);

    private static SKShaderTileMode TileModeOf(GradientTemplate template) =>
        template.Spread?.Trim().ToLowerInvariant() switch
        {
            "reflect" => SKShaderTileMode.Mirror,
            "repeat" => SKShaderTileMode.Repeat,
            _ => SKShaderTileMode.Clamp,
        };

    private static SKMatrix GradientTransformOf(GradientTemplate template) =>
        template.Transform is { Length: > 0 } raw ? ParseTransform(raw) : SKMatrix.Identity;

    /// <summary>The object-bounding-box map: the unit square onto the
    /// box. Composed outside the gradient transform (see the section
    /// note above): shaderLocal = gradientTransform.PostConcat(this)
    /// applies the gradient transform to gradient-space points first,
    /// then this map -- PostConcat's argument is the outer factor.</summary>
    private static SKMatrix BBoxMatrix(SKRect bbox) =>
        new(bbox.Width, 0, bbox.Left, 0, bbox.Height, bbox.Top, 0, 0, 1);

    /// <summary>Parses a gradient coordinate: a plain number or a
    /// percentage (returned as the number before the % sign).</summary>
    private static (double Value, bool Percent) ParseCoord(string? raw, double fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (fallback, false);
        var text = raw.Trim();
        if (text.EndsWith('%')) return (ParseNum(text[..^1], fallback), true);
        return (ParseNum(text, fallback), false);
    }

    /// <summary>An objectBoundingBox coordinate as a fraction of the
    /// box: percentages divide by 100, plain numbers stand.</summary>
    private static double Fraction(string? raw, string fallbackRaw)
    {
        var (value, percent) = ParseCoord(raw ?? fallbackRaw, 0);
        return percent ? value / 100 : value;
    }

    /// <summary>A userSpaceOnUse coordinate in user units: percentages
    /// resolve against the given viewport extent.</summary>
    private static double Coord(string? raw, string fallbackRaw, double basis)
    {
        var (value, percent) = ParseCoord(raw ?? fallbackRaw, 0);
        return percent ? value / 100 * basis : value;
    }

    /// <summary>A userSpaceOnUse radius: percentages resolve against
    /// the viewport's normalized diagonal, per the specification.</summary>
    private static double CoordDiagonal(string? raw, string fallbackRaw, ViewportSize vp)
    {
        var (value, percent) = ParseCoord(raw ?? fallbackRaw, 0);
        return percent ? value / 100 * Math.Sqrt(vp.Width * vp.Width + vp.Height * vp.Height) / Math.Sqrt(2) : value;
    }

    /// <summary>The viewport basis a viewBox-less svg root inherits:
    /// the nearest svg ancestor's viewBox extent, or its width /
    /// height attributes when it has no viewBox (its user space is
    /// the space this svg's content is painted in). The page painter
    /// paints a nested svg both as a subtree member and as its own
    /// root; the two paints must agree on the basis, and Chrome
    /// resolves it from the ancestor (Checks 221, fixture a20).</summary>
    private static ViewportSize? AncestorViewportSize(BrowserDocument.Node svg)
    {
        for (var node = svg.Parent; node is not null; node = node.Parent)
        {
            if (node.Kind != BrowserNodeKind.Element) continue;
            if (!(node.Name?.Equals("svg", StringComparison.OrdinalIgnoreCase) ?? false)) continue;
            if (ViewBoxSize(node) is { } viewBox) return viewBox;
            var w = Num(node, "width", double.NaN); var h = Num(node, "height", double.NaN);
            if (!double.IsNaN(w) && !double.IsNaN(h) && w > 0 && h > 0) return new ViewportSize(w, h);
        }
        return null;
    }

    /// <summary>The viewBox extent of an &lt;svg&gt; element, when it
    /// carries a valid one -- the viewport-size basis inside it.</summary>
    private static ViewportSize? ViewBoxSize(BrowserDocument.Node svg)
    {
        var viewBox = svg.GetAttribute("viewBox") is { Length: > 0 } raw ? ParseNumbers(raw) : null;
        if (viewBox is null || viewBox.Count < 4 || viewBox[2] <= 0 || viewBox[3] <= 0) return null;
        return new ViewportSize(viewBox[2], viewBox[3]);
    }

    private static Style Resolve(BrowserDocument.Node node, IReadOnlyDictionary<string, ComputedStyle> styles, Style inherited)
    {
        styles.TryGetValue(node.Id, out var computed);
        string Pick(string property, string? attribute, string fallback) =>
            computed?.Get(property) ?? (attribute is null ? null : node.GetAttribute(attribute)) ?? fallback;
        return new Style(
            Fill: Pick("fill", "fill", inherited.Fill),
            Stroke: Pick("stroke", "stroke", inherited.Stroke),
            StrokeWidth: ParseNum(Pick("stroke-width", "stroke-width", inherited.StrokeWidth.ToString(CultureInfo.InvariantCulture)), inherited.StrokeWidth),
            FillRule: Pick("fill-rule", "fill-rule", inherited.FillRule),
            Color: computed?.Get("color") ?? inherited.Color,
            LineCap: Pick("stroke-linecap", "stroke-linecap", inherited.LineCap),
            LineJoin: Pick("stroke-linejoin", "stroke-linejoin", inherited.LineJoin),
            MiterLimit: ParseNum(Pick("stroke-miterlimit", "stroke-miterlimit", inherited.MiterLimit.ToString(CultureInfo.InvariantCulture)), inherited.MiterLimit));
    }

    private static double? OpacityOf(BrowserDocument.Node node, IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        var raw = styles.TryGetValue(node.Id, out var computed) ? computed.Get("opacity") ?? node.GetAttribute("opacity") : node.GetAttribute("opacity");
        return raw is null ? null : ParseNum(raw, 1);
    }

    private static void ApplyViewBox(SKCanvas canvas, BrowserDocument.Node svg, double viewportWidth, double viewportHeight)
    {
        var viewBox = svg.GetAttribute("viewBox") is { Length: > 0 } raw ? ParseNumbers(raw) : null;
        if (viewBox is null || viewBox.Count < 4 || viewBox[2] <= 0 || viewBox[3] <= 0) return;
        var (minX, minY, vbW, vbH) = (viewBox[0], viewBox[1], viewBox[2], viewBox[3]);
        var align = "xMidYMid";
        var meet = true;
        if (svg.GetAttribute("preserveAspectRatio") is { Length: > 0 } par)
        {
            var parts = par.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0) align = parts[0];
            if (parts.Length > 1) meet = parts[1] != "slice";
        }
        if (align == "none")
        {
            canvas.Scale((float)(viewportWidth / vbW), (float)(viewportHeight / vbH));
            canvas.Translate((float)-minX, (float)-minY);
            return;
        }
        var scale = meet ? Math.Min(viewportWidth / vbW, viewportHeight / vbH) : Math.Max(viewportWidth / vbW, viewportHeight / vbH);
        var extraX = viewportWidth - vbW * scale;
        var extraY = viewportHeight - vbH * scale;
        var alignX = align.Contains("xMid") ? extraX / 2 : align.Contains("xMax") ? extraX : 0;
        var alignY = align.Contains("YMid") ? extraY / 2 : align.Contains("YMax") ? extraY : 0;
        canvas.Translate((float)alignX, (float)alignY);
        canvas.Scale((float)scale, (float)scale);
        canvas.Translate((float)-minX, (float)-minY);
    }

    /// <summary>Parses an SVG transform list into one matrix. List items
    /// nest: the first item is the outermost transform (it applies last
    /// to points), per the SVG specification — so each new item wraps
    /// the accumulated matrix rather than appending to it. (Measured:
    /// SKMatrix.PostConcat applies the accumulated matrix first, so
    /// appending composes the list backwards.)</summary>
    public static SKMatrix ParseTransform(string source)
    {
        var result = SKMatrix.Identity;
        var i = 0;
        while (i < source.Length)
        {
            while (i < source.Length && (char.IsWhiteSpace(source[i]) || source[i] == ',')) i++;
            if (i >= source.Length) break;
            var nameStart = i;
            while (i < source.Length && char.IsLetter(source[i])) i++;
            var name = source[nameStart..i];
            while (i < source.Length && char.IsWhiteSpace(source[i])) i++;
            if (i >= source.Length || source[i] != '(') break;
            var close = source.IndexOf(')', i);
            if (close < 0) break;
            var args = ParseNumbers(source[(i + 1)..close]);
            i = close + 1;
            var next = name switch
            {
                "matrix" when args.Count >= 6 => new SKMatrix((float)args[0], (float)args[2], (float)args[4], (float)args[1], (float)args[3], (float)args[5], 0, 0, 1),
                "translate" => SKMatrix.CreateTranslation((float)args[0], (float)(args.Count > 1 ? args[1] : 0)),
                "scale" => SKMatrix.CreateScale((float)args[0], (float)(args.Count > 1 ? args[1] : args[0])),
                "rotate" when args.Count >= 3 => SKMatrix.CreateRotationDegrees((float)args[0], (float)args[1], (float)args[2]),
                "rotate" => SKMatrix.CreateRotationDegrees((float)args[0]),
                "skewX" => SKMatrix.CreateSkew((float)Math.Tan(args[0] * Math.PI / 180), 0),
                "skewY" => SKMatrix.CreateSkew(0, (float)Math.Tan(args[0] * Math.PI / 180)),
                _ => SKMatrix.Identity,
            };
            result = next.PostConcat(result);
        }
        return result;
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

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
/// opacity becomes a layer alpha. Not in v1: gradients/patterns, markers,
/// dash arrays, text in svg, filters, masks and clipping paths.
/// </summary>
public static class SvgPainter
{
    /// <summary>Inherited presentation state, resolved per element.</summary>
    private sealed record Style(
        string Fill, string Stroke, double StrokeWidth, string FillRule,
        string Color, string LineCap, string LineJoin, double MiterLimit);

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
            PaintChildren(canvas, svg, document, styles, rootStyle, depth: 0);
        }
        finally { canvas.RestoreToCount(restore); }
    }

    private static void PaintChildren(SKCanvas canvas, BrowserDocument.Node parent, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, Style inherited, int depth)
    {
        foreach (var child in parent.Children)
            PaintElement(canvas, child, document, styles, inherited, depth);
    }

    private static void PaintElement(SKCanvas canvas, BrowserDocument.Node node, BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles, Style inherited, int depth)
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
                    PaintChildren(canvas, node, document, styles, style, depth + 1);
                    canvas.Restore();
                    break;
                }
                case "g" or "a" or "switch":
                    PaintChildren(canvas, node, document, styles, style, depth + 1);
                    break;
                case "use":
                {
                    var href = node.GetAttribute("href") ?? node.GetAttribute("xlink:href");
                    if (href is { Length: > 1 } && href[0] == '#' && document.GetElementById(href[1..]) is { } target)
                    {
                        canvas.Save();
                        canvas.Translate((float)Num(node, "x"), (float)Num(node, "y"));
                        PaintElement(canvas, target, document, styles, style, depth + 1);
                        canvas.Restore();
                    }
                    break;
                }
                case "path":
                    if (node.GetAttribute("d") is { Length: > 0 } d)
                    {
                        using var path = SvgPath.Parse(d);
                        Draw(canvas, path, style);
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
                        Draw(canvas, path, style);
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
                        Draw(canvas, path, style);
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
                        Draw(canvas, path, style);
                    }
                    break;
                }
                case "line":
                {
                    using var path = new SKPath();
                    path.MoveTo((float)Num(node, "x1"), (float)Num(node, "y1"));
                    path.LineTo((float)Num(node, "x2"), (float)Num(node, "y2"));
                    Draw(canvas, path, style);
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
                        Draw(canvas, path, style);
                    }
                    break;
                }
                default:
                    // Unknown container-ish elements still show their children.
                    if (node.Children.Count > 0) PaintChildren(canvas, node, document, styles, style, depth + 1);
                    break;
            }
        }
        finally { canvas.RestoreToCount(save); }
    }

    private static void Draw(SKCanvas canvas, SKPath path, Style style)
    {
        if (ResolvePaintValue(style.Fill, style.Color) is { } fill)
        {
            path.FillType = style.FillRule == "evenodd" ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
            using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = fill };
            canvas.DrawPath(path, paint);
        }
        if (ResolvePaintValue(style.Stroke, style.Color) is { } stroke)
        {
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                Color = stroke,
                StrokeWidth = (float)style.StrokeWidth,
                StrokeCap = style.LineCap switch { "round" => SKStrokeCap.Round, "square" => SKStrokeCap.Square, _ => SKStrokeCap.Butt },
                StrokeJoin = style.LineJoin switch { "round" => SKStrokeJoin.Round, "bevel" => SKStrokeJoin.Bevel, _ => SKStrokeJoin.Miter },
                StrokeMiter = (float)style.MiterLimit,
            };
            canvas.DrawPath(path, paint);
        }
    }

    private static SKColor? ResolvePaintValue(string value, string color)
    {
        if (value is "none" or "transparent") return null;
        var raw = value == "currentColor" ? color : value;
        if (CssColor.TryParse(raw, out var parsed))
            return new SKColor(
                (byte)Math.Round(Math.Clamp(parsed.R, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(parsed.G, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(parsed.B, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(parsed.A, 0, 1) * 255));
        return null;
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

using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// Paints a LayoutResult to a PNG: box fragments get their computed background and
/// border, text fragments are drawn with the platform typeface at their measured
/// size, in paint order. This is the v1 painter — no images, no shadows, uniform
/// border width from the top edge.
/// </summary>
public static class FragmentPainter
{
    public static byte[] RenderPng(LayoutResult layout, IReadOnlyDictionary<string, ComputedStyle> styles, double width, string? fontFamily = null, Func<string, SKImage?>? images = null, SKColor? background = null, double minHeight = 0, IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots = null, BrowserDocument? document = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(styles);
        int w = Math.Max(1, (int)Math.Ceiling(width));
        int h = Math.Max(1, (int)Math.Ceiling(Math.Max(layout.ContentHeight, minHeight)));
        using var bitmap = new SKBitmap(w, h);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(background ?? SKColors.White);
        Paint(canvas, layout, styles, fontFamily, images, null, svgRoots, document);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Paints the fragments onto any canvas (a live view surface, or a
    /// bitmap for export). The caller owns clearing and scaling.</summary>
    /// <param name="images">Optional decoded-image lookup by source node id; a
    /// box fragment with an image draws it into its content box (object-fit: fill).</param>
    /// <param name="svgRoots">Optional inline-svg lookup by source node id; a box
    /// fragment whose node is an &lt;svg&gt; element gets its subtree painted into
    /// its content box by SvgPainter (needs the owning document for use-by-id).</param>
    public static void Paint(SKCanvas canvas, LayoutResult layout, IReadOnlyDictionary<string, ComputedStyle> styles, string? fontFamily = null, Func<string, SKImage?>? images = null, SKColor? background = null, IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots = null, BrowserDocument? document = null)
    {
        if (background is { } pageBackground) canvas.Clear(pageBackground);
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(styles);
        using var fill = new SKPaint { IsAntialias = true };
        using var textPaint = new SKPaint { IsAntialias = true };

        foreach (var fragment in layout.Fragments)
        {
            var style = fragment.SourceNodeId is { } id && styles.TryGetValue(id, out var s) ? s : null;
            var rect = fragment.BorderBox;
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            var skRect = new SKRect((float)rect.X, (float)rect.Y, (float)(rect.X + rect.Width), (float)(rect.Y + rect.Height));
            if (fragment.Text is null)
            {
                if (ParseColor(style?.Get("background-color")) is { } bg && bg.Alpha > 0)
                {
                    fill.Color = bg;
                    canvas.DrawRect(skRect, fill);
                }
                double borderWidth = BorderWidth(style);
                if (fragment.SourceNodeId is { } imageNodeId && images?.Invoke(imageNodeId) is { } image)
                {
                    var content = fragment.ContentBox;
                    canvas.DrawImage(image, new SKRect((float)content.X, (float)content.Y, (float)(content.X + content.Width), (float)(content.Y + content.Height)));
                }
                if (fragment.SourceNodeId is { } svgNodeId && document is not null
                    && svgRoots is not null && svgRoots.TryGetValue(svgNodeId, out var svgNode))
                {
                    var content = fragment.ContentBox;
                    SvgPainter.Paint(canvas, svgNode, document, styles,
                        new SKRect((float)content.X, (float)content.Y, (float)(content.X + content.Width), (float)(content.Y + content.Height)));
                }
                if (borderWidth > 0 && ParseColor(style?.Get("border-color")) is { } bc && bc.Alpha > 0)
                {
                    using var borderPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)borderWidth, Color = bc };
                    canvas.DrawRect(skRect, borderPaint);
                }
            }
            else
            {
                double fontSize = fragment.FontSize > 0 ? fragment.FontSize : FontSizeOf(style);
                // The fragment carries the face it was measured with; the
                // painter resolves it through the same FontResolver and
                // draws the shaped glyphs per fallback segment, so what was
                // measured is exactly what lands on the canvas — including
                // Arabic joining forms and CJK fallback faces.
                var face = new FontFace(fragment.FontFamily ?? fontFamily, fragment.FontWeight, fragment.FontItalic);
                var typeface = FontResolver.Resolve(face);
                using var font = new SKFont(typeface, (float)fontSize);
                textPaint.Color = ParseColor(fragment.Color) ?? ParseColor(style?.Get("color")) ?? SKColors.Black;
                var metrics = font.Metrics;
                double lineHeight = metrics.Descent - metrics.Ascent;
                double baselineY = rect.Y + (lineHeight > 0 ? rect.Height * (-metrics.Ascent / lineHeight) : -metrics.Ascent);
                // Draw per fallback segment with the segment's own typeface
                // (CJK text paints in its fallback face, not as .notdef
                // boxes), advancing by the HarfBuzz-shaped width the
                // measurer used. Known v1 limit: the canvas text path does
                // not shape joining scripts, so Arabic paints in isolated
                // forms even though its measured advances are shaped.
                double advance = 0;
                foreach (var segment in FontFallback.SegmentText(fragment.Text, face))
                {
                    using var segmentFont = new SKFont(segment.Typeface, (float)fontSize);
                    canvas.DrawText(segment.Text, (float)(rect.X + advance), (float)baselineY, SKTextAlign.Left, segmentFont, textPaint);
                    advance += FontFallback.Shape(segment.Text, segment.Typeface, (float)fontSize).Width;
                }
            }
        }
    }

    private static SKColor? ParseColor(string? raw)
    {
        if (raw is null) return null;
        try
        {
            var color = CssColor.Parse(raw);
            return new SKColor(
                (byte)Math.Round(Math.Clamp(color.R, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(color.G, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(color.B, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(color.A, 0, 1) * 255));
        }
        catch (FormatException) { return null; }
    }

    private static double BorderWidth(ComputedStyle? style)
    {
        var raw = style?.Get("border-width");
        if (raw is null) return 0;
        try
        {
            var edges = CssShorthand.ParseEdges(raw);
            return edges.Top.Resolve(new CssLengthContext(16, 16, null, 0, 0)) ?? 0;
        }
        catch (FormatException) { return 0; }
    }

    private static double FontSizeOf(ComputedStyle? style)
    {
        var raw = style?.Get("font-size");
        if (raw is null) return 16;
        try { return CssLength.Parse(raw).Resolve(new CssLengthContext(16, 16, 16, 0, 0)) ?? 16; }
        catch (FormatException) { return 16; }
    }
}

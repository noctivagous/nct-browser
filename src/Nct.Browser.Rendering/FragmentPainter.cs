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
    public static byte[] RenderPng(LayoutResult layout, IReadOnlyDictionary<string, ComputedStyle> styles, double width, string fontFamily = "Arial", Func<string, SKImage?>? images = null, SKColor? background = null, double minHeight = 0)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(styles);
        int w = Math.Max(1, (int)Math.Ceiling(width));
        int h = Math.Max(1, (int)Math.Ceiling(Math.Max(layout.ContentHeight, minHeight)));
        using var bitmap = new SKBitmap(w, h);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(background ?? SKColors.White);
        Paint(canvas, layout, styles, fontFamily, images);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Paints the fragments onto any canvas (a live view surface, or a
    /// bitmap for export). The caller owns clearing and scaling.</summary>
    /// <param name="images">Optional decoded-image lookup by source node id; a
    /// box fragment with an image draws it into its content box (object-fit: fill).</param>
    public static void Paint(SKCanvas canvas, LayoutResult layout, IReadOnlyDictionary<string, ComputedStyle> styles, string fontFamily = "Arial", Func<string, SKImage?>? images = null, SKColor? background = null)
    {
        if (background is { } pageBackground) canvas.Clear(pageBackground);
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(styles);
        using var typeface = SKFontManager.Default.MatchFamily(fontFamily) ?? SKTypeface.Default;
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
                if (borderWidth > 0 && ParseColor(style?.Get("border-color")) is { } bc && bc.Alpha > 0)
                {
                    using var borderPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)borderWidth, Color = bc };
                    canvas.DrawRect(skRect, borderPaint);
                }
            }
            else
            {
                double fontSize = fragment.FontSize > 0 ? fragment.FontSize : FontSizeOf(style);
                using var font = new SKFont(typeface, (float)fontSize);
                textPaint.Color = ParseColor(fragment.Color) ?? ParseColor(style?.Get("color")) ?? SKColors.Black;
                var metrics = font.Metrics;
                double lineHeight = metrics.Descent - metrics.Ascent;
                double baselineY = rect.Y + (lineHeight > 0 ? rect.Height * (-metrics.Ascent / lineHeight) : -metrics.Ascent);
                canvas.DrawText(fragment.Text, (float)rect.X, (float)baselineY, SKTextAlign.Left, font, textPaint);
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

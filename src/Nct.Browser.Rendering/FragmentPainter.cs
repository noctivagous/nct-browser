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
                // paints the measurer's shaped glyph runs per fallback
                // segment (see PaintShapedRun), so what was measured is
                // what lands on the canvas. Arabic glyphs take their
                // shaped (joined) forms, but words remain in logical
                // order until bidi reordering lands.
                var face = new FontFace(fragment.FontFamily ?? fontFamily, fragment.FontWeight, fragment.FontItalic);
                var typeface = FontResolver.Resolve(face);
                using var font = new SKFont(typeface, (float)fontSize);
                textPaint.Color = ParseColor(fragment.Color) ?? ParseColor(style?.Get("color")) ?? SKColors.Black;
                var metrics = font.Metrics;
                double lineHeight = metrics.Descent - metrics.Ascent;
                double baselineY = rect.Y + (lineHeight > 0 ? rect.Height * (-metrics.Ascent / lineHeight) : -metrics.Ascent);
                // Paint per fallback segment from the SAME shaped result
                // the measurer used: glyph IDs, glyph origins (advances
                // and offsets, kerning included) and the segment's own
                // typeface. Before this, the painter re-shaped through
                // the canvas text path, whose advances differ from the
                // shaper's on kern pairs and ligatures (see the compare
                // README's Fonts entry for the measured deltas).
                // GlyphOffsetX: for an RTL word the trailing space sits at
                // the fragment's left edge (it follows the word logically,
                // precedes it visually), so the glyphs start that far in.
                double advance = fragment.GlyphOffsetX;
                foreach (var segment in FontFallback.SegmentText(fragment.Text, face))
                {
                    var shaped = FontFallback.Shape(segment.Text, segment.Typeface, (float)fontSize);
                    PaintShapedRun(canvas, shaped, segment.Text, segment.Typeface, fontSize, rect.X + advance, baselineY, textPaint);
                    advance += shaped.Width;
                }
            }
        }
    }

    /// <summary>Paints one shaped segment as a positioned glyph run: the
    /// shaper's glyph IDs at the shaper's glyph origins, in the segment's
    /// typeface — the same glyphs, advances and offsets used for
    /// measurement. A segment whose glyph IDs exceed the blob's 16-bit
    /// glyph space falls back to the canvas text path for that segment
    /// only.</summary>
    private static void PaintShapedRun(SKCanvas canvas, SkiaSharp.HarfBuzz.SKShaper.Result shaped, string text, SKTypeface typeface, double fontSize, double x, double baselineY, SKPaint paint)
    {
        var glyphs = shaped.Codepoints;
        var points = shaped.Points;
        if (glyphs.Length == 0 || glyphs.Length != points.Length || glyphs.Any(g => g > ushort.MaxValue))
        {
            using var fallbackFont = new SKFont(typeface, (float)fontSize);
            canvas.DrawText(text, (float)x, (float)baselineY, SKTextAlign.Left, fallbackFont, paint);
            return;
        }
        using var font = new SKFont(typeface, (float)fontSize);
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(font, glyphs.Length, null);
        for (int i = 0; i < glyphs.Length; i++)
        {
            run.Glyphs[i] = (ushort)glyphs[i];
            run.Positions[i] = points[i];
        }
        using var blob = builder.Build();
        if (blob is not null) canvas.DrawText(blob, (float)x, (float)baselineY, paint);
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

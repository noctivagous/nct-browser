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
    public static byte[] RenderPng(LayoutResult layout, IReadOnlyDictionary<string, ComputedStyle> styles, double width, string? fontFamily = null, Func<string, SKImage?>? images = null, SKColor? background = null, double minHeight = 0, IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots = null, BrowserDocument? document = null, Func<string, ControlPaintInfo?>? controls = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(styles);
        int w = Math.Max(1, (int)Math.Ceiling(width));
        int h = Math.Max(1, (int)Math.Ceiling(Math.Max(layout.ContentHeight, minHeight)));
        using var bitmap = new SKBitmap(w, h);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(background ?? SKColors.White);
        Paint(canvas, layout, styles, fontFamily, images, null, svgRoots, document, controls);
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
    public static void Paint(SKCanvas canvas, LayoutResult layout, IReadOnlyDictionary<string, ComputedStyle> styles, string? fontFamily = null, Func<string, SKImage?>? images = null, SKColor? background = null, IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots = null, BrowserDocument? document = null, Func<string, ControlPaintInfo?>? controls = null)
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
                // Form controls: the background and border above are the
                // control's chrome (from the UA sheet); the host's
                // control state paints the content — value or label,
                // placeholder, caret, focus ring.
                if (fragment.SourceNodeId is { } controlNodeId && controls?.Invoke(controlNodeId) is { } controlInfo)
                    PaintControl(canvas, fragment, controlInfo);
            }
            else
            {
                double fontSize = fragment.FontSize > 0 ? fragment.FontSize : FontSizeOf(style);
                // The fragment carries the face it was measured with; the
                // painter resolves it through the same FontResolver and
                // paints the measurer's shaped glyph runs per fallback
                // segment (see PaintShapedRun), so what was measured is
                // what lands on the canvas. Arabic glyphs take their
                // shaped (joined) forms; each line's words were placed
                // in visual order by layout (bidi), and each fragment
                // knows where its glyphs start within its box.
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

    /// <summary>Paints shaped text at a point, segment by segment through
    /// the same fallback + shaping path the measurer uses.</summary>
    private static void PaintShapedText(SKCanvas canvas, string text, FontFace face, double fontSize, double x, double baselineY, SKPaint paint)
    {
        double advance = 0;
        foreach (var segment in FontFallback.SegmentText(text, face))
        {
            var shaped = FontFallback.Shape(segment.Text, segment.Typeface, (float)fontSize);
            PaintShapedRun(canvas, shaped, segment.Text, segment.Typeface, fontSize, x + advance, baselineY, paint);
            advance += shaped.Width;
        }
    }

    private static double MeasureShapedWidth(string text, FontFace face, double fontSize)
    {
        double width = 0;
        foreach (var segment in FontFallback.SegmentText(text, face))
            width += FontFallback.Shape(segment.Text, segment.Typeface, (float)fontSize).Width;
        return width;
    }

    /// <summary>Paints a form control's content into its laid-out box:
    /// a text input's value (or its placeholder, grayed) clipped to the
    /// content box, with the caret when focused; a button's label,
    /// centred. A focused control gets an accent ring inside its border.</summary>
    private static void PaintControl(SKCanvas canvas, Fragment fragment, ControlPaintInfo info)
    {
        var content = fragment.ContentBox;
        var typeface = FontResolver.Resolve(info.Face);
        using var font = new SKFont(typeface, (float)info.FontSize);
        var metrics = font.Metrics;
        double lineHeight = metrics.Descent - metrics.Ascent;
        double baseline = content.Y + (content.Height - lineHeight) / 2 - metrics.Ascent;
        if (info.Kind == ControlKind.TextInput)
        {
            string shown = info.Text.Length > 0 ? info.Text : info.Placeholder ?? "";
            if (shown.Length > 0)
            {
                using var paint = new SKPaint { Color = info.Text.Length > 0 ? SKColors.Black : new SKColor(0x75, 0x75, 0x75), IsAntialias = true };
                canvas.Save();
                canvas.ClipRect(new SKRect((float)content.X, (float)content.Y, (float)(content.X + content.Width), (float)(content.Y + content.Height)));
                PaintShapedText(canvas, shown, info.Face, info.FontSize, content.X + 2, baseline, paint);
                canvas.Restore();
            }
            if (info.Focused)
            {
                int caret = Math.Clamp(info.Caret, 0, info.Text.Length);
                double caretX = content.X + 2 + MeasureShapedWidth(info.Text[..caret], info.Face, info.FontSize);
                using var caretPaint = new SKPaint { Color = SKColors.Black, StrokeWidth = 1 };
                canvas.DrawLine((float)caretX, (float)(baseline + metrics.Ascent), (float)caretX, (float)(baseline + metrics.Descent), caretPaint);
            }
        }
        else if (info.Label.Length > 0)
        {
            double labelWidth = MeasureShapedWidth(info.Label, info.Face, info.FontSize);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            PaintShapedText(canvas, info.Label, info.Face, info.FontSize, content.X + Math.Max(0, (content.Width - labelWidth) / 2), baseline, paint);
        }
        if (info.Focused)
        {
            using var ring = new SKPaint { Color = new SKColor(0x1a, 0x73, 0xe8), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            var b = fragment.BorderBox;
            canvas.DrawRect(new SKRect((float)b.X + 0.5f, (float)b.Y + 0.5f, (float)(b.X + b.Width) - 0.5f, (float)(b.Y + b.Height) - 0.5f), ring);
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

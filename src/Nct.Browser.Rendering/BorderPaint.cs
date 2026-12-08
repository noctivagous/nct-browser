using System.Globalization;
using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// Per-side border and outline painting (CSS Backgrounds /
/// CSS UI): each side paints with its own computed width, style
/// and color -- the painter previously drew a single rect stroke
/// from the shorthand's top width and color alone, so a
/// single-side border painted nothing at all (its width never
/// reached the one BorderWidth read), a per-side color override
/// was lost, and outline never painted. A solid side is a
/// mitered trapezoid inside the border box (the four trapezoids
/// meet at the corners on the diagonal); double paints two bands
/// of a third the width with a third gap; groove/ridge split the
/// side into two tone bands (outer/inner), inset/outset take one
/// tone per side; dashed and dotted stroke the side's centerline
/// with a dash pattern. The fieldset legend gap excludes its
/// span from the top side. Outline paints as a ring around the
/// border box grown by outline-offset (solid as an even-odd fill,
/// double as two rings, dashed/dotted as a stroked rect, the
/// two-tone styles as trapezoids on the outer ring rect).
/// Border radius is not applied to per-side borders in this
/// slice (the uniform stroke ignored it too).
/// </summary>
internal static class BorderPaint
{
    private static readonly string[] SideNames = ["top", "right", "bottom", "left"];

    public readonly record struct Side(double Width, string Style, SKColor Color)
    {
        public bool Paints => Width > 0 && Style is not ("none" or "hidden") && Color.Alpha > 0;
    }

    /// <summary>The four sides in CSS order (top, right, bottom,
    /// left): a per-side longhand wins over the shorthand's edge
    /// value; the color defaults to the element's own color
    /// (currentColor); a none/hidden style zeroes the width.</summary>
    public static Side[] Resolve(ComputedStyle? style)
    {
        var sides = new Side[4];
        if (style is null) { for (int i = 0; i < 4; i++) sides[i] = new Side(0, "none", SKColors.Black); return sides; }
        double fontSize = FontSizeOf(style);
        var widthTokens = EdgeTokens(style.Get("border-width"));
        var styleTokens = EdgeTokens(style.Get("border-style"));
        var colorTokens = EdgeTokens(style.Get("border-color"));
        var currentColor = FragmentPainter.ParseColor(style.Get("color")) ?? SKColors.Black;
        for (int i = 0; i < 4; i++)
        {
            var name = SideNames[i];
            var styleKeyword = (style.Get($"border-{name}-style") ?? (styleTokens is not null ? styleTokens[i] : null) ?? "none").Trim().ToLowerInvariant();
            var widthRaw = style.Get($"border-{name}-width") ?? (widthTokens is not null ? widthTokens[i] : null);
            double width = styleKeyword is "none" or "hidden" ? 0 : ResolveWidth(widthRaw, fontSize) ?? 0;
            var colorRaw = style.Get($"border-{name}-color") ?? (colorTokens is not null ? colorTokens[i] : null);
            var color = FragmentPainter.ParseColor(colorRaw) ?? currentColor;
            sides[i] = new Side(width, styleKeyword, color);
        }
        return sides;
    }

    public static bool HasBorder(ComputedStyle? style)
    {
        if (style is null) return false;
        foreach (var side in Resolve(style)) if (side.Paints) return true;
        return false;
    }

    public static bool HasOutline(ComputedStyle? style) => ResolveOutline(style).Paints;

    public static void Paint(SKCanvas canvas, SKRect box, ComputedStyle? style, Rect? legendGap)
    {
        var sides = Resolve(style);
        var widths = new double[4];
        for (int i = 0; i < 4; i++) widths[i] = sides[i].Width;
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        for (int i = 0; i < 4; i++)
        {
            var side = sides[i];
            if (!side.Paints) continue;
            switch (side.Style)
            {
                case "dashed":
                    StrokeDashed(canvas, box, widths, i, side, dotted: false);
                    break;
                case "dotted":
                    StrokeDashed(canvas, box, widths, i, side, dotted: true);
                    break;
                case "double":
                    paint.Color = side.Color;
                    FillBand(canvas, box, widths, i, 0, side.Width / 3, paint, i == 0 ? legendGap : null);
                    FillBand(canvas, box, widths, i, 2 * side.Width / 3, side.Width, paint, i == 0 ? legendGap : null);
                    break;
                case "groove" or "ridge":
                {
                    bool groove = side.Style == "groove";
                    // groove reads carved: top/left take the dark
                    // tone outside, light inside; bottom/right the
                    // reverse. ridge inverts every side.
                    bool darkOuter = (i is 0 or 3) == groove;
                    paint.Color = darkOuter ? Darken(side.Color) : Lighten(side.Color);
                    FillBand(canvas, box, widths, i, 0, side.Width / 2, paint, i == 0 ? legendGap : null);
                    paint.Color = darkOuter ? Lighten(side.Color) : Darken(side.Color);
                    FillBand(canvas, box, widths, i, side.Width / 2, side.Width, paint, i == 0 ? legendGap : null);
                    break;
                }
                case "inset" or "outset":
                {
                    bool inset = side.Style == "inset";
                    bool dark = (i is 0 or 3) == inset;
                    paint.Color = dark ? Darken(side.Color) : Lighten(side.Color);
                    FillBand(canvas, box, widths, i, 0, side.Width, paint, i == 0 ? legendGap : null);
                    break;
                }
                default: // solid and any unrecognized style
                    paint.Color = side.Color;
                    FillBand(canvas, box, widths, i, 0, side.Width, paint, i == 0 ? legendGap : null);
                    break;
            }
        }
    }

    /// <summary>Fills one band of one side: the trapezoid between
    /// inward depths t0 and t1, its corner cuts scaled by the same
    /// fraction of the adjacent sides' widths (so bands of
    /// adjacent sides meet cleanly). A legend gap on the top side
    /// is cut out of the fill.</summary>
    private static void FillBand(SKCanvas canvas, SKRect box, double[] widths, int side, double t0, double t1, SKPaint paint, Rect? legendGap)
    {
        var points = SideBand(box, widths, side, t0, t1);
        using var path = new SKPath();
        path.MoveTo((float)points[0].X, (float)points[0].Y);
        for (int k = 1; k < 4; k++) path.LineTo((float)points[k].X, (float)points[k].Y);
        path.Close();
        if (legendGap is { } gap && side == 0)
        {
            path.FillType = SKPathFillType.EvenOdd;
            path.AddRect(new SKRect((float)gap.X, box.Top, (float)(gap.X + gap.Width), box.Top + (float)widths[0]));
        }
        canvas.DrawPath(path, paint);
    }

    private static (double X, double Y)[] SideBand(SKRect box, double[] widths, int side, double t0, double t1)
    {
        double L = box.Left, T = box.Top, R = box.Right, B = box.Bottom;
        double w = widths[side];
        double Frac(double t) => w > 0 ? t / w : 0;
        return side switch
        {
            // top: adjacent left (3) and right (1)
            0 => new[]
            {
                (L + widths[3] * Frac(t0), T + t0), (R - widths[1] * Frac(t0), T + t0),
                (R - widths[1] * Frac(t1), T + t1), (L + widths[3] * Frac(t1), T + t1),
            },
            // right: adjacent top (0) and bottom (2)
            1 => new[]
            {
                (R - t0, T + widths[0] * Frac(t0)), (R - t0, B - widths[2] * Frac(t0)),
                (R - t1, B - widths[2] * Frac(t1)), (R - t1, T + widths[0] * Frac(t1)),
            },
            // bottom: adjacent right (1) and left (3)
            2 => new[]
            {
                (R - widths[1] * Frac(t0), B - t0), (L + widths[3] * Frac(t0), B - t0),
                (L + widths[3] * Frac(t1), B - t1), (R - widths[1] * Frac(t1), B - t1),
            },
            // left: adjacent bottom (2) and top (0)
            _ => new[]
            {
                (L + t0, B - widths[2] * Frac(t0)), (L + t0, T + widths[0] * Frac(t0)),
                (L + t1, T + widths[0] * Frac(t1)), (L + t1, B - widths[2] * Frac(t1)),
            },
        };
    }

    /// <summary>Dashed and dotted sides stroke the side's
    /// centerline (corner midpoint to corner midpoint): dashed
    /// with a 3:2 dash pattern at the side's width, dotted with
    /// round-capped zero-length dashes (dots of the side's width,
    /// spaced two widths apart).</summary>
    private static void StrokeDashed(SKCanvas canvas, SKRect box, double[] widths, int side, Side s, bool dotted)
    {
        double w = s.Width;
        var (x0, y0, x1, y1) = side switch
        {
            0 => (box.Left + widths[3] / 2, box.Top + w / 2, box.Right - widths[1] / 2, box.Top + w / 2),
            1 => (box.Right - w / 2, box.Top + widths[0] / 2, box.Right - w / 2, box.Bottom - widths[2] / 2),
            2 => (box.Right - widths[1] / 2, box.Bottom - w / 2, box.Left + widths[3] / 2, box.Bottom - w / 2),
            _ => (box.Left + w / 2, box.Bottom - widths[2] / 2, box.Left + w / 2, box.Top + widths[0] / 2),
        };
        using var effect = dotted
            ? SKPathEffect.CreateDash([0f, (float)(2 * w)], 0)
            : SKPathEffect.CreateDash([(float)(3 * w), (float)(2 * w)], 0);
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (float)w,
            Color = s.Color,
            PathEffect = effect,
            StrokeCap = dotted ? SKStrokeCap.Round : SKStrokeCap.Butt,
        };
        canvas.DrawLine((float)x0, (float)y0, (float)x1, (float)y1, paint);
    }

    private readonly record struct OutlineSpec(double Width, string Style, SKColor Color, double Offset)
    {
        public bool Paints => Width > 0 && Style is not ("none" or "hidden") && Color.Alpha > 0;
    }

    /// <summary>The outline: longhands win; a missing component is
    /// read from the outline shorthand's tokens (the cascade has
    /// no outline expansion). The color defaults to currentColor.</summary>
    private static OutlineSpec ResolveOutline(ComputedStyle? style)
    {
        var none = new OutlineSpec(0, "none", SKColors.Black, 0);
        if (style is null) return none;
        double fontSize = FontSizeOf(style);
        string? widthRaw = style.Get("outline-width"), styleRaw = style.Get("outline-style"), colorRaw = style.Get("outline-color");
        if ((widthRaw is null || styleRaw is null || colorRaw is null) && style.Get("outline") is { } shorthand)
        {
            foreach (var token in ColorTokensRaw(shorthand))
            {
                var lower = token.ToLowerInvariant();
                if (styleRaw is null && lower is "none" or "hidden" or "solid" or "dashed" or "dotted" or "double" or "groove" or "ridge" or "inset" or "outset" or "auto") styleRaw = lower;
                else if (widthRaw is null && (lower is "thin" or "medium" or "thick" || ResolveWidth(token, fontSize) is not null)) widthRaw = token;
                else if (colorRaw is null && FragmentPainter.ParseColor(token) is not null) colorRaw = token;
            }
        }
        var keyword = (styleRaw ?? "none").Trim().ToLowerInvariant();
        double width = keyword is "none" or "hidden" ? 0 : ResolveWidth(widthRaw, fontSize) ?? 0;
        var color = FragmentPainter.ParseColor(colorRaw) ?? FragmentPainter.ParseColor(style.Get("color")) ?? SKColors.Black;
        double offset = 0;
        if (style.Get("outline-offset") is { } offsetRaw)
        {
            try { offset = CssLength.Parse(offsetRaw.Trim()).Resolve(new CssLengthContext(fontSize, 16, null, 0, 0)) ?? 0; }
            catch (FormatException) { offset = 0; }
        }
        return new OutlineSpec(width, keyword, color, offset);
    }

    public static void PaintOutline(SKCanvas canvas, SKRect box, ComputedStyle? style)
    {
        var spec = ResolveOutline(style);
        if (!spec.Paints) return;
        double w = spec.Width, off = spec.Offset;
        var outer = new SKRect((float)(box.Left - off - w), (float)(box.Top - off - w), (float)(box.Right + off + w), (float)(box.Bottom + off + w));
        var inner = new SKRect((float)(box.Left - off), (float)(box.Top - off), (float)(box.Right + off), (float)(box.Bottom + off));
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = spec.Color };
        switch (spec.Style)
        {
            case "dashed" or "dotted":
            {
                bool dotted = spec.Style == "dotted";
                using var effect = dotted
                    ? SKPathEffect.CreateDash([0f, (float)(2 * w)], 0)
                    : SKPathEffect.CreateDash([(float)(3 * w), (float)(2 * w)], 0);
                using var stroke = new SKPaint
                {
                    IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)w,
                    Color = spec.Color, PathEffect = effect,
                    StrokeCap = dotted ? SKStrokeCap.Round : SKStrokeCap.Butt,
                };
                var mid = new SKRect((float)(box.Left - off - w / 2), (float)(box.Top - off - w / 2), (float)(box.Right + off + w / 2), (float)(box.Bottom + off + w / 2));
                canvas.DrawRect(mid, stroke);
                break;
            }
            case "double":
                FillRing(canvas, outer, new SKRect((float)(box.Left - off - 2 * w / 3), (float)(box.Top - off - 2 * w / 3), (float)(box.Right + off + 2 * w / 3), (float)(box.Bottom + off + 2 * w / 3)), paint);
                FillRing(canvas, new SKRect((float)(box.Left - off - w / 3), (float)(box.Top - off - w / 3), (float)(box.Right + off + w / 3), (float)(box.Bottom + off + w / 3)), inner, paint);
                break;
            case "groove" or "ridge" or "inset" or "outset":
            {
                // The two-tone styles ride the border band machinery
                // on the outer ring rect with a uniform width.
                var widths = new[] { w, w, w, w };
                for (int i = 0; i < 4; i++)
                {
                    if (spec.Style is "groove" or "ridge")
                    {
                        bool darkOuter = (i is 0 or 3) == (spec.Style == "groove");
                        paint.Color = darkOuter ? Darken(spec.Color) : Lighten(spec.Color);
                        FillBand(canvas, outer, widths, i, 0, w / 2, paint, null);
                        paint.Color = darkOuter ? Lighten(spec.Color) : Darken(spec.Color);
                        FillBand(canvas, outer, widths, i, w / 2, w, paint, null);
                    }
                    else
                    {
                        bool dark = (i is 0 or 3) == (spec.Style == "inset");
                        paint.Color = dark ? Darken(spec.Color) : Lighten(spec.Color);
                        FillBand(canvas, outer, widths, i, 0, w, paint, null);
                    }
                }
                break;
            }
            default: // solid, auto, unrecognized
                FillRing(canvas, outer, inner, paint);
                break;
        }
    }

    private static void FillRing(SKCanvas canvas, SKRect outer, SKRect inner, SKPaint paint)
    {
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        path.AddRect(outer);
        path.AddRect(inner);
        canvas.DrawPath(path, paint);
    }

    private static SKColor Darken(SKColor c) => new(
        (byte)Math.Round(c.Red * 0.55), (byte)Math.Round(c.Green * 0.55), (byte)Math.Round(c.Blue * 0.55), c.Alpha);

    private static SKColor Lighten(SKColor c) => new(
        (byte)Math.Round(c.Red + (255 - c.Red) * 0.45), (byte)Math.Round(c.Green + (255 - c.Green) * 0.45), (byte)Math.Round(c.Blue + (255 - c.Blue) * 0.45), c.Alpha);

    /// <summary>A border/outline width token: the thin/medium/
    /// thick keywords at their fixed px values, else a CSS length
    /// against the element's font size. Null when unparseable.</summary>
    private static double? ResolveWidth(string? raw, double fontSize)
    {
        if (raw is null) return null;
        var token = raw.Trim().ToLowerInvariant();
        return token switch
        {
            "thin" => 1,
            "medium" => 3,
            "thick" => 5,
            _ => ParseLength(token, fontSize),
        };
    }

    private static double? ParseLength(string token, double fontSize)
    {
        try { return CssLength.Parse(token).Resolve(new CssLengthContext(fontSize, 16, null, 0, 0)); }
        catch (FormatException) { return null; }
    }

    /// <summary>The 1-to-4-value edge expansion of a shorthand's
    /// token list (top, right, bottom, left).</summary>
    private static string[]? EdgeTokens(string? raw)
    {
        if (raw is null) return null;
        var tokens = ColorTokensRaw(raw);
        return tokens.Count switch
        {
            1 => [tokens[0], tokens[0], tokens[0], tokens[0]],
            2 => [tokens[0], tokens[1], tokens[0], tokens[1]],
            3 => [tokens[0], tokens[1], tokens[2], tokens[1]],
            4 => [tokens[0], tokens[1], tokens[2], tokens[3]],
            _ => null,
        };
    }

    /// <summary>Whitespace tokens, keeping parenthesised groups
    /// (rgb(), calc()) whole.</summary>
    private static List<string> ColorTokensRaw(string raw)
    {
        var tokens = new List<string>();
        int depth = 0, start = -1;
        for (int i = 0; i <= raw.Length; i++)
        {
            bool atEnd = i == raw.Length;
            char c = atEnd ? '\0' : raw[i];
            if (!atEnd)
            {
                if (c == '(') depth++;
                else if (c == ')') depth = Math.Max(0, depth - 1);
            }
            bool boundary = atEnd || (depth == 0 && char.IsWhiteSpace(c));
            if (boundary)
            {
                if (start >= 0 && i > start) tokens.Add(raw[start..i]);
                start = -1;
            }
            else if (start < 0) start = i;
        }
        return tokens;
    }

    private static double FontSizeOf(ComputedStyle? style)
    {
        var raw = style?.Get("font-size");
        if (raw is null) return 16;
        try { return CssLength.Parse(raw).Resolve(new CssLengthContext(16, 16, 16, 0, 0)) ?? 16; }
        catch (FormatException) { return 16; }
    }
}

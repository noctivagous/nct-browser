using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// CSS box-shadow painting (CSS Backgrounds 3): the computed
/// box-shadow list, painted around the box's border box. Outer
/// shadows paint below the element's background, masked out of the
/// border box itself (a browser never shows the outer shadow
/// through the box, however transparent its background); inset
/// shadows paint above the background, inside the border box, as
/// the blurred difference between the box and the spread-contracted,
/// offset inner rect. The blur radius maps to a Gaussian with
/// sigma = radius / 2, as in Chrome. Shadows paint in reverse list
/// order (the first-listed shadow ends up on top). Since section
/// 274 the shadows follow the box's border radius: the outer
/// shadow's shape is the spread-outset border box with
/// outset-adjusted radii, masked out of the rounded border box;
/// the inset shadow clips to the rounded border box and its inner
/// shape's radii shrink by the spread. A shadow whose color
/// is omitted takes the element's computed color (currentcolor).
/// </summary>

internal static class BoxShadow
{
    private readonly record struct Shadow(bool Inset, double X, double Y, double Blur, double Spread, SKColor Color);

    public static void PaintOuter(SKCanvas canvas, SKRect rect, ComputedStyle? style)
        => PaintOuter(canvas, rect, style, BorderRadius.Zero);

    public static void PaintOuter(SKCanvas canvas, SKRect rect, ComputedStyle? style, BorderRadius corners)
    {
        foreach (var shadow in Parse(style).AsEnumerable().Reverse())
        {
            if (shadow.Inset) continue;
            var shape = Offset(Inflate(rect, (float)shadow.Spread), shadow);
            if (shape.Width <= 0 || shape.Height <= 0) continue;
            canvas.Save();
            using var paint = ShadowPaint(shadow);
            if (corners.IsZero)
            {
                canvas.ClipRect(rect, SKClipOperation.Difference);
                canvas.DrawRect(shape, paint);
            }
            else
            {
                using var mask = corners.Path(rect);
                canvas.ClipPath(mask, SKClipOperation.Difference);
                // A growing spread takes the outset-adjusted
                // radii; a negative spread contracts the shape and
                // its radii shrink with it.
                var shapeRadii = shadow.Spread >= 0
                    ? corners.OutsetAdjusted(rect.Width, rect.Height, shadow.Spread)
                    : corners.Inset(-shadow.Spread, -shadow.Spread, -shadow.Spread, -shadow.Spread);
                using var shapePath = shapeRadii.Path(shape);
                canvas.DrawPath(shapePath, paint);
            }
            canvas.Restore();
        }
    }

    public static void PaintInset(SKCanvas canvas, SKRect rect, ComputedStyle? style)
        => PaintInset(canvas, rect, style, BorderRadius.Zero);

    public static void PaintInset(SKCanvas canvas, SKRect rect, ComputedStyle? style, BorderRadius corners)
    {
        foreach (var shadow in Parse(style).AsEnumerable().Reverse())
        {
            if (!shadow.Inset) continue;
            var inner = Offset(Inflate(rect, -(float)shadow.Spread), shadow);
            canvas.Save();
            using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
            // The outer edge is inflated past the clip so the blur
            // does not fade the shadow right at the box's edge.
            double blur = Math.Max(shadow.Blur, 0);
            if (corners.IsZero)
            {
                canvas.ClipRect(rect);
                path.AddRect(Inflate(rect, (float)blur));
                if (inner.Width > 0 && inner.Height > 0) path.AddRect(inner);
            }
            else
            {
                using var clip = corners.Path(rect);
                canvas.ClipPath(clip);
                using var outerPath = corners.OutsetAdjusted(rect.Width, rect.Height, blur).Path(Inflate(rect, (float)blur));
                path.AddPath(outerPath);
                if (inner.Width > 0 && inner.Height > 0)
                {
                    // The inner shape contracts by the spread (its
                    // radii shrink with it); a negative spread
                    // expands it, with outset-adjusted radii.
                    var innerRadii = shadow.Spread >= 0
                        ? corners.Inset(shadow.Spread, shadow.Spread, shadow.Spread, shadow.Spread)
                        : corners.OutsetAdjusted(rect.Width, rect.Height, -shadow.Spread);
                    using var innerPath = innerRadii.Path(inner);
                    path.AddPath(innerPath);
                }
            }
            using var paint = ShadowPaint(shadow);
            canvas.DrawPath(path, paint);
            canvas.Restore();
        }
    }


    private static SKPaint ShadowPaint(Shadow shadow)
    {
        var paint = new SKPaint { Color = shadow.Color, IsAntialias = true };
        if (shadow.Blur > 0) paint.ImageFilter = SKImageFilter.CreateBlur((float)(shadow.Blur / 2), (float)(shadow.Blur / 2));
        return paint;
    }

    private static SKRect Inflate(SKRect rect, float amount) =>
        new(rect.Left - amount, rect.Top - amount, rect.Right + amount, rect.Bottom + amount);

    private static SKRect Offset(SKRect rect, Shadow shadow) =>
        new(rect.Left + (float)shadow.X, rect.Top + (float)shadow.Y, rect.Right + (float)shadow.X, rect.Bottom + (float)shadow.Y);

    private static List<Shadow> Parse(ComputedStyle? style)
    {
        var result = new List<Shadow>();
        var raw = style?.Get("box-shadow");
        if (raw is null || raw.Trim().Equals("none", StringComparison.OrdinalIgnoreCase)) return result;
        double fontSize = 16;
        if (style?.Get("font-size") is { } fs && CssCalc.TryParse(fs, out var fsCalc))
            fontSize = fsCalc.ResolveLength(new CssLengthContext(16, 16, null, 0, 0)) ?? 16;
        SKColor defaultColor = FragmentPainter.ParseColor(style?.Get("color")) ?? SKColors.Black;
        foreach (var part in SplitTopLevel(raw))
        {
            bool inset = false;
            SKColor? color = null;
            var lengths = new List<double>();
            bool valid = true;
            foreach (var token in Tokenize(part))
            {
                if (token.Equals("inset", StringComparison.OrdinalIgnoreCase)) { inset = true; continue; }
                if (FragmentPainter.ParseColor(token) is { } parsed) { color = parsed; continue; }
                if (CssCalc.TryParse(token, out var calc) && calc.ResolveLength(new CssLengthContext(fontSize, fontSize, null, 0, 0)) is { } length) { lengths.Add(length); continue; }
                valid = false; break;
            }
            if (!valid || lengths.Count is < 2 or > 4) continue; // an invalid shadow drops out; the rest of the list stands
            result.Add(new Shadow(inset, lengths[0], lengths[1],
                lengths.Count > 2 ? Math.Max(0, lengths[2]) : 0,
                lengths.Count > 3 ? lengths[3] : 0,
                color ?? defaultColor));
        }
        return result;
    }

    private static List<string> SplitTopLevel(string source)
    {
        var parts = new List<string>();
        int depth = 0, start = 0; char quote = '\0';
        for (int i = 0; i <= source.Length; i++)
        {
            bool atEnd = i == source.Length;
            char c = atEnd ? '\0' : source[i];
            if (!atEnd)
            {
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c is '\'' or '"') quote = c;
                else if (c == '(') depth++;
                else if (c == ')') depth = Math.Max(0, depth - 1);
            }
            if (atEnd || (c == ',' && depth == 0 && quote == '\0'))
            {
                var part = source[start..i].Trim();
                if (part.Length > 0) parts.Add(part);
                start = i + 1;
            }
        }
        return parts;
    }

    private static List<string> Tokenize(string source)
    {
        var tokens = new List<string>();
        int depth = 0, start = -1; char quote = '\0';
        for (int i = 0; i <= source.Length; i++)
        {
            bool atEnd = i == source.Length;
            char c = atEnd ? '\0' : source[i];
            if (!atEnd)
            {
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c is '\'' or '"') quote = c;
                else if (c == '(') depth++;
                else if (c == ')') depth = Math.Max(0, depth - 1);
            }
            bool boundary = atEnd || (depth == 0 && quote == '\0' && char.IsWhiteSpace(c));
            if (boundary)
            {
                if (start >= 0 && i > start) tokens.Add(source[start..i]);
                start = -1;
            }
            else if (start < 0) start = i;
        }
        return tokens;
    }
}

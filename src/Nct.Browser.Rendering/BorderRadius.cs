using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// Resolved border-radius geometry (CSS Backgrounds 3 section 5):
/// the eight used radii of a border box -- a horizontal and a
/// vertical radius per corner, in the order top-left, top-right,
/// bottom-right, bottom-left. Resolution reads the four corner
/// longhands the cascade's border-radius expansion produces (with
/// a fallback expansion of the shorthand itself for styles that
/// never passed through it); a longhand's single value sets both
/// axes, its pair sets horizontal then vertical; percentages
/// resolve against the box's width for the horizontal radius and
/// its height for the vertical one; negative results floor at
/// zero. The corner-overlap rule then scales all eight radii by
/// one factor f (the smallest side-length / adjacent-radii-sum
/// ratio below 1) so adjacent curves never overlap.
///
/// Before section 274 nothing resolved a radius at all: the
/// cascade carried only the four logical-to-physical longhand
/// NAME mappings, so every paint consumer drew square corners
/// (investigation (l), fixture fx-radius: NCT corner fill 0.00
/// against Chrome's design values on all seven arms).
/// </summary>
internal readonly record struct BorderRadius(
    double TopLeftH, double TopLeftV,
    double TopRightH, double TopRightV,
    double BottomRightH, double BottomRightV,
    double BottomLeftH, double BottomLeftV)
{
    public static BorderRadius Zero { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);

    public bool IsZero => TopLeftH <= 0 && TopLeftV <= 0
        && TopRightH <= 0 && TopRightV <= 0
        && BottomRightH <= 0 && BottomRightV <= 0
        && BottomLeftH <= 0 && BottomLeftV <= 0;

    /// <summary>Resolves the used radii for a border box from a
    /// computed style. fontSize is the element's own (em radii
    /// resolve against it, as the painter's other lengths do).</summary>
    public static BorderRadius Resolve(ComputedStyle? style, SKRect borderBox, double fontSize)
    {
        if (style is null) return Zero;
        var tl = style.Get("border-top-left-radius");
        var tr = style.Get("border-top-right-radius");
        var br = style.Get("border-bottom-right-radius");
        var bl = style.Get("border-bottom-left-radius");
        if (tl is null && tr is null && br is null && bl is null
            && style.Get("border-radius") is { } shorthand)
        {
            foreach (var (property, value) in CssShorthand.ExpandBorderRadius(shorthand))
            {
                switch (property)
                {
                    case "border-top-left-radius": tl = value; break;
                    case "border-top-right-radius": tr = value; break;
                    case "border-bottom-right-radius": br = value; break;
                    case "border-bottom-left-radius": bl = value; break;
                }
            }
        }
        if (tl is null && tr is null && br is null && bl is null) return Zero;
        double w = Math.Max(0, borderBox.Width), h = Math.Max(0, borderBox.Height);
        var (tlh, tlv) = Corner(tl, w, h, fontSize);
        var (trh, trv) = Corner(tr, w, h, fontSize);
        var (brh, brv) = Corner(br, w, h, fontSize);
        var (blh, blv) = Corner(bl, w, h, fontSize);
        // Corner overlap (CSS Backgrounds 3 section 5.5): when the
        // radii along any side sum past the side's length, ALL
        // radii shrink by the one factor.
        double f = 1;
        void Side(double length, double sum)
        {
            if (sum > length && sum > 0) f = Math.Min(f, length / sum);
        }
        Side(w, tlh + trh);
        Side(w, blh + brh);
        Side(h, tlv + blv);
        Side(h, trv + brv);
        if (f < 1)
        {
            tlh *= f; tlv *= f; trh *= f; trv *= f;
            brh *= f; brv *= f; blh *= f; blv *= f;
        }
        return new BorderRadius(tlh, tlv, trh, trv, brh, brv, blh, blv);
    }

    private static (double H, double V) Corner(string? raw, double width, double height, double fontSize)
    {
        if (raw is null) return (0, 0);
        var tokens = CssShorthand.Tokenize(raw);
        if (tokens.Count is < 1 or > 2) return (0, 0);
        // A single value sets both axes, but a percentage still
        // resolves per axis (50% is half the width horizontally,
        // half the height vertically).
        double h = Component(tokens[0], width, fontSize);
        double v = tokens.Count > 1 ? Component(tokens[1], height, fontSize) : Component(tokens[0], height, fontSize);
        return (h, v);
    }

    private static double Component(string token, double percentBase, double fontSize)
    {
        if (!CssCalc.TryParse(token, out var calc) || calc.IsNumber && calc.Number != 0) return 0;
        var value = calc.ResolveLength(new CssLengthContext(fontSize, fontSize, percentBase, 0, 0));
        return value is { } v ? Math.Max(0, v) : 0;
    }

    /// <summary>The radii of an edge inset from the border box by
    /// the given amounts (the padding edge insets by the border
    /// widths, the content edge by border + padding): each
    /// corner's horizontal radius shrinks by the horizontal inset
    /// on its side, its vertical radius by the vertical inset,
    /// floored at zero (CSS Backgrounds 3 section 5.2: an inner
    /// curve whose radius goes negative is a square corner). No
    /// re-scaling: the overlap factor was computed for the outer
    /// curve and inner curves only shrink.</summary>
    public BorderRadius Inset(double left, double top, double right, double bottom) => new(
        Math.Max(0, TopLeftH - left), Math.Max(0, TopLeftV - top),
        Math.Max(0, TopRightH - right), Math.Max(0, TopRightV - top),
        Math.Max(0, BottomRightH - right), Math.Max(0, BottomRightV - bottom),
        Math.Max(0, BottomLeftH - left), Math.Max(0, BottomLeftV - bottom));

    /// <summary>The radii of an edge outset from the border box by
    /// a uniform spread (a box-shadow's spread shape, the margin
    /// edge): the outset-adjusted border radius of CSS Backgrounds
    /// 3 -- radius + outset where the radius already exceeds the
    /// outset or the corner's coverage (twice the smaller of the
    /// two radii's fractions of the edge) exceeds 1, and a cubic
    /// softening between, so a small corner on a big spread does
    /// not balloon. edgeWidth/edgeHeight are the border box's
    /// dimensions, the edge being expanded.</summary>
    public BorderRadius OutsetAdjusted(double edgeWidth, double edgeHeight, double outset)
    {
        if (outset <= 0) return this;
        (double W, double H) CornerAdjusted(double rh, double rv)
        {
            double coverage = edgeWidth > 0 && edgeHeight > 0
                ? 2 * Math.Min(rh / edgeWidth, rv / edgeHeight)
                : double.PositiveInfinity;
            return (Adjusted(coverage, rh, outset), Adjusted(coverage, rv, outset));
        }
        static double Adjusted(double coverage, double radius, double outset)
        {
            if (radius > outset || coverage > 1) return radius + outset;
            double ratio = radius / outset;
            return radius + outset * (1 - Math.Pow(1 - ratio, 3) * (1 - Math.Pow(coverage, 3)));
        }
        var (tlw, tlh) = CornerAdjusted(TopLeftH, TopLeftV);
        var (trw, trh) = CornerAdjusted(TopRightH, TopRightV);
        var (brw, brh) = CornerAdjusted(BottomRightH, BottomRightV);
        var (blw, blh) = CornerAdjusted(BottomLeftH, BottomLeftV);
        return new BorderRadius(tlw, tlh, trw, trh, brw, brh, blw, blh);
    }

    /// <summary>The closed rounded-rect path of a rect under these
    /// radii (a plain rect path when every radius is zero). The
    /// caller owns the path.</summary>
    public SKPath Path(SKRect rect)
    {
        var path = new SKPath();
        if (IsZero || rect.Width <= 0 || rect.Height <= 0)
        {
            if (rect.Width > 0 && rect.Height > 0) path.AddRect(rect);
            return path;
        }
        float l = rect.Left, t = rect.Top, r = rect.Right, b = rect.Bottom;
        path.MoveTo(l + (float)TopLeftH, t);
        path.LineTo(r - (float)TopRightH, t);
        Corner(path, new SKRect(r - 2 * (float)TopRightH, t, r, t + 2 * (float)TopRightV), -90, r, t + (float)TopRightV, TopRightH, TopRightV);
        path.LineTo(r, b - (float)BottomRightV);
        Corner(path, new SKRect(r - 2 * (float)BottomRightH, b - 2 * (float)BottomRightV, r, b), 0, r - (float)BottomRightH, b, BottomRightH, BottomRightV);
        path.LineTo(l + (float)BottomLeftH, b);
        Corner(path, new SKRect(l, b - 2 * (float)BottomLeftV, l + 2 * (float)BottomLeftH, b), 90, l, b - (float)BottomLeftV, BottomLeftH, BottomLeftV);
        path.LineTo(l, t + (float)TopLeftV);
        Corner(path, new SKRect(l, t, l + 2 * (float)TopLeftH, t + 2 * (float)TopLeftV), 180, l + (float)TopLeftH, t, TopLeftH, TopLeftV);
        path.Close();
        return path;
    }

    /// <summary>One corner's quarter ellipse: an ArcTo over the
    /// corner's oval from the given start angle (degrees, Skia's
    /// convention: 0 at the positive x axis, positive sweep
    /// clockwise in y-down space), or a straight line to the
    /// corner point when either radius is zero (a squashed or
    /// square corner contributes no curve).</summary>
    private static void Corner(SKPath path, SKRect oval, float startAngle, float cornerX, float cornerY, double h, double v)
    {
        if (h <= 0 || v <= 0) path.LineTo(cornerX, cornerY);
        else path.ArcTo(oval, startAngle, 90, false);
    }
}

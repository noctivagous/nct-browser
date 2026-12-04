using System.Globalization;
using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// CSS 2D transforms (CSS Transforms 1) for paint and hit testing.
/// Layout is unaffected, per spec: fragments keep their untransformed
/// boxes, and this map carries each node in a transformed subtree to
/// the composed matrix that maps its page coordinates to painted
/// coordinates — its own transform about its transform-origin,
/// composed inside every ancestor's. Supported: translate (lengths
/// and percentages of the element's own border box), rotate, scale,
/// skew, matrix(), and transform-origin as keywords, percentages or
/// lengths (default 50% 50%). A value containing a 3D or unknown
/// function is invalid as a whole and treated as `none`, as the spec
/// requires. Scrollable overflow DOES account for transformed
/// bounds since Report 7 (WS3): the engine's overflow derivation
/// runs a parallel port of this composition (same semantics, double
/// precision, over the box tree) - see DocumentLayout's
/// ComputeScrollableOverflow. This map remains the paint/hit-test
/// authority.
/// </summary>
internal static class CssTransform
{
    /// <summary>The composed matrix per node id, for every node in a
    /// transformed subtree (including the transformed elements
    /// themselves). Empty when the document uses no transforms.</summary>
    public static IReadOnlyDictionary<string, SKMatrix> ComposeMap(
        BrowserDocument document, IReadOnlyDictionary<string, ComputedStyle> styles, LayoutResult layout)
    {
        var result = new Dictionary<string, SKMatrix>(StringComparer.Ordinal);
        // Any transforms at all? (The common case pays one style pass.)
        bool any = false;
        foreach (var (id, style) in styles)
            if (HasTransform(style)) { any = true; break; }
        if (!any) return result;

        var boxes = new Dictionary<string, Rect>(StringComparer.Ordinal);
        foreach (var fragment in layout.Fragments)
            if (fragment.Text is null && fragment.SourceNodeId is { } id && !boxes.ContainsKey(id))
                boxes[id] = fragment.BorderBox;
        var nodes = new Dictionary<string, BrowserDocument.Node>(StringComparer.Ordinal);
        foreach (var node in document.Descendants(document.DocumentNode)) nodes[node.Id] = node;

        var memo = new Dictionary<string, SKMatrix?>(StringComparer.Ordinal);
        SKMatrix? Composed(BrowserDocument.Node node)
        {
            if (memo.TryGetValue(node.Id, out var cached)) return cached;
            SKMatrix? matrix = node.Parent is { } parent && nodes.ContainsKey(parent.Id) ? Composed(parent) : null;
            if (styles.TryGetValue(node.Id, out var style) && HasTransform(style)
                && boxes.TryGetValue(node.Id, out var box)
                && ParseLocal(style.Get("transform"), box, FontSizeOf(style)) is { } local)
            {
                var origin = OriginOf(style.Get("transform-origin"), box, FontSizeOf(style));
                var own = SKMatrix.Concat(
                    SKMatrix.CreateTranslation((float)origin.X, (float)origin.Y),
                    SKMatrix.Concat(local, SKMatrix.CreateTranslation(-(float)origin.X, -(float)origin.Y)));
                matrix = matrix is { } outer ? SKMatrix.Concat(outer, own) : own;
            }
            memo[node.Id] = matrix;
            return matrix;
        }
        foreach (var node in nodes.Values)
            if (Composed(node) is { } matrix) result[node.Id] = matrix;
        return result;
    }

    private static bool HasTransform(ComputedStyle style)
    {
        var raw = style.Get("transform");
        return raw is not null && !raw.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);
    }

    private static double FontSizeOf(ComputedStyle style)
    {
        if (style.Get("font-size") is { } fs && CssCalc.TryParse(fs, out var calc))
            return calc.ResolveLength(new CssLengthContext(16, 16, null, 0, 0)) ?? 16;
        return 16;
    }

    /// <summary>The transform-origin as an absolute page point:
    /// keywords, percentages of the border box, or lengths from its
    /// top-left; one value centers the other axis; default 50% 50%.
    /// Axis assignment follows the spec: left/right claim x, top/
    /// bottom claim y, and center or a bare percentage/length claims
    /// the first unclaimed axis (x before y) — so `top left`,
    /// `50% top` and `left` all resolve as written.</summary>
    private static (double X, double Y) OriginOf(string? raw, Rect box, double fontSize)
    {
        (double Fraction, double? Length)? x = null, y = null;
        if (raw is not null)
        {
            foreach (var token in raw.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                switch (token.ToLowerInvariant())
                {
                    case "left": x ??= (0, null); break;
                    case "right": x ??= (1, null); break;
                    case "top": y ??= (0, null); break;
                    case "bottom": y ??= (1, null); break;
                    case "center":
                        if (x is null) x = (0.5, null); else y ??= (0.5, null);
                        break;
                    default:
                        (double, double?)? value = null;
                        if (token.EndsWith('%') && double.TryParse(token[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                            value = (pct / 100, null);
                        else if (CssCalc.TryParse(token, out var calc) && calc.ResolveLength(new CssLengthContext(fontSize, fontSize, null, 0, 0)) is { } len)
                            value = (0, len);
                        if (value is { } v)
                        {
                            if (x is null) x = v; else y ??= v;
                        }
                        break;
                }
            }
        }
        var (fx, lx) = x ?? (0.5, null);
        var (fy, ly) = y ?? (0.5, null);
        return (box.X + (lx ?? fx * box.Width), box.Y + (ly ?? fy * box.Height));
    }

    /// <summary>Parses a transform list into one matrix in the
    /// element's local frame (translations' percentages resolved
    /// against its border box). Null when the value is invalid —
    /// including any 3D or unknown function.</summary>
    private static SKMatrix? ParseLocal(string? raw, Rect box, double fontSize)
    {
        if (raw is null) return null;
        var matrix = SKMatrix.Identity;
        int i = 0;
        bool any = false;
        while (i < raw.Length)
        {
            while (i < raw.Length && char.IsWhiteSpace(raw[i])) i++;
            if (i >= raw.Length) break;
            int nameStart = i;
            while (i < raw.Length && (char.IsLetter(raw[i]) || char.IsDigit(raw[i]) || raw[i] == '-')) i++;
            var name = raw[nameStart..i].ToLowerInvariant();
            if (name.Length == 0 || i >= raw.Length || raw[i] != '(') return null;
            int depth = 0, argStart = i + 1, j = i;
            for (; j < raw.Length; j++)
            {
                if (raw[j] == '(') depth++;
                else if (raw[j] == ')' && --depth == 0) break;
            }
            if (j >= raw.Length) return null;
            var args = raw[argStart..j].Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            i = j + 1;
            if (FunctionMatrix(name, args, box, fontSize) is not { } step) return null;
            matrix = SKMatrix.Concat(matrix, step);
            any = true;
        }
        return any ? matrix : null;
    }

    private static SKMatrix? FunctionMatrix(string name, string[] args, Rect box, double fontSize)
    {
        double Length(string token, double percentBase)
        {
            if (token.EndsWith('%') && double.TryParse(token[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                return pct / 100 * percentBase;
            if (CssCalc.TryParse(token, out var calc) && calc.ResolveLength(new CssLengthContext(fontSize, fontSize, null, 0, 0)) is { } value)
                return value;
            return double.NaN;
        }
        double Number(string token) => double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
        double Angle(string token)
        {
            token = token.Trim().ToLowerInvariant();
            (string Suffix, double Factor)[] units = [("deg", 1), ("grad", 0.9), ("rad", 180 / Math.PI), ("turn", 360)];
            foreach (var (suffix, factor) in units)
                if (token.EndsWith(suffix, StringComparison.Ordinal)
                    && double.TryParse(token[..^suffix.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                    return value * factor;
            return double.NaN;
        }
        SKMatrix? From(params double[] values) => values.Any(double.IsNaN) ? null : new SKMatrix(
            (float)values[0], (float)values[1], (float)values[2],
            (float)values[3], (float)values[4], (float)values[5], 0, 0, 1);
        return name switch
        {
            "matrix" when args.Length == 6 => From(Number(args[0]), Number(args[2]), Number(args[4]), Number(args[1]), Number(args[3]), Number(args[5])),
            "translate" when args.Length is 1 or 2 => ValidTranslate(),
            "translatex" when args.Length == 1 => ValidTranslateX(),
            "translatey" when args.Length == 1 => ValidTranslateY(),
            "scale" when args.Length is 1 or 2 => From(Number(args[0]), 0, 0, 0, Number(args.Length == 2 ? args[1] : args[0]), 0),
            "scalex" when args.Length == 1 => From(Number(args[0]), 0, 0, 0, 1, 0),
            "scaley" when args.Length == 1 => From(1, 0, 0, 0, Number(args[0]), 0),
            "rotate" when args.Length == 1 => double.IsNaN(Angle(args[0])) ? null : SKMatrix.CreateRotationDegrees((float)Angle(args[0])),
            "skewx" when args.Length == 1 => double.IsNaN(Angle(args[0])) ? null : SKMatrix.CreateSkew((float)Math.Tan(Angle(args[0]) * Math.PI / 180), 0),
            "skewy" when args.Length == 1 => double.IsNaN(Angle(args[0])) ? null : SKMatrix.CreateSkew(0, (float)Math.Tan(Angle(args[0]) * Math.PI / 180)),
            "skew" when args.Length is 1 or 2 => SkewBoth(),
            _ => null,
        };

        SKMatrix? ValidTranslate()
        {
            double tx = Length(args[0], box.Width), ty = args.Length == 2 ? Length(args[1], box.Height) : 0;
            return double.IsNaN(tx) || double.IsNaN(ty) ? null : SKMatrix.CreateTranslation((float)tx, (float)ty);
        }
        SKMatrix? ValidTranslateX()
        {
            double tx = Length(args[0], box.Width);
            return double.IsNaN(tx) ? null : SKMatrix.CreateTranslation((float)tx, 0);
        }
        SKMatrix? ValidTranslateY()
        {
            double ty = Length(args[0], box.Height);
            return double.IsNaN(ty) ? null : SKMatrix.CreateTranslation(0, (float)ty);
        }
        SKMatrix? SkewBoth()
        {
            double ax = Angle(args[0]), ay = args.Length == 2 ? Angle(args[1]) : 0;
            return double.IsNaN(ax) || double.IsNaN(ay) ? null
                : SKMatrix.CreateSkew((float)Math.Tan(ax * Math.PI / 180), (float)Math.Tan(ay * Math.PI / 180));
        }
    }
}

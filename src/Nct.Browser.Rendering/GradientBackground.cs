using System.Globalization;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// CSS linear-gradient background painting (CSS Images 3): the
/// computed background-image's first layer, when it is a
/// linear-gradient() or repeating-linear-gradient(), painted as a
/// Skia linear shader over the box's border box. Directions are the
/// standard ones — `to` sides, magic corners (the gradient line is
/// perpendicular to the line through the adjacent corners, so it
/// lands exactly on the named corner), angles in deg/grad/rad/turn
/// with 0deg pointing up and positive angles clockwise — and the
/// default is `to bottom`. Stops take percentage or px positions;
/// unpositioned stops distribute evenly between their positioned
/// neighbours, and positions are clamped non-decreasing, per spec.
/// A double position (a color band) expands to two stops. Anything
/// else — url() layers, radial gradients, malformed values — paints
/// nothing, matching how an unsupported image layer behaves today.
/// </summary>
internal static class GradientBackground
{
    private readonly record struct Stop(SKColor Color, double? Position, bool Percent);

    public static bool TryPaint(SKCanvas canvas, SKRect rect, string? backgroundImage)
    {
        if (backgroundImage is null || rect.Width <= 0 || rect.Height <= 0) return false;
        var layer = FirstLayer(backgroundImage.Trim());
        return TryPaintLayer(canvas, rect, layer);
    }

    /// <summary>Paints one background layer's linear gradient over
    /// the given rect (the layer's positioning area); the caller
    /// clips to the layer's clip box. Non-gradient layers paint
    /// nothing.</summary>
    public static bool TryPaintLayer(SKCanvas canvas, SKRect rect, string layer)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return false;
        bool repeating = layer.StartsWith("repeating-linear-gradient(", StringComparison.OrdinalIgnoreCase);
        if (!repeating && !layer.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase)) return false;
        int open = layer.IndexOf('(');
        int close = layer.LastIndexOf(')');
        if (open < 0 || close <= open) return false;
        var parts = SplitTopLevel(layer[(open + 1)..close]);
        if (parts.Count == 0) return false;

        // Direction: an angle, a `to` side, a `to` corner (resolved
        // against the box's aspect), or the default `to bottom`.
        double? angleDeg = 180;
        (int X, int Y)? corner = null;
        int firstStop = 0;
        var head = parts[0].Trim();
        if (head.StartsWith("to ", StringComparison.OrdinalIgnoreCase))
        {
            firstStop = 1;
            int dx = 0, dy = 0;
            foreach (var word in head[3..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                switch (word.ToLowerInvariant())
                {
                    case "top": dy = -1; break;
                    case "bottom": dy = 1; break;
                    case "left": dx = -1; break;
                    case "right": dx = 1; break;
                    default: return false;
                }
            }
            if (dx != 0 && dy != 0) { corner = (dx, dy); angleDeg = null; }
            else angleDeg = (dx, dy) switch { (0, -1) => 0, (1, 0) => 90, (0, 1) => 180, (-1, 0) => 270, _ => 180 };
        }
        else if (TryParseAngle(head, out var parsedAngle)) { firstStop = 1; angleDeg = parsedAngle; }

        var stops = new List<Stop>();
        for (int i = firstStop; i < parts.Count; i++)
        {
            var tokens = Tokenize(parts[i]);
            if (tokens.Count == 0 || FragmentPainter.ParseColor(tokens[0]) is not { } color) return false;
            var positions = new List<(double Value, bool Percent)>();
            for (int t = 1; t < tokens.Count && positions.Count < 2; t++)
            {
                if (TryParsePosition(tokens[t], out var value, out var percent)) positions.Add((value, percent));
                else return false;
            }
            if (positions.Count == 0) stops.Add(new Stop(color, null, true));
            else foreach (var (value, percent) in positions) stops.Add(new Stop(color, value, percent));
        }
        if (stops.Count == 0) return false;
        if (stops.Count == 1) stops.Add(stops[0]); // a single stop is a solid color; duplicate to form a ramp

        double theta = angleDeg is { } deg
            ? deg * Math.PI / 180
            : CornerAngle(corner!.Value, rect.Width, rect.Height);
        double sin = Math.Sin(theta), cos = Math.Cos(theta);
        // The gradient line: through the box centre, in the direction
        // (sin, -cos) (y grows downward), long enough that its
        // perpendiculars through the corners bound the box.
        double lineLength = Math.Abs(rect.Width * sin) + Math.Abs(rect.Height * cos);
        if (lineLength <= 0) return false;
        var center = new SKPoint(rect.MidX, rect.MidY);
        var direction = new SKPoint((float)sin, (float)-cos);

        var fractions = ResolveFractions(stops, lineLength);
        var colors = stops.Select(s => s.Color).ToArray();
        SKPoint start, end;
        float[] shaderPositions;
        SKShaderTileMode tile = SKShaderTileMode.Clamp;
        if (repeating && fractions[^1] > 0 && fractions[^1] < 1)
        {
            // Tile the [first, last] span: build the shader over just
            // that segment with its stops normalized onto it, and let
            // the tile mode repeat it along the whole line.
            double span = fractions[^1];
            start = new SKPoint(center.X - direction.X * (float)(lineLength / 2), center.Y - direction.Y * (float)(lineLength / 2));
            end = new SKPoint(start.X + direction.X * (float)(lineLength * span), start.Y + direction.Y * (float)(lineLength * span));
            shaderPositions = fractions.Select(f => (float)(f / span)).ToArray();
            tile = SKShaderTileMode.Repeat;
        }
        else
        {
            start = new SKPoint(center.X - direction.X * (float)(lineLength / 2), center.Y - direction.Y * (float)(lineLength / 2));
            end = new SKPoint(center.X + direction.X * (float)(lineLength / 2), center.Y + direction.Y * (float)(lineLength / 2));
            shaderPositions = fractions.Select(f => (float)f).ToArray();
        }
        using var shader = SKShader.CreateLinearGradient(start, end, colors, shaderPositions, tile);
        using var paint = new SKPaint { Shader = shader, IsAntialias = true };
        canvas.DrawRect(rect, paint);
        return true;
    }

    /// <summary>The magic-corner angle: for `to top right` the line
    /// points at the corner and is perpendicular to the diagonal
    /// joining the two adjacent corners, which makes the gradient
    /// land exactly on the corner at the box's aspect ratio.</summary>
    private static double CornerAngle((int X, int Y) corner, double width, double height)
    {
        double a = Math.Atan2(width, height); // the top-right angle at this aspect
        return (corner.X, corner.Y) switch
        {
            (1, -1) => a,
            (-1, -1) => -a,
            (1, 1) => Math.PI - a,
            (-1, 1) => Math.PI + a,
            _ => Math.PI,
        };
    }

    /// <summary>Stop positions as fractions of the gradient line:
    /// percentages directly, lengths divided by the line length;
    /// unpositioned stops distribute evenly (first 0, last 1);
    /// the result is clamped non-decreasing.</summary>
    private static double[] ResolveFractions(List<Stop> stops, double lineLength)
    {
        var fractions = new double[stops.Count];
        for (int i = 0; i < stops.Count; i++)
            fractions[i] = stops[i].Position is { } p ? (stops[i].Percent ? p / 100 : p / lineLength) : double.NaN;
        if (double.IsNaN(fractions[0])) fractions[0] = 0;
        if (double.IsNaN(fractions[^1])) fractions[^1] = 1;
        int anchor = 0;
        for (int i = 1; i < fractions.Length; i++)
        {
            if (double.IsNaN(fractions[i])) continue;
            double from = fractions[anchor], to = fractions[i];
            for (int j = anchor + 1; j < i; j++) fractions[j] = from + (to - from) * (j - anchor) / (i - anchor);
            anchor = i;
        }
        for (int i = 1; i < fractions.Length; i++)
            if (fractions[i] < fractions[i - 1]) fractions[i] = fractions[i - 1];
        return fractions;
    }

    private static bool TryParseAngle(string token, out double degrees)
    {
        degrees = 0;
        token = token.Trim().ToLowerInvariant();
        (string Suffix, double Factor)[] units = [("deg", 1), ("grad", 0.9), ("rad", 180 / Math.PI), ("turn", 360)];
        foreach (var (suffix, factor) in units)
        {
            if (token.EndsWith(suffix, StringComparison.Ordinal)
                && double.TryParse(token[..^suffix.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                degrees = value * factor;
                return true;
            }
        }
        return false;
    }

    private static bool TryParsePosition(string token, out double value, out bool percent)
    {
        value = 0; percent = false;
        token = token.Trim().ToLowerInvariant();
        if (token.EndsWith('%'))
        {
            percent = true;
            return double.TryParse(token[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
        if (token.EndsWith("px", StringComparison.Ordinal))
            return double.TryParse(token[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        if (token == "0") { value = 0; percent = true; return true; }
        return false;
    }

    /// <summary>The first top-level layer of a background-image list.</summary>
    private static string FirstLayer(string value)
    {
        int depth = 0; char quote = '\0';
        for (int i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c is '\'' or '"') { quote = c; continue; }
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (c == ',' && depth == 0) return value[..i].Trim();
        }
        return value;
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

    /// <summary>Whitespace tokens, keeping parenthesised groups
    /// (rgb(), calc-free color functions) whole.</summary>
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

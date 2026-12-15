using Nct.Browser.Core.Debug;
using System.Globalization;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// CSS gradient background painting (CSS Images 3): the computed
/// background-image's first layer, when it is a linear, radial, or
/// conic gradient (or a repeating variant), painted as a Skia shader
/// over the box's border box. Linear directions are the standard
/// standard ones — `to` sides, magic corners (the gradient line is
/// perpendicular to the line through the adjacent corners, so it
/// lands exactly on the named corner), angles in deg/grad/rad/turn
/// with 0deg pointing up and positive angles clockwise — and the
/// default is `to bottom`. Stops take percentage or px positions;
/// unpositioned stops distribute evenly between their positioned
/// neighbours, and positions are clamped non-decreasing, per spec.
/// A double position (a color band) expands to two stops. Radial
/// shapes default to ellipse farthest-corner at center; conic
/// gradients start at the top (`from` rotates clockwise). Anything
/// else — url() layers, malformed values — paints nothing, matching
/// how an unsupported image layer behaves today. The shaders execute
/// on whatever canvas the rung supplies (backend-neutral).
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

    /// <summary>Paints one background layer's gradient over the
    /// given rect (the layer's positioning area); the caller clips
    /// to the layer's clip box. Non-gradient layers paint
    /// nothing.</summary>
    public static bool TryPaintLayer(SKCanvas canvas, SKRect rect, string layer)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return false;
        if (IsFunction(layer, "linear-gradient", out _))
            return TryPaintLinear(canvas, rect, layer);
        if (IsFunction(layer, "radial-gradient", out _))
            return TryPaintRadial(canvas, rect, layer);
        if (IsFunction(layer, "conic-gradient", out _))
            return TryPaintConic(canvas, rect, layer);
        return false;
    }

    private static bool IsFunction(string layer, string name, out bool repeating)
    {
        repeating = layer.StartsWith("repeating-" + name + "(", StringComparison.OrdinalIgnoreCase);
        return repeating || layer.StartsWith(name + "(", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryPaintLinear(SKCanvas canvas, SKRect rect, string layer)
    {
        bool repeating = layer.StartsWith("repeating-linear-gradient(", StringComparison.OrdinalIgnoreCase);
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

        if (!TryParseStops(parts, firstStop, out var stops)) return false;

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

    private readonly record struct AtPosition(double X, bool XPx, double Y, bool YPx);

    private static bool TryPaintRadial(SKCanvas canvas, SKRect rect, string layer)
    {
        bool repeating = layer.StartsWith("repeating-radial-gradient(", StringComparison.OrdinalIgnoreCase);
        int open = layer.IndexOf('(');
        int close = layer.LastIndexOf(')');
        if (open < 0 || close <= open) return false;
        var parts = SplitTopLevel(layer[(open + 1)..close]);
        if (parts.Count == 0) return false;
        // Defaults: ellipse farthest-corner at center.
        bool circle = false;
        bool explicitSize = false;
        double sa = 0, sb = 0;
        bool saPct = false, sbPct = false;
        string keyword = "farthest-corner";
        AtPosition at = new(50, false, 50, false);
        int firstStop = 0;
        var head = parts[0].Trim();
        if (IsRadialHead(head))
        {
            firstStop = 1;
            string sizePart = head, posPart = "";
            int atIndex = IndexOfAt(head);
            if (atIndex >= 0) { sizePart = head[..atIndex].Trim(); posPart = head[(atIndex + 4)..].Trim(); }
            if (!TryParseRadialSize(sizePart, out circle, out explicitSize, out sa, out sb, out saPct, out sbPct, out keyword)) return false;
            if (posPart.Length > 0 && !TryParseGradientPosition(posPart, out at)) return false;
        }
        if (!TryParseStops(parts, firstStop, out var stops)) return false;
        double cx = rect.Left + (at.XPx ? at.X : at.X / 100 * rect.Width);
        double cy = rect.Top + (at.YPx ? at.Y : at.Y / 100 * rect.Height);
        double dl = cx - rect.Left, dr = rect.Right - cx, dt = cy - rect.Top, db = rect.Bottom - cy;
        // Unit-space radii (rx, ry); r1 is the reference point's
        // unit norm, so the reference sits exactly at t = 1; Rdev
        // is its device distance, which px stops resolve against
        // (exact along that ray and for every circle case; a smooth
        // homothetic approximation elsewhere on ellipses).
        double rx, ry, r1, rDev;
        if (explicitSize)
        {
            if (circle)
            {
                if (saPct || sa <= 0) return false;
                rx = ry = sa;
            }
            else
            {
                rx = saPct ? sa / 100 * rect.Width : sa;
                ry = sbPct ? sb / 100 * rect.Height : sb;
                if (rx <= 0 || ry <= 0) return false;
            }
            r1 = 1;
            rDev = circle ? rx : Math.Max(rx, ry);
        }
        else if (circle)
        {
            double r = keyword switch
            {
                "closest-side" => Math.Min(Math.Min(dl, dr), Math.Min(dt, db)),
                "farthest-side" => Math.Max(Math.Max(dl, dr), Math.Max(dt, db)),
                "closest-corner" => CornerDistance(dl, dr, dt, db, false),
                _ => CornerDistance(dl, dr, dt, db, true),
            };
            if (r <= 0) return FillSolid(canvas, rect, stops);
            rx = ry = r;
            r1 = 1;
            rDev = r;
        }
        else
        {
            if (keyword == "closest-side") { rx = Math.Min(dl, dr); ry = Math.Min(dt, db); }
            else { rx = Math.Max(dl, dr); ry = Math.Max(dt, db); }
            if (rx <= 0 || ry <= 0) return FillSolid(canvas, rect, stops);
            // Exact device offsets of the defining corner or side
            // midpoint; r1 is its unit-space norm.
            double refDx, refDy;
            if (keyword is "closest-side" or "farthest-side")
            {
                bool far = keyword == "farthest-side";
                double best = far ? -1 : double.MaxValue;
                refDx = rx; refDy = 0;
                foreach (var (ox, oy) in new[] { (-dl, 0.0), (dr, 0.0), (0.0, -dt), (0.0, db) })
                {
                    double norm = (ox / rx) * (ox / rx) + (oy / ry) * (oy / ry);
                    if ((far && norm > best) || (!far && norm < best)) { best = norm; refDx = ox; refDy = oy; }
                }
            }
            else
            {
                bool far = keyword != "closest-corner";
                double best = far ? -1 : double.MaxValue;
                refDx = rx; refDy = ry;
                foreach (var (sx, sy) in new[] { (-1.0, -1.0), (1.0, -1.0), (-1.0, 1.0), (1.0, 1.0) })
                {
                    double ox = sx < 0 ? -dl : dr;
                    double oy = sy < 0 ? -dt : db;
                    double norm = (ox / rx) * (ox / rx) + (oy / ry) * (oy / ry);
                    if ((far && norm > best) || (!far && norm < best)) { best = norm; refDx = ox; refDy = oy; }
                }
            }
            r1 = Math.Sqrt((refDx / rx) * (refDx / rx) + (refDy / ry) * (refDy / ry));
            rDev = Math.Sqrt(refDx * refDx + refDy * refDy);
        }
        if (r1 <= 0 || rDev <= 0) return FillSolid(canvas, rect, stops);
        var fractions = ResolveFractions(stops, rDev);
        var colors = stops.Select(s => s.Color).ToArray();
        BrowserDebugLog.Log("gradient", $"radial c=({cx:F1},{cy:F1}) rx={rx:F1} ry={ry:F1} r1={r1:F3} rDev={rDev:F1} frac=[{string.Join(",", fractions.Select(f => f.ToString("F3")))}] cols={colors.Length} rep={repeating}");
        // Unit-space mapping via the shader local matrix: scale
        // up by the radii about the center, so a unit shader circle
        // lands on the ending shape. (The reciprocal direction
        // magnifies device offsets and clamps everything to the end
        // color; verified against an isolated probe.)
        SKShader shader;
        SKShaderTileMode tile = SKShaderTileMode.Clamp;
        double f0 = fractions[0], f1 = fractions[^1];
        bool circular = Math.Abs(rx - ry) < 1e-9;
        if (!repeating && circular)
        {
            // Circles need no unit-space mapping: the ending radius
            // is the device radius and fraction 1 lands on it.
            shader = SKShader.CreateRadialGradient(
                new SKPoint((float)cx, (float)cy), (float)rDev,
                colors, fractions.Select(f => (float)f).ToArray(), tile);
        }
        else
        {
            var local = new SKMatrix((float)rx, 0, (float)(cx - rx * cx),
                0, (float)ry, (float)(cy - ry * cy), 0, 0, 1);
            if (repeating && f1 > f0)
            {
                double span = f1 - f0;
                var normed = fractions.Select(f => (float)((f - f0) / span)).ToArray();
                shader = SKShader.CreateTwoPointConicalGradient(
                    new SKPoint((float)cx, (float)cy), (float)(f0 * r1),
                    new SKPoint((float)cx, (float)cy), (float)(f1 * r1),
                    colors, normed, SKShaderTileMode.Repeat, local);
            }
            else
            {
                shader = SKShader.CreateTwoPointConicalGradient(
                    new SKPoint((float)cx, (float)cy), 0,
                    new SKPoint((float)cx, (float)cy), (float)r1,
                    colors, fractions.Select(f => (float)f).ToArray(), tile, local);
            }
        }
        using (shader)
        using (var paint = new SKPaint { Shader = shader, IsAntialias = true })
            canvas.DrawRect(rect, paint);
        return true;
    }

    private static bool FillSolid(SKCanvas canvas, SKRect rect, List<Stop> stops)
    {
        // A degenerate ending shape renders as the last color.
        using var paint = new SKPaint { Color = stops[^1].Color, IsAntialias = true };
        canvas.DrawRect(rect, paint);
        return true;
    }

    private static double CornerDistance(double dl, double dr, double dt, double db, bool far)
    {
        double best = far ? -1 : double.MaxValue;
        foreach (var (cx, cy) in new[] { (dl, dt), (dr, dt), (dl, db), (dr, db) })
        {
            double d = Math.Sqrt(cx * cx + cy * cy);
            if ((far && d > best) || (!far && d < best)) best = d;
        }
        return best;
    }

    private static bool IsRadialHead(string head)
    {
        if (IndexOfAt(head) >= 0) return true;
        var first = head.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        var lower = first.ToLowerInvariant();
        if (lower is "circle" or "ellipse" or "closest-side" or "closest-corner" or "farthest-side" or "farthest-corner") return true;
        return TryParsePosition(first, out _, out _);
    }

    private static int IndexOfAt(string head)
    {
        int i = head.IndexOf(" at ", StringComparison.OrdinalIgnoreCase);
        if (i >= 0) return i;
        return head.StartsWith("at ", StringComparison.OrdinalIgnoreCase) ? -4 : -1;
    }

    private static bool TryParseRadialSize(string text, out bool circle, out bool isExplicit,
        out double a, out double b, out bool aPct, out bool bPct, out string keyword)
    {
        circle = false; isExplicit = false;
        a = b = 0; aPct = bPct = false;
        keyword = "farthest-corner";
        var tokens = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return true;
        bool IsShape(string t) => t.Equals("circle", StringComparison.OrdinalIgnoreCase) || t.Equals("ellipse", StringComparison.OrdinalIgnoreCase);
        bool IsKeyword(string t) => t.Equals("closest-side", StringComparison.OrdinalIgnoreCase)
            || t.Equals("closest-corner", StringComparison.OrdinalIgnoreCase)
            || t.Equals("farthest-side", StringComparison.OrdinalIgnoreCase)
            || t.Equals("farthest-corner", StringComparison.OrdinalIgnoreCase);
        var rest = new List<string>();
        foreach (var token in tokens)
        {
            if (IsShape(token)) { circle = token.StartsWith("c", StringComparison.OrdinalIgnoreCase); continue; }
            rest.Add(token);
        }
        if (rest.Count == 0) return true;
        if (rest.Count == 1 && IsKeyword(rest[0])) { keyword = rest[0].ToLowerInvariant(); return true; }
        if (rest.Count > 2 || rest.Any(IsKeyword)) return false;
        var lens = new List<(double Value, bool Percent)>();
        foreach (var token in rest)
        {
            if (!TryParsePosition(token, out var value, out var percent) || value < 0) return false;
            lens.Add((value, percent));
        }
        isExplicit = true;
        a = lens[0].Value; aPct = lens[0].Percent;
        if (lens.Count == 1)
        {
            if (circle) { b = a; bPct = aPct; }
            else return false;
        }
        else
        {
            if (circle) return false;
            b = lens[1].Value; bPct = lens[1].Percent;
        }
        return true;
    }

    private static bool TryParseGradientPosition(string text, out AtPosition at)
    {
        at = new AtPosition(50, false, 50, false);
        var tokens = text.Replace(",", " ").Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length is 0 or > 2) return false;
        if (tokens.Length == 1)
        {
            string t = tokens[0];
            if (t.Equals("top", StringComparison.OrdinalIgnoreCase)) { at = new AtPosition(50, false, 0, false); return true; }
            if (t.Equals("bottom", StringComparison.OrdinalIgnoreCase)) { at = new AtPosition(50, false, 100, false); return true; }
            if (TryAxisX(t, out var x, out var xpx)) { at = new AtPosition(x, xpx, 50, false); return true; }
            if (TryAxisY(t, out var y, out var ypx)) { at = new AtPosition(50, false, y, ypx); return true; }
            return false;
        }
        string first = tokens[0], second = tokens[1];
        if ((first.Equals("top", StringComparison.OrdinalIgnoreCase) || first.Equals("bottom", StringComparison.OrdinalIgnoreCase))
            && (second.Equals("left", StringComparison.OrdinalIgnoreCase) || second.Equals("right", StringComparison.OrdinalIgnoreCase) || second.Equals("center", StringComparison.OrdinalIgnoreCase)))
            (first, second) = (second, first);
        if (!TryAxisX(first, out var fx, out var fpx)) return false;
        if (!TryAxisY(second, out var fy, out var fpy)) return false;
        at = new AtPosition(fx, fpx, fy, fpy);
        return true;
    }

    private static bool TryAxisX(string t, out double v, out bool px)
    {
        v = 0; px = false;
        switch (t.ToLowerInvariant())
        {
            case "left": v = 0; return true;
            case "center": v = 50; return true;
            case "right": v = 100; return true;
        }
        if (TryParsePosition(t, out v, out var percent)) { px = !percent; return true; }
        return false;
    }

    private static bool TryAxisY(string t, out double v, out bool px)
    {
        v = 0; px = false;
        switch (t.ToLowerInvariant())
        {
            case "top": v = 0; return true;
            case "center": v = 50; return true;
            case "bottom": v = 100; return true;
        }
        if (TryParsePosition(t, out v, out var percent)) { px = !percent; return true; }
        return false;
    }

    private static bool TryPaintConic(SKCanvas canvas, SKRect rect, string layer)
    {
        bool repeating = layer.StartsWith("repeating-conic-gradient(", StringComparison.OrdinalIgnoreCase);
        int open = layer.IndexOf('(');
        int close = layer.LastIndexOf(')');
        if (open < 0 || close <= open) return false;
        var parts = SplitTopLevel(layer[(open + 1)..close]);
        if (parts.Count == 0) return false;
        double fromDeg = 0;
        AtPosition at = new(50, false, 50, false);
        int firstStop = 0;
        var head = parts[0].Trim();
        if (head.IndexOf("from ", StringComparison.OrdinalIgnoreCase) >= 0 || IndexOfAt(head) >= 0)
        {
            firstStop = 1;
            var tokens = head.Replace(",", " ").Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (tokens[i].Equals("from", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= tokens.Length || !TryParseAngle(tokens[i + 1], out var deg)) return false;
                    fromDeg = deg;
                    i++;
                }
                else if (tokens[i].Equals("at", StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryParseGradientPosition(string.Join(" ", tokens[(i + 1)..]), out at)) return false;
                    break;
                }
                else return false;
            }
        }
        // Stops resolve in turns (angle/360, percent/100, bare 0).
        // px positions are invalid on a conic and fail the layer.
        var turnStops = new List<Stop>();
        for (int i = firstStop; i < parts.Count; i++)
        {
            var tokens = Tokenize(parts[i]);
            if (tokens.Count == 0 || FragmentPainter.ParseColor(tokens[0]) is not { } color) return false;
            var turnPositions = new List<(double Value, bool Percent)>();
            for (int t = 1; t < tokens.Count && turnPositions.Count < 2; t++)
            {
                if (TryParseAngle(tokens[t], out var deg)) turnPositions.Add((deg / 3.6, true));
                else if (TryParsePosition(tokens[t], out var value, out var percent) && (percent || value == 0)) turnPositions.Add((value, percent));
                else return false;
            }
            if (turnPositions.Count == 0) turnStops.Add(new Stop(color, null, true));
            else foreach (var (value, percent) in turnPositions) turnStops.Add(new Stop(color, value, percent));
        }
        if (turnStops.Count == 0) return false;
        if (turnStops.Count == 1) turnStops.Add(turnStops[0]);
        var fractions = ResolveFractions(turnStops, 1.0);
        var colors = turnStops.Select(s => s.Color).ToArray();
        double[] positions = fractions.ToArray();
        SKColor[] ordered = colors;
        SKShaderTileMode tile = SKShaderTileMode.Clamp;
        if (repeating)
        {
            double span = positions[^1] - positions[0];
            if (span <= 0) return FillSolid(canvas, rect, turnStops);
            positions = positions.Select(p => (p - positions[0]) / span).ToArray();
            tile = SKShaderTileMode.Repeat;
        }
        float cx = (float)(rect.Left + (at.XPx ? at.X : at.X / 100 * rect.Width));
        float cy = (float)(rect.Top + (at.YPx ? at.Y : at.Y / 100 * rect.Height));
        // Skia's sweep window starts at 3 o'clock; CSS starts at 12
        // and adds `from` clockwise. Rotating the window itself
        // mis-samples the seam (a negative start reads t = 1 at
        // the seam pixel), so keep the window at (0, 360) and rotate
        // the shader instead; verified against an isolated probe.
        var local = SKMatrix.CreateRotationDegrees((float)(fromDeg - 90), cx, cy);
        using var shader = SKShader.CreateSweepGradient(
            new SKPoint(cx, cy), ordered, positions.Select(p => (float)p).ToArray(), tile,
            0, 360, local);
        using var paint = new SKPaint { Shader = shader, IsAntialias = true };
        canvas.DrawRect(rect, paint);
        return true;
    }

    private static bool TryParseStops(List<string> parts, int firstStop, out List<Stop> stops)
    {
        stops = new List<Stop>();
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

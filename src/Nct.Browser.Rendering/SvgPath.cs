using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// The SVG path-data parser: the full command set (M L H V C S Q T A Z,
/// absolute and relative, implicit repetition, sign/dot-separated numbers)
/// translated to an SKPath, including the endpoint-to-centre arc conversion
/// from the SVG specification. Malformed data stops the path at the bad
/// token rather than throwing — a broken path paints what parsed, like a
/// browser's error recovery at this scale.
/// </summary>
public static class SvgPath
{
    public static SKPath Parse(string data)
    {
        var path = new SKPath();
        var tokens = Tokenize(data);
        var i = 0;
        double cx = 0, cy = 0;          // current point
        double sx = 0, sy = 0;          // subpath start
        double pcx = 0, pcy = 0;        // previous cubic control point
        double pqx = 0, pqy = 0;        // previous quadratic control point
        var prev = '\0';                // previous command letter
        var command = '\0';

        bool Has() => i < tokens.Count && tokens[i] is double;
        double Num() => (double)tokens[i++];

        while (i < tokens.Count)
        {
            if (tokens[i] is char letter) { command = letter; i++; }
            else if (command == '\0') break;
            var relative = char.IsLower(command);
            var cmd = char.ToUpperInvariant(command);
            if (cmd != 'S' && cmd != 'C') { /* reflection resets below by prev */ }
            switch (cmd)
            {
                case 'Z':
                    path.Close();
                    cx = sx; cy = sy;
                    command = '\0';
                    break;
                case 'M':
                {
                    if (!Has()) { command = '\0'; break; }
                    var x = Num(); if (!Has()) { command = '\0'; break; } var y = Num();
                    if (relative) { x += cx; y += cy; }
                    path.MoveTo((float)x, (float)y);
                    cx = sx = x; cy = sy = y;
                    command = relative ? 'l' : 'L'; // implicit pairs are lineto
                    break;
                }
                case 'L':
                {
                    if (!Has()) { command = '\0'; break; }
                    var x = Num(); if (!Has()) { command = '\0'; break; } var y = Num();
                    if (relative) { x += cx; y += cy; }
                    path.LineTo((float)x, (float)y);
                    cx = x; cy = y;
                    break;
                }
                case 'H':
                {
                    if (!Has()) { command = '\0'; break; }
                    var x = Num();
                    if (relative) x += cx;
                    path.LineTo((float)x, (float)cy);
                    cx = x;
                    break;
                }
                case 'V':
                {
                    if (!Has()) { command = '\0'; break; }
                    var y = Num();
                    if (relative) y += cy;
                    path.LineTo((float)cx, (float)y);
                    cy = y;
                    break;
                }
                case 'C':
                {
                    if (!Has()) { command = '\0'; break; }
                    var x1 = Num(); if (!Has()) { command = '\0'; break; } var y1 = Num();
                    if (!Has()) { command = '\0'; break; } var x2 = Num(); if (!Has()) { command = '\0'; break; } var y2 = Num();
                    if (!Has()) { command = '\0'; break; } var x = Num(); if (!Has()) { command = '\0'; break; } var y = Num();
                    if (relative) { x1 += cx; y1 += cy; x2 += cx; y2 += cy; x += cx; y += cy; }
                    path.CubicTo((float)x1, (float)y1, (float)x2, (float)y2, (float)x, (float)y);
                    pcx = x2; pcy = y2; cx = x; cy = y;
                    break;
                }
                case 'S':
                {
                    if (!Has()) { command = '\0'; break; }
                    var x2 = Num(); if (!Has()) { command = '\0'; break; } var y2 = Num();
                    if (!Has()) { command = '\0'; break; } var x = Num(); if (!Has()) { command = '\0'; break; } var y = Num();
                    if (relative) { x2 += cx; y2 += cy; x += cx; y += cy; }
                    var x1 = (prev == 'C' || prev == 'S') ? 2 * cx - pcx : cx;
                    var y1 = (prev == 'C' || prev == 'S') ? 2 * cy - pcy : cy;
                    path.CubicTo((float)x1, (float)y1, (float)x2, (float)y2, (float)x, (float)y);
                    pcx = x2; pcy = y2; cx = x; cy = y;
                    break;
                }
                case 'Q':
                {
                    if (!Has()) { command = '\0'; break; }
                    var x1 = Num(); if (!Has()) { command = '\0'; break; } var y1 = Num();
                    if (!Has()) { command = '\0'; break; } var x = Num(); if (!Has()) { command = '\0'; break; } var y = Num();
                    if (relative) { x1 += cx; y1 += cy; x += cx; y += cy; }
                    path.QuadTo((float)x1, (float)y1, (float)x, (float)y);
                    pqx = x1; pqy = y1; cx = x; cy = y;
                    break;
                }
                case 'T':
                {
                    if (!Has()) { command = '\0'; break; }
                    var x = Num(); if (!Has()) { command = '\0'; break; } var y = Num();
                    if (relative) { x += cx; y += cy; }
                    var x1 = (prev == 'Q' || prev == 'T') ? 2 * cx - pqx : cx;
                    var y1 = (prev == 'Q' || prev == 'T') ? 2 * cy - pqy : cy;
                    path.QuadTo((float)x1, (float)y1, (float)x, (float)y);
                    pqx = x1; pqy = y1; cx = x; cy = y;
                    break;
                }
                case 'A':
                {
                    if (!Has()) { command = '\0'; break; }
                    var rx = Num(); if (!Has()) { command = '\0'; break; } var ry = Num();
                    if (!Has()) { command = '\0'; break; } var rotation = Num();
                    if (!Has()) { command = '\0'; break; } var largeArc = Num() != 0;
                    if (!Has()) { command = '\0'; break; } var sweep = Num() != 0;
                    if (!Has()) { command = '\0'; break; } var x = Num(); if (!Has()) { command = '\0'; break; } var y = Num();
                    if (relative) { x += cx; y += cy; }
                    ArcTo(path, cx, cy, rx, ry, rotation, largeArc, sweep, x, y);
                    cx = x; cy = y;
                    break;
                }
                default:
                    command = '\0';
                    break;
            }
            prev = cmd;
            if (cmd == 'Z') prev = '\0';
        }
        return path;
    }

    /// <summary>SVG 1.1 appendix F.6.5: endpoint to centre parameterization,
    /// then SKPath.ArcTo over the equivalent oval.</summary>
    private static void ArcTo(SKPath path, double x1, double y1, double rx, double ry,
        double rotationDeg, bool largeArc, bool sweep, double x2, double y2)
    {
        if (rx == 0 || ry == 0) { path.LineTo((float)x2, (float)y2); return; }
        if (x1 == x2 && y1 == y2) return;
        rx = Math.Abs(rx); ry = Math.Abs(ry);
        var phi = rotationDeg * Math.PI / 180.0;
        var cosPhi = Math.Cos(phi); var sinPhi = Math.Sin(phi);
        var dx = (x1 - x2) / 2; var dy = (y1 - y2) / 2;
        var x1p = cosPhi * dx + sinPhi * dy;
        var y1p = -sinPhi * dx + cosPhi * dy;
        var lambda = x1p * x1p / (rx * rx) + y1p * y1p / (ry * ry);
        if (lambda > 1) { var s = Math.Sqrt(lambda); rx *= s; ry *= s; }
        var num = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p;
        var den = rx * rx * y1p * y1p + ry * ry * x1p * x1p;
        var co = Math.Sqrt(Math.Max(0, num / den)) * (largeArc != sweep ? 1 : -1);
        var cxp = co * rx * y1p / ry;
        var cyp = -co * ry * x1p / rx;
        var centerX = cosPhi * cxp - sinPhi * cyp + (x1 + x2) / 2;
        var centerY = sinPhi * cxp + cosPhi * cyp + (y1 + y2) / 2;

        double Angle(double ux, double uy, double vx, double vy)
        {
            var dot = (ux * vx + uy * vy) / (Math.Sqrt(ux * ux + uy * uy) * Math.Sqrt(vx * vx + vy * vy));
            var angle = Math.Acos(Math.Clamp(dot, -1, 1));
            return (ux * vy - uy * vx) < 0 ? -angle : angle;
        }
        var startAngle = Angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
        var sweepAngle = Angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry);
        if (!sweep && sweepAngle > 0) sweepAngle -= 2 * Math.PI;
        if (sweep && sweepAngle < 0) sweepAngle += 2 * Math.PI;

        // Express as an axis-aligned oval plus rotation about the centre:
        // build the arc in unit space and let a matrix do the rest.
        var oval = new SKRect((float)(centerX - rx), (float)(centerY - ry), (float)(centerX + rx), (float)(centerY + ry));
        if (Math.Abs(rotationDeg % 360) < 0.001)
        {
            path.ArcTo(oval, (float)(startAngle * 180 / Math.PI), (float)(sweepAngle * 180 / Math.PI), false);
        }
        else
        {
            using var arc = new SKPath();
            arc.ArcTo(oval, (float)(startAngle * 180 / Math.PI), (float)(sweepAngle * 180 / Math.PI), false);
            var rotate = SKMatrix.CreateRotation((float)phi, (float)centerX, (float)centerY);
            arc.Transform(rotate);
            path.AddPath(arc);
        }
    }

    /// <summary>Tokens are command letters (char) and numbers (double). A sign
    /// or a second decimal point starts a new number without a separator.</summary>
    private static List<object> Tokenize(string data)
    {
        var tokens = new List<object>();
        var i = 0;
        while (i < data.Length)
        {
            var c = data[i];
            if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
            if (char.IsLetter(c)) { tokens.Add(c); i++; continue; }
            var start = i;
            if (c == '+' || c == '-') i++;
            var seenDot = false;
            while (i < data.Length)
            {
                var d = data[i];
                if (char.IsDigit(d)) { i++; continue; }
                if (d == '.' && !seenDot) { seenDot = true; i++; continue; }
                if ((d == 'e' || d == 'E') && i > start)
                {
                    i++;
                    if (i < data.Length && (data[i] == '+' || data[i] == '-')) i++;
                    continue;
                }
                break;
            }
            if (i == start) { i++; continue; } // stray character: skip it
            if (double.TryParse(data.AsSpan(start, i - start),
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var value))
                tokens.Add(value);
        }
        return tokens;
    }
}

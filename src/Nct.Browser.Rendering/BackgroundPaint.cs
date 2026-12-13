using System.Globalization;
using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// Background layer painting (CSS Backgrounds 3): the computed
/// background-image's layers painted over the background color and
/// below the border and content, in reverse list order (the first
/// layer is topmost). A layer is either a linear gradient (the
/// GradientBackground seam) or a url() image carried by the page's
/// collected resources -- background images are fetched by the same
/// collection pass as replaced images, keyed by BackgroundKey, so
/// the painter only ever sees decoded images. Each layer resolves
/// its own size, position, repeat, origin and clip from the
/// per-layer comma lists (cycled to the layer count): size is
/// auto/cover/contain/lengths against the positioning area (the
/// origin box); a position percentage aligns the same relative
/// point of image and area (an offset of (area - image) * p);
/// repeat tiles from the positioned first tile across the clip
/// box, with space distributing the slack between tiles and round
/// rescaling the tile to a whole count. background-attachment is
/// parsed by the cascade but not consumed here: fixed layers paint
/// as scroll in this slice.
/// </summary>
internal static class BackgroundPaint
{
    /// <summary>The collected-image store key for a node's
    /// background layer image (layer index in list order).</summary>
    public static string BackgroundKey(string nodeId, int layer) => nodeId + "\u0001bg" + layer.ToString(CultureInfo.InvariantCulture);

    /// <summary>The collected-image store key for a node's mask
    /// image (the mask slice's single layer).</summary>
    public static string MaskKey(string nodeId) => nodeId + "\u0001mask";

    /// <summary>Splits a background-image (or mask-image) value into
    /// its layers at top-level commas.</summary>
    public static List<string> SplitLayers(string value)
    {
        var layers = new List<string>();
        int depth = 0, start = 0; char quote = '\0';
        for (int i = 0; i <= value.Length; i++)
        {
            bool atEnd = i == value.Length;
            char c = atEnd ? '\0' : value[i];
            if (!atEnd)
            {
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c is '\'' or '"') quote = c;
                else if (c == '(') depth++;
                else if (c == ')') depth = Math.Max(0, depth - 1);
            }
            if (atEnd || (c == ',' && depth == 0 && quote == '\0'))
            {
                var part = value[start..i].Trim();
                if (part.Length > 0) layers.Add(part);
                start = i + 1;
            }
        }
        return layers;
    }

    /// <summary>The target of a url() layer, or null when the layer
    /// is not a url() (a gradient, none, or a form this slice does
    /// not fetch). Quotes are stripped; CSS escapes are not decoded.</summary>
    public static string? ExtractUrl(string layer)
    {
        var trimmed = layer.Trim();
        if (!trimmed.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) return null;
        int depth = 0; char quote = '\0'; int end = -1;
        for (int i = 3; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c is '\'' or '"') { quote = c; continue; }
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) { end = i; break; }
        }
        if (end < 0) return null;
        var inner = trimmed[4..end].Trim();
        if (inner.Length >= 2 && (inner[0] is '\'' or '"') && inner[^1] == inner[0]) inner = inner[1..^1];
        return inner.Length > 0 ? inner : null;
    }

    /// <summary>The rect the background color paints into: the
    /// border box, narrowed by the last layer's background-clip
    /// (the color is clipped by the bottom layer's clip). A clip of
    /// text is not resolved here and leaves the border box.</summary>
    public static SKRect ColorClipRect(Fragment fragment, SKRect borderBox, ComputedStyle? style)
    {
        var raw = style?.Get("background-clip");
        if (raw is null) return borderBox;
        var clips = SplitLayers(raw);
        if (clips.Count == 0) return borderBox;
        return BoxFor(clips[^1], fragment, borderBox);
    }

    /// <summary>The rounded path of a background clip rect: the
    /// border box's radii inset to the clip rect's own edges (a
    /// padding-box clip takes the padding-edge radii, a
    /// content-box clip the content-edge ones). Null when the box
    /// is square or the clip rect's corners come out square, in
    /// which case the caller clips with the rect itself. The
    /// caller owns the path. (Section 274.)</summary>
    public static SKPath? RoundedClipPath(SKRect clip, SKRect borderBox, BorderRadius radii)
    {
        if (radii.IsZero) return null;
        var inset = radii.Inset(
            clip.Left - borderBox.Left, clip.Top - borderBox.Top,
            borderBox.Right - clip.Right, borderBox.Bottom - clip.Bottom);
        return inset.IsZero ? null : inset.Path(clip);
    }

    /// <summary>Paints the fragment's background layers. The
    /// backgroundImages lookup is keyed by BackgroundKey; a null
    /// lookup (or a missing image) skips url() layers only --
    /// gradient layers always paint.</summary>
    public static void Paint(SKCanvas canvas, Fragment fragment, SKRect borderBox, ComputedStyle? style, Func<string, SKImage?>? backgroundImages)
        => Paint(canvas, fragment, borderBox, style, backgroundImages, null);

    public static void Paint(SKCanvas canvas, Fragment fragment, SKRect borderBox, ComputedStyle? style, Func<string, SKImage?>? backgroundImages, BorderRadius? corners)
    {

        var imageValue = style?.Get("background-image");
        if (imageValue is null) return;
        var layers = SplitLayers(imageValue);
        if (layers.Count == 0) return;
        int count = layers.Count;
        var sizes = LayerList(style?.Get("background-size"), count);
        var positions = LayerList(style?.Get("background-position"), count);
        var repeats = LayerList(style?.Get("background-repeat"), count);
        var origins = LayerList(style?.Get("background-origin"), count);
        var clips = LayerList(style?.Get("background-clip"), count);
        double fontSize = FontSizeOf(style);
        var radii = corners ?? BorderRadius.Resolve(style, borderBox, fontSize);
        for (int i = count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            if (layer.Equals("none", StringComparison.OrdinalIgnoreCase)) continue;
            var origin = BoxFor(origins[i], fragment, borderBox);
            var clip = BoxFor(clips[i], fragment, borderBox);
            if (ExtractUrl(layer) is not null)
            {
                var image = fragment.SourceNodeId is { } nodeId && backgroundImages is not null
                    ? backgroundImages(BackgroundKey(nodeId, i))
                    : null;
                if (image is null) continue;
                var (tileW, tileH) = ConcreteSize(sizes[i], image, origin, fontSize);
                if (tileW <= 0 || tileH <= 0) continue;
                var (offX, offY) = PositionOffset(positions[i], origin, tileW, tileH, fontSize);
                using var clipPath = RoundedClipPath(clip, borderBox, radii);
                PaintTiled(canvas, image, origin, tileW, tileH, offX, offY, repeats[i], clip, clipPath);
            }
            else
            {
                var (tileW, tileH) = GradientConcreteSize(sizes[i], origin, fontSize);
                if (tileW <= 0 || tileH <= 0) continue;
                var (offX, offY) = PositionOffset(positions[i], origin, tileW, tileH, fontSize);
                using var clipPath = RoundedClipPath(clip, borderBox, radii);
                PaintGradientTiled(canvas, layer, origin, tileW, tileH, offX, offY, repeats[i], clip, clipPath);
            }
        }
    }


    /// <summary>A per-layer comma list cycled to the layer count;
    /// a missing property yields the initial value per layer
    /// (the caller's index picks the default by property).</summary>
    private static List<string> LayerList(string? raw, int count)
    {
        var parts = raw is null ? new List<string>() : SplitLayers(raw);
        var result = new List<string>(count);
        for (int i = 0; i < count; i++)
            result.Add(parts.Count > 0 ? parts[i % parts.Count] : "");
        return result;
    }

    /// <summary>One of the three background boxes for a clip/origin
    /// keyword: border-box (the default for clip), padding-box
    /// (the default for origin), content-box. Unknown values (text)
    /// fall back to the border box.</summary>
    private static SKRect BoxFor(string keyword, Fragment fragment, SKRect borderBox)
    {
        var rect = keyword.Trim().ToLowerInvariant() switch
        {
            "content-box" => fragment.ContentBox,
            "padding-box" => fragment.PaddingBox ?? fragment.ContentBox,
            _ => (Rect?)null,
        };
        if (rect is { } r) return new SKRect((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height));
        return borderBox;
    }

    /// <summary>The concrete tile size of one layer: cover/contain
    /// scale the natural size to the positioning area; an explicit
    /// width/height pair resolves lengths and percentages against
    /// the area, with an auto axis following the natural ratio; a
    /// bare auto is the natural size.</summary>
    internal static (double W, double H) ConcreteSize(string? raw, SKImage image, SKRect area, double fontSize)
    {
        double iw = image.Width, ih = image.Height;
        if (iw <= 0 || ih <= 0) return (0, 0);
        var tokens = Tokens(raw ?? "");
        if (tokens.Count == 0) return (iw, ih);
        var head = tokens[0].ToLowerInvariant();
        if (head == "cover") { double s = Math.Max(area.Width / iw, area.Height / ih); return (iw * s, ih * s); }
        if (head == "contain") { double s = Math.Min(area.Width / iw, area.Height / ih); return (iw * s, ih * s); }
        double? w = SizeComponent(tokens[0], area.Width, fontSize);
        double? h = tokens.Count > 1 ? SizeComponent(tokens[1], area.Height, fontSize) : null;
        if (w is null && h is null) return (iw, ih);
        if (w is null) w = h!.Value * iw / ih;
        if (h is null) h = w.Value * ih / iw;
        return (w.Value, h.Value);
    }

    private static double? SizeComponent(string token, double basis, double fontSize)
    {
        var t = token.Trim().ToLowerInvariant();
        if (t == "auto") return null;
        if (t.EndsWith('%') && double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
            return basis * pct / 100;
        return ResolveLength(t, fontSize);
    }

    /// <summary>The first tile's offset from the positioning area's
    /// top-left, per the background-position grammar: one or two
    /// axis values (a percentage aligns the same relative point of
    /// image and area -- an offset of (area - image) * p), or the
    /// keyword-offset pair form (an offset from the named edge; a
    /// percentage offset there is of the free space too). An axis
    /// no token names is centered in the pair forms and zero when
    /// the value is empty (the property's initial 0% 0%).</summary>
    internal static (double X, double Y) PositionOffset(string? raw, SKRect area, double tileW, double tileH, double fontSize)
    {
        double freeX = area.Width - tileW, freeY = area.Height - tileH;
        var tokens = Tokens(raw ?? "");
        if (tokens.Count == 0) return (0, 0);
        double? x = null, y = null;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i].ToLowerInvariant();
            if (token is "left" or "right")
            {
                double off = 0;
                if (i + 1 < tokens.Count && OffsetComponent(tokens[i + 1], freeX, fontSize) is { } o) { off = o; i++; }
                x = token == "left" ? off : freeX - off;
            }
            else if (token is "top" or "bottom")
            {
                double off = 0;
                if (i + 1 < tokens.Count && OffsetComponent(tokens[i + 1], freeY, fontSize) is { } o) { off = o; i++; }
                y = token == "top" ? off : freeY - off;
            }
            else if (token == "center")
            {
                if (x is null) x = freeX / 2; else if (y is null) y = freeY / 2;
            }
            else if (OffsetComponent(token, x is null ? freeX : freeY, fontSize) is { } v)
            {
                if (x is null) x = v; else if (y is null) y = v;
            }
        }
        return (x ?? freeX / 2, y ?? freeY / 2);
    }

    /// <summary>A bare position component: a percentage of the free
    /// space, or a length. Null when the token is neither.</summary>
    private static double? OffsetComponent(string token, double free, double fontSize)
    {
        var t = token.Trim().ToLowerInvariant();
        if (t.EndsWith('%') && double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
            return free * pct / 100;
        return ResolveLength(t, fontSize);
    }

    private enum AxisRepeat { NoRepeat, Repeat, Space, Round }

    /// <summary>Tiles the image over the clip box from the
    /// positioned first tile, per the layer's repeat value.</summary>
    /// <summary>The concrete tile size of a gradient layer: a
    /// gradient has no intrinsic size, so an auto axis takes the
    /// positioning area's dimension and cover/contain fill the
    /// area; explicit lengths and percentages resolve against the
    /// area exactly as for images.</summary>
    private static (double W, double H) GradientConcreteSize(string? raw, SKRect area, double fontSize)
    {
        var tokens = Tokens(raw ?? "");
        if (tokens.Count == 0) return (area.Width, area.Height);
        var head = tokens[0].ToLowerInvariant();
        if (head is "cover" or "contain") return (area.Width, area.Height);
        double w = SizeComponent(tokens[0], area.Width, fontSize) ?? area.Width;
        double h = tokens.Count > 1 ? SizeComponent(tokens[1], area.Height, fontSize) ?? area.Height : area.Height;
        return (w, h);
    }

    /// <summary>Tiles a gradient layer over the clip box from the
    /// positioned first tile, per the layer's repeat value -- the
    /// gradient counterpart of PaintTiled. Before this, gradient
    /// layers ignored background-size, position and repeat entirely
    /// and filled the positioning area, so Mozilla's 400%-wide 2px
    /// striped underline gradient painted as two solid white blocks
    /// over the link text (render-fixes batch 2, cluster J1).</summary>
    private static void PaintGradientTiled(SKCanvas canvas, string layer, SKRect origin, double tileW, double tileH, double offX, double offY, string? repeatRaw, SKRect clip, SKPath? clipPath)
    {
        var (rx, ry) = RepeatModes(repeatRaw);
        var xs = AxisTiles(origin.Left, origin.Width, tileW, offX, rx, clip.Left, clip.Right);
        var ys = AxisTiles(origin.Top, origin.Height, tileH, offY, ry, clip.Top, clip.Bottom);
        if (xs.Count == 0 || ys.Count == 0) return;
        canvas.Save();
        if (clipPath is not null) canvas.ClipPath(clipPath);
        else canvas.ClipRect(clip);
        foreach (var (x, w) in xs)
            foreach (var (y, h) in ys)
                GradientBackground.TryPaintLayer(canvas, new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)), layer);
        canvas.Restore();
    }

    internal static void PaintTiled(SKCanvas canvas, SKImage image, SKRect origin, double tileW, double tileH, double offX, double offY, string? repeatRaw, SKRect clip, SKPath? clipPath = null)
    {
        var (rx, ry) = RepeatModes(repeatRaw);
        var xs = AxisTiles(origin.Left, origin.Width, tileW, offX, rx, clip.Left, clip.Right);
        var ys = AxisTiles(origin.Top, origin.Height, tileH, offY, ry, clip.Top, clip.Bottom);
        if (xs.Count == 0 || ys.Count == 0) return;
        canvas.Save();
        if (clipPath is not null) canvas.ClipPath(clipPath);
        else canvas.ClipRect(clip);

        foreach (var (x, w) in xs)
            foreach (var (y, h) in ys)
                canvas.DrawImage(image, new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)));
        canvas.Restore();
    }

    private static (AxisRepeat X, AxisRepeat Y) RepeatModes(string? raw)
    {
        var tokens = Tokens(raw ?? "");
        if (tokens.Count == 0) return (AxisRepeat.Repeat, AxisRepeat.Repeat);
        var first = tokens[0].ToLowerInvariant();
        if (first == "repeat-x") return (AxisRepeat.Repeat, AxisRepeat.NoRepeat);
        if (first == "repeat-y") return (AxisRepeat.NoRepeat, AxisRepeat.Repeat);
        AxisRepeat Mode(string t) => t switch
        {
            "no-repeat" => AxisRepeat.NoRepeat,
            "space" => AxisRepeat.Space,
            "round" => AxisRepeat.Round,
            _ => AxisRepeat.Repeat,
        };
        var x = Mode(first);
        var y = tokens.Count > 1 ? Mode(tokens[1].ToLowerInvariant()) : x;
        return (x, y);
    }

    /// <summary>The tile spans along one axis: repeat extends the
    /// positioned tile in both directions until the clip is
    /// covered; space fits a whole count and distributes the slack
    /// as gaps (a single fitting tile keeps its position); round
    /// rescales the tile so a whole count fills the area exactly.</summary>
    private static List<(double Start, double Size)> AxisTiles(double areaStart, double areaLen, double tileLen, double offset, AxisRepeat mode, double clipStart, double clipEnd)
    {
        var tiles = new List<(double, double)>();
        if (tileLen <= 0 || areaLen <= 0) return tiles;
        switch (mode)
        {
            case AxisRepeat.NoRepeat:
                tiles.Add((areaStart + offset, tileLen));
                break;
            case AxisRepeat.Space:
            {
                int n = (int)Math.Floor(areaLen / tileLen);
                if (n <= 1) { tiles.Add((areaStart + offset, tileLen)); break; }
                double gap = (areaLen - n * tileLen) / (n - 1);
                for (int i = 0; i < n; i++) tiles.Add((areaStart + i * (tileLen + gap), tileLen));
                break;
            }
            case AxisRepeat.Round:
            {
                int n = Math.Max(1, (int)Math.Round(areaLen / tileLen));
                double size = areaLen / n;
                for (int i = 0; i < n; i++) tiles.Add((areaStart + i * size, size));
                break;
            }
            default:
            {
                double start = areaStart + offset;
                double k = Math.Floor((clipStart - start) / tileLen);
                start += k * tileLen;
                for (double s = start; s < clipEnd; s += tileLen) tiles.Add((s, tileLen));
                break;
            }
        }
        return tiles;
    }

    private static List<string> Tokens(string raw) =>
        raw.Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>A CSS length in px: px and bare numbers directly,
    /// other units through the engine's length resolution with the
    /// element's font size (the root size stands at the initial
    /// 16, the painter's standing convention).</summary>
    private static double? ResolveLength(string token, double fontSize)
    {
        try { return CssLength.Parse(token).Resolve(new CssLengthContext(fontSize, 16, null, 0, 0)); }
        catch (FormatException) { return null; }
    }

    private static double FontSizeOf(ComputedStyle? style)
    {
        var raw = style?.Get("font-size");
        if (raw is null) return 16;
        try { return CssLength.Parse(raw).Resolve(new CssLengthContext(16, 16, 16, 0, 0)) ?? 16; }
        catch (FormatException) { return 16; }
    }
}

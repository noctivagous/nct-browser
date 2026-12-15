using System.Globalization;
using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// CSS visual effects, slice E (§112): the filter paintable-function
/// subset, clip-path basic shapes, linear-gradient masking, and
/// content-visibility — consumed at paint (FragmentPainter) and hit
/// testing (BrowserPageView.HitFragment) from the generic computed-style
/// string map (no cascade work: these properties already flow through).
///
/// Paint seam: an element carrying filter/clip/mask owns a run of
/// fragments (its own box fragment plus every descendant's, found by
/// walking BrowserDocument parents — the flat fragment list carries no
/// tree). FragmentPainter keeps one open effect stack across its paint
/// loop and syncs it to each fragment's chain by common prefix, so a
/// filter applies to the element's whole rendered group once (never
/// per-fragment: blur would double-apply). Order inside one element,
/// outermost first: mask, clip, then filter functions in reverse CSS
/// order (the last function is the outermost layer, so sequential
/// saveLayers compose exactly left-to-right). The clip sits OUTSIDE the
/// filter layers, so a same-element blur is cut by its own clip, per
/// spec (filter, then clip, then mask).
///
/// Recorded boundaries (NOT BUILT, never faked):
/// - backdrop-filter: built at the COMPOSITOR seam (G5), not here.
///   The paint model cannot snapshot the backdrop cheaply at this
///   paint seam (arbitrary canvas, incl. picture recording), so the
///   property stays ignored by the fragment paint: a backdrop-filter
///   element promotes to a compositor layer root, and the composite
///   filters the already-composited lower layers beneath it. There
///   are deliberately no Backdrop ops in the per-fragment chains.
/// - clip-path: url(...) referencing an SVG clipPath: SvgPainter has no
///   clip machinery (clip paths are listed as unsupported there), so
///   writing a parallel clipPath-unit mapping would be a second slice.
///   Unsupported shapes (round in inset(), geometry-box-only, unknown
///   functions) drop to no-clipping, per the invalid-declaration rule.
/// - mask/mask-image: linear-gradient (and repeating-linear-gradient)
///   layers only, plus a bare gradient in the mask shorthand; url() and
///   image masks are ignored. Luminance mode is supported via
///   mask-mode (stop luminance precomputed into the alpha ramp).
/// - content-visibility: auto renders normally; off-screen skipping is
///   not implemented (content is never lost). hidden skips paint and
///   hit-testing for the whole subtree; layout still generates (and
///   sizes) the boxes, so the layout cost is unchanged.
/// - Filtered groups re-open per contiguous run: a positioned
///   descendant paints after its in-flow siblings (appended at the end
///   of the fragment list), so it filters in its own layer rather than
///   with its ancestor's group. Colour filters are unaffected (they
///   commute); a lone blurred positioned child blurs alone.
/// - Snapshot paints (gate-free, document-less) skip effects: without
///   the document there is no ancestry to group by, and per-fragment
///   application would double-apply. The next gated paint is correct.
/// - Shadow trees: chains walk Node.Parent, which stops at a detached
///   shadow root, so a host's filter/clip does not extend into its
///   shadow content; effects declared INSIDE a shadow tree work there.
/// - transform + filter: filtering happens in device pixels after the
///   transformed content is captured, so a blur under a non-uniform
///   transform blurs in device space rather than local space.
/// - visibility:hidden for HTML boxes is unimplemented (as before this
///   slice: such boxes still paint and hit-test normally); this slice
///   does not change that.
/// </summary>
public static class CssVisualEffects
{
    public enum EffectKind { Filter, Clip, Mask, Opacity }

    public enum FilterKind
    {
        Brightness, Contrast, Saturate, Grayscale, Sepia, Invert, Opacity,
        HueRotate, Blur, DropShadow,
    }

    /// <summary>One parsed filter function. A/B/C meanings per kind:
    /// matrix kinds carry A = amount; HueRotate carries A = radians;
    /// Blur carries A = sigma; DropShadow carries A = dx, B = dy,
    /// C = sigma plus Color.</summary>
    public sealed record FilterFn(FilterKind Kind, float A, float B, float C, SKColor Color)
    {
        public SKPaint ToPaint() => Kind switch
        {
            FilterKind.Blur => new SKPaint { ImageFilter = SKImageFilter.CreateBlur(A, A) },
            FilterKind.DropShadow => new SKPaint { ImageFilter = SKImageFilter.CreateDropShadow(A, B, C, C, Color) },
            _ => new SKPaint { ColorFilter = SKColorFilter.CreateColorMatrix(ColorMatrix()) },
        };

        /// <summary>The same function as a composable image filter, so
        /// the compositor can apply a whole chain to a retained layer
        /// image in one draw (G5). Colour-matrix kinds wrap in
        /// CreateColorFilter; ordering is the caller's Compose chain.</summary>
        public SKImageFilter ToImageFilter() => Kind switch
        {
            FilterKind.Blur => SKImageFilter.CreateBlur(A, A),
            FilterKind.DropShadow => SKImageFilter.CreateDropShadow(A, B, C, C, Color),
            _ => SKImageFilter.CreateColorFilter(SKColorFilter.CreateColorMatrix(ColorMatrix())),
        };

        /// <summary>4x5 row-major colour matrix. Offsets are in the
        /// 0..1 component range (modern Skia colour filters run on
        /// unpremultiplied 0..1 floats); §112 pins contrast(0) at mid
        /// grey and invert() at the complemented colour.</summary>
        private float[] ColorMatrix() => Kind switch
        {
            FilterKind.Brightness => new float[]
                { A, 0, 0, 0, 0, 0, A, 0, 0, 0, 0, 0, A, 0, 0, 0, 0, 0, 1, 0 },
            FilterKind.Contrast => Offsets(A, (1 - A) / 2),
            FilterKind.Invert => Offsets(1 - 2 * A, A),
            FilterKind.Opacity => new float[]
                { 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, A, 0 },
            FilterKind.Saturate => SaturateMatrix(A),
            FilterKind.Grayscale => SaturateMatrix(1 - A),
            FilterKind.Sepia => SepiaMatrix(A),
            FilterKind.HueRotate => HueRotateMatrix(A),
            _ => throw new InvalidOperationException("No colour matrix for " + Kind),
        };

        private static float[] Offsets(float scale, float offset) => new float[]
            { scale, 0, 0, 0, offset, 0, scale, 0, 0, offset, 0, 0, scale, 0, offset, 0, 0, 0, 1, 0 };

        private static float[] SaturateMatrix(float s) => new float[]
        {
            0.213f + 0.787f * s, 0.715f - 0.715f * s, 0.072f - 0.072f * s, 0, 0,
            0.213f - 0.213f * s, 0.715f + 0.285f * s, 0.072f - 0.072f * s, 0, 0,
            0.213f - 0.213f * s, 0.715f - 0.715f * s, 0.072f + 0.928f * s, 0, 0,
            0, 0, 0, 1, 0,
        };

        private static float[] SepiaMatrix(float s)
        {
            float r(float m) => m * s;
            float id(float m) => (1 - s) + m * s;
            return new float[]
            {
                id(0.393f), r(0.769f), r(0.189f), 0, 0,
                r(0.349f), id(0.686f), r(0.168f), 0, 0,
                r(0.272f), r(0.534f), id(0.131f), 0, 0,
                0, 0, 0, 1, 0,
            };
        }

        private static float[] HueRotateMatrix(float radians)
        {
            float cos = (float)Math.Cos(radians), sin = (float)Math.Sin(radians);
            return new float[]
            {
                0.213f + cos * 0.787f - sin * 0.213f, 0.715f - cos * 0.715f - sin * 0.715f, 0.072f - cos * 0.072f + sin * 0.928f, 0, 0,
                0.213f - cos * 0.213f + sin * 0.143f, 0.715f + cos * 0.285f + sin * 0.140f, 0.072f - cos * 0.072f - sin * 0.283f, 0, 0,
                0.213f - cos * 0.213f - sin * 0.787f, 0.715f - cos * 0.715f + sin * 0.715f, 0.072f + cos * 0.928f + sin * 0.072f, 0, 0,
                0, 0, 0, 1, 0,
            };
        }
    }

    public abstract record ClipShape
    {
        public abstract SKPath ToPath();
        public abstract bool Contains(double x, double y);
    }

    internal sealed record RectClip(double X, double Y, double W, double H) : ClipShape
    {
        public override SKPath ToPath()
        {
            var path = new SKPath();
            if (W > 0 && H > 0)
                path.AddRect(new SKRect((float)X, (float)Y, (float)(X + W), (float)(Y + H)));
            return path;
        }

        public override bool Contains(double x, double y) =>
            x >= X && x < X + W && y >= Y && y < Y + H;
    }

    internal sealed record CircleClip(double Cx, double Cy, double R) : ClipShape
    {
        public override SKPath ToPath()
        {
            var path = new SKPath();
            if (R > 0) path.AddCircle((float)Cx, (float)Cy, (float)R);
            return path;
        }

        public override bool Contains(double x, double y)
        {
            if (R <= 0) return false;
            double dx = x - Cx, dy = y - Cy;
            return dx * dx + dy * dy <= R * R;
        }
    }

    internal sealed record EllipseClip(double Cx, double Cy, double Rx, double Ry) : ClipShape
    {
        public override SKPath ToPath()
        {
            var path = new SKPath();
            if (Rx > 0 && Ry > 0)
                path.AddOval(new SKRect((float)(Cx - Rx), (float)(Cy - Ry), (float)(Cx + Rx), (float)(Cy + Ry)));
            return path;
        }

        public override bool Contains(double x, double y)
        {
            if (Rx <= 0 || Ry <= 0) return false;
            double nx = (x - Cx) / Rx, ny = (y - Cy) / Ry;
            return nx * nx + ny * ny <= 1;
        }
    }

    internal sealed record PolygonClip(double[] Xs, double[] Ys, bool EvenOdd) : ClipShape
    {
        public override SKPath ToPath()
        {
            var path = new SKPath { FillType = EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding };
            if (Xs.Length >= 3)
            {
                var points = new SKPoint[Xs.Length];
                for (int i = 0; i < Xs.Length; i++)
                    points[i] = new SKPoint((float)Xs[i], (float)Ys[i]);
                path.AddPoly(points, true);
            }
            return path;
        }

        public override bool Contains(double x, double y)
        {
            if (EvenOdd)
            {
                // Ray cast: crossings of the +x ray toggle membership.
                bool inside = false;
                for (int i = 0, j = Xs.Length - 1; i < Xs.Length; j = i++)
                {
                    if ((Ys[i] > y) != (Ys[j] > y)
                        && x < (Xs[j] - Xs[i]) * (y - Ys[i]) / (Ys[j] - Ys[i]) + Xs[i])
                        inside = !inside;
                }
                return inside;
            }
            int winding = 0;
            for (int i = 0, j = Ys.Length - 1; i < Ys.Length; j = i++)
            {
                if (Ys[i] <= y && Ys[j] > y && IsLeft(Xs[j], Ys[j], Xs[i], Ys[i], x, y) > 0) winding++;
                else if (Ys[i] > y && Ys[j] <= y && IsLeft(Xs[j], Ys[j], Xs[i], Ys[i], x, y) < 0) winding--;
            }
            return winding != 0;
        }

        private static double IsLeft(double x0, double y0, double x1, double y1, double x, double y) =>
            (x1 - x0) * (y - y0) - (x - x0) * (y1 - y0);
    }

    /// <summary>A linear-gradient mask over the element's border box:
    /// the gradient line in local coordinates, stop fractions with
    /// stop alphas (stop alpha in alpha mode; luminance times alpha in
    /// luminance mode), and the local box. Repeating gradients store
    /// one period as Start..End with Repeat set.</summary>
    public sealed record MaskSpec(SKPoint Start, SKPoint End, float[] Fractions, float[] Alphas, Rect Box, bool Repeat)
    {
        public float AlphaAt(double x, double y)
        {
            double dx = End.X - Start.X, dy = End.Y - Start.Y;
            double len2 = dx * dx + dy * dy;
            double t = len2 <= 0 ? 1 : ((x - Start.X) * dx + (y - Start.Y) * dy) / len2;
            t = Repeat ? t - Math.Floor(t) : Math.Clamp(t, 0, 1);
            for (int i = 1; i < Fractions.Length; i++)
            {
                if (t <= Fractions[i] || i == Fractions.Length - 1)
                {
                    double f0 = Fractions[i - 1], f1 = Fractions[i];
                    double span = f1 - f0;
                    double k = span <= 0 ? 1 : (t - f0) / span;
                    return (float)(Alphas[i - 1] + (Alphas[i] - Alphas[i - 1]) * Math.Clamp(k, 0, 1));
                }
            }
            return Alphas[^1];
        }

        public SKShader ToDeviceShader(SKMatrix matrix)
        {
            var s = matrix.MapPoint(Start);
            var e = matrix.MapPoint(End);
            var colors = new SKColor[Alphas.Length];
            for (int i = 0; i < Alphas.Length; i++)
                colors[i] = new SKColor(255, 255, 255, (byte)Math.Round(Math.Clamp(Alphas[i], 0, 1) * 255));
            return SKShader.CreateLinearGradient(s, e, colors, Fractions,
                Repeat ? SKShaderTileMode.Repeat : SKShaderTileMode.Clamp);
        }

        public SKRect DeviceBox(SKMatrix matrix) =>
            matrix.MapRect(new SKRect((float)Box.X, (float)Box.Y,
                (float)(Box.X + Box.Width), (float)(Box.Y + Box.Height)));
    }

    public readonly record struct EffectOp(
        EffectKind Kind, string NodeId, int Ordinal,
        FilterFn? Filter, ClipShape? Clip, MaskSpec? Mask, SKMatrix Matrix,
        double Opacity = 1, ImageMaskSpec? ImageMask = null);

    /// <summary>A url() image mask over the element's border box:
    /// the collected-image key, the local box, the mask mode, and
    /// the raw size/position/repeat values (resolved against the
    /// image's natural size at push time, when the decoded image
    /// is in hand). The plane is pre-rendered in local box
    /// coordinates and applied with DstIn like the gradient
    /// mask.</summary>
    public sealed record ImageMaskSpec(string Key, Rect Box, bool Luminance, string? Size, string? Position, string? Repeat)
    {
        public SKRect DeviceBox(SKMatrix matrix) =>
            matrix.MapRect(new SKRect((float)Box.X, (float)Box.Y,
                (float)(Box.X + Box.Width), (float)(Box.Y + Box.Height)));
    }

    internal sealed record NodeChain(EffectOp[] Ops, bool Hidden)
    {
        public static readonly NodeChain Empty = new([], false);
    }

    public sealed class Plan
    {
        public required bool[] Skip;
        public required EffectOp[][] Chains;
        public required bool[] InFiltered;
    }

    /// <summary>True when any computed style carries an effect this
    /// slice consumes (a hidden content-visibility, a filter, a
    /// clip-path, a mask, or a group opacity below 1). The common
    /// no-effect document pays one style pass and no grouping work,
    /// mirroring CssTransform.</summary>
    public static bool UsesEffects(IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        foreach (var (_, style) in styles)
        {
            if (IsHiddenCv(style)) return true;
            if (!IsNone(style.Get("filter"))) return true;
            if (!IsNone(style.Get("clip-path"))) return true;
            if (!IsNone(style.Get("mask-image")) || !IsNone(style.Get("mask"))) return true;
            if (!IsNone(style.Get("-webkit-mask-image"))) return true;
            if (GroupOpacity(style) is not null) return true;
        }
        return false;
    }

    /// <summary>The element's group opacity: the parsed opacity
    /// value when it is a real number below 1 (0 included -- the
    /// group still forms and blends to nothing); null when the
    /// property is absent, invalid, or 1 or more (no group).</summary>
    private static double? GroupOpacity(ComputedStyle? style)
    {
        var raw = style?.Get("opacity");
        if (raw is null) return null;
        if (!double.TryParse(raw.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)) return null;
        if (double.IsNaN(value) || value >= 1) return null;
        return Math.Max(0, value);
    }

    /// <summary>Per-fragment effect chains for one paint. Needs the
    /// document for ancestry (an element's group is its subtree) and
    /// the composed transform map for device-space clip geometry.</summary>
    public static Plan BuildPlan(
        BrowserDocument document,
        IReadOnlyDictionary<string, ComputedStyle> styles,
        LayoutResult layout,
        IReadOnlyDictionary<string, SKMatrix>? transforms)
    {
        var boxes = new Dictionary<string, Rect>(StringComparer.Ordinal);
        foreach (var fragment in layout.Fragments)
        {
            if (fragment.Text is not null || fragment.SourceNodeId is not { } id) continue;
            if (boxes.TryGetValue(id, out var existing))
                boxes[id] = Union(existing, fragment.BorderBox);
            else
                boxes[id] = fragment.BorderBox;
        }

        var chains = new Dictionary<string, NodeChain>(StringComparer.Ordinal);
        NodeChain ChainOf(string nodeId)
        {
            if (chains.TryGetValue(nodeId, out var hit)) return hit;
            // A pseudo-element fragment's source id ("<origin>::after")
            // is not a document node: GetById fails on it, so the walk
            // below used to start from an empty chain and Extend's
            // null-node guard dropped the pseudo's own effects -- an
            // opacity:0 ::after painted at full strength (the
            // Gutenberg hover pill visible at rest, render-fixes
            // tranche 2026-12-13, cluster C). The pseudo's chain is
            // its origin element's chain extended by the pseudo's own
            // style, which the caller merged into the styles map.
            if (nodeId.IndexOf("::", StringComparison.Ordinal) is var pseudoAt and > 0)
            {
                var originChain = ChainOf(nodeId[..pseudoAt]);
                styles.TryGetValue(nodeId, out var pseudoStyle);
                var pseudoChain = pseudoStyle is null ? originChain : Extend(originChain, nodeId, pseudoStyle, boxes, transforms);
                chains[nodeId] = pseudoChain;
                return pseudoChain;
            }
            var stack = new List<string>();
            string? cursor = nodeId;
            while (cursor is not null && !chains.TryGetValue(cursor, out _))
            {
                stack.Add(cursor);
                cursor = document.GetById(cursor)?.Parent?.Id;
            }
            var acc = cursor is not null ? chains[cursor] : NodeChain.Empty;
            for (int k = stack.Count - 1; k >= 0; k--)
            {
                styles.TryGetValue(stack[k], out var style);
                acc = Extend(acc, stack[k], style, boxes, transforms);
                chains[stack[k]] = acc;
            }
            return acc;
        }

        var skip = new bool[layout.Fragments.Count];
        var result = new EffectOp[layout.Fragments.Count][];
        var inFiltered = new bool[layout.Fragments.Count];
        for (int i = 0; i < layout.Fragments.Count; i++)
        {
            var chain = layout.Fragments[i].SourceNodeId is { } id ? ChainOf(id) : NodeChain.Empty;
            skip[i] = chain.Hidden;
            result[i] = chain.Hidden ? [] : chain.Ops;
            bool filtered = false;
            foreach (var op in result[i])
                if (op.Kind == EffectKind.Filter) { filtered = true; break; }
            inFiltered[i] = filtered;
        }
        return new Plan { Skip = skip, Chains = result, InFiltered = inFiltered };
    }

    private static Rect Union(Rect a, Rect b)
    {
        double x1 = Math.Min(a.X, b.X), y1 = Math.Min(a.Y, b.Y);
        double x2 = Math.Max(a.X + a.Width, b.X + b.Width);
        double y2 = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new Rect(x1, y1, x2 - x1, y2 - y1);
    }

    private static NodeChain Extend(
        NodeChain parent,
        string? nodeId,
        ComputedStyle? style,
        IReadOnlyDictionary<string, Rect> boxes,
        IReadOnlyDictionary<string, SKMatrix>? transforms)
    {
        if (nodeId is null || style is null) return parent;
        bool hidden = parent.Hidden || IsHiddenCv(style);
        if (hidden) return new NodeChain([], true);
        var ops = new List<EffectOp>();
        SKMatrix matrix = transforms is not null && transforms.TryGetValue(nodeId, out var m) ? m : SKMatrix.Identity;
        // Group opacity is the element's outermost own op: the
        // element renders with its mask, clip and filters into the
        // group, and the group blends as a whole. Like the filter
        // it needs no own box, so it applies to box-less elements
        // too.
        if (GroupOpacity(style) is { } opacity)
            ops.Add(new EffectOp(EffectKind.Opacity, nodeId, 0, null, null, null, SKMatrix.Identity, opacity));
        if (boxes.TryGetValue(nodeId, out var box) && box.Width > 0 && box.Height > 0)
        {
            double fontSize = FontSizeOf(style);
            if (ParseImageMask(style, box, fontSize, nodeId) is { } imageMask)
                ops.Add(new EffectOp(EffectKind.Mask, nodeId, 0, null, null, null, matrix, ImageMask: imageMask));
            else if (ParseMask(style, box, fontSize) is { } mask)
                ops.Add(new EffectOp(EffectKind.Mask, nodeId, 0, null, null, mask, matrix));
            if (ParseClip(style.Get("clip-path"), box, fontSize) is { } clip)
                ops.Add(new EffectOp(EffectKind.Clip, nodeId, 0, null, clip, null, matrix));
        }
        // Without an own box fragment (a box-less element) a clip or
        // mask has no reference box to resolve percentages against, so
        // those drop; the filter below still groups the descendants.
        if (ParseFilter(style.Get("filter"), style) is { } filters)
            for (int k = filters.Count - 1; k >= 0; k--)
                ops.Add(new EffectOp(EffectKind.Filter, nodeId, k, filters[k], null, null, SKMatrix.Identity));
        if (ops.Count == 0) return parent.Hidden ? parent : new NodeChain(parent.Ops, false);
        var combined = new EffectOp[parent.Ops.Length + ops.Count];
        parent.Ops.CopyTo(combined, 0);
        // Within one element the opacity group is outermost, then
        // the mask, then the clip, then the filter functions in
        // reverse CSS order (already emitted so); the ancestor's
        // ops stay outside all of them.
        ops.CopyTo(combined, parent.Ops.Length);
        return new NodeChain(combined, false);
    }

    /// <summary>Syncs the canvas's open effect stack to the current
    /// fragment's chain by common prefix. Called between fragments, so
    /// no per-fragment transform save is open and nesting stays
    /// balanced across pushes, pops, culls and skips.</summary>
    public static void SyncPaint(SKCanvas canvas, List<EffectOp> open, EffectOp[] chain, Dictionary<EffectOp, SKImage?>? maskPlanes = null, Func<string, SKImage?>? maskImages = null)
    {
        int common = 0;
        while (common < open.Count && common < chain.Length && open[common].Equals(chain[common])) common++;
        for (int k = open.Count - 1; k >= common; k--) { Pop(canvas, open[k], maskPlanes); open.RemoveAt(k); }
        for (int k = common; k < chain.Length; k++) { Push(canvas, chain[k], maskPlanes, maskImages); open.Add(chain[k]); }
    }

    public static void PopAll(SKCanvas canvas, List<EffectOp> open, Dictionary<EffectOp, SKImage?>? maskPlanes = null)
    {
        for (int k = open.Count - 1; k >= 0; k--) Pop(canvas, open[k], maskPlanes);
        open.Clear();
    }

    private static void Push(SKCanvas canvas, EffectOp op, Dictionary<EffectOp, SKImage?>? maskPlanes = null, Func<string, SKImage?>? maskImages = null)
    {
        switch (op.Kind)
        {
            case EffectKind.Filter:
                using (var paint = op.Filter!.ToPaint())
                    canvas.SaveLayer(paint);
                break;
            case EffectKind.Opacity:
                using (var paint = new SKPaint { Color = new SKColor(255, 255, 255, (byte)Math.Round(255 * Math.Clamp(op.Opacity, 0, 1))) })
                    canvas.SaveLayer(paint);
                break;
            case EffectKind.Clip:
                canvas.Save();
                using (var path = op.Clip!.ToPath())
                {
                    if (!op.Matrix.IsIdentity) path.Transform(op.Matrix);
                    canvas.ClipPath(path, SKClipOperation.Intersect, true);
                }
                break;
            case EffectKind.Mask:
                canvas.SaveLayer();
                // A url() mask's plane is rendered now, at push
                // time, from the decoded image the lookup serves;
                // an image that has not arrived leaves a null
                // plane and the mask applies as fully transparent
                // (the element is hidden until its mask lands).
                if (op.ImageMask is { } imageMaskSpec && maskPlanes is not null)
                    maskPlanes[op] = maskImages?.Invoke(imageMaskSpec.Key) is { } maskImage
                        ? RenderMaskPlane(maskImage, imageMaskSpec)
                        : null;
                break;
            default:
                canvas.SaveLayer();
                break;
        }
    }

    private static void Pop(SKCanvas canvas, EffectOp op, Dictionary<EffectOp, SKImage?>? maskPlanes = null)
    {
        if (op.Kind == EffectKind.Mask && op.ImageMask is { } imageMask)
        {
            if (maskPlanes is not null && maskPlanes.TryGetValue(op, out var plane) && plane is not null)
            {
                var local = SKMatrix.Concat(op.Matrix, SKMatrix.CreateTranslation((float)imageMask.Box.X, (float)imageMask.Box.Y));
                using (var bitmap = SKBitmap.FromImage(plane))
                using (var shader = SKShader.CreateBitmap(bitmap, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, local))
                using (var paint = new SKPaint { Shader = shader, BlendMode = SKBlendMode.DstIn, IsAntialias = true })
                    canvas.DrawRect(imageMask.DeviceBox(op.Matrix), paint);
            }
            else
            {
                // No plane (the image has not arrived): the mask
                // is empty, so the whole group is discarded.
                using (var paint = new SKPaint { Color = new SKColor(0, 0, 0, 0), BlendMode = SKBlendMode.DstIn })
                    canvas.DrawRect(imageMask.DeviceBox(op.Matrix), paint);
            }
            canvas.Restore();
            return;
        }
        if (op.Kind == EffectKind.Mask)
        {
            using (var shader = op.Mask!.ToDeviceShader(op.Matrix))
            using (var paint = new SKPaint { Shader = shader, BlendMode = SKBlendMode.DstIn, IsAntialias = true })
                canvas.DrawRect(op.Mask.DeviceBox(op.Matrix), paint);
            canvas.Restore();
            return;
        }
        canvas.Restore();
    }

    // ================= hit testing =================

    /// <summary>Per-hit-test memo: parsed clips/masks and own boxes.
    /// Boxes build lazily on the first clipped/masked candidate, so
    /// points over plain content cost only the ancestor walk.</summary>
    public sealed class HitContext
    {
        public HitContext(
            BrowserDocument document,
            IReadOnlyDictionary<string, ComputedStyle> styles,
            LayoutResult layout,
            IReadOnlyDictionary<string, SKMatrix>? transforms)
        {
            Document = document;
            Styles = styles;
            Layout = layout;
            Transforms = transforms;
        }

        public BrowserDocument Document { get; }
        public IReadOnlyDictionary<string, ComputedStyle> Styles { get; }
        public LayoutResult Layout { get; }
        public IReadOnlyDictionary<string, SKMatrix>? Transforms { get; }

        private Dictionary<string, Rect>? boxes;
        private readonly Dictionary<string, ClipShape?> clips = new(StringComparer.Ordinal);
        private readonly Dictionary<string, MaskSpec?> masks = new(StringComparer.Ordinal);

        public Rect? BoxOf(string nodeId)
        {
            boxes ??= BuildBoxes();
            return boxes.TryGetValue(nodeId, out var box) ? box : null;
        }

        private Dictionary<string, Rect> BuildBoxes()
        {
            var result = new Dictionary<string, Rect>(StringComparer.Ordinal);
            foreach (var fragment in Layout.Fragments)
            {
                if (fragment.Text is not null || fragment.SourceNodeId is not { } id) continue;
                if (result.TryGetValue(id, out var existing))
                {
                    double x1 = Math.Min(existing.X, fragment.BorderBox.X);
                    double y1 = Math.Min(existing.Y, fragment.BorderBox.Y);
                    double x2 = Math.Max(existing.X + existing.Width, fragment.BorderBox.X + fragment.BorderBox.Width);
                    double y2 = Math.Max(existing.Y + existing.Height, fragment.BorderBox.Y + fragment.BorderBox.Height);
                    result[id] = new Rect(x1, y1, x2 - x1, y2 - y1);
                }
                else result[id] = fragment.BorderBox;
            }
            return result;
        }

        public ClipShape? ClipOf(string nodeId, ComputedStyle style, Rect box)
        {
            if (!clips.TryGetValue(nodeId, out var clip))
            {
                clip = ParseClip(style.Get("clip-path"), box, FontSizeOf(style));
                clips[nodeId] = clip;
            }
            return clip;
        }

        public MaskSpec? MaskOf(string nodeId, ComputedStyle style, Rect box)
        {
            if (!masks.TryGetValue(nodeId, out var mask))
            {
                mask = ParseMask(style, box, FontSizeOf(style));
                masks[nodeId] = mask;
            }
            return mask;
        }
    }

    /// <summary>True when the fragment survives content-visibility and
    /// every enclosing clip-path and mask at the page point (given in
    /// page coordinates, NOT pre-mapped: each clip owner maps through
    /// its own composed transform). Mirrors the paint seam, which bakes
    /// the same owner matrices into device-space clip paths.</summary>
    public static bool HitKept(HitContext context, Fragment fragment, double x, double y)
    {
        if (fragment.SourceNodeId is not { } id) return true;
        var node = context.Document.GetById(id);
        for (var cursor = node; cursor is not null; cursor = cursor.Parent)
        {
            if (!context.Styles.TryGetValue(cursor.Id, out var style)) continue;
            if (IsHiddenCv(style)) return false;
            bool wantsClip = !IsNone(style.Get("clip-path"));
            bool wantsMask = !IsNone(style.Get("mask-image")) || !IsNone(style.Get("mask"));
            if (!wantsClip && !wantsMask) continue;
            if (context.BoxOf(cursor.Id) is not { } box || box.Width <= 0 || box.Height <= 0) continue;
            var local = InverseMap(context.Transforms, cursor.Id, x, y);
            if (wantsClip && context.ClipOf(cursor.Id, style, box) is { } clip && !clip.Contains(local.X, local.Y))
                return false;
            if (wantsMask && context.MaskOf(cursor.Id, style, box) is { } mask && mask.AlphaAt(local.X, local.Y) < 0.5)
                return false;
        }
        return true;
    }

    private static SKPoint InverseMap(IReadOnlyDictionary<string, SKMatrix>? transforms, string nodeId, double x, double y)
    {
        if (transforms is not null && transforms.TryGetValue(nodeId, out var matrix)
            && !matrix.IsIdentity && matrix.TryInvert(out var inverse))
            return inverse.MapPoint(new SKPoint((float)x, (float)y));
        return new SKPoint((float)x, (float)y);
    }

    // ================= shared value helpers =================

    private static bool IsNone(string? raw) =>
        raw is null || raw.Trim().Length == 0 || raw.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

    private static bool IsHiddenCv(ComputedStyle? style) =>
        style?.Get("content-visibility")?.Trim().Equals("hidden", StringComparison.OrdinalIgnoreCase) == true;

    private static double FontSizeOf(ComputedStyle? style)
    {
        var raw = style?.Get("font-size");
        if (raw is null) return 16;
        try { return CssLength.Parse(raw).Resolve(new CssLengthContext(16, 16, 16, 0, 0)) ?? 16; }
        catch (FormatException) { return 16; }
    }

    /// <summary>Whitespace split at paren depth 0 (filter functions
    /// and shape arguments keep their parenthesised groups whole).</summary>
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

    private static List<string> SplitCommas(string source)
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

    /// <summary>A bare number or percentage as a raw multiplier
    /// (50% -&gt; 0.5). Single values only; anything else is invalid.</summary>
    private static bool TryAmount(string arg, out double value)
    {
        value = 0;
        var t = arg.Trim();
        if (t.Length == 0 || t.Any(char.IsWhiteSpace)) return false;
        if (t.EndsWith('%') && double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
        {
            value = p / 100;
            return true;
        }
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>A CSS length in pixels (px/em/calc via the engine, or
    /// a bare 0). Percentages are NOT lengths here (blur and shadow
    /// offsets reject them, so they void the declaration).</summary>
    private static bool TryPixelLength(string token, double fontSize, out double value)
    {
        value = 0;
        var t = token.Trim();
        if (t.Length == 0) return false;
        if (t == "0") return true;
        if (t.EndsWith('%')) return false;
        if (CssCalc.TryParse(token, out var calc)
            && calc.ResolveLength(new CssLengthContext(fontSize, fontSize, null, 0, 0)) is { } resolved
            && !double.IsNaN(resolved) && double.IsFinite(resolved))
        {
            value = resolved;
            return true;
        }
        return false;
    }

    /// <summary>A length or percentage: percentages return as
    /// fractions of 1 for the caller to scale against its box.</summary>
    private static bool TryLengthOrPercent(string token, double fontSize, out double value, out bool percent)
    {
        percent = false; value = 0;
        var t = token.Trim();
        if (t.Length == 0) return false;
        if (t.EndsWith('%') && double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
        {
            percent = true; value = p / 100;
            return true;
        }
        if (t == "0") return true;
        if (CssCalc.TryParse(token, out var calc)
            && calc.ResolveLength(new CssLengthContext(fontSize, fontSize, null, 0, 0)) is { } resolved
            && !double.IsNaN(resolved) && double.IsFinite(resolved))
        {
            value = resolved;
            return true;
        }
        return false;
    }

    /// <summary>An angle in radians: bare numbers are degrees, with
    /// deg/grad/rad/turn suffixes as in gradients.</summary>
    private static bool TryAngle(string token, out double radians)
    {
        radians = 0;
        var t = token.Trim().ToLowerInvariant();
        if (t.Length == 0) return false;
        (string Suffix, double Factor)[] units = [("deg", 1), ("grad", 0.9), ("rad", 180 / Math.PI), ("turn", 360)];
        foreach (var (suffix, factor) in units)
        {
            if (t.EndsWith(suffix, StringComparison.Ordinal)
                && double.TryParse(t[..^suffix.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                radians = value * factor * Math.PI / 180;
                return true;
            }
        }
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var bare))
        {
            radians = bare * Math.PI / 180;
            return true;
        }
        return false;
    }

    /// <summary>The first top-level comma layer of a list value.</summary>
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
        return value.Trim();
    }

    // ================= filter =================

    /// <summary>Parses the CSS filter chain in declaration order
    /// (first function first). Internal so the G5 compositor can
    /// promote a filtered element to a layer root and apply the
    /// chain at composite time from the same parse. A null style
    /// resolves font-relative lengths against the 16px default and
    /// currentcolor against black: the canvas-2D seam (G5), which
    /// has neither a cascade style nor an element color.</summary>
    internal static List<FilterFn>? ParseFilter(string? raw, ComputedStyle? style = null)
    {
        if (IsNone(raw)) return null;
        var result = new List<FilterFn>();
        foreach (var piece in Tokenize(raw!))
        {
            var fn = ParseFilterFn(piece, style, out bool valid);
            if (!valid) return null;
            if (fn is not null) result.Add(fn);
        }
        return result.Count == 0 ? null : result;
    }

    private static FilterFn? ParseFilterFn(string piece, ComputedStyle? style, out bool valid)
    {
        valid = true;
        int open = piece.IndexOf('(');
        if (open <= 0 || !piece.EndsWith(")")) { valid = false; return null; }
        string name = piece[..open].Trim().ToLowerInvariant();
        string args = piece[(open + 1)..^1];
        switch (name)
        {
            case "brightness":
            case "contrast":
            case "saturate":
            case "opacity":
                if (!TryAmount(args, out var plain)) { valid = false; return null; }
                plain = Math.Max(0, plain);
                if (name == "opacity") plain = Math.Min(1, plain);
                if (plain == 1) return null;
                return new FilterFn(name switch
                {
                    "brightness" => FilterKind.Brightness,
                    "contrast" => FilterKind.Contrast,
                    "saturate" => FilterKind.Saturate,
                    _ => FilterKind.Opacity,
                }, (float)plain, 0, 0, default);
            case "grayscale":
            case "sepia":
            case "invert":
                if (!TryAmount(args, out var clamped)) { valid = false; return null; }
                clamped = Math.Clamp(clamped, 0, 1);
                if (clamped == 0) return null;
                return new FilterFn(name switch
                {
                    "grayscale" => FilterKind.Grayscale,
                    "sepia" => FilterKind.Sepia,
                    _ => FilterKind.Invert,
                }, (float)clamped, 0, 0, default);
            case "hue-rotate":
                if (!TryAngle(args, out var radians)) { valid = false; return null; }
                if (Math.Abs(radians % (2 * Math.PI)) < 1e-9) return null;
                return new FilterFn(FilterKind.HueRotate, (float)radians, 0, 0, default);
            case "blur":
                if (!TryPixelLength(args.Trim(), FontSizeOf(style), out var radius)) { valid = false; return null; }
                if (radius < 0) { valid = false; return null; }
                if (radius == 0) return null;
                // Sigma follows the box-shadow convention (radius / 2).
                return new FilterFn(FilterKind.Blur, (float)(radius / 2), 0, 0, default);
            case "drop-shadow":
                return ParseDropShadow(args, style, out valid);
            default:
                // Unknown functions and url() (SVG filters are not
                // implemented) void the whole declaration.
                valid = false;
                return null;
        }
    }

    private static FilterFn? ParseDropShadow(string args, ComputedStyle? style, out bool valid)
    {
        valid = true;
        double fontSize = FontSizeOf(style);
        SKColor? color = null;
        var lengths = new List<double>();
        foreach (var token in Tokenize(args))
        {
            if (token.Equals("currentcolor", StringComparison.OrdinalIgnoreCase))
            {
                if (color is not null) { valid = false; return null; }
                color = FragmentPainter.ParseColor(style?.Get("color")) ?? SKColors.Black;
                continue;
            }
            if (FragmentPainter.ParseColor(token) is { } parsed)
            {
                if (color is not null) { valid = false; return null; }
                color = parsed;
                continue;
            }
            if (TryPixelLength(token, fontSize, out var length)) { lengths.Add(length); continue; }
            valid = false;
            return null;
        }
        // Offset-x, offset-y, optional blur; there is no spread radius
        // (a fourth length, or inset, voids the declaration).
        if (lengths.Count is < 2 or > 3) { valid = false; return null; }
        double blur = lengths.Count == 3 ? lengths[2] : 0;
        if (blur < 0) { valid = false; return null; }
        SKColor shadow = color ?? FragmentPainter.ParseColor(style?.Get("color")) ?? SKColors.Black;
        return new FilterFn(FilterKind.DropShadow, (float)lengths[0], (float)lengths[1], (float)(blur / 2), shadow);
    }

    /// <summary>Composes a parsed filter chain (declaration order,
    /// first function first) into one image filter: each function
    /// wraps the accumulation, so sequential draws compose exactly
    /// left to right like the painter's nested saveLayers. Shared
    /// by the compositor (layer and backdrop filters, G5) and the
    /// canvas-2D seam (G5): one mapping, never forked. The caller
    /// owns the returned filter; intermediates are native ref-held
    /// by the compose, so their wrappers are released here.</summary>
    internal static SKImageFilter ComposeImageFilters(List<FilterFn> chain)
    {
        var parts = new List<SKImageFilter>();
        try
        {
            SKImageFilter? acc = null;
            foreach (var fn in chain)
            {
                var f = fn.ToImageFilter();
                parts.Add(f);
                var next = acc is null ? f : SKImageFilter.CreateCompose(f, acc);
                if (!ReferenceEquals(next, f)) parts.Add(next);
                acc = next;
            }
            var result = acc ?? throw new InvalidOperationException("Empty filter chain.");
            foreach (var part in parts)
                if (!ReferenceEquals(part, result))
                    try { part.Dispose(); } catch { }
            return result;
        }
        catch
        {
            foreach (var part in parts)
                try { part.Dispose(); } catch { }
            throw;
        }
    }

    // ================= clip-path =================

    private static ClipShape? ParseClip(string? raw, Rect box, double fontSize)
    {
        if (IsNone(raw)) return null;
        var t = raw!.Trim();
        if (t.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) return null;
        if (t.StartsWith("inset(", StringComparison.OrdinalIgnoreCase) && t.EndsWith(")"))
            return ParseInset(t[6..^1], box, fontSize);
        if (t.StartsWith("circle(", StringComparison.OrdinalIgnoreCase) && t.EndsWith(")"))
            return ParseCircle(t[7..^1], box, fontSize);
        if (t.StartsWith("ellipse(", StringComparison.OrdinalIgnoreCase) && t.EndsWith(")"))
            return ParseEllipse(t[8..^1], box, fontSize);
        if (t.StartsWith("polygon(", StringComparison.OrdinalIgnoreCase) && t.EndsWith(")"))
            return ParsePolygon(t[8..^1], box, fontSize);
        // Geometry-box-only shapes and anything else: no clipping.
        return null;
    }

    private static ClipShape? ParseInset(string inner, Rect box, double fontSize)
    {
        var tokens = Tokenize(inner);
        if (tokens.Count is < 1 or > 4) return null;
        // Rounded corners need border-radius machinery this browser has
        // nowhere; a round inset drops to no clipping, honestly.
        if (tokens.Any(t => t.Equals("round", StringComparison.OrdinalIgnoreCase))) return null;
        var edges = new double[4];
        for (int i = 0; i < tokens.Count; i++)
        {
            if (!TryLengthOrPercent(tokens[i], fontSize, out var v, out var pct)) return null;
            // Index order top, right, bottom, left; vertical edges scale
            // against the height, horizontal against the width.
            bool vertical = i % 2 == 0;
            edges[i] = pct ? v * (vertical ? box.Height : box.Width) : v;
        }
        double top = edges[0], right = tokens.Count > 1 ? edges[1] : edges[0];
        double bottom = tokens.Count > 2 ? edges[2] : edges[0];
        double left = tokens.Count > 3 ? edges[3] : tokens.Count > 1 ? edges[1] : edges[0];
        return new RectClip(box.X + left, box.Y + top,
            box.Width - left - right, box.Height - top - bottom);
    }

    private static ClipShape? ParseCircle(string inner, Rect box, double fontSize)
    {
        var tokens = Tokenize(inner);
        if (tokens.Count == 0) return null;
        double cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
        double? radius = null;
        bool farthestSide = false;
        int i = 0;
        if (!tokens[0].Equals("at", StringComparison.OrdinalIgnoreCase))
        {
            var head = tokens[0].ToLowerInvariant();
            if (head == "closest-side") { i = 1; }
            else if (head == "farthest-side") { farthestSide = true; i = 1; }
            else
            {
                if (!TryLengthOrPercent(tokens[0], fontSize, out var v, out var pct)) return null;
                if (pct) radius = v * Math.Sqrt(box.Width * box.Width + box.Height * box.Height) / Math.Sqrt(2);
                else
                {
                    if (v < 0) return null;
                    radius = v;
                }
                i = 1;
            }
        }
        if (i < tokens.Count)
        {
            if (!tokens[i].Equals("at", StringComparison.OrdinalIgnoreCase)) return null;
            if (!TryPosition(tokens[(i + 1)..], box, fontSize, out cx, out cy)) return null;
        }
        double r = radius ?? (farthestSide
            ? Math.Max(Math.Max(Math.Abs(cx - box.X), Math.Abs(cx - (box.X + box.Width))),
                Math.Max(Math.Abs(cy - box.Y), Math.Abs(cy - (box.Y + box.Height))))
            : Math.Min(Math.Min(Math.Abs(cx - box.X), Math.Abs(cx - (box.X + box.Width))),
                Math.Min(Math.Abs(cy - box.Y), Math.Abs(cy - (box.Y + box.Height)))));
        return new CircleClip(cx, cy, r);
    }

    private static ClipShape? ParseEllipse(string inner, Rect box, double fontSize)
    {
        var tokens = Tokenize(inner);
        if (tokens.Count < 2) return null;
        double cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
        double? rx = ParseRadiusToken(tokens[0], true, box, cx, cy, fontSize, out bool rxSide, out bool rxFar);
        double? ry = ParseRadiusToken(tokens[1], false, box, cx, cy, fontSize, out bool rySide, out bool ryFar);
        if ((rx is null && !rxSide) || (ry is null && !rySide)) return null;
        int i = 2;
        if (i < tokens.Count)
        {
            if (!tokens[i].Equals("at", StringComparison.OrdinalIgnoreCase)) return null;
            if (!TryPosition(tokens[(i + 1)..], box, fontSize, out cx, out cy)) return null;
        }
        // A side keyword resolves against the final centre.
        if (rxSide) rx = SideExtent(cx, box.X, box.X + box.Width, rxFar);
        if (rySide) ry = SideExtent(cy, box.Y, box.Y + box.Height, ryFar);
        return new EllipseClip(cx, cy, rx ?? 0, ry ?? 0);
    }

    private static double SideExtent(double centre, double edge0, double edge1, bool far) =>
        far ? Math.Max(Math.Abs(centre - edge0), Math.Abs(centre - edge1))
            : Math.Min(Math.Abs(centre - edge0), Math.Abs(centre - edge1));

    private static double? ParseRadiusToken(
        string token, bool horizontal, Rect box, double cx, double cy, double fontSize,
        out bool isSide, out bool isFar)
    {
        isSide = false; isFar = false;
        var t = token.ToLowerInvariant();
        if (t is "closest-side" or "farthest-side")
        {
            isSide = true; isFar = t.StartsWith('f');
            return null;
        }
        if (!TryLengthOrPercent(token, fontSize, out var v, out var pct)) return null;
        if (!pct && v < 0) return null;
        if (pct) return v * (horizontal ? box.Width : box.Height);
        return v;
    }

    private static bool TryPosition(List<string> tokens, Rect box, double fontSize, out double x, out double y)
    {
        x = box.X + box.Width / 2; y = box.Y + box.Height / 2;
        if (tokens.Count == 1)
        {
            var t = tokens[0].ToLowerInvariant();
            if (t is "left") x = box.X;
            else if (t is "right") x = box.X + box.Width;
            else if (t is "top") y = box.Y;
            else if (t is "bottom") y = box.Y + box.Height;
            else if (t is "center") { }
            else if (TryLengthOrPercent(tokens[0], fontSize, out var v, out var pct))
                x = pct ? box.X + v * box.Width : box.X + v;
            else return false;
            return true;
        }
        if (tokens.Count == 2)
            return TryAxis(tokens[0], true, box, fontSize, ref x)
                && TryAxis(tokens[1], false, box, fontSize, ref y);
        return false;
    }

    private static bool TryAxis(string token, bool horizontal, Rect box, double fontSize, ref double slot)
    {
        var t = token.ToLowerInvariant();
        if (t is "center") { slot = horizontal ? box.X + box.Width / 2 : box.Y + box.Height / 2; return true; }
        if (horizontal && t is "left") { slot = box.X; return true; }
        if (horizontal && t is "right") { slot = box.X + box.Width; return true; }
        if (!horizontal && t is "top") { slot = box.Y; return true; }
        if (!horizontal && t is "bottom") { slot = box.Y + box.Height; return true; }
        if (TryLengthOrPercent(token, fontSize, out var v, out var pct))
        {
            slot = pct
                ? (horizontal ? box.X + v * box.Width : box.Y + v * box.Height)
                : (horizontal ? box.X + v : box.Y + v);
            return true;
        }
        return false;
    }

    private static ClipShape? ParsePolygon(string inner, Rect box, double fontSize)
    {
        var items = SplitCommas(inner);
        if (items.Count == 0) return null;
        bool evenOdd = true;
        int start = 0;
        var first = items[0].Trim().ToLowerInvariant();
        if (first is "nonzero" or "evenodd")
        {
            evenOdd = first == "evenodd";
            start = 1;
        }
        if (items.Count - start < 3) return null;
        var xs = new double[items.Count - start];
        var ys = new double[items.Count - start];
        for (int i = start; i < items.Count; i++)
        {
            var pair = Tokenize(items[i]);
            if (pair.Count != 2) return null;
            if (!TryLengthOrPercent(pair[0], fontSize, out var vx, out var px)) return null;
            if (!TryLengthOrPercent(pair[1], fontSize, out var vy, out var py)) return null;
            xs[i - start] = px ? box.X + vx * box.Width : box.X + vx;
            ys[i - start] = py ? box.Y + vy * box.Height : box.Y + vy;
        }
        return new PolygonClip(xs, ys, evenOdd);
    }

    // ================= mask =================

    /// <summary>Renders a url() mask's plane in local box
    /// coordinates: the image tiled over the box per the mask's
    /// size, position and repeat (the background layer math), at
    /// 1x user units. In luminance mode the plane's alpha becomes
    /// the tiles' luminance times their alpha.</summary>
    private static SKImage RenderMaskPlane(SKImage image, ImageMaskSpec spec)
    {
        int w = Math.Max(1, (int)Math.Ceiling(spec.Box.Width));
        int h = Math.Max(1, (int)Math.Ceiling(spec.Box.Height));
        using var surface = SKSurface.Create(new SKImageInfo(w, h));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var area = new SKRect(0, 0, w, h);
        var (tileW, tileH) = BackgroundPaint.ConcreteSize(spec.Size, image, area, 16);
        if (tileW > 0 && tileH > 0)
        {
            var (offX, offY) = BackgroundPaint.PositionOffset(spec.Position, area, tileW, tileH, 16);
            BackgroundPaint.PaintTiled(canvas, image, area, tileW, tileH, offX, offY, spec.Repeat, area);
        }
        var plane = surface.Snapshot();
        if (!spec.Luminance) return plane;
        using var lumSurface = SKSurface.Create(new SKImageInfo(w, h));
        var lumCanvas = lumSurface.Canvas;
        using var filter = SKColorFilter.CreateColorMatrix(new float[]
        {
            0, 0, 0, 0, 1,
            0, 0, 0, 0, 1,
            0, 0, 0, 0, 1,
            0.2126f, 0.7152f, 0.0722f, 0, 0,
        });
        using var paint = new SKPaint { ColorFilter = filter };
        lumCanvas.DrawImage(plane, 0, 0, paint);
        plane.Dispose();
        return lumSurface.Snapshot();
    }

    /// <summary>The element's url() image mask, when its
    /// mask-image (or -webkit-mask-image) first layer is a url():
    /// the collected-image key for this node, the border box, the
    /// mask mode and the raw size/position/repeat values. The
    /// mask shorthand's url() form is not read in this slice.</summary>
    private static ImageMaskSpec? ParseImageMask(ComputedStyle style, Rect box, double fontSize, string nodeId)
    {
        bool? luminance = style.Get("mask-mode")?.Trim().ToLowerInvariant() switch
        {
            null or "" or "alpha" or "match-source" => false,
            "luminance" => true,
            _ => null,
        };
        if (luminance is not bool lum) return null;
        var img = style.Get("mask-image") ?? style.Get("-webkit-mask-image");
        if (IsNone(img)) return null;
        var layer = FirstLayer(img!);
        if (BackgroundPaint.ExtractUrl(layer) is null) return null;
        var size = style.Get("mask-size") ?? style.Get("-webkit-mask-size");
        return new ImageMaskSpec(BackgroundPaint.MaskKey(nodeId), box, lum, size, style.Get("mask-position"), style.Get("mask-repeat"));
    }

    private static MaskSpec? ParseMask(ComputedStyle style, Rect box, double fontSize)
    {
        bool? luminance = style.Get("mask-mode")?.Trim().ToLowerInvariant() switch
        {
            null or "" or "alpha" or "match-source" => false,
            "luminance" => true,
            _ => null,
        };
        // An unknown mask-mode (e.g. a second layer list) voids the mask.
        if (luminance is not bool lum) return null;
        string? img = style.Get("mask-image") ?? style.Get("-webkit-mask-image");
        if (IsNone(img))
        {
            var shorthand = style.Get("mask");
            if (IsNone(shorthand)) return null;
            var bare = shorthand!.Trim();
            if (!bare.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase)
                && !bare.StartsWith("repeating-linear-gradient(", StringComparison.OrdinalIgnoreCase))
                return null;
            img = bare;
        }
        var layer = FirstLayer(img!);
        bool repeating = layer.StartsWith("repeating-linear-gradient(", StringComparison.OrdinalIgnoreCase);
        if (!repeating && !layer.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase)) return null;
        int open = layer.IndexOf('(');
        int close = layer.LastIndexOf(')');
        if (open < 0 || close <= open) return null;
        var parts = SplitCommas(layer[(open + 1)..close]);
        if (parts.Count == 0) return null;

        // Direction: a `to` side pair, an angle, or the default `to bottom`.
        double angleDeg = 180;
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
                    default: return null;
                }
            }
            if (dx == 0 && dy == 0) return null;
            // Corner directions resolve by angle (see the note on the
            // gradient seam below); axis directions are exact.
            angleDeg = (dx, dy) switch
            {
                (0, -1) => 0, (1, 0) => 90, (0, 1) => 180, (-1, 0) => 270,
                _ => Math.Atan2(dx, -dy) * 180 / Math.PI,
            };
        }
        else if (TryAngle(head, out var parsedAngle))
        {
            firstStop = 1;
            angleDeg = parsedAngle * 180 / Math.PI;
        }

        var colors = new List<SKColor>();
        var positions = new List<double>();
        var positionsArePercent = new List<bool>();
        for (int i = firstStop; i < parts.Count; i++)
        {
            var tokens = Tokenize(parts[i]);
            if (tokens.Count is < 1 or > 2) return null;
            if (FragmentPainter.ParseColor(tokens[0]) is not { } color) return null;
            colors.Add(color);
            if (tokens.Count == 2)
            {
                var pos = tokens[1].Trim();
                if (pos.EndsWith('%') && double.TryParse(pos[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                {
                    positions.Add(pct / 100);
                    positionsArePercent.Add(true);
                }
                else if (TryPixelLength(pos, fontSize, out var px))
                {
                    positions.Add(px);
                    positionsArePercent.Add(false);
                }
                else return null;
            }
            else
            {
                positions.Add(double.NaN);
                positionsArePercent.Add(true);
            }
        }
        if (colors.Count == 0) return null;
        if (colors.Count == 1) { colors.Add(colors[0]); positions.Add(1); positionsArePercent.Add(true); }

        double theta = angleDeg * Math.PI / 180;
        double sin = Math.Sin(theta), cos = Math.Cos(theta);
        double lineLength = Math.Abs(box.Width * sin) + Math.Abs(box.Height * cos);
        if (lineLength <= 0) return null;
        // Pixel positions resolve against the gradient line; missing
        // stops distribute evenly and the ramp clamps non-decreasing,
        // mirroring the background gradient seam.
        var fractions = new double[colors.Count];
        for (int i = 0; i < colors.Count; i++)
            fractions[i] = double.IsNaN(positions[i]) ? double.NaN
                : positionsArePercent[i] ? positions[i] : positions[i] / lineLength;
        if (double.IsNaN(fractions[0])) fractions[0] = 0;
        if (double.IsNaN(fractions[^1])) fractions[^1] = 1;
        int anchor = 0;
        for (int i = 1; i < fractions.Length; i++)
        {
            if (double.IsNaN(fractions[i])) continue;
            for (int j = anchor + 1; j < i; j++)
                fractions[j] = fractions[anchor] + (fractions[i] - fractions[anchor]) * (j - anchor) / (i - anchor);
            anchor = i;
        }
        for (int i = 1; i < fractions.Length; i++)
            if (fractions[i] < fractions[i - 1]) fractions[i] = fractions[i - 1];

        var alphas = new float[colors.Count];
        for (int i = 0; i < colors.Count; i++)
        {
            float a = colors[i].Alpha / 255f;
            if (lum)
                a *= (0.2126f * colors[i].Red + 0.7152f * colors[i].Green + 0.0722f * colors[i].Blue) / 255f;
            alphas[i] = a;
        }

        var center = new SKPoint((float)(box.X + box.Width / 2), (float)(box.Y + box.Height / 2));
        var direction = new SKPoint((float)sin, (float)-cos);
        var start = new SKPoint(
            center.X - direction.X * (float)(lineLength / 2),
            center.Y - direction.Y * (float)(lineLength / 2));
        var end = new SKPoint(
            center.X + direction.X * (float)(lineLength / 2),
            center.Y + direction.Y * (float)(lineLength / 2));
        var positionArray = fractions.Select(f => (float)f).ToArray();

        if (repeating)
        {
            double span = fractions[^1] - fractions[0];
            if (!(span > 0)) return new MaskSpec(start, start, [0, 1], [alphas[0], alphas[0]], box, false);
            var periodEnd = new SKPoint(
                start.X + direction.X * (float)(lineLength * span),
                start.Y + direction.Y * (float)(lineLength * span));
            var normalized = fractions.Select(f => (float)((f - fractions[0]) / span)).ToArray();
            return new MaskSpec(start, periodEnd, normalized, alphas, box, true);
        }
        return new MaskSpec(start, end, positionArray, alphas, box, false);
    }
}

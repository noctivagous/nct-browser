using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>Retained-layer compositor (G2, decision 4 minimal form).
/// Assigns each painted fragment to a layer (v1 criteria: a composed
/// transform, sub-1 group opacity, fixed/sticky position, or a canvas
/// element; everything else is the base layer), paints only layers
/// whose inputs changed into retained surfaces, and composites all
/// layers onto the target every paint. Scroll and matrix-only animation
/// frames composite without repainting any subtree; a mutation repaints
/// only the layers whose fragment content moved. The proof is the
/// repaint counters below, not impression.</summary>
internal sealed class Compositor : IDisposable
{
    private const string BaseKey = "__base__";
    private const int MaxWalkDepth = 256;

    private sealed class Layer
    {
        public string Key = BaseKey;
        public bool PaintsBackground;
        public List<Fragment> Fragments = new();
        public HashSet<int> MemberIndices = new();
        public SKRect TransformedBounds;
        public SKMatrix RootMatrix = SKMatrix.Identity;
        public double Opacity = 1;
        public List<CssVisualEffects.FilterFn>? FilterChain;
        public List<CssVisualEffects.FilterFn>? BackdropChain;
        public bool LivePaint;
        public bool PageAnchored;
        public float SurfaceOriginX;
        public float SurfaceOriginY;
        public bool PaintedPageAnchored;
        public bool HasCanvas;
        public bool Painted;
        public int FirstIndex;
        public SKSurface? Surface;
        public int SurfaceWidth;
        public int SurfaceHeight;
        public SKImage? Retained;
        public SKColor? PaintedBackground;
        public SKRect? PaintedCull;
        public long PaintedCanvasEpoch;
        public int PaintedImageRevision = -1;
        public int PaintedFindRevision = -1;
    }

    private readonly Dictionary<string, Layer> layers = new(StringComparer.Ordinal);
    private GRContext? gpu;
    private GRGlInterface? gpuIface;
    private bool gpuAttempted;
    private bool disposed;

    /// <summary>Layers alive after the last paint, in composite order.</summary>
    public int LayerCount { get; private set; }

    /// <summary>Layers repainted by the last paint (the damage proof).</summary>
    public int LastRepaintedLayers { get; private set; }

    /// <summary>Fragment count repainted by the last paint.</summary>
    public int LastRepaintedFragments { get; private set; }

    /// <summary>True when the last paint repainted nothing at all.</summary>
    public bool LastCompositeOnly { get; private set; }

    public void Reset()
    {
        foreach (var layer in layers.Values)
        {
            try { layer.Retained?.Dispose(); } catch { }
            try { layer.Surface?.Dispose(); } catch { }
        }
        layers.Clear();
        LayerCount = 0;
        LastRepaintedLayers = 0;
        LastRepaintedFragments = 0;
        LastCompositeOnly = true;
        try { gpu?.Dispose(); } catch { }
        try { gpuIface?.Dispose(); } catch { }
        gpu = null;
        gpuIface = null;
        gpuAttempted = false;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Reset();
    }

    /// <summary>Paints through retained layers onto the target canvas.
    /// The target receives the composited page; layer retention and the
    /// repaint counters are the G2 deliverable.</summary>
    public void Paint(
        BrowserDocument? document,
        LayoutResult layout,
        IReadOnlyDictionary<string, ComputedStyle> styles,
        string? fontFamily,
        Func<string, SKImage?>? images,
        SKColor? background,
        IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots,
        Func<string, ControlPaintInfo?>? controls,
        PopupPaintInfo? popup,
        Func<Fragment, Rect?>? selectionRect,
        Func<Fragment, IReadOnlyList<(Rect Rect, bool Active)>?>? findRects,
        IReadOnlySet<string>? shadowNodes,
        IReadOnlyDictionary<string, SKMatrix>? composedTransforms,
        IReadOnlyDictionary<string, Rect>? legendGaps,
        FragmentBandIndex? bandIndex,
        CssVisualEffects.Plan? effectsPlan,
        Func<string, SKImage?>? backgroundImages,
        double viewportWidth,
        AngleGlBridge? gl,
        SKCanvas target,
        SKRect? visibleRect,
        long canvasEpoch = 0,
        int imageRevision = 0,
        int findRevision = 0)
    {
        LastRepaintedLayers = 0;
        LastRepaintedFragments = 0;
        var ordered = Assign(document, layout, styles, composedTransforms);
        Prune(ordered);
        SKRect span;
        if (visibleRect is { } vr)
        {
            span = new SKRect(vr.Left, vr.Top, vr.Right, vr.Bottom);
        }
        else
        {
            // A full paint covers every retained layer, not just the
            // layout's content height: transformed visual overflow
            // (section 81's translated block) lives past
            // ContentHeight, and a span cut there would cull its
            // layer from exactly the paints that must show it.
            var left = float.MaxValue; var top = float.MaxValue;
            var right = float.MinValue; var bottom = float.MinValue;
            foreach (var layer in ordered)
            {
                var b = layer.TransformedBounds;
                if (b.Width <= 0 || b.Height <= 0) continue;
                if (b.Left < left) left = b.Left;
                if (b.Top < top) top = b.Top;
                if (b.Right > right) right = b.Right;
                if (b.Bottom > bottom) bottom = b.Bottom;
            }
            span = left <= right && top <= bottom
                ? new SKRect(left, top, right, bottom)
                : new SKRect(0, 0, (float)viewportWidth, (float)layout.ContentHeight);
        }
        var useGpu = EnsureGpu(gl);
        // The view passes the committed generation's plan only when it
        // was built for this layout; otherwise each repainting layer
        // builds once per paint from the live document (never per
        // layer), so stale index spaces can never misalign a paint.
        CssVisualEffects.Plan? livePlan = null;
        var livePlanBuilt = false;
        CssVisualEffects.Plan? LivePlan()
        {
            if (livePlanBuilt) return livePlan;
            livePlanBuilt = true;
            if (document is not null && CssVisualEffects.UsesEffects(styles))
            {
                try { livePlan = CssVisualEffects.BuildPlan(document, styles, layout, composedTransforms); }
                catch { livePlan = null; }
            }
            return livePlan;
        }
        // A backdrop sample re-composites the lower layers into a
        // scratch surface (see PaintBackdrop), and a live-painted
        // lower layer must be present there too: the live cull is
        // the viewport widened to every backdrop sample region, so
        // the one live closure serves the target and every scratch.
        // Widening only adds correct pixels (the cull is a perf
        // aid); a null viewport culls nothing either way.
        SKRect? liveCull = visibleRect;
        if (liveCull.HasValue)
        {
            var viewport = liveCull.Value;
            foreach (var layer in ordered)
            {
                if (layer.BackdropChain is not { Count: > 0 } widen) continue;
                var outset = FilterOutset(widen);
                var region = new SKRect(layer.TransformedBounds.Left - outset, layer.TransformedBounds.Top - outset,
                    layer.TransformedBounds.Right + outset, layer.TransformedBounds.Bottom + outset);
                viewport = new SKRect(Math.Min(viewport.Left, region.Left), Math.Min(viewport.Top, region.Top),
                    Math.Max(viewport.Right, region.Right), Math.Max(viewport.Bottom, region.Bottom));
            }
            liveCull = viewport;
        }
        // Clip-bearing runs paint live during the composite (see
        // RepaintLayer): the call below is the direct painter
        // restricted to the run's members, at absolute page
        // coordinates on the target — identical inputs, identical
        // pixels — while composite order still interleaves filter
        // bleed like the in-order saveLayer. The page cull matches
        // the direct culled paint; the full plan (filters, opacity,
        // masks included) applies in-paint exactly like the direct
        // painter, so no composite-time effect handling is needed.
        void LivePaintLayer(SKCanvas canvas, Layer live)
        {
            // The target already carries the page background
            // (Present) plus every earlier layer: retainUnderlay
            // paints onto them without reset or fill, so text
            // renders over those opaque pixels exactly like the
            // direct paint and gaps keep showing earlier output.
            FragmentPainter.Paint(canvas, layout, styles, fontFamily, images,
                null, svgRoots, document, controls, popup,
                selectionRect, findRects, liveCull, shadowNodes, composedTransforms, legendGaps,
                bandIndex, effectsPlan ?? LivePlan(),
                backgroundImages, paintMembers: live.MemberIndices, retainUnderlay: true);
        }
        foreach (var layer in ordered)
        {
            if (!layers.TryGetValue(layer.Key, out var retained))
            {
                retained = layer;
                layers[layer.Key] = layer;
            }
            else
            {
                retained.FirstIndex = layer.FirstIndex;
            }
            RepaintLayer(retained, layer, document, layout, styles, fontFamily, images, background, svgRoots,
                controls, popup, selectionRect, findRects, shadowNodes, composedTransforms, legendGaps,
                bandIndex, effectsPlan, backgroundImages, useGpu, visibleRect, LivePlan, canvasEpoch, imageRevision, findRevision);
        }
        Present(target, ordered, span, background, LivePaintLayer);
        LayerCount = layers.Count;
        LastCompositeOnly = LastRepaintedLayers == 0;
    }

    private void Present(SKCanvas target, List<Layer> ordered, SKRect span, SKColor? background, Action<SKCanvas, Layer>? livePaint)
    {
        // Composite directly onto the view's canvas at absolute
        // page coordinates: no canvas transform, exactly like the
        // direct painter. Callers that want the band relocated
        // pre-translate the canvas themselves (section 81 does);
        // translating here as well would shift the frame twice.
        // There is no intermediate page surface on purpose: the GPU
        // page surface's readback is blank (texture-backed with no
        // render-target resolve, the G1 FBO-0 limitation), so a
        // readback round-trip would erase the frame. The layers
        // keep their own retained surfaces; this blit is the only
        // per-frame copy, matching the v1 cost model.
        if (background is { } bg)
        {
            // The direct painter clears the whole canvas with the
            // page background before painting fragments; layers
            // only cover their own bounds, so the composite must
            // lay the same background first or anything outside
            // every layer's bounds (below short content on a tall
            // surface, band edges) stays transparent. A huge rect
            // stands in for Clear (which the painter owns): the
            // surface clips it, and blending over transparency
            // equals a clear even for translucent backgrounds.
            using var fill = new SKPaint { Color = bg, BlendMode = SKBlendMode.Src };
            target.DrawRect(new SKRect(-1000000, -1000000, 1000000, 1000000), fill);
        }
        CompositeOnto(target, ordered, span, background, livePaint);
    }

    private List<Layer> Assign(
        BrowserDocument? document,
        LayoutResult layout,
        IReadOnlyDictionary<string, ComputedStyle> styles,
        IReadOnlyDictionary<string, SKMatrix>? composedTransforms)
    {
        var ordered = new List<Layer>();
        var byKey = new Dictionary<string, Layer>(StringComparer.Ordinal);
        // G5: a filtered element is a layer root, so its group paints
        // unfiltered into the layer surface once and the chain applies
        // at composite time. Parsed once per paint from the same
        // grammar the painter uses; elements without a filter pay one
        // IsNone early-out each. Backdrop-filter roots parse the same
        // way: the backdrop is the already-composited lower layers,
        // filtered at composite time beneath the element's own draw.
        Dictionary<string, List<CssVisualEffects.FilterFn>>? filteredRoots = null;
        Dictionary<string, List<CssVisualEffects.FilterFn>>? backdropRoots = null;
        foreach (var (id, style) in styles)
        {
            if (CssVisualEffects.ParseFilter(style.Get("filter"), style) is { } fns)
                (filteredRoots ??= new Dictionary<string, List<CssVisualEffects.FilterFn>>(StringComparer.Ordinal))[id] = fns;
            if (CssVisualEffects.ParseFilter(style.Get("backdrop-filter"), style) is { } bfns)
                (backdropRoots ??= new Dictionary<string, List<CssVisualEffects.FilterFn>>(StringComparer.Ordinal))[id] = bfns;
        }
        Layer For(string key, int index)
        {
            if (!byKey.TryGetValue(key, out var layer))
            {
                layer = new Layer { Key = key, FirstIndex = index };
                byKey[key] = layer;
                ordered.Add(layer);
            }
            return layer;
        }
        var fragments = layout.Fragments;
        // G5: when a filtered layer exists, the base layer splits
        // into one run per gap between promoted layers, so the
        // composite order always matches paint order. A filtered
        // layer's bleed then lands on earlier content and is covered
        // by later content, exactly like the painter's in-order
        // saveLayer (verified by the snapshot/gated equivalence
        // pins). A backdrop layer interleaves the same way (content
        // below and above it must composite around its filtered
        // beneath-sample). With no promoted layer there is nothing
        // to interleave, so the single run keeps the historic
        // "__base__" key and today's exact pixels (in-paint bleed
        // such as box-shadow needs the page-wide surface).
        var splitBase = filteredRoots is { Count: > 0 } || backdropRoots is { Count: > 0 };
        var baseRun = 0;
        var baseOpen = false;
        var baseRuns = 0;
        for (var i = 0; i < fragments.Count; i++)
        {
            var fragment = fragments[i];
            var key = BaseKey;
            string? rootId = null;
            if (document is not null && fragment.SourceNodeId is { } nodeId)
            {
                var node = document.GetById(nodeId);
                var depth = 0;
                while (node is not null && depth++ < MaxWalkDepth)
                {
                    if (IsLayerRoot(node, styles, composedTransforms, filteredRoots, backdropRoots))
                    {
                        key = node.Id;
                        rootId = node.Id;
                        break;
                    }
                    node = node.Parent;
                }
            }
            if (key == BaseKey)
            {
                if (!baseOpen) { baseRun = baseRuns++; baseOpen = true; }
                if (splitBase && baseRun > 0) key = BaseKey + "#" + baseRun;
            }
            else baseOpen = false;
            var layer = For(key, i);
            // Every base run fills its members' boxes with the page
            // background (the painter fills the union, never the
            // whole canvas): text renders over opaque pixels exactly
            // like the direct paint, while the unfilled gaps stay
            // transparent so earlier filter bleed shows through
            // exactly like the in-order saveLayer. Without the fill,
            // text over a transparent surface rounds 1 LSB off (§121).
            if (rootId is null) layer.PaintsBackground = true;
            layer.Fragments.Add(fragment);
            layer.MemberIndices.Add(i);
            if (rootId is not null && composedTransforms is not null
                && composedTransforms.TryGetValue(rootId, out var root))
                layer.RootMatrix = root;
            if (rootId is not null && styles.TryGetValue(rootId, out var rootStyle)
                && GroupOpacity(rootStyle) is { } opacity)
                layer.Opacity = opacity;
            if (rootId is not null && filteredRoots is not null
                && filteredRoots.TryGetValue(rootId, out var chain))
                layer.FilterChain = chain;
            if (rootId is not null && backdropRoots is not null
                && backdropRoots.TryGetValue(rootId, out var backdrop))
                layer.BackdropChain = backdrop;
            if (rootId is not null && document is not null
                && document.GetById(rootId) is { } rootNode
                && string.Equals(rootNode.Name, "canvas", StringComparison.OrdinalIgnoreCase))
                layer.HasCanvas = true;
        }
        foreach (var layer in ordered)
            layer.TransformedBounds = TransformUnion(layer, composedTransforms);
        return ordered;
    }

    private void Prune(List<Layer> ordered)
    {
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in ordered) live.Add(layer.Key);
        var dead = new List<string>();
        foreach (var key in layers.Keys)
            if (!live.Contains(key)) dead.Add(key);
        foreach (var key in dead)
        {
            var layer = layers[key];
            layers.Remove(key);
            try { layer.Retained?.Dispose(); } catch { }
            try { layer.Surface?.Dispose(); } catch { }
        }
    }

    private void RepaintLayer(
        Layer retained,
        Layer fresh,
        BrowserDocument? document,
        LayoutResult layout,
        IReadOnlyDictionary<string, ComputedStyle> styles,
        string? fontFamily,
        Func<string, SKImage?>? images,
        SKColor? background,
        IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots,
        Func<string, ControlPaintInfo?>? controls,
        PopupPaintInfo? popup,
        Func<Fragment, Rect?>? selectionRect,
        Func<Fragment, IReadOnlyList<(Rect Rect, bool Active)>?>? findRects,
        IReadOnlySet<string>? shadowNodes,
        IReadOnlyDictionary<string, SKMatrix>? composedTransforms,
        IReadOnlyDictionary<string, Rect>? legendGaps,
        FragmentBandIndex? bandIndex,
        CssVisualEffects.Plan? effectsPlan,
        Func<string, SKImage?>? backgroundImages,
        bool useGpu,
        SKRect? visibleRect,
        Func<CssVisualEffects.Plan?> livePlan,
        long canvasEpoch,
        int imageRevision,
        int findRevision)
    {
        var bounds = fresh.TransformedBounds;
        var layerBackground = fresh.PaintsBackground ? background : null;
        // Scroll and matrix-only animation frames must composite
        // without repainting, so layers paint their full bounds
        // (never the visible band): the retained image is a pure
        // function of the layer's own members plus the page
        // background, which is exactly what the damage key below
        // covers. Oversized layers are the only exception: past the
        // cap they paint the visible band and key damage on the
        // band, so a scroll repaints instead of over-allocating.
        const long MaxLayerPixels = 4096L * 4096L;
        var fullBounds = bounds.Width > 0 && bounds.Height > 0
            && bounds.Width <= 4096 && bounds.Height <= 4096
            && (long)Math.Ceiling(bounds.Width) * (long)Math.Ceiling(bounds.Height) <= MaxLayerPixels;
        SKRect? cull = null;
        if (!fullBounds)
            cull = visibleRect ?? new SKRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        // The damage key covers every input the retained image is
        // a function of: member records, page background, the
        // painted band (oversized layers), the canvas-epoch (canvas
        // layers only) and the image revision (any image swap
        // repaints every layer: swaps are rare and placement is
        // per-fragment). Keys are adopted only by a completed
        // repaint: a paint skipped as off-viewport must not consume
        // the change, or scrolling it into view would show stale
        // pixels.
        // Layers whose paint masks rasterize their shader blends at
        // absolute device coordinates: a translated tight surface
        // shifts the tile phase and rounds mask edges 1 LSB off the
        // direct paint (the snapshot/gated equivalence pins prove
        // it). Those layers paint page-anchored instead — a surface
        // spanning from the page origin, identity transform — so
        // every draw lands on the same device pixels as the direct
        // paint. Only mask-bearing paints pay the bigger surface.
        var paintPlan = StripLayerRootFilters(StripLayerOpacity(effectsPlan ?? livePlan(), fresh), fresh);
        // Layers whose paint opens a clip-path paint live during the
        // composite instead of into a retained surface: an
        // antialiased clip rasterizes 1 LSB off the direct paint on
        // a translated surface (float32 magnitude rounding inside
        // Skia — §121 proves it), while the painter at absolute page
        // coordinates on the target is bit-identical by construction.
        // No retention for these runs (always repainted, always
        // correct); clip edits ride the composite like opacity edits.
        // Only the flag is adopted: the retained image stays at its
        // last clipless state, so dropping the clip later repaints
        // exactly once via the normal signature mismatch.
        var livePaint = PlanHasClip(paintPlan, fresh);
        fresh.LivePaint = livePaint;
        retained.LivePaint = livePaint;
        if (livePaint) return;
        var pageAnchored = PlanHasMask(paintPlan, fresh)
            && bounds.Right <= 4096 && bounds.Bottom <= 4096
            && (long)Math.Ceiling(bounds.Right) * (long)Math.Ceiling(bounds.Bottom) <= MaxLayerPixels;
        var originX = pageAnchored ? 0f : bounds.Left;
        var originY = pageAnchored ? 0f : bounds.Top;
        var contentChanged = !retained.Painted
            || (fresh.HasCanvas && retained.PaintedCanvasEpoch != canvasEpoch)
            || retained.PaintedImageRevision != imageRevision
            || retained.PaintedFindRevision != findRevision
            || !SignaturesEqual(retained, fresh)
            || retained.PaintedBackground != layerBackground
            || retained.PaintedCull != cull
            || retained.PaintedPageAnchored != pageAnchored;
        retained.Fragments = fresh.Fragments;
        retained.MemberIndices = fresh.MemberIndices;
        retained.TransformedBounds = fresh.TransformedBounds;
        retained.RootMatrix = fresh.RootMatrix;
        retained.Opacity = fresh.Opacity;
        retained.FilterChain = fresh.FilterChain;
        retained.BackdropChain = fresh.BackdropChain;
        retained.PageAnchored = pageAnchored;
        retained.SurfaceOriginX = originX;
        retained.SurfaceOriginY = originY;
        retained.HasCanvas = fresh.HasCanvas;
        if (!contentChanged) return;
        if (visibleRect is { } vr
            && (bounds.Right <= vr.Left || bounds.Left >= vr.Right
                || bounds.Bottom <= vr.Top || bounds.Top >= vr.Bottom))
            return;
        var width = Math.Max(1, (int)Math.Ceiling(bounds.Right - originX));
        var height = Math.Max(1, (int)Math.Ceiling(bounds.Bottom - originY));
        if (retained.Surface is null
            || retained.SurfaceWidth != width || retained.SurfaceHeight != height)
        {
            try { retained.Surface?.Dispose(); } catch { }
            retained.Surface = null;
            try { retained.Retained?.Dispose(); } catch { }
            retained.Retained = null;
            if (useGpu && gpu is not null && Environment.GetEnvironmentVariable("NCT_GPU_LAYERS") == "1")
            {
                try { retained.Surface = SKSurface.Create(gpu, true, new SKImageInfo(width, height)); }
                catch { retained.Surface = null; }
            }
            if (retained.Surface is null)
            {
                try { retained.Surface = SKSurface.Create(new SKImageInfo(width, height)); }
                catch { retained.Surface = null; }
            }
            if (retained.Surface is null) return;
            retained.SurfaceWidth = width;
            retained.SurfaceHeight = height;
        }
        var canvas = retained.Surface.Canvas;
        canvas.Save();
        canvas.Translate(-originX, -originY);
        try
        {
            // Culling stays in absolute layout coordinates (the
            // painter tests absolute boxes); the canvas translate
            // only relocates the painted output onto the surface.
            // Only this layer's members draw: the retained image
            // must never contain another layer's pixels, or a
            // mutation elsewhere resurrects as a ghost. The group's
            // own opacity rides the composite, so its plan op is
            // stripped here to avoid blending it twice.
            FragmentPainter.Paint(canvas, layout, styles, fontFamily, images,
                layerBackground, svgRoots, document, controls, popup,
                selectionRect, findRects, cull, shadowNodes, composedTransforms, legendGaps,
                bandIndex, paintPlan,
                backgroundImages, paintMembers: fresh.MemberIndices);
        }
        finally { canvas.Restore(); }
        retained.Surface.Canvas.Flush();
        if (useGpu) gpu?.Flush();
        try { retained.Retained?.Dispose(); } catch { }
        retained.Retained = null;
        try { retained.Retained = retained.Surface.Snapshot(); } catch { }
        if (retained.Retained is null) return;
        retained.PaintedBackground = layerBackground;
        retained.PaintedPageAnchored = pageAnchored;
        retained.PaintedCull = cull;
        retained.PaintedCanvasEpoch = canvasEpoch;
        retained.PaintedImageRevision = imageRevision;
        retained.PaintedFindRevision = findRevision;
        retained.Painted = true;
        LastRepaintedLayers++;
        LastRepaintedFragments += fresh.Fragments.Count;
    }

    /// <summary>A layer root's own group opacity is applied by the
    /// composite (so opacity animation never repaints), never baked
    /// into the retained image: only the root's own opacity ops
    /// (NodeId == the layer key) are stripped from the members'
    /// chains. Member-own and pseudo-element-own opacity ops stay
    /// baked: the composite blends the whole retained image once,
    /// so dropping them would paint the member at full strength
    /// (opacity:0 ::after visible at rest, section 310 cluster C).
    /// Layers without a root opacity share the caller's plan
    /// untouched.</summary>
    private static CssVisualEffects.Plan? StripLayerOpacity(
        CssVisualEffects.Plan? plan, Layer layer)
    {
        if (plan is null || layer.MemberIndices.Count == 0) return plan;
        var needed = false;
        foreach (var i in layer.MemberIndices)
        {
            if (i < 0 || i >= plan.Chains.Length) continue;
            foreach (var op in plan.Chains[i])
                if (op.Kind == CssVisualEffects.EffectKind.Opacity && op.NodeId == layer.Key) { needed = true; break; }
            if (needed) break;
        }
        if (!needed) return plan;
        var chains = (CssVisualEffects.EffectOp[][])plan.Chains.Clone();
        foreach (var i in layer.MemberIndices)
        {
            if (i < 0 || i >= chains.Length) continue;
            var has = false;
            foreach (var op in chains[i])
                if (op.Kind == CssVisualEffects.EffectKind.Opacity && op.NodeId == layer.Key) { has = true; break; }
            if (has) chains[i] = chains[i].Where(op => op.Kind != CssVisualEffects.EffectKind.Opacity || op.NodeId != layer.Key).ToArray();
        }
        return new CssVisualEffects.Plan { Skip = plan.Skip, Chains = chains, InFiltered = plan.InFiltered };
    }

    /// <summary>A filtered root's own filter chain applies at the
    /// composite (so filter edits never repaint), never baked into
    /// the retained image: only the root's OWN node filter ops are
    /// stripped. Ancestor and in-layer descendant filter ops stay in
    /// the paint, preserving the painter's nesting order (an
    /// in-layer descendant still filters inside its own group; an
    /// ancestor's filter still covers a split-out layer's image).
    /// Mask/clip ops stay too: they sit outside the filter in both
    /// placements (clip-then-filter either way).</summary>
    private static CssVisualEffects.Plan? StripLayerRootFilters(
        CssVisualEffects.Plan? plan, Layer layer)
    {
        if (plan is null || layer.MemberIndices.Count == 0) return plan;
        var needed = false;
        foreach (var i in layer.MemberIndices)
        {
            if (i < 0 || i >= plan.Chains.Length) continue;
            foreach (var op in plan.Chains[i])
                if (op.Kind == CssVisualEffects.EffectKind.Filter && op.NodeId == layer.Key) { needed = true; break; }
            if (needed) break;
        }
        if (!needed) return plan;
        var chains = (CssVisualEffects.EffectOp[][])plan.Chains.Clone();
        foreach (var i in layer.MemberIndices)
        {
            if (i < 0 || i >= chains.Length) continue;
            var has = false;
            foreach (var op in chains[i])
                if (op.Kind == CssVisualEffects.EffectKind.Filter && op.NodeId == layer.Key) { has = true; break; }
            if (has) chains[i] = chains[i]
                .Where(op => op.Kind != CssVisualEffects.EffectKind.Filter || op.NodeId != layer.Key).ToArray();
        }
        return new CssVisualEffects.Plan { Skip = plan.Skip, Chains = chains, InFiltered = plan.InFiltered };
    }

    /// <summary>Content equality: same fragment records and same linear
    /// (non-translation) matrix part. Translation and opacity ride the
    /// composite, so they never force a repaint.</summary>
    private static bool SignaturesEqual(Layer retained, Layer fresh)
    {
        if (retained.Fragments.Count != fresh.Fragments.Count) return false;
        for (var i = 0; i < retained.Fragments.Count; i++)
            if (!retained.Fragments[i].Equals(fresh.Fragments[i])) return false;
        return LinearEqual(retained.RootMatrix, fresh.RootMatrix);
    }

    private static bool LinearEqual(SKMatrix a, SKMatrix b) =>
        a.ScaleX == b.ScaleX && a.SkewX == b.SkewX && a.SkewY == b.SkewY && a.ScaleY == b.ScaleY
        && a.Persp0 == b.Persp0 && a.Persp1 == b.Persp1 && a.Persp2 == b.Persp2;

    private void CompositeOnto(SKCanvas target, List<Layer> ordered, SKRect span, SKColor? background, Action<SKCanvas, Layer>? livePaint)
    {
        for (var i = 0; i < ordered.Count; i++)
            DrawFreshOnto(target, ordered, i, span, background, livePaint);
    }

    /// <summary>Draws the layer at <paramref name="index"/> in
    /// composite order onto <paramref name="canvas"/>, whose user
    /// space is absolute page coordinates (a translated scratch
    /// canvas included: every draw below is page-addressed). The
    /// same path serves the target and every backdrop scratch, so
    /// a backdrop sample re-composites exactly what the target
    /// carries — including nested backdrops, which recurse over
    /// strictly lower indices and always terminate.</summary>
    private void DrawFreshOnto(SKCanvas canvas, List<Layer> ordered, int index, SKRect cull, SKColor? background, Action<SKCanvas, Layer>? livePaint)
    {
        var key = ordered[index];
        var cullBounds = key.TransformedBounds;
        if (key.FilterChain is { Count: > 0 } spanChain)
        {
            var outset = FilterOutset(spanChain);
            if (outset > 0)
                cullBounds = new SKRect(cullBounds.Left - outset, cullBounds.Top - outset,
                    cullBounds.Right + outset, cullBounds.Bottom + outset);
        }
        if (cullBounds.Right <= cull.Left || cullBounds.Left >= cull.Right
            || cullBounds.Bottom <= cull.Top || cullBounds.Top >= cull.Bottom)
            return;
        // Clip-bearing runs paint live at absolute page
        // coordinates (see RepaintLayer): the painter call is the
        // direct painter restricted to this run's members, so its
        // pixels match the direct paint by construction while
        // composite order still interleaves filter bleed exactly
        // like the in-order saveLayer. It counts as a repaint —
        // a clip page never reports a composite-only frame. A live
        // run inside a backdrop scratch paints there too (the live
        // cull is widened to every sample region), and counts the
        // same: the trace must show the work the frame did.
        if (key.LivePaint && livePaint is not null)
        {
            livePaint(canvas, key);
            LastRepaintedLayers++;
            LastRepaintedFragments += key.Fragments.Count;
            return;
        }
        if (!layers.TryGetValue(key.Key, out var layer)) return;
        if (layer.Retained is null) return;
        // A backdrop-filter layer first filters the beneath-content
        // (everything already composited below it) onto the canvas,
        // clipped to its border box per spec; its own image then
        // draws over that like every other layer.
        if (key.BackdropChain is { Count: > 0 } backdrop)
            PaintBackdrop(canvas, ordered, index, key, backdrop, background, livePaint);
        // Page-anchored layers carry absolute page coordinates in
        // their image; tight layers are offset by their bounds.
        var dx = layer.SurfaceOriginX;
        var dy = layer.SurfaceOriginY;
        if (key.FilterChain is { Count: > 0 } chain)
        {
            // G5: the root's filter chain applies here, once, to
            // the retained group image. Deliberately UNCLIPPED:
            // the paint-time saveLayer's backing is transparent
            // past the group, so blur/drop-shadow bleed lands on
            // the page there; an image filter over the tight
            // image reproduces that exactly (verified by the
            // snapshot/gated equivalence pins). The span test
            // below is inflated by the chain's outset so a halo
            // bleeding into view still composites.
            using var filter = ComposeFilterChain(chain);
            using var paint = new SKPaint { ImageFilter = filter };
            if (layer.Opacity < 1)
                paint.Color = new SKColor(255, 255, 255, (byte)(layer.Opacity * 255));
            canvas.DrawImage(layer.Retained, dx, dy, paint);
        }
        else if (layer.Opacity < 1)
        {
            using var alpha = new SKPaint
            {
                Color = new SKColor(255, 255, 255, (byte)(layer.Opacity * 255))
            };
            canvas.DrawImage(layer.Retained, dx, dy, alpha);
        }
        else canvas.DrawImage(layer.Retained, dx, dy);
    }

    /// <summary>Composites the beneath-content of a backdrop-filter
    /// layer (the page background plus strictly lower layers, drawn
    /// with the shared layer path so nested backdrops recurse
    /// correctly), filters it, and lays it under the element's own
    /// draw, clipped to the element's border box. Rung-neutral: the
    /// scratch is a raster surface on both rungs and the filter
    /// executes as the same image filter the target draw would use.
    /// Boundaries (recorded, never silent): a sample past the 16M
    /// retained-layer pixel budget paints the element without its
    /// backdrop (the pre-G5 behaviour); a live lower layer outside
    /// the viewport cull stays out of the sample (the viewport still
    /// widens to every sample region, so only off-viewport samples
    /// cost this).</summary>
    private void PaintBackdrop(SKCanvas canvas, List<Layer> ordered, int index, Layer key,
        List<CssVisualEffects.FilterFn> backdrop, SKColor? background, Action<SKCanvas, Layer>? livePaint)
    {
        var outset = FilterOutset(backdrop);
        var sample = new SKRect(key.TransformedBounds.Left - outset, key.TransformedBounds.Top - outset,
            key.TransformedBounds.Right + outset, key.TransformedBounds.Bottom + outset);
        // The canvas may carry a caller transform (a relocated band
        // paints pre-translated): map its device clip back to user
        // space so the sample only covers content the target shows.
        // A scratch canvas reports its translated surface exactly.
        var content = new SKRect(-1000000, -1000000, 1000000, 1000000);
        if (canvas.TotalMatrix.TryInvert(out var back))
        {
            var device = canvas.DeviceClipBounds;
            content = back.MapRect(new SKRect(device.Left, device.Top, device.Right, device.Bottom));
        }
        sample = new SKRect(Math.Max(sample.Left, content.Left), Math.Max(sample.Top, content.Top),
            Math.Min(sample.Right, content.Right), Math.Min(sample.Bottom, content.Bottom));
        if (sample.Width <= 0 || sample.Height <= 0) return;
        var sw = (int)Math.Ceiling(sample.Width);
        var sh = (int)Math.Ceiling(sample.Height);
        const long MaxBackdropPixels = 4096L * 4096L;
        if (sw <= 0 || sh <= 0 || (long)sw * sh > MaxBackdropPixels) return;
        using var scratch = SKSurface.Create(new SKImageInfo(sw, sh));
        if (scratch is null) return;
        var sc = scratch.Canvas;
        if (background is { } bg) sc.Clear(bg);
        else sc.Clear(SKColors.Transparent);
        sc.Save();
        sc.Translate(-sample.Left, -sample.Top);
        try
        {
            for (var j = 0; j < index; j++)
                DrawFreshOnto(sc, ordered, j, sample, background, livePaint);
        }
        finally { sc.Restore(); }
        sc.Flush();
        using var snap = scratch.Snapshot();
        if (snap is null) return;
        canvas.Save();
        canvas.ClipRect(key.TransformedBounds);
        try
        {
            using var bf = ComposeFilterChain(backdrop);
            using var bp = new SKPaint { ImageFilter = bf };
            canvas.DrawImage(snap, sample.Left, sample.Top, bp);
        }
        finally { canvas.Restore(); }
    }

    /// <summary>True when any member fragment's paint opens a
    /// clip-path: antialiased clips rasterize 1 LSB off the direct
    /// paint on a translated layer surface, so those runs paint
    /// live during the composite instead (see RepaintLayer).</summary>
    private static bool PlanHasClip(CssVisualEffects.Plan? plan, Layer layer)
    {
        if (plan is null || layer.MemberIndices.Count == 0) return false;
        foreach (var i in layer.MemberIndices)
        {
            if (i < 0 || i >= plan.Chains.Length) continue;
            foreach (var op in plan.Chains[i])
                if (op.Kind == CssVisualEffects.EffectKind.Clip) return true;
        }
        return false;
    }

    /// <summary>True when any member fragment's paint opens a mask:
    /// mask shader blends rasterize at absolute device coordinates,
    /// so those layers paint page-anchored (see RepaintLayer).</summary>
    private static bool PlanHasMask(CssVisualEffects.Plan? plan, Layer layer)
    {
        if (plan is null || layer.MemberIndices.Count == 0) return false;
        foreach (var i in layer.MemberIndices)
        {
            if (i < 0 || i >= plan.Chains.Length) continue;
            foreach (var op in plan.Chains[i])
                if (op.Kind == CssVisualEffects.EffectKind.Mask) return true;
        }
        return false;
    }

    /// <summary>Conservative bleed outset of a filter chain in device
    /// pixels (culling only, never pixels): blur reaches ~3 sigma
    /// and drop-shadow adds its offset, both doubled for margin. A
    /// colour-matrix chain never spreads (0).</summary>
    private static float FilterOutset(List<CssVisualEffects.FilterFn> chain)
    {
        var outset = 0f;
        foreach (var fn in chain)
        {
            switch (fn.Kind)
            {
                case CssVisualEffects.FilterKind.Blur:
                    outset = Math.Max(outset, (float)Math.Ceiling(6 * fn.A) + 2);
                    break;
                case CssVisualEffects.FilterKind.DropShadow:
                    outset = Math.Max(outset, (float)Math.Ceiling(Math.Abs(fn.A) + 6 * fn.C) + 2);
                    outset = Math.Max(outset, (float)Math.Ceiling(Math.Abs(fn.B) + 6 * fn.C) + 2);
                    break;
            }
        }
        return outset;
    }

    /// <summary>Composes a CSS filter chain (declaration order, first
    /// function first) into one image filter. Shared implementation
    /// lives on CssVisualEffects (also serves canvas 2D); this stays
    /// a thin local alias so the composite reads at this seam.</summary>
    private static SKImageFilter ComposeFilterChain(List<CssVisualEffects.FilterFn> chain) =>
        CssVisualEffects.ComposeImageFilters(chain);

    private bool EnsureGpu(AngleGlBridge? gl)
    {
        // GPU layer rasterization is an experiment (NCT_GPU_LAYERS=1):
        // one GRContext per compositor on the shared EGL thread
        // corrupts sibling contexts (blank snapshots, flush faults),
        // so the default v1 never creates the context at all.
        if (disposed || gl is null) return false;
        if (Environment.GetEnvironmentVariable("NCT_GPU_LAYERS") != "1") return false;
        if (gpu is not null) return true;
        if (gpuAttempted) return false;
        gpuAttempted = true;
        try
        {
            // The experiment makes the view's surface current at a
            // scratch size first (context creation needs a current
            // context); layer textures are Skia-managed after that.
            if (!gl.EnsurePageSurfaceCurrent(16, 16, out _)) return false;
            if (!GpuSurface.TryCreateContext(gl, out var ctx, out var iface, out _)) return false;
            if (ctx is null) { iface?.Dispose(); return false; }
            gpu = ctx;
            gpuIface = iface;
            return true;
        }
        catch { return false; }
    }

    private static bool IsLayerRoot(
        BrowserDocument.Node node,
        IReadOnlyDictionary<string, ComputedStyle> styles,
        IReadOnlyDictionary<string, SKMatrix>? composedTransforms,
        IReadOnlyDictionary<string, List<CssVisualEffects.FilterFn>>? filteredRoots,
        IReadOnlyDictionary<string, List<CssVisualEffects.FilterFn>>? backdropRoots)
    {
        if (node.Kind != BrowserNodeKind.Element) return false;
        if (filteredRoots is not null && filteredRoots.ContainsKey(node.Id)) return true;
        if (backdropRoots is not null && backdropRoots.ContainsKey(node.Id)) return true;
        if (composedTransforms is not null && composedTransforms.ContainsKey(node.Id)) return true;
        if (string.Equals(node.Name, "canvas", StringComparison.OrdinalIgnoreCase)) return true;
        if (!styles.TryGetValue(node.Id, out var style)) return false;
        if (GroupOpacity(style) is not null) return true;
        return style.Get("position") is "fixed" or "sticky";
    }

    private static double? GroupOpacity(ComputedStyle? style)
    {
        var raw = style?.Get("opacity");
        if (raw is null) return null;
        if (!double.TryParse(raw.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)) return null;
        if (double.IsNaN(value) || value >= 1) return null;
        return Math.Max(0, value);
    }

    private static SKRect TransformUnion(Layer layer, IReadOnlyDictionary<string, SKMatrix>? composedTransforms)
    {
        var first = true;
        var left = 0f;
        var top = 0f;
        var right = 0f;
        var bottom = 0f;
        foreach (var fragment in layer.Fragments)
        {
            var box = fragment.BorderBox;
            var rect = new SKRect((float)box.X, (float)box.Y, (float)(box.X + box.Width), (float)(box.Y + box.Height));
            if (composedTransforms is not null && fragment.SourceNodeId is { } id
                && composedTransforms.TryGetValue(id, out var matrix) && !matrix.IsIdentity)
                rect = matrix.MapRect(rect);
            if (first) { left = rect.Left; top = rect.Top; right = rect.Right; bottom = rect.Bottom; first = false; }
            else
            {
                if (rect.Left < left) left = rect.Left;
                if (rect.Top < top) top = rect.Top;
                if (rect.Right > right) right = rect.Right;
                if (rect.Bottom > bottom) bottom = rect.Bottom;
            }
        }
        if (first) return new SKRect(0, 0, 0, 0);
        return new SKRect(left, top, Math.Max(right, left + 1), Math.Max(bottom, top + 1));
    }
}

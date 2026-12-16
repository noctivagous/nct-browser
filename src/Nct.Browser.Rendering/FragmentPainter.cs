using System.Globalization;
using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// Paints a LayoutResult to a PNG: box fragments get their computed background and
/// border, text fragments are drawn with the platform typeface at their measured
/// size, in paint order. This is the v1 painter — no images, no shadows, uniform
/// border width from the top edge.
/// </summary>
/// <summary>Per-paint decomposition counters (scrolling programme,
/// Report 2, task 6), env-gated by NCT_PAINT_TRACE=1. Reset at the
/// start of every FragmentPainter.Paint and read by the view after
/// the paint. Inert when disabled (one bool check per paint).</summary>
public static class PaintTrace
{
    public static readonly bool Enabled = System.Environment.GetEnvironmentVariable("NCT_PAINT_TRACE") == "1";
    public static long Visited, Drawn, Culled, TextFragments, Segments, Glyphs, TextMs, ComposeMs, ComposeEntries, Images, Controls;
    // Report 4 split: TextMs is the whole text branch (segment + shape
    // + draw); ShapeMs and DrawMs separate shaping from rasterisation
    // inside it, and ComposeAllocBytes is the managed allocation of a
    // per-paint ComposeMap (the layout-time capture is logged
    // separately by the view).
    public static long ShapeMs, DrawMs, ComposeAllocBytes;
    public static void Reset() => Visited = Drawn = Culled = TextFragments = Segments = Glyphs = TextMs = ComposeMs = ComposeEntries = Images = Controls = ShapeMs = DrawMs = ComposeAllocBytes = 0;
}

public static class FragmentPainter
{
    public static byte[] RenderPng(LayoutResult layout, IReadOnlyDictionary<string, ComputedStyle> styles, double width, string? fontFamily = null, Func<string, SKImage?>? images = null, SKColor? background = null, double minHeight = 0, IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots = null, BrowserDocument? document = null, Func<string, ControlPaintInfo?>? controls = null, PopupPaintInfo? popup = null, Func<string, SKImage?>? backgroundImages = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(styles);
        int w = Math.Max(1, (int)Math.Ceiling(width));
        int h = Math.Max(1, (int)Math.Ceiling(Math.Max(layout.ContentHeight, minHeight)));
        using var bitmap = new SKBitmap(w, h);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(background ?? SKColors.White);
        Paint(canvas, layout, styles, fontFamily, images, null, svgRoots, document, controls, popup, backgroundImages: backgroundImages);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>The set of source node ids whose style carries a real
    /// box-shadow, computed once per (layout, styles) pair by the caller
    /// and handed to Paint so the per-fragment cull path stays cheap on
    /// large documents (scrolling programme, 2026-12-03).</summary>
    public static HashSet<string> ComputeShadowNodes(IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, style) in styles) if (HasBoxShadow(style)) set.Add(id);
        return set;
    }

    /// <summary>True when the style carries a real box-shadow (its paint
    /// can extend beyond the fragment's border box).</summary>
    private static bool HasBoxShadow(ComputedStyle? style)
    {
        var raw = style?.Get("box-shadow");
        return raw is not null && raw.Trim().Length > 0 && !raw.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The per-fragment shadow probe the cull path uses when
    /// the caller did not supply a shadow-node set — shared with the
    /// band index so index bounds and cull bounds cannot drift
    /// (scrolling programme, Report 5, WS2).</summary>
    internal static bool FragmentHasBoxShadow(Fragment fragment, IReadOnlyDictionary<string, ComputedStyle> styles) =>
        HasBoxShadow(fragment.SourceNodeId is { } probeId && styles.TryGetValue(probeId, out var probeStyle) ? probeStyle : null);

    /// <summary>Paints the fragments onto any canvas (a live view surface, or a
    /// bitmap for export). The caller owns clearing and scaling.</summary>
    /// <param name="images">Optional decoded-image lookup by source node id; a
    /// box fragment with an image draws it into its content box under the element's object-fit and object-position.</param>
    /// <param name="svgRoots">Optional inline-svg lookup by source node id; a box
    /// fragment whose node is an &lt;svg&gt; element gets its subtree painted into
    /// its content box by SvgPainter (needs the owning document for use-by-id).</param>
    public static void Paint(SKCanvas canvas, LayoutResult layout, IReadOnlyDictionary<string, ComputedStyle> styles, string? fontFamily = null, Func<string, SKImage?>? images = null, SKColor? background = null, IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots = null, BrowserDocument? document = null, Func<string, ControlPaintInfo?>? controls = null, PopupPaintInfo? popup = null, Func<Fragment, Rect?>? selectionRect = null, Func<Fragment, IReadOnlyList<(Rect Rect, bool Active)>?>? findRects = null, SKRect? cullRect = null, IReadOnlySet<string>? shadowNodes = null, IReadOnlyDictionary<string, SKMatrix>? composedTransforms = null, IReadOnlyDictionary<string, Rect>? legendGaps = null, FragmentBandIndex? bandIndex = null, CssVisualEffects.Plan? effectsPlan = null, Func<string, SKImage?>? backgroundImages = null, IReadOnlyDictionary<int, SKPicture>? svgPictures = null, IReadOnlyDictionary<int, ComputedStyle>? textDecorations = null, IReadOnlySet<int>? paintMembers = null, bool retainUnderlay = false)
        => PaintCore(canvas, layout.Fragments, layout, styles, fontFamily, images, background, svgRoots, document, controls, popup, selectionRect, findRects, cullRect, shadowNodes, composedTransforms, legendGaps, bandIndex, effectsPlan, backgroundImages, svgPictures, textDecorations, paintMembers, retainUnderlay);

    internal static bool PaintProvisional(SKCanvas canvas, PageContext context, PageContext.ProvisionalState prefix,
        Func<string, SKImage?>? images, SKColor? background, IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots,
        BrowserDocument document, Func<string, ControlPaintInfo?>? controls, SKRect? cullRect,
        IReadOnlySet<string>? shadowNodes, Func<string, SKImage?>? backgroundImages)
    {
        if (!ReferenceEquals(context.Provisional, prefix) || !ReferenceEquals(context.Document, document)
            || document.LayoutEpoch != prefix.LayoutEpoch || context.StyleRevision != prefix.StyleRevision
            || context.ImageRevision != prefix.ImageRevision || context.FrameRevision != prefix.FrameRevision
            || context.AnimationRevision != prefix.AnimationRevision || CssVisualEffects.UsesEffects(prefix.Styles)
            || !OverflowClip.OnlyEmptyRules(document, prefix.Boxes, prefix.Styles)) return false;
        PaintCore(canvas, prefix.Fragments, null, prefix.Styles, null, images, background, svgRoots, document, controls, null, null, null,
            cullRect, shadowNodes, null, null, null, null, backgroundImages, null, null);
        return true;
    }

    private static void PaintCore(SKCanvas canvas, IReadOnlyList<Fragment> fragments, LayoutResult? layout, IReadOnlyDictionary<string, ComputedStyle> styles, string? fontFamily, Func<string, SKImage?>? images, SKColor? background, IReadOnlyDictionary<string, BrowserDocument.Node>? svgRoots, BrowserDocument? document, Func<string, ControlPaintInfo?>? controls, PopupPaintInfo? popup, Func<Fragment, Rect?>? selectionRect, Func<Fragment, IReadOnlyList<(Rect Rect, bool Active)>?>? findRects, SKRect? cullRect, IReadOnlySet<string>? shadowNodes, IReadOnlyDictionary<string, SKMatrix>? composedTransforms, IReadOnlyDictionary<string, Rect>? legendGaps, FragmentBandIndex? bandIndex, CssVisualEffects.Plan? effectsPlan, Func<string, SKImage?>? backgroundImages, IReadOnlyDictionary<int, SKPicture>? svgPictures, IReadOnlyDictionary<int, ComputedStyle>? textDecorations, IReadOnlySet<int>? paintMembers = null, bool retainUnderlay = false)
    {
        // The direct path clears the whole canvas with the page
        // background. Retained layer surfaces reset to transparent
        // instead: the opaque page background is union-filled over
        // member boxes below, translucent backgrounds keep their
        // historic full clear, and absent backgrounds reset (a
        // reused surface must never resurrect moved content). A
        // live composite-onto paint (retainUnderlay) touches
        // neither: the target already carries the page background
        // plus every earlier layer.
        if (!retainUnderlay)
        {
            if (paintMembers is null)
            {
                if (background is { } pageBackground) canvas.Clear(pageBackground);
            }
            else if (background is { } layerBackground && layerBackground.Alpha != 255)
                canvas.Clear(layerBackground);
            else canvas.Clear(SKColors.Transparent);
        }
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(fragments);
        ArgumentNullException.ThrowIfNull(styles);
        using var fill = new SKPaint { IsAntialias = true };
        using var textPaint = new SKPaint { IsAntialias = true };

        // CSS transforms: layout is unaffected; each fragment in a
        // transformed subtree paints under its node's composed
        // matrix (CssTransform). Null when the document uses none.
        if (PaintTrace.Enabled) PaintTrace.Reset();
        IReadOnlyDictionary<string, SKMatrix>? transforms;
        if (composedTransforms is not null) transforms = composedTransforms;
        else if (document is not null && layout is not null)
        {
            if (PaintTrace.Enabled)
            {
                var composeWatch = System.Diagnostics.Stopwatch.StartNew();
                var composeAlloc0 = GC.GetAllocatedBytesForCurrentThread();
                transforms = CssTransform.ComposeMap(document, styles, layout);
                PaintTrace.ComposeMs = composeWatch.ElapsedMilliseconds;
                PaintTrace.ComposeAllocBytes = GC.GetAllocatedBytesForCurrentThread() - composeAlloc0;
            }
            else transforms = CssTransform.ComposeMap(document, styles, layout);
        }
        else transforms = null;
        if (PaintTrace.Enabled) PaintTrace.ComposeEntries = transforms?.Count ?? 0;
        if (transforms is { Count: 0 }) transforms = null;
        if (!retainUnderlay && background is { } unionBackground && paintMembers is not null && unionBackground.Alpha == 255)
        {
            // Layer paints (retained surfaces) fill only their
            // members' boxes, never the whole canvas: text renders
            // over opaque pixels exactly like the direct paint,
            // while unfilled gaps stay transparent so earlier
            // filter bleed shows through in composite order (§121).
            // The box transform and the text overhang growth match
            // the cull test in the fragment loop, so the fill covers
            // every pixel the paint can touch. Translucent page
            // backgrounds keep the full clear above (stacking
            // translucent fills would diverge); the direct path
            // (paintMembers null) always clears.
            using var unionFill = new SKPaint { Color = unionBackground };
            foreach (var fillIndex in paintMembers)
            {
                if (fillIndex < 0 || fillIndex >= fragments.Count) continue;
                var fillFragment = fragments[fillIndex];
                var fillRect = fillFragment.BorderBox;
                if (fillRect.Width <= 0 || fillRect.Height <= 0) continue;
                var fillBox = new SKRect((float)fillRect.X, (float)fillRect.Y, (float)(fillRect.X + fillRect.Width), (float)(fillRect.Y + fillRect.Height));
                if (transforms is not null && fillFragment.SourceNodeId is { } fillTransformId && transforms.TryGetValue(fillTransformId, out var fillMatrix))
                    fillBox = fillMatrix.MapRect(fillBox);
                if (fillFragment.Text is not null)
                {
                    // Horizontal growth only: italic/oblique overhang
                    // genuinely exceeds the box sideways, but glyph
                    // vertical extents live inside the line box, so a
                    // Top-1/Bottom+1 growth would opaque-fill a pixel
                    // row no member paints (e.g. over an earlier
                    // filtered layer's content, §121) while the direct
                    // paint leaves it untouched.
                    var fillGrow = (float)Math.Max(2, (fillFragment.FontSize > 0 ? fillFragment.FontSize : 16) * 0.3);
                    fillBox = new SKRect(fillBox.Left - fillGrow, fillBox.Top, fillBox.Right + fillGrow, fillBox.Bottom);
                }
                canvas.DrawRect(fillBox, unionFill);
            }
        }

        // CSS visual effects (Tier-3 slice E, Checks section 121):
        // per-fragment effect chains for filter/clip/mask groups
        // and content-visibility skips. The caller may supply the
        // committed generation's plan (built at layout publication);
        // otherwise the plan is built here from the live document.
        // With neither (a gate-free paint of a generation carrying
        // no plan) effects are skipped for the frame.
        CssVisualEffects.Plan? effects = effectsPlan;
        if (effects is null && document is not null && layout is not null && CssVisualEffects.UsesEffects(styles))
            effects = CssVisualEffects.BuildPlan(document, styles, layout, transforms);
        var effectOpen = new List<CssVisualEffects.EffectOp>();
        var maskPlanes = new Dictionary<CssVisualEffects.EffectOp, SKImage?>();

        // Paint-stage overflow clipping (section 274): the
        // per-fragment clip paths of the fragment's clip-container
        // ancestors (OverflowClip). Built only when some style in
        // the document clips at all; the paths are layout
        // coordinates and apply inside the fragment's own
        // transform save below, like its geometry.
        OverflowClip.Plan? overflow = null;
        if (document is not null && layout is not null && OverflowClip.UsesOverflow(styles))
            overflow = OverflowClip.BuildPlan(document, styles, layout, transforms);


        // Band-index pre-filter (Report 5, WS2): when the caller
        // supplies the committed generation's index and a cull rect,
        // iterate only its candidate indices (in paint order) instead
        // of the whole document. The per-fragment cull test below
        // still runs unchanged, so the index can only over-include.
        // The loop always walks fragment INDICES, so the effect
        // plan's per-fragment arrays stay aligned under the index.
        IReadOnlyList<int>? paintIndices = null;
        if (bandIndex is not null && cullRect is { } indexCull)
            paintIndices = bandIndex.Candidates(indexCull);
        var paintCount = paintIndices?.Count ?? fragments.Count;

        for (var pn = 0; pn < paintCount; pn++)
        {
            var fi = paintIndices is not null ? paintIndices[pn] : pn;
            // Retained-layer paint: indices stay in layout space so
            // the effect and overflow plans stay aligned; only the
            // owning layer's members draw. A null set paints all.
            if (paintMembers is not null && !paintMembers.Contains(fi)) continue;
            var fragment = fragments[fi];
            if (PaintTrace.Enabled) PaintTrace.Visited++;
            // content-visibility: hidden — neither paint nor hit-test;
            // the layout (and its cost) is unchanged.
            if (effects is not null && effects.Skip[fi]) { if (PaintTrace.Enabled) PaintTrace.Culled++; continue; }
            var rect = fragment.BorderBox;
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            var skRect = new SKRect((float)rect.X, (float)rect.Y, (float)(rect.X + rect.Width), (float)(rect.Y + rect.Height));
            SKMatrix matrix = default;
            bool hasMatrix = transforms is not null && fragment.SourceNodeId is { } transformId0 && transforms.TryGetValue(transformId0, out matrix);
            // Viewport culling: a fragment whose painted bounds miss the
            // cull rect contributes nothing there. A fragment carrying a
            // box-shadow is never culled (its shadow can reach into the
            // region from a box outside it); a transformed fragment is
            // tested by its mapped bounds; text is grown for glyph
            // overhang. Paint order among the survivors is unchanged.
            // The cull test runs BEFORE the per-fragment style lookup:
            // everything it needs (border box, transform map, shadow
            // membership) is style-free when the caller supplies the
            // per-layout shadow-node set, so an outside-band fragment
            // costs only a bounds test no matter how large the document
            // is (scrolling programme, 2026-12-03: at 73k fragments the
            // style dictionary probe per fragment was the same order as
            // the band paint itself). Without a set, the shadow test
            // falls back to the per-fragment style probe, as before.
            if (cullRect is { } cull)
            {
                bool neverCull = shadowNodes is not null
                    ? fragment.SourceNodeId is { } shadowId && shadowNodes.Contains(shadowId)
                    : HasBoxShadow(fragment.SourceNodeId is { } probeId && styles.TryGetValue(probeId, out var probeStyle) ? probeStyle : null);
                // A filter spreads pixels past the border box (blur,
                // drop-shadow), so a filtered group's fragments are
                // never culled — the same rule shadows follow.
                if (effects is not null && effects.InFiltered[fi]) neverCull = true;
                if (!neverCull)
                {
                    var test = hasMatrix ? matrix.MapRect(skRect) : skRect;
                    if (fragment.Text is not null)
                    {
                        var grow = (float)Math.Max(2, (fragment.FontSize > 0 ? fragment.FontSize : 16) * 0.3);
                        test = new SKRect(test.Left - grow, test.Top - 1, test.Right + grow, test.Bottom + 1);
                    }
                    if (!test.IntersectsWith(cull)) { if (PaintTrace.Enabled) PaintTrace.Culled++; continue; }
                }
            }
            var style = fragment.SourceNodeId is { } id && styles.TryGetValue(id, out var s) ? s : null;
            // visibility is inherited with per-element override, so
            // an element's computed value is the effective one: a
            // hidden or collapsed fragment paints nothing -- no
            // background, border, text or replaced content -- while
            // a descendant whose own computed value is visible
            // still paints when its turn comes. Text fragments
            // carry their text node's id, which has no computed
            // style of its own, so the value resolves through the
            // ancestry to the nearest element that carries one.
            // The skip precedes the transform save and the effect
            // sync, so both canvas stacks stay balanced.
            var visibility = style?.Get("visibility");
            if (visibility is null && fragment.SourceNodeId is { } visId && document is not null)
            {
                var cursor = document.GetById(visId)?.Parent;
                while (visibility is null && cursor is not null)
                {
                    if (styles.TryGetValue(cursor.Id, out var ancestorStyle)) visibility = ancestorStyle.Get("visibility");
                    cursor = cursor.Parent;
                }
            }
            if (visibility?.Trim().ToLowerInvariant() is "hidden" or "collapse")
            { if (PaintTrace.Enabled) PaintTrace.Culled++; continue; }
            // The overflow clips of the fragment's ancestors apply
            // OUTSIDE the fragment's own transform: the plan's paths
            // are page coordinates (each clip owner's composed
            // transform baked in), because a clip lives in its
            // owner's space, not in the clipped fragment's.
            bool overflowClipped = false;
            if (overflow is not null && overflow.Clips[fi] is { } fragmentClips)
            {
                canvas.Save();
                foreach (var clipPath in fragmentClips) canvas.ClipPath(clipPath);
                overflowClipped = true;
            }
            bool transformed = false;
            if (hasMatrix)
            {
                canvas.Save();
                canvas.Concat(matrix);
                transformed = true;
            }
            // Group effects span fragments, so they sync outside the
            // per-fragment transform save (which stays innermost).
            if (effects is not null) CssVisualEffects.SyncPaint(canvas, effectOpen, effects.Chains[fi], maskPlanes, backgroundImages);
            if (fragment.Text is null)
            {
                // The box's used border radii (section 274),
                // resolved once and shared by the shadow, the
                // background, the replaced content and the border.
                var corners = BorderRadius.Resolve(style, skRect, FontSizeOf(style));
                // Outer shadows paint below the element's own
                // background; inset shadows above it (both below the
                // border and content).
                BoxShadow.PaintOuter(canvas, skRect, style, corners);
                if (ParseColor(style?.Get("background-color")) is { } bg && bg.Alpha > 0)
                {
                    fill.Color = bg;
                    var colorClip = BackgroundPaint.ColorClipRect(fragment, skRect, style);
                    if (BackgroundPaint.RoundedClipPath(colorClip, skRect, corners) is { } colorPath)
                    {
                        canvas.DrawPath(colorPath, fill);
                        colorPath.Dispose();
                    }
                    else canvas.DrawRect(colorClip, fill);
                }
                // The background layers paint above the color,
                // below the border and content (CSS 2.1 painting
                // order): url() images from the collected resources
                // and linear gradients, each layer with its own
                // size, position, repeat, origin and clip.
                BackgroundPaint.Paint(canvas, fragment, skRect, style, backgroundImages, corners);
                BoxShadow.PaintInset(canvas, skRect, style, corners);
                if (fragment.SourceNodeId is { } imageNodeId && images?.Invoke(imageNodeId) is { } image)
                {
                    var content = fragment.ContentBox;
                    if (PaintTrace.Enabled) PaintTrace.Images++;
                    PaintReplacedImage(canvas, image, content, style, skRect, corners);
                }

                if (fragment.SourceNodeId is { } svgNodeId && document is not null
                    && svgRoots is not null && svgRoots.TryGetValue(svgNodeId, out var svgNode))
                {
                    var content = fragment.ContentBox;
                    SvgPainter.Paint(canvas, svgNode, document, styles,
                        new SKRect((float)content.X, (float)content.Y, (float)(content.X + content.Width), (float)(content.Y + content.Height)));
                }
                else if (svgPictures is not null && svgPictures.TryGetValue(fi, out var svgPicture))
                    canvas.DrawPicture(svgPicture);
                // Per-side borders (BorderPaint): each side
                // paints at its own computed width, style and
                // color -- a single-side border, a per-side color
                // override and the dashed/double/two-tone styles
                // all reach the canvas here. A fieldset's legend
                // sits ON its top border: the gap span is cut out
                // of the top side, never painted through.
                if (BorderPaint.HasBorder(style))
                {
                    var legendGap = legendGaps is not null
                        ? (fragment.SourceNodeId is { } legendId && legendGaps.TryGetValue(legendId, out var committedGap) ? committedGap : (Rect?)null)
                        : FieldsetLegendGap(fragments, document, fragment);
                    BorderPaint.Paint(canvas, skRect, style, legendGap, corners);
                }

                BorderPaint.PaintOutline(canvas, skRect, style);
                // A list marker glyph (leads backlog block B item
                // 2): the fragment's rect IS the measured ink
                // square (0.3em, placed by layout); the shape is
                // inscribed in it, in the item's text colour.
                if (fragment.MarkerGlyph is not ListMarkerGlyph.None)
                {
                    using var markerPaint = new SKPaint { Color = ParseColor(style?.Get("color")) ?? SKColors.Black, IsAntialias = true };
                    float markerCx = (float)(rect.X + rect.Width / 2), markerCy = (float)(rect.Y + rect.Height / 2), markerR = (float)(rect.Width / 2);
                    switch (fragment.MarkerGlyph)
                    {
                        case ListMarkerGlyph.Disc:
                            canvas.DrawCircle(markerCx, markerCy, markerR, markerPaint);
                            break;
                        case ListMarkerGlyph.Circle:
                            markerPaint.Style = SKPaintStyle.Stroke;
                            markerPaint.StrokeWidth = Math.Max(1f, markerR / 3f);
                            canvas.DrawCircle(markerCx, markerCy, markerR - markerPaint.StrokeWidth / 2, markerPaint);
                            break;
                        case ListMarkerGlyph.Square:
                            canvas.DrawRect(new SKRect((float)rect.X, (float)rect.Y, (float)(rect.X + rect.Width), (float)(rect.Y + rect.Height)), markerPaint);
                            break;
                    }
                }
                // Form controls: the background and border above are the
                // control's chrome (from the UA sheet); the host's
                // control state paints the content — value or label,
                // placeholder, caret, focus ring.
                if (fragment.SourceNodeId is { } controlNodeId && controls?.Invoke(controlNodeId) is { } controlInfo)
                {
                    if (PaintTrace.Enabled) PaintTrace.Controls++;
                    PaintControl(canvas, fragment, controlInfo, images?.Invoke(controlNodeId), style);
                }
            }
            else
            {
                double fontSize = fragment.FontSize > 0 ? fragment.FontSize : FontSizeOf(style);
                // The fragment carries the face it was measured with; the
                // painter resolves it through the same FontResolver and
                // paints the measurer's shaped glyph runs per fallback
                // segment (see PaintShapedRun), so what was measured is
                // what lands on the canvas. Arabic glyphs take their
                // shaped (joined) forms; each line's words were placed
                // in visual order by layout (bidi), and each fragment
                // knows where its glyphs start within its box.
                var face = new FontFace(fragment.FontFamily ?? fontFamily, fragment.FontWeight, fragment.FontItalic,
                    fragment.LetterSpacing, 0, fragment.WordSpacing, 0);
                var typeface = FontResolver.Resolve(face, fragment.Text);
                using var font = new SKFont(typeface, (float)fontSize);
                textPaint.Color = ParseColor(fragment.Color) ?? ParseColor(style?.Get("color")) ?? SKColors.Black;
                var metrics = font.Metrics;
                double lineHeight = metrics.Descent - metrics.Ascent;
                double baselineY = rect.Y + (lineHeight > 0 ? rect.Height * (-metrics.Ascent / lineHeight) : -metrics.Ascent);
                // The page selection's highlight for this run,
                // under its glyphs (the geometry is the view's,
                // computed from this same layout snapshot).
                if (selectionRect?.Invoke(fragment) is { } selRect)
                {
                    using var selPaint = new SKPaint { Color = new SKColor(172, 206, 247), Style = SKPaintStyle.Fill };
                    canvas.DrawRect(new SKRect((float)selRect.X, (float)selRect.Y, (float)(selRect.X + selRect.Width), (float)(selRect.Y + selRect.Height)), selPaint);
                }
                // Find-in-page highlights for this run, over the
                // selection: every match translucent yellow, the
                // active match orange. Geometry is the view's,
                // computed from this same layout snapshot.
                if (findRects?.Invoke(fragment) is { } found)
                {
                    foreach (var (box, active) in found)
                    {
                        using var findPaint = new SKPaint
                        {
                            Color = active ? new SKColor(255, 152, 0, 210) : new SKColor(255, 235, 59, 150),
                            Style = SKPaintStyle.Fill,
                        };
                        canvas.DrawRect(new SKRect((float)box.X, (float)box.Y, (float)(box.X + box.Width), (float)(box.Y + box.Height)), findPaint);
                    }
                }
                // Paint per fallback segment from the SAME shaped result
                // the measurer used: glyph IDs, glyph origins (advances
                // and offsets, kerning included) and the segment's own
                // typeface. Before this, the painter re-shaped through
                // the canvas text path, whose advances differ from the
                // shaper's on kern pairs and ligatures (see the compare
                // README's Fonts entry for the measured deltas).
                // GlyphOffsetX: for an RTL word the trailing space sits at
                // the fragment's left edge (it follows the word logically,
                // precedes it visually), so the glyphs start that far in.
                double advance = fragment.GlyphOffsetX;
                var textWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
                if (PaintTrace.Enabled) PaintTrace.TextFragments++;
                foreach (var segment in FontFallback.SegmentText(fragment.Text, face))
                {
                    var shapeWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
                    if (face.HasSpacing
                        && FontFallback.ShapeSpaced(segment.Text, segment.Typeface, fontSize, face.LetterSpacingAt(fontSize), face.WordSpacingAt(fontSize)) is { } spaced)
                    {
                        if (shapeWatch is not null) PaintTrace.ShapeMs += shapeWatch.ElapsedMilliseconds;
                        if (PaintTrace.Enabled) { PaintTrace.Segments++; PaintTrace.Glyphs += spaced.Glyphs.Length; }
                        var spacedDrawWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
                        PaintSpacedRun(canvas, spaced, segment.Typeface, fontSize, rect.X + advance, baselineY, textPaint);
                        if (spacedDrawWatch is not null) PaintTrace.DrawMs += spacedDrawWatch.ElapsedMilliseconds;
                        advance += spaced.Width;
                        continue;
                    }
                    var shaped = FontFallback.Shape(segment.Text, segment.Typeface, (float)fontSize);
                    if (shapeWatch is not null) PaintTrace.ShapeMs += shapeWatch.ElapsedMilliseconds;
                    if (PaintTrace.Enabled) { PaintTrace.Segments++; PaintTrace.Glyphs += shaped.Points.Length; }
                    var drawWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
                    PaintShapedRun(canvas, shaped, segment.Text, segment.Typeface, fontSize, rect.X + advance, baselineY, textPaint);
                    if (drawWatch is not null) PaintTrace.DrawMs += drawWatch.ElapsedMilliseconds;
                    advance += shaped.Width;
                }
                ComputedStyle? decoration = null;
                if (document is not null) decoration = FindTextDecoration(document, styles, fragment.SourceNodeId);
                else textDecorations?.TryGetValue(fi, out decoration);
                PaintTextDecorations(canvas, decoration, rect.X + fragment.GlyphOffsetX, rect.X + advance, baselineY, font, fontSize, textPaint.Color);
                if (textWatch is not null) PaintTrace.TextMs += textWatch.ElapsedMilliseconds;
            }
            if (transformed) canvas.Restore();
            if (overflowClipped) canvas.Restore();
            if (PaintTrace.Enabled) PaintTrace.Drawn++;

        }
        // Effect layers close before the popup: popups are page UI and
        // never inherit element effects.
        if (effects is not null) CssVisualEffects.PopAll(canvas, effectOpen, maskPlanes);
        foreach (var plane in maskPlanes.Values) plane?.Dispose();
        maskPlanes.Clear();
        // An open control popup paints last, above the page.
        if (popup is not null) PaintPopup(canvas, popup);
    }

    /// <summary>Lists show at most this many rows; longer lists
    /// scroll (the paint info's Offset is the first visible row).</summary>
    public const int MaxVisibleRows = 10;

    /// <summary>The calendar popup's fixed metrics, shared by
    /// painting and hit testing: (pad, cell width, row height,
    /// header height, weekday-row height).</summary>
    public static (double Pad, double Cell, double Row, double Header, double Weekday) CalendarMetrics() => (6, 26, 24, 22, 15);

    /// <summary>The month popup's fixed metrics: (pad, cell width,
    /// row height, header height) for a 4x3 month grid.</summary>
    public static (double Pad, double Cell, double Row, double Header) MonthMetrics() => (6, 40, 26, 22);

    /// <summary>The popup geometry the painter and the host's hit
    /// testing share. A list hangs below its anchor (width = the
    /// wider of the anchor and 120, one row per option, capped at
    /// MaxVisibleRows); a color palette is a 4x4 grid of 24px cells
    /// with 3px gaps; calendar and month grids use their fixed
    /// metrics. When the viewport height is known and the popup
    /// would run past its bottom edge while fitting above the
    /// anchor, it flips above instead.</summary>
    public static (Rect Rect, double Unit) PopupGeometry(PopupPaintInfo popup)
    {
        var anchor = popup.Anchor;
        double height, width, unit;
        if (popup.Form is "calendar" or "week")
        {
            var m = CalendarMetrics();
            width = m.Pad * 2 + m.Cell * 7;
            height = m.Pad * 2 + m.Header + m.Weekday + m.Row * 6;
            unit = m.Cell;
        }
        else if (popup.Form == "month")
        {
            var m = MonthMetrics();
            width = m.Pad * 2 + m.Cell * 4;
            height = m.Pad * 2 + m.Header + m.Row * 3;
            unit = m.Cell;
        }
        else if (popup.Kind == ControlKind.Color)
        {
            double cell = 24, gap = 3, pad = 6;
            width = height = pad * 2 + cell * 4 + gap * 3;
            unit = cell + gap;
        }
        else
        {
            unit = Math.Max(18, popup.FontSize * 1.6);
            width = Math.Max(anchor.Width, 120);
            height = unit * Math.Min(popup.Options.Count, MaxVisibleRows);
        }
        double y = anchor.Y + anchor.Height + 1;
        if (popup.ViewportHeight > 0 && y + height > popup.ViewportHeight && anchor.Y - 1 - height >= 0)
            y = anchor.Y - 1 - height;
        return (new Rect(anchor.X, y, width, height), unit);
    }

    private static void PaintPopup(SKCanvas canvas, PopupPaintInfo popup)
    {
        var (rect, unit) = PopupGeometry(popup);
        var skRect = new SKRect((float)rect.X, (float)rect.Y, (float)(rect.X + rect.Width), (float)(rect.Y + rect.Height));
        using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 40), Style = SKPaintStyle.Fill };
        canvas.DrawRect(new SKRect(skRect.Left + 2, skRect.Top + 2, skRect.Right + 2, skRect.Bottom + 2), shadow);
        using var back = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
        canvas.DrawRect(skRect, back);
        using var edge = new SKPaint { Color = new SKColor(0x76, 0x76, 0x76), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
        canvas.DrawRect(new SKRect(skRect.Left + 0.5f, skRect.Top + 0.5f, skRect.Right - 0.5f, skRect.Bottom - 0.5f), edge);

        if (popup.Kind == ControlKind.Color)
        {
            double pad = 6, cell = 24;
            for (int i = 0; i < popup.Options.Count && i < 16; i++)
            {
                double cx = rect.X + pad + (i % 4) * unit;
                double cy = rect.Y + pad + (i / 4) * unit;
                var cellRect = new SKRect((float)cx, (float)cy, (float)(cx + cell), (float)(cy + cell));
                if (SKColor.TryParse(popup.Options[i], out var color))
                {
                    using var cellFill = new SKPaint { Color = color, Style = SKPaintStyle.Fill };
                    canvas.DrawRect(cellRect, cellFill);
                }
                using var cellEdge = new SKPaint { Color = new SKColor(0xc8, 0xc8, 0xc8), Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
                canvas.DrawRect(cellRect, cellEdge);
                if (i == popup.Highlight)
                {
                    using var hi = new SKPaint { Color = new SKColor(0x1a, 0x73, 0xe8), Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = true };
                    canvas.DrawRect(new SKRect(cellRect.Left - 1, cellRect.Top - 1, cellRect.Right + 1, cellRect.Bottom + 1), hi);
                }
            }
            return;
        }

        if (popup.Form is "calendar" or "week") { PaintCalendar(canvas, popup, rect); return; }
        if (popup.Form == "month") { PaintMonthGrid(canvas, popup, rect); return; }

        using var rowText = new SKPaint { IsAntialias = true };
        int lastRow = Math.Min(popup.Options.Count, popup.Offset + MaxVisibleRows);
        for (int i = popup.Offset; i < lastRow; i++)
        {
            double rowY = rect.Y + (i - popup.Offset) * unit;
            if (i == popup.Highlight)
            {
                using var hiFill = new SKPaint { Color = new SKColor(0x1a, 0x73, 0xe8), Style = SKPaintStyle.Fill };
                canvas.DrawRect(new SKRect((float)rect.X, (float)rowY, (float)(rect.X + rect.Width), (float)(rowY + unit)), hiFill);
            }
            rowText.Color = i == popup.Highlight ? SKColors.White : SKColors.Black;
            var typeface = FontResolver.Resolve(popup.Face);
            using var font = new SKFont(typeface, (float)popup.FontSize);
            double baseline = rowY + (unit / 2) - (font.Metrics.Ascent + font.Metrics.Descent) / 2;
            canvas.Save();
            canvas.ClipRect(new SKRect((float)rect.X, (float)rowY, (float)(rect.X + rect.Width), (float)(rowY + unit)));
            PaintShapedText(canvas, popup.Options[i], popup.Face, popup.FontSize, rect.X + 6, baseline, rowText);
            canvas.Restore();
        }
    }

    /// <summary>The first grid cell of a calendar popup: the Sunday
    /// on or before the first of the cursor's month.</summary>
    public static DateOnly CalendarFirstCell(DateOnly cursor)
    {
        var first = new DateOnly(cursor.Year, cursor.Month, 1);
        return first.AddDays(-(int)first.DayOfWeek);
    }

    private static void PaintCentered(SKCanvas canvas, string text, FontFace face, double fontSize, double centerX, double rowTop, double rowHeight, SKPaint paint)
    {
        var typeface = FontResolver.Resolve(face, text);
        using var font = new SKFont(typeface, (float)fontSize);
        double baseline = rowTop + (rowHeight / 2) - (font.Metrics.Ascent + font.Metrics.Descent) / 2;
        double width = MeasureShapedWidth(text, face, fontSize);
        PaintShapedText(canvas, text, face, fontSize, centerX - width / 2, baseline, paint);
    }

    private static void PaintCalendar(SKCanvas canvas, PopupPaintInfo popup, Rect rect)
    {
        var m = CalendarMetrics();
        if (!DateOnly.TryParseExact(popup.Cursor ?? "", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var cursor))
            cursor = DateOnly.FromDateTime(DateTime.Today);
        using var text = new SKPaint { IsAntialias = true, Color = SKColors.Black };
        using var gray = new SKPaint { IsAntialias = true, Color = new SKColor(0xb0, 0xb0, 0xb0) };
        double headerY = rect.Y + m.Pad;
        PaintCentered(canvas, "\u2039", popup.Face, popup.FontSize, rect.X + 14, headerY, m.Header, text);
        PaintCentered(canvas, cursor.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture), popup.Face, popup.FontSize, rect.X + rect.Width / 2, headerY, m.Header, text);
        PaintCentered(canvas, "\u203A", popup.Face, popup.FontSize, rect.X + rect.Width - 14, headerY, m.Header, text);
        double weekY = headerY + m.Header;
        string[] days = ["Su", "Mo", "Tu", "We", "Th", "Fr", "Sa"];
        for (int i = 0; i < 7; i++)
            PaintCentered(canvas, days[i], popup.Face, popup.FontSize - 2, rect.X + m.Pad + m.Cell * (i + 0.5), weekY, m.Weekday, gray);
        double gridY = weekY + m.Weekday;
        var firstCell = CalendarFirstCell(cursor);
        bool weekMode = popup.Form == "week";
        var weekStart = cursor.AddDays(-(int)cursor.DayOfWeek);
        for (int i = 0; i < 42; i++)
        {
            var date = firstCell.AddDays(i);
            double cx = rect.X + m.Pad + m.Cell * (i % 7);
            double cy = gridY + m.Row * (i / 7);
            bool highlighted = weekMode ? date >= weekStart && date <= weekStart.AddDays(6) : date == cursor;
            if (highlighted)
            {
                using var hiFill = new SKPaint { Color = new SKColor(0x1a, 0x73, 0xe8), Style = SKPaintStyle.Fill };
                canvas.DrawRect(new SKRect((float)cx, (float)cy, (float)(cx + m.Cell), (float)(cy + m.Row)), hiFill);
            }
            var paint = highlighted ? new SKPaint { IsAntialias = true, Color = SKColors.White } : date.Month == cursor.Month ? text : gray;
            PaintCentered(canvas, date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture), popup.Face, popup.FontSize, cx + m.Cell / 2, cy, m.Row, paint);
            if (!ReferenceEquals(paint, text) && !ReferenceEquals(paint, gray)) paint.Dispose();
        }
    }

    private static void PaintMonthGrid(SKCanvas canvas, PopupPaintInfo popup, Rect rect)
    {
        var m = MonthMetrics();
        int year = DateTime.Today.Year, month = 1;
        if (popup.Cursor is { Length: 7 } cursor && int.TryParse(cursor.AsSpan(0, 4), out var y) && int.TryParse(cursor.AsSpan(5, 2), out var mo)) { year = y; month = mo; }
        using var text = new SKPaint { IsAntialias = true, Color = SKColors.Black };
        double headerY = rect.Y + m.Pad;
        PaintCentered(canvas, "\u2039", popup.Face, popup.FontSize, rect.X + 14, headerY, m.Header, text);
        PaintCentered(canvas, year.ToString(System.Globalization.CultureInfo.InvariantCulture), popup.Face, popup.FontSize, rect.X + rect.Width / 2, headerY, m.Header, text);
        PaintCentered(canvas, "\u203A", popup.Face, popup.FontSize, rect.X + rect.Width - 14, headerY, m.Header, text);
        string[] names = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
        double gridY = headerY + m.Header;
        for (int i = 0; i < 12; i++)
        {
            double cx = rect.X + m.Pad + m.Cell * (i % 4);
            double cy = gridY + m.Row * (i / 4);
            if (i + 1 == month)
            {
                using var hiFill = new SKPaint { Color = new SKColor(0x1a, 0x73, 0xe8), Style = SKPaintStyle.Fill };
                canvas.DrawRect(new SKRect((float)cx, (float)cy, (float)(cx + m.Cell), (float)(cy + m.Row)), hiFill);
                using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
                PaintCentered(canvas, names[i], popup.Face, popup.FontSize, cx + m.Cell / 2, cy, m.Row, white);
            }
            else PaintCentered(canvas, names[i], popup.Face, popup.FontSize, cx + m.Cell / 2, cy, m.Row, text);
        }
    }

    /// <summary>Paints a text fragment's decorations (CSS Text
    /// Decoration): the underline / overline / line-through lines
    /// the nearest decoration-carrying ancestor-or-self element
    /// establishes. Decorations are not inherited as a property --
    /// the element that declares one draws it across its inline
    /// descendants' text -- so the carrier is found by walking the
    /// fragment's ancestry to the first element whose computed
    /// text-decoration-line is present and not none (an element's
    /// own none adds no decoration of its own; it does not erase
    /// an ancestor's). The walk stops at an out-of-flow or atomic
    /// boundary (a floated, absolutely positioned or inline-block
    /// ancestor starts an independent formatting context an
    /// ancestor's decoration does not cross) -- but the boundary
    /// element's OWN declaration is read first: an inline-block
    /// link's underline applies to its own text even though no
    /// ancestor's decoration would cross into it. The line colour is the
    /// carrier's text-decoration-color, or its color when the
    /// decoration colour is currentcolor (the initial value);
    /// thickness is the carrier's text-decoration-thickness, or
    /// the font's own underline thickness for auto / from-font.
    /// Only the solid style is drawn; double / dotted / dashed /
    /// wavy read as solid (recorded with leads block B item 1).</summary>
    private static ComputedStyle? FindTextDecoration(BrowserDocument document, IReadOnlyDictionary<string, ComputedStyle> styles, string? startId)
    {
        if (startId is null) return null;
        var node = document.GetById(startId);
        bool self = true;
        while (node is not null)
        {
            if (node.Kind == BrowserNodeKind.Element && styles.TryGetValue(node.Id, out var style))
            {
                if (style.Get("text-decoration-line") is { } declared
                    && !declared.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
                    return style;
                if (!self)
                {
                    var display = style.Get("display");
                    if (style.Get("float") is "left" or "right"
                        || style.Get("position") is "absolute" or "fixed"
                        || display is "inline-block" or "inline-table" or "inline-flex" or "inline-grid")
                        break;
                }
            }
            self = false;
            node = node.Parent;
        }
        return null;
    }

    internal static IReadOnlyDictionary<int, ComputedStyle>? CaptureTextDecorations(LayoutResult layout, BrowserDocument document, IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        var byNode = new Dictionary<string, ComputedStyle?>(StringComparer.Ordinal);
        Dictionary<int, ComputedStyle>? result = null;
        for (int i = 0; i < layout.Fragments.Count; i++)
        {
            var fragment = layout.Fragments[i];
            if (fragment.Text is null || fragment.SourceNodeId is not { } id) continue;
            if (!byNode.TryGetValue(id, out var carrier)) byNode[id] = carrier = FindTextDecoration(document, styles, id);
            if (carrier is not null) (result ??= []).Add(i, carrier);
        }
        return result;
    }

    private static void PaintTextDecorations(SKCanvas canvas, ComputedStyle? carrier, double x0, double x1, double baselineY, SKFont font, double fontSize, SKColor textColor)
    {
        var line = carrier?.Get("text-decoration-line");
        if (carrier is null || line is null || x1 - x0 < 0.5) return;
        var metrics = font.Metrics;
        double thickness = metrics.UnderlineThickness is { } fontThickness && fontThickness > 0
            ? fontThickness : Math.Max(1, fontSize * 0.05);
        if (carrier.Get("text-decoration-thickness") is { } thicknessRaw
            && !thicknessRaw.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)
            && !thicknessRaw.Trim().Equals("from-font", StringComparison.OrdinalIgnoreCase)
            && CssCalc.TryParse(thicknessRaw, out var thicknessCalc)
            && thicknessCalc.ResolveLength(new CssLengthContext(fontSize, fontSize, null, 1280, 800)) is { } thicknessPx
            && thicknessPx > 0)
            thickness = thicknessPx;
        var color = textColor;
        if (carrier.Get("text-decoration-color") is { } decorationColor
            && !decorationColor.Trim().Equals("currentcolor", StringComparison.OrdinalIgnoreCase)
            && ParseColor(decorationColor) is { } parsedDecoration) color = parsedDecoration;
        else if (ParseColor(carrier.Get("color")) is { } carrierColor) color = carrierColor;
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        void Bar(double top) => canvas.DrawRect(new SKRect((float)x0, (float)top, (float)x1, (float)(top + thickness)), paint);
        foreach (var part in line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "underline":
                    double offset = metrics.UnderlinePosition is { } fontPosition ? fontPosition : Math.Max(1, fontSize * 0.08);
                    Bar(baselineY + offset);
                    break;
                case "line-through":
                    double strike = metrics.XHeight > 0 ? metrics.XHeight / 2 : fontSize * 0.26;
                    Bar(baselineY - strike - thickness / 2);
                    break;
                case "overline":
                    double cap = metrics.CapHeight > 0 ? metrics.CapHeight : fontSize * 0.72;
                    Bar(baselineY - cap - thickness);
                    break;
            }
        }
    }

    /// <summary>Paints shaped text at a point, segment by segment through
    /// the same fallback + shaping path the measurer uses.</summary>
    private static void PaintShapedText(SKCanvas canvas, string text, FontFace face, double fontSize, double x, double baselineY, SKPaint paint)
    {
        double advance = 0;
        foreach (var segment in FontFallback.SegmentText(text, face))
        {
            if (face.HasSpacing
                && FontFallback.ShapeSpaced(segment.Text, segment.Typeface, fontSize, face.LetterSpacingAt(fontSize), face.WordSpacingAt(fontSize)) is { } spaced)
            {
                PaintSpacedRun(canvas, spaced, segment.Typeface, fontSize, x + advance, baselineY, paint);
                advance += spaced.Width;
                continue;
            }
            var shaped = FontFallback.Shape(segment.Text, segment.Typeface, (float)fontSize);
            PaintShapedRun(canvas, shaped, segment.Text, segment.Typeface, fontSize, x + advance, baselineY, paint);
            advance += shaped.Width;
        }
    }

    private static double MeasureShapedWidth(string text, FontFace face, double fontSize)
    {
        double width = 0;
        double letterSpacing = face.LetterSpacingAt(fontSize), wordSpacing = face.WordSpacingAt(fontSize);
        foreach (var segment in FontFallback.SegmentText(text, face))
            width += FontFallback.ShapeWidth(segment.Text, segment.Typeface, fontSize, letterSpacing, wordSpacing);
        return width;
    }

    /// <summary>Paints a form control's content into its laid-out box:
    /// a text input's value (or its placeholder, grayed) clipped to the
    /// content box, with the caret when focused; a button's label,
    /// centred. A focused control gets an accent ring inside its border.</summary>
    /// <summary>Paints a replaced element's image into its content
    /// box under object-fit and object-position (CSS Images):
    /// fill stretches the image to the box (the default); contain
    /// scales it whole inside the box (letterboxed); cover scales
    /// it to fill the box, cropping the overflow; none paints it
    /// at its natural size; scale-down is none when the natural
    /// size fits the box, else contain. The concrete object size
    /// is placed per object-position and the paint is clipped to
    /// the content box, which is where cover and none crop.
    /// Before section 220 the paint always stretched (fill),
    /// whatever the style said: the box was exact and the picture
    /// inside it was not (the DebConf banner, leads item 5b).</summary>
    private static void PaintReplacedImage(SKCanvas canvas, SKImage image, Rect content, ComputedStyle? style, SKRect? borderBox = null, BorderRadius? corners = null)
    {

        var box = new SKRect((float)content.X, (float)content.Y, (float)(content.X + content.Width), (float)(content.Y + content.Height));
        double bw = content.Width, bh = content.Height, iw = image.Width, ih = image.Height;
        if (iw <= 0 || ih <= 0 || bw <= 0 || bh <= 0) { canvas.DrawImage(image, box); return; }
        double ow, oh;
        switch ((style?.Get("object-fit") ?? "fill").Trim().ToLowerInvariant())
        {
            case "contain": { double s = Math.Min(bw / iw, bh / ih); ow = iw * s; oh = ih * s; break; }
            case "cover": { double s = Math.Max(bw / iw, bh / ih); ow = iw * s; oh = ih * s; break; }
            case "none": ow = iw; oh = ih; break;
            case "scale-down":
                if (iw <= bw && ih <= bh) { ow = iw; oh = ih; }
                else { double s = Math.Min(bw / iw, bh / ih); ow = iw * s; oh = ih * s; }
                break;
            default: ow = bw; oh = bh; break;
        }
        var (offX, offY) = ObjectPositionOffset(style?.Get("object-position"), bw - ow, bh - oh, bw, bh);
        double dx = content.X + offX, dy = content.Y + offY;
        canvas.Save();
        // Section 274: replaced content clips to the content
        // box's radius curve (the border box's radii inset to the
        // content edge), not the square content box -- an img with
        // border-radius and object-fit: cover crops along the
        // curve in Chrome.
        if (borderBox is { } bb && corners is { } boxCorners && !boxCorners.IsZero)
        {
            var contentCorners = boxCorners.Inset(box.Left - bb.Left, box.Top - bb.Top, bb.Right - box.Right, bb.Bottom - box.Bottom);
            if (!contentCorners.IsZero)
            {
                using var path = contentCorners.Path(box);
                canvas.ClipPath(path);
            }
            else canvas.ClipRect(box);
        }
        else canvas.ClipRect(box);
        canvas.DrawImage(image, new SKRect((float)dx, (float)dy, (float)(dx + ow), (float)(dy + oh)));
        canvas.Restore();
    }


    /// <summary>Resolves object-position to the concrete object's
    /// offset from the content box's top-left. freeX/freeY are the
    /// free space per axis (box minus object; negative when the
    /// object overflows, as under cover). A percentage aligns the
    /// same relative point of object and box -- an offset of
    /// free * p; a bare length is an offset from the start edge;
    /// the keyword forms pair a keyword with an optional offset
    /// from that edge (a percentage offset there is of the box's
    /// own size). An axis no value names is centered; the default
    /// is 50% 50%.</summary>
    private static (double X, double Y) ObjectPositionOffset(string? raw, double freeX, double freeY, double boxW, double boxH)
    {
        double? x = null, y = null;
        if (raw is not null)
        {
            var tokens = raw.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i].ToLowerInvariant();
                if (token is "left" or "right")
                {
                    double off = 0;
                    if (i + 1 < tokens.Length && TryPositionLength(tokens[i + 1], boxW, out var edge)) { off = edge; i++; }
                    x = token == "left" ? off : freeX - off;
                }
                else if (token is "top" or "bottom")
                {
                    double off = 0;
                    if (i + 1 < tokens.Length && TryPositionLength(tokens[i + 1], boxH, out var edge)) { off = edge; i++; }
                    y = token == "top" ? off : freeY - off;
                }
                else if (token == "center")
                {
                    if (x is null) x = freeX / 2; else if (y is null) y = freeY / 2;
                }
                else if (!token.EndsWith('%') && TryPositionLength(token, 0, out var len))
                {
                    if (x is null) x = len; else if (y is null) y = len;
                }
                else if (token.EndsWith('%') && double.TryParse(token[..^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pct))
                {
                    if (x is null) x = freeX * pct / 100; else if (y is null) y = freeY * pct / 100;
                }
            }
        }
        return (x ?? freeX / 2, y ?? freeY / 2);
    }

    /// <summary>A position component as a length: a percentage
    /// resolves against the given basis (the box's size, for the
    /// keyword-offset form); a px length or a bare number is
    /// itself. Other units do not resolve here.</summary>
    private static bool TryPositionLength(string token, double basis, out double value)
    {
        value = 0;
        if (token.EndsWith('%') && double.TryParse(token[..^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pct)) { value = basis * pct / 100; return true; }
        var number = token.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? token[..^2] : token;
        return double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private static void PaintControl(SKCanvas canvas, Fragment fragment, ControlPaintInfo info, SKImage? image = null, ComputedStyle? style = null)
    {
        if (info.Kind == ControlKind.Hidden) return;
        if (info.Disabled)
        {
            // Grayed: the whole content paints through a translucent
            // layer (the focus ring below stays outside it — a disabled
            // control is never focused, so none is drawn).
            canvas.SaveLayer(new SKPaint { Color = new SKColor(0, 0, 0, 150) });
            PaintControlContent(canvas, fragment, info, image, style);
            canvas.Restore();
            return;
        }
        PaintControlContent(canvas, fragment, info, image, style);
    }

    private static void PaintControlContent(SKCanvas canvas, Fragment fragment, ControlPaintInfo info, SKImage? image, ComputedStyle? style = null)
    {
        var content = fragment.ContentBox;
        var typeface = FontResolver.Resolve(info.Face);
        using var font = new SKFont(typeface, (float)info.FontSize);
        // Center on the same quantized line metrics layout used, so
        // painted control text sits where the box geometry says it does.
        var (ascent, descent, lineHeight) = HarfBuzzTextMeasurer.LineMetrics(typeface, info.FontSize);
        double baseline = content.Y + (content.Height - lineHeight) / 2 + ascent;
        if (info.Kind == ControlKind.TextInput)
        {
            string shown = info.Text.Length > 0 ? info.Text : info.Placeholder ?? "";
            if (info.ComposingText is not null)
            {
                int cs = Math.Clamp(info.CompositionStart, 0, info.Text.Length);
                int ce = Math.Clamp(info.CompositionEnd, cs, info.Text.Length);
                shown = info.Text[..cs] + info.ComposingText + info.Text[ce..];
                using var compPaint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
                canvas.Save();
                canvas.ClipRect(new SKRect((float)content.X, (float)content.Y, (float)(content.X + content.Width), (float)(content.Y + content.Height)));
                PaintShapedText(canvas, shown, info.Face, info.FontSize, content.X + 2, baseline, compPaint);
                canvas.Restore();
                double ux1 = content.X + 2 + MeasureShapedWidth(info.Text[..cs], info.Face, info.FontSize);
                double ux2 = ux1 + MeasureShapedWidth(info.ComposingText, info.Face, info.FontSize);
                using var ulPaint = new SKPaint { Color = SKColors.Black, StrokeWidth = 1 };
                canvas.DrawLine((float)ux1, (float)(baseline + descent + 1), (float)ux2, (float)(baseline + descent + 1), ulPaint);
                return;
            }
            if (info.Focused && info.SelectionAnchor >= 0 && info.SelectionAnchor != info.Caret)
            {
                int lo = Math.Clamp(Math.Min(info.SelectionAnchor, info.Caret), 0, info.Text.Length);
                int hi = Math.Clamp(Math.Max(info.SelectionAnchor, info.Caret), 0, info.Text.Length);
                double x1 = content.X + 2 + MeasureShapedWidth(info.Text[..lo], info.Face, info.FontSize);
                double x2 = x1 + MeasureShapedWidth(info.Text[lo..hi], info.Face, info.FontSize);
                using var selFill = new SKPaint { Color = new SKColor(0xb5, 0xd5, 0xff), Style = SKPaintStyle.Fill };
                canvas.DrawRect(new SKRect((float)x1, (float)(content.Y + 2), (float)x2, (float)(content.Y + content.Height - 2)), selFill);
            }
            if (shown.Length > 0)
            {
                using var paint = new SKPaint { Color = info.Text.Length > 0 ? SKColors.Black : new SKColor(0x75, 0x75, 0x75), IsAntialias = true };
                canvas.Save();
                canvas.ClipRect(new SKRect((float)content.X, (float)content.Y, (float)(content.X + content.Width), (float)(content.Y + content.Height)));
                PaintShapedText(canvas, shown, info.Face, info.FontSize, content.X + 2, baseline, paint);
                canvas.Restore();
            }
            if (info.Focused)
            {
                int caret = Math.Clamp(info.Caret, 0, info.Text.Length);
                double caretX = content.X + 2 + MeasureShapedWidth(info.Text[..caret], info.Face, info.FontSize);
                using var caretPaint = new SKPaint { Color = SKColors.Black, StrokeWidth = 1 };
                canvas.DrawLine((float)caretX, (float)(baseline - ascent), (float)caretX, (float)(baseline + descent), caretPaint);
            }
        }
        else if (info.Kind == ControlKind.TextArea)
        {
            string shown = info.Text.Length > 0 ? info.Text : info.Placeholder ?? "";
            int compStart = -1, compLength = 0;
            if (info.ComposingText is not null)
            {
                int cs = Math.Clamp(info.CompositionStart, 0, info.Text.Length);
                int ce = Math.Clamp(info.CompositionEnd, cs, info.Text.Length);
                shown = info.Text[..cs] + info.ComposingText + info.Text[ce..];
                compStart = cs;
                compLength = info.ComposingText.Length;
            }
            var lines = shown.Split('\n');
            using var paint = new SKPaint { Color = info.Text.Length > 0 ? SKColors.Black : new SKColor(0x75, 0x75, 0x75), IsAntialias = true };
            canvas.Save();
            canvas.ClipRect(new SKRect((float)content.X, (float)content.Y, (float)(content.X + content.Width), (float)(content.Y + content.Height)));
            if (info.Focused && info.SelectionAnchor >= 0 && info.SelectionAnchor != info.Caret && info.Text.Length > 0)
            {
                int selLo = Math.Clamp(Math.Min(info.SelectionAnchor, info.Caret), 0, info.Text.Length);
                int selHi = Math.Clamp(Math.Max(info.SelectionAnchor, info.Caret), 0, info.Text.Length);
                using var selFill = new SKPaint { Color = new SKColor(0xb5, 0xd5, 0xff), Style = SKPaintStyle.Fill };
                int offset = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    int lineLo = Math.Max(selLo, offset), lineHi = Math.Min(selHi, offset + lines[i].Length);
                    if (lineLo < lineHi)
                    {
                        double x1 = content.X + 2 + MeasureShapedWidth(info.Text[offset..lineLo], info.Face, info.FontSize);
                        double x2 = x1 + MeasureShapedWidth(info.Text[lineLo..lineHi], info.Face, info.FontSize);
                        canvas.DrawRect(new SKRect((float)x1, (float)(content.Y + 2 + i * lineHeight), (float)x2, (float)(content.Y + 2 + (i + 1) * lineHeight)), selFill);
                    }
                    offset += lines[i].Length + 1;
                }
            }
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Length > 0)
                    PaintShapedText(canvas, lines[i], info.Face, info.FontSize, content.X + 2, content.Y + 2 + ascent + i * lineHeight, paint);
            if (compStart >= 0 && compLength > 0)
            {
                // Underline the composing segment on its line.
                int offset = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (compStart >= offset && compStart <= offset + lines[i].Length)
                    {
                        double ux1 = content.X + 2 + MeasureShapedWidth(lines[i][..(compStart - offset)], info.Face, info.FontSize);
                        double ux2 = ux1 + MeasureShapedWidth(lines[i].Substring(compStart - offset, Math.Min(compLength, lines[i].Length - (compStart - offset))), info.Face, info.FontSize);
                        using var ulPaint = new SKPaint { Color = SKColors.Black, StrokeWidth = 1 };
                        canvas.DrawLine((float)ux1, (float)(content.Y + 2 + (i + 1) * lineHeight - 1), (float)ux2, (float)(content.Y + 2 + (i + 1) * lineHeight - 1), ulPaint);
                        break;
                    }
                    offset += lines[i].Length + 1;
                }
            }
            canvas.Restore();
            if (info.Focused)
            {
                int caret = Math.Clamp(info.Caret, 0, info.Text.Length);
                int lineIndex = info.Text[..caret].Count(c => c == '\n');
                int lineStart = caret == 0 ? 0 : info.Text.LastIndexOf('\n', caret - 1) + 1;
                double caretX = content.X + 2 + MeasureShapedWidth(info.Text[lineStart..caret], info.Face, info.FontSize);
                double top = content.Y + 2 + lineIndex * lineHeight;
                using var caretPaint = new SKPaint { Color = SKColors.Black, StrokeWidth = 1 };
                canvas.DrawLine((float)caretX, (float)top, (float)caretX, (float)(top + lineHeight), caretPaint);
            }
        }
        else if (info.Kind == ControlKind.Checkbox || info.Kind == ControlKind.Radio)
        {
            using var fill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
            using var stroke = new SKPaint { Color = new SKColor(0x76, 0x76, 0x76), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            var box = new SKRect((float)content.X + 0.5f, (float)content.Y + 0.5f, (float)(content.X + content.Width) - 0.5f, (float)(content.Y + content.Height) - 0.5f);
            if (info.Kind == ControlKind.Checkbox)
            {
                canvas.DrawRect(box, fill);
                canvas.DrawRect(box, stroke);
                if (info.Checked)
                {
                    using var check = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, IsAntialias = true };
                    using var path = new SKPath();
                    double w = content.Width, h = content.Height;
                    path.MoveTo((float)(content.X + w * 0.22), (float)(content.Y + h * 0.52));
                    path.LineTo((float)(content.X + w * 0.43), (float)(content.Y + h * 0.74));
                    path.LineTo((float)(content.X + w * 0.78), (float)(content.Y + h * 0.26));
                    canvas.DrawPath(path, check);
                }
            }
            else
            {
                float cx = (float)(content.X + content.Width / 2), cy = (float)(content.Y + content.Height / 2);
                float r = (float)(Math.Min(content.Width, content.Height) / 2 - 0.5);
                canvas.DrawCircle(cx, cy, r, fill);
                canvas.DrawCircle(cx, cy, r, stroke);
                if (info.Checked)
                {
                    using var dot = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = true };
                    canvas.DrawCircle(cx, cy, r * 0.45f, dot);
                }
            }
        }
        else if (info.Kind == ControlKind.Range)
        {
            double value = double.TryParse(info.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : (info.RangeMin + info.RangeMax) / 2;
            double fraction = info.RangeMax > info.RangeMin ? Math.Clamp((value - info.RangeMin) / (info.RangeMax - info.RangeMin), 0, 1) : 0;
            double midY = content.Y + content.Height / 2;
            double thumbX = content.X + 7 + fraction * Math.Max(0, content.Width - 14);
            using var track = new SKPaint { Color = new SKColor(0xc8, 0xc8, 0xc8), StrokeWidth = 3, IsAntialias = true };
            canvas.DrawLine((float)(content.X + 7), (float)midY, (float)(content.X + content.Width - 7), (float)midY, track);
            using var thumbFill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
            using var thumbStroke = new SKPaint { Color = new SKColor(0x76, 0x76, 0x76), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            canvas.DrawCircle((float)thumbX, (float)midY, 7, thumbFill);
            canvas.DrawCircle((float)thumbX, (float)midY, 7, thumbStroke);
        }
        else if (info.Kind == ControlKind.Color)
        {
            var swatch = new SKRect((float)content.X + 3.5f, (float)content.Y + 3.5f, (float)(content.X + content.Width) - 3.5f, (float)(content.Y + content.Height) - 3.5f);
            if (SKColor.TryParse(info.Text, out var color))
            {
                using var fillPaint = new SKPaint { Color = color, Style = SKPaintStyle.Fill };
                canvas.DrawRect(swatch, fillPaint);
            }
            using var swatchBorder = new SKPaint { Color = new SKColor(0x76, 0x76, 0x76), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            canvas.DrawRect(swatch, swatchBorder);
        }
        else if (info.Kind == ControlKind.File)
        {
            double buttonWidth = MeasureShapedWidth("Choose File", info.Face, info.FontSize) + 16;
            var buttonRect = new SKRect((float)content.X, (float)content.Y, (float)(content.X + buttonWidth), (float)(content.Y + content.Height));
            using var buttonFill = new SKPaint { Color = new SKColor(0xf0, 0xf0, 0xf0), Style = SKPaintStyle.Fill };
            using var buttonStroke = new SKPaint { Color = new SKColor(0x76, 0x76, 0x76), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            canvas.DrawRect(buttonRect, buttonFill);
            canvas.DrawRect(new SKRect(buttonRect.Left + 0.5f, buttonRect.Top + 0.5f, buttonRect.Right - 0.5f, buttonRect.Bottom - 0.5f), buttonStroke);
            using var labelPaint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            PaintShapedText(canvas, "Choose File", info.Face, info.FontSize, content.X + 8, baseline, labelPaint);
            string shown = info.FileName.Length > 0 ? info.FileName : "No file chosen";
            using var namePaint = new SKPaint { Color = info.FileName.Length > 0 ? SKColors.Black : new SKColor(0x75, 0x75, 0x75), IsAntialias = true };
            canvas.Save();
            canvas.ClipRect(new SKRect((float)(content.X + buttonWidth + 6), (float)content.Y, (float)(content.X + content.Width), (float)(content.Y + content.Height)));
            PaintShapedText(canvas, shown, info.Face, info.FontSize, content.X + buttonWidth + 6, baseline, namePaint);
            canvas.Restore();
        }
        else if (info.Kind is ControlKind.Progress or ControlKind.Meter)
        {
            // The whole border box is the gauge: a bordered track
            // and a filled portion. A determinate progress and an
            // optimal meter fill in the native green; a meter's
            // suboptimal and least regions take yellow and red. An
            // indeterminate progress paints a static segment parked
            // at the start (Chrome animates it; this paint is a
            // still — no animation loop drives it).
            var box = fragment.BorderBox;
            var track = new SKRect((float)box.X + 0.5f, (float)box.Y + 0.5f, (float)(box.X + box.Width) - 0.5f, (float)(box.Y + box.Height) - 0.5f);
            using var trackFill = new SKPaint { Color = new SKColor(0xe6, 0xe6, 0xe6), Style = SKPaintStyle.Fill };
            canvas.DrawRect(track, trackFill);
            SKColor fillColor = info.BarTone switch
            {
                "suboptimal" => new SKColor(0xf2, 0xc2, 0x00),
                "least" => new SKColor(0xd3, 0x2f, 0x2f),
                _ => new SKColor(0x00, 0x6d, 0x00),
            };
            using var fillPaint = new SKPaint { Color = fillColor, Style = SKPaintStyle.Fill };
            if (info.Kind == ControlKind.Progress && info.BarFraction is null)
            {
                var seg = new SKRect(track.Left + 1, track.Top + 1, track.Left + 1 + (float)((track.Width - 2) * 0.35), track.Bottom - 1);
                canvas.DrawRect(seg, fillPaint);
            }
            else if ((info.BarFraction ?? 0) > 0)
            {
                var fill = new SKRect(track.Left + 1, track.Top + 1, track.Left + 1 + (float)((track.Width - 2) * info.BarFraction!.Value), track.Bottom - 1);
                canvas.DrawRect(fill, fillPaint);
            }
            using var trackStroke = new SKPaint { Color = new SKColor(0x76, 0x76, 0x76), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            canvas.DrawRect(track, trackStroke);
        }
        else if (info.Kind == ControlKind.ImageButton)
        {
            if (image is not null)
            {
                var bb = fragment.BorderBox;
                var bbRect = new SKRect((float)bb.X, (float)bb.Y, (float)(bb.X + bb.Width), (float)(bb.Y + bb.Height));
                PaintReplacedImage(canvas, image, content, style, bbRect, BorderRadius.Resolve(style, bbRect, FontSizeOf(style)));
            }
        }
        else if (info.Kind == ControlKind.Select)

        {
            if (info.Label.Length > 0)
            {
                using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
                PaintShapedText(canvas, info.Label, info.Face, info.FontSize, content.X + 6, baseline, paint);
            }
            using var arrow = new SKPaint { Color = new SKColor(0x44, 0x44, 0x44), Style = SKPaintStyle.Fill, IsAntialias = true };
            using var path = new SKPath();
            double midY = content.Y + content.Height / 2, right = content.X + content.Width;
            path.MoveTo((float)(right - 13), (float)(midY - 3));
            path.LineTo((float)(right - 5), (float)(midY - 3));
            path.LineTo((float)(right - 9), (float)(midY + 3));
            path.Close();
            canvas.DrawPath(path, arrow);
        }
        else if (info.Label.Length > 0)
        {
            double labelWidth = MeasureShapedWidth(info.Label, info.Face, info.FontSize);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            PaintShapedText(canvas, info.Label, info.Face, info.FontSize, content.X + Math.Max(0, (content.Width - labelWidth) / 2), baseline, paint);
        }
        if (info.Focused)
        {
            using var ring = new SKPaint { Color = new SKColor(0x1a, 0x73, 0xe8), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            var b = fragment.BorderBox;
            canvas.DrawRect(new SKRect((float)b.X + 0.5f, (float)b.Y + 0.5f, (float)(b.X + b.Width) - 0.5f, (float)(b.Y + b.Height) - 0.5f), ring);
        }
    }

    /// <summary>Paints one letter/word-spaced segment as a positioned
    /// glyph run from the raw HarfBuzz shaping (FontFallback.ShapeSpaced):
    /// the measurer's own glyphs and positions, spacing included. A
    /// segment whose glyph IDs exceed the blob's 16-bit glyph space
    /// falls back to the canvas text path for that segment only, as
    /// PaintShapedRun does (spacing is lost on that path).</summary>
    private static void PaintSpacedRun(SKCanvas canvas, FontFallback.SpacedRun spaced, SKTypeface typeface, double fontSize, double x, double baselineY, SKPaint paint)
    {
        var glyphs = spaced.Glyphs;
        if (glyphs.Length == 0 || glyphs.Any(g => g > ushort.MaxValue))
        {
            using var fallbackFont = new SKFont(typeface, (float)fontSize);
            canvas.DrawText(spaced.Text, (float)x, (float)baselineY, SKTextAlign.Left, fallbackFont, paint);
            return;
        }
        using var font = new SKFont(typeface, (float)fontSize);
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(font, glyphs.Length, null);
        for (int i = 0; i < glyphs.Length; i++)
        {
            run.Glyphs[i] = glyphs[i];
            run.Positions[i] = spaced.Points[i];
        }
        using var blob = builder.Build();
        if (blob is not null) canvas.DrawText(blob, (float)x, (float)baselineY, paint);
    }

    /// <summary>Paints one shaped segment as a positioned glyph run: the
    /// shaper's glyph IDs at the shaper's glyph origins, in the segment's
    /// typeface — the same glyphs, advances and offsets used for
    /// measurement. A segment whose glyph IDs exceed the blob's 16-bit
    /// glyph space falls back to the canvas text path for that segment
    /// only.</summary>
    private static void PaintShapedRun(SKCanvas canvas, SkiaSharp.HarfBuzz.SKShaper.Result shaped, string text, SKTypeface typeface, double fontSize, double x, double baselineY, SKPaint paint)
    {
        var glyphs = shaped.Codepoints;
        var points = shaped.Points;
        if (glyphs.Length == 0 || glyphs.Length != points.Length || glyphs.Any(g => g > ushort.MaxValue))
        {
            using var fallbackFont = new SKFont(typeface, (float)fontSize);
            canvas.DrawText(text, (float)x, (float)baselineY, SKTextAlign.Left, fallbackFont, paint);
            return;
        }
        using var font = new SKFont(typeface, (float)fontSize);
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(font, glyphs.Length, null);
        for (int i = 0; i < glyphs.Length; i++)
        {
            run.Glyphs[i] = (ushort)glyphs[i];
            run.Positions[i] = points[i];
        }
        using var blob = builder.Build();
        if (blob is not null) canvas.DrawText(blob, (float)x, (float)baselineY, paint);
    }

    internal static SKColor? ParseColor(string? raw)
    {
        if (raw is null) return null;
        try
        {
            var color = CssColor.Parse(raw);
            return new SKColor(
                (byte)Math.Round(Math.Clamp(color.R, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(color.G, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(color.B, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(color.A, 0, 1) * 255));
        }
        catch (FormatException) { return null; }
    }

    /// <summary>For a fieldset fragment, the box of its straddled
    /// legend (the first legend element child, seated on the top
    /// border by layout) — the span the top border must skip. Null
    /// for any other fragment, or when the document is unavailable
    /// to resolve the relationship.</summary>
    /// <summary>Precompute every fieldset legend gap in a layout, for
    /// gate-free snapshot painting: the per-fragment computation walks
    /// the live document, so the committed state carries the results
    /// instead (scrolling programme, Report 2).</summary>
    public static IReadOnlyDictionary<string, Rect> ComputeLegendGaps(LayoutResult layout, BrowserDocument document)
    {
        // Index once, up front: the per-fragment helper this replaces
        // walked the whole document (Descendants + FirstOrDefault) for
        // EVERY fragment, which is O(fragments x nodes) — at 73k
        // fragments that is billions of node visits inside a single
        // layout, the heavy-fixture settle regression of Report 3.
        // Semantics are FieldsetLegendGap's, unchanged: a fieldset
        // fragment maps to its first legend element child's fragment
        // box when the legend is seated on the fieldset's top border.
        var nodesById = new Dictionary<string, BrowserDocument.Node>(StringComparer.Ordinal);
        foreach (var node in document.Descendants(document.DocumentNode)) nodesById[node.Id] = node;
        var fragmentsById = new Dictionary<string, Fragment>(StringComparer.Ordinal);
        foreach (var fragment in layout.Fragments)
            if (fragment.Text is null && fragment.SourceNodeId is { } fid && !fragmentsById.ContainsKey(fid))
                fragmentsById[fid] = fragment;
        var gaps = new Dictionary<string, Rect>();
        foreach (var fragment in layout.Fragments)
        {
            if (fragment.SourceNodeId is not { } id) continue;
            if (!nodesById.TryGetValue(id, out var node)) continue;
            if (!string.Equals(node.Name, "fieldset", StringComparison.OrdinalIgnoreCase)) continue;
            var legend = node.Children.FirstOrDefault(c => c.Kind == BrowserNodeKind.Element
                && string.Equals(c.Name, "legend", StringComparison.OrdinalIgnoreCase));
            if (legend is null) continue;
            if (!fragmentsById.TryGetValue(legend.Id, out var legendFragment)) continue;
            if (Math.Abs(legendFragment.BorderBox.Y - fragment.BorderBox.Y) > 0.6) continue;
            gaps[id] = legendFragment.BorderBox;
        }
        return gaps;
    }

    private static Rect? FieldsetLegendGap(IReadOnlyList<Fragment> fragments, BrowserDocument? document, Fragment fragment)
    {
        if (document is null || fragment.SourceNodeId is not { } id) return null;
        var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == id);
        if (node is null || !string.Equals(node.Name, "fieldset", StringComparison.OrdinalIgnoreCase)) return null;
        var legend = node.Children.FirstOrDefault(c => c.Kind == BrowserNodeKind.Element
            && string.Equals(c.Name, "legend", StringComparison.OrdinalIgnoreCase));
        if (legend is null) return null;
        var legendFragment = fragments.FirstOrDefault(f => f.SourceNodeId == legend.Id && f.Text is null);
        if (legendFragment is null || Math.Abs(legendFragment.BorderBox.Y - fragment.BorderBox.Y) > 0.6) return null;
        return legendFragment.BorderBox;
    }

    private static double FontSizeOf(ComputedStyle? style)
    {
        var raw = style?.Get("font-size");
        if (raw is null) return 16;
        try { return CssLength.Parse(raw).Resolve(new CssLengthContext(16, 16, 16, 0, 0)) ?? 16; }
        catch (FormatException) { return 16; }
    }
}

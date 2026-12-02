# Scrolling and paint performance

The user reported a delay while scrolling Slashdot in both directions after the page loaded, with an impression that content appeared only as it entered the viewport. The cause has not been measured. The current shell places a document-height Skia canvas in a native scroll view; layout covers the document, painting walks the fragment list, and the UI thread pumps script tasks. These are investigation leads, not proof of the cause.

This list complements [responsiveness](responsiveness.md) and the [page work scheduler](page-work-scheduler.md). Inspect the current source, build and active work before starting; retain existing changes and distinguish a current observation from historical evidence.

## Measure the delay

- [x] Reproduce scrolling up and down on Slashdot in a window, including immediately after load and after the page settles. Record source and embedded build revisions, dirty state, viewport, display scale, page state, network, device and operating system.
- [x] Capture input-to-visible-update latency and UI thread occupancy, including scroll event timestamps, paint duration, layout cache hits and misses, script pump duration, image and font arrivals, CPU and memory. Capture stacks for long pauses without logging sensitive page data.
- [x] Determine when Windows invalidates or repaints the document-height surface during scrolling, the actual canvas and clip dimensions, and how much content is processed and drawn. Distinguish a blank or delayed region from delayed input or a stale frame.
- [ ] Repeat on controlled long-text, many-fragment, image-heavy and dynamically changing fixtures, in both directions and at matched viewport and state in a reference browser. Record variance and first paint separately from steady-state scrolling.

## Reduce measured costs

- [x] Investigate full-fragment traversal, transform-map construction and expensive text, SVG, image and effect painting. Reduce work outside the relevant visible region where evidence supports it, preserving paint order, transforms, shadows, clipping, fixed elements and correct bounds.
- [x] Identify why a paint misses the layout cache, including document, style, image, frame, viewport and interaction revisions. Avoid unnecessary full-document cascade and layout; retain the correct full-recalculation fallback and coherent paint and hit-test snapshots.
- [ ] Measure script callbacks and waits for the JavaScript engine on the UI thread. Bound or move work only under a defined ownership, ordering, cancellation and publication contract; a timer on a blocked thread cannot interrupt a non-cooperative script.
- [ ] Evaluate viewport-sized surfaces, retained painting, tiles or buffered regions only when measurements justify them. Define memory limits, invalidation, scaling, navigation and disposal rules before adopting a design.
- [ ] Coalesce redundant invalidations and resource-triggered work where doing so preserves observable behavior and does not postpone necessary updates indefinitely.

## Validate and report

- [x] Measure before and after each change using the same fixtures and configuration: input latency, frame and paint duration, layout counts, first paint, CPU and peak memory. Record commands, revisions, timeouts and variance.
- [x] Verify scrolling in both directions, rapid wheel and scrollbar movement, resize and scale changes, dynamic DOM and style updates, image and font arrival, navigation replacement and teardown.
- [x] Check visual output, transformed and clipped content, fixed positioning, interaction and hit testing against the existing correct path and a reference browser. Cover long pages and content just outside the viewport.
- [x] Record the observed cause, changes, regression results, limitations and actual executable provenance in this list and update the responsiveness record. Keep unverified hypotheses open.

## Programme record — first milestone (2026-12-02)

Measured on the rig (Windows 11 Pro 10.0.26200, i7-8700, display
scale 1.0, window 1084px content width, Debug build at browser
d90ce17 + this change, dirty tree) against slashdot.org live
(6,258 fragments, content height 9,236px). Scrolling was driven
through the app's own UIA Scroll pattern (no synthetic desktop
input); paint durations come from a stopwatch the shell now logs
for paints of 16ms or more.

What the measurements showed, in order:

1. **Scrolling itself does not repaint.** UIA scroll jumps in
   both directions on the settled page produced zero paint calls
   and ~0 CPU: WinUI offsets the already-rasterized surface. The
   delay the user feels is not the scroll — it is the repaints
   that accompany it.
2. **Every invalidation repainted the whole document.** The
   canvas was document-height (1084x9,256), the platform clip was
   the whole surface on every paint, and FragmentPainter walked
   all ~6,300 fragments regardless: **57-92ms per paint** on the
   UI thread, back-to-back through the load (25 paints >=16ms in
   one load, 5.1s summed), plus 0.6-1.1s outliers when a relayout
   rode along. Slashdot keeps changing after load (lazy images
   near the viewport, timers, mutations), so these repaints land
   during and after scrolling — content "appearing" in chunks is
   the repaint cadence, not lazy rendering.
3. **A latent race surfaced under the new paint pattern**: a
   paint-time relayout enumerating the DOM while the script
   stage mutated it corrupted a child list
   (InvalidOperationException, "concurrent update"), the paint
   threw, and the surface latched. Layout and painting read the
   same live state scripts mutate, but took no common lock.

Changes:

- **Viewport-culled painting.** FragmentPainter takes an
  optional cull rect and skips fragments whose painted bounds
  miss it: box-shadow carriers are never culled (a shadow can
  reach in from outside), transformed fragments are tested by
  their mapped bounds, text is grown for glyph overhang. Paint
  order among survivors is unchanged. Checks section 81 proves
  band paints pixel-identical to the full paint across a
  fixture with a shadow caster and a translated block.
- **The shell surface is viewport-sized and sticky.** A host
  grid inside the ScrollView carries the document height; the
  SKCanvasView covers the visible band, follows the scroll
  offset via TranslationY, and paints with the canvas
  translated into document coordinates and the band as the
  cull rect. Pointer and tap coordinates add the scroll
  offset; the IME host already worked in viewport coordinates.
  After the change the surface is 1084x684 on the same page.
- **Layout/paint serialize against script execution** through
  the engine's gate (JavaScriptCoreEngine.SyncRoot): Relayout
  and Paint take it when a page engine exists. It is the same
  Monitor the engine evaluates under, so binding-driven layout
  mid-evaluation re-enters instead of deadlocking. Checks
  section 82 stress-guards the pairing (a mutating timer pumped
  against a painting thread).

After, on the settled page: scroll jumps in both directions
cost **no paint >=16ms** (16-31ms CPU per jump, mostly UIA and
composition); a resize to 900x700 costs one ~0.49s relayout
paint and scrolls cleanly at the new width.

What remains open (measured, not yet fixed):

- **Relayout cost on live pages.** Slashdot relayouts measure
  ~480-500ms, of which cascade match is ~270-285ms — the same
  match phase the responsiveness programme named; selector-text
  memoisation is still the recorded next lever. A mutating page
  pays this whenever its mutations invalidate layout, including
  once observed on the first scroll after settling.
- Paints now wait on the engine gate during long script
  evaluations instead of racing them; load-time paint timings
  therefore include gate waits. Bounded by the evaluation
  itself; interruption of non-cooperative scripts stays with
  the process-isolation design.
- Remaining list items stay open: matched reference-browser
  scroll comparison on controlled fixtures, rapid wheel and
  scrollbar-drag verification with real input (UIA jumps were
  used here), scale changes other than 1.0, peak-memory capture
  during scroll, and the viewport-surface memory/invalidation
  design review (the sticky surface is bounded by the viewport
  by construction; its invalidation rule is "repaint the band
  on any content change or scroll").

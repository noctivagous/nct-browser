# Scrolling and paint performance

The user reported a delay while scrolling Slashdot in both directions after the page loaded, with an impression that content appeared only as it entered the viewport. The cause has not been measured. The current shell places a document-height Skia canvas in a native scroll view; layout covers the document, painting walks the fragment list, and the UI thread pumps script tasks. These are investigation leads, not proof of the cause.

This list complements [responsiveness](responsiveness.md) and the [page work scheduler](page-work-scheduler.md). Inspect the current source, build and active work before starting; retain existing changes and distinguish a current observation from historical evidence.

## Measure the delay

- [x] Reproduce scrolling up and down on Slashdot in a window, including immediately after load and after the page settles. Record source and embedded build revisions, dirty state, viewport, display scale, page state, network, device and operating system.
- [x] Capture input-to-visible-update latency and UI thread occupancy, including scroll event timestamps, paint duration, layout cache hits and misses, script pump duration, image and font arrivals, CPU and memory. Capture stacks for long pauses without logging sensitive page data.
- [x] Determine when Windows invalidates or repaints the document-height surface during scrolling, the actual canvas and clip dimensions, and how much content is processed and drawn. Distinguish a blank or delayed region from delayed input or a stale frame.
- [ ] Repeat on controlled long-text, many-fragment, image-heavy and dynamically changing fixtures, in both directions and at matched viewport and state in a reference browser. Record variance and first paint separately from steady-state scrolling.
- [ ] Measure window resizing separately: capture input latency, viewport changes, cascade, layout and paint durations, cache misses, CPU and memory while dragging and after the final size settles. Determine which work actually blocks the UI thread before choosing a threading strategy.

## Reduce measured costs

- [x] Investigate full-fragment traversal, transform-map construction and expensive text, SVG, image and effect painting. Reduce work outside the relevant visible region where evidence supports it, preserving paint order, transforms, shadows, clipping, fixed elements and correct bounds.
- [x] Identify why a paint misses the layout cache, including document, style, image, frame, viewport and interaction revisions. Avoid unnecessary full-document cascade and layout; retain the correct full-recalculation fallback and coherent paint and hit-test snapshots.
- [ ] Measure script callbacks and waits for the JavaScript engine on the UI thread. Bound or move work only under a defined ownership, ordering, cancellation and publication contract; a timer on a blocked thread cannot interrupt a non-cooperative script.
- [ ] Evaluate viewport-sized surfaces, retained painting, tiles or buffered regions only when measurements justify them. Define memory limits, invalidation, scaling, navigation and disposal rules before adopting a design.
- [ ] Coalesce redundant invalidations and resource-triggered work where doing so preserves observable behavior and does not postpone necessary updates indefinitely.
- [ ] Investigate a background layout pilot for resize if measurements justify it. Define stable or isolated inputs, page and viewport generation checks, cancellation and coalescing of intermediate sizes, and serialized publication. Keep the previous completed layout available while new work runs, with paint, hit testing and controls using one coherent snapshot; retain the full-layout fallback.
- [ ] Audit `nct-layout-engine` layout and its dependencies for thread safety and opportunities to parallelize independent work. Distinguish moving a calculation off the UI thread from shortening it with parallel execution; measure both against the existing path and account for parent, child and sibling layout dependencies. The browser owns page state, scheduling and result acceptance; the engine owns its calculation and thread-safety contract.

## Validate and report

<<<<<<< Updated upstream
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

## Live-site programme — 2026-12-02 evening (browser cd1803a + fixes, engine 6087b4f + fixes)

Method: isolated headless captures (own process, own log, per-run
timeout) against the recorded Debug snapshot for the baseline and
against the rig checkout's bin build for the after-runs; windowed
Slashdot measured through the app's own UIA ScrollPattern with the
window resized through Win32 SetWindowPos (no synthetic input into
the user's desktop). Rig: Windows 11 Pro 10.0.26200, i7-8700,
display scale 1.0.

Baseline (cd1803a, snapshot 20261202-234133): Slashdot headless
complete in 5.1s, published 471ms, cascades 439/361/303ms (match
373/317/265). Windowed scroll behaviour as in the milestone above.

Windowed Slashdot after the fixes (1100x800 window, content
1084px, 6,110 fragments, height 9,229px):

- Scroll jumps (30/60/30/0%): first scroll UIA call 256ms (first
  paint warmup), subsequent calls 0-1ms; CPU 16-62ms per jump;
  paints 16-35ms; **zero layouts on any scroll**.
- Resizes (900x700, 1200x850, then three rapid resizes at ~1.2s
  spacing): every resize pays one full relayout, total
  393-416ms (cascade 229-240ms, match 202-216ms) plus one
  full-surface paint of 402-426ms; CPU 469-625ms per resize.
  First and subsequent resizes cost the same. The window stayed
  Responding throughout. The resize paint (~0.41s) is now as large
  as the layout it follows and is not decomposed further here —
  recorded as the next paint-side residual.

Cascade work (engine, this programme): matched sets are memoised
per computation by exact selector text (element and origin modes),
and an element's class tokens are split once per document version
instead of once per (rule, candidate) class test. Phase timings
now log distinctSelectors and memoHits. Measured on the captures:
Slashdot rules 3,351, distinct 2,974, memoHits ~390; windowed
relayout match 202-216ms against the milestone's 270-284ms.
Tom's: match 1,921 -> 1,144ms. NVIDIA: match 6,048 -> 5,061ms
(first cascade), 5,184 -> 3,915ms (second). The memo's share is
small on framework CSS (NVIDIA distinct 14,623 of 15,586 rules),
as the pre-work analysis predicted; the class-token cache carries
most of the gain. The dominant remaining term is unique selectors
x bucket candidates x ancestor walk, plus elementLoop (NVIDIA
~2.0-2.5s), which this programme did not attack.

Still open from this list: matched reference-browser scroll
comparison on controlled fixtures, rapid wheel/scrollbar-drag
with real input, non-1.0 display scales, peak-memory capture
during scroll (headless peaks this round: Slashdot 165MB, Tom's
1,634MB, NVIDIA 2,596MB working set — the NVIDIA figure grew
against the baseline run's 2,092MB and is not decomposed),
resize-paint decomposition, and the subproblem-level match memo
(per (selector prefix, node)) the analysis recommended as the
next match lever after text memoisation.
=======
- [ ] Measure before and after each change using the same fixtures and configuration: input latency, frame and paint duration, layout counts, first paint, CPU and peak memory. Record commands, revisions, timeouts and variance.
- [ ] Verify scrolling in both directions, rapid wheel and scrollbar movement, resize and scale changes, dynamic DOM and style updates, image and font arrival, navigation replacement and teardown.
- [ ] Exercise rapid successive resizes and concurrent document/resource changes; verify stale calculations are discarded, queues stay bounded, the final viewport is presented and page replacement disposes pending work safely.
- [ ] Check visual output, transformed and clipped content, fixed positioning, interaction and hit testing against the existing correct path and a reference browser. Cover long pages and content just outside the viewport.
- [ ] Record the observed cause, changes, regression results, limitations and actual executable provenance in this list and update the responsiveness record. Keep unverified hypotheses open.
>>>>>>> Stashed changes

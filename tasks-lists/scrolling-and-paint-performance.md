> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 23 / PARTIAL 7 / OPEN 4 / SUPERSEDED 1 / UNVERIFIED 3 (of 38 entries).
> Leg 2 correction pass 2026-12-08: counts regenerated from the
> disposition register (tasks-lists/reconciliation-2026-12-08-
> register.md); see the reconciliation record's LEG 2
> CORRECTIONS section.
> Basis: the capability ledger through section 255 (code 0a4c0e4,
> records 7b52f0d), proj-mgmt/investigations.md (h)-(k) including
> the Group B correction-block addendum, front-info/
> measurements.json through the group-b-corrections-2026-12-08
> run, and the git history of main through 7b52f0d. Every item in
> this file carries a disposition in the reconciliation record
> (tasks-lists/reconciliation-2026-12-08.md); the ordered open
> residue, form-drift list and unverified list live there.
> Nothing below was rewritten: where a listed form no longer
> matches reality, the record says so and states the current form.
> Note: the scrolling workstream itself closed 2026-12-04
> (combined activation e717167, record 3feca17); this file's
> remaining open items belong to the wider responsiveness
> programme (reconciliation record, Group 10).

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

- [x] Measure before and after each change using the same fixtures and configuration: input latency, frame and paint duration, layout counts, first paint, CPU and peak memory. Record commands, revisions, timeouts and variance.
- [x] Verify scrolling in both directions, rapid wheel and scrollbar movement, resize and scale changes, dynamic DOM and style updates, image and font arrival, navigation replacement and teardown.
- [ ] Exercise rapid successive resizes and concurrent document/resource changes; verify stale calculations are discarded, queues stay bounded, the final viewport is presented and page replacement disposes pending work safely.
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

  **CORRECTION (2026-12-03, Report 2): the two figures above must
  not be added.** The 402-426ms "paint" was the shell's paint-call
  stopwatch, and the paint call CONTAINS the relayout (PaintCore
  relayouts first, inside the same gated call). Decomposed on
  2026-12-03: layout ~402ms (cascade 228 = match 203 +
  elementLoop 25, boxes 25, geometry 149) inside a 456ms paint
  call, leaving **pure paint ~= 54ms by subtraction** (exclusive
  paint instrumentation still owed). Any reading of the Dec-2
  resize cost as ~0.8s of layout + paint double-counts the
  layout. The Dec-2 milestone section above ("a resize to 900x700
  costs one ~0.49s relayout paint") states it correctly: one
  combined figure.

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


---

## Scrolling programme, 2026-12-03 (current build c6b5d83 + uncommitted patch)

Revisions: base `c6b5d83` (origin/main, post-integration). All Phase 5
changes are UNCOMMITTED in the rig worktree `C:\dev\nct-integration`
(4 files, +119/-11); the parent lands. Build identity for all v2/v3
numbers: Nct.Browser.App.exe SHA-256
`96851D81…E53C22A7` (built 2026-12-03 10:31 CST), JavaScriptCore.dll
`55FE02DF…` (the B-era custom JSC build, unchanged). Baseline (v1)
numbers are the same tree before the patch.

> **FLAG — committed merge-conflict markers are on main.** This file
> at `c6b5d83` still contains `<<<<<<< Updated upstream` (line ~27)
> and `>>>>>>> Stashed changes` (line ~179), committed. Verified in
> the sandbox copy and via `git show origin/main:`. Needs a cleanup
> commit by whoever lands next; this programme did not touch them.

### Method

Harness: `C:\dev\scroll-bench.ps1` (rig harness family) drives the
windowed app (1100x800, display scale 1.0) with REAL input —
`mouse_event` wheel bursts and drags, UIA ScrollPattern jumps for
Dec-2 comparability, `SetWindowPos` single + 10-step drag resizes.
Per gesture: input-to-first-offset-change and to-stable (UIA polling
~5 ms, so ±~10 ms precision), paints >=16 ms and layout phase timings
from the app's own debug log, CPU delta, working set, Responding.
**Measured endpoint, named honestly: input-to-UIA-scroll-offset-
stability — not presented-frame timing; no ETW/PresentMon data.**
Fixtures in `C:\dev\sb-fixtures\` served on port 8079 (8078 was
already shared with the fwn-replay server): `long-text.html` (4,000
paragraphs, 156,006 fragments, 336,137 px tall — an extreme stress
fixture, far heavier than Slashdot), `many-fragments.html` (73,206
fragments), `slashdot-captured.html` (frozen 2026-12-03 capture,
scripts stripped, live assets; 5,904 fragments), plus live
slashdot.org. Raw results: `C:\dev\sb-results\*.json`.

### Phase 1 verdict — real-input baseline vs the 2026-12-02 record

Settled live Slashdot: **known Dec-2 behaviour, not a regression.**
Wheel first-change 12–26 ms, 1–2 paints >=16 ms per notch (16–26 ms),
zero layouts during scroll gestures, window Responding throughout,
working set ~300 MB. (To-stable ~370–390 ms per notch is WinUI's
animated wheel easing, not app lag.) The slice integration did not
change the shell scroll path (MainPage.xaml/.cs byte-identical
f24eba1..c6b5d83).

**New behaviour the Dec-2 record could not see (it never tested the
post-load window): scrolling immediately after load is dead.** In
fresh mode (gestures right after the "navigation settled" line, while
post-load script work continues), all six wheel gestures produced
ZERO scroll offset, while UIA jumps in the same run worked. Cause,
from the log: a page script evaluated for **7,544 ms** holding the
engine gate; a paint spanning it logged **"paint took 7957 ms"**
(~7.5 s gate wait + 421 ms relayout + ~10 ms paint). Paint — and
therefore the visible scroll update — serializes behind script
evaluation on the engine gate and behind full relayouts whenever a
mutation has invalidated layout (mutation relayouts of 1,001 / 789 /
665 ms also logged in that window; geometry 492/438/301 ms; element
count fell 1,272 -> 1,205 as the page mutated). **This answers the
advisor's central question with evidence: yes — moving the viewport
waits for document processing unrelated to the movement.** Together
with the resize backlog (below) this is the measured substance of
the user's "delayed a lot, isn't responsive" report.

Fragment-heavy pages stutter on wheel even when settled (known
residual class, now quantified): many-fragments paints 3–6 per notch
at 50–82 ms (sum 146–286 ms), CPU 359–469 ms/notch; long-text ~10–12
paints >=16 ms per notch summing ~200 ms. Zero layouts in both —
the cost is paint, not layout.

Invalidation attribution during scroll gestures: every layout
observed during any scroll gesture in any run was attributable —
there were none on settled pages; in the fresh window, layouts were
mutation-driven relayouts (document Version bump) executed inside
the first paints, plus the gate-wait paint above. No
scroll-triggered layout exists in the code path (SetScrollOffset's
queued JS notification does not invalidate; verified in source and
by the zero-layout counts).

### Phase 2 — resize decomposition (the never-decomposed 0.41 s)

Slashdot resize, typical (captured): layout total ~402 ms = cascade
228 (match 203, elementLoop 25) + boxes 25 + geometry 149; shell
paint-took 456 ms, so **pure paint ~= 54 ms**. The Dec-2 "0.41 s
resize paint" was mostly the relayout inside the paint call, not
painting. Live Slashdot resizes: cascade 229–413 (match 202–387),
paint-took 407–589 ms. Many-fragments single resize: layout ~3.6 s
of which geometry ~2.7–3.0 s and cascade ~420–490 (elementLoop
330–470 dominant there; match only ~85–93). **Resize does NOT
recreate a document-height surface and does NOT bypass culling**
(surface stayed 1084x656, cull clip = viewport band).

The resize defect is the **backlog**: exactly one full relayout per
intermediate size step, executed serially, no latest-wins dropping.
10-step drag on captured Slashdot: 10 layouts, paints summing
4,158 ms, CPU ~4.9 s — work continues seconds after the drag ends.
Many-fragments drag: 9 layouts, CPU 33.9 s. Long-text drag: 12
layouts, ~26.7 s CPU.

### Phase 4 — scrollbars (conditional visibility)

Implemented in the patch: Scroller `Orientation="Both"`, and
`Vertical/HorizontalScrollBarVisibility` driven from measured
overflow (Always iff the range is nonzero), refreshed on paint (when
the layout object changes) and on resize. Horizontal overflow = max
fragment right edge (LayoutResult carries no content width),
recomputed only when the layout object changes.

Verified (`C:\dev\sb-scrollbar-verify.ps1`, `C:\dev\sb-uia-probe.ps1`):
Slashdot — right-edge strip shows persistent structure at idle t0
and t+3 s (no auto-hide); ScrollPattern viewSizeV 7.7–8.2%,
vScrollable=True, hScrollable=False. Short page — vScrollable=False,
viewSizeV=100% (no bar implied where nothing scrolls). **Thumb drag
could NOT be verified**: synthetic mouse drags at the inferred thumb
position (viewport rect from UIA: 68,122–1152,806; presses at insets
3/6/10/16 px, hover-first, fine steps) produced no offset change, on
both the old auto-hide and the new configuration. The WinUI bar is
not exposed as a UIA element, so its exact thumb geometry is
inferred, not read. Whether this is a harness limitation
(mouse_event vs the fluent thumb) or a real defect is undetermined —
a human hand on the rig settles it in seconds. TOP scrollbar
follow-up.

**Horizontal scrolling does not exist in this shell, by
architecture**: layout width always equals surface width, so wide
content is clipped by layout, never overflowed into a scrollable
range (wide fixture: hScrollable=False, viewSizeH=100% despite a
2,400 px block). Making it real needs the surface sized to content
width with horizontal stickiness, mirroring the vertical design —
a shell change beyond this programme's measured scope; recorded as
an open design item, not silently absent.

### Phase 5 — changes made (all in the uncommitted patch)

1. **Painter cull fast path** (`FragmentPainter.cs`,
   `BrowserPageView.cs`): the cull test now runs BEFORE the
   per-fragment style lookup, using a per-(layout, styles)
   box-shadow node set computed once per layout (semantics identical:
   the set is exactly the nodes HasBoxShadow accepts). Before/after
   on many-fragments wheel: **no measurable change** (v1 sums
   146–286 ms/notch; v3 199–285 ms/notch) — traversal order was NOT
   the dominant cost; the remaining per-paint cost on fragment-heavy
   pages is in-band work (text shaping/drawing per paint) and
   per-paint fixed scans (CssTransform.ComposeMap is the named next
   suspect, unmeasured). The change is kept: it is provably less work
   per outside-band fragment and Checks §81 band-vs-full pixel
   equality passes, but no speedup is claimed for it.
2. **Conditional scrollbars** (above).
3. **Latest-wins stale-width presentation — implemented, INERT as
   measured.** `BrowserPageView.RelayoutCore` presents the cached
   layout when every input except width still matches and the shell
   has recorded a newer requested width. Two signal sources were
   tried: Scroller.SizeChanged (managed) and
   `AppWindow.ClientSize` read in OnPaintSurface (core window).
   NEITHER runs ahead of the paints: resize-drag layout counts were
   10/10 before and after. On this platform the size queue and the
   paint queue are the same blocked UI thread, so no shell-side
   signal of a superseded size is observable while it matters. The
   code path is retained (correct, and it activates if a signal
   source appears — e.g. a background-thread GetWindowRect poll,
   designed but not landed as too brittle to ship unproven); the
   resize backlog itself remains OPEN. The durable fix is making
   relayout cheaper (cascade match subproblem memo — the advisor's
   HIGH caching item, not attempted here) or a native size hook.

Gates for the patch: app build 0 errors; **Checks 1356 ok / 0
failed** (same count as the Gate-2 baseline; §81 included);
**ParityChecks exit 0**.

### Still open

- Engine-gate-blocked paint during long script evaluation (the
  7.5 s paint): architectural. A stale-snapshot paint (TryEnter the
  gate; on contention, paint the last published layout/styles at the
  new offset without relayout) was sketched; its invariants are
  unproven and the Dec-2 race is the standing warning. For the
  advisor's decision, not hacked here.
- Resize backlog (above): 1 full relayout per delivered size step.
- Thumb-drag verification (human hand or a pointer-input method
  that reaches the fluent thumb).
- Horizontal document scrolling (shell architecture item, above).
- In-band paint cost on fragment-heavy pages (text shaping per
  paint; ComposeMap per paint) — unmeasured suspects, in that order.
- Not measured this programme: 150% display scale (changing it
  would disturb the user's desktop), ETW/PresentMon presentation
  timing, direction-reversal / diagonal-resize / mutation-during-
  scroll scenarios (the fresh-mode run covers mutation-adjacent
  scrolling only partially), per-thread CPU, GC counts.
- Observed, not diagnosed: a deep-recursion exception trace in
  BoxGeneration.Build (straddledLegend path) logged during one
  Slashdot paint; the app survived. Pre-existing engine behaviour
  on some subtree shape; unrelated to the scroll path.
- The committed conflict markers in this file (flagged above).

---

## Scrolling programme Report 2 — 2026-12-03 (base 7c3f5da)

Base: `7c3f5da` (Report-1 patch `b52def7` + conflict-marker cleanup
`7c3f5da` on `c6b5d83`). Work follows the advisor's ruling on
Report 1: (1) exact wheel-path diagnosis with the gate-block
hypothesis treated as UNPROVEN, (2) a deterministic gate-blocking
fixture, (3) snapshot dependency inventory + smallest prototype,
(4) pass-scoped cascade subproblem memo, (5) resize scheduling
experiment, (6) fragment-paint decomposition, (7) the Dec-2
correction (inserted in the Dec-2 section above).

### The wheel path as built (source audit)

1. **Native receipt / WinUI dispatch.** The shell has no wheel
   handling of its own — the word "wheel" appears nowhere in
   `src/**/*.cs`. The MAUI `ScrollView` (WinUI `ScrollView`)
   receives the wheel on the UI thread, updates its offset, raises
   `Scroller.Scrolled`.
2. **Browser wheel-event handling: does not exist.** No DOM
   `wheel` event is dispatched; page script is never consulted
   about wheel scrolling; cancelable wheel semantics are not
   implemented (a platform gap — nothing to preserve in this work,
   recorded so the snapshot design is not later accused of
   bypassing them).
3. **Offset update.** The `Scrolled` handler sets
   `Surface.TranslationY`, calls `view.SetScrollOffset` (records
   the offset, queues a JS layout-observer notification; does NOT
   invalidate layout), then `Surface.InvalidateSurface()`.
4. **Paint entry.** `OnPaintSurface` (UI thread) translates the
   canvas and calls `view.Paint(canvas, width, visibleRect)`.
5. **Gate acquisition.** `BrowserPageView.Paint` takes
   `lock (JsEngine.SyncRoot)` around the whole paint; `PaintCore`
   first calls `Relayout`, re-entering the same Monitor.
   `SyncRoot` is the engine's single Monitor — every engine entry
   point (Evaluate, RunTasks, module evaluation, binding
   callbacks) holds it while running page code. A paint therefore
   waits out any in-flight evaluation, then may pay a full
   relayout before drawing a pixel: the mechanism behind Report
   1's "paint took 7957 ms" (~7.5 s gate wait + 421 ms relayout).
6. **Second, distinct exposure: the UI-thread pump.** The shell's
   100 ms timer calls `view.PumpScriptTasks()` ON THE UI THREAD;
   `RunTasks` takes the same gate and runs up to 64 tasks there. A
   long TIMER task blocks the UI thread itself (no gate wait —
   the thread is executing script). Snapshot painting cannot fix
   this case; it is a scheduling property, recorded separately.
7. **Presentation** is WinUI composition after `OnPaintSurface`
   returns; unmeasured (Report 1's endpoint honesty stands).

**Where the wheel movement is lost is NOT yet settled.** While the
UI thread sits in `OnPaintSurface` -> `lock (SyncRoot)` it
processes no window messages, so wheel input cannot reach the
ScrollViewer — but the fixture evidence below complicates the
simple version of that story, which is why the boundaries get
instrumented independently (NCT_WHEEL_TRACE) before any fix is
believed.

### Deterministic fixtures + harness (built)

Fixtures in `C:\dev\sb-fixtures\` (served on 8079): `tall.html`
(control, 150 blocks, 3,306 fragments, ~9,137 px) and the gate
family — `gate-fetch-{3000,8000}.html` (a fetch continuation
busy-waits N ms, then mutates), `gate-module-{3000,8000}.html`
(dynamic `import()` of a busy-waiting module), `gate-timer-{…}`
(the busy-wait inside a `setTimeout` callback),
`gate-mutate-8000.html` (mutations immediately before and at the
start of the busy evaluation). Harness `C:\dev\sb-gate.ps1`
(scroll-bench conventions): proves the scroll channel in-run
(UIA jump + wheel pre-test after first paint), then injects wheel
notches at settle+0.8/3.5/7.0 s and samples the UIA offset every
~75 ms through the busy window and recovery. NOTE: the debug
server's `/eval` marshals to the UI thread (OnUiAsync) — it is
not a background gate-holder and is not used as one.

Pre-instrumentation results (binary = landed 7c3f5da build):

- **gate-timer-8000**: the pipeline's script stage pumps timers
  to quiescence BEFORE settle — the 8 s busy-wait ran inside the
  load (scripts stage 9,111 ms), not after first paint. A timer
  busy-wait is therefore a LOAD-time case in this architecture,
  not a post-paint one; the variant stays as documentation of
  that fact.
- **gate-fetch-8000** (two runs): the continuation ran AFTER
  settle (mutation layout at settle+~8.7 s in run 1, +~8.45 s in
  run 2 — the busy-wait occupied roughly settle+0.5 s to
  settle+8.5 s). Run 1's gestures were invalidated by a harness
  defect (the UIA tree search ran after settle and ate ~9 s;
  fixed — the search now precedes settle and a channel pre-test
  guards each run). Run 2, gestures inside the busy window:
  **the offset MOVED** (first changes +479 ms, ~0 ms on an
  already-easing offset, +265 ms; window never reported hung),
  **but NO paint lines were logged for the whole 8 s window** —
  the ScrollViewer offset and the UIA trajectory advanced while
  the app produced no paint at all, and the post-busy paints paid
  the pending relayout (274/291 ms). So the visible content did
  NOT follow the offset during the busy window even though the
  offset itself moved: the loss sits between offset update and
  paint completion, not at input receipt — for THIS trigger.
  Which thread held what during those 8 s (gate held by a
  background continuation vs paints never entered vs invalidations
  dropped) is exactly what the trace run answers; it is not
  claimed here.
- The fixture page class is light (relayout 246-345 ms, geometry
  dominant) — paints on it are not Slashdot-representative; it
  isolates the gate variable, as designed.

### Snapshot dependency inventory (what a paint touches)

`PaintCore` + `FragmentPainter.Paint` audited line by line.
"Committed" = fixed when RelayoutCore published the layout.

| Dependency | Verdict for gate-free snapshot paint |
|---|---|
| `LayoutResult` + `Fragment`s — sealed records; `DocumentLayout.Layout` builds fresh lists per call; nothing appends after publication | **SAFE** — effectively immutable |
| Styles dictionary — replaced wholesale per cascade (one assignment site); `ComputedStyle`'s dictionary is built fresh in `ResolveStyle` and never mutated after construction | **SAFE** as a captured (layout, styles) pair |
| Transform map — `CssTransform.ComposeMap(document, styles, layout)` runs on EVERY paint and walks the LIVE document | **UNSAFE as-is; fixable** — compute once per (layout, styles) under the gate (the shadow-node cache is the existing pattern) |
| Box-shadow node set — already cached per (layout, styles) | **SAFE** |
| Page background — `PageBackground()` walks the live document per paint; pure function of (document, styles) | **UNSAFE as-is; fixable** — precompute with the transform map |
| Images — lookup under `ResourceGate` (not the engine gate); replaced images retire to `RetiredImages`, disposed only at context disposal | **SAFE** within the context's lifetime |
| Inline SVG — `SvgPainter` walks the live SVG subtree | **UNSAFE** — prototype skips the subtree (box/background/border still paint); follow-up: record per-node SKPicture at commit time |
| Fieldset legend gap — full document walk + linear fragment scan per bordered fieldset per paint | **UNSAFE + wasteful** — precompute per layout under the gate |
| Controls — `ControlPaintOf` reads `ControlState` value fields (benign) but walks the live document per Select/Range/Progress/Meter control per paint | **MIXED** — cache `ControlPaintInfo` per node at gated-paint time |
| Popup / selection rects — popup reads mutable state; selection geometry walks the live document | **MIXED / UNSAFE as-is** — cache at gated paint |
| Child frames — frame Layout/Styles are committed, but the child's live document goes to the painter | **MIXED** — same treatments recursively |
| Fixed / sticky — layout bakes `position: fixed` against the initial containing block; the painter has NO scroll-dependent repositioning, so fixed elements scroll with the document today | **Snapshot-neutral** — pre-existing gap, not this programme's fix |
| Hit testing — pure over fragments for geometry; link/ancestor walks use the live document but are not on the paint path | **SAFE for paint** |
| JSC consultation — the painter never touches the engine; only the gate couples paint to JSC | **SAFE** once bypassed for committed state |

**Disposal caveat (verified in source):** `Publish()` disposes
the old context on the pipeline thread. `PageContext.Dispose`
disposes the engine first — and `JavaScriptCoreEngine.Dispose`
takes the gate, so a GATED paint (which holds its context's gate
for its whole duration) cannot be disposed under; image disposal
follows engine disposal in the same call, so the gated path is
disposal-safe today. A GATE-FREE snapshot paint holds no gate and
widens the window: the prototype therefore adds a **paint lease**
on PageContext (a paint increments a counter and checks
`IsDisposed`; `Dispose` defers engine/image teardown until the
last lease drains). The lease also hardens the gated path's
assumption into an explicit mechanism.

### Smallest viable design (prototype, `NCT_SNAPSHOT_PAINT=1`)

- `BrowserPageView.Paint`: flag on + `Monitor.TryEnter(sync, 0)`
  fails -> paint the committed state without the gate; TryEnter
  succeeds -> today's gated `PaintCore` under the held gate.
  Flag off = today's path, unchanged.
- At the end of `RelayoutCore` (under the gate), precompute per
  layout: transform map, page background, legend gaps — the three
  live-document derivations paint needs. Gated paints use them
  too (removes per-paint document walks from the hot path).
- Snapshot paint uses: committed layout + styles + precomputed
  derivations + image lookup + cached control/popup/selection
  data; skips inline-SVG subtrees.
- **No lost invalidations by construction:** the document's
  Version/Style/Image/Frame revision counters ARE the pending-
  invalidation record; a snapshot paint never touches the
  LaidOut* fields, so the next gated paint relayouts if anything
  moved and repaints regardless — that gated paint IS the
  recovery rendering.
- One captured (context, layout, styles, derivations) tuple per
  paint = one generation per frame (atomic publication);
  navigation isolation via the captured context + the lease;
  memory bounded by per-layout dictionaries (no raster
  retention).

Advisor's twelve invariants — disposition: immutability ✔
(verified above), engine independence ✔, nonblocking acquisition
✔ (TryEnter(0), no retry loop), atomic publication ✔, resource
ownership — via the paint lease, navigation isolation ✔, scroll
geometry from the committed layout ✔, hit testing unchanged
(gated path, same committed geometry), fixed/sticky
snapshot-neutral (gap pre-existing), invalidation ✔ (revision
counters), memory bounds ✔, recovery ✔.

## Report 2 completion record - 2026-12-03 (second session; base 7c3f5da)

### Incident: the 12:00 "browser not responding" report - classification

- **Binary identity (settled with evidence).** The hung pid 56744 was a
  harness instance, not the user's session. scroll-bench.ps1's default
  Exe is the worktree bin; the memo-on bench JSON (written 12:00:36)
  records that path; pid 56744 started 12:00:37; its start page was
  the localhost:8079 many-fragments fixture. The bin it ran was the
  Report-2 uncommitted build of that morning (snapshot prototype +
  WheelTrace + cascade memo present but env-off, stale-width removal;
  DLL timestamps: Nct.Layout 11:31, Core 11:48). It did NOT contain
  the PaintTrace counters (that build finished 12:05:38, after the
  instance was terminated) and it was NOT the landed 7c3f5da snapshot.
- **What it did (log forensics, diagnosis session).** Sequence
  many-fragments -> Slashdot (settled) -> Tom's Hardware at the
  bench's 1084px-wide window. ~60s after the Tom's navigation it
  began spinning on two threads at full core; the last log lines
  before the silence were four [paint] lines with a full-document-
  height surface (1084x9202, contentHeight 9201.6); memory flat; no
  scrollbar-visibility or viewport transitions in the log (the
  oscillation mechanism is NOT supported). No stack/dump tooling
  exists on the rig, so no thread stacks were captured. The instance
  was terminated at ~12:04 by a harness name-based Stop-Process (see
  the corrective below), which ended the live evidence.
- **Reproduction (sb-repro.ps1, NCT_SPIN_TRACE=1, per-thread CPU
  sampled, 150s observation after Tom's settle):**
  - (a) Report-2 tree build: NOT COMPLETED - the harness's debug-
    server /navigate POST timed out at 15s while the UI thread was
    busy on many-fragments, and the run aborted. A harness failure,
    not a spin observation.
  - (b) landed 7c3f5da: full sequence settled (many-fragments,
    Slashdot, Tom's), NO spin, no full-height paint signature.
  - (c) c6b5d83 (isolated worktree build): full sequence settled,
    NO spin, no full-height paint signature.
- **Status: UNRESOLVED, not fixed.** The spin did not recur in the
  time box on any build that completed the sequence. The mechanism
  remains unidentified; the precursor signature to watch for is a
  full-height [paint] surface line followed by instance log silence
  with two threads at full core.

### Harness isolation corrective (P0, applied before further bench work)

- No C:\dev harness stops Nct.Browser.App by name any more. The
  pattern was swept from every C:\dev\*.ps1 that contained it
  (34 files, including legacy kill/launch helpers, which are
  effectively retired by the change). Benchmark harnesses now REFUSE
  to run while any instance they did not launch is alive, and stop
  only their own launched PID after re-verifying executable path +
  creation time.
- Every bench result JSON now records exe path, exe SHA-256 and
  JavaScriptCore.dll SHA-256 (the runs in this record carry
  jscSha256 55FE02DF..., the B-era custom JSC).
- Two residual harness weaknesses, recorded honestly: (1) scripts
  that throw mid-run (e.g. sb-quick's settle deadline) orphan their
  launched instance - the batch drivers in this session cleaned up
  orphans only under the same verified discipline (worktree-bin
  path + start at/after batch start); (2) the in-script verified
  stop did not fire in several runs (the Start-Process object's
  Path appears unpopulated for this apphost, so the path leg of the
  comparison fails safe - nothing is stopped - and the batch
  cleanup is what actually reaped the instances). Both need a
  structural fix in the harnesses (launch through a wrapper that
  registers the PID in a finally), not more per-script patches.
- Synthetic input in all runs was bound to the launched process's
  own MainWindowHandle, as before.

### Surface and scrollbar logging (shell, landed in this session)

MainPage.xaml.cs now logs, default-on, at change granularity:
[surface] allocated WxH px (with previous size, requested dips,
generation, scroll offset) on allocated-size changes; [surface]
surface height old -> new with the sizing call site as reason
(scroller-resize / content-height), viewport and document extents,
generation; [surface] host height changes with extents; [scrollbar]
visibility transitions with content/viewport extents and
generation. This is exactly the path that logged nothing during the
incident.

### Snapshot prototype - landing state and acceptance evidence

- Lands behind NCT_SNAPSHOT_PAINT=1; the production default is
  UNCHANGED (flag off = the pre-prototype paint path). Verified for
  the refreshed shortcut build: no user/machine NCT_SNAPSHOT_PAINT
  is set on the rig and the snapshot carries no enabling config.
- Acceptance pair on the final tree (sb-gate2 + gate-script-8000,
  an 8s pipeline-thread evaluation holding the engine gate):
  flag OFF: in-busy wheel gestures first changed the offset after
  5,600ms and 3,070ms (third gesture, injected near busy end: 98ms);
  post-recovery controls 17/18ms. Flag ON: in-busy first change
  78/2/82ms; controls 18/15ms; max paint 360ms; no hung samples;
  clean recovery. This re-verifies the first session's prototype
  measurement on the landed tree.
- Extended coverage disposition: scrolling on committed content
  during a gate hold - ESTABLISHED (pair above; first session's
  45-snapshot-paint run). Eventual invalidation after gate release -
  ESTABLISHED by the design (revision counters) and the first
  session's mutate run; NOT re-run in this session (the sb-gate
  module/timer/mutate/fetch runs in this session were VOID: their
  busy evaluations never ran - scriptEvalLines empty in every
  result - a fixture/harness mismatch in sb-gate's flow, recorded
  as a harness defect, not product evidence). Navigation while an
  older snapshot exists - UNTESTED. Resize during an outstanding
  evaluation - UNTESTED. Image/font replacement against a snapshot -
  UNTESTED (the paint lease covers disposal by construction).
  Fixed/sticky - snapshot-neutral by audit (layout bakes fixed at
  document origin; the gap pre-exists). Hit testing - unchanged
  gated path over the same committed geometry, by audit. Memory
  across generations - bounded by construction (no raster
  retention); working set was flat (~245-257MB) across the gate
  runs.
- The stale-width path is REMOVED (it was inert as measured in
  Report 1 and the snapshot audit did not claim it).

### Cascade subproblem memo - verdict: REMOVED, not landed

Evidence (pass-scoped memo, NCT_CASCADE_SUBMEMO, captured Slashdot):
- Hit rate is real: 554,682 hits / 225,899 misses per full cascade
  pass (~71%).
- But exclusive match duration on the full passes where the memo is
  active got WORSE: median match 236ms (off) -> 328ms (on), +39%;
  median total layout 481 -> 598ms, +24% (5 alternating runs per
  side; medians of the first two layouts per run). Building a
  ~226k-entry dictionary costs more within the pass than the hits
  save at this scale.
- Steady-state resize-drag layouts: match 217 -> 211ms (-2.8%),
  total 427 -> 408ms (-4.5%) - within noise; the sub-memo counters
  do not move during those layouts.
- End-to-end drag (first session): paintSum -3.97%, CPU -2.59% -
  within noise.
- Many-fragments A/B: NOT RUN to completion - the fixture does not
  reach 'navigation settled' within sb-quick's 120s deadline in the
  Report-2 tree (both memo states, repeated; see the settle note
  below), so no evidence exists from that fixture in either
  direction.
- Correctness was never the problem (section 103 passed: outcome
  equality, no cross-pass leakage). Per the advisor's disposition -
  complexity and memory without demonstrated benefit anywhere is
  removed, not landed - the engine changes are reverted (engine
  stays at its landed revision; no engine commit, no pointer
  change), the phase-timings line drops the subMemo field, and
  Checks section 103 is retired with a note in Program.cs.
  Resize scheduling remains open regardless.

### Heavy-fixture settle note (new, unresolved)

Under sb-quick's criterion ('navigation settled' in the debug log
within 120s), long-text and many-fragments never settled in the
Report-2 tree (multiple attempts, both memo states; the launched
instances burned minutes of CPU and were reaped by the batch
cleanup). Under the same criterion in sb-repro, the 7c3f5da and
c6b5d83 builds settled many-fragments promptly (well inside 60s).
Slashdot-captured settles in seconds in every build. Whether the
Report-2 tree's per-layout derivation precompute (transform map,
page background, legend gaps) stretches first settle on very large
documents past the deadline, or something else in the tree stalls
the settle path, is UNRESOLVED and is the first thing to check
before the snapshot work continues. The [painttrace] fragment-
paint decomposition is consequently still UNMEASURED in this
programme: both decomposition runs died at the same settle wall.

### Resize-hook experiment - verdict

sb-resize-hook (captured Slashdot, 10-step drag, off-thread
GetWindowRect poller at ~10ms): the poller observed every
intermediate width in order during the drag (1136 -> 1460), i.e.
the window's size STATE is observable from another thread while a
layout executes on the UI thread; a native size hook is therefore
not the missing piece. What blocks coalescing is that the UI
thread can only act on a newer size at a layout boundary - and
the harness's own SetWindowPos calls were serialised ~1.9s apart
by the busy UI thread (13 layouts for 10 steps, ~0.4-0.5s each
after the first two). Latest-wins must be implemented as a
newest-size check at layout entry (the size is readable), not as
a hook. Recorded; not implemented in this pass.

### Gates on the landed tree

App build 0 errors. Checks 1360 ok / 0 failed (1356 baseline +
section 102 x4; section 103 retired by the memo removal - the
pre-removal tree measured 1367 with it). ParityChecks exit 0.
Bounded startup smoke on the refreshed shortcut build: see the
landing note in the session report (run after the push).

### Still open (explicit)

- Incident spin mechanism: UNRESOLVED (above).
- Heavy-fixture settle behaviour in the Report-2 tree: UNRESOLVED
  (above); blocks the [painttrace] decomposition, still unmeasured.
- Snapshot extended coverage: navigation during a snapshot, resize
  during an evaluation, image/font replacement - untested.
- sb-gate fixture/harness mismatch (busy evaluations not running
  for module/timer/mutate/fetch variants) - harness defect.
- Harness structural fix (PID registration in a finally) - open.
- Resize latest-wins at layout entry - designed, not implemented.
- 150% display scale, presentation timing (ETW/PresentMon),
  direction reversal, diagonal resize, per-thread CPU/GC detail -
  unmeasured.
- Thumb-drag hand verification by the user - still owed.
- Horizontal scrolling workstream - untouched in this pass.

---

## Report 3 (2026-12-03, worktree at 6f8639d + uncommitted changes; parent lands)

Executed in the advisor's priority order. All changes are in the
worktree, uncommitted. Affected revisions confirmed: the settle
regression exists in the landed 6f8639d snapshot binary (shortcut
build 20261203-185947-5e9ab865, exe SHA-256 F56A11CB..., JSC
55FE02DF..., all experimental switches off) and does not exist in
the 7c3f5da snapshot (20261203-170328-f81eda8a) under the identical
criterion.

### Task 1 - Harness structural cleanup: DONE, verified

- New shared wrapper C:\dev\sb-own.ps1. Start-BenchApp registers
  ownership by querying CIM (Win32_Process ExecutablePath +
  CreationDate) immediately at launch - independent of the
  Start-Process object's Path - and persists a run manifest (pid,
  exe path, creation time, exe + JavaScriptCore.dll SHA-256) into
  the results directory. Stop-BenchApp re-queries CIM and stops
  only on an exact path + creation-time match; on any mismatch it
  returns refused-mismatch and touches nothing.
  Assert-NoForeignBenchApp throws if any Nct.Browser.App instance
  is running before a bench starts.
- scroll-bench.ps1, sb-gate.ps1, sb-gate2.ps1 migrated: launch via
  Start-BenchApp, body wrapped in try/finally that reaps via the
  manifest; every result JSON carries runManifest + benchPid.
  (The smaller one-off drivers - sb-quick, sb-repro,
  sb-resize-hook, sb-scrollbar-verify, sb-uia-probe - still use the
  older pattern; the new Report-3 drivers sb-settle-diag,
  sb-scale-run, sb-resize-drag use sb-own.)
- Verification (C:\dev\sb-own-test.ps1, run twice, verdict in
  sb-results\own-test-verdict.txt): (a) tampered manifest ->
  refused-mismatch, the running instance untouched; (b) a script
  that throws inside its try block -> finally reaped its own
  instance (reap=stopped), zero leftover app processes.

### Task 2 - Heavy-fixture settle regression: ROOT CAUSE FOUND AND FIXED (P0)

- (a) Confirmed on the exact landed binary: many-fragments (73,206
  fragments) never reached "navigation settled" in 150 s; two
  threads at ~a full core each the whole time. long-text (156,006
  fragments) likewise never settled in 60 s.
- (b) The settle criterion is correct: "navigation settled" logs
  when MainPage's pipeline task completes, and the pipeline was
  genuinely still computing. Log forensics: a [layout] phase line
  for the 73k-fragment document printed, but the [layout] viewport
  line that prints at the END of RelayoutCore never followed. The
  work between those two points consumed >150 s.
- (c)+(e) Causal change isolated by selective disable: between the
  phase log and the viewport log sit LayoutChildFrames and the
  Report-2 committed-state capture (fbfc10c, runs UNCONDITIONALLY
  on every layout). Inside the capture,
  FragmentPainter.ComputeLegendGaps was O(fragments x nodes): for
  every fragment it called FieldsetLegendGap, which performs a
  full document.Descendants traversal (FirstOrDefault on node id)
  - ~10^9-10^10 node visits per layout at 73k fragments. Its result
  is consumed ONLY by snapshot paints; production paint passes
  legendGaps: null and derives gaps live. (CommittedTransforms is
  also captured unconditionally but is O(N) with a no-transform
  early exit and IS consumed by production paint - left alone.)
- (d) Scaling family (generated fixtures, 6,402 / 24,002 / 60,002 /
  73,206 / 156,006 fragments): phase-to-viewport gap on 6f8639d =
  3.8 s / 80.2 s / >116 s / >150 s / none in 60 s; on 7c3f5da = 0.0 s
  at 60k and 73k. Layout proper (cascade+boxes+geometry) grows
  linearly on both (634 -> 4,385 ms across the family). Settle
  times on 6f8639d: 5k-fixture 6.1 s, 20k-fixture 85 s, 50k /
  many-fragments / long-text never. On 7c3f5da: 50k 6.1 s,
  many-fragments 10.2 s.
- (f) Fix (worktree): (1) ComputeLegendGaps rewritten O(N) - one
  Descendants pass into an id->node dictionary plus a
  first-non-text-fragment-per-id dictionary; semantics identical
  to FieldsetLegendGap. (2) CommittedLegendGaps capture gated on
  SnapshotPaintEnabled (null otherwise), so the disabled-flag path
  does no legend-gap derivation at all. Isolation proof: gate-only
  build restored many-fragments settle to 8.1 s; gate+O(N) build
  with NCT_SNAPSHOT_PAINT=1 also settles in 8.1 s.
- Regression: Checks section 104 - a generated ~45k-fragment
  document must lay out in <30 s with snapshot paint disabled
  (actual 1,614 ms), plus fieldset snapshot-vs-gated paint pixel
  equality validating the captured legend gaps.
- (g) After-fix settle timings (final tree): scale-20k 85 s ->
  4.1 s; scale-50k never -> 6.1 s; many-fragments never -> 8.1 s;
  long-text never -> 6.1 s. Gates: Checks exit 0, ParityChecks
  exit 0 (see Task 4 gate run: 1,374 ok lines total).

### Task 3 - Latest-wins at layout entry: IMPLEMENTED; NO MEASURABLE EFFECT ON THE RIG

- Implementation (worktree): BrowserPageView.NotePaintViewport
  records (context, width, sequence) under a lock; superseded
  unconsumed requests increment CoalescedPaintViewports.
  Relayout/RelayoutCore gained a paintInitiated flag - only
  PaintCore and TryPaintRelayout pass true, so pipeline and
  synchronous geometry-query callers keep exact-size semantics.
  At RelayoutCore entry, a paint-initiated layout consumes the
  newest same-context request (logs "latest-wins: paint layout
  superseded to width ..."); PaintCore's completion loop (bounded
  x4) relayouts if a newer request is pending. Requests for
  retired documents are discarded (context identity checked);
  document invalidations are never coalesced away (only the
  viewport width is substituted; a pending invalidation still
  forces its own relayout through the normal path). MainPage
  notes AppWindow.Size.Width minus a tracked chrome delta before
  each view.Paint. Height is NOT substituted: the paint path's
  height is the fixed 768 default in this codebase - recorded as
  a deliberate scope limit. In-progress layouts are never
  cancelled, per the design.
- Measurement (new driver sb-resize-drag.ps1, sb-own based;
  10-step drag 1100x800 -> 900x700 on captured Slashdot): with a
  SYNCHRONOUS SetWindowPos producer the baseline performs 10
  layouts (one per step, sum 4,240 ms) because each step blocks
  until the app paints it. With an ASYNC producer
  (SWP_ASYNCWINDOWPOS), which is the only way a queue can form:
  current build 2 layouts (first + final widths), sum 1,163 ms,
  convergence 1,446 ms; parent 7c3f5da build ALSO 2 layouts, sum
  1,019 ms, convergence 1,429 ms. The latest-wins substitution
  line never fired in any run: by layout entry, the noted request
  always equalled the paint's own size, because the platform
  already coalesces queued paints to first+final. many-fragments
  async drag (current build): 2 layouts (3,587 + 3,670 ms),
  work-after-drag-end 6,973 ms ~ one final layout.
- Verdict: the Reports 1-2 resize "backlog" was substantially an
  artefact of the synchronous bench producer serialising with the
  app. Latest-wins is implemented per the advisor's model, is
  semantically safe, and logs its machinery, but no measurable
  improvement is attributable to it on any producer the rig can
  generate; whether to retain it is the parent/advisor's call
  (cf. the stale-width disposition). The binding resize cost is
  per-layout cost (~400-600 ms Slashdot, ~3.6 s many-fragments),
  not scheduling; the provisional 200 ms post-drag convergence
  target is NOT met, and the cause is layout cost. One scenario
  remains untested where substitution could genuinely engage: a
  paint released from a long gate hold into an already-resized
  window.
- Gates on the Task-3 tree were folded into the Task-4 gate run
  below (Checks + ParityChecks exit 0). Settled-scroll sanity on
  the final tree (captured Slashdot): wheel first change 30-31 ms,
  zero layouts during scroll - no regression.

### Task 4 - Snapshot extended coverage, tranche 1

- Checks section 105 (worktree; all passing, gates: Checks exit 0
  with 1,374 ok lines, ParityChecks exit 0):
  - 105a navigation isolation: page A's committed snapshot paints
    red during a gate hold; after navigating to page B while the
    evaluation is outstanding, gated and snapshot paints render
    B's blue - no retired-document pixels or callbacks reach the
    replacement.
  - 105b resource lifetime: an <img> referenced by snapshot paints
    renders under a gate hold (the paint lease keeps the retired
    context alive until paints drain); after swapping the image
    bytes (new src, cache-busted), the new image lands as a new
    ImageRevision and both gated and snapshot paints render the
    new bytes (#ff0033cc), no disposed-resource failure. The
    lease's behaviour, from PageContext: acquiring a paint lease
    defers engine / image-store / canvas-store teardown of the
    retired context until the last lease drains, at which point
    disposal completes; paints never touch a disposed store
    because the store outlives every lease taken against it.
  - 105c resize during an outstanding evaluation: a snapshot
    paint at width 400 during a gate hold returns in <700 ms with
    the committed pixels; after release, the gated relayout
    records width 400 exactly (LastViewportWidth).
  - Section 104's fieldset test additionally pins captured
    legend-gap equality between snapshot and gated paints.
- sb-gate fixture mismatch: EXPLAINED AND REPAIRED. The
  module/timer/mutate/fetch "void" runs were evidence failures,
  not dead fixtures, in three stacked parts: (1) pumped-task
  evaluations never emit the "script N evaluated" line sb-gate
  read - they are visible only as WheelTrace "engine RunTasks
  hold=" lines; (2) settle waits on the task queue, so for every
  variant the busy window is not where sb-gate's settle-anchored
  gestures looked; (3) sb-gate2's first-paint-anchored gestures
  (+1.2/+3.7/+6.7 s) also miss the timer variant, whose busy
  window opens ~8.3 s after first paint. Repairs: sb-gate2 (and
  sb-gate) now force NCT_WHEEL_TRACE=1, parse busyHoldMs, and
  stamp busyRan (any hold >= 0.75 x BusyMs) into every result
  JSON so a void run marks itself; sb-gate is header-marked
  superseded by sb-gate2 for busy-window evidence; sb-gate2
  gained a CPU-saturation anchor (-Anchor cpu) that detects the
  busy window from process CPU and schedules gestures inside it.
- Re-runs (repaired harness, current tree): timer-8000 off/on,
  fetch-8000 off/on, module-3000 on, mutate-8000 on all execute
  their busy evaluations (busyRan=true where the RunTasks span
  exists). Two further findings from the timer pair:
  - TryRunTasks (the snapshot-mode pump) emits NO WheelTrace
    span, unlike RunTasks - flag-on busy holds are invisible in
    the trace and busyRan under-reports for snapshot-on runs.
    The busy task's completion is still provable (busy-end
    marker layout: fragments 3306 -> 3310). Instrumentation gap;
    the fix is to mirror the span in TryRunTasks - NOT applied
    here (engine change, parent's call).
  - Which thread runs a post-load timer callback is a race
    between the shell's UI-thread pump and pipeline-side
    pumping. In r3t-cpu-off the UI pump won: hold=8006 ms on the
    paint thread, ZERO paints and zero log lines for 7.94 s -
    snapshot painting cannot help when the blocked thread is the
    paint thread itself. In r3t-cpu-on the pipeline side won
    (stage images elapsed=8933 ms), 150 paints with no gap
    >1.5 s. Consequence: long post-load timer callbacks are a
    UI-freeze risk independent of the snapshot architecture;
    bounding or relocating pumped task execution is a design
    question for the parent/advisor.
  - The UIA ScrollPattern offset metric reported ~95 ms
    "first changes" for gestures injected during the proven
    7.94 s paint blackout (r3t-cpu-off): the metric reads
    platform ScrollViewer state, not rendered content, and is
    NOT a valid responsiveness endpoint during a UI-thread hold.
    Log-based paint evidence is authoritative in that regime;
    earlier sb-gate gesture latencies should be re-read with
    this caveat.

### Still open after Report 3

- Snapshot coverage not yet done: committed-state immutability
  under mutation, snapshot hit testing, newly-exposed content
  during a hold, fixed/sticky elements in snapshot paints,
  invalidation recovery after a failed snapshot paint, bounded
  memory under repeated snapshot paints.
- Latest-wins: retention decision (parent/advisor); the
  gate-hold-release resize scenario is untested.
- TryRunTasks WheelTrace span (instrumentation gap, engine).
- Post-load timer callbacks executing on the UI thread (design
  question raised by the timer-variant evidence).
- Spin incident: UNRESOLVED, did not recur during Report 3; no
  evidence links it to the settle regression (different thread
  signature: the settle regression was bounded, explainable
  computation; the spin was not).
- Carried from Reports 1-2, untouched: thumb-drag hand test,
  horizontal scrolling workstream, 150% scale, presentation
  timing (ETW/PresentMon), budget ratification.

---

## Report 4 — 2026-12-03 (execution ownership, rendered-content endpoint, latest-wins disposition, paint decomposition, snapshot tranche 2, horizontal inventory)

Advisor's Report-3 ruling executed in order: P0 execution
ownership, P0 rendered-content endpoint, then the P1 items.
Working tree on `d695e5e` in `C:\dev\nct-integration`; nothing in
this report is committed — the parent lands. Tree changes in this
pass: (1) WheelTrace span in `TryRunTasks` (WS1a); (2) PaintTrace
field extensions (WS4 instrumentation); (3) Checks §106 (WS5);
(4) latest-wins REMOVAL (WS3 disposition — BrowserPageView +
MainPage only; the parent may land it as its own commit).

### WS1 — Document-execution ownership

#### (a) TryRunTasks instrumentation

`JavaScriptCoreEngine.TryRunTasks` now emits the same WheelTrace
span as `RunTasks` (wait/hold watches around the task pump), plus
a `tryruntasks gate-held, skipped` line when `TryEnter` fails —
previously a flag-on hold that entered through the non-blocking
pump left no trace at all (Report 3 instrumentation gap, closed).
Env-gated by `NCT_WHEEL_TRACE` like every other span; inert by
default.

#### (b) Inventory — every path that runs or wakes page JS

Engine facts (source audit, `JavaScriptCoreEngine` +
`JsTaskScheduler` + callers):

- The task queue is a FIFO inside the engine. Timers are promoted
  into it **only** inside `JsTaskScheduler.RunDue`, in due-time
  order (interval timers re-arm from the previous due time,
  clamped to now; HTML nesting clamp: level > 5 → 4 ms minimum).
  Nothing executes without a pump: there is no timer thread.
- JSC drains promise jobs whenever the JS stack empties, so the
  .NET microtask checkpoint is structural
  (`RunMicrotaskCheckpointCore` is a no-op by design); host
  microtasks use the native `NCTJSCEnqueueMicrotask` (Workstream A).
- Every engine entry point takes the same re-entrant Monitor (the
  "gate", `SyncRoot`): `Evaluate`, module entry, all
  `Dispatch*Event` paths, `NotifyLayoutChanged`, `QueueTask`
  (blocking post), `RunTasks` (blocking pump), `TryRunTasks`
  (non-blocking pump).

Callers and their threads:

| Path | Caller | Thread(s) | Wake / sync |
|---|---|---|---|
| `RunTasks` (blocking pump) | `BrowserPageView.PumpScriptTasks` | shell UI thread (100 ms `DispatcherTimer` in MainPage), snapshot OFF | caller-driven; blocks on the gate |
| `RunTasks` | module-settle loop in `RunScriptsAsync` | pipeline thread | runs while a module's top-level await settles (max 32 tasks/iter) |
| `TryRunTasks` | `PumpScriptTasksNonBlocking` | shell UI thread, snapshot ON | `TryEnter(0)`; skips when held, retry next tick |
| `QueueTask` (blocking post) | layout-observer delivery (relayout tail), history traversal (popstate/hashchange), script-fetch completion | pipeline / layout / threadpool threads | posts FIFO; executes later on whichever pump wins |
| `TryQueueTask` | ungated layout-observer path (`SetScrollOffset`, ungated relayout tail) | UI / layout threads | falls back to a threadpool waiter that BLOCKS on the gate to post |
| Timer scheduling | `DomBindings` (`setTimeout`/`setInterval`/`clearTimeout`) | whichever thread runs the script | registers in the scheduler; promotion only at the next pump |
| Input dispatch | MainPage tap/pointer/key handlers → `view.Dispatch*` → `engine.Dispatch*` | UI thread, SYNCHRONOUS under the gate | UI waits out any running evaluation, then runs listeners on the UI thread; `preventDefault` returns synchronously |
| Lifecycle / pipeline events | navigation pipeline script stage (`Evaluate`, `DispatchEvent` for DOMContentLoaded/load) | pipeline thread | under the gate |
| Relayout tail | `RelayoutCore` end: gated path posts `NotifyLayoutChanged` via `QueueTask`; ungated path defers via `QueueLayoutNotificationUngated` | layout thread (already inside the gate — re-entrant) | the posted observer task executes on a later pump, thread racy |
| Navigation / disposal | publish swaps `current` under the view gate; retired context disposed at publish; `PageContext.Dispose` defers teardown while paint leases are outstanding; engine `Dispose` takes the gate and `JsTaskScheduler.Clear()` drops ALL queued tasks and timers | pipeline thread (publish), any thread (deferred dispose) | total cancellation; `QueueTask` after disposal throws `ObjectDisposedException`, caught at call sites (fetch completion) or guarded by `IsDisposed` (history) |

The race, stated precisely with the caller map in hand: after
load, the only pumps are the shell's UI-thread timer (both
variants) and any pipeline-thread pumping still active from the
navigation (the module-settle loop is the only pipeline executor).
A due timer callback therefore executes on the UI thread in the
settled state — that is the Report-3 blackout regime (a 7.94 s
timer callback froze painting for its whole duration because the
paint thread and the executing thread were the same thread) — or
on the pipeline thread if the navigation's pumping window is
still open when the timer comes due. Which regime a given page
gets is timing luck. Snapshot painting does not change this: the
snapshot pump is still the UI-thread pump, and `TryRunTasks`
executes the callback on the UI thread whenever the gate is free.

Synchronous cross-thread dependencies worth naming: input
dispatch (UI → gate → page listeners → synchronous
`preventDefault`); `Relayout` from the UI thread takes the gate
(a paint can wait out a full evaluation — the original scrolling
complaint); bindings' synchronous geometry queries run on
whichever thread executes the script, under the gate;
`QueueLayoutNotificationUngated`'s fallback parks a threadpool
thread on the gate just to POST a task.

#### (c) Architecture proposal — a designated execution owner

Proposal: generalise the existing navigation pipeline into a
per-`PageContext` **document execution loop** — one dedicated
owner thread per page context that is the SOLE executor of page
tasks. The engine gate remains as the mutual-exclusion primitive
for state readers (layout, paint, hit testing), but page JS only
ever executes on the owner thread. No callback is classified as
long/short anywhere; routing is by kind of work (page execution
vs host reading), never by expected duration.

Design points against the advisor's invariants:

- **Single owner / serialisation.** All `RunDue` execution, script
  stages, module-settle pumping, event dispatch and lifecycle
  events run on the owner, in the one FIFO order the scheduler
  already defines. One event loop per document; no concurrent
  page tasks by construction.
- **Microtask semantics / A+B+C preserved.** JSC's stack-empty
  drain and the native microtask enqueue are properties of the
  engine context, not of the calling thread; moving the caller
  does not change checkpoint behaviour. The A (native enqueue),
  B (rejection reporting) and C (host deferred promises)
  behaviours are engine-level and untouched.
- **Idle-page liveness.** The owner loop blocks on a
  work-available signal with a timeout computed from the
  scheduler's next timer due time (requires a `NextDueTime`
  query on `JsTaskScheduler` — the only engine addition the
  proposal needs). Timers fire with no navigation, paint or
  input; the shell's 100 ms timer becomes a wake signal only,
  never an executor.
- **Synchronous host-API / geometry semantics.** Bindings execute
  on the owner, which holds the gate by construction while
  running page code; geometry queries call layout directly on
  the owner thread — no cross-thread wait is introduced for
  page-initiated reads. Host-side readers (paint, hit test,
  debug bridge) keep taking the gate as today and never execute
  JS.
- **Cancelable events.** Input dispatch splits: the UI thread
  hit-tests against committed geometry and posts the event to
  the owner; the default action is applied when the owner
  reports the event not-prevented. Defaults that are
  observably synchronous today (link navigation, form
  submission, checkbox/radio state, text-input editing via the
  control hosts) must be enumerated and given an explicit
  order-preserving treatment in the prototype design — this is
  the proposal's largest behavioural surface and the reason
  input dispatch is NOT part of the smallest prototype.
- **UI-affinity marshalling.** The owner must never synchronously
  call into the UI thread. UI-bound operations a binding needs
  (control-host creation/focus, IME interaction, native
  pickers) become posted requests with completion re-entering
  through `QueueTask`. A prerequisite inventory of bindings that
  currently touch UI objects synchronously is required before
  the full move; the prototype (below) avoids the paths that
  do.
- **Deadlock prevention.** Candidate cycles, named: (1) UI waits
  on the gate for a paint while the owner waits synchronously
  for the UI thread — eliminated by the no-synchronous-UI-call
  rule above; any binding found violating it blocks the move,
  not the design. (2) Owner waits on the gate while the UI
  holds it for a long paint — paints are bounded and this wait
  already exists today (pipeline vs paint). (3) Disposal waits
  for owner drain while the owner waits on a fetch the pipeline
  cancelled — disposal keeps the existing order: cancel tokens
  first, then stop accepting posts, then drain/dispose on the
  owner thread itself.
- **Navigation.** The owner belongs to the context. Publish
  retires the old owner: stop accepting posts, `Clear()` the
  scheduler (the existing total cancellation), dispose the
  engine ON the owner thread (JSC teardown on the thread that
  ran it — also removing today's cross-thread dispose-under-
  gate).
- **Fairness / starvation.** The owner yields the gate between
  tasks (the scheduler already checkpoints per task). A single
  long task still blocks the owner for its full duration —
  identical to browsers — but it no longer blocks the UI:
  committed-state (snapshot) paints and scroll-offset updates
  proceed; only work needing a FRESH layout waits, bounded by
  the running task, as today.
- **Resource lifetime.** Paint leases and deferred disposal are
  unchanged; the owner's lifetime is the context's.

**Smallest controlled prototype** (not built in this pass): route
only the post-load PUMP — all `RunDue` execution after publish —
to a per-context owner thread behind `NCT_OWNER_PUMP=1`, leaving
pipeline script stages and input dispatch exactly as they are.
Direct `RunTasks` remains a working engine API (the Checks
harness drives it from the test thread by design); only the
shell/view pump call sites change. Proof on the timer fixture:
a post-load 8 s timer callback runs on the owner; UI paints
continue throughout (the WS2 visual endpoint is the judge);
Checks §94/95/96 and the fwcdn suite must stay green. Risks:
(i) bindings assuming the UI thread when reached from a timer
callback (e.g. `focus()` from a timer) — mitigated by the flag
and by logging the executing thread per task while the flag is
on; (ii) task-order observability — the owner wakes immediately
on post rather than at the next 100 ms tick, so host-completion
vs timer ordering can shift within spec-permitted bounds;
(iii) the ungated fallback's blocking threadpool waiter becomes
unnecessary on the owner path and must not be carried into it.

### WS2 — Rendered-content latency endpoint

PresentMon is not installed on this rig (not on PATH, no
install found) and no ETW/PresentMon association with the NCT
viewport was established — the endpoint is the controlled
visual method, after two instrument failures that are part of
the result:

- v1 captured through a PowerShell `Start-Job`: jobs run in a
  non-interactive window station, and every capture was an
  all-white frame, byte-identical across the run. The v1
  "no movement" data is VOID and is not used.
- v2 captures in-process and refuses a verdict unless the
  baseline signature is sane. Its first fixture run was refused
  (baseline all-white) — which exposed a real engine gap:
  **`hsl()` colours paint nothing.** Headless A/B: `background:
  #e03325` and `background-color:#e03325` render the colour;
  `hsl(6,85%,55%)` in either form renders white (the colour
  parser's failure path silently drops the background). The
  fixture was regenerated with hex colours. (The hsl gap is
  recorded in the still-open list — it is a page-visible
  rendering defect in its own right, found by the endpoint's
  sanity gate.)

**The endpoint** (driver `sb-r4-visual2.ps1`, sb-own
discipline): the bands fixture (80 distinctly coloured 100 px
bands; a timer at load+8 s busy-loops 10 s) is loaded; at
~1 s into the busy window a UIA `SetScrollPercent(-1, 50)`
input is issued; the driver captures the window in-process
every ~200–320 ms and reports, as SEPARATE metrics: input
timestamp, UIA set-call return and readback (platform state),
the app log's paint lines, and the first capture whose
pixel signature (coarse RGB buckets down a column) differs
from the pre-input baseline (rendered content). Regime proof
is post-hoc from the log's WheelTrace hold lines.

**Validation run (snapshot OFF — the production default):**

| Metric | Value |
|---|---|
| Busy window (log) | `RunTasks hold=10006ms` on the UI thread, ≈15:15:03.2 → 13.2 |
| Input issued | 15:15:04.376 (≈1.2 s into the hold) |
| UIA set call | blocked 8,862 ms; returned when the UI thread freed |
| UIA readback | 49.88% at 15:15:13.282 (8,905 ms after input) |
| First paint after input | 15:15:13.238 (log) |
| **First pixel movement** | **15:15:13.441 — 9,064 ms after input** |
| Baseline sanity | 5 distinct buckets (bands visible) |

**Snapshot-ON leg (same scenario):** first pixel movement
9,114 ms after input; UIA readback 8,956 ms. Snapshot painting
does not help in this regime — with the flag on, the pump is
`TryRunTasks` on the UI thread (its new WheelTrace span is
visible in the log), so the timer callback still executes on
the paint thread. This is the WS1 ownership defect, measured
end-to-end.

What the endpoint establishes: in the blackout regime,
rendered content moves only when the hold releases
(~9.1 s), whatever UIA says — and what UIA says is itself
regime-dependent (Report 3 read a ~95 ms "success" during a
proven 7.94 s blackout; here the set call blocked for the
whole hold). UIA numbers remain in all results, labelled
platform-state. Known endpoint limits: the driver's capture
cadence collapses while its own UIA call blocks (captures
resume at release; the first post-release capture is the
discriminating sample), capture granularity is ~200–320 ms,
and the signature is a coarse column sample, not a full-frame
diff. Within those limits the endpoint is trustworthy for
the question the programme needs answered — did the user SEE
the viewport move, and when.
### WS3 — Latest-wins: final experiment and disposition

Scenario (new driver `sb-r4-lw.ps1`, sb-own discipline): the
gate-script-8000 fixture holds the engine gate ~8 s in an
initial evaluation; four ASYNC `SetWindowPos` resizes
(window 1100×800 → 1000×760 → 950×735 → 900×710 → 850×685;
content widths 1084 → 984 → 934 → 884 → 834) are issued at
400 ms intervals
DURING the hold, so viewport requests accumulate behind the gate
and release together — the one producer shape the Report-3 drag
experiments could not generate.

| | ON (d695e5e + R4 instrumentation) | OFF (7c3f5da, pre-latest-wins) |
|---|---|---|
| Evaluation gate hold | 8,005 ms | ~8.6 s (stage timestamps) |
| Widths consumed at layout entry (post-hold) | 1084, 834, 1084, 834 | 1084, 1084, 834 |
| Latest-wins substitutions | **2** (→834, →1084) | n/a |
| Post-hold layout count | 4 | 3 |
| Final layout width | 834 (correct) | 834 (correct) |
| Convergence, last resize → final layout | 6,313 ms | 6,356 ms |
| Convergence composition | ≈5.4 s remaining gate hold + ~0.9 s post-release layouts | same |

Reading: the substitution path is NOT unused in this scenario —
it fired twice. It also did not help: convergence is identical
within noise (both runs are dominated by the remaining gate
hold, which no request scheduling can shorten), and the ON build
performed MORE post-hold layouts (4 vs 3) — the noted "newest"
width oscillated during the release burst (834, then 1084 again)
because the shell notes the live window width at paint entry and
the platform presents the queued size sequence asynchronously.
Combined with Report 3's drag result (async producer: the
platform itself coalesces to first+final, 2 layouts with or
without latest-wins), the evidence now covers both producer
shapes: **no measurable benefit on any producer the rig can
generate; the binding costs are the gate hold and per-layout
cost, not request scheduling.**

**Disposition: REMOVED** (per the advisor's rule — path engaged
but no measurable benefit). Removed from the working tree:
`NotePaintViewport` / `TryConsumePaintViewport` /
`HasPendingPaintViewport` / `CoalescedPaintViewports`, the
paint-viewport note fields, the `paintInitiated` parameter
through `Relayout`/`RelayoutCore`/`TryPaintRelayout`/`PaintCore`
(including the post-paint completion loop), and the shell's
note call in `MainPage.OnPaintSurface` (with its chrome-delta
fields). A removal note comment stands where the mechanism was.
Exact-size semantics are restored everywhere: a paint-initiated
layout lays out the size its paint was allocated, as before
Report 3. The null result is preserved here and in the Report-3
record; the resize problem that remains is per-layout cost
(WS4's neighbour) and gate holds (WS1), both already named.

### WS4 — Fragment-heavy paint decomposition

Instrumentation: `NCT_PAINT_TRACE=1` now splits the text bucket
into shaping (`shapeMs` = `FontFallback.Shape`) and rasterisation
(`drawMs` = `PaintShapedRun`), and measures
`CssTransform.ComposeMap` allocations; because production paints
consume the transform map composed ONCE at layout (committed
capture), the layout site logs `compose-at-layout` lines and
per-paint `composeMs` reads 0 on the windowed path. Driver
`sb-r4-pt.ps1` (sb-own discipline): settle, then 5 wheel
notches down + 5 up (real `mouse_event`); the shell animates
each notch over many frames, so the runs capture 57–59 paints
per fixture. Zero layouts during gestures on both fixtures —
scrolling never relayouts (Report 1's result, reconfirmed).

| Per paint (median) | long-text | many-fragments |
|---|---|---|
| Fragments visited | **156,006** | **73,206** |
| Fragments drawn | 331 | 208 |
| Culled | 155,675 (99.79%) | 72,998 (99.72%) |
| Text fragments / glyphs | 320 / ~1,750 | ~105 / ~340 |
| textMs (all text) | 0–1 ms | 0 ms |
| shapeMs / drawMs | 0–1 / 0 ms | 0 / 0 ms |
| composeMs (per paint) | 0 | 0 |
| Images / controls | 0 / 0 | 0 / 0 |
| **Paint total** | **16–18 ms** | **31–42 ms (median 34)** |
| Surface per paint | 2.97 MB (1084×684×4) | 2.97 MB |
| Run total (10 notches) | 57 paints, 950 ms | 59 paints, 2,219 ms |

**The dominant cost is the cull traversal itself.** Every
paint walks the ENTIRE fragment list — 156k / 73k visits to
draw ~0.2–0.3% of it — and every instrumented sub-cost inside
the paint (text shaping, text rasterisation, transform
composition) rounds to zero, so the paint total is, to
measurement precision, the traversal plus surface
presentation: ~0.1 µs per visited fragment on long-text,
~0.46 µs on many-fragments (its fragments carry more
per-fragment work before the cull decision). Transform
composition is not a paint cost at all in the current
architecture: `ComposeMap` runs once per layout at committed
capture (entries/allocations are layout-time quantities, and
zero on these transform-free fixtures).

**Redundancy between successive paints:** the scroll
animation advances ~10–45 px per frame on long-text (median
frame delta ~30 px against a 684 px band ≈ **96% overlap**)
and ~64 px median on many-fragments (≈ **91% overlap**).
Roughly nine-tenths or more of every animated-scroll paint
redraws content the previous frame already drew, shifted;
each paint also rewrites a full 2.97 MB surface (~170 MB of
surface traffic per 10-notch run).

What an invalidation/retention contract would need to cover,
if this cost is attacked (no cache was built in this pass):
(1) traversal must become O(visible), not O(document) — a
retained visible-window index over the fragment list, keyed
by committed generation; (2) band reuse keyed by
(generation, scroll offset) with damage limited to newly
exposed strips plus invalidated fragments; (3) invalidation
sources are exactly the revisions the layout cache already
tracks (document, style, image, frame) plus scroll offset,
viewport size, interaction state (hover/active/selection),
and late font/image arrival; (4) the snapshot path's
committed-state discipline is the natural owner of such a
cache — it already freezes everything a retained band would
need to trust.

### WS5 — Snapshot tranche 2 (Checks §106)

New Checks section 106 (16 assertions, all passing; full Checks
run exit 0 — 1,389 ok lines, §105's 15 and §106's 16 included;
ParityChecks exit 0). The flag stays DEFAULT OFF.

- **(a) Committed-state immutability + invalidation recovery.**
  The live document is mutated from inside a gate-holding
  evaluation (the link's style changes while the gate is held).
  Snapshot paints during the hold keep rendering the committed
  generation (red at the committed position); the first gated
  paint after release renders the mutated state (green at the
  new position). PASS.
- **(b) Hit testing against committed geometry.** During the
  same hold, hit tests answer from the committed layout (the
  link is found at its old position, not at its mutated one);
  after relayout they answer from the new geometry. PASS.
- **(c) Newly exposed content.** A snapshot paint of a band
  900 px below the initially painted viewport, issued during a
  gate hold, renders the committed content in that band; the
  gated paint of the same band after release matches it
  exactly. PASS.
- **(d) Bounded memory.** 12 mutate/relayout/snapshot-paint
  generations on a ~2,000-fragment page: managed-memory delta
  0.0 MB against a 20 MB allowance. PASS.
- **(e) Font-resource lifetime.** A snapshot referencing a
  fetched @font-face typeface renders band-identical pixels
  during a gate hold (the resource stays alive under the
  committed state). PASS — with a semantics correction recorded:
  the section as first written asserted per-context isolation
  of same-family registrations, and that assertion FAILED,
  because the web-font registry is process-global per family by
  design (documented in `FontResolver`: two live contexts
  registering the same family share the first registration;
  entries are owner-scoped for removal). The section now
  asserts the documented semantics plus the lifetime
  invariants that are actually the snapshot's concern: the
  second context's registration does not disturb the first
  context's committed rendering (PASS), and the surviving
  context's registration takes over only when the first owner
  retires (PASS, observed at its next fresh layout — a cached
  layout in the surviving context does not observe another
  context's disposal, since no revision of its own changes;
  recorded as expected behaviour, not a defect).
- **Fixed/sticky during a gate hold: NOT COVERED — platform
  gap.** The engine has no consumer of the `position`
  property's `fixed`/`sticky` values anywhere in cascade,
  layout or paint; there is no fixed/sticky behaviour for a
  snapshot paint to preserve. Recorded as a pre-existing
  platform gap (it also feeds the WS6 design), not a snapshot
  failure.

### WS6 — Horizontal scrolling: architecture inventory + design

Current coupling (source audit: `MainPage.xaml(.cs)`,
`BrowserPageView`, layout):

- **Layout width** is the surface's allocated width, which is the
  Scroller's viewport width, always: nothing ever widens the
  surface host horizontally. CSS therefore sees the true viewport
  width (media queries, percentage widths — correct), and any
  content wider than the viewport is simply clipped.
- **Surface width** = host grid cell width = viewport width. The
  vertical analogue works because the shell sets
  `SurfaceHost.HeightRequest` from the laid-out content height
  (and mirrors it with `TranslationY` against `Scroller.ScrollY`);
  there is no `WidthRequest` counterpart.
- **Scroll extent**: vertical extent is real (host height =
  content height ⇒ ScrollY range = document height). Horizontal
  extent is identically zero: `Scroller` is already
  `Orientation="Both"` and `UpdateScrollBarVisibility` computes a
  content width (max fragment right edge, `contentWidthDips`) and
  can show a horizontal bar when it exceeds the viewport — but
  with the host never wider than the viewport, the ScrollX range
  is always 0. The bar can appear yet cannot scroll (Report 1:
  `hScrollable=False` on the 2400 px fixture). Decorative today.
- **Paint**: the canvas is translated by `-scrollYPx` only and
  the visible rect is built from scrollY only. The painter's cull
  already tests an arbitrary rect, so a horizontal band needs no
  painter redesign.
- **Hit testing**: the shell adds `Scroller.ScrollY` to pointer Y
  but passes X unshifted — correct only because ScrollX is always
  0. `view.SetScrollOffset` already receives `Scroller.ScrollX`;
  document-coordinate hit walks inherit whatever the shell passes.
- **Layout output**: `LayoutResult` carries `ContentHeight` but
  no content width. The shell's max-fragment-right-edge scan is
  diagnostic-grade: it misses transform-mapped bounds, box-shadow
  bleed, positioned descendants, and all negative-direction
  (leftward) overflow.

Design — smallest viable slice (inventory/design only in this
pass; no implementation):

1. **Engine/layout**: compute a real scrollable-overflow rect in
   `DocumentLayout` — union of fragment border boxes,
   transform-mapped bounds and shadow outsets, respecting
   clipping ancestors (first slice may ship the unclipped union
   with the refinement named) — exposed as
   `LayoutResult.ContentWidth` / overflow-X alongside
   `ContentHeight`. **Layout width stays the CSS viewport
   width**; the extent is represented independently, never fed
   back into layout.
2. **Shell**: `SurfaceHost.WidthRequest = max(viewport,
   overflowWidth)/Density`, exactly the HeightRequest pattern;
   the surface itself stays viewport-sized and sticky
   (`TranslationX` mirrors ScrollX as `TranslationY` mirrors
   ScrollY); paint translates `-scrollXPx` and builds the
   visible rect from both offsets; pointer handlers add
   `Scroller.ScrollX`.
3. **Scrollbars**: visibility logic unchanged in shape (already
   landed: bar iff range nonzero) — it gains a real range to
   drive.
4. **Hit testing / selection** already work in document
   coordinates and inherit correctness once the shell passes the
   shifted X.

Interactions to design for when implemented: `position:fixed`
boxes must be excluded from the overflow rect (fixed/sticky are
themselves unimplemented — WS5 records the gap); transforms are
already how the cull tests bounds, so mapped bounds are
available; root `overflow:hidden` must collapse the extent to
the viewport (the cascade needs to surface the root overflow
value to the shell); leftward/negative overflow cannot be
represented by a ScrollView range starting at 0 and needs an
origin shift in the host margin — explicitly deferred, named
here so the slice does not silently clip it.

### Gates, harness notes, and the tree

Final tree (worktree `d695e5e` + this pass's changes, 5 files:
`JavaScriptCoreEngine.cs` TryRunTasks span; `FragmentPainter.cs`
+ `BrowserPageView.cs` PaintTrace extensions; the same two
files + `MainPage.xaml.cs` for the latest-wins removal;
`Checks/Program.cs` §106): worktree App build exit 0, worktree
Checks build + run exit 0 (1,389 ok lines, 0 failed — §106's 16
assertions included), ParityChecks exit 0. NOT committed or
pushed — the parent lands; the latest-wins removal is separable
from the instrumentation/§106 changes by file and by hunk
(removal: `BrowserPageView.cs` + `MainPage.xaml.cs` only, and
within BrowserPageView it is the deleted regions, disjoint from
the PaintTrace hunks).

Harness notes: (1) the stock scripts `build-full.ps1`,
`build-checks.ps1`, `run-checks-only.ps1` and `run-parity.ps1`
all hardcode `C:\dev\nct-browser` (the user's main checkout) —
they do NOT gate a worktree; this pass's gates were run with
explicit worktree paths after an initial void round against
the main checkout's stale binaries (caught by section counts,
no results from that round are used). (2) Every new driver in
this pass (`sb-r4-lw`, `sb-r4-visual2`, `sb-r4-pt`) runs under
the sb-own ownership discipline; the pre-existing unmigrated
one-offs (`sb-quick`, `sb-repro`, `sb-resize-hook`,
`sb-scrollbar-verify`, `sb-uia-probe`) were not used. (3)
Detached runner parents exited after their first bench leg
twice (LW and PT runs); each second leg was run standalone —
mechanism not identified, sb-own itself behaved correctly in
every leg. (4) No spin-incident recurrence was observed in
this pass; the incident stays UNRESOLVED and unlinked to the
settle regression.

### Still open after Report 4

- Execution ownership: the WS1 proposal awaits the advisor's
  word; the `NCT_OWNER_PUMP=1` pump-routing prototype is the
  named smallest step. Until then, a long post-load timer
  callback on the UI pump freezes rendering for its full
  duration (WS2 measured 9.1 s, snapshot flag either way).
- **`hsl()` colours do not paint** (WS2 finding): hex/rgb
  work; an `hsl()` background in shorthand or longhand renders
  nothing. Page-visible on real sites; not yet triaged into
  the colour parser.
- Snapshot flag stays DEFAULT OFF. Tranche 1 + 2 coverage is
  complete except fixed/sticky, which is a platform gap (no
  implementation exists), not a snapshot gap.
- Per-layout cost remains the binding resize cost (WS3/WS4
  neighbour): the traversal finding (WS4) is about paint;
  layout cost on heavy documents is unchanged.
- Horizontal scrolling: WS6 design only; implementation is a
  future slice. The user's "scrollbars visible at all times on
  overflow" requirement is met for the vertical bar; the
  horizontal bar can appear but cannot scroll until the WS6
  slice lands.
- Thumb-drag hand verification still owed by the user on the
  current shortcut build (six checks, Report 1/2 record).
- Unmeasured, carried: 150% display scale, direction
  reversal, diagonal resize, per-thread CPU/GC detail,
  presentation timing beyond the WS2 visual endpoint
  (PresentMon absent from the rig).
- The spin incident: unresolved, unreproduced in this pass.

---

## Report 5 (2026-12-03, advisor ruling on Report 4 executed)

Worktree `C:\dev\nct-integration` at `aca67b3` (origin/main).
No commits/pushes in this pass — the parent lands. All benches
under sb-own.ps1 discipline; every bench cell records the same
binary: App exe SHA-256
`E0B21C4E60A5DFFCB82425965610AC02D967B0E8177A1305C0974D6F9355D9BB`,
JavaScriptCore.dll SHA-256
`55FE02DF8BF69782B795FD80C23B105859025FCEBD650D9FD31B76A57584CF41`
(custom JSC, the B-era build). Gates: **Checks 1425 ok / 0
failed** (was 1389; +36: section 107 owner gate x11, section 108
index x9, section 109 hsl + horizontal x16), **ParityChecks
exit 0**, App build exit 0.

Integration note (landing, 2026-12-03): the stack above was
rebased onto `dddda87` (browser main had advanced one
.gitignore commit past `aca67b3` during the pass). On the
engine side, Report 5's hsl() commit (`2ae07ae`) was DROPPED
at integration, on the user's decision: Tier-3 slice A had
independently implemented CSS Color 4/5 in the same shared
`CssColor` code (engine `32180c6` — hsl/hsla in both
syntaxes, modern rgb(), lab/lch, oklab/oklch, color-mix,
#rgba), a superset of the WS4 fix, and it is the
implementation that shipped. `ScrollableOverflow`
(`5577e20`) was cherry-picked onto the Tier-3 engine base
(`028a8b1`, incl. slice B shadow roots), giving engine
`337ad84`, pushed to nct-layout-engine main; the pointer
bump in this stack names `337ad84`. The WS4 section below
records Report 5's diagnosis (which stands — the failing
layer was the shared parser) and its own fix, which did NOT
land; section 109's hsl checks were re-gated against slice
A's parser on the integrated tree and all pass, including
the pixel-verified paints. Integrated-tree gates (explicit
worktree paths): App build exit 0, **Checks 1425 ok / 0
failed** (section 107 x11, section 108 x9, section 109 x15
ok lines + its summary line), **ParityChecks exit 0**.

### WS1 (P0) — document-execution owner prototype: BUILT, first gate PASSED

Implementation, behind `NCT_OWNER_PUMP=1`, default OFF
(`BrowserPageView.OwnerPumpEnabled`, in-process toggleable like
the snapshot flag):

- `JsTaskScheduler` gains the one query the Report-4 proposal
  named — `NextDueIn` (time until the next timer is due; zero
  when a task is queued or a timer is already due; null when
  empty) — and an `OnWorkAdded` signal raised by `Post` and
  `Schedule`. Producers signal; nothing polls.
- `JavaScriptCoreEngine` gains the ownership contract:
  `EnableOwnerMode`, `TryClaimOwnership` / `ReleaseOwnership`
  (atomic under the engine gate), `RunTasksOwned` (throws from a
  non-owner thread — a programming error), thread-attributed run
  counters (`TasksRunByOwner` / `TasksRunOffOwner`), and refusal
  semantics on the ordinary pumps: in settled owner mode,
  `RunTasks` / `TryRunTasks` from any non-owner thread return
  0/false and log the refusal — they cannot execute a callback
  at all, which is what makes exactly-once structural rather
  than racy. Host APIs are deliberately unchanged: `QueueTask`
  only posts (and signals), `Evaluate` stays a host-initiated
  synchronous evaluation serialized by the same gate.
- `JsExecutionOwner` (new, Core): one dedicated thread per
  PageContext. Phase 1 waits for the transfer without claiming —
  navigation-time processing (script stage, module settle loop)
  owns execution exactly as today. `TransferToSettled()` is
  called by both pipeline paths (`LoadAsync`, `LoadBytesAsync`)
  immediately after `RunScriptsAsync` completes; the owner then
  claims and is sole executor. Work queued before the transfer
  stays queued in the scheduler: no overlap, no gap. The settled
  loop is event-driven — it sleeps on an AutoResetEvent signalled
  by every post/schedule, with a timeout of `NextDueIn`; there
  is no polling interval. `PageContext.Dispose` stops the owner
  before teardown; teardown disposes it; the engine's own
  `Dispose` clears whatever remains queued, so retired-document
  work can never execute against new state.
- Pump routing: in owner mode `PumpScriptTasks` /
  `PumpScriptTasksNonBlocking` only signal the owner and return
  0 executed (the view-level image-discovery tail still runs on
  the caller — that is view work, not page work). The owner is
  created in `EnsureEngine` for the published context, so it
  exists from the engine's first use.
- Shared-VM verification (asked for by the ruling): related
  contexts do NOT share a VM or event loop. Each
  `JavaScriptCoreEngine` constructs its own JSContextGroup;
  `ChildFrame` carries no engine — child frames are laid out
  inside the parent's Relayout and have no separate script
  execution in this codebase. One PageContext = one engine =
  one event loop = one owner is the actual sharing boundary.

First acceptance gate (Checks section 107, all passing, before
any responsiveness measurement):

- (a) An idle settled page's timer executes with no pump,
  paint or navigation from the test thread — owner alone.
- (b) A posted host task wakes the owner and executes ON the
  owner thread (attributed by thread id and the owner thread's
  name, `nct-document-owner` — see the harness note below).
- (c) Exactly-once / exclusivity: after the claim,
  `TasksRunOffOwner` never moves; competing `RunTasks` returns
  0 and `TryRunTasks` returns false. Before the transfer,
  navigation-time pumps execute as today (the transfer's
  no-gap half, also checked).
- (d) Nested timers preserve ordering; (e) a Promise reaction
  scheduled inside a timer callback runs at the checkpoint,
  before the nested timer (`t1,p,t2`).
- (f) View level: a timer set during navigation completion
  fires under its one owner with no shell pump at all.
- (g) Engine half: after `Stop()`, a due retired timer never
  executes. View half: navigation while the owner is inside a
  2,500 ms busy callback completes without deadlock (2,095 ms —
  it waits out the callback through disposal, the pre-existing
  gate bound), and the new page's owner is live afterwards.
- (h) Idle CPU: with the next timer 60 s out, the owner loop
  performs **0 iterations in 1,200 ms**. No polling regression
  by construction and by measurement.

Harness note (a measurement lesson, recorded like the others):
the first 107b draft asserted the host task ran on a thread
"not the caller's" — it failed while the diagnostics showed
the task DID run on the owner. In this harness the test's own
async continuations migrate across threadpool threads, so
caller-inequality is not a stable predicate; attribution is by
the owner's identity (id + thread name). The mechanism was
right; the assertion was wrong; the diagnostics distinguished
the two.

Deadlock audit — synchronous UI<->document dependencies, with
the prototype's behaviour in each case:

1. `BrowserPageView.Evaluate` (host/debug/tests): blocks the
   caller on the gate until the owner's current batch ends.
   Bounded by the longest callback — the same bound the
   baseline pump always had. The owner never waits on the
   caller, so no cycle.
2. Gated `Paint` / `Relayout`: the UI blocks on the gate while
   the owner executes. This is the owner-only matrix cell's
   paint starvation (below): not a deadlock (the batch ends),
   but an 8 s paint wait. The snapshot path removes it — the
   two prototypes compose, neither replaces the other.
3. Event dispatch (`DispatchClick`, pointer handlers): page
   event handlers still execute synchronously on the UI thread
   under the gate. Input dispatch was explicitly outside the
   Report-4 smallest prototype, so this is unchanged — a long
   event handler still freezes the UI, and it is the named
   boundary of this prototype, not a hidden one. Handlers have
   no API to wait on the owner, so no cycle arises.
4. `QueueTask` posters (fetch completion, history traversal,
   layout-observer ungated fallback): block only to POST (gate
   acquisition), never to execute; the ungated fallback blocks
   a threadpool thread, not the UI. Execution lands on the
   owner. No cycle.
5. Owner -> view bridges (LayoutBridge geometry reads,
   ControlBridge, PageNetworkBridge): the owner thread calls
   view code that takes the engine gate re-entrantly (it
   already holds it) and thread-agnostic view locks; no owner
   path marshals to or waits on the UI thread. PagePublished /
   ContentChanged are raised with BeginInvoke semantics by the
   shell. No UI-affine operation is needed by the owner, so the
   ruling's named deadlock shape (owner waits on UI while UI
   waits on owner) has no instance in this codebase today.
6. Disposal: `PageContext.Dispose` stops the owner (join
   bounded at 2 s) before engine teardown; a longer callback is
   then waited out by the engine's own gate in `Dispose` — the
   pre-existing bound, exercised by gate (g).

Four-configuration matrix (sb-gate2, CPU anchor, gestures at
+300/+2,800/+5,300 ms into the busy window; busy = 8,000 ms
callback; thread ids: UI = tid 2 in every run, owner = tid 12;
paint evidence = `paintSurface enter` lines inside the busy
window — a paint that enters with a changed scroll offset is
rendered content moving; UIA percent moved in ALL cells
including baseline and is, per Report 4, platform ScrollViewer
state, not rendered content, so it is not used as the pixel
column):

| fixture | config | busy executes on | paints inside busy window | recovery (control gestures) |
|---|---|---|---|---|
| gate-timer | baseline | UI tid 2, `RunTasks hold=8006ms` | 0 | 25 / 15 ms |
| gate-timer | snapshot only | UI tid 2, `TryRunTasks hold=8005ms` | 1 (the entering paint, blocked) | 22 / 32 ms |
| gate-timer | owner only | owner tid 12, 8,022 ms owner batch | 0 (gated paint waits out the gate) | 23 / 19 ms |
| gate-timer | both | owner tid 12, 8,022 ms | **43** | 25 / 30 ms |
| gate-fetch | baseline | UI tid 2, hold 8,013 ms | 0 | recovered |
| gate-fetch | owner only | owner tid 12, 8,020 ms | 0 | recovered |
| gate-fetch | both | owner tid 12, 8,018 ms | **42** | recovered |
| gate-mutate | baseline | UI tid 2, hold 8,008 ms | 0 | recovered |
| gate-mutate | owner only | owner tid 12, 8,015 ms | 0 | recovered |
| gate-module | all four | **busy never executed in ANY configuration** | n/a | n/a |

Reading of the matrix, plainly:

- Execution ownership works as designed on the timer, fetch
  and mutation mechanisms: the busy callback (including the
  fetch/mutation promise continuations) runs on the owner
  thread, the UI thread never holds it, ordering and recovery
  are normal in every cell.
- Owner alone does NOT restore rendering during a long
  callback: the gated paint path waits on the same gate the
  owner holds for its batch. Snapshot alone does NOT help
  either (Report 4's result, replicated on the timer fixture):
  execution is still on the UI thread, so there is no thread
  free to paint. **Only the composition (owner + snapshot)
  keeps rendered content moving through a long callback** —
  42–43 paints inside the window against 0–1 in every other
  cell. The two prototypes are complements, not alternatives.
- gate-module is a finding, not a matrix gap: the fixture's
  post-settle dynamic `import()` never visibly engaged in ANY
  configuration, baseline included — no module fetch or
  evaluation lines in any slice, CPU ~1.2–1.9 s in every cell.
  Post-settle dynamic-import evaluation has no driver outside
  the navigation-time settle loop (a pre-existing gap the
  Report-4 inventory's boundary predicts). It is
  configuration-independent, not an owner regression, and is
  carried to the still-open list.

### WS2 (P1) — spatial fragment index prototype: BUILT, targets met

`FragmentBandIndex` (new, Rendering): an immutable vertical
band index (256 px bands) built alongside the committed layout
capture in `RelayoutCore`, same generation, lifetime following
the layout; gated by `NCT_FRAG_INDEX=1` (default OFF) and to
layouts of >= 1,000 fragments (`FragmentIndexMinFragments`).
Bounds replicate the painter's cull test statement for
statement (border box, composed transform mapping, text glyph
growth, shadow-carrying fragments never culled — they and
fragments spanning > 64 bands go to an always-candidate set,
which bounds worst-case duplication). Candidates return in
original paint order, deduplicated; the painter's own cull
still runs per candidate, so the index is a conservative
pre-filter that can only over-include. Construction is a
single O(N) pass (the Report-3 anti-pattern — per-layout
quadratic preparation — is the explicit contrast: index build
is 12 ms against a 1,672 ms layout of the same document).
`FragmentPainter.Paint` takes the index as an optional
parameter; `PaintCore` passes it only when the painted layout
IS the committed layout (reference equality), which covers the
snapshot path with the same code.

Acceptance (Checks section 108, heavy fixture, 52,002
fragments):

- Fragments visited per paint: **466 candidates for a viewport
  band, of 52,002 — a 99.1% reduction** (target >= 90%).
- Exclusive paint duration, same band, median of 5: **2 ms
  indexed vs 17 ms traversal**.
- Index construction: **12 ms** (0.7% of the 1,672 ms layout).
- Memory: 55,862 band entries for 52,002 fragments (1.07x;
  always-set = 2 on this fixture). Worst case is bounded by
  construction at 64 entries per fragment plus the always set.
- Pixel equality vs the traversal painter: **identical at
  three bands (y = 0 / 20,000 / 60,000), full-bitmap compare**.
- Hit testing: untouched by design (it reads the layout
  directly, not the painter's candidate set); section 109's
  hit-test checks pass on the same build.
- Navigation settle / settled scrolling: the index is built
  only under its flag (default OFF — production path
  bit-identical when off) and, when on, adds the measured
  12 ms per heavy layout; no settle or Slashdot measurement
  moved in this pass (not re-benched: the flag-off path is
  unchanged code, and the flag-on cost is the bounded build).

Verdict: the index beats the traversal honestly on every
acceptance measure. No retention machinery was built, per the
ruling — that decision now has its evidence.

### WS3 (P1) — horizontal scrolling slice: BUILT, verified live

The advisor's three bounds are kept separate in code:

- Layout bounds: per-fragment BorderBox/ContentBox (unchanged).
- **Scrollable overflow**: `LayoutResult.ScrollableOverflow`
  (new, engine): the union of every fragment's border box with
  the root box, computed in one O(N) pass at the single
  LayoutResult construction point. Border boxes only — ink
  overflow (shadows, outlines, glyph overhang) exists in no
  fragment and cannot enlarge the scroll range through this
  rect.
- Visual/ink overflow: the painter's cull bounds (unchanged,
  and the WS2 index's bounds), a paint-time concern only.

Shell: layout width stays the CSS viewport width (nothing in
layout changed shape); `MainPage` mirrors the vertical pattern
— `SurfaceHost.WidthRequest` now carries the scrollable
width, `ApplySurfaceWidth` mirrors `ApplySurfaceHeight`, the
surface sticks horizontally via `Surface.TranslationX =
ScrollX`, `OnPaintSurface` translates the canvas by
`-scrollXPx` and builds the visible rect with the X range,
pointer/tap handlers add `ScrollX`, and the conditional
scrollbar rule now reads the overflow rect (fragment-scan
fallback retained for pre-field layouts).

Verification:

- Checks section 109: overflow width 2,408 on an 800 px
  viewport wide page; hit test finds the wide link at its
  document position; the link is absent from the unscrolled
  band and paints at the shifted position after a 1,600 px
  horizontal scroll (pixel-verified); a 700 px box with a
  300 px-offset box-shadow on an 800 px viewport yields
  overflow width 800 — **ink overflow does not enlarge the
  scroll range**.
- Live shell (bench app, wide.html, sb-own discipline):
  `scrollbar visibility Default/Default -> Never/Always
  contentH=160 contentW=2440 viewport=1084x684` — vertical bar
  correctly absent, horizontal bar present exactly when its
  range is nonzero; `host width -1 -> 2440 dips
  reason=content`; a UIA `SetScrollPercent(60, -1)` produced
  `scrolled y=0.0 x=813.6` — 60% of the 1,356 px range,
  applied end-to-end through the shell. Narrow pages log a
  single host-width transition to the viewport width (no
  oscillation between axes observed in any run this pass).
- Full Checks + ParityChecks green (above).

### WS4 (P2) — hsl() correctness: DIAGNOSED, FIXED in the shared parser

Diagnosis, with evidence: the failing layer is CSS parsing,
in the shared implementation — not cascade, not conversion,
not paint translation. `CssColor.Parse`
(`external/nct-layout-engine/csharp/Nct.Layout/Browser/CssValues.cs`)
handled hex, comma-form rgb()/rgba() and a named set, and had
NO hsl/hsla branch: an hsl() value fell to the named-colour
switch and threw `FormatException`; `FragmentPainter`'s colour
lookup catches that and returns null, so hsl-coloured content
painted nothing — exactly the Report-4 symptom, in shorthand
and longhand alike (both go through the same parser).

[Integration: the fix described in this paragraph (engine
`2ae07ae`) was dropped at landing, superseded by Tier-3
slice A's broader CSS Color implementation (`32180c6`) —
see the integration note at the head of this report. The
diagnosis above stands; section 109 was re-gated green
against slice A's parser.]

Fix, in the shared parser (no paint-specific code): an
hsl/hsla branch implementing CSS Color 4 — legacy comma form
and modern space form, slash alpha, alpha as number or
percentage, saturation/lightness required percentages clamped
to [0, 100], hue as a number or deg/grad/rad/turn angle
normalised by wrapping into [0, 360) (negative hues wrap).
Malformed values throw `FormatException`, consistent with
every other colour here, so `TryParse` rejects them.

Regression coverage (Checks section 109): legacy comma,
modern space, legacy + modern alpha, hue wrap past 360 and
below 0, turn units, invalid values rejected (missing %,
non-numeric hue), and pixel verification through the full
pipeline — legacy and modern backgrounds paint their exact
colours, and an hsl() foreground renders red glyphs. The
marked rig fixtures (ct-hsl*.html) exercise the same two
syntaxes through the live shell path; the in-process pixel
checks above are the gate.

### Still open after Report 5

- Owner prototype is a prototype: default OFF, and input
  dispatch (event handlers on the UI thread) is outside it by
  design. Whether it becomes the production path — and whether
  the shell pump retires — is the advisor's / user's call on
  this evidence. Snapshot likewise remains default OFF; the
  matrix shows the two compose, which changes the readiness
  question from "either" to "both, in which order".
- Post-settle dynamic `import()` has no evaluation driver
  outside the navigation-time settle loop (gate-module
  finding, all configurations). Newly visible, pre-existing;
  not scoped by any current workstream.
- Individual layout-cost profiling (exclusive geometry /
  cascade) was not reached in this pass; the memo and
  latest-wins stay closed. Per-layout cost remains the
  binding resize cost.
- WS2 follow-ons by the ruling's order: retained raster
  caching may now be reassessed against the index numbers;
  the index is vertical-only (interface two-dimensional —
  horizontal banding slots into the same shape, and WS3's
  overflow rect gives it the horizontal extent).
- Carried, unchanged: the user's thumb-drag hand test; 150%
  scale / presentation timing (PresentMon still absent); the
  spin incident (no recurrence observed in this pass's ~15
  bench launches; still unresolved, not fixed).
- The Tier 3 animations merge proceeded in parallel on
  integration/next in its own checkout; this pass touched
  none of its files, and Checks section numbers 107–109 here
  will need the same renumbering care at landing time that
  the Report-4 record describes for the slice's own sections.

## Report 6 (2026-12-03, advisor ruling on Report 5 executed: production-hardening)

All work in the integration worktree (browser e969b19 / engine
337ad84 at the start). No commits or pushes in this pass; the
parent lands. Every bench/gate run records its exe path and the
exe + JavaScriptCore.dll SHA-256 (app exe for all Report 6 runs:
69095AE8...DDA3BA7, the post-WS1 build; JavaScriptCore.dll
55FE02DF...57584CF41, unchanged). Benches ran under sb-own.ps1
discipline only. Gate: **Checks 1467 ok / 0 failed** (1425 at
Report 5 + 27 in section 110 + 10 in section 111 + 5 in section
112), ParityChecks exit 0, app build 0 errors.

### WS1 (P0) - Post-settle dynamic import: DIAGNOSED, FIXED, gated

Diagnosis (probe on gate-module-8000.html, NCT_MODULE_TRACE=1):
the timer's import('./busy-8000.js') produced "resolve
specifier=./busy-8000.js referrer= -> (no opinion)" then "fetch
key=./busy-8000.js -> MISS". Two stacked defects:

- D1: classic scripts were evaluated with no source URL
  (EvaluateCore(script, null)), so import() from classic code
  has an empty referrer; the managed resolve callback returns
  "no opinion"; the native shim keeps the raw relative
  specifier as the module key, which no registered source can
  match.
- D2: the engine's module source map is closed - populated only
  by the navigation-time statically-discovered graph
  (SetModuleSources from DiscoverModuleAsync); any runtime
  import outside it MISSes.

The shim's fetch contract is synchronous (module-shim.patch
resolves/rejects the fetch promise inline by calling the host
callback), so a deferred/async driver is impossible without a
native contract change. Report 5's "no evaluation driver"
framing was imprecise; the missing piece was an on-demand
source path plus the referrer. JSC drains its own job queue at
stack unwind (RunMicrotaskCheckpointCore is a deliberate
no-op), so evaluation completes inside the initiating task's
checkpoint once the source exists. No competing module-pumping
thread and no nested settlement loop were needed, and none was
built; the fwcdn programme stays closed (this was a missing
source path, not the circular-dependency defect).

Fix:

- JavaScriptCoreEngine.cs: new ModuleFetchResult record and a
  ModuleSourceProvider property; a page-lifetime
  ondemandModuleSources cache (never cleared by
  SetModuleSources); OnModuleFetch lookup chain = graph map ->
  on-demand cache -> provider. The provider is invoked under
  the engine gate on the evaluating thread; on success the
  source registers under its final (post-redirect) key, with
  the requested key aliased to it. New public
  Evaluate(string, string? sourceUrl) overload (the old
  signature forwards with null).
- BrowserPageView.cs: EnsureEngine installs the provider; it
  runs the same checked CORS-mode transport as discovery
  (FetchModuleAsync) synchronously on the evaluating thread
  and returns null on any failure (non-2xx, non-JavaScript
  MIME, transport error), which rejects the import.
  ExecuteSource now passes a source URL (an external classic
  script's own absolute URL; the page URL for inline code).

Design note: in owner mode the evaluating thread is the owner;
otherwise it is the pump thread - in non-owner mode a slow
module fetch therefore stalls that pump for the fetch
duration. That cost is recorded in the code, not hidden.

Verification: app probe after the fix - resolve carries
referrer=http://127.0.0.1:8079/gate-module-8000.html, the fetch
is served "on-demand 262 chars", the second loader fetch is
served from the cache, the module evaluates. Checks section
110 (27 checks, both configurations): a timer-initiated import
of an undiscovered module settles with its transitive
dependency; an already-loaded module keeps namespace identity,
is evaluated once and never refetched (fetcher counts
asserted); concurrent imports share one fetch/evaluation;
top-level await progresses; 404, evaluation and parse failures
each reject; microtask order undisturbed; a click-handler-
initiated import settles; navigation during a slow import
completes (906 ms owner-on / 9 ms owner-off) with the new page
fully alive and no retired continuation landing. Section 70's
"ghost" module case now exercises a real on-demand 404 (its
assertion is unchanged; the comment records the mechanism).
Residual divergences, recorded: a module record first created
by a dynamic import is keyed by the requested URL, so redirect
identity differs from a graph-loaded module (aliases govern
later imports); data:/blob: module URLs remain unsupported
(they reject, as before).

### WS2 (P0) - Input-dispatch audit: MEASURED (no redesign)

Method note: the rig's foreground belonged to the user's own
window for parts of this pass (SetForegroundWindow is denied
to the bench; WindowFromPoint at the target point returned the
user's window), so NO OS input was injected at any point.
Stimuli went through the debug server, whose endpoints marshal
onto the app's UI thread and call the same view methods the
shell's real handlers call (DispatchClick, InsertText, SendKey,
Evaluate); UIA SetScrollPercent (an accessibility call, not
input injection) covered the native-scroll corollary. Only the
OS delivery link (message queue -> tap handler) is unmeasured;
the dispatch code measured is the shell's own. Fixture:
input-audit.html (8 s busy listeners of each kind; the fixture
was rebuilt with static bands after the script-created bands
exposed the cascade gap recorded below). Three runs (owner on
x2, owner off x1) agree within noise; numbers below are the
final owner-on run with the owner-off run in brackets.

Measured map:

- Click: DispatchClick runs synchronously on the UI thread
  under the engine gate. Issued 0.7 s into an 8 s owner-busy
  timer callback, the click round trip was 14,907 ms
  [14,855]: ~6.5 s waiting for the gate, then the handler's own
  8 s on the UI thread. With owner off the decomposition is
  the same numbers by a different mechanism (the timer busy
  runs on the UI thread, so the dispatch queues behind it).
- /eval probe (UI-marshalled, then gate): 7,474 ms [7,407]
  during the owner busy - the UI thread blocks acquiring the
  gate while the owner holds it. Chrome that initiates a gated
  call inherits this wait.
- Navigation acknowledgement: issued 2.3 s into the click
  handler's UI-thread busy, ack took 5,612 ms [5,643] -
  approximately the handler remainder; completion followed
  ~0.2-0.3 s after the ack. Issued during owner-only activity
  (WS6 run 2), ack was 34 ms: the ack is immediate unless the
  UI thread itself is busy or gate-blocked.
- Windows' own verdict: 15 hung-window samples (~3 s at the
  sampler's cadence) in the owner-on run.
- Focus/keyboard semantics (verified, both configs): click
  focuses the input (activeElement); typing through the
  control host inserts text and fires exactly one input event
  per insertion; Backspace edits (hello -> hell); the keydown
  listener count stayed 0 throughout - there is no keydown/
  keyup JS dispatch anywhere; keys route to the control host
  only.
- Wheel: no wheel event implementation exists in the shell,
  view or bindings. Native MAUI scrolling works (UIA jump
  0 -> 50% verified), the wheel listener count stayed 0, and
  preventDefault on wheel is impossible today - a page cannot
  cancel scrolling. Platform gap, not a dispatch-path issue.
- Pointermove/mousemove: the pointer handler updates
  hover/selection state only and dispatches no JS; the
  pointermove listener count stayed 0 through the run.
  Platform gap.
- Control/lifecycle events (input/change/submit/...):
  synchronous DispatchControlEvent under the gate, on
  whichever thread drives the host action - the same class as
  click.

Dispositions (proposals; WS2 was measure-only):

- Click + control-event dispatch: the one remaining measured
  UI-thread JS path. LEAVE for now, with the reason recorded:
  moving dispatch to the owner does not shorten the page's own
  busy time; it unfreezes chrome and the navigation ack
  (measured value: ack 5,612 ms -> ~34 ms) at the price of
  event-ordering semantics against paints/selection that need
  their own design pass. Proposed as the next slice for the
  advisor's/user's decision, not built here.
- Gate-blocked UI thread during owner activity: inherent to
  the shared-engine lock; snapshot paint is the mitigation for
  visuals. No change proposed.
- Wheel / keyboard / pointermove JS events: platform gaps,
  independent of the dispatch question; wheel's missing
  preventDefault is the semantically load-bearing one.
  Feature decisions, not hardening fixes.

Incidental finding (platform, outside this programme's scope,
recorded for the owning programme): class-selector styles do
not reach elements created from script - by className,
setAttribute('class') or classList (all three probed; boxes
lay out at height 0 where a static twin gets its class
height). ID-selector styles on static elements work. This is
a cascade-invalidation gap on DOM mutation; it also means
script-built fixtures must use static markup or inline styles.

Incidental tooling note: the debug server's /text endpoint
takes the text as the POST body (the bench's first phase-A
run sent it as a query value and inserted nothing while still
firing the input event - a bench defect, found and fixed;
the endpoint itself is correct).

### WS3 (P0) - Full matrix, pixel endpoint: COMPLETE

Paint-entry matrix (sb-gate2's evidence shape, gathered with
UIA scroll provocations instead of OS wheel input for the
reason in WS2; counts are paint entries strictly inside the
busy window's interior [start+1 s, start+7 s] from timestamped
log lines, so queued paints landing after the busy cannot
inflate a cell). All 16 cells (4 fixtures x 4 configurations)
ran clean; the pattern is identical across timer, fetch,
mutate and module fixtures:

| config  | paint entries in busy | snapshot paints in busy |
|---------|-----------------------|-------------------------|
| base    | 0                     | 0                       |
| snap    | 0                     | 0                       |
| owner   | 0                     | 0                       |
| both    | 2                     | 4                       |

The module fixture's busy now executes in every configuration
(the WS1 fix; its log shows the on-demand fetch with the page
referrer). Snapshot-only paints nothing during the busy
because the settled callback occupies the UI thread;
owner-only paints nothing because paint dispatch waits for
the gate; only the two together paint.

Rendered-content endpoint (sb-r4-visual2.ps1; the visual
method, sanity-gated - one timer-both attempt voided on an
insane baseline and was rerun), decisive cells:

| fixture | config | first pixel movement | UIA ack | presented updates during the 10 s busy |
|---------|--------|----------------------|---------|----------------------------------------|
| timer   | base   | 9,045 ms             | 8,821 ms (the accessibility call itself waits out the busy) | 0 - one update, after the busy |
| timer   | both   | 209 ms               | 6 ms    | the scroll presented at +209 ms |
| fetch   | base   | 9,283 ms             | 9,090 ms | 0 - one update, after the busy |
| fetch   | both   | 199 ms               | 1 ms    | the scroll presented at +199 ms |

Final scroll position converges to the requested 50% in every
cell (base reads back 49.88%, both exactly 50%). On the
advisor's 43-entries question: entries are provocations
answered; what was PRESENTED is now established - in the both
configuration the scrolled frame reaches the screen ~0.2 s
after the input, mid-busy; in every other configuration
nothing is presented until the busy ends. (A discrete jump
has exactly one new frame to present; the longest
visual-update gap equals the first-movement latency in these
cells.) Snap-only and owner-only pixel cells were not run:
their interior paint-entry counts are 0, and Report 4's
endpoint runs already established snap-only presentation
behaviour.

### WS4 (P1) - Spatial index extended acceptance: PASSED

App-level runs (NCT_FRAG_INDEX, NCT_PAINT_TRACE; visited =
fragments the painter walked per paint):

| fixture | index | visited | drawn | build | entries | always |
|---------|-------|---------|-------|-------|---------|--------|
| long-text (156,006) | off | 156,006 | ~330 | - | - | - |
| long-text | on | 368-494 | identical | 22-26 ms | 168,990 (1.08x) | 2 |
| long-text + snapshot | on | 368-494 | identical | 20-26 ms | 168,990 | 2 |
| many-fragments (73,206) | off | 73,206 | 208 | - | - | - |
| many-fragments | on | 319 | 208 | 17-22 ms | 79,668 (1.09x) | 2 |
| shadow-heavy (30,002; 10,000 shadowed divs) | off | 30,002 | 10,042 | - | - | - |
| shadow-heavy | on | 10,060 | 10,042 | 9-13 ms | 31,564 | 10,002 |
| Slashdot captured (5,959) | off | 5,959 | 410 | - | - | - |
| Slashdot captured | on | 463 | 410 | 2-3 ms | 6,523 | 1 |
| Slashdot live (5,693) | on | 641 | 438 | 0-3 ms | 6,282 | 1 |

- Benefit: 99.7% visited reduction on long-text, 99.6% on
  many-fragments, 92% on captured Slashdot; drawn counts are
  identical with and without the index in every cell.
- Snapshot + index compose: the snapshot paints walk the same
  indexed candidate counts (the snapshot paints from the same
  committed state the index was built on).
- Shadow-heavy worst case, measured: the always set is 10,002
  (10,000 shadow carriers + the root chain) and visited is
  10,060 - the benefit collapses to ~3x from ~300x, exactly
  the always-set bound the design predicts. Pages dense with
  box-shadow are the index's weak case; the number is now on
  record.
- Threshold: an 882-fragment document builds NO index (no
  band-index log line; visited = 882); a 1,122-fragment
  document builds one (visited 466). The 1,000-fragment gate
  behaves as designed.
- Mutation: after an innerHTML append grew the document
  1,604 -> 3,204 fragments, the index was rebuilt for the new
  layout (entries 1,832 -> 3,523) and the next paint visited
  191 - generation replacement is correct (the band-index
  gen= label is the navigation generation; replacement happens
  within it).
- Live Slashdot rebuilt the index across a dozen layout
  generations as content streamed in, 0-3 ms each; no
  regression observed.
- Memory (process private bytes after settle, index off ->
  on): long-text 289.4 -> 295.4 MB (+6.0), many-fragments
  349.3 -> 355.3 MB (+6.0), shadow-heavy 222.0 -> 230.7 MB
  (+8.7), Slashdot captured 180.8 -> 181.4 MB (+0.6). The
  deltas are the same order as process noise between
  launches; the index structures themselves are ~1-5 MB by
  entry count (169k entries worst case).
- Pixel equivalence beyond section 108's bands: Checks
  section 111 (all passing) - shadow-only band, clipped
  child, transformed element, diagonal (x+y) cull rect,
  inside the spanning element; candidates are provably
  vertical-only (a horizontal cull shift changes no
  candidates; the painter culls horizontally per candidate).
  The app-level wide-tall cell (602 fragments) is below the
  index threshold, so diagonal candidate behaviour rests on
  section 111, recorded as such.
- Surface-rewrite/presentation cost with the indexed painter
  (long-text, steady-state surface paints): 15-20 ms -> 5-8 ms
  per paint. The residual is drawing the ~330 visible
  fragments themselves. Per the ruling, the retained-raster
  question stays closed: no clear residual cost remains for
  it to attack. The number is reported either way, as
  instructed.

The index is the first activation candidate and this pass
found no blocker: benefit proven at every scale tested,
correctness pixel-gated, build cost 0-26 ms, retained cost a
few MB.

### WS5 (P1) - Horizontal extended correctness: COVERED, 3 divergences recorded

Checks section 112 (all passing): both axes overflow
together (w >= 2400, h >= 2500 on an 800x600 viewport); the
link paints at a combined (1600, 2400) scroll offset
(pixel-verified) and hit-tests at the combined document
position; removing the wide element shrinks the horizontal
range to the next-widest content (2,000 <= w < 2,400); at a
2,600 px viewport the 2,400 px content no longer overflows.
Navigation reset verified live: scrolled to (50%, 50%) on
wide-tall, navigate away and back - both offsets read 0.

Divergences of the border-box union from CSS scrollable
overflow, measured in section 112 (printed, not asserted -
explicit open items, no scope expansion):

- D1 transformed extent: a 400 px element translated
  +2,000 px reports overflow width 800 (the viewport floor);
  its painted content reaches 2,400 and is NOT reachable by
  scrolling.
- D2 clipped descendants: a 2,000 px child inside a 300 px
  overflow:hidden parent reports root overflow width 2,008 -
  clipped content inflates the root scroll range.
- D3 root overflow restrictions: html{overflow-x:hidden}
  with 2,400 px content still reports 2,408 - the root
  restriction is not respected by the range computation.

Display scaling (150%): NOT RUN. Changing the rig's display
scale mid-session would disrupt the user's desktop; per the
brief this is recorded as not-run with that reason. Extent/
paint/pointer conversion at 150% remains unverified.

### WS6 (P1) - Lifecycle stress + feature-disable: PASSED, one defect found

- Navigation cycles under owner+snapshot: 6 cycles (tall,
  gate-timer-3000, short, wide, Slashdot captured, short) -
  all completed, acks 1-235 ms, every new page eval-live.
  Process threads 62 -> 75 across the run (the step is at the
  Slashdot cycle - image/network threads; no per-cycle
  growth).
- Navigation during owner activity (extends section 107g to
  the app shell): issued mid-busy on gate-timer-8000 - ack
  34 ms, navigation completed, new page eval-live.
- Queued host completion across navigation: navigate away
  mid-fetch on gate-fetch-8000 - ack 36 ms, completed, new
  page live, no exceptions.
- Shutdown with pending work: stop issued against a settled
  page with the owner armed and a timer pending - clean exit
  in 436 ms. (A literal mid-callback shutdown was not
  captured; the stop landed before the 8 s callback started.
  Recorded as a partial.)
- Feature-disable: a subsequent flags-off launch of the same
  exe shows zero [owner] log lines, zero snapshot paint
  lines, settles and evaluates normally, 60 threads (vs
  62-75 flags-on) - no active owner and no stale snapshot
  generation are observable after disable.
- DEFECT FOUND by the cycles run (gen=6, the Slashdot
  navigation): two relayouts ran concurrently (tid 2 and
  tid 12) and one threw InvalidOperationException -
  "Operations that change non-concurrent collections must
  have exclusive access. A concurrent update was performed
  on this collection and corrupted its state." The paint
  caught it, the app recovered, and every subsequent cycle
  and run was clean; it did not recur in runs 2-5. This is a
  real relayout-concurrency defect on the snapshot+owner
  surface and is a default-on blocker until diagnosed; it is
  recorded here as an open item, not fixed in this pass
  (diagnosis is its own slice).
- Layout-cost decomposition (the if-time item; from the WS4
  runs' logs): Slashdot captured - cascade (styles stage)
  186 ms, full relayout 647-970 ms, transform compose
  4-12 ms. Many-fragments - cascade 35 ms, relayout
  5,334 ms. The binding cost is the relayout core (boxes +
  geometry), not the cascade and not composition. Memo and
  latest-wins were not revisited (closed).

### Still open after Report 6

- Relayout-concurrency defect (WS6): concurrent relayout
  under owner+snapshot can corrupt a shared non-concurrent
  collection. Diagnose before any default-on decision.
- Default-on for owner + snapshot remains unauthorised; the
  evidence now says "both" is the only configuration that
  presents during a busy callback, and the defect above is
  the standing blocker.
- Input dispatch stays on the UI thread (WS2 disposition):
  the proposed owner-queue dispatch slice awaits a decision.
  Wheel/keyboard/pointermove JS events remain platform gaps.
- Horizontal divergences D1-D3 (WS5) recorded with numbers;
  150% display-scale verification still not run (session
  disruption).
- Class selectors do not style script-created elements
  (incidental finding, WS2) - for the owning programme.
- Carried, unchanged: the user's thumb-drag hand test; the
  spin incident (no recurrence in this pass's ~40 bench
  launches; still unresolved); PresentMon still absent from
  the rig, so presentation timing rests on the visual
  method; redirect identity for a first dynamic import and
  data:/blob: module URLs (WS1 residuals).
- Checks sections 110-112 are new in this pass and will need
  the same landing care as 107-109 (the Tier 3 merge on
  integration/next has its own sections; numbering must be
  reconciled at landing, as the Report-5 record describes).


## Report 7 (2026-12-03, advisor ruling on Report 6 executed: the concurrency defect, owner-queue input, horizontal corrections, decomposition, lifecycle + attribution)

All work in the integration worktree (browser e3b0051 / engine
337ad84 at the start). No commits or pushes in this pass; the
parent lands. Every bench/gate run records its exe path and the
exe + JavaScriptCore.dll SHA-256 (app exe for all Report 7 runs:
581BFAB1...EE124405 - the apphost stub, which does not embed IL
and so does not change across this pass's builds;
JavaScriptCore.dll 55FE02DF...57584CF41, unchanged). Benches ran
under sb-own.ps1 discipline only. Final gate: **Checks 1529 ok /
0 failed** (1467 at Report 6 + 30 in new section 113 + 27 in new
section 114 + 5 new assertions in section 112), **Checks with
NCT_FRAG_INDEX=1: 1529 ok / 0 failed** (the index evidence pack,
WS1), ParityChecks exit 0, app build 0 errors.

### WS1 (P0) - Concurrent relayout: ROOT-CAUSED, CORRECTED, regression-gated

The Report 6 defect: during the lifecycle navigation cycles
under owner+snapshot, two relayouts ran concurrently (UI thread +
a second thread) and one threw InvalidOperationException -
"Operations that change non-concurrent collections must have
exclusive access" - from concurrent mutation of a non-concurrent
collection; the paint caught it and the app recovered.

The collection: `PageContext.Controls`, a plain
Dictionary<string, ControlState> per context, structurally
written only by GetOrCreateControlState (reached from box
generation's control-metrics callback, i.e. DURING layout). The
rig's debug log holds the same exception signature recurring
across months (10:44, 11:42, 13:18, 15:29, 15:38, 21:59, 23:40)
with stacks Dictionary.set_Item / TryGetValue <-
GetOrCreateControlState <- GetControlMetrics <-
BoxGeneration.Generate <- Relayout <- Paint; at 15:29 the paired
lines 28 ms apart ("[script] script run after publication
failed" + "[paint] InvalidOperationException") are the two
threads of one event. The defect predates owner+snapshot.

The mechanism, evidence-discriminated (the hypotheses the ruling
named, each settled): layout had NO serializer of its own.
Relayout borrowed the JS engine's gate, resolved from the view's
mutable `current` at entry, while RelayoutCore independently
re-resolved `current`. (a) The gate itself is NOT defective -
where taken, it serializes. (b) Gate-bypassing callers EXIST:
between Publish(context) and engine creation the current context
has no engine (its JsEngine is null until the script stage's
EnsureEngine, which runs AFTER the pipeline's pre-script layout
checkpoint), so Relayout, Paint and TryPaintRelayout all ran the
layout with no lock at all - and TryPaintRelayout's no-engine
branch did so explicitly ("ungated"). For SCRIPTLESS pages no
engine is ever created: the window is permanent. Slashdot has
form controls (the dictionary gets populated); the lifecycle
cycle's other pages mostly do not - consistent with the defect
appearing on the Slashdot cycle. (c) A gate/context mismatch
(TOCTOU) was also live: a caller resolving the gate from context
A could enter the operation after Publish swapped current to B,
laying out B under A's gate or none. (d) Lock scope was
incomplete in a second way: publication was INCREMENTAL -
RelayoutCore assigned context.Styles before geometry,
context.Layout mid-operation, the revision record after, and
the committed fields one by one; a throw during child-frame
layout or the committed capture left a partially published
layout in place, and gate-free snapshot paints read the
committed fields one by one (torn generations possible). (e)
Cross-context shared state: ONE further instance - the
view-level committedControlPaint cache, written by gated paints
and read by gate-free snapshot paints with no lock. Committed
derivations did not alias live mutable layout state (separate
objects), but were read field-by-field, which is the same
exposure one level up.

The correction (at the source; no concurrent-collection
substitution, no exception suppression): every PageContext now
owns a LayoutGate, created with the context and never replaced.
Lock order is engine gate outer, LayoutGate inner, everywhere.
Relayout captures the context ONCE and runs the operation under
both gates; RelayoutCore takes the context as a parameter,
computes EVERYTHING into locals (cascade, styles, boxes,
geometry, child frames from the local layout, the committed
derivations from the same locals) and publishes at ONE point:
styles, layout, the revision record, the interaction snapshot,
and the committed state - the six committed fields replaced by
ONE immutable CommittedState bundle swapped with a single
reference assignment, which gate-free paints now read by taking
the bundle reference once. A failure anywhere before the
publication point publishes NOTHING (the previous state stays,
and the stale revision record makes the next caller retry).
TryPaintRelayout tries LayoutGate(0) in both branches; a layout
in progress makes the paint fall back to the committed snapshot
instead of running a second, unserialized layout (the behaviour
change is deliberate and recorded here). GetOrCreateControlState
and GetControls take the LayoutGate, so the dictionary's
structural mutation and enumeration have one owner discipline;
committedControlPaint takes its own small gate. The tail
notification rule is made explicit: a layout that does not hold
the engine gate never blocks on it (the ungated post), which is
what keeps the lock order acyclic. Test seams: two layout hooks
(entered / publishing) plus per-context concurrency counters
(ActiveLayouts / MaxConcurrentLayouts).

The deterministic regression (new section 113, 30 checks): a
scriptless controls fixture (240 checkbox+text pairs, 722
fragments - no engine ever, the permanent pre-engine window).
Phase 1 forces the original overlap by construction: the first
layout is held open at the entered hook while a second relayout
is attempted from another thread. PRE-FIX RUN: the section
failed deterministically at that assertion - "while the first
layout is held, a second layout of the same context cannot
enter (entered=2)" - with 1469 ok lines (1467 baseline + the
section's first two checks). This is the failure class,
reproduced on demand, not by timing luck. POST-FIX: the second
layout cannot enter (entered stays 1), MaxConcurrentLayouts ==
1, no exceptions, cache-hit identity proves the second layout
published last and intact. Phase 2: publication atomicity - a
layout held at the publishing hook leaves the previous committed
bundle fully in place; on release, layout and bundle publish
together. Phase 3: the overlap + a bounded stress (4 relayout
threads x 25 + a concurrent paint thread x 25) across all four
flag combinations (owner off/off, snapshot on, owner on, both
on): zero exceptions, max concurrency 1 in every cell, and a
post-stress DOM mutation is laid out (no lost invalidation).
Phase 4: the correction does not reintroduce gate-blocked
presentation - a snapshot paint during a held layout presents
the committed state in 1 ms and starts no layout of its own.

INDEX INDEPENDENCE (verdict + evidence pack): the mechanism
requires NO owner or snapshot participation - it predates both
flags and the pre-engine window is configuration-independent -
so the index-only configuration (owner off, snapshot off, index
on) CAN encounter the same unsafe layout ownership, through the
baseline mechanism. The index itself is not a participant: it
is built inside the layout's committed capture, is immutable
after FragmentBandIndex.Build, adds no relayout caller and no
shared mutable state. The correction is unconditional (not
flag-gated), so after the fix the deterministic regression
cannot trigger in ANY configuration. Evidence pack for the
advisor's activation decision: (1) this mechanism analysis;
(2) full Checks with NCT_FRAG_INDEX=1 - 1529 ok / 0 failed,
identical count to the default configuration, section 113
included; (3) section 111 index pixel equivalence and section
108 within that run; (4) ParityChecks exit 0 and app build 0
errors on the same tree. The index default is NOT flipped in
this pass; activation remains the separate approved step.

### WS2 (P0) - Owner-queue input dispatch: PROTOTYPE BUILT, acceptance measured

Design: native UI enqueues document input; the document's
execution owner processes it. The engine gains RunOwnedHostWork
(runs host work on the claimed owner thread under the gate;
throws from any other thread - input processed anywhere else
would be the Report 6 defect in a new costume). JsExecutionOwner
gains a host-work queue: PostHostWork never waits and never
executes; the loop drains queued items BEFORE each task batch,
one item per engine stack, so promise checkpoints drain between
items exactly as between tasks; an exit drain runs remaining
items through the gate as the loop ends so retired-document
input is discarded deterministically by the item itself. The
view gains OwnerInputEnabled (NCT_OWNER_INPUT=1, effective only
with the owner pump and a claimed owner): DispatchClick captures
the context and posts (context, coordinates, timestamp) and
returns immediately; ProcessQueuedClick runs on the owner -
discards by identity when the context is retired or no longer
current, otherwise runs the existing dispatch core (target
resolution, control activation, listener dispatch), decides the
link default action AFTER the handlers (raising
LinkNavigationRequested), then raises QueuedInputProcessed for
the shell's marshalled focus follow-up. The shell's tap handler
decides NOTHING synchronously for a queued click (no navigation
from pre-dispatch state - including a link the page would have
prevented); the debug server's /click answers {ok, queued:true}
and leaves the follow-up to the view event. Prototype boundary,
recorded: the file-picker follow-up is not marshalled in this
slice; queued input covers clicks (pointer move, wheel and keys
keep their existing paths - see the transfer below).

Acceptance (new section 114, 27 checks): engine level - posted
host work executes on the owner thread (item thread == owner
thread != poster), and RunOwnedHostWork from a non-owner thread
throws. View level - the UI acknowledgement is the post (0 ms);
the checkbox sequence lands in browser order on the owner
(cb-click checked=true, cb-promise, cb-input, cb-change - the
promise reaction drains after the click dispatch, before the
activation events and before the next queued item's handler:
checkpoint semantics preserved); an unprevented link click
raises the navigation event with the resolved target, a
prevented one raises nothing; focus + the Report 6 typing
semantics survive the queued path (click focuses, InsertText
fires exactly one input event, Backspace edits). The Report 6
long-click experiment in miniature: a click posted into a
2,500 ms owner-busy callback acknowledges in 0 ms (Report 6's
synchronous path waited ~6,500 ms for the gate alone, 14,907 ms
end-to-end) and completes after 2,115 ms - the two latencies
are separate, and the page's work was neither pre-empted nor
duplicated. Retired-document input queued behind a busy
callback is discarded on navigation, and the new document is
live. Live-app confirmation: WS5 runs 1-3 below ran with
owner-input on; run 5 proves flags-off restores the synchronous
/click response shape.

### WS3 (P1) - Horizontal overflow corrections: the three divergences, corrected and asserted

Section 112's printed measurements are assertions now (5 new
checks). D1 transformed content: the engine's overflow
derivation (new Engine.ComputeScrollableOverflow) contributes
each fragment's border box under its box's composed transform -
a port of the paint-time transform composition onto the box
tree (same function set, origin rules and whole-value
invalidation; double precision instead of Skia floats) -
translateX(2000px) content now reports overflow width 2408
(the transformed extent 2400 + the body's 8 px margin), i.e.
scroll-reachable. D2 clipped descendants: overflow trapped by
an applicable clipping ancestor (overflow hidden/clip/scroll/
auto, per axis) clamps at the ancestor's padding box - the
2,000 px child of the 300 px overflow:hidden parent now leaves
no horizontal range at an 800 viewport (pre-correction: 2008),
and at a 250 viewport the range ends at the parent's extent
(308, asserted in (300, 400)). D3 root overflow-x:hidden: the
root's effective overflow (its own, or the body's propagated
when the root's is visible) clamps the USER range per axis to
the viewport strip - ScrollableOverflow width 800 - while the
new UnrestrictedScrollableOverflow keeps the full extent
(2400+) for programmatic scrolling, proven at the view level by
a programmatic paint at offset 1600 presenting the wide bar.
The ink-vs-scrollable distinction is untouched (border boxes
only, as before). Recorded approximations and caveats: a
clipping ancestor that is itself transformed clips at its
transformed AABB (exact when untransformed, the common case);
the root box contributes untransformed; the shell sizes the
ScrollViewer host from ScrollableOverflow (the user range), so
native-extent programmatic scrolling under root-hidden is
bounded by the host extent - the view-level offset/paint path
is unclamped, as proven; anything beyond these three
divergences remains open (no general overflow implementation
was built). Cost of the corrected pass, from WS4's profiling:
16.7 ms cold / 6.1 ms warm on Slashdot (5,959 fragments),
68 ms on many-fragments (73,206 fragments). ParityChecks exit
0 (the TS engine has no ScrollableOverflow field; the change is
C#-only).

### WS4 (P1) - Relayout-core decomposition: PROFILED (no optimisation built)

Method: NCT_LAYOUT_PROFILE=1 instrumentation (engine-side
ProfileRun: LayoutBox SELF time per box kind via a frame stack,
top-level intrinsic and positioned timing with call counts, a
measurer decorator counting calls / distinct (text, size, face)
triples / time at the host measurer, per-box LayoutBox visit
counts, overflow-pass timing; view-side child-frame and
committed-preparation segments). One report per layout, logged
under [layout]. Fixtures: the captured Slashdot page and
many-fragments, served locally; the app's own phase line gives
cascade / boxes / geometry. Overlaps are stated, not hidden:
measurement time is inside the formatting and intrinsic
figures; positioned time is inside formatting self time.

Slashdot captured (5,959 fragments, 636 boxes, 1,175 elements):
- Layout A (1024 wide, the pre-script checkpoint): total
  1,129 ms = cascade 541 (match 468, element loop 66, offer 25,
  resolve 13; 3,383 rules, 2,979 distinct selectors, 417 memo
  hits) + boxes 74 + geometry 514.
- Geometry 514: formatting self - block 367.4, inline 102.6,
  table 23.5, flex 0, grid 0 (sum 493.5; remainder ~20 is
  line-layout glue outside LayoutBox frames). Intrinsic
  top-level 24.9 (264 calls; 251 min-content + 251 max-content
  calls in total). Positioned top-level 64.2 (193 calls).
  Text measurement 229.9 - 17,696 calls reducing to 4,547
  distinct triples (3.9 asks per distinct measurement), timed
  at the host measurer including its cache. Overflow
  derivation 16.7. Committed preparation 12; child frames 0;
  publication is the assignment block (negligible by
  construction).
- Layout B (1084 wide, post-resize): total 764 = cascade 422 +
  boxes 13 + geometry 329 (block 252.4, inline 59.0, table
  11.1; intrinsic 19.8; positioned 34.2; measurement 179.5 with
  the IDENTICAL 17,696 calls / 4,547 distinct; overflow 6.1;
  committed preparation 4).
- (Report 6's Slashdot figures - cascade 186, relayout
  647-970 - were the live site; these are the captured fixture
  in this pass's harness. Same shape: cascade and the geometry
  core are the two masses.)

many-fragments (73,206 fragments, 36,603 boxes, 36,607
elements, 105 rules / 87 selectors):
- Total 4,461 ms = cascade 763 (element loop 548, offer 314,
  resolve 179 - with 36,607 elements against 105 rules this
  fixture's cascade is element-count-bound, the opposite of
  Slashdot's selector-bound cascade) + boxes 198 + geometry
  3,499.
- Geometry 3,499: formatting self - inline 2,674.1, block 750.8
  (sum 3,424.9; remainder ~74). Intrinsic top-level 909.0 -
  54,000 top-level calls (27,000 min-content + 27,000
  max-content: both contents computed, per box, afresh).
  Positioned ~0 (1 call). Text measurement 1,540.5 - 245,114
  calls reducing to 10,318 distinct triples (23.8 asks per
  distinct measurement): the single largest identified
  component, ~44% of geometry. Overflow derivation 68.0.
  Committed preparation 40; child frames 0.

Repeated calculations WITHIN a single layout (the question
posed): box layout itself repeats NOTHING - on both fixtures
every box is laid out exactly once per layout (LayoutBox calls
== distinct boxes; max visits 1). The repetition lives one
level down: (1) measurement asks repeat 3.9x / 23.8x over the
distinct triples - the host cache absorbs the shaping cost, but
the ask (and its key) is paid per call, inside inline
formatting above all; (2) intrinsic sizing recomputes both
content widths per consumer with no within-layout memo
(54,000 top-level computations for 36,603 boxes on
many-fragments). Across layouts, a resize re-runs everything
identically (the same 17,696 asks) - no cross-layout memo
survives; that is context, not within-layout repetition. No
optimisation was built on this, and no cascade-cache experiment
was run (not authorised; the closed items stay closed).

### WS5 (P1) - Lifecycle retest + latency attribution

Lifecycle (owner+snapshot+owner-input unless noted; debug
endpoint driven, sb-own discipline): navigation cycles
(tall, gate-timer-3000, short, wide, slashdot-captured, short)
6/6 completed, ack 1-245 ms, eval live on every page, ZERO
exception lines and ZERO concurrent-collection hits in the
slice (the WS1 defect's signature absent under the same cycle
shape that produced it in Report 6); navigation during an
owner-busy window ack 36 ms and completed; a fetch in flight
across navigation ack 38 ms, completed, no exceptions.
Shutdown DURING an actual busy callback (the Report 6
partial): gate-timer-8000, settled at launch+2,110 ms, the
busy window spanning ~launch+2.5 s to ~launch+10.5 s; a
graceful close issued at launch+5,167 ms - provably inside -
exited in 238 ms with exit code 0, ~5 s before the callback
would have completed (the owner never logged the batch's
completion). A first attempt whose close landed after the
window (launch+40 s) also exited gracefully (437 ms, code 0)
and stands as the after-window control. Feature-disable
verification (fresh process, all flags off): eval live, /click
returns the synchronous response shape (defaultPrevented /
followedLink, no queued marker), zero owner lines, zero
snapshot-paint lines, navigation settled - the prototypes are
fully inert when their flags are off.

FINDING (transfer-ordering gap; not introduced by this pass,
priced for the default-on decision): in the cycles run, only 1
of 7 published contexts shows "ownership transfer requested" /
"settled ownership claimed" (7 published, 6 owners started).
The owner is created inside EnsureEngine under a
ReferenceEquals(current, context) guard, and SettleOwnership
runs at the end of the navigation pipeline; when a context's
engine and owner are first created AFTER its pipeline's
SettleOwnership call - routine under rapid navigation, where
the next navigation supersedes and the engine is created by a
later probe - the transfer is never replayed, the owner never
claims, and settled work falls back to the pre-owner pump.
Pages function (no exceptions; eval and timers live), but the
settled-owner guarantee - and with it queued input, which
engages only on a claimed owner - silently does not hold for
those contexts. Recommended correction (not built): replay the
transfer when an owner is created for an already-settled
context, or have SettleOwnership ensure the owner exists.

Latency attribution (owner+snapshot+index+owner-input,
visual-bands fixture, a scroll input issued ~1.5 s into the
fixture's 10 s owner-busy callback - regime proven from the
log: the owner thread is silent from 19:46:58.861 through the
input at 19:47:00.4): UIA acknowledgement (SetScrollPercent
return) 14 ms; input receipt -> offset change 17 ms observed
(the log's [wheel] scrolled line at 19:47:00.512); offset
change -> paint entry 3 ms (.512 -> .515); snapshot
acquisition ~2 ms (.515 -> .517: the committed bundle, read
with the owner busy - no gate wait; WS1's invariant in
production shape); indexed paint ~3 ms (.517 -> .520; visited
242, drawn 26 - a small fixture; large-page indexed surface
paints measured 5-8 ms in Report 6); paint completion ->
first changed capture <= 32 ms (presentation + sampling).
First pixel: 53 ms total, at a 22 ms median capture cadence
(sampling uncertainty +/-22 ms). Against Report 6's 199-209 ms
for the both-configuration: that endpoint sampled at ~200 ms
cadence, so its figure was dominated by sampling granularity;
the delta is primarily the endpoint, secondarily configuration
(the index is on here). The remaining ~200 ms question is
answered: there is no hidden ~150 ms pipeline stage - the
pipeline's own share (receipt -> paint complete) is ~25-40 ms,
and the rest was the measuring instrument.

### Transfers (recorded in this pass, not built)

- KeyboardEvent / WheelEvent / PointerEvent machinery is
  assigned to the DOM events / platform programme, with a
  shared execution-owner integration contract: page-visible
  input events are document work and, in owner mode, must be
  dispatched by the document's execution owner through the WS2
  lane (engine RunOwnedHostWork + owner PostHostWork), never
  synchronously on the UI thread. Wheel integration is a
  dependency of final scrolling acceptance.
- The class-selector-on-script-created-elements defect
  (Report 6 WS2 incidental finding) is assigned to the DOM/CSS
  programme.

### Still open after Report 7

- Index default NOT flipped: the WS1 evidence pack is
  delivered; activation is the advisor's separate approved
  step.
- Owner + snapshot default-on remains unauthorised; the
  transfer-ordering gap (WS5 finding) joins the readiness
  list.
- WS2 prototype boundaries: the file-picker follow-up is not
  marshalled; queued input covers clicks only.
- D3 shell caveat: the ScrollViewer host extent follows the
  user range, so native-extent programmatic scrolling under
  root overflow:hidden is bounded by the host (the view-level
  path is proven unclamped).
- WS3 approximations: transformed clipping ancestors clip at
  their transformed AABB; the root box contributes
  untransformed to the overflow union.
- Carried, unchanged: the user's thumb-drag hand test; the
  spin incident (no recurrence in this pass either); 150%
  display-scale, direction-reversal and diagonal-resize
  measurements; Report 6 residuals (redirect identity for a
  first dynamic import, data:/blob: module URLs,
  document.readyState reads null, Tom's
  window.reliableDOMContentLoaded + unsupported-selector
  items); release publication only on the user's explicit
  word.
- Checks sections 113-114 are new in this pass and section 112
  grew by 5: the same landing care as sections 107-112
  (numbering reconciliation against the Tier 3 sections at
  landing).


## Report 8, WS2 (P0) — owner-coverage correction: explicit owner lifecycle state machine (DRAFT, uncommitted in the integration worktree)

### What was built

Ownership is now an explicit, idempotent state machine per
PageContext, replacing the implicit two-flag protocol
(`ExecutionOwner is null` + `ReferenceEquals(current, context)` in
EnsureEngine, and a settle that called
`ExecutionOwner?.TransferToSettled()` and silently did nothing when
no owner existed yet — the Report 7 WS5 defect, 1 of 7 contexts
ever claiming in rapid-navigation cycles).

States: Uncreated -> Creating -> PendingTransfer -> Claimed ->
Retiring -> Retired (`OwnerLifecycleState`, in
src/Nct.Browser.Core/JavaScript/JsExecutionOwner.cs).

Where the state lives, and who transitions it:

- The authoritative state lives in the PageContext
  (src/Nct.Browser.Rendering/PageContext.cs): a lock-guarded
  `ownerState` + `ownerSettleRequested` flag, exposed read-only as
  `PageContext.OwnerState` / `OwnerSettleRequested`. The context —
  not the view, not only the owner — remembers a settle from the
  moment it happens, in every state.
- `BrowserPageView.SettleOwnership` now records FIRST
  (`RecordSettleOwnership`) and delivers the transfer second. A
  settle for a context whose owner does not exist is NOT complete:
  Uncreated/Creating -> PendingTransfer, logged. It never reports
  completion without an owner.
- `BrowserPageView.EnsureEngine` claims the single creation slot
  atomically via `TryBeginOwnerCreation` (Uncreated, PendingTransfer
  or Retired -> Creating; any other state is a no-op, so concurrent
  or repeated creation attempts never produce a duplicate owner).
  The old `ReferenceEquals(current, context)` guard is gone:
  creation is a thread start only — no synchronous UI wait for
  owner construction, and the claim itself happens on the owner
  thread.
- Transfer replay: after `Start()`, `OnOwnerCreated()` returns true
  when a settle is already on record; EnsureEngine then calls
  `TransferToSettled()` on the new owner (logged as a replay). The
  owner thread claims, transitions its own state to Claimed, and
  invokes the context's `OnOwnerClaimed` callback
  (PendingTransfer/Creating -> Claimed; no-op in Retiring/Retired).
- `JsExecutionOwner` mirrors the lifecycle in its own volatile
  state: ctor = Creating, `TransferToSettled` -> PendingTransfer
  (no-op in Retiring/Retired), claim -> Claimed, `Stop()` ->
  Retiring and -> Retired only once the loop thread has actually
  exited (a callback outliving the 2s join keeps the state
  honestly at Retiring; the thread is background, so nothing is
  orphaned and process exit is never blocked).
- Disposal: `PageContext.Dispose` calls `BeginOwnerRetire` before
  stopping the owner; teardown (`CompleteOwnerRetire`) lands the
  context in Retired and clears `ExecutionOwner`. A Retired ->
  Creating transition (recreation) clears the settle flag: a fresh
  lifecycle carries no state from the retired owner.
- All transitions are idempotent: repeated settles, repeated
  creation attempts and repeated transfers in terminal states are
  no-ops (covered by a dedicated check, below).

### Creation-path coverage

| # | Path | Mechanism | Evidence |
|---|------|-----------|----------|
| 1 | Navigation-time creation | EnsureEngine during RunScriptsAsync claims Creating; pipeline settle delivers the transfer; owner claims | §107 pre-existing checks (claim at transfer, 107f) pass unchanged |
| 2 | Late creation after settle (Report 7 gap) | Settle records PendingTransfer with no owner; first later EnsureEngine (e.g. view Evaluate) creates the owner and replays the transfer | New §107i: PendingTransfer recorded, replay reaches Claimed, timer + host task run on the late owner |
| 3 | Recreation after disposal | New navigation = new PageContext (fresh Uncreated); within one context object, Retired -> Creating clears the settle flag | §107j cycle set: each navigation's fresh context reaches Claimed after the previous was retired on Publish; §107g new-page-owner-live check |
| 4 | Child-frame contexts | No owner — see finding below | Inspection (below) |
| 5 | Navigation while owner is being created | Creation slot is claimed under the context lock before the owner object exists; a racing EnsureEngine sees Creating and does not create a second owner; the settle flag survives the race because it is recorded independently of creation | §107g (navigation while owner busy) passes; slot claim is atomic in TryBeginOwnerCreation |
| 6 | Shutdown while owner busy | Dispose -> Retiring, Stop signals + joins (bounded), background thread cannot block exit; retired work is discarded by the loop's isRetired checks and the exit drain | §107g engine half (stopped owner executes no retired work) and §114 retired-input discard pass unchanged |

### Child-frame finding (by inspection, current code)

Child frames do NOT need an owner and do NOT get one: they inherit
the parent's execution boundary. Verified in the current worktree:
`ChildFrame` (PageContext.cs) carries only Uri, Document, Sheets,
Styles, Layout and ContentRect — no JsEngine and no
ExecutionOwner field exists on it, and no code path calls
EnsureEngine for a child frame (frame collection fetches the
child document and sheets only; the child's layout and paint are
computed inside the parent's Relayout/paint). This matches the
Report 5 statement, re-verified: one engine is one VM — a
JavaScriptCoreEngine creates its own JSContextGroup and child
frames run inside their parent's engine — so one owner per
PageContext is the actual sharing boundary.

### Section 107 extension (late-creation regression)

New checks, all passing:

- 107i: a settle with no owner yet records PendingTransfer, not
  completion.
- 107i: the transfer replays to a late-created owner and the
  context reaches Claimed.
- 107i: a timer due on a late-created owner executes exactly once,
  on that owner, with no external pumping.
- 107i: a posted host task wakes a late-created owner.
- 107i: repeated transfers are no-ops in the Claimed state.
- 107j: coverage — all 7 settled contexts reach Claimed across a
  rapid-navigation cycle set alternating scripted pages
  (navigation-time creation) and scriptless pages completed by a
  late Evaluate (late creation). Was 1 of 7 in Report 7; now 7 of 7.
- 107j: all 7 contexts' timers fire under their owners (7 of 7).

Section 107 count: 11 checks before -> 18 checks after. All 11
pre-existing §107 checks pass unchanged. Exactly-once, idle CPU
(107h: 0 loop iterations in 1200ms) and retired-work discard
(107g, §114) all still hold.

One defect was found and fixed during the first extended run:
`TryBeginOwnerCreation` initially refused the PendingTransfer
state, which is precisely the late-creation case; creation is now
permitted from Uncreated, PendingTransfer and Retired. The first
run failed at the 107i Claimed check for exactly this reason; the
corrected run passes in full.

### Gates (explicit worktree paths, C:\dev\nct-integration)

- Checks build (built separately from the run; the run used the
  freshly built output — Nct.Browser.Rendering.dll rebuilt
  2026-12-03 20:17:49 after the PendingTransfer fix):
  `dotnet build src\Nct.Browser.Checks -c Release` — 0 errors.
- Checks run: exit 0; 1536 ok lines, 0 failures (baseline before
  this pass: 1529 ok, 0 failures, exit 0 — the +7 is exactly the
  new §107i/j checks).
  Exe: C:\dev\nct-integration\src\Nct.Browser.Checks\bin\Release\net10.0\Nct.Browser.Checks.exe
  SHA-256 10415BBCCE8568C5393D94D58B3E6744E7547D91AB82212B8F2084C534046C96
- App build: `dotnet build src\Nct.Browser.App -c Release` —
  0 errors.
  App exe: C:\dev\nct-integration\src\Nct.Browser.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe
  SHA-256 C3F2E9C8A385C330792C5D796E542CF6E776A3B9F6A1F34C6CF3DB9BDC73D24F
  JavaScriptCore.dll (same output directory)
  SHA-256 55FE02DF8BF69782B795FD80C23B105859025FCEBD650D9FD31B76A57584CF41
- ParityChecks (external\nct-layout-engine\csharp\ParityChecks):
  build 0 errors, run exit 0.
- No flag defaults changed: NCT_OWNER_PUMP remains opt-in at the
  view level (the Checks harness enables it in-process for §107,
  as before). The WS1 FragmentIndexEnabled default flip in
  BrowserPageView.cs is untouched by this pass.

### Still open

- Nothing in WS2's scope failed to hold. Owner + snapshot
  default-on remains a separate, unauthorised activation step, as
  before.

## Report 8, WS1 + WS3 (P0/P1) and WS4 status (DRAFT, uncommitted in the integration worktree)
### WS1 (P0) - Spatial-index DEFAULT-ON activation: ACTIVATED, final checks passed

The flip (kept isolated for its own landing commit):
BrowserPageView.FragmentIndexEnabled now reads
`Environment.GetEnvironmentVariable("NCT_FRAG_INDEX") != "0"` -
on by default, NCT_FRAG_INDEX=0 the diagnostic / rollback
opt-out, NCT_FRAG_INDEX=1 an explicit on. The >=1,000-fragment
threshold is unchanged. That hunk (flag + doc comment) is the
entire activation change.

Activation check set, run IN THE PRODUCTION-DEFAULT environment
(no NCT_FRAG_INDEX set anywhere) on the final Report 8 tree
(browser eb76e30 + this pass's uncommitted changes; Checks exe
C:\dev\nct-integration\src\Nct.Browser.Checks\bin\Release\
net10.0\Nct.Browser.Checks.exe SHA-256 10415BBC...C534046C96;
app exe apphost SHA-256 C3F2E9C8...F6E776A3B9F6A1F34C6CF3DB9BDC73D24F -
the apphost stub does not embed IL; JavaScriptCore.dll
55FE02DF...57584CF41, custom JSC, unchanged):

- Full Checks, default env: exit 0, 1536 ok / 0 failed (1529 at
  Report 7 + 7 new section-107 checks from WS2; sections 108,
  111, 113 all present and passing in the default run - the
  index's own evidence sections now pass with the index at its
  production default rather than under an explicit flag).
- ParityChecks: exit 0 (WS2 gate run, same tree).
- Pixel equality: section 111's full-bitmap compare (indexed vs
  non-indexed painter) passes in the default run; section 108's
  candidate/pixel assertions likewise. (An app-level sampled-
  signature A/B was attempted three times; the bench script died
  silently at Start-BenchApp in a fresh hidden shell on the
  third launch of a sequence and on a later single-launch retry,
  no manifest written. Recorded as a harness gap, not a product
  result; the Checks bitmap compare is the stronger evidence and
  it is green in both configurations.)
- App-level, production default (many-fragments, Debug app,
  sb-own): the committed capture logs "band-index gen=1
  buildMs=28 fragments=73206 entries=79668 always=2 bands=958"
  (13 ms on the second layout); paints then visit 218 fragments
  to draw 186. Index construction 13-28 ms against a ~1.6-4.5 s
  layout; retained entries 79,668 = 1.09x the fragment count.
- App-level, live Slashdot at production default (WS3 scenario
  S slice): band-index built for the real page - 5,518 fragments,
  buildMs 1-3, entries 5,977-6,011 (1.09x), 31-33 bands.
- Mutation/rebuild correctness: sections 108/111/113 in the
  default gate (index rebuilt with each committed generation;
  section 113's post-stress DOM mutation lays out and paints
  correctly in all four flag combinations).
- Snapshot composition: WS3 scenario T (snapshot on, index at
  default) - 12 snapshot paints during the busy-callback window
  presented committed content; the visual-bands fixture is below
  the fragment threshold (242 fragments in band), so no index
  was built there - composition is on the same committed
  generation by construction (the index is a field of the
  CommittedState bundle, Report 7 WS1), and on above-threshold
  pages the indexed path is the committed paint path (above).
- DISABLE PATH: a full Checks run with NCT_FRAG_INDEX=0: exit 0,
  1536 ok / 0 failed - identical count. App-level with
  NCT_FRAG_INDEX=0 on many-fragments: zero band-index lines,
  paints visit all 73,206 fragments (drawn 186, same as the
  indexed run), paint 26-29 ms vs 20-23 ms indexed. The opt-out
  is a working rollback, not a stub.

### WS3 (P1) - Repeated first-pixel latency distributions

Method: the Report 7 fine-cadence visual endpoint (in-process
captures of a 480x160 patch, one wall clock, per-rep baseline
signature), repeated. Capture cadence achieved: median 16 ms
(scenario T) / 14 ms (scenario S) - sampling uncertainty is
therefore about +/-16 ms on every figure; no rasterisation
optimisation was attempted in this pass.

Scenario T - controlled timer fixture (visual-bands; scroll
inputs issued at six points inside the fixture's 10 s owner-busy
callback, alternating UIA scroll targets). Configuration:
owner+snapshot+owner-input ON, index at its PRODUCTION DEFAULT
(NCT_FRAG_INDEX never set). n=6: 58, 35, 34, 35, 18, 34 ms -
p50 34, p95 35, max 58. Against Report 7's single both-config
measurement of 53 ms at +/-22 ms cadence: the distribution
confirms the point estimate and tightens it - during a busy
callback, first pixel lands within ~60 ms worst case in this
configuration.

Scenario S - live Slashdot, settled scrolling, PRODUCTION
DEFAULT configuration (index default-on; owner/snapshot off; no
feature flags set). 12 successive real wheel notches
(mouse_event at window centre), per-notch first-changed-capture:
77, 16, 19, 18, 17, 19, 17, 17, 18, 18, 17, 18 ms - p50 18,
p95 19, max 77 (the max is the first notch, a warm-up rep; the
remaining 11 reps span 16-19 ms). POPULATION NOTE (Gate D
completion, 2026-12-03): the p95 figure as reported describes the
11 post-warm-up observations. Stated for both populations under
nearest-rank: over ALL 12 observations including the warm-up rep,
p95 is 77 ms; over the 11 post-warm-up observations, p95 is 19 ms.
Both populations are now on the record; the original sentence
above is unchanged. Settled production-default
scrolling is at the capture cadence's floor: the endpoint
cannot resolve a smaller latency than ~14-16 ms, so these
figures read as "at or below measurement resolution" rather
than precise values. Both runs: app exe SHA-256
C3F2E9C8...4C6CF3DB9BDC73D24F (apphost), JavaScriptCore.dll
55FE02DF...57584CF41; manifests in C:\dev\sb-results
(r8-latency-T.json / r8-latency-S.json with full rep lists).

### WS4 (P1) - Layout-scoped intrinsic-measurement cache: NOT RUN - blocked on an execution approval

The investigation was designed and the prototype patch fully
authored (PassMeasureCache inside DocumentLayout.Layout behind
NCT_LAYOUT_MEAS_CACHE=1, default off; tuple key (text, fontSize,
face family/weight/italic) - the exact triples Report 7 counted;
pass-boundary lifetime; the one mid-pass invalidation channel
identified as the host web-font registry, covered by a
registry-epoch check on every ask that clears the cache when
the epoch moves). Before the patch was applied, an
execution-risk check fired on the agent-authored apply payload
and the work stopped for a user go-ahead that had not been
given when this report was written. Nothing was applied, built
or benched; the worktree was verified exactly as found
afterwards. NO verdict on the cache exists: the both-fixtures
duration rule was never measured. This workstream carries to
the next pass intact - design, patch and bench plan ready -
pending the user's explicit approval to run agent-authored
patch/build/bench scripts on the rig.

### Still open after Report 8

- WS4 (above): blocked on the user's go-ahead, not on evidence.
- Owner + snapshot default-on: still unauthorised (separate
  activation decisions; WS2 removes the transfer-ordering gap
  from the owner readiness list).
- Carried, unchanged: the user's thumb-drag hand test; the spin
  incident (no recurrence observed in this pass); 150%
  display-scale, direction-reversal and diagonal-resize
  measurements; Report 6/7 residuals (redirect identity for a
  first dynamic import, data:/blob: module URLs,
  document.readyState reads null, Tom's items); the D3 shell
  caveat; WS2-of-Report-7 prototype boundaries (file-picker
  follow-up unmarshalled; queued input covers clicks only);
  release publication only on the user's explicit word.
- Landing note: the WS1 activation hunk (FragmentIndexEnabled
  default flip + comment) is isolated in BrowserPageView.cs for
  its own commit, per the advisor's instruction; WS2's changes
  (JsExecutionOwner.cs, PageContext.cs, the SettleOwnership /
  EnsureEngine hunks of BrowserPageView.cs, Checks section 107)
  land separately.


## Report 9, Gate C (P0) â€” file-picker / UI-affinity correction (DRAFT, uncommitted in the integration worktree)

### The defect (mechanism, code sites)

Two halves, both in the file-picker follow-up â€” the item carried
open since Report 7 WS2 ("the file-picker follow-up is not
marshalled"):

1. The intent was DROPPED in queued mode. The synchronous tap
   handler (src/Nct.Browser.App/MainPage.xaml.cs, OnSurfaceTapped)
   shows the picker when the focused control is a file control â€”
   but in owner-input mode DispatchClick queues and the handler
   returns early on DispatchClickWasQueued, and the queued
   follow-up handler (MainPage.xaml.cs, QueuedInputProcessed
   subscription) explicitly did not include the picker ("The
   file-picker follow-up is NOT marshalled in this prototype
   slice"). A queued click on <input type=file> focused the
   control and fired its click event on the owner â€” and no picker
   ever appeared.
2. The result was applied OFF the owner. The only delivery path,
   MainPage.PickFileAsync, awaited FilePicker.PickAsync() and
   then called BrowserPageView.SetControlFile directly from the
   async continuation. SetControlFile
   (src/Nct.Browser.Rendering/BrowserPageView.cs) mutates the
   control state and dispatches the input/change events â€” page
   work that, in owner mode, belongs on the document's owner
   thread under the engine gate. Applied from the picker's
   continuation thread it would run page handlers off-owner,
   racing the owner's own queue.

The owner-side activation itself was correct: ProcessQueuedClick
runs DispatchClickCore (focus + click dispatch) on the owner
thread. Only the two crossings around the native picker were
wrong: owner -> UI for the intent, UI -> owner for the result.

### The correction (minimal, behind the existing switch semantics)

- BrowserPageView.ProcessQueuedClick: after the click core, if
  the click was not prevented and the focused control is a File
  control, the owner increments FilePickerRequests, logs the
  intent, and raises the new FilePickerRequested(nodeId) event â€”
  recorded and returned, never a wait. Raised before
  QueuedInputProcessed, like LinkNavigationRequested, so an
  observer of the processed event sees the intent already
  recorded. Label-forwarded file activation reaches the same
  check (it also lands in FocusedControlId inside the core).
- BrowserPageView.SetControlFileFromPicker(nodeId, name, bytes,
  type): the result crossing. In owner-input mode (owner pump on,
  owner claimed, caller not the owner thread) it posts the
  application to the owner as host work (owner.PostHostWork):
  retired documents are discarded by identity
  (FilePickerResultsDiscarded), otherwise SetControlFile runs on
  the owner thread (FilePickerResultsProcessed,
  LastFilePickerResultThreadId recorded). The post returns
  immediately â€” no circular wait in either direction (owner -> UI
  is the non-blocking event; UI -> owner is the post). Outside
  owner-input mode it is exactly the synchronous SetControlFile
  call it replaces.
- MainPage: subscribes FilePickerRequested ->
  MainThread.BeginInvokeOnMainThread(() => PickFileAsync(nodeId))
  â€” the picker is shown on the UI thread, as in the synchronous
  path â€” and PickFileAsync now delivers through
  SetControlFileFromPicker. The synchronous tap path is untouched;
  with NCT_OWNER_INPUT=0 (or the pump off) every behaviour is the
  pre-Gate-C behaviour, verified by a dedicated check (Â§115,
  owner-off half) and the flags-off live run below.

### Audit of the other implemented input/control paths

| Path | Affinity finding | Verification |
|---|---|---|
| Checkbox / radio activation | State flip + input/change inside ActivateAndDispatch, which the queued path runs on the owner. No native UI. No defect. | Â§114 B1 (order click/input/change, promise checkpoint, off-caller thread); Â§115 reuses the same core |
| Range / select / color activation | Same core on the owner. Select/color OpenPopup only sets view-internal popup state (context.Popup, painted by the view) â€” no platform UI is shown from the owner. No defect. | Full Checks control sections pass unchanged (total below) |
| Text input focus + IME host | The follow-up was already marshalled: QueuedInputProcessed -> MainThread -> ShowImeHostForFocused. No defect; unchanged. | Â§114 B4 focus half |
| Typing / keyboard editing (Report 6 semantics) | InsertText / SendKey / SyncTextFromHost remain synchronous UI-thread calls serialised by the engine gate â€” not owner-queued (queued input covers clicks only, the recorded prototype boundary). They were not part of the picker defect class (no native UI, no dropped follow-up) and are unchanged by this gate. | Â§114 B4: typing after a queued focus fires exactly one input event, lands the text, Backspace edits â€” pass |
| Form submit / reset | Runs inside ActivateAndDispatch on the owner; any navigation leaves through the shell's marshalled events. No native UI. No defect. | Full Checks forms sections pass unchanged |
| Link default action | Already marshalled (LinkNavigationRequested -> MainThread, decided after handlers). No defect; unchanged. | Â§114 B2 |
| Label-forwarded activation | Runs inside DispatchClickCore on the owner; a forwarded file activation now reaches the picker intent like a direct one. No defect after this gate. | By construction (same FocusedControlId check); not separately live-driven |
| Pointer hover / press / release | Synchronous UI-thread gesture handlers (hover/active/selection state; selectionchange via the gate). Outside the queued-click scope by the recorded boundary; unchanged. | Full Checks pass; not re-benched in this gate |
| File picker | DEFECT (above): intent dropped in queued mode; result applied off-owner. FIXED. | Â§115 (new) + live run A below |

Audit scope note: no missing DOM events were added and no path
was re-architected â€” preservation only, per the gate's terms
(KeyboardEvent/WheelEvent machinery stays with the platform
programme and its owner-integration contract).

### Verification

Hashes/counts discipline: every run below names its exe path.
Checks exe: C:\dev\nct-integration\src\Nct.Browser.Checks\bin\
Release\net10.0\Nct.Browser.Checks.exe SHA-256
9FEFF2FD87054B53A83F15D9DED5F900AF87D1E7CE90F774A8842ED9164EFE45.
App exe (Release, used by all live runs):
C:\dev\nct-integration\src\Nct.Browser.App\bin\Release\
net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe SHA-256
B68B417BBC61B43B22E37DCFBF53CE9CAF0456C21ACC6C91EDBFE1E99162F8C3.
JavaScriptCore.dll (same directory) SHA-256
55FE02DF8BF69782B795FD80C23B105859025FCEBD650D9FD31B76A57584CF41
(custom JSC, unchanged). Builds: Checks and App, Release, 0
errors each.

- New Checks section 115 (17 checks, all passing; next free
  number in THIS tree â€” 114 was the highest; Tier-3 sections live
  in another tree and were not consulted for numbering beyond
  noting the recorded landing reconciliation): intent recorded
  exactly once, on the owner thread (event thread == queued-input
  thread != caller); no input/change before a result exists (the
  cancel case ends at click); result delivery is a post (0 ms)
  applied on the owner thread; click -> input -> change in order;
  fakepath value; a result posted during a 2,500 ms busy callback
  returns in 0 ms and applies only after the callback (2,115 ms);
  owner-off delivery is direct and synchronous.
- Full Checks, default environment: exit 0, 1536 -> 1553 ok /
  0 failed (the +17 is exactly Â§115). Per-section ok counts:
  Â§107 = 18, Â§113 = 30, Â§114 = 27, Â§115 = 17 â€” Â§114's form-control
  and Report-6 typing checks all pass unchanged, which is the
  audit's preservation evidence. ParityChecks: build 0 errors,
  run exit 0.
- Live run A (sb-own, Release app, owner+snapshot+owner-input,
  debug-server token flow, fixture r9-file.html): /click on the
  file input acked in 14 ms with {"queued":true}; the intent line
  logged on owner thread 12; the native Open picker appeared on
  the UI thread (foreground title "Open", screenshot-held); the
  picker was driven (filename C:\dev\sb-fixtures\payload.txt,
  Enter) and closed back to the app with no deadlock; the page
  then read __log = "click,input,change" and value
  "C:\fakepath\payload.txt"; the result-applied log line carries
  thread 12 â€” intent and result both on the owner, the picker
  itself on the UI thread. Zero filepicker exception lines.
  (Two earlier bench attempts reported pickerOpened=false: their
  UIA desktop-children enumeration does not see the hosted picker
  window at all â€” a harness gap, not a product result; the
  foreground-title + screenshot evidence supersedes it.)
- Live run B (busy fixture gate-timer-8000, same flags): /state
  answered in 17 ms and the /navigate acknowledgement returned
  in 23 ms with the navigation completing and the new page live.
  Regime caveat: the Report-7 busy proof pattern ("RunTasks
  hold=") no longer appears in owner-mode logs â€” the owner
  executes the callback, so no UI-thread hold line is emitted â€”
  so this run does NOT by itself prove the measurements were
  taken inside a busy window. The busy-window behaviour rests on
  the deterministic Checks evidence (Â§114 B5 and Â§115's
  busy-delivery check), not on this run.
- Live run C (flags off, fresh process): the debug /click returns
  the synchronous response shape (defaultPrevented/followedLink,
  no queued marker), the click event fires, and zero picker-intent
  lines are logged â€” owner machinery fully inert when off, as
  before. (The debug endpoint never performed the shell's
  synchronous picker follow-up â€” it mirrors only the link
  follow-up â€” so the flags-off picker itself was not re-driven;
  the synchronous tap path is byte-identical except the delivery
  call it shares with the queued path, whose off-mode behaviour
  Â§115 pins.)

### What this shows / does not show

Done: the picker intent and result now cross between owner and
UI in the same shape as the link and focus crossings, with
thread-level evidence in Checks and one full live pass through
the real native dialog. Not shown: a picker CANCEL through the
live dialog (the Checks no-result case covers the semantics; the
live cancel was not driven), label-forwarded file activation
live, and chrome responsiveness inside a PROVEN live busy window
(the live regime proof pattern is stale in owner mode â€” see run
B). Owner + snapshot default-on remains a separate, unauthorised
activation decision; nothing here changes any flag default.


## Report 9, Gate B (P0) â€” extended lifecycle and concurrency stress (DRAFT, uncommitted in the integration worktree)

Configuration under test (every live run): owner + snapshot +
owner-input ENABLED (NCT_OWNER_PUMP=1, NCT_SNAPSHOT_PAINT=1,
NCT_OWNER_INPUT=1), band index at its production default.
Binaries (re-verified this gate; identical to Gate C): App exe
C:\dev\nct-integration\src\Nct.Browser.App\bin\Release\
net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe SHA-256
B68B417BBC61B43B22E37DCFBF53CE9CAF0456C21ACC6C91EDBFE1E99162F8C3;
JavaScriptCore.dll SHA-256
55FE02DF8BF69782B795FD80C23B105859025FCEBD650D9FD31B76A57584CF41;
Checks exe SHA-256
9FEFF2FD87054B53A83F15D9DED5F900AF87D1E7CE90F774A8842ED9164EFE45.
All benches ran under sb-own.ps1 ownership discipline (CIM
manifest, manifest-verified stops; a foreign-instance check
preceded every launch and never fired). Harnesses: r9b-gateb.ps1
(T1/T2/T5/T6), r9b-gateb6.ps1 (T3/T4 final), r9b-checks.ps1;
results in C:\dev\sb-results\r9b-*.

Checks re-run (part of this gate): builds 0 errors; full Checks
exit 0, **1553 ok / 0 failed** â€” Â§107 = 18, Â§113 = 30, Â§114 = 27,
Â§115 = 17, exactly the Gate C baseline. ParityChecks exit 0.
(The r9b-checks.txt SECTION_107_OK=2 line is a counting artifact:
the run file is UTF-16 and Â§107's lettered sub-checks (107aâ€“j) do
not match the plain pattern; the raw file counts 18.)

### Per-tranche results

- **T1 â€” repeated navigation/retirement, 30 cycles** (one launch;
  tall / gate-timer-3000 / short / wide / r9b-pending /
  index-mutate rotation): 30/30 navigations completed, 30/30
  eval probes ok. Generations advanced sequentially 2..31; in
  every cycle the /state generation equalled the published
  layout-snapshot generation ("gen N, doc vâ€¦, viewport
  1084x768"). Log slice: owner started 30 / stopped 30; 15
  late-created-owner replays, each for a distinct generation;
  0 exception lines, 0 concurrent-collection hits, 0
  relayoutcore-threw. Memory (WS / private / threads): before
  194.7 MB / 132.0 MB / 57 â†’ after 298.2 / 465.3 / 63 â†’ residual
  (navigated back to short.html, 3 s idle) 296.5 / 460.3 / 60;
  handles 1301 â†’ 1375.
- **T2 â€” late owner creation on scriptless pages, 20 cycles**
  (short.html / wide.html alternating, settle + screenshot):
  20/20 completed, 20/20 eval ok. Every cycle produced exactly
  one PendingTransfer record and exactly one
  "replayed to late-created owner" for a distinct generation
  (20/20). 0 exceptions / concurrent hits / relayout throws.
  Memory: before 194.7 / 133.3 / 57 â†’ after 257.9 / 443.5 / 60.
- **T3 â€” navigation during an active owner callback, 10 cycles**
  (gate-timer-8000; busy proof: a probe /eval issued into the
  busy window was still running 3.5 s later and completed only
  after 6.84â€“6.99 s, returning "post" â€” the callback executed
  to completion): 10/10 busy windows proven; the navigation was
  issued while the probe was still running in 10/10; 10/10
  navigations completed and the new page answered eval. One
  measured cost: the /navigate acknowledgement itself took
  3,305â€“3,503 ms during the busy window â€” it returned at
  approximately the end of the callback, not promptly (the
  debug /navigate handler marshals through the UI thread).
  Navigation completion was never blocked beyond that. 0
  exceptions / concurrent hits / relayout throws in all slices.
  Per-launch memory: before â‰ˆ153â€“162 MB WS / 97â€“100 MB private
  / 45â€“46 threads (sampled at publish, pre-warm-up) â†’ after
  â‰ˆ246 MB / 431â€“435 MB / 62â€“65.
- **T4 â€” shutdown during an actually executing callback, 10
  cycles** (same busy proof; CloseMainWindow issued while the
  probe eval was still running): 10/10 busy windows proven.
  In all 10 the busy callback ran to completion first (probe
  eval returned "post", total 6.92â€“7.02 s), and only then did
  the process exit: process gone 3,727â€“3,770 ms after the close
  was issued (â‰ˆ0.2 s after the callback's remaining ~3.5 s
  elapsed), debug /health gone at 5,251â€“5,302 ms (detector
  polls carry a 1.5 s timeout, so this lags the name-based
  figure). No force stop was needed in any cycle; 0 exceptions
  in all slices. Exit code was not captured in this final run
  (the earlier, invalid-regime runs recorded exit code 0).
- **T5 â€” pending fetch/timer/module work during retirement, 12
  cycles** (r9b-pending.html: 100 ms interval + DOM mutation,
  700 ms fetch loop, 300 ms timeout chain, dynamic import at
  1.2 s; navigate away to short.html and back each cycle):
  12/12 retirements and 12/12 returns completed; the retired
  page's counters never leaked into the new document (each
  return started a fresh document: ticks â‰ˆ18, fetches 2 within
  1.6 s, module loaded exactly once per document). 0 exceptions
  / concurrent hits / relayout throws; 25 owner started /
  stopped balanced. Memory: before 223.2 / 421.4 / 59 â†’ after
  256.0 / 433.5 / 58 â†’ residual 253.1 / 429.7 / 57 â€” flat.
- **T6 â€” sustained concurrent mutation + resize + painting,
  90 s** (r9b-stress.html: DOM mutation every 50 ms + rAF loop;
  harness drove 164 window resizes (widths 700â€“1240), 164
  screenshot paints and 164 eval probes concurrently): 0
  screenshot failures, 0 eval failures. After the mutation
  timer was stopped, the final DOM read "mut 1818" with 300
  rows â€” exactly the page's own mutation counter and row
  accounting â€” and the published snapshot read gen 1, doc
  v12624, 1,212 fragments, matching the live document. Memory:
  before 242.4 / 438.0 / 61 â†’ during 264.8 / 443.2 / 58 â†’
  after 264.4 / 444.5 / 65. 0 exceptions / concurrent hits /
  relayout throws.

Harness note (kept, not softened): the first T3/T4 attempts
(gateb/gateb2/gateb3/gateb4 runs) are INVALID as regime proof and
are not counted above. The busy window for gate-timer-8000 opens
at publish + ~0.8 s (scripts at +0.37 s, timer +400 ms) and the
early probes kept landing before it (probe evals answered "pre"
in ~310 ms); separately, .NET async-result state
(AsyncWaitHandle/IsCompleted) reported instant completion for
requests the server demonstrably queued until busy end, and
Get-Process-based exit checks reported ~212 ms exits while the
app's own log showed it alive until the callback finished. The
counted runs (gateb6) use a Start-Job probe (job state is
reliable) and log/health-corroborated exit detection. The
product behaviour visible in the invalid runs' log slices was
the same as in the counted runs; only the harness's proof was
defective.

### Acceptance

| Criterion | Verdict | Evidence |
|---|---|---|
| Zero duplicate owners | PASS | Exactly one claim per generation in every slice (late-replay XOR direct claim, never both, never twice): T1 30 generations (15 late replays, all distinct gens), T2 20/20 late replays distinct, T5 12 distinct; owner started/stopped balanced (T1 30/30, T5 25/25) |
| Zero concurrent layout mutations | PASS | 0 "concurrent update / Collection was modified" hits and 0 relayoutcore-threw across all tranche log slices, including 90 s of concurrent mutation+resize+paint (T6) |
| Zero layout exceptions | PASS | 0 exception/unhandled lines in all slices; full Checks (incl. layout sections) 1553/0 |
| No mixed or retired snapshot/index generations published | PASS | T1: state gen == snapshot gen in 30/30 cycles, gens strictly sequential 2..31; T6: final snapshot gen 1 == state gen 1 at doc v12624; 0 retired-document discards of queued work in any slice |
| No lost invalidations | PASS | T6 final DOM (mut 1818, 300 rows) matches the page's own counters and the published fragments (1,212); T5 fresh counters ticking on every return; T2 screenshot after every settle returned a current paint |
| No continuing memory/thread accumulation after retirement | PASS, with the warm-up note | Steady-state tranches are flat: T5 private +8.3 MB / threads âˆ’2 (beforeâ†’residual), T6 private +6.5 MB over 90 s with threads oscillating 58â€“65, no monotonic climb. T1/T2 growth (private 132â†’460 MB residual in T1) is dominated by first-settle warm-up â€” a fresh launch reaches â‰ˆ420 MB private / â‰ˆ59 threads within seconds (T3/T5 launch baselines) â€” leaving T1's residual â‰ˆ +40 MB private / +1 thread over a fresh settled launch after 30 retirements |

### What this does not cover

The /navigate acknowledgement latency during an executing
callback (â‰ˆ remaining busy time, 3.3â€“3.5 s here) is measured,
not fixed â€” navigation completes, but the ack is not prompt in
that window. Not covered: shutdown exit code in the final T4
run; picker-cancel and other native-UI crossings under stress
(Gate C covered the picker's affinity, not its stress);
keyboard/IME input stress; multi-window; flags-off lifecycle
(Gate C verified flags-off inertness separately); soak beyond
90 s / 30 cycles. Owner + snapshot default-on remains a
separate, unauthorised activation decision.


## Report 9, Gate D (P0) â€” isolated activation candidate + final latency acceptance (DRAFT, uncommitted; candidate worktree only, nothing landed)

### The candidate

Separate git worktree of the browser repo at main HEAD 73c9125:
**C:\dev\nct-r9-candidate** (detached HEAD; engine submodule at
70b61f4, cloned from the integration tree's local engine clone
because that commit is not fetchable from the remote â€” the first
`git submodule update --init` failed with "Server does not allow
request for unadvertised object 70b61f4", recorded here, not
hidden). Onto that base, exactly two things were applied:

(a) The Gate C correction, by copying the three changed code
files from C:\dev\nct-integration (BrowserPageView.cs,
MainPage.xaml.cs, Checks/Program.cs).
(b) ONLY the Gate A default flips in BrowserPageView.cs:
`SnapshotPaintEnabled`, `OwnerPumpEnabled` and `OwnerInputEnabled`
now read `Environment.GetEnvironmentVariable(...) != "0"` â€”
on by default, `=0` the opt-out for each, mirroring the band
index's NCT_FRAG_INDEX pattern (which was already default-on and
is unchanged).

Verified by diff: MainPage.xaml.cs and Checks/Program.cs in the
candidate are byte-identical to the integration worktree's;
BrowserPageView.cs differs from the integration worktree's ONLY
by the three flips and their doc comments. Nothing else. The
candidate is evidence only; it was never landed or pushed, and
C:\dev\nct-integration's code files were not touched by this gate.

Build/harness note (kept, not softened): a fresh worktree lacks
the git-ignored native DLLs (src/Nct.Browser.Core/JavaScript/
native/win-x64: JavaScriptCore.dll + the WebKit/ICU set). The
first candidate Checks run therefore skipped every Lexbor/JSC
section (330 ok) and the first App build had no JSC beside it.
The native set was copied from the integration tree (copied
JavaScriptCore.dll SHA-256 55FE02DFâ€¦84CF41, identical to the
Gate B/C binary) and the bins rebuilt clean before any counted
run below. All counted runs name their binaries:

- Candidate App exe: C:\dev\nct-r9-candidate\src\Nct.Browser.App\
  bin\Release\net10.0-windows10.0.19041.0\win-x64\
  Nct.Browser.App.exe SHA-256 B68B417Bâ€¦2F8C3 â€” the apphost stub,
  byte-identical to Gate B/C's (it does not embed IL; see Report
  8). The IL that carries the flips: Nct.Browser.Rendering.dll
  SHA-256 DDF7170Bâ€¦4F22A0 (integration tree: EAA6B182â€¦25E20 â€”
  different, as expected), Nct.Browser.App.dll BEAC98E3â€¦38CBB0.
- Candidate Checks exe: â€¦\Nct.Browser.Checks\bin\Release\net10.0\
  Nct.Browser.Checks.exe SHA-256 9FEFF2FDâ€¦FE45 â€” identical to
  Gate B/C's Checks exe hash is NOT claimed: this is the apphost
  for the same Gate C Program.cs; the Checks DLL is what runs.
- JavaScriptCore.dll (candidate App bin) SHA-256 55FE02DFâ€¦84CF41,
  unchanged custom JSC.

Environment cleanliness: NCT_* variables were verified absent at
User, Machine and Process level on the rig before the counted
runs (r9d-recon), and every bench process below either removed
the four feature variables or asserted their absence
(envCleanOfFeatureFlags=true in both latency manifests). All
benches ran under sb-own.ps1 discipline; the foreign-instance
check never fired.

### The 10 candidate tests

1. **Defaults active â€” PASS.** Launch 1 (no feature env vars,
   many-fragments.html): log shows "band-index gen=1 buildMs=20
   fragments=73206 entries=79668" (index active at its default);
   snapshot paint attempts and committed snapshot paints in the
   slice (57 "snapshot paint" lines over the launch, including
   Slashdot); owner started (2 in the launch) with settle recorded
   as PendingTransfer and late-owner replay as in Gate B; a debug
   /click on r9-file.html returned {"queued":true} in 3 ms and the
   log shows "click queued for owner processing gen=3" then
   "queued click processed â€¦ queueWaitMs=3.0 thread=13" â€”
   owner-input routing active by default on the supported (click)
   path.
2. **Full Checks at default env â€” FAIL, isolated to one harness
   assumption.** The default-environment run crashes at Checks
   Â§7 (Program.cs line 243): "CHECK FAILED: pump runs both due
   timers". Â§7 is written for the synchronous regime â€” it calls
   PumpScriptTasks() and expects it to run both due timers; with
   the owner pump on by default the owner thread runs the timers
   and the UI-thread pump has nothing to run. Isolation runs on
   the same candidate binaries: (i) all three opt-outs =0 â†’ exit
   0, **1553 ok / 0 failed**; (ii) owner =0 with snapshot+input
   explicitly on (= the new defaults) â†’ exit 0, **1553 ok /
   0 failed**. So snapshot-on and owner-input-on are fully
   Checks-compatible, and the ONLY default-on incompatibility in
   the suite is Â§7's owner-off assumption. No other section was
   reached past Â§7 in the default run (Check throws), so
   default-on coverage of later sections rests on run (ii)'s
   owner-off pass plus Â§Â§107/113/114/115's own in-process owner
   enabling, not on a full default-env pass â€” that pass does not
   exist and cannot exist until Â§7 (a Checks-harness file, outside
   this gate's permitted change set) is made regime-aware. One
   further data point from isolation run (i)'s first attempt: Â§111
   failed once on "indexed exclusive paint (2ms) does not lose to
   traversal (1ms)" and passed on re-run (2ms vs 2ms) â€” a
   millisecond-resolution timing flake in that check, unrelated
   to the flips (the index default did not change in this gate).
3. **ParityChecks â€” PASS.** Build 0 errors, run exit 0 on the
   candidate (engine 70b61f4, same as Gate B).
4. **Sections 107/113/114/115 â€” PASS** in both isolation runs:
   Â§113 = 30, Â§114 = 27, Â§115 = 17 exactly as Gate B/C; Â§107 = 17
   by this gate's `^ok: 107[a-z]?:` count (Gate B reported 18 â€”
   its note already flagged Â§107 counting artifacts from lettered
   sub-checks; the authoritative figure is the identical total,
   1553). In the default-env run these sections were not reached
   (see test 2).
5. **Staircase + comparison gates â€” staircase PASS; comparison
   suite NOT RUN.** flight-stairs.py against the running candidate
   (production default): 7/7 cases ok (enter: input found, focused
   after click, query typed, results navigation, results state;
   button: input+button found, results navigation). Baseline
   source: the second-flight record (staircase re-ran end to end)
   and Gate B's Checks baseline â€” no new failures against either.
   The Chrome comparison suite (run-suite.ps1) was not re-run in
   this gate; no claim is made for it.
6. **A+B+C (fwcdn) regression sections â€” PASS.** Â§Â§94â€“98 present
   and passing in both isolation runs: Â§94 = 43, Â§95 = 58,
   Â§96 = 16, Â§97 = 30, Â§98 = 65.
7. **Live Slashdot incl. post-load â€” PASS, with one harness
   caveat.** Navigation settled at production default; post-load
   window (20 s idle): /eval answered in 5 ms and a UIA scroll
   then moved the offset 0 â†’ 85.6%. First-offset-movement numbers
   come from the latency S run below (105/105 wheel notches
   produced a changed capture; first-pixel 16â€“42 ms). Caveat: the
   live run's own single wheel attempt, taken ~2 s after settle,
   produced no offset movement and no [wheel] log lines â€” the
   notch did not reach the app in that attempt (foreground/cursor
   timing in the harness); the same wheel method in the latency
   run, after a 5 s post-settle wait, worked on every rep. The
   product behaviour is established by the latency run and the
   UIA scroll; the live attempt itself is recorded as a harness
   miss, not a product result.
8. **Heavy fixtures â€” settle PASS; scroll PARTIAL.** Both
   long-text.html and many-fragments.html navigated and settled
   at production default (many-fragments with the band index
   built, 73,206 fragments; 0 exception lines). Scroll: the
   live run's UIA scroll attempts used a pattern element fetched
   before navigation (stale) and reported no movement, and a
   follow-up fresh-pattern script errored mid-block after the
   long-text navigation, capturing no scroll verdict. Scrolling
   itself is proven at production default on the heavier real
   page (test 7: UIA 0 â†’ 85.6%; 105 wheel reps) and on the
   latency fixtures, but a clean per-fixture scroll verdict for
   long-text / many-fragments was NOT obtained in this gate.
9. **Feature-disable fallback â€” PASS.** Launch 2 with
   NCT_OWNER_PUMP=0, NCT_SNAPSHOT_PAINT=0, NCT_OWNER_INPUT=0 all
   set (short.html): 0 owner-started lines, 0 snapshot paints in
   the log slice; the debug /click returned the synchronous
   response shape {"defaultPrevented":false,"followedLink":null}
   in 24 ms with no queued marker â€” input synchronous again.
   Behaviour observably returns to the pre-activation baseline,
   per feature, from the same binaries.
10. **Clean startup and shutdown â€” PASS.** Launch 3 (production
    default, short.html): clean start (debug token published),
    CloseMainWindow â†’ process exited gracefully in 219 ms with
    exit code 0; no force stop needed. (All other launches in
    this gate were reaped under sb-own manifest discipline.)

### Final latency acceptance (candidate, production default)

Method (same visual-endpoint family as Reports 4â€“8): in-process
screen captures of a 480Ã—160 patch, one wall clock, per-rep
baseline signature; latency = input issue â†’ first changed
capture. Percentiles are NEAREST-RANK (p50 = the value at rank
ceil(0.50Â·n), p95 at ceil(0.95Â·n)) â€” stated because the
convention matters at small n (see the correction below).
The first 5 reps of each run are warm-up and are reported
separately, never folded in; each distribution is n=100.

- **(i) Busy-callback, candidate default** (owner+snapshot+
  owner-input+index all ON by code default; fixture
  r9d-busy-long.html: a 240 s owner-busy loop starting ~1.5 s
  after scripts; reps = UIA SetScrollPercent to alternating
  targets issued inside the busy window; 210 committed snapshot
  paints in the run's log slice): warm-up reps 40, 17, 34, 35,
  18 ms. Distribution (n=100): **p50 34 ms, p95 35 ms, max
  51 ms, min 18 ms**. Capture cadence median 16 ms (p95 17 ms):
  every figure carries â‰ˆ Â±16 ms sampling uncertainty â€” the
  values cluster at 18 / 33â€“35 / 50â€“51 ms, i.e. at one, two and
  three capture intervals, which is the cadence showing through,
  not three product regimes.
- **(ii) Settled live Slashdot, candidate default** (all features
  on by code default; reps = successive real wheel notches,
  mouse_event at window centre, scroll reset every 20 reps):
  warm-up reps 42, 18, 17, 17, 18 ms. Distribution (n=100):
  **p50 17 ms, p95 18 ms, max 18 ms, min 16 ms**. Capture cadence
  median 9 ms (p95 17 ms): these figures sit at the endpoint's
  resolution floor and read as "at or below â‰ˆ 17 ms", not as
  precise values â€” the same caveat Report 8 recorded for its
  production-default run, whose configuration differed (owner/
  snapshot were OFF in Report 8's scenario S; here they are ON
  by default and the floor result is unchanged).

Manifests: C:\dev\sb-results\r9d-latency-B.json /
r9d-latency-S.json (full rep lists), r9d-live.json,
r9d-checks-*.txt. Both latency runs: exe SHA-256 B68B417Bâ€¦2F8C3
(apphost), JavaScriptCore.dll 55FE02DFâ€¦84CF41,
envCleanOfFeatureFlags=true.

### Methodology correction (Report 8, WS3) â€” for the record

Report 8's scenario T reported "n=6: 58, 35, 34, 35, 18, 34 ms â€”
p50 34, p95 35, max 58". The p95 figure used a
floor-interpolated percentile convention. Under nearest-rank â€”
the convention used for Gate D above and the one a reader would
assume â€” p95 of n=6 is the maximum: **the Report 8 scenario T
figures, restated, are p50 34 ms, p95 58 ms, max 58 ms**. The
original figures and rep list stand as written in the Report 8
record; this note corrects the presentation, it does not replace
the history. (Report 8's scenario S, n=12, is unaffected in
substance: nearest-rank p95 of its rep list is 19 ms, as
reported.) CORRECTION (Gate D completion,
2026-12-03): that sentence is itself imprecise and is corrected
here, with the original left visible. Nearest-rank p95 over all 12
scenario-S observations INCLUDING the warm-up rep is 77 ms; the
19 ms figure is the nearest-rank p95 over the 11 post-warm-up
observations only. Scenario S is therefore not "unaffected" under
the all-observations population: its all-12 nearest-rank figures
are p50 18 ms, p95 77 ms, max 77 ms, and its post-warm-up figures
are p50 18 ms, p95 19 ms, max 19 ms. Gate D's busy-callback distribution (n=100, p95
35 ms, max 51 ms, Â±16 ms cadence) supersedes the n=6 point as
the acceptance evidence for that configuration.

### What remains unproven

- A full Checks pass in the default environment does not exist:
  Â§7's synchronous-pump assumption throws before later sections
  run (test 2). Making Â§7 regime-aware is a Checks-harness change
  outside this gate's permitted change set (candidate = Gate C +
  flips only); until it is made, "1553 at production default" is
  not a claim anyone can make.
- The Chrome comparison suite was not re-run (test 5).
- Per-fixture scroll verdicts for long-text / many-fragments at
  production default were not cleanly obtained (test 8); scroll
  evidence rests on Slashdot and the latency fixtures.
- Latency resolution is bounded by the capture cadence (Â±16 ms
  busy run; Slashdot at the floor). No claim finer than the
  cadence is made.
- The candidate changes nothing about the carried items from
  earlier reports (thumb-drag hand test, 150% scale, spin
  incident, Report 6/7 residuals). Activation itself â€” landing
  these flips â€” remains the user's separate decision; this gate
  only built and measured the candidate.


## Gate D completion pass (2026-12-03, after Report 9)

Run under the advisor's ruling on Report 9: combined activation
conditionally approved; no further advisor round needed once these
items pass; the activation LANDING awaits the user's separate
authorisation and was NOT performed in this pass. No commits or
pushes were made in this pass. Candidate worktree
C:\dev\nct-r9-candidate (Gate C + the three default flips) stands
as evidence. Every run below names its executable and hashes;
feature env vars NCT_* were unset in all Gate D completion runs
(the candidate's defaults come from the flipped code defaults).

### Item 1 - Section 7 regime-awareness: HARNESS DONE; FULL-GREEN CERTIFICATION BLOCKED BY A GENUINE PRODUCT DEFECT (see below)

Section 7 of src/Nct.Browser.Checks/Program.cs was rewritten to
assert the behavioural contract in both regimes: both due timers
execute, each exactly once, applicable ordering preserved, promise
checkpoints preserved, unexpected exceptions/timeouts fail. Regime
selection is by ownership ACTUALLY CLAIMED (a bounded poll of
CurrentContext.OwnerState == Claimed and ExecutionOwner.HasClaimed,
never the flag alone, never an arbitrary sleep). The owner-disabled
regime asserts the explicit-pump path (PumpScriptTasks() == 2);
the claimed regime asserts execution on the owner and that an
external pump attempt executes nothing (PumpScriptTasks() == 0).
The section 111 timing flake (Report 9: a 2 ms vs 1 ms assertion on
whole-millisecond medians) was corrected minimally in the same
scope: the bound is now indexedMs <= traversalMs + 2 with the
reason recorded in the check text.

As the advisor warned, the full candidate-default run exposed
FURTHER synchronous-pumping assumptions beyond section 7. Each was
exposed by a run, corrected the same way (regime-aware,
contract-preserving, Checks/Program.cs ONLY - no product change),
and the run then advanced past it:

1. Section 7 scenario C: the wait condition read a variable before
   it existed (typeof-guarded).
2. DispatchClick sites (39 statement sites, sections 9-93) plus
   section 11's Click helper and the labels section's
   ClickInside/ClickNode: a queued click's outcome is awaited via
   the published QueuedInputsProcessed/Discarded counters
   (InputSettled helper) instead of assumed synchronous.
3. Section 19b, section 21 (AbortSignal.timeout), and the
   event-loop section: fixed pump-then-assert sequences converted
   to bounded condition waits (pumps retained as signal).
4. Section 85 (history): traversal and hashchange outcomes awaited
   via a bounded poll (HW).
5. Section 88 (IntersectionObserver) and section 89 (postMessage):
   delivery checks converted to bounded polls (GW/PW); section 89's
   non-delivery check now captures the queue length INSIDE the
   posting evaluation (run-to-completion), because reading it from
   a later evaluation races the owner's legitimate delivery.
6. Section 90 (task/microtask ordering): the equality check on the
   ordering log races the owner's legitimate early timer; the
   first check now asserts the deterministic prefix and the timer
   checks await the full strings (OW).
7. Section 93b: a prevented link click under queued input cannot
   report prevention through DispatchClick's return value; the
   queued branch now subscribes to LinkNavigationRequested,
   settles the input, and asserts zero navigation requests.
8. Section 98 (webappapis): timer-effect checks awaited (WW); the
   "waits for the pump" state is captured at the microtask
   checkpoint itself (a second queued microtask), which is the
   only read point that is race-free in both regimes.

Harness certification in the CURRENT production regime (defaults
off, main worktree 85cc670, run gd-main2, 2026-12-03): Checks exit
0, 1558 ok / 0 FAIL, all section counts as expected (107x2, 108x9,
109x15, 110x3, 111x10, 112x10, 113x30, 114x27, 115x17); Checks exe
SHA-256 38F6E7D7...F714F0D, App exe 4C464DE0...D4FD583,
JavaScriptCore.dll 55FE02DF...57584CF41. The final harness file
(main worktree Program.cs, SHA-256 409413AD...B3B5FB) is ready to
land as its own Checks commit; the parent lands it.

PRODUCT DEFECT - the candidate-default full run is NOT green, and
the blocker is a product defect, not a harness assumption (run
gd-cand9, candidate Checks exe 9FEFF2FD...EFE45, App exe
B68B417B...62F8C3): the Checks process died with an UNHANDLED
ObjectDisposedException on the JsExecutionOwner thread:

  System.ObjectDisposedException: Cannot access a disposed object.
  Object name: 'Microsoft.Win32.SafeHandles.SafeWaitHandle'.
     at System.Threading.WaitHandle.WaitOne(TimeSpan timeout)
     at Nct.Browser.Core.JavaScript.JsExecutionOwner.Loop()
       (JsExecutionOwner.cs line 210)

Mechanism, from the source: JsExecutionOwner.Dispose() calls
Stop() - which sets the stopped flag, signals, and joins the owner
thread for at most 2 seconds - and then UNCONDITIONALLY disposes
the signal handle. The loop's two WaitOne calls (phase 1, line
169; phase 2, line 210) are NOT guarded against
ObjectDisposedException, although the loop's engine calls are.
If the owner thread is still alive after the join (inside a long
callback, or descheduled between the stopped check and the wait),
it waits on a disposed handle and the unhandled exception
terminates the process. Trigger observed: a Checks view disposed
in quick succession after the window.location-assignment section;
the main thread continued passing sections (MutationObserver,
modules) while the process was already doomed. The defect is
intermittent (candidate runs cand3-cand8 passed this point and
died later on harness checks; cand9 crashed here) and cannot
occur in the owner-disabled regime (no owner thread). Per the
gate's own rule, the test was NOT adapted to this: it is reported
as a genuine product defect in the owner lifecycle (Report 8 WS2's
state machine). It BLOCKS the Item 1 full-green certification and
therefore blocks activation until fixed and the candidate-default
suite re-run green end to end.

Unexposed remainder, flagged honestly: because every
candidate-default run stopped at or before section 98, sections
94-97 were never reached in the claimed regime. Two fixed
pump-then-assert sites in section 95 (the unhandledrejection
delivery checks, Program.cs lines 5613 and 5618 in the final
harness file) are the same class by inspection and are expected
to need the same bounded-wait correction once the product defect
is fixed and the run can proceed; they were not pre-emptively
changed, because the gate corrects what runs expose.

### Item 2 - Chrome comparison suite on the candidate: PASS (no new discrepancies)

Candidate build at production defaults (App exe B68B417B...62F8C3),
harness tools\compare\run-suite.ps1, DSF-1 reference Chrome for
Testing 158.0.8127.88 on port 9224, testpages server on 8793:
**25 passed, 1 failed of 26**. The single failure is
metrics-fixture.html - the standing Times New Roman metrics
difference (~1 px/line drift) already recorded in
tasks-lists/responsiveness.md and tasks-lists/layout-compare.md.
It is a KNOWN difference, not a new failure; no other fixture
regressed. (The earlier baseline was stated as 24/25 when the
manifest had 25 rows; the manifest now has 26 rows, with the same
single known failure.) Evidence: C:\dev\sb-results\
gd-compare-suite.txt and C:\dev\flight-evidence\
compare-suite-*.json. A first attempt failed structurally (the
driver named a wrong app exe path and the app never started;
26/26 "nct side unreachable") - that attempt is void and is not
the result reported here.

### Item 3 - Per-fixture scroll verdicts on the candidate: PASS (both fixtures clean)

Driver gd-scroll-fixture.ps1 (sb-own discipline; fresh UIA
ScrollPattern fetched after settle - the Report 9 test-8 harness
errors designed out). Candidate App exe B68B417B...62F8C3,
production defaults, fixtures on port 8079:

- long-text.html: settled in 3,308 ms; UIA vertical reps to
  40/80/0 percent all read back exactly with a pixel change on
  every rep (UIA percent = platform state; pixel change = visible
  movement); 5 real wheel notches, first-changed-capture
  66/34/34/34/35 ms; UIA percent after wheel 15.35 percent;
  Responding throughout; 0 exception lines in the log slice.
- many-fragments.html: settled in 3,306 ms; UIA reps 40/80/0
  exact with pixel change on every rep; wheel first-pixel
  33/34/33/35/34 ms; UIA percent after wheel 21.06 percent;
  Responding throughout; 0 exception lines.

No hang on either fixture. Evidence: C:\dev\sb-results\
gd-scroll-lt.json / gd-scroll-mf.json.

### Item 4 - Native-UI acknowledgement boundary: PASS (Gate B figure is a debug-endpoint artefact; native UI does not block)

Bench instance ONLY was driven (separate process/window; the
user's own windows untouched). Candidate at production defaults,
fixture r9d-busy-long.html (240 s owner-busy loop), driver
gd-native-ui.ps1:

- Debug mode, same busy window: the debug-server /navigate
  acknowledgement returned in 77 ms (response ok, started=True),
  window Responding. In THIS busy regime the Gate B 3.3-3.5 s ack
  did not reproduce; the figure belongs to Gate B's fixture/regime.
- Native mode: the bench window's real address bar was clicked and
  typed into with real key/mouse events DURING the busy callback.
  The full URL (http://127.0.0.1:8079/tall.html) was accepted and
  read back via UIA ValuePattern - click + select-all + 30
  characters + readback in 1,177 ms total (including ~450 ms of
  deliberate per-key delays). The window stayed Responding.
- Enter drove a real navigation: the log shows fetch of tall.html
  at 23:03:54.575, loaded 200 (21,455 bytes), page context
  published and stage published by 23:03:54.589 - 14 ms - while
  the busy script still had ~235 s to run. Input acceptance and
  navigation REQUEST processing are therefore prompt and
  non-blocking on the native path.
- What did NOT complete within the 120 s observation bound: the
  new page's full settle line ("navigation settled" for gen 2).
  Settle completion is deferred behind the still-executing 240 s
  script. That is the recorded indefinite-script limitation
  (Item 6b below), not a synchronous native-UI block: the UI
  thread never stopped responding, and the harness later stopped
  the instance cleanly.

Verdict: native interaction does not block synchronously; the
Gate B acknowledgement finding is a debug-endpoint artefact.

### Item 5 - Engine revision resolvability: PASS

Fresh clone of git@github.com:noctivagous/nct-browser.git in a
scratch directory (C:\dev\gd-clone-test, HEAD 85cc670) followed
by the normal git submodule update --init
external/nct-layout-engine: exit 0; the engine checked out at
exactly 70b61f471b9e03e4ccfba02b54cf84b7e74dee42 (the recorded
pointer) from the remote (.gitmodules URL
git@github.com:noctivagous/nct-layout-engine.git), with no
local-clone assistance. The pointer resolves through the normal
checkout procedure; no landing blocker on this item.

### Item 6 - Record corrections

(a) Scenario S populations: amended above at the scenario S
passage and at the Report 8 methodology-correction passage, with
the original figures left visible. Nearest-rank p95 over all 12
observations including the warm-up rep is 77 ms; over the 11
post-warm-up observations it is 19 ms. The originally reported
"p95 19" describes the post-warm-up population only.
(b) INDEFINITE-SCRIPT SHUTDOWN LIMITATION, recorded as an accepted
limitation for this activation: an indefinitely executing script
preventing termination is an UNTESTED, UNRESOLVED resilience
concern. No test in this programme runs a truly indefinite script
against shutdown, navigation-settle completion, or context
retirement; the Item 4 observation (a finite 240 s script
deferring a new page's settle completion while the UI stays
responsive) is the nearest evidence and does not settle the
indefinite case. Accepted as a recorded limitation; it is not
claimed resolved.
(c) The Gate B residual (+40 MB / +1 thread across the extended
lifecycle stress) stays recorded as an OBSERVATION, not a blocker,
exactly as Report 9 left it (see the Gate B table above: the
no-accumulation row passes with its warm-up note).

### Gate D completion verdict

| Item | Verdict |
|---|---|
| 1. Section 7 regime-awareness + full suite at production default | HARNESS DONE (both regimes certified where reached; main regime fully green 1558/0) - FULL-GREEN AT PRODUCTION DEFAULT **BLOCKED by a genuine product defect** (JsExecutionOwner Dispose race, above) |
| 2. Chrome comparison suite | PASS - 25/26, only the known Times metrics difference |
| 3. Per-fixture scroll verdicts | PASS - both fixtures clean |
| 4. Native-UI acknowledgement boundary | PASS - debug-endpoint artefact; native UI prompt; settle deferral = recorded limitation 6(b) |
| 5. Engine revision resolvability | PASS - 70b61f4 resolves from the remote via the normal procedure |
| 6. Record corrections | DONE - (a) populations stated, originals visible; (b) limitation recorded; (c) residual stands as observation |

**NOT ALL activation conditions are met.** Five of six items
pass; Item 1's full-green certification is blocked by the
JsExecutionOwner disposal defect, which must be fixed in product
code (outside this pass's change set) and the candidate-default
suite then re-run green end to end - at which point sections
94-97 will also be exercised in the claimed regime for the first
time and the two flagged section-95 sites corrected if the run
exposes them. The activation landing itself remains the user's
separate authorisation in any case. The "What remains unproven"
list above is superseded by this section for its first three
bullets (section 7 harness change: made; comparison suite:
re-run; per-fixture verdicts: obtained) and stands for the rest.


## Gate D completion - disposal fix + candidate-default full-suite run (2026-12-03, after Report 9)

This pass removes the one blocker the Gate D completion pass left:
the JsExecutionOwner disposal race (a genuine product defect, run
gd-cand9). No commits or pushes were made; the parent lands. The
user's main checkout and the Tier-3 checkouts were not touched.

### The fix (product code: src/Nct.Browser.Core/JavaScript/JsExecutionOwner.cs)

Shape chosen: the loop thread owns the signal handle's lifetime,
plus the loop's two waits treat a disposed signal as an exit
signal. Dispose() no longer disposes the handle at all when a
thread exists: Stop() runs as before (flag, signal, bounded 2 s
join), and the handle is disposed exactly once - arbitrated by an
Interlocked claim (DisposeSignalOnce) - either by Dispose() when
no thread was ever started, or by the owner thread itself in
Loop's finally, as its final act. The loop's finally also moves
the state to Retired when a stop was requested, so a thread that
outlived the join leaves the state Retiring (honest) and reaches
Retired when it actually exits. Both WaitOne calls (phase 1 and
phase 2) now catch ObjectDisposedException and exit the loop,
consistent with how the loop already treats disposed engine
objects; nothing is swallowed more broadly than that.

Why this shape: it makes the invariant hold by construction -
after Dispose returns, no owner-thread code can touch a disposed
handle, because the handle is not disposed until the only thread
that waits on it has finished (a dead thread's finally has run),
and an owner that outlives the bounded join disposes it itself on
exit and exits cleanly. The pre-fix code disposed unconditionally
after the join; the guards alone would have left disposal racing
a live thread's waits as a design, so the lifetime transfer is
the primary fix and the guards are the second layer. File
SHA-256 before C89DEC5E...3A3B, after 2DD45B6B...1CB28
(+65/-7 lines).

### The regression (Checks section 107k, Checks/Program.cs only)

Deterministic construction, run 3 times per suite run: an owner
claims, a queued host callback blocks on an event the test holds,
Dispose() is called while the owner is provably inside the
callback - the measured Dispose elapsed was 2004/2006/2011 ms
(the full bounded join) with IsRunning still true and the state
Retiring - then the callback is released and the owner must exit
on its own and reach Retired. A 60-cycle rapid-lifecycle stress
(owners disposed pre-claim, in the phase-1 wait, and in the
phase-2 wait on a far timer) follows, with an AppDomain
unhandled-exception recorder asserted empty at the end. 16 new
ok lines (107k x16). The scenario executed in three full suite
runs in this pass (gd2-main, gd2-cand2, gd2-main2 below): 9 held
constructions and 180 stress disposals, no unhandled exception,
no process death. Final Program.cs SHA-256 925D6855...AF31.

### Section 95 corrections (Checks/Program.cs only)

The first rebuilt-candidate run (gd2-cand) advanced past every
previously corrected section and stopped at the first flagged
section 95 site, exactly as the completion pass predicted:
"95: a page reports its own unhandled rejection" - a fixed
pump-then-assert; in the claimed regime the pump only signals
and the owner delivers asynchronously. Both flagged sites (the
nav-a95 and nav-b95 view-level delivery checks) were corrected
the same regime-aware way as the completion pass's other sites:
a bounded poll (300 x 10 ms) on the evaluated outcome, the pump
retained as signal, the contract and the check count unchanged.
No product code was touched for these; they were harness
assumptions, not defects.

### The candidate, rebuilt

C:\dev\nct-r9-candidate was moved from its Gate D base (73c9125 +
copied files) to the landed main HEAD 9cf93a8 (engine 70b61f4)
plus exactly two deltas, verified by diff: (1) the fixed
JsExecutionOwner.cs above (hash-identical to the integration
worktree's), and the corrected Checks/Program.cs (hash-identical
in both worktrees, 925D6855...AF31); (2) ONLY the three default
flips in BrowserPageView.cs (SnapshotPaintEnabled,
OwnerPumpEnabled, OwnerInputEnabled now read != "0"), with the
same doc-comment wording as the Gate D candidate. Before the
move, the old candidate's delta was verified fully contained in
landed main (MainPage.xaml.cs and Program.cs byte-identical to
9cf93a8; BrowserPageView.cs differing only by the flips), so
nothing was lost. Bins were cleaned and rebuilt; the git-ignored
native set was already in place (JavaScriptCore.dll SHA-256
55FE02DF...57584CF41).

### The completed Gate D run (candidate, production defaults)

Run gd2-cand2, NCT_* verified unset at User, Machine and Process
level: App build exit 0, Checks build exit 0, **Checks exit 0 -
1576 ok / 0 failed**, ParityChecks build + run exit 0. Binaries:
candidate Checks exe C:\dev\nct-r9-candidate\src\Nct.Browser.
Checks\bin\Release\net10.0\Nct.Browser.Checks.exe SHA-256
BC3F6889...C6C3 (apphost stub), Checks DLL 696A0719...5EA5,
candidate App exe SHA-256 9FC96A15...839, JavaScriptCore.dll
55FE02DF...57584CF41.

- Sections 94-97 executed in the claimed regime for the first
  time, at full counts: 94 x43, 95 x58 (including both corrected
  delivery checks), 96 x16, 97 x30. Section 98 x65.
- All other sections at their established counts (102 x4, 104 x3,
  105 x11, 106 x16, 107 x33 incl. 107k x16, 108 x9, 109 x15,
  110 x3, 111 x10, 112 x10, 113 x30, 114 x27, 115 x17).
- The total is 1576 against the off regime's 1574 on the same
  harness: the +2 is section 7, whose claimed-regime branch emits
  12 ok lines against the off branch's 10 (the three reload-claim
  scenario checks), verified by per-section counts of both runs;
  every other probed section is count-identical across regimes.

Companion runs on the same harness: the integration worktree
(current production defaults, off regime) ran green twice -
gd2-main and gd2-main2, each Checks exit 0, **1574 ok / 0
failed**, ParityChecks exit 0 (Checks DLL A77124E2...22FCB) -
so the fix and the section 95 correction regress neither regime.

### Feature-disable fallback, re-verified on the candidate binaries

Run gd2-fallback (sb-own discipline; candidate App exe
9FC96A15...839): one launch with NCT_OWNER_PUMP=0,
NCT_SNAPSHOT_PAINT=0 and NCT_OWNER_INPUT=0 all set, short.html:
0 owner-started lines, 0 snapshot paints, 0 queued clicks in the
log slice; the debug /click answered in 49 ms in the synchronous
shape {"ok":true,"defaultPrevented":false,"followedLink":null}
with no queued marker; 0 exception lines; instance reaped by the
manifest discipline. Synchronous behaviour is observably restored
from the same binaries, per feature, as in Gate D test 9.

### Verdict

**ALL activation conditions are now met.** The Gate D completion
table stands with Item 1 now closed: the disposal defect is fixed
in product code with a deterministic regression, and the full
Checks suite has run green end to end at candidate production
defaults (1576 ok / 0 failed, ParityChecks 0), with sections
94-97 exercised in the claimed regime for the first time and the
disable fallback re-verified on the rebuilt binaries. Items 2-6
of the completion pass are unchanged. The activation LANDING
itself - flipping the three defaults on main - remains the
user's separate authorisation, exactly as before; nothing in
this pass landed or pushed.


## Gate D test-isolation correction (advisor's ruling on the completion report)

The advisor's Gate D completion ruling - the first made from direct
repository inspection - concurred that every activation condition
was met, with ONE further correction, verified in the committed
source at 3fbf0e8: several Checks sections temporarily override the
static feature switches (BrowserPageView.OwnerPumpEnabled,
SnapshotPaintEnabled, OwnerInputEnabled) and restore them to a
HARDCODED false instead of their incoming values (cited: Program.cs
lines 6406, 6517, 6582, 7276, 7523, 7652). Harmless while the
features default off; once the defaults flip on, any such site
silently changes the regime every later section inherits, so an
unset-environment run would no longer mean the production-default
regime throughout. This pass makes the correction (Checks harness
only; no product code, no behavioural assertion changed) and
re-verifies both regimes.

### Census - every temporary override of mutable global state in Checks/Program.cs

Feature switches (all on BrowserPageView, public static fields,
env-initialised):
- Snapshot sections 102, 104, 105, 106: 25 sequential toggles of
  SnapshotPaintEnabled inside the section bodies (the deliberate
  on/off comparisons are the tests); each section's exit state was
  hardcoded false (last assignments at 6020, 6083, 6199, 6406 -
  6406 is the advisor's cited site).
- Section 107 view-level block: set true, finally restored false
  (6517, cited).
- Section 107i/j block: set true, finally restored false (6582,
  cited).
- Section 110 scenario function RunDynScenario110 (runs both
  configurations): set from its parameter, finally restored false
  (6899).
- Section 110 navigation-during-import loop: set from its loop
  variable, finally restored false (6941).
- Section 113 phase 3 flag matrix: owner+snapshot set from the
  cell tuple, finally restored both false (7276, cited).
- Section 113 phase 4: snapshot set true, finally restored false
  (7312).
- Section 114 part B: owner+input set true, finally restored both
  false (7523, cited).
- Section 115: owner+input set true, finally restored both false
  (7652, cited). Its post-finally tail (the owner-off delivery
  checks) RELIED on the leaked false - see below.
- FragmentIndexEnabled: never assigned anywhere in the harness
  (read only, e.g. section 7's regime selection) - no site.

Other mutable global state:
- Section 113 layout hooks (BrowserPageView.RelayoutEnteredHook /
  RelayoutPublishingHook, static fields, default null): set at
  7162, 7204 and (phase 4) 7293/7294; restored to null inline at
  7182, 7213, 7309/7310.
- Section 45: process environment variables NCT_WORK_SCHEDULER and
  NCT_WORK_SCHEDULER_PRIORITY set inside try blocks and restored to
  null (deleted) in finally (2654-2659) - the incoming value, if
  any, was discarded.
- Instance-level hooks (a scheduler's BeforeRegisterHook, a
  fetcher's MethodResponder, an engine's ModuleSourceProvider) are
  per-object and discarded with their objects - not global state,
  no leak, unchanged.

### The correction

Save/restore discipline everywhere, restoration in finally wherever
the site has (or gains) one:
- Every finally that restored a switch to false now restores the
  value saved immediately before the override (sections 107 x2,
  110 x2, 113 phases 3 and 4, 114, 115).
- Sections 102/104/105/106 had no try/finally: each now saves the
  incoming snapshot value at entry and wraps its body in try/finally
  restoring it at exit. Their internal toggles - the deliberate
  configuration-specific test steps - are untouched.
- Section 113's three hook sites save the incoming delegate and
  restore it (the incoming value is the null default today; the
  discipline no longer depends on that).
- Section 45's env vars save the incoming string and restore it in
  finally (restoring null deletes, which reproduces an absent
  incoming value exactly).
- Section 115's tail is the one behavioural subtlety: its owner-off
  checks must run with owner+input OFF, which the old code obtained
  from the finally's hardcoded false. The tail now establishes the
  off configuration explicitly (saving the incoming regime first)
  and restores it after its last check. In the production-default
  regime this is the difference between the tail testing what it
  claims to test and silently testing the queued path.

Guard: the four switches are captured once at suite start
(suiteStart* values, immediately after the Check helper), and a new
CheckSwitchIsolation assertion verifies all four still hold those
values at six ordinary section boundaries after the override-heavy
sections: before 107, before 108, before 111, before 114, before
115, and after 115. A future leak now fails loudly at the boundary
after the section that caused it. The guard adds exactly 6 ok lines
to each regime's total; no other count changes.

### Verification - both regimes, full suite

Run gd3-int (integration worktree at 3fbf0e8 + this correction;
current production defaults, NCT_* unset at process/user/machine
level; Checks exe C:\dev\nct-integration\src\Nct.Browser.Checks\
bin\Release\net10.0\Nct.Browser.Checks.exe, SHA-256
FB291C77...5B3F; Checks DLL 53F9B456...5AB9; JavaScriptCore.dll
55FE02DF...57584CF41): build exit 0, Checks exit 0 in 128.7 s -
**1580 ok / 0 failed** (the off regime's 1574 + the 6 guard lines),
ParityChecks exit 0. All six isolation lines pass with the off
values (owner/snapshot/input False, index True - the index has
been default-on since Report 8).

Run gd3-cand (candidate worktree C:\dev\nct-r9-candidate updated to
the corrected tree - Program.cs SHA-256 2DA0E668...5855, identical
to the integration worktree's corrected file; JsExecutionOwner at
the landed fix 2DD45B6B...1CB28 - plus ONLY the three default flips
in BrowserPageView.cs, verified by diff; NCT_* unset): build exit
0, Checks exit 0 in 134.3 s - **1582 ok / 0 failed** (the candidate
baseline 1576 + the 6 guard lines), ParityChecks exit 0 (candidate
Checks exe BC3F6889...C6C3 - the same apphost hash as the Gate D
run, as expected; Checks DLL 0B49B5B3...152; JavaScriptCore.dll
55FE02DF...57584CF41). All six isolation lines pass in the claimed
regime with owner/snapshot/input/index all True/True - the direct
proof that ordinary sections now run in the intended default regime
throughout, which the pre-correction candidate run (1576) could not
claim for the sections after each override site. Sections 94-97
execute in the claimed regime at full counts (94 x43, 95 x58,
96 x16, 97 x30); section 107 prefix count 34, section 115 x17, as
in the off regime. No leftover browser/checks processes after
either run.

### Found hazard, recorded only (not fixed in this pass)

Per the same ruling: the committed tools/compare/run-wpt-lines.ps1
still stops processes by name - line 9 is
`Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Stop-Process -Force`
(line 10 does the same for chrome, path-scoped to chrome-for-testing).
That is the name-based force-stop pattern this programme retired
after the 2026-12-03 12:00 incident in favour of verified
PID/path/start-time ownership (sb-own.ps1). Running that script
while the user's own browser window is open would kill the user's
session. Recorded here for the user's separate disposition; the
script is untouched by this pass.

### Verdict

The test-isolation correction is complete and both regimes are
green end to end with it. **The activation checklist is complete
again, now including this correction**: the candidate evidence for
the combined activation (owner + snapshot + owner-input default-on,
independent opt-outs retained) stands at 1582 ok / 0 failed with
the regime provably maintained between sections. The activation
LANDING itself remains the user's separate authorisation; nothing
in this pass landed or pushed.

## Combined activation — landed (2026-12-04)

Decision basis: the user delegated the activation decision and the
decision was ACTIVATE, taken after every advisor condition was met —
Gates A–D complete; the JsExecutionOwner disposal correction landed
(58c8ef3) with its section 107k regression; the section 7 regime-aware
harness correction landed separately (5be57c4); and the advisor's
final test-isolation correction landed (e4476df, record 1623333) with
both regimes green. This section records the landing itself.

### The activation commit

`e717167eb0fa41dd75b5743c405630cda139ac36` — "Combined activation:
owner pump, snapshot paint and owner-input default-on (scrolling
programme)". One file, three expressions: in
src/Nct.Browser.Rendering/BrowserPageView.cs the initialisers for
SnapshotPaintEnabled, OwnerPumpEnabled and OwnerInputEnabled change
from `Environment.GetEnvironmentVariable(...) == "1"` to `!= "0"`,
mirroring the NCT_FRAG_INDEX default-on shape (bd0e250). Each switch
keeps its independent opt-out: setting its variable to exactly "0"
disables it. No other product change rides in the commit (verified by
diff before committing: 1 file, 3 insertions, 3 deletions).

### Landed-tree gates (production-default environment)

Run on the exact activation tree (browser e717167, engine 70b61f4),
NCT_* unset at process, user and machine level, explicit worktree
paths, Checks build and run as separate steps: Checks build exit 0,
Checks run exit 0 — **1582 ok / 0 failed** (the claimed-regime count;
zero lines beginning "FAIL"), ParityChecks build exit 0 / run exit 0.
All six isolation-guard lines pass, each reporting owner, snapshot,
input and index as True/True — ordinary sections provably execute in
the production-default regime throughout. Checks exe SHA-256
B344C0F1...62D8E; JavaScriptCore.dll 55FE02DF...57584CF41 (the custom
production build, identical in the native directory and the Checks
output).

### Opt-out verification (landed binaries)

App Release build of the activation tree (exe SHA-256
C7E2B884...E5DF58, JavaScriptCore.dll 55FE02DF...57584CF41), sb-own
ownership discipline, fixtures served on 127.0.0.1:8079:

- All three opt-outs =0, short.html: owner-started 0, snapshot paints
  0, queued clicks 0; debug /click answered in 48 ms in the
  synchronous shape `{"ok":true,"defaultPrevented":false,"followedLink":null}`;
  0 exceptions. Synchronous behaviour is observably restored from the
  same binaries that default to on.
- Owner =0 only (snapshot and owner-input left at their new
  defaults), short.html: owner-started 0, /click 47 ms in the same
  synchronous shape, queued clicks 0. The owner switch remains
  independent — with no owner running, owner-input has nothing to
  queue to and input stays synchronous.

### Behavioural spot-check at production defaults

gate-timer-8000.html (an 8 s busy timer callback), no feature
variables set: the owner started (1 owner-started line); 6 snapshot
paints were logged while the callback executed; a debug /click issued
inside the busy window was acknowledged in 221 ms in the queued shape
`{"ok":true,"queued":true}` (1 queued click logged); a screenshot
request inside the window was served in 700 ms (557,540 bytes). The
pre-programme baseline for a click into an 8 s callback was 14,907 ms
(Report 6). 0 exceptions; the instance was reaped under its manifest.

Process note: the first bench driver exited when its second launch
was refused by the ownership discipline — a foreign instance from the
parallel Tier-3 parity session was running at that moment. The
refusal is the discipline working as designed; modes B and C were
re-run under a wait-for-free-window driver. No foreign instance was
touched at any point, and all three activation bench instances were
reaped under their own manifests (this pass's leftover instances: 0).

### What this closes, and what it does not

This closes the **scrolling architecture workstream**: the execution
owner, snapshot paint, owner-routed input and the spatial fragment
index are all production defaults now, each with an independent =0
opt-out, on the evidence of Gates A–D. The wider **responsiveness
programme remains open**: resize / individual layout cost (the
principal remaining performance workstream; WS4 still awaits the
user's separate execution authorisation), the user's manual
thumb-drag verification on both axes, 150% display-scale coverage,
direction-reversal and diagonal resize measurements, the unresolved
spin incident, and indefinite-script (non-cooperative document)
resilience. No Release build has been published.

> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 39 / PARTIAL 9 / OPEN 10 / SUPERSEDED 7 / UNVERIFIED 3 (of 68 entries).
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
> Note: fixture tolerance stays 1px; page-level acceptance is
> the staged foundation band, 8px (see the reconciliation
> record, FORM DRIFT 6).

# Headless layout comparison (built 2026-12-02)

The headless binary compares its layout against headless Chrome
for Testing directly — no live app, no debug server, no
pre-launched Chrome.

## Flags

- `--width <px>` / `--height <px>` — the layout viewport for both
  browsers (height default 768; previously headless laid out at a
  fixed default height).
- `--layout <json>` — this browser's boxes in the AI Live Editor's
  schemaVersion-2 snapshot format (document coordinates).
- `--chrome-layout <json>` — Chrome's boxes in the same format,
  produced by evaluating the editor's own in-page capture in
  Chrome (see below).
- `--layout-compare <json>` — both dumps plus the joined report.
  Exit code 1 when any compared box is disjoint, missing on one
  side, or beyond tolerance; 0 when clean.
- `--chrome-path <chrome.exe>` — Chrome location override
  (default: NCT_CHROME_PATH, then C:\dev\chrome-for-testing\*, then
  an installed Chrome).
- `--layout-tolerance <px>` — per-component (dx, dy, dw, dh)
  tolerance for the within/beyond split; default 1.

## How the two sides are made comparable

- Chrome runs headless (`--headless=new`) in a throwaway profile;
  its layout viewport is pinned with
  Emulation.setDeviceMetricsOverride to exactly the requested
  W x H at scale factor 1. The report carries both viewports and
  a viewportMatch flag.
- The JavaScript evaluated in Chrome is the AI Live Editor's own
  capture (captureLayout + cssPath + LAYOUT_STYLES from
  src/vite-plugin/client/page-bridge.js), extracted verbatim into
  src/Nct.Browser.App/LayoutCapture.js and embedded in the app
  binary, so the comparison uses the same layout information the
  editor's tooling uses — same stableId rule (element id, else a
  cssPath capped at 8 segments), same positive-area filter, same
  2,000-element cap.
- This browser's dump mirrors that capture over the fragment
  snapshot: per element, the union of its fragments' border boxes
  in document coordinates; the root element is excluded, as in
  the in-page capture (it scopes at documentElement).

## Report shape

Per compared box: stableId, tagName, **intersects** (the binary
intersection result — whether the two browsers' boxes for the
same element overlap with positive area), intersectionArea,
withinTolerance, the delta (dx, dy, dw, dh), and both rects.
Summary: compared / intersecting / disjoint / withinTolerance /
beyondTolerance / onlyInNct / onlyInChrome / element counts /
truncation flags. Elements sharing a stableId are joined in
document order.

## Verification (2026-12-02, rig, Debug build)

- conformance-flex.html @1024x768: 45 compared, 45 intersecting,
  0 disjoint, 0 missing, 0 beyond tolerance, exit 0.
- metrics-fixture.html @1024x768: 121 compared, 121 intersecting,
  4 beyond tolerance (the known Times New Roman drift, as small
  deltas rather than disjoint boxes), exit 1.
- example.com @1280x800: 9 compared, all within tolerance;
  4 elements only in Chrome — the page's inline SVG children
  (svg>g, svg>path, svg>g>use, id:q): this browser boxes the svg
  root but not its child elements. Recorded as an observed gap.
- slashdot.org @1280x800: 773 compared, 198 intersecting,
  575 disjoint, 86 missing on one side — the binary column
  separates "box exists but is somewhere else" (e.g. Chrome's
  off-canvas elements at x=-9986 placed at x=0 here) from small
  metric drift at a glance.

## Boundaries

- Chrome settle is loadEventFired + readyState complete + a
  500 ms grace; script-heavy pages can still be mid-flight.
  Treat live-page numbers as captures, not fixtures.
- Computed styles are captured on neither side in this version
  (includeComputedStyles is off); the comparison is boxes only —
  layout first, per the programme's order.
- Duplicate stableIds (repeated ids, or cssPaths colliding past
  the 8-segment cap) join in document order; heavily duplicated
  subtrees can mispair.
- The existing tools/compare suite (compare.py against the live
  app and a windowed Chrome) is unchanged and remains the
  per-page conformance gate; these flags are the headless,
  self-contained path.

## Follow-through: the Slashdot disjoint investigation (2026-12-02, advisor-directed)

The advisor's order: classify the 575 disjoint before assuming one
cause; reduce the article-header case first; fix the earliest
general cause; re-run the same comparison and report
disjoint-to-intersecting movement; keep the other buckets as
separate residuals.

Classification of the baseline report (773 compared, 575 disjoint):
415 (72%) small-offset near misses on narrow boxes, drifting
cumulatively along rows; 156 (27%) vertical displacements over
200px in the article stream; 2 far off-canvas; 2 horizontal over
200px. Three causes were confirmed and fixed, all in the engine:

1. **font-size inheritance compounded per level** (Cascade.cs,
   ResolveStyle). The cascade stored the raw declared string
   ("1.1em") in the computed style; font-size is inherited, so each
   descendant re-resolved the factor against its own parent. The
   computed px value is now baked into the stored style, the same
   treatment line-height already had. Slashdot's h2 (1.1em) titles
   measured 1.21x too wide two levels down.
2. **Line breaks taken between an inline element's edges and its
   content** (DocumentLayout.cs LayoutRun; InlineFormatting.cs;
   Scaffolds/LineBuilder.cs; Scaffolds/DynamicScaffolds.cs). An
   inline element's margin/border/padding are separate line items
   (edge items); the breakers broke freely at them, so an element
   whose edges alone exceed the line width — Slashdot's .extlnk is
   a 14px inline-block holding a link with 15px side margins —
   stacked its content a line per piece, and the inline-block's
   baseline (its last line box) dragged the containing line box
   down with it. A NoBreakBefore flag now glues each start edge to
   the element's first content item (through any pure-hang gap
   item left by a collapsed space) and each end edge to its last
   item, through all three breakers. ParityChecks gained glue
   assertions for FlowScaffold and LineBuilder; the compare suite
   gained testpages/edge-glue.html.
3. **position:relative offsets were ignored on inline elements**
   (DocumentLayout.cs LayoutRun). Block boxes shift through
   BoxLayout.OffsetX/OffsetY; inline elements never applied theirs
   (Slashdot's .story-title sits 15px left of Chrome). The offset
   is now recorded per inline element in Collect and folded into
   the run's per-item shifts over every part the element
   registered, so nested relative inlines accumulate.

Fixture evidence (headless layout-compare, 1024x768): the reduced
article header (real markup, subset CSS) went h2 92px to 29px =
Chrome; the full-stylesheets fixture (real article + classic.css +
app.css) went h2 93.8 to 29.45 vs Chrome 29.44. Live Slashdot
re-capture: every sampled article header now has height delta 0.0
against Chrome (was +73). The live aggregate counts are NOT a
like-for-like before/after — the front page's story list rotated
between captures (753 compared vs 773; different stories), so the
disjoint total is dominated by whichever residuals the current
page happens to carry.

Gates with all three fixes: Checks sections 1-92 = 939 ok /
0 failed; ParityChecks exit 0; staircase 7/7; comparison suite
25/26 — the full run plus a single-page re-run of edge-glue
through the same suite path after its text was adjusted (see
the space residual below) — with metrics-fixture (the known
Times New Roman drift) the only failure.

Still open from the classification (separate residuals, not
absorbed by these fixes): the poll box containment divergence
(#poll-content 20px here vs 530 in Chrome; #pollBooth 1108 vs
447); a body-level iframe at the 150px default replaced height
vs 1px in Chrome; the two far off-canvas boxes; the remaining
small-offset near misses; an inline-element box residual — a link
whose text is " (nerds.xyz) " (spaces inside the element) reports
~6.7px wider here than in Chrome: the word itself measures
exactly (59.34 both), the difference is the two collapsible
spaces, which Chrome trims/hangs at the element's edges while
this engine counts them into the element's union (the suite
fixture therefore uses the space-free text; the behavior itself
is recorded here, unfixed); and a CSS parser recovery
divergence — a stray } in classic.css
makes the following rule's selector invalid here while Chrome
recovers it (that rule is .message.notice, unrelated to the
headers). The advisor's queue after this: the Tom's fwcdn module
wait, then the live-only location failures.
---

## 2026-12-04 — audit of the headless compare tooling + fix pass (YouTube parity programme, step 1)

Worktree `C:\dev\nct-parity` at browser `3fbf0e8` / engine
`70b61f4`, uncommitted. Controlled fixtures live in the worktree
scratch (`scratch-audit\fixtures\`, served on 127.0.0.1:8931);
baseline raw outputs in `scratch-audit\baseline\`.

### What the tooling did before this pass (audited from source + runs)

- `--layout` (NCT dump): navigated, relayouted once at the
  requested size, dumped. NO settle of any kind after
  `NavigateAsync` returned — the pipeline runs scripts through
  load dispatch, but post-load task work (timers, fetch
  continuations, rAF), late images and late fonts were never
  pumped in headless mode.
- `--chrome-layout`: Chrome for Testing over CDP — Page.navigate,
  loadEventFired (90 s), readyState poll, FIXED 500 ms, then the
  ALE page-bridge capture script (`LayoutCapture.js`, a verbatim
  extraction): `getBoundingClientRect()` + scroll offset.
- `--layout-compare`: matched by `stableId` (`id:<id>` else
  `path:<css path>`, 8-ancestor cap), compared rects directly,
  tolerance 1 px.
- Geometry categories were MIXED: Chrome's rect is the
  TRANSFORMED client bound; NCT's rect was the union of fragment
  BorderBoxes (UNTRANSFORMED layout box). Any transformed element
  compared unlike against unlike.
- Both sides capped at 2,000 elements with ASYMMETRIC truncation
  semantics (Chrome counted zero-area nodes; NCT counted
  positive-area boxes).
- The comparator's parser substituted 0 for any missing or
  non-numeric rect component and silently skipped records
  without a string stableId. The final outcome IGNORED viewport
  mismatch and both truncation flags: a 2,500-element page
  "passed" (exit 0) on a silent 2,000-element prefix.
- Viewport discipline was nominal: dumps recorded the REQUESTED
  size; Chrome's classic scrollbar made its effective layout
  width 15 px narrower on overflowing pages while
  `viewportMatch` reported true (baseline `long.html`: every one
  of 203 compared boxes off by exactly dw=+15).
- NCT capture read `view.Document` and `view.Layout` as separate
  properties — under the owner architecture the document can
  mutate between (and during) the two reads; nothing detected a
  torn capture.
- No user-agent control: NCT presents `NctBrowser/0.1`; Chrome
  presents its own UA. Servers that vary by UA (YouTube) serve
  the two engines different page states and the tool reported
  the difference as an ordinary mismatch.
- Exit codes: unclean compare = 1; ANY failure (navigation
  refused included) = 1 via the top-level catch, with no dumps
  and no compare file. A refused connection and a genuine
  mismatch were indistinguishable.

Baseline evidence (old tooling, Release build): static 7/7 pass;
script-heavy 5 vs 8 elements (post-load boxes missing on the NCT
side); fonts-slow beyond tolerance (fallback metrics captured);
images: the 3 s-delayed image absent from the NCT dump;
long: constant +15 width error; many: silent-prefix pass;
transforms: exactly the 5 transformed elements beyond tolerance;
mutation: NCT 2 elements vs Chrome 42; youtube.com (1280×800):
compared=1 — NCT captured the pre-app skeleton (205 elements),
Chrome the app shell (103) — different served states reported
as "1 beyond tolerance, 306 missing".

### Advisor findings (2026-12-04 consultation) — disposition

1. GEOMETRY SEMANTICS — CONFIRMED in source (Chrome gBCR vs NCT
   BorderBox union). FIXED: every element in both dumps now
   carries two labelled categories — `layoutRect` (layout border
   box) and `rect` (transformed client bounds) — and the
   comparator only ever compares like with like (see contract
   below). DOMSnapshot evaluated as an additional source:
   REFUTED for geometry — on the controlled transforms fixture,
   Chrome 158's DOMSnapshot `bounds` equalled gBCR exactly on
   every case (it IS the transformed client bound) and carries
   no untransformed layout geometry; its tree is the composed
   (flattened) tree, a different identity space than either
   engine's light DOM. Not adopted in this revision; the hybrid
   CDP design (DOMSnapshot for structure/shadow/styles, CDP
   frame/target info for browsing-context identity, JS capture
   for client rects, NCT internal capture for fragments) is the
   recorded phase-2 direction.
2. COHERENT NCT CAPTURE — CONFIRMED (separate Document/Layout
   reads). FIXED: capture now takes ONE committed bundle —
   `BrowserPageView.LayoutCaptureSnapshot` returns the document,
   the `PageContext.CommittedState` (layout, styles, composed
   transforms, …) and the document version that layout was
   computed from, from a single context read; the dump walk
   verifies the version before and after and throws
   `IncoherentCaptureException` on any change; the headless
   driver retries relayout+capture up to 3 times, then the run
   is incomplete. Never a torn dump presented as sound.
3. SETTLE — CONFIRMED (load event + readyState + fixed 500 ms on
   the Chrome side; nothing on the NCT side). FIXED with the
   three-mode contract `--settle load|stable|marker` (below).
   A settle timeout yields verdict INCOMPLETE (exit 2), never a
   parity verdict.
4. MATCHING — CONFIRMED (id/path identity, 8-level cap,
   duplicates joined by document order unverified). FIXED to
   staged correspondence: strong (unique both sides + tag
   agreement), order (duplicates paired in document order, tag
   AND parent must agree), ambiguous (reported, neither compared
   nor counted missing), missing. Parent disagreement on a
   strong match is flagged on the row, not silently absorbed.
   Identity is now tree-scope-aware in design: both captures are
   the top document's LIGHT DOM (shadow trees are not entered by
   either side — verified: the engine never parents shadow roots
   into the light tree, matching `querySelectorAll('*')` scope),
   and dumps carry `treeScope: "light-dom"`. FRAME SCOPE is part
   of the identity design going forward (user decision
   2026-12-04: iframes/embedded content are in scope for the
   programme): dumps record embedding elements in `frames[]`
   with `internalsCaptured: false`, and every report states its
   coverage explicitly. Full frame-internal capture (frame
   document identity, frame-local coordinates + top-level
   mapping) is phase 2 of the programme, not this step.
   No geometry is used as a matching criterion; no IDs are
   injected into any document.
5. FALSE-SUCCESS RISKS — CONFIRMED (zero substitution, silent
   skips, outcome ignoring viewport/truncation). FIXED: strict
   parsing (a malformed record is counted and listed, never
   zero-filled); distinct verdict classes with distinct exit
   codes (contract below); a tool failure during a requested
   comparison writes a failure report (verdict incomplete) and
   exits 2.
6. THE 2,000-ELEMENT CAP — CONFIRMED both sides, asymmetric
   semantics. FIXED: cap removed (`--layout-max-elements <n>`,
   0 = unlimited default); Chrome's `truncated` now means a
   positive-area element was actually omitted; NCT stableId
   computation is a single pass with precomputed sibling totals
   (was: re-enumeration of same-tag siblings per element —
   quadratic on wide trees).
7. METRICS — ADOPTED: intersection + 1 px tolerance kept;
   added matched/strong/order/ambiguous/missing counts,
   per-category (layout/client) compared/intersecting/disjoint/
   within/beyond, absolute edge-error median/p95/max, IoU (mean
   + count below 0.5), first divergent ancestor + top divergent
   subtree clusters, viewport-visible vs offscreen split.
8. ACCEPTANCE SUITE — RUN (results below).

### The tooling contract after this pass

- GEOMETRY: two categories per element, both sides.
  `layoutRect`: NCT = union of the element's fragment border
  boxes; Chrome = offsetParent-chain reconstruction in the
  capture script (offsetLeft/Top accumulated with
  clientLeft/Top border correction; omitted — never faked —
  when the chain does not resolve to the document root, e.g.
  SVG subtrees, fixed-position subtrees). `rect` (client
  bounds): Chrome = getBoundingClientRect + scroll; NCT =
  fragment border boxes mapped through the COMMITTED composed
  transform map (the same map painting and hit-testing use) and
  unioned. The verdict is taken from the layout category when
  at least half the matched pairs carry it on both sides, else
  the client category; the report names the primary category
  and always reports both.
- SETTLE (`--settle`, `--settle-timeout` seconds, default 30,
  `--settle-marker`): `load` = load milestone + quiescence
  (Chrome: load event + readyState complete + zero in-flight
  network requests sustained 500 ms; NCT: script-task pumping
  until the queue is idle and the document version is stable
  500 ms). `stable` = milestone + geometry stability (Chrome:
  in-page hash of element count + all client rects unchanged
  600 ms; NCT: layout fragment hash stable across probes after
  300 ms quiet). `marker` = a completion marker observed
  (`js:<expr>` or `css:<selector>`) + the stability phase.
  Each dump records its settle outcome/mode/elapsed; a timeout
  on either side makes the verdict INCOMPLETE.
- VIEWPORT/DSF: Chrome is launched with `--hide-scrollbars` so
  its effective layout width equals the requested width (NCT
  scrollbars are overlay). Both dumps record the EFFECTIVE
  layout viewport (Chrome: documentElement.clientWidth/Height)
  and the presented user agent; an effective-viewport or DSF
  mismatch is verdict INVALID. DSF is pinned to 1 on both sides
  (NCT hardcodes 1; Chrome via device-metrics override +
  `--force-device-scale-factor=1`).
- IDENTITY: `--user-agent <string>` pins BOTH engines to one UA
  (NCT via `PageFetcher.UserAgentOverride`, applied before the
  view exists and honoured by the fetcher and
  `navigator.userAgent`; Chrome via `Emulation.setUserAgentOverride`).
  Dumps record the UA actually presented; a UA divergence
  between the dumps is reported in `pageStates`.
- VERDICTS + EXIT CODES: pass = 0; mismatch = 1; partial
  (either side truncated — a sound comparison of a stated
  subset) = 1; invalid (unparseable/malformed dumps, effective
  viewport or DSF mismatch, an empty side) = 2; incomplete
  (settle timeout, ambiguous correspondence, tool failure) = 2;
  incomparable (zero matched pairs, or pairs below half the
  smaller side — the engines were not looking at the same page
  state) = 2. The report's `verdict.reasons[]` always says why.
- OFFLINE MODE: `--nct-dump <f> --chrome-dump <f>
  --layout-compare <f>` compares two existing dumps with no
  page load (replay, regression, adversarial cases). Pre-revision
  dumps remain readable: missing layoutRect/settle/viewport
  fields degrade to the client category and requested-viewport
  comparison, with the degradation noted in the reasons.
- COVERAGE: every report states `coverage.documentsCaptured`
  and `frameInternalsCaptured` — in this revision, metrics
  cover the top document's light-DOM tree only; frame embedding
  elements are captured (their geometry compares), frame
  internals are not.

### Known limits (recorded, not hidden)

- Boxes only. Computed styles are captured on neither side
  (the Chrome capture's `includeComputedStyles` stays off);
  text runs are not compared. Style parity is a later phase.
- Chrome `layoutRect` via the offset walk is exact for in-flow,
  relative, absolute and transformed subtrees whose offsetParent
  chain resolves to the root; it is omitted for SVG elements
  and can be wrong for fixed-position elements inside
  transformed ancestors (the client category still covers
  those elements).
- NCT boxes SVG elements at the root only; Chrome boxes SVG
  children (client category only). The difference surfaces as
  only-in-Chrome rows — an engine gap the tool reports, not a
  tool defect.
- Path-based identity still caps ancestry at 8 segments;
  pathological pages whose distinguishing ancestor sits above
  the cap can mispair repeated subtrees — such pairs surface as
  ambiguous or parent-mismatch flags rather than silent wrong
  comparisons, but the identity scheme's full structural form
  (frame scope + shadow scope + full path) is phase-2 design.
- Settle is a page-state discipline, not a determinism proof:
  two engines can both be "stable" on genuinely different
  states (e.g. different ad rotations). The verdict ladder
  (incomparable) is the guard, plus landmark markers for
  application pages.
- One NCT instance at a time; the Chrome profile is a fresh
  temporary directory per capture (no cookies carried between
  runs — signed-in page states are out of scope for the tool).

### Programme scoping notes

- The 2026-11-29 assessment (YouTube-class app sites hand off
  to hosted Firefox) is SUPERSEDED for rendering-parity
  purposes: the goal is box-level rendering parity on YouTube
  pages (and feature completeness against what YouTube actually
  exercises — see `tasks-lists/youtube-capability-programme.md`),
  not full app functionality or playback.
- iframes and embedded content are IN scope for the programme
  (user decision, 2026-12-04); frame scope belongs in the
  element-identity design, and the comparator's coverage
  denominator states explicitly whether frame internals are
  included for a given run (this revision: not included).

### Acceptance suite (adversarial fixtures, this pass)

Runner: `scratch-audit\accept-run.ps1`; per-case reports in
`scratch-audit\accept\`. All 20 checks pass:

- static: PASS (exit 0), layout category primary, 0 beyond.
  (Two fix-pass defects were caught by this suite on its first
  run and fixed: the NCT stableId pass initially did not count
  id-bearing siblings in nth-of-type numbering — Chrome counts
  them — which shifted every later sibling's identity; and the
  Chrome offset-walk layout rect is invalid for fragmented
  elements, see inline below.)
- transforms: PASS — layout category 0 beyond AND client
  category 0 beyond (the old tooling failed exactly the 5
  transformed elements). NCT's committed composed-transform map
  reproduces Chrome's client bounds on translate/rotate/scale/
  nested cases.
- inline: PASS — 11-deep target matched, duplicate ids paired
  in order (×2, none ambiguous), multiline inline within
  tolerance. The Chrome capture now OMITS layoutRect for
  fragmented elements (getClientRects().length != 1): the
  offset properties describe the first fragment, not the
  union, and the first version of the walk produced a phantom
  48 px error on the multiline span while its client bounds
  matched exactly.
- many (2,501 elements): PASS — 2,500 compared, neither side
  truncated (the old tooling's silent-prefix pass is gone).
- script-heavy under `--settle stable`: both sides settled;
  the ONLY missing element is #at-raf — requestAnimationFrame
  is not implemented anywhere in the engine (verified by
  source search), a capability absence the tool now isolates
  exactly (recorded in the capability ledger). #at-timer-1500
  is absent on BOTH sides: both settles correctly declared a
  genuinely stable geometry before a 1.5 s timer fired;
  `--settle marker` exists for states defined by late events.
  The remaining deltas are the known transferred engine defect
  (class selectors do not style script-created elements).
- fonts-slow under `--settle stable`: #webfont delta 0 — the
  NCT settle now waits out resource collection (the new
  `BrowserPageView.ResourcesPending` over the page's image/
  font/frame collection tasks, with relayouts so arrivals land
  in the probed layout); the old settle declared the page
  settled on fallback metrics.
- images under `--settle stable`: the 3 s-delayed image is
  present on both sides; the remaining mismatch is the
  attributed engine difference on img width/height attributes.
- mutation under `--settle stable` with an 8 s timeout:
  INCOMPLETE (exit 2) — never a parity verdict.
- shadow: hosts and light children compared; shadow internals
  appear in neither side's identity space; the verdict is a
  mismatch from the recorded engine gaps (closed-shadow host
  unboxed in NCT; slot assignment not built).
- offline viewport mismatch: INVALID (exit 2).
- offline DSF mismatch: INVALID (exit 2, "device pixel ratios
  differ (nct 1, chrome 2)").
- offline garbage JSON: INVALID (exit 2).
- offline rect-missing-width: INVALID (exit 2), the malformed
  record counted and listed, not zero-filled.
- offline empty dump vs real dump: INVALID (exit 2).
- offline YouTube baseline dumps (the different served states
  from the baseline run): INCOMPARABLE (exit 2) — the verdict
  the old tooling could not express.
- mutation `--layout` alone ×3: coherent dumps every time
  (exit 0) under continuous mutation.
- example.com: mismatch (exit 1) — the pre-existing result
  shape is preserved (Times metric drift + SVG children).

### Files changed in this pass (worktree, uncommitted)

- `src/Nct.Browser.App/LayoutCompare.cs` — rewritten: coherent
  NCT capture, dual geometry categories, three-mode settle on
  both engines, strict parsing, staged matching, verdict
  ladder + exit codes, full metrics, offline dump comparison,
  failure reports.
- `src/Nct.Browser.App/LayoutCapture.js` — forked from the ALE
  extraction (header comment records the fork): layoutRect via
  the offsetParent chain (omitted for fragmented/rootless
  chains), effective layout viewport, title/UA recording,
  frames + coverage blocks, honest truncation, cap raised to
  the caller's bound.
- `src/Nct.Browser.App/LaunchOptions.cs` — `--settle`,
  `--settle-timeout`, `--settle-marker`, `--user-agent`,
  `--nct-dump`, `--chrome-dump`, `--layout-max-elements`, usage
  + exit-code legend.
- `src/Nct.Browser.App/Platforms/Windows/Program.cs` — UA
  pinning before view creation, offline-compare branch, settle
  + coherent-capture retry in the layout block, incomplete
  failure reports (exit 2) for failed comparisons.
- `src/Nct.Browser.Rendering/BrowserPageView.cs` —
  `LayoutCaptureSnapshot` (one coherent committed generation)
  and `ResourcesPending` accessors.
- `src/Nct.Browser.Core/PageFetcher.cs` — `UserAgentOverride` /
  `EffectiveUserAgent`.
- `src/Nct.Browser.Core/JavaScript/DomBindings.cs` —
  `navigator.userAgent` reports the effective UA.

### Demonstration runs (2026-12-04, this tooling)

- Controlled pages end-to-end: static and transforms compare
  clean (PASS, exit 0) with the diff summary printed by the
  driver ("verdict pass — N boxes compared, …"); the full
  adversarial set is the acceptance suite above.
- Live youtube.com (1280×800, `--settle load`): verdict
  INCOMPLETE (exit 2) — YouTube's network never goes quiet, so
  a load-mode settle times out (the pinned-UA run identifies
  the Chrome side timing out; NCT settled). A live application
  page wants `--settle stable` or a landmark marker; that is
  the phase-5 instrumented attempt's business, not a defect
  found here.
- Live youtube.com with `--user-agent` pinning BOTH engines to
  one desktop-Chrome UA: NCT presented the pinned UA (recorded
  in the report's pageStates) and received the real "YouTube"
  page — yet still built its 205-element skeleton state
  against Chrome's 200-element app state, 1 matched pair. With
  serving equalised, the remaining divergence is execution/DOM
  capability (custom elements, shadow trees), which is what
  the capability ledger tracks. This is the phase-5 baseline:
  the measurement now says exactly where the programme stands
  instead of reporting a spurious box mismatch.

---

## Phase 5 - first instrumented YouTube attempt (2026-12-04) - BASELINE

Worktree `C:\dev\nct-yt1` at browser `f9aaef6` / engine
`70b61f4` (the recorded pointer; the object was fetched from
the sibling parity checkout after the direct-SHA fetch was
refused as unadvertised - hash-verified, same object the
Gate D fresh-checkout verification resolved). Release build:
app exe SHA-256 7D0CC064...CCC6B, JavaScriptCore.dll
55FE02DF...84CF41 (custom build). All runs: UA pinned
identically on both engines to one desktop-Chrome UA
("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36
(KHTML, like Gecko) Chrome/158.0.0.0 Safari/537.36"), viewport
1280x800, DSF 1, anonymous, fresh Chrome profile per capture.
Run outputs: `C:\dev\yt-attempts\` on the rig.

### Attempt 1 - homepage, --settle stable (60 s)

- Verdict INCOMPARABLE (exit 2): "only 1 of 201 elements on
  the smaller side correspond; the captures are different page
  states, not a layout mismatch". Both sides settled (NCT
  settle detail: "resources drained; layout hash stable across
  two probes after the load milestone", 612 ms).
- Page states identical as served: final URL
  https://www.youtube.com/ on both, title "YouTube" on both,
  presented UA identical, NO consent wall, NO bot response.
  NCT received the same 960,201-byte document (HTTP 200).
- NCT state: 205 boxed elements (BODY + 202 DIV + YTD-MASTHEAD
  + SVG), document height 12,234 - the served skeleton
  (#home-page-skeleton) plus the masthead's light content.
  DOM census (separate --dom run): 419 elements; ytd-app
  present with only its served light children (ytd-masthead +
  11 skip links); no ytd-page-manager / ytd-browse /
  ytd-rich-grid-renderer ever created.
- Chrome state: 201 boxed elements - the constructed app
  (ytd-app, ytd-page-manager, ytd-browse,
  ytd-rich-grid-renderer, ytd-two-column-browse-results-
  renderer, mini-guide, topbar renderers).
- NCT execution trace: 40 scripts, exactly 3 threw (document
  order, 1-based): script 6 performance.timing, script 7
  NodeFilter, script 27 (base-js) requestAnimationFrame -
  the app bundle aborted; construction never started. The
  causal chain is analysed in
  tasks-lists/youtube-capability-programme.md (phase 5).

### Attempt 2 - homepage, --settle marker css:ytd-rich-item-renderer (60 s)

- Verdict INCOMPLETE (exit 2): settle TIMED OUT ON BOTH
  ENGINES. The landmark is not valid for the served homepage
  state (Chrome's constructed app does not produce a stable
  ytd-rich-item-renderer state within the window either).
  Recorded as a measurement note: landmark choice, not an
  NCT-specific failure. Stable mode remains the homepage
  discipline until a landmark that fires on Chrome is found.

### Attempt 3 - watch page (watch?v=aqz-KE-bpKQ), --settle stable

- Verdict INCOMPLETE (exit 2), NO dumps: NCT's capture threw
  ArgumentException "Available width must be finite and
  nonnegative. (Parameter 'available')" and the driver wrote
  the designed failure report. The tooling behaved per
  contract; the engine layout path did not (blocker 7 in the
  capability ledger - reduction to a fixture is owed).
- Before the crash the page loaded (HTTP 200, 1,417,191
  bytes) and 48 scripts ran: script 6 performance.timing,
  script 7 NodeFilter (as homepage), script 24 threw from
  inside the player base.js (minified throw site
  base.js:349:38, cause unattributed), script 35
  MessageChannel (blocker 4). No rAF error on this page -
  the watch bundle's first observed execution failure is
  script 24's, not rAF.

### Second viewport - NOT RUN

The brief's condition (a comparable state at 1280x800 first)
was not met: the homepage verdict is INCOMPARABLE. A second
viewport would measure the same skeleton-vs-app divergence
at a different size and add no information.

### Fixture re-measurement at f9aaef6 (same day, audit fixtures)

- shadow.html: mismatch - hosts boxed on BOTH sides now
  (the phase-1 "closed host unboxed" state is gone);
  host-closed height matches Chrome; host-open 18 px short;
  the slottable light children (light-named, light-default)
  are only-in-Chrome: slot distribution is an observed
  failure at this main (capability blocker 5).
- script-heavy.html (--settle stable): #at-raf only-in-Chrome
  re-confirmed at this main; remaining deltas are the known
  transferred defect (class selectors do not style
  script-created elements) and its knock-ons.

### Resource failures recorded (homepage)

- Fonts: every @font-face fetch failed to decode - Roboto
  and YouTube Sans (WOFF2), 135 failure lines across
  collection passes (capability blocker 6).
- Images: the pipeline collected 0 <img> elements on the
  homepage document (the served state's imagery is not
  <img>-based at this stage) - an observation, not a failure.
- Frames: the NCT dump's frames[] is empty although the
  served document contains a body-level iframe element -
  recorded; frame capture is phase-2 scope regardless.

## Phase 8 - homepage re-attempt (2026-12-04) - phase-5 baseline follow-up

Re-run of the phase-5 homepage attempt above on the fixed
tree (browser fd02d26 + all phase-8 changes uncommitted;
Release app exe SHA-256 2572621A...99057E, freshly built;
JavaScriptCore.dll 55FE02DF...84CF41; identical settings -
UA pinned on both engines, 1280x800, DSF 1, --settle stable).
Run outputs: C:\dev\yt-attempts\home8-stable\ + home8-dom\.
Full record: tasks-lists/youtube-capability-programme.md,
phase-8 close-out section.

- Served: same state class (final URL https://www.youtube.com/,
  title "YouTube", no consent/bot); NCT document 954,402
  bytes vs the baseline's 960,201 (serving variance).
- Verdict INCOMPARABLE (exit 2), as baseline: NCT 205 boxed,
  Chrome 200 boxed, matched 1 (ytd-masthead, identical
  1280x56 geometry), only-in-NCT 204 / only-in-Chrome 199;
  NCT DOM 417 elements, skeleton (179 skeleton-class
  elements) never replaced, ytd-app never upgraded.
- BUT the cause moved: scripts threw 2 (baseline 3) -
  performance.timing, NodeFilter and requestAnimationFrame
  are all gone; script 27 (base.js) now dies on
  ReferenceError: Can't find variable: HTMLTemplateElement
  and script 7 (polyfill) on
  document.implementation.createHTMLDocument. Fonts: 135
  @font-face registrations, 0 decode failures (baseline:
  135 failures). New first blocker = HTMLTemplateElement,
  NOT slot distribution (still unexercised). No fix
  attempted - consultation-gated.
## Phase 8 tranche 2 - homepage + watch re-attempts (2026-12-04)

Re-run on the tranche-2 tree (browser b5b53f5 + the
tranche-2 changes, uncommitted; Release app exe SHA-256
CD54F3A4...5293; UA pinned, 1280x800, --settle stable).
Outputs: C:\dev\yt-attempts\home-t2\, watch-t2\ (plus the
home-t2-dom\ census). Full record:
tasks-lists/youtube-capability-programme.md, tranche-2
section.

- Homepage: verdict INCOMPARABLE (exit 2); correspondence
  IDENTICAL to the tranche-1 re-attempt (NCT 205 boxed,
  Chrome 200 boxed, matched 1, only-in-NCT 204 /
  only-in-Chrome 199) - the captures are still different
  page states (skeleton vs constructed app), not a
  layout mismatch. The cause moved again: script throws
  2 -> 1; base.js completes (HTMLTemplateElement fixed);
  the polyfill bundle passes createHTMLDocument and dies
  on MouseEvent. The page forces ShadyDOM
  (window.ShadyDOM = {force:true, ...}), so the polyfill
  bundle is on the construction path.
- Watch: verdict INCOMPARABLE; NCT 30 boxed vs Chrome
  3281 boxed, matched 6, only-in-NCT 19 / only-in-Chrome
  3270. The player bundle's previously unattributed
  throw is attributed to the missing setAttributeNS in
  its createElement / SVG <use> path; window.matchMedia
  is also absent (script 36).

## Phase 8 tranche 3 - homepage + watch re-attempts (2026-12-04)

Re-run on the tranche-3 tree (browser aa3d147 + the
tranche-3 changes, uncommitted; Release app exe SHA-256
2D27307D...F17840; UA pinned, 1280x800, --settle stable).
Outputs: C:\dev\yt-attempts\home-t3\, watch-t3\ (plus
home-t3-dom\ and watch-t3-dom\ censuses). Full record:
tasks-lists/youtube-capability-programme.md, tranche-3
section.

- Homepage: verdict INCOMPARABLE (exit 2);
  correspondence unchanged (NCT 205 boxed, Chrome 201
  boxed, matched 1, only-in-NCT 204 / only-in-Chrome
  200) - still skeleton vs constructed app. All three
  tranche-3 surfaces verified on the real page: the
  polyfill bundle passes MouseEvent and dies deeper, at
  an unguarded patch of window.HTMLSlotElement (a
  global NCT does not expose); 0 ytd-* elements in the
  census, as in tranche 2.
- Watch: verdict INCOMPARABLE; NCT boxed 30 -> 41,
  Chrome 3281 -> 3299, matched 6 -> 7 (4 ambiguous both
  runs). Script throws 3 -> 2: the matchMedia throw is
  gone and the player bundle runs past its
  createElement / setAttributeNS path to base.js:6016
  before throwing; the polyfill dies as on the
  homepage. New first blocker = missing interface
  globals the polyfill patches unconditionally
  (HTMLSlotElement identified; small surface item,
  door to the consultation-gated slot-distribution
  cluster).

## Phase 8 - tranche 4 re-attempts (2026-12-04) - missing-interface census close-out

Re-runs of the homepage and watch attempts on the
tranche-4 tree (browser 9a12c1c + tranche-4 changes
uncommitted; Release app freshly built, Nct.Browser.Core.dll
F6202FE7...2E6FC in the app output; JavaScriptCore.dll
55FE02DF...84CF41; UA pinned on both engines, 1280x800,
DSF 1, --settle stable). Run outputs:
C:\dev\yt-attempts\home-t4\, home-t4b\, home-t4c\,
watch-t4\, watch-t4b\. Full record:
tasks-lists/youtube-capability-programme.md, tranche 4.

- Homepage: verdict INCOMPARABLE (exit 2) in every run.
  Final run (home-t4c): NCT 205 boxed, Chrome 200,
  matched 1, only-in-NCT 204 / only-in-Chrome 199 -
  the served skeleton vs the constructed app, as
  since phase 5. Script throws fell to exactly ONE:
  script 7's installer dies at its Gb step
  (window.__shady_native_addEventListener is not a
  function) AFTER passing the whole patch table; the
  base bundle threw nothing in the final run (earlier
  tranche-4 runs caught and closed its Range and
  AnimationEvent deaths). Construction still does
  not begin: 0 ytd-* renderers, ytd-app never upgraded.
- Watch (aqz-KE-bpKQ): verdict INCOMPARABLE.
  NCT 85 boxed (tranche 3: 41), Chrome 3302, matched 6
  (4 ambiguous), only-in-NCT 74 / only-in-Chrome 3291.
  Throws: script 7 (Gb, as homepage) and the player
  bundle's stack-only throw (message not surfaced by
  the harness; no interface evidenced).
- The correspondence question is unchanged because the
  page-state question is unchanged; what changed is
  that the blocker is no longer an interface at all -
  it is the JSC embedding's immutable global prototype
  plus wrapper non-inheritance, recorded with its
  anatomy and size judgement in the capability ledger.

## Phase 8 - reintegration tranche re-attempts (2026-12-04) - Option E realm

Re-runs of the homepage and watch attempts on the
reintegration tree (browser 5f0d4cf + the tranche's
uncommitted changes; Release app exe SHA-256
32CCE03C...22D, Core EDF82888...17A; JavaScriptCore.dll
EB2ABB0F...DB52 - the certified Option E build; UA pinned
on both engines, 1280x800, DSF 1, --settle stable). Run
outputs: C:\dev\yt-attempts\home-s9\, home-s9-dom\,
watch-s9\. Full record:
tasks-lists/youtube-capability-programme.md, reintegration
stage 9.

- Homepage: verdict INCOMPARABLE (exit 2); NCT 205 boxed,
  Chrome 200 boxed, matched 1, only-in-NCT 204 /
  only-in-Chrome 199 - correspondence identical to
  tranche 4 (skeleton vs constructed app). Script throws
  1 -> 0: the tranche-4 Gb death
  (window.__shady_native_addEventListener is not a
  function) is gone; script 7's synchronous installer
  pass completed. DOM census: 418 elements, ytd-app +
  ytd-masthead only, ytd-app attributeless, no shadow
  roots - construction still does not begin; the block
  is now silent (no descriptor group names itself).
  Leading candidate: slot distribution (unimplemented;
  assignedNodes honestly empty) - a candidate, not an
  established cause.
- Watch (aqz-KE-bpKQ): verdict INCOMPARABLE; NCT 85
  boxed, Chrome 3261, matched 6 (4 ambiguous),
  only-in-NCT 74 / only-in-Chrome 3250. Script 7 clean;
  the player bundle's stack-only throw at base.js
  5670:42 persists (same species as tranche 4;
  attribution not obtainable from the served copy).


## A3.1 remeasurement — base build ladder (2026-12-04)

A3.1 (document.scripts + readyState/visibilityState/
hasFocus) landed Checks-green (section 137; gates 2043
defaults / 2041 opt-out / 2043 index-off against the
lifetime-corrected baselines 2031/2029/2031; ParityChecks
0). Remeasurement is the advisor's milestone ladder on the
BASE build only, per stage; runs a31-base1, a31-base2,
a31-census2 (all served base_module_set; Release app
EXE_SHA E53DB957...255B, certified JSC EB2ABB0F...DB52;
UA pinned, 1280x800, stable settle;
NCT_REJECTION_TRACE=1). Full record:
tasks-lists/youtube-capability-programme.md, A3.1.

- Stage 1 (document.scripts reads): PASS — the diagnosis's
  one unhandled rejection per base run is absent in all
  three runs; a positive-control fixture proved the
  rejection-reporting path live in this harness, so the
  silence is a result, not a gap.
- Stage 2 (locator selects): the scan's inputs are the real
  served scripts in tree order (final-DOM census: exactly
  the 40 served script elements); no rejection at the gate.
- Stage 3 (late-chunk requests issued): NO — no chunk
  fetches, no youtubei request, no dynamically-inserted
  script elements in the final DOM. The bootstrap stalls
  silently after the scan; the gate's Promise.all pends on
  a step that never settles/starts (LBt's load path is the
  recorded candidate; attribution needs new instrumentation
  and is not guessed here).
- Stages 4–6: not reached / no registration / no
  construction. Final DOM 418 elements (skeleton), ytd-app
  + ytd-masthead parsed only. No layout comparison is
  meaningful yet (no constructed state to compare), so no
  correspondence counts are reported for this step.
- New base-path first blocker: the silent post-scan stall
  (stage 3). Kevlar remeasurement waits for A3.2/A3.3
  (integrated, per build, in A3.4).


## A3.3 + A3.4 remeasurement - both builds (2026-12-04)

A3.3 (coherent descriptor migration; sections 139/140)
landed Checks-green on this tree: gates 2092 defaults /
2090 three-opt-out / 2092 FRAG_INDEX=0 / ParityChecks 0
(baselines 2053/2051/2053/0; delta +39 = the two new
sections exactly). Remeasurement per build, never
aggregated (Release app EXE_SHA 1F64220E...CD79A; certified
JSC EB2ABB0F...DB52; pinned UA, 1280x800). Full record:
tasks-lists/youtube-capability-programme.md, A3.3 + A3.4.

- BASE build (ladder a33-base1/2/4/5, census a34-census2,
  marker a34-m2/m3): unchanged state. NCT capture = the
  parsed skeleton (417 elements); layout compare
  INCOMPARABLE - 1 of 201 elements on the smaller side
  correspond; the captures are different page states, not a
  layout mismatch. ytd-app never defined (the
  dynamic-script stall, confirmed again). No correspondence
  counts are meaningful for this build yet.
- KEVLAR build (ladder a33-base3/6, census a34-census3,
  markers a34-d1/p2/c1/m4): registration completes and
  fresh-element construction through the real ytd-app class
  completes (settle markers observed), but the parsed
  ytd-app never upgrades (prototype marker timed out at
  45s), so the NCT capture remains the skeleton state
  (1,236 elements) and the compare is likewise
  INCOMPARABLE at 1 of 201. First constructed renderer:
  none, either build.
- Correspondence position: NO movement claimable in A3.4.
  The milestone moved underneath the layout layer -
  construction machinery now completes against the real
  class; the define-time upgrade of pre-existing elements
  is the staged next blocker (kevlar), ahead of any
  constructed state whose boxes could correspond.

## Iteration-protocol tranche remeasurement (2026-12-04)

- Correspondence: NOT re-measured. The comparison suite /
  staircase launchers are absent from this worktree (the
  standing verification debt), so no Chrome-side capture was
  taken and no correspondence count is claimed. Page states
  only:
- KEVLAR build (attempt iter-kevlar3): the app constructs
  and connects -- 49 upgrades SUCCESS / 0 failed, 47
  connectedCallback deliveries -- but three
  connectedCallbacks throw "{} is not iterable" through the
  sunnydom patch layer (record and attribution in
  tasks-lists/youtube-capability-programme.md), and the NCT
  capture remains the served shell state: 1,204 elements,
  contentHeight 12,234, no constructed renderers. Still
  INCOMPARABLE -- a pre-rendering page state, not a layout
  mismatch.
- BASE build (attempt iter-kevlar1): base_module_set; the
  navigation pass completes cleanly and the capture is the
  same shell state (1,204 elements, contentHeight 12,234);
  the app never boots (dynamic-script stall). INCOMPARABLE.
- Position: no movement claimable, and none expected from
  this tranche -- its surface (iteration protocols) is
  underneath the layout layer, and the kevlar wall moved
  from that surface to the polyfill-activation layer above
  it.

## CSS declaration recovery tranche (2026-12-05)

- The capture path's blocker from the kevlar construction
  record is FIXED: the FormatException ("Invalid declaration
  'top:'") came from the engine's strict declaration parser,
  reached through the cascade's inline-style path on
  app-generated inline styles with empty-valued declarations
  (ytd-miniplayer host, searchbox container). The shared
  parser now performs CSS per-declaration recovery (drop the
  malformed declaration, keep the neighbours) on every path;
  Checks section 152 (18 checks) covers the stylesheet,
  inline, cssText and dynamic-insertion paths plus the
  parser contract. Full record:
  tasks-lists/youtube-capability-programme.md.
- FIRST BOXED MEASUREMENT of the constructed tree (product
  --headless --layout-compare, stable settle, pinned UA,
  interactive-session launch; the product's own path, not
  suite equivalence): both captures complete - NCT 258 boxed
  elements, Chrome 200 - and the verdict is INCOMPARABLE
  (exit 2): only 45 of 200 elements on the smaller side
  correspond, so the tool judges the captures different page
  states, not a layout mismatch. Matched pairs concentrate
  in the masthead/topbar; NCT-only elements include the
  masthead skeleton and the browse subtree; first divergent
  ancestor id:container. Client category (45 pairs): 3
  within tolerance, 42 beyond; layout category measured 4
  pairs only. A fixture capture carrying the exact live
  strings completes cleanly (ok:true, settled 390ms).
- Position: the measurement path is unblocked; parity itself
  now waits on the content-side divergences (guide 400,
  home-feed family) recorded in the capability ledger, which
  leave the two settled states too different to correspond.
  Boxed counts and DOM census remain separate metrics.


## Guide-400 / home-feed tranche (2026-12-05)

- Both content-side causes from the CSS record are FIXED
  and remeasured at the DOM level (guide 200 consumed by
  the mini-guide; twoCol.data lands; rich-grid stamps with
  its data; census 1,828 / 642 app descendants). Full
  record: tasks-lists/youtube-capability-programme.md.
- The BOXED verdict did not advance: INCOMPARABLE again
  (exit 2), but the reason moved. Two post-fix runs under
  the product's stable settle (1024x768 defaults, pinned
  UA, CfT 158 via --chrome-path) captured NCT at the
  SKELETON plateau both times (205 boxed elements;
  onlyInNct carries masthead-skeleton-icons,
  home-page-skeleton, guide-skeleton; 1 of ~200 elements
  correspond). The app log shows the navigation pass
  finishing scripts at ~2.5s with the app not yet booted
  (419 DOM elements at capture layout): the stable settle
  declares settlement during YouTube's quiet boot plateau,
  before asynchronous construction runs. The CSS tranche's
  constructed capture (258 boxed, 45/200) was the
  favourable draw of the same lottery. A marker-settle run
  (css:ytd-rich-grid-renderer, 120s timeout) timed out on
  BOTH engines in this harness - the marker path produced
  no usable capture either.
- Position: boxed parity for this page now waits on a
  settle that can target a constructed state (or an
  enforced dwell), which is comparison-tooling work, not
  a page-construction regression - the probe-level DOM
  remeasurement in the capability ledger is the
  construction evidence.


## State-qualified settle tranche (2026-12-05)

### Step 1 - the marker mechanism, inspected before designing

- The mechanism's contract (product source, LayoutCompare.cs):
  `--settle marker --settle-marker <expr>`, where the expr is
  a JS expression, or `css:<selector>` (rewritten to
  `!!document.querySelector("<sel>")`), or `js:<expr>`. It is
  POLLED on both engines (NCT ~60 ms inside SettleNctAsync;
  Chrome 200 ms over CDP), evaluation exceptions count as
  not-met, and marker mode additionally requires, per side:
  NCT - resources drained + 300 ms quiet + layout hash
  identical across two probes; Chrome - the load milestone
  first, then a geometry probe unchanged for 600 ms.
- Discriminating experiments (current binary 658d60a, product
  headless flags, local pages, marker `css:#ready-marker`,
  30 s): marker present from parse - both engines settle
  (NCT 617 ms, Chrome 843 ms, verdict pass); marker appearing
  at 3 s via script - both settle (3,535 / 3,947 ms); marker
  never appearing - both time out at the budget, details
  naming the marker; marker present but geometry moving until
  4 s - both settle only after the motion stops
  (4,463 / 4,977 ms). The mechanism is sound on both engines,
  including its stability tail.
- Live-page check (marker `css:ytd-rich-grid-renderer`,
  120 s, pinned UA): Chrome settles in 4,414 ms. NCT times
  out with the capture at the served skeleton (205 boxed:
  202 DIV + SVG + BODY + YTD-MASTHEAD; quietMs 114,300 -
  the document stopped changing seconds in). An NCT-only run
  minutes later settled the same marker at 18,338 ms with the
  app constructed (127 boxed, incl. YTD-RICH-GRID-RENDERER,
  mini-guide entries, button renderers). So the NCT timeout
  is a page-state outcome the settle correctly reports - the
  unconstructed-skeleton state is the signature of the
  base-build WIZ stall (separate capture-blocked thread) -
  not a marker-mechanism defect.
- The guide tranche's both-engines marker timeout is NOT
  reproduced through the product path on either engine
  today. That run went through the kc harness, not the
  product flags, and its Chrome-side marker handling is not
  preserved; recorded as a harness/state-of-its-time result,
  not a mechanism defect. (The phase-record Attempt 2 marker,
  `css:ytd-rich-item-renderer`, is a different case again: a
  landmark the served empty-feed state never produces -
  landmark choice, already recorded.)

### Step 2 - the state-qualified settle (`--settle state`)

- New mode in the headless tooling surface only
  (LayoutCompare.cs, LaunchOptions.cs); production browsing
  untouched. `--settle state` requires `--settle-marker`,
  which carries the stage-2 predicate in the existing
  css:/js:/bare forms. SettleInfo gains a `stage` field
  (serialized into every dump from this build; the dump
  parser tolerates its absence in older dumps).
- Stages, both engines: (1) document-loaded - Chrome: the
  load milestone (loadEventFired + readyState complete);
  NCT: readyState polled to "complete" via Evaluate,
  verified not assumed. (2) application-state - the supplied
  predicate, polled. (3) geometry-stable - only counted
  after stages 1-2 hold: NCT resources drained + 300 ms
  quiet + layout hash stable across two probes; Chrome
  geometry probe unchanged for 600 ms. (4) capture
  committed - the existing generation-bracketed coherent
  capture (the driver retries an incoherent capture at most
  twice, then the run fails as incomplete).
- Timeout semantics: ONE `--settle-timeout` budget covers
  the stages in order (no quiet-period lengthening). A
  timeout's settle record names the unmet stage
  (`document-loaded` / `application-state` /
  `geometry-stable`), and the compare verdict's incomplete
  reason repeats it per side, e.g. "a capture's settle timed
  out (nct at stage document-loaded, chrome at stage
  application-state)".
- Fixtures (local pages through the headless flags, both
  engines, worktree-built exe): exp-a2 (marker from parse +
  one empty script) - PASS, both stage complete
  (407 / 844 ms). exp-b (marker at 3 s) - PASS; NCT stage 2
  observed at 3,035 ms. exp-d (marker present, geometry
  moving until 4 s) - PASS, settled 4,445 / 4,974 ms: stage
  3 did its work. exp-c (marker never) - Chrome times out
  naming stage application-state; NCT times out naming
  stage document-loaded (the scriptless finding below);
  the verdict reason names both stages.
- PRODUCT FINDING surfaced by the stage-1 poll (recorded,
  NOT fixed here - production behaviour, outside this
  tooling tranche): a SCRIPTLESS document's lifecycle never
  completes in NCT. RunScriptsAsync (BrowserPageView.cs)
  early-returns when the document has no script elements,
  skipping the pass's single lifecycle firing point
  (SetDocumentReadyState interactive/complete, the
  DOMContentLoaded and load dispatches, and the DS4
  obligation wait that brackets them). Discriminator:
  exp-a (scriptless, marker in the served HTML) - the NCT
  marker was observed at 126 ms yet readyState never
  reached "complete" in 30 s; exp-a2 (the same page plus
  one empty <script>) settles fully, stage 1 at 2 ms.
  Chrome completes the lifecycle for scriptless documents.
  Until a product fix lands, state mode on a scriptless
  page truthfully names stage document-loaded on the NCT
  side.

### Step 3 - first equivalent-state comparison (live kevlar)

- Run: product --layout-compare, 1280x800, DSF 1, pinned UA
  (Chrome/158.0.0.0), --settle state, timeout 120 s.
  Predicate, verbatim: js:!!document.querySelector("ytd-rich-grid-renderer") && !!document.querySelector("ytd-rich-section-renderer") && document.querySelectorAll("ytd-player *").length > 100
- Both sides settled at the CONSTRUCTED state, stage
  complete: NCT 16,419 ms (stage 1 at 8 ms, stage 2 at
  5,673 ms); Chrome 3,178 ms. This run drew the kevlar
  serving on the NCT side. DOM census and boxed counts
  kept separate: NCT boxed 105, Chrome boxed 200 (probe-
  harness DOM census for this construction class: ~2,012
  NCT / ~2,042 Chrome).
- Verdict INCOMPLETE (exit 2): correspondence is incomplete
  - 2 ambiguous identities could not be paired - and the
  layout category was measured for fewer than half the
  matched pairs, so the verdict was taken from the client
  category. NOT incomparable: 86 pairs compared (strong 43,
  order 43), against 45 in the CSS tranche's mixed-state
  capture and 1 in the skeleton captures.
- Client category (86 pairs): intersecting 68, disjoint 18,
  within tolerance 12, beyond 74; median edge error
  47.2 px, p95 800 px. Layout category: 18 pairs measured
  (68 unmeasured - no layoutRect on one side), all 18
  beyond tolerance, median edge error 95.2 px.
- State residue: onlyInChrome 112, onlyInNct 17, ambiguous
  2 (`id:button`, `id:interaction` - YouTube's duplicated
  component ids; document-order candidates failed
  tag/parent verification).
- First divergent ancestor: path:#content>ytd-mini-guide-renderer.
  Divergent clusters: mini-guide subtree 29, html>body 28,
  id:container 12, id:center 7, id:interaction 4.

### Geometry correction backlog (first production)

1. HEIGHTS. The beyond-tolerance pairs are dominated by
   height deltas with width/x in agreement: |dh| median
   23.6 px, |dy| median 20.6 px, |dw| and |dx| medians 0.
   The leading sign patterns are dh-positive with dx/dw
   zero (37 of 74) - NCT boxes systematically taller,
   siblings shifted by the accumulation. Signature of
   text/line metric growth (the standing font-metrics
   drift), not of misplaced layout. A few large outliers
   (max |dx| 1,095 px, max |dh| 800 px) are separate
   structural cases inside the same clusters.
2. CAPTURE COVERAGE. NCT boxes 105 elements to Chrome's
   200 at the same constructed state. onlyInChrome
   concentrates in button-renderer internals (32 boxes
   under ytd-button-renderer ancestors) and SVG icon
   internals (path x24, g x4, svg x8), plus
   ytd-mini-guide-renderer itself - Chrome's capture boxes
   SVG descendants and button internals that NCT's capture
   produces no fragments for.
3. IDENTITY. Duplicated component ids (`id:button`,
   `id:interaction`) defeat document-order pairing and
   alone force the incomplete verdict at this
   correspondence level.
4. SERVING VARIANCE. onlyInNct carries a playlist header
   renderer and a permission-role bottom bar (present in
   NCT's serving, absent in Chrome's) and a
   masthead-skeleton-icons remnant NCT still boxes.

### Ordinary page - slashdot.org under state settle

- --settle state, predicate css:article, 60 s, pinned UA:
  both engines settle, stage complete (NCT 14,606 ms -
  stage 3 waited out resource churn; Chrome 2,198 ms).
  Verdict MISMATCH (exit 1): 758 compared, 212
  intersecting, 546 disjoint, 756 beyond 1 px, 114 missing
  on one side. The tooling is generic; slashdot's geometry
  is its own recorded backlog and was not re-measured here.

### Gates

- App build (Debug, explicit worktree path): exit 0.
  Checks: defaults 2408/0, three-opt-out 2406/0,
  NCT_FRAG_INDEX=0 2408/0, ParityChecks exit 0 - baselines
  exact; the certified JavaScriptCore.dll (EB2ABB0F...DB52)
  verified in the Checks output. The change is confined to
  the App project's tooling (LayoutCompare.cs,
  LaunchOptions.cs); Checks does not exercise it - the
  headless-flag fixtures above are its verification.
  No engine change. NO commits by the agent - the parent
  lands.

## Geometry backlog cluster 1: heights - the rem root font size (2026-12-05)

Decomposition of the first equivalent-state comparison's height error
(86 pairs; beyond-tolerance dominated by dh, median |dh| 23.6, NCT
taller): the positive mass was a small set of UNIFORM per-subtree
atoms, not noise - mini-guide entries +23.6 each (dy accumulating
+23.6 per entry down the stack), the feed-nudge chain +71.2, the
page-manager chain +95.2, masthead title +17.0, subtitle +42.0. The
atomic sources were rem-sized TEXT: the mini-guide label span
measured 25.6 where Chrome measured 16.0. Structural outliers were
identified separately and are NOT this cluster: the guide-drawer set
(dh -800/-744; Chrome boxes the closed drawer at full viewport
height, NCT at 0/content height) and ytd-app (dh -528.8; Chrome
fills the viewport, NCT is content-height) - a different backlog
item (app-shell/viewport sizing states).

Discrimination (minimal pages, product headless compare, both
engines): px-based pages covering multi-line text at 10-24px in
Arial and the Roboto stack, line-height normal/px/unitless, nesting
depth 5, sibling stacks, flex column, grid, padding-only blocks,
fixed heights, buttons/inputs, inline spans, inline-block, strut
and vertical-align probes ALL PASSED within tolerance - font
metrics, line-height:normal resolution, strut/baseline, margin
collapsing, and per-line/per-block/per-stack accumulation are
exonerated for px lengths. The rem pages MISMATCHED exactly: with
html{font-size:10px}, NCT rendered 1rem as 16px (line height 25.6,
identical to its own px-16 control) where Chrome rendered 10px
(16.0, its px-10 control); 1.4rem NCT 35.8 vs Chrome 22.4; 2rem
51.2 vs 32.0; identical under a 62.5% root; em was correct in both.
The live mini-guide span's numbers (25.6 vs 16.0) are the fixture's
numbers verbatim. Accumulation class: per-LINE at the wrong size,
compounding through stacks - not a per-block offset.

MECHANISM: rem resolved against a constant 16 (or the element's own
font size) everywhere, never the root element's computed font size.
Sites: the engine cascade's font-size context (parentPx, 16,
parentPx) - so font-size:1.4rem computed to 22.4px in the cascade
itself on a 10px root - the cascade's line-height baking context,
the layout context used for nearly all lengths, the clip-edge and
line-height ad-hoc contexts, and the transform helpers (one read
rem as em). YouTube's CSS is rem-based on a 10px root, so nearly
every text element rendered at 1.6x: taller lines, wider text
(extra wraps), taller stacks - while constrained container widths
stayed exact (dw ~ 0). The engine owns the defect (cascade +
layout contexts).

FIX (engine): CssFontSize.Resolve takes the root size; the cascade
tracks the root element's computed font size down its preorder
walk (the root itself resolves against the initial 16, per CSS
Values 4) and threads it into font-size and line-height
resolution; layout learns the same root size at Layout() entry
and every length context uses it (box lengths, clip edges,
line-height, transform origin/steps/font-size). Recorded scope
limits: shadow-scope cascade computations keep the initial 16
(the document root size is not threaded into the shadow cascade;
kevlar is shady/light-DOM so unaffected); media-query rem is
untouched (spec: the initial value); the browser repo's PAINT-side
parallel length resolvers (shadows, transforms, visual effects,
animation timing, image source selection) carry the same
hardcoded-16 pattern - they do not move layout boxes and are
recorded as the same defect class for a later tranche; the
engine's TypeScript port was not updated (programme precedent:
engine fixes land C#-first).

FIXTURES: Checks section 157 (14 checks): root at 10px - computed
font-size strings resolve through the root (1rem -> "10px",
1.4rem -> "14px"), rem in width/height/padding/line-height and
text line heights match the Chrome-measured values; a root whose
own font-size is in rem resolves against the initial 16 and
re-bases rem below it (html{font-size:2rem}: root 32px, 1rem
below = 51.2px line, 0.5rem = 25.6px); with no root rule the base
stays 16. All Chrome values measured with the product compare on
controlled pages before the fix. GATES (worktree, explicit paths,
build/run separate): defaults 2436, three-opt-out 2434,
FRAG_INDEX=0 2436, ParityChecks 0 - baselines 2422/2420/2422/0
plus the 14 new checks; certified JSC verified in the output;
no flakes.

REMEASUREMENT (state settle, same predicate, same serving class;
86 pairs, same correspondence, same clusters): within tolerance
12 -> 13; median |dh| beyond tolerance 23.6 -> 8.0; median |dy|
20.6 -> 14.0; dh = 0 pairs 23 -> 36; client edge-error median
47.2 -> 31.5. The rem signature mass (+23.6 x16, +71.2 x6,
+95.2 x6, +42..+44) is GONE: every rem-driven text box measured
is now exact - mini-guide label 16.0 = 16.0, nudge title 29 = 29,
subtitle 17 = 17, text-container 64 = 64. Residual atoms for the
backlog, all smaller and none of them rem: (a) yt-interaction
inside each mini-guide entry is 90 tall where Chrome has 76 (the
anchor itself is exact at 76; the entry follows the interaction
in NCT, the anchor in Chrome) - a positioned-overlay sizing atom,
+14 x12 rows, and it alone drives the remaining mini-guide dy
accumulation (+14/+28/+42); (b) a +8 atom inside the feed nudge
below the text container and +24 in the rich-grid chain above
#contents (chain total +32, was +95.2); (c) ytd-logo +43 -
present before, unchanged by this fix; (d) the guide-drawer /
ytd-app structural set (-800/-744/-592) - unchanged, the separate
app-shell sizing cluster. One earlier NCT draw timed out at the
application-state stage (the unconstructed serving state recorded
before); the retry settled complete on both sides. Slashdot
state-mode re-run: verdict MISMATCH as before (758 -> 751
compared, serving variance; both sides settled complete) - no
regression in kind on an ordinary page. Changed files (engine):
CssValues.cs, Cascade.cs, DocumentLayout.cs; (browser):
src/Nct.Browser.Checks/Program.cs, this list, the capability
ledger. NO commits by the agent - the parent lands.

GEOMETRY RESIDUALS TRANCHE (2026-12-06): the post-rem atoms and
the app-shell cluster. Diagnosis first, from the yt2 capture
artefacts, live probes (operand-probe in NCT, CDP in Chrome for
Testing 158), and minimal pages through the headless compare;
every mechanism below was isolated on a minimal page before it
was fixed. Four mechanisms, five fixes, one new section (158,
28 checks). Gates at 2464/2462/2464/0 (baselines 2436/2434/
2436/0 + 28). NO commits by the agent - the parent lands.

ATOM (a) yt-interaction +14 and ATOM (b) nudge +8 / grid +24 -
ONE mechanism: the missing hidden IDL reflection. Polymer sets
the hidden PROPERTY on elements kevlar's own stylesheet hides
via [hidden]{display:none!important}; NCT had no hidden
reflection, so the assignment landed as an expando, the
attribute never existed, the selector never matched, and the
"hidden" elements took layout space: the mini-guide entry's
ally span in-flow at 13 tall under the exact 76 anchor (entry
90 = 76 + 13 + 1; the inset-stretched interaction follows its
containing block, the entry); the rich grid's #title-container
display:flex with margin-top:24 pushing #contents down 24; the
feed nudge's #button-container contributing its margin-bottom
8 in the flex column. Proven live (hasAttribute false /
el.hidden an expando read-back in NCT; hidden="" attributes
present in Chrome) and by minimal pages: with the attribute
present NCT applied the rule correctly all along (p-hidden
pass), and attribute-driven recascade works (p-hidden4 pass) -
only the property path and the UA rule were missing. p-hidden2
also proved NCT lacked the UA [hidden]{display:none} rule
entirely (a hidden element with no author display rendered).
FIXES: hidden boolean reflection on all elements in the shared
element table (DomBindings, the section 154 href/rel pattern);
UA [hidden]{display:none} rule in Cascade.CreateUserAgent
(author display overrides it, author !important beats both -
Chrome's p-hidden2 behaviour, fixture-pinned both ways).

ATOM (c) ytd-logo +43 - mechanism: box generation maps
inline-flex to the Flex KIND, and the blockification fixup
treated that kind as block-level, so an inline element
wrapping an inline-flex child (yt-icon in ytd-logo) became a
BLOCK container: its content stacked as blocks and its
reported box was the block box (full available width x content
height) where Chrome keeps the inline in the line and reports
its own font box. Proven on minimal pages: a span wrapping an
inline-flex measured 300x56 in NCT against Chrome's 93x11 font
box; adding text changed nothing (still the line box); the
engine source confirmed the conflation (KindFor maps flex and
inline-flex to one kind; IsBlockLevel counts it block-level).
FIXES (engine): ChildIsBlockLevel in BoxGeneration keys the
splitting test on the OUTER display type (inline-flex /
inline-grid children no longer blockify an inline parent;
transitivity through blockified inlines preserved); the run
grouping and the run's atomic path in DocumentLayout accept
inline-level Flex/Grid boxes (IsInlineLevelAtomic), so a
direct inline-flex child of a block joins the line instead of
stacking. Remeasured on the fixture: the inline now reports
93x11 / 93x33 (30px font) exactly as Chrome, the atomic child
sits ON the line. A related line-box sub-residual remains: a
line holding a taller atomic box is shorter in NCT than in
Chrome by the strut's below-baseline extent (58 vs 63 on the
30px-font page, 24 vs 28 on a 24px icon line) - recorded, not
fixed; it is the remaining masthead +3's neighbourhood
(id:logo dh +3 persists in the remeasurement).

PART 2, APP-SHELL CLUSTER (guide drawer -800, ytd-app -592,
NCT SHORTER) - mechanism: the initial containing block was
sized by the root's laid-out content height
(DocumentLayout: initial rect height = the root border box's
bottom), and percentage height/min-height/max-height in block
layout resolved against a NULL percent base (treated as
auto). On an app-shell page whose content is out of flow the
content height is ~0, so a fixed drawer at top/bottom -120px
measured 240 (0 + 240 of insets; Chrome 1040 = 800 + 240), an
inset-0 scrim followed it, height:100% chains collapsed to 0,
and ytd-app's min-height:100% never resolved. Minimal pages
reproduced every construct (p-icb, p-chain, p-pct - all
onlyInChrome or dh -800 pre-fix; height:100vh was exact,
exonerating viewport units). FIXES (engine): the initial rect
is the viewport; a containing-block height (cbHeight) is
threaded through LayoutBox - viewport height at the root, the
containing block's height for positioned boxes, and each
box's definite content height (from its height property
resolved against its own cbHeight, or a forced height) for
its children, covering block, flex and grid children, the
run's atomic boxes, relative offsets, and min/max clamps; an
indefinite parent still leaves child percentages auto (the
p-pct control case, fixture-pinned).

GUIDE-INNER-CONTENT (found in the remeasurement, same family):
Chrome 744, NCT 0. #guide-content (column flex) is stretched
to 800 by its row-flex parent, but cross-axis stretch was a
post-hoc resize of the item's own fragment - its subtree was
laid out at the natural height, and LayoutFlexChildren
re-derived the column container's main size from its (absent)
height property, so the flex:1 child stayed 0. FIXES: the
column containerMain falls back to the caller's definite
content height when the height property does not resolve;
and a stretched item whose cross size actually changes is
RE-LAID OUT at the stretched size (forced cross size), the
fragment-resize path kept for run items. Live-probe verified:
#guide-inner-content 0 -> 744, Chrome-exact.

ATOM (d) page-manager dy -56: DIAGNOSED TO BOUNDARY, not
fixed. NCT places #content and ytd-page-manager at y=0;
Chrome transfers the manager's margin-top:56px through
#content (computed values identical in both engines: margin
"56px", --ytd-toolbar-height "56px", --ytd-masthead-height
undefined with the fallback chain). Seven faithful minimal
pages pass the margin in NCT - the full replica (custom app
tag, min-height:100%, fixed and display:none siblings,
whitespace text nodes, the verbatim var() rules, inline and
linked sheets, file and HTTP) all reproduce Chrome exactly.
The loss reproduces only on the real tree; the remaining
untested deltas are the real cascade's scale, the shady sheet
set as collected, and a possible style-generation/layout
skew. Recorded as an open residual with its evidence; the
remeasurement confirms it is UNMOVED (dy -56 on the whole
page-manager chain, dh now 0 throughout it).

FIX D (found on a p-var control cell): an empty-valued custom
property (--x:;) was dropped by declaration parsing, so
var(--x, fallback) took the fallback where Chrome substitutes
the empty value and the referencing declaration goes invalid
at computed-value time (a var() margin measured 56 against
Chrome's 0). This is the section 152 recorded deviation,
fixture-proven. FIX (engine): ParseDeclarations keeps
empty-valued custom properties (malformed non-custom
declarations still drop). NOT the real page's mechanism (the
page's property is undefined in both engines).

REMEASUREMENT (state settle, same predicate verbatim, pinned
UA, 1280x800; both sides settled complete): 109 pairs
compared (86 baseline - the app shell now pairs up). Median
|dh| 8.0 -> 0; median |dy| 14.0 -> 0; dh = 0 pairs 36 -> 79;
within tolerance 13 -> 20 (the count is bounded by whole-
subtree translations: the dy -56 family and the dx +240
transform family, both recorded separately). Per atom:
ytd-app EXACT (1280x800 both, was content-height); the guide
drawer EXACT at 1040 (was -800); guide-wrapper/guide-content
heights EXACT at 800 (dx +240 remains - the recorded
transform-in-client-rect gap, not a height); ytd-mini-guide-
renderer EXACT at 744 (was unboxed at 0); rich-grid chain and
feed nudge dh = 0 (160 and 100, the +24/+8 gone); ytd-logo
height EXACT at 13 (was 56, the +43 gone; its dy +23.9 is the
logo's line placement inside the masthead, and id:logo keeps
dh +3 - the strut sub-residual above). The mini-guide entries
moved 90 -> 46 against Chrome's 76: the +14 inflation is
gone, replaced by a -30 APP-STATE residual - the entries'
guide icons carry the hidden attribute in NCT's constructed
DOM and compute display:none, while in Chrome the attribute
is absent and the icons show (24x24). The platform side is
exonerated by minimal page (a hidden yt-icon with an author
display rule shows correctly in NCT); the divergence is in
the app's own toggling of that attribute on this data path,
surfaced BY the reflection fix (pre-fix the attribute could
never exist in NCT at all), mechanism not isolated - it
joins atom (d) in the app-state residual family. Three of
four compare draws after the stretch fix timed out on NCT at
the application-state stage (the base-serving lottery
recorded before; the operand-probe boots kevlar and
constructs fully on the same build, and verified the
stretch atom live at 744). Slashdot state-mode re-run:
MISMATCH as before (746 compared vs 751; both settled
complete) - no regression in kind.

Side findings recorded, not chased: file: pages do not load
linked subresources in the headless path (the same pages pass
over HTTP); a fixed element's static-position x ignores the
ancestor offset chain; the capture's body layoutRect
convention differs from Chrome's (client rects equal); the
CSSStyleDeclaration camelCase property setter does not land
(setProperty works); the guide drawer's transform dx +240
family is unchanged.

Fixtures: section 158 (28 checks: 158a ICB/percentage
constructs incl. the indefinite-parent control, 158b the
html/body chain, 158c the reflection incl. both kevlar
shapes, 158d the UA rule both ways, 158e inline/atomic
geometry, 158f empty custom properties all three ways, 158g
the stretched column-flex). Three fixture corrections during
gating, all the fixtures' own artefacts and recorded in the
run log: the first 158f gap formula measured the space below
the element instead of its margin; the second collided with
margin collapsing through the ancestors (Chrome collapses
identically - the ancestors gained overflow:hidden, whose
BFC behaviour a product compare separately verified NCT
matches Chrome on exactly); the third read offsetTop across
different offsetParents (now client-rect tops). Gates:
defaults 2464, opt-out 2462, FRAG_INDEX=0 2464,
ParityChecks 0 - all exit 0. Changed files (engine):
Cascade.cs (UA rule, empty custom properties), BoxGeneration.cs
(blockification), DocumentLayout.cs (ICB, cbHeight threading,
inline-level atomics, flex containerMain, stretch relayout);
(browser): src/Nct.Browser.Core/JavaScript/DomBindings.cs
(hidden reflection), src/Nct.Browser.Checks/Program.cs
(section 158), this list, the capability ledger. NO commits
by the agent - the parent lands.

## Comparison completeness tranche (2026-12-06)

The three reasons the equivalent-state kevlar comparison still
returned INCOMPLETE or rode the client category, taken in order.
Worktree C:\dev\nct-yt1 at 20b8266 (engine fbb81a7) + uncommitted
changes; NO commit - the parent lands. Diagnosis first; two
bounded fixes, both in the comparison tooling (the App project);
the third part is generation-side by engine design and is
recorded, not built. Baseline gates were re-run on the untouched
tree first and reproduced 2464/2462/2464/0 exactly (certified
JSC EB2ABB0F...DB52).

### Part 1 - duplicated identities: pairing is positional, composition is not

Mechanism. Compare() paired duplicated identities strictly by
document-order index, requiring tag + parent agreement at each
index. YouTube reuses component ids across instances (id:button
x5, id:interaction x3 on kevlar), and which instances a capture
contains varies with construction state: in the 86-pair run NCT
boxed only the two guide-button instances where Chrome boxed
five, so index 1 paired NCT's second guide button against
Chrome's topbar DIV and the verification (correctly) refused;
the refusal is an ambiguous entry, and any ambiguous entry makes
the verdict incomplete. That is the pairing algorithm's
limitation, not an unpairable state: NCT's two (BUTTON,
id:guide-button) occurrences have exact counterparts among
Chrome's five. A fresh pre-fix draw in this tranche, where NCT's
construction happened to match Chrome's composition exactly,
paired all 47 duplicated occurrences with zero ambiguity -
confirming the failure is composition-shift, not identity
quality.

Fix (src/Nct.Browser.App/LayoutCompare.cs, the duplicated-
identity branch): pair structurally first - occurrences sharing
a tag AND a parent identity pair in document order within that
subgroup; leftovers pair in document order under the previous
verification; a leftover that fails it stays ambiguous, and
unpaired excess stays only-on-one-side. No capture change and
no verdict-ladder change, so incompleteness now reflects only
candidates identity cannot verify at all.

Fixture: a hand-authored dump pair reproducing the kevlar
groups exactly, compared through the offline --layout-compare
mode. Before: compared 15, order 3, ambiguous 3 (id:button,
id:interaction, and a planted id:ww whose second occurrence's
parent differs between the sides with no counterpart), verdict
incomplete. After: compared 17, order 5, ambiguous 1 - id:button
2 pairs + 3 onlyInChrome, id:interaction 2 pairs + 1
onlyInChrome, and id:ww's unverifiable leftover SURVIVES as the
single ambiguous entry, as it should. A live duplicated-id page
(fx-dup: three id:dup, two id:mix across tags) passes before and
after.

### Part 2 - layout-category coverage: the omissions were all Chrome-side, two exact shapes

Across every kevlar draw, NCT's capture emits a layoutRect for
every element it captures (the fragment BorderBox union); the
unmeasured pairs were Chrome-side omissions - 68 of 68 in the
86-pair run, 91 of 91 in this tranche's fresh pre-fix draw
(layout category 18 measured of 86, then of 109). The Chrome
capture's layoutRectOf dropped two shapes:
(a) any element whose offsetParent chain terminates at a
fixed-position element (offsetParent null there, and the element
is not body/html). Classified by ancestor walk of the recorded
86-pair dumps: the masthead subtree 30 pairs, the mini-guide
subtree 29, the app drawer 8, masthead-container 1 - 68 of 68.
(b) fragmented inlines (getClientRects().length != 1) and SVG
elements (no offset* properties), dropped unconditionally;
they account for the remainder in fuller draws.

Fix (src/Nct.Browser.App/LayoutCapture.js): a chain terminating
at an element whose computed position is fixed is COMPLETE, not
broken - the accumulated offsets are relative to the initial
containing block, whose document-space origin is the scroll
position. Fragmented inlines and SVG elements take the union of
their client rects, but only when the element and every ancestor
are transform-free (transform, the individual transform
properties, and perspective all 'none'), the condition under
which client rects are layout boxes. Anything else still
carries no layoutRect rather than a wrong one.

Fixture (fx-fixed: fixed header, transformed fixed drawer,
wrapping inline, sticky element, flow controls): before, Chrome
emitted no layoutRect for 6 of 11 elements and the layout
category measured 5/11; after, 11/11 measured and every
reconstructed box is exact against NCT's fragment boxes (all
layout deltas 0), including the drawer's untransformed box
(layout x=0 against client x=-240) and the fragmented span's
union. One pair is beyond in the layout category: the body
element (Chrome layoutRect y=0 against NCT's fragment y=56,
while the client category agrees at y=56 on both sides) - an
NCT root-box margin-collapsing placement difference the fixture
exposes, not a capture defect; recorded here, not chased.

### Part 3 - capture coverage: neither capture drops boxes; two generation-side designs and one construction gap

Does NCT layout produce fragments for SVG descendants and
button internals that the capture then drops? No. Box
generation never creates them, by engine design:
- SVG: the engine's BoxGeneration.cs makes <svg> a replaced
  leaf, sized by its attributes/viewBox; its subtree "is not
  walked (painting it is the SVG slice's work)" (lines 251-296
  and the child-walk guard at 351). Chrome boxes the
  descendants: the svg family is 44 of the kevlar onlyInChrome
  inventory (path x28, svg x12, g x4).
- Buttons: form controls including <button> are classified
  (ControlKind.Button) and "laid out as replaced boxes" through
  the control contract; "their content (a button's label) makes
  no child boxes" (lines 311-323, guard at 351). Descendants of
  <button> elements are 27 of the fullest draw's onlyInChrome
  inventory (DIV 12, SPAN 8, YT-ICON 3, touch/light shapes,
  one nested BUTTON).
Both are engine design boundaries - an SVG box-generation build
and a button content-box build are their own tranches - recorded
here as the precise gap. No capture change is warranted: the
NCT capture is faithful to the fragment set it is given, and
the Chrome capture boxes everything Chrome renders.

The <svg> root itself DOES box in NCT: fixtures fx-svg-button
and fx-svg-js show static, innerHTML-stamped, createElementNS,
and viewBox-only CSS-sized (the yt-icon shape) svgs all boxing
at the correct size, with only their path children absent. Its
absence from kevlar captures is one level deeper - NCT's
constructed DOM contains no per-instance icon svgs at all. A
--dom dump of the settled kevlar page holds 29 svg nodes, every
one an iron-iconset-svg definition or a zero-size sprite svg,
and zero under yt-icon, button or ytd-masthead, while the
span>div wrappers the icons stamp into are present and boxed.
The icon-stamping step does not land in NCT's DOM; that is a
construction-parity gap for that programme, and it accounts for
the 12 Chrome svg roots (whose subtrees make up the rest of
the svg family above).

The remaining onlyInChrome tail (21 on the fullest draw) is
construction-state variance, not a systematic family:
mini-guide entry icon subtrees (the recorded hidden-state
divergence), drawer/logo duplicates, and partially stamped
button-renderer wrappers.

### Remeasurement (state settle, predicate verbatim, pinned UA, 1280x800)

Three post-fix kevlar draws: one timed out on NCT at the
application-state stage (the standing draw variance; verdict
incomplete carrying the settle reason, as the settle contract
requires), two settled completely. The fullest (109 pairs -
the same composition as this tranche's pre-fix fresh draw:
strong 62, order 47, ambiguous 0):

- verdict mismatch with NO completeness reasons (the pre-fix
  draw's verdict rode the client category under the "layout
  measured for fewer than half the matched pairs" reason);
  the primary category is now layout.
- layout category: compared 109/109, unmeasured 0 (pre-fix
  18/109); within tolerance 43 (pre-fix 1); median edge error
  17.25 (pre-fix 56); median |dh| 0, median |dy| 0, 82 pairs
  height-exact - now measured on the layout category itself.
- the client category is byte-identical to the pre-fix draw
  (within 20, median edge 37.08): the same construction state;
  only the layout category moved.
- onlyInChrome 92 (svg family 44, button-subtree shapes and
  the construction-variance tail per Part 3); onlyInNct 0.
The second settled draw (84 pairs, a thinner NCT construction)
shows the same shape: layout 84/84 measured, within 22,
median |dh| 0.

Ordinary page (slashdot, state mode, css:article): 800 pairs
(pre-fix sd3: 785 pairs, of which the layout category measured
746 and left 39 unmeasured), layout category now 800/800
measured, primary category layout,
verdict mismatch on geometry as before - no regression in kind.

Gates: the App builds clean (0 errors) with both changes;
Checks defaults 2464, opt-out 2462, FRAG_INDEX=0 2464,
ParityChecks 0 - unchanged from the pre-fix baseline run in
this tranche (the changes are App tooling only; no Checks
section added, per the settle-tranche precedent that headless
tooling is fixtured through the product flags). Changed files
(browser): src/Nct.Browser.App/LayoutCompare.cs
(duplicated-identity pairing), src/Nct.Browser.App/
LayoutCapture.js (layoutRect reconstruction), this list, the
capability ledger. Fixtures and run scripts live under
C:\dev\cc-fixtures and C:\dev\cc-work on the rig, not in the
repo. NO commits by the agent - the parent lands.

## Construction-state residuals (2026-12-06)

The three open construction-family items, attacked in the
brief's order. All three closed with platform fixes; Checks
gains sections 159, 160 and 161. Worktree C:\dev\nct-yt1 at
25b2224 (engine fbb81a7) plus this tranche's changes; NO
commits by the agent - the parent lands.

(1) ICON STAMPING - dissolved as recorded, then closed for
real by (1b). The comparison-completeness record above (a
--dom dump holding 29 svg nodes, zero under yt-icon) described
a thinner construction state, not the settled one. Live
census of the settled page (operand-probe, predicate
satisfied, census 2013): 16 yt-icons, 14 stamped with the full
span.yt-icon-shape > div > svg structure; the two unstamped
icons (masthead back/search buttons) are unstamped in Chrome
too - stamping is at parity in the settled DOM. What the
record got right: the compare CAPTURE contained zero stamped
svgs while the live DOM had them.
(1b) THE CAPTURE GAP WAS A REAL LAYOUT DEFECT: the stamped
svg's component CSS sets display:inherit, and NCT's cascade
never resolved CSS-wide keywords. The unresolved keyword
reached box generation, whose display table has no keyword
entry, and the svg silently lost its box (its wrapper span
and div boxed normally). Reproduced minimally (span>div>svg
with display:inherit: NCT capture drops the svg, Chrome boxes
it 24x24) and fixed at the owning layer: Cascade.ResolveStyle
now resolves inherit / initial / unset / revert at
computed-value time, after var() substitution (a keyword may
arrive through a var() fallback), for every property;
shorthand keyword values apply to their longhands; a custom
property whose value is a wide keyword is invalid at
computed-value time and inherits. revert / revert-layer take
the unset path (the pre-cascade origin stack is already
collapsed at winner resolution - recorded approximation).
Engine change: Cascade.cs (+77/-1). Fixtures: section 160
(9 checks). Live confirmation: the NCT capture now carries
the stamped svgs (path:#icon>span>div>svg, 24x24, dy 0 dh 0).

(2) MINI-GUIDE ICON HIDDEN (-30) - mechanism fully
established; it is NOT an app-toggling divergence and shares
no root with (1). The entry template binds the icon's hidden
property to data.thumbnail (absent for icon entries, so the
binding value is undefined). Polymer's property effect runs
the value through the resin sanitizer, whose guard is
`if (!value && value !== document.all) return value`. NCT
had no document.all at all - it read undefined - so
`undefined === document.all` was TRUE and the sanitize branch
substituted the Trusted Types policy's innocuous string
("zClosurez", a raw string in NCT because Trusted Types is
absent platform-wide) into the value;
_setUnmanagedPropertyToNode assigned that truthy string to
the boolean hidden property, reflection set the attribute,
and the [hidden] rule hid all four icons. Chrome's
document.all is an object, the guard passes undefined
through, and its MutationObserver record shows zero hidden
writes on the icons. Fix (browser, DomBindings.cs): document
.all as a live HTMLAllCollection on the existing
LiveCollection machinery (tree order, item/namedItem, named
getter by id/name, liveness, @@toStringTag, detached-document
collections scoped at their root element). Recorded
residuals: this is NOT the spec's [[IsHTMLDDA]] undetectable
object (falsy, == null, typeof "undefined" - verified as
Chrome's behaviour); the JSC C API cannot mint one - it
needs a native MasqueradesAsUndefined factory beside
NCTJSCCreateRealmContext in the module-shim patch (native
follow-up). Kevlar is insensitive to the difference: the
bundle's three document.all uses are all the resin ===
idiom. The named getter returns the first match where the
spec returns a sub-collection for multiple matches;
document.all(...) legacy call behaviour is not implemented.
Trusted Types remains entirely absent (zero source surface).
Fixtures: section 159 (12 checks), including the guard idiom
and the guard-to-boolean-property flow end to end.

(3) PAGE-MANAGER dy -56 - bisected on the REAL tree, per the
brief. A frozen replay of Chrome's settled DOM (scripts
stripped, external sheets live) reproduces the loss exactly
in NCT (cascade probed correct on the replay itself:
margin-top computes to 56px, --ytd-toolbar-height 56px).
Pruning: emptying the page-manager changes nothing testable;
removing the masthead or the guide drawer leaves -56;
removing ytd-mini-guide-renderer closes it. Minimal fixtures
then isolated the trigger to a position:fixed,
display:inline-block preceding sibling (a block fixed
sibling, an in-flow inline-block, and top:0 variants all
pass; dy deltas of later siblings are the accumulated shift
of the first loss, not separate failures). Engine probe
reproduced it in six boxes and showed why: box generation
wraps the inline-level fixed box in an ANONYMOUS block box,
and DocumentLayout's EffectiveTopMargin child scan
terminated at that wrapper - its only content is out-of-flow
- never reaching the page-manager, so the collapsed margin
chain through #content computed to 0 and the 56px applied
nowhere. Fix (engine, DocumentLayout.cs): the chain scan
(ChainMargin, shared by EffectiveTopMargin and
EffectiveBottomMargin) looks through anonymous boxes that
hold nothing in flow; a wrapper holding in-flow inline
content still ends the chain (a line box separates margins).
Fixtures: section 161 (4 checks, including the in-flow
negative control). Interrelationship: (1b) and (3) are both
kevlar-shape platform gaps found through the icon subtree,
but mechanically independent (cascade keyword resolution vs
margin-chain scan); (2) is independent of both.

REMEASUREMENT (state settle, predicate verbatim; three draws
timed out at the application-state stage on base-build
servings - the standing lottery - before a kevlar draw
settled; harness census confirmed the predicate satisfied on
the same build): kevlar-csr4, both engines settled complete:
101 layout pairs, 101/101 measured, within tolerance 73
(csr3 pre-(3) draw: 59 of 100; baseline fullest draw: 43 of
109), beyond 28, median edge error 0, height-exact 95 of 102
elements, ambiguous 0, onlyInChrome 99, onlyInNct 5.
ytd-page-manager dy -56 -> 0; #content dy 0; ytd-browse
dy 0; all four mini-guide entries dy 0 dh 0; the stamped
icon svgs are captured and paired at dy 0 dh 0. The
remaining onlyInChrome svg family (23) is svg INTERNALS
(path/g) - the recorded replaced-leaf box-generation
boundary, unchanged. Ordinary page (slashdot, state mode):
779 pairs, 779/779 measured; top of page exact (dy 0 through
the header), divergence grows down the page to a body height
delta of -410 over ~10,600px - the standing line-metrics
drift accumulating per story, no regression in kind (this
tranche's mechanisms produce localized effects, and the
Checks/Parity suites carry the slashdot-shaped fixtures).

Gates (explicit worktree paths, build/run separate, JSC
EB2ABB0F...DB52 verified in the run): Checks defaults 2489,
opt-out 2487, FRAG_INDEX=0 2489, ParityChecks 0 - baselines
2464/2462/2464/0 plus sections 159 (12), 160 (9), 161 (4),
all first-attempt clean on the final tree. Two fixture
corrections during gating were the fixtures' own artefacts
(the detached-collection length is 4, matching Chrome's
HTML,HEAD,TITLE,BODY; the section 161 negative control's
line box is 44px, not the inline-block's 40). The App was
rebuilt for the remeasurement. Changed files: (browser)
src/Nct.Browser.Core/JavaScript/DomBindings.cs (document
.all), src/Nct.Browser.Checks/Program.cs (sections 159-161);
(engine submodule) csharp/Nct.Layout/Browser/Cascade.cs
(CSS-wide keywords), csharp/Nct.Layout/Browser/
DocumentLayout.cs (margin chain); both task lists. Probe
and fixture material lives under C:\dev\operand-probe,
C:\dev\csr-probe, C:\dev\csr-engprobe and C:\dev\cc-work on
the rig, not in the repo. Side findings, recorded not
chased: document.createElement('yt-icon') throws in the NCT
eval context (TypeError evaluating 'k.call'; app
construction unaffected); el.matches(':defined') throws
"Unsupported pseudo-class:defined"; the title IDL property
does not reflect (id does); getComputedStyle returns '' for
an undeclared display where Chrome returns the initial
'inline' (the style API's standing initial-value coverage,
not the keyword mechanism - layout treats it correctly).

---

## Box generation for replaced-leaf subtrees: SVG descendants + button internals (2026-12-06)

Diagnosis (Chrome for Testing 158, fixtures fx-svg / fx-button
under C:\dev\bg-fixtures, boxes measured through the compare
harness): neither capture dropped boxes - box generation
never created them, by engine design at two sites in
BoxGeneration.cs (svg replaced leaf, subtree not walked;
button control leaf, content makes no child boxes).

SVG, as Chrome boxes it: descendants of an <svg> get the
element's tight fill-geometry bounds mapped by the
viewBox->viewport transform and any transform attributes.
Tight bounds are required (a cubic's box is its curve apex,
not its control polygon); geometry is NOT clipped to the
viewport; g is the union of its children; defs/title/desc
and display:none subtrees are absent; visibility:hidden IS
boxed; a nested svg's rect is the union of its mapped
children, not its viewport rect; transformed elements carry
no Chrome layoutRect (client category only); <use> is the
referenced element's bounds offset by (x,y); stroke alone
contributes nothing; SVG <text> IS boxed by Chrome
(measured 36.55x17 on the fixture) but kevlar does not
exercise it - measured and recorded, NOT built. The paint
slice already owned this geometry (SvgGeometry in the
browser repo: Skia TightBounds, use resolution, transforms);
the engine consumes it through a provider instead of
duplicating a path parser. Only the transform-attribute
parser was newly written, engine-side.

Button, as Chrome boxes it: children are ordinary flow
content in the button's content box, originating at the
content-box origin (+8,+3 on the fixture UA metrics). The
block-flow stack is vertically centred by (contentHeight -
naturalHeight)/2 under definite heights including flex
stretch; horizontal centring is text-align only (UA sheet:
center - author rules override, an ancestor's does not);
display:flex on a button is honoured; width is shrink-to-fit
content width, never fill, with no host metrics floor
(Chrome measures an 8.91px content button at 8.91px);
height grows to content (definite and forced heights do
not grow); child margins apply inside (no collapse-through
for any control); input[type=submit] unchanged.

Built (engine): BoxGeneration gains an optional
ISvgGeometryProvider parameter (absent = the old leaf
behaviour exactly; the child-frame call site passes none).
An svg root's subtree is walked into a dedicated box subtree
(BoxData carries the local bounds, the element's own
transform, and the viewport spec): containers (g, a, switch,
nested svg, any element with element children) carry no own
bounds and union their children at layout; leaves take
provider bounds; pruned subtrees are the paint-layer set
(defs, title, desc, metadata, style, script, clipPath,
mask, pattern, marker, symbol, filter) plus display:none.
DocumentLayout lays the subtree out in a dedicated SVG pass
(the viewBox matrix mirrors SvgGeometry.ViewBoxMatrix;
nested svg x/y + viewBox honoured when both width/height
attributes are present, translation alone otherwise - the
100%-default case is a recorded approximation), emitting
hit-test-transparent fragments parents-first; SVG children
never enter CSS formatting or positioned scope. Buttons
walk their content for ControlKind.Button only (other
controls stay leaves): content-derived intrinsic widths,
content width by the FitContent formula, height growth
before the min/max clamp, vertical-centring shift of the
block-flow child stack, no margin collapse-through.
Cascade's UA button rule gains text-align: center.

Built (browser): SvgGeometry.LocalBBoxForBoxes - the same
bounds as the getBBox surface except visibility does not
suppress (own or inherited); display:none still does.
BrowserPageView implements the provider and passes it at
the main Generate call; the host no longer paints a label
for <button> elements (layout paints the content now;
<input> buttons keep the host-painted label; the focus ring
is unaffected). One interaction fix the new fragments
exposed: DispatchClickCore resolved the event target from a
text hit but looked the control up by the text node's own
id, so clicking a button's label never activated it - the
control now resolves by ancestry from the hit node (found
by the Checks gate's reset-button check).

Three mechanism fixes beyond the core design, each
probe-diagnosed on minimal fixtures: (1) exact-fit wrap -
a derived content width can tie the longest run exactly,
and the border-box extras round-trip erodes ~1 ulp so the
strict fit tests wrapped the last fragment; a 0.01px
tolerance now applies at the three fit tests (FlowScaffold,
InlineFormatting, LineBuilder), mirroring Chrome's 1/64px
LayoutUnit quantization and the engine's existing 0.01
idiom. (2) a flex container's min-height never reached
line cross sizing, so align-items:stretch never stretched
auto-height items (proven general on a plain div fixture);
single-line row containers now floor the line cross size
at min-height beside the definite-height assignment.
(3) inline-level flex children grouped into run entries
were never stretch-relaid (the fallback keyed on the
synthetic run id); a run holding exactly one non-text node
is now relaid out via LayoutBox like a block item.

Design reversal, recorded: the button walk was first gated
to element content only, preserving the metrics-size +
host-label contract for text-only buttons and two
ParityChecks assertions. Fixture b13 (text-only button,
width:80px, wrapping label: Chrome height 51, gated NCT
stayed at the metrics height 21) proved the compromise
leaves real Chrome behaviour unbuilt, so the walk is FULL:
all button content boxes, including text. The two
ParityChecks assertions were updated to the new contract
(the FakeControls "Save" button is content-sized 42.6667
from the stub measurer instead of the stub metrics' 80, and
the label text fragment is now asserted to exist). The
production host is self-consistent - its metrics derive
from the same measurement layout uses - so content width
equals metrics width for text-only buttons in production;
the divergence is only the stub's synthetic metrics and
the host's 24px floor for near-empty labels. Childless
buttons keep the metrics contract.

Contract supersession: docs/GEOMETRY-CONTRACT.md's Class 2
decision (SVG internals are paint-layer geometry, no
fragments, permanently) is superseded for capture and
comparison by this tranche - SVG descendants and button
internals now generate boxes and fragments. Painting is
unchanged (the painter still walks the SVG subtree itself;
button content is painted by layout, the host label is
suppressed for <button> elements only).

Fixtures: fx-svg 54/54 compared pairs within tolerance,
layout edge error median/p95/max = 0 (every box exact);
the sole onlyInChrome is the SVG <text> case, deliberately
not built. fx-button 46/46 within tolerance, 0 beyond,
0 disjoint. fx-flexprobe 5/5 after the min-height floor.
Checks section 162 (17 checks, full-pipeline idiom):
SVG - viewBox scaling, tight curve bounds, g transform
composition, use + defs, display:none vs visibility:hidden,
nested svg, circle + stroke-only path, preserveAspectRatio
none; button - icon+label content sizing, svg-in-button,
height growth (exactly 42), definite-height centring,
wrapped-text growth, child margin inside, childless
metrics floor (exactly 24), flex-stretch centring,
display:flex button children on one line.

Gates (explicit worktree paths, build/run separate, JSC
EB2ABB0F...DB52): Checks defaults 2506, opt-out 2504,
FRAG_INDEX=0 2506, ParityChecks 0 - baselines 2489/2487/
2489/0 plus section 162 (17), all clean on the final tree.
The first gates run caught the click-ancestry defect above
(the reset-button check); fixed and re-run clean.

Remeasurement (kevlar, state-settled protocol, the verbatim
predicate): the boot lottery was severe this session - of
six interleaved 60s-budget attempts (three this build,
three pristine 419c3dc), five timed out on the NCT settle
INCLUDING ALL THREE PRISTINE RUNS, so the stall is
environmental (live serving), not a regression of this
tranche; a fixed-bytes replay (bb-replay on the captured
kevlar pair) also shows this build and pristine reaching
identical states. The one settled draw (this build):
146 pairs, within tolerance 102, median edge error 0,
height-exact 137/146, onlyInChrome 44, onlyInNct 25.
Against the baselines (csr4: 101 pairs, within 73,
height-exact 95/102, onlyInChrome 99 of which the svg
path/g family 23, onlyInNct 5; a pristine draw earlier the
same evening: 125 pairs, within 93, onlyInChrome 74,
onlyInNct 1 - draws differ in served content, so the
deltas are directional, not exact): the svg family is
transformed in kind - 18 svg-family pairs now pair (paths
among them; the svg roots paired before), 6 within
tolerance in the layout category, the rest pairing in the
client category only (transformed elements) or missing by
a few px on complex icon paths. onlyInChrome path/g is 19/2
and onlyInNct path/g is 18/2 - near-symmetric counts: the
boxes now exist on both sides but largely fail to pair,
a set-membership / structural-identity divergence for
shadow-stamped icon subtrees that belongs to the
comparison line, not a geometry absence. Button internals:
5 buttons paired (3 within); div/span onlyInChrome down
to 7/2 from 12/8 at the completeness baseline. Open on
this evidence: whether Chrome's tight bounds for
arc-bearing icon paths differ from Skia TightBounds
(unfixtured - the fixture shape set incl. cubics is
exact); SVG <text> boxes (measured, not built); the
nested-svg 100%-default approximation. Slashdot (state
protocol): 787 pairs, both sides settled, dy growing
smoothly 0 to -430 down-page - the standing line-metrics
drift, no regression in kind.

Changed files: (engine submodule) csharp/Nct.Layout/
Browser/BoxGeneration.cs (provider, svg walk, button
walk), csharp/Nct.Layout/Browser/DocumentLayout.cs (SVG
layout pass, button sizing/growth/centring, flex
min-height floor, run stretch, collapse-through guard),
csharp/Nct.Layout/Browser/Cascade.cs (UA button
text-align), csharp/Nct.Layout/Browser/InlineFormatting.cs,
csharp/Nct.Layout/Scaffolds/DynamicScaffolds.cs,
csharp/Nct.Layout/Scaffolds/LineBuilder.cs (fit tolerance),
csharp/ParityChecks/Program.cs (stub-provider check, two
button assertions updated); (browser) src/Nct.Browser.
Rendering/SvgGeometry.cs (LocalBBoxForBoxes), src/Nct.
Browser.Rendering/BrowserPageView.cs (provider, label
suppression, click ancestry), src/Nct.Browser.Checks/
Program.cs (section 162); both task lists. Fixture and
probe material lives under C:\dev\bg-fixtures and
C:\dev\bg-work on the rig, not in the repo; a pristine
comparison worktree (C:\dev\nct-bgbase) and its replay
harness (C:\dev\bb-replay-base) were created for the
stall investigation and left in place. NO commits by the
agent - the parent lands.


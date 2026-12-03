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

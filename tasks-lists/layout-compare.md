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

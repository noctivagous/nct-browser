# Geometry contract for elements without layout fragments

Some elements have no fragment in the layout result: table row
groups and rows (`thead`/`tbody`/`tfoot`/`tr`), table column groups
and columns (`colgroup`/`col` — Chrome reports them with the
column's x/width and the table's y/height), and the children of
an `<svg>` element. The two classes are different in kind, and this
contract treats them differently. It defines what each observing
surface — diagnostics and comparison, script-facing DOM geometry,
hit testing, and accessibility — must do for each class, so the
absence of a box is a stated behaviour, not an accident each surface
improvises around.

Established facts the contract rests on (2026-12-01):

- The table formatter computes row heights and cell rects
  (`TableFormatting.TableLayout.RowHeights`); row and row-group
  geometry exists at layout time. Box generation simply does not
  emit fragments for rows or row groups — cells are placed directly
  under the table.
- An `<svg>` element is a replaced box; its subtree makes no boxes
  by design (asserted in ParityChecks). The host paints the subtree
  from the DOM (`FragmentPainter` takes `svgRoots` and the
  document), so SVG-internal geometry lives in the paint layer,
  which owns path data, shapes and transforms.
- Script geometry today is `offsetWidth`/`offsetHeight` only
  (`IElementLayoutBridge.GetOffsetSize`: the union of the element's
  fragments). An element with no fragments reads 0 — the same answer
  as `display:none`, which is correct for one class below and wrong
  for the other.
- Hit testing walks fragments (`LayoutResult.HitTest`) and then
  DOM ancestry, so a click on an `<svg>` inside a link resolves to
  the link today.
- There is no page accessibility tree yet; controls expose roles
  through the debug `/controls` surface only.

## Class 1 — table structure boxes: real CSS boxes, must emit

`tr`, `thead`, `tbody`, `tfoot`, `colgroup` and `col` are CSS boxes
(display: table-row, table-row-group, table-header-group,
table-footer-group, table-column-group, table-column). Chrome
reports them, pages can style them (backgrounds paint over the row
area), and script can measure them. Their absence is a gap, not a
design.

Required behaviour:

- **Layout**: the engine emits a fragment for every row and row
  group that generates cells. A row's border box is the table's
  content-box width at the row's y, with the row's height; in the
  separated-borders model the row spans the full table width
  including border spacing, matching Chrome's reported boxes. A row
  group's box is the union of its rows (plus the spacing between
  them, as Chrome reports it). A row group or row whose cells are
  all `display:none` emits nothing. A column's box is the column's
  x and width with the table's y and height (inside the table's
  border box, as Chrome reports it); a column group's is the union
  of its columns.
- **Diagnostics / comparison**: once emitted, these elements compare
  like any other box. Until the emission slice lands, compare.py
  keeps reporting them as Chrome-only failures — the gap stays
  visible on purpose.
- **DOM geometry**: `offsetWidth`/`offsetHeight` (and any future
  rect API) answer from the emitted fragment, like any element.
- **Hit testing**: rows, row groups, columns and column groups are
  never hit-test targets in their own right — a point in a row
  lands on the cell under it
  (cells are emitted and paint above), falling back to the table.
  Event targeting is unaffected either way: DOM events bubble
  through `tr`/`tbody` by ancestry regardless of fragments.
- **Accessibility**: when a page accessibility tree exists, rows
  and row groups appear with their DOM roles (row, rowgroup) and
  the emitted boxes as their bounding rects.
- **Painting**: a row or row-group background paints over its box
  area, below its cells. (Today backgrounds on `tr` are not
  painted; the emission slice owns this too.)

Implementation is a named follow-on slice, not part of this
contract: retain row/row-group spans in the table layout result
(the formatter already computes row heights) and emit the fragments
during the table's layout in DocumentLayout, with a ParityCheck for
row geometry and a conformance-tables re-run as its gate.

## Class 2 — SVG internals: paint-layer geometry, never layout boxes

Children of `<svg>` (`path`, `circle`, `g`, …) are not CSS layout
boxes. Their geometry is defined by SVG attributes, the viewBox
transform and the host's path/shape evaluation — all paint-layer
knowledge. The layout engine must not grow a second SVG geometry
model to answer for them.

Required behaviour:

- **Layout**: no fragments for SVG-internal elements, permanently.
  The `<svg>` element itself is a replaced box and is emitted.
- **Diagnostics / comparison**: compare.py classifies SVG-internal
  elements as *expected absent*: reported in their own bucket in
  the text and JSON output, never counted as failures. An `<svg>`
  root with no NCT box remains a failure.
- **DOM geometry**: SVG-internal elements are answered by a host
  geometry service in the paint layer (the code that already parses
  the subtree to paint it): bounds = the element's geometry bounds
  mapped through the viewBox/viewport transform, i.e. what
  `getBBox()` + the SVG viewport mapping give in a browser.
  **Implemented** (2026-12-01): `SvgGeometry` in the rendering layer
  mirrors the painter's DOM walk; script `getBBox()` is answered
  through the element layout bridge with the element's local-space
  bounds (geometry attributes and descendants; descendants'
  transforms applied, the element's own transform excluded; fill
  geometry only, tight curve bounds for paths). Elements the paint
  layer does not evaluate (text, unknown leaves, hidden subtrees)
  and non-SVG elements read the defined zero rect — never a wrong
  non-zero. Building this service also exposed and fixed a reversed
  composition order in `SvgPainter.ParseTransform` for
  multi-function transform lists, which paint and geometry share.
- **Hit testing**: a point inside an `<svg>` hits the `<svg>`
  element's fragment (or an emitted ancestor's), and event/link
  resolution proceeds by DOM ancestry, as today. Which SVG child
  is under the point is a paint-layer refinement (pointer-events
  on SVG children) and is out of scope until the geometry service
  exists.
- **Accessibility**: an `<svg>` is one accessible node (role img,
  named by its `<title>`/aria-label when present). Its children are
  not separate accessible nodes unless the future paint-layer
  service names them; a screen reader gains nothing from raw path
  nodes.

## Class 3 — not-rendered content: no box, by design

The content of a closed `<details>` beyond its first `<summary>`
generates no box: box generation skips it, exactly as it skips a
`display: none` subtree. Chrome differs in mechanism — it retains
a layout for the hidden content (its rect APIs report positions
for it, below the collapsed details box) while not rendering it.
We do not retain that layout: the elements have no fragment, and
script geometry queries for them answer as for any boxless
element. The comparison harness classifies Chrome's retained
rects for such content as expected-absent. If find-in-page or a
similar surface ever needs positions for hidden details content,
that is a named future slice, not a silent behaviour change.

## The general rule

Every element a page can observe falls in exactly one class:
emitted (a layout fragment exists), Class 1 (a CSS box the engine
must emit — absence is a bug with a named slice), Class 2
(geometry owned by a non-layout layer, with a defined interim
answer), or Class 3 (not rendered: no box, by design). A surface
that meets an element it cannot classify raises a diagnostic
rather than improvising a zero.

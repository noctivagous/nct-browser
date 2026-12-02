# Side-by-side comparison with Chrome for Testing

Chrome for Testing is the reference browser. NCT Browser and Chrome load
the same page at the same layout width; box locations are queried from
both — Chrome over the Chrome DevTools Protocol, NCT through its own
debug server — and joined by DOM path. When the boxes agree, our layout
is accurate; the report lists every element whose box differs, every
element Chrome renders that we have no box for, and vice versa.

## Setup (rig)

- Chrome for Testing **158.0.8127.88** (win64) lives at
  `C:\dev\chrome-for-testing\158.0.8127.88\chrome-win64\chrome.exe`,
  downloaded from the official chrome-for-testing-public bucket
  (see https://developer.chrome.com/docs/automation-and-testing/chrome-for-testing).
  To update: fetch `last-known-good-versions-with-downloads.json` from
  googlechromelabs.github.io, download the new win64 zip, expand beside
  the old version, bump the version in `launch-side-by-side.ps1`.
- Python 3.10 on the rig needs `websocket-client` (pip) for CDP.
- NCT Browser must be built (its debug server is part of the app).

## Run

```powershell
# in the rig's interactive session (or through RigAgent):
powershell -File tools\compare\launch-side-by-side.ps1 https://example.com/
python tools\compare\compare.py https://example.com/ --json report.json
```

`launch-side-by-side.ps1` starts both browsers if needed and tiles
them over the work area using the official calls properly:
`SPI_GETWORKAREA` for the usable area,
`DWMWA_EXTENDED_FRAME_BOUNDS` for each window's VISIBLE rect (the
outer rect includes invisible resize borders and shadow — tiling by
it overlaps), and `SetWindowPos` corrected by those margins, so the
visible bounds touch but never overlap. It then width-adjusts the NCT
window in a loop until the app's own reported layout viewport equals
the target (auto: the largest width that fits both windows as equal
halves). Chrome opens with `--remote-debugging-port=9223` and a
dedicated profile (`C:\dev\cft-profile`).

`compare.py` makes the tested viewports comparable by construction:
it navigates NCT first (`POST /navigate` on its debug server), reads
the app's MEASURED layout viewport from `/state`, pins Chrome to
exactly that width via CDP `Emulation.setDeviceMetricsOverride`, and
verifies Chrome's `window.innerWidth` matches within 1px — if not, it
refuses to compare (exit 2). Only then does it diff the boxes.

## Reading the report

- **within tolerance** — boxes agree (default tolerance 1.5px).
- **mismatched** — same element, different box; deltas are NCT minus
  Chrome, sorted by the largest component.
- **in chrome, no NCT box** — an element Chrome renders that we do not:
  a missing feature (script not run, element not laid out), not a
  mis-measurement.
- **expected absent** — elements with no layout box by design, per
  `docs/GEOMETRY-CONTRACT.md`: class 2 (elements inside an `<svg>`
  subtree) and class 3 (content of a closed `<details>` beyond its
  first summary — Chrome retains layout rects for it but does not
  render it; we generate no box). They are reported in their own
  bucket and do not fail the run. Table rows and row groups are NOT
  in this class: they are class 1 (real CSS boxes the engine must
  emit), so they keep failing as chrome-only until the emission
  slice lands.
- **NCT box, not in chrome** — we produced a box Chrome does not have.

## Conformance suite

`suite.txt` is the manifest for the reduced-fixture suite: one line
per page, `<mode> <page>`, where mode is `compare` (box comparison
against the DSF-1 reference) or `linediff`. The five
`conformance-*.html` fixtures each isolate one rule area with numbered
cases — table sizing, margin collapse, inline/block, the flex line,
and font-sensitive intrinsic sizing — so a failure names the rule,
not just the page. `run-suite.ps1` runs the whole manifest against
the live app and prints a per-page pass/fail summary:

```powershell
powershell -File tools\compare\run-suite.ps1 -Tag conf1
```

(prerequisites: app launched with the debug token, DSF-1 reference
Chrome on 9224, testpages server on 8793). Adding coverage is adding
a fixture (or a case to a fixture) plus one manifest line.

First full run (2026-12-01, DSF-1 reference): 8 of 17 manifest rows
exit 0. The rows that do not are the already-classified ones
(metrics-fixture's Times New Roman 8pt line, hidden-inputs' table
border-spacing cases, strut-ib's control metrics, inline-geometry's
Chrome-only `svg/path` — the non-emitted-box question) plus four
findings the new fixtures isolated, recorded here rather than fixed
under this item:

- **Tables**: `table-layout: fixed` is not honoured — columns size
  as auto layout and explicit `<col>` widths are ignored (cases t2,
  t3). A percentage width on a cell in auto layout does not resolve
  against the table width the way Chrome resolves it (t5: the 25%
  cell measures 209.7px against Chrome's 100px of the 400px table).
  `border-spacing` is applied between cells and rows but not at the
  table's edges (t6: first cell at x=0 where Chrome puts it at the
  10px spacing; the table ends up 20px narrow and 12px short).
  Auto layout, colspan, cell padding/borders and rowspan pass
  (t1, t4, t7–t10). `tbody`/`tr` (and `colgroup`/`col`) boxes are
  Chrome-only throughout — geometry contract class 1, see
  `docs/GEOMETRY-CONTRACT.md`.
- **Margins**: a top border on the parent does not stop parent/child
  top-margin collapse (m3: the child's margin collapses through and
  the parent is 17px short); the empty-block collapse-through chain
  under-collapses (m5: the stack ends 3px low and 20px tall).
  Sibling collapse, the padding stop, negative-margin combinations,
  the BFC stop and both bottom-margin cases pass (m1, m2, m4, m6–m10).
- **Flex**: `align-items: baseline` does not align baselines — items
  sit at the line top (f8: the small item is 11px high and the line
  11px short). Grow, shrink, space-between, center, wrap, gap,
  column and `flex: 1` pass (f1–f7, f9, f10).
- **Intrinsic sizing**: max-content with mixed font sizes
  mis-measures the smaller runs (i7: "small " measures 37.3px against
  Chrome's 41.8). The inner-html fixture (added with the innerHTML
  fix, below) shows the same displacement in normal flow, which
  reclassifies it: when a text segment ends with a space and a
  differently-styled inline element follows, the following element
  sits one space width (4.45px at 16px Arial) too far left — the
  segment-final space is dropped from placement, and intrinsic
  widths inherit the same loss. Single-font max/min-content, the
  Courier New font-sensitivity pair, fit-content clamping, float
  shrink-wrap and collapsed-space handling pass (i1–i6, i8–i10).
- **Inline/block** (conformance-inline-block.html): all ten cases
  pass, including anonymous-block splitting, block-in-inline
  splitting and the overflow:hidden inline-block baseline rule.
- **bidi.html** under box comparison (it was previously only
  linediffed): three span boxes in the RTL block sit at their
  line-start positions rather than Chrome's union positions — the
  inline-box reporting rule for RTL content is an open question
  alongside the non-emitted boxes.

A sixth fixture, `inner-html.html`, joined the manifest with the
innerHTML fix (2026-12-01): content set through `innerHTML` — which
was not wired at all before that fix, so the elements stayed empty —
now lays out (7 within tolerance, no missing boxes); its two
remaining mismatches are the segment-final-space displacement
described under intrinsic sizing above.

The WPT linediff sweep is manifest-driven the same way:
`testpages/wpt/pages.txt` lists the pages, and `run-wpt-lines.ps1`
reads it. Adding a WPT page is dropping the verbatim test file into
`testpages/wpt/` and adding its line. Two pages joined the sweep on
2026-12-01 by exactly that route: `break-spaces-002.html` and
`pre-wrap-001.html` (css/css-text/white-space, fetched from the WPT
mirror on chromium.googlesource.com). First sweep with them:
`pre-wrap-001` wraps identically (exit 0); `break-spaces-002` is
classified by linediff itself as a boundary case — the deciding
margin is under 0.5px, so the wrap flips on sub-pixel rounding —
and joins text-parity's Courier New line in that class.

## DOM and relations diffs

```powershell
python tools\compare\domdiff.py https://example.com/
python tools\compare\relations.py https://example.com/
```

`domdiff.py` compares the two DOM trees by path: structure, the probed
attributes (id, class, href, src, rel, style, lang, dir), and each
element's own text. It answers "is it the same document".

`relations.py` compares how the boxes RELATE — the gaps between
siblings and the overlaps between elements — running
ai-live-web-editor's layout analysis (`buildLayoutAnalysis`, vendored
under `ale/` with one appended export, driven by `ale/analyze.mjs`
under node) over both browsers' box lists. Chrome's boxes come from
the CDP walker; NCT's come from the debug server's `/fragments` — the
layout engine's own fragment border boxes, so the NCT side needs no
separate probe. Relations are invariant to a uniform offset, so a
systematic shift (window frame, scrollbar reservation) cancels out
and real spacing differences stand out. Exit 0 = relations identical
within tolerance (default 1px).

## Line-level diff

```powershell
python tools\compare\linediff.py https://example.com/
python tools\compare\linediff.py http://127.0.0.1:8793/text-parity.html --all
```

Element boxes can agree while the words inside wrap at different
places. `linediff.py` compares, per text block (joined by DOM path):
the resolved typography (family list, the typeface actually used —
Chrome's platform fonts via `CSS.getPlatformFontsForNode`, NCT's
per-fragment fallback-aware face — size, weight, style, line height,
letter/word spacing), the available content width, each line's text,
bounds, baseline and remaining width, and for the first differing line
the four-point diagnosis: the measured width of the shared prefix, the
break word and its preceding space on both sides, and the candidate
width each engine accounted when it decided to wrap, versus the space
available. The verdict classifies the difference: available width /
different font or fallback / measurement difference / line-builder
decision difference / boundary case (the deciding margin is under
0.5px, where the two text stacks' rounding legitimately flips a wrap).

NCT's side comes from `GET /lines` on the debug server: the layout
engine records every block-flow line (`LayoutResult.Lines`) with its
fragments' placed widths, word-only widths, trailing-space advances
and resolved faces. Chrome's side word-ranges come from DOM Ranges
over the live page (CJK characters are single tokens, matching NCT's
segmentation). Lines inside flex/grid/table items and inline-blocks
are not recorded yet; lines inside positioned subtrees are. Blocks
that appear only in Chrome are reported
as missing NCT output (see `testpages/flex-text.html`), and blocks
only in NCT are reported as having no Chrome counterpart, so neither
side's omissions pass silently.

Fixtures live in `testpages/`: `text-parity.html` is the controlled
page (explicit Arial / Courier New, fixed widths — measurement and
line building with font availability held constant), and `wpt/` holds
selected Web Platform Tests (css/css-text) served the same way, with
`Ahem.ttf` installed per-user on the rig so both engines resolve the
test font identically. Known results (2026-11-30): the fixture wraps
identically except one Courier New line that is an exact boundary
case; `wpt/trailing-ideographic-space-001.html` — its positioned
`width: max-content` boxes now shrink-wrap (they previously took the
full containing-block width) and its `<br>` breaks are honoured, so
the box structure matches Chrome; its widths then matched Chrome
exactly once script-aware font fallback landed (below). One line
record still groups the ideographic space with the preceding kana
where Chrome's records split it, at equal line widths — a
tokenization difference in the records, not a wrap difference. The
The `ch` unit and the line-breaking properties landed after that
(2026-11-30): `hanging-whitespace-004`, `white-space-normal-011`,
`break-spaces-001`, `word-break-break-all-001` and
`line-break-anywhere-001` now all wrap identically to Chrome. Three
harness lessons came with them, all in the Chrome collector, not
the engine: a word-level Range rect is the union of every line a
wrapped word touches, so the collector now pools per-character
rects per line and tokenizes each line in document order (spelling
stays logical in RTL text; the lines map sorts words by x for
visual order); a line holding only a `&nbsp;` still counts as a
line (an empty placeholder word keeps later lines from shifting);
and a zero-size character rect (U+FEFF) is carried onto the next
character's line instead of dropped, with U+FEFF excluded from the
separator test (JS `\s` matches it; it is ZWNBSP, not whitespace).
On `line-break-anywhere-001` the wrap decisions match on all 19
lines; the per-line widths and baselines still differ because the
UA monospace defaults differ (below). One record note on
`hanging-whitespace-004`: NCT's line record width includes hanging
(pre-wrap) spaces at full advance; the wrap decisions match.

## Known systematic differences

- **UA monospace defaults.** Chrome resolves `monospace` to
  Consolas and applies its 13px default fixed-pitch size; NCT maps
  monospace to Courier New at the inherited size (16px). Diagnosed
  on `line-break-anywhere-001` (content width 7.1 vs 9.6 for the
  same `1ch` box): the wrap decisions match because both boxes are
  exactly 1ch of their own font, but per-line widths and baselines
  differ throughout. Not yet adopted — changing the UA default is
  its own decision, not a harness fix.
- **CJK fallback (resolved 2026-11-30).** Per-character platform
  fallback (SKFontManager.MatchCharacter) answered with UI fonts —
  Yu Gothic UI, whose U+3002 advances 10.62px and U+3042 13.06px at
  16px against 16.00 in the document fonts — and alternated faces
  inside a word; example.com's Chinese paragraph wrapped one
  character late and the WPT fixture's kana measured narrow.
  Fallback is now script-aware (ICU script runs, one document font
  per run, neutrals clustered with their run): the paragraph wraps
  identically with Microsoft YaHei resolved on both sides, and the
  fixture's widths match Chrome's exactly. Details in
  `docs/ARCHITECTURE.md`, "Script-aware font fallback"; the
  `fallbackprobe` CLI verb reproduces the measurements.
- **Fonts.** Same reported family and closely matching advances;
  visual rendering differs, cause under investigation. On
  `testpages/flex-text.html` both browsers select Arial (Chrome's
  platform-font report attributes 100% of the glyphs to Arial; NCT's
  fragments resolve to Arial) and the paragraph measures 429.8px (NCT)
  vs 429.6px (Chrome), so a different font family is unlikely to be
  the cause of the visible difference. What is established so far
  (2026-11-30, via the `fontprobe` CLI verb and pixel analysis of
  both screenshots — device scale 1 and weight 400 on both sides):
  - NCT's painter sets only `SKPaint.IsAntialias`; its SKFont takes
    the defaults, measured at runtime as edging=Antialias,
    hinting=Normal, subpixel=False, linearMetrics=False. In NCT's
    screenshot every ink pixel is neutral gray (0 of 4,696 ink pixels
    show channel divergence): grayscale antialiasing, no subpixel
    rendering.
  - In Chrome's captured screenshot 85% of ink pixels (4,399 of
    5,158) show strong channel divergence (max 181): subpixel
    antialiasing is present in Chrome's rendered output. Chrome's
    exact hinting mode and pipeline are not exposed by our tooling,
    and whether the two sides loaded the identical font file — as
    opposed to the same reported family — has not been compared
    directly.
  - Separately, NCT's measurer and painter originally shaped through
    different paths (HarfBuzz via the measurer; Skia's text path in
    the painter) whose advances are not identical: plain runs agree
    (−0.09px over 186px at 16px Arial), ligature strings differ by
    ~0.3px, kern pairs by +1.2 to +1.8px (the text path's measurement
    is wider — it does not reflect the kerns the shaper applies), and
    Arabic by +25.5px. The painter now consumes the same shaped runs
    as the measurer — glyph IDs, glyph origins and the selected font
    runs, painted as positioned text blobs — so painted placement is
    the shaped measurement by construction. Verified end to end on
    `testpages/glyph-paint.html` at 64px (ink widths, old painter →
    new): "AV" 85 → 80 and "To" 70 → 63 (the shaped kern amounts,
    ×4), the unkerned control string unchanged at 371, "ffi"/"office"
    in Times New Roman 56 → 55 and 145 → 144. Arabic paints its
    shaped (joined) letterforms, and bidirectional layout is now
    implemented (ICU-resolved levels, per-line visual ordering), so
    Arabic word order matches Chrome as well; the remaining Arabic
    differences are advance metrics under fallback, and script-aware
    fallback clustering is still open. A rasterization change
    should still get its own advance measurements rather than
    assuming layout is unaffected.
## Residuals from the follow-on programme (2026-12-01)

The suite stands at 16 of 20 pages passing; the four failing pages
fail on these named items only:

- **Auto-layout percentage distribution (conformance-tables t5).**
  A cell at `width: 25%` of a 400px table measures 209.74px in NCT
  against 100px in Chrome: auto layout's percentage handling feeds
  the fixpoint differently from Blink's distribution. Investigated
  separately by design; the fixed-layout path is unaffected.
- **Button control metrics (conformance-flex f12, strut-ib,
  probe-button.html).** The host's `GetControlMetrics` gives a
  button `textHeight + 11` (≈29px content height against Chrome's
  21px total) and treats the metrics width (label + 12px allowance)
  as a content width under content-box sizing, where Chrome sizes
  controls border-box. The button's baseline alignment itself is
  correct; the intrinsic size calibration is the residual. The
  host metrics are shared fudges across control kinds — recalibrating
  is its own slice, against the form-controls fixtures.
- **metrics-fixture.html.** Ten mismatches in the Times New Roman
  8pt text at ~1px per line (font-metrics rounding at small sizes);
  the Arial cases on the same page match.
- **hidden-inputs.html h4/h5 (recheck owed).** The UA cell padding
  and border-spacing added with fixed table layout changed bare-table
  geometry suite-wide (bare-table.html now matches exactly); the
  hidden-inputs cases that assumed the old spacing should be
  re-measured before they are next read as failures.
- **Margin collapse through a self-collapsing first child.**
  `EffectiveTopMargin(parent)` does not recurse through a
  self-collapsing FIRST child of the parent; chains starting at the
  second child collapse correctly (slice 2).
- **Sliced-word owned hang (slice 6 corner).** When a word is split
  across elements by cluster slicing and its trailing space is owned
  by the same element that owns the word's logical end, that
  element's box does not extend over the space. No fixture exercises
  the corner; the whole-word owned case is covered.
- **Dynamic selector state limits (slice 8).** Script-side
  `querySelector(':hover')` receives no interaction snapshot (the
  host passes state to the cascade, not to script matching);
  `:visited`, `:user-valid` and `:user-invalid` never match;
  `:focus-visible` shares `:focus`'s answer.

- Chrome elements with zero-size boxes or `display:none` are excluded
  from the comparison (head content, scripts).
- The comparison uses the FIRST fragment per element on the NCT side
  (the principal box); elements split across lines are compared by that
  box only.

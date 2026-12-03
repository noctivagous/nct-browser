# Architecture

## Repo split

`nct-browser` is the host application. `nct-layout-engine` is the library.
The boundary is interface-shaped:

- Contracts the engine owns: `IHtmlByteParser` (bytes in, fully managed parsed
  tree out; the parser owns decoding and native cleanup), the text-measurement
  interface used by inline formatting, and the fragment tree the painter walks.
- Implementations the host owns: anything with a native dependency (Lexbor,
  JavaScriptCore, HarfBuzz) or a platform dependency (SkiaSharp, MAUI).

The engine stays fully managed and dependency-free so its other consumers
(the TS/GDScript ports, the Floating Marker shell kit) never inherit a native
library through it.

## Engine consumption

The engine is a git submodule at `external/nct-layout-engine`, referenced by
project reference from `src/Nct.Browser.Core`. The submodule pin is the
engine version the browser is built against; advance it deliberately.

## Pipeline

fetch (HttpClient, bytes) → parse (Lexbor binding → `ParsedHtml`)
→ import (`HtmlImport`: transactional, publishes only on success)
→ style (engine cascade over the live document)
→ box generation → layout (engine formatting layer)
→ fragment tree → paint (SkiaSharp) / hit-test (engine fragment walk)

Navigation is generation-checked: a fetch that resolves after a newer
navigation has started is discarded rather than published
(`BrowserSession` in `Nct.Browser.Core`).

## Page lifecycle

One object owns a particular navigation end to end: `PageContext`
(`Nct.Browser.Rendering`). It holds the navigation's document, final URL,
generation, cancellation token, collected stylesheets/images/svg roots,
JavaScript context, and layout snapshot (identified by generation +
document version + style/image revisions + interaction + viewport).
`BrowserPageView` builds each navigation inside a fresh context —
fetch, import, stylesheet and svg collection, with a generation
re-check after every asynchronous stage — and publishes it when the
document and its styles are ready (the initial presentation point;
see plans/progressive-presentation-and-ownership.md). Images are not
part of the publication gate: collection continues as background
passes against the published context and updates it as resources
land. Publishing is the replacement point: the previous context is
disposed there (token cancelled, JS engine and images released) and
a newer navigation cancels a still-building one so its fetches abort
promptly.

Replacement and failure policy: the last displayed page stays live
until the new one is ready to publish. A failed or superseded
navigation never clears or half-overwrites the displayed page;
failures before publication surface through the navigation exception
and `BrowserPageView.LastNavigationError`. After publication, image
failures and script errors are diagnostics, not navigation failures.
Painting, layout, hit testing and click dispatch read the published
context only, so they cannot touch another page's document or stale
geometry. `src/Nct.Browser.Checks` proves the overlap behavior
deterministically with gated fake fetches (document, stylesheet and
image stages, plus the failure policy).

## Page ownership and threading

The ownership contract for concurrent work (progressive presentation
plan, section 4):

- **One owner per page.** A `PageContext` is owned by its
  `BrowserPageView`. Only the view creates, publishes and disposes
  contexts, under its gate; only the latest generation may publish.
- **The document has one mutating flow.** The pipeline stages and
  the page's script engine mutate the document on the navigation's
  async flow (and, after publication, on the shell's script-pump
  path through the same view entry points). Background workers never
  touch the document: image targets (node id + src) are snapshotted
  on the caller's thread before a collection pass starts.
- **Resource workers return results; the context accepts them.**
  Image fetch and decode run on thread-pool tasks (fetch bounded at
  4 concurrent, shared per URI within a pass). A decoded image is
  stored only under the context's `ResourceGate` and only while the
  context is alive and un-cancelled; a stale result is disposed, never
  applied to another context. Acceptance bumps `ImageRevision` and
  raises `ContentChanged`; `Publish` raises `PagePublished`. Both
  events fire on the raising thread — the shell marshals them to the
  UI thread before invalidating its surface.
- **Snapshots are coherent and immutable.** Layout produces a
  `LayoutResult` keyed by (generation, document version, style and
  image revisions, interaction state, viewport). Paint, hit testing
  and accessibility geometry read a published snapshot, never a
  half-built one; a later arrival produces a NEW snapshot rather
  than mutating the one a painter may be reading. (A paint may show
  a just-arrived bitmap one frame before its geometry revision is
  laid out; the invalidation that triggers that layout is raised
  with the acceptance.)
- **Cancellation is the context token.** Superseding or disposing a
  context cancels it; every stage observes the token, and acceptance
  re-checks liveness under the gate, so no ordering of late results
  can resurrect a replaced page's resources.
- **What deliberately stays on the caller's thread.** Parsing runs
  on the navigation's async flow (off the UI thread already). Style
  cascade and layout run inside `Relayout` on the caller's (paint)
  thread: their inputs still read live context state (control
  metrics, intrinsic sizes), so they are not safely movable until
  those inputs are snapshotted — evaluated and not moved (plan
  section 4). Image decode was the one CPU stage inside the old
  publication path; it now runs on the collection workers.

## Page work scheduler

A bounded, browser-local scheduler (`BrowserWorkScheduler` in
Core's Scheduling namespace; contracts in
`docs/page-work-contracts.md`, inventory in
`docs/page-work-inventory.md`) queues resource work under
per-page and shared budgets: work items carry an opaque page
key, a generation (tracing only), an urgency, dependencies and
an execution class (asynchronous I/O, isolated CPU, page-owner
dispatch). Dispatch is urgency-ordered with FIFO within an
urgency and one-step-per-minute aging; a failed or cancelled
dependency cancels its dependents; queue bounds reject rather
than block; cancellation of running work is cooperative and a
late success settles Cancelled. Results return to the page
owner, which validates them exactly as before (token, disposal,
accept-under-gate) — the scheduler applies nothing and holds
no browser semantics; the JS task queue is untouched by it.

The pilot routes **image fetch and decode** through it (fetch:
4 per page, replacing the per-pass semaphore; decode: 2 per
page, previously unbounded). There is one scheduler per view,
but the TOTAL limits (8 I/O, 4 CPU) are process-wide: they
live in a shared `WorkBudgetCoordinator` that every view's
scheduler acquires from at dispatch and releases at settle, so
several views cannot each consume the full budget (Checks §46
proves this with three views; §44 covers two contexts in one
view). The image pass admits work incrementally — a window
sized off the queue bound — so the queue bound is a safety
valve, never a page-size limit (§47). A result produced but
not delivered (its item settled Cancelled) goes to the
request's `DiscardResult`; the decode wires it to
`SKImage.Dispose`. Scheduler transitions are forwarded into
each context's pipeline trace, so the Activity drawer shows
queued and running work beside the fetch/decode spans. The
pre-pilot image path is retained behind
`NCT_WORK_SCHEDULER=0` as the A/B baseline and fallback, and
one priority experiment (post-script fetches at Background
urgency) sits behind `NCT_WORK_SCHEDULER_PRIORITY=1`, default
off.

Evaluation (`docs/page-work-evaluation.md`, rig bench, 2026-12-02):
correctness identical to the legacy path on every fixture;
no performance difference established (the fixtures are
fetch-delay-bound and both paths sit on the same floor); the
priority experiment is inconclusive on uncontended fixtures.
This is scaffolding with hard bounds and visibility, not a
proven speedup, and it makes no event-loop conformance claim.
Stylesheet fetches joined the scheduler after the lifecycle
fixes (Checks §48: application stays in document order under
reverse completion order, and under a queue bound smaller
than the sheet count); the pre-scheduler semaphore path
remains under the same `NCT_WORK_SCHEDULER=0` switch. The
growing-document discovery gap (no collection trigger after
the post-script pass) is recorded in the evaluation doc as
open product work.

## Script scheduling

`IJsEngine` carries a scheduling contract — a documented subset of the
HTML event loop. Each engine (one per page context) has a task queue and
a timer table (`JsTaskScheduler`); the DOM bindings register
`setTimeout`/`setInterval` against it, `queueMicrotask` is defined on
the platform's own promise queue, and `RunTasks` pumps due tasks with a
microtask checkpoint after each. JavaScriptCore drains its promise jobs
whenever the JS stack empties (verified empirically), so its checkpoint
is structural. Disposal is total cancellation: pending tasks and timers
are dropped and can never fire. The shell pumps the current page's queue
on a 100 ms timer. Binding the same document twice is a no-op — an
engine belongs to one document for its life, and rebinding would drop
the page's listeners and timers. Ordering, cancellation and teardown are
covered in `src/Nct.Browser.Checks`.

## Privilege boundary

The debug/evaluation surfaces are powerful and currently ungated; the
inventory of privileged operations and the designed boundary (opt-in
development mode, per-launch token, capabilities scoped to the page
context's origin) live in [PRIVILEGE-BOUNDARY.md](PRIVILEGE-BOUNDARY.md).
Until that design is implemented, this is a development browser for
trusted content, not a browser that is safe for arbitrary untrusted
pages.

## Debug system

The browser carries its own debug system, built along the way rather than
bolted on: a categorised debug log in Core (`BrowserDebugLog`, ring buffer
+ file), a debug window in the shell (State / DOM / Fragments / Styles /
Diagnostics / Log / Render tabs over the live page, plus in-page eval), and
an HTTP debug server in the app process (127.0.0.1:8797) exposing the same
collectors plus navigate/eval/click drivers — so an operator or an agent
can query and drive the actual open app, not a re-run of its pipeline. It
found its first bug immediately: the shell's paint surface had no initial
height inside its ScrollView, so the paint handler never fired and loaded
pages showed blank; the log's paint entries (and their absence) are what
separate "pipeline broken" from "surface never painted".

Further findings, each made through the debug system itself: awaiting
ScrollToAsync(0, 0) after a navigation never completes when the view is
already at the origin, which parked the invalidate call behind it and
left navigated pages unpainted — the shell now invalidates first and
scrolls unawaited, and the debug server's /navigate likewise starts the
navigation on the UI thread without awaiting it (awaiting through
InvokeOnMainThreadAsync(Func<Task>) never returned; callers poll
/state). And every string crossing into JavaScriptCore must marshal as
LPUTF8Str: with the default ANSI marshaling, characters outside the
system codepage were corrupted, and a script containing U+2019 (a right
single quote, common in real text) became a null JSString and evaluated
as a silent no-op — no exception, no diagnostic. Evaluate now throws
if the conversion ever yields null.

Reference comparison: tools/compare/ runs this browser beside Chrome
for Testing (queried over CDP) and diffs element boxes by DOM path —
Chrome is the reference; when the boxes match, ours are accurate. The
reference also lives inside the debug system: ChromeRef (in the app)
reads Chrome's state, DOM, boxes and computed styles over CDP into the
same text shapes as the NCT collectors, served at /chrome/* beside the
NCT endpoints, and the debug window's State / DOM / Fragments / Styles
tabs are split vertically — NCT on top, Chrome below. tools/compare/
adds domdiff.py (DOM trees by path) and relations.py (sibling gaps and
overlaps from ai-live-web-editor's layout analysis, run over both
browsers' boxes; relations are offset-invariant, so a systematic shift
cancels and real spacing differences stand out).

Line-level comparison: layout records every block-flow line
(`LayoutResult.Lines` — bounds, baseline, the available interval it was
broken against, and per-word fragments with placed width, word-only
width, trailing-space advance and resolved face), served by the debug
server at `/lines` as JSON. tools/compare/linediff.py joins those with
Chrome's word ranges (DOM Range rects + platform fonts via CDP) and
diagnoses the first differing wrap per block — typography, available
width, measured advances, and each engine's accounted candidate width
versus the space available. This tool found the trailing-space defect:
the line builder charged a candidate word's trailing space against the
fit test, breaking lines one space early whenever a word just fit;
trailing space now hangs (LineItem.TrailingHang) as CSS requires.

## Bidirectional text

The document stays in logical order end to end. When a host bidi
resolver is present, each inline run's text is resolved once per run:
paragraph direction comes from the CSS `direction` property, then the
`dir` attribute (BoxGeneration resolves it through the DOM ancestors
into every box, so layout never looks back at the DOM), then the
resolver's first-strong-character rule. The engine seam is
`IBidiResolver` (levels only); the host implementation is ICU's ubidi
from the Windows inbox icuuc.dll — the maintained UAX #9 reference, no
binary to ship. Line breaking happens in logical order, as UAX #9
requires; afterwards each line's items are re-placed in visual order
by the engine's L2 permutation, which the host checks cross-verify
against ICU's own `ubidi_reorderVisual`. The ordering items are words
AND their trailing spaces as separate items with their own levels —
a space whose level differs from its word's (the level-1 space
between a level-2 number and a level-2 Latin word in an RTL
paragraph) breaks the run, and treating word+space as one item orders
such pairs backwards. A word's fragment keeps its advance box (word +
trailing space wherever the space landed); `GlyphOffsetX` records
where its glyphs start inside the box, and the painter honours it.
Line records list fragments in visual order, each carrying its
logical source offset and level, so the visual-to-logical mapping
survives for debugging, selection and hit testing.

Shaping across boundaries: a word split across adjacent text nodes
(script-built text, an inline element starting mid-word) is merged
into ONE segment during collection — shaping pieces separately would
break Arabic joining at the seam. `testpages/bidi.html` is the
comparison fixture (pure Arabic wrapped, Arabic/Latin/digits mixed in
both paragraph directions, split words, Hebrew); all five blocks'
line texts match Chrome, as does example.com's Arabic paragraph.
Not implemented: `unicode-bidi` (bidi-override, plaintext), explicit
embedding controls, and line records for flex/grid/table text (the
existing v1 scope). One platform note: the inbox ICU's
`ubidi_getVisualRun` does not write its direction output (verified by
probe), so tests use `ubidi_reorderVisual` as the reference instead.

## Decisions

- JavaScript: JavaScriptCore from the WinCairo port, behind `IJsEngine` from
  day one. SpiderMonkey was evaluated and set aside (C++ JSAPI, no flat C ABI,
  would need a hand-written shim). Jint is the named managed fallback.
- HTML parsing: Lexbor v2.7.0 (single-file amalgamation, modules=html,
  port=windows_nt) behind a flat event-stream shim (`nctlexbor.dll`, sources in
  `src/Nct.Browser.Core/Lexbor/native`), against the engine's `IHtmlByteParser`
  contract. CSS text parsing is not wired yet: styles come from the UA sheet
  and inline `style` attributes. This lexbor build does not skip a byte order
  mark, so BOM handling and charset transcoding live in the managed parser.
- Initial style invalidation is whole-document (engine architecture decision);
  scoped invalidation comes later with dependency tracking.
- Doctype and template contents are currently dropped at import with
  diagnostics (engine `HtmlImport`); compat mode and inert fragments are not
  yet represented.

## Intrinsic sizing for positioned boxes

`width` now distinguishes the intrinsic keywords from lengths and
from `auto`, in `DocumentLayout`'s width resolution: `min-content`,
`max-content` and `fit-content` resolve from the measured content
contributions (the same `MaxContentOuter`/`MinContentOuter` the
table, flex and grid paths use), and a positioned (`absolute` /
`fixed`) box with `width: auto` shrink-wraps by the fit-content
formula — `max(min-content, min(max-content, available))` — instead
of filling its containing block. The result feeds the normal
definite-width path, so `min-width`/`max-width` clamps and
`box-sizing` still apply; `left`+`right` with `width: auto` still
stretches (that case is resolved before, as a forced width).
ParityChecks pin the behaviour at several containing-block widths
(200/400 for max-content stability, 40 for the fit clamp, 10 for the
min-content floor) and through block children. The
trailing-ideographic-space WPT fixture verifies it end to end: its
boxes are shrink-wrapped to Chrome's structure (the remaining delta
there is one glyph's fallback advance, not sizing).

`<br>` is implemented as part of the same work, because the fixture
needs it: box generation marks it (`BoxData.ForcedBreak`), the line
builders end the current line after it (a `BreakAfter` flag on line
items, in both the float and non-float paths), a split word never
merges across it, and max-content contributions take the widest
br-separated segment instead of the sum. A trailing `<br>` does not
yet create the final empty line box.

## Form controls: the control host contract

Controls are built on one host contract, not per-widget paths:

- **Engine seam.** `IControlInfoProvider` (with `IImageInfoProvider`
  in the engine's Browser layer): box generation classifies an
  element by tag + `type` attribute into a `ControlKind` and asks
  the host for its intrinsic size at the element's resolved font.
  The control becomes a replaced box (`BoxData.Control` records the
  kind); its content makes no child boxes — a button's label is
  painted by the host from the DOM, as an `<svg>` subtree is.
  Without a provider, control elements keep ordinary boxes.
- **Host state.** `ControlState` per control, owned by the page's
  `PageContext` and keyed by source node id: current value, caret,
  placeholder, label, and the font the metrics were taken at.
  `BrowserPageView` implements the metrics (text input: `size`
  attribute × the "0" advance + padding; button: measured label +
  padding), focus (one focused control per page), editing
  (`SendKey`/`InsertText`, firing the `input` event), and the
  accessibility-facing snapshot (`GetControls()` → kind, role,
  accessible name, value, focus, laid-out box — also served by the
  debug server's `/controls`).
- **Painting.** The UA sheet gives inputs and buttons their chrome
  (background + border longhands); `FragmentPainter` paints the
  content from the control state — value or grayed placeholder
  clipped to the content box, caret when focused, centred label,
  accent focus ring.
- **Metrics calibration.** Control sizes are calibrated against
  Chrome for Testing, not estimated: the UA sheet carries Chrome's
  control defaults (13.3333px control font — Arial, monospace for
  textarea — per-kind padding, border widths, checkbox/radio/range
  margins, and border-box sizing for button/select/color/
  checkbox/radio/button-inputs), and the host's formulas compose
  with them: heights are built from the font's natural line height
  (text inputs exactly one line; buttons/selects one line plus
  their chrome), a text field's width is `size` × round(advance of
  "x") plus a font-derived allowance, a textarea is `cols` advances
  plus one line height (the scroll gutter) by `rows` lines, range
  (129×16) and color (50×27) are fixed UA sizes, and the date/time
  family takes Chrome's measured field widths. A control's
  intrinsic size is stated in its sizing box — under border-box
  sizing the metrics already include padding and border, which the
  layout honours for controls (an image's natural size stays a
  content size). Baselines: text-bearing controls centre their line
  in the content box; textarea, checkbox, radio and range align on
  the bottom edge, so their line boxes grow by the strut's descent
  exactly as Chrome's do. forms.html, controls.html and the reduced
  metrics fixture compare box-for-box clean against Chrome; Checks
  §37 pins the sizes. Date/time controls have no field editor yet —
  only their intrinsic size is calibrated.
- **Fieldset and legend.** The UA sheet carries Chrome's fieldset
  chrome (2px groove border, 0.35em/0.75em/0.625em padding, 2px
  inline margins; legend padding 0 2px). Box generation flags a
  fieldset's first legend element child — wherever it sits among
  the children — and layout seats it on the top border: its border
  box tops at the fieldset's border-box top at the content-left
  edge, shrink-to-fit wide; the remaining children stack from the
  legend's bottom plus the top padding, and the top border's
  thickness never enters the height. A second legend is an ordinary
  block. The painter draws the fieldset's top border in segments
  around the legend. Disablement follows the HTML rule, resolved
  against the live document wherever control state is read
  (`ControlDisablement`): a control is disabled by its own
  attribute or by any ancestor fieldset's, except descendants of
  that fieldset's first legend child — so focus, activation,
  validation, submission and painting all agree, dynamically; the
  engine's selector matching applies the same rule to `:disabled`,
  `:enabled`, `:read-only`/`:read-write` and its validity
  approximation. (The slice's dynamic tests also exposed two
  missing element bindings — `removeAttribute` and `hasAttribute`
  — now implemented.) The fieldset's group role and the legend as
  its accessible name belong to the platform accessibility audit
  (slice 4); the internal control snapshot lists controls only.
- **Progress and meter.** The gauge elements are replaced
  controls sized by the host (Chrome's are purely font-relative:
  progress 10em × 1em, meter 5em × 1em) with a baseline 0.2em
  above the bottom edge that scales with the used height (fitted
  from Chrome at two font sizes and three heights, so layout
  computes it rather than taking the intrinsic metrics'). Their
  numbers — progress value/max/position, meter
  value/min/max/low/high/optimum — follow the HTML parsing and
  clamping rules in `GaugeValues` (Core), shared by the paint
  info, the control snapshot (roles `progressbar`/`meter`, values
  live from the attributes) and the script bindings, whose gauge
  `value`/`max`/`min`/`low`/`high`/`optimum`/`position` IDL
  attributes are numbers, not strings. The painter draws a
  bordered track and a filled portion (a meter's fill takes its
  region's tone — optimal green, suboptimal yellow, least red; an
  indeterminate progress paints a static segment where Chrome
  animates one). The gauges are labelable but never focusable and
  never successful controls: label clicks fire on them without
  taking focus, and form submission excludes them. Two engine
  behaviors fell out of their comparison fixtures: a
  whitespace-only text node between two inline-level siblings in
  a mixed container is a real collapsible space (box generation
  used to drop every such node when any block sibling existed,
  joining the elements), and the gauges' baseline rule above.
- **Details, dialog, datalist.** A closed `<details>` generates
  boxes only for its first `<summary>` element child (box
  generation, re-run per layout, so the `open` attribute is the
  whole state); geometry for the hidden content is class 3 in the
  geometry contract — Chrome retains layout rects for it, we
  generate no box. Activating the summary (pointer, or Enter /
  Space while it holds focus) focuses it, fires its click, and
  unless the click was prevented flips `open` and fires `toggle`
  on the details; a summary holds keyboard focus through a
  non-control focus slot beside the control one, and
  `document.activeElement` sees it. `details.open` reflects the
  attribute. Two things Chrome does are not done: the synthetic
  "Details" summary for a summary-less details (a closed one
  renders empty here), and `toggle` for script-driven `open`
  changes (it fires on activation; the property setter and
  `setAttribute` do not fire it). The disclosure marker is not
  painted. A `<dialog>` is hidden unless `open` (UA rule) and then
  renders as an ordinary in-flow block; `show()`, `showModal()`,
  `close(result)`, `open` and `returnValue` work, and `close`
  fires `close`. **Modality is not implemented**: `showModal`
  behaves exactly like `show` — no top layer, no inert
  background, no `::backdrop`, no Esc-to-cancel, no focus
  trapping, and Chrome's out-of-flow centred placement of an open
  dialog is not modelled. A `<datalist>` never renders (UA
  `display: none`); an input naming one with its `list` attribute
  gets the suggestion popup on the existing popup infrastructure
  — options filtered live against the input's text
  (case-insensitive substring), opening on click or on typing,
  choosing one sets the value and fires input/change.
- **Page text selection.** A selection is two document
  positions (text node + character offset, in the layout's
  recorded offset space), held beside — never inside — the
  control state, so a control's own text selection is untouched
  by it and clicking into a control clears the page selection.
  Everything derives from the one layout snapshot: the word
  fragments carry their source node, offset and measured face,
  so hit testing (pointer press/drag through the view's pointer
  handlers), the painted highlight, keyboard extension
  (Shift+arrows step one document character, spaces between
  words included; Shift+Home/End use the line records; plain
  arrows collapse to an end) and text extraction all read the
  same geometry, with character x positions from the same shaped
  advances the painter uses. Bidi is handled through the line
  records' embedding levels (an RTL run's logical start is its
  right edge). Extraction joins words with the node's own
  in-between characters, a space across inline boundaries, and a
  newline across blocks. The endpoints are document-anchored:
  the selection survives relayout and scrolling, and collapses
  when an endpoint's node leaves the document; navigation
  replaces the page context and with it the selection.
  `selectionchange` fires on the document when a drag ends or
  the keyboard moves an end. The script surface is deliberately
  small — `getSelection()` (on window and document) returns an
  object with anchor/focus node+offset, `isCollapsed`,
  `rangeCount` (0 or 1), `type`, `toString()` and
  `removeAllRanges()`; there are no Range objects
  (`getRangeAt`/`addRange`/`collapse`/`setBaseAndExtent` do not
  exist) and **no Selection API conformance is claimed**. Not
  supported: clipboard integration (no copy/cut wiring to the
  OS clipboard), touch selection (handles, magnification),
  double-click word / triple-click paragraph selection,
  accessibility exposure of the selection (the slice-4 audit
  found no UIA bridge for page content at all), and complex-text
  selection granularity beyond the shaped-cluster advances
  (grapheme-cluster caret snapping is not modelled). Line
  records cover block-flow runs; text inside flex/grid/table
  items and inline-blocks still selects and extracts (its
  fragments are painted text), with direction assumed LTR and
  Home/End falling back to the node's extent where no line
  record exists.
- **Labels.** `<label>` association lives in `LabelAssociation`
  (Core, shared by the host and the script bindings): the labeled
  control is the `for` target when present (an unresolvable `for`
  means none — no implicit fallback), else the first labelable
  descendant, skipping nested labels; resolution reads the live
  document, so dynamic `for`/`id` changes apply without
  bookkeeping. A click on a label's content fires there first,
  then — unless prevented or landed on interactive content inside
  the label — forwards focus and activation to the labeled control
  through the same default-action path as a direct click (never
  duplicated; a select popup does not open and a range does not
  reposition on a forwarded click). Script surface: `label.control`,
  `control.labels`. The accessible name in `GetControls()` follows
  the accName precedence: aria-labelledby, aria-label, the
  associated labels' text, then button content / `name` /
  placeholder. That snapshot is internal — platform accessibility
  is a separate layer (see the accessibility audit).
- **Interaction.** Shell taps and script share the one state:
  `DispatchClick` focuses the hit control (activation is the click
  event itself); the shell routes physical keys (WinUI `KeyDown` /
  `CharacterReceived` on the canvas) into `SendKey`/`InsertText`;
  the debug server drives the same paths (`/key`, `/text`). Script
  reaches controls through `IControlBridge`: `element.value`
  get/set, `element.focus()`, `element.click()`,
  `document.activeElement`.
- **Families.** Text inputs (`input` with a text-like or missing
  `type`), buttons (`<button>`, `input` of type
  button/submit/reset), checkbox, radio, textarea and select joined
  the same contract — no family has its own layout or interaction
  path:
  - *State* adds `Checked` (checkbox/radio, from the `checked`
    attribute) and `SelectedIndex` (select). A select's options are
    document data and are read live; only the index is state. A
    textarea's initial value is its text content.
  - *Metrics:* checkbox/radio a fixed 13×13; textarea `cols` × the
    "0" advance by `rows` line heights; select the widest option
    label + padding + arrow allowance. The UA sheet gives textarea
    and select the input/button chrome, and takes the generic input
    chrome off checkbox/radio (attribute selectors outrank the
    element rule) since those paint their own box.
  - *Painting:* a check mark or radio dot in the content box, the
    textarea's lines top-aligned with a caret on its line, the
    select's selected label left-aligned with a drop-down arrow.
  - *Activation:* state changes land before the click event is
    dispatched, so handlers observe the new state — a checkbox
    toggles, a radio checks and unchecks its group (same non-empty
    `name`; peers get no events); `input` and `change` follow the
    click. Keys mirror it: Space toggles or checks, arrows move a
    select's selection directly, Enter inserts a newline in a
    textarea. A select's click opens its drop-down instead (see
    Popups below), and form behaviour follows activation (see
    Submission below).
  - *Script facets* through the same bridge: `element.checked`
    get/set (setting a radio checks its group), a select's
    `element.value` (names an option; unknown values select
    nothing) and `element.selectedIndex`.
  - One marshaling fact the family checks caught: JavaScriptCore's
    C `bool` is one byte, so `JSValueToBoolean` is imported with
    `UnmanagedType.I1` — an unmarshalled .NET `bool` reads four
    bytes of the return register and can see garbage above AL.
- **Submission.** A control's form owner is its nearest `form`
  ancestor. Activating a submit button (or an image button, which
  contributes its click coordinates as `name.x`/`name.y`) runs the
  submission pipeline after the click event, unless the click was
  prevented: interactive validation (below), the cancelable
  `submit` event, then the data set of successful controls in
  document order (named, not disabled; checkbox/radio only when
  checked, with the `value` attribute or `on`; a select's selected
  option value; a file control's chosen file name; the submitter's
  own name/value). GET replaces the action URL's query with the
  `application/x-www-form-urlencoded` data set; POST sends it as
  the body through the fetcher's method overload — both navigate
  on the normal PageContext pipeline and land in
  `LastSubmissionTask`. Enter in a text control is implicit
  submission (the form's default button if any, else a lone text
  control submits directly); a reset button fires the cancelable
  `reset` event and restores every control's document defaults;
  `form.requestSubmit()` runs the same pipeline from script.
- **Constraint validation.** Computed per control from its state
  and the document's validation attributes: `valueMissing`
  (required, per kind — a radio group's missing value is shared),
  `typeMismatch` (email/url/number and the date/time formats for
  text-typed inputs), `patternMismatch` (anchored), `tooLong` /
  `tooShort`, `rangeUnderflow` / `rangeOverflow` / `stepMismatch`
  (numeric), and `customError` from `setCustomValidity`. Script
  sees `validity`, `validationMessage`, `checkValidity()` and
  `reportValidity()` on controls and forms; submission runs the
  interactive form (invalid events on every failing control,
  focus to the first) unless `novalidate` / `formnovalidate`
  suppresses it. Disabled controls are barred from validation.
- **The remaining input types** joined the contract: range
  (track and thumb painted from the value's fraction; clicks set
  by position, arrows/Home/End step, script values clamped and
  snapped), color (a swatch; its popup below), file (a Choose
  File button + the chosen name; the host holds the name only and
  script reads the `C:\fakepath\` form), image (paints its
  image, submits click coordinates), hidden (a zero box that
  still submits). The date/time types are text-editable controls
  in this slice — they render, edit, validate by format and
  submit; calendar/clock picker UI is not modelled.
- **Popups.** A select's activation opens its drop-down and a
  color control's opens a 16-color palette, both painted by the
  page view as a post-pass above the fragments (so screenshots
  and the debug tools see them), with geometry shared between
  painting and hit testing. Clicks choose or dismiss, arrows
  move the highlight, Enter/Space choose, Escape dismisses;
  choosing fires `input`/`change`. Closed selects still take
  arrow keys directly. The list always hangs below its anchor —
  flipping above near the viewport's bottom edge is not done.
- **Selection.** Text controls carry an anchor and a caret; the
  selection runs between them. Typing replaces it, Backspace and
  Delete remove it, plain arrows collapse it to the near edge,
  Shift+arrows extend it, Home/End are line-aware in a textarea.
  Script sees `selectionStart` / `selectionEnd`,
  `setSelectionRange()` and `select()`; the selection paints as
  a highlight behind the text. There is no selection direction.
- **IME composition (page side).** The view runs the composition
  state machine a platform IME drives: begin (the current
  selection is the range the composition will replace), updates
  that leave the value untouched and paint underlined in place,
  commit (an `input` event) or cancel, with
  `compositionstart` / `compositionupdate` / `compositionend`
  events (no data payload). The debug server drives it
  (`POST /ime?op=...`). The platform hookup — a native edit host
  so a real candidate window appears — is shell work, not done.
- **A marshaling fact the validation checks caught:**
  JavaScriptCore's C `bool` is one byte on BOTH sides of the
  boundary — `JSValueToBoolean` returns it (the engine's Convert
  read every JS `false` as garbage-true until it was imported
  with `UnmanagedType.I1`) and `JSValueMakeBoolean` takes it.
- **Submission refinements.** The `form` attribute associates
  out-of-tree controls with a form (the owner lookup checks it
  before the ancestor walk, so validation, reset and the data
  set all see them). `form.submit()` submits with no validation
  and no submit event, as specified; `requestSubmit()` keeps
  both. POST bodies follow the form's `enctype`:
  `multipart/form-data` (a boundary-delimited body; a file part
  carries the chosen name with an empty body — the host holds
  names, not bytes), `text/plain` (unencoded `name=value`
  lines), and the urlencoded default. GET always uses the
  urlencoded query.
- **Selection direction.** `selectionDirection` reads `forward`
  or `backward` from the anchor/caret order (`none` when
  collapsed), and `setSelectionRange(start, end, direction)`
  honours its third argument by anchoring at the far end.
- **Popups, completed.** Lists are capped at ten visible rows
  with a scroll offset the highlight keeps in view, and every
  popup flips above its anchor when it would run past the
  viewport's bottom edge and fits above. Date and
  datetime-local inputs open a calendar (month paging in the
  header and by PageUp/PageDown, arrow-key day movement, cell
  clicks through the same geometry the painter uses), month
  inputs a year grid, and time inputs the half-hour list; a
  datetime-local choice preserves the time part. The shell
  opens the platform file picker when a file control is tapped
  and hands the chosen name to `SetControlFile` (which now
  fires `input`/`change`); the picker flow itself is wired but
  not proofed end to end — there is no way to drive the OS
  dialog from the checks.
- **Week picker.** Week inputs open the calendar grid with
  the cursor's whole week highlighted; choosing any day applies
  its ISO week (`yyyy-Www`, computed with `ISOWeek` — the
  week-year can differ from the calendar year, and the cursor
  starts on the value's Wednesday so it round-trips).
- **File contents.** A file control's state can now hold the
  chosen file's bytes and media type (the shell's picker reads
  up to 10 MB and guesses the type from the extension), and a
  multipart file part sends them; a name-only choice still
  sends an empty part.
- **The platform IME host.** The shell keeps two native edit
  controls (an Entry and an Editor) laid over the focused page
  control at its exact rect, seeded with its value and caret.
  The OS input method composes into the native control — its
  candidate window anchors at the host's caret, on the page
  control — and text changes mirror back through
  `SyncTextFromHost` as `input` events. Proofed end to end with
  real keystrokes through UIA (the host holds keyboard focus;
  typed text lands in the page control); an actual composition
  session needs an IME language in use, which the checks do not
  drive. Composition through this path arrives as text changes,
  so the fine-grained composition events remain the page-side
  state machine's (the debug endpoint drives those).
- **Not implemented, deliberately:** nothing in the control
  programme's original scope remains open. (Page text
  selection, cookie/cache storage and the rest of the backlog
  are separate programmes.)

## Script-aware font fallback

Font fallback (host side, `FontFallback`) itemizes text the way
browsers do: into runs by Unicode script (ICU's uscript, the same
inbox implementation as the bidi levels), one font per run. The
run's font is the primary face when it covers the run's strong
characters, else the script's preferred document font, else the
platform fallback for the run's first strong character. Neutral
characters (script Common/Inherited — punctuation, digits, spaces,
combining marks) cluster with the surrounding run, and CJK
punctuation/fullwidth forms (U+3000–U+303F, U+FF00–U+FFEF)
itemize as Han, since the line breaker hands text over in pieces
as small as one character and a lone neutral would otherwise lose
its context entirely.

This replaced per-character platform fallback
(SKFontManager.MatchCharacter), which on Windows answers with UI
fonts — measured 2026-11-30 with the CLI's `fallbackprobe` verb:
U+3002 at 10.62px and U+3042 at 13.06px (16px) through Yu Gothic
UI, against 16.00 in the document fonts, and faces alternating
character by character inside a word. The preference table is
deliberately short — Han → Microsoft YaHei (Yu Gothic when a Han
run touches a kana run), Hiragana/Katakana → Yu Gothic, Hangul →
Malgun Gothic — covering the scripts where the platform answer
was measured wrong or the document font is unambiguous; every
other script keeps the platform fallback, and a character the
run font and the primary both lack still falls back per
character. Verified end to end: example.com's Chinese paragraph
now wraps identically to Chrome (its resolved font is Microsoft
YaHei on both sides), and the trailing-ideographic-space
fixture's boxes match Chrome's widths exactly with Yu Gothic
resolved on both sides. One segmentation difference remains on
that fixture's line records (the ideographic space grouped with
the preceding kana in NCT's records, split in Chrome's) at equal
line widths — a tokenization question, not a font one.

## The ch unit and line-breaking properties

`ch` resolves against the advance of "0" in the element's own font:
`CssLengthContext` carries a `ChSize`, and layout builds its length
contexts through a helper that measures "0" once per (font size,
face) and caches it. A context with no measurer (box generation's
font-size resolution) leaves `ch` unset rather than mis-sized, so
`font-size` in ch inherits in v1, and line-height in ch is likewise
unresolved.

`white-space`, `word-break` and `line-break` are inherited
properties threaded through layout like line-height and text-align.
The text scanner is mode-aware:

- **normal** — whitespace collapses; words segment at UAX #14
  opportunities (the v1 subset: spaces, CJK characters, astral
  pairs); a word's trailing space may hang past the line edge.
- **pre** — source lines are unbreakable segments measured whole;
  newlines (CRLF counts once) emit forced breaks like `<br>`.
  Blank lines get no height of their own in v1.
- **pre-wrap / break-spaces** — every space and tab is its own
  item. pre-wrap spaces hang; break-spaces spaces wrap like
  characters and survive at a line start. A run of hanging spaces
  hangs as a whole, however long it is: the line builder's fit test
  discounts the hang at the candidate's trailing edge — the
  candidate's own hang plus the accumulated trailing hang run when
  the candidate is itself pure hang. Hang that ends up interior (a
  word follows) counts in full. Words do not merge across text-node
  boundaries in the preserved modes in v1.
- **word-break: break-all / line-break: anywhere** — every
  character is a break opportunity, but characters are not shaping
  units: each character's advance is the shaped prefix delta
  (advance of the string up to that character minus the advance up
  to the previous one), so a per-character line sums to the same
  advance as the word shaped whole. Measuring characters in
  isolation inflates the line by the word's total kerning and
  wraps it early — the break-all WPT fixture caught exactly that.

Line intervals come from the float context unclipped: a child
whose content box extends past its parent's edge (negative
margins) gets its full width, since no float exists out there.
Float placement keeps the clipped interval, and the band search
used for text judges fit against the run's own bounds while
returning the unclipped interval for placement. `white-space:
nowrap` is treated as normal in v1 (wrapping is not suppressed),
and tab stops are not modelled (a tab measures as a character).

Acceptance: the css-text WPT fixtures `hanging-whitespace-004`,
`white-space-normal-011`, `break-spaces-001`,
`word-break-break-all-001` and `line-break-anywhere-001` wrap
identically to Chrome for Testing, alongside ParityChecks for each
mode (including a kerning measurer proving prefix-delta advances).

## offsetWidth / offsetHeight and the style object

Scripts can read layout and write inline style, the two things a
page's own script most often needs from the host:

- `offsetWidth` / `offsetHeight` read through an
  `IElementLayoutBridge` the page view supplies: the union of the
  element's fragments' border boxes in the current layout
  snapshot, rounded as Chrome rounds. No bridge or no layout yet
  reads 0, as a `display: none` element does. Script evaluation
  ensures a layout exists first — a script may read geometry, and
  its own mutations bump the document version so the next paint
  relayouts as usual.
- `element.style` is a minimal CSSStyleDeclaration over the
  element's `style` attribute: any camelCase property maps to the
  kebab-case declaration (get returns its value or "", set
  replaces or appends, "" removes), and `cssText` reads/writes
  the whole attribute. Writes go through the document façade, so
  the cascade sees them as inline style and the version bump
  triggers relayout. It is a dedicated wrapper class (its own
  wrapper cache — the per-node wrapper cache is shared across
  classes) with dynamic property callbacks. v1 deviation: any
  property name is accepted, so a typo reads "" rather than
  undefined.

The break-all WPT fixture exercises both end to end: its script
sets a width from a measured `offsetWidth`, and the resulting
layout matches Chrome's.

## Web-platform foundation (2026-12-01)

The work sequence in plans/web-foundations-status.md built the
first shared foundation slice. What it established, with the
evidence in Browser.Checks sections 19-22 (run on the Windows rig,
where the native-dependent checks are not skipped):

**Scheduling inventory.** Supported: FIFO tasks and timer promotion
in due-time order on the engine's JsTaskScheduler (injectable
monotonic clock; the production clock is TimeProvider.System);
microtask checkpoints after every task (structural in
JavaScriptCore: promise jobs drain when the JS stack empties, and
the checks verify the ordering against promise continuations);
exception isolation (a throwing task or timer callback is recorded
in the scheduler's error list and never stops the pump); timer
cancellation before due, after promotion (cancelled by an earlier
task in the same pump, for timeouts and intervals), and at
teardown (disposal drops everything pending; a disposed engine
pumps nothing and refuses evaluation); the timer nesting clamp
(timers scheduled from a timer callback nest one deeper, anything
else nests at 0, past level 5 the timeout clamps to 4 ms — one
limit: a timer scheduled from a queueMicrotask callback inherits
the outer timer's level, because the engine drains promise jobs
while the timer callback is still on the stack and the C API
exposes no microtask hook to see the boundary); timer handles
(positive, distinct while live, shared across the clear
functions), extra callback arguments, and WebIDL-long delays
(negative waits 0, 2**32 wraps to 0); queueMicrotask with the
Web IDL contract (TypeError on non-functions, no callback
arguments, promise-queue ordering). structuredClone covers the
types the engine represents (primitives incl. BigInt, plain
objects and arrays with cycles and shared identity, Date,
RegExp, Map, Set, ArrayBuffer, views, boxed primitives, Errors,
Blobs) and throws DataCloneError for the rest (functions,
symbols, promises, host objects, transfer lists) instead of
copying silently. The shell pumps on a 100 ms
dispatcher timer and repaints when tasks ran - that pump is the
only rendering opportunity in this slice. Deferred and not
claimed: the HTML event loop's task sources (network, user
interaction as distinct sources), setTimeout string code,
structuredClone transfer (detaching), workers.

**Capability enforcement map.** PageCapabilities is deny-by-default
and immutable. Enforced today: page subresources (stylesheets,
images, external scripts), form submissions (GET and POST), and
fetch() all go through the checked transport with
PageNetworkPolicy (grant, HTTP/HTTPS only, no HTTPS-to-HTTP
downgrade) applied to the initial URL and every redirect. The
debug server enforces its own token policy. Top-level navigation
is host-initiated and deliberately not capability-gated; it uses
the unchecked transport with automatic redirects. This is a
capability boundary, not an origin policy: there is no CORS, no
cookie store, and no process isolation yet.

**AbortController / AbortSignal (the Web IDL pilot).** Implemented
through the existing JSC bridge, handwritten against the WHATWG
DOM IDL for the two interfaces. The binding subset exercised:
constructors (callAsConstructor classes), readonly attributes
(signal, aborted, reason), a method with an optional argument
(abort(reason?)), statics (AbortSignal.abort, AbortSignal.timeout
- the latter scheduled on the page's task scheduler), an
event-handler attribute (onabort) and add/removeEventListener for
the single abort event, with listener identity, once, ordering and
idempotent abort all checked. DOMException is not modelled: the
default reasons are Error objects renamed AbortError /
TimeoutError. Wrapper identity is stable (controller.signal ===
controller.signal). Page teardown drops pending timeout signals
with the scheduler; a replaced page's signal never fires. The
WPT dom/abort testharness cases are not runnable here (no
testharness support); the local checks cover the same assertions
individually. Code generation from IDL is not built; the pilot's
finding is that the handwritten bridge idioms (classes with
private-data states, host functions for statics) carry the subset
without a second bridge.

**fetch() and XMLHttpRequest: the Tier-2 Fetch-facing slice.**
The argument is a URL string, a Request object, or (legacy) an
object with a url property, plus an init dictionary shared with
the Request constructor. Supported: any non-forbidden method;
author headers as a plain object, a sequence of pairs, or a
Headers instance; string/Blob/FormData/BufferSource/params
bodies; credentials omit / same-origin / include; mode cors /
same-origin; redirect follow / error / manual; an AbortSignal.
The Headers, Request and Response constructors exist with the
standard's members, guards (request/response/immutable),
cloning, single-use bodies and text/arrayBuffer/blob/json/
urlencoded-formData helpers; network Responses additionally
expose statusText, url, redirected and type (basic/cors/
opaqueredirect). XMLHttpRequest runs the same checked transport
with readyState/event order, responseTypes text/json/arraybuffer/
blob (document reads null), sync refusal, timeout and abort over
the generation guard, responseURL, overrideMimeType and upload
events. Requests resolve against the page URL and run on the
checked transport through IPageNetworkBridge, which the page view
implements per context; completion is marshalled onto the
context's engine task queue, and a torn-down page's promise never
settles. Network and policy failures reject with a TypeError
(fetch) or fire error (XHR). Not in the slice: mode no-cors
(rejected), integrity verification (non-empty rejected),
streaming bodies and ReadableStream members (body reads null),
multipart formData() decoding, no-store-style caching, Referer
emission, preflight and redirect caching, document response
parsing.

**Decoding boundary.** TextDecoding (Core) is the one byte-to-text
boundary for fetched web text (stylesheets, scripts, fetch
bodies): the transport's declared charset is honoured through the
code-pages provider - registered by the decoding type itself, not
as a side effect of the lexbor parser having run - an unknown
charset falls back to UTF-8, and a leading BOM never survives.
HTML import keeps its own path (the lexbor adapter transcodes to
UTF-8 bytes for the native parser).

**Teardown evidence.** Beyond the page-context checks (overlapping
navigations at the document, stylesheet and image stages), the
collectors now re-check the context token after each awaited fetch
before mutating the context, and dedicated checks cover: a
replaced page's pending timer and globals are gone with its
context, and a stylesheet that arrives after its navigation was
superseded never reaches the published page.

## Preflight contracts (2026-12-01)

The browser-preflight pass (plans/browser-preflight.md) turned the
informal arrangements into named contracts. The evidence is
Browser.Checks section 24 plus the engine's ParityChecks, run on
the Windows rig.

**Ownership.** A PageContext owns its document, collected
resources (stylesheets, images, SVG roots), control states, popup,
script engine and layout snapshot, and is disposed as a unit when
replaced. The host (BrowserPageView) owns the current/building
context pair and the fetcher; the shell owns the view. Threads:
navigation pipelines run on task-pool threads and publish under a
lock; script evaluation, layout and painting happen on the
caller's thread (the shell's UI thread); collectors re-check the
context token after every awaited stage before mutating the
context, and a superseded context's late results are dropped.

**Snapshot.** PageSnapshot (Rendering) is the typed identity of a
published layout: generation, final URI, document version (the
document's mutation counter), stylesheet and image collection
revisions, viewport, content height, fragment and line counts,
and the combined diagnostics. Painting (FragmentPainter), hit
testing (LayoutResult.HitTest) and the debug surfaces all read the
one LayoutResult the snapshot describes; the checks prove the
counts match and that every fragment with a source maps to a node
of the current document. One mapping defect was found and fixed in
the engine: text boxes were generated with a null source id, so
every word fragment was untraceable; text boxes now carry their
text node's id (and Collect's inline-element tracking excludes
text boxes explicitly).

**Coordinates.** One space inside the view: CSS pixels, origin at
the document's top-left, y down, no scroll offset — the shell's
ScrollView owns scrolling and delivers taps already converted
(SKCanvasView coordinates x display density). Hit testing and
painting use the same snapshot, so a point hits exactly what is
painted; a display:none target produces no fragments and is not
hittable (checked). CSS transforms are NOT implemented: the
cascade does not apply them and layout has no transform stage —
declared here as an explicit limitation, not an oversight.
Page-level text selection is not implemented (control text
selection is); the accessibility-facing surface is the control
snapshot (GetControls: role, label, value, geometry from the same
layout), and platform accessibility integration beyond the shell's
native IME hosts does not exist yet.

**Invalidation inventory.** Whole-document recalculation on any
input change; the layout cache keys on (document version,
viewport) and resource revisions are recorded on the snapshot.
DOM/text/attribute mutation -> document version bump -> full
cascade + box generation + layout. Stylesheet arrival -> collected
before publication (a late stylesheet for a superseded navigation
is dropped; checked). Image arrival -> collected before
publication; the published geometry uses the decoded intrinsic
size (checked with a gated fetch). Viewport resize -> relayout at
the new size (checked: line count changes). Script-driven style
changes -> attribute writes, same version path. Font availability
is host-fixed for a page's life: @font-face is skipped with a
diagnostic and there is no late-font arrival to invalidate on —
the measurer seam is injectable (the engine's checks use a fake),
and dynamic font loading is recorded as a host limitation.
Paint-only changes do not exist yet as a category: every change
above is layout-affecting in this design.

**Resource limits.** Audited: there are no size caps on fetched
bodies, no per-page resource counts, and no timeouts beyond the
transport's defaults; cancellation is the context token, which
every checked fetch observes. Those limits are a known gap for
untrusted content, recorded here rather than silently absent.

## First flight (2026-12-01)

The Google-search scenario in plans/browser-first-flight.md ran end
to end on the rig, and the blockers it exposed were fixed as generic
features, each with a regression check (Browser.Checks section 25):

- **<noscript> under scripting.** The lexbor shim now sets the
  parser's scripting flag, so noscript contents parse as inert text
  (the HTML rule for a scripting browser), and the UA sheet hides
  the element. Before this, a noscript <style> could hide a whole
  page and its fallback text rendered as content.
- **window.location and performance.** location (href get/set,
  assign, replace, reload, the URL parts) navigates through an
  INavigationBridge the view implements per context - relative URLs
  resolve against the page's final URL and a superseded context
  cannot navigate its replacement. performance.now() reads a
  monotonic clock; timeOrigin is the bindings' creation instant.
- **Scripts run in the navigation pipeline.** Publication now runs
  the page's scripts itself, exactly once per context (a ScriptsRun
  flag makes the public RunScriptsAsync a no-op afterwards). Before
  this, script execution was the caller's job: shell and CLI
  navigations ran scripts, but form submissions and location
  navigations silently skipped them - the live search page's
  scripts never ran until this was fixed.
- **Cookies (first slice).** A per-fetcher CookieJar over .NET's
  CookieContainer is wired into both HTTP handlers, so Set-Cookie
  responses persist for the session and matching cookies are sent;
  document.cookie reads/writes the same jar (HttpOnly hidden from
  script) and navigator.cookieEnabled reports it. The jar is
  in-memory only: persistence across launches is not implemented.
  This unblocked Google's enable-JS handshake, whose script sets a
  cookie and navigates to the sei-stamped search URL itself.
- **Submission without layout.** FormControls now creates missing
  control states from the engine's shared classification
  (BoxGeneration.ClassifyControlNode) instead of only seeing
  controls a layout already classified - a script submitting a form
  before the first paint no longer sends an empty data set.
- **The debug /click mirrors a shell tap**: an unprevented click on
  a link follows it through the shell's navigation delegate.

Live outcome, stated plainly: the homepage displays (the classic
form page Google serves this user agent; Chrome's UA is served a
different, script-built page - a server-response difference, not a
rendering one), the search field focuses and edits, and both Enter
and the search button submit standards-correct GET URLs. The
results chain then completes the enable-JS handshake and Google
answers with its "unusual traffic" sorry page, which renders
correctly; in this controlled session Google does not serve result
content to the automated client. That is a server gate, recorded
as the scenario's live result rather than a browser pass.

Top rendering gaps the flight observed on the homepage (recorded,
not fixed - neither blocked the scenario): CSS var() is not
resolved (computed colors can be literal var() strings), and
selectors with pseudo-classes or pseudo-elements (:hover,
:first-child, :not(...), :before) are dropped wholesale by the
selector parser, which removes many real-world rules. Both are
closed by the rendering-gaps pass below.

## Rendering gaps closed: var() and pseudo selectors (2026-12-01)

Custom properties and var(): declarations named --* cascade like
any property (their names are case-sensitive, unlike other
properties) and inherit by default. After the cascade picks each
element's winners, custom properties are resolved against the
element's own environment - inherited values overlaid with its own
declarations, reference cycles detected - and var() references in
ordinary property values are substituted, with nested fallbacks. A
value that cannot be substituted (an undefined reference without a
fallback, or a cycle) is invalid at computed-value time: the
property is unset, leaving the inherited or initial value.
Shorthands whose values contain var() follow the
pending-substitution model: the shorthand cannot be expanded
until its value is substituted, so at resolution time the
substituted value is expanded and each longhand component
applies at the shorthand's own cascade position — it beats a
longhand winner from a weaker position and loses to a stronger
one, and a failed substitution unsets the longhands it would
have set. This covers font, background, border, margin and
padding (margin and padding now expand into longhand offers for
literal values too, so shorthand/longhand competition is
position-correct for all six).

Selectors: the parser now accepts pseudo-classes and
pseudo-elements instead of dropping the whole selector. Structural
pseudo-classes (:first-child, :nth-child(an+b) and the of-type and
last variants, :only-child, :empty, :root) match against the
document tree; :not()/:is()/:where() take selector-list arguments
with specification specificity (:not/:is take their most specific
argument, :where is zero); :has() takes relative selectors — an
optional leading combinator anchors the argument at the candidate
element (descendant by default, child, next-sibling, sibling);
state pseudo-classes the document can answer (:link, :any-link,
:checked, :disabled, :enabled, :required, :optional, :read-only,
:read-write, :placeholder-shown, :lang(), :dir()) match from
attributes, and the validity family (:valid, :invalid, :in-range,
:out-of-range) is computed from the document's constraint state
(required, type, pattern, min/max, lengths — from attributes, as
:placeholder-shown reads them; live edited values live in the
host's control states). Dynamic pseudo-classes that need
interaction state (:hover, :active, :focus, :focus-visible,
:focus-within, :target) match against an InteractionState the
host supplies at cascade time (the view's pointer, press and
focus state plus the URL fragment; :hover/:active/:focus-within
cover the named element and its ancestors, and :focus-visible
shares :focus's answer — this model keeps no modality history).
:visited and :user-valid / :user-invalid parse but never match —
there is no history store and no per-control edited-and-blurred
tracking yet — and pseudo-elements other than ::before /
::after parse but never match. Genuinely unmodelled syntax (the
nth "of S" clause, attribute operators other than =) is still
rejected per selector with a diagnostic, so a mixed selector list
keeps its supported members.

Generated content (2026-12-01): ::before and ::after boxes are
generated. The cascade computes pseudo styles alongside element
styles (Cascade.ComputeWithPseudos; a pseudo inherits from its
origin element), and box generation inserts a pseudo box as the
origin's first (::before) or last (::after) child when its
content is neither none nor normal and its display is not none.
Content resolution covers quoted strings (with CSS escapes) and
attr() (with a string fallback); counters, quote keywords and
url() images contribute nothing yet and raise a diagnostic. The
pseudo box and its text carry the style key origin-id +
"::before"/"::after" as their source id, so fragments attribute
to the pseudo; the shaping-run merge does not cross a
generated-content boundary (or a color change).

Live evidence on the Google homepage after the change: fragments
carry resolved colors - #1f1f1f where the baseline carried the
literal string var(--og-link-color, var(--gm3-sys-color-on-surface,
#1f1f1f)), the nested fallback resolved - and the page's
stylesheets produce zero skipped-selector diagnostics, down from
the baseline's many.

## Rendering status

Qualified, as of 2026-12-01: the block, inline, flex, grid, table,
image, SVG, bidi and control paths above are working for the cases
their checks and fixtures cover, and the comparison harness measures
them against Chrome for Testing continuously. They are not claimed
fully conformant: coverage is established test by test (ParityChecks,
Browser.Checks, the WPT fixtures under tools/compare), and known
gaps are recorded where they were diagnosed rather than smoothed
over. A reduced-fixture conformance suite (tools/compare/suite.txt,
fixtures isolating table sizing, margin collapse, inline/block,
the flex line and font-sensitive intrinsic sizing, run by
run-suite.ps1) landed 2026-12-01; its first run named four gaps the
broader fixtures had not isolated: table-layout: fixed is not
honoured (columns size as auto, <col> widths ignored), a parent's
top border does not stop parent/child margin collapse, flex
align-items: baseline does not align baselines, and spaces at
inline-element boundaries are displaced in intrinsic measurement
and reported boxes. A follow-on programme closed all four (fixed
table layout with <col> widths and edge border-spacing; the
border-side cascade expansion and self-collapsing margin chains;
first-baseline flex alignment; boundary spaces carried as the
owning element's content in both layout and the intrinsic twin),
emitted the table structure boxes of GEOMETRY-CONTRACT class 1,
fixed RTL line anchoring (text-align's initial value is start)
and cluster-exact slicing of words split across elements, gave
SVG internals their paint-layer geometry service (class 2), and
wired dynamic selector state into the cascade. The suite now runs
20 pages: 16 pass outright, and the four failures are the named
residuals recorded in tools/compare/README.md (auto-layout
percentage distribution in tables, the button control-metrics
calibration, and two control-metrics fixtures). The WPT linediff
sweep is manifest-driven (tools/compare/testpages/wpt/pages.txt)
so new pages join by file plus one line.

The same-document box comparison against Chrome on the classic
Google homepage (2026-12-01) closed the structural divergences it
found: presentational hints (width/align/nowrap/valign/bgcolor)
between the UA sheet and author rules, percentage table columns resolved by the
auto-layout fixpoint, a cell's width/height treated as table inputs
rather than box sizes, inline elements with block children laid out
as block containers, intrinsic sizing measured in the element's own
font face, margin collapsing through borderless block ancestors,
single-line flex lines taking a definite container height, and
button content sized to the label plus UA padding. What remains on
that page is one icon-cluster width and the search input's control
metrics (a couple of px). The boxes that comparison once missed
are now accounted for per docs/GEOMETRY-CONTRACT.md: table rows,
row groups, columns and column groups are emitted as real CSS
boxes (in track space, hit-test transparent, painting below the
cells), and SVG internals remain paint-layer geometry —
expected-absent in comparisons, with script getBBox() answered
by the paint layer's geometry service. Legacy table hints
(cellspacing / cellpadding) also land in the cascade now, between
the UA sheet and author rules, which the homepage's
cellspacing="0" form table depends on.

Line metrics (2026-12-01): line-height: normal is computed the way
Blink's FontMetrics computes it — ascent, descent and line gap from
the font's hhea design metrics, each rounded to an integer at the
layout scale (HarfBuzzTextMeasurer.LineMetrics; the control painter
centers on the same numbers). The earlier per-line drift against
Chrome traced to three separate causes, in the order found: the
measurer used the raw design sum (ascent + descent, no gap, no
rounding); the reference Chrome window runs at devicePixelRatio
1.11, so its line heights are quantized at that scale (a headless
reference instance at scale factor 1, port 9224, is the measurement
reference — compare.py takes NCT_CHROME_PORT); and the debug
fragment dump printed coordinates at whole pixels (F0), which made
every NCT box look integer-rounded — the dump is F2 now. A fixture
of 96 blocks (3 fonts × 8 sizes × text/br/multi-line/inline-block)
compares within 1.5px on all but the Times New Roman 8pt group,
where Blink's own metrics report ascent 9 for a design value of
9.506 (one pixel per line, that font and size only).
tools/compare/testpages/metrics-fixture.html is the fixture.

Text advances and the line box (2026-12-01): wrap decisions are
made on design advances. Skia's SKShaper glue under-reports by one
design unit per glyph on fonts whose hmtx table is reduced to a
few distinct advances (Courier New: 1229 units in the font, 1228
through SKShaper), which flipped wrap decisions within ~0.25px of
a container edge; FontFallback.ShapeWidth therefore shapes with
raw HarfBuzz at design scale (kerning and ligatures applied) and
scales in double precision, while painting keeps SKShaper's glyph
positions. The line box follows the CSS model the fixtures pin
down: a text item's height is its used line-height with the
baseline at ascent plus half the leading (leading = used height −
natural height, clamped into the box); every line also contains
the block's strut, applied in the run's post-pass to every line
(a line whose items are all hidden controls is not a line box at
all); and the fragment rects reported for text and inline
elements are the natural font box sitting on the line baseline —
the item heights exist only to size the line box. line-height
itself now computes in the cascade the way CSS specifies: a length
or percentage resolves against the element's own font size and
inherits as that length, a bare number inherits as the number
(Cascade.Compute); font-size keywords (small, smaller, …) resolve
in CssFontSize. U+3000 at a line end hangs like other trailing
space (it is not ASCII whitespace in the tokenizer). Fixtures:
text-parity.html, wrap-boundary.html, u3000-wrap.html and
lh-inherit.html in tools/compare/testpages, plus the WPT line
suite in tools/compare/testpages/wpt (8/8 wrap-identical).

Inline fragment geometry (2026-12-01): the boxes reported for
inline-level content follow the per-line model browsers use. An
inline element's reported box is, for each line it takes part in,
the horizontal extent of its parts on that line and vertically
its own font's ascent+descent box on that line's baseline,
extended by its own vertical padding and border — a taller child
(a bigger font, an image, an inline-block) overflows the box
instead of stretching it, and the element's line-height does not
extend it. An inline-block aligns on the baseline of its last
in-flow line box, whose baseline includes the strut even when the
line's content is entirely edge-aligned (vertical-align: top /
bottom items ride the line's edges when the baseline sinks, they
do not sink with it); a baseline below a fixed-height box grows
the line item, not the reported box. A <br> reports the
zero-width font box of its own font on the baseline of the line
it terminates, and an empty line it ends still takes the block
strut's height (line-height: 0 on the br does not zero it).
Form controls align on a host-supplied baseline — the control
contract (ControlMetrics.Baseline, offset from the content-box
top) carries the label/value text baseline for buttons, text
inputs, selects, textareas and file inputs; controls without one
fall back to the bottom edge, and hidden controls keep a
zero-sized box for form submission but make no line. Shaping
runs break at font and line-height changes, while the line
records' fragments are words: character-contiguous pieces from
different elements (a bold word and the punctuation after it)
are grouped into one record fragment. Fixtures:
inline-geometry.html (20 cases), br-lines.html, td-first-line.html
and strut-ib.html in tools/compare/testpages; the Google homepage
comparison stands at 30 within tolerance / 21 mismatched, the
remainder being control sizing, table column/spacing distribution
and the header cluster.

Platform proof (controls programme slice 4, 2026-12-01) is
recorded in docs/accessibility-platform-proof.md: the UIA audit
found the drawn page surface reaches Windows accessibility as a
single unnamed pane — no page role, name, value, state, focus or
group is bridged yet, though the internal control snapshot
computes all of them; the OS file picker was driven end to end
and its submission exposed (and Checks §39 now covers) a broken
multipart Content-Type construction in the fetcher; the IME
candidate-window session is blocked on the rig having no
candidate-window IME installed.

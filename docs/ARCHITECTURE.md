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

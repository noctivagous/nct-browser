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

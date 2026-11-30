# nct-browser

A lightweight web browser built on [nct-layout-engine](https://github.com/noctivagous/nct-layout-engine).

The browser is a host application: it owns networking, native parser and script
bindings, text shaping, and painting. Everything about the document — the live
managed DOM, selector matching, the cascade, and layout — lives in the layout
engine's Browser layer (`Nct.Layout.Browser`), consumed here as a git
submodule under `external/nct-layout-engine`.

## Stack

| Layer | Choice | Where it lives |
|---|---|---|
| HTML parsing | Lexbor (native) behind `IHtmlByteParser` | binding in this repo; interface + import transaction in the engine |
| Document, selectors, cascade, layout | Managed, in the engine | `external/nct-layout-engine/csharp/Nct.Layout/Browser` |
| JavaScript | JavaScriptCore (WinCairo) behind `IJsEngine` | binding in this repo; evaluate-only v1, DOM bindings pending |
| Networking | .NET `HttpClient` | this repo (`Nct.Browser.Core`) |
| Text shaping | HarfBuzzSharp behind the engine's measurement interface | this repo (not yet wired) |
| Painting | SkiaSharp over the engine's fragment tree | shell (not yet built) |
| Shell | MAUI, following the Floating Marker host pattern | not yet built |

## Projects

- `src/Nct.Browser.Core` — navigation sessions, page fetching, and the host-side
  native bindings (Lexbor, JavaScriptCore). No UI dependencies.
- `src/Nct.Browser.Cli` — a console host for exercising the core: `demo` runs
  the managed document + cascade path end to end; `fetch <url>` fetches a page
  and attempts an import through the configured parser.

## Status

Early scaffolding. The managed document, selectors, cascade, and transactional
import are implemented and checked in the engine. The Lexbor binding is real:
`fetch`, `fetchdump`, `fetchrender` and `parsefile` in the CLI run live pages
and files through the whole pipeline to a painted PNG. The JavaScriptCore
binding is real, with DOM bindings (document/element wrappers) and page scripts executed on navigation. Nothing
silently falls back to a different parser or script engine. See
`docs/ARCHITECTURE.md`.

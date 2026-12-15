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
| JavaScript | JavaScriptCore (WinCairo) behind `IJsEngine` | binding and DOM wrappers in this repo |
| Networking | .NET `HttpClient` | this repo (`Nct.Browser.Core`) |
| Text shaping | HarfBuzzSharp behind the engine's measurement interface | this repo (not yet wired) |
| Painting | SkiaSharp over the engine's fragment tree | `src/Nct.Browser.Rendering` |
| Shell | MAUI Windows app | `src/Nct.Browser.App` |

## Projects

- `src/Nct.Browser.App` — Windows shell with navigation, page rendering, and
  debugging tools. See [its README](src/Nct.Browser.App/README.md).
- `src/Nct.Browser.Rendering` — Skia rendering for the browser.
- `src/Nct.Browser.Core` — navigation sessions, page fetching, and the host-side
  native bindings (Lexbor, JavaScriptCore). No UI dependencies.
- `src/Nct.Browser.Cli` — a console host for exercising the core: `demo` runs
  the managed document + cascade path end to end; `fetch <url>` fetches a page
  and attempts an import through the configured parser.

## Run the Windows app

With the .NET 10 SDK and MAUI Windows workload installed, run:

```powershell
dotnet build src/Nct.Browser.App
```

Launch `Nct.Browser.App.exe` from the project's output folder. The app project
is separate from `Nct.Browser.sln` because it requires the MAUI workload.

## Status

Early scaffolding. The managed document, selectors, cascade, and transactional
import are implemented and checked in the engine. The Lexbor binding is real:
`fetch`, `fetchdump`, `fetchrender` and `parsefile` in the CLI run live pages
and files through the whole pipeline to a painted PNG. The JavaScriptCore
binding is real, with DOM bindings (document/element wrappers) and page scripts executed on navigation. Nothing
silently falls back to a different parser or script engine. See
`docs/ARCHITECTURE.md`.

### Integrate-all programme (December 2026)

Final gate at `bd61961`: Checks 9609/0 in all three regimes (defaults,
three-opt-out, index-off, each with in-child regime proof), ParityChecks
exit 0, kevlar bb-replay exit 0 with 0 diagnostics.

| Capability | Where it lives |
|---|---|
| Wasm/webgpu censuses, html-entities, stage-natives, checks build-performance | On main, records (T-A `0f673bb`) |
| named-colours §285, kernel-h1-offset §282, govuk-button §281, ua-stylesheet §294, text-measure §284, relayout-waste pins, canvas-bridge §273 | On main, verified (T-B) |
| Fetch stack §§282–285 against §§297–299 | On main, reconciled (T-C) |
| IDL reflection §288 | On main (T-D) |
| Workers §§300–305 | On main (T-E) |
| Web Animations §335, 120 pins | On main (`bd61961`, T-F) |
| shadow-dom §295, iframes §291, media-surface §287, indexeddb §306, css-property-tail §293, webgl §309 | On main, verified (T-G) |
| slice/components, slice/transforms-fonts, slice/workers, slice/webappapis, slice/control-metrics | On main, verified (T-H) |
| candidate/scanline-census, integration/scanline | Parked: scanline tooling + 307→308 port, no owning tranche |
| candidate/skin-shell | Parked: 55-file shell surface, no owning tranche |
| candidate/viewport-first | Parked: viewport/paint work, no owning tranche |
| landing/fetch-api-297, slice/fwcdn/blob/r9/yt1 product dirt, sw-integrate conflict | Parked: unlanded remainders, trees left as found (T-I report) |

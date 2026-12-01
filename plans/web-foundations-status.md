# Browser foundations: first slice

## Goal

The web platform contains many APIs, and implementing each one independently would repeat substantial infrastructure. Our goal is a **web-platform foundation**: shared, browser-local building blocks that multiple Web APIs can use, including execution contexts and lifetime, scheduling, events and cancellation, JavaScript bindings, origin and permission policy, resource transport, bytes and encoding, and diagnostics. Build these incrementally around real browser requirements and tests.

Each Web API must still implement its own specified behavior. Shared mechanisms do not replace web-specific rules for origins, Fetch, DOM event propagation, permissions, scheduling, or observable JavaScript behavior. Existing browser-local namespaces are the starting point; reuse them rather than creating parallel systems. This is not the full Nct.Platform or a claim of Web API conformance. Keep web policy and behavior explicit in the browser layer and preserve the guideline-based layout kernel.

| Area | Existing implementation and boundary | Remaining work |
| --- | --- | --- |
| Scheduling | `JavaScript/JsTaskScheduler` is owned and serialized by `JavaScriptCoreEngine`; `IJsEngine` is the engine-facing contract. It uses an injectable monotonic `TimeProvider`; promoted timers remain cancellable until execution. Checkpoint, exception-isolation, nested-scheduling and teardown behavior are covered by deterministic checks on the Windows rig (Browser.Checks prelude + section 19). | Task sources beyond timers (network, user interaction), the timer nesting clamp and rendering opportunities beyond the shell's pump remain open. This is not the HTML event loop. |
| Bindings | `JavaScript/DomBindings` and `JavaScriptCoreEngine` implement the existing native bridge; `IControlBridge` and `IElementLayoutBridge` connect page state and geometry. The Web IDL pilot (AbortController/AbortSignal) is implemented through the same bridge: constructible classes, private-data states, host functions for statics; identity, exceptions (throwIfAborted), callbacks and lifetime are checked in Browser.Checks section 21. | Expand the binding subset only behind real API needs; IDL code generation is not built. DOMException is not modelled (named Error objects stand in). |
| Resource transport | `Resources/IResourceFetcher` describes the existing buffered transport; `PageFetcher` implements it. `BrowserSession` and `BrowserPageView` share the session transport by default, including for subresources. A minimal fetch() slice (GET, status/ok/url, headers.get for content-type, text()) runs over the checked transport via `IPageNetworkBridge` (Browser.Checks section 22). | Add streaming only when needed. Fetch policy beyond the capability/redirect checks - origin, credentials, CORS - is not implemented; cookies do not exist yet. |
| Text | Lexbor handles HTML import; fetched stylesheet/script/fetch text decodes through the shared `TextDecoding` boundary in Core (declared charset via the code-pages provider registered by the decoding type itself, UTF-8 fallback, BOM stripped; Browser.Checks section 20). ICU bidi and rendering's HarfBuzz measurer provide other pieces. | Bidi, decoding and shaping keep their separate responsibilities; no further extraction is planned without proven duplication. |
| Page lifetime | `PageContext` owns navigation cancellation, resources, script state and layout state; `BrowserPageView` publishes contexts. `PageCapabilities` defines immutable, deny-by-default host grants, checked for page subresources, form submissions and fetch(); top-level navigation is host-initiated and not capability-gated (recorded in docs/ARCHITECTURE.md, "Capability enforcement map"). Teardown and stale-callback behavior is verified by the page-context checks plus section 20b/20c (replaced page's timers/globals, late stylesheet). | Web origin, CORS and permissions policy, and typed snapshot/invalidation contracts remain open. It is not a security sandbox. |

## Evidence and next steps

On 2026-12-01, browser revision `522c49fe3c86e3a2a96a98d444689b82f8876bda` had a clean working tree before this slice. The user initialized layout submodule pin `5c2c03371d51ef5e007d427800fcffe232f6d3cb` and reported `dotnet run --project src/Nct.Browser.Checks` passing on macOS with .NET SDK 10.0.404, including the scheduler, transport and page-context checks. JavaScriptCore, ICU and Lexbor-dependent checks were skipped because the native libraries were unavailable. `dotnet run --project external/nct-layout-engine/csharp/ParityChecks/ParityChecks.csproj` passed the engine parity and shell-kit checks. The browser build reported an NU1510 package warning and four existing nullable warnings in DomBindings. The Windows comparison rig was not exercised. No preflight or first-flight gate is marked complete.

Next run the native-dependent checks and comparison on the supported rig. Address deterministic clock and lifecycle tests, page capabilities and transport contracts in independently tested slices. Avoid treating host transport as Fetch or a generic event dispatcher as DOM event propagation. Building the engine modified tracked generated `obj` files and created build outputs in the submodule; inspect these separately from source changes.

On 2026-12-01, `dotnet build src/Nct.Browser.Checks --no-restore --disable-build-servers -m:1` and `dotnet run --project src/Nct.Browser.Checks --no-build --no-restore` passed the deterministic clock, cancellation, page lifetime, debug authorization and denied stylesheet checks, along with the available suite. Native-dependent tests remained skipped. Debug listener integration and form enforcement still need rig coverage; the coarse network grant does not implement web security policy.

The checked transport now covers form GET and POST redirects as well as subresources. Transport tests passed for blocking insecure POST redirects before sending a second request, converting POST to GET on 302, and preserving POST bodies on 307. Form UI integration remains unverified here because JavaScriptCore is unavailable.


Evidence, 2026-12-01 (this run): all work above was executed against browser `2c2ad02` + the layout pin `5c2c033` on the Windows rig (desktop-499qg3d, .NET SDK 10.0.404). The full Browser.Checks suite - which verify-browser.ps1 does NOT run; it must be invoked directly (`dotnet run --project src/Nct.Browser.Checks`) - passes end to end (exit 0), including the native JavaScriptCore, ICU and Lexbor sections and the new sections 19-22. ParityChecks pass; the Chrome comparison gate is at its known state (five WPT text fixtures + example.com wrap identically; the Courier New boundary case and the U+3000 tokenization record difference remain). The audit found and fixed: a stale PageCapabilities comment (it claimed resource paths did not enforce grants; they do), missing post-await cancellation guards in the stylesheet/image collectors, the compare tooling's lack of debug-token support (it now reads NCT_DEBUG_TOKEN from its environment), and a PopupInfo contract that conflated control kind with popup form (now separate Kind and Form fields). Three check-authoring errors were corrected against the implementations, which were right: the IME composition expectation (selection fencepost), the text/plain expectation (the submitter is a successful control and belongs in the body), and the 2027-W01 Wednesday (2027-01-06, by the ISO Jan-4 rule). The WPT dom/abort testharness cases were not run - NCT has no testharness support; the local checks cover the same assertions individually. First flight has not been started; its preflight gate is a separate judgement.

## Work sequence for the web-platform foundation

This is an executable continuation of the first slice, not the full NCT Platform or a promise to implement every Web API. Complete the [browser preflight](browser-preflight.md) and its gates before [first flight](browser-first-flight.md); coordinate overlapping tasks with those plans rather than duplicating work. Prioritize a concrete first-flight dependency over a speculative abstraction. Use existing code and namespaces; split packages only when an actual consumer or distribution need justifies it.

- [x] Inspect the current browser and layout-engine code, repository instructions, tests, working-tree state, commits and submodule pin. Record the environment and existing behavior; preserve unrelated work and do not assume this status document is current.
- [x] For each task, record source files, exact commands, results, target platform, skipped tests, and relevant standards/test links. Mark complete only with evidence; if an external rig or dependency is unavailable, document the blocker and continue independent work.
- [x] Maintain distinctions between host mechanisms and web-facing rules: the fetch transport is not Fetch, a generic event bus is not DOM event dispatch, and page capabilities alone are not origin or process isolation. Do not expose APIs as conformant merely because stubs exist.

### 1. Validate and reconcile the first slice

The current slice has tests on macOS, with native-dependent checks skipped, and still needs Windows rig coverage. Review the actual checked request paths and debug listener; the `PageCapabilities` comment and this document may disagree about which paths enforce grants.

- [x] Run available browser and layout-engine checks and record warnings and native skips. On the supported Windows rig, run JavaScriptCore, ICU and Lexbor checks and the existing comparison gate; retain the commands and results. Do not label rig behavior verified when the rig is unavailable.
- [x] Audit subresource, redirect, form GET/POST and debug/eval entry points against the code and tests. Resolve stale comments or implementation gaps; verify authorization, per-redirect checks, cancellation, and denied paths with targeted checks. Coordinate with preflight security tasks.
- [x] Verify page replacement, teardown, stale callbacks and resource disposal. Update the status table with verified coverage and limitations, including unfinished origin/CORS/security enforcement and process isolation.

### 2. Execution context and scheduling

A page-scoped execution context and the existing scheduler provide a starting point. The supported subset must be explicit and testable; use the [HTML event-loop standard](https://html.spec.whatwg.org/multipage/webappapis.html#event-loops) as the behavioral reference.

- [x] Inventory task sources, timers, microtask checkpoints, rendering opportunities, JS-thread ownership and lifecycle in `IJsEngine`, `JsTaskScheduler`, bindings and the host. Document which behaviors are supported and which are deferred.
- [x] Add deterministic tests for task/microtask ordering, exceptions, timer cancellation after promotion, nested scheduling, navigation replacement and teardown; verify the actual JavaScriptCore checkpoint behavior on the rig. Implement gaps required by preflight/first flight and report unsupported behavior without claiming full conformance.

### 3. Events, cancellation and the binding pilot

Use existing `DomBindings` and the page lifecycle as the starting point. Shared listener and cancellation mechanisms must support web semantics instead of replacing DOM propagation with a generic event bus.

- [x] Inventory existing event identity, listener registration/removal, dispatch, cancellation and lifetime behavior. Choose a first vertical slice driven by an actual browser need: `AbortController`/`AbortSignal` or a well-defined `EventTarget` subset.
- [x] Define the browser-local interfaces and implement the slice through the existing JS bridge. Cover abort before and after registration, repeated abort, listener removal, dispatch behavior, exception handling and page teardown as applicable. Avoid duplicate implementations and unimplemented global stubs.
- [x] Pilot the corresponding [Web IDL plan](web-idl-bindings.md): specify the supported binding/conversion subset, add JS-visible interface and error tests, and use relevant WPT cases where runnable. Record unsupported syntax and semantics explicitly.

### 4. URL, transport and byte resources

Start from `IResourceFetcher` and `PageFetcher`. Generic transport supplies bytes and metadata; the browser owns URL resolution, origin, credentials, redirect, CORS and response-exposure semantics.

- [x] Inventory navigation and page-origin requests, base URL resolution, redirects, response metadata, decoding and resource lifetimes. Add tests for cancellation and policy on each redirect, including method/body behavior, without weakening checks to make a website work.
- [x] Implement the smallest URL/request/response or Fetch-facing slice actually required by the first-flight trace. Add local same-origin and cross-origin fixtures and exact specification references. Keep unsupported credentials, cookies, CORS and redirects explicit.
- [x] Audit buffered-byte ownership and HTML/CSS/script decoding, including encoding metadata and non-UTF-8 input. Add a shared boundary only where it eliminates proven duplication. Do not call buffered transport a Web Streams implementation; add streams/backpressure only when a tested API needs them.

### 5. Later capability families and exit evidence

Storage, richer streams, graphics, device access and the general NCT Platform are separate future slices. Keep their APIs unavailable or clearly partial until behavior, permissions, lifecycle and tests exist.

- [x] Update this table and the preflight/first-flight matrix with each implemented slice, links to code, tests, commits and known limitations. Track browser-facing support by interface/member and relevant host capability; do not advertise generated placeholders as support.
- [x] Run the relevant engine and browser suites, native-dependent rig checks and selected Web Platform Tests when available. Summarize pass/fail/skip, platform and security limitations. Proceed to first flight only after its preflight gate is satisfied or explicitly report the blocker.
- [ ] Commit or push only when the user or existing task instructions authorize it; otherwise leave the changes reviewable.

# JavaScript module scripts: investigation and implementation

## Objective and boundary

Add standards-informed JavaScript module support to NCT Browser in independently tested slices. Modules must execute in the page's JavaScript realm and share its document, host bindings, lifecycle and event-loop integration. Keep HTML and web loading semantics in the browser, JavaScript module semantics in a capable runtime, resource policy in the existing network path, and preserve the guideline-based layout kernel.

The [Slashdot/Tom's Hardware investigation](../testref-websites/slashdot.md) recorded module scripts on Tom's Hardware and scoped a source-transform approach. That earlier note is a candidate, not a settled implementation choice: it explicitly lacks live bindings and correct cyclic-module evaluation. Evaluate native runtime integration and alternatives first. A limited transform, if ultimately selected, must be explicitly experimental, parse JavaScript correctly, reject unsupported semantics rather than silently misexecute them, and never be represented as full module support.

Start by inspecting the current browser and engine commits, submodule pin, working tree, repository instructions, JavaScriptCore packaging, `IJsEngine`, classic script runner, network/CORS policy, scheduler, page context and existing tests. Preserve unrelated changes. Record exact versions, commands and artifacts, and distinguish a browser feature failure from a native dependency or rig limitation. No site-specific script rewriting, security bypass or hard-coded Tom's Hardware behavior.

## 1. Runtime capability spike

- [ ] Identify the exact JavaScriptCore version, build provenance, platform, public exports, license and packaging used by the Windows rig and other supported hosts. Recheck earlier claims that the available C API has no usable module entry point; record direct evidence and limitations.
- [ ] Investigate whether a supported API or maintainable native bridge can create, link and evaluate a two-module graph in the **same realm** as the existing DOM bindings. Prove host-controlled URL resolution and resource fetching, error propagation, cancellation and lifecycle; do not assume internal exported C++ symbols are stable or sufficient.
- [ ] Compare viable alternatives, including matching-version native bridge, a different compatible runtime integration, or a strictly limited experimental transform. Assess correctness, same-realm interoperability, platform support, native build and distribution, version coupling, maintenance, licensing and performance. Record concrete prototype results and select an approach based on evidence.
- [ ] If no approach can provide a required behavior, keep it explicitly unsupported and leave clear diagnostics; do not silently execute modules as classic scripts or claim equivalent semantics.

## 2. Browser and runtime contracts

- [ ] Define a narrow module-runtime adapter and host callback boundary based on the spike; reuse existing `IJsEngine` and bindings where appropriate. Specify ownership, thread affinity, realm identity, exception and promise/microtask integration, and teardown. Avoid creating a second independent `document` or page realm.
- [ ] Implement page/environment-scoped module identities and a module map that accounts for in-flight, successful and failed loads, duplicate imports and module-type distinctions. Define lifetime and cancellation on navigation replacement.
- [ ] Resolve specifiers relative to the importing module's URL and implement supported import-map behavior only with explicit scope and tests. Resolve URL and origin through the existing browser services; invalid or unsupported specifiers fail clearly.
- [ ] Fetch module graphs through existing checked resource transport and policy. Implement and test the applicable module CORS, credentials, redirect, MIME-type, error and cancellation rules; do not silently inherit a classic-script policy where module rules differ.
- [ ] Integrate discovery and scheduling with the existing HTML script runner, preserving classic script behavior. Cover inline and external modules, parser-inserted and dynamic cases, default deferred execution, `async`, error/load and lifecycle ordering as the supported subset requires.
- [ ] Add bounded Activity tracing for module discovery, graph requests, linking, evaluation, failures and cancellation; avoid leaking cookies, credentials or sensitive URLs.

## 3. Module semantics and integration

- [ ] Start with deterministic local fixtures for an external entry module importing a relative dependency, an inline module, and repeated imports. Verify scope, strict mode, identity and correct execution count in the page realm.
- [ ] Add named and default exports, re-exports, live bindings, cyclic graphs, missing exports, syntax errors and evaluation failures. Test against the actual runtime and relevant ECMAScript/HTML requirements; never approximate live bindings or cycles while claiming full correctness.
- [ ] Test graph fetch concurrency, duplicate dependencies, failure caching, response policy, wrong MIME type, cross-origin allow/deny, redirects, credentials and page replacement before completion. Do not weaken existing security rules to make a site pass.
- [ ] Test parser interaction and ordering relative to classic, `defer`, `async`, DOMContentLoaded and load events; include network responses completing out of order. Record unsupported ordering cases rather than asserting broad conformance.
- [ ] Stage import maps, dynamic `import()`, `import.meta` and top-level `await` as separate independently tested slices. Define explicit behavior and diagnostics until each is supported.

## 4. Test and evidence

- [ ] Use local multi-origin fixtures, actual JavaScriptCore/native binaries on the Windows rig, existing Browser.Checks and engine tests, and relevant [WPT module-script cases](https://github.com/web-platform-tests/wpt/tree/master/html/semantics/scripting-1/the-script-element). Record exact upstream test revision, harness, commands, environment and results; an adapted fixture is not an official WPT pass.
- [ ] Test repeated runs and failure paths, including navigation replacement, lifecycle cancellation, leaks, malformed modules, cyclic dependencies and runtime initialization failures. Verify no late result mutates a replacement page.
- [ ] Revisit Tom's Hardware only after local fixtures pass: capture comparable response and page state, identify the actual newly unblocked behavior and remaining blockers, and compare DOM, errors and geometry. Do not attribute the entire page-height difference to missing modules without evidence.
- [ ] Run existing classic-script, navigation, resource, security, scheduler and progressive-presentation regressions. Update architecture, runtime packaging, standards backlog and site evidence with supported versus unsupported behavior and reproducible results.
- [ ] Record browser and engine revisions, build/publish revision and rig artifacts. Commit/push only when authorized by the user or existing standing instructions.

## Primary references

- [HTML script element and module loading](https://html.spec.whatwg.org/multipage/scripting.html#the-script-element)
- [HTML module maps](https://html.spec.whatwg.org/multipage/webappapis.html#module-map)
- [ECMAScript modules](https://tc39.es/ecma262/multipage/ecmascript-language-scripts-and-modules.html#sec-modules)
- [Fetch Standard](https://fetch.spec.whatwg.org/)
- [WebKit JavaScriptCore module-loader source](https://github.com/WebKit/WebKit/blob/main/Source/JavaScriptCore/runtime/JSModuleLoader.h) — internal source is evidence for investigation, not a promise of a stable public API.

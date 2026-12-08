> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 11 / PARTIAL 8 / OPEN 1 / SUPERSEDED 2 / UNVERIFIED 1 (of 23 entries).
> Leg 2 correction pass 2026-12-08: counts regenerated from the
> disposition register (tasks-lists/reconciliation-2026-12-08-
> register.md); see the reconciliation record's LEG 2
> CORRECTIONS section.
> Basis: the capability ledger through section 255 (code 0a4c0e4,
> records 7b52f0d), proj-mgmt/investigations.md (h)-(k) including
> the Group B correction-block addendum, front-info/
> measurements.json through the group-b-corrections-2026-12-08
> run, and the git history of main through 7b52f0d. Every item in
> this file carries a disposition in the reconciliation record
> (tasks-lists/reconciliation-2026-12-08.md); the ordered open
> residue, form-drift list and unverified list live there.
> Nothing below was rewritten: where a listed form no longer
> matches reality, the record says so and states the current form.

# JavaScript module scripts: investigation and implementation

> **Landed natively (2026-12-02)** — see the completion record at the
> end of this file. The transform described in the objective below
> was the interim implementation (Checks §70, 2026-12-02 priority
> programme) and has been **removed**: modules now run in NCT's own
> JavaScriptCore build through its module shim, with the engine's
> real semantics. The objective text is kept as the record of the
> interim's stated limits.

## Objective and boundary

The experimental transform rejects template interpolation, escaped module
specifiers and multiple exported declarators instead of guessing. It checks
named and default imports and named re-exports for missing properties, but
dependencies may already have executed before a missing export is detected;
this is not equivalent to native module linking. Live bindings remain unsupported.

Add standards-informed JavaScript module support to NCT Browser in independently tested slices. Modules must execute in the page's JavaScript realm and share its document, host bindings, lifecycle and event-loop integration. Keep HTML and web loading semantics in the browser, JavaScript module semantics in a capable runtime, resource policy in the existing network path, and preserve the guideline-based layout kernel.

The [Slashdot/Tom's Hardware investigation](../testref-websites/slashdot.md) recorded module scripts on Tom's Hardware and scoped a source-transform approach. That earlier note is a candidate, not a settled implementation choice: it explicitly lacks live bindings and correct cyclic-module evaluation. Evaluate native runtime integration and alternatives first. A limited transform, if ultimately selected, must be explicitly experimental, parse JavaScript correctly, reject unsupported semantics rather than silently misexecute them, and never be represented as full module support.

Start by inspecting the current browser and engine commits, submodule pin, working tree, repository instructions, JavaScriptCore packaging, `IJsEngine`, classic script runner, network/CORS policy, scheduler, page context and existing tests. Preserve unrelated changes. Record exact versions, commands and artifacts, and distinguish a browser feature failure from a native dependency or rig limitation. No site-specific script rewriting, security bypass or hard-coded Tom's Hardware behavior.

## 1. Runtime capability spike

- [x] Identify the exact JavaScriptCore version, build provenance, platform, public exports, license and packaging used by the Windows rig and other supported hosts. Recheck earlier claims that the available C API has no usable module entry point; record direct evidence and limitations.
- [x] Investigate whether a supported API or maintainable native bridge can create, link and evaluate a two-module graph in the **same realm** as the existing DOM bindings. Prove host-controlled URL resolution and resource fetching, error propagation, cancellation and lifecycle; do not assume internal exported C++ symbols are stable or sufficient.
- [x] Compare viable alternatives, including matching-version native bridge, a different compatible runtime integration, or a strictly limited experimental transform. Assess correctness, same-realm interoperability, platform support, native build and distribution, version coupling, maintenance, licensing and performance. Record concrete prototype results and select an approach based on evidence.
- [x] If no approach can provide a required behavior, keep it explicitly unsupported and leave clear diagnostics; do not silently execute modules as classic scripts or claim equivalent semantics.

## 2. Browser and runtime contracts

- [x] Define a narrow module-runtime adapter and host callback boundary based on the spike; reuse existing `IJsEngine` and bindings where appropriate. Specify ownership, thread affinity, realm identity, exception and promise/microtask integration, and teardown. Avoid creating a second independent `document` or page realm.
- [x] Implement page/environment-scoped module identities and a module map that accounts for in-flight, successful and failed loads, duplicate imports and module-type distinctions. Define lifetime and cancellation on navigation replacement.
- [x] Resolve specifiers relative to the importing module's URL and implement supported import-map behavior only with explicit scope and tests. Resolve URL and origin through the existing browser services; invalid or unsupported specifiers fail clearly.
- [x] Fetch module graphs through existing checked resource transport and policy. Implement and test the applicable module CORS, credentials, redirect, MIME-type, error and cancellation rules; do not silently inherit a classic-script policy where module rules differ.
- [x] Integrate discovery and scheduling with the existing HTML script runner, preserving classic script behavior. Cover inline and external modules, parser-inserted and dynamic cases, default deferred execution, `async`, error/load and lifecycle ordering as the supported subset requires.
- [ ] Add bounded Activity tracing for module discovery, graph requests, linking, evaluation, failures and cancellation; avoid leaking cookies, credentials or sensitive URLs.

## 3. Module semantics and integration

- [x] Start with deterministic local fixtures for an external entry module importing a relative dependency, an inline module, and repeated imports. Verify scope, strict mode, identity and correct execution count in the page realm.
- [x] Add named and default exports, re-exports, live bindings, cyclic graphs, missing exports, syntax errors and evaluation failures. Test against the actual runtime and relevant ECMAScript/HTML requirements; never approximate live bindings or cycles while claiming full correctness.
- [ ] Test graph fetch concurrency, duplicate dependencies, failure caching, response policy, wrong MIME type, cross-origin allow/deny, redirects, credentials and page replacement before completion. Do not weaken existing security rules to make a site pass.
- [ ] Test parser interaction and ordering relative to classic, `defer`, `async`, DOMContentLoaded and load events; include network responses completing out of order. Record unsupported ordering cases rather than asserting broad conformance.
- [x] Stage import maps, dynamic `import()`, `import.meta` and top-level `await` as separate independently tested slices. Define explicit behavior and diagnostics until each is supported.

## 4. Test and evidence

- [ ] Use local multi-origin fixtures, actual JavaScriptCore/native binaries on the Windows rig, existing Browser.Checks and engine tests, and relevant [WPT module-script cases](https://github.com/web-platform-tests/wpt/tree/master/html/semantics/scripting-1/the-script-element). Record exact upstream test revision, harness, commands, environment and results; an adapted fixture is not an official WPT pass.
- [ ] Test repeated runs and failure paths, including navigation replacement, lifecycle cancellation, leaks, malformed modules, cyclic dependencies and runtime initialization failures. Verify no late result mutates a replacement page.
- [ ] Revisit Tom's Hardware only after local fixtures pass: capture comparable response and page state, identify the actual newly unblocked behavior and remaining blockers, and compare DOM, errors and geometry. Do not attribute the entire page-height difference to missing modules without evidence.
- [ ] Run existing classic-script, navigation, resource, security, scheduler and progressive-presentation regressions. Update architecture, runtime packaging, standards backlog and site evidence with supported versus unsupported behavior and reproducible results.
- [ ] Record browser and engine revisions, build/publish revision and rig artifacts. Commit/push only when authorized by the user or existing standing instructions.

## Spike record and decision (2026-12-02, priority programme P2)

Runtime evidence, gathered on the rig against the built app's
bundled `JavaScriptCore.dll` (Playwright WebKit build for Windows,
revision 2403; the DLLs live uncommitted under
`src/Nct.Browser.Core/JavaScript/native/win-x64/` — a production
pin should come from WebKit's official WinCairo archive):

- 5,299 exports total. The plain-C surface offers script
  evaluation only (`JSEvaluateScript`, `JSCheckScriptSyntax`,
  `JSScriptCreateFromString`, `JSScriptEvaluate`, …). **No
  `JSModule*` C exports exist.** Module machinery appears only as
  mangled C++ symbols (`JSModuleRecord::evaluate`,
  `AbstractModuleRecord::evaluate`, `JSModuleNamespaceObject`,
  `JSC::checkModuleSyntax`).
- Behavioural confirmation: evaluating `import x from './dep.js'`
  as a classic script raises a SyntaxError — the parser reads
  `import` as the dynamic-import operator; static import
  declarations are unavailable to script evaluation.
- A native C++ bridge would need matching-revision WebKit headers
  and an import library (the Playwright bundle ships neither) plus
  an MSVC C++ build pipeline, and would bind the browser to
  unstable internal class layouts. **Not selected.**

Decision: the **strictly limited experimental transform**,
implemented as `ModuleTransform` (Core) + a module pass in
`BrowserPageView.RunScriptsAsync`, verified by Checks §70:

- Each module is rewritten to a strict IIFE over a hidden,
  non-enumerable realm registry (`__nctModules`, installed by
  DomBindings) keyed by absolute URL. Dependencies evaluate first
  (depth-first, acyclic), each module once per page; imports bind
  as snapshot constants from the dependency's exports object;
  namespace imports share the exports object by identity.
- Fetch: same-origin modules ride the checked transport
  (credentialed, per-hop policy + private-network gate);
  cross-origin modules ride the script transport with an Origin
  header, no credentials, and require a CORS grant before the
  source is used. A non-JavaScript MIME type is refused.
- Fail-closed rejections, each with a diagnostic: cyclic graphs,
  dynamic `import()`, `import.meta`, bare specifiers (no import
  map support), unparseable import/export clauses. Top-level
  `await` is invalid inside the generated wrapper, so the
  engine's syntax check fails such a module closed.
- **Known semantic deviations, stated plainly:** no live bindings
  (a dependency export mutated after its evaluation is not
  re-read by importers); a missing named export binds `undefined`
  instead of raising a link error; `async` on a module element is
  not honoured (modules run in document order, like the rest of
  this architecture's post-parse pass); script-inserted module
  elements after the pass do not run. Modules are therefore
  **experimental, not full module support**, and no claim beyond
  the §70 fixture set is made.
- Not done in this slice (boxes above stay unticked): a formal
  `IJsEngine` module adapter (the runner composes the existing
  engine and bindings directly), graph-fetch concurrency,
  module-specific redirect/credentials fixtures, WPT module
  cases, navigation-replacement leak fixtures, and the Tom's
  Hardware revisit (recorded under the priority programme's P4).

## Primary references

- [HTML script element and module loading](https://html.spec.whatwg.org/multipage/scripting.html#the-script-element)
- [HTML module maps](https://html.spec.whatwg.org/multipage/webappapis.html#module-map)
- [ECMAScript modules](https://tc39.es/ecma262/multipage/ecmascript-language-scripts-and-modules.html#sec-modules)
- [Fetch Standard](https://fetch.spec.whatwg.org/)
- [WebKit JavaScriptCore module-loader source](https://github.com/WebKit/WebKit/blob/main/Source/JavaScriptCore/runtime/JSModuleLoader.h) — internal source is evidence for investigation, not a promise of a stable public API.

## Completion record — native landing (2026-12-02)

Approach selected on evidence: the custom JavaScriptCore build with
the in-build module shim (plans/javascriptcore-custom-build.md
completion record; tools/javascriptcore/README.md). The browser-side
shape:

- **Discovery**: the script runner walks each module element's graph
  by scanning fetched sources for static specifiers
  (ModuleGraphScanner — lexical, comment/string/template/regex
  aware). Every module is fetched once through the existing checked
  transport in CORS mode (same-origin credentialed, cross-origin
  via the script transport with a required grant), MIME-checked,
  and registered with the engine by resolved absolute URL.
- **Execution**: each entry is kicked as a native dynamic import
  with the page URL as referrer; the engine's loader resolves,
  links and evaluates. Cycles, live bindings, top-level await,
  import.meta and namespace objects are the engine's own semantics
  — the §70 Checks assert them, including a cyclic graph executing
  and a live binding reading 0, then 1 after the exporter's own
  increment.
- **Boundaries (explicit)**: import maps are not supported (bare
  specifiers fail with a diagnostic); a runtime dynamic import
  resolves only for targets inside the discovered graph and rejects
  otherwise (asserted in §70); the `async` attribute on module
  elements is not honoured (modules run at their document position
  in the post-parse pass, as before); an inline module's
  import.meta.url carries its `#module-N` key fragment. Missing
  exports and syntax errors reject through the engine — proven at
  spike level, not yet as Checks fixtures.
- **Removed**: ModuleTransform.cs, the __nctModules realm registry
  in DomBindings, and the transform-era §70 deviations (no live
  bindings, snapshot bindings, cycle/dynamic-import/import.meta
  rejections).
- Gates at landing: Checks §§1–79 (783 assertions), ParityChecks,
  comparison suite 24/25 (metrics-fixture residual), staircase 7/7.

## Redirect identity (2026-12-02)

Modules now key on the final response URL, per the HTML rule that a
module script's base URL is its response URL:

- Discovery registers sources under `FetchedPage.FinalUri` and
  resolves each module's dependencies against it; requested →
  final aliases are recorded per fetch and handed to the engine
  (`JavaScriptCoreEngine.SetModuleAliases`).
- The shim gained a host resolve callback
  (`NCTJSCSetModuleResolveCallback`, shim v2): resolution computes
  the request URL against the referrer, then canonicalizes through
  the alias map before the engine keys or fetches anything — the
  same request-to-response map WebCore's loader keeps. Two
  requested URLs landing on one final URL are one module instance;
  chains key at the chain's end; `import.meta.url` reports the
  final URL. The contract is written up in
  `tools/javascriptcore/README.md`.
- Checks section 80 covers it: entry and dependency redirecting to
  different directories, relative imports, import.meta (redirected
  and not), a cycle through a redirect (single evaluation, live
  binding), repeated imports and two spellings of one final URL,
  a chain, a cross-origin redirect with and without a CORS grant
  on the final response, and a dependency redirecting to a
  non-JavaScript response. 798 assertions, 0 failed at landing.
- Also in this landing: the per-script `BrowserDebugLog` line
  added in 71e9ea2 was removed from the script loop — bisected as
  the cause of a deterministic Checks section-54 failure (the log
  appends to a file synchronously under a global lock, in the
  script-execution path; with the line out, section 54's order
  holds again). The module-evaluation log line from the same
  commit stays.

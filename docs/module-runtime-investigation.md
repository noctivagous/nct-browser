# Module-capable runtime investigation

Investigation based on browser `f2fcb3c`, engine `55a9610`, local source and upstream documentation. This is a comparison and proposal, not a prototype result or a decision that an alternative has passed NCT's compatibility gates. Existing uncommitted review fixes were preserved.

## Constraint in NCT

`BrowserPageView` constructs `JavaScriptCoreEngine` directly and calls its `BindDocument` method. `DomBindings` is coupled to JavaScriptCore's C API and context-owned values, callbacks, garbage-collection protection, and scheduler. `IJsEngine` covers evaluation and scheduling but not the entire binding contract. A second engine used only for modules would have a separate realm: it cannot transparently share JavaScriptCore objects, wrapper identity, callbacks, promises or globals with classic scripts. Sharing the underlying managed document alone does not solve this.

The existing [module programme](../tasks-lists/javascript-module-scripts.md) records that the current WinCairo r2403 bundle has no C module API and ships no matching headers or import library for a C++ bridge. The current transform lacks live bindings and correct linking. A parser alone cannot supply those runtime semantics.

## Candidates

### 1. Jint: candidate for the first prototype

The [Jint 4.x module documentation](https://github.com/sebastienros/jint/blob/4.x/README.md#using-modules) describes module graphs and custom loaders; current documentation also describes async loading and a host-controlled resolution boundary. It is a managed .NET engine. The [upstream README](https://github.com/sebastienros/jint/blob/main/README.md) distinguishes the released 4.x maintenance branch from the unreleased 5 development branch; pin and inspect an actual released package rather than treating `main` as a release.

Plausible benefit: one managed runtime for both classic scripts and modules, with a host loader and no new native engine packaging. Costs and open questions: rewrite the JSC-specific DOM and host bindings, verify host objects and wrapper identity, scheduling, promises, exceptions, cancellation and performance. Do not enable general CLR reflection or default filesystem/network loaders for web pages. Upstream module support is not proof of NCT browser compatibility or full ECMAScript conformance.

### 2. QuickJS: native API candidate

The [QuickJS C API](https://bellard.org/quickjs/quickjs.html) supports evaluating scripts and modules; its [public header](https://github.com/bellard/quickjs/blob/master/quickjs.h) exposes module loader and normalization callbacks and a pending-job API. A host can therefore investigate same-context classic scripts, module loading and DOM callbacks without relying on JSC internal classes. This is a different runtime, so the DOM bindings still need porting. Windows build/distribution, ABI, garbage-collection/lifetime, loader asynchrony, event-loop behavior and real-world performance require a prototype. Its synchronous loader interface must not bypass the browser's checked transport or block the UI during network fetches.

### 3. V8 through a .NET host

[ClearScript's project](https://github.com/ClearFoundry/ClearScript) hosts V8, and its maintainers describe a document loader for module requests in [this discussion](https://github.com/ClearFoundry/ClearScript/discussions/538). A module-capable V8 host is worth evaluating for compatibility and speed. It still requires a new DOM binding implementation, native distribution and version management; host loader control, event-loop integration, licensing and supported platforms must be proven for a pinned release. Do not enable unrestricted host or document loading.

### 4. Matching JavaScriptCore bridge

Retaining the existing realm and bindings is attractive, but the existing binary alone does not establish a supported loader hook. A bridge needs a matching source/build, headers, library exports and a maintainable module-host interface. Internal C++ or private APIs carry version and ABI coupling. [WebKit's public API issue](https://bugs.webkit.org/show_bug.cgi?id=191121) illustrates the public/private API distinction, but does not prove the capabilities of every current build. Reopen this path only with a reproducible, pinned WebKit build and a demonstrated loader in the existing `JSGlobalContextRef`.

## Recommended next spike

Prototype Jint in an isolated project first, pinned to a released version; retain JavaScriptCore as the production path while evaluating. Compare QuickJS if the managed runtime fails the performance, semantic or interop gates. The prototype must:

1. Run a classic script and a cyclic two-module graph in one engine/realm against the same narrowly exposed document object; verify identity, callbacks, live bindings and mutation visibility in both directions.
2. Route resolution and each load through an NCT-owned, cancellable source provider. Demonstrate duplicate requests, missing exports, syntax/evaluation errors, top-level await, dynamic import, import.meta and teardown. A simple in-memory graph is the first step, not proof of browser HTTP semantics.
3. Exercise the existing checked transport separately for CORS, MIME, redirects, credentials and private-network policy. Do not let the engine's default loader access disk or network.
4. Compare task/microtask order, wrapper lifetime, reentrancy and navigation cancellation with the current host; measure CPU and memory on representative pages and verify build/package/license constraints.
5. Record exact runtime version, scripts, commands, results, known unsupported cases and the JSC comparison. Only then decide whether to port the full DOM boundary or pursue a pinned JavaScriptCore bridge.

No runtime replacement has been implemented or validated by this investigation.

## Follow-up: JavaScriptCore module bridge (2026-12-02)

The preferred first investigation is now a JavaScriptCore bridge, before replacing the runtime. The earlier Jint-first recommendation is superseded as an order of investigation, not as a proven technical conclusion.

### What the current source shows

- NCT creates a `JSContextGroupRef` and a `JSGlobalContextRef` using `JSGlobalContextCreateInGroup(group, NULL)` and installs the DOM on that context. A viable bridge must keep classic scripts, modules and callbacks in that same context and VM.
- In current upstream WebKit source, [`JSGlobalContextCreateInGroup`](https://github.com/WebKit/WebKit/blob/main/Source/JavaScriptCore/API/JSContextRef.cpp) creates `JSAPIGlobalObject` for a null global class. The non-Objective-C [`JSAPIGlobalObject` method table](https://github.com/WebKit/WebKit/blob/main/Source/JavaScriptCore/API/JSAPIGlobalObject.cpp) has null module loader hooks. The `jsc` shell instead supplies [module import, resolution, fetch and import-meta hooks](https://github.com/WebKit/WebKit/blob/main/Source/JavaScriptCore/jsc.cpp); the internal [JSModuleLoader](https://github.com/WebKit/WebKit/blob/main/Source/JavaScriptCore/runtime/JSModuleLoader.h) exposes loading, linking and evaluation operations. These are observations of upstream main, **not** verified facts about the exact source used to build NCT's r2403 DLL.
- The practical implication is that a wrapper invoking an exported C++ function on the current API global is not yet demonstrated to work. A likely approach is a small patch in a custom, pinned JavaScriptCore build: provide host-aware loader hooks on an API-compatible global object and export a narrow C ABI. Whether the existing C-created context can be extended, or the bridge must create an alternate API-compatible global, needs proof. Existing `JSClassRef` callbacks alone have not been shown to install the internal loader method table.
- The prior r2403 export inventory found no module C entry point, and the distributed bundle lacks matching internal headers and import libraries. No source commit or Playwright patch set corresponding to that binary has been identified in this follow-up. Do not mix a bridge built against arbitrary WebKit headers with the existing DLL.
- The local machine reports Visual Studio Community 18 installed, but `vswhere` did not find `Microsoft.VisualStudio.Component.VC.Tools.x86.x64` and `cl`, `cmake`, and `ninja` were not on PATH. This is a prerequisite observation, not a complete WebKit build-readiness audit.

### Candidate bridge and ownership

Build JSC and the bridge from the **same pinned source and compiler configuration**, ideally adding the bridge to the JSC build so internal APIs are not a cross-version DLL ABI. Export opaque handles and versioned C functions for context/loader registration, entry-module evaluation, async load completion or failure, and teardown. Exact names and signatures are not chosen until the pinned source is compiled and a same-context proof succeeds. The host would provide canonical module URLs and source through NCT's checked resource pipeline; JSC would parse, link and evaluate the graph and own module bindings and promises. Never let the bridge's example loader open arbitrary files or network connections.

Loader callbacks must return without blocking the UI or the JavaScript engine lock on network I/O. The host must keep any pending JSC promises/values alive, then marshal completion back onto the owning serialized engine execution path; invalid or stale completions after navigation must be discarded. Ownership, cancellation, exceptions, import attributes, `import.meta`, dynamic import, top-level await and job/microtask checkpoints need explicit contracts. This design is a hypothesis: upstream source alone does not prove the proposed host callback mechanism works in our current context or Windows build.

### Decisive next steps

1. Identify and pin the exact Playwright r2403 WebKit source revision, build patches, dependencies, build flags and license notices; alternatively choose and pin a reproducible WinCairo source build. Preserve the existing bundle until replacement is validated.
2. Establish Windows C++/CMake/Ninja/SDK and WebKit dependency prerequisites, storage and time costs; build an unmodified pinned JSC in an isolated workspace.
3. Prototype only a C ABI plus host loader hooks against that build. In one context, bind a host object via the existing C API, run a classic script and a cyclic two-module graph, and demonstrate identity, shared mutation and live bindings. Capture source/build hashes and commands.
4. Prove asynchronous source delivery and missing-export, syntax, dynamic-import and top-level-await failure/success behavior; then demonstrate cancellation, disposal and no completion into a replacement page. Check C ABI memory ownership and thread affinity.
5. Integrate the existing checked transport and its per-hop CORS, MIME, credentials and private-network checks, then run relevant browser and module regressions against a reference browser before selecting the bridge for production.

No custom WebKit source was built, no bridge was compiled, and no same-context module or network loader was demonstrated in this follow-up. Feasibility, maintenance cost and the exact WebKit revision remain open.

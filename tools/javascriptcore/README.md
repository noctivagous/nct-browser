# Custom JavaScriptCore build

NCT Browser runs its own JavaScriptCore build. The stock WinCairo-family
DLLs expose no module support through the plain-C API (the API global
object's module-loader slots are null), so the browser builds JavaScriptCore
from source with a small module shim patched in. Classic scripts and native
ES modules then share one context, one global object and the existing DOM
bindings, and module source reaches the engine only through the host —
never the file system.

## Pin

- WebKit main @ `e037ae114683216e720af2f82f08b27a4bd2e516`
  (2026-11-26T23:47Z, the last main commit before Playwright's WebKit
  roll 2403; the roll itself has no public source mapping, so this is the
  plan's documented fallback pin.)
- Port: `JSCOnly`. Compiler: clang-cl (WebKit's Windows CMake requires
  the clang builtins). Build type: Release. Dependencies via vcpkg
  (WebKitForWindows registry): ICU 77.1.
- Unpatched DLL: 34,803,712 bytes, SHA-256
  739D1212471BE9BA7BF00DCC8F2B887FD52522665B6BD3620B790009AC3E16AE —
  verified against the browser's full Checks gate (778 assertions) before
  the shim was applied.

## The shim

`module-shim.patch` (one file, `Source/JavaScriptCore/API/JSAPIGlobalObject.cpp`,
+200/−4, including the resolve callback):

- Fills the method table's `moduleLoaderImportModule`, `moduleLoaderResolve`,
  `moduleLoaderFetch` and `moduleLoaderCreateImportMetaProperties` slots
  (the class already declared these statics; only the ObjC build
  implemented them). `moduleLoaderEvaluate` stays null.
- Resolve: the host may register a resolve callback
  (`NCTJSCSetModuleResolveCallback`, same shape as the fetch callback);
  when it answers, its canonical key wins. Otherwise absolute URLs are
  their own key, other specifiers resolve against the referrer with
  ordinary URL rules, and with no usable referrer the specifier itself
  is the key.
- Fetch: forwards to a host-registered callback exported from the DLL as
  `NCTJSCSetModuleFetchCallback`. The callback receives the requesting
  `JSGlobalContextRef` (so the host routes per page), the resolved key
  and the referrer as UTF-16, and returns a malloc'd UTF-16 source
  string (the engine frees it) or null to fail the fetch. There is no
  file-system or network access in the engine.
- `import.meta` carries `url` (the resolved key).

## Loader contract: module identity is the final URL

Per the HTML rules, a module script's base URL is its **response URL**
— the URL after redirects (WebCore's own loader keeps the same
request-to-response map). The browser's side of the contract:

- Graph discovery fetches each module through the checked transport
  and registers its source under `FetchedPage.FinalUri`; a module's
  static dependencies resolve against that final URL.
- Every requested URL a redirect moved is recorded as an alias
  (requested → final) and handed to the engine; the resolve callback
  computes the request URL against the referrer's key and then
  canonicalizes it through the alias map, so the engine only ever
  keys, fetches and reports final URLs.
- Consequences: two requested URLs landing on one final URL are one
  module instance (evaluated once, shared by cycles and repeated
  imports); a redirect chain keys the module at the chain's final
  URL; `import.meta.url` reports the final URL. A failed fetch
  (network, MIME, CORS on the final response) records no alias and
  fails the importing module with a diagnostic, as before.

Patched DLL (module shim only): 34,813,440 bytes, SHA-256
CAB2C1604E47D3D9E054D94A1658EBF5F5CE809877621CCEC4769A1946D5AAFE.

## Workstream A: native microtask enqueue (2026-12-03)

The same patched file (`module-shim.patch` is now +356/−4, still one
file) also carries the native microtask machinery that replaced the
Promise-based `queueMicrotask`:

- `NCTJSCEnqueueMicrotask(JSGlobalContextRef, JSValueRef) -> bool`:
  validates the value is callable (false otherwise, so the host
  throws the spec TypeError) and enqueues it on the VM's own
  microtask queue as a dispatcher task (`NCTMicrotaskDispatcher`, a
  file-local `MicrotaskDispatcher` subclass). The dispatcher invokes
  the callback with `this = undefined` and zero arguments under a
  top exception scope; an exception is forwarded through the global's
  `reportUncaughtExceptionAtEventLoop` method-table entry, the same
  path internal jobs use. Termination exceptions are never cleared
  by the dispatcher (the `clearExceptionExceptTermination` pattern),
  so a termination still stops the checkpoint.
- Liveness: the shared VM queue roots queued tasks, so each context
  owns a RefCounted alive flag that enqueue captures into the
  dispatcher. `NCTJSCInvalidateMicrotaskContext(JSGlobalContextRef)`
  flips it — the host calls it when a page's bindings are disposed —
  and a task whose flag is down returns `Discard` without running.
- `NCTJSCSetUncaughtExceptionCallback(fn, host)`:
  `JSAPIGlobalObject::reportUncaughtExceptionAtEventLoop` now also
  forwards the original thrown value to the registered host
  callback, which routes it into the page's error reporting. This
  also surfaces uncaught internal-job exceptions that the base
  implementation (an empty no-op) discarded before. A re-entrancy
  guard prevents recursive reporting loops.

Patched DLL (module shim + Workstream A): 34,818,048 bytes, SHA-256
64752A1A0B8F93CBF9BF981124D643743A160C9EE47BF62EC9E1387CB8A3E5BF.
Verified by Checks section 94 (fixtures A/B/combined, ordering,
exception forwarding, GC pressure, disposal isolation).

## Workstream B: promise rejection reporting (2026-12-03)

The same patched file (still one file) also carries the rejection
reporting machinery behind `PromiseRejectionEvent` /
`unhandledrejection` / `rejectionhandled`:

- The method table's `promiseRejectionTracker` slot is overridden
  (`nctPromiseRejectionTracker`): it calls the base implementation
  FIRST — required, or the VM's about-to-be-notified list never
  populates — then forwards the operation (0 = Reject, 1 = Handle),
  the promise and its reason to the host callback registered through
  `NCTJSCSetPromiseRejectionCallback(fn, host)`.
- `NCTJSCSetUnhandledRejectionCallback(JSGlobalContextRef,
  JSValueRef) -> bool`: installs a JS function as the realm's
  `unhandledRejectionCallback`; the VM invokes it at checkpoint
  exhaustion with (promise, reason) for promises still unhandled at
  that moment. The host function only posts a notification task to
  the page scheduler — the event is never dispatched inside the
  checkpoint.
- `NCTJSCPromiseIsHandled(JSGlobalContextRef, JSValueRef) -> bool`:
  the native handled-state query the notification task rechecks
  before dispatching, so a promise handled between the checkpoint
  and the task stays silent. Page-visible Promise methods are never
  used to determine handled state.

Patched DLL (module shim + Workstreams A and B): 34,818,048 bytes,
SHA-256 55FE02DF8BF69782B795FD80C23B105859025FCEBD650D9FD31B76A57584CF41.
Verified by Checks section 95 (event interface, timing/tracking,
preventDefault, weak outstanding tracking, core-js predicate) with
fixtures A/B/C re-run under A+B by section 94.

Patched DLL (module shim + Workstreams A and B + Option E realm
contexts): 34,819,072 bytes, SHA-256
EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52. Adds
the NCTJSCCreateRealmContext export
(Source/JavaScriptCore/API/JSAPIGlobalObject.cpp, the only JSC source
change; patch in module-shim.patch): creates a realm context whose
global remains a JSAPIGlobalObject with the NCT method-table hooks
intact. Built 2026-12-04 from the same pin
(e037ae114683216e720af2f82f08b27a4bd2e516, JSCOnly/Release/clang-cl,
ICU 77.1). Export diff vs the 55FE02DF build: 5,025 -> 5,026 exports,
the only addition NCTJSCCreateRealmContext, zero removed. Current main
REQUIRES the realm export and fails loudly without it. The 55FE02DF
build is preserved at
C:\dev\jsc-build\rollback\JavaScriptCore-55FE02DF.dll. THIS is the
current certified build; stage it with
tools/javascriptcore/stage-natives.ps1.

Proven by a standalone harness (cyclic two-module graph sharing a global
with a classic script, live bindings across the cycle, `import.meta.url`,
top-level await, rejections for a missing module, a missing export
and a syntax error, and a redirect-alias entry whose `import.meta.url`
reports the final URL — all expectations met, 2026-12-02) and by
Checks section 80 in the browser suite.

## Recipe (Windows rig)

1. Fetch the pin: `git fetch --depth 1 origin e037ae114683216e720af2f82f08b27a4bd2e516`
   in a WebKit clone; check out FETCH_HEAD.
2. Apply `module-shim.patch`.
3. Toolchain: Visual Studio with the NativeDesktop workload and the
   C++ Clang component, Windows SDK 10.0.26100, Ruby on PATH (offline
   assembler generation), Git's Perl. vcpkg from the VS installation
   (`VCPKG_ROOT`), WebKit's `vcpkg.json` supplies ICU.
4. Configure with the vcpkg toolchain file, `-DPORT=JSCOnly`,
   `-DCMAKE_C_COMPILER=clang-cl -DCMAKE_CXX_COMPILER=clang-cl`,
   `-DCMAKE_BUILD_TYPE=Release`, Ninja generator, inside a vcvarsall
   x64 environment.
5. Build the `JavaScriptCore` target. Outputs land in `build/bin`:
   `JavaScriptCore.dll` plus the ICU 77 DLLs.
6. Stage the full payload with `powershell -File
   tools/javascriptcore/stage-natives.ps1` from the repo root: it takes
   these DLLs from the build output (asserted against the certified
   hash) and combines them with the 45-file dependency closure from the
   pinned Playwright WebKit r2403 bundle (each file asserted against
   `bundle-r2403-SHA256SUMS`). See `src/Nct.Browser.Core/JavaScript/
   native/README.md`.

## Rollback

The Playwright r2403 bundle described in git history runs classic scripts
identically (the Checks gate passes against either DLL) but has no module
shim export; the browser treats the missing export as "native modules
unavailable" and module scripts fail with a diagnostic.

## Stock JavaScriptCore: limited development configuration (integration, 2026-12-03)

The custom build above is the only production configuration. A stock
JavaScriptCore (the Playwright-bundle DLL: 35,557,376 bytes, SHA-256
872E54FEA25F904F594AD44CD496B2021CB93279034B3AA42E6432A77504C9B6)
remains runnable as a **limited development configuration**, with a
contract established by export-table inspection and test runs during
the slice integration (2026-12-03):

- The stock DLL exports **no** `NCTJSC*` functions at all. Absent:
  the module loader callbacks, `NCTJSCEnqueueMicrotask`,
  `NCTJSCInvalidateMicrotaskContext`, the uncaught-exception and
  promise-rejection callbacks, and `NCTJSCPromiseIsHandled`.
- What works on stock: classic scripts and the whole plain-C API —
  including `JSObjectMakeDeferredPromise`, so Workstream C's host
  promises are genuine native promises there too — plus the
  pre-shim Checks corpus (the integration branch's baseline on
  stock was 1057 Checks ok, exit 0).
- What does not work on stock, by construction: native ES modules
  (no shim), Promise rejection reporting (no tracker hook), and
  native microtask scheduling. For scheduling, the plain-C API
  offers no enqueue primitive — that absence is why the shim
  exists. The two conceivable substitutes were assessed and
  rejected during the fwcdn programme: a Promise-based path fails
  under page Promise replacement / prototype patching (fixtures
  A/B), and the managed task scheduler cannot provide microtask
  timing or FIFO against native promise jobs.
- Fallback behaviour on stock (explicit, capability-gated in
  DomBindings by the absence of every NCT export):
  `queueMicrotask` installs a WebIDL-validating Promise-based
  implementation, and MutationObserver delivery rides it (without
  it, observer delivery never runs on stock). This fallback is
  known-insufficient against page Promise modification and inherits
  none of Workstream A's acceptance; Checks sections 94–96 record
  their native expectations against the custom build only.
- A **custom** build that is missing `NCTJSCEnqueueMicrotask`
  (identified by the presence of the module-shim export) is a
  stale or partial binary: bindings install records a capability
  failure and `queueMicrotask` stays uninstalled rather than
  silently degrading to the stock fallback.

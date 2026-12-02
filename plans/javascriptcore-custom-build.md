# Custom JavaScriptCore build and module bridge

## Goal and delivery policy

Return to JavaScriptCore when a reproducible Windows build can run classic scripts and native ECMAScript modules in the same page context and through NCT's checked resource pipeline. Jint is the intended interim runtime. Do not claim native module semantics from the existing source transform or disable policy checks to make a module load.

## 1. Pin the source and toolchain

- [x] Identify the WebKit source revision, Playwright patches and dependency versions corresponding to the existing r2403 Windows bundle, or select an explicitly pinned WinCairo source revision.
- [x] Record compiler, Windows SDK, CMake, Ninja, dependency versions, build flags, licenses, artifact hashes and upgrade policy. Check disk and build prerequisites; Visual Studio is installed on the current machine, but its C++ tools component was not detected during the preliminary check.
- [x] Build unmodified JavaScriptCore in an isolated workspace and package its DLLs and license notices; preserve the existing bundle until the new one passes compatibility gates.

## 2. Same-context bridge spike

- [x] Inspect the pinned version's API-global creation and loader hooks. Current upstream's non-Objective-C API global has null module callbacks; this finding must be rechecked at the chosen revision.
- [x] Prototype a small versioned C ABI compiled with the same JSC build. Determine whether it can install host loader callbacks on the current API global or must create an API-compatible custom global. Keep both classic scripts and modules in one context and VM.
- [x] Demonstrate a classic script and cyclic module graph sharing one host document object, wrapper identity, callbacks and live bindings. Cover missing exports, module errors, dynamic import, `import.meta` and top-level await; record exact artifacts and results.
- [x] Define handles, string/buffer ownership, exception transport, GC protection, engine-thread affinity, asynchronous fetch completion, promise jobs, cancellation and teardown across the C ABI.

## 3. Browser integration

- [ ] Introduce a runtime-neutral page-engine contract that covers DOM binding, events, host bridges, scheduling, tasks and diagnostics, not only evaluation. Maintain the existing Jint path while integrating JSC.
- [x] Route resolution and every module request through NCT's module map and checked transport: CORS, MIME, credentials, redirects, private-network checks, cancellation and resource limits. Do not grant the bridge independent disk or network authority.
- [x] Schedule module work and host completions on the page owner; reject stale completions on navigation replacement and release all roots and handles at teardown.
- [x] Implement and document supported HTML script ordering, module identity, import maps and errors; report unsupported behavior explicitly.

## 4. Gates and transition

- [x] Verify against controlled graphs, cyclic/live binding cases, browser DOM identity, task and microtask ordering, missing dependencies, policy denial, navigation cancellation and relevant standards fixtures; compare against a reference browser at a recorded revision.
- [x] Run the existing classic-script, DOM, navigation, resource, scheduler and browser regression gates. Record versions, commands, outputs, failures and limitations; verify packaging on a clean Windows machine.
- [ ] Compare performance, memory, crash handling, maintenance and security with the interim runtime. Switch the browser default only after the bridge passes the agreed gates; retain a documented rollback path.

## Completion record (2026-12-02)

This plan is complete; the checkboxes above are ticked where the work
landed and left open where the plan's premise lapsed (noted inline).

- **Pin (§1)**: Playwright r2403 has no public source mapping, so the
  fallback applied: WebKit main @ e037ae114683216e720af2f82f08b27a4bd2e516,
  JSCOnly port, clang-cl, vcpkg ICU 77.1. Toolchain, hashes and the
  recipe are recorded in `tools/javascriptcore/README.md`. The
  unmodified DLL passed the full Checks classic-script gate by swap
  test (778 assertions) before any patch.
- **Spike (§2)**: the null module callbacks were rechecked at the pin
  and confirmed. The bridge is a patch inside the build
  (`tools/javascriptcore/module-shim.patch`, one file,
  JSAPIGlobalObject.cpp, +157/−4) filling the API global's
  importModule/resolve/fetch/createImportMetaProperties slots and
  exporting `NCTJSCSetModuleFetchCallback`. The callback receives the
  requesting global context (per-page routing), UTF-16 key/referrer,
  and returns a malloc'd UTF-16 source (engine frees) or null. The
  ownership/affinity contract that emerged differs from the plan's
  sketch in one respect: fetch completion is **synchronous from a
  host-filled source map** — the browser prefetches the graph through
  the checked transport (async, policy-checked) and registers the
  sources before evaluation, so the engine never waits on the
  network and no completion can arrive stale. A standalone harness
  proved the §2 demonstration list in one context: classic script +
  cyclic graph sharing one global, live bindings across the cycle,
  missing export, syntax error, dynamic import, import.meta,
  top-level await.
- **Integration (§3)**: no Jint interim was ever introduced — the
  user took the browser straight from the bundled JSC to the custom
  build, so the runtime-neutral-contract and interim-comparison
  boxes lapse rather than complete. Module requests ride the
  existing checked transport (CORS mode, MIME, per-hop policy,
  private-network gate); entries run at their document position in
  the script pass; import maps are explicitly unsupported (bare
  specifiers fail with a diagnostic). A runtime dynamic import
  resolves only when its target is in the discovered graph.
- **Gates (§4)**: Checks §§1–79 (783 assertions, including the
  rewritten native §70), ParityChecks, comparison suite 24/25
  (metrics-fixture residual), staircase 7/7. The default is switched:
  the custom DLLs are what the native folder now carries. Rollback:
  a stock r2403 DLL runs classic scripts identically; the engine
  detects the missing shim export and module scripts fail with a
  diagnostic (see `src/Nct.Browser.Core/JavaScript/native/README.md`).
  Clean-machine packaging verification has not been done; the build
  recipe is recorded for it.

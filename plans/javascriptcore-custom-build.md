# Custom JavaScriptCore build and module bridge

## Goal and delivery policy

Return to JavaScriptCore when a reproducible Windows build can run classic scripts and native ECMAScript modules in the same page context and through NCT's checked resource pipeline. Jint is the intended interim runtime. Do not claim native module semantics from the existing source transform or disable policy checks to make a module load.

## 1. Pin the source and toolchain

- [ ] Identify the WebKit source revision, Playwright patches and dependency versions corresponding to the existing r2403 Windows bundle, or select an explicitly pinned WinCairo source revision.
- [ ] Record compiler, Windows SDK, CMake, Ninja, dependency versions, build flags, licenses, artifact hashes and upgrade policy. Check disk and build prerequisites; Visual Studio is installed on the current machine, but its C++ tools component was not detected during the preliminary check.
- [ ] Build unmodified JavaScriptCore in an isolated workspace and package its DLLs and license notices; preserve the existing bundle until the new one passes compatibility gates.

## 2. Same-context bridge spike

- [ ] Inspect the pinned version's API-global creation and loader hooks. Current upstream's non-Objective-C API global has null module callbacks; this finding must be rechecked at the chosen revision.
- [ ] Prototype a small versioned C ABI compiled with the same JSC build. Determine whether it can install host loader callbacks on the current API global or must create an API-compatible custom global. Keep both classic scripts and modules in one context and VM.
- [ ] Demonstrate a classic script and cyclic module graph sharing one host document object, wrapper identity, callbacks and live bindings. Cover missing exports, module errors, dynamic import, `import.meta` and top-level await; record exact artifacts and results.
- [ ] Define handles, string/buffer ownership, exception transport, GC protection, engine-thread affinity, asynchronous fetch completion, promise jobs, cancellation and teardown across the C ABI.

## 3. Browser integration

- [ ] Introduce a runtime-neutral page-engine contract that covers DOM binding, events, host bridges, scheduling, tasks and diagnostics, not only evaluation. Maintain the existing Jint path while integrating JSC.
- [ ] Route resolution and every module request through NCT's module map and checked transport: CORS, MIME, credentials, redirects, private-network checks, cancellation and resource limits. Do not grant the bridge independent disk or network authority.
- [ ] Schedule module work and host completions on the page owner; reject stale completions on navigation replacement and release all roots and handles at teardown.
- [ ] Implement and document supported HTML script ordering, module identity, import maps and errors; report unsupported behavior explicitly.

## 4. Gates and transition

- [ ] Verify against controlled graphs, cyclic/live binding cases, browser DOM identity, task and microtask ordering, missing dependencies, policy denial, navigation cancellation and relevant standards fixtures; compare against a reference browser at a recorded revision.
- [ ] Run the existing classic-script, DOM, navigation, resource, scheduler and browser regression gates. Record versions, commands, outputs, failures and limitations; verify packaging on a clean Windows machine.
- [ ] Compare performance, memory, crash handling, maintenance and security with the interim runtime. Switch the browser default only after the bridge passes the agreed gates; retain a documented rollback path.

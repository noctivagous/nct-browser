# Stop report — importScripts build + terminate-during-import fix (Workers Remainder, surface 6)

Worktree: `candidate/workers-remainder`. Engine gitlink `52e6b15` (branch
`candidate/workers-remainder`), unchanged. Natives verified at fix time:
JavaScriptCore.dll SHA-256 `EB2ABB0F…1767DB52` (certified, carries
NCTJSCCreateRealmContext), nctlexbor.dll `8538FFA3…B1C595` — both as
pinned, no substitution. No engine changes, no native changes, no
initial-load `RunAsync` changes. Work left uncommitted on top of `8511ed8`
for the coordinator to verify.

## 1. The design's decisions as implemented (one line each)

- **Option B**: the worker thread blocks on the host fetch `Task` via
  `GetAwaiter().GetResult()` — no fetch thread, no rendezvous.
- **Delegate threading**: host `Func<Uri, CancellationToken, Task<string>>`
  (bound `FetchWorkerScriptAsync`) through both `WorkerScope` factories;
  one host function serves both globals; bridgeless ctor keeps the
  explicit-error row.
- **Import CTS**: per-scope `CancellationTokenSource`, cancelled by
  `Close()`/`Dispose()` **before** the worker gate is taken (build-session
  §4 adaptation — the literal design order deadlocks pin 4).
- **Per URL, in argument order**: resolve against the worker script URL,
  fetch via the delegate, evaluate on the worker thread via
  `JSEvaluateScript`; earlier effects stand, the failing call throws,
  later URLs never fetch.
- **Error surface** (user ruling 2026-12-09): refusals → decided
  `TypeError` with the importing URL suffixed
  (`WorkerScriptException` → `WorkerImportException` → `MakeNamedError`);
  resolution failure → `SyntaxError`; evaluation failure → the original
  thrown JS value propagates.
- **Module row**: unchanged (no realm exists; explicit error kept).

## 2. MIME-parity spec check and outcome

Checked against the living HTML Standard (§10.3.1 + "fetch a classic
worker-imported script"): reusing `FetchWorkerScriptAsync` unchanged is
SPEC-ALIGNED — the main-load JS-MIME gate is exactly the imported-script
MIME rule. The only deliberate divergence is the exception NAME
(decided `TypeError`, not the spec's `NetworkError` DOMException);
§291 pin 11 names the decision. No fork, no remainder on this question.

## 3. Checklist totals / §291 pin count

`plans/importscripts-checklist.md` §1–§4, §6 complete; §5 updated to the
final executed set; §7 coordinator note untouched. §291 executes **17
checks, all green** (multi-script order; 404 TypeError + URL; fetch-order
row; parse-error SyntaxError; message-handler round-trip; slow-reaches;
terminate-drops-realm; effects-never-appear; no-error-event; late-silent;
MIME TypeError; nested import; after-close undefined + never-fetched;
closed-leaves-no-realm; SW wiring; no-leak; one-service-realm).

## 4. Baseline and final gate counts

- Baseline (pre-build tree): Checks exit 0 — **4,045 ok / 0 CHECK FAILED**;
  ParityChecks exit 0.
- Final (after fix): Checks exit 0 — **4,062 ok / 0 CHECK FAILED**
  (4,045 + the 17 §291 checks); ParityChecks exit 0
  (`importscripts-final-status.txt`, run 2026-12-10 19:33–19:38 CST).
- First post-fix gate attempt crashed at the §81/§82 boundary
  (Program.cs:4313 `stressView.PumpScriptTasks()`, 830 ok lines,
  `InvalidOperationException: Collection was modified` in
  `BrowserDocument.Descendants` via `StartImageCollection`): the brief's
  known load-sensitive harness race. It earned its ONE fresh-process
  rerun, which went green end to end. No other failure occurred.

## 5. Fix-session diagnosis: which wait never completed

The build session's §4 adaptation works: on terminate the import CTS
fires and the fetch `Task` DOES complete (as a fault — the decided
`TypeError` wrap: `TaskCanceledException` → `WorkerScriptException` →
`WorkerImportException`). The parked `GetResult` releases. The hang is
one step later — an **ABBA deadlock between the page engine gate and
the worker gate**:

- Page thread: holds the PAGE gate (`JavaScriptCoreEngine.Evaluate`,
  `lock (gate)` ≈ `:999`) across `window.__w.terminate()` →
  `TerminateWorker` → `Close` waits for the WORKER gate (`lock
  (created.SyncRoot)`, `WorkerScope.cs:313`).
- Worker thread: holds the WORKER gate (`PumpLoop` lock across the whole
  `RunDue` drain, `:230`–`:238`) while the cancelled import throws
  `TypeError` into the worker script → `EvaluateScript` catches →
  `ReportError` → `ErrorToHost` → `FireWorkerError` →
  `engine.QueueTask` waits for the PAGE gate (`lock (gate)`, `:1048`).

Evidence (temporary `[TMP]` stderr markers, removed afterwards;
standalone §291 replica with the real view + real HTTP + gated TCP
server, reproducing the hang in ~15 s): worker thread logged
`ImportScripts WorkerImport TypeError` → `MakeNamedError done` →
`ReportError` → `FireWorkerError QueueTask` and never returned; page
thread logged `Close taking gate` and never acquired it. Minimal
`WorkerScope`-only repros showed token-aware AND wrapped-cancel
delegates release `Close` in 4–5 ms, isolating the defect to the
host-reporting hop, not the fetch/cancel path. The same cycle covers
`OnWorkerMessage` (worker `postMessage` racing terminate).

## 6. The fix (lock-ordering correction inside the decided mechanism)

`src/Nct.Browser.Rendering/BrowserPageView.cs` only (+64/−18):
worker-to-page completions (`OnWorkerMessage`, `FireWorkerError`) now go
through `PostWorkerCompletion`: `TryQueueTask` fast path when the page
gate is free (today's timing, uncontended), otherwise the report parks
in a lock-free view-level outbox (`workerCompletions`) that the page
pump re-posts. `DrainWorkerCompletions` (single drainer via atomic flag)
runs in `PumpScriptTasks` (both branches) and
`PumpScriptTasksNonBlocking`, never blocks on any gate, preserves
per-worker order (older outboxed items post before newer direct ones),
and drops completions whose page is gone. The worker thread therefore
never blocks on the page gate while holding the worker gate, so
`Close`'s gate wait is bounded by realm work and `Dispose`'s 5 s join
holds as the worst case. Late completion for a removed worker still
dispatches to a `Closed`/missing bindings state and drops, per pins 9–10.

## 7. Observed terminate settle time

Pin 7: `terminate took 1ms` (vs the 5 s join worst case). Pin 10
records `observed terminate settle: 1ms`.

## 8. Refresh

Per AGENTS.md, `tools/refresh-shortcuts.ps1` ran after the fix: Debug
verified (`browser=8511ed801e…fce14|engine=52e6b15e…1b2f76e|dirty=true`),
recorded as current Debug in
`C:\dev\nct-browser-snapshots\20261211-013022-c03e574c`; no refresh
failure. The snapshot carries the uncommitted fix. Open windows keep
their old binary; reopening the desktop icon runs the update.

## Files changed (tracked)

- `src/Nct.Browser.Rendering/BrowserPageView.cs` — the fix only.
- `plans/importscripts-checklist.md` — §5 updated to the final executed
  set (§7 untouched).
- This report — owed by the build session, covering both sessions.

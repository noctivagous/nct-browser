# Checklist — importScripts() (Workers Remainder surface 6, Checks §291)

Base: candidate/workers-remainder @ dee95dc (on candidate/service-workers @
bb1edde), engine 52e6b15 (branch candidate/workers-remainder).
Design of record: plans/importscripts-design.md (Option B with A's
cancellation discipline). The design's mechanism choices are not re-opened;
this file records the spec check it called for, the adaptations the built
shape forced, and the §291 pins.

## 1. Spec check (design open question 1: MIME parity) — DONE, no divergence

Checked 2026-12-10 against the living HTML Standard:

- §10.3.1 "Importing scripts and libraries" (workers.html): the
  `importScripts(...urls)` method runs "import scripts into worker global
  scope": module global → throw `TypeError`; each URL is encoding-parsed
  relative to the settings object, parse failure → throw `SyntaxError`
  DOMException; then per urlRecord, "fetch a classic worker-imported
  script" and run it, aborting all steps on the first throw (scripts
  before the failing one have run; later ones never fetch).
- "fetch a classic worker-imported script" (webappapis.html, dfn
  `fetch-a-classic-worker-imported-script`): request with destination
  `"script"`; then "if any of the following are true: bodyBytes is null
  or failure; response's status is not an ok status; or the result of
  extracting a MIME type from response's header list is not a JavaScript
  MIME type, then throw a `NetworkError` DOMException."

Outcome: reusing `FetchWorkerScriptAsync` unchanged is SPEC-ALIGNED, not
stricter-than-spec — the main-script JS-MIME gate is exactly the
imported-script MIME rule. No fork, no named remainder on this question.
The one deliberate divergence is the exception NAME (below): the spec's
`NetworkError` DOMException vs the commissioned `TypeError`.

## 2. Error surface — DECIDED (user ruling 2026-12-09, closes design OQ2)

- Resolution failure → `SyntaxError` (spec's parse step verbatim).
- Fetch refusals (transport refusal / non-2xx / non-JS MIME) →
  **`TypeError`** via the same `WorkerScriptException` name mapping the
  main-script load uses — the pilot-uniform choice, NOT the spec's
  `NetworkError` DOMException. This one-line flip stays findable: the
  name travels in `WorkerImportException.ErrorName` (Core) from the
  `WorkerScriptException.ErrorName` mapping (Rendering); the §291 pin
  names the decision ("...throws the decided TypeError...").
- The refusal message carries the importing URL as a suffix
  (" (importing '<absolute-uri>')."): the main-load mapping conveys the
  URL out-of-band (error-event filename); imports have no filename
  channel, so the URL joins the message. Same `ErrorName`, same failure
  description, plus the URL. §291 pin 2 asserts the URL is present.
- Evaluation failure → the original thrown JS value propagates (the
  native `ex` is assigned to the host function's `exception` out-param;
  never re-wrapped). Parse errors therefore surface as `SyntaxError`
  from JSC itself.

## 3. Design decisions as implemented (one line each)

- **Option B**: the worker thread blocks on the fetch `Task` via
  `GetAwaiter().GetResult()` — no fetch thread, no rendezvous, no
  pre-fetch, no realm suspension.
- **Delegate threading**: host-provided
  `Func<Uri, CancellationToken, Task<string>>` (implemented by
  `FetchWorkerScriptAsync` bound to the creating `PageContext`), threaded
  through both `WorkerScope` constructors; the scope stays host-agnostic.
  Same delegate wired into `CreateServiceWorker` (design OQ3: one host
  function serves both globals).
- **Import CTS**: per-scope `CancellationTokenSource`, cancelled by
  `Close()`/`Dispose()`; each `importScripts` call runs its fetches
  under a token linked with it. This releases the parked `GetResult`
  on terminate.
- **Per URL, in argument order**: resolve against the worker's script
  URL; fetch via the delegate; evaluate on the worker thread via
  `JSEvaluateScript` on `ctx` directly (sourceURL = the resolved URL).
  Fetch→evaluate strictly per URL; earlier scripts' effects stand; the
  failing call throws; later URLs never fetch.
- **Queue stall during import is spec-correct** (design §4): no pumping,
  no re-entrancy; `GetResult` parks the thread without pumping.
- **After-close**: the `CallHostFunction` closed/disposed guard returns
  `undefined` before the body runs; in-flight imports re-check
  closed/disposed after each fetch and before each evaluation.

## 4. Adaptations to the built shape (recorded, design not re-opened)

- **Core/Rendering failure carrier**: `WorkerScriptException` is
  internal to Rendering and cannot cross into Core (`WorkerScope`
  lives in Core). The boundary carrier is a new Core-side
  `WorkerImportException(ErrorName, Message)` (WorkerBridges.cs); the
  Rendering-side binding lambda maps `WorkerScriptException` →
  `WorkerImportException` preserving the name, appending the importing
  URL to the message (§2). No engine change, no new pattern.
- **CTS cancelled BEFORE the gate**: the design writes the cancel "in
  the same gate section that sets closed". Taken literally that
  deadlocks pin 4: the worker thread holds the worker gate while
  parked in `GetResult`, so `Close()` on the page thread can never
  reach a cancel issued under the same gate until the fetch completes
  on its own. Implemented instead: `Close()` cancels the import CTS
  first (lock-free), then takes the gate and sets `closed` as before.
  Same CTS, same canceller, same abandon-semantics; the parked
  `GetResult` now actually releases. A cancelled fetch always means
  teardown (import CTS only cancels on Close/Dispose; the delegate
  additionally links the page context token), so the host function
  returns `undefined` on `OperationCanceledException` without
  evaluating, whether or not `closed` is yet set.
- **Factory threading shape**: surface 4 changed construction to
  `CreateDedicatedWorker` / `CreateServiceWorker` factories. The
  delegate threads as an optional `importFetch` parameter on both
  factories into the private ctor (default null = fail-closed
  explicit Error, the old terminal row, kept for the bridgeless ctor).
  Product call sites (BrowserPageView dedicated `RunAsync`,
  ServiceWorkerRegistry `CreateRealmAsync`) pass the bound delegate.
  Initial-load `RunAsync` is otherwise untouched.
- **Module row**: unchanged. Module workers cannot be constructed
  (NotSupportedError at construction), so no module realm exists for
  the classic implementation to leak into; the checklist module row
  keeps its explicit-error shape per the brief.

## 5. §291 pins (Checks section 291, stub-transport delay via Gated server) — FINAL: all 17 checks green

1. Multi-script in-order evaluation: three libs append a/b/c plus a
   final marker; pin exact order `a,b,c,marker`; imported globals
   visible to later worker code.
2. Error in the middle: (2a) 404 variant — the call throws `TypeError`,
   script1's effect present, script3 never ran (transport never saw
   it), the caught report carries script2's URL; (2b) parse-error
   variant — throws `SyntaxError`, same ordering guarantees.
3. `importScripts` from a message handler: round-trip carries the
   imported value; ordering with a second posted message preserved.
4. `terminate()` during a slow import (Gated `/i-slow.js`, token-aware
   transport): `ActiveWorkerCount` returns to 0; the slow script's
   effects never appear; no error event fires after termination;
   teardown completes promptly (terminate took 1 ms vs the 5 s join
   worst case; no ReleaseGate needed to unblock). FIX SESSION: this
   pin hung the build (ABBA deadlock, page gate vs worker gate — the
   cancelled import's decided-TypeError report blocked in
   `FireWorkerError → QueueTask` while the page thread waited in
   `Close`; see stop-report-importscripts-build.md §5–§6). Fixed by a
   lock-ordering correction: worker→page completions post via
   `TryQueueTask` with a lock-free pump-drained outbox
   (`BrowserPageView.cs` only).
5. Transport-refusal mapping: non-JS MIME import throws the decided
   `TypeError` shape (same family as §285's `/plain-worker.js` row) —
   NAMED for the TypeError decision (see §2).
6. Nested import: an imported script calling `importScripts` evaluates
   the nested script in place, in order.
7. After-close: `importScripts` on a closed scope returns `undefined`
   (CallHostFunction closed guard, code path) and evaluates nothing
   (the gated-never URL is never fetched; no error event; clean
   terminate afterwards); the closed worker leaves no realm behind.
8. Service-worker wiring: a SW whose top-level script runs
   `importScripts` registers and intercepts with the imported binding
   (proves the OQ3 delegate wiring into `CreateServiceWorker`); no
   worker realms leak past the suite; one service realm tracked after
   the import registration.

## 6. Named remainders (not built — do not improvise)

- The spec's `NetworkError` DOMException name for refusals (deliberate
  `TypeError` per user ruling; one-line flip, see §2).
- Module-worker `importScripts` (no realm exists; explicit-error row kept).
- Initial-load per-worker cancellation (`RunAsync` still abandons to
  `context.Token`; design §6.4, pre-existing).
- `Close()` page-thread latency while a long task runs (pre-existing;
  the import CTS does not lengthen it — terminate during a parked
  import now releases promptly per pin 4).
- No import cache / no speculative pre-fetch (design §2C killed).


## 7. Coordinator verification note (2026-12-10, after the build session ended)

The build session (d66bda9d) ended exit 0 WITHOUT writing
stop-report-importscripts-build.md and with its final gate incomplete:
its final Checks run was still executing when the run ended (its log
stops mid-section 291; stderr records a background process stopped at
run end). The coordinator re-ran the final gate in the foreground with
a 780 s external cap. BOTH runs stop at the identical frontier:

- Baseline (untouched tree): Checks exit 0 (4,045 ok / 0 CHECK FAILED),
  ParityChecks exit 0 — the addendum figures reproduced exactly.
- Final: 4,051 ok / 0 CHECK FAILED, then the suite HANGS at section 291
  pin 7 — "terminate() during a slow import drops the realm (count
  back to 0; ...)" (Program.cs line 21797's Check). The preceding pin
  ("the slow import reaches the transport before termination") is the
  last line in both logs; the Checks process was still alive ~44
  minutes after its log froze and was killed by the coordinator. Pins
  1–6 of section 291 are GREEN as written (multi-script order; 404
  TypeError with the decided mapping and URL-carrying message;
  fetch-ordering; parse-error SyntaxError; message-handler round-trip;
  slow import reaches transport). Pins 8–16 (late-completion silence,
  MIME TypeError, nested import, after-close pair, SW wiring,
  leak pins) have NEVER EXECUTED.

So the terminate-during-import path — the design's central
cancellation case — deadlocks or waits unboundedly somewhere among
terminate() / Close() / the parked GetResult, despite the section-4
adaptation (CTS cancel moved before the gate). A fix session is
commissioned under the standing automatic-fix rule: diagnose which
wait never completes, fix within the design's fences, run the FULL
final gate (Checks + ParityChecks) in the foreground, and write the
stop-report the build session owed (stop-report-importscripts-build.md,
covering both sessions). If the diagnosis shows the decided mechanism
itself cannot release the parked thread, the fix session stops and
names it as a design boundary instead of improvising a new mechanism.


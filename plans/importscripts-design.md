# importScripts() bridge — design document (Workers Remainder, surface 4 of 5)

Status: DESIGN ONLY. No implementation, no Checks changes, no checklist edits.
Worktree: `candidate/workers-remainder` at browser `8961dc5`, engine gitlink `52e6b15` (branch `candidate/workers-remainder`).
Subject code is landed candidate work by another author; nothing here edits it.

Spec: WHATWG HTML, `WorkerGlobalScope.importScripts()` (checklist §10.3.1
remainder) against the run-a-worker / terminate-a-worker processing model
(§10.2.4). Step numbering below follows the living standard loosely — the
guarantees are stable, the numbers drift; re-pin numbers at implementation.

## 0. The transport threading fact (decides everything)

`FetchWorkerScriptAsync` (`BrowserPageView.cs:4330`) is the only worker-script
fetch path, and it needs **no thread in particular**:

- It awaits `FetchCheckedForContextAsync` (`BrowserPageView.cs:596`) with
  `.ConfigureAwait(false)` (`:4335`). That helper does three things: opens an
  `AsyncLocal` address gate (`PageFetcher.BeginAddressGate`, `PageFetcher.cs:124`),
  runs the synchronous per-hop policy check (`PageNetworkPolicy.Check`,
  `PageNetworkPolicy.cs:15` — lock-free, reads only `context.Token`,
  `context.Capabilities` and the two URIs, no thread affinity), and awaits
  `PageFetcher.FetchCheckedAsync` (`PageFetcher.cs:219`) — a pure
  `HttpClient`/`SocketsHttpHandler` async loop. No engine queue, no inbox,
  no UI thread, no `SynchronizationContext` anywhere on the path.
- The one page-engine-queue hop in the networking code is
  `QueueFetchCompletion` (`BrowserPageView.cs:5435`), and it belongs to
  `PageNetworkBridge.Fetch` — the page realm's async `fetch()` promise
  settlement. The worker-script path never touches it.
- Service-worker interception is bypassed structurally, not by flag:
  `FetchWorkerScriptAsync` never enters `PageNetworkBridge`, so it never
  consults a registration (`WorkerNetworkBridge`'s `SkipServiceWorkers`,
  `BrowserPageView.cs:4563`, exists for the realm's own `fetch()`, a
  different path). An `importScripts` fetch therefore cannot self-intercept.

Consequences, stated once and reused below: (a) any thread may drive
`FetchWorkerScriptAsync` to completion, including the worker thread itself —
the continuations land on the threadpool, never on the worker inbox or the
page queue; (b) the bridge must call the `Task`-returning
`FetchWorkerScriptAsync`, never the callback-style `PageNetworkBridge.Fetch`
whose completion rides the page queue (and never arrives after page teardown);
(c) the `AsyncLocal` address gate flows with the async call, so whatever
thread starts the fetch must establish the gate — `FetchWorkerScriptAsync`
already does this internally (`:4330`-`:4335`), so callers inherit it for free.
Stub transports in Checks override the `Task`-returning entries
(`PageFetcher.cs:95` documents the legacy-entry contract), so a stub delay is
also completable from any thread — the terminate-during-import test double is
safe by construction.

## 1. The realm side as built (all citations `WorkerScope.cs`)

- One dedicated thread per realm (`workerThread`, `:108`), one JSC context
  group per engine; every JSC call happens on that thread.
- The pump (`PumpLoop`, `:175`) holds the engine gate (`SyncRoot`, a
  re-entrant `Monitor` — `JavaScriptCoreEngine.cs:277`) across the whole
  `RunDue` drain (`:180`-`:184`). Script tasks, including the initial
  `EvaluateScript` (`:202`), therefore run **under the worker gate**, and a
  host function (`CallHostFunction`, `:1027`) runs synchronously inside
  `JSEvaluateScript` inside that lock.
- `importScripts` today is a two-line explicit error (`:1154`-`:1158`); it
  does not even read its arguments.
- `Close()` (`:249`): takes the worker gate, sets `closed`, `Clear()`s the
  scheduler (`JsTaskScheduler.cs:157` — total cancellation, pending work
  never runs), drains the inbox, `Signal()`s the wakeup. `Dispose()` (`:263`)
  then `Join()`s the worker thread up to 5 s. Termination is inbox-mediated
  for queued work — but a thread busy inside a running task only notices via
  the gate: `Close()` blocks until the in-flight task returns.
- If the worker thread is busy in a long sync task when `terminate()` lands,
  the page thread blocks in `Close()`'s gate acquisition until the task ends.
  Pre-existing latency shape (the §285 pins pass through it); §4 reuses it.
- Nested `JSEvaluateScript` from inside a host callback is proven in-tree:
  `MakeNamedError` (`:1304`) evaluates `new Error(...)` on `ctx` and is
  called from host-function paths (e.g. `WorkerPostMessage`, `:1139`).
  Evaluating fetched source on the worker thread inside the `importScripts`
  host function is the same pattern, with a real source URL instead of a
  constant.
- Microtasks: the worker pump passes a no-op checkpoint (`:184`), and
  service-worker `fetch()` settles by invoking resolve/reject functions
  directly from worker-thread tasks (`CompleteFetch`, `:1453`). Nothing about
  `importScripts` needs the page's microtask checkpoint.

## 2. Options

### A. Fetch thread + blocking rendezvous

The `importScripts` host function ships each URL to a fetch agent (a fresh
`Task.Run` per URL, or one shared fetcher thread), blocks the worker thread
on an event, and the agent runs `FetchWorkerScriptAsync` and posts the source
text (or the failure) back. The worker thread then evaluates synchronously
and continues to the next URL.

- Deadlock: none on today's transport. Wait graph: worker thread → rendezvous
  → fetch agent → threadpool I/O (§0: no party in the chain needs the worker
  thread, its inbox, or the worker gate). The precise killing condition, if
  the transport ever changes: this option deadlocks if and only if a fetch
  completion ever requires the worker thread itself (inbox hop) or the worker
  gate. Nothing does today.
- Termination: `Close()` sets `closed` and pulses the wakeup, but the worker
  thread is parked on the rendezvous, not the wakeup — so `Close()` must also
  cancel the rendezvous (shared `CancellationTokenSource`, cancelled under the
  same gate section as `closed = true`, or a second event waited alongside).
  The fetch is abandoned, never evaluated; late arrivals find `closed` and
  are dropped (`CompleteFetch`-style guard, `:1454`). `ActiveWorkerCount`
  still returns to 0 because `TerminateWorker` (`BrowserPageView.cs:4533`)
  `TryRemove`s the record before `Close`/`Dispose`, and `Dispose` joins the
  (now unblocked) thread.
- Error/ordering: natural — the worker thread processes URLs strictly in
  order, fetch-then-evaluate per URL; see §4 for the per-URL mapping.
- Cost: one threadpool task per URL in flight (or one long-lived fetcher
  thread + queue); N concurrent importing workers = N parked worker threads
  (already paid for) + N fetch tasks. No new permanent threads.

### B. Synchronous-over-async on the worker thread

The host function calls `fetchTask.GetAwaiter().GetResult()` directly on the
worker thread, still holding the worker gate, then evaluates and continues.

- Whether this is A in disguise: mechanically it is A with the rendezvous
  collapsed — the "fetch thread" is the pool of continuations the async fetch
  already uses. It is a *different animal* in exactly one respect: there is
  no second waiter to wake, so termination needs no extra event, only
  cancellation of the awaited task. It is alive for the same reason A is (§0:
  every await in the path is context-free; the worker thread carries no
  `SynchronizationContext`, and the path's one `ConfigureAwait(false)` plus
  the fire-and-forget shape of every other hop mean no continuation ever
  targets the blocked thread).
- Deadlock: same graph as A, minus the rendezvous node. The tripwire to pin
  in code review: if `FetchWorkerScriptAsync` (or any stub transport used
  with it) ever gains a completion hop onto the worker inbox or the page
  engine queue, B hangs and must become A. With today's code that hop does
  not exist (§0b).
- Termination: identical to A minus the event — the blocked `GetResult`
  wakes when the task cancels; the host function then sees `closed` and
  returns without evaluating. Requires the same shared CTS (see §3).
- Error/ordering/cost: identical to A, minus one thread hop per URL and with
  no rendezvous primitive to get wrong. Strictly simpler than A.

### C. Pre-fetch / speculation

Import arguments are computed at run time (`importScripts(base + name)` is
ordinary script), so construction-time prefetch covers nothing in general —
the URLs are unknowable before the running script names them. What remains:

- (C1) Re-fetch avoidance: a per-realm cache, keyed by absolute URL,
  storing *verified source text* (post-MIME, post-status) of successful
  imports within the worker's lifetime. Covers only repeats, still needs A/B
  for first imports.
- (C2) Speculative fetch of statically visible literals (scripts named by
  string literals in the main source) before evaluation. Covers a subset,
  races the semantics below, and is a parser-coupled optimisation, not a bridge.

Error-surface damage if done naively: a cached failure must reproduce the
*same* exception kind, not turn into a hit; a cached success must still be
*re-evaluated* on every call (side effects repeat; a script that throws on
its second import must throw — caching the module-style "evaluate once"
semantics would be a spec violation for classic scripts). Fetch counts are
server-observable behaviour; C1 measurably changes them, which Checks
fixtures with counting stub transports would pin — a semantic choice, not a
free optimisation. Verdict: killed as the bridge; admissible later as a
narrowly-scoped, explicitly-pinned optimisation. It cannot satisfy the
§10.3.1 guarantees on its own.

### D. Realm suspension / cooperative yield

Dead: one paragraph, as commissioned. The engine binding exposes exactly one
evaluation primitive — synchronous `JSEvaluateScript` via
`JavaScriptCoreEngine.Evaluate` (`JavaScriptCoreEngine.cs:995`, gate-held).
The JavaScriptCore C API has no suspend/resume, no resumable evaluation, and
the custom shim adds only module-fetch plumbing and realm construction
(`JavaScriptCoreEngine.cs:30`-`:74`) — no yield export exists, and the
service-workers port already established the pattern that async realm work
completes via inbox tasks, never by suspending script. There is nothing to
suspend with. Any future suspension would need engine (native-shim) work,
which the engine fence puts out of scope — recorded here as the reason, not
a proposal.

## 3. Recommendation: B with A's cancellation discipline

Adopt **B** (block the worker thread on the fetch `Task`), plus three
structural pieces that are the same work A would need:

1. **A fetch capability enters `WorkerScope` at construction.** Dedicated
   realms are built with `network: null` (`WorkerScope.cs:85`) and have no
   way to reach the transport. Add a host-provided
   `Func<Uri, CancellationToken, Task<string>>` (implemented by
   `FetchWorkerScriptAsync` bound to the creating `PageContext`), threaded
   through both constructors. The scope stays host-agnostic; Checks inject
   a stub delegate (this is also what makes the slow-fetch fixture a
   stub-transport delay, never a product-code sleep). Service-worker realms
   use the same delegate shape — their `IPageNetworkBridge` (`StartFetch`,
   `:1362`) serves the async `fetch()` surface and is the wrong tool for a
   synchronous bridge (§0b).
2. **A per-scope import CTS, cancelled by `Close()`/`Dispose()`.** Each
   `importScripts` call links `context.Token` with the scope's import CTS;
   `Close()` cancels it in the same gate section that sets `closed`. This is
   what unblocks the parked `GetResult` (the task transitions to cancelled)
   and what abandons the fetch. Without this piece B hangs exactly the way
   an event-less A would — the CTS *is* the rendezvous release.
3. **Evaluation on the worker thread, per URL, with the original error
   object.** For each URL in order: resolve against `scriptUrl`; resolution
   failure → `SyntaxError`; fetch via the delegate; transport/MIME/status
   refusal → the same `TypeError`-family mapping the main load uses
   (`WorkerScriptException`, `BrowserPageView.cs:4321` — see open question
   2); evaluation failure → propagate the thrown JS value itself by calling
   `JSEvaluateScript` on `ctx` directly (the scope already P/Invokes it,
   `:1877`) and assigning the native `ex` to the host function's `exception`
   out-param, not a re-wrapped message. Scripts before the failing one have
   run; the failing call throws; later scripts never fetch.

Why B over A: identical wait graphs and identical termination story, minus a
thread hop and a rendezvous primitive. The only scenario favouring A is a
future transport with a worker-inbox completion hop — the §2 tripwire names
exactly when to switch.

## 4. Per-axis analysis of the recommendation

- **Deadlock shape.** Worker thread (holds worker gate) → blocked
  `GetResult` → threadpool continuations → done. No cycle: nothing in §0's
  path acquires the worker gate, the inbox, or the page queue. Blocking while
  holding a re-entrant `Monitor` is safe here because the only other taker is
  `Close()`, which wants exactly the state (cancelled, closed) the block
  resolves into.
- **Termination mid-fetch.** `terminate()` → `TerminateWorker` removes the
  record (count drops immediately — the §285 "count back to 0" pin,
  `Program.cs:20806`, is a removal pin, not a join pin) → `Close()` cancels
  the import CTS under the gate → the fetch task cancels → `GetResult`
  throws `OperationCanceledException` → the host function sees `closed` and
  returns `undefined` without evaluating → `PumpLoop` sees `closed` and
  exits → `Teardown` releases the realm → `Dispose`'s join succeeds. The
  fetch is cancelled if the transport honours the token (real one does via
  `context.Token`; the stub must too — a Checks-double contract, §5). Late
  completions are guarded by `closed` checks before any evaluation.
  Residual risk: a transport that ignores cancellation keeps the worker
  thread parked until the 5 s join (`:268`) gives up; the thread then leaks
  until the fetch settles. Real transport honours tokens; record the 5 s
  bound as the worst case, not a guarantee.
- **Error surface.** Per URL, in order: (i) unresolvable URL → `SyntaxError`
  (spec's parse step); (ii) network error / non-2xx / non-JS MIME →
  `TypeError`-family via the `WorkerScriptException` mapping, uniform with
  the main-script load (`:4341`-`:4344`); (iii) evaluation throw → the
  original thrown value propagates (the call throws; the realm's `error`
  event path is for uncaught task errors, not for a throwing expression —
  `importScripts` *is* the expression). Earlier scripts' effects stand; later
  URLs are never fetched. Matches the spec's "scripts before the failing one
  have run; the call throws".
- **Ordering.** One call, many URLs: strict sequential fetch→evaluate per
  URL on the worker thread — no interleaving is possible, so evaluation
  order equals argument order. `importScripts` from a message handler: the
  handler is itself a task under the same gate; the synchronous bridge works
  identically there. Nested `importScripts` (an imported script importing):
  plain re-entrant host-function recursion on the same thread/stack —
  supported, bounded only by stack depth like any deep call chain.
- **Task-queue occupancy.** The queue stalls for the whole import — and that
  is spec-correct, not a hazard. A dedicated worker's event loop runs one
  task at a time; `importScripts` is synchronous script within the current
  task ("run a classic script" is atomic with respect to the event loop), so
  the next message *must not* be delivered until the import completes. No
  pumping, no re-entrancy of the queue, no `Signal()` processing while
  blocked: `GetResult` parks the thread, it does not pump.
- **Cost shape.** Zero new permanent threads; one in-flight `Task` per
  importing worker. N workers importing at once = N concurrent checked
  fetches — the same load class as N concurrent subresource fetches, under
  the transport's own connection limits. No per-import gate is proposed (the
  stylesheet 4-slot gate, `BrowserPageView.cs:1527`, does not apply here);
  if import storms ever matter, that is a transport-level cap, not bridge
  state.

## 5. Checks shape (a section of this document — not Program.cs)

New section adjacent to §285, stub-transport only (real HTTP only where
§285 already uses `MiniHttpServer`; the slow-fetch pin must use a
stub-transport delay so the test controls time):

1. **Multi-script in-order evaluation.** Fixture: three scripts appending
   `['a']`, `['b']`, `['c']` to a worker-global array plus a final marker;
   page script calls `importScripts(u1, u2, u3)` in the main evaluation, then
   posts the array back. Pin: exact order `a,b,c,marker`.
2. **Error in the middle script.** Fixture: script2 served 404 (variant: a
   parse error). Pin: the `importScripts` call throws (page observes the
   worker's error report carrying script2's URL), script1's effect is
   present, script3 never ran (its marker absent).
3. **`importScripts` from a message handler.** Fixture: `onmessage` calls
   `importScripts` then posts the imported binding's value back. Pin:
   round-trip carries the imported value; ordering with a second posted
   message preserved.
4. **`terminate()` during a slow import.** Fixture: stub transport delays
   script N's bytes past the terminate signal (delay honours the passed
   token). Pin: `ActiveWorkerCount` returns to 0 (the §285 removal pin plus
   a join-settle wait), the slow script's effects never appear, and no error
   event fires after termination (the §285 "queued tasks never run
   afterwards" rule extended to in-flight imports).
5. **Transport-refusal mapping.** Fixture: non-JS MIME import. Pin: the call
   throws the same `TypeError`-family shape as the main-script MIME pin
   (§285's `/plain-worker.js` row), not a hang and not a silent skip.

## 6. Open questions

1. **MIME parity for imported scripts** (Kavi's, then the user's if it
   changes visible behaviour): the design reuses `FetchWorkerScriptAsync`
   unchanged, so imports get the main-script JS-MIME rule. If the living
   standard's "fetch a classic worker-imported script" turns out *not* to
   MIME-check, this is stricter than spec — one step-number check at
   implementation time settles it.
2. **Exception name for refusals** (user's): the pilot maps worker load
   failures to `TypeError` (`WorkerScriptException`). The design extends that
   mapping to imports for uniformity. If the user wants the spec's
   `NetworkError` `DOMException` instead, that is a one-line mapping change
   with a Checks-pin rename — no mechanism impact.
3. **Service-worker global**: the same `ImportScripts` host function serves
   both globals (the gap text is identical in both checklists). No separate
   design needed; noted so the implementer wires the delegate into
   `CreateServiceWorker` too.
4. **Per-worker cancellation for the *initial* load** (Kavi's):
   `WorkerHostBridge.RunAsync` (`BrowserPageView.cs:4451`) has no per-worker
   CTS — terminate-during-load abandons the fetch to `context.Token` and
   discards the late result. Correct but wasteful; the import CTS of §3
   could unify with it later. Out of scope here; named so it is not lost.

## 7. Base-stack observations (nothing edited)

- `WorkerHostBridge.RunAsync` has no per-worker cancellation (§6.4).
- `Close()` blocks the calling (page) thread on the worker gate while a
  long task runs — pre-existing termination latency the §285 pins tolerate.
  The import bridge must not lengthen it: the §3 CTS guarantees the parked
  worker thread releases the gate on terminate.
- `ImportScripts` (`WorkerScope.cs:1154`) ignores its arguments entirely;
  the implementer replaces the body, keeping the explicit-error shape for
  the module-workers row (out of scope here).

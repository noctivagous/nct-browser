# Page work inventory — how scheduling and ownership work today

Section 1 of the page work scheduler task list
(`tasks-lists/page-work-scheduler.md`): a factual record of the
mechanisms the scheduler scaffolding must compose with, taken
from the code at browser `e271a1b` / engine `cc402c3`
(2026-12-02). Where a fact rests on code inspection rather than a
measurement on the rig, it says so.

## The JavaScript scheduler (per engine, per page)

- `JsTaskScheduler` (Core) holds one FIFO task queue and one
  timer table per `JavaScriptCoreEngine`. Posted tasks run in
  order; timers are promoted into the queue in due-time order
  when pumped; an interval timer re-arms from its previous due
  time (clamped to now). A throwing task is recorded in `Errors`
  and never stops the pump. `Clear()` drops everything — disposal
  is total cancellation.
- Time is a monotonic `TimeProvider` clock (injectable; Checks
  drive a fake clock deterministically).
- `JavaScriptCoreEngine.QueueTask` / `RunTasks(maxTasks = 32)`
  wrap the scheduler under the engine's call lock — the same lock
  that serializes `Evaluate`, so script state is only ever touched
  from one flow at a time. The microtask checkpoint is
  structural: JavaScriptCore drains its promise-job queue
  whenever the JS stack empties (verified empirically against the
  WinCairo build), so `RunMicrotaskCheckpointCore` has nothing to
  drain.
- **Pumping:** the shell pumps. `MainPage.OnAppearing` starts a
  MAUI dispatcher timer (100 ms) that calls
  `view.PumpScriptTasks()` (default max 64 tasks) on the **UI
  thread** and invalidates the surface when any task ran. Checks
  call the same pump directly on the test thread. Nothing else
  pumps the queue; when the shell is not up, script tasks wait.
- The fetch completion path re-enters through this queue:
  `BrowserPageView` delivers fetch results to script via
  `JsEngine.QueueTask` (guarded by `IsDisposed`), preserving
  script ordering for promise resolution.

## The navigation pipeline and publication

- `BrowserPageView.NavigateCoreAsync` runs the stages fetch →
  parse → styles → publish → scripts on the navigation's async
  flow (thread-pool continuations; no synchronization context is
  captured by the core library). Stage boundaries are timed in
  the debug log (`Stage(context, name)` readings from the
  context's stopwatch).
- Publication happens at document + styles (progressive
  presentation): `Publish` installs the context as current,
  disposes the replaced one, and raises `PagePublished`. A
  context publishes only while its generation is the latest
  started; a failed pre-publication navigation leaves the
  previous page displayed.
- Cancellation is one `CancellationTokenSource` per context
  (`PageContext.Cancellation`), cancelled when the context is
  replaced or disposed. Every stage observes the token and
  re-checks the generation before writing.

## Resource work (stylesheets and images)

- **Stylesheets:** collected concurrently with a per-collection
  `SemaphoreSlim(4)`; each sheet lands in its own slot and the
  slots are applied strictly in document order, so cascade order
  never depends on completion order (Checks §29 proves the
  reversed-completion case).
- **Images:** targets are snapshotted on the caller's thread,
  then a pass runs on `Task.Run` (thread pool). Passes are
  serialized per context by `ImageGate` (a 1-count semaphore);
  the pipeline never awaits a pass — `ImagesTask` is observable
  for diagnostics and tests. Within a pass, fetches are bounded
  by a fresh `SemaphoreSlim(4)` and shared per absolute URI (a
  duplicated URL fetches once per pass); each element decodes
  its own copy.
- **Decode** is `SKImage.FromEncodedData` inside the accept
  continuation — it runs on thread-pool continuations and is
  **not separately bounded**: its concurrency is whatever the
  fetch completions produce. This is the one CPU stage the
  progressive-presentation baseline identified inside the old
  publication path.
- **Acceptance** is serialized under the context's
  `ResourceGate`: a result lands only if the token is not
  cancelled, the context is not disposed, and the node has no
  image yet; acceptance bumps `ImageRevision` and raises
  `ContentChanged` only when the context is current. A rejected
  image is disposed on the spot.
- All fetches (document, stylesheets, images, submissions,
  script `fetch()`) go through `PageFetcher.FetchCheckedAsync`
  with `PageNetworkPolicy.Check` per request and per redirect
  hop; the scheduler work must not bypass this (see the
  contracts doc).

## Snapshot identity and stale-result checks

- A layout snapshot is identified by generation + document
  version + `StyleRevision` + `ImageRevision` + interaction
  state + viewport. `Relayout` recomputes when any term moved;
  its cache check and revision recheck happen under a lock so
  an in-flight arrival produces a *new* snapshot and leaves the
  previously published one coherent (Checks §30, §32).
- Paint, hit testing, the control snapshot and page selection
  all read the published context's current snapshot — one
  identity for every consumer.
- Script-visible geometry queries force a relayout of the
  current snapshot rather than answering from a stale one.

## Tracing and diagnostics

- Each context owns a `PipelineTrace`: a bounded span tree
  (500 nodes, drops counted) with Running/Completed/Failed/
  Cancelled states, fed by the fetch/parse/style/image/decode
  stages. `PageContext.Cancel()` marks running spans cancelled.
- The Activity drawer (shell) refreshes from the traces on a
  500 ms dispatcher timer while visible. The debug server exposes
  the same state read-only. Trace details carry names and
  timings, not page text or secrets.

## Limits: per operation, per page, process-wide

| Limit | Scope | Value today |
| --- | --- | --- |
| Script tasks per pump | per engine (page) | 32 (`RunTasks` default); shell pump passes 64 |
| Script task queue / timer table | per page | **unbounded** |
| Stylesheet fetch concurrency | per collection | 4 |
| Image fetch concurrency | per pass (per page) | 4 |
| Image passes | per page | 1 at a time |
| Image decode concurrency | — | **unbounded** (continuation-driven) |
| Trace nodes | per page | 500 (drops counted) |
| Debug server connections | process | unbounded per-connection tasks |

There is **no process-wide resource budget**: two pages' worth
of contexts (the displayed page plus a building or unwinding
one) can each run their own 4-wide fetch gates at once, and a
replaced context's pass runs until its token stops it. When
several pages compete — today that means successive navigations
and the shell's other work (debug server, Chrome reference
harness) — the contention is implicit: thread pool, network and
the UI thread's pump/layout/paint are shared with no accounting.
No measured need for a process-wide budget has been recorded;
the contracts doc keeps the scheduler's shared limits
configurable rather than inventing a number.

## What the new boundary must compose with (and must not do)

- The JS queue keeps script ordering and microtask
  responsibilities; the browser scheduler never reorders,
  duplicates or bypasses script tasks. Script work is
  page-owner work, full stop.
- Stylesheet application order, fetch policy checks and
  acceptance-under-gate are existing contracts, not scheduler
  decisions.
- The scheduler's place is the resource-work layer: async I/O
  and isolated CPU work (decode) whose inputs can be snapshotted
  and whose results return to the page owner for validation —
  exactly the shape the image path already has, with its bounds
  currently hand-rolled per pass.
- Not yet implemented anywhere: priorities, cross-page budgets,
  queue bounds/backpressure for resource work, reprioritization
  on demand (scroll/anchor), and any moving of live DOM, style
  or layout off the owner. The contracts doc
  (`docs/page-work-contracts.md`) defines the scaffolding for
  the first of these without claiming the rest.

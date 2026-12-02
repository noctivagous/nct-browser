# Page work contracts — the scheduler boundary

Section 2 of the page work scheduler task list
(`tasks-lists/page-work-scheduler.md`). This defines the
contracts the minimal scheduler in section 3 implements, against
the mechanisms recorded in `docs/page-work-inventory.md`. The
scheduler is browser-local scaffolding: it knows nothing about
CSS, DOM, cascade order or script semantics. Those decisions
stay in the page work model and the components, exactly as the
task list requires.

## The four layers

```text
Page work model      decides what work exists, its urgency, its
                     dependencies, and whether a result is still
                     valid. Browser semantics live here.
        ↓ requests
Bounded scheduler    queues eligible work, enforces budgets,
                     orders by urgency with aging, propagates
                     cancellation and dependency failure, reports
                     state. No browser semantics.
        ↓ dispatch
Executors            run work: asynchronous I/O and isolated CPU
                     work on executor threads; page-owner work
                     through the owner's dispatcher.
        ↓ results
Page owner           the serialized owner of one page context.
                     Revalidates (generation + revisions) and
                     applies or discards every result.
```

The page owner today is the flow that owns a `PageContext`'s
mutable state — navigation's async flow for building, the
shell's UI thread for interaction, layout and paint. The owner
and the UI thread coincide in the current shell but are distinct
roles: owner work is dispatched through an explicit dispatcher
(`Action<Action>`), never assumed to be "the UI thread" by the
scheduler.

## The work item

A work item carries:

- **Identity** — a scheduler-issued id and a caller-chosen name
  (names are for tracing; they carry no semantics and no page
  text beyond what the caller already logs today).
- **Page tag** — an opaque page key (the owning context, by
  reference) plus its navigation generation as an integer. The
  scheduler uses the key only to account per-page budgets; the
  generation only for tracing and grouping. Validity decisions
  are the owner's, never the scheduler's.
- **Urgency** — `Background`, `Normal`, `Urgent`. Urgency orders
  eligible work; it never skips required work and never
  preempts running work.
- **Dependencies** — handles of items that must complete first,
  or none. "Unknown dependencies" is expressed by not using the
  scheduler for that ordering at all (the component serializes
  the work itself, as stylesheet application does today); the
  scheduler never guesses dependencies.
- **Execution requirement** — `AsyncIo`, `IsolatedCpu`, or
  `PageOwner`. The scheduler dispatches each class to its
  executor; page-owner work goes through the owner's dispatcher
  so UI-affine and DOM-touching work stays serialized with the
  owner.
- **The work itself** — a `Func<CancellationToken, Task>` (or a
  result-returning variant). The token is the item's own,
  linked from the caller's token (typically the page context's)
  and the scheduler's shutdown.
- **Lifecycle** — `Queued → Running → Completed | Failed |
  Cancelled`. A handle exposes the state and a completion task;
  state transitions are the scheduler's to make.

A dependency that fails or is cancelled **cancels its
dependents** (they never run; their state settles `Cancelled`
with the dependency named in the trace). Components that need a
different failure policy model it with their own items rather
than asking the scheduler for one.

## Budgets, eligibility, fairness

Initial policy — deliberately simple, matching the bounds the
code already uses where they exist, and measurable through the
trace:

| Budget | Initial value | Basis |
| --- | --- | --- |
| Concurrent I/O per page | 4 | today's per-pass fetch semaphore |
| Concurrent I/O total | 8 | two pages' worth (displayed + building) |
| Concurrent CPU per page | 2 | new bound (decode was unbounded) |
| Concurrent CPU total | 4 | new bound |
| Queued per page | 64 | backpressure bound, new |
| Queued total | 256 | backpressure bound, new |

- An item is **eligible** when it is queued, all its
  dependencies completed, and dispatching it would not exceed
  its class budget (per-page or total). Ineligible items wait;
  the scheduler settles (no polling) — a completion, a
  cancellation or a new enqueue re-evaluates eligibility.
- **Ordering** among eligible items: higher urgency first, FIFO
  within an urgency. **Aging:** each full minute an item waits
  raises its effective urgency one step (capped at `Urgent`),
  so background work cannot starve behind a stream of normal
  work. Aging uses an injectable clock so tests are
  deterministic.
- **Backpressure:** enqueueing beyond a queue bound does not
  block the caller; the item is rejected (its handle settles
  `Cancelled` with a "queue full" trace event). Rejection is a
  **safety valve, not a flow-control mechanism**: a producer
  that enqueues a batch must pace itself with incremental
  admission (admit more as earlier items settle), so the bound
  never decides how much of a page gets processed. The image
  pass does this — a fetch window sized off the queue bound,
  and the same discipline for its decodes. (Lifecycle review,
  2026-12-02: the original enqueue-the-whole-pass behavior made
  the queue bound a page-size limit and lost images past it.)
- **Scope of the totals:** the per-page limits live in each
  scheduler; the TOTAL limits are properties of the process
  and live in a shared `WorkBudgetCoordinator` — one instance
  for all views (a static default; tests inject their own).
  A scheduler acquires a coordinator slot at dispatch and
  releases it at settle; a release re-pumps every scheduler.
  (Also from the lifecycle review: per-view "totals" let N
  views each consume the full limit. Checks §46 proves the
  process-wide claim with three views; §44's two contexts in
  one view never could.)
- Budgets are constructor parameters, not constants: section 5
  measures before anyone argues for different numbers.

## Cancellation, errors, shutdown

- **Before dispatch:** a cancelled item is removed from the
  queue; its delegate never runs; state `Cancelled`.
- **While queued:** the same — cancellation is checked at
  dispatch, not enqueue.
- **While running:** the item's token is signalled. Cancellation
  is cooperative — the scheduler cannot stop an in-flight
  operation, and says so: the item settles `Cancelled` when its
  run task ends if cancellation was requested before the result
  was accepted, even if the delegate returned successfully (a
  late success from cancelled work is a result the owner would
  discard anyway). A delegate that throws
  `OperationCanceledException` settles `Cancelled`.
- **After completion:** cancellation is a no-op; the settled
  state stands.
- **Errors:** a delegate that throws anything else settles
  `Failed` with the exception on the handle; the scheduler
  itself never throws for a work item's failure, and one item's
  failure affects only its dependents.
- **Ownership of results:** the delegate's result belongs to the
  caller via the handle's completion task. The scheduler holds
  no result after settling. A result that was produced but is
  NOT delivered — the item settled `Cancelled` because a
  cancellation landed after the delegate's last token check —
  goes to the request's `DiscardResult`, invoked exactly once
  before the handle's completion is observable, so a payload
  holding native resources (a decoded `SKImage`) always has an
  owner. A delivered result is never discarded. (Lifecycle
  review: the original wording assigned disposal to "the
  owner", but the cancelled path gave the owner no way to
  receive the payload — it was dropped, and a native image
  leaked.)
- **Registration discipline:** enqueueing registers the
  caller-token callback BEFORE the item can enter the queue and
  re-checks settled state under the same lock — a cancellation
  landing in that window settles the item inline and it is
  never queued or run. Cancellation registrations and per-item
  token sources are disposed OFF the scheduler's lock (deferred
  drain): `CancellationTokenRegistration.Dispose` waits for an
  in-flight callback, and the callback waits for the lock, so
  disposing under the lock can deadlock against a concurrent
  cancel (the concrete case is a dependency cascade).
- **Shutdown:** disposing the scheduler cancels every queued
  item, signals every running item, and rejects new enqueues
  (`ObjectDisposedException`). Nothing runs after teardown: an
  executor callback that arrives late finds its item settled
  and does nothing.

## Validation before acceptance

The scheduler returns results; it does not apply them. The
owner validates **immediately before applying**, with the
checks that already exist: the page token not cancelled, the
context not disposed, the generation still the one the work was
tagged with, and the relevant input revisions (document
version, style/image revisions) still the ones the work read —
or, where the work is inherently "latest wins" (an image for a
node), the accept-under-gate duplicate check. Paint, hit
testing, controls and accessibility-facing geometry continue to
read only the owner's published snapshot; a scheduler result
becomes visible only by changing owner state that feeds the
next snapshot, never by mutating a published one.

Live DOM and JavaScript state are never read or mutated by
executor work. Worker inputs are snapshots taken on the owner
(the image path already snapshots its targets before dispatch);
anything that cannot be snapshotted is page-owner work by
definition. The JS task queue is untouched by all of this: it
keeps script ordering and microtask responsibilities, and the
scheduler has no path into it.

## Instrumentation

Every transition emits an event to an injected trace sink:
queued, started, completed, failed, cancelled (with the reason:
caller, dependency, queue-full, shutdown), plus a periodic-free
snapshot (queued/running counts by class) the Activity drawer
can read on its existing refresh timer. Retention is the sink's
existing bound (the pipeline trace caps at 500 nodes and counts
drops). Events carry names, generations and timings — no page
text, no URLs beyond what existing traces already record.

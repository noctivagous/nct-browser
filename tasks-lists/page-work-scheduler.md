> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 21 / PARTIAL 2 / OPEN 0 / SUPERSEDED 1 / UNVERIFIED 0 (of 24 entries).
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

# Page work model and scheduler: scaffolding tasks

Build the concurrency-aware scaffolding for the [page work model](../plans/page-work-model.md), coordinated with the broader [page work model task list](page-work-model.md). Also read [page profiling and scheduling](../plans/page-profiling-and-scheduling.md) and [progressive presentation and ownership](../plans/progressive-presentation-and-ownership.md). Inspect current code, repository instructions, tests and working-tree state before changing anything; preserve unrelated changes.

```text
Page work model
  identifies work, dependencies, urgency, and validity
                    ↓
Browser work scheduler
  queues eligible work and controls shared resource budgets
                    ↓
Executors / existing components
  async I/O · background CPU work · page-owner work
                    ↓
Page owner
  validates results and publishes coherent state
```

This is a target boundary, not a claim that the layers exist today. Build on `PageContext`, existing resource collection, navigation cancellation, snapshot revisions, Activity tracing, and the existing JavaScript scheduler. Preserve the guideline-based layout kernel. Keep the first implementation local to the browser; don't build a general-purpose platform package or replace existing working code wholesale.

## 1. Inventory ownership and scheduling

- [x] Record how the current JS task/timer scheduler, microtask checkpoints, task pumping, `Task.Run`, resource semaphores, image decoding, navigation cancellation and publication operate. Confirm actual thread affinity on the target host.
- [x] Map current page lifetime, input revisions, stale-result checks and disposal for document, image and stylesheet work. Distinguish the page owner from the UI thread even if they coincide today.
- [x] Identify limits that are per operation, per page or process-wide, and document the behavior when several pages compete. Record measured needs rather than inventing performance requirements.
- [x] Explain how the new boundary composes with existing mechanisms and which contracts are not yet implemented. The JS task queue retains its script ordering and microtask responsibilities; the browser scheduler must not bypass them.

## 2. Define concurrency-aware contracts

- [x] Define a work item and lifecycle that represent identity, page generation, urgency, dependencies or explicit unknown dependencies, execution requirement, cancellation and completion/failure. Keep browser semantic decisions in the page work model and components rather than encoding CSS or DOM rules in the generic scheduler.
- [x] Define the boundaries among the page work model, bounded scheduler, executors and serialized page owner. Document how UI-affine operations are dispatched and how completion is returned to the owner.
- [x] Define resource budgets, including per-page and shared limits, eligibility, bounded queues/backpressure, reprioritization, fairness and starvation prevention. Initial policy and limits should be simple and measurable, not based on assumed page categories.
- [x] Specify cancellation before dispatch, while queued, while running and after completion; cooperative cancellation does not guarantee an in-flight operation has stopped. Define error propagation, ownership/disposal of results and shutdown behavior.
- [x] Specify generation and input-revision validation immediately before accepting results. Paint, hit testing, controls and accessibility-facing geometry must use a coherent snapshot. Live DOM and JavaScript state must not be concurrently read or mutated by workers without a proven safe contract.

## 3. Implement a minimal bounded scheduler

- [x] Implement a small injectable browser-local scheduler/executor contract that can run eligible asynchronous I/O, isolated CPU work and page-owner-dispatched work without a dedicated thread per network request. UI-affine work must use the host dispatcher.
- [x] Provide an initial straightforward policy and a deterministic test implementation or controllable executor. Define how dependencies are satisfied or fail, and ensure the scheduler can settle without polling.
- [x] Test shared and per-page concurrency limits across multiple page contexts, queue bounds, priority behavior, fairness, errors, cancellation at each stage, shutdown and no work after teardown. Test race conditions deterministically with gates, not timing sleeps.
- [x] Instrument queue, running, completion, failure and cancellation states in the existing Activity trace. Bound retained diagnostics and avoid storing secrets or page text unnecessarily.

## 4. Integrate one existing path

- [x] Inspect the existing image fetch/decode and acceptance paths and select the smallest portion suitable as a pilot. Preserve deduplication, bounded concurrency, progressive publication, network policy, resource ordering where applicable and current disposal behavior.
- [x] Route the selected work through the scheduler rather than adding a second image implementation. Provide immutable or isolated worker inputs and return results to the page owner; recheck generation and revisions before accepting them.
- [x] Test delayed images, reversed completion, cancellation before and during execution, failure, navigation replacement, disposal and stale decoded-result cleanup. Verify shared limits when multiple pages compete.
- [x] Verify that paint, hit testing and snapshot identity remain coherent and that the existing gated-image and relayout-race regressions pass. Do not move live DOM, JavaScript, style or layout to workers until a separate safe ownership contract and tests justify it.

## 5. Observe and evaluate

- [x] Start with the page work model's observe-only milestone. Add a single switchable priority experiment only after correctness and baseline measurements exist; no speculative work may change required behavior.
- [x] Compare the existing path and pilot with identical fixtures and rig conditions: first paint, interaction latency, total completion, CPU, memory, concurrency, queue wait, fairness and correctness. Record negative or inconclusive outcomes as well as improvements.
- [ ] Exercise long-text, image-heavy, script-populated and growing-document fixtures, including viewport changes, anchor or geometry demands, and navigation replacement. Use full recalculation as the fallback and correctness reference where relevant.

## 6. Completion and handoff

- [x] Run relevant browser and engine checks, deterministic scheduler tests, progressive-presentation and navigation regressions, and supported Windows rig comparisons. Record exact commands, revisions, results and unavailable checks.
- [x] Update the page work model and architecture documentation to describe the actual ownership, scheduling, limits, instrumentation and remaining gaps. Distinguish scaffolding from proven performance improvements and avoid claims of full event-loop conformance.
- [x] Recommend the next measured integration. Do not introduce full parallel layout, persistent cross-navigation caching, streaming HTML or a general-purpose `Nct.Platform` scheduler without a separately justified task.

## Note from the responsiveness programme (2026-12-02)

- No scheduler behavior changed. The one work item that moved was @font-face collection: out of the blocking styles stage into a background, context-owned task (see the page-work-model note). Image collection still runs through the scheduler as before; data: URL images now decode locally inside collection with a payload cap.
- The priority experiment (NCT_WORK_SCHEDULER_PRIORITY=1) remains not retained (P5 bench verdict stands).

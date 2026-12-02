# Page work scheduler — evaluation (section 5)

**Late image discovery follow-up:** lifecycle handlers and page task checkpoints now schedule an image pass when the document version changes. A deterministic non-JavaScript check verifies insertion after publication and a gated image arrival. This is a checkpoint-based first slice, not complete dynamic image support: changing the `src` of an already-collected image and real JavaScript lifecycle/late-callback coverage remain to be verified and implemented as needed. On the local macOS sandbox the project built and the new check passed, but the full checks stopped at a denied loopback listener; run the full suite and native JavaScript checks on the rig.

Measured on the Windows rig (browser build from `e271a1b` +
the scheduler programme's commits, Debug configuration, DSF 1)
on 2026-12-02, with the bench fixtures in
`tools/compare/bench-server.py` (loopback, fixed 30 ms image
delay) driven by `bench-probe.py` under `run-bench.ps1`. Each
configuration was a fresh app process with a discarded warm-up
navigation; each fixture ran twice per configuration. Timings
are the pipeline's own stage readings (the context clock), not
probe wall time. The legacy path is the pre-pilot code, kept
behind `NCT_WORK_SCHEDULER=0`; it is also the correctness
reference (full, unscheduled collection).

## Results

| Fixture | Path | Published | Images done | Server peak | Final geometry |
| --- | --- | --- | --- | --- | --- |
| heavy: 40 images | legacy | 4 / 3 ms | 375 / 332 ms | 4 | 45 fragments, 40/40 at intrinsic size |
| heavy | scheduler | 4 / 4 ms | 374 / 347 ms | 4 | identical |
| heavy | scheduler + priority | 4 / 3 ms | 361 / 334 ms | 4 | identical |
| shell: script inserts 12 images | legacy | 3 / 3 ms | 111 / 110 ms | 4 | 17 fragments, 12/12 at intrinsic size |
| shell | scheduler | 3 / 3 ms | 125 / 125 ms | 4 | identical |
| shell | scheduler + priority | 3 / 9 ms | 111 / 112 ms | 4 | identical |
| longtext: 300 paragraphs | legacy | 4 / 6 ms | — | 0 | 6,902 fragments |
| longtext | scheduler | 4 / 4 ms | — | 0 | identical |
| longtext | scheduler + priority | 4 / 3 ms | — | 0 | identical |

## What this shows

- **Correctness is unchanged.** Final fragment counts and
  intrinsic sizes are identical across all three configurations
  on every fixture. The scheduler path produces the same
  published geometry as the unscheduled path, which the Checks
  suite also establishes deterministically (§§43–45, the gated
  probes).
- **No performance difference is established.** Publication
  time is 3–4 ms everywhere (expected: publication never waited
  for images in either path). Total image completion on the
  heavy fixture is ~350 ms in all configurations — the fixture
  is fetch-delay-bound (40 × 30 ms at 4-wide ≈ a 300 ms floor),
  and both paths sit on that floor. The shell fixture's
  scheduler readings (~125 ms vs ~110 ms legacy) come from two
  repetitions each at a ~100 ms scale; that is within the
  observed run-to-run spread and establishes neither a
  regression nor an improvement.
- **The priority experiment is inconclusive on these
  fixtures.** In the shell fixture the post-script images
  compete with nothing (the initial pass has no images), so
  Background urgency changes nothing observable. The mechanism
  only matters under cross-pass or cross-page contention,
  which the deterministic Checks exercise for budgets (§44)
  but not for urgency timing. The switch
  (`NCT_WORK_SCHEDULER_PRIORITY=1`) stays, default off, as an
  experiment awaiting a contended fixture.
- **What the pilot does establish** is structural, not speed:
  hard bounds where there were none (decode concurrency was
  unbounded; fetch bounds were per-pass, now per-page with a
  shared total across pages), and scheduler state visible in
  the Activity trace. No claim of a performance improvement
  is made.

## Not measured

CPU and memory (the bench does not instrument them), and
interaction latency during load (no input was driven). Two
repetitions per cell is enough to catch order-of-magnitude
differences and correctness breaks, not small timing effects.
A growing-document fixture was not exercised: content added
after the post-script pass has no collection trigger today
(see the fixture notes), so such a fixture would measure that
known discovery limit rather than anything about scheduling;
viewport changes and navigation replacement are covered by
the Checks (§§30/32/44) and the gated probes rather than the
bench. Section 5's third checkbox therefore stays open on
the growing-document point specifically.

## Addendum — lifecycle review and fixes (2026-12-02)

A review of the shipped implementation found five correctness
risks the gates above did not cover. All five were verified
against the code, fixed, and given regressions before any
further integration work:

1. **Enqueue/cancellation race.** A cancellation landing
   between the enqueue path's token check and its registration
   settled the item inline — which the old code then queued and
   pumped anyway, so cancelled work could run. Fixed with an
   atomic register-then-check protocol under the lock;
   deterministic regression via a test seam that lands the
   cancellation in exactly that window (Checks §43K).
2. **Registration disposal under the scheduler lock** could
   deadlock against a callback waiting for the same lock
   (dependency-cascade case), and per-item token sources were
   never disposed. Disposal is now deferred and drained off
   the lock; a 720-item concurrent cancel/cascade/churn stress
   with a watchdog guards it (§43M).
3. **The "total" budget was per view, not process-wide** —
   the two-page evidence (§44) exercised two contexts in one
   view and could not support the wider claim. Totals now
   live in a shared coordinator; §46 proves three views admit
   8 fetches combined, not 12.
4. **A decoded image could leak** when cancellation landed
   after the decode's token check but before the scheduler
   accepted the result: the result was dropped with no owner.
   `DiscardResult` is now the explicit ownership path (§43L).
5. **Queue rejection lost page content**: a pass larger than
   the queue bound lost its tail. The image pass now admits
   incrementally; §47 collects a 24-image page under a queue
   bound of 8 with no rejections.

The performance conclusions above are unchanged. One point
from the same review stood as open work, not a measurement
gap: content inserted after the post-script pass was never
collected, because no collection trigger existed for late
insertions. **Reconciled 2026-12-02 at `cca51b6`:** a parallel
change (see the follow-up note at the top of this document)
added checkpoint-based discovery — after lifecycle events and
after each script-task pump, a changed document version
starts a new image pass. Verified on the rig at that
revision: a `DOMContentLoaded`-inserted image is fetched and
decoded, a non-JS insertion is discovered at the next task
checkpoint, and a replaced page never receives the old page's
late image (full Checks green). What remains open, per that
follow-up: changing the `src` of an already-collected image
is not yet handled, and insertion coverage is checkpoint-based
rather than mutation-driven.

**Contended multi-view benchmark** (Checks §49, added with
the fixes; two runs, rig, 2026-12-02). One view collecting 12
images at 50 ms each, per-page concurrency 4: **~200 ms**
solo (three waves ≈ 150 ms of fetch time plus decode/accept).
Three views collecting the same page simultaneously through
the shared coordinator: finish times **196–382 ms** and
**203–384 ms**, combined fetch peak **8** in both runs — the
process-wide bound holds under real contention, all 36 images
land, and the last view finishes at roughly 1.9× the solo
time, which is the expected shape for 36 fetches through 8
slots (a five-wave floor of ~250 ms, plus spread). The
coordinator is a shared pool with per-page caps, not a
fairness mechanism: earlier navigations tend to finish
earlier, and no per-view finish-time guarantee is made or
measured beyond "nobody starved in these runs".

## Fixture notes (found while building the bench)

- The bench server must speak HTTP/1.1: with an HTTP/1.0
  close-per-response server, the first burst of a fresh app
  process failed a few sends on pooled-but-closed connections
  ("error occurred while sending the request") — equally on
  both paths. A fixture artifact, fixed in the server.
- Images inserted by a script are collected by the post-script
  pass only when the script sets the `src` **attribute**
  (`setAttribute`). Setting the `src` IDL property does not
  reflect to the attribute in the current bindings, so such
  images are never discovered — a pre-existing bindings gap,
  observed here, not addressed by this programme.
- Images inserted from a `DOMContentLoaded` handler are also
  not collected: the post-script pass snapshots its targets
  before lifecycle events are dispatched. Pre-existing
  behavior, unchanged by the pilot, recorded here because the
  first version of the shell fixture tripped over it.

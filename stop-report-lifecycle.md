# Stop-report — SW lifecycle remainders (Workers Remainder surface 2)

**Coordinator-completed report.** Three sessions worked this surface and
none produced this file: the build session ended without a final gate or
stop-report, and both fix sessions ended when their exec tool
backgrounded the final gate and the run closed over it (both stderr logs
carry "muse: stopping 1 background process still running after the run
ended"). The coordinator therefore ran the final gate and assembled this
report from the verified record: plans\lifecycle-checklist.md (the
design of record, written by the build session), the sessions' gate
logs, and the coordinator's own gate logs. Every figure below is from a
log named in the text.

Branch `candidate/workers-remainder`; surface base `e8152a9` (surface
1); engine submodule `52e6b15` throughout.

## Per item — all four BUILT

1. **The waiting phase** — built per checklist item 1: changed-bytes
   update with a controlled client installs the new version as WAITING
   (`registration.waiting` non-null, state `installed`), the active
   worker keeps intercepting; activation on last-controlled-client
   close (via the `BrowserPageView.Publish` checkpoint), on
   skipWaiting, or immediately when no client is controlled. A second
   update terminates the old waiting worker (Install steps 15–16).
2. **skipWaiting()** — real: sets the version's skip-waiting flag,
   Try-Activates, and returns a promise resolving undefined (the
   current spec text's shape). clients.claim() changed exactly three
   ways (checklist item 2): returns a real promise; rejects
   InvalidStateError from a non-active worker; resolves undefined from
   the active worker.
3. **Async waitUntil capture** — built per §4.4: the lifecycle gate
   holds a SET of extended promises; waitUntil is accepted while the
   event is active (during dispatch or while the set is unsettled);
   the step settles when dispatch is done and the set fully settles;
   a call after full settle throws InvalidStateError (pinned).
4. **clients.matchAll + clients.get** — built on the existing model
   (no parallel registry): client identity is `client-<Generation>`
   minted from the view's PageContext generation; matchAll honours
   includeUncontrolled and the version-specific control filter;
   get(id) round-trips and resolves undefined for unknown ids;
   worker-typed queries answer [] and an unknown type throws
   TypeError. WindowClient's frameType/visibilityState/focused are
   named approximations (single top-level page, no focus model).

Named residues (checklist, standing): activation is checked at named
points only (post-install Try Activate, skipWaiting, Publish-driven
client-set change) — the host has no per-client unload signal; the
Try-Activate "active worker has no pending events" conjunct is NOT
evaluated (no pending-event model); `clients.openWindow` unbuilt (out
of scope for this surface).

## Checks — section 288: 25 pins, ALL GREEN

First full execution of the section completed at the coordinator's
final gate (below). The pins cover: fresh-register shape; realm shape;
first-version interception; matchAll (controlled / includeUncontrolled
/ type worker); get round-trip + miss; claim from active; skipWaiting
no-op arm; the waiting group (update waits with `wait-some:installed|
activated|fired`, fetches still answered by v1, two-realms count,
waiting-realm Clients view incl. `claim=InvalidStateError` from the
waiting realm); the skipWaiting activation group (self-skip with the
client open, controllerchange fired, old realm disposed, count back
to 1); the second-scope group (register, update waits, client-close
activation, post-activation interception); and the waitUntil group
(both-promises gating measured at 823 ms elapsed; late waitUntil →
InvalidStateError), closing on the three-realms count.

## The two as-found failures — both PIN-SIDE, both fixed in the pins

- **Pin 1 (shape fetch)** — coordinator gate on the build tree failed
  it deterministically: `(saw: <title>w288</title><p>w288</p>)`. Fix
  session 1 (1d5239d2) proved the mechanism: the pin fetched
  `/w/shape` BEFORE the section's registration existed, so the stub
  server's catch-all answered. Correction: pin sequencing (register
  first). No product defect.
- **Pin 12 (update installs a waiting worker)** — fix session 1's run
  failed it as found: `(saw: none)` — the update() chain delivered no
  value in budget. Fix session 2 (dd14ca11) proved the mechanism: the
  v2 fixture script's install handler dropped a closing paren —
  `e.waitUntil(Promise.all([...]).then(...);` never closed the
  waitUntil call, so the v2 script could not parse, no waiting worker
  could install, and update() had nothing to resolve with. Correction:
  the one missing paren; fix session 1's diag instrumentation on the
  pin removed in the same edit. No product defect: with the script
  parseable, the product's waiting machinery satisfied every pin in
  the group, including the waiting realm's spec Clients view.

No product-side defect in the lifecycle implementation was found by
any session or gate on this surface.

## Gate figures

- Baseline (build session, untouched tree @ e8152a9): two attempts,
  both died at section 82 after 830 ok lines — unhandled
  `InvalidOperationException: Collection was modified` in
  BrowserDocument.Descendants via StartImageCollection (the known
  harness race; logs lifecycle-baseline-checks.log / -2.log).
  ParityChecks baseline exit 0. For reference, the coordinator's
  Step 0 gate and surface 1's final gate ran the same suite to
  completion green on this box the same day; the race is
  load-sensitive and is recorded, not fixed (engine-side, outside
  this surface's fences).
- Coordinator gate on the build tree (workers-rem-lifecycle-final-
  checks.log): §§285–287 green in full (3,948 ok), ParityChecks 0;
  §288 pin 1 failed as found (above).
- Fix session 1's run (lifecycle-fix-checks.log): 3,959 ok; §288 pins
  1–11 green; pin 12 failed as found (above).
- **Final gate (coordinator, foreground; workers-rem-lifecycle-
  final2-checks.log / -parity.log): Checks exit 0 — 3,974 ok /
  0 CHECK FAILED; §285, §286, §287 and §288 pass lines all present
  ("Browser lifecycle checks passed"); ParityChecks exit 0.**

## Files changed

- Build session (e9570e66): ServiceWorkerRegistry.cs, WorkerScope.cs,
  WorkerBridges.cs, DomBindings.cs, BrowserPageView.cs,
  JavaScriptCoreEngine.cs (implementation); Program.cs (§288 pins);
  plans\lifecycle-checklist.md.
- Fix session 1 (1d5239d2): Program.cs only (pin resequencing; diag
  instrumentation on the update pin).
- Fix session 2 (dd14ca11): Program.cs only (the v2 script paren;
  instrumentation removed).

## service-workers-checklist rows whose truth changed

Per plans\lifecycle-checklist.md's own list: "Waiting phase" remainder
BUILT; "Async waitUntil" remainder BUILT; "matchAll/get: claim only"
BUILT; "skipWaiting() accepted no-op" CHANGED (flag + Try Activate +
promise); "clients.claim() accepted no-op" CHANGED (three ways);
"register resolves activated" now CONDITIONAL on no waiting worker;
the waitUntil subset-rule row EXTENDED to the full extended-promise
set. The navigation-kill base property (stop-report-cache-build.md
item 6) is unchanged and was routed around, not touched.

## Remaining gaps, by name

- The checklist's named residues (activation checkpoints; the
  unevaluated pending-events conjunct; WindowClient approximations).
- clients.openWindow — unbuilt, out of scope (named in the checklist).
- The section-82 harness race — recorded here and in the checklist;
  engine-side; outside this surface's fences.

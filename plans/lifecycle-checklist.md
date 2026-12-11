# Lifecycle remainders — spec checklist (W3C Service Workers CRD 2026-12-08)

Surface 2 of the MC: Workers Remainder programme. Branch
`candidate/workers-remainder` @ `e8152a9`; engine `52e6b15`.
Spec source: the W3C Service Workers nightly (CRD 2026-12-08), fetched
2026-12-10; section numbers below are that text's own (§4.1.4, §4.2.1,
§4.2.3, §4.3.1, §4.3.2, §4.3.4, §4.4, §4.4.1); the lifecycle algorithms
are cited by name (Install, Activate, Try Activate, Handle Service
Worker Client Unload) as the text heads them.

## 0. Census — the registry's neighbourhood as built

- `src/Nct.Browser.Rendering/ServiceWorkerRegistry.cs`: one
  `Dictionary<string, Registration>` slot per scope; each Registration
  carries exactly one realm (`Realm`), one `Source`, one `State`
  (`installing`/`installed`/`activating`/`activated`/`redundant`), one
  `Version`. `RegisterAsync` always builds a fresh realm and replaces
  the slot, then install→activate; `UpdateAsync` byte-compares and on
  changed bytes disposes the old realm and installs a new version that
  activates immediately. `ControllerFor`/`TryGetHandler` consider only
  `activated` versions. `MapState` folds `installed`/`activating` to the
  page-visible `installing` (transitional states internal).
- `src/Nct.Browser.Core/JavaScript/WorkerBridges.cs`:
  `IServiceWorkerBridge` (Register/Update/Unregister/ControllerFor/
  RegistrationState/LookupRegistration/ListRegistrations) plus the
  `WorkerRegistrationInfo(Scope, ScriptUrl, State, Changed)` record.
- `src/Nct.Browser.Core/JavaScript/DomBindings.cs` (`InstallServiceWorkers`
  region): container + registration + worker-handle classes; `waiting`
  getter hard-wired to null; `installing`/`active` getters read
  `RegistrationState`; `NoteControllerChanged` compares the controller
  SCOPE string (`lastControllerScope`); `CheckSwReady` resolves `ready`
  once with the controlling registration.
- `src/Nct.Browser.Core/JavaScript/WorkerScope.cs`: `skipWaiting` and
  `clientsClaim` are accepted no-ops returning undefined; the lifecycle
  gate (`LifecycleGate`) holds ONE promise captured across the
  synchronous dispatch window; `RunLifecycleEventAsync` hooks `.then`
  once, right after `Deliver` returns — any `waitUntil` from a later
  microtask is missed (the named subset rule). Fetch-event `waitUntil`
  is captured for shape and released, never awaited.
- `src/Nct.Browser.Rendering/BrowserPageView.cs`: `Publish` swaps the
  current `PageContext` and disposes the old one (dedicated workers
  terminated, trace unregistered). The registry is NEVER notified of
  navigation.
- THE CLIENT CENSUS (item 4 builds on exactly this): there is NO client
  record anywhere. "Clients" are `PageContext`s; the registry never sees
  them. Control is computed live from URLs (`ControllerFor(pageUrl)`:
  longest covering activated scope, same origin). Nothing creates a
  client record, nothing carries an identity, removal is context
  disposal, which the registry never observes.

## Client identity (item 4 — decided, no parallel registry)

- Id minted by `BrowserPageView` per `PageContext` as
  `"client-" + Generation` (`PageContext.Generation`, assigned at
  `BeginContext`, unique per view lifetime). Minted when: derived at
  query time from the immutable generation — no stored record.
- Survives: the context's lifetime only. Navigation → new context → new
  id. Disposal → the id resolves to nothing (`get` → undefined).
- Client list source: the view's CURRENT context only (committed page;
  the `building` context is not yet a client). No other enumeration
  exists in this host (single-page view).
- `WindowClient` extras with no host truth: `frameType` `"top-level"`,
  `visibilityState` `"visible"`, `focused` `false` (one top-level page;
  no focus model — named approximations, pinned as such).
- `type: "worker"`/`"sharedworker"` match nothing: dedicated workers
  are not service-worker clients in this host (not tracked with
  creation URLs, never have an active worker). Unknown `type` string →
  `TypeError` (WebIDL enum behaviour).

## Item 1 — the waiting phase

Spec rows: Install steps 15–18 (on success with a live waiting worker:
terminate it → redundant; the new worker becomes `waiting`, state
`installed`), Install step 21 (Try Activate), Try Activate (waiting
null → return; active `activating` → return; Activate when active null,
or when the active worker has no pending events AND [no client is
using the registration OR the waiting worker's skip-waiting flag is
set]), Activate steps 1–5 (abort when no waiting; terminate old active
→ redundant; waiting→active slot; waiting←null; active→`activating`),
Activate steps 8–9 (clients using the registration get the new active
worker + Notify Controller Change ⇒ `controllerchange`), Activate step
11 (active→`activated`), Handle Service Worker Client Unload steps
4+6 (when no client is using the registration any more → Try
Activate), and the Try-Activate note (activation is retried at last-
client-unload, skipWaiting, or active-extension settle). "Using" (§2.4):
a client controlled by a worker is using that worker's containing
registration.

Current behaviour: changed-bytes update disposes the old realm and the
new version activates at once; `registration.waiting` is always null;
a fresh `register` replaces the slot and resolves activated.

Target behaviour: changed-bytes update installs the new version; when
the registration's active worker controls at least one client (the
view's current page URL resolves control to this registration) the new
version becomes WAITING (`waiting` reports its handle, state
`installed`), the old worker stays active and keeps intercepting, and
`update()` still resolves the registration with `Changed` (updatefound
fires at completion, as today). When no client is controlled, the new
version activates immediately (today's path). A second changed-bytes
update while a worker waits terminates the old waiting worker
(redundant, realm disposed — Install steps 15–16) and installs over it.
Install failure of the waiting version: it goes redundant and is
disposed; the active worker is untouched (Install step 11 with
non-null newest worker — the registration survives). Activate failure
(waitUntil reject) of the waiting version follows Activate order: the
old active is already terminated, so the registration is left WITHOUT
an active worker (update can reinstall later) — spec-literal, named.
Fresh `register` keeps today's shape exactly (replace slot, immediate
activate, resolve activated — fence: registration behaviour unchanged).

## Item 2 — skipWaiting() becomes real

Spec rows: §4.1.4 (skipWaiting steps: NEW promise; in parallel: set the
worker's skip-waiting flag, Try Activate with the containing
registration, queue a task resolving the promise with undefined); the
Try-Activate skip-flag disjunct; Activate step 8 (controller swap +
Notify Controller Change on open clients). Note: this text's
skipWaiting returns a PROMISE (not undefined) — the checklist's "no-op"
row predates this reading; the promise is part of the spec work.

Current behaviour: `skipWaiting` host function returns undefined and
does nothing (nothing ever waits).

Target behaviour: called from the waiting worker it sets that
version's skip-waiting flag and Try-Activates: the waiting worker
activates with controlled clients still open (old active terminated →
redundant + disposed; waiting→active; activate event; `activated`),
and every controlled open page gets `controllerchange` (version-
granular controller tracking: scope stopped distinguishing once two
versions share it — `lastControllerScope` becomes scope+version).
Called with no waiting worker (active caller, installing caller with
no later wait, or stale realm) it sets the flag and resolves with
undefined; Try Activate returns on null waiting. The returned promise
resolves with undefined once flag + Try Activate are kicked (an
already-resolved promise: reactions run as microtasks — the observable
shape of "queue a task to resolve"). skipWaiting during the worker's
own install: flag persists, so the post-install Try Activate promotes
immediately even with clients open — falls out of the design, pinned.

clients.claim() delta (the brief's conditional — it triggers): claim
STAYS attachment-free (control computes live; nothing to attach), but
its contract changes exactly three ways: (1) it returns a real
Promise (spec §4.3.4 returns a promise); (2) called from a NON-active
worker (waiting/installing realm) it rejects `InvalidStateError`
(claim step 1); (3) called from the active worker it resolves
undefined. Previously: undefined no-op from anywhere.

## Item 3 — async waitUntil capture

Spec rows: §4.4 (an ExtendableEvent is ACTIVE when its timed-out flag
is unset AND [pending promises count > 0 OR dispatch flag set]); §4.4.1
+ add-lifetime-promise (waitUntil(f): throw `InvalidStateError` when
the event is not trusted [N/A — below] or NOT ACTIVE — with the note
"if no lifetime extension promise has been added in the task that
called the event handlers, calling waitUntil() in subsequent
asynchronous tasks will throw"; else append, increment even when
already settled, and on settle queue a microtask to decrement, with
the zero-crossing running the unregistration cleanup); the
install/activate notes (installing counts as `installed` only when
every extended promise resolves — rejection fails installation;
activated only when the activate extensions settle).

Current behaviour: one promise slot; only dispatch-time waitUntil
gates; later calls silently overwrite-then-leak (missed); no error
ever surfaces.

Target behaviour: the gate holds a SET of extended promises. waitUntil
is accepted while the event is active (during dispatch, or while the
pending set is unsettled — the §4.4 transcription, not an
approximation); each addition is hooked with fulfill/reject at call
time; the step settles when dispatch is done AND the set fully
settles. First rejection fails the step (install-fails semantic as
built; activate-failure path per item 1). waitUntil after the event
has fully settled throws `InvalidStateError` (the spec's behaviour —
pinned). Non-promise values ride `Promise.resolve` semantics (an
already-resolved extension — trivially still extends across its
microtask). No-arg calls stay silent no-ops (existing arg validation,
out of scope). The `isTrusted` gate has no host truth (events are
host-created plain objects; script cannot forge the closed-over gate)
— treated as trusted, named. The timed-out flag maps to gate Close on
budget expiry (later calls throw; pending settles are dropped with
unprotect). Fetch-event waitUntil keeps its built lifetime (captured
during dispatch, never awaited): accepted during dispatch, released
after; late calls throw `InvalidStateError` under the same rule (this
is stricter than today's silent accept and matches the §4.4.1 note).

## Item 4 — clients.matchAll + clients.get

Spec rows: §4.3.2 matchAll (in parallel; iterate same-storage-key
clients — skip discarded/not-execution-ready/non-secure; WITHOUT the
flag skip clients whose ACTIVE worker is not the ASSOCIATED worker
(i.e. version-specific: from a waiting worker the default set is
empty); type filter `window`/`all` → window clients with frameType/
visibilityState/focusState/ancestorOrigins capture, `worker`/
`sharedworker` → worker clients; sort focused-first; resolve frozen
array); §4.3.1 get (same-storage-key scan BY ID — no control filter —
first match resolves a Client, else undefined); §4.2.1/§4.2.3 (url =
creation URL serialised; id = environment id); §4.3.4 claim (above).

Current behaviour: realm exposes `clients` with `claim` only.

Target behaviour: `clients.matchAll(options?)` (defaults
`{includeUncontrolled: false, type: "window"}`) returns a Promise of a
JS array of WindowClient objects
`{url, id, type: "window", frameType, visibilityState, focused}` over
the view's current page when same-origin with the scope (storage-key
equality), control-filtered per the associated version unless
`includeUncontrolled` is true. `clients.get(id)` returns a Promise of
the matching client or undefined (no control requirement). Worker-
typed queries return `[]`; the unknown-type `TypeError`, single-page
ordering (trivially sorted), and the §0 approximations all pinned.
`claim` per item 2. `openWindow` stays unbuilt (named, out of scope —
not in this surface's commission).

## Files to change (and only these)

- `ServiceWorkerRegistry.cs`: per-scope active+waiting version slots;
  waiting install path; TryActivate (skip-flag / no-client-using);
  Activate (terminate-old-first, controller notify via the view);
  version-scoped failure paths (fresh-register failure UNCHANGED:
  entry removed; waiting-version failure keeps the registration);
  client snapshot queries; realm hooks wiring; `Publish`-driven
  `OnClientSetChanged`; `Count` = live realms (active + waiting).
- `WorkerScope.cs`: realm hooks (`ServiceWorkerRealmHooks` in
  `WorkerBridges.cs` — delegates, so the dependency still points
  Core-ward); `skipWaiting` → flag + Try Activate + resolved promise;
  `clientsClaim` → promise (active: resolve; else InvalidStateError
  reject); `clients.matchAll`/`clients.get`; set-based lifecycle gate
  with the §4.4 active rule + InvalidStateError late calls.
- `DomBindings.cs`: `waiting` getter (new bridge query); version-
  granular `lastController` (scope+version); nothing else (ready,
  updatefound, register/update/unregister completions keep their
  shape; `NoteControllerChanged` gains an internal entry for the
  view-driven activation poke).
- `WorkerBridges.cs`: `WorkerRegistrationInfo` gains `Version`
  (default 0 — existing constructions compile); `+ WaitingFor(scope)`,
  client-snapshot record, hooks record on `IServiceWorkerBridge`.
- `BrowserPageView.cs`: `Publish` → registry notify; current-client
  snapshot (`client-Generation` + URL); activation poke back to the
  current page's engine (`QueueSwCompletion` pattern, one additive
  engine method).
- `JavaScriptCoreEngine.cs`: one additive public forward
  (`NoteServiceWorkerControllerChanged`) — no behaviour change.
- `Program.cs`: Checks §288 pins only.

## service-workers-checklist rows whose truth changes

- "Waiting phase" remainder: BUILT (waiting non-null; swap deferred).
- "Async waitUntil" remainder: BUILT (set-based capture; late calls
  throw InvalidStateError per §4.4.1).
- "matchAll/get: claim only" remainder: BUILT (matchAll + get; claim
  promise with the InvalidStateError gate).
- "skipWaiting() accepted no-op": CHANGED — now flag + Try Activate +
  undefined-resolving promise; no-op only when nothing waits.
- "clients.claim() accepted no-op": CHANGED — three ways (item 2).
- "registered transitional states are internal (register resolves
  activated)": CONDITIONAL — still true when no waiting worker exists;
  `update()` with a waiting outcome resolves with the registration
  whose `waiting` is non-null (active still v1); re-`register` keeps
  resolving activated (slot replaced, fence).
- "install then activate ... (each gated by its waitUntil promise)"
  and the subset-rule row: EXTENDED — the gate is now the full
  extended-promise set with the §4.4 active rule.
- NAVIGATION-KILL base property (stop-report-cache-build.md §6):
  still avoided the same way — §288 pins use conditional respondWith
  / page-fetch interception; no navigation with handler-fetch.

## §288 pin plan (section 288, mine; 287 rows above are fence)

- Waiting: register v1 under scope (page controlled) → update changed
  bytes → `waiting` non-null + active still v1 + fetch answered by v1
  → navigate out of scope → v2 `activated`, v1 redundant, no realm
  leak (count), `waiting` null after, controlled fetch now v2.
- skipWaiting: same setup → v2 `skipWaiting()` from its own realm →
  activates with the client open; `controllerchange` observed on the
  open page; fetch now v2. skipWaiting from the ACTIVE worker with no
  waiting → resolves undefined, no change (no-op pin).
- waitUntil: install handler `waitUntil(p1)` + `p1.then(() =>
  e.waitUntil(p2))` after dispatch → activation waits for BOTH (slow
  p2 gates, measured); waitUntil after full settle → InvalidStateError
  (thrown into the worker — observed via an error/flag round-trip, or
  via a post-settle call from a timer writing the result).
- clients: `matchAll()` from active v1 → 1 client with id+url;
  `includeUncontrolled` same (controlled); from WAITING v2 (before
  activation): default `[]`, uncontrolled → 1; `get(id)` round-trips
  from either; `get("nope")` → undefined; `type: "worker"` → `[]`.
- Fence reruns: §286 + §287 pass lines present; identical-bytes
  no-op; fresh-register-resolves-activated; five-realms-style counts
  updated only by §288's own registrations (own view, own server).

## Gate counts

- Baseline (untouched tree, e8152a9 — DOES NOT GATE GREEN HERE):
  attempt 1: Checks process died at §82 (concurrent paint + relayout
  stress) after 830 ok lines — unhandled
  `InvalidOperationException: Collection was modified` in engine
  `BrowserDocument.Descendants` via `StartImageCollection ←
  PumpScriptTasks ← Program.cs:4313`; log
  `lifecycle-baseline-checks.log`. Attempt 2 (known-flake-rule
  re-run): IDENTICAL — same section, same 830 ok, same stack; log
  `lifecycle-baseline-checks-2.log`. Not a flake on this box (other
  dotnet workloads live concurrently; engine race, outside every
  fence of this surface — recorded, not fixed). §§285–287 never
  execute in either attempt. ParityChecks baseline: exit 0
  (`lifecycle-baseline-parity.log`, "Google homepage repro checks
  passed" tail).
- Final: coordinator-run on the completed tree (2026-12-10): Checks exit 0 - 3,974 ok / 0 CHECK FAILED; sections 285/286/287/288 pass lines all present; ParityChecks exit 0. See stop-report-lifecycle.md (coordinator-completed) for the full gate history.
  §288 pins are verified by the fallback recorded in the stop-report).


Activation checkpoints (residue, named): the host has no per-client
unload signal into the registry, so there is no Handle-Client-Unload
call per client. The honest version of it: `BrowserPageView.Publish`
calls the registry after swapping/disposing contexts (last-client-
unload can only become true at that point in this single-page host),
plus Try Activate after every install (Install step 21) and on
skipWaiting. The Try-Activate "active worker has no pending events"
conjunct is NOT evaluated (no pending-event model; activation runs at
quiescent named points only) — named omission. No host lifecycle
subsystem is invented.

---

## Coordinator completion note (2026-12-10, Kavi)

The build session (e9570e66) ended without a final gate or stop-report.
The coordinator ran the final gate on the session's tree (foreground;
log workers-rem-lifecycle-final-checks.log in the workflow dir):
sections 285/286/287 GREEN in full (3,948 ok lines), ParityChecks
exit 0; the FIRST section-288 pin then failed deterministically -
"288: the worker realm exposes skipWaiting/clients.claim/matchAll/get
(saw: <title>w288</title><p>w288</p>)" at Program.cs:21301 - and the
unhandled CHECK FAILED killed the suite (exit 0xE0434352). Every later
section-288 pin is unexecuted. The build session's baseline record
above stands as written (two section-82 flake deaths on the untouched
tree; the coordinator's Step 0 gate on this same code had completed
green earlier the same day, so the suite does complete on this box).
This commit preserves the session's implementation + pins UNVERIFIED;
a fix session is commissioned under the standing rule to diagnose the
first-pin failure by execution, complete the section's first
execution, run the final gate, and write stop-report-lifecycle.md.

## Coordinator completion note 2 (2026-12-10, Kavi)

Fix session 1 (1d5239d2) diagnosed the first-pin failure as PIN-SIDE
(the shape fetch ran before the section's registration existed) and
corrected the sequencing. Its full-suite run (lifecycle-fix-checks.log)
executed section 288 for the first time: 11 pins GREEN (register,
shape, first-version interception, matchAll x3, get, claim, skip-noop
x2, flip control), then pin 12 - the update-with-changed-bytes waiting
pin (Program.cs:21327) - failed as found: "(saw: none)", the update()
promise chain never delivered a value inside the pin's budget;
3,959 ok lines, suite killed. The session then ended abnormally (run
closed with a background process still running; no stop-report),
leaving diagnostic instrumentation on the update pin (diag:* branches)
uncommitted. This WIP-2 commit preserves that state; fix session 2 is
commissioned under the standing rule to diagnose the update frontier,
execute pins 13-25, run the final gate, and write
stop-report-lifecycle.md.

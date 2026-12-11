# Workers pilot — spec checklist (WHATWG HTML Standard, workers)

Source: `https://html.spec.whatwg.org/multipage/workers.html` (Living Standard).
Each row is built, or returned as a NAMED remainder. Status updated as the
port lands: `[x]` built in this pilot, `[ ]` named remainder.

## Dedicated workers — built

- [x] §10.2.6.3 `Worker` interface: `new Worker(scriptURL)` resolves `scriptURL`
      against the document base URL; construction is sync, load is async.
- [x] §10.2.6.3 `Worker` interface: classic-only options; `type: "module"`
      throws a named not-supported error, never a silent classic fallback.
- [x] §10.2.6.1 `AbstractWorker` mixin: `onerror` settable handler plus
      `addEventListener("error")` / `removeEventListener("error")` on the
      page-side `Worker` object; `Worker` instances satisfy `instanceof Worker`.
- [x] §10.2.4 processing model: one dedicated engine per worker, its own
      thread and context group, no DOM; cross-thread inbox moved onto the
      worker's task queue; message events delivered as tasks, never synchronously.
- [x] §10.2.1.1/§10.2.1.2 global scope: worker global exposes `self`
      (the global), `postMessage`, `close`, settable `onmessage`/`onerror`
      plus `addEventListener`/`removeEventListener`, timers
      (`setTimeout`/`clearTimeout`/`setInterval`/`clearInterval`),
      `queueMicrotask`, `structuredClone` (JSON subset), `navigator`,
      `performance.now`, `location` (the worker script URL).
- [x] Messaging page→worker: `worker.postMessage(data)` serialises in the
      page realm through the shared JSON subset (cyclic → `DataCloneError`,
      functions/symbols/undefined → unserialisable per subset), drops silently
      after `terminate()`, queues while the script is still loading and flushes
      in order after evaluation.
- [x] Messaging worker→page: `self.postMessage(data)` serialises in the worker
      realm through the same subset; delivery re-posts onto the page engine's
      queue; a disposed page never receives it.
- [x] §10.2.4 processing model ordering: two page→worker posts arrive in order;
      two workers from one script hold separate states (separate realms).
- [x] §10.2.3 worker's lifetime + §10.2.4: `terminate()` stops the worker,
      disposes its engine, drops queued tasks and pending loads; queued tasks
      never run afterwards; repeated construct/terminate cycles leak no engines
      (`ActiveWorkerCount` returns to 0).
- [x] §10.2.5 runtime script errors: worker script parse/evaluation failures
      and uncaught listener/timer errors surface as `error` events on the
      `Worker` object (type, message, filename) plus a script diagnostic, never
      a host crash.
- [x] Checked-transport fetch: the worker script loads through the same gates
      as page scripts (private-network gate, JavaScript MIME check); refusal or
      transport failure surfaces as an `error` event, and the script never
      executes.

## Named remainders (not built — do not improvise)

- [x] §10.3.1 `importScripts()`: synchronous classic-script import over
      the checked transport (Workers Remainder surface 6, Checks §291):
      per URL in argument order, resolve against the worker script URL,
      fetch via the host delegate (Option B — the worker thread blocks on
      the fetch `Task`), evaluate on the worker thread. Resolution failure
      → `SyntaxError`; fetch refusals → the decided `TypeError` (user
      ruling 2026-12-09, pilot-uniform, not the spec's `NetworkError`);
      evaluation failure propagates the original thrown JS value. The
      per-scope import CTS (cancelled by `Close()`) releases a parked
      import on terminate. MIME parity checked against the living
      standard (webappapis "fetch a classic worker-imported script"
      MIME-checks): reusing the main-script JS-MIME gate is spec-aligned.
      Module workers stay a named not-supported (no module realm exists
      for the classic implementation to leak into).
- [ ] Module workers (`type: "module"`): named not-supported error (see above).
- [ ] `WorkerOptions` beyond the classic default: named per checklist row.
- [ ] Shared workers (§10.2.1.3 / §10.2.6.4): no implementation.
- [ ] Nested workers (worker constructing a worker): judged non-trivial under
      the own-thread design; named, not built.
- [ ] Full structured clone incl. transferables: the pilot keeps the JSON
      subset; a non-empty `transfer` list is a `DataCloneError`. Named gap.
- [ ] Worker-initiated `fetch`/`Request`/`Response`/`Headers`: not ported from
      prior art (needs a thread-safe bridge design of its own); named gap.
- [ ] Service workers: CENSUS ONLY — registration, lifecycle
      (install/activate/update/unregister/controller), fetch interception
      against `PageFetcher`, clients. Prior-art registry inventoried below,
      none of it ported.

## Service-worker census — prior-art inventory (not ported)

Prior art (`nct-browser-slice-workers`, Tier-3 wave 1) ships a view-wide
`ServiceWorkerRegistry` + `IServiceWorkerBridge`:

- Registers: scope-keyed registrations fetched through the checked transport
  (`FetchWorkerScriptAsync`), evaluated in a `WorkerScope` with install then
  activate lifecycle events before controlling; `update` re-fetches and
  re-installs; `unregister` removes; unknown scopes fail `InvalidStateError`;
  cross-origin or non-trustworthy scopes refuse with `SecurityError`.
- Lifecycle implemented: `install`/`activate` events with
  `ExtendableEvent.waitUntil`, `skipWaiting` and `clients.claim` accepted
  no-ops, `navigator.serviceWorker` container with `register`/`ready`/
  `controller`, `FetchEvent.respondWith` settling interception.
- Intercepts: same-origin GETs covered by an active registration with a fetch
  handler run first; a response (or handler failure) settles there; anything
  unhandled falls through to the checked transport unchanged; POST and
  out-of-scope requests are never intercepted; worker-realm fetches bypass
  interception (`SkipServiceWorkers`).
- Gate state: prior-art Checks §96 (dedicated) and §97 (service workers,
  controlled-tests subset) pin register/ready/controller, interception,
  fall-through, POST bypass, update/unregister. None of this is ported; the
  pilot's gate is a new dedicated-only section.

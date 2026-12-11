# Service workers — spec checklist (W3C Service Workers CRD 2026-12-08)

Sources: W3C Service Workers (registration, lifecycle, fetch event and
respondWith, clients, cache objects); WHATWG Fetch (fetch-event
integration); WHATWG HTML (`navigator.serviceWorker`, registration
algorithms). Each row is built, or returned as a NAMED remainder.

## Registration — built

- [x] SW §registration: `register(scriptURL, options)` resolves the script
      against the document base; scope defaults to the script's directory;
      scope must be same-origin with the script and trustworthy
      (https or loopback); without Service-Worker-Allowed (not implemented)
      the scope may not widen beyond the script's directory
      (SecurityError); script fetch refusal/MIME failure rejects (TypeError).
- [x] SW §registration: `getRegistration(scope?)` (scope or client URL, else
      the controller's), `getRegistrations()` (all), `ready` (controlling
      registration), `controller` (active handle or null).
- [x] SW §registration: `ServiceWorkerRegistration` exposes `scope`,
      `installing`/`active` (waiting always null — no waiting phase, named),
      `update()` (checked-transport re-fetch with byte-compare: identical
      bytes resolve the same registration, changed bytes reinstall),
      `unregister()` (true once, then false; clears control).
- [x] SW §lifecycle states: installing → installed → activating →
      activated, redundant on failure or supersede. Transitional states are
      internal (register resolves activated); handles report installing /
      installed / activating / activated / redundant live.

## Lifecycle — built

- [x] SW §lifecycle: `install` then `activate` events with `waitUntil`;
      the captured promise gates the next step (bounded budget); a rejected
      waitUntil promise fails the version (redundant, registration rejects).
      waitUntil called after dispatch returns is missed (named subset rule).
- [x] SW §lifecycle: `skipWaiting()` is an accepted no-op (nothing ever
      waits — update swaps immediately, named); `clients.claim()` is an
      accepted no-op (control attaches at registration, named).
- [x] SW §lifecycle: `updatefound` fires on the registration when an update
      installs a new version; `controllerchange` fires on the container when
      the page's controller changes.

## Fetch event — built

- [x] SW §fetch + WHATWG Fetch: GET navigations of a controlled page
      consult the active worker first (new interception point in the
      navigation fetch); page `fetch()`/XHR consult it at the prior-art
      bridge point (same-origin GET only). POST is never intercepted.
- [x] SW §fetch: `FetchEvent.respondWith` with a Response or a promise of
      one; async respondWith settles through the worker's own fetch, which
      rides the checked transport unintercepted (no self-interception).
- [x] SW §fetch: no respondWith (or a non-Response fulfillment) falls
      through to the network through the checked transport; a rejected or
      bad respondWith fails the fetch. A synthesised Response is the only
      transport bypass, and it is the spec's own.
- [x] Transport supremacy: every network access — fall-through fetches,
      respondWith fetches, script fetches, update fetches — goes through
      the checked transport (private-network gate, scheme/redirect policy,
      CORS as the call site requires). A transport refusal stands even when
      a worker covers the URL and does not respond.

## Worker-side realm — built

- [x] SW global on the pilot's own-thread WorkerScope machinery (no
      host-pumped Pump anywhere): self, skipWaiting, clients.claim,
      onfetch/oninstall/onactivate + addEventListener, timers,
      queueMicrotask, structuredClone, Request/Response/Headers, fetch,
      location/navigator/performance. No postMessage/close on the SW global.
- [x] `importScripts` runs the same synchronous classic import as the
      dedicated realm (Workers Remainder surface 6, Checks §291: one host
      function serves both globals; the delegate is wired into
      `CreateServiceWorker`). The dedicated pilot's old explicit-Error
      row is closed with it.
- [x] Registrations are IN-MEMORY: they die with the browser process,
      matching NCT's session-only storage posture.

## Gates (new Checks section, adapted from prior-art 97)

- [ ] Registration resolves scope + active + controller; ready resolves.
- [ ] Lifecycle order: install runs before activate before the first fetch
      (counter pin), with waitUntil gating activation (async waitUntil pin).
- [ ] Navigation interception with a synthesised response; fall-through
      equality with the no-worker path; update on byte change
      (re-intercepts) and no-op on identical bytes; unregister stops
      interception; POST bypass; transport refusal still refused.
- [ ] Cross-origin registration rejects; broken script rejects; unknown
      scope resolves undefined; double unregister true then false.

## Named remainders (not built — do not improvise)

- [ ] Waiting phase: an update with changed bytes swaps immediately; there
      is no waiting worker and `waiting` is always null.
- [ ] Cache Storage (`caches.open/match/put/delete/keys`): NAMED as the
      pilot's largest remainder. Verdict: it does not fall out of the
      registry work — it needs a new realm-side `Cache`/`CacheStorage`
      surface, a host-side origin-scoped store, and URL-match semantics
      (`ignoreSearch`, method rules) of its own, none of which any gate
      exercises and none of which can be executed in this sandbox. The
      realm-side Request/Response/Headers value types it would build on
      are ported. Tie on-disk form to the storage programme, not here.
- [ ] Worker-side `clients.matchAll`/`get`: the realm exposes `claim` only.
- [ ] Async waitUntil: `waitUntil` called after the event dispatch returns
      (a later microtask) is missed; only dispatch-time calls gate.
- [ ] Pipeline subresource interception (images, stylesheets, page scripts,
      fonts via `FetchCheckedForContextAsync`): NOT intercepted. Analysis:
      those sites fetch direct and never flow through the prior-art bridge
      point; a central hook there is one function but pulls script
      execution under worker control and needs bypass plumbing for the
      worker-script fetch itself — beyond this pilot's blast radius.
- [ ] Push, notifications, background/periodic sync: no implementation.
- [ ] On-disk persistence: tied to the storage programme, not improvised.
- [ ] Non-http(s) schemes for worker or scope: refused (TypeError).
- [ ] Foreign-fetch or any other removed-from-spec prior-art surface: none
      found; nothing to drop (checked during the port).

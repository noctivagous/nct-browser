# Stop-report — Cache Storage build (Workers Remainder surface 1, Phase B)

Branch `candidate/workers-remainder` @ `52ef7ae` (on `candidate/service-workers`
@ `bb1edde`), engine submodule @ `52e6b15`. Sessions propose only: nothing
committed, nothing pushed; all work below is in the working tree for Kavi to
verify, commit and push. This file replaces the first-stop historical record
at the branch tip (provenance kept in git history).

## Baseline gate (Step 0)

- Item 1 (builder's duty): `src/Nct.Browser.Core/JavaScript/native/win-x64/JavaScriptCore.dll`
  SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`
  — MATCHES the sanctioned certified 12/4 build. Proceeded.
- Items 2–3 SATISFIED BY REFERENCE (coordinator addendum): coordinator ran the
  full native Checks on this exact tree (HEAD `52ef7ae`) in the foreground:
  exit 0, **3,885 ok lines / 0 CHECK FAILED**, the section-285 pass line and
  the section-286 pass line both present; section 286's
  update/updatefound/unregister group and the five-realms count pin executed
  and green; ParityChecks exit 0; kevlar replay (bb-replay) exit 0 with
  0 diagnostics and settled els 1315. §285 and §286 are GREEN END TO END on
  this stack — the first-execution finding that stopped the four prior
  dispatches of this phase is fixed. No §285/§286 failure existed to stop on.

## What was built

Realm-side `Cache`/`CacheStorage` (`caches`) on the service-worker global
(primary) and the window, over a host-side origin-scoped in-memory store
(`CacheStore`), with the spec's match semantics and add/addAll riding the
checked transport — per the Phase A design note
(`plans/cache-storage-design.md`), the design of record.

- `src/Nct.Browser.Core/CacheStore.cs` (NEW): store + snapshots + Query
  Cache / Request-Matches / Batch algorithms, leaf-locked, copy at both
  edges. NOTE D1 (recorded deviation, forced by the project graph): the
  design note files the store under Rendering, but Core cannot reference
  Rendering while both realm bindings live in Core; the store is implemented
  in Core (`Nct.Browser.Core` namespace, CookieJar/WebStorage precedent).
  Ownership, lifetime, lock discipline and algorithms are exactly as designed;
  only the file's project changes.
- `WorkerScope.cs`: SW `NctWorkerCache`/`NctWorkerCacheStorage` classes,
  `caches` instance (SameObject per realm), illegal-constructor TypeErrors,
  RequestInfo normalization (Request instance / string / fetch-event
  plain-object tolerance for base defect 1), response snapshotting direct
  from state (never via the lossy constructor — base defect 2), add/addAll
  fetch legs on the existing SkipServiceWorkers bridge with gated commit.
- `DomBindings.cs`: window `NctCache`/`NctCacheStorage` + `caches` instance,
  gated at BindDocument time on trustworthy origin (https-or-loopback, ruling
  O1); same store semantics; add/addAll ride a SkipServiceWorkers bridge for
  the context (NOTE D2, flagged for confirmation — see below).
- `JavaScriptCoreEngine.BindDocument` + `BrowserPageView` bind chain: three
  optional params (store, origin computed via `PageOrigin.Serialize`, skip
  bridge); all existing call sites compile unchanged.
- `ServiceWorkerRegistry`: owns the `CacheStore` (view lifetime, dies with
  the registry; GC-reclaimed, no quota hooks); threads it into
  `CreateServiceWorker`.
- `Program.cs`: Checks §287 (63 Check sites), pinned free per the addendum.

No engine changes. No §285/§286 behaviour changes (their pins end green).

## §287 pins (63, all green)

Realm-level (page-direct, window `caches`, 56): shape + ctor presence
(`instanceof`, illegal-constructor TypeError) — ctor objects report typeof
`object` on this build (measured base property, §83), so pins follow the
tree's Request/Response convention rather than asserting `function`;
open/has/delete/keys; idempotent open; put+match round trips (string +
Request, fresh-Response copies); matchAll ordering/filtering; ignoreSearch
hit/miss; method rules incl. ignoreMethod; Vary named hit/miss + ignoreVary;
Vary:* put rejections; add via stub (stub-request log proves transport use);
add 404 refusal; add POST refusal + no-fetch proof (stub count unchanged);
addAll atomicity; addAll Vary:*/206 refusals with nothing stored; non-GET and
non-http(s) rejections; put 206 rejection at the cache layer (ctor accepts
206 — recorded divergence); delete truth values; storage delete/has; keys
ordering/filtering/POST rules; cross-cache creation-order first-win;
cacheName targeting; detached-wrapper survival.
Worker-mediated / end-to-end (7): SW shape synthesis; worker install-put
readable from window caches (one map across realms); worker double-match
fresh copies (synthesis); navigation serves the install-cached entry;
out-of-scope and in-scope-silent-handler fall-through to the network;
byte-changed update reinstalls and keeps serving the cache (store outlives
the realm).

## Final gate

Full native Checks + ParityChecks, foreground, logged, same command shape as
the coordinator's gate script: Checks **exit 0 (3,948 ok / 0 CHECK FAILED;
§285, §286 and §287 pass lines all present)** — log
`cache-build-checks.log`; ParityChecks **exit 0** — log
`cache-build-parity.log` (both worktree-root, untracked). No known-flake
re-run was needed (no unrelated failure occurred).

## Design open questions

- O2: BOTH realms built (SW + window). Dedicated worker remains the named
  remainder (checklist row, carried).
- O3: existing realm bindings used as-is; SW Headers subset gap (no delete,
  iteration, guard) untouched — iteration gap carried as named remainder.
  Host-side header handling is plain C#, unaffected.
- O1: window gating at BindDocument on the bound URL. Refresh-point carried
  as named remainder (bindings are per-document today).
- Base defects 1 (plain-object FetchEvent.request — tolerated in RequestInfo),
  2 (lossy NewResponse — snapshotted around, never reused) and 4 (ctor
  RangeError vs spec TypeError — spec behaviour pinned at the cache layer)
  routed per the dispatch; defect 3 is the O3 gap above.

## Remaining gaps / decisions for Kavi (by name)

1. **Dedicated-worker `caches`** — carried named remainder (checklist).
2. **SW Headers iteration gap** — carried (O3).
3. **O1 refresh-point** — carried (revisit if bindings ever survive nav).
4. **Persistence/quota** — out of scope by design (storage programme).
5. **D2 window-add bridge** — implemented as skip-bridge for the context
   (= spec mode `none`, per the note's "i.e."). If wrong, the alternative is
   one line (fall back to the intercepting page bridge); say which.
6. **Base-stack defect (new, recorded not fixed): handler network-fetch +
   respondWith on NAVIGATION kills the process silently** — no managed
   trace, no CLR 1026 entry (bisected: in-scope miss + synthetic respond
   passes; any handler fetch+respond on navigation dies, URL-independent;
   out-of-scope navigation fine). §287's end-to-end pin routes around it the
   spec-literal way (conditional respondWith on hit, silence otherwise →
   plain-transport fall-through); handler-fetch-respond stays pinned for
   subresources (§286 async pin). Needs base-stack diagnosis (suspect:
   exception escaping a reverse-P/Invoke on the worker thread); changing
   interception/fetch-bridge behaviour is outside this surface.

## Files

Added: `src/Nct.Browser.Core/CacheStore.cs`, `plans/cache-storage-checklist.md`
(34 rows: 33 built, 1 carried remainder + findings note),
`cache-build-checks.log`, `cache-build-parity.log` (untracked logs).
Changed: `WorkerScope.cs`, `DomBindings.cs`, `JavaScriptCoreEngine.cs`,
`BrowserPageView.cs`, `ServiceWorkerRegistry.cs`, `Program.cs` (§287).

Checklist: `plans/cache-storage-checklist.md`

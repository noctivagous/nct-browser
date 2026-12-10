# Cache Storage — build checklist (Workers Remainder surface 1, Phase B)

Spec: W3C Service Workers CRD 2026-12-08, §5 (Caches).
Design of record: [cache-storage-design.md](cache-storage-design.md) (Phase A note).
Base: browser `candidate/workers-remainder` @ `52ef7ae` (stacked on
`candidate/service-workers` @ `bb1edde`), engine submodule @ `52e6b15`.
Baseline: coordinator Step-0 gate run on this exact tree (exit 0;
3,885 ok / 0 CHECK FAILED; §285 and §286 pass lines present; ParityChecks
exit 0; kevlar replay exit 0, settled els 1315) — recorded BY REFERENCE per
the coordinator addendum. Remaining Step-0 duty (native hash
`EB2ABB0F...D7DB` == sanctioned) verified at dispatch start: MATCH.

Status marks: `[x]` built + pinned, `[ ]` open, `[~]` partial/diverged
(recorded). Every row carries the design note's disposition (Q-section)
plus the Phase B coordinator rulings O1–O3 where they apply.

## Realm surface (design Q1; rulings O1, O2, O3)

- `[x]` SW §5.3 `self.caches` (WindowOrWorkerGlobalScope mixin): SW global
  (primary) + window (same store). Dedicated-worker global REMAINS the
  named remainder (waits on the workers-pilot fetch remainder; store is
  realm-agnostic so no later store change). Ruling O2: build BOTH realms.
- `[x]` Per-realm associated CacheStorage; `SameObject` for `caches`
  (cached wrapper per realm: per-`DomBindings` field, per-`WorkerScope`
  field; design Q1 binding shape).
- `[x]` SW §5.3.1 `caches` getter; SecureContext gating — SW realm:
  unconditional (a SW realm can only exist for a trustworthy script
  origin; registration already enforces). Window: only when the bound
  document URL is trustworthy (https-or-loopback), checked at
  `BindDocument` time where the bridges are installed (ruling O1, per
  design decision 6). REFRESH-POINT NAMED REMAINDER: bindings are
  per-document in the current architecture; if bindings ever survive a
  cross-origin navigation without recreation, gating is revisited then.
- `[x]` `Cache` / `CacheStorage` constructors present on both realms;
  direct construction throws `TypeError` (illegal constructor).

## Cache (design Q4)

- `[x]` SW §5.4 `Cache` interface + `CacheQueryOptions` defaults
  (`ignoreSearch`/`ignoreMethod`/`ignoreVary` all false).
- `[x]` SW §5.4.1 `match` (first-hit-or-`undefined`).
- `[x]` SW §5.4.2 `matchAll` (Request/string/omitted; non-GET → `[]`;
  insertion order; fresh copies).
- `[x]` SW §5.4.3–§5.4.4 `add`/`addAll`: prechecks; service-workers mode
  `none` (fetch through the `SkipServiceWorkers` bridge,
  `BrowserPageView.WorkerNetworkBridge`, never re-entering the
  registration); network error / non-ok status / 206 / `Vary: *` →
  `TypeError`; ATOMIC commit (one failure stores nothing).
  Transport supremacy: a cache never routes around a transport refusal
  (stub-hit counter pin proves the fetch rode the transport).
- `[x]` SW §5.4.5 `put`: scheme+GET; 206 → `TypeError`; `Vary: *` →
  `TypeError`; disturbed/locked check vacuous in this subset (Q3 a6 —
  recorded, bodies always fully buffered).
- `[x]` SW §5.4.6 `delete` (non-GET → `false`; truth values).
- `[x]` SW §5.4.7 `keys` (request snapshots in insertion order; filtering).

## Algorithms (design Q4; implemented once in `CacheStore.cs`)

- `[x]` Query Cache (storage-order scan; copies).
- `[x]` Request Matches Cached Item: method gate (entry methods always
  GET — the query side is gated); URL compare (ignoreSearch strips `?...`
  from BOTH sides; `#...` ALWAYS excluded; ordinal compare of the
  serialized absolute URLs); `Vary` (absent or ignoreVary → true; any
  field `*` → false — never matches; else every named field's combined
  value of the STORED request's headers must equal the QUERY request's;
  absent-on-both counts as equal).
- `[x]` Batch Cache Operations (validation incl. `InvalidStateError`
  within-batch duplicate rule, implemented literally; delete-remove +
  put replace-append; atomic backup-restore — single gate hold,
  validate-then-commit).

## CacheStorage (design Q4)

- `[x]` SW §5.5 `CacheStorage` + `MultiCacheQueryOptions.cacheName`;
  one name-to-cache map per origin; creation-ordered names; `open`
  idempotent (keeps position); `delete` + `open` moves to end
  (re-open creates at end); plain `Dictionary` NOT used (order-bearing
  structure).
- `[x]` SW §5.5.1 `match` (cacheName branch; otherwise iterate caches in
  CREATION order, first win) / §5.5.2 `open` / §5.5.3 `has` /
  §5.5.4 `delete` (detached wrappers keep working — wrappers reference
  the LIST, not the name) / §5.5.5 `keys`.

## Fetch-spec dependencies used

- `[x]` Request/Response constructor shapes, header-list combine
  (`", "`-join), ok-status, `Vary` field-values.

## NCT substrate (design Q2, Q3, Q5, Q7; rulings O3 + base-property record)

- `[x]` Store ownership/lifetime/disposal: `ServiceWorkerRegistry` owns
  one `CacheStore` (view lifetime, in-memory, dies with process);
  `BrowserPageView` threads it into the `BindDocument` chain and the
  worker-bridge-side construction; registry disposal ends its lifetime
  (managed heap, GC reclaims — no explicit zeroing, stated).
- `[x]` D1 (RECORDED DEVIATION, forced by the project graph): the design
  note files the store at `src/Nct.Browser.Rendering/CacheStore.cs`, but
  `Nct.Browser.Core` cannot reference `Nct.Browser.Rendering` (reference
  runs Rendering → Core only), while both realm bindings live in Core.
  The store is therefore implemented at
  `src/Nct.Browser.Core/CacheStore.cs` (namespace `Nct.Browser.Core`),
  following the CookieJar/WebStorage precedent (Core-owned store objects
  passed into `DomBindings`); ownership, lifetime, leaf-lock discipline
  and algorithms are exactly as designed. Only the file's project
  changes.
- `[x]` Leaf-lock rule: the store gate is taken only for short
  synchronous in-memory work; never a realm lock while holding it, never
  network I/O while holding it; worker-then-page lock order preserved.
- `[x]` Snapshot copy discipline: `put`/`addAll`-commit deep-copy in;
  `match`/`matchAll`/`keys` deep-copy out; no realm ever holds a live
  store reference (Cache wrappers hold the detached LIST handle by
  design — all entry access still goes through gated store methods that
  copy).
- `[x]` SW adapter (`Scope*State` ↔ snapshots; string absolutized against
  `scriptUrl`; fetch-event plain-object `{url, method, headers}` shape
  tolerated — recorded base property defect 1, routed per the note).
- `[x]` Window adapter (`HeadersState`/`RequestState`/`ResponseState` ↔
  snapshots; `ResolveRequestUrl` for strings).
- `[x]` Snapshot bypasses the lossy constructor path (recorded base
  property defect 2: `NewResponse` from a `Response` shares `Body` and
  drops headers) — the cache snapshots `ScopeResponseState` /
  `ResponseState` fields directly and mints realm objects from state,
  never via the Response-from-Response constructor.
- `[x]` Constructor divergence (recorded base property defect 4): the
  subset `Response` constructor throws `RangeError` outside 200–599 where
  the spec says `TypeError`. §287 pins assert the SPEC behaviour at the
  CACHE layer (the cache's own rejections: 206 → `TypeError`, etc.); the
  constructor naming stays a named checklist divergence, not a pin.
- `[x]` O3: cache-returned `Headers` use the existing realm bindings
  as-is. The SW realm's `Headers` subset gap (no delete/iteration/guard —
  design stop-report defect 3) is a PRE-EXISTING base property: §287 SW
  pins use only what the subset supports. Host-side header handling
  inside `CacheStore` is plain C# and unaffected. The iteration gap is a
  NAMED REMAINDER here. (Consequence: cache-minted SW wrappers are
  live-mutable; the store itself is still snapshot-safe.)
- `[x]` D2 (RECORDED ROUTING, flagged for Kavi confirmation): Q4 equates
  service-workers mode `none` with the `SkipServiceWorkers` bridge
  ("i.e. fetch through the `SkipServiceWorkers` worker bridge, never
  re-entering the registration"). BOTH realms' add/addAll therefore ride
  a skip-bridge for their context (SW: the existing worker `network`
  bridge, already skip; window: a skip-bridge for the same page context,
  threaded as an optional `BindDocument`-chain parameter, falling back to
  the page bridge when absent). Alternative (window add through the
  intercepting page bridge) is one line and fully reversible — say which
  if this routing is wrong.
- `[x]` Engine fence: none (host C# + `Nct.Browser.Core` /
  `Nct.Browser.Rendering` binding code only; no layout/paint/DOM-engine
  behaviour).
- `[x]` Persistence/quota: explicitly out of scope — in-memory only, no
  on-disk form, no quota surface, no `navigator.storage` implications
  (named remainder for the storage programme; no quota hooks or size
  counters in `CacheStore`).
- `[x]` Opaque responses unrepresentable in the ported subset (Q3 a5):
  falls out of existing transport behaviour (grant-less cross-origin
  fetch fails at the transport → `addAll` rejects `TypeError`), no
  special case; recorded subset limitation.
- `[ ]` Dedicated-worker `caches`: CARRIED NAMED REMAINDER (binding-only later
  work on the workers-pilot fetch remainder).

## Gates

- `[x]` Baseline: coordinator figures by reference (Step-0 items 2–3
  satisfied); native hash verified by builder (item 1): MATCH
  (`EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`).
- `[x]` Final: full native Checks + ParityChecks, foreground, logged;
  exit 0 / exit 0; 3,948 ok / 0 CHECK FAILED; §285 (§285 pass line),
  §286 (§286 pass line) and §287 (§287 pass line, 63 pins) all green.
  Log: `cache-build-checks.log`; parity log: `cache-build-parity.log`
  (worktree root, untracked).
- `[x]` Checks §287 pins 1–22 per the design note's Checks shape:
  63 Check() sites, all green — 56 page-direct, 7 worker-mediated or
  end-to-end (SW shape synthesis, shared-map page-read, worker
  double-match synthesis, 4 navigation end-to-end pins + update
  companion). Realm-level vs end-to-end placement is stated per pin in
  the stop-report.

## Build findings (detail in stop-report-cache-build.md)

- Base-stack defect recorded (not fixed): a service-worker fetch
  handler that network-fetches and respondWiths during a NAVIGATION
  kills the process silently (no managed trace, no CLR 1026 entry).
  Bisected with DIAG/DIAG2 pins. The §287 end-to-end pin routes around
  it the spec-literal way (conditional respondWith on hit; silence
  otherwise → plain-transport fall-through). Handler-fetch-respond
  stays pinned for subresources (§286 async pin, §287 worker
  double-match pin).
- Constructor objects report typeof `object` on this JavaScriptCore
  build (measured base property, Checks §83): §287 shape pins assert
  presence via `instanceof` + illegal-constructor `TypeError`, matching
  the tree's Request/Response convention.

# Cache Storage — design note (Workers Remainder surface 1, Phase A)

Programme: MC Workers Remainder, surface 1. Design only — no code, no
checklist file, no Checks. Phase B builds from this note and owns
Checks §287 (verified free: `src/Nct.Browser.Checks/Program.cs` carries
§285 at line 20763 and §286 at line 20886, and no `287:` pin exists).

Base (confirmed 2026-12-09, unchanged throughout this read-only pass):

- Browser worktree `C:\Users\jprat\Documents\GitHub\nct-browser-workers-rem`,
  branch `candidate/workers-remainder`,
  HEAD `8961dc5ed59aa5a1c6a26a450d54d366aa44f1` (service-workers candidate,
  stacked on workers-pilot `b7977dc`).
- Engine submodule `external/nct-layout-engine`, branch
  `candidate/workers-remainder`, gitlink `52e6b15e05e5056d3672ca89d99ac533e1b2f76e`.
- Tree clean (`git status --short` empty apart from the ignored
  workspace-local staging entries).

Spec texts read (sources of truth, live on 2026-12-09):

- W3C Service Workers CRD 2026-12-08, §5 (Caches) in full: §5.1
  constructs, §5.3 `self.caches`, §5.4 `Cache` + `CacheQueryOptions`,
  §5.4.1–§5.4.7 method steps, Query Cache, Request Matches Cached Item,
  Batch Cache Operations, §5.5 `CacheStorage` + `MultiCacheQueryOptions`,
  §5.5.1–§5.5.5. Verified from the live spec (HTTP 200): `Cache` and
  `CacheStorage` are both `[SecureContext, Exposed=(Window,Worker)]`;
  `caches` is a `WindowOrWorkerGlobalScope` mixin attribute; the user
  agent creates one `CacheStorage` per `Window` / `WorkerGlobalScope`
  representing the origin's name-to-cache map (spec: via the storage
  bottle map for `"caches"` — NCT has no storage programme yet, so this
  maps to an in-memory per-origin map, see Q5).
- WHATWG Fetch as referenced by those algorithms (request method / header
  list / body; response status / header list / body; `Vary` semantics;
  `combined value` of a header; ok-status; `service-workers mode`).

---

## Q1. Realm surface

**Per spec exposure.** `caches` reaches every NCT realm kind in
principle: `Window` plus all of `Worker` (dedicated, shared, service).
`Cache` / `CacheStorage` are `(Window,Worker)`-exposed, `SecureContext`-gated.

**Per what NCT's realms can host today.** The three realm kinds differ:

- Service-worker realm (`WorkerScope` service branch): full substrate.
  `Request` / `Response` / `Headers` classes plus worker `fetch()` are
  bound in `InstallGlobals` (`src/Nct.Browser.Core/JavaScript/WorkerScope.cs`,
  response/request/headers classes ~lines 436–458, `fetch` global line 458).
- Window realm (`DomBindings`): full substrate. `InstallFetchApi`
  (`src/Nct.Browser.Core/JavaScript/DomBindings.cs:4006`) binds
  `NctHeaders` (get/has/set/append/delete/keys/values/entries/forEach,
  lines 4008–4020), `NctRequest` (method/url/headers/mode/credentials/
  redirect/cache/referrer/integrity/keepalive/duplex/signal/body/bodyUsed,
  lines 4021–4036+) and `NctResponse`, plus page `fetch()`.
- Dedicated-worker realm (`WorkerScope` non-SW branch): no substrate.
  The non-service branch of `InstallGlobals` installs no fetch types at
  all, and the workers-pilot checklist names worker-initiated
  `fetch`/`Request`/`Response`/`Headers` as its own remainder
  (`plans/workers-pilot-checklist.md`, line 63). There is nothing for
  cache entries to be built from or returned as on that realm.

**Decision.** Phase B binds `caches` (+ `Cache` / `CacheStorage` classes)
on two realms: the **service-worker global** (primary — this remainder's
home use-case is install-time caching and fetch-handler serving) and the
**window** (same store, substrate already present, needed both for
window-driven pins and for the cross-realm shared-map pin in Q6).
The **dedicated-worker global is the named remainder**: exposing
`caches` there waits on the workers-pilot fetch remainder, not on this
programme. That later work is binding-only — the store designed in Q2 is
realm-agnostic, so no store or algorithm change will be needed then.

**Binding shape (existing pattern, no invention).** Both realms follow
the pattern already in the tree:

- Service-worker realm: new `NctWorkerCache` / `NctWorkerCacheStorage`
  classes via `WorkerScope.CreateClass` (the same call used for
  `NctWorkerResponse`/`NctWorkerRequest`/`NctWorkerHeaders`), constructor
  scope tracking via the existing `constructorScopes`/`constructorGate`
  tables, a `caches` global object installed in the `serviceWorker`
  branch of `InstallGlobals` (the same place the `clients` object and
  `skipWaiting` are installed), promise settlement via the
  executor-captures-resolve/reject pattern of `ScopeFetchCall` /
  `FetchExecutor` (`WorkerScope.cs` lines 588–594, 1441–1451), and
  `JSValueProtect`/`hostObjects` lifetime handling as for existing host
  objects (released in `ReleaseRealm`).
- Window realm: new `NctCache` / `NctCacheStorage` classes via the
  `CreateClass` + `MakeHostFunction` machinery used for
  `NctServiceWorkerContainer` / `NctServiceWorkerRegistration`
  (`DomBindings.cs` `InstallServiceWorkers`, line 22453), a `caches`
  global installed where `InstallServiceWorkers` runs, promise settlement
  via the existing `NewPromise` / `SwPromiseCalls` helpers (lines
  22819–22894). `SameObject` for `caches`: cache the wrapper per realm
  (per-`DomBindings` field like `swContainerObject`; per-`WorkerScope`
  field) and return the same object.

**Files the build adds.** One: `src/Nct.Browser.Rendering/CacheStore.cs`
— the host store plus snapshot structs and the match/query/batch
algorithms (all plain C#, no JS interop).

**Files the build touches.**

- `src/Nct.Browser.Core/JavaScript/WorkerScope.cs` — SW-realm `Cache` /
  `CacheStorage` classes, the `caches` global, request/response snapshot
  adapters for `Scope*State`, `add`/`addAll` fetch legs on the existing
  `network` bridge.
- `src/Nct.Browser.Core/JavaScript/DomBindings.cs` — window `Cache` /
  `CacheStorage` classes, the `caches` global (installed where
  `InstallServiceWorkers` runs, gated per Q1-secure-context below),
  snapshot adapters for the window `RequestState` / `ResponseState` /
  `HeadersState` types.
- `src/Nct.Browser.Rendering/ServiceWorkerRegistry.cs` — owns the
  `CacheStore` instance (see Q2), threads it into `CreateRealmAsync` →
  `WorkerScope.CreateServiceWorker`.
- `src/Nct.Browser.Rendering/BrowserPageView.cs` — passes the store into
  the `BindDocument` call chain (line 4306, same position as the
  `CookieJar`/`WebStorage` object references — precedent for passing a
  store object rather than a bridge), and into `WorkerNetworkBridge`-side
  construction; disposes with the view (line 7255 area, alongside the
  registry).
- `src/Nct.Browser.Checks/Program.cs` — Phase B's §287 only.

`WorkerBridges.cs` (`IServiceWorkerBridge`) does **not** change: realm
promise settlement stays realm-local (Q2), and the store reference
travels the same way `CookieJar`/`WebStorage` already do — as an object,
not a bridge method.

**Secure-context gating (decision with evidence).** Spec marks all three
surfaces `SecureContext`. NCT's established trustworthy-origin rule is
https-or-loopback (`ServiceWorkerRegistry.ValidateScopePair`). The build
exposes `caches` on the SW realm unconditionally (a SW realm can only
exist for a trustworthy script origin — registration already enforces
it) and on the window only when the bound context's URL is trustworthy,
checked at `BindDocument` time where the bridges are installed. Whether
bindings can ever survive a cross-origin navigation without recreation
is recorded as open question O1 rather than guessed at.

---

## Q2. Host store

**Owner: the `ServiceWorkerRegistry`.** Three facts from the registry's
shape force this:

1. Lifetime must be the view's, not any realm's. Spec §5.2: caches do
   not disappear when the worker script updates — but NCT's update path
   disposes the old `WorkerScope` realm outright (`UpdateAsync` disposes
   `existing.Realm`). A store living in `WorkerScope` would lose caches
   on every update. The registry already owns exactly the view-lifetime,
   in-memory, dies-with-the-process posture (`ServiceWorkerRegistry.cs`
   lines 13–26; `Dispose` tears every scope down), which the
   service-workers checklist blesses for registrations (checklist line
   71–72) and which this design reuses verbatim for caches.
2. Keying is origin-scoped, orthogonal to scopes. Registrations are keyed
   by scope; the spec's name-to-cache map is keyed by origin then name.
   The registry is still the right home: it is the view's only
   worker-domain object, it already serialises origin comparison
   (`SameOrigin`) and scope arithmetic, and it already disposes with the
   view.
3. Both threading domains already meet there. The registry's `gate`
   serialises short dictionary operations today; the store adds one more
   short-op map behind the same discipline (or its own private gate —
   build's choice; the lock-order rule below is what matters).

Concretely: `ServiceWorkerRegistry` constructs and owns a `CacheStore`;
`BrowserPageView` reaches it for the `BindDocument` path and disposes it
with the registry. (A view-owned sibling instead of registry-owned is
equivalent; the registry is chosen so cache lifetime, disposal, and the
in-memory posture stay in one documented place.)

**Keying.** Origin string (`scheme://authority`, lower-cased host, the
registry's `SameOrigin` notion) → ordered cache-name map → insertion-ordered
request-response list. Two ordered collections, both load-bearing:

- The name→cache map must preserve **creation order** (spec §5.5.1 and
  §5.5.5 iterate the map in insertion order; `open` of an existing name
  keeps its position, `delete` + `open` moves it to the end). A plain
  `Dictionary` does not guarantee this — the build uses an order-preserving
  structure (e.g. `List<(name, list)>` with a side index, or
  `OrderedDictionary`).
- Each request-response list is a `List<CachedEntry>` in insertion order
  (`put` appends after removing prior hits; `delete` removes hits).

**Origin per realm.** SW realm: the script origin — `WorkerScope` already
carries it (`pageOrigin`, set to `PageOrigin.Serialize(scriptUri)` at
`CreateServiceWorker`). Window: the bound document's origin at
`BindDocument` time. Cross-origin access is impossible by construction:
neither realm ever names an origin; each realm only ever sees its own.

**Lifetime.** In-memory, dies with the process. Bodies held as `byte[]`
in-process. Stated plainly, no quota, no eviction, no persistence (Q5).

**Thread-safety shape (WorkerBridges pattern).** The service-worker realm
runs on its own thread; the window realm runs on the page engine thread;
both call into the one store. Rules:

- The store's gate is a **leaf lock**: take it only for short,
  synchronous, in-memory map/list work; never take a realm lock
  (`created.SyncRoot`, the page engine gate) while holding it, and never
  perform network I/O while holding it. This mirrors the existing
  discipline: `CompleteFetch` never takes the worker gate from the page
  side — the bridge completion lands on the page queue and re-enqueues
  into the worker `inbox` lock-free (`WorkerScope.cs` lines 1404–1413).
- Realm entry points copy across the boundary under the gate and never
  hand out live references: `put`/`addAll`-commit deep-copy snapshots
  in; `match`/`matchAll`/`keys` deep-copy snapshots out. No realm ever
  holds a reference the store can mutate.
- No cross-thread hop is needed for pure store ops: `open`/`has`/
  `delete`/`keys`/`match`/`matchAll`/`put`/`delete`-entries execute
  synchronously on the calling realm's thread under the gate, and the
  realm settles its own promise on its own thread (SW: worker thread via
  the `ScopeFetchCall`-style executor capture; window: page thread via
  `NewPromise`/`ResolvePromise`). Only `add`/`addAll`'s fetch leg is
  async: it rides the existing `IPageNetworkBridge.Fetch` from the worker
  thread exactly like `StartFetch`, and the bridge completion re-enqueues
  into the worker `inbox` + `Signal()` exactly like `CompleteFetch`; the
  gated commit then happens on the worker thread. One lock order
  everywhere: realm gate only, store gate only as a leaf — the same
  worker-then-page order the fetch bridge already observes.

---

## Q3. Keying against Request/Response

**Stored entry.**

- Request snapshot: absolute URL string, upper-cased method, header list
  (names lower-cased, order and duplicates preserved — duplicates matter
  for `combined value`).
- Response snapshot: status int, statusText string, header list (same
  form), body `byte[]` copy, final URL string (for information; matching
  never consults it).

**Copy discipline.** What is copied: everything, at both edges. `put`
and the `addAll` commit deep-copy the request (URL/method/headers) and
the response (status/headers/body bytes) under the gate. Every
`match`/`matchAll` return and every `keys` element is a fresh copy minted
into fresh realm objects (fresh `Response` + fresh `Headers`,
`immutable`-equivalent — see gap (a4)). Rationale: the spec returns
copies (`Query Cache` step 5 copies both sides; `matchAll` wraps copies
in new objects), and NCT's subset bodies are mutable `byte[]`, so sharing
would let one realm's read corrupt another's entry.

**(a) What the ported types lack that the cache algorithms need.**

1. No `Headers` iteration on the SW realm (`WorkerScope` headers class
   binds only get/has/set/append). `Vary` evaluation needs only `get`
   (present, and it already joins with `", "` — the spec's combined
   value), so matching works; but cache-returned `Headers` cannot offer
   keys/values/entries. Either the build adds iteration to the SW
   `Headers` class (small, same-file) or records its absence as a subset
   gap. The window `NctHeaders` already has the full set.
2. No response `clone()` and lossy Response-from-Response construction:
   `NewResponse` from a `Response` source **shares the `Body` array and
   drops headers**. The cache must never snapshot via that path — it
   snapshots `ScopeResponseState` fields directly (status/headers/bytes)
   host-side. Recorded so Phase B does not reuse the constructor.
3. No `guard` concept on SW headers (window `HeadersState` has
   `"request"`/`"response"` guards). Cache-returned objects are
   spec-`immutable`. The build either adds a frozen flag to
   `ScopeHeadersState` (set at cache-return time; `set`/`append` then
   throw `TypeError`) or records live-wrappers as a named subset
   divergence. Recommended: the flag — it is a few lines in the same
   file and prevents a cache entry's headers being mutated through a
   previously returned wrapper. (The store itself is still safe: it holds
   snapshots, not wrappers.)
4. Status range: the subset `Response` constructor throws `RangeError`
   outside 200–599, while spec `put` rejects only 206. Transport-provided
   statuses are ints that in practice fall in range; a stub returning an
   out-of-range status would surface as construction-time `RangeError`
   rather than put-time `TypeError`. Edge case, recorded; no design
   impact.
5. Response `type` is always `"basic"`, `redirected` always false:
   opaque (no-cors) responses are unrepresentable. A cross-origin
   no-cors `addAll` therefore cannot produce an opaque entry — in this
   subset the worker `fetch` is cors-mode (`StartFetch` builds
   `PageFetchRequest` with mode `"cors"`), so a grant-less cross-origin
   fetch fails at the transport and `addAll` rejects `TypeError`. Falls
   out of existing behavior; recorded as a subset limitation, not a
   special case.
6. Body model: bytes are always fully buffered; there is no
   disturbed/locked state. Spec `put`'s disturbed/locked rejection
   (§5.4.5 step 8) is vacuous here — the build skips it openly, and the
   `addAll` processResponse/processResponseEndOfBody split collapses to
   "on bridge completion, validate then commit" (bridge results are
   already complete).
7. The fetch event's `request` is a **plain object, not a `Request`
   instance** (`DispatchFetchEvent`, `WorkerScope.cs` lines 1746–1766 —
   base-stack property, see stop report). `RequestInfo` normalization in
   the cache code must therefore accept three shapes: a realm `Request`
   instance, a URL string, and the fetch-event plain-object shape
   (`{url, method, headers-as-record}`); the third is an NCT-subset
   tolerance, recorded as such. (Alternative: mint real `Request`
   objects in `DispatchFetchEvent` — offered as a build option, not
   mandated.)

**(b) The candidate/fetch-api dependency.** The Fetch sweep's
`candidate/fetch-api @ 70305e6` worktree
(`C:\Users\jprat\Documents\GitHub\nct-browser-fetch-api`, read-only
reference — nothing imported) carries `checklist-fetch-api.md` at its
root and richer page-realm value types: `RequestState` / `ResponseState`
(`ResponseState.FromResult`), `RequestHolder` / `ResponseHolder`, the
`NctHeaders` class and `FetchHeaderRules.cs`. That candidate is NOT in
this base and integrates on its own track.

The insulation is structural, not promised: the cache algorithms in
`CacheStore.cs` operate only on the snapshot structs
(`RequestSnapshot`/`ResponseSnapshot` — url, method, header get/combined-value,
body bytes). Each realm owns a thin adapter at its boundary
(SW `Scope*State` ↔ snapshots today; window `HeadersState`/`RequestState`
↔ snapshots today). When fetch-api integrates, its types replace the
window-realm **adapter only** — the store, the algorithms, and the SW-realm
adapter are untouched. That is the type-level swap: nothing in `CacheStore`
names `ScopeResponseState`, `RequestState`, or any future fetch-api type.
The fetch-api checklist rows that would supersede the ported types are its
Request/Response class + Body-mixin rows (constructor steps, `clone`,
guards, `extract`); until then the ported subset above is the substrate.

---

## Q4. Match semantics (as the build implements)

Implemented once, in `CacheStore.cs`, against snapshots; both realms call
it. All section numbers are W3C Service Workers CRD 2026-12-08 §5.

**Request normalization (`RequestInfo`).** `Request` instance → inner
snapshot (method gate below applies); string → construct a `Request`
through the realm's own constructor path (throw → reject the promise);
fetch-event plain object → tolerant shape (Q3(a7)). absolute-URL
resolution uses the realm's base (SW: script URL — `NewRequest` already
resolves against `scriptUrl`; window: document base).

**`matchAll` (with request, §5.4.2).** Request-object query with
non-`GET` method and `ignoreMethod == false` → resolve `[]` (no error).
String query that fails construction → reject. Otherwise run Query Cache
over the cache's list in **insertion order**, return a fresh `Response`
(+ fresh `Headers`) per hit. Omitted request → fresh copies of **all**
responses in insertion order.

**`match` (§5.4.1).** `matchAll` first hit, else `undefined`.

**Query Cache.** For each entry in storage order, apply Request Matches
Cached Item; collect copies of (request, response) pairs.

**Request Matches Cached Item.**

1. Method gate: query method non-`GET` with `ignoreMethod == false` →
   false. (Entry-side methods are always `GET` — `put`/batch enforce it
   — so gating the query is the observable behavior.)
2. URL: strip query from **both** URLs iff `ignoreSearch`; compare with
   fragments always excluded (URL equality, fragment-insensitive). NCT
   mapping: compare serialized absolute URLs after removing `?...`
   (when `ignoreSearch`) and `#...` (always). The tree's `UrlModel.cs`
   is the probable comparison substrate; the build confirms or hand-rolls
   the two strip operations — both trivially testable.
3. `Vary`: response has no `Vary` header, or `ignoreVary` → true.
   Otherwise split the `Vary` value on commas (trim; names compared
   lower-cased): any field `*` → false (**never matches**); else every
   named field's combined value (spec header-list combine ≡ NCT
   `Headers.get` `", "`-join) from the **stored request's** headers must
   equal that from the **query request's** headers, else false. All equal
   → true. Absent-on-both counts as equal (both combines are empty).

**`delete` (§5.4.6).** Non-`GET` Request-object query with
`ignoreMethod == false` → resolve `false`. Else Batch with a single
`delete` op (+ options) → resolve `true` iff anything was removed.

**`keys` (§5.4.7).** Non-`GET` Request-object query with
`ignoreMethod == false` → resolve `[]`. Else Query Cache hits (or all
entries when omitted) → fresh `Request` (+ fresh `Headers`) per hit, in
**insertion order**.

**Batch Cache Operations (atomic).** Validate-then-commit under one gate
hold, with the spec's `backupCache` restore on throw: unknown op type →
`TypeError`; `delete` with non-null response → `TypeError`; op whose
request+options already hits `addedItems` → `InvalidStateError`
(spec's within-batch duplicate rule — the build implements it literally);
`put` with non-http(s) scheme, non-`GET` method, or non-null options →
`TypeError`; null `put` response → `TypeError`. `delete` removes all
Query hits (with options). `put` removes prior hits from a no-options
Query (fragment-insensitive same-URL replacement) and appends. Result
list returns the removed/affected pairs for `delete`'s truth value.

**`put` (§5.4.5).** String-or-Request normalization (throw → reject);
scheme must be http(s), method must be `GET` (else `TypeError`); status
206 → `TypeError`; `Vary: *` anywhere in the response's `Vary` value →
`TypeError`; disturbed/locked check vacuous in this subset (Q3(a6)).
Clone-then-commit via single-`put` Batch (gets atomicity and
replace-semantics for free).

**`add` (§5.4.3).** `addAll` of one, returning `undefined`.

**`addAll` (§5.4.4).** Pre-pass over `Request`-object inputs:
non-http(s) scheme or non-`GET` method → reject `TypeError` (string
inputs skip this pass but are checked per-URL next). Per URL: construct
(throw → reject); recheck scheme (→ reject `TypeError`); set
service-workers mode `none` — i.e. fetch through the
`SkipServiceWorkers` worker bridge (`BrowserPageView.WorkerNetworkBridge`),
never re-entering the registration (**transport supremacy**: a cache
`add` is fetched, never synthesized, and still subject to the checked
transport's gates — a transport refusal fails the `add`). Fetch all
(parallel, like the spec's in-parallel substeps); per response: network
error / non-ok status / 206 / `Vary: *` → reject `TypeError` (and abort
the sibling fetches — with NCT's one-shot bridge completions this means
ignoring late completions, not cancelling the transport). Only when every
response is validated, commit **all** pairs in one gated Batch — one
failure stores nothing (atomicity). Full bodies are already buffered by
the bridge, so the spec's "commit when the body is fully received" note
holds by construction.

**`CacheStorage.match` (§5.5.1).** With `options.cacheName`: that cache's
`match`, or `undefined` when absent. Without: iterate caches in
**creation order**, first hit wins (chained match per cache, in order —
the build may short-circuit synchronously since the store is in-memory;
the chaining is unobservable).

**`CacheStorage.open/has/delete/keys` (§5.5.2–§5.5.5).** `open` returns
the existing list's wrapper or creates+appends (quota-exceeded branch
does not exist — Q5); `has` exact-name membership; `delete` removes the
whole list (`true`) or resolves `false`, and existing `Cache` wrappers
keep working against their detached list (spec note — falls out if
wrappers hold a list reference rather than re-looking-up by name:
**wrappers must reference the list, not the name**); `keys` names in
creation order.

**MultiCacheQueryOptions** (`cacheName` member) is supported on
`CacheStorage.match` per §5.5.1 branch 1.

---

## Q5. Quota/eviction honesty

The store is a managed heap object graph: per entry, one request
snapshot (strings + small header list), one response snapshot (status,
headers, one `byte[]`). No quota, no eviction, no `navigator.storage`
accounting, no persistence, no cross-process sharing. `delete` drops the
references; the GC reclaims (no explicit zeroing — stated, not
implied). This is the same in-memory posture the checklist already
accepts for registrations, extended to bodies. The absences are a named
remainder for the storage programme (on-disk form per the checklist's
own note; quota policy belongs there too) — not a silent gap. The design
deliberately puts no quota hooks or size counters in `CacheStore` that
would pretend at enforcement; if the storage programme later needs
accounting, it can sum `byte[].Length` over snapshots through a
read-only enumeration the build may add then.

---

## Q6. Checks shape (Phase B owns §287)

Section number 287, file `src/Nct.Browser.Checks/Program.cs`, following
the §286 template: `MiniHttpServer` stubs + `BrowserPageView` +
`SW286`-style poll helper (`Evaluate("window.__x")` + `PumpScriptTasks`
loop). Two observation channels, and the note tells Phase B which pins
use which:

- **Page-direct** (window `caches`, no worker): drive entirely from page
  script via `Evaluate` — fastest, covers the whole `CacheStorage` /
  `Cache` surface except worker-initiated `add` and the SW-handler path.
- **Worker-mediated** (SW `caches`): the SW global has no
  `postMessage` (`WorkerScope` SW branch installs none), so worker-side
  results surface by **synthesis** — the worker script answers a stub
  fetch with `respondWith(new Response(...))` encoding the assertion
  outcome, exactly as §286's `/a/sync` pin does
  (`events.join(',')`). Additionally, the **shared-map pin** below lets
  the page read worker-written entries through window `caches` on the
  same origin — proving one name-to-cache map across realms.

Pin list (each `Check(..., "287: ...")`; every rejection pin asserts the
error *name*):

1. `caches` shape on the SW global: `open`/`has`/`delete`/`keys`/`match`
   functions; `Cache` and `CacheStorage` constructors present.
2. `caches` shape on window (page-direct), same assertions.
3. `open` creates; `has` true; `has` unknown false; `keys` lists in
   creation order across two opens.
4. `open` idempotent: two wrappers, one list — `put` through one is
   `match`able through the other (shared-list pin).
5. Shared-map pin: worker `put`s in install, page reads via window
   `caches.match` on the same origin (proves one map across realms).
6. `put` + `match` round trip (string URL and `Request` forms); `match`
   miss → `undefined`.
7. `matchAll` with and without request; insertion order of multiple puts.
8. `ignoreSearch` hit and miss pair.
9. Method rules: non-`GET` `put` → `TypeError`; `POST`-constructed query
   `match` → `undefined`; `ignoreMethod: true` → hit; `delete` with
   `POST` query → `false`, with `ignoreMethod` → `true`.
10. `Vary` cases: `put` response with `Vary: Accept-Language`; same-header
    query hits; different-header query misses; `ignoreVary: true` hits.
11. `Vary: *` `put` → `TypeError`. (The match-time `*` branch is
    unreachable through the public surface since `put`/`addAll` both
    reject `Vary: *` — pinned by the rejection; recorded as
    covered-by-construction, not silently skipped.)
12. `add` through the stub fetcher (stub hit counter proves the fetch
    rode the transport); `add` of a 404 URL → `TypeError`.
13. `addAll` atomicity: one good + one 404 URL → rejects AND the good URL
    is absent afterwards (nothing stored).
14. `addAll` with a `Vary: *` response → rejects, nothing stored; with a
    206 response → rejects, nothing stored.
15. Non-`GET` and non-http(s) rejections: `put(new Request(url,
    {method:'POST'}))`, `put('ftp://…')`, `add('data:…')` → `TypeError`
    each, with no fetch attempted (stub counter unchanged — transport
    supremacy pin).
16. 206 `put` (constructed `Response` with `{status: 206}`) →
    `TypeError`.
17. `delete` truth values: existing → `true`, repeat → `false`;
    `CacheStorage.delete` unknown name → `false`, known → `true` with
    `has` false after.
18. Fresh-Response-on-match: `match` twice; consume the first body via
    `text()`; the second still resolves the full bytes (proves copy, not
    shared reference). Page-direct and worker-mediated variants.
19. `Cache.keys` insertion order of request snapshots; `keys(request)`
    filtering; non-`GET` query → `[]`, `ignoreMethod` → hits.
20. Cross-cache `caches.match` ordering: same URL in cache `a` then `b`
    → `a`'s body; after `delete('a')` → `b`'s body. (Correction to the
    brief's wording: the spec defines no `CacheStorage.matchAll` —
    verified in §5.5 IDL, which lists only
    match/has/open/delete/keys — so the cross-cache ordering pin targets
    `caches.match`.)
21. End-to-end (worker-mediated): register → `caches.open` + `put` inside
    `install` via `waitUntil` → fetch handler serves from cache →
    navigation renders the cached body; uncached URL falls through to
    the network. Companion: update (byte-changed script) keeps serving
    the cache (proves the store outlives the realm — Q2.1).
22. Detached-wrapper pin: `open('d')`, `put`, `delete('d')`, then the old
    `Cache` wrapper still `match`es its entry (spec §5.5.4 note).

---

## Q7. Boundaries

- **Engine (`nct-layout-engine`): none.** The whole surface is host C#
  plus binding code in `Nct.Browser.Core` / `Nct.Browser.Rendering`. No
  layout, paint, or DOM-engine behavior is involved. No boundary finding.
- **New thread: none.** Pure store ops run synchronously on the calling
  realm's thread; `add`/`addAll` reuse the existing worker-thread +
  page-queue + `inbox` machinery. No new thread, no new pump.
- **Persistence/quota: explicitly out of scope**, remainder of the
  storage programme (Q5). No on-disk form is designed here.
- **Opaque responses:** unrepresentable in the ported subset (Q3(a5)) —
  falls out of existing transport behavior, no special case, recorded as
  a subset limitation.

---

## Phase B checklist skeleton

Phase B expands each row spec-first into `plans/cache-storage-checklist.md`
(status `[x]`/`[ ]` + spec section + NCT mapping, per the
service-workers-checklist convention). Rows:

- [ ] SW §5.3 `self.caches`: WindowOrWorkerGlobalScope mixin; per-realm
  associated CacheStorage; SameObject wrapper.
- [ ] SW §5.3.1 `caches` getter; SecureContext gating (SW: always;
  window: trustworthy-origin at bind, per O1).
- [ ] SW §5.4 `Cache` interface + `CacheQueryOptions` defaults
  (all false).
- [ ] SW §5.4.1 `match` (first-hit-or-undefined).
- [ ] SW §5.4.2 `matchAll` (Request/string/omitted; non-GET→`[]`;
  insertion order; fresh copies).
- [ ] SW §5.4.3–§5.4.4 `add`/`addAll` (prechecks; service-workers
  mode none via `SkipServiceWorkers` bridge; error/!ok/206/Vary:*
  → `TypeError`; atomic commit; transport supremacy).
- [ ] SW §5.4.5 `put` (scheme+GET; 206; Vary:*; disturbed/locked
  vacuous — recorded).
- [ ] SW §5.4.6 `delete` (non-GET→`false`; truth values).
- [ ] SW §5.4.7 `keys` (snapshots in insertion order; filtering).
- [ ] Query Cache algorithm (storage-order scan; copies).
- [ ] Request Matches Cached Item (method gate; ignoreSearch both-side
  strip; fragment always excluded; Vary absent/ignoreVary/*; named-field
  combined-value compare of stored-vs-query request headers).
- [ ] Batch Cache Operations (validation errors incl. InvalidStateError
  duplicate rule; delete/remove + put/replace-append; atomic
  backup-restore).
- [ ] SW §5.5 `CacheStorage` + `MultiCacheQueryOptions.cacheName`;
  one-per-origin map; creation-ordered names.
- [ ] SW §5.5.1–§5.5.5 `match` (incl. cacheName branch + creation-order
  first-win) / `has` / `open` (idempotent, keeps position) / `delete`
  (detached wrappers keep working) / `keys`.
- [ ] Fetch-spec dependencies used: Request/Response constructor shapes,
  header-list combine, ok-status, `Vary` field-values.
- [ ] NCT substrate rows: store ownership/lifetime/disposal; leaf-lock
  rule; snapshot copy discipline; SW + window adapters; dedicated-worker
  remainder; engine fence (none); quota/persistence remainder.
- [ ] Gates: Checks §287 pins 1–22 above.

## Open questions for Kavi

- **O1. Window `caches` gating refresh point.** The design gates window
  exposure at `BindDocument` time on the bound URL (https-or-loopback).
  If bindings can ever survive a cross-origin navigation without
  recreation, the build needs a refresh point (wherever the controller
  state is re-observed) — confirm the recreation assumption or name the
  point.
- **O2. Phase B scope: SW + window together, or SW first?** The note
  recommends both (shared store, both substrates present), with
  dedicated-worker explicitly remaindered. If machine budget argues
  otherwise, SW-global-only still satisfies the remainder row, and window
  follows without store changes.
- **O3. Cache-returned Headers mutability.** Recommended: a frozen flag
  on SW `ScopeHeadersState` for cache-minted wrappers (`set`/`append`
  → `TypeError`, mirroring spec `immutable`). Accept, or record
  live-wrappers as an accepted subset divergence?

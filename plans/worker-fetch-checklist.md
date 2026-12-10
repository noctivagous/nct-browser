# Checklist — Worker-realm fetch (Workers Remainder surface 5)

Base: candidate/workers-remainder @ 0beee5a (on candidate/service-workers @ bb1edde),
engine 52e6b15. Reference: candidate/fetch-api @ f212048 (read-only worktree;
checked out at 70305e6, read via `git show f212048:` — the §5.4 reset correction
and wire-pin rebase are the delta).

## 1. Dedicated-worker realm in THIS tree (the gap)

- `WorkerScope(serviceWorker: false)` installs NO fetch surface: `InstallGlobals`
  returns early at the `if (!serviceWorker) return;` line (WorkerScope.cs:475).
  Confirmed absent on the dedicated global: `fetch`, `Request`, `Response`,
  `Headers` (also absent: `caches`, `Cache`, `CacheStorage` — those are §287,
  SW-only by design).
- The dedicated ctor takes no network bridge (`network: null`); `StartFetch`
  on a bridgeless realm would take the `RejectedFetchPromise` path (never
  reachable — the global is absent).
- Globals installation surface to extend: `InstallGlobals` + the
  response/request/headers class fields + `ReleaseRealm` (class release is
  already `serviceWorker`-gated; must extend to the dedicated realm once it
  owns classes) + `constructorScopes`/`scopeContexts` maps (already keyed per
  scope; `scopeContexts` registration is `serviceWorker`-gated — check before
  reuse).
- Pilot remainder text (WorkerScope.cs doc comment) names exactly this gap:
  "worker-initiated fetch/Request/Response/Headers (needs a thread-safe
  bridge design of its own)".

## 2. Service-worker realm in THIS tree (the built surface)

Value types (WorkerScope.cs ~592–925, settlement ~1642–1711, ~2314–2380):

- Headers: `get/has/set/append` only — NO `delete`, NO iteration
  (keys/values/entries/forEach), NO `getSetCookie`. Name check is form-only
  (`IsValidHeaderName`); NO guard model — forbidden request names are NOT
  dropped, response-guard names (set-cookie) NOT dropped, `request-no-cors`
  and `immutable` guards do not exist. Init fill: from a Headers object
  (copies entries verbatim) or a record (Object.keys; invalid names skipped
  silently); non-object inits ignored.
- Request: `url/method/headers/mode` getters only (`mode` hardcoded
  `"same-origin"`). No credentials/cache/redirect/referrer/integrity/
  keepalive/duplex/signal/destination/body getters, no `clone()`. Method is
  uppercased unconditionally (no six-method normalisation, no forbidden-method
  throw — `CONNECT` etc. pass). URL: validated for resolvability against the
  script URL but stored UNRESOLVED (raw input string). No credentials-bearing
  URL throw. No only-if-cached rule. Body: string-only (UTF-8). No
  disturbed-body tracking on Request. Copy-from-Request copies url/method/
  headers/body only.
- Response: `status/statusText/ok/url/type/redirected/headers/bodyUsed`
  getters + `text()/json()` only. Status range enforced as 200–599 RangeError
  (`statusText` unconstrained). `type` always `"basic"`, `redirected` always
  false — `CompleteFetch` drops the transport's `Type`/`Redirected`
  (PageFetchResult carries both). No arrayBuffer/blob/bytes/formData, no
  `clone()`, no `Response.json()/redirect()/error()` statics, no
  null-body-status rule. `bodyUsed` single-use; text() resolves string,
  json() parses via the realm's JSON.
- fetch: `(url | Request, init?)` → `IPageNetworkBridge.Fetch` with
  `PageFetchRequest(url, method, headers, body, contentType,
  "same-origin", "cors")` — mode/credentials HARDCODED. Responses resolve a
  Response; transport failures reject TypeError `fetch failed: <message>`.
  URL resolvability checked against the script URL (throws sync TypeError via
  pendingHostException). Non-string bodies throw TypeError. No `Request`-body
  disturbed check on the fetch(input) path.
- Threading (the proven design): `StartFetch` runs on the worker thread,
  calls the host bridge synchronously; the bridge completion marshals back
  via `inbox.Enqueue(() => CompleteFetch(...))` + `Signal()` (worker-then-page
  lock order). `CompleteFetch` drops when `call.Settled || closed ||
  disposed` — terminate-during-flight never settles on a dead realm.
  `fetchCalls` protections released in `ReleaseRealm`.
- Known limits (named, not fixed here unless §290-observable): string-only
  bodies; no guards; no delete/iteration; raw-URL storage; hardcoded
  mode/credentials; dropped Type/Redirected on fetch responses.

## 3. fetch-api reference shapes (f212048, window realm, DomBindings.cs)

- Headers: five guards (`none/request/request-no-cors/response/immutable`)
  via `FetchHeaderRules.Try{Append,Set,Delete,Get}`; standalone = `none`;
  request drops forbidden names silently; response drops set-cookie/set-cookie2;
  `delete` validates names (throws); iteration via per-instance sorted-snapshot
  host iterators; `getSetCookie`. Name validation + HTTP-whitespace
  normalize-then-validate; value-conditional `X-HTTP-Method-*` test.
- Request spine: shared `SeedRequestState`/`CopyRequestState` for constructor
  AND fetch() (row G1). Six-method normalisation (PATCH keeps case — owned
  disagreement, recorded); method token validation + case-insensitive
  forbidden-method throw (CONNECT/TRACE/TRACK); credentials-bearing input URL
  throws; only-if-cached + non-same-origin throws; referrer processing/getter
  mapping + §5.4 reset (init non-empty on Request input resets referrer to
  "client" and policy to "" BEFORE per-member overrides — the f212048
  correction); referrerPolicy/destination/isReloadNavigation/
  isHistoryNavigation/duplex(`"half"`) members; `clone()` copies every field
  and preserves guards; disturbed bodies throw on seed; null-body consumption
  resolves empty; blob() types from live headers; body kinds beyond string
  (ArrayBuffer/Blob/URLSearchParams/FormData/urlencoded formData).
- Response: `ParseResponseInit` (§5.5: status range, statusText obs-text, 103
  in the null-body set); response-guard header list; fetch() responses carry
  the `immutable` guard; `Response.json()` static; `redirect()`/`error()`
  factories; `type/url/redirected/ok` getters mapped from the result;
  `bytes()` via MakeUint8Array; `arrayBuffer/blob/formData` present.
- fetch(): full init parsing (mode/credentials/redirect/cache/integrity/
  keepalive/signal/duplex/priority/window); `no-cors` fails closed (no opaque
  responses); GET/HEAD-with-body throws; Content-Type fill (explicit wins);
  network-error → TypeError; follow/error/manual redirect spine in transport.
- Streams boundary (this surface inherits verbatim): no ReadableStream
  anywhere in either tree; `body` getter null; ReadableStream bodies reject;
  whole-`byte[]` bodies with single-use disturb semantics. Unblock order:
  A4 → C1 → B18 → A5 (fetch-api stop-report).

## 4. The fork — BUILD (evidence)

Reconcilable at type level: construct-from-URL/init, header list with guards,
body bytes/text/json, status/ok/url on Response — the SW port already performs
every one of these operations; the deltas are small shape definitions
(guard tables, six-method normalisation, forbidden-method set, status rules),
NOT fetcher plumbing:

- NO fetcher-plumbing import: the checked transport is reached through the
  EXISTING `IPageNetworkBridge` (`PageFetchRequest`/`PageFetchResult`), which
  the host already implements with SW bypass, CORS/preflight, redirect policy
  and the private-network gate. `StartFetch`/`CompleteFetch` already ride it
  from the worker thread (§286-proven).
- NO realm-assumption import: DomBindings is page-realm (page-URL resolution,
  AbortSignalState, MakeUint8Array, URLSearchParams/FormData classes). The
  worker port reimplements the small shapes against WorkerScope machinery;
  each exact-match case is named in the stop-report.
- WorkerBridges pattern holds: the host already owns the bridge
  (`WorkerNetworkBridge(context)` = `PageNetworkBridge{SkipServiceWorkers}`);
  the dedicated `WorkerHostBridge` just passes it into a scope factory.
  `PageNetworkBridge.Fetch` even documents the dedicated case
  ("and a dedicated worker's, were it to fetch"). No new pattern, no engine.
- SW alignment is pin-scoped: only divergences observable by a §290 pin
  (guards, delete/iteration, method rules, resolved URL storage, Type/
  Redirected mapping, Request clone/disturbed, Response members/readers).
  No refactor of the SW interception path; worker fetches stay unintercepted
  (SkipServiceWorkers); respondWith keeps §286 behaviour.

## 5. CORS position (fence — named, not silently chosen)

- THIS tree decides the transport side fully (PageNetworkBridge.Fetch:
  mode/credentials carried in PageFetchRequest; CORS evaluated against the
  page origin; preflight; per-hop policy + address gate). cors-design.md
  names NO worker position.
- The worker call-site position follows SW precedent, not a new choice:
  mode `"cors"`, credentials `"same-origin"`, origin = the worker's page
  origin (dedicated workers are same-origin-only by construction).
- GENUINELY UNDECIDED here: whether the Fetch sweep's surfaces 3 (CORS
  protocol) / 4 (subresource) will move the worker call-site position
  (credentials mode, no-cors availability, client hints) or change
  PageFetchRequest semantics under the worker realms. If the sweep moves it,
  the worker realms follow the sweep; this surface pins only the SW-precedent
  position above.

## 6. Thread-safe bridge design (the pilot's "design of its own", decided)

1. Host (page view) mints the bridge: dedicated `CreateWorker` passes
   `view.WorkerNetworkBridge(context)` (SkipServiceWorkers) into the scope.
2. Worker thread calls `network.Fetch(...)` synchronously from `StartFetch`;
   NO realm or JSC state crosses threads — only the URL/method/headers/body
   snapshot leaves and only whole-buffer results return.
3. Bridge completion (any thread) does `inbox.Enqueue(() =>
   CompleteFetch(...))` + `Signal()`; settlement runs on the worker pump
   under the worker gate (worker-then-page lock order — the SW-proven order).
4. Death wins: `CompleteFetch` + bridge callback both check
   `closed/disposed`; `context.Token` cancellation means the promise never
   settles; `ReleaseRealm` unprotects every fetch call. No hang, no host
   crash, ActiveWorkerCount → 0.
5. If this design provably cannot serve (it can — §286 pins prove the SW
   leg), the fallback is the fork's dependency-note outcome. It serves.

## 7. Build scope

- Dedicated global: `fetch` + `Request`/`Response`/`Headers`, aligned shapes
  (§4 deltas); fetch rides `WorkerNetworkBridge`.
- SW realm: pin-observable alignment only (§4 list); interception untouched;
  respondWith untouched; §286 is the regression fence.
- Exposure: DedicatedWorkerGlobalScope (== WorkerGlobalScope here — one
  dedicated global; no separate shared-worker global exists in this tree).
- Out: ReadableStream bodies (fetch-api position, inherited); window fetch
  (Fetch sweep owns); engine (fence); snapshot refresh (never).

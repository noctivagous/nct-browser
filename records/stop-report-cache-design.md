# Stop report — Cache Storage design (Workers Remainder surface 1, Phase A)

Read-only design child. Wrote exactly two files, nothing else: the note
at [plans/cache-storage-design.md](plans/cache-storage-design.md) and this
report. No source edits, no checklist file, no Checks, no builds, no
snapshot refresh. Other worktrees untouched; the fetch-api worktree was read
only.

## HEADs (confirmed at start, unchanged throughout)

- Browser: `C:\Users\jprat\Documents\GitHub\nct-browser-workers-rem`,
  branch `candidate/workers-remainder`,
  `8961dc5ed59aa5a1c6a26a450d54d366aa44f1`.
- Engine: `external/nct-layout-engine` at
  `52e6b15e05e5056d3672ca89d99ac533e1b2f76e`
  (`candidate/workers-remainder` gitlink).
- Tree clean at finish.

## Decisions (one list)

1. `caches` on the service-worker global (primary) **and** the window;
   dedicated-worker global is the named remainder (waits on the
   workers-pilot fetch remainder, binding-only later — the store is
   realm-agnostic).
2. New `src/Nct.Browser.Rendering/CacheStore.cs` holds the store
   (origin → creation-ordered name map → insertion-ordered entry lists),
   the snapshot structs, and the Query/Batch algorithms in plain C#.
3. `ServiceWorkerRegistry` owns the store (view lifetime, in-memory,
   dies with process — same posture as registrations); reference passed
   to `WorkerScope` and `DomBindings` like `CookieJar`/`WebStorage`, so
   no bridge-interface change.
4. Leaf-lock discipline: store gate taken only for short in-memory work;
   realms copy snapshots across; `add`/`addAll` fetch legs reuse the
   `StartFetch`/`CompleteFetch` inbox pattern; no new thread.
5. Fresh-copy discipline both edges; `put`/commit deep-copy in,
   `match`/`keys` mint fresh realm objects out.
6. Window exposure gated on trustworthy (https-or-loopback) URL at
   `BindDocument`; SW realm unconditional (registration already enforces it).
7. `add`/`addAll` ride the `SkipServiceWorkers` worker bridge
   (transport supremacy, service-workers mode `none`); atomic commit.
8. Spec `put` disturbed/locked rejection is vacuous (fully-buffered
   subset) and openly skipped; match-time `Vary: *` branch unreachable
   via public surface (both writers reject it) — pinned via rejections.
9. Brief correction: there is no `CacheStorage.matchAll` in §5.5 IDL
   (match/has/open/delete/keys only) — the cross-cache ordering pin
   targets `caches.match`. Verified against live spec text.
10. No engine work, no persistence/quota (storage programme's remainder),
    no on-disk form, no quota hooks.

## Files Phase B will add / touch

- Add: `src/Nct.Browser.Rendering/CacheStore.cs`.
- Touch: `WorkerScope.cs` (SW-realm classes + `caches` + adapters +
  add/addAll legs), `DomBindings.cs` (window classes + `caches` +
  adapters), `ServiceWorkerRegistry.cs` (own + thread the store),
  `BrowserPageView.cs` (pass into `BindDocument` path, dispose),
  `src/Nct.Browser.Checks/Program.cs` (§287 only).

## Fetch-api dependency (recorded, not waited on, nothing imported)

- `C:\Users\jprat\Documents\GitHub\nct-browser-fetch-api` @ `70305e6`:
  `checklist-fetch-api.md` (root), `RequestState`/`ResponseState`
  (+`FromResult`), `NctHeaders`, `FetchHeaderRules.cs`.
- Insulation: `CacheStore` operates only on realm-neutral snapshots
  (url/method/header get+combine/body bytes); fetch-api integration
  later swaps the window-realm adapter only.

## Boundary findings

- Engine: none needed. New thread: none. Persistence/quota: out of
  scope by programme law (storage programme).

## Defects / base-stack properties found (by name, not fixed)

1. `WorkerScope.DispatchFetchEvent` mints a **plain object** for
   `event.request`, not a `ScopeRequestState` `Request` instance —
   cache `RequestInfo` normalization must tolerate the
   `{url, method, headers}` shape.
2. `WorkerScope.NewResponse` from a `Response` source **shares the
   `Body` array and drops headers** — the cache must snapshot state
   directly, never reuse that path.
3. SW-realm `Headers` binds only get/has/set/append (no
   delete/keys/values/entries iteration, no guard) while window
   `NctHeaders` is complete — iteration/frozen-wrapper gap for
   cache-returned headers (open question O3 in the note).
4. Subset `Response` constructor rejects statuses outside 200–599 with
   `RangeError` where spec `put` rejects only 206 with `TypeError`
   (stub-edge, recorded).

## Open questions for Kavi (in the note)

- O1: window-gating refresh point if bindings ever outlive a
  cross-origin navigation. O2: Phase B scope (SW+window vs SW-first).
  O3: frozen vs live cache-returned Headers.

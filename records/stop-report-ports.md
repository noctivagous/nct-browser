# Stop report — Workers Remainder surface 3 (MessageChannel/MessagePort + structured clone)

- Base: browser `00bca75` (candidate/workers-remainder), engine `52e6b15` — confirmed at start.
- Natives: `JavaScriptCore.dll` SHA-256 `EB2ABB0F…B52` verified at start; no re-staging done.
- Sessions propose only: nothing committed, nothing pushed. All work is in the working tree + `plans/ports-checklist.md`.

## Outcome: COMPLETE (no open rote work; gaps below are named, not started)

Worker messaging and window postMessage now serialise through the
structured-clone envelope; MessagePorts are host-backed entangled endpoints
with transfer, usable page↔page and page↔worker.

## Checklist totals

Coverage table (`plans/ports-checklist.md` §2): **12 cloned** (primitives
incl. undefined/BigInt/NaN/−0/∞; plain objects+arrays with cycles, shared
refs, holes, null protos, symbol keys, undefined props; Date; RegExp;
Map+object keys; Set; Error incl. five extra constructors normalised to
Error with cause; ArrayBuffer copies; TypedArray family + DataView with
offset/length; Blob/File page→page with bytes), **14 DataCloneError**
(functions, symbol values, promises/WeakMaps/WeakRefs/FinalizationRegistry,
proxies, DOM nodes/every other host wrapper, unlisted ports, non-transferables,
duplicates, detached/closed/self transfers, resizable AB, Blob→worker decode),
**1 cannot-represent** (ArrayBuffer transfer — no detach primitive in the
binding), 2 absent-from-binding (SharedArrayBuffer, ImageData — n/a).

## Consumer census (disposition)

- C1 window.postMessage → UPGRADED (envelope + transfer).
- C2 page→worker postMessage → UPGRADED (envelope over the same string slots; ports transferable).
- C3 worker→page postMessage → UPGRADED (envelope; decode failure → messageerror on the Worker object).
- C4 history.pushState/replaceState/state → UNCHANGED, deliberate split (stored, not messaged; §85 pins green).
- C5 page structuredClone() API → UNCHANGED (§98 all green; still rejects transfer — named gap G2).
- C6 worker/SW structuredClone() API → UNCHANGED older subset (named gap G1).
- C7 MessagePort.postMessage → UPGRADED (transfer/options, host-backed rework; §125 all green).
- C8 service-worker messaging → ABSENT, unchanged (no postMessage surface exists; named gap G6).
- C9 clients.matchAll/get → UNCHANGED (not messaging).

## Prior-art verdicts (read-only `nct-browser-slice-workers`)

- `DomBindings.cs` (host-class ports, JSON, transfer rejected, no queue): IGNORE — superseded on every axis; one idea adapted (token-keyed `portStates` → `MessagePortHost`), no code reused.
- `WorkerScope.cs` (host-pumped threading): IGNORE — known-stale assumption; own-thread + cross-thread inbox stands.
- `WorkerBridges.cs`: IGNORE — current `IWorkerBridge` already carries the opaque string this surface reuses (comment updated only).
- `ServiceWorkerRegistry.cs` + Checks §§96–97: IGNORE — registry work already landed via §286/§288; no messaging surface in prior art to recover.

## §289 pin count: 29 (17 page-realm + 12 worker-realm), all green

Port round trip page↔page; directionality; hold-till-start + ordered flush;
close; transfer usable + sender silent-no-op (spec §9.4.4 step 6, pinned as
no-op not throw); self/closed/plain/buffer/duplicate transfer DCE; doomed
drops; unlisted-port DCE; window transfer ports + usability; Blob/File
page→page with bytes; worker round trips (cycles/shared, Map/Set/Date/RegExp,
prims incl. JSON-subset losses, buffers/views, Errors/boxed/holes/symbols,
DCE trio, buffer-transfer DCE with bytes kept, Blob→worker messageerror,
port-into-worker both paths, port-offered-by-worker); no worker leaks.

## SUPERSEDED behaviours (deliberate pin edits, one line each)

- S1 §89: cyclic `postMessage` data was a DataCloneError; now clones with identity (memory-map semantics).
- S2 §285: cyclic worker message was a DataCloneError; now clones and the echo worker answers it.

## Gates (foreground, logged, in-tree logs)

- Baseline (untouched tree): Checks exit 0 — **3,974 ok / 0 CHECK FAILED**
  (§§285, 286, 287, 288 pass lines present); ParityChecks exit 0.
  Logs: `ports-baseline-checks.log`, `ports-baseline-parity.log`.
- Final: Checks exit 0 — **4,003 ok / 0 CHECK FAILED** (+29 = §289);
  §§85, 89, 98, 125, 285, 286, 287, 288 all green; ParityChecks exit 0.
  Logs: `ports-final-checks.log`, `ports-final-parity.log`.
- No flake rerun needed (no section-82 death in either run).

## Files changed (working tree, uncommitted)

- `src/Nct.Browser.Core/JavaScript/StructuredCloneCodec.cs` (new): shared envelope codec + host-backed port script.
- `src/Nct.Browser.Core/JavaScript/MessagePortHost.cs` (new): endpoint registry, transfer ledger, realm delivery routing.
- `src/Nct.Browser.Core/JavaScript/DomBindings.cs`: codec/port hooks, TransportEncode/Decode, window + worker-postMessage upgrades, decode-failure messageerror, Dispose purge.
- `src/Nct.Browser.Core/JavaScript/WorkerScope.cs`: same for the worker realm (+ onmessageerror, PostTask, ReleaseRealm purge, dead JSON-subset helpers removed).
- `src/Nct.Browser.Core/JavaScript/WorkerBridges.cs`: comment only (opaque string is now an envelope).
- `src/Nct.Browser.Checks/Program.cs`: §289 a/b (29 pins) + S1/S2 deliberate edits.
- `plans/ports-checklist.md` (new): census, coverage table, verdicts, design.
- Untracked gate artifacts kept (as surfaces 1–2 did): `ports-baseline-*`, `ports-final-*`.

## Gaps remaining (named, by design-decision boundary)

- G1 worker/SW `structuredClone()` API stays subset (messaging uses the full codec).
- G2 page `structuredClone()` API still rejects transfer lists (§98 pin kept).
- G3 ArrayBuffer transfer → DataCloneError (no detach primitive; engine fence respected).
- G4 Blob/File into a worker → worker-global messageerror (no worker Blob/File surface commissioned).
- G5 SharedArrayBuffer / ImageData absent from the binding (n/a).
- G6 no page↔SW postMessage surface exists (never built; out of scope).
- G7 history stays on the JSON subset (deliberate stored-vs-messaged split).
- Unpinned defensive path (no trigger exists): worker→page decode failure on the page Worker object's messageerror; window messageerror only fires on corrupt envelopes.

## Defects found in the stack (recorded, not fixed — stack is base)

- None. Every behaviour outside the serialiser/ports surface was preserved; all fence sections green without modification.

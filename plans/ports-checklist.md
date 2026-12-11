# MessageChannel / MessagePort + full structured clone — spec checklist (Workers Remainder surface 3)

Sources: WHATWG HTML (Living Standard, fetched 2026-12-10) —
§2.7 Safe passing of structured data (`structured-data.html`: serialisable
step table, transferable step table, StructuredSerializeWithTransfer /
StructuredDeserializeWithTransfer) and §9.3–9.4 web messaging
(`web-messaging.html`: message port post steps, start/close/onmessage,
entangle/disentangle, transfer steps). Each row is built, or returned as a
NAMED remainder. Status: `[x]` built this surface, `[ ]` named remainder.

Base: browser `00bca75` (candidate/workers-remainder, surfaces 1+2 landed),
engine `52e6b15`. Prior art: `nct-browser-slice-workers` (READ-ONLY).

## 0. What the tree already had (not this surface's work)

- Page realm `structuredClone()` (API programme, Checks §98): full walker —
  primitives incl. BigInt/NaN/-0, Date, RegExp (lastIndex reset), ArrayBuffer
  (slice copy), typed views + DataView (fresh buffer, offset/length kept),
  Map/Set (cloned keys+values), plain objects/arrays (cycles + shared refs
  preserved, holes kept, null protos kept, enumerable symbol keys copied,
  non-enumerables dropped, class instances → plain), boxed primitives,
  Errors (same constructor/message/name/cause; custom props dropped),
  Blob/File via the `__nctHostClone` hook (bytes+type; nested Blobs keep
  bytes per §98 pin), DOM nodes and every other host wrapper →
  DataCloneError. Non-empty `transfer` → DataCloneError; resizable/growable
  AB → DataCloneError; SAB → DataCloneError when the value occurs.
- Page realm MessageChannel/MessagePort (§125): script entangled pair,
  same-realm only, postMessage(data) single-arg, queue-until-start, onmessage
  implicit start, close drops. No transfer, no ports, no cross-realm.
- Worker realm `structuredClone()`: OLDER subset (no Map/Set/views/boxed/
  cause/symbols; Blob host hook rejects everything). Unchanged by this
  surface (named below).

## 1. Consumer census (consumer → today → after this surface)

| # | Consumer | Today | After | Disposition |
|---|----------|-------|-------|-------------|
| C1 | `window.postMessage` (DomBindings PostMessage/DispatchMessageEvent) | JSON subset: cycles/functions/symbols/BigInt/undefined → DataCloneError or loss; Map/Set/Date arrive as `{}`/strings | structured envelope: full table §2 below; cycles preserved; Map/Set/Date/RegExp/AB/views/Errors/Blob arrive typed | UPGRADED. §89 cyclic pin SUPERSEDED (deliberate edit) |
| C2 | `worker.postMessage` page→worker (CallWorkerPostMessage → IWorkerBridge.PostToWorker → WorkerScope.PostMessageToWorker) | JSON subset; non-empty transfer → DataCloneError | structured envelope over the cross-thread inbox string; transfer of MessagePorts works (adopted in worker, sender disentangled); ArrayBuffer transfer → DataCloneError (no detach primitive) | UPGRADED. §285 cyclic + transfer pins SUPERSEDED where named in §5 |
| C3 | `self.postMessage` worker→page (WorkerPostMessage → MessageToHost → OnWorkerMessage → DispatchWorkerMessage) | JSON subset; non-empty transfer → DataCloneError | structured envelope; ports transferable back to page; decode failure → `messageerror` on the Worker object | UPGRADED. Same supersessions, mirrored |
| C4 | `history.pushState/replaceState/state` (HistoryStateCall/GetHistoryState) | JSON subset (shares JsonStringify/JsonParse helpers) | UNCHANGED (still JSON subset) | DELIBERATE SPLIT, named: history state is stored (StructuredSerializeForStorage-shaped), not messaged; upgrading it would churn §85 + the stored form for no commissioned gain. JsonStringify/JsonParse stay for C4 |
| C5 | page `structuredClone()` API | full walker, transfer rejected (§98) | UNCHANGED, all §98 pins green | kept; transfer stays rejected (named gap §4) |
| C6 | worker/SW realm `structuredClone()` API | older subset (no Map/Set/views) | UNCHANGED | named gap: worker messaging uses the new codec (§2), the API stays subset |
| C7 | MessagePort.postMessage (page ports) | single-arg, same-realm JSON-ish via in-realm structuredClone | postMessage(data, transfer|{transfer}); ports transferable (entangle moves, sender detached, post-on-detached is silent no-op per §9.4.4 step 6); ArrayBuffer in transfer → DataCloneError; unlisted port in graph → DataCloneError (§2.7.4 step 21) | UPGRADED (host-backed rework §3) |
| C8 | service-worker messaging (registration.active/Client postMessage) | ABSENT: no ServiceWorker.postMessage, no Client.postMessage in DomBindings; SW global has no postMessage/onmessage (only clients.claim/matchAll/get + fetch/install/activate) | ABSENT (unchanged) | no surface to upgrade; named (not built by either port, out of scope) |
| C9 | `clients.matchAll/get` payloads | plain data snapshots, no serialiser | UNCHANGED | not messaging |

Transport note: every cross-realm path (C2/C3) already crosses as an opaque
`string?` (bridge `PostToWorker`, inbox `PostMessageToWorker`, event
`MessageToHost`, `OnWorkerMessage`) — the envelope rides the SAME string
slots, so no bridge/view signature changes; only producer/consumer
semantics change (plus a ports array alongside data, §3).

## 2. Clone coverage table (messaging codec; spec refs §2.7.4 / §2.7.8)

Encoder `__nctEncode` + decoder `__nctDecode` in script, shared source for
both realms; host leaves via `__nctHostEncode` / `__nctHostDecode`.

| Type | Spec | Mark |
|------|------|------|
| undefined/null/boolean/number/string/bigint (incl. NaN, -0, Infinity) | §2.7.4 step 5 (primitive) | cloned (tagged; JSON cannot carry NaN/-0/Infinity/undefined/bigint) |
| plain objects, arrays (cycles + shared refs, holes, null proto, enumerable string AND symbol keys, non-enumerables dropped, class instances → plain) | steps 19/25/28.4 (EnumerableOwnProperties key = string+symbol) | cloned; symbol keys arrive under a NEW symbol with the same description (envelope is a string; identity cannot cross realms — named approximation) |
| Date | step 12 | cloned |
| RegExp (source+flags; lastIndex resets) | step 13 | cloned (matches C5 behaviour) |
| Map / Map keys / Set | steps 16–17, deep | cloned |
| Error incl. EvalError/RangeError/ReferenceError/SyntaxError/TypeError/URIError (name normalised per step 18.2, message, cause kept, custom props dropped — C5 behaviour) | step 18 (+ cause, as C5/§98 pin) | cloned |
| ArrayBuffer (fixed-length; copy, NOT detach — messaging copies per step 14 unless transferred) | step 14 | cloned |
| TypedArray family + DataView (fresh buffer, offset/length kept) | step 15 | cloned |
| resizable/growable ArrayBuffer | step 14.5 (spec clones) | DataCloneError (codebase-consistent with C5; named subset deviation) |
| detached ArrayBuffer in graph | step 14.2.1 | DataCloneError (unreachable: nothing detaches; slice(0) throws naturally) |
| SharedArrayBuffer | step 14.1 (+ same-agent-cluster §2.7.3) | n/a — ABSENT from binding (no constructor installed; guards stay) |
| Blob / File (page realm) | §2.7.1 serialisable platform objects (File/Blob serialization steps) | cloned page→page (bytes+type/name/lastModified via host hook). Page→worker: encode succeeds, decode has no Blob/File surface → DataCloneError at delivery → `messageerror` on the worker global (NAMED gap: building Blob/File in the worker realm is a new API surface, not messaging) |
| ImageData | serialisable | n/a — ABSENT from binding (no ImageData anywhere in JS/*.cs) |
| functions, symbols (values), promises, WeakMap/WeakSet/WeakRef/FinalizationRegistry, proxies (exotic, step 24), DOM nodes / any other host wrapper | steps 6/21/22/23/24 | DataCloneError (correct per spec) |
| unlisted MessagePort in graph | step 21 (platform, not serialisable) | DataCloneError |
| ArrayBuffer in `transfer` | §2.7.8 step 5.4 + DetachArrayBuffer | DataCloneError — CANNOT-REPRESENT: the JSC binding declares no detach primitive (grep: only BytesPtr/ByteLength/MakeArrayBufferWithBytesNoCopy; no Detach import). Engine fence respected (no engine work would add a JSC export) |
| MessagePort in `transfer` | §2.7.8 step 5.5 + port transfer steps (§9.4.4) | TRANSFERRED (build §3) |
| non-transferable in `transfer` (e.g. `{}`), SAB in transfer, duplicate entry, detached/closed port in transfer | §2.7.8 steps 2.1–2.3, 5.1–5.2 | DataCloneError (keeps §285 `transfer:[{}]` pin green) |
| sourcePort in its own transfer | §9.4.4 post steps step 2 | DataCloneError |
| transfer contains entangled target | §9.4.4 post steps step 4 (doomed) | message silently dropped |
| postMessage on a transferred (detached+disentangled) port | §9.4.4 post steps step 6 (target null → return) | SILENT NO-OP (pinned; spec-literal, not a throw) |

## 3. Ports design (host-backed endpoints; adapts prior art, no code reused)

- `MessagePortHost`: C# endpoint (id, owner realm, entangled id, queue of
  (envelope, ports) deliveries, started/closed/detached flags). One static
  registry; entries removed on close and on realm dispose
  (navigation terminate / worker dispose close owned endpoints — §285/§288
  fences hold: a port message to a terminated worker drops like any task).
- Script `MessagePort` wrapper stays script-shaped (`instanceof`,
  onmessage accessor, addEventListener) but delegates: postMessage calls
  `__nctPortPost(id, envelope, transferIds)`; start/close call host;
  dispatch runs on the owner realm's task queue (page scheduler /
  worker inbox→scheduler; SW realm rides the worker path).
- Transfer: encode replaces each listed port with `{port: newEndpointId}`;
  host creates the new endpoint entangled with the transferred port's
  partner (disentangling the partner from the source), marks the source
  [[Detached]] (close() also sets it + disentangles). Receipt builds a
  wrapper in the target realm; ports arrive in `event.ports` AND as graph
  nodes (deserialize memory maps holder→wrapper, §2.7.9 steps 5–6).
- Queue: messages posted to an unstarted port queue on the RECEIVING
  endpoint (host queue, not script); start() flushes in order; onmessage
  first-set enables (spec §9.4.4). Same-realm §125 behaviour preserved
  through the same machinery (all §125 pins must stay green).
- `messageerror`: decode failure (the Blob→worker case) fires messageerror
  at the target (ports: listener + onmessageerror; worker global: new
  onmessageerror accessor; page Worker object: existing slot).

## 4. Prior-art verdicts (`nct-browser-slice-workers`, READ-ONLY)

- `JavaScript/DomBindings.cs` (host-class `NctMessagePort`, JSON postMessage,
  transfer rejected, no start/queue/envelope): IGNORE — every axis
  superseded (current script ports + §125 exceed it; the rework §3 keeps the
  exceeded behaviour). One idea adapted, no code reused: the token-keyed
  `portStates` registry shape informs `MessagePortHost`.
- `JavaScript/WorkerScope.cs` (host-pumped model, JSON messaging, transfer
  rejected): IGNORE — host-pumped threading is the known-stale assumption;
  the current own-thread + cross-thread inbox stands.
- `JavaScript/WorkerBridges.cs` (bridge shapes): IGNORE — current
  IWorkerBridge already carries the opaque string this surface reuses (C2).
- `Rendering/ServiceWorkerRegistry.cs` + Checks §§96–97: IGNORE — registry
  work already landed via the §286/§288 ports; no messaging surface in prior
  art to recover (C8 absent in both).

## 5. Checks (section 289, mine) + deliberate pin edits elsewhere

§289 pins (each foreground, logged):
- P1 port round trip page↔page with transfer of a port (message + ports[0]
  usable back); P2 entanglement (port1→port2 only); P3 early messages held
  until start/onmessage then in order; P4 close() stops delivery; P5
  transferred port sender-side: post is a silent no-op (spec §9.4.4 step 6);
  P6 page→worker port transfer: worker receives usable port, replies arrive;
  P7 transferred closed port → DataCloneError; source in own transfer →
  DataCloneError; transfer [{}] → DataCloneError (mirrors §285 survivor).
- C1–C12 clone table round-trips page→worker→page: primitives/BigInt/NaN/-0,
  cycles (self-ref arrives self-ref), shared refs, Date, RegExp, Map+object
  keys, Set, Error+cause, ArrayBuffer, views+offset, DataView, nested Blob
  bytes page→page; D1–D3 DataCloneError pins (function, symbol, DOM node).
- SUPERSEDED (deliberate edits, one line each):
  - S1 §89 "cyclic data is a DataCloneError" → cycles now clone (spec §2.7.4
    memory map): pin becomes "cyclic data clones with identity".
  - S2 §285 "an unserializable message fails closed" (cyclic `o.self = o`)
    → clones, echo arrives cyclic: pin becomes round-trip.
  - (SURVIVORS, not edited: §89 origin/source/sync/targetOrigin pins; §85
    history cyclic pin (C4 split); §285 empty-transfer + transfer:[{}] pins;
    every §98 pin; every §125 pin; §§286/287/288.)

## 6. Named remainders / gaps (stop-report carries these by name)

- G1 worker/SW `structuredClone()` API stays subset (C6).
- G2 page `structuredClone()` API still rejects transfer (C5; §98 pin kept).
- G3 ArrayBuffer transfer → DataCloneError (no detach primitive, §2 table).
- G4 Blob/File into the worker realm → messageerror (no worker Blob/File
  surface; not built).
- G5 SAB / ImageData absent from binding (n/a, no code).
- G6 SW page↔SW messaging surface absent (C8; never existed).
- G7 history stays on the JSON subset (C4 deliberate split).

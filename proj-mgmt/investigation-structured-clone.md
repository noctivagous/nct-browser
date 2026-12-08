# Structured-clone feasibility (Stage 2 block SC)

- Worktree: `C:\dev\nct-stage2-clone`, starting HEAD
  `7b52f0dba3797752f4de046dbb93ac7dac11a82e` (recorded 2026-12-08;
  engine submodule at its recorded pointer
  `7b977974a3ff75781cd5fb67aa043377367111b8`).
- Baseline (recorded at the starting HEAD by the brief and re-proven
  by the closing run, section 7): Checks 3373 ok / 0 failures /
  0 skipped (production-defaults regime); ParityChecks exit 0.
  The block changes no harness code.
- Provenance and completion: this block was dispatched as Muse
  Code Stage 2 session 04d8e7b1 (2026-12-08 07:58 CST). The session
  completed the census and the spike (56 passed / 0 failed) and
  drafted this report, but its own baseline Checks run was killed
  at ok=27 in the morning's rig incident (all Nct.Browser.Checks
  processes on the rig were stopped while a file lock was being
  cleared elsewhere), and the session itself died mid-turn at
  08:57:32 CST, cause unrecorded in its logs, leaving the report
  uncommitted with its gate figures TBD. Under the standing
  fallback rule (a Muse Code stop converts the item to manual
  work), Kavi completed the item in the regular flow on 2026-12-08:
  the draft was verified claim-by-claim against the on-disk
  evidence (spike log, session record, source citations), the
  header hashes and the Part B case count were corrected, the
  closing gate was run (section 7 -- that run is the gate of
  record), and the report was landed. No claim in the session's
  draft was found overstated beyond those corrections.
- Verdict (detail in sections 2 and 4): FEASIBLE-WITH-NAMED-LIMITS.
  The core type set round-trips on the section-98 walker semantics
  driven host-side; the named limits are the one-branch File gap,
  transfer/detachment (not on this mechanism -- needs engine
  support, unsurveyed), and cross-context-group materialization
  (unproven by this spike; open question 1).
- Native staging verified by hash before the baseline:
  `src\Nct.Browser.Core\JavaScript\native\win-x64\JavaScriptCore.dll`
  SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`
  (matches the sanctioned build).
- Process note: no `STAGE0.md` exists in this worktree; the dispatch
  context was carried by Kavi and the brief governs. No subagents were
  spawned (effective model and session history are in the exported
  session record, which Kavi checks). No engine-repo changes, no Checks
  changes, no production implementation in this block.

## 1. Census: what exists today

All claims are measured from the tree at the HEAD above.

### 1a. window.postMessage: present, and it is JSON, not a clone

- `window.postMessage` exists as a host function: `DomBindings.cs:12093`
  (`SetGlobal("postMessage", ...)`), dispatched at `DomBindings.cs:1843`
  (`"windowPostMessage" => bindings.PostMessage(...)`), implemented at
  `DomBindings.cs:20251-20278`.
- It serializes the argument with the realm's own `JSON.stringify`
  (`JsonStringify`, `DomBindings.cs:2386-2400`) and delivers the
  re-parsed value as a page task (`scheduler.Post`, never synchronous).
  `origin` is the page's serialized origin (`SerializedOrigin`,
  `DomBindings.cs:20244-20249`); `targetOrigin` enforcement
  (`"*"`, `"/"`, same-origin match, else `SyntaxError` for malformed
  origins) is at `DomBindings.cs:20256-20275`. Same-realm staging only:
  the comment at `DomBindings.cs:20235-20242` records that cross-frame
  delivery waits on the frame-realm design (child realms live in
  separate JavaScriptCore context groups today).
- Observable consequence (pinned by Checks section 89 at
  `src\Nct.Browser.Checks\Program.cs:4514-4545`): data that survives
  JSON survives postMessage; cycles are a `DataCloneError` (the host
  maps the stringify throw, `JsonStringify`); `undefined`/functions/
  symbols degrade exactly the way `JSON.stringify` degrades them.

### 1b. MessageChannel/MessagePort: present, and it IS structured clone

- `MessageChannel`/`MessagePort` are script-implemented entangled port
  pairs (`DomBindings.cs:20678-20767`), standing on two host
  primitives: `__nctPostTask` (task posting, `DomBindings.cs:1680`)
  and the realm's own `structuredClone`.
- `MessagePort.prototype.postMessage` clones with `structuredClone`
  (`DomBindings.cs:20703-20709`), so cycles raise `DataCloneError`
  through exactly the structured-clone path; delivery is a page task,
  never synchronous; pre-`start()` messages queue on the receiving
  port; assigning `onmessage` implicitly starts; a closed port drops
  its queue (`DomBindings.cs:20678-20686` comment block).
- Pinned by Checks section 125
  (`src\Nct.Browser.Checks\Program.cs:7739-7793`).

### 1c. structuredClone: present (section 98), script walk + one host question

- Installed per realm at `DomBindings.cs:16620-16707`
  (`InstallStructuredClone`, called during global setup at
  `DomBindings.cs:11944`). The value half lives in script, where
  `typeof`/`instanceof` classify exactly; the native half answers one
  question the script cannot: whether a value is a host wrapper
  (non-null JSC private data).
- Covered behavior (comment block `DomBindings.cs:16599-16619`, pinned
  by Checks section 98 at
  `src\Nct.Browser.Checks\Program.cs:5078-5172`): primitives pass
  through (bigint included); Date; RegExp (source and flags, lastIndex
  resets); ArrayBuffer (`slice`); typed arrays and DataView (fresh
  buffer, same offset/length); Map/Set (cloned keys and values); plain
  objects and arrays (enumerable own string AND symbol keys, holes
  kept, non-enumerables dropped, prototypes dropped so class instances
  become plain objects); boxed primitives; Errors (same constructor,
  message, name, `cause`; custom properties dropped). Cycles and
  shared references keep identity via a seen-map. Functions, symbols,
  promises, WeakMaps, DOM nodes and any other host object throw
  `DataCloneError`. Transfer lists are rejected with `DataCloneError`:
  detaching needs engine support this slice does not have.
- The host question is `CloneHostValue` (`DomBindings.cs:16709-16720`):
  non-object or null-private-data values return `undefined` (script
  continues); a `BlobHolder` target is cloned natively (bytes plus
  type, via `MakeBlobJsObject`, `DomBindings.cs:18976`); every other
  wrapper becomes a `DataCloneError`. Consequence: `File` (a
  `FileHolder`, `DomBindings.cs:1384`) has NO clone branch today and
  throws `DataCloneError` (spike `clone/File-today-is-DataCloneError`).

### 1d. Existing serialization paths (all JSON)

- History state: `history.pushState`/`replaceState` serialize with the
  same `JsonStringify` (`DomBindings.cs:2341-2349`); an `undefined`
  result (undefined, functions, symbols) stores as null state; a throw
  (cyclic structures, BigInt) becomes a `DataCloneError`
  (`DomBindings.cs:2381-2400` doc comment). Storage is JSON TEXT per
  entry: `SessionHistoryEntry.StateJson` in
  `src\Nct.Browser.Rendering\BrowserPageView.cs:895-919`, behind
  `INavigationBridge.PushHistoryState/ReplaceHistoryState`
  (`src\Nct.Browser.Core\JavaScript\INavigationBridge.cs:23-41`).
  Traversal re-parses into the realm (`DispatchPopStateEvent`,
  `DomBindings.cs:2419-2427`; `getHistoryState`, `DomBindings.cs:2285`).
  Pinned by sections 85 and 93
  (`Program.cs:4304-4365`, `Program.cs:4848-4852`).
- No other serialization exists: no ad-hoc deep-copy, no internal
  structured-serialization in DOM/history code (search for
  `DeepCopy|structuredClone` outside the clone/message/history sites
  finds only the Checks battery and the two consumers above).

### 1e. The JS host's type touchpoints (the clone's vocabulary)

Value marshaling across the .NET/JSC boundary today:

- `IJsEngine.Evaluate` returns only null/bool/double/string
  (`JavaScriptCoreEngine.cs:1265-1276` `Convert`: objects, symbols and
  bigints degrade to their string form). Rich types cross only through
  dedicated host functions in `DomBindings`.
- Blob/File cross as host wrappers with explicit codecs:
  `BlobState { byte[] Data; string Type; string? Name; long
  LastModified }` (`DomBindings.cs:1382`); `BlobHolder`/`FileHolder`
  (`DomBindings.cs:1383-1384`); brand checks `BlobHolderOf`/
  `FileHolderOf`/`BlobOf` (`DomBindings.cs:17042-17065`);
  BufferSource byte reads `BytesFromBufferSource`
  (`DomBindings.cs:17067-17102`, lengths from the dedicated
  ByteLength functions because the BytesPtr out-parameters read 0 on
  this build); makers `MakeUint8Array` (`DomBindings.cs:17104-17112`)
  and `MakeArrayBufferFromBytes` (`DomBindings.cs:17114-17120`).
  `File` exists with the Blob proto chain, name and lastModified
  (`DomBindings.cs:16943-16967`; Checks section 101,
  `Program.cs:5997`).
- The JSC entry points the host already imports (DllImport block,
  `DomBindings.cs:21067-21155`) cover: type tests
  (`JSValueIsObject/IsString/IsNumber/IsBoolean/IsUndefined/IsNull/
  IsStrictEqual`, `JSValueGetType`, `JSObjectIsFunction`);
  property access (`JSObjectGetProperty/SetProperty`,
  `GetPropertyAtIndex`, `JSObjectHasProperty`); prototype identity
  (`JSObjectGetPrototype/SetPrototype`); function calls and
  construction (`JSObjectCallAsFunction/AsConstructor`,
  `JSEvaluateScript`); strings/numbers/booleans/null/undefined makers;
  typed-array/ArrayBuffer introspection and construction
  (`JSValueGetTypedArrayType`, `JSObjectGetTypedArrayBytesPtr/
  ByteLength`, `JSObjectGetArrayBufferBytesPtr/ByteLength`,
  `JSObjectMakeTypedArray`, `JSObjectMakeArrayBufferWithBytesNoCopy`);
  private data (`JSObjectGetPrivate`); protection
  (`JSValueProtect/Unprotect`); deferred promises
  (`JSObjectMakeDeferredPromise`). Date, RegExp, Map, Set, Error,
  symbol and bigint have NO dedicated C entry points imported: the
  host classifies them in script (`instanceof`/`typeof`,
  `Object.getPrototypeOf`, `Object.getOwnPropertySymbols`) and reaches
  their state through script accessors (e.g. `getTime`, iteration,
  `byteOffset`/`byteLength`) plus the byte-level entry points above.
  Property enumeration has no `JSObjectCopyPropertyNames` import; the
  clone enumerates in script (`Object.keys` + symbols). Internal slots
  (Map/Set entries, ArrayBuffer bytes, wrapper private data) are not
  visible from script and are reached host-side (iteration protocol,
  BytesPtr entry points, `JSObjectGetPrivate` respectively).

### 1f. The consumers' current state, one line each

- history.state: PRESENT, JSON-text per entry (see 1d).
- IndexedDB: ABSENT. Zero hits for `indexedDB`/`IndexedDB` (any case)
  in `src/`; no store, no transaction, no key-range surface anywhere.
- Workers (dedicated, shared, service): ABSENT. Zero hits for
  `new Worker`, `DedicatedWorker`, `SharedWorker`, `ServiceWorker`,
  `importScripts` in `src/`; no thread, no cross-thread transport.
- Engine repo (read-only cite, unchanged): zero hits for
  `structuredClone|postMessage|history.state|StateJson|indexedDB|Worker`
  under `external/nct-layout-engine/csharp/Nct.Layout` -- no
  clone-relevant surface exists engine-side.

## 2. The mechanism: what a production build would (and would not) use

### The verdict

A production structured clone in this codebase builds on the
section-98 walker SEMANTICS (the script-side per-type codecs plus the
host private-data/byte codecs), driven HOST-SIDE across realms: the
host walks realm A's values through the JSC API it already imports,
carries a neutral record, and materializes realm B's values with the
makers it already imports. Two candidate mechanisms were honestly
live at the start of the block -- (M1) a host-side walk producing a
neutral serialized form, (M2) reuse of the existing JSON-text paths
(`JsonStringify`/`JsonParse`, the history/postMessage machinery) --
and the spike discriminates them decisively: M2 loses types, identity
and bytes on almost every non-trivial type (Part A: 20 cases), while
the walker's per-type logic carries all of them (Part B: 32 cases,
plus the host File-shape sanity check and the 3 Part C channel
cases; 56 passed / 0 failed in total).
M2 is eliminated as the clone carrier. What a production build must
NOT build on:

- NOT the JSON round-trip (`JsonStringify`/`JsonParse`,
  `DomBindings.cs:2386-2414`): it stringifies Dates, empties
  RegExp/Map/Set/ArrayBuffer/typed arrays into `{}` or index-keyed
  plain objects, nulls holes AND NaN/Infinity, zeroes -0, throws on
  BigInt and cycles, drops functions/symbols/undefined silently, and
  carries Blob metadata without Blob bytes (spike `json/*`).
- NOT `IJsEngine.Evaluate`/`BrowserPageView.Evaluate` result
  conversion (`JavaScriptCoreEngine.cs:1265-1276`): objects cross
  that boundary only as their string form.
- NOT a script-only cross-realm path: script cannot reach across
  realms (separate context groups per the iframe pilot), cannot see
  private data, and cannot detach buffers.

Concretely the production walker reuses, per type: script-side
classification (`typeof`/`instanceof`/`getPrototypeOf`, exactly as the
section-98 script does -- no new C entry points needed for
classification); host-side brand check (`JSObjectGetPrivate`, the
`__nctHostClone` pattern); host-side byte transport for buffers
(`JSValueGetTypedArrayType` + BytesPtr/ByteLength entry points,
`MakeArrayBufferFromBytes`/`MakeUint8Array` for materialization);
host-side Blob/File codecs (`BlobOf` bytes plus `Type`/`Name`/
`LastModified`, `MakeBlobJsObject` plus a new File branch -- see the
File gap below); and a host-side seen-map for cycle/DAG identity (the
section-98 script's seen-map proves the semantics; the host keeps the
map across the two realms). Transferables/detachment are the one
piece with NO existing entry point: they need engine support (buffer
neutering on this JSC build is unsurveyed -- open question 2), which
is why the current code rightly rejects transfer lists.

### Where it would live

Host layer (`DomBindings`, beside `InstallStructuredClone`/
`CloneHostValue`) for the walk and the realm-B materialization, with
the per-type codec table kept in script where classification already
lives; browser layer (`BrowserPageView`/`PageContext`) only for what
it already owns -- entry storage shape (cf. `StateJson` today) and
task posting (`__nctPostTask` pattern). No engine-repo changes: the
census finds nothing clone-relevant there and the whole mechanism
sits on the host's existing JSC imports.

## 3. The spike

- Location: worktree scratch `.tmp\clone-spike\` (console project +
  `Program.cs`), driving the REAL host: two `BrowserPageView` realms
  over the shipped `JavaScriptCore.dll` (guarded on
  `LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable`),
  all assertions evaluated inside the realms. No standalone engine,
  no simulation, no Checks section, no harness changes.
- Shape: Part A carries each type's `JSON.stringify` text from realm
  A to realm B through C# and asserts the PREDICTED (mostly lossy)
  outcome; Part B asserts same-realm `structuredClone` fidelity per
  type; Part C posts Date/Map through a `MessageChannel` and asserts
  type survival plus async delivery.
- Result: 56 passed, 0 failed (final run; an earlier run had 54/1 --
  the single FAIL was a wrong spike-side prediction, corrected:
  Blob `size`/`type` ARE own enumerable props so they stringify as
  `{"type":...,"size":...}`; the bytes never cross. The correction is
  itself evidence and is recorded as `json/Blob-bytes-are-lost`).
- informational observation: a cloned `Error`'s `stack` is a string
  whose frames name the clone helper (`clone@`, `structuredClone@`,
  `global code@`) -- the stack is present but RE-BASED to the clone
  site, not preserved from the original. The spec leaves `stack`
  implementation-defined; recorded here so Stage 4 does not assume
  otherwise.

## 4. Per-type verdicts

`feasible-as-proposed` = the spike carries it on the walker's
semantics AND every needed entry point is already imported and used
by shipped code. `feasible-with-named-extra-work` = mechanism proven,
one named gap remains. `refusal-correct` = the algorithm mandates a
throw and the tree throws it. `not-on-this-mechanism` = needs engine
support the tree does not have. `not-applicable` = the host has no
such type/surface yet.

| Type | Verdict | Evidence |
|---|---|---|
| undefined/null/boolean/number/string | feasible-as-proposed | spike `clone/primitives-pass-through` |
| bigint | feasible-as-proposed | spike `clone/bigint-passes-through` (host admits it; note `Convert` degrades it but the walker never routes through `Convert`) |
| NaN/Infinity/-0 | feasible-as-proposed | spike `clone/keeps-NaN-and-negative-zero` (JSON zeroes -0 and nulls NaN -- one more M2 elimination) |
| plain objects, nested | feasible-as-proposed | spike `clone/deep-clones-plain-objects` |
| arrays, sparse | feasible-as-proposed | spike `clone/keeps-array-holes` (JSON nulls holes) |
| Date | feasible-as-proposed | spike `clone/dates` |
| RegExp (source, flags; lastIndex resets) | feasible-as-proposed | spike `clone/regexps-reset-lastIndex` |
| Map/Set with object keys | feasible-as-proposed | spike `clone/Map-keys-and-values`, `clone/Set-values` |
| ArrayBuffer | feasible-as-proposed | spike `clone/copies-ArrayBuffers`; byte entry points `DomBindings.cs:21096-21101` |
| typed arrays, DataView, offsets | feasible-as-proposed | spike `clone/copies-views-with-offset-and-length`, `clone/copies-DataViews` |
| shared buffer across views | feasible-as-proposed | spike `clone/shared-buffer-stays-shared` (one cloned buffer feeds both clones) |
| cycles | feasible-as-proposed | spike `clone/preserves-cycles-by-identity` |
| shared references (DAG) | feasible-as-proposed | spike `clone/preserves-shared-references` |
| Error name/message/ctor/cause | feasible-as-proposed | spike `clone/keeps-Error-constructor-and-message`, `clone/keeps-Error-cause`; custom props dropped per battery (`clone/drops-Error-custom-properties`); stack re-based (section 3) |
| boxed primitives | feasible-as-proposed | spike `clone/keeps-boxed-primitives` |
| symbol keys, null prototypes | feasible-as-proposed | spike `clone/copies-enumerable-symbol-keys`, `clone/keeps-null-prototypes`; non-enumerables dropped (`clone/drops-non-enumerable-properties`) |
| Blob (bytes + type) | feasible-as-proposed | spike `clone/copies-Blobs`, `clone/Blob-bytes-round-trip`; host branch `CloneHostValue`, `DomBindings.cs:16709-16720` |
| File | feasible-with-named-extra-work | host HAS the value (`FileHolder` over full `BlobState` incl. `Name`/`LastModified`, `DomBindings.cs:1382-1384`) but `CloneHostValue` has no File branch, so today it is `DataCloneError` (spike `clone/File-today-is-DataCloneError`, `host/File-shape-sanity`); the extra work is one branch (bytes+type+name+lastModified through `MakeBlobJsObject`-plus-File-materialization) |
| functions, symbols | refusal-correct | spike `clone/rejects-functions`, `clone/rejects-symbols` (`DataCloneError`, never silent) |
| promises, WeakMap/WeakSet, DOM nodes (incl. nested) | refusal-correct | spike `clone/rejects-promises`, `clone/rejects-WeakMaps`, `clone/rejects-DOM-nodes` |
| transfer lists / detachment | not-on-this-mechanism | spike `clone/rejects-transfer-lists`; no neutering entry point is imported or used anywhere in `src/`; needs engine support (open question 2) |
| resizable/shared ArrayBuffers | refusal-correct (today) | script explicitly rejects (`DomBindings.cs:16662-16665`); cross-thread sharing is Stage-4 worker scope |
| IndexedDB persistence, key paths | not-applicable | no IndexedDB surface exists (census 1f) |
| cross-realm transport itself | feasible-with-named-extra-work | same-realm semantics fully proven (Part B); cross-realm needs the host-driven walk of section 2, which has no production code yet by fence (this block is feasibility only); the JSON path it would replace is measured lossy (Part A) |

## 5. The Stage-4 surface (sized, not designed)

- Dedicated workers need: (a) a host clone entry point callable
  across realms/context-groups (the section-2 walker), used by the
  worker `postMessage` and by `MessagePort` once ports span realms
  (today's ports are same-realm script, `DomBindings.cs:20694-20767`);
  (b) transferables with real detachment -- ArrayBuffer neutering on
  this JSC build (open question 2) -- until then the `DataCloneError`
  rejection stays; (c) `File`/`Blob` crossing (the File branch gap).
  Module names, rough shape only: a host-side `CloneWalker` beside
  `CloneHostValue` in `DomBindings`, per-type codecs kept in the
  existing install script, transport over the existing task-posting
  pattern (`__nctPostTask`). No new thread model is sized here.
- IndexedDB needs: (a) a value-persistence shape -- the `BlobState`
  record (`DomBindings.cs:1382`) already shows the storable unit for
  Blob/File (bytes + type + name + lastModified); structured values
  want a per-record structured form, NOT the `StateJson` JSON-text
  precedent (Part A proves JSON loses the types IndexedDB must keep);
  (b) key-path evaluation needs property enumeration, which lives
  script-side today (`Object.keys` + symbols in the walker); (c) no
  transaction/store/snapshot surface exists at all -- that is Stage-4
  scope, untouched here.
- history.state and window.postMessage keep their JSON behavior in
  this block (fence: no production change). Upgrading either to the
  walker is a behavior change (Dates start surviving, holes stop
  nulling) for its own slice with its own battery updates -- recorded
  as a finding, not done here.

## 6. Open questions (bounded by the evidence named)

1. Cross-context-group materialization: child realms live in separate
   JSC context groups (iframe pilot, cited in the comment at
   `DomBindings.cs:20235-20242`). The spike proves same-group
   two-realm behavior and cites every entry point the walk needs, but
   no run in this block materializes across groups. Discriminator at
   worker design time: a two-group spike moving one ArrayBuffer and
   one Map.
2. Buffer neutering exports on this JSC build: no detach/neuter entry
   point is imported anywhere in `src/` (full DllImport list,
   `DomBindings.cs:21067-21155`). Whether the shipped DLL exports one
   (or can, via the shim route that gave `NCTJSCCreateRealmContext`)
   is unsurveyed -- a `dumpbin /exports` + probe, not a guess.
3. Should `window.postMessage` and `history.state` migrate from JSON
   to the walker, and in which order? Evidence bounds it: the JSON
   behavior is pinned by sections 85/89/93, and migration changes
   observable behavior (see section 5). A product decision for its
   own slice.
4. The File clone branch (section 4): one-branch extra work, left for
   the production slice; the spec-shaped behavior (bytes + name +
   type + lastModified) has no battery yet.
5. Error `stack` re-basing (section 3): acceptable as-is (spec leaves
   stack implementation-defined), or should the walker copy the
   original stack string? Caller preference, no evidence either way.
6. IndexedDB record shape (section 5): structured record vs text is
   a storage-format decision the persistence design owns.

## 7. Closing gate

- Baseline (recorded step 0, per the brief at the starting HEAD):
  Checks 3373 ok / 0 failures / 0 skipped; ParityChecks exit 0.
  The session's own baseline run never completed: its regime-1 log
  stops after exactly 27 ok lines, killed in the morning's rig
  incident (see Provenance above).
- Closing (run by Kavi in the manual completion, 2026-12-08, in
  this worktree at the same HEAD; this run is the gate of record):
  Checks build 0 errors; full Checks run exit 0 with 3373 lines
  beginning `ok: ` counted from the raw output file, 0 lines
  containing `CHECK FAILED`, and no skipped sections (the only
  "skip" lines in the output are passing check names -- skip-link,
  FILTER_SKIP, hole-skipping). ParityChecks built 0 errors and
  exited 0. Counts match baseline exactly: the investigation left
  the tree's harness undisturbed.
- No flake fired in the closing run; no re-run was needed. (The
  brief's known flakes -- AbortSignal wall-clock at
  `Program.cs:1057`, the section-115 picker-intent flake, the
  `NCT_FRAG_INDEX=0` gated-stylesheet stall -- are recorded here
  for the next reader; none was observed.)

## Appendix: spike runner output (full, final run)

Pasted verbatim from `.tmp\clone-spike-output.log` (the spike stays
uncommitted scratch in the worktree per the brief's default; this
appendix is the surviving evidence). The spike project is
`.tmp\clone-spike\` (`clone-spike.csproj` + `Program.cs`).

```
PASS: json/primitives survive
PASS: json/top-level-undefined-stringifies-to-undefined
PASS: json/NaN-becomes-null
PASS: json/negative-zero-becomes-zero
PASS: json/Infinity-becomes-null
PASS: json/bigint-throws-TypeError
PASS: json/Date-becomes-string
PASS: json/RegExp-becomes-empty-object
PASS: json/Map-becomes-empty-object
PASS: json/Set-becomes-empty-object
PASS: json/ArrayBuffer-becomes-empty-object
PASS: json/typed-array-becomes-plain-object
PASS: json/cyclic-throws-TypeError
PASS: json/postMessage-cycle-is-DataCloneError
PASS: json/sparse-hole-becomes-null
PASS: json/Error-becomes-empty-object
PASS: json/Blob-carries-metadata-not-bytes
PASS: json/Blob-bytes-are-lost
PASS: json/shared-buffer-setup-sanity
PASS: json/shared-buffer-views-carry-as-plain-objects
PASS: clone/primitives-pass-through
PASS: clone/bigint-passes-through
PASS: clone/keeps-NaN-and-negative-zero
PASS: clone/deep-clones-plain-objects
PASS: clone/keeps-array-holes
PASS: clone/dates
PASS: clone/regexps-reset-lastIndex
PASS: clone/Map-keys-and-values
PASS: clone/Set-values
PASS: clone/copies-ArrayBuffers
PASS: clone/copies-views-with-offset-and-length
PASS: clone/copies-DataViews
PASS: clone/shared-buffer-stays-shared
PASS: clone/preserves-cycles-by-identity
PASS: clone/preserves-shared-references
PASS: clone/keeps-Error-constructor-and-message
PASS: clone/drops-Error-custom-properties
PASS: clone/keeps-Error-cause
PASS: clone/keeps-null-prototypes
PASS: clone/copies-enumerable-symbol-keys
PASS: clone/drops-non-enumerable-properties
PASS: clone/keeps-boxed-primitives
PASS: clone/rejects-functions
PASS: clone/rejects-symbols
PASS: clone/rejects-promises
PASS: clone/rejects-WeakMaps
PASS: clone/rejects-DOM-nodes
PASS: clone/rejects-transfer-lists
PASS: clone/copies-Blobs
PASS: clone/File-today-is-DataCloneError
PASS: host/File-shape-sanity
INFO: cloned Error stack: typeof='string' head='clone@\nstructuredClone@\nglobal code@'
PASS: clone/Error-stack-presence
PASS: clone/Blob-bytes-round-trip
PASS: channel/Date-survives-the-port
PASS: channel/Map-survives-the-port
PASS: channel/delivery-is-async-task
--- clone-spike: 56 passed, 0 failed ---
```


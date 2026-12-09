# IndexedDB 3 — spec checklist and as-found census

- Worktree: `nct-browser-indexeddb`, branch `candidate/indexeddb`,
  base `origin/main` at `fa9c1c0` (verified 2026-12-09; engine
  untouched, engine pointer unchanged).
- Build status: **BUILT** — sections 1-8 below flipped from the
  census; see `## 0. Build record` for the per-section verdict,
  the evidence, and the spec-vs-brief flags. The census text is
  kept as history; the verdicts in `## 0` supersede it.
- Spec (canonical store copy, the only full text; the repo holds
  pointers only):
  `C:\Users\jprat\Documents\NCT-Browser-WPT-Files\w3c-reference\tier-a\IndexedDB-3\`,
  stored source `index.bs`, section map `MAP.md`.
- Spec revision (from that store's `PROVENANCE.md`): source repo
  `https://github.com/w3c/IndexedDB`, pinned commit
  `f9f83f196f8501429282ff1747ebcbe35d41381a`, retrieved
  2026-12-08. Living text `https://w3c.github.io/IndexedDB/`;
  release snapshot `https://www.w3.org/TR/IndexedDB-3/`.
- Behavioural reference where the text leaves a reading open:
  Chrome 158 (a Chrome measurement beats a written contract).
- Census verdict, whole surface: **everything ABSENT**. No IDB
  surface exists in `DomBindings` (only `indexedDB`-unrelated
  globals; verified by search over
  `src/Nct.Browser.Core/JavaScript/DomBindings.cs` — no
  `IDBFactory`/`IDBDatabase`/`indexedDB` symbol). Storage
  foundation **decided-but-unbuilt**: SQLite on the record (Stage 4
  scoping); the only durable web state in the tree is
  `src/Nct.Browser.Core/WebStorage.cs` (per-origin string areas,
  JSON file write-through, insertion-order keys) and IndexedDB
  does not join it.

Legend: BUILT / PARTIAL / ABSENT as found on the base tree.
`index.bs` line anchors are from the pinned `index.bs`
(278 569 bytes). `MAP.md` gives the section map.

## 0. Build record (candidate/indexeddb; final: every gate obtainable here green)

- Checks: exit 0, 3936/0, on the final tree (solution
  build 0 errors; `dotnet run --project
  src/Nct.Browser.Checks --no-build`), §283 counted
  (smoke + batches B-J, incl. the Chrome-158 deltas).
- ParityChecks: NOT RUN here — no ParityChecks project,
  script, or CLI mode exists in this tree or on this
  machine (`verify-browser.ps1` lives programme-side);
  deferred to serial integration. Skipped, never passed.
- Kevlar: NOT RUN here — the kevlar replay/census
  harness is programme-side and absent here; the change
  touches no layout, paint, or DOM path (new
  `Core/IndexedDb/` plus one bindings partial only), so
  no kevlar movement is expected. Skipped, never passed.
- Chrome 158 tiebreak: MEASURED (Edge 158.0.4370.61,
  Chromium 158.0.8127.88) — details below.

## 0. Build record (construction notes; superseded by the above)

Evidence key: `C283` = section 283 script batches in
`src/Nct.Browser.Checks/Program.cs` (smoke + B-J, green in
the final full-suite gate, 3936/0); `probe:` = isolated
`BrowserPageView` runs plus Edge-158 CDP probes, all under
`$env:TEMP\idbprobe` (outside the repo, never committed).

- §1 factory/open — BUILT. `indexedDB` global (`[SameObject]`
  factory), `open`/`deleteDatabase`/`databases()`/`cmp`,
  `IDBRequest`/`IDBOpenDBRequest` (`result`/`error`/`source`/
  `transaction`/`readyState`, `onsuccess`/`onerror`/`onblocked`/
  `onupgradeneeded`), `IDBVersionChangeEvent`
  (`oldVersion`/`newVersion`), Illegal-constructor guards on
  every interface. Evidence: `C283` smoke (up 0->1 then success),
  batch E (vc ordering, `databases()` Promise). One
  spec-vs-brief flag: F1 below.
- §2 database/stores/indexes — BUILT. Full `IDBDatabase`,
  `IDBObjectStore`, `IDBIndex` members in the census list;
  `create`/`delete` store+index inside upgrades with
  ConstraintError/NotFoundError/SyntaxError paths; `index()`
  lookup; keyPath/autoIncrement/unique/multiEntry reflection.
  Evidence: `C283` batches B, C, H.
- §3 ranges/cursors/transactions — BUILT. `IDBKeyRange`
  (`only`/`lowerBound`/`upperBound`/`bound`, open flags,
  `includes` implemented, invalid-range DataError);
  `IDBCursor`/`IDBCursorWithValue` all four directions,
  `advance`/`continue`/`continuePrimaryKey` (all three
  exercised, incl. `continuePrimaryKey` over duplicate index
  keys), `update`/`delete`
  (delete-then-continue walks on); `IDBTransaction`
  (`objectStoreNames`/`mode`/`durability`/`db`/`error`,
  `objectStore`/`commit`/`abort`, `onabort`/`oncomplete`/
  `onerror`); `IDBRecord` via `getAllRecords` incl. index
  records. Evidence: `C283` batches C, D, F, G, H.
- §4 keys — BUILT. Validator (NaN, holes, invalid types →
  DataError), cross-type `cmp` and sort-blob order
  (number < date < string < binary < array, memcmp blob codec),
  key paths (identifier/dotted via the same extractor;
  sequence key paths arrive as IDL arrays), extract-then-decode
  (the tagged envelope is decoded BEFORE extraction — found by
  probe, fixed), inject re-encodes tagged (found by probe,
  fixed). Evidence: `C283` batch D + the key-blob equality
  isolation probe.
- §5 transactions — BUILT except the carried boundary.
  Lifecycle (active/finished, scope, abort/commit incl.
  explicit `commit()`, durability hint accepted), scheduling
  (per-connection task queue; overlapping write transactions
  serialise — flag F2), upgrade (`upgrade a database`, abort
  path incl. schema rollback). Cross-database scheduling
  beyond versionchange stays a named boundary (unbuilt, as in
  the census).
- §6 algorithms — BUILT. Open/versionchange/upgrade/commit/
  abort/delete paths, async request execution, success+error
  events, value clone on store, batched multi-get. Version-0
  open throws TypeError; lower-version open fails
  VersionError (engine path; Checks assertion pending
  full-suite re-run). Evidence: `C283` batches E, G + engine
  code cited above.
- §7 exceptions — BUILT with two named unraised names.
  Raisable: AbortError, ConstraintError, DataCloneError,
  DataError, InvalidAccessError, InvalidStateError,
  NotFoundError, SyntaxError, ReadOnlyError,
  TransactionInactiveError, TypeError, UnknownError-as-catch-all
  (a managed error at the native boundary becomes
  UnknownError rather than killing the process — flag F5),
  VersionError. Never raised: NotReadableError (no path
  produces it), QuotaExceededError (no quota enforcement).
  Evidence: `C283` batches D, G, H.
- §8 structured clone — BUILT SUBSET on the §98 walker route:
  Date, -0, ±Infinity, undefined, null, nested
  objects/arrays, ArrayBuffer + all typed-array views +
  DataView, BigInt, RegExp, Blob (bytes via the host blob
  bridge). DataCloneError for functions and Symbols
  (verified). Named unbuildable today: File (no
  `CloneHostValue` branch), transfer/detachment, DOM nodes
  and other host objects outside the bridge. Evidence:
  `C283` batch F.
- Spec-vs-brief flags (divergences from `index.bs`, all
  deliberate, all with reason):
  - F1: `blocked` is suppressed when the blocked connection
    closes synchronously inside its `versionchange` handler
    (spec-derived reading: the barrier clears before the
    event would fire; the engine used to fire it from a
    stale re-drive that also counted the upgrade's own
    connection — fixed). `blocked` still fires when a
    connection genuinely stays open (batch G `vc,blocked`).
  - F2: write transactions that overlap on one SQLite
    connection serialise (later op re-queues behind the
    owner's commit/abort) instead of failing: SQLite cannot
    nest IMMEDIATE transactions and promise continuations can
    nest inside dispatch. Observable request ordering is
    preserved; the alternative was UnknownError on a legal
    pattern.
  - F3: abort completion is delivered as its own task (never
    synchronously inside `abort()`), so a handler assigned
    right after the call still catches it (spec async
    abort).
  - F4: `get()` on a missing key yields `undefined` (not
    null): the store reports absence as C# null while a
    stored null decodes from the JSON text `"null"`.
  - F5: any unexpected managed error at the JS/native
    boundary becomes UnknownError (the `getAllRecords`
    envelope crash that motivated it is fixed at its root:
    non-index record results now carry
    {key,primaryKey,value} envelopes like index results).
- Chrome 158 tiebreak: MEASURED in Microsoft Edge
  158.0.4370.61 (Chromium 158.0.8127.88, HeadlessChrome
  UA) over CDP `Runtime.evaluate`, fresh profile, real
  timers (virtual-time freeze made IDB callbacks never
  fire, so `--virtual-time-budget` dumps were abandoned).
  Probe scripts kept outside the repo under the scratch
  dir. Results, all reproduced in `C283` batch J unless
  noted:
  - F1 CONFIRMED: no `blocked` fires when the blocking
    connection closes synchronously inside its
    `versionchange` handler; the upgrade proceeds.
  - F3 CONFIRMED: a handler assigned right after
    `abort()` still catches the abort.
  - F4 CONFIRMED: `get()` on a missing key yields
    `undefined`.
  - Version 0 to `open()` throws `TypeError`
    synchronously; lower-version open fails async with
    `VersionError`.
  - `IDBKeyRange.only(1).includes({})` throws
    `DataError`.
  - multiEntry mapped: scalar becomes one single key;
    arrays expand one level; invalid items (objects,
    null, undefined) are skipped silently; nested and
    empty arrays are indexed AS keys (arrays are valid
    keys); a missing keypath and `[]` contribute no
    entries; `put` never fails for any of these.
  - `IDBIndex.getAllKeys()` returns PRIMARY keys (one
    per index entry, duplicates kept), not index keys
    (`index.bs:3804`: "the keys of object-store
    records"; `IDBRecord.key` is the index key,
    `primaryKey` the record key, `index.bs:3819`). The
    build returned index keys here — fixed (engine +
    batch H `ixKeys`), not flagged: it contradicted the
    spec text, so there was nothing to preserve.
  - `IDBIndex.getKey()` returns the record's primary
    key (`index.bs:3884`: "retrieve a value from an
    index"). The build returned the index key — fixed
    (engine, key slot now `PrimaryKeyJson`), not
    flagged, same reason.
  - Symbol-keyed properties are dropped silently
    (`put` ok, round-trip keeps string keys only).
  - A cursor visits a record added ahead of its
    position during iteration (live cursor).
  - An index key cursor reports `value` `undefined`.
  - Remaining unmeasured (no Chrome probe, spec-literal
    kept, no Coverage claim): transaction-inactivity
    timing under dispute, cursor behaviour under
    concurrent DELETE, sparse-array holes in multiEntry
    (build skips holes silently).
- Boundaries still carried (not improvised past): cross-db
  scheduling; File/transfer/host objects; quota
  (QuotaExceededError unraised); NotReadableError unraised.

## 1. IDL — factory and open requests — ABSENT

- `WindowOrWorkerGlobalScope.indexedDB` (`[SameObject]`,
  `index.bs:2182-2184`): ABSENT. No `indexedDB` global is set in
  `DomBindings` global setup.
- `IDBFactory` (`index.bs:2193-2201`): `open(name[, version])`,
  `deleteDatabase(name)`, `databases()`,
  `cmp(first, second)`; `IDBDatabaseInfo` (`index.bs:2203-2206`):
  ABSENT entirely.
- `IDBRequest` (`index.bs:2021-2031`): `result`, `error`,
  `source`, `transaction`, `readyState`, `onsuccess`/`onerror`;
  `IDBRequestReadyState` (`index.bs:2033-2036`): ABSENT.
- `IDBOpenDBRequest` (`index.bs:2112-2116`):
  `onblocked`/`onupgradeneeded`: ABSENT.
- `IDBVersionChangeEvent` + `IDBVersionChangeEventInit`
  (`index.bs:2132-2140`): `oldVersion`, `newVersion`; fire
  algorithm (`index.bs:2151-2169`): ABSENT.

## 2. IDL — database, stores, indexes — ABSENT

- `IDBDatabase` (`index.bs:2470-2490`): `name`, `version`,
  `objectStoreNames`, `transaction(storeNames[, mode[, options]])`,
  `close()`, `createObjectStore(name[, options])`,
  `deleteObjectStore(name)`,
  `onabort`/`onclose`/`onerror`/`onversionchange`;
  `IDBTransactionDurability`, `IDBTransactionOptions`,
  `IDBObjectStoreParameters` (`index.bs:2492-2501`): ABSENT.
- `IDBObjectStore` (`index.bs:2772-2803`): `name`, `keyPath`,
  `indexNames`, `transaction`, `autoIncrement`; `put`, `add`,
  `delete`, `clear`, `get`, `getKey`, `getAll`, `getAllKeys`,
  `getAllRecords`, `count`, `openCursor`, `openKeyCursor`,
  `index(name)`, `createIndex`, `deleteIndex`;
  `IDBIndexParameters`, `IDBGetAllOptions` (`index.bs:2805-2814`):
  ABSENT.
- `IDBIndex` (`index.bs:3650-3670`): `name`, `objectStore`,
  `keyPath`, `multiEntry`, `unique`; `get`, `getKey`, `getAll`,
  `getAllKeys`, `getAllRecords`, `count`, `openCursor`,
  `openKeyCursor`: ABSENT.

## 3. IDL — key ranges, cursors, transactions — ABSENT

- `IDBKeyRange` (`index.bs:4101-4117`): `lower`, `upper`,
  `lowerOpen`, `upperOpen`; `only`, `lowerBound`, `upperBound`,
  `bound`, `includes`: ABSENT (as found; as built: all
  present incl. `includes`, batch D + batch I).
- `IDBCursor` (`index.bs:4342-4355`): `source`, `direction`,
  `key`, `primaryKey`, `request`; `advance`, `continue`,
  `continuePrimaryKey`; `update`, `delete`;
  `IDBCursorDirection` (`index.bs:4357-4362`):
  `next`/`nextunique`/`prev`/`prevunique`; `IDBCursorWithValue`
  (`index.bs:4769`): ABSENT.
- `IDBTransaction` (`index.bs:4799-4814`): `objectStoreNames`,
  `mode`, `durability`, `db`, `error`; `objectStore(name)`,
  `commit()`, `abort()`; `onabort`/`oncomplete`/`onerror`;
  `IDBTransactionMode` (`index.bs:4816-4820`):
  `readonly`/`readwrite`/`versionchange`: ABSENT.
- `IDBRecord` (`index.bs:4280`, record snapshot): ABSENT.

## 4. Key ordering and key paths — ABSENT

- Valid keys (`index.bs:612-629`): number (not NaN), Date (valid
  time), string, binary (ArrayBuffer/views), array (defined
  items, no self-containment): no key validator exists.
- `compare two keys` (`index.bs:637-697`): type order
  number < date < string < binary < array (`index.bs:710-719`);
  number/date numeric, string by code unit, binary unsigned
  bytewise (`index.bs:721-724`), array element-recursive with
  length tiebreak: ABSENT. Nothing in the tree orders IDB keys;
  `WebStorage` keys are ordinal strings only.
- Key path (`index.bs:731+`): identifier / dotted / list forms,
  extract/inject key from value, convert value<->key
  (ECMAScript binding, `MAP.md` "ECMAScript binding"): ABSENT.

## 5. Transactions — lifecycle, scheduling, upgrade — ABSENT

- Transaction lifecycle (`index.bs:968+`, `MAP.md`
  "Transaction lifecycle"): states, active/finished, scope,
  abort/commit, durability hint: ABSENT.
- Transaction scheduling (`index.bs:1125+`): connection queues,
  cross-database ordering: ABSENT beyond the versionchange case
  (which is itself unbuilt). Cross-database blocking past
  versionchange is a named boundary (not improvised).
- Upgrade transactions (`index.bs:1156+`; algorithms
  `upgrade a database` `index.bs:5365+`, `abort an upgrade
  transaction` `index.bs:5425+`): ABSENT.

## 6. Open / delete / request algorithms — ABSENT

- `opening a database connection` (`index.bs:5011+`),
  `closing a database connection`, `deleting a database`,
  `committing a transaction` (`index.bs:5186+`),
  `aborting a transaction` (`index.bs:5234+`),
  `asynchronously executing a request`, `firing a success event`,
  `firing an error event`, `clone a value`,
  `creating a request to retrieve multiple items`: ABSENT.
- Database operations (`MAP.md` "Database operations"): object
  store storage operation, object store/index retrieval
  operations, deletion, counting, clear, cursor iteration:
  ABSENT.
- Version 0 to `open()` throws `TypeError`
  (`index.bs:2260`); lower-version open fails with
  `VersionError`: ABSENT with the rest (as found; as built:
  version-0 throws synchronously, lower-version fails async
  with `VersionError`, batch I).

## 7. Exceptions — ABSENT (names to raise by section 6)

`AbortError`, `ConstraintError`, `DataCloneError`, `DataError`
(`index.bs:1881-1901`), `InvalidAccessError`,
`InvalidStateError`, `NotFoundError`, `NotReadableError`,
`SyntaxError` (bad keyPath), `ReadOnlyError`,
`TransactionInactiveError`, `UnknownError`, `VersionError`
(`index.bs:1903-1957`), plus `QuotaExceededError`
(`index.bs:1960-1963`): none raisable from an IDB path today;
`WebStorageQuotaException` is the localStorage-only analogue.

## 8. Structured-clone dependency — PARTIAL (LED-119), File unbuilt

- Feasibility proven (Stage 2 block SC,
  `proj-mgmt/investigation-structured-clone.md`,
  verdict feasible-with-named-limits; spike 56/56 through the
  real JSC host): the §98 walker semantics driven host-side is
  the proven route — `InstallStructuredClone` plus the
  `__nctHostClone` host question in `DomBindings.cs`.
- Production implementation UNBUILT (register LED-119 PARTIAL):
  `File` has no `CloneHostValue` branch (throws
  `DataCloneError`); transfer/detachment is not on the
  mechanism. IndexedDB is this mechanism's first consumer; the
  build stores what the proven route covers and NAMES the value
  classes it cannot (no private serialisation, no JSON
  round-trip).

## 9. spec-vs-brief flags (as found: none yet)

- None: no divergence exists because no surface exists. Every
  divergence the build takes from `index.bs` is flagged here
  with its reason as it lands.
- Standing rule: a request that cannot be honoured fails as a
  request error, never a fake success; a `get()` that would
  return a subtly wrong value is the unacceptable outcome.

## 10. Boundaries carried (not improvised past)

- Structured-clone value classes beyond the proven route (§8).
- Transaction scheduling across databases / connection blocking
  beyond the versionchange case (§5).
- Anything the SQLite layer cannot express without a schema lie
  (named at schema design, §4 key ordering).

# IndexedDB 3 — spec checklist and as-found census

- Worktree: `nct-browser-indexeddb`, branch `candidate/indexeddb`,
  base `origin/main` at `fa9c1c0` (verified 2026-12-09; engine
  untouched, engine pointer unchanged).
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
  `bound`, `includes`: ABSENT.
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
  `VersionError`: ABSENT with the rest.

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

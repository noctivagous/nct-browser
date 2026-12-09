# IndexedDB 3 — build report (`candidate/indexeddb`)

## Checklist and census as found

- Checklist: `plans/indexeddb-checklist.md` in this branch. Census
  verdict on the base tree (`origin/main` at `fa9c1c0`): the whole
  IDB surface ABSENT. No `indexedDB` global, no factory, store,
  index, range, cursor, or transaction type; no key validator. The
  only durable web state was `WebStorage` (per-origin strings).
  Storage foundation decided-but-unbuilt: SQLite.
- Canonical spec text lives only in the Documents store:
  `C:\Users\jprat\Documents\NCT-Browser-WPT-Files\w3c-reference\`
  `tier-a\IndexedDB-3\` (`index.bs`, `MAP.md`, `PROVENANCE.md`).
  Revision cited in the checklist: source repo
  `https://github.com/w3c/IndexedDB`, pinned commit
  `f9f83f196f8501429282ff1747ebcbe35d41381a`, retrieved
  2026-12-08. The repo holds pointers only
  (`refs/spec-library.md`).

## Schema design and the key-ordering answer

- One SQLite database per origin (winsqlite3 via P/Invoke, with a
  `sqlite3` fallback; `sqlite3_get_autocommit` joins rather than
  nests transactions). Tables: `meta`, `databases(name,
  version)`, `stores(id, db_name, name, key_path,
  auto_increment, last_key)`, `indexes(id, store_id, name,
  key_path, unique_flag, multi_entry)`,
  `records(store_id, key_blob, key_json, value_json)` keyed by
  `(store_id, key_blob)`, and `index_entries(index_id,
  index_key_blob, index_key_json, primary_key_blob,
  primary_key_json)` keyed by
  `(index_id, index_key_blob, primary_key_blob)`.
- Key ordering: every key compiles to an injective memcmp sort
  blob (`IdbKey.ToSortBlob`); SQLite orders by blob bytes, so
  range iteration is a blob-prefix scan. Proven by the foundation
  pins: numbers order numerically, every number below every date,
  strings below binary, arrays above strings, `-0`/`+0` one
  encoding, prefix-first, and the blob order equals `Compare`
  exactly.

## What was built

- Storage core: `src/Nct.Browser.Core/IndexedDb/` — `IdbKey`
  (ordering, codec), `Winsqlite`, `IdbStore` (schema, ranges),
  `IdbDatabaseManager`, `IdbEngine`, `IdbEngineOps`.
- Bindings: `JavaScript/DomBindingsIdb.cs` (partial `DomBindings`;
  engine manager retargetable/synchronised), narrow edits in
  `DomBindings.cs`, `JavaScriptCoreEngine.cs`, `PageFetcher`,
  `BrowserPageView`, durable `IndexedDB` in `MainPage.xaml.cs`.
- Full IDB surface behind the store interface: factory, open /
  delete / `databases()` / `cmp`, requests, version-change events,
  database / store / index, key ranges incl. `includes`, cursors
  (`advance` / `continue` / `continuePrimaryKey` / `update` /
  `delete`), key cursors, transactions (readonly / readwrite /
  versionchange, `commit` / `abort`), `getAll` / `getAllKeys` /
  `getAllRecords` / `count`, unique + multiEntry indexes, sync
  version-0 `TypeError`, async lower-version `VersionError`.
- Evidence: `C283` in `src/Nct.Browser.Checks/Program.cs`, smoke
  plus script batches B-J.

## Real vs placeholder vs deferred

- Real: everything above, all pinned in `C283`.
- Placeholder: none shipped as behaviour. `QuotaExceededError`
  and `NotReadableError` exist as names but no path raises them
  (no quota enforcement); this is stated in the checklist, not
  hidden.
- Deferred by name: cross-database scheduling past versionchange;
  `File` / transfer / detachment / host objects in clone;
  transaction-inactivity timing under dispute; cursor behaviour
  under concurrent delete; sparse-array holes in multiEntry.

## Structured-clone position

- Subset on the §98 walker route via `__nctHostClone`: Date, -0,
  ±Infinity, `undefined`, null, nested objects/arrays,
  `ArrayBuffer` + all typed-array views + `DataView`, BigInt,
  RegExp, `Blob` (host blob bridge). Values persist as tagged
  JSON produced from the clone, so clone errors stay errors.
- `DataCloneError` for functions and Symbols (verified).
- Named unbuildable today: `File` (no `CloneHostValue` branch),
  transfer/detachment, DOM nodes and other host objects outside
  the bridge. Symbol-keyed properties drop silently (Chrome-158
  confirmed, batch J).

## Spec-vs-brief flags

- F1: `blocked` suppressed when the blocked connection closes
  synchronously inside its `versionchange` handler (barrier
  clears first). Chrome 158 CONFIRMED.
- F2: overlapping write transactions on one SQLite connection
  serialise (re-queue behind commit/abort); SQLite cannot nest
  IMMEDIATE transactions. Observable ordering preserved.
- F3: abort completion is its own task, never synchronous in
  `abort()`; a handler assigned right after still catches it.
  Chrome 158 CONFIRMED.
- F4: `get()` on a missing key yields `undefined` (absence is C#
  null; stored null decodes from `"null"`). Chrome 158 CONFIRMED.
- F5: unexpected managed errors at the JS/native boundary become
  `UnknownError` instead of killing the process.
- Two Chrome-158 findings were spec-text bugs, fixed not flagged:
  index `getAllKeys` returns primary keys (`index.bs:3804`;
  batch H `ixKeys` corrected `a,b,c` → `1,2,3`) and index
  `getKey` returns the primary key (`index.bs:3884`).

## Gate figures

- Checks: exit 0, 3936/0, final tree (solution build 0 errors),
  §283 counted.
- ParityChecks: NOT RUN — harness absent from this tree and
  machine; deferred to serial integration. Skipped, never passed.
- Kevlar: NOT RUN — harness programme-side; change touches no
  layout/paint/DOM path. Skipped, never passed.
- Chrome 158 tiebreak: MEASURED (Edge 158.0.4370.61, Chromium
  158.0.8127.88, CDP, fresh profile, real timers). Probes under
  the scratch dir, never committed.

## Pushed hashes

- Branch `candidate/indexeddb`: pushed hash recorded at push
  time (see the push receipt in the handoff).
- Base `origin/main` at `fa9c1c0`; engine submodule at `52e6b15`
  (untouched, pointer unchanged).

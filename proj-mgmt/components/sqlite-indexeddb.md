# SQLite — IndexedDB persistence

- **Capability:** persistent, transactional database storage beneath
  NCT's IndexedDB implementation.
- **Candidate:** SQLite.
- **Upstream:** https://sqlite.org/ — canonical source, C API
  documentation (https://sqlite.org/c3ref/intro.html), releases.
- **Licence:** core SQLite is **public domain**
  (https://sqlite.org/copyright.html). The selected managed provider,
  native distribution, and any extensions are reviewed independently
  before adoption — public domain covers the core, not the packaging.
- **Maintenance status:** established upstream release and testing
  programme (research reviewed 2026-12-05).
- **Component adoption state:** **Preferred candidate**.
- **Version and pin:** **not selected** — establish at implementation
  opening, using the then-current maintained release and NCT's
  supported build environment.
- **Research reviewed:** 2026-12-05.

## Existing NCT subsystem

Proposed integration points (from the current tree; the backend
interface itself does not yet exist):

- `DomBindings.cs` — the web-facing IndexedDB JS interfaces would be
  exposed here.
- `WebStorage.cs` — the existing storage implementation; prior art and
  the neighbouring seam.
- `PageContext.cs` — originating document context and retirement.
- `JsExecutionOwner.cs` — delivery of request results to the correct
  execution owner.
- The existing origin/storage-policy machinery.

A **dedicated IndexedDB backend interface is proposed, not presently
established** — this record does not describe an existing interface.

## Proposed integration seam

A new storage backend alongside the existing storage implementation,
with IndexedDB exposure in the bindings and **storage ownership
outside any individual JS wrapper or single document binding**.
Backend operations may execute outside the page's JS execution owner,
but results return through the existing owner-controlled task boundary
carrying request/generation identity. Navigation retires page-facing
requests without incorrectly deleting persistent database state.

## API mapping

| NCT / IndexedDB operation | SQLite machinery |
|---|---|
| Database creation/opening | `sqlite3_open_v2` |
| Schema metadata | tables + schema transactions |
| Object-store records | managed key encoding + SQLite records |
| Index lookup | SQLite indexes / ordered queries |
| Transactional updates | `BEGIN` / `COMMIT` / `ROLLBACK` |
| Cursor traversal | prepared statements, incremental stepping |
| Persistence / crash recovery | SQLite journaling and transaction machinery |

## NCT-retained semantics

SQLite supplies database machinery; it is **not** an IndexedDB
implementation. NCT still owns, in full:

- the IndexedDB JS interfaces (IDBFactory, IDBDatabase, IDBTransaction,
  IDBObjectStore, IDBIndex, IDBCursor, IDBKeyRange, IDBRequest, …) and
  their bindings treatment;
- structured cloning and key semantics (see `structured-clone.md`);
- transaction activation/deactivation relative to the event loop —
  SQLite transactions are implementation primitives, not the IndexedDB
  transaction model;
- version-change transactions, blocked connections, and upgrade events;
- origin/storage-key isolation, quotas, deletion, and private browsing;
- correct request completion and retirement through the page execution
  owner.

## ABI and build route

C API upstream. .NET route is an open question (below): the maintained
managed provider (**Microsoft.Data.Sqlite**) or a thin native SQLite
adapter of our own.

## Ownership and lifetime

Database files and connections outlive pages, wrappers, and realms.
Handles are owned by the storage backend, never by a binding; disposal
follows the backend's lifetime, and page retirement must not close or
delete shared persistent state.

## Policy and security

Origin isolation is enforced at the backend seam (per-origin databases
or storage keys), quotas are NCT's, and private-browsing data follows
NCT's private-data lifecycle. No page-supplied path or SQL crosses the
seam.

## First implementation slice

An isolated database-backend prototype: origin-scoped database
creation/reopening, one object store with deterministic key encoding,
put/get, atomic commit/rollback, correct close/reopen. Then connect a
minimal IndexedDB interface and its asynchronous request lifecycle
over it.

## Acceptance fixtures (initial)

- Independent origins cannot read one another's records.
- Committed records survive a browser restart.
- Aborted changes do not survive.
- Request completion is delivered to the correct realm.
- Retired page callbacks do not execute in replacement contexts.
- Version-change and transaction semantics receive dedicated fixtures
  as they are implemented.

## Integration precedent

WebKit's SQLite-backed IndexedDB implementation —
`SQLiteIDBBackingStore.cpp` in WebCore
(https://github.com/WebKit/WebKit/blob/main/Source/WebCore/Modules/indexeddb/server/SQLiteIDBBackingStore.cpp)
— as **design reference**. Do not transplant WebCore's database object
model. Gecko also uses a SQLite-backed IndexedDB, and Chromium
announced its own move toward a SQLite backend in 2026 (per the
sourcing research): all three engines converge on this foundation
while keeping their own web-facing semantics — the JSC pattern,
applied to storage.

## Open questions

- Managed provider (Microsoft.Data.Sqlite) vs a thin native SQLite
  adapter.
- Structured-clone implementation and stored format (see
  `structured-clone.md`).
- Browser-profile / storage-key ownership.
- Transaction scheduling across multiple contexts.
- Database-file and index-key encoding.

## References

Upstream and precedent links inline above. Related engineering
records: the capability ledger's IndexedDB entry and the IndexedDB
implementation programme in `tasks-lists/` when opened — this record
references them; it does not duplicate their task queue.

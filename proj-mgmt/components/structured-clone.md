# Structured clone — JSC reuse investigation

- **Capability:** serialization and transfer machinery for JavaScript
  values — shared by the IndexedDB stored format, worker messaging,
  and `postMessage`.
- **Candidate:** reuse of JavaScriptCore's existing
  serialization/transferable-object machinery through another narrow
  native shim (the Option E pattern), vs an NCT implementation.
- **Component adoption state:** **Investigate**.
- **Research reviewed:** 2026-12-05.

## Why this record exists

Structured clone is a shared architectural prerequisite: IndexedDB
(`sqlite-indexeddb.md`) needs a stored format for values; workers and
browsing-context messaging need value transfer between realms. The
question is how much of that machinery already exists inside the
engine NCT ships, reachable through the shim — and how much is
web-platform semantics that is NCT's regardless.

## What is established

- It is **not established** that a suitable standalone public JSC
  structured-clone API covers NCT's required semantics. The sourcing
  research (2026-12-05) did not find one.
- Some broader browser serialization machinery resides in **WebCore**
  and depends on WebCore objects — that part is not reachable as a
  library (see `README.md`, Reference sources).
- NCT implements the web-specific transfer/serialization semantics
  regardless of the investigation's outcome: which types are
  cloneable, what transfer means for an ArrayBuffer (detach and
  identity at the receiver), error behaviour for uncloneables, and how
  cloned values enter a realm's identity space.

## The investigation (in place of an API mapping)

This record is an investigation, not an implementation-ready
component; its seam and mapping fields hold questions instead:

1. What serialization/transfer machinery does the certified JSC build
   already contain, and what of it can the shim reach through a narrow
   exported entry point — particularly ArrayBuffer transfer and native
   JS value round-trips?
2. For each type in the cloneable matrix, does the native path cover
   it, cover it with different semantics than the web platform
   requires, or not reach it at all?
3. Where the native path falls short, what is the managed-side cost of
   covering the remainder — and does a hybrid (native for the types it
   covers, managed for the rest) keep one coherent semantics, or does
   it create two?

## First implementation slice

The feasibility probe itself: enumerate what the shim can reach, then
run the cloneable-type matrix as a round-trip fixture — plain objects,
arrays, Date, RegExp, Map/Set, typed arrays, ArrayBuffer (copy and
transfer) — and record, per type, whether the native path covers it.
The probe's output is the completed version of this record: either a
real API mapping (promote toward Preferred candidate) or a bounded
NCT-implementation scope (close as Rejected-with-reason and record the
managed design's entry point).

## Ownership and lifetime (constraints on any outcome)

Cloned values cross realm and thread boundaries; handles produced by
any native path follow the standing lifetime rules (explicit owner,
retirement through the live allocation record — `../facts.md` §5).
A stored format (IndexedDB) additionally outlives the process, so a
native in-memory representation is not automatically a storage format.

## Open questions

- The three investigation questions above.
- Stored format for IndexedDB: versioned managed encoding vs native
  serialization bytes (with the versioning risk that implies).
- Transfer semantics at the execution-owner boundary for worker
  messaging, once workers are designed.

## References

Consumers of the outcome: `sqlite-indexeddb.md` (stored format), the
workers/browsing-context programme in `tasks-lists/` when opened.
The shim precedent: `../source-map.md` §1 (realm construction).

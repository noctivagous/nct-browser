# NCT Browser — project-management tracker

The programme tracker and engineering reference for NCT Browser,
located at `proj-mgmt/` in the nct-browser repository root (landed at
commit `e7b838d`). It provides current programme state, settled
architectural knowledge, implementation navigation, investigation
continuity, verification guidance and external component integration
references. The detailed engineering record and work queue remain in
`tasks-lists/`. Current-state snapshots and durable technical
references have independent update lifetimes.

## What each file is authoritative for

| Question | Authoritative source |
|---|---|
| What is actually implemented | the source code |
| What is observably correct | tests and measured evidence (Checks, ParityChecks, captures) |
| Current platform capability and known implementation limitations | `capability-map.md` |
| Detailed investigation history | the engineering ledger in `tasks-lists/` |
| The work queue | `tasks-lists/` |
| Settled design | `facts.md` |
| Implementation navigation (where things live) | `source-map.md` |
| Unresolved causal questions | `investigations.md` |
| How to reproduce the evidence | `verification.md` |
| Programme overview | `status.md` and the Gantt (`index.html`) |
| External component selection and integration mappings | `components/` |
| Actual incorporated dependency versions | Build configuration, dependency manifests and verified binary records |

## Files

- `facts.md` — the settled architecture, concepts and decisions, with
  design-vs-implementation status marked where the two differ.
- `status.md` — where the programme stands: landed/closed, in flight,
  next, and the standing capability inventory. A dated snapshot,
  refreshed at landings.
- `source-map.md` — implementation and ownership map: per subsystem,
  the main files/classes, owning layer, dependencies, and boundaries.
- `investigations.md` — live questions and negative evidence: what is
  established, which hypotheses are eliminated, what remains, and the
  next discriminating evidence.
- `verification.md` — how to reproduce the evidence: environment,
  certified native runtime, gate regimes, comparison and replay
  harnesses, trace flags, verification debt.
- `components/` — external component sourcing: the standing policy,
  the record format and adoption states, the candidate index, and full
  records for adopted foundations and the leading candidates
  (`components/README.md`).
- `index.html` + `gantt-data.js` — the Gantt chart (d3.js v7 from CDN;
  data in `gantt-data.js`, drawn from `facts.md` and `status.md`).

## Reading orders

- **New developer:** README → `facts.md` → `source-map.md` →
  `verification.md` → relevant component records
- **Implementing agent:** `status.md` → `investigations.md` →
  `source-map.md` → the relevant component record, if applicable →
  the ledger → source
- **Consulting colleague:** `status.md` → `investigations.md` →
  `source-map.md` → the relevant component record, if applicable →
  source
- **Project owner:** Gantt → `status.md` → `facts.md`; the components
  index when considering sourcing decisions
- **Developer opening an externally sourced capability:** task-list
  entry → components index → the component record → `source-map.md` →
  source

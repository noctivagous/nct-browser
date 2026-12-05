# NCT Browser — project-management tracker

The programme tracker for the NCT Browser project, at `proj-mgmt/` in
the nct-browser repo root (landed at commit `e7b838d`). It is the
programme's current-state reference and navigation layer; the detailed
engineering record remains `tasks-lists/` in the repo.

## What each file is authoritative for

| Question | Authoritative source |
|---|---|
| What is actually implemented | the source code |
| What is observably correct | tests and measured evidence (Checks, ParityChecks, captures) |
| Detailed investigation history | the engineering ledger in `tasks-lists/` |
| The work queue | `tasks-lists/` |
| Settled design | `facts.md` |
| Implementation navigation (where things live) | `source-map.md` |
| Unresolved causal questions | `investigations.md` |
| How to reproduce the evidence | `verification.md` |
| Programme overview | `status.md` and the Gantt (`index.html`) |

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
- `index.html` + `gantt-data.js` — the Gantt chart (d3.js v7 from CDN;
  data in `gantt-data.js`, drawn from `facts.md` and `status.md`).

## Reading orders

- **New developer:** README → `facts.md` → `source-map.md` →
  `verification.md`
- **Implementing agent:** `status.md` → `investigations.md` →
  `source-map.md` → the relevant ledger record
- **Consulting colleague:** `status.md` → `investigations.md` →
  `source-map.md` → source
- **Project owner:** Gantt → `status.md` → `facts.md`

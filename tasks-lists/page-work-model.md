> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 3 / PARTIAL 8 / OPEN 17 / SUPERSEDED 0 / UNVERIFIED 1 (of 29 entries).
> Leg 2 correction pass 2026-12-08: counts regenerated from the
> disposition register (tasks-lists/reconciliation-2026-12-08-
> register.md); see the reconciliation record's LEG 2
> CORRECTIONS section.
> Basis: the capability ledger through section 255 (code 0a4c0e4,
> records 7b52f0d), proj-mgmt/investigations.md (h)-(k) including
> the Group B correction-block addendum, front-info/
> measurements.json through the group-b-corrections-2026-12-08
> run, and the git history of main through 7b52f0d. Every item in
> this file carries a disposition in the reconciliation record
> (tasks-lists/reconciliation-2026-12-08.md); the ordered open
> residue, form-drift list and unverified list live there.
> Nothing below was rewritten: where a listed form no longer
> matches reality, the record says so and states the current form.

# Page work model: implementation tasks

Implement the model in [plans/page-work-model.md](../plans/page-work-model.md). Also read [page profiling and scheduling](../plans/page-profiling-and-scheduling.md), [progressive presentation and ownership](../plans/progressive-presentation-and-ownership.md), and [layout scaffolding and caching](../plans/layout-scaffolding-and-caching.md).

The goal is a page-scoped model that observes the actual document and its demands, identifies work and dependencies, and can eventually coordinate safe scheduling. It should remain useful as resource proportions and website trends change. Research suggests experiments; it does not define fixed page categories or correctness rules.

Start by inspecting current code, tests, working tree and repository instructions. Reuse the existing `PageContext`, navigation lifecycle, scheduler, resource collectors, snapshot/revision tracking and Activity trace. Preserve unrelated work and the guideline-based layout kernel. Work in independently testable slices and record evidence; a type, comment or debug display alone does not establish correctness.

## 1. Inventory and define the boundary

- [ ] Map document mutations, resource discovery and completion, viewport changes, script tasks, layout and paint, cancellation and navigation replacement.
- [ ] Identify ownership and thread or executor boundaries, generation and revision checks, and unavailable events.
- [ ] Define browser-local responsibilities and interfaces; do not introduce a broad `Nct.Platform` package or parallel implementations.
- [ ] Document current observations, missing information and conservative fallback behavior.

## 2. Build an observe-only model

- [ ] Add a bounded page-context-owned model recording what exists (document, resources, scripts, media, controls), what is happening (loading, mutations, scrolling, interaction, animation where observable), what is needed (presentation, interaction, geometry queries, anchors, accessibility), and what is ready (styles, fonts, measurements, resources, valid snapshots).
- [ ] Include generation, timings, relevant revisions and explicit unknown or unavailable states. Do not infer infinite scrolling, active media or unused code from a single observation.
- [ ] Avoid retaining page text, secrets or unbounded per-node data. Define limits and how dropped observations are reported.
- [ ] Initially do not change scheduling or page behavior. The model should become idle when no events occur.

## 3. Integrate lifetime and tracing

- [ ] Feed the model from existing navigation, resource, document, viewport, layout and paint paths without duplicating their work.
- [ ] Attribute callbacks and background results to the correct navigation. Handle cancellation, replacement, failure and disposal safely.
- [ ] Expose a read-only snapshot in the Activity drawer: observations, demands, pending and running work where known, and model revisions. Mark unavailable instrumentation explicitly.
- [ ] Add deterministic tests for overlapping navigation, late resources, disposal, repeated updates, observation limits and idle behavior.

## 4. Establish fixtures and a baseline

- [ ] Create or reuse deterministic fixtures for a long text document, many images including a gated image, a JavaScript-populated HTML shell, and repeated scroll-triggered content additions.
- [ ] Include viewport changes, anchor jumps, geometry queries, mutations and navigation replacement.
- [ ] Record browser and engine revisions, environment, commands, first paint, total work, stage timings, memory where available, and observable results.
- [ ] Compare against the existing non-optimized path and, where supported, Chrome at matched viewport, scale, fonts and page state. Distinguish observations from fixture assumptions.

## 5. Represent demand and work

- [ ] Define page-scoped demands and work items for first presentation, visible content, interaction, geometry queries, resource completion and background preparation.
- [ ] Identify each item's owner, lifecycle, dependencies or unknown dependencies, cancellation and relevant input revisions.
- [ ] Define event wakeup, completion and invalidation feedback, and settling. Test overlapping demands, cancellation, superseded results and fairness. Keep the existing execution path as fallback.

## 6. Pilot one scheduling strategy

- [ ] Choose one narrowly scoped strategy based on baseline evidence, such as prioritizing eligible near-viewport image requests, and make it switchable for comparison.
- [ ] Preserve required script and stylesheet ordering, author hints, network/security policy and entitled requests. Do not silently block resources or change web-observable behavior.
- [ ] Compare enabled and disabled runs for first paint, interaction, total completion, memory, starvation and correctness. Retain a strategy only if measurements justify it; report negative or inconclusive results.

## 7. Evaluate dependencies and reuse

- [ ] Use the research-leads table in the page work model to audit what JavaScriptCore, Lexbor, the CSS engine and NCT already do before implementing new mechanisms.
- [ ] Select measured repeated work, such as text measurements or a stable layout scaffold, for a limited reuse experiment.
- [ ] Track inputs and invalidate on relevant document, style, font, resource, interaction or viewport changes. Fall back to full recalculation when validity cannot be established.
- [ ] Compare incremental results with fresh full layout, including geometry, paint, hit testing and script-observable results. A resource hash alone does not establish that layout or script effects remain valid.

## 8. Report and handoff

- [ ] Run browser and engine checks, deterministic fixtures, progressive-presentation and navigation regressions, and supported rig comparisons.
- [ ] Record exact commands, revisions, results, performance measurements, skipped tests and remaining gaps. Update the plan and architecture documentation to match implementation.
- [ ] Summarize the next justified slice. Do not expand into full streaming HTML, Web Streams, persistent cross-navigation caches or a general-purpose platform package without a separate supported task.

The first milestone is an **observe-only model with deterministic lifecycle tests**. Use the resulting evidence before changing scheduling decisions.

## Note from the responsiveness programme (2026-12-02)

Recorded in tasks-lists/responsiveness.md (programme record section). Facts this model must build on, all landed and gated (Checks §§1–79, ParityChecks, suite 24/25):

- The view exposes a measured lifecycle event stream (`BrowserPageView.NavigationProgress`: stage, counted detail, elapsed) — the model's observation feed should consume this rather than invent a parallel one.
- Font collection is now background work owned by the page context (`PageContext.FontsTask`, generation-checked, bumps StyleRevision + ContentChanged on landing). It is the first landed instance of the model's "work that completes after publication" shape.
- The cascade exposes phase timings (match / element loop / offer / resolve) and the shell navigation pipeline runs off the UI thread; a paint-triggered relayout still runs on the UI thread — the named residual this model should address.
- Nothing in the responsiveness programme changed scheduling behavior; the observe-only boundary above stands.

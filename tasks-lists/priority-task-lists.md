> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 38 / PARTIAL 7 / OPEN 7 / SUPERSEDED 1 / UNVERIFIED 0 (of 53 entries).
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

# Priority task lists

These are work queues for the [prioritized backlog](browser-priority-backlog.md). Unchecked means not yet verified for this programme, not necessarily unimplemented. Reconcile the current code, commits and evidence before starting each slice. Use the backlog's architecture rules and completion checklist throughout.

## Priority 0 — current state and correctness gates

- [x] Record browser and engine commits, submodule state, working-tree changes, native dependencies, rig configuration and executable provenance.
- [x] Run Browser.Checks, ParityChecks and applicable comparison fixtures; record commands, environment, failures and skipped checks.
- [x] Reconcile current Slashdot evidence and open blockers with code and existing reports; capture comparable viewport and state.
- [x] Map page, realm, scheduler, resource, layout and UI ownership, thread affinity, budgets, cancellation and stale-result publication.
- [x] Record the baseline and choose the first reduced, reproducible issue; add diagnostic seams only where evidence requires them.

## Priority 1 — immediate safety boundaries

- [x] Inventory current origin, CORS, credentials, cookie, redirect, private-network and debug controls; distinguish implemented behavior from stale notes.
- [x] Reproduce suspected script-initiated navigation policy gaps with controlled allowed and denied cases; fix confirmed bypasses.
- [x] Audit proxy handling, DNS resolution, address pinning and each redirect hop; test denied targets and rebinding scenarios without weakening the gate.
- [x] Audit cookie origin isolation and SameSite behavior; implement confirmed gaps with cross-site and redirect fixtures.
- [x] Verify debug access is opt-in, authenticated and does not expose credentials; test rejection paths and teardown.
- [x] Define renderer/shell process isolation and IPC authority, lifetime, crash and resource limits before claiming a sandbox.
- [x] Run security and navigation regressions; record remaining boundaries in [network access](../docs/page-network-access.md) and [security boundary](../docs/PRIVILEGE-BOUNDARY.md).

## Priority 2 — scripts and dynamic DOM foundations

- [x] Reproduce the current first causal script blocker on a target page; confirm whether previously reported APIs are already implemented.
- [x] Investigate MutationObserver using the existing mutation journal and microtask queue; implement a scoped slice only after an observed failure is reduced.
- [ ] Cover observer records, subtree options, batching, ordering, disconnect, reentrancy and page replacement against deterministic fixtures.
- [x] Complete the [module runtime spike](javascript-module-scripts.md): identify the bundled runtime, prove same-realm linking or document why it cannot be supported, and choose a maintainable approach.
- [x] Implement supported module graph, fetch policy, lifecycle and ordering slices with explicit unsupported cases; verify classic scripts remain correct.
- [x] Re-run affected site captures and record newly exposed errors separately from the original blocker.

## Priority 3 — request, response and resources

- [x] Inventory existing fetch methods, headers, bodies, CORS, credentials, preflight, response filtering, redirects and cancellation.
- [x] Select one demonstrated gap; add controlled multi-origin fixtures for allowed, denied and failure paths before extending the contract.
- [x] Verify encoding, redirects, cookies and origin checks at each applicable request and response boundary.
- [x] Exercise resource discovery and replacement for late images, fonts and SVG images, including errors, cancellation and stale results.
- [x] Retain scheduler limits and ownership; expose useful per-hop and resource diagnostics and run network regressions.

## Priority 4 — rendering and interaction correctness

- [x] Capture matching NCT and Chrome page state, viewport, scale and fonts; compare DOM and computed styles before geometry and paint.
- [x] Reduce the earliest visible generic mismatch to a small fixture, identify its responsible layer, and fix it without site-specific rules.
- [ ] Work through measured text wrapping, table, flex and grid residuals; check geometry, paint and hit testing together where relevant.
- [x] Verify transforms, scrolling, form controls, input and accessibility against focused cases exposed by target pages.
- [x] Re-run relevant engine/browser checks and the affected site comparison; document residual mismatches and screenshot limits.

## Priority 5 — progressive work and concurrency

- [x] Reconcile landed scheduler and resource work with the [scheduler list](page-work-scheduler.md) and [page model](page-work-model.md).
- [x] Establish ownership, cancellation and version-validity contracts before moving work to other threads.
- [ ] Capture baseline first paint, responsiveness, completion, CPU, memory and fairness for long-text, image-heavy and dynamic fixtures.
- [ ] Reproduce late discovery, viewport changes and superseded navigation with gated deterministic fixtures.
- [x] Trial one bounded, switchable scheduling or reuse strategy; compare with the existing correct fallback and retain it only if evidence supports it.
- [x] Verify shared budgets, starvation, cancellation, disposal and publication of results across overlapping pages.

## Priority 6 — document and application capabilities

- [x] Audit landed DOM, forms, labels, history, navigation and storage behavior; select confirmed gaps from controlled application fixtures.
- [x] Implement and verify observer/live-DOM needs in coordination with Priority 2 rather than creating a separate event loop.
- [ ] Cover back/forward, same-document navigation, storage isolation, session storage and events with lifecycle and privacy checks.
- [ ] Stage accessibility roles, names, focus and native input; verify with real assistive technology and record manual coverage.
- [x] Define custom-element and Shadow DOM ownership, lifecycle, style and event boundaries before implementing staged support.
- [ ] Scope page text selection separately with geometry, invalidation and interaction fixtures.

## Priority 7 — embedded contexts and rich surfaces

- [x] Define iframe browsing-context ownership, origin/sandbox policy, navigation, teardown and process-isolation relationship; pilot a controlled same-origin child.
- [x] Design Canvas 2D backing-store ownership, resource limits and security; implement and verify a small drawing and readback slice.
- [ ] Audit media codecs, host integration and permissions; exercise local synthetic media controls and teardown before streaming or DRM.
- [ ] Define dedicated-worker realm, origin, messaging, task queue, limits and termination; pilot local messaging and error handling.
- [ ] Validate each surface independently, including failures, cancellation, navigation replacement and accessibility or input where applicable.

## Priority 8 — advanced and long-term platform work

- [x] Prioritize advanced capabilities only against a measured scenario and prerequisites from earlier priorities.
- [x] Scope Web Streams with backpressure, cancellation, errors and ownership before broader integration.
- [x] Scope service workers and offline/cache APIs with lifecycle, origin isolation, quotas and update behavior.
- [ ] Expand storage, accessibility, graphics and media in independently verified slices with permissions and resource limits.
- [x] Evaluate extraction into shared packages only when another consumer or distribution requirement exists; document unsupported behavior.

## Completion for every slice

- [ ] Capture the starting revisions and a reduced failure, then identify the owning layer and relevant standards.
- [ ] Verify successful and failure/cancellation paths with appropriate deterministic checks and reference comparisons.
- [ ] Update the relevant detailed programme and evidence, including limitations and skipped checks; report source and executable provenance separately.

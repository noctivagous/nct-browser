> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 1 / PARTIAL 8 / OPEN 2 / SUPERSEDED 0 / UNVERIFIED 0 (of 11 entries).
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

# NCT Browser: prioritized implementation backlog

## How to use this backlog

This is a prioritized map of major work, not a claim that every feature is missing or that all tasks must be completed before a browser can display a page. At each start, inspect the current browser and pinned engine code, working trees, latest tests, live investigations and concurrent work. Reconcile stale documentation and reports with actual revisions. Keep site-driven causal blockers visible, but implement general behavior with deterministic fixtures and standards-linked checks.

Related detailed lists: [major feature programmes](major-browser-feature-programmes.md), [web platform APIs](web-platform-api-programme.md), [JavaScript modules](javascript-module-scripts.md), [page work model](page-work-model.md), and [page work scheduler](page-work-scheduler.md). Existing planning sources include [standards backlog](../docs/standards-backlog.md), [architecture](../docs/ARCHITECTURE.md), [security boundary](../docs/PRIVILEGE-BOUNDARY.md), and [site reference](../testref-websites/slashdot.md).

Actionable checklists for each level are in [priority task lists](priority-task-lists.md).

For the NVIDIA loading and Windows responsiveness investigation, see [responsiveness tasks](responsiveness.md).

## Architecture rules

- Preserve `Nct.Layout`'s guideline geometry and existing browser formatting layer. Generic geometry and reusable scaffolding belong in the engine; web-specific behavior belongs in its browser formatting layer or the browser, according to existing dependencies. Do not introduce a render tree, compositor or new process architecture merely to match a textbook pipeline.
- `Nct.Browser.Core` owns reusable host-neutral browser foundations, transport contracts, native JS/HTML adapters and shared mechanisms. `Nct.Browser.Rendering` composes page contexts, web policy, resource ownership, layout, paint and interaction. `Nct.Browser.App` owns shell, UI-thread and native platform integration. Verify current boundaries before moving code; add namespaces or local projects when justified, and avoid dependency cycles.
- The page work model describes demand, dependencies and validity; the browser scheduler handles eligible work and shared budgets; existing components do the work; the page owner validates and publishes coherent state. The JS task queue and microtask checkpoints retain their web semantics. Background workers use isolated inputs and cannot mutate the live document or page realm without a proven ownership contract.
- Add a new architecture boundary when a tested capability needs it, with its owner, lifetime, cancellation, thread affinity, security, diagnostics and fallback defined. Keep broader `Nct.Platform`/`Nct.WebPlatform` packaging optional until a second consumer or distribution requirement justifies extraction.
- Standards and WPT guide observable behavior; controlled fixtures, reference-browser comparisons and rig evidence identify actual gaps. No site-specific patches, silent semantic approximations, security bypasses, or claims of conformance based only on a screenshot.

## Priority 0 — establish current state and correctness gates

**Work:** Reconcile latest code, engine pin, browser and engine commits, uncommitted changes, rig configuration, build provenance, security policy, first/second-flight evidence and open site blockers. Run Browser.Checks, ParityChecks and supported comparison fixtures before adding behavior. Record exact commands, revisions, viewport/scale/fonts, results and skipped tests. Audit current concurrency from the outset: identify page, JavaScript realm, scheduler, resource, layout and UI ownership; existing shared budgets; cancellation and stale-result checks; and the thread or executor each path actually uses.

**Placement:** existing checks, `tools/compare`, `docs/ARCHITECTURE.md`, `docs/standards-backlog.md`, and `testref-websites/`.

**Architecture addition:** define or clarify concurrency-aware ownership, lifetime, cancellation and result-publication contracts from the outset, even when work still executes serially. Improve observability or deterministic test seams where baseline evidence requires them. Keep published build, source commit and submodule revision distinct.

## Priority 1 — close immediate safety boundaries

**Work:** Audit actual landed origin, CORS, credentials, private-network and redirect behavior. Address confirmed gaps around script-initiated navigation, proxy/DNS address pinning, cookie isolation/SameSite and debug exposure. Test denied and allowed cases with controlled local origins and a narrowly scoped rig override. Design process isolation before treating arbitrary content as safe.

**Placement:** `Nct.Browser.Rendering` page context, origin/CORS/private-network policy; `Nct.Browser.Core` transport, cookies and bindings; `Nct.Browser.App` shell/debug controls. Follow the current code and [network access](../docs/page-network-access.md) rather than duplicating policy.

**Architecture addition:** explicit origin/capability and request-policy contracts; an independently designed renderer/shell process and IPC boundary when implemented. Define authority, lifecycle, limits and crash behavior. CORS response filtering is not a private-network request gate, and a capability switch is not a sandbox.

## Priority 2 — script execution and dynamic DOM foundations

**Work:** Address verified causal page blockers such as URL/URLSearchParams, Image constructor or MutationObserver only after checking latest landed work. Implement the [module-script programme](javascript-module-scripts.md), starting with the native runtime capability spike and real module semantics. Preserve script eligibility, ordering, events, promises, microtasks, navigation cancellation and the same page realm.

**Placement:** `Nct.Browser.Core/JavaScript` for runtime adapter, bindings and JS scheduling; existing browser document facade in the layout engine for generic tree/mutation machinery; `Nct.Browser.Rendering` for page-aware host bridges and HTML script coordination.

**Architecture addition:** a narrow module-runtime/host contract and module map only when the runtime spike proves how they should work. A mutation delivery boundary may be needed to bridge the document journal to microtask checkpoints. Do not silently approximate live module bindings or create a competing event loop.

## Priority 3 — request/response and resource pipeline

**Work:** Extend Fetch/CORS in coherent tested slices: methods, headers, bodies, preflight, credentials, redirects, response filtering, cancellation and origin rules. Audit URL/encoding and correct resource lifecycle, including late images, source changes, font availability and safe SVG-as-image. Keep non-script resource semantics distinct from script-readable Fetch.

**Placement:** existing `PageFetcher`, `Resources/`, `CookieJar`, `TextDecoding`, and network services in Core; browser policy, resource selection, page context and image/font integration in Rendering; native decoding and font services at host boundaries.

**Architecture addition:** richer request/response contracts, observable per-hop diagnostics and resource ownership/revision tracking as needed. Use existing scheduler/coordinator and maintain limits, backpressure, cancellation, deduplication and stale-result disposal. Web Streams and persistent caching are later slices, not prerequisites for every response.

## Priority 4 — rendering and interaction correctness

**Work:** Fix the earliest demonstrated generic CSS, layout, font, paint and interaction blockers from reduced site fixtures and existing suite residuals. Verify DOM, computed style, geometry, paint, scrolling and hit testing at matched viewport and state. Include transform geometry, text wrapping, tables/flex/grid, accessibility and user controls when observed. Distinguish reported historic gaps from current behavior.

**Placement:** engine `csharp/Nct.Layout/Browser` for CSS/cascade, box generation and formatting; generic geometry in `Nct.Layout`; `Nct.Browser.Rendering` for host text measurement, painting, image/controls and hit testing; App for platform input and UI accessibility.

**Architecture addition:** coherent versioned layout/paint/interaction snapshots and explicit invalidation dependencies where tested work requires them. Retain whole-document recalculation as the correct fallback. Don't infer that paint layers or GPU compositing are mandatory without evidence.

## Priority 5 — progressive work and concurrency

**Work:** Continue the observe-first [page model](page-work-model.md) and [scheduler](page-work-scheduler.md), reconciling already landed scheduler and image/stylesheet integration before adding any parallel mechanism. This is the stage for **measured expansion of concurrency**, not the first time ownership and cancellation are considered. Fix late discovery and lifecycle gaps with gated tests. Measure first paint, responsiveness, completion, CPU, memory and fairness on long text, image-heavy and dynamic fixtures; move independent work only when results justify it.

**Placement:** existing `PageContext`, browser work scheduler/coordinator and Activity trace; component-specific work stays in its established parser, layout, resource or host service.

**Architecture addition:** page-scoped demands and work records, versioned immutable/isolated worker inputs, shared resource budgets and serialized owner-side acceptance. The page owner and UI thread have distinct responsibilities even if the current host uses the same thread. Retain the existing serialized or whole-document path as a correctness fallback; parallel layout is not an early requirement. Streaming HTML and dependency-aware reuse require their own correctness contracts; do not make heuristic page labels determine semantics.

## Priority 6 — document and application capabilities

**Work:** Implement scoped MutationObserver and live DOM behavior, forms/labels and platform accessibility, history/navigation, storage events/session storage, custom elements and Shadow DOM as demonstrated by fixtures and target sites. Verify what's already landed before scheduling work. Page-level text selection is a separate interaction and geometry programme.

**Placement:** document/tree and browser formatting layer for DOM/layout primitives; Core JS bindings and scheduler for web-facing objects and callbacks; Rendering for page-owned interaction and geometry; App for platform accessibility and native input.

**Architecture addition:** explicit DOM observation/microtask and accessibility-tree boundaries; component/shadow-tree and event/style scoping when supported. Storage must be origin/profile scoped with quota, persistence, permissions and privacy decisions.

## Priority 7 — embedded contexts and rich surfaces

**Work:** Scope iframes, Canvas 2D, video/audio and workers independently. Start with local deterministic fixtures: same-origin iframe, basic canvas drawing, local media playback and dedicated-worker messaging. Do not make YouTube playback, streaming, DRM or arbitrary third-party embedding the initial gate.

**Placement:** browsing-context and policy coordination in browser services/Rendering; JS bindings and host-neutral contracts in Core; native surfaces, codecs, window and UI integration in App or dedicated adapters; layout engine for generic sizing and placement.

**Architecture addition:** child browsing contexts and origin isolation; surface/backing-store ownership and security for canvas; media pipeline and resource lifetime for playback; separate realm/task and structured messaging for web workers. These are different from the browser's internal worker pool. Align iframe work with process-isolation design.

## Priority 8 — advanced and long-term platform work

**Work:** Add Web Streams, advanced module features, service workers, offline/cache APIs, richer storage, accessibility breadth, advanced media and graphics when measured scenarios and foundations justify them. Design quotas, permissions, privacy, resource limits and lifecycle before exposing persistent or device capabilities.

**Placement:** browser-local contracts and standards-specific behavior first, backed by maintained libraries or host adapters where suitable. Extract shared projects/packages only after real ownership and distribution needs are demonstrated.

**Architecture addition:** only the specific tested capabilities required—e.g. stream backpressure/cancellation, service-worker lifecycle, origin-scoped persistence or graphics-device isolation. Keep these independent of the layout kernel.

## Per-slice completion checklist

- [ ] Verify the feature is actually missing or incomplete at the current revision; capture a reduced failure before implementing.
- [ ] Link relevant standard sections, exact WPT revision/harness and fixtures. Record normal and failure/cancellation behavior, security boundaries and unsupported cases.
- [ ] Run relevant browser and engine checks, deterministic lifecycle tests, comparison tools and Windows-rig checks where required. Mark unavailable runs blocked, not passed.
- [ ] Compare equivalent Chrome/NCT inputs and state; separate server variation, missing instrumentation and site blockers from browser defects. Report observable results and residuals without claiming broad conformance.
- [ ] Update architecture and status documents, and record commits, submodule pin, clean/dirty state, build and publish provenance. Coordinate parallel work and avoid overwriting it. Commit or push only when authorized by the user or standing instructions.

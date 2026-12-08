> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 9 / PARTIAL 18 / OPEN 6 / SUPERSEDED 0 / UNVERIFIED 1 (of 34 entries).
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

# Major browser feature programmes

This list collects major browser capabilities beyond the separately scoped [JavaScript module-scripts programme](javascript-module-scripts.md). It is a set of work programmes and verification targets, not a claim that every item is absent. Check the current source, pinned engine, rig results and concurrent work before starting. The broader order, code placement and architecture decisions are in [browser-priority-backlog.md](browser-priority-backlog.md).

Use independently testable slices and controlled local fixtures. For every observed site failure, trace the first causal blocker, verify the applicable standard, add a regression and relevant WPT when practical, and implement reusable behavior. Preserve security boundaries and the guideline-based layout kernel. Record unsupported behavior, commands, revisions, artifacts and blocked tests; a screenshot is not evidence of complete support. The [web platform API programme](web-platform-api-programme.md) tracks the API inventory, site evidence and implementation slices across these programmes.

## 1. MutationObserver and dynamic updates

- [ ] Check the latest Slashdot investigation and existing DOM mutation journal before implementing; identify the actual observer-related exception and first missing behavior.
- [ ] Build a focused MutationObserver slice with child-list, attribute and character-data records, supported options, subtree behavior, batching, microtask delivery, `takeRecords()` and `disconnect()` as applicable. Verify observable ordering against the DOM Standard and reference browser.
- [ ] Test nested changes, detached nodes, reentrant callbacks, exceptions, navigation replacement and lifetime. Reuse document mutation infrastructure and the existing JS microtask scheduler; do not deliver callbacks synchronously merely because a mutation was recorded.

## 2. Fetch, CORS and credentials

- [ ] Audit the landed checked transport, CORS slice, private-network gate, cookie jar and current JS binding. Document supported and rejected request methods, headers, bodies, credentials and redirect modes.
- [ ] Extend only a coherent subset at a time. Add CORS preflight before accepting requests that require it; test credential and response-header exposure rules, redirects, abort and page teardown using controlled origins.
- [ ] Preserve existing origin checks, private-network protections and safe failure behavior. Test both whether requests are sent and what responses scripts may read; these are different security questions.

## 3. Iframes and browsing contexts

- [ ] Before loading child documents, define browsing-context ownership, origin and sandbox policy, navigation, resource limits, lifetimes, and interactions with planned process isolation. Do not expose parent DOM to a cross-origin child.
- [ ] Pilot a controlled same-origin local iframe: child document loading, layout/paint, focus and input routing, navigation, resize and teardown. Verify nested/failed/superseded loads and appropriate event ordering.
- [ ] Stage cross-origin isolation, sandbox attributes, frame APIs and process boundaries separately; fail safely for unsupported cases.

## 4. Security and process isolation

- [ ] Audit current private-network policy for script-initiated navigation, proxy connections and DNS/connection pinning; verify actual landed state before choosing fixes. Keep the explicit rig-only override narrow and visible.
- [ ] Design and prototype process boundaries for page execution, rendering and privileged shell/host services, including IPC validation, process lifecycle, resource limits, crashes and cleanup. Avoid claiming a sandbox before independent verification.
- [ ] Stage CSP, HSTS, permissions, cookies/SameSite and related protections as separate evidenced slices. Debug access must remain opt-in and authorized.

## 5. Streaming HTML and lifecycle

- [ ] Reconcile [streaming design](../docs/streaming-html-design.md) with the current Lexbor shim, page owner and scheduler. A streaming network response alone is not incremental document parsing.
- [ ] Prototype incremental input/import with bounded buffers, parser/script/style ordering, publication, cancellation and cleanup. Use deterministic chunk-gated fixtures and compare observable DOM, script order and presentation with Chrome.
- [ ] Record unsupported parsing and lifecycle behavior and retain the full-buffer fallback until equivalence is proven.

## 6. Custom elements and Shadow DOM

- [ ] Audit current DOM tree, bindings, custom-element hooks, style matching and accessibility. Specify ownership and ordering before extending the existing model.
- [ ] Stage registration, upgrade and lifecycle callbacks, then shadow roots, slots, style and event boundaries, focus and accessibility. Test observable behavior and teardown against relevant standards and WPT.

## 7. SVG images and Canvas 2D

- [ ] Reproduce the reported failure to decode external SVG as `<img>`, including same-origin/policy checks, intrinsic dimensions, scaling, caching, lifecycle and safe handling of external dependencies. Reuse SVG rendering where appropriate; do not assume inline SVG support provides image semantics.
- [ ] Separately design a Canvas 2D surface with explicit backing-store ownership, host integration and limits. Implement a small tested drawing slice, image loading, resizing, state and teardown before broadening APIs. Verify security and readback behavior before exposing pixel data.

## 8. Video and audio

- [ ] Audit host and native media capabilities, codec licensing/availability, lifecycle and surface ownership. Define permissions and safe resource loading.
- [ ] Use local synthetic media to test poster, play/pause, duration, seeking, errors, controls and navigation teardown. Streaming, adaptive playback, Media Source Extensions and protected content are separate later milestones; do not make YouTube playback the initial gate.

## 9. Dedicated workers

- [ ] Define a separate worker realm, origin/capability model, structured messaging, task queues, termination and resource limits. A web worker is not the browser's internal worker pool.
- [ ] Pilot a local dedicated worker with message exchange, errors, cancellation and page teardown, then stage module workers and advanced APIs separately.

## 10. History, storage and app navigation

- [ ] Audit current navigation, history, URL/origin, `localStorage`, `sessionStorage` and storage-event behavior; reconcile stale documentation with code and tests.
- [ ] Test back/forward, reload, history state, same-document navigation, origin/profile isolation, storage events and replacement using a controlled local app. Implement only demonstrated gaps with explicit persistence, quota and privacy policy.

## Cross-cutting gates

- [ ] Extend the existing JS task/microtask and binding infrastructure as needed; test callback order, promises, exceptions, wrapper identity and reentrancy. Do not create parallel event loops or schedulers for each API.
- [ ] Include page-level text selection and platform accessibility as first-class work, including coherent geometry, names, roles, focus and real assistive-technology checks. Record manual file-picker and real IME proof separately.
- [ ] Run relevant Browser.Checks, ParityChecks, controlled fixtures and selected WPT with exact revisions and supported harnesses. Compare reference browser behavior at matched conditions and retain existing regressions.
- [ ] Update architecture, standards backlog and site evidence with what actually passed and remains partial. Record exact browser/engine revisions and rig/build/publish state. Do not equate a functional page with security or complete standards conformance.

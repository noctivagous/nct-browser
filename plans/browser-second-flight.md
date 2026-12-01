# Browser implementation: second flight

## Objective

Demonstrate that NCT's browser foundations work across a small, varied set of controlled pages and interactive fixtures, rather than only the first-flight Google search path. Exercise real navigation, input, dynamic updates, rendering, resource loading and the currently supported security boundary. A YouTube visit is an optional diagnostic probe, not a playback or flight-completion requirement.

This is an implementation and evidence plan, not a claim that the scenarios already pass or that NCT is safe for arbitrary web content. Keep generic layout and scaffolding in the existing layout engine, web semantics in the browser layer, and host services behind their established boundaries. Do not add site-specific workarounds or bypass policy to achieve a visual match.

## Starting point and operating rules

- First flight verified its local form and browser-side search chain; the live Google results attempt was blocked by a server-side unusual-traffic page. See [first flight](browser-first-flight.md) for the precise result, not a claim that live search results succeeded.
- At the planning checkout (browser `31a040e`, 2026-12-01), progressive presentation publishes after the document and initial styles while images continue, resource fetching is bounded and concurrent, and relevant ownership and snapshot checks exist. Recheck the actual revision, current implementation and test results before relying on these statements.
- **Network isolation work is already in progress separately.** Coordinate with its implementer; do not duplicate or overwrite it. Reconcile its landed commits and tests before running the cross-origin gates here. A conservative same-origin `fetch()` subset, if landed, is not full CORS; document the actual supported behavior and remaining private-network and process-isolation gaps.
- Record browser and engine commits, submodule pin, working-tree state, rig, OS, .NET and native dependencies, viewport, scale, fonts, locale, profiles and user-agent settings. Preserve unrelated changes. Use controlled development environments while the security boundary remains unfinished.
- Establish a baseline before changing behavior. For each observed failure, find the first causal blocker, reduce it to a local fixture, connect it to the relevant standard, add a meaningful regression, implement the reusable behavior, and rerun both fixture and scenario. Distinguish response differences, server-side blocks and missing instrumentation from browser defects.
- Mark each case passed, failed, blocked or not run with commands, revisions and artifacts. WPT harness results require the actual harness and test; adapted fixtures and visual comparisons are not official WPT passes. Never check a gate solely because a feature exists or a screenshot looks plausible.

## 1. Baseline and scenario selection

- [ ] Read [first flight](browser-first-flight.md), [architecture](../docs/ARCHITECTURE.md), [page network access](../docs/page-network-access.md), [privilege boundary](../docs/PRIVILEGE-BOUNDARY.md), [standards references](web-standards-references.md), and the comparison tooling instructions. Check for newer network-isolation and progressive-presentation results.
- [ ] Run the browser and engine checks, the reduced rendering suite, the first-flight local form and progressive-presentation fixtures on the supported rig. Record individual failures and existing residuals, rather than assuming earlier results still apply.
- [ ] Select and record a small controlled set: one document/article page, one search-results-style page, one multi-control form, and one dynamic application. At least the core fixtures must be local and deterministic. Include at least one additional ordinary live page only as a controlled observation, with a clear fallback if unavailable or variable.
- [ ] Compare NCT and Chrome at matched viewport, device scale, fonts and page state. Capture sanitized response/final URL, DOM, relevant styles, geometry, lines, screenshot, JS and network diagnostics. Document response or user-agent differences; do not claim a browser discrepancy without comparable inputs.

## 2. Interactive controls and forms

- [ ] Verify text input, focus and keyboard navigation, checkbox, select and button activation using real input paths. Test validation and GET and POST submission, successful controls, non-ASCII data, cancellation and navigation result against controlled endpoints.
- [ ] Check the existing first-flight and Browser.Checks coverage first; add only missing assertions or fixtures. Record selection, IME and platform accessibility limitations separately.
- [ ] Fix observed general failures and rerun the full local scenario in both browsers.

## 3. Dynamic updates and presentation

- [ ] Exercise a local app that updates the DOM after a timer and after a controlled network response. Verify task ordering to the extent supported, style/layout invalidation, paint, hit testing and current snapshot identity.
- [ ] Gate a slow image and verify first paint before image completion, correct relayout or repaint after arrival, and resource cancellation when navigation replaces the page. Keep the existing progressive-presentation regressions passing.
- [ ] Document unsupported script scheduling, streaming parsing or API behavior. Do not introduce unsafe concurrent reads of the live document to achieve a result.

## 4. Cross-origin and safety boundary

- [ ] Integrate and verify the separately ongoing network-isolation work. Test same-origin script fetch and initial/redirect denial, credentials, opaque origins, cancellation and late callbacks according to the implemented subset. Record whether CORS is supported or remains a follow-on.
- [ ] Use controlled distinct origins to distinguish script-readable responses from classic script, stylesheet, image and form loading. Do not impose a blanket same-origin rule on all resource types; compare the supported cases with a reference browser.
- [ ] Audit local/private network access, DNS and redirect behavior, and loopback test overrides. Implement or explicitly record as blocked any missing gate needed for the controlled scenario. Do not imply that CORS response filtering prevents requests to private services.
- [ ] Verify debug access remains opt-in and authorized, and document remaining process isolation, CSP, permission and origin-policy limitations. Use only the controlled rig until the security design is implemented and verified.

## 5. Navigation, history and lifetime

- [ ] Exercise links, back, forward, reload and a slow navigation interrupted by a newer one. Compare final URL, visible page, history behavior and diagnostics with the reference; distinguish shell navigation from script navigation.
- [ ] Verify failure before publication preserves the previous page, post-publication failures are reported, and old resource, script and layout results cannot mutate the new page. Test disposal and cancellation with gated operations.

## 6. Rendering breadth

- [ ] Select small fixture cases for flex, grid, tables, positioning, scrolling, multilingual text and font-sensitive wrapping. Use the existing reduced suite and WPT manifest before adding new cases. Record the current known residuals from the checked-out revision.
- [ ] Compare DOM, computed styles where supported, fragments, lines and painted output at controlled dimensions. For each difference, distinguish a missing diagnostic representation from observable geometry, paint, hit-testing or accessibility behavior.
- [ ] Fix demonstrated reusable defects with regressions. Keep the first-flight and progressive-presentation baselines green; report remaining differences and unsupported cases explicitly.

## 7. Optional YouTube diagnostic

- [ ] Only on the controlled development rig and under the documented security constraints, make a signed-out diagnostic visit if available. Record the response/final URL, visible shell, thumbnails, controls, failed resources, first script errors and missing APIs, with sensitive data redacted. Compare with Chrome only when inputs and served page state are comparable.
- [ ] Treat server blocks, consent, detection and content variation as observations, not automatic NCT defects. No sign-in, playback, streaming, DRM or complete YouTube support is required to close this flight. Local media and streaming are separate future milestones.

## 8. Exit and handoff

- [ ] Run browser and engine checks, the selected local fixtures, the reduced rendering suite, supported WPT cases and relevant first-flight/progressive regressions on the rig. Link commands, revisions, artifacts and outcomes; distinguish failures from unavailable checks.
- [ ] Report which chosen pages and interaction paths passed, what was blocked, known divergences, server-side limitations, and the remaining security boundary. Update architecture and status documents with evidence, not broad compatibility claims.
- [ ] Record a concrete next backlog derived from observed blockers. Commit or push only when authorized by the user or existing task instructions.

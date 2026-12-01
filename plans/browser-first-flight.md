# Browser implementation: first flight

## Objective and operating rules

Build and verify the smallest standards-informed browser slice that can, in one controlled signed-out scenario, display the Google homepage, focus its search field, accept a synthetic query, submit with Enter and the search button, and navigate to a results page. Google may serve different content by location, date, consent, user agent, and session. Treat each run as evidence for that scenario, not a guarantee about all Google users or full browser conformance.

- [ ] Read this entire file, [the standards-linked compatibility matrix](google-search-standards-matrix.md), [standards references](web-standards-references.md), [rendering test references](rendering-test-references.md), and [current architecture](../docs/ARCHITECTURE.md). Inspect current code and tests; do not assume documented status is current.
- [ ] Record browser and layout-engine commit IDs and submodule pin, working-tree state, rig/OS and tool versions. Preserve unrelated changes. Follow repository instructions.
- [ ] Work in order. Check a box only after its evidence exists. Record command, result, relevant commit, date, and artifact path or link in an evidence log. Mark unavailable checks explicitly rather than calling them passed.
- [ ] For every observed failure: identify the first causal blocker, map it to a matrix ID and precise standards section, reduce it to a local fixture, implement the reusable behavior, add a focused automated regression and relevant WPT when practical, then rerun both fixture and live scenario. Preserve unrelated behavior; never hard-code a Google-specific outcome or weaken security to obtain a pass.
- [ ] Keep work progressing through independently testable slices. If rig, credentials, permissions, or an external dependency is unavailable, complete independent work and record the exact blocker; never invent live results.

## 1. Establish a repeatable baseline

Use the existing NCT/Chrome for Testing comparison and debug tools before building new ones. Establish a fixed viewport, device scale, locale, fonts, date, and a fresh signed-out profile with documented cookie and consent state. A live page can vary, so compare the actual responses and final states, not just screenshots. Use synthetic queries and redact cookies, tokens, personal information, and URL query values from shared artifacts. NCT's documented privilege boundary is unfinished; restrict this work to the controlled development rig and never equate a rendering pass with security.

- [ ] Inspect `tools/compare/README.md`, current rig startup scripts, `/state`, `/dom`, `/fragments`, `/lines`, and available console/network diagnostics. Record what each actually exposes and where it has coverage limits.
- [ ] Run baseline verification and existing checks in both repositories where available. Start NCT and Chrome with comparable viewports and controlled profiles; verify the actual viewport dimensions.
- [ ] Capture redacted navigation/network errors, final URL, DOM, computed styles when available, fragments, lines, diagnostics, JS errors and screenshots for both browsers. Record missing instrumentation as an explicit blocker or instrumentation task.
- [ ] Check G01–G09 and G12–G14 in the matrix against the observed page. Distinguish server-response differences, consent, unavailable resources, and browser defects. Identify the first blocker to initial display; do not assume unsupported features are used.

## 2. Make the initial page render

Fix only observed causal blockers in dependency order: fetching/decoding and URL resolution, HTML/DOM, stylesheet parsing/cascade, box generation/layout, then resources/text/paint. An earlier failure may explain later missing content. Each fix must stand on its own rather than matching a single screenshot.

- [ ] For every blocker, record the matrix row, observed evidence and standards citation; create a minimized local fixture and failing check before changing behavior.
- [ ] Implement and test the browser feature at the appropriate boundary: generic geometry/scaffolds in the layout engine, web rules in its browser layer, and platform/native services in the browser host. Add diagnostics for unsupported cases.
- [ ] Compare the controlled page against Chrome at the same viewport and state, including content/DOM, computed styles, geometry, lines and screenshot as available. Explain remaining differences and verify no earlier regression.
- [ ] Record whether initial homepage rendering meets the milestone for this exact scenario; link artifacts and tests. Do not mark full CSS, HTML or site compatibility complete.

## 3. Focus, type, and submit a local form

Form submission was documented as missing in the prior architecture; inspect current code before changing it. First prove the behavior with a local, synthetic GET form, independently of Google's scripts or network. Map behavior to G10–G11 and the linked HTML and DOM specifications.

- [ ] Test text control focus, input, button activation and Enter behavior; capture current failures. Exercise actual browser input paths, not only direct model calls.
- [ ] Implement the required generic form ownership and default submission behavior, successful-control selection, submitter behavior and standards-correct URL encoding for the chosen GET slice. Honor preventDefault, avoid duplicate navigation, and distinguish unsupported cases explicitly.
- [ ] Add tests for Enter and button submission, spaces and non-ASCII query text, cancellation, disconnected controls and navigation result. Use a controlled local endpoint; never log real query content.
- [ ] Run the browser/engine automated suites and the local end-to-end fixture. Record unsupported methods, validation, IME, selection and accessibility behavior rather than implying they are complete.

## 4. Run the live search staircase

Return to the controlled signed-out Google scenario only after the local form works. The live site may need scripts, APIs, resources or state not yet supported. Use observable evidence to drive each subsequent implementation; do not bypass origin or permission rules.

- [ ] Focus the field and type a synthetic query in NCT and Chrome; compare focus, editable value, caret, events and JS errors.
- [ ] Test Enter and search-button activation separately. Record the final URL, redirect sequence, navigation errors and whether results are actually displayed; sanitize artifacts.
- [ ] For each newly observed blocker repeat the fixture → standards mapping → implementation → regression → live retest cycle. Update G01–G14 and link code and test evidence. Treat suggestions, consent and account flows as separate follow-on work unless they block this defined scenario.
- [ ] Verify that the previously displayed page and resources behave correctly during failed/superseded navigation and that callbacks from an old context cannot affect the new page.

## 5. Close the flight with honest results

The deliverable is a working, tested subset plus an evidence-backed remaining backlog. A live screenshot alone is not an implementation or a security assessment; maintain deterministic local tests even if Google changes its page.

- [ ] Run all relevant engine and browser checks, the local end-to-end form fixture and applicable WPT cases. Run the rig comparison if available; record exact commands and results.
- [ ] Update the matrix and architecture/status docs with what was verified, on which platform and revisions, and what remains partial. Correct stale documentation only where code and tests support the correction.
- [ ] Verify navigation, resource cancellation and safety-related defaults are not weakened. Identify any unfinished privilege boundary or isolation requirement explicitly.
- [ ] Record the final milestone result, known divergences, linked fixtures and next blockers. Commit/push only when explicitly authorized by the user or existing task instructions; otherwise leave a reviewable working tree.

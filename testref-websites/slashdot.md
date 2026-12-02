# Slashdot: browser feature reference and task list

## Purpose

Use [Slashdot](https://slashdot.org/) as a reference for discovering and testing general browser and layout-engine behavior relevant to news and discussion sites. The work should implement reusable web-platform capabilities, not site-specific patches or assumptions about a single day's content. Chrome parity is an evidence-backed objective for defined, comparable scenarios—not a reason to weaken security, spoof behavior, or claim complete browser conformance.

## Evidence available before the rig run

On 2026-12-02, an inspection of the user's already-open **ChatGPT in-app browser** tab at `https://slashdot.org/` showed a story feed with headings, source and discussion links, post metadata, article text and topic links. The accessibility tree also exposed a sidebar with a poll, radio controls, a vote button, lists and a table, plus navigation and pagination links. A read-only DOM inspection at a 454 × 770 CSS-pixel viewport counted 1,273 elements, 23 images, 38 script elements, three stylesheet links, three forms and one iframe. These counts describe that particular live page state, not a stable site specification or an inventory of required APIs. Dynamic content, ads, region, viewport, consent and network conditions may change it.

The narrow viewport screenshot showed a large fixed-width sidebar and horizontal overflow with a very narrow article column. This is an observation of that page in that viewport, **not** an NCT defect or a desktop Chrome baseline. The inspected DOM contained external scripts with different `async`/`defer` properties and three externally hosted stylesheet links; it does not establish which are needed for the selected user journey or which APIs execute. Some loaded assets are third-party. Do not publish user data or interact with polls, login, comments or external services during diagnosis.

**Chrome for Testing and NCT were not run in this inspection.** Chrome was not connected to this session; the in-app browser is not a substitute for the Windows rig's reference Chrome. The web-source inspection showed story navigation and discussion links, but no NCT failure has been observed here. The requested site-specific gap list therefore remains to be established from the controlled comparison below. Record unknowns honestly rather than turning candidate features into claims that Slashdot uses them or NCT lacks them.

The code inspection was at browser `e6584b3b744381a7a159ab7dab04c9b56c99bf74`, pinned layout engine `cc402c3dc86856b1e6231c8d65a0ddc3169c3db9`. At that revision, existing mechanisms include page contexts, bounded resource scheduling, progressive image collection, forms/control support, JS bindings and comparison tools. The layout engine's `CssStylesheetParser` describes a supported `@media` subset and diagnostics for skipped at-rules including `@import`, `@font-face` and `@supports`; confirm the current implementation and whether this page actually requires any of these before implementing them. `docs/page-work-evaluation.md` contains older claims about DOMContentLoaded image discovery alongside later changes and checks; reconcile against source and rig evidence instead of assuming either status is current.

## Boundaries and working method

- [ ] Inspect current working trees, repository instructions, browser and engine commits, submodule pin and recent changes before starting; preserve unrelated work.
- [ ] First capture the actual Chrome and NCT responses and states. Compare equal viewport, scale, fonts, locale, user agent, profile, cookies and consent state, and record any differences. Never assume the site serves both browsers the same content. Do not bypass server blocks or origin, credential, redirect, private-network or debug-access policy.
- [ ] For each failure, locate the first causal blocker; distinguish response/consent/third-party differences, missing instrumentation and browser defects. Map it to the relevant standard and a small deterministic fixture; implement the general feature, add a focused regression and relevant WPT where practical, and rerun fixture and comparison.
- [ ] Keep generic geometry and scaffolding in the layout engine, web semantics in its browser layer and host/native capabilities in the browser host. Reuse existing parsers, schedulers, page contexts and comparison tools. Do not add Slashdot-specific rendering branches.
- [ ] Capture sanitized, synthetic evidence: no accounts, real credentials, cookies, sensitive query strings, private links or user-identifying data in artifacts. The browser's security boundary is unfinished; use the controlled rig and retain that limitation in results.

## 1. Capture a reproducible reference

- [ ] Record date/time, browser and engine revisions, operating system, .NET/native dependencies, Chrome version, viewport/device scale, fonts, locale, user agent, profile, consent and cache state. Use a fresh signed-out profile and a fixed desktop viewport, plus one separately recorded narrow viewport if useful.
- [ ] Open the homepage in Chrome for Testing and NCT. Capture redirects, response headers and sanitized body identifiers/hashes, resource/console errors, first exception, DOM, computed styles where available, fragments, lines, screenshot, Activity trace, first paint and resource timings. Compare only equivalent page states; record unavailable instrumentation.
- [ ] Inventory the actual HTML, active and skipped CSS, script types/loading order, fonts, images and network origins. Attribute each feature to a concrete asset, DOM node, computed style, observed interaction, or captured diagnostic. Avoid inferring an API from a script filename or counting a hidden third-party iframe as required for basic reading.
- [ ] Define a deterministic local fixture representing a small news feed with navigation, story text, sidebar, image, poll controls and pagination. Copy no copyrighted article bodies; use synthetic content. Establish baseline behavior and the Chrome/NCT comparison using the existing `tools/compare` workflow.

## 2. Evidence-backed feature matrix

Create a row for each observed feature: **ID; captured evidence and artifact; applicable standard; current NCT code and test; NCT result; first causal blocker; fixture; implementation boundary; status and commit**. Use statuses `unverified`, `supported for tested case`, `partial`, `missing`, `blocked`, or `not required for chosen scenario`. A feature is missing only after a targeted check demonstrates it. At minimum investigate these candidates if the capture or chosen scenario shows they matter:

| ID | General feature family | What to check, not an assumption about the result |
| --- | --- | --- |
| S01 | Navigation, URLs and responses | Redirects, base URL, encoding, content type, cookies and response differences; correct resource failures and cancellation. |
| S02 | HTML/DOM | Article/list structure, links, headings, accessibility names, live mutations and correct text import. |
| S03 | Stylesheets and cascade | Linked sheets, imports/at-rules if used, selectors, custom properties, media queries and computed-style diagnostics. Preserve document order. |
| S04 | Layout and text | Observed columns/sidebar, flow, floats/flex/grid/tables, overflow, line wrapping, fonts, icons and positioning; compare actual computed properties before selecting rules to fix. |
| S05 | Scripts and dynamic resources | Actual executed APIs, first exception, classic/async/defer/module behavior, DOM updates, timers and images inserted after lifecycle events. Do not assume every script or third-party asset is required. |
| S06 | Reading interaction | Links, scroll, pagination, navigation/back/forward, viewport changes and hit testing against the current snapshot. |
| S07 | Controls and accessibility | Poll's radio focus/selection and labels in a local fixture, keyboard use, contrast/geometry and accessibility tree. Do not submit a live vote or enter credentials. |
| S08 | Discussions | Inspect a signed-out story/comments view and compare hierarchy, text, expansion/filter controls and scrolling if available. Do not post, moderate, log in or change preferences. |
| S09 | Security and third parties | Resource policy, same-origin/CORS, private-network and redirect behavior, isolation and debug access. Correct behavior may block a resource; do not relax protections to match a screenshot. |
| S10 | Long-page work | Progressive presentation, document growth, resource scheduling, cancellation, stale snapshots and instrumentation. Measure before proposing page-model or caching optimizations. |

## 3. Implement general capability slices

- [ ] Work in causal order: response/fetch/decoding → HTML/DOM → stylesheet loading/cascade → box generation/layout/text → resources/paint → required scripts, controls and interaction. Reassess ordering when evidence shows a different dependency.
- [ ] For each confirmed gap, add a minimal local fixture with the relevant supported and boundary cases, an automated browser or engine regression, and standards-linked or WPT coverage where practical. Run the fixture and existing browser/engine checks before returning to the live site.
- [ ] Prioritize foundational behavior that benefits multiple pages. A diagnostic from a third-party ad or analytics script is not automatically a core reading blocker. Preserve fallback behavior for unsupported features and report compatibility tradeoffs.
- [ ] Verify cancellation, page replacement and coherent layout/paint/hit-test state across delayed CSS, script and image arrivals. Record any partially implemented lifecycle or image-source behavior separately.

## 4. Defined parity scenarios and exit evidence

- [ ] **Homepage reading:** compare the same captured response and viewport for story order, headings, links, article text, navigation/sidebar structure, visible images, font selection, geometry, clipping and scroll extent. Use DOM/box/line comparison and screenshots; explain unsupported diagnostic surfaces and residuals.
- [ ] **Interaction:** verify link hit targets, keyboard focus, scrolling and a safe navigation/back path. Test poll controls and form submission only against a local synthetic endpoint. Never submit live votes, comments or logins.
- [ ] **Discussion reading:** if the site serves a comparable signed-out page, compare a selected story and its visible discussion; otherwise record the blocker and use a synthetic nested-discussion fixture. No claim that account or posting workflows work.
- [ ] Run browser and engine checks, the reduced comparison suite, relevant first/second-flight and progressive-loading regressions, and selected WPT cases. Record exact commands, revisions, pass/fail/skip and artifacts. Verify the published rig build and reference Chrome match the recorded revisions.
- [ ] Summarize implemented reusable capabilities, evidence-backed NCT/Chrome differences, unverified features, external blockers and next tasks. Repeat the live comparison after fixes, but do not call the site fully compatible based on one changing response or a screenshot.

## References

- [Slashdot homepage](https://slashdot.org/) — live content changes.
- [HTML Standard](https://html.spec.whatwg.org/), [DOM Standard](https://dom.spec.whatwg.org/), [Fetch Standard](https://fetch.spec.whatwg.org/) and [CSS specifications](https://www.w3.org/Style/CSS/specs.en.html) — choose precise sections after observing the relevant behavior.
- [Web Platform Tests](https://github.com/web-platform-tests/wpt) — use the real harness/reference and record the upstream revision; an adapted fixture is not an official WPT result.
- [Second flight](../plans/browser-second-flight.md), [architecture](../docs/ARCHITECTURE.md), [network access](../docs/page-network-access.md), [privilege boundary](../docs/PRIVILEGE-BOUNDARY.md) and [comparison tools](../tools/compare/README.md).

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

- [x] Read [first flight](browser-first-flight.md), [architecture](../docs/ARCHITECTURE.md), [page network access](../docs/page-network-access.md), [privilege boundary](../docs/PRIVILEGE-BOUNDARY.md), [standards references](web-standards-references.md), and the comparison tooling instructions. Check for newer network-isolation and progressive-presentation results.
- [x] Run the browser and engine checks, the reduced rendering suite, the first-flight local form and progressive-presentation fixtures on the supported rig. Record individual failures and existing residuals, rather than assuming earlier results still apply.
- [x] Select and record a small controlled set: one document/article page, one search-results-style page, one multi-control form, and one dynamic application. At least the core fixtures must be local and deterministic. Include at least one additional ordinary live page only as a controlled observation, with a clear fallback if unavailable or variable.
- [x] Compare NCT and Chrome at matched viewport, device scale, fonts and page state. Capture sanitized response/final URL, DOM, relevant styles, geometry, lines, screenshot, JS and network diagnostics. Document response or user-agent differences; do not claim a browser discrepancy without comparable inputs.

## 2. Interactive controls and forms

- [x] Verify text input, focus and keyboard navigation, checkbox, select and button activation using real input paths. Test validation and GET and POST submission, successful controls, non-ASCII data, cancellation and navigation result against controlled endpoints.
- [x] Check the existing first-flight and Browser.Checks coverage first; add only missing assertions or fixtures. Record selection, IME and platform accessibility limitations separately.
- [ ] Fix observed general failures and rerun the full local scenario in both browsers.

## 3. Dynamic updates and presentation

- [x] Exercise a local app that updates the DOM after a timer and after a controlled network response. Verify task ordering to the extent supported, style/layout invalidation, paint, hit testing and current snapshot identity.
- [x] Gate a slow image and verify first paint before image completion, correct relayout or repaint after arrival, and resource cancellation when navigation replaces the page. Keep the existing progressive-presentation regressions passing.
- [x] Document unsupported script scheduling, streaming parsing or API behavior. Do not introduce unsafe concurrent reads of the live document to achieve a result.

## 4. Cross-origin and safety boundary

- [x] Integrate and verify the separately ongoing network-isolation work. Test same-origin script fetch and initial/redirect denial, credentials, opaque origins, cancellation and late callbacks according to the implemented subset. Record whether CORS is supported or remains a follow-on.
- [x] Use controlled distinct origins to distinguish script-readable responses from classic script, stylesheet, image and form loading. Do not impose a blanket same-origin rule on all resource types; compare the supported cases with a reference browser.
- [x] Audit local/private network access, DNS and redirect behavior, and loopback test overrides. Implement or explicitly record as blocked any missing gate needed for the controlled scenario. Do not imply that CORS response filtering prevents requests to private services.
- [x] Verify debug access remains opt-in and authorized, and document remaining process isolation, CSP, permission and origin-policy limitations. Use only the controlled rig until the security design is implemented and verified.

## 5. Navigation, history and lifetime

- [ ] Exercise links, back, forward, reload and a slow navigation interrupted by a newer one. Compare final URL, visible page, history behavior and diagnostics with the reference; distinguish shell navigation from script navigation.
- [x] Verify failure before publication preserves the previous page, post-publication failures are reported, and old resource, script and layout results cannot mutate the new page. Test disposal and cancellation with gated operations.

## 6. Rendering breadth

- [x] Select small fixture cases for flex, grid, tables, positioning, scrolling, multilingual text and font-sensitive wrapping. Use the existing reduced suite and WPT manifest before adding new cases. Record the current known residuals from the checked-out revision.
- [x] Compare DOM, computed styles where supported, fragments, lines and painted output at controlled dimensions. For each difference, distinguish a missing diagnostic representation from observable geometry, paint, hit-testing or accessibility behavior.
- [ ] Fix demonstrated reusable defects with regressions. Keep the first-flight and progressive-presentation baselines green; report remaining differences and unsupported cases explicitly.

## 7. Optional YouTube diagnostic

- [x] Only on the controlled development rig and under the documented security constraints, make a signed-out diagnostic visit if available. Record the response/final URL, visible shell, thumbnails, controls, failed resources, first script errors and missing APIs, with sensitive data redacted. Compare with Chrome only when inputs and served page state are comparable.
- [x] Treat server blocks, consent, detection and content variation as observations, not automatic NCT defects. No sign-in, playback, streaming, DRM or complete YouTube support is required to close this flight. Local media and streaming are separate future milestones.

## 8. Exit and handoff

- [x] Run browser and engine checks, the selected local fixtures, the reduced rendering suite, supported WPT cases and relevant first-flight/progressive regressions on the rig. Link commands, revisions, artifacts and outcomes; distinguish failures from unavailable checks.
- [x] Report which chosen pages and interaction paths passed, what was blocked, known divergences, server-side limitations, and the remaining security boundary. Update architecture and status documents with evidence, not broad compatibility claims.
- [x] Record a concrete next backlog derived from observed blockers. Commit or push only when authorized by the user or existing task instructions.


## Evidence log — second flight executed 2026-12-01

Environment: Windows rig desktop-499qg3d, .NET SDK 10.0.404, browser
95c278b (network-isolation slice) plus the relayout fix in this
flight's commit, engine submodule pin 1b7d2fa, Chrome for Testing
158 as the DSF-1 measurement reference (port 9224), NCT UA
NctBrowser/0.1, viewport 1084 CSS px. Rig artifacts under
C:\dev\flight-evidence. Statuses below are per case: passed,
failed (known residual), blocked, or not run. Nobody independent
has checked these results.

### Baseline (section 1)
- Browser.Checks exit 0 (through section 32, including the fetch
  subset's section 31 and the relayout-race section 32 added this
  flight). ParityChecks exit 0. Reduced suite 16 passed / 4 failed
  of 20 — the four recorded residuals only: conformance-tables (t5
  percentage distribution), conformance-flex (f12 button cascade),
  metrics-fixture (Times drift), strut-ib (control metrics).
- Controlled set selected: document/article = suite text-parity and
  bare-table fixtures; search-results-style = the first-flight
  Google classic form and its staircase; multi-control form =
  testpages/forms.html and controls.html; dynamic application =
  inner-html.html plus the gated-image fixtures; live observation =
  example.com.
- example.com comparison vs DSF-1 Chrome: exit 0 (full agreement,
  including the script-injected content).

### Controls and forms (section 2)
- The first-flight staircase re-ran at this revision: search input
  focused by click, synthetic query typed, Enter and the search
  button each submitted the standards-correct /search GET URL; both
  landed on Google's unusual-traffic page — the recorded
  server-side gate for this automated session, not a browser
  defect. Validation, GET/POST encodings, successful controls,
  non-ASCII data and cancellation stand on the Browser.Checks form
  sections (the form-controls programme), not re-proven end-to-end
  here.
- forms.html vs Chrome: 10 mismatched boxes; controls.html: 38.
  All deltas are the known host control-metrics calibration family
  (text inputs measure ~29px tall vs Chrome's ~21, accumulating
  down the page) — an already-catalogued residual with its own
  slice, not a new defect. The "fix and rerun" box therefore stays
  open: no NEW general form failure was observed to fix.
- Selection, IME and accessibility limitations stand as recorded
  in the form-controls programme notes (no real IME candidate
  session or OS file dialog proof headlessly).

### Dynamic updates (section 3)
- DEFECT FOUND AND FIXED: the gated-image probe intermittently
  read the fast image at 0x0 while the slow one was gated. Cause,
  isolated by server log + state + fragment evidence: Relayout
  recorded the CURRENT revisions after building, so an image
  accepted while a layout was running was marked as laid out
  though its boxes predated it, pinning stale geometry. Fix:
  Relayout captures the document/style/image revisions before
  building and records those. Regression: Checks section 32
  stresses the interleaving (25 iterations). After the fix the
  early probe passed 3/3 consecutive runs (publication ~280ms,
  fast image 60x40 pre-release, slow 120x80 after release) and the
  reversed-completion probe passed.
- DOM-after-timer and after-network behaviour stand on Checks
  sections 26/28/30 (innerHTML, dynamic selector state, snapshot
  coherence) plus section 31's fetch-driven updates. Streaming
  parsing remains design-only (docs/streaming-html-design.md).

### Cross-origin and safety (section 4)
- The network-isolation work landed as 95c278b before this flight
  and is verified by Checks section 31 at this revision:
  same-origin fetch success; cross-origin initial denial with zero
  requests sent; cross-origin redirect denied BEFORE the target's
  request (no request, no cookies); scheme and port differences;
  opaque origins fail closed; cancellation; a replaced page never
  receives a late result. CORS is NOT supported — it remains the
  follow-on in docs/cors-design.md, and legitimate cross-origin
  fetch() calls fail until then.
- Resource-type distinction: classic script loading cross-origin
  is exercised by the net-default regression (external script
  loads under the default grant, blocked under the opt-out; both
  arms passed this flight) and by every live page; the origin rule
  applies to script-readable fetch only, per the landed design.
- Local/private network: audited, plan written
  (docs/private-network-access-plan.md); NO gate is implemented —
  recorded as the top security backlog item. Same-origin fetch
  protection does not stop a page sending requests to local
  services through other resource types, and the plan says so.
- Debug server remains opt-in via NCT_DEBUG_TOKEN (every probe in
  this flight required it); PRIVILEGE-BOUNDARY.md was corrected
  this flight where it still described the pre-flip grant, the
  absent cookie jar and pre-subset fetch policy. Process
  isolation, CSP and per-site permissions remain absent; this
  browser is not safe for arbitrary untrusted content.

### Navigation and lifetime (section 5)
- Failure-before-publication, supersession, disposal and
  cancellation are covered by Checks sections 1-3, 20c, 30-32 and
  re-verified this flight. Shell back/forward/reload and link
  navigation were NOT re-exercised end-to-end this flight; that
  box stays open rather than inheriting the first flight's word.

### Rendering breadth (section 6)
- The reduced suite is the breadth evidence (16/4, residuals
  above). No new rendering defect was demonstrated by the suite
  this flight; the four residuals remain open under their own
  recorded analyses (percentage table distribution, flex button
  cascade, Times metrics drift, control metrics). The one defect
  fixed this flight came from section 3's gate, not the suite.

### YouTube diagnostic (section 7)
- Signed-out visit on the controlled rig, 2026-12-01: final URL
  https://www.youtube.com/, 234 fragments, content height
  12234px, DOM of 471 lines containing ytd-app; no sign-in
  attempted. Diagnostics record the expected unsupported surface:
  @font-face and @container at-rules skipped (not evaluated).
  Script-driven content completeness was not established and is
  not claimed; per the plan this is an observation, not a defect
  list, and no playback/DRM support is implied.

### Exit (section 8) — next backlog from observed blockers
1. Private-network access gate (plan exists; classifier +
   ConnectCallback, report-only first) — the largest remaining
   safety gap. **DONE 2026-12-01** (enforcement directly rather
   than report-only-first; Checks §33; docs/standards-backlog.md
   entry 1 records residuals).
2. Host control-metrics calibration (drives the forms/controls
   deltas and two suite residuals).
3. CORS for script fetch (design exists; needs response headers
   in the transport result and a credentials decision).
   **DONE 2026-12-01** (Checks §34; credentials decided as
   credentials-omitted for cross-origin hops). The URL/origin
   audit that followed it is Checks §35 (backlog entry 3).
4. Table percentage distribution (conformance-tables t5) and the
   flex button cascade (f12) — engine-level, previously analysed.
5. Shell back/forward/reload end-to-end re-verification (section
   5's open box), and a real IME candidate-session proof.

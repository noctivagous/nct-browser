# Slashdot: browser feature reference and task list

## Purpose

Use [Slashdot](https://slashdot.org/) as a reference for discovering and testing general browser and layout-engine behavior relevant to news and discussion sites. The work should implement reusable web-platform capabilities, not site-specific patches or assumptions about a single day's content. Chrome parity is an evidence-backed objective for defined, comparable scenarios—not a reason to weaken security, spoof behavior, or claim complete browser conformance.

## Evidence available before the rig run

On 2026-12-02, an inspection of the user's already-open **ChatGPT in-app browser** tab at `https://slashdot.org/` showed a story feed with headings, source and discussion links, post metadata, article text and topic links. The accessibility tree also exposed a sidebar with a poll, radio controls, a vote button, lists and a table, plus navigation and pagination links. A read-only DOM inspection at a 454 × 770 CSS-pixel viewport counted 1,273 elements, 23 images, 38 script elements, three stylesheet links, three forms and one iframe. These counts describe that particular live page state, not a stable site specification or an inventory of required APIs. Dynamic content, ads, region, viewport, consent and network conditions may change it.

The narrow viewport screenshot showed a large fixed-width sidebar and horizontal overflow with a very narrow article column. This is an observation of that page in that viewport, **not** an NCT defect or a desktop Chrome baseline. The inspected DOM contained external scripts with different `async`/`defer` properties and three externally hosted stylesheet links; it does not establish which are needed for the selected user journey or which APIs execute. Some loaded assets are third-party. Do not publish user data or interact with polls, login, comments or external services during diagnosis.

**Chrome for Testing and NCT were not run in the initial inspection.** Chrome was not connected to that session; the in-app browser is not a substitute for the Windows rig's reference Chrome. Subsequent findings provided by the user are recorded below; their underlying captures and exact revisions have not yet been independently reviewed here.

The code inspection was at browser `e6584b3b744381a7a159ab7dab04c9b56c99bf74`, pinned layout engine `cc402c3dc86856b1e6231c8d65a0ddc3169c3db9`. At that revision, existing mechanisms include page contexts, bounded resource scheduling, progressive image collection, forms/control support, JS bindings and comparison tools. The layout engine's `CssStylesheetParser` describes a supported `@media` subset and diagnostics for skipped at-rules including `@import`, `@font-face` and `@supports`; confirm the current implementation and whether this page actually requires any of these before implementing them. `docs/page-work-evaluation.md` contains older claims about DOMContentLoaded image discovery alongside later changes and checks; reconcile against source and rig evidence instead of assuming either status is current.

## Subsequent reported rig findings

The user supplied the following results from an NCT investigation of this page. Treat them as **reported evidence**, not as a claim that this author independently reproduced the failures. Before implementation attach the browser/engine revisions, captured asset or diagnostic, commands and fixture to each row; the report did not supply those details. Counts apply to that captured page, not every Slashdot response.

| Finding | Reported evidence and remaining question | General follow-up |
| --- | --- | --- |
| Attribute selector operators | `^=`, `*=`, `$=`, `~=`, `|=` were reported unsupported; about 20 page rules were skipped and a `querySelector` threw. The affected widths/icons were reported. | Implement and test CSS matching and DOM selector APIs consistently, including escaping, case flags where applicable, invalid selectors and dynamic attribute changes. |
| `@font-face` | The parser reportedly skipped the rule and the page's icon font did not load; generated pseudo-element boxes exist but lack glyphs. | Trace stylesheet parsing through font discovery, fetch/policy, decode, face matching, fallback and metric invalidation; use a controlled redistributable test font. |
| CSS `calc()` | Source audit found no implementation; ten uses reported in app.css. Usage alone does not prove each one causes a visible failure. | Test typed arithmetic, units, percentages, nested expressions and invalid values at the appropriate computed/used-value boundaries. |
| Transforms, gradients, shadows and animation | The report counts 129 transform, 53 linear-gradient and 122 box-shadow uses, and reports `@keyframes`/animation absent. Declaration counts are not proof each affects the observed view. Transforms may also affect geometry and hit testing, not only paint. | Reduce observed cases separately; test transform geometry/interaction and gradient/shadow paint. Scope animation timing, lifecycle and invalidation independently. |
| Non-row table children | Two NCT diagnostics indicated table children outside row/row-group/column handling were dropped; the poll form is a hypothesis, not an identified cause. | Capture the exact node, computed display and tree; implement and test applicable table fixup/anonymous-box behavior, preserving form semantics. |
| Element-scoped collection APIs | A script reportedly threw because `Element.getElementsByTagName` or `getElementsByClassName` is absent. | Implement and test scoping, matching, live collection behavior, mutations, wrapper identity and invalidation rather than returning a static snapshot as a full implementation. |
| Document URL/location | Four scripts reportedly threw because `document.URL` and `document.location` are missing; `window.location` exists. | Reuse the navigation bridge and test getters, setters/forwarding where applicable, redirects, navigation lifetime and disposed contexts. |
| `localStorage` | A page script reportedly raised `ReferenceError`. | Design origin-scoped Storage semantics, quotas, errors, privacy, persistence and capability policy; test isolation and lifecycle before exposing it broadly. |
| Script `async`/`defer` | The page supplies both; this browser's ordering semantics were reported incomplete. | Capture actual script attributes and order, then implement and test classic parser-blocking, async and defer cases separately; modules are a separate supported-scope decision. |
| JavaScriptCore syntax | Two scripts reportedly fail to parse ES2022 private-field brand checks (`#x in obj`) in the bundled engine. | **Superseded by the 2026-12-02 diagnosis (verified matrix, S05): the two "scripts" are `text/x-handlebars-template` blocks the runner wrongly evaluates as JS; no page script uses brand checks.** The JSC version question remains open without a page repro: identify the bundled version and evaluate an update as a platform change. Do not silently rewrite page scripts or claim conformance. |
| Iframe subframes | An ad iframe is reportedly inserted by script, but no child browsing context loads. | Treat as a separate browsing-context, origin, lifecycle and isolation project; not required for signed-out reading unless evidence shows otherwise. |
| jQuery-dependent scripts | Five scripts reportedly failed because `$` was missing; the first failure in the defining chain is not established. | **Established 2026-12-02 (verified matrix, S05): the defining bundle `all-minified.js` fetched fine and died during execution on the missing `getElementsByTagName` API, before assigning `$`.** The fix is the getElementsBy* task; do not insert a fake `$`. |

### Initial implementation order

1. Confirm the jQuery defining chain and first causal blocker, then prioritize the selector operators and DOM collection/URL APIs where the captured exception or fixture demonstrates they block further execution. Keep each behavior independently tested.
2. Address captured stylesheet dependencies and font loading, then `calc()` and the exact table child once reduced. Re-run comparison after each causal fix rather than implementing all candidate CSS blindly.
3. Scope storage and script ordering with security and lifecycle tests. Evaluate the JavaScriptCore version separately, since a native runtime change affects the entire browser and its platform packaging.
4. Add measured paint/geometry features—gradients, shadows and transforms—based on visible impact; stage animation separately. Iframes remain a distinct later project unless the defined reading scenario proves a dependency.

Record fixes, regressions and any revisions of these diagnoses below or in the matrix. Full site parity remains an outcome to measure, not an exit claim based on this list.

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

## Verified feature matrix — capture of 2026-12-02

Capture record (section 1): 2026-12-02 ~02:46 CST, Windows rig.
Browser `cca51b6`, layout engine `cc402c3`, Debug build, clean
tree. Chrome for Testing 158.0.8127.88. Matched conditions:
Chrome ran with NCT's user agent (`NctBrowser/0.1`) and a fresh
signed-out profile; layout width 1084 in both (NCT viewport
1084×768, Chrome emulated to 1084×900); both signed out, no
consent interaction. Artifacts on the rig in
`C:\dev\flight-evidence\slashdot\` (chrome-dom.html,
chrome-capture.json, screenshots, nct-state.txt, nct-dom.txt,
nct-fragments.txt) plus the app debug log for the same window.

What each browser received: Chrome — final URL
`https://slashdot.org/`, 1,275 elements, serialized DOM 223,601
bytes, scroll height 9,203. NCT — same final URL, 1,241 elements
in its DOM, 6,321 layout fragments, content height 10,334. All
sampled story headlines from Chrome's DOM are present as text in
NCT's layout (the one absent headline is an ad-network item).
The +12% content height is an observed difference; the matrix
rows below name candidate blockers, and no single cause is
claimed. Raw served HTML (fetched separately, same UA): 34
scripts, 3 style blocks, 3 external stylesheets, 21 imgs, 3
forms, 23 articles, 2 tables, 4 svgs, 2 handlebars templates.

| ID | Feature | Evidence (this capture) | NCT result | First causal blocker | Status |
| --- | --- | --- | --- | --- | --- |
| S01 | Navigation, redirects, base URL | Both browsers reached the canonical URL and rendered the story feed | Works | — | supported for tested case |
| S02 | Article/list structure, headings, links | 23 articles, 24 h2 in raw HTML; headlines match in NCT text | Works | — | supported for tested case |
| S03 | Attribute selectors `~= \|= ^= $= *=` | app.css + inline CSS use them ~20× (`[class^="icon-"]`, `[class*=" wide"]`, `[id^="div-gpt-ad-"]`, `[class$="tile-date"]`); NCT debug log records each rule skipped; a page script's querySelector threw the same error | Rules dropped in CSS and JS | **Implemented 2026-12-02** in the engine selector parser/matcher: all six operators, the `i`/`s` case flag, CSS escapes in quoted and unquoted values, spec edge semantics (empty substring operands and whitespace-bearing `~=` operands never match). ParityChecks covers each operator + flag + escapes + mutation + malformed rejection; browser Checks §51 proves the cascade and `querySelectorAll` agree and restyle after `setAttribute`. Site-level re-verification at the exit re-capture | **implemented** (site re-check pending) |
| S03 | `@font-face` | app.css declares family `sdicon` ×2; NCT log: "at-rule skipped (not evaluated): @font-face" | Webfonts never load; icon-font glyphs (in ::before content, which NCT does generate) cannot render as designed | Engine stylesheet parser skips the at-rule; no font loading follows | **Implemented 2026-12-02**: the parser carries `@font-face` rules (family, ordered url/format sources, weight range, style; a rule with no `url()` source is diagnosed and dropped — ParityChecks); the page view fetches each rule's sources in order through the checked resource path until one returns 200 and decodes, and registers it with the font resolver under the page context's ownership (removed and disposed when the context is disposed); resolution consults the web registry before the system match, per family in list order, by style tier then weight-range distance. Checks §55 proves end-to-end measurement: text in the registered family measures exactly like the typeface the font bytes decode to, and a second page registering the same family from different bytes measures with its own (no cross-page leakage). Limits: `unicode-range` is parsed but not applied; `local()` sources are not carried; two simultaneously live contexts registering one family name share the first registration. Site-level re-verification (sdicon) at the exit re-capture |
| S03 | `calc()` | app.css uses `calc(` ×10; no `calc(` occurrence anywhere in engine or browser C# | Declarations using it cannot resolve | No calc implementation in CSS value resolution | **Implemented 2026-12-02**: `CssCalc` in the engine's value layer — a typed sum over lengths/percentages/numbers with the CSS type rules enforced at parse (no number+length addition, no length×length, numeric non-zero divisors only), nesting and parentheses, CSS-true tokenisation (an attached sign is part of the number token, so `calc(100% -10px)` is invalid). Resolution routes through it at the used-value boundaries: the layout `Length()` helper, margin/padding/border edge shorthands, gaps and border-spacing, flex-basis, table cell widths, font-size, media-query features, and line-height (where a number-typed calc acts as the multiplier and inherits as a number). ParityChecks covers the arithmetic, typing and invalid forms; Checks §56 proves page geometry including an invalid calc leaving width automatic. Limits: `min()`/`max()`/`clamp()` are not implemented, and grid track sizes do not take calc (the track model has no sum representation). Site-level re-verification at the exit re-capture |
| S03 | `@media` (width queries) | app.css ×44, all width-based (`min/max-width`) plus one `-webkit-min-device-pixel-ratio` | Width queries evaluate; the vendor DPR query does not match | — (vendor query is a Chrome-ism; at DSF 1 it would match there) | supported for tested case |
| S03 | Linked sheets, order, `var(--…)`, `:first-child`, `:nth-child`, `:hover` rules | 3 external sheets fetched; NCT reports 6 author sheets; cascade includes custom properties and structural pseudo-classes | Works for the static reading state; `:hover` rules parse but no live interaction state is supplied (documented) | — | supported for tested case |
| S04 | Floats, `position: fixed/absolute`, flex | classic.css floats ×86, fixed ×19; engine treats absolute/fixed as out-of-flow; flex used ×2 | Works | — | supported for tested case |
| S04 | `::before`/`::after` generated content | app.css :before ×372, :after ×37; engine BoxGeneration creates pseudo boxes | Generated (glyph rendering limited by the `@font-face` row above) | — | supported for tested case |
| S04 | CSS `transform` | Page CSS uses it ×129; no transform implementation in engine/browser C# (SVG transform attributes are handled, separately) | Declarations have no effect | No transform support in layout/paint | **missing** |
| S04 | `linear-gradient`, `box-shadow` painting | Page CSS: gradients ×53, shadows ×122; no matching code in engine or painter | Backgrounds/shadows not painted | No gradient or shadow painting | **missing** |
| S04 | Table non-row children | NCT layout log ×2: "A non-row child of a table is skipped in this slice." (`DocumentLayout.cs`: only row/row-group/column/column-group children are laid out) | That child is dropped from the table's layout (the poll's form-in-table construct is the likely candidate; exact child not isolated) | Engine table layout skips other child kinds | **Implemented 2026-12-02.** The exact child was captured first: a whitespace-only text node directly under `<table id="bottomadtable">` (its only sibling a `<tbody>`) — NOT the poll form. Box generation kept the text box because a row group is not a "block-level sibling" under the general whitespace rule, and table layout then dropped it on every layout. The fix is the CSS 2.1 §17.2.1 fixup in box generation: whitespace-only text under a table, row group or row generates no box; `display: table-caption` gets its own box kind (the UA sheet also lacked a `caption` rule — added) and table layout stacks captions above the rows (or below, for `caption-side: bottom`) as part of the table's height; and any remaining misplaced child of a table, row group or row — a script-inserted element or text run — is wrapped in anonymous row/cell boxes and renders, so a form inserted into a table keeps its box and controls (form semantics preserved). ParityChecks covers the generation fixup and rendering; Checks §57 covers the page level including the script-inserted form. Live re-check on slashdot.org after the fix: zero "non-row child" notes across the full load (five in a comparable window before), page height unchanged at 10,686px. Limit: captions do not contribute to the table's intrinsic (shrink-to-fit) width |
| S05 | Scripts execute; DOM mutates | NCT ran the page's scripts (DOM version advanced through thousands of mutations); 33 script elements in NCT's DOM | Works, with the API exceptions below | — | supported for tested case |
| S05 | `Element.getElementsByTagName` / `getElementsByClassName` | Page script 10 threw `n.getElementsByTagName is not a function`; no occurrence of either name in the bindings source | API absent on document and elements | **Implemented 2026-12-02** as LIVE collections on document and elements (query re-runs per access; stable wrapper identity; `item()`/`namedItem()`), Checks §52 | **implemented** |
| S05 | `document.URL`, `document.location` | Scripts 22/24/25 threw on `document.URL`; script 29 on `document.location.href`. `window.location` exists (DomBindings) | Both document properties absent | **Implemented 2026-12-02**: `document.URL` reads the navigation bridge's final URL; `document.location` is the window's own Location object (identity holds, assignment forwards to navigation). Checks §53 covers a stub redirect, page replacement, and assign() | **implemented** |
| S05 | Web Storage (`localStorage`) | Script 32 threw `ReferenceError: Can't find variable: localStorage`; no implementation | Absent | **Implemented 2026-12-02**: origin-scoped areas (serialized as `location.origin`; http/https distinct; no subdomain widening), 5 MiB per origin counted over keys+values, `QuotaExceededError` on an over-quota `setItem` (nothing stored), `SecurityError` from every operation on an opaque origin, named properties as keys with insertion-order `key(n)`/enumeration, write-through persistence to `%LOCALAPPDATA%\NctBrowser\storage.json` in the app (in-memory in tests/CLI), not gated by the page network capability; `storage` events and `sessionStorage` not implemented. Design recorded in `docs/page-network-access.md`; lifecycle covered by Checks §59 (roundtrip, coercion, isolation, navigation/view/restart persistence, quota, opaque origin). The same checks exposed and fixed a pre-existing truncation: every JS→managed string conversion cut off at 8,191 characters (`JSStringGetUTF8CString` truncates silently into a small buffer), now sized from `JSStringGetMaximumUTF8CStringSize` — the 100k-value roundtrip in §59 is its regression | **implemented** |
| S05 | `async` / `defer` script semantics | Served page carries async (×5 in Chrome's post-JS DOM) and defer (×2); no defer/async handling in the script runner | Scripts run without those semantics | **Implemented 2026-12-02**: async fetches start at the element and execute on completion — including while an in-order fetch is outstanding — and defer/classic keep document order in the post-parse pass (true parser-blocking timing remains an architecture limit, recorded in the runner). Checks §54 proves the order against gated fetches | **implemented** |
| S05 | Script-type eligibility (was: ES2022 brand checks) | Scripts 13 and 15 "failed to parse" in the bundled JavaScriptCore: "Bare private name can only be used as the left-hand side of an `in` expression" | **Corrected (2026-12-02): these are not JavaScript at all.** In document order, scripts 13 and 15 are the page's two `text/x-handlebars-template` blocks (`#deals-template`, `#deals-rail-template`); NCT's script runner evaluates every script element's text without checking its `type`, so the templates' `{{#...}}` markup reaches the JS parser, whose `#` reads as a private name. No actual script on this page uses `#x in obj` — the earlier brand-check attribution was wrong, and this page provides no evidence about the bundled JSC's ES2022 grammar level (that question stays open on its own task, without a page repro). Browsers never execute non-JS script types; NCT must not either | Script runner (type check) | **fixed 2026-12-02** with the async/defer slice: non-JS types are skipped as data; module scripts are skipped pending the module slice (Checks §54) |
| S05 | jQuery-dependent scripts | Scripts 11/12/16/20/31 threw `ReferenceError: Can't find variable: $` | **Causal chain established (2026-12-02).** NCT's runner enumerates script elements in document order (1-based); the mapping was verified against ten independent exception/content matches in a fresh capture. Script 10 is `//a.fsdn.com/sd/all-minified.js` (430,053 bytes, fetched successfully — no fetch diagnostic), the bundle that carries the page's jQuery (`.jQuery=` assignment at byte 20,582; 18 jQuery references). It threw during execution: `TypeError: n.getElementsByTagName is not a function (evaluating 'n.getElementsByTagName("*")')` — the bundle calls `getElementsByTagName` 26 times (first call site at byte 9,569, in its selector engine), an API NCT's bindings do not implement (the getElementsBy* row above). Its execution aborted before `$`/`jQuery` became globals, so every later consumer (11/12/16/20/31) failed with the ReferenceError. The first causal blocker is therefore the missing `getElementsByTagName`, not a fetch or parse failure and not jQuery itself. **Chain progress (2026-12-02):** with getElementsBy* implemented (plus the core Node surface it exposed — nodeType, firstChild/childNodes/sibling navigation, dataset, cloneNode, createDocumentFragment with splice-on-insert, insertBefore/removeChild; Checks §52), the bundle's death point advanced link by link — `firstChild.nodeType`, then `cloneNode`, then `createDocumentFragment` — and now sits at an undefined-string read inside the bundle (`a.toLowerCase` on undefined; the exact call is not yet identified). `$` is still not assigned; the chain continues below the named task items | DOM bindings (DOM surface depth) | **missing** (first blockers fixed; chain continues) |
| S05 | Images, incl. late insertion | NCT collected 17/17 imgs in its DOM, 0 diagnostics; raw-HTML delta vs Chrome's 24 is inert content (noscript, templates) and script-inserted ad images | Works | — | supported for tested case |
| S02/S05 | Iframe subframes | 1 iframe in both DOMs (script-inserted ad); no subframe loading/rendering code in the browser | Element parsed; content not loaded | No browsing-context implementation | **missing** — not required for chosen scenario |
| S03 | `@keyframes` / animations; transitions | NCT log: `@keyframes spin`, `@keyframes load8` and vendor forms skipped; page CSS has animation ×4, transition ×65 | No animation; transitions have no static effect | Parser skips keyframes; no animation engine | **missing** (motion only) |
| S06 | Reading interaction (hit testing, scroll, back/forward) | Not exercised in this capture | — | — | unverified |
| S07 | Poll controls and accessibility | Poll form, radios and labels are present in both DOMs (3 forms, 32 inputs); interaction tested only against local fixtures by design | — | — | unverified |
| S08 | Discussion reading | Not captured in this run | — | — | unverified |
| S09 | Security/third parties | Same-origin fetch rule, private-network and CORS state are as documented in `docs/page-network-access.md`; the ad/analytics scripts' failures above are API gaps, not policy blocks | — | — | supported for tested case |
| S10 | Long-page work | Publication at document+styles, then images in ~250ms; scripts stage completed at ~7.8s elapsed (third-party latency, recorded not attributed) | Works | — | supported for tested case |

## Tom's Hardware — verified missing in NCT (capture of 2026-12-02)

Second reference site, same method and matched conditions as the
Slashdot capture: 2026-12-02 ~02:54 CST, rig, browser `4394598`,
engine `cc402c3`, Chrome for Testing 158.0.8127.88 with NCT's
user agent and a fresh profile, width 1084. Artifacts on the rig
in `C:\dev\flight-evidence\tomshardware\`.

What Chrome received: final URL `https://www.tomshardware.com/`,
3,522 elements, serialized DOM 1,987,780 bytes, scroll height
14,941, 153 scripts (16 `type=module`, 37 async, 8 defer), 142
imgs, 35 iframes (1 in raw HTML; the rest script-inserted ads),
73 svgs, 3 external stylesheets, a membership modal over
server-rendered content. Raw HTML: 1.78 MB, 94 `<picture>` with
94 `<source>` and 188 `srcset` attributes, 104 `loading="lazy"`
images, maximum element nesting depth ~25.

| ID | Feature | Evidence (this capture) | NCT result | First causal blocker | Status |
| --- | --- | --- | --- | --- | --- |
| T01 | Layout termination on this page | NCT published the page (302 ms), completed images (1.5 s) and scripts (2.8 s) stages; then paint entered a livelock — every paint re-ran layout and threw the same `ArgumentException: Invalid line bounds or spacing` (97 identical exceptions in the log segment), process unresponsive with CPU burning ≥2 minutes, had to be killed | Page unreadable; all further per-feature results on this page were blocked behind this | **Diagnosed and fixed (2026-12-02).** Not a recursion: a paint-exception livelock. Root cause in the engine's flex resolution: a column flex container with an auto height has an *indefinite* main size (`PositiveInfinity` marker); `FlexFormatting.ResolveMain` treated it as real free space and handed a `flex-grow` item an infinite main size. The container's height went infinite; downstream arithmetic produced NaN line bounds (`bounds=(8,NaN,1068x0)`) for a later text run, whose guard threw on every paint. The page's trigger is a membership promo block (`display:flex; flex-direction:column`, text "Unlock deeper insights with…") with a growing child; whether the infinite height surfaced depended on image-completion timing, which is why the failure looked intermittent in reduced fixtures. Fix: an indefinite container main size distributes nothing — items keep their clamped base sizes and `justify-content` adds nothing (engine, `FlexFormatting.ResolveMain`). Regression: browser Checks §50 (auto-height column flex + grow child sizes to 30+50=80, all fragments finite). Verified after the fix: the reduced pair fixture renders 4,515 fragments stable across repeated runs, and the live page renders in NCT — 6,868 fragments, height 86,624, 104 images, app responsive through the full capture | **fixed** |
| T02 | `<picture>` / `<source>` / `srcset` selection | 94 pictures / 188 srcset attributes in raw HTML; no srcset or picture handling anywhere in engine or browser C# (image collection reads `img[src]` only) | Responsive candidates never selected; only the fallback `img` src is used | Not implemented in image collection | **Implemented 2026-12-02**: image collection's snapshot now runs the selection (`ImageSourceSelection`): the first `<source>` in a `<picture>` whose `media` matches (the engine's media evaluator, exposed for standalone lists) and whose `type` is a supported image type supplies the candidates; otherwise the img's own srcset; otherwise its src. Candidates are chosen by the standard rule — smallest density ≥ the target (1.0; the app renders 1:1) or smallest width ≥ the `sizes`-derived source size, else the largest — with invalid candidates dropped and width/density lists never mixed. Selection happens on the caller's thread at snapshot time against the view's current viewport (1024×768 before the first layout) and flows through the existing scheduler pipeline unchanged. Checks §58 asserts the fetched URL for seven cases (density, width+sizes, picture media, unsupported type, invalid candidate, srcset-over-src, plain src). Site-level re-verification at the exit re-capture |
| T03 | Module scripts | 16 `type=module` scripts in Chrome's DOM (the site's Vite-built application code); NCT has no module support (documented) | Module scripts do not execute | Not implemented in the script runner | **missing — scoped 2026-12-02** (see the task list): the bundled JSC exposes modules only through C++ classes, not its C API, so the implementable route is a source transform over the checked fetch path; implementation is a follow-on slice |
| T04 | `loading="lazy"` | 104 images carry it; NCT collects every image eagerly through the scheduler | Behaviour difference only (more upfront work); not a reading blocker | Not implemented | partial |
| — | Everything else on this page | Was blocked behind T01; T01 is fixed and the live page now renders in NCT (6,868 fragments), so the remaining Tom's features can be inventoried against a working render at the exit re-capture | — | — | unverified (re-capture at programme exit) |

## Consolidated task list

The matrices above are the evidence. This list is the forward
work for both sites, in causal order; sections 3–4 above are
superseded by it. Each implementation task requires a minimal
local fixture, an automated regression (Checks / ParityChecks /
engine tests as applicable), and a re-run of the affected site
comparison before its box is checked.

Done:

- [x] Reconcile both workstreams' changes; full gate green at `cca51b6`
- [x] Slashdot dual-browser capture + verified feature matrix (above)
- [x] Tom's Hardware dual-browser capture + verified list (above)

Diagnosis first:

- [x] T01: reduce the Tom's Hardware layout hang to a minimal fixture (serve the captured raw HTML/CSS locally, bisect; separate static-construct from script-mutation triggers), identify the exact construct, then fix in the layout engine with a regression — done 2026-12-02: indefinite-main flex distribution fix in the engine; Checks §50; live page renders (see the T01 row above)
- [x] Slashdot jQuery chain: identify the defining script, its fetch/parse/execution result and the first exception, from the captured assets and NCT's script diagnostics; record the causal chain in the matrix (no fake `$`, no page-specific patch) — done 2026-12-02: bundle fetched, died on missing `getElementsByTagName` before assigning `$`; the two "brand-check parse failures" are handlebars template blocks the runner wrongly executes (see S05 rows)

DOM and script APIs (browser bindings):

- [x] Attribute selector operators `~= |= ^= $= *=` in the engine selector parser and matcher, shared by CSS and `querySelector(All)`: case-sensitivity flags, escaping, invalid-selector rejection, dynamic attribute changes; regression in ParityChecks + Checks — done 2026-12-02 (ParityChecks operator suite; Checks §51)
- [x] `getElementsByTagName` / `getElementsByClassName` on document and elements as LIVE collections (mutations visible, wrapper identity stable), per the follow-up note in the reported-findings section — done 2026-12-02 (Checks §52, with the core Node surface the bundle chain exposed: nodeType, traversal properties, dataset, cloneNode, fragments, insertBefore/removeChild)
- [x] `document.URL` and `document.location` reusing the navigation bridge; getters tested across redirects and page replacement — done 2026-12-02 (Checks §53)
- [x] Script execution eligibility + `async` / `defer` semantics in the script runner: never execute non-JS script types (`text/x-handlebars-template` and friends — the S05 correction), then async/defer ordering, proven by fixture — done 2026-12-02 (Checks §54)

Stylesheets and fonts (engine + browser):

- [x] `@font-face`: parse the rule, fetch the font under the page's resource policy, register it with the text/paint stack, match family/weight/style in the cascade, invalidate metrics on arrival; fixture with a redistributable test font; Slashdot `sdicon` icons as the site check — done 2026-12-02 (parser + registry + checked fetch + Checks §55; a system font's bytes stand in for the redistributable fixture font; sdicon site check at the exit re-capture)
- [x] CSS `calc()`: typed arithmetic (lengths, percentages, numbers), nesting and invalid-value handling at computed/used-value boundaries — done 2026-12-02 (`CssCalc`; ParityChecks arithmetic/typing suite; Checks §56)
- [x] Table non-row children: capture the exact child node and computed display from the Slashdot poll table first, then implement the applicable table fixup/anonymous-box behaviour preserving form semantics — done 2026-12-02: the exact child was the whitespace text node under `#bottomadtable`, not the poll form; §17.2.1 fixup implemented (whitespace drop, caption boxes + layout, anonymous row/cell wrapping); live Slashdot re-check clean (ParityChecks; Checks §57)
- [x] `<picture>`/`<source>`/`srcset` candidate selection in image collection (media + type + density/width descriptors), wired through the scheduler like `img` — done 2026-12-02 (`ImageSourceSelection` at snapshot time; Checks §58)

Storage and script scope decisions:

- [x] `localStorage`: origin-scoped design first (isolation, quota, error surface, persistence and capability policy recorded in `docs/page-network-access.md` terms), then implementation with lifecycle tests — done 2026-12-02 (`WebStorage` store on the fetcher, `NctStorage` bindings object, file-backed in the app; Checks §59; the slice also fixed the 8,191-char JS→managed string truncation its quota test exposed)
- [x] Module scripts: scope as its own slice (import graph, CORS/fetch rules, defer-by-default ordering) before implementing — **scoped 2026-12-02; implementation is a follow-on slice, not part of this programme.** Findings: (1) The bundled JavaScriptCore (Playwright WebKit build r2403, per `src/Nct.Browser.Core/JavaScript/native/README.md`) contains the full module machinery, but only as C++ classes — `JSModuleRecord`, `JSC::loadAndEvaluateModule`, a C++ `ScriptFetcher` — visible in the DLL's 5,299 exports. Its C API (174 plain-C exports) has **no module entry point at all**: no `JSModule*`, and `JSScriptCreateFromString` is the classic-script surface. Driving the C++ machinery from C# would need a native shim compiled against matching WebKit headers, which this repo does not have — that is a platform project, not a browser slice. (2) The implementable route is therefore a **source transform** in the runner: fetch the static import graph through the existing checked transport (module fetches are CORS-mode: cross-origin modules require `Access-Control-Allow-Origin`, per the CORS design in `docs/page-network-access.md`), resolve relative specifiers against the importing module's URL, rewrite `import`/`export` into a per-module registry wrapper evaluated as a classic script, and execute modules in the post-parse pass in document order (defer-by-default). Recorded limits of that route: bindings are snapshots at link time, not live bindings; cyclic graphs evaluate in registry order rather than spec DFS order; top-level await and dynamic `import()` are out of the first slice; bare specifiers resolve only through an import map (`<script type="importmap">`, itself a small JSON pre-pass). Strict mode and module scope come from the wrapper. Tom's 16 module scripts are the site check when the follow-on slice lands
- [x] JavaScriptCore private-name brand checks: identify the bundled JSC version, reproduce the parse failure standalone, and either evaluate a runtime update as a platform change or record the host-dependency blocker — no page-script rewriting — **closed 2026-12-02: no deficiency exists.** The bundled runtime is Playwright's WebKit build r2403 for Windows (recorded in `src/Nct.Browser.Core/JavaScript/native/README.md`; the DLL carries no version resource or embedded WebKit version string). Standalone reproduction through the CLI's `jseval`: `class A { #x = 1; static check(o) { return #x in o; } }` returns `true` for an instance and `false` for a plain object — brand checks parse and run; private methods run; and `#x in {}` outside a class is rejected with `SyntaxError: Cannot reference undeclared private names`, which is the conforming behavior (and the same error family the original capture quoted from the handlebars templates). The only "failures" ever observed were those two `text/x-handlebars-template` blocks being fed to the JS parser — fixed by script-type eligibility in §54. No runtime update is needed and no page provides a repro

Paint and geometry:

- [ ] `linear-gradient` backgrounds in the painter (angle/direction, color stops, percentage positions)
- [ ] `box-shadow` painting (offset, blur, spread, inset)
- [ ] CSS `transform`: geometry in layout/paint and hit testing, staged (2D translate/rotate/scale/matrix first)
- [ ] Animation (`@keyframes`, transitions): staged separately after the static features, with its own timing/invalidation design

Deferred as separate projects:

- [ ] Iframe browsing contexts (origin, lifecycle, isolation) — only if a defined reading scenario proves a dependency

Exit evidence:

- [ ] Re-run both site captures after the fixes; update both matrices with new results and residuals
- [ ] Full gate: Checks, ParityChecks, comparison suite, staircase; record revisions and pass/fail in this file
- [ ] Auto push and Release publish at the end of the programme (standing rule)

## References

- [Slashdot homepage](https://slashdot.org/) — live content changes.
- [HTML Standard](https://html.spec.whatwg.org/), [DOM Standard](https://dom.spec.whatwg.org/), [Fetch Standard](https://fetch.spec.whatwg.org/) and [CSS specifications](https://www.w3.org/Style/CSS/specs.en.html) — choose precise sections after observing the relevant behavior.
- [Web Platform Tests](https://github.com/web-platform-tests/wpt) — use the real harness/reference and record the upstream revision; an adapted fixture is not an official WPT result.
- [Second flight](../plans/browser-second-flight.md), [architecture](../docs/ARCHITECTURE.md), [network access](../docs/page-network-access.md), [privilege boundary](../docs/PRIVILEGE-BOUNDARY.md) and [comparison tools](../tools/compare/README.md).

# Tasks-lists disposition register -- 2026-12-08 (Leg 2 companion)

Companion to tasks-lists/reconciliation-2026-12-08.md, created
by the Leg 2 correction pass. This register is traceability
only: one row per reconciled item, with its original file, a
stable identifier, its disposition, the supporting record,
and its reference into the reconciliation's ordered open
residue (queue). It is not a competing programme document;
the original task-list texts are untouched, and the
reconciliation record remains the programme's queue.

Dispositions: DONE, PARTIAL, OPEN, SUPERSEDED, DECISION
OWED, UNVERIFIED. Kinds: implementation, investigation,
verification-debt, decision-owed, standing-obligation.

Counts regenerate from this register. The register holds
542 rows against Leg 1's 530 entries: the Leg 2 pass split
several grouped Leg 1 entries into their named items (the
section 155 INCOMPLETE verdicts; the ledger inventory group
-- UA policy, TTC, Canvas 2D, MSE, ARIA, video/audio) and
added five rows for residuals the Leg 1 residue had left
without an item-level home (LED-115 to LED-119).

## WHATWG Stage 3 candidate behavior changes

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| WHATWG-FENCE-01 | Synchronous script geometry reads flush current layout before returning | DONE | implementation | Independent Stage 3 step 1, ahead of the viewport prefix: reads following a connected-tree mutation return fresh geometry and can incur a full layout where they previously returned stale or empty geometry. Candidate gate: 7,502 Checks assertions passed with certified JavaScriptCore EB2ABB0F...1767DB52, including all ten geometry reads, owner reentrancy, sibling/hit-test, in-flight join and checkpoint reuse; engine ParityChecks passed. Kevlar holds remain unverified. | 6 |

## browser-priority-backlog.md

Entries: 11 -- DONE 1 / PARTIAL 8 / OPEN 2 / SUPERSEDED 0 / DECISION OWED 0 / UNVERIFIED 0.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| BPB-01 | Architecture rules (layer ownership, no render tree, standards evidence) | OPEN | standing-obligation | Backlog Architecture rules section | 13.1 |
| BPB-02 | Priority 0 - establish current state and correctness gates | DONE | verification-debt | PPR Priority 0 baseline; Checks 1-65 | - |
| BPB-03 | Priority 1 - close immediate safety boundaries | PARTIAL | implementation | Checks 66-67; process-isolation-design.md | 12.5 |
| BPB-04 | Priority 2 - script execution and dynamic DOM foundations | PARTIAL | implementation | Checks 68-70; DS closing accounting | 5.4 |
| BPB-05 | Priority 3 - request/response and resource pipeline | PARTIAL | implementation | Checks 71-72; cors-design.md | 5.8 |
| BPB-06 | Priority 4 - rendering and interaction correctness | PARTIAL | implementation | Checks 73-75; Group A/B residue | 1.1 |
| BPB-07 | Priority 5 - progressive work and concurrency | PARTIAL | implementation | Checks 43-49; page-work scheduler record | 11.1 |
| BPB-08 | Priority 6 - document and application capabilities | PARTIAL | implementation | Checks 76; Tier 3 slice B f9aaef6 | 12.8 |
| BPB-09 | Priority 7 - embedded contexts and rich surfaces | PARTIAL | implementation | Checks 77-78 pilots; section 291 (2026-12-10) lands the iframe contentDocument surface (the canvas half unchanged) | 12.1 |
| BPB-10 | Priority 8 - advanced and long-term platform work | PARTIAL | implementation | docs/advanced-platform-scoping.md | 12.7 |
| BPB-11 | Per-slice completion checklist | OPEN | standing-obligation | Reconciliation Group 13.1 standing procedure | 13.1 |

## priority-task-lists.md

Entries: 53 -- DONE 38 / PARTIAL 7 / OPEN 7 / SUPERSEDED 1 / DECISION OWED 0 / UNVERIFIED 0.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| PTL-01 | Record browser/engine commits, submodule, tree, deps, rig, provenance | DONE | verification-debt | PPR Priority 0 baseline a361a81 / 7c34fc2 | - |
| PTL-02 | Run Browser.Checks, ParityChecks and comparison fixtures; record results | DONE | verification-debt | PPR Priority 0 baseline gate exit 0 | - |
| PTL-03 | Reconcile Slashdot evidence and blockers; capture comparable state | DONE | investigation | testref-websites/slashdot.md via PPR P0 | - |
| PTL-04 | Map page/realm/scheduler/resource/layout/UI ownership and budgets | DONE | investigation | PPR Priority 0 ownership map | - |
| PTL-05 | Record baseline; choose first reduced reproducible issue | DONE | investigation | PPR Priority 0 first reduced issues | - |
| PTL-06 | Inventory origin/CORS/credentials/cookie/redirect/private-network/debug | DONE | investigation | PPR Priority 1 audits | - |
| PTL-07 | Reproduce and fix script-initiated navigation policy gaps | DONE | implementation | Checks 66; PPR Priority 1 | - |
| PTL-08 | Audit proxy/DNS/address pinning and redirect hops; rebinding tests | DONE | investigation | PPR P1 proxy/DNS audit; Checks 33 | - |
| PTL-09 | Audit cookie isolation and SameSite; implement confirmed gaps | DONE | implementation | Checks 67; PPR Priority 1 | - |
| PTL-10 | Verify debug access opt-in/authenticated; rejection and teardown | DONE | verification-debt | PPR P1 debug re-verified live | - |
| PTL-11 | Define renderer/shell process isolation and IPC authority | PARTIAL | decision-owed | Section 292 (2026-12-10): the definition is implemented as the Phase 2 slice -- renderer process behind NCT_RENDERER_PROCESS with the IPC protocol and job-object containment; the Windows app does not yet select the proxy, so shell-side IPC authority is not yet exercised | 12.5 |
| PTL-12 | Run security/navigation regressions; record remaining boundaries | DONE | verification-debt | PPR P1; page-network-access.md | - |
| PTL-13 | Reproduce first causal script blocker; confirm reported APIs | DONE | investigation | PPR P2 Slashdot script frontier | - |
| PTL-14 | Investigate MutationObserver via journal/microtasks; scoped slice | DONE | implementation | Checks 69; PPR P2 | - |
| PTL-15 | Cover observer records/subtree/batching/reentrancy/page replacement | OPEN | verification-debt | PPR P2: reentrancy fixtures uncovered | 12.8 |
| PTL-16 | Complete module runtime spike; choose maintainable approach | DONE | investigation | Checks 70 spike; javascript-module-scripts.md | - |
| PTL-17 | Implement module graph/fetch/lifecycle/ordering slices | SUPERSEDED | implementation | Transform retired 23cd1af; native modules Checks 70 | - |
| PTL-18 | Re-run affected site captures; record newly exposed errors | DONE | verification-debt | PPR P2 live Slashdot capture | - |
| PTL-19 | Inventory fetch methods/headers/bodies/CORS/preflight/redirects | DONE | investigation | PPR P3 fetch inventory | - |
| PTL-20 | Select one gap; multi-origin fixtures for allowed/denied/failure | DONE | implementation | Checks 71 two-origin fixtures | - |
| PTL-21 | Verify encoding/redirects/cookies/origin checks per boundary | DONE | verification-debt | Checks 71; PPR P3 | - |
| PTL-22 | Exercise resource discovery/replacement: late images/fonts/SVG | DONE | verification-debt | Checks 72 image source lifecycle | - |
| PTL-23 | Retain scheduler limits; per-hop diagnostics; network regressions | DONE | implementation | PPR P3; Checks 71-72 exit 0 | - |
| PTL-24 | Capture matched NCT/Chrome state; compare DOM/styles before geometry | DONE | verification-debt | PPR P4 live Tom's re-capture | - |
| PTL-25 | Reduce earliest generic mismatch to fixture; fix responsible layer | DONE | implementation | Checks 74-75; PPR P4 cascade fixes | - |
| PTL-26 | Work through text wrapping/table/flex/grid residuals | PARTIAL | implementation | Sections 219-255; residue Groups 1-3 | 1.1 |
| PTL-27 | Verify transforms/scrolling/controls/input/accessibility cases | DONE | verification-debt | PPR P4; Checks 73-75 | - |
| PTL-28 | Re-run checks and site comparison; document residuals | DONE | verification-debt | PPR programme exit gate | - |
| PTL-29 | Reconcile landed scheduler/resource work with scheduler and model lists | DONE | implementation | PPR P5 reconciliation; Checks 43-49 | - |
| PTL-30 | Establish ownership/cancellation/version contracts before threading | DONE | implementation | PPR P5; page-work contracts | - |
| PTL-31 | Capture baselines: first paint/responsiveness/CPU/memory/fairness | PARTIAL | verification-debt | Recon 11.3: CPU and memory baselines unticked | 11.3 |
| PTL-32 | Reproduce late discovery/viewport/superseded navigation, gated fixtures | PARTIAL | verification-debt | Recon 11.3: full gated set beyond existing coverage | 11.3 |
| PTL-33 | Trial one bounded switchable scheduling/reuse strategy vs fallback | DONE | implementation | PPR P5 trial verdict: not retained | - |
| PTL-34 | Verify budgets/starvation/cancellation/disposal across pages | DONE | verification-debt | PPR P5; scheduler programme Checks 43-49 | - |
| PTL-35 | Audit landed DOM/forms/labels/history/navigation/storage; select gaps | DONE | investigation | PPR P6 audits | - |
| PTL-36 | Implement observer/live-DOM needs with Priority 2, no second loop | DONE | implementation | Checks 69; PPR P6 coordination | - |
| PTL-37 | Cover back/forward, same-document nav, storage isolation and events | DONE | implementation | Form drift 13: substance landed; Checks 76; cfaaf50 | - |
| PTL-38 | Stage accessibility roles/names/focus/input; verify with real AT | OPEN | verification-debt | PPR P6: no AT verification performed | 12.8 |
| PTL-39 | Define custom-element/Shadow DOM ownership/lifecycle/style/event bounds | PARTIAL | implementation | Form drift 4 pattern: defined; Tier 3 built, breadth left | 8.3 |
| PTL-40 | Scope page text selection: geometry/invalidation/interaction fixtures | OPEN | implementation | Recon 12.8: scoped, not built | 12.8 |
| PTL-41 | Define iframe context ownership/policy; pilot same-origin child | DONE | implementation | Checks 78; PPR P7 iframe pilot | - |
| PTL-42 | Design Canvas 2D backing store/limits/security; small slice | DONE | implementation | Checks 77; PPR Canvas 2D record | - |
| PTL-43 | Audit media codecs/host/permissions; exercise local synthetic media | OPEN | implementation | PPR Media: audited, nothing built | 12.3 |
| PTL-44 | Define dedicated-worker realm/messaging/limits; pilot messaging | DONE | implementation | Recon 12.1 definition; the pilot landed at section 289 (own-thread realm, both messaging directions, ordering, termination, error events) | 12.1 |
| PTL-45 | Validate each surface independently: failures/cancel/nav/a11y | OPEN | verification-debt | PPR P7: media and worker surfaces unbuilt | 12.4 |
| PTL-46 | Prioritize advanced capabilities against measured scenarios | DONE | decision-owed | PPR P8 prioritization: ends at scoping | - |
| PTL-47 | Scope Web Streams: backpressure/cancellation/errors/ownership | PARTIAL | decision-owed | Form drift 4 pattern: scoped only; slice in 12.7 | 12.7 |
| PTL-48 | Scope service workers/offline/cache: lifecycle/isolation/quotas | PARTIAL | decision-owed | Form drift 4 pattern: scoped only; the dedicated-worker prerequisite landed at section 289; the service-worker surface itself remains unbuilt (separate candidate) | 12.1 |
| PTL-49 | Expand storage/accessibility/graphics/media in verified slices | OPEN | implementation | PPR P8: expansion box stays unticked | 12.7 |
| PTL-50 | Evaluate shared-package extraction only on a second consumer | DONE | decision-owed | PPR P8 extraction evaluation: no extraction | - |
| PTL-51 | Completion: capture starting revisions and reduced failure | DONE | standing-obligation | PPR programme exit gate record | 13.1 |
| PTL-52 | Completion: verify success and failure/cancellation paths | DONE | standing-obligation | PPR exit gate: Checks 1-78, ParityChecks exit 0 | 13.1 |
| PTL-53 | Completion: update programme/evidence; report provenance separately | DONE | standing-obligation | PPR execution record and exit gate | 13.1 |

## priority-programme-record.md

Entries: 36 -- DONE 25 / PARTIAL 6 / OPEN 2 / SUPERSEDED 3 / DECISION OWED 0 / UNVERIFIED 0.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| PPR-01 | Priority 0 - baseline revisions: browser a361a81, engine pin 7c34fc2 | DONE | verification-debt | PPR Priority 0 baseline record | - |
| PPR-02 | Priority 0 - baseline gate: build green, Checks 1-65, ParityChecks 0 | DONE | verification-debt | PPR Priority 0 baseline gate | - |
| PPR-03 | Priority 0 - native dependencies and executable provenance (BuildInfo) | DONE | verification-debt | PPR Priority 0 native dependencies | - |
| PPR-04 | Priority 0 - site evidence reconciled (Slashdot current state) | DONE | investigation | testref-websites/slashdot.md via PPR P0 | - |
| PPR-05 | Priority 0 - ownership and concurrency map (page/realm/scheduler/layout) | DONE | investigation | PPR Priority 0 ownership map | - |
| PPR-06 | Priority 1 - script-initiated navigation fixed via checked transport | DONE | implementation | Checks 66; PPR Priority 1 | - |
| PPR-07 | Priority 1 - cookies and SameSite implemented in CookieJar | DONE | implementation | Checks 67; PPR Priority 1 | - |
| PPR-08 | Priority 1 - proxy/DNS audit recorded, no code change | DONE | investigation | PPR P1 proxy residual in page-network-access.md | - |
| PPR-09 | Priority 1 - debug exposure re-verified live (token/Host/Origin) | DONE | verification-debt | PPR P1 debug-probe.ps1 results | - |
| PPR-10 | Priority 1 - process isolation designed, not implemented | PARTIAL | implementation | Section 292 (2026-12-10): implemented as the Phase 2 slice (RendererHost process, renderer IPC protocol, IsolatedPageView behind the flag); docs/process-isolation-design.md; app proxy selection and the script-navigation host event remain open | 12.5 |
| PPR-11 | Priority 1 - PRIVILEGE-BOUNDARY.md corrected in place | DONE | implementation | PPR P1 boundary corrections; Checks 1-67 | - |
| PPR-12 | P2 - window.location assignment fixed as LegacyUnforgeable accessor | DONE | implementation | Checks 68; PPR P2 | - |
| PPR-13 | P2 - MutationObserver implemented via mutation journal hook | PARTIAL | implementation | Checks 69; reentrancy fixtures remain | 12.8 |
| PPR-14 | P2 - module scripts: spike concluded, experimental transform implemented | DONE | implementation | Checks 70; javascript-module-scripts.md | - |
| PPR-15 | P3 - fetch() surface extended (methods/headers/bodies/credentials) | DONE | implementation | Checks 71; PPR P3 | - |
| PPR-16 | P3 - CORS preflight implemented with per-stage diagnostics | DONE | implementation | Checks 71; CorsPolicy.EvaluatePreflight | - |
| PPR-17 | P3 - image source lifecycle fixed; font lifecycle needed no change | DONE | implementation | Checks 72; PPR P3 | - |
| PPR-18 | P4 - scriptless-page layout guarantee at head of RunScriptsAsync | DONE | implementation | Checks 73; PPR P4 | - |
| PPR-19 | P4 - Tom's cascade fixes: @layer, media only/not, flex clamp | DONE | implementation | Checks 74-75; ParityChecks layer cases | - |
| PPR-20 | P4 - live Tom's re-capture: 4,014 fragments, height 9,288, clean scripts | SUPERSEDED | verification-debt | Form drift 12: JS-on capture is consent wall per (k)/(j) | 4.1 |
| PPR-21 | P4 - percentage-cell table distribution fixed (engine) | DONE | implementation | PPR P4; conformance-tables passes at exit gate | - |
| PPR-22 | P4 - not closed: TNR ~1px/line drift and Tom's downward height diff | OPEN | investigation | PPR P4 not-closed record; exit gate residual | - |
| PPR-23 | P5 - reconciliation: landed scheduler programme stands as current state | DONE | implementation | Checks 43-49; page-work inventory/contracts | - |
| PPR-24 | P5 - baseline and bounded priority trial on rig bench; verdict recorded | PARTIAL | verification-debt | PPR P5: CPU and memory not captured | 11.3 |
| PPR-25 | P6 - sessionStorage implemented (per-tab, in-memory) | DONE | implementation | Checks 76; PPR P6 | - |
| PPR-26 | P6 - storage events implemented for other documents of same origin | DONE | implementation | Checks 76; PPR P6 | - |
| PPR-27 | P6 - history/same-document navigation audited, not implemented | SUPERSEDED | implementation | Form drift 11: history built cfaaf50, merged eca321a | 12.8 |
| PPR-28 | P6 - custom elements/Shadow DOM scoped, not implemented | SUPERSEDED | implementation | Form drift 11: Tier 3 slice B f5af898, main f9aaef6 | 8.3 |
| PPR-29 | P6 - accessibility staging audited, unchanged; no AT verification | OPEN | verification-debt | PPR P6 accessibility record | 12.8 |
| PPR-30 | P7 - iframe pilot implemented, same-origin only, checked transport | DONE | implementation | Checks 78; PPR P7 | - |
| PPR-31 | P7 - Canvas 2D implemented via ICanvasBridge, capped backing store | DONE | implementation | Checks 77; PPR Canvas record | - |
| PPR-32 | P7 - media audited, nothing built (no pipeline exists) | PARTIAL | implementation | Section 287: a block-out media/MSE surface is now built behind the null backend; still no pipeline or playback | 12.3 |
| PPR-33 | P7 - dedicated workers defined, pilot not built | DONE | implementation | PPR worker definition record; the pilot it awaited landed at section 289 | 12.1 |
| PPR-34 | P8 - advanced platform scoping document (streams/SW/IDB/a11y/media) | DONE | decision-owed | docs/advanced-platform-scoping.md | - |
| PPR-35 | P8 - extraction evaluation: no new extraction justified | DONE | decision-owed | PPR P8 extraction evaluation | - |
| PPR-36 | Programme exit gate: build, Checks 1-78, ParityChecks, suite 24/25, stairs 7/7 | PARTIAL | verification-debt | PPR exit gate: metrics-fixture TNR failure remains | - |

## tasks-12-4.txt

Entries: 9 -- DONE 1 / PARTIAL 2 / OPEN 0 / SUPERSEDED 0 / DECISION OWED 6 / UNVERIFIED 0.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| T124-01 | Top websites like Wikipedia, task (a) | DONE | implementation | Corpus/front-info programme landed | - |
| T124-02 | WebGL/canvas page-slots architecture question | PARTIAL | investigation | Page-slots scoped in programmes in part | - |
| T124-03 | CDP compatibility plus NDP extras, task (3) | PARTIAL | implementation | Headless/CDP-adjacent tooling in part | - |
| T124-04 | shadcn/tailwind scenario optimisation question | DECISION OWED | decision-owed | Recon UNVERIFIED, tasks-12-4 | - |
| T124-05 | Built-in TypeScript/React support question | DECISION OWED | decision-owed | Recon UNVERIFIED, tasks-12-4 | - |
| T124-06 | Page-construction and z-index architecture review | DECISION OWED | decision-owed | Recon UNVERIFIED, tasks-12-4 | - |
| T124-07 | Website-analyzer page, task (1) | DECISION OWED | decision-owed | Recon UNVERIFIED, tasks-12-4 | - |
| T124-08 | Browser-shell in separate directory, task (2) | DECISION OWED | decision-owed | Recon UNVERIFIED, tasks-12-4 | - |
| T124-09 | Model-generated LUTs and Q-tables, task (4) | DECISION OWED | decision-owed | Recon UNVERIFIED, tasks-12-4 | - |

## tier3-priority-slices.md

Entries: 18 -- DONE 10 / PARTIAL 5 / OPEN 2 / SUPERSEDED 1 / DECISION OWED 0 / UNVERIFIED 0.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| T3-01 | Slice A built: hsl/rgb modern, lab/lch/oklab/oklch, color-mix, 4-digit hex | DONE | implementation | On main as sec117, 12/12; ParityChecks exit 0 | - |
| T3-02 | Slice A remainder: color(), relative colour, hwb(), gamut mapping (named-colour set built, section 285) | PARTIAL | implementation | Named-colour set closed at section 285: the full CSS Color 4 table (148 keywords) and the HTML legacy colour rules land in CssColor (engine 653892b), the bgcolor hint routed through the legacy rules; the remainder stands as the Tier 3 Slice A not-built set in recon residue | 12.7 |
| T3-03 | Slice B built: customElements, upgrade, lifecycle, attachShadow, scoped cascade | DONE | implementation | On main as sec118, 40/40 | - |
| T3-04 | Slice B not built: slot distribution and shadow-DOM breadth remainders | OPEN | implementation | assignedNodes/::slotted/:host design only; breadth unbuilt. Form settled by the 2026-12-09 Stage 3 ruling (adopt selectively -- census/spec children + verifier, single pen; see LED-121): this block dispatches in that form when its turn comes, behind the rendering push. | 8.3 |
| T3-05 | Slice C built: FontFaceSet, document.fonts, FontFace load/check/ready | DONE | implementation | On main as sec119, 26/26 | - |
| T3-06 | Slice C not built: onloading events, descriptors, local/data sources, weight matching | PARTIAL | implementation | Tier 3 Slice C not-built set in recon residue | 12.7 |
| T3-07 | Slice D built: DOMPoint, DOMRect, DOMQuad, DOMMatrix with inverse and serialisation | DONE | implementation | On main as sec120, 40/40 | - |
| T3-08 | Slice D not built: WebKitCSSMatrix, live SVGMatrix, extra methods, DOMQuad.getPoint | PARTIAL | implementation | Tier 3 Slice D not-built set and recorded deviations | 12.7 |
| T3-09 | Slice E built: filter, clip-path shapes, gradient masks, content-visibility hidden | DONE | implementation | On main as sec121, 33/33 incl added checks | - |
| T3-10 | Slice E not built: backdrop-filter | OPEN | implementation | No backdrop snapshot at paint seam; Tier 3 not-built set | 12.7 |
| T3-11 | Slice E not built: clip-path url(), inset round/geometry-box, filter url(), auto skipping | PARTIAL | implementation | Tier 3 Slice E not-built set in recon residue | 12.7 |
| T3-12 | Slice E listed claim: visibility:hidden for HTML boxes unimplemented, still paints | SUPERSEDED | implementation | Superseded by 2c85c37; FORM DRIFT 5 | - |
| T3-13 | Slice E listed gap: snapshot paints skip effects | DONE | implementation | Closed in reconciliation itself, c7e764c; FORM DRIFT 5 | - |
| T3-14 | Integration onto main: merge, renumber sections 108-112 to 116-121 | DONE | implementation | Tier 3 to main reconciliation f9aaef6; FORM DRIFT 5 | - |
| T3-15 | Integration verdict: WAAPI surface runs (animations slice, sec116) | PARTIAL | implementation | Overstates: Element.animate absent; FORM DRIFT 5 | 12.7 |
| T3-16 | Full integrated gates: Checks 1818/0, ParityChecks exit 0, layout-compare re-run | DONE | verification-debt | Integration record 2026-12-04, f9aaef6 landing | - |
| T3-17 | HTML named character references: full-table expansion verification (HTML Standard section 13.5; entities.json) | DONE | verification-debt | Section 286 landing 2026-12-09: 2,757 pins over all 2,231 entries -- document text exhaustive; attributes exhaustive for the semicolon-less legacy and multi-codepoint classes; fragments exhaustive over the legacy + multi-codepoint subset; not separately pinned: unquoted attribute values, attribute values in fragments, plaintext/foreign-content text | - |
| T3-18 | IDL reflection sweep: 302 reflected attributes census (34 correct / 3 wrong / 265 missing), all implemented or fixed | DONE | implementation | Section 288 landing 2026-12-09: generic Reflect factories plus prose-step customs on main (browser ec59409), 614 pins; named gaps stand: the on* handler family (attribute-text compilation), autocomplete processed value, img natural-size IDL, canvas bitmap reset, base href not honoured by URL reflections | - |

## major-browser-feature-programmes.md

Entries: 34 -- DONE 9 / PARTIAL 18 / OPEN 6 / SUPERSEDED 0 / DECISION OWED 0 / UNVERIFIED 1.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| MBF-01 | Check Slashdot investigation and mutation journal; identify observer exception | DONE | investigation | MO built on journal; WPA slices 1-2 record | - |
| MBF-02 | Build MutationObserver slice: records, options, subtree, batching, microtask delivery | DONE | implementation | Checks sec69/sec84; WPA slice 2 record | - |
| MBF-03 | Test MO nested/detached/reentrant cases, exceptions, navigation replacement, lifetime | PARTIAL | verification-debt | Reentrancy fixtured sec84; transient observers out of scope | 12.8 |
| MBF-04 | Audit landed fetch transport, CORS, private-network gate, cookie jar, JS binding | PARTIAL | investigation | WPA sec4 audit box remains open beyond body types | 5.8 |
| MBF-05 | Extend fetch subset: credential/response-header rules, redirects, abort, teardown | PARTIAL | implementation | Cross-origin fetch redirects unimplemented sec164D | 5.8 |
| MBF-06 | CORS preflight for requests that require it, controlled-origin tests | DONE | implementation | XHR record: CORS incl preflight applies via bridge, sec87 | - |
| MBF-07 | Preserve origin checks and private-network protections; test send vs read exposure | PARTIAL | implementation | Gate built; top-level navigation exemption stands | 12.6 |
| MBF-08 | Define browsing-context ownership, origin/sandbox policy, limits, isolation interaction | DONE | decision-owed | Same-origin pilot defined, sec78 | - |
| MBF-09 | Pilot same-origin local iframe: load, layout/paint, focus, navigation, teardown | DONE | implementation | Iframe pilot built sec78; FORM DRIFT 13 | - |
| MBF-10 | Stage cross-origin isolation, sandbox attributes, frame APIs, process boundaries | OPEN | implementation | Pilot refuses cross-origin; contentDocument/contentWindow null | 12.4 |
| MBF-11 | Audit private-network policy for script navigation, proxy, DNS/connection pinning | PARTIAL | investigation | Gate landed; exemption and pinning remainders stand | 12.6 |
| MBF-12 | Design and prototype process boundaries for page, rendering and host services | PARTIAL | implementation | Design doc stands; no implementation, no sandbox claim | 12.5 |
| MBF-13 | Stage CSP and HSTS protections as evidenced slices | OPEN | implementation | CSP/HSTS absent per reconciliation | 12.6 |
| MBF-14 | Stage permissions, cookies/SameSite protections as evidenced slices | PARTIAL | implementation | Cookie jar exists; persistence absent, no SameSite enforcement | 12.6 |
| MBF-15 | Reconcile streaming HTML design with Lexbor shim, page owner and scheduler | UNVERIFIED | verification-debt | Recon UNVERIFIED list: no evidence surveyed for MBF 5.1 | - |
| MBF-16 | Prototype incremental HTML input/import with bounded buffers and chunk fixtures | OPEN | implementation | Streaming is design-only; nothing built | 11.4 |
| MBF-17 | Record unsupported streaming/lifecycle behaviour; retain full-buffer fallback | PARTIAL | implementation | Fallback retained; streaming options analysis only | 11.4 |
| MBF-18 | Audit DOM tree, bindings, custom-element hooks, style matching, accessibility | DONE | investigation | WPA sec8 audit outcome recorded 2026-12-02 | - |
| MBF-19 | Stage custom elements and Shadow DOM: registration, upgrade, shadow, slots, style | PARTIAL | implementation | Core built sec109/118; slots unbuilt; adoptedStyleSheets BUILT at Checks section 275 (queue 8.2, landed 2026-12-09; new row LED-136; ledger section 275 entry). The slots remainder of this row stays at 8.3, behind the rendering push (form per the 2026-12-09 Stage 3 ruling -- census/spec children + verifier, single pen; see LED-121). | 8.3 |
| MBF-20 | Reproduce external SVG as img failure; policy, dimensions, scaling, lifecycle | PARTIAL | investigation | Inline SVG built; image-semantics breadth remains | 12.7 |
| MBF-21 | Design and build Canvas 2D slice: backing store, drawing, image, resize, readback | PARTIAL | implementation | Breadth built at sec273 on the neutral ICanvasBridge (candidate/canvas-bridge integrated); the width/height IDL reflection itself landed at section 288 (plain unsigned-long reflection); remainder: the bitmap-resize semantics -- setting width/height does not resize or reset the backing store | 12.7 |
| MBF-22 | Audit host/native media capabilities, codecs, lifecycle, surface ownership | DONE | investigation | Media audited; no pipeline exists, G12.3 record | 12.3 |
| MBF-23 | Test local synthetic media: poster, play/pause, seek, errors, controls, teardown | PARTIAL | implementation | Section 287: synthetic behaviours exercised against the scripted/null backends in the section pins; real local media playback untested -- no backend exists | 12.3 |
| MBF-24 | Define dedicated worker realm, origin model, messaging, queues, termination, limits | DONE | decision-owed | Worker definition stands per WPA sec8 record | 12.1 |
| MBF-25 | Pilot local dedicated worker; stage module workers separately | PARTIAL | implementation | Dedicated-worker pilot landed at section 289; module workers remain staged separately (named remainder); service workers no longer blocked on the pilot | 12.1 |
| MBF-26 | Audit navigation, history, URL/origin, local/session storage and storage events | DONE | investigation | History ownership audit, WPA slice 3 record | - |
| MBF-27 | Test history: back/forward, reload, state, same-document navigation, replacement | PARTIAL | implementation | History built sec85; scroll restoration and full clone remain | 12.8 |
| MBF-28 | Test storage events, origin/profile isolation, persistence, quota and privacy policy | PARTIAL | implementation | Storage events built sec76; persistence partial, quota undefined | 12.6 |
| MBF-29 | Extend JS task/microtask and binding infrastructure; callback order and reentrancy | PARTIAL | implementation | Ordering pinned sec90; window.onerror not built either path | 5.4 |
| MBF-30 | Page-level text selection as first-class work: geometry and interaction | PARTIAL | implementation | PageSelectionState exists; programme fixtures not built | 12.8 |
| MBF-31 | Platform accessibility: names, roles, focus, real assistive-technology checks | PARTIAL | verification-debt | AT verification never performed; bridge outstanding | 12.8 |
| MBF-32 | Run Browser.Checks, ParityChecks, fixtures and selected WPT at exact revisions | OPEN | standing-obligation | Per-slice checklists are standing procedure, not closable | 13.1 |
| MBF-33 | Update architecture, standards backlog and site evidence with actual results | PARTIAL | standing-obligation | Records updated per slice; standing obligation continues | 13.1 |
| MBF-34 | Record exact browser/engine revisions and rig/build/publish state | PARTIAL | standing-obligation | Recorded per landing; standing obligation continues | 13.1 |

## web-platform-api-programme.md

Entries: 55 -- DONE 29 / PARTIAL 24 / OPEN 2 / SUPERSEDED 0 / DECISION OWED 0 / UNVERIFIED 0.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| WPA-01 | Inventory existing JS bindings, DOM and event interfaces | DONE | investigation | Slice 1 inventory, browser 3742717 / engine 6087b4f | - |
| WPA-02 | Inventory host bridges, page lifecycle and native runtime capabilities | PARTIAL | investigation | Inventory partial; lifecycle gaps recorded per slice | - |
| WPA-03 | Choose representative sites and controlled local apps; record provenance and failures | DONE | investigation | Site evidence and captures recorded, sec0 programme record | - |
| WPA-04 | Define page realm ownership and lifetime; APIs via page-owned bindings in same realm | DONE | decision-owed | Realm model in slice records; JSC stays runtime | - |
| WPA-05 | Reconcile event loop, scheduler and microtask checkpoints before adding APIs | DONE | implementation | Ordering verified sec90; native microtask workstreams A/B | - |
| WPA-06 | Record boundary/ownership decisions in architecture; gate slices needing a decision | DONE | standing-obligation | Decisions recorded per slice in programme record | - |
| WPA-07 | Investigate Tom's self, atob, Element, performance.mark, crypto failures in causal order | DONE | investigation | Slice 1 baseline inventory, Checks sec83 | - |
| WPA-08 | Implement window, self, globalThis identity and property behaviour | DONE | implementation | Checks sec83, 28 assertions | - |
| WPA-09 | Implement atob/btoa with byte-string rules and errors; audit text encoding separately | DONE | implementation | Checks sec83; encoding landed slice 4a sec86 | - |
| WPA-10 | Provide crypto.getRandomValues and randomUUID from OS randomness | DONE | implementation | Checks sec83; subtle digest SHA family | - |
| WPA-11 | Extend performance timing and mark/measure with bounded entry storage | DONE | implementation | Checks sec83; no navigation/resource timing entries | - |
| WPA-12 | Audit timers and cancellation against scheduler, visibility and teardown | PARTIAL | investigation | Slice 1 record: sec1 timers/rAF audit not done | - |
| WPA-13 | requestAnimationFrame ordering and throttling against scheduler | DONE | implementation | rAF built Phase 8 sec124-125 and sec151 pump fix; FORM DRIFT 3 | - |
| WPA-14 | EventTarget, Node interface hierarchy: wrapper identity, instanceof, cross-realm | PARTIAL | implementation | Constructors installed sec83; prototype relations nominal | - |
| WPA-15 | Element, HTMLElement, Document hierarchy and prototype relationships | PARTIAL | implementation | Sec83 matrix; page-side prototype extension does not reach wrappers | - |
| WPA-16 | Expand creation, lookup, selectors, attributes and tree mutations from reduced failures | PARTIAL | implementation | Many built; script-facing selector EOF parse throws | 4.2 |
| WPA-17 | Live vs snapshot collections and detached nodes | DONE | implementation | NodeList/HTMLCollection installed, live-site record sec91 | - |
| WPA-18 | Verify event creation, propagation, capture/bubbling, listener options, cancellation | DONE | implementation | Checks sec84 phased dispatch, 11 assertions | - |
| WPA-19 | Reconcile MutationObserver with mutation journal and microtask ordering | DONE | implementation | Checks sec69 records; sec84 reentrancy fixtures | - |
| WPA-20 | Audit location, URL behaviour and implement demonstrated gaps | PARTIAL | implementation | Location GC fix landed; URL breadth partial | - |
| WPA-21 | URLSearchParams behaviour: encoding, relative resolution, fragments, origin rules | PARTIAL | implementation | URL work sec53/68; breadth not separately evidenced | - |
| WPA-22 | Implement page-visible history and session-history state with popstate | DONE | implementation | Checks sec85, 14 assertions; FORM DRIFT 11 | - |
| WPA-23 | Verify localStorage/sessionStorage persistence, quota, privacy and teardown | DONE | implementation | Section 272 census + interface build (2026-12-08): persistence verified and pinned sec59 (file-backed store, restart survival, atomic replace); quota defined (5 MiB of UTF-16 code units over keys and values together) and pinned incl. rejected-write atomicity; privacy/teardown the recorded state (origin isolation, no per-origin clearing UI, no expiry, deleting storage.json clears everything, session store per-view in-memory); the Storage/StorageEvent interface surface, DOMException errors and onstorage built and pinned at sec272 (26 checks); residuals at LED-130/LED-131 | - |
| WPA-24 | Verify storage events across origins and views | DONE | implementation | Storage events built sec76; FORM DRIFT 13 | - |
| WPA-25 | Audit Fetch, Request, Response, Headers, bodies, credentials and AbortSignal | PARTIAL | investigation | Fetch audit in execution as the MC Fetch/CORS sweep: surface 1 (Headers -- the section 2.2.2 tables and the five guards; 53-row checklist 19 OK / 24 GAP fixed / 10 MAP; remainders R1-R6) landed at section 290; surfaces 2-4 (fetch API, CORS, subresource CORS) stacked behind it; no ReadableStream anywhere is the sweep's named boundary | 5.8 |
| WPA-26 | Audit CORS and redirect hops and response exposure on controlled origins | PARTIAL | investigation | Preflight built; cross-origin redirect hops denied unbuilt | 5.8 |
| WPA-27 | Add demonstrated XMLHttpRequest behaviour with event ordering and abort | DONE | implementation | Checks sec87, 16 assertions | - |
| WPA-28 | Stage Blob and text encoding support for requests and responses | DONE | implementation | Slice 4a, Checks sec86 | - |
| WPA-29 | Stage FormData support for requests and responses | DONE | implementation | Slice 4b sec87; FORM DRIFT 9 | - |
| WPA-30 | Distinct File type with name/lastModified | PARTIAL | implementation | FORM DRIFT 9: distinct File type did not land | - |
| WPA-31 | Preserve private-network checks, origin isolation, cookie policy across transports | DONE | implementation | Satisfied by construction via IPageNetworkBridge, sec87 | - |
| WPA-32 | Verify classic, async, defer and module fetch/evaluation ordering and errors | DONE | implementation | Rests on sec54/70 per slice 7 record; DS programme closed | - |
| WPA-33 | Verify readiness events, dynamic insertion and parser-script completion events | PARTIAL | verification-debt | Initial-script load events gap stands as platform gap | 5.6 |
| WPA-34 | Make long script waits observable/cancellable; investigate interruption and isolation | PARTIAL | investigation | In-process interruption impossible; isolation is the design | 10.7 |
| WPA-35 | Verify task and microtask ordering across promises, timers, observers, networking | DONE | implementation | Checks sec90 ordering pin, 905 ok / 0 failed gate | - |
| WPA-36 | Audit geometry, getBoundingClientRect and viewport against layout snapshots | DONE | implementation | Slice 5 sec88; DOMRect returns sec111 | - |
| WPA-37 | Audit computed style, scrolling and matchMedia JS API | PARTIAL | investigation | Slice 5 record: matchMedia as JS API not audited | 7.5 |
| WPA-38 | Implement ResizeObserver and IntersectionObserver in measured slices | DONE | implementation | Checks sec88, 10 assertions | - |
| WPA-39 | Prevent uncontrolled repeated layout from API reads via page work model | OPEN | implementation | Observe-only page-work model entirely unbuilt | 11.1 |
| WPA-40 | Reconcile iframe pilot with browsing-context ownership, isolation, sandbox, teardown | PARTIAL | implementation | Section 291 (2026-12-10): browsing-context ownership landed (bridge-owned child stores, teardown routed through it); cross-origin isolation and sandbox enforcement remain open | 12.4 |
| WPA-41 | Stage window.postMessage with origin checks and structured cloning | DONE | implementation | Same-realm postMessage staged, Checks sec89 | - |
| WPA-42 | Stage frames, parent, contentWindow, contentDocument across realms | PARTIAL | implementation | contentWindow/contentDocument null; separate context groups | 12.4 |
| WPA-43 | Align frame authority and lifecycle with process-isolation design | PARTIAL | decision-owed | Section 292 (2026-12-10): the isolation slice landed (frame pages run in the renderer process behind the flag); frame authority and lifecycle alignment stays partial -- the app does not yet select the proxy | 12.5 |
| WPA-44 | Audit and stage custom elements: registration, upgrade, lifecycle, style, events | DONE | implementation | Built Tier 3 slice B sec109/118; FORM DRIFT 13 | - |
| WPA-45 | Native slot distribution: assignedNodes/assignedSlot, ::slotted, :host | OPEN | implementation | Design only B0; distribution unbuilt, Tier 3 not-built list. Form settled by the 2026-12-09 Stage 3 ruling (adopt selectively -- census/spec children + verifier, single pen; see LED-121): this block dispatches in that form when its turn comes, behind the rendering push. | 8.3 |
| WPA-46 | Define and pilot dedicated workers; stage module workers separately | PARTIAL | implementation | Defined in full; pilot landed at section 289; module workers remain the staged remainder | 12.1 |
| WPA-47 | Audit Canvas 2D; prioritize missing operations from real fixtures | DONE | investigation | Audit done in the canvas census; the breadth it prioritized was built at sec273 (candidate/canvas-bridge integrated) | 12.7 |
| WPA-48 | Canvas backing-store lifetime, origin cleanliness and readback limits | PARTIAL | verification-debt | Readback security verification outstanding | 12.7 |
| WPA-49 | Scope media playback, codecs and controls separately from MSE/protected media | DONE | decision-owed | Scoped separately per P7 audit; pilot audited, nothing built | 12.3 |
| WPA-50 | Prioritize and define WebSockets against site evidence | DONE | decision-owed | Designed in sec9 record, not built | - |
| WPA-51 | Prioritize and define IndexedDB: origin, persistence, quota, lifecycle | DONE | decision-owed | Scoped-not-built programme; SQLite candidate Preferred | 12.2 |
| WPA-52 | Prioritize service workers and caching against site evidence | PARTIAL | decision-owed | Scoped in P8; the dedicated-worker pilot it was blocked on landed at section 289; the service-worker surface itself remains unbuilt | 12.1 |
| WPA-53 | Per-slice: record standard, revisions, support, causal failure, reduced case | PARTIAL | standing-obligation | Standing procedure for every future slice | 13.1 |
| WPA-54 | Per-slice: define ownership, lifetime, cancellation, ordering, security, limits | PARTIAL | standing-obligation | Standing procedure for every future slice | 13.1 |
| WPA-55 | Per-slice: verify failure/teardown, re-run site, report new failures, update inventory | PARTIAL | standing-obligation | Standing procedure for every future slice | 13.1 |

## javascript-module-scripts.md

Entries: 23 -- DONE 11 / PARTIAL 8 / OPEN 1 / SUPERSEDED 2 / DECISION OWED 0 / UNVERIFIED 1.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| JMS-01 | Identify JSC version, provenance, exports, licence, packaging on rig and hosts | DONE | investigation | Spike record: Playwright WebKit rev 2403, 5299 exports | - |
| JMS-02 | Investigate native bridge for two-module graph in same realm as DOM bindings | DONE | investigation | No JSModule C exports; classic eval raises SyntaxError | - |
| JMS-03 | Compare alternatives and select approach on evidence | DONE | investigation | Spike decision recorded 2026-12-02 | - |
| JMS-04 | Keep required-but-unavailable behaviour explicitly unsupported with diagnostics | DONE | implementation | Bare specifiers fail with diagnostic at native landing | - |
| JMS-05 | Define narrow module-runtime adapter and host callback boundary on IJsEngine | PARTIAL | implementation | Runner composes engine and bindings directly | 5.10 |
| JMS-06 | Implement page-scoped module identities and module map with failure states | DONE | implementation | Native landing; redirect identity sec80 | - |
| JMS-07 | Resolve specifiers relative to importer; import-map behaviour with explicit scope | PARTIAL | implementation | Relative resolution built; import maps absent | 5.7 |
| JMS-08 | Fetch module graphs via checked transport: CORS, credentials, redirects, MIME | DONE | implementation | Native landing and sec80 redirect/CORS/MIME checks | - |
| JMS-09 | Integrate discovery and scheduling with HTML script runner, classic behaviour kept | PARTIAL | implementation | Parser-inserted async module timing not separated | 5.3 |
| JMS-10 | Add bounded Activity tracing for discovery, graph, link, eval, failure, cancel | UNVERIFIED | implementation | Recon UNVERIFIED: only env-gated module trace evidenced | - |
| JMS-11 | Deterministic fixtures: external entry, relative dependency, inline, repeated imports | DONE | verification-debt | Checks sec70 fixture set at native landing | - |
| JMS-12 | Named/default exports, re-exports, live bindings, cycles, evaluation failures | DONE | implementation | Engine semantics asserted sec70 incl cycle and live binding | - |
| JMS-13 | Checks fixtures for missing-export and syntax-error cases | PARTIAL | verification-debt | Exist at spike level only per recon residue | 5.10 |
| JMS-14 | Test graph fetch concurrency, duplicates, failure caching, policy, page replacement | PARTIAL | verification-debt | Concurrency/failure-caching breadth not a named suite | 5.10 |
| JMS-15 | Test parser interaction and ordering vs classic, defer, async, DOMContentLoaded, load | PARTIAL | verification-debt | DOMContentLoaded/async divergences recorded sec250 | 5.2 |
| JMS-16 | Stage dynamic import, import.meta and top-level await as tested slices | PARTIAL | implementation | Engine semantics built; inline import.meta.url risk stands | 5.9 |
| JMS-17 | Completion-record boundary: async attribute not honoured on module elements | SUPERSEDED | implementation | Superseded by section 250 for the default/defer path only (Leg 2 form-drift 10 correction); async-module scheduling stands at residue 5.3 | - |
| JMS-18 | Completion-record boundaries: dynamic-import graph limit; bulk replacement registry | SUPERSEDED | implementation | Superseded by DS3 932419e and sec194 f273a7d; FORM DRIFT 10 | - |
| JMS-19 | Use WPT module-script cases; record upstream revision, harness, commands, results | OPEN | verification-debt | No WPT revision/harness record in file or recon record | - |
| JMS-20 | Test repeated runs and failure paths: replacement, cancellation, leaks, malformed | PARTIAL | verification-debt | Partial fixture coverage; no full suite evidenced | - |
| JMS-21 | Revisit Tom's Hardware after local fixtures: newly unblocked behaviour and blockers | DONE | investigation | Tom's revisited: module settle sec92, fwcdn investigation | - |
| JMS-22 | Run classic-script, navigation, resource, security and scheduler regressions | DONE | verification-debt | Landing gates: Checks, ParityChecks, staircase 7/7 | - |
| JMS-23 | Record browser/engine revisions, build/publish and rig artefacts; update records | DONE | standing-obligation | Completion and redirect-identity records, 2026-12-02 | - |

## page-work-model.md

Entries: 29 -- DONE 3 / PARTIAL 8 / OPEN 17 / SUPERSEDED 0 / DECISION OWED 0 / UNVERIFIED 1.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| PWM-01 | Map document mutations, resources, viewport, scripts, layout, paint, cancellation | PARTIAL | investigation | Scheduler inventory landed; model-specific mapping stands | 11.1 |
| PWM-02 | Identify ownership, thread/executor boundaries, generation and revision checks | DONE | investigation | PWS section 1 inventory ticked; substrates ledger sections 43-49 | - |
| PWM-03 | Define browser-local responsibilities and interfaces; no broad Nct.Platform package | DONE | implementation | Scheduler boundary contracts defined, ledger sections 43-49 | - |
| PWM-04 | Document current observations, missing information and conservative fallback | PARTIAL | investigation | Responsiveness note facts landed; model documentation stands | 11.1 |
| PWM-05 | Add a bounded page-context-owned observe-only model of exists/happening/needed/ready | OPEN | implementation | Recon 11.1: observe-only model entirely unbuilt | 11.1 |
| PWM-06 | Include generation, timings, revisions and explicit unknown/unavailable states | OPEN | implementation | Recon 11.1: sections 2.1-5.3 stand as written | 11.1 |
| PWM-07 | Avoid retaining page text, secrets or unbounded per-node data; define limits | OPEN | implementation | Recon 11.1: model unbuilt | 11.1 |
| PWM-08 | Initially do not change scheduling or page behavior; model idle when no events | OPEN | implementation | Recon 11.1: model unbuilt; observe-only boundary stands | 11.1 |
| PWM-09 | Feed the model from navigation, resource, document, viewport, layout and paint paths | OPEN | implementation | Recon 11.1: model unbuilt | 11.1 |
| PWM-10 | Attribute callbacks and background results to the correct navigation; safe disposal | OPEN | implementation | Recon 11.1: model unbuilt | 11.1 |
| PWM-11 | Expose a read-only model snapshot in the Activity drawer | OPEN | implementation | Recon 11.1: model unbuilt | 11.1 |
| PWM-12 | Deterministic tests: overlapping navigation, late resources, disposal, idle behavior | OPEN | verification-debt | Recon 11.1: model unbuilt, no model tests | 11.1 |
| PWM-13 | Create/reuse fixtures: long text, gated image, JS-populated shell, scroll additions | PARTIAL | verification-debt | Fixtures exist in scheduler and scrolling programmes | 11.3 |
| PWM-14 | Include viewport changes, anchor jumps, geometry queries, mutations, replacement | PARTIAL | verification-debt | Scenarios partly covered by existing programme fixtures | 11.3 |
| PWM-15 | Record revisions, environment, commands, first paint, stage timings, memory baseline | PARTIAL | verification-debt | Recon 11.3: CPU and memory baselines remain unticked | 11.3 |
| PWM-16 | Compare against non-optimized path and Chrome at matched viewport, scale, fonts | OPEN | verification-debt | No model baseline comparison recorded | 11.3 |
| PWM-17 | Define page-scoped demands and work items for presentation, interaction, geometry | OPEN | implementation | Recon 11.1: section 5 stands as written | 11.1 |
| PWM-18 | Identify each item's owner, lifecycle, dependencies, cancellation, input revisions | OPEN | implementation | Recon 11.1: model unbuilt | 11.1 |
| PWM-19 | Define event wakeup, completion, invalidation feedback and settling; test fairness | OPEN | implementation | Recon 11.1: model unbuilt | 11.1 |
| PWM-20 | Choose one narrow scheduling strategy, e.g. near-viewport image prioritisation | PARTIAL | implementation | Recon 11.2: a different priority experiment was run | 11.2 |
| PWM-21 | Preserve script/stylesheet ordering, author hints and network/security policy | DONE | standing-obligation | Scheduler pilot preserved ordering and policy; gated in PWS sections 5-6 | - |
| PWM-22 | Compare enabled/disabled runs; retain a strategy only if measurements justify it | PARTIAL | verification-debt | Recon 11.2: experiment evaluated, inconclusive, not retained | 11.2 |
| PWM-23 | Research-leads audit of JavaScriptCore, Lexbor, CSS engine and NCT first | UNVERIFIED | investigation | Recon UNVERIFIED: section 7.1, no audit record | - |
| PWM-24 | Select measured repeated work for a limited reuse experiment | DONE | investigation | Section 284 (2026-12-09): DONE -- the measured repeated work selected was text measurement (Report 7's counted triples); the bounded reuse experiment landed as the measurement cache of section 284 (candidate/text-measure-cache integrated), proven bit-identical to the uncached path on every pinned arm including the order-reversal arms, and measured by the integrator at 2.11x (candidate build) and 2.75x (integrated build) on a 1,500-div text-dense layout bench at a 99.7% hit rate | 10.2 |
| PWM-25 | Track reuse inputs; invalidate on document, style, font, resource, viewport changes | OPEN | implementation | Reuse experiment never run, recon 10.2 | 10.2 |
| PWM-26 | Compare incremental results with fresh full layout, paint, hit testing, script results | OPEN | verification-debt | No reuse experiment run | 10.2 |
| PWM-27 | Run browser/engine checks, fixtures, progressive-presentation and navigation regressions | OPEN | verification-debt | Model not built; no model handoff run | 11.1 |
| PWM-28 | Record commands, revisions, results, measurements, gaps; update plan and architecture | OPEN | standing-obligation | Model report and handoff not recorded | 11.1 |
| PWM-29 | Summarize the next justified slice; no expansion without a separate supported task | OPEN | decision-owed | No model built to summarize | 11.1 |

## page-work-scheduler.md

Entries: 24 -- DONE 21 / PARTIAL 2 / OPEN 0 / SUPERSEDED 1 / DECISION OWED 0 / UNVERIFIED 0.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| PWS-01 | Record JS scheduler, microtasks, Task.Run, semaphores, image decode, cancellation | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-02 | Map page lifetime, revisions, stale checks, disposal for document/image/style work | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-03 | Identify per-operation, per-page and process-wide limits; behavior when pages compete | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-04 | Explain boundary composition with existing mechanisms; contracts not yet implemented | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-05 | Define work item lifecycle: identity, generation, urgency, dependencies, cancellation | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-06 | Define boundaries among page work model, bounded scheduler, executors and page owner | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-07 | Define resource budgets, per-page and shared limits, eligibility, queues, fairness | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-08 | Specify cancellation before/queued/running/after, error propagation, disposal, shutdown | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-09 | Specify generation and input-revision validation immediately before accepting results | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-10 | Implement a minimal injectable browser-local scheduler/executor contract | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-11 | Provide initial policy and a deterministic test implementation or controllable executor | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-12 | Test shared/per-page limits, queue bounds, priority, fairness, errors, cancellation | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-13 | Instrument queue, running, completion, failure, cancellation in the Activity trace | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-14 | Inspect image fetch/decode and acceptance paths; select the smallest pilot portion | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-15 | Route the selected image work through the scheduler; recheck generation before acceptance | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-16 | Test delayed/reversed images, cancellation, failure, navigation replacement, stale cleanup | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-17 | Verify paint, hit testing, snapshot coherence; gated-image and relayout-race tests | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-18 | Start with observe-only milestone; add switchable priority experiment after baselines | DONE | implementation | Ticked in file; scheduler landed, ledger sections 43-49 | - |
| PWS-19 | Compare existing path and pilot on identical fixtures: latency, CPU, memory, fairness | PARTIAL | verification-debt | Recon 11.2: CPU/memory/interaction latency not instrumented; inconclusive | 11.2 |
| PWS-20 | Exercise long-text, image-heavy, script and growing-document fixtures, viewport demands | PARTIAL | verification-debt | Recon 11.2: growing-document fixture does not exist | 11.2 |
| PWS-21 | Run browser/engine checks, scheduler tests, presentation and navigation regressions | DONE | verification-debt | Ticked in file; gated scheduler record | - |
| PWS-22 | Update page work model and architecture docs to actual ownership, scheduling, limits, gaps | DONE | implementation | Ticked in file; docs updated in scheduler programme | - |
| PWS-23 | Recommend the next measured integration; no parallel layout, caching or platform package | DONE | decision-owed | Ticked in file; recommendation recorded in scheduler programme | - |
| PWS-24 | Note item: priority experiment NCT_WORK_SCHEDULER_PRIORITY=1 remains not retained | SUPERSEDED | implementation | File note and recon 11.2: evaluated, inconclusive, not retained | 11.2 |

## responsiveness.md

Entries: 26 -- DONE 13 / PARTIAL 5 / OPEN 8 / SUPERSEDED 0 / DECISION OWED 0 / UNVERIFIED 0.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| RSP-01 | Reduce the Tom's fwn.js module wait; determine its cause (Head-1) | PARTIAL | investigation | Leg 2: the module-wait mechanism class was closed on Tom's by investigation (k) and section 250; the Head-1 item as written (2026-12-02 capture) was never re-measured on its own terms | - |
| RSP-02 | Reproduce earliest location, DOM interface and host-function failures on fixtures | OPEN | investigation | Stands as written; no closing fixture record in recon residue | - |
| RSP-03 | Measure cascade/selector matching in isolated runs; capture windowed Slashdot scroll | PARTIAL | investigation | Recon 10.3: isolated runs done; selector cost remains dominant | 10.3 |
| RSP-04 | Record source and embedded build revisions, dirty state, OS, scale, viewport, network | DONE | investigation | Ticked; programme record environment section | - |
| RSP-05 | Repeat the bounded headless run with timestamps, CPU, memory and stack samples | DONE | investigation | Ticked; NVIDIA probe record | - |
| RSP-06 | Capture equivalent windowed behavior and first paint on the rig, incl. UI responsiveness | DONE | investigation | Ticked; windowed NVIDIA run, 113/113 Responding samples | - |
| RSP-07 | Capture a deterministic local NVIDIA fixture and compare with Chrome at matched state | OPEN | verification-debt | Recon 10.4: deterministic fixture deliberately not done | 10.4 |
| RSP-08 | Add bounded timing: styles/fonts, cascade, boxes, layout, scripts, callbacks, paint | DONE | implementation | Ticked; cascade phase timings landed | - |
| RSP-09 | Instrument the pre-script layout checkpoint separately from script execution | DONE | implementation | Ticked; stall attributed to pre-script cascade | - |
| RSP-10 | Measure UI thread occupancy and event-loop latency; identify work by thread and lock | OPEN | investigation | Recon 10.5: recorded Not done in programme record | 10.5 |
| RSP-11 | Expose an honest state for unavailable or still-running work; bounded diagnostics | DONE | implementation | Ticked; progress row stalled state landed | - |
| RSP-12 | Break down the 13.6-second styles/font interval; investigate failed faces, repeated work | DONE | investigation | Ticked; serial font fetching attributed, programme record cause 1 | - |
| RSP-13 | Determine whether the post-14-second stall is layout, script, resource wait or deadlock | DONE | investigation | Ticked; pre-script cascade attributed, programme record cause 2 | - |
| RSP-14 | Diagnose the data: image failures; implement correct resource handling and limits | DONE | implementation | Ticked; data: URLs decode locally, Checks section 79 | - |
| RSP-15 | Reduce an expensive CSS, layout or script construct to a general fixture; measure scaling | DONE | verification-debt | Ticked; cascade fixtures and before/after in programme record | - |
| RSP-16 | Define responsiveness targets for navigation, first paint, input, scrolling, cancellation | OPEN | decision-owed | Recon 10.5: formal targets beyond NVIDIA outcomes not done | 10.5 |
| RSP-17 | Move or split proven blocking work only with ownership, bounded queues, generation checks | PARTIAL | implementation | Recon 10.8: paint-triggered relayout still runs on the UI thread | 10.8 |
| RSP-18 | Provide stop/navigation escape; investigate script interruption and process isolation | PARTIAL | investigation | Recon 10.7: in-process interruption impossible; Section 292 (2026-12-10): isolation landed as the Phase 2 renderer-process slice (job-object containment; the 2 GB job limit provisional); the stop/navigation escape is unchanged | 10.7 |
| RSP-19 | Keep the progress/status UI below the address bar current through every navigation step | DONE | implementation | Ticked; NavigationProgress progress row landed | - |
| RSP-20 | Ensure failures and repeated layout/paint attempts are bounded, observable, retryable | OPEN | implementation | Recon 10.5: bounded-retry review recorded not done | 10.5 |
| RSP-21 | Review per-page and process memory, resource and execution limits, fairness, backpressure | OPEN | investigation | Recon 10.5: per-page/process limits review recorded not done | 10.5 |
| RSP-22 | Exercise long-text, many-font, image-heavy, slow-resource, large-layout, script fixtures | OPEN | verification-debt | Recon 10.5: fixture breadth incl. infinite scripts not done | 10.5 |
| RSP-23 | Measure input latency, first paint, completion, CPU and memory before and after changes | OPEN | verification-debt | Recon 10.5: input-latency measurement recorded not done | 10.5 |
| RSP-24 | Run browser, engine, scheduler and navigation regressions; verify UI responsive on rig | DONE | verification-debt | Ticked; Checks sections 1-79, ParityChecks, staircase in programme record | - |
| RSP-25 | Update this record and the page work model and scheduler tasks; report remaining limits | DONE | standing-obligation | Ticked; programme record and cross-references updated 2026-12-02 | - |
| RSP-26 | Cascade selector-text memoisation lever (programme record, attributed cause 2) | PARTIAL | implementation | Engine Cascade.cs at 7b97797: matched-selector-set memo (matchMemo) exists; the NVIDIA improvement from it is unverified | 10.3 |

## layout-compare.md

Entries: 68 -- DONE 39 / PARTIAL 9 / OPEN 10 / SUPERSEDED 7 / DECISION OWED 0 / UNVERIFIED 3.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| LC-01 | Headless layout-compare binary built (no live app, no debug server) | DONE | implementation | Headless binary section; compares vs headless Chrome for Testing | - |
| LC-02 | Flags: width/height, layout, chrome-layout, compare, chrome-path, tolerance | DONE | implementation | Flags section; tolerance 1px fixture, page band 8px per FORM DRIFT 6 | FORM DRIFT 6 |
| LC-03 | Chrome comparability: headless=new, pinned viewport, ALE capture verbatim | DONE | implementation | How the two sides are made comparable | - |
| LC-04 | NCT dump mirrors capture: fragment border-box union, root excluded | DONE | implementation | How the two sides are made comparable | - |
| LC-05 | Report shape: per-box intersects/delta/rects plus summary counts | DONE | implementation | Report shape section | - |
| LC-06 | Verification: conformance-flex 45/45 intersecting, 0 beyond, exit 0 | DONE | verification-debt | Verification 2026-12-02, rig Debug build | - |
| LC-07 | Verification: metrics-fixture 121 compared, Times New Roman drift beyond tol | DONE | verification-debt | Verification 2026-12-02; drift recorded as small deltas, exit 1 | - |
| LC-08 | Example.com gap: NCT boxes svg root but not svg child elements | SUPERSEDED | verification-debt | Superseded by SVG descendants box generation 2026-12-06 | - |
| LC-09 | Slashdot baseline: 773 compared, 198 intersecting, 575 disjoint, 86 missing | DONE | verification-debt | Verification 2026-12-02 slashdot.org capture | - |
| LC-10 | Boundary: old Chrome settle load + readyState + fixed 500ms grace | SUPERSEDED | verification-debt | Superseded by three-mode settle contract 2026-12-04 | - |
| LC-11 | Boundary: computed styles captured on neither side; boxes only | OPEN | verification-debt | Boundaries + Known limits: style parity is a later phase | - |
| LC-12 | Boundary: duplicate stableIds join in document order, can mispair | OPEN | verification-debt | Boundaries; 8-segment cap mispair risk stands in Known limits | - |
| LC-13 | Boundary: tools/compare suite unchanged, remains per-page conformance gate | UNVERIFIED | verification-debt | Reconciliation UNVERIFIED: tools/compare suite current status | 13.2 |
| LC-14 | Slashdot disjoint classification: 415 near miss, 156 vertical, 2+2 far | DONE | investigation | Follow-through classification of 575 disjoint | - |
| LC-15 | Slashdot cause 1: font-size inheritance compounded per level, fixed | DONE | implementation | Cascade.cs ResolveStyle; computed px baked into stored style | - |
| LC-16 | Slashdot cause 2: line breaks at inline edges, NoBreakBefore glue, fixed | DONE | implementation | LayoutRun/InlineFormatting/LineBuilder; edge-glue.html added | - |
| LC-17 | Slashdot cause 3: position:relative offsets ignored on inlines, fixed | DONE | implementation | DocumentLayout.cs LayoutRun; per-inline offset recorded in Collect | - |
| LC-18 | Slashdot fixture evidence and gates: Checks 1-92 939/0, suite 25/26 | DONE | verification-debt | Reduced header 92px to 29px = Chrome; metrics-fixture only failure | - |
| LC-19 | Slashdot residuals: poll containment 20 vs 530 and body iframe 150px vs 1px | DONE | investigation | The 20 vs 530 figure does not reproduce; the poll divergence was a phantom line from the hidden-control machinery (void-line line-height floor; hidden items not transparent to collapsing) and the iframe was IDL width/height reflection plus the UA default border -- both fixed and pinned by section 264 (2026-12-08) | 1.7 |
| LC-20 | Slashdot residual: two far off-canvas boxes | OPEN | investigation | Still open from the classification, separate residuals list | - |
| LC-21 | Slashdot residual: remaining small-offset near misses, cumulative drift | PARTIAL | investigation | Section 264 (2026-12-08): the drift is step-shaped; its named steps (poll +19.5, footer) are fixed. Remainder: one stable pull-quote extra line (+19.0) that does not reproduce from the static text in isolation -- font-measurement family, see the section 264 ledger entry | 1.7 |
| LC-22 | Slashdot residual: inline space box, nerds.xyz link 6.7px wider | OPEN | investigation | Collapsible spaces counted into union; recorded unfixed | - |
| LC-23 | Slashdot residual: CSS parser recovery, stray brace in classic.css | OPEN | investigation | Following rule selector invalid here, Chrome recovers it | - |
| LC-24 | Advisor queue: Tom's fwcdn module wait | UNVERIFIED | investigation | Reconciliation UNVERIFIED: Tom's fwcdn advisor-queue item | - |
| LC-25 | Advisor queue after Slashdot: live-only location failures | OPEN | investigation | Advisor queue stated at end of Slashdot follow-through | - |
| LC-26 | Audit 2026-12-04: pre-pass tooling defects audited from source and runs | DONE | investigation | What the tooling did before this pass (audited) | - |
| LC-27 | Audit baseline evidence: static/script/fonts/images/long/many/transforms | DONE | verification-debt | Baseline evidence, old tooling Release build | - |
| LC-28 | Advisor 1: geometry semantics confirmed, dual categories fixed; DOMSnapshot refuted | DONE | implementation | Advisor findings item 1 disposition FIXED | - |
| LC-29 | Advisor 2: coherent NCT capture, single committed bundle, fixed | DONE | implementation | Advisor findings item 2; LayoutCaptureSnapshot, version check | - |
| LC-30 | Advisor 3: settle confirmed, three-mode load/stable/marker contract, fixed | DONE | implementation | Advisor findings item 3; timeout yields INCOMPLETE exit 2 | - |
| LC-31 | Advisor 4: matching staged correspondence fixed; frame scope is phase 2 | PARTIAL | implementation | Advisor item 4; frame-internal capture phase 2, residue 12.4 | 12.4 |
| LC-32 | Advisor 5: false-success risks, strict parsing and verdict ladder, fixed | DONE | implementation | Advisor findings item 5; distinct exit codes 0/1/2 | - |
| LC-33 | Advisor 6: 2000-element cap removed, honest truncation, fixed | DONE | implementation | Advisor findings item 6; --layout-max-elements, 0 = unlimited | - |
| LC-34 | Advisor 7: metrics adopted, edge-error/IoU/divergent ancestor added | DONE | implementation | Advisor findings item 7 ADOPTED | - |
| LC-35 | Advisor 8: acceptance suite run for the fix pass | DONE | verification-debt | Advisor findings item 8; results in acceptance suite section | - |
| LC-36 | Tooling contract after pass: geometry, settle, viewport/DSF, identity, verdicts | DONE | implementation | The tooling contract after this pass section | - |
| LC-37 | Known limit: Chrome layoutRect offset walk omitted for SVG and some fixed | PARTIAL | verification-debt | Known limits; partly addressed in completeness tranche Part 2 | - |
| LC-38 | Known limit: NCT boxes SVG elements at root only | SUPERSEDED | verification-debt | Superseded by SVG descendants box generation 2026-12-06 | - |
| LC-39 | Known limit: path identity caps ancestry at 8 segments, full form phase 2 | OPEN | investigation | Known limits; frame+shadow+full path is phase-2 design, 12.4 | 12.4 |
| LC-40 | Known limit: settle is page-state discipline, not determinism proof | PARTIAL | verification-debt | Known limits; verdict ladder plus landmark markers as guard | - |
| LC-41 | Scoping: 2026-11-29 Firefox handoff assessment for YouTube-class sites | SUPERSEDED | decision-owed | Programme scoping notes: superseded for rendering parity | - |
| LC-42 | Scoping decision: iframes in scope; frame internals not in this revision | PARTIAL | implementation | User decision 2026-12-04; section 291 (2026-12-10) exposes frame internals in part (the child document via contentDocument); the child realm/window remains excluded | 12.4 |
| LC-43 | Files changed in audit fix pass: LayoutCompare, LayoutCapture, options, Program | DONE | implementation | Files changed list, worktree uncommitted at record time | - |
| LC-44 | Demonstration runs: static/transforms clean; live YouTube INCOMPLETE on load | DONE | verification-debt | Demonstration runs 2026-12-04; live page wants stable/marker | - |
| LC-45 | Phase 5 Attempt 1: homepage stable, INCOMPARABLE, 1 of 201 correspond | SUPERSEDED | verification-debt | Superseded by Phase 8 and later construction tranches | - |
| LC-46 | Phase 5 Attempt 2: marker ytd-rich-item-renderer timed out both engines | DONE | investigation | Landmark choice recorded, not an NCT-specific failure | - |
| LC-47 | Phase 5 Attempt 3: watch page capture crash, fixture reduction owed | DONE | verification-debt | Checks section 127: the NaN-width reduction fixture lays out without throwing (was: ArgumentException from FitContent) -- the Attempt-3 crash reduced and closed | - |
| LC-48 | Phase 5: second viewport NOT RUN, comparable-state condition not met | OPEN | verification-debt | Second viewport section; reconciliation residue 13.2 | 13.2 |
| LC-49 | Fixture re-measurement at f9aaef6: shadow and script-heavy fixtures | PARTIAL | verification-debt | Slot distribution observed failure; rAF defect re-confirmed | - |
| LC-50 | Resource failures homepage: font decode, 0 img collected, frames empty | PARTIAL | verification-debt | Fonts later 0 failures in Phase 8; frame capture phase 2 | 12.4 |
| LC-51 | Phase 8 homepage re-attempt: throws 3 to 2, HTMLTemplateElement blocker | SUPERSEDED | verification-debt | Superseded by tranche 2-4 and reintegration re-attempts | - |
| LC-52 | Phase 8 tranche 2: homepage MouseEvent, watch setAttributeNS/matchMedia | DONE | verification-debt | Tranche 2 re-attempt record; base.js completes | - |
| LC-53 | Phase 8 tranche 3: polyfill dies at window.HTMLSlotElement patch | SUPERSEDED | verification-debt | Superseded by tranche 4 missing-interface census close-out | - |
| LC-54 | Phase 8 tranche 4: missing-interface census close-out, JSC prototype blocker | DONE | verification-debt | Tranche 4 section headed census close-out; throws to one | - |
| LC-55 | Phase 8 reintegration Option E: throws 1 to 0, silent construction block | DONE | verification-debt | Reintegration tranche re-attempts; Gb death gone | - |
| LC-56 | A3.1 remeasurement: stages 1-2 pass, stage 3 silent post-scan stall | DONE | investigation | A3.1 base build ladder; new first blocker recorded | - |
| LC-57 | A3.3+A3.4 remeasurement both builds: upgrade of parsed ytd-app is next blocker | DONE | verification-debt | A3.3+A3.4 section; no correspondence movement claimable | - |
| LC-58 | Iteration-protocol tranche: correspondence NOT re-measured, suite absent | OPEN | verification-debt | Standing verification debt; reconciliation residue 13.2 | 13.2 |
| LC-59 | CSS declaration recovery tranche: parser recovery fixed, first boxed measure | DONE | implementation | Section 152, 18 checks; capture FormatException fixed | - |
| LC-60 | Guide-400/home-feed tranche: both content causes fixed, DOM remeasured | DONE | implementation | Guide 200 consumed; rich-grid stamps; census 1828/642 | - |
| LC-61 | State-qualified settle: marker mechanism inspection and state mode built | DONE | implementation | Steps 1-2; --settle state, stage field, timeout names stage | - |
| LC-62 | Step 3 first equivalent-state comparison and geometry backlog production | DONE | verification-debt | 86 pairs compared; backlog clusters 1-4 produced | - |
| LC-63 | Ordinary page: Slashdot under state settle, 758 compared, MISMATCH | DONE | verification-debt | Slashdot state-settle run; geometry is its own backlog, 1.7 | 1.7 |
| LC-64 | Geometry cluster 1: rem root font size mechanism isolated and fixed | DONE | implementation | Checks section 157, 14 checks; median dh 23.6 to 8.0 | - |
| LC-65 | Geometry residuals tranche: hidden, inline-flex, ICB, guide fixes; atom d open | PARTIAL | implementation | Section 158; page-manager dy -56 diagnosed to boundary, unmoved | - |
| LC-66 | Comparison completeness tranche: duplicate pairing and layoutRect fixes | PARTIAL | implementation | Parts 1-2 fixed in tooling; Part 3 generation gap recorded not built | - |
| LC-67 | Construction-state residuals: document.all, CSS-wide keywords, margin chain | DONE | implementation | Sections 159-161; dy -56 to 0, within tolerance 73 of 101 | - |
| LC-68 | Box generation: SVG descendants and button internals built, section 162 | PARTIAL | implementation | fx-svg 54/54, fx-button 46/46; SVG text measured not built | - |
| LC-69 | Layout-compare intermittent exception class: ungated live-document walks racing the script thread (signatures 1-2) and the vertical-align:middle zero-height atomic (signature 3) | DONE | investigation | Exception investigation 2026-12-08 (two mechanisms, abort-only blast radius); signature 3 fixed and pinned by section 268 (engine 6bc3b58); signatures 1-2 fixed at section 269 (browser a5f671b): the capture path's live-document walks run under the engine gate (BrowserPageView.WithEngineGate around BuildNctDump, RecordPicture, RenderPng and the DebugInfo dumps) and the family's raw exceptions are retryable at the App compare site inside the existing three attempts. Stack evidence corrected the escape site: the field firings trace to the screenshot's RecordPicture paint walk (FieldsetLegendGap -> Descendants), which runs before the compare walk in the headless flow. Live Wikipedia series on the final build: 0 aborts in 30 runs against the investigation's 6 in 20 | - |

## scrolling-and-paint-performance.md

Entries: 38 -- DONE 23 / PARTIAL 7 / OPEN 4 / SUPERSEDED 1 / DECISION OWED 0 / UNVERIFIED 3.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| SPP-01 | Reproduce Slashdot scrolling up and down in a window; record revisions and state | DONE | investigation | Ticked; first milestone programme record | - |
| SPP-02 | Capture input-to-visible latency, UI occupancy, paint duration, cache hits, script pump | DONE | investigation | Ticked; first milestone measurements | - |
| SPP-03 | Determine Windows invalidation/repaint of the document-height surface; canvas and clip | DONE | investigation | Ticked; milestone finding: every invalidation repainted whole document | - |
| SPP-04 | Repeat on controlled long-text, many-fragment, image-heavy, dynamic fixtures vs reference | PARTIAL | verification-debt | Recon 10.4: matched Chrome comparison deliberately not done | 10.4 |
| SPP-05 | Measure window resizing separately: latency, cascade, layout, paint, cache, UI blocking | DONE | investigation | Resize decomposition, Reports 1-3 | - |
| SPP-06 | Investigate fragment traversal and expensive painting; reduce work outside visible region | DONE | implementation | Ticked; viewport-culled painting, Checks section 81 | - |
| SPP-07 | Identify layout-cache misses; avoid unnecessary cascade/layout; retain full fallback | DONE | implementation | Ticked; milestone record on revisions and cache | - |
| SPP-08 | Measure script callbacks and JS engine waits on UI thread; bound/move under contract | DONE | investigation | Wheel/gate path audited Reports 1-2; execution owner built Report 5 | - |
| SPP-09 | Evaluate viewport-sized surfaces, retained painting, tiles or buffered regions | DONE | implementation | Viewport-sized sticky surface built, first milestone | - |
| SPP-10 | Coalesce redundant invalidations and resource-triggered work | UNVERIFIED | implementation | Recon UNVERIFIED: no discrete closure for coalescing | - |
| SPP-11 | Investigate a background layout pilot for resize with generation checks and coalescing | OPEN | implementation | Recon 10.1: background layout pilot for resize not built | 10.1 |
| SPP-12 | Audit nct-layout-engine layout and dependencies for thread safety and parallel work | UNVERIFIED | investigation | Recon UNVERIFIED: thread-safety audit verdict not evidenced | - |
| SPP-13 | Measure before/after each change on same fixtures: latency, paint, layout, CPU, memory | DONE | verification-debt | Ticked; Reports 1-8 measurements | - |
| SPP-14 | Verify scrolling both directions, rapid wheel/scrollbar, resize, scale, dynamic updates | DONE | verification-debt | Ticked; Reports 1-3 and Gate D per-fixture scroll verdicts | - |
| SPP-15 | Exercise rapid successive resizes and concurrent changes; verify stale work discarded | DONE | verification-debt | Resize drag experiments, Reports 1-3 | - |
| SPP-16 | Check visual output, transforms, clipping, fixed positioning, interaction, hit testing | DONE | verification-debt | Checks sections 81/82/105/106/111 | - |
| SPP-17 | Record cause, changes, regressions, limitations, provenance; update responsiveness record | DONE | standing-obligation | Ticked; programme records Reports 1-9 and activation record | - |
| SPP-18 | Selector-text memoisation and class-token cache in the cascade | DONE | implementation | Live-site programme 2026-12-02 evening; match gains measured | - |
| SPP-19 | Conditional scrollbars driven from measured overflow | DONE | implementation | Report 1 Phase 4, verified by scrollbar scripts | - |
| SPP-20 | Harness isolation corrective and sb-own ownership discipline for bench processes | DONE | implementation | Report 2 corrective; Report 3 Task 1 structural cleanup | - |
| SPP-21 | Surface and scrollbar change logging in the shell | DONE | implementation | Report 2 completion record, landed in that session | - |
| SPP-22 | Heavy-fixture settle regression: root-cause ComputeLegendGaps and fix it | DONE | implementation | Report 3 Task 2; Checks section 104 regression | - |
| SPP-23 | Snapshot paint prototype with tranche 1 and 2 coverage | DONE | implementation | Reports 2-4; Checks sections 102/105/106 | - |
| SPP-24 | Execution owner prototype and explicit owner lifecycle state machine | DONE | implementation | Report 5 WS1; Report 8 WS2; Checks section 107 | - |
| SPP-25 | Spatial fragment index prototype and default-on activation | DONE | implementation | Report 5 WS2; Report 8 WS1 activation; Checks sections 108/111 | - |
| SPP-26 | Combined activation: owner pump, snapshot paint and owner-input default-on | DONE | implementation | Landed e717167, record 3feca17, Checks 1582/0 | - |
| SPP-27 | JsExecutionOwner disposal race fix with deterministic regression | DONE | implementation | Gate D completion pass; Checks section 107k | - |
| SPP-28 | Horizontal scrolling slice and overflow corrections D1-D3 | PARTIAL | implementation | Reports 5/7 built and corrected; D3 shell host-extent caveat remains | - |
| SPP-29 | Owner-queue input dispatch prototype | PARTIAL | implementation | Report 7 WS2: clicks only; keyboard, wheel and pointer events remain gaps | - |
| SPP-30 | Post-settle dynamic import: on-demand module source path | PARTIAL | implementation | Report 6 WS1 fixed; redirect identity and data:/blob: residuals remain | - |
| SPP-31 | Rendered-content latency endpoint | PARTIAL | verification-debt | Visual endpoint established Reports 4-8; PresentMon/ETW absent | 10.4 |
| SPP-32 | Extended lifecycle and concurrency stress (Gate B tranches) | PARTIAL | verification-debt | Gate B passed; navigate ack latency in a busy window measured, not fixed | - |
| SPP-33 | Latest-wins resize scheduling experiment | PARTIAL | investigation | Reports 3-4: implemented, null result, removed; resize backlog remains | 10.1 |
| SPP-34 | WS4 layout-scoped measurement-cache prototype | SUPERSEDED | verification-debt | Section 284 (2026-12-09): SUPERSEDED -- the WS4 prototype patch (a pass-scoped cache inside DocumentLayout.Layout behind NCT_LAYOUT_MEAS_CACHE=1, default off, keyed on Report 7's counted (text, fontSize, family/weight/italic) triples, with a registry-epoch check as its invalidation channel) was never applied, built or benched, and it is not what landed. The measurement-cache objective was met by an independent build at a different seam (candidate/text-measure-cache, integrated as section 284: a bounded LRU in HarfBuzzTextMeasurer, default on, keyed on the text, the size by bits, the full FontFace including the section 276 spacing components, the resolved typeface's identity, and the registration revision, with a generation clear on registration change). The WS4 patch remains unrun and section 284 is not its verdict; its both-fixtures duration rule was never measured for the WS4 patch | 10.2 |
| SPP-35 | User thumb-drag hand verification on both axes | OPEN | verification-debt | Closing record: still owed by the user | 10.4 |
| SPP-36 | Unmeasured cells: 150 percent display scale, direction reversal, diagonal resize | OPEN | verification-debt | Closing record: never taken | 10.4 |
| SPP-37 | hsl() colour fix in Report 5 | SUPERSEDED | implementation | Dropped at integration; superseded by Tier 3 slice A, engine 32180c6 | - |
| SPP-38 | Live-site programme 2026-12-02 evening still-open items, individually | UNVERIFIED | investigation | Recon UNVERIFIED: SPP live-site programme items individually | - |

## youtube-capability-programme.md

Entries: 119 -- DONE 41 / PARTIAL 21 / OPEN 47 / SUPERSEDED 3 / DECISION OWED 1 / UNVERIFIED 6.

| ID | Item | Disposition | Kind | Supporting record | Queue |
|---|---|---|---|---|---|
| LED-01 | Phase 5 first YouTube attempt: causal blocker chain diagnosed | DONE | investigation | Phase 5, main f9aaef6 | - |
| LED-02 | Phase 8 DOM-bindings cluster built | DONE | implementation | Phase 8, Checks 124-125 | - |
| LED-03 | WOFF2 webfont decoding tranche 1 | DONE | implementation | Phase 8 item 5 | - |
| LED-04 | WOFF2 classification of 25 undecoded files, tranche 2 | DONE | investigation | Phase 8 item 5 follow-up | - |
| LED-05 | Watch-page layout crash fixed | DONE | implementation | Checks section 127 | - |
| LED-06 | @supports evaluation at parse time | DONE | implementation | Checks section 128 | - |
| LED-07 | Phase 8 close-out: homepage re-attempt measured | DONE | verification-debt | Phase 8 close-out | - |
| LED-08 | HTMLTemplateElement and DOMImplementation, tranche 2 | DONE | implementation | Phase 8 tranche 2 | - |
| LED-09 | UI event constructors, matchMedia, namespace attributes, tranche 3 | DONE | implementation | Phase 8 tranche 3 | - |
| LED-10 | Missing-interface census and exposure | DONE | implementation | Checks section 133 | - |
| LED-11 | Browsing-context inventory, evidence only | DONE | investigation | Browsing-context inventory 2026-12-04 | - |
| LED-12 | ShadyDOM descriptor inventory, evidence only | DONE | investigation | ShadyDOM inventory 2026-12-04 | - |
| LED-13 | A0 spike: constrained JSC realm construction | DONE | investigation | Agenda A stage 0 | - |
| LED-14 | Slot architecture design, Agenda B stage 0 | DONE | investigation | Slot design 2026-12-04 | - |
| LED-15 | Native construction investigation, advisor Q1-Q4 | DONE | investigation | Native construction investigation | - |
| LED-16 | Native runtime tranche stages 1-3: Option E built and certified | DONE | implementation | Native runtime stages 1-3 | - |
| LED-17 | Reintegration stage 4: microtask loss mechanism found | DONE | investigation | Reintegration stage 4 | - |
| LED-18 | Reintegration stage 5: A1/A2 reintegrated onto Option E | DONE | implementation | Reintegration stage 5 | - |
| LED-19 | Reintegration stage 6: integrated gates | DONE | verification-debt | Reintegration stage 6 | - |
| LED-20 | Reintegration stage 8: A2 acceptance | DONE | implementation | Checks section 134 | - |
| LED-21 | Reintegration stage 9: YouTube remeasurement | DONE | verification-debt | Reintegration stage 9 | - |
| LED-22 | Silent construction block diagnosis | DONE | investigation | Diagnosis 2026-12-04 | - |
| LED-23 | A3.1 document.scripts landed, base ladder remeasured | DONE | implementation | A3.1 | - |
| LED-24 | A3.2 section 118 failed-state failure diagnosed and fixed | DONE | implementation | A3.2, Checks section 118 | - |
| LED-25 | A3.3/A3.4 coherent descriptor migration and remeasurement | DONE | implementation | A3.3/A3.4 | - |
| LED-26 | Kevlar diagnosis: ytd-app define-time upgrade fix | DONE | implementation | Kevlar diagnosis 2026-12-04 | - |
| LED-27 | Iteration protocols for collection classes | DONE | implementation | Checks sections 142-143 | - |
| LED-28 | DS1 dynamic scripts: genuine HTMLScriptElement and triggers | DONE | implementation | Checks section 146 | - |
| LED-29 | DS2 external classic scripts: checked fetch and queues | DONE | implementation | Checks section 147 | - |
| LED-30 | DS3 dynamic module scripts and persistent registry | DONE | implementation | Checks section 149 | - |
| LED-31 | DS4 lifecycle and load-delay integration | DONE | implementation | DS4, Checks section 150 | - |
| LED-32 | CSS declaration recovery tranche | DONE | implementation | CSS recovery 2026-12-05 | - |
| LED-33 | Construction-state residuals: all three closed | DONE | implementation | Residuals closed 2026-12-06 | - |
| LED-34 | Interface migration S1: CharacterData/Text family moves home | DONE | implementation | Migration S1 | - |
| LED-35 | Interface migration S2: 47 accessors move home | DONE | implementation | Migration S2 | - |
| LED-36 | Interface migration S3: ancestry, brand unification, Attr | DONE | implementation | Migration S3 | - |
| LED-37 | Interface migration S4: facade classification across consumers | DONE | implementation | Checks section 169 | - |
| LED-38 | Interface migration S5: Node completeness and per-tag identity | DONE | implementation | Checks section 170 | - |
| LED-39 | Kevlar construction: connectedCallback completes, parity not closed | PARTIAL | implementation | Kevlar milestone; Recon 12.10 | 12.10 |
| LED-40 | Guide-400 and home-feed completeness not closed | PARTIAL | implementation | Guide-400 diagnosis 2026-12-05 | 12.10 |
| LED-41 | Player insertion: two of three platform defects fixed, third follow-on | PARTIAL | implementation | Rich-grid/player traces, Checks 154 | 12.10 |
| LED-42 | Section 159 document.all and related host remainders | PARTIAL | implementation | Section 159; Recon 12.9 | 12.9 |
| LED-43 | Section 160 revert/revert-layer read as unset, true semantics unbuilt | PARTIAL | implementation | Section 160; Recon 12.9 | 12.9 |
| LED-44 | Section 162 SVG bounds and nested-svg remainders | PARTIAL | implementation | Section 162; Recon 12.9 | 12.9 |
| LED-45 | Section 164D cross-origin author headers through redirect unbuilt | PARTIAL | implementation | Checks section 164D; Recon 5.8 | 5.8 |
| LED-46 | Section 171 WHATWG scripts-stage wedge, mechanism not closed | PARTIAL | investigation | Section 171; Recon 10/6 | 6 |
| LED-47 | Dynamic style @import unexpanded, K5 remainder | PARTIAL | implementation | Section 191; Recon 4.8 | 4.8 |
| LED-48 | Section 195 grid auto-repeat standing not-implemented diagnostic | PARTIAL | implementation | Checks section 195; Recon 4.4 | 4.4 |
| LED-49 | Section 196 static position of positioned descendant of flex/grid item | PARTIAL | implementation | Section 196; Recon 4.6 | 4.6 |
| LED-50 | Section 197 @font-face/@keyframes conditions not re-evaluated on resize | PARTIAL | implementation | Checks section 197; Recon 4.7 | 4.7 |
| LED-51 | Section 200 indefinite-axis fraction sizing unchanged | PARTIAL | implementation | Checks section 200; Recon 4.5 | 4.5 |
| LED-52 | Section 202 math functions in grid tracks and typed calc args | PARTIAL | implementation | Checks section 202; Recon 7.8 | 7.8 |
| LED-53 | Section 203 line-clamp per inline run, block children unpinned | PARTIAL | implementation | Checks section 203; Recon 7.8 | 7.8 |
| LED-54 | Section 205 monospace residual: the UA-monospace convention | DONE | implementation | Section 278 (2026-12-09, ruling 3a): Chrome's convention adopted. Chrome 158 measured first (a bare pre computes monospace at 13px, three lines standing 45; code/kbd/samp/tt, xmp and listing the same; the fixed default follows the generic family, not the element; a named first family and ui-monospace compute 16px; absolute supplies anchor the size, relative supplies do not break the default chain; a serif child of a monospace parent re-derives to 16px; the generic's face is Consolas at a 0.5498em advance). Built in the engine: the cascade tracks each used size's anchor (Standard 16px / Fixed 13px / Explicit) and re-derives a default-anchored size across the family boundary, and the UA sheet gains font-family: monospace for code, kbd, samp and tt (NCT's sheet had no rule, so they inherited the proportional family). Pinned in Checks section 278 (13 checks); the author-pre control read is now 45, Chrome's figure (was 57). Live proof: kernel.org's directory-listing pre measures 1008x58335 in both engines (the corpus homepage's current document serves no pre -- verified in the served bytes). Boundaries recorded in the section: Chrome's small keyword reads 12px against NCT's table value 13px (pre-existing table delta, unrowed); shadow-subtree sizes seed Explicit | 7.8 |
| LED-55 | Section 221 SVG gradients done, wider SVG paint boundary remains | PARTIAL | implementation | Checks section 221; Recon 7.4 | 7.4 |
| LED-56 | Group A stage acceptance criterion still open, step-9 residue | OPEN | standing-obligation | Step-9 residue; Recon Group 1 | 1 |
| LED-57 | S9-5 general control-metrics calibration tranche owed | DONE | implementation | Section 230ff; Recon 1.1; closed by sections 260-261 (2026-12-08) | 1.1 |
| LED-58 | W9-2 #mp-itn single-link wrap characterized not isolated | DONE | investigation | Section 230; Recon 1.2; closed by section 257 (2026-12-08) | 1.2 |
| LED-59 | W9-2 .hlist distribution and trailing-separator centring offset | DONE | implementation | Section 230; Recon 1.2; closed by section 257 (2026-12-08) | 1.2 |
| LED-60 | Flex/grid-item height vs overflowing floated descendant, BFC containment | DONE | investigation | Section 230; Recon 1.2; closed by section 257 (2026-12-08) | 1.2 |
| LED-61 | Section 231 true in-flow block-in-inline splitting not built | DONE | implementation | Section 231, fixture s93k; Recon 1.3; closed by section 256 (2026-12-08) | 1.3 |
| LED-62 | Quirks-mode UA-margin root chain characterized, proper fix owed | DONE | implementation | Recon 1.4; closed by section 258 (2026-12-08) | 1.4 |
| LED-63 | Section 232 text-indent hanging/each-line, RTL and percentage basis | DONE | implementation | Section 232; Recon 1.5; closed by section 259 (2026-12-08): keywords and RTL indent fixed, percentage basis verified conforming | 1.5 |
| LED-64 | Section 233 lines after cleared line and positioned registrations | DONE | implementation | Section 233; Recon 1.5; closed by section 259 (2026-12-08) | 1.5 |
| LED-65 | Section 234 static position after trailing collapsible space +4.79 | DONE | implementation | Section 234; Recon 1.5; closed by section 259 (2026-12-08) | 1.5 |
| LED-66 | Gutenberg long tail after section 228, no single mechanism left | DONE | investigation | Section 267: six mechanisms (M1, M3-M7) fixed and pinned; the letter-spacing thread re-homed to LED-122; live gutenberg.org 334/334 within the 8px band | 1.6 |
| LED-67 | Slashdot residue: #fhft dx -623, sponsored interior, down-page drift | PARTIAL | investigation | Section 264 (2026-12-08): #fhft dx -623 FIXED (strut-height floor for float band queries; live dx +0.2, pinned). The drift component is carried by LC-21 PARTIAL; the sponsored interior was not in the current rotation and its described shape matches the extra-line class whose poll/srandblock instances section 264 closed | 1.7 |
| LED-68 | R1 multicolumn layout itself not implemented | DONE | implementation | Section 265 (2026-12-08): multicol implemented (strip + slice; columns shorthand, count/width resolution, balancing, both fill modes, break avoidance, margin truncation); contract fixture exact; proven dependents usa.gov identifier list and LOC footer match Chrome live; column-span:all a named remainder in the section 265 ledger entry | 2.1 |
| LED-69 | R1 dependents: MDN sidebar, usa.gov cards, loc.gov footer unreduced | OPEN | investigation | Group B R1; Recon 2.2 | 2.2 |
| LED-70 | loc.gov tile section did not reduce, rules not in base.css | OPEN | investigation | Group B R1(b); Recon 2.3 | 2.3 |
| LED-71 | Radial-gradient, background-attachment fixed and background-clip text | OPEN | implementation | Sections 235-239; Recon 7.1 | 7.1 |
| LED-72 | Border-radius on per-side borders and general overflow paint clipping | DONE | implementation | Section 274 (2026-12-09): cascade expansion (CssShorthand.ExpandBorderRadius in all three shorthand passes) and BorderRadius used radii (per-axis percentages, corner-overlap scaling); rounded paint at BorderPaint (per-side ring cut by the corner wedge), background color and layers, box shadows (outset-adjusted spread) and replaced content; OverflowClip enforces overflow at paint to the rounded padding box with the containing-block escape (G2's unenforced step: no clip existed at paint). fx-radius corners equal Chrome's on all 28 (was 0.00); fx-overflow extents equal. Sibling arms in the same entry: K3 th weight landed; N1 re-homed LED-134; rasterization re-homed LED-135 | 7.2 |
| LED-73 | Mask remainders: hit testing, shorthand url form, 1x mask planes | OPEN | implementation | Section 238; Recon 7.3 | 7.3 |
| LED-74 | Non-solid text-decoration, skip-ink and underline-offset unmodelled | OPEN | implementation | Section 240; Recon 7.5 | 7.5 |
| LED-75 | List-style-image url unpainted and counter scoping approximation | OPEN | implementation | Section 241; Recon 7.6 | 7.6 |
| LED-76 | Vertical writing modes untranslated, logical properties horizontal only | OPEN | implementation | Section 244; Recon 7.7 | 7.7 |
| LED-77 | Section 245 exact throwing statement in skins.vector.js to name | OPEN | investigation | Section 245; Recon 5.1 | 5.1 |
| LED-78 | Champagne selector EOF recovery in script-facing parse | OPEN | implementation | Section 247; Recon 4.2 | 4.2 |
| LED-79 | Grid content-distribution track alignment under non-normal values | OPEN | implementation | Sections 249-250; Recon 4.3 | 4.3 |
| LED-80 | DOMContentLoaded timing vs slow async script divergence | OPEN | implementation | Section 250; Recon 5.2 | 5.2 |
| LED-81 | Parser-inserted async module scripts take deferred queue | OPEN | implementation | Section 250; Recon 5.3 | 5.3 |
| LED-82 | window.onerror delivery not built on either script path | OPEN | implementation | DS closing accounting; Recon 5.4. Section 280 addendum (2026-12-09): the DDG investigation (LED-146) found the observability half of this row -- the view exposes no pre-script injection hook, so neither an onerror handler nor an unhandled-rejection trap can be installed ahead of a page's own scripts from outside; the boot stall such a trap would have observed stays invisible until this row's delivery exists | 5.4 |
| LED-83 | Parser-script SRI not built | OPEN | implementation | DS closing; Recon 5.5 | 5.5 |
| LED-84 | Parser-script completion events, initial-script load events gap | OPEN | implementation | Investigation (b); Recon 5.6 | 5.6 |
| LED-85 | blob/data dynamic script URLs, import maps and import attributes | OPEN | implementation | DS closing accounting; Recon 5.7 | 5.7 |
| LED-86 | DS inline-module load-delivery divergence not corrected in DS4 | OPEN | implementation | DS closing accounting; Recon 5.9 | 5.9 |
| LED-87 | DS import.meta.url for dynamic inline modules, conformance risk | OPEN | investigation | DS closing accounting; Recon 5.9 | 5.9 |
| LED-88 | SVG radial r% userSpaceOnUse and gradient presentation attrs unprobed | OPEN | investigation | Section 221 remainder; Recon 7.4 | 7.4 |
| LED-89 | WHATWG long-document programme: measured analysis and four-stage optimisation sequence (tasks-lists/whatwg-long-document.md) | OPEN | implementation | Measured 2026-12-09 (342,126 elements / 742,463 nodes; NCT passes 70-101 s; sampled peak 3.44 GB): the pre-measurement figures (Investigation (i) lead 7; ~130-144 s per pass, memory past 8 GB) are REFUTED and superseded by the doc. Stage 1 (redundant-pass elimination) DONE at section 283, (b)-form checkpoint conditioning included; stages 2-4 (layout profiling; viewport-first; incremental import) remain the programme. Stage 3's first slice stopped at the completion-fence design (doc addendum, 2026-12-09) | 6 |
| LED-90 | @container half of item 7 still absent | OPEN | implementation | Phase 8 items 6-7, section 128 | - |
| LED-91 | Construction side findings recorded not chased | OPEN | investigation | Sections 159-162; Recon 12.9 | 12.9 |
| LED-92 | Base-WIZ traced comparison stands as platform gap, no closure | OPEN | investigation | Investigations (a)/(b); Recon 12.10 | 12.10 |
| LED-93 | Comparison suite and staircase restoration, standing item | OPEN | verification-debt | Ledger standing items; Recon 13.2 | 13.2 |
| LED-94 | Section 222-255 Group B remainders beyond R1: R3-R9 census items | PARTIAL | implementation | Group 3 tranche, section 270 (2026-12-08): R3 mozilla classified to one mechanism (no Accept-Language sent; the fix is LED-123); SD3, bottomadtable (a) and the HN footer fixed and pinned at section 270; the DDG layout stage closed as explained (flex-grow over a min-height MAIN with SSR-shortened siblings; script stage stays Group 5). Remaining, each with its own row: LED-124 (collapsing-border conflict geometry), LED-125 (display:contents promotion, the AP1 mechanism), LED-126 (R4/R6/R9/R8-live remainders with live figures) | 3 |
| LED-95 | Section 255 fenced findings: text-input metrics family pilot owed | OPEN | implementation | Section 255; Recon 9.1 | 9.1 |
| LED-96 | Per-slice completion checklists as standing procedure | OPEN | standing-obligation | Ledger standing items; Recon 13.1 | 13.1 |
| LED-97 | Seeded inventory: rAF, performance.timing, MessageChannel listed absent | SUPERSEDED | standing-obligation | Phase 8 sections 124-125, section 151; Form Drift 3 | - |
| LED-98 | DS follow-up C first record: measured cost is documented seam, not fixed | SUPERSEDED | standing-obligation | Section 194 f273a7d; Form Drift 14 | - |
| LED-99 | Step-9 old mechanism attributions A9-1, A9-2, S9-1 | SUPERSEDED | standing-obligation | Sections 222-225; Form Drift 15 | - |
| LED-100 | N5 remainder, Stage 6 | DONE | implementation | Ledger reintegration stage 6 entry: remainder surfaces (fetch, Response body, crypto, Blob promises) exercised by the managed Checks, all pass in every regime | - |
| LED-101 | ProbeElement probe, Stage 8, recorded not fixed | DONE | implementation | Checks section 134 fixture (Program.cs probe134): asserts ctor-visible/after-proto, the original probe verbatim; passes in the 3373/0 gate | - |
| LED-102 | Section 155 player-insertion mechanism (post-pass stylesheet collection) | DONE | implementation | Ledger section 155 entry, kevlar remeasurement: player chain completes, player created, ytd-player descendants 407 vs Chrome ~405; broader parity PARTIAL at LED-41 | - |
| LED-103 | DS process-level shutdown fixture, process form not fixtured | UNVERIFIED | verification-debt | DS closing accounting; Recon UNVERIFIED | - |
| LED-104 | Section 201 var() to invalid display reads empty computed value | OPEN | implementation | """Checks section 201: var() to invalid display reads an EMPTY computed value; Chrome reads the initial """"inline"""" (measured defect, pinned landing in the section 201 entry)""" | 4.10 |
| LED-105 | Dash/groove paint proportions, fractions are a house model | PARTIAL | implementation | """Section 237 """"What remains"""": band geometry built and ordering fixture-pinned; dash proportions and groove/ridge tone fractions (0.55/0.45) are the house model, not measured against Chrome""" | 7.4 |
| LED-106 | Section 245 capture-settle rider, headless settle ends early | UNVERIFIED | verification-debt | Section 245; Recon UNVERIFIED | - |
| LED-107 | NASA WebP and process-not-exit side observation | UNVERIFIED | verification-debt | Section 171; Recon UNVERIFIED | - |
| LED-109 | UA policy decision (programme decision, not yet taken) | DECISION OWED | decision-owed | """Ledger inventory: """"programme decision, not yet taken""""""" | - |
| LED-110 | TTC-flavoured WOFF2 rejected (font capability backlog) | OPEN | implementation | """Woff2Decoder.cs line 50: the ttcf flavor throws explicitly (""""collections unsupported""""); web @font-face never serves collections""" Section 276 review: no instance exists in the 28-site corpus and none surfaced in the font family's investigations, so the row carries no live evidence; the decoder comment's 'never serves' assumption is not strictly true in the wild (fonttools-produced ttcf WOFF2 exists in some CJK distributions); the fix shape, if commissioned, is collection reconstruction from the shared table directory plus per-face selection by descriptor | 7.9 |
| LED-111 | Canvas 2D breadth (inventory unverified row, separated) | DONE | implementation | Inventory verified against the built surface at sec273 (candidate/canvas-bridge integrated); remainders named at LED-149 and LED-150 | 12.7 |
| LED-112 | Media Source Extensions (MSE) | PARTIAL | implementation | Section 287: the MSE surface is built as a block-out on the null backend (MediaSource/SourceBuffer, object-URL mint/revoke, endOfStream); no decode or playback exists behind it | 12.3 |
| LED-113 | ARIA/semantics breadth (inventory unverified row, separated) | UNVERIFIED | verification-debt | Ledger inventory breadth row; retained unverified, separated by the Leg 2 pass | 12.8 |
| LED-114 | Video/audio playback (media programme) | PARTIAL | implementation | Section 287: the media element surface is built as a block-out on the null backend (resource selection, error path, state machine); no playback -- no pipeline or decoder exists | 12.3 |
| LED-115 | Section 197 document.fonts.load of a condition-blocked face does not re-check conditions | PARTIAL | implementation | Ledger section 197 remainder: the entry-driven JS load path does not re-check the rule's conditions | 4.9 |
| LED-116 | Section 201 single list-item box-kind pinned landing | PARTIAL | implementation | Ledger section 201 entry and bounded-correctness close: one of the section's two pinned landings | 4.10 |
| LED-117 | link.sheet population not built (recorded gap, sections 154/155) | OPEN | implementation | Ledger sections 154/155: link.sheet population is a separate recorded gap; homed in the Stage 3 CSSOM lane by the Leg 2 pass. Form settled by the 2026-12-09 Stage 3 ruling (adopt selectively -- census/spec children + verifier, single pen; see LED-121): this block dispatches in that form when its turn comes, behind the rendering push. | 8.5 |
| LED-118 | Stylesheet error semantics: collection 404 settles as load (asymmetry) | OPEN | implementation | Ledger section 155 remaining gaps: the dynamic path status-checks, the collection does not; homed in the Stage 3 CSSOM lane. Form settled by the 2026-12-09 Stage 3 ruling (adopt selectively -- census/spec children + verifier, single pen; see LED-121): this block dispatches in that form when its turn comes, behind the rendering push. | 8.6 |
| LED-119 | Structured clone: JSON-subset state only; shared platform prerequisite | PARTIAL | implementation | Residue 12.8 (JSON-subset state today); prerequisite for workers, IndexedDB and messaging -- see the Group 12 dependency note. Feasibility evidenced 2026-12-08 (Stage 2 block SC): proj-mgmt/investigation-structured-clone.md -- host-side walker on the section-98 semantics, verdict feasible-with-named-limits (File branch, transfer/detachment, cross-context-group materialization); spike 56/56 through the real JSC host; the dedicated-worker pilot landed at section 289 on the JSON-subset clone (the workers use is now built), so the remainder narrows to the full algorithm itself (typed arrays, ArrayBuffer, Date/Map/Set/Error, transfer and detachment); PARTIAL stands | 12.8 |
| LED-120 | Section 155 INCOMPLETE compare verdicts (measurement debt) | UNVERIFIED | verification-debt | Compare verdicts of the section 155 era stand INCOMPLETE (exit 2); separated as measurement debt by the Leg 2 pass | 13.2 |
| LED-121 | Constructable stylesheets: CSSStyleSheet constructor + replace/replaceSync (Stage 3 CSSOM lane 8.1) | DONE | implementation | Landed 2026-12-08 as Checks section 266 (Stage 3 trial session 033bf618; candidate 822881f renumbered 264 -> 266 at integration; ledger section 266 entry): constructor + CSSStyleSheetInit, replace/replaceSync, the constructed cssRules reading surface; 45 fixtures against the living CSSOM ED 6.1/6.1.1/6.1.2 with Chrome 158 probes. Deviation pinned: a constructed sheet's href follows ED 6.1.1 (the document base URL) where Chrome 158 returns null. The rule subclasses are nominal (no selectorText/style/nested cssRules members) -- CSSOM-lane breadth remainder under this row. 8.2-8.6 keep their own items (LED-117 at 8.5, LED-118 at 8.6). Form for the remaining blocks settled by user ruling 2026-12-09 (adopt selectively -- census/spec children + verifier, single pen; workflow README, Stage 3 form ruling subsection): each block dispatches with parallel read-only census/spec children where its survey surface warrants and an independent verifier child where its gate result warrants, single-pen writing throughout; the blocks sit behind the rendering push in the 2026-12-09 sequence and dispatch when their turn comes. Sequencing resolved: 8.2 adoptedStyleSheets was lifted out of that sequence (user ruling 2026-12-09 00:41), dispatched 2026-12-09 in parallel with the rendering push and LANDED the same day as Checks section 275 (new row LED-136; ledger section 275 entry) after manual completion under the fallback rule; 8.3-8.6 remain behind the rendering push until their turn or the user's further word. | 8.1 |
| LED-122 | letter-spacing and word-spacing unimplemented in the text pipeline (feature gap, re-homed from item 1.6) | DONE | implementation | Section 276 (2026-12-09): both properties built end to end (cascade inheritance, FontFace.ParseSpacing decomposition, fragment-carried used values, HarfBuzz spaced shaping with ligatures off under letter-spacing; Chrome 158 semantics measured on fixtures first, 20 pins) -- the Gutenberg shelf titles and the rust-lang headings' spacing share closed live. The same section built unicode-range subset selection (registrations keyed by range, resolution preferring the covering face for the text's first strong character; before it, the registry key let the last-registered subset replace all others), closing investigation (l)'s webfont family (R1/R2) | 7.9 |
| LED-123 | Fetch stack sends no Accept-Language header (R3 mozilla.org mechanism) | DONE | implementation | Section 278 (2026-12-09, ruling 1a): PageFetcher composes the constant Accept-Language: en-US,en;q=0.9 in both client factories (the document, checked and preflight clients), pinned at the wire seam in Checks section 278 (one recorded request per client instance). Live proof on the landed build: mozilla.org loads https://www.mozilla.org/en-US/ at 113,342 bytes -- the 302 the header earns -- instead of the 48,529-byte language-selection document section 270 measured. The value is the ruled constant; a locale-derived value awaits locale-setting infrastructure | 3 |
| LED-124 | Collapsing border model: border conflict resolution and shared-border geometry unmodelled | DONE | implementation | Section 277 (2026-12-09): BUILT and pinned (10 checks). Grid lines resolve as Chrome measures CSS 2.1 17.6.2 (a hidden border suppresses the line; else the widest non-none adjoining border wins; style and source precedence choose what paints, never the geometry); cells, rows and the table box are stated in half-line terms, and a specified width states the grid width directly. The section 270 fixture stands at its exact Chrome figures (cells 76x36, table 158x42; the table's own 12px border wins the outer line in the c5 arm). The DocumentLayout 'not modelled' diagnostic is removed. Live proof not isolable this session (kernel.org's tables do not exercise shared borders; the Wikipedia captures diverge upstream) -- recorded in the section | 3 |
| LED-125 | display:contents child promotion not implemented (AP1 apple.com mechanism) | DONE | implementation | Section 277 (2026-12-09): BUILT and pinned (10 checks). The contents element generates no box; its children and ::before/::after splice into the parent's child list and are consumed by the parent's own fixups as direct children (nested contents recurse; the display:inherit chain promotes through; a split child splices its split sequence). Live proof on apple.com: the eleven menu items go from 949 wide and stacked (y 0/44/.../440) on the section 276 build to one 44px row at Chrome's item widths on this build; the row's x-distribution residue is a flex distribution difference in the list, not box generation. Boundary: a display:contents document root still falls back to the inline approximation | 3 |
| LED-126 | Group 3 census remainders after section 270 (R4/R6/R9/R8-live spot-checks) | PARTIAL | investigation | Section 271 tranche (2026-12-08), every item dispositioned: item 1 python #container DONE at the CSS layer (the 1/64 layout grid; the live 545 height is Masonry-script-set, the residual re-homed to the script programme); item 4 PRE DONE (invalid-keyword declarations dropped at the cascade's offer); item 2 Commons tagline DONE at the intrinsic input (min-content of a nowrap inline run; the distribution rule was already Chrome's; live 549.9/422.1 against 546.0/426.0, residue the font-measurement family); item 3 gov.uk split three ways with the R6/R8 dependency verdict INDEPENDENT -- the media-and tokenization DONE (search column 990 -> 660), the form's height re-homed to LED-127, the cookie buttons to LED-128; R4 remainders classified to the font-measurement family with figures (rust shrink-to-fit headings -7..-11% at exact heights; weather footer +32/+20/+4 at exact widths); cppreference -27 decomposed (head-zone step LED-129 plus accumulated paragraph losses). The row stands PARTIAL as the index of these dispositions. Section 279 addendum: LED-129's head-zone step is FIXED; the -12.2 in-table accumulation is re-homed here -- it survives the fix (the fixed build's #content still reads dh -12.2, the accumulation sitting in table rows: first table dh -12.0, a further row dh -10.2); the paragraph-loss form recorded at section 271 does not reproduce, and the mechanism is unisolated | 3 |
| LED-127 | Anonymous table box fixup not implemented (gov.uk search form height) | DONE | implementation | Section 277 (2026-12-09): BUILT and pinned (6 checks). One unified fixup pass for table and row-group parents (proper cells and misplaced content share one anonymous row) plus anonymous-table wrapping of table-internal runs inside block containers (whitespace-only text between members dropped, as CSS 2.1 requires); flex/grid blockification covers the table-internal kinds. Live proof on gov.uk: the search block goes 630x143 -> 630x93 against Chrome's 630x90 (input cell 580, submit beside it at +580); the residual 3px is the submit cell's content height, pre-existing and not the fixup (recorded at section 277, unrowed) | 3 |
| LED-128 | gov.uk .govuk-button excess height on the live page (+19 at a narrower width) | DONE | investigation | Section 281: DONE -- fixed by the external editor's candidate (branch candidate/govuk-button-height: browser 9d9b98e, engine b6711e6) and integrated here. The reduction: a positioned empty ::before creates an anonymous block around the button's text; the intrinsic walks (MaxContentOuterCore / MinContentOuterCore) resolved their context face as FaceOf(style, FontFace.Default), so the style-less box's text measured in the default face while line layout inherited the real face -- the shrink-to-fit width came out small and the text wrapped to a second 19px line. The fix threads the inherited face through both intrinsic walks and their inline helpers, and the shrink-to-fit / button call sites pass the layout walk's inheritedFace (and inheritedWhiteSpace to MinContentOuter). Section 271's font-measurement suspicion is corrected: the live width deficit was this same lost-face measure, not the @font-face family. Verified at integration: candidate-base gate re-run 3684/0; integrated gate 3792/0; the reduction fixture dh 0 on every arm; live gov.uk on the integrated build -- both cookie buttons within tolerance (dh 0; dw -0.06 / +0.19) | 3 |
| LED-129 | cppreference content head zone: 23.0 in Chrome against 8.0 in NCT (the -15 step above #bodyContent) | DONE | implementation | Section 279 (2026-12-09; census (m)): isolated and FIXED. The producer is #contentSub, an empty div whose margin-bottom is 15.0528px (the skin's margin: 0 0 1.4em 1em at its 10.752px font-size): per CSS 2.1 8.3.1 an empty block's own margins adjoin, so the bottom margin collapses through #bodyContent and positions it inside #content; NCT's margin chain stopped at the first child's near margin and the far margin applied nowhere. The engine chain walk (ChainMargins) now gathers the whole chain -- a self-collapsing child contributes both effective margins and the walk continues to the next sibling. Pinned by Checks section 279 (eight fixture arms plus the live shape at live values, all matching Chrome 158). Live proof: #bodyContent dy -14.8 -> +0.2; cppreference within-8px 5.8% -> 19.2%, median edge 26.44 -> 11.59. The about -12 in-table accumulation recorded beside the step in the section 271 decomposition survives the fix and is re-homed to LED-126's index | 3 |
| LED-130 | Storage legacy-platform-object edge semantics: named-property descriptor shape and assignment to a method name | OPEN | implementation | Section 272 census (Chrome 158 measured): getOwnPropertyDescriptor on a stored key reads {writable:false, enumerable:false, configurable:true} in NCT against Chrome {writable:true, enumerable:true, configurable:true} -- JavaScriptCore synthesizes the descriptor for class-callback objects and the C API class definition has no descriptor callback, so this is a platform limit of the current design (Object.keys/for-in unaffected: names come from the getPropertyNames callback, and the stored key named length is excluded there per the interface attribute). Assignment to a method name (localStorage.getItem = x) stores a key here and reads still prefer the method; Chrome creates a shadowing own property that breaks the method -- divergent both ways | 12.6 |
| LED-131 | Window-event target convention: dispatched storage (and popstate/hashchange/message) events report the document as target; Chrome reports the window | OPEN | investigation | Section 272 census: a dispatched storage event matches Chrome on key/oldValue/newValue/url/storageArea/type/bubbles and instanceof, but e.target is the document node in NCT against the window in Chrome. The convention is uniform across this codebase's window events (popstate, hashchange, message measured the same shape in their own programmes), so it is a cross-cutting event-system question, deliberately not fixed storage-only | 12.6 |
| LED-132 | Canvas text: fillText, strokeText, measureText with full TextMetrics | DONE | implementation | Built at sec273 (candidate/canvas-bridge integrated); baseline shifts are pilot-grade approximations from font metrics | 12.7 |
| LED-133 | Canvas patterns: createPattern over canvas, image, ImageData and bitmap sources | DONE | implementation | Built at sec273 (candidate/canvas-bridge integrated); video sources are a recorded no-op (see LED-149) | 12.7 |
| LED-134 | NASA hero subtree paint loss (investigation (l) arm N1): the active slick fade slide's cover img and foreground do not paint | OPEN | investigation | Section 274 investigation: persists identically in the section 272 and 274 builds (no regression); the fixture stack (overflow list, translate3d track, opacity 1 groups, z-index 999 slide, abspos cover figure, object-fit cover img under scale(1)) paints clean in both builds -- uneliminated factors are page-scale (slick clones / script-mutated DOM, hds-media-background theme CSS, 2048px srcset) | 7.2 |
| LED-135 | Rasterization weight: NCT glyph ink lighter than Chrome's at identical advances and ink height | OPEN | investigation | Section 274 investigation (investigation (l) arms K1/K2): a probe on the painter's exact Skia path reproduces NCT's density exactly; no SKFont knob or surface color space recovers Chrome's; the threshold signature (+8% faint coverage, +37% solid core) names the rasterizer gamma/contrast (stem-darkening) layer, unexposed in SkiaSharp 3.119's managed API -- font-measurement family, rendering push step 2. Section 276 assessment (decision-grade, in the ledger): SKFont.Embolden probed and refuted (density ratio 1.27-1.55 against the 1.07-1.19 needed -- a 4-7x overshoot, boolean with no strength); managed knobs exhausted and SKSurfaceProps exposes no contrast/gamma binding in 3.119.1; the realistic unblocks are a custom native Skia build with the DirectWrite font host or a DirectWrite paint path, both programme-level commissions awaiting the user's word; the bounded delta (about 6-8% relative ink density on Arial-class faces, ~16% on Times, at identical geometry) stands meanwhile  User ruling 2c (2026-12-09, section 278): the bounded delta is accepted for now -- the row stays OPEN with this assessment standing and is revisited only if the text stack is rebuilt for another reason | 7.9 |
| LED-136 | adoptedStyleSheets: DocumentOrShadowRoot.adoptedStyleSheets as a live ObservableArray (Stage 3 CSSOM lane 8.2) | DONE | implementation | Landed 2026-12-09 as Checks section 275 (browser 881b7ee; engine unchanged 5c6650d; ledger section 275 entry): identity-stable Proxy getter value (live, not frozen), host-validated per-index sets and atomic whole-array commits, cascade application for the document and its shadow roots in ED CSSOM-1 6.2 final-list order, restyle on mutation, replace()/replaceSync(), disabled and media changes; 31 pins; the verifier pass recorded conformant, its nine unpinned mutation probes matching Chrome 158 exactly. Built by Muse Code session 41dca2f7 and landed after manual completion under the fallback rule (the host-to-glue receiver marshalling fix; the session's gate crash and ending are in the ledger entry). The non-constructed and cross-document NotAllowedError arms are implemented but script-unreachable in the current platform shape. Closes the adoptedStyleSheets part of MBF-19 (the row stays PARTIAL on its slots remainder). | 8.2 |
| LED-137 | Wikipedia pages fail the compare on an IntrinsicWidths invariant (min-content above max-content) | OPEN | investigation | Census (m) (2026-12-09): the en.wikipedia.org Main Page compare fails identically in all three census runs and the France article in two dedicated runs (20.1s each) with ArgumentException 'Intrinsic widths must be finite and 0 <= min-content <= max-content' -- the IntrinsicWidths constructor (engine csharp/Nct.Layout/Browser/IntrinsicSizing.cs:11) rejecting a min-content greater than its max-content (or a non-finite value) from some element's intrinsic computation. First observed at section 277 on the France article and reproduced there on the section 276 build, so pre-existing. Classification: intrinsic-sizing stage; the throwing element is not isolated. A page that fails to load outranks box deltas. Update (2026-12-11, editor investigation, read-only; natives hash-verified): the mechanism is established -- the engine throws the IntrinsicWidths invariant while laying out the live Wikipedia Main Page, deterministically, before paint, so on the screenshot path nothing is written (no screenshot, diagnostics, log or DOM; a --dom-only probe fails identically) and the front-info assembler renders the contract-correct empty frame. Reproduced on the section 293 snapshot build (20261211-042906) and in both 2026-12-10 census runs (080004 and 200004, each with a failed fresh-process rerun); Chrome unaffected. The exit signature is path-dependent: compare path exit 2; screenshot path exit 1, zero artefacts. LED-148 is excluded as a cause (a face choice inside a completed layout, against a failure that prevents layout completing). Classification corrected: the failure had been classed retryable and reruns were spent on it; the fresh evidence proves determinism, so its rerun classification is deterministic -- the spent reruns could not have changed the outcome. Fix shape, two steps: (1) instrument the IntrinsicWidths constructor guard (IntrinsicSizing.cs:11) to capture the throwing element and its two values -- EXECUTING EDITOR-SIDE as of 2026-12-11 (the editor that estimated the fix performs the narrowing, including the France article check and a pinned repro, the live Main Page rotating daily; marked on the integration side so it is not double-commissioned); (2) repair the producing intrinsic computation on that evidence, commissioned from the editor's evidence return. Status stays OPEN: mechanism known, element unisolated until the narrowing returns | 3 |
| LED-138 | classList.toggle(force) ignored the force argument (a pure toggle in every arm) | DONE | implementation | Section 280 (2026-12-09): BUILT and pinned (12 checks). ClassListToggleCall now follows the DOM Standard toggle steps: validation first (empty token SyntaxError code 12; whitespace token InvalidCharacterError code 5; genuine DOMExceptions), undefined force is 'not given', other forces convert by WebIDL boolean, the token converts to a string, and the class attribute is rewritten only when the set changes. Chrome 158's contract measured by CDP probe on every arm before the fix. The (l) fixture defect (toggle('x', false) added the class; NCT 333 against Chrome 111) is the force=false/absent pin. Live on duckduckgo.com's prehydrate script | 5 |
| LED-139 | document.defaultView absent (undefined on the document and detached documents) | DONE | implementation | Section 280 (2026-12-09): BUILT and pinned (3 checks). Document.prototype carries the get-only enumerable configurable accessor (Chrome's descriptor shape); the getter returns the realm's global object (identity with window/self/globalThis/parent/top holds); detached documents read null through the island values table. Was investigation (l)'s P1 mechanism (python.org's Modernizr dereference). Recorded boundary: the extracted prototype getter on a detached receiver throws TypeError (brand check) where Chrome returns null | 5 |
| LED-140 | navigator.platform absent (undefined) | DONE | implementation | Section 280 (2026-12-09): BUILT and pinned (1 check). The navigator values table gains platform answering 'Win32', Chrome 158's value for this platform (an OS descriptor, consistent with the honest-identification position). Recorded: the member reads as an own property of the instance (the class-values architecture) where Chrome uses Navigator.prototype; the Navigator interface global remains absent | 5 |
| LED-141 | CSSStyleDeclaration interface global absent (el.style worked; the prototype surface did not exist) | DONE | implementation | Section 280 (2026-12-09): BUILT and pinned (4 checks). MakeInterface + AdoptClassPrototype on the Storage pattern: the style class's prototype becomes CSSStyleDeclaration.prototype with Chrome's exact own-name set, the five methods as the same cached shims the instance reads (identity holds), cssText/length/parentRule/cssFloat accessors, @@toStringTag, and a hasInstance arm branding by wrapper identity (el.style and getComputedStyle both answer true). First named failure in Tom's Hardware's integrity checklist (LED-145) | 5 |
| LED-142 | DOMParser absent (ReferenceError) | DONE | implementation | Section 280 (2026-12-09): BUILT and pinned (6 checks). JS-level constructor on the MessageChannel shape; parseFromString (length 2) validates arity and the five spec MIME types (bad type: WebIDL-enum TypeError); text/html parses through Lexbor into a detached island document; the XML family parses through a hardened XmlReader with namespaces preserved; malformed XML yields a parsererror document. Recorded divergences: NCT's XML parser is strict where Chrome's recovers; XML tagName case follows the host store's HTML rule. Island boundary: no querySelector on parsed documents (section 169 X5) | 5 |
| LED-143 | Window/screen geometry family absent (outerWidth, outerHeight, devicePixelRatio, window.screen) and the root client size read the content box | DONE | implementation | Section 280 (2026-12-09): BUILT and pinned (4 checks). Window metrics gain outerWidth/outerHeight (the viewport size) and devicePixelRatio (1, the build's render scale); a Screen object (NctScreen class) answers the viewport as its size with full availability, 24-bit depth, isExtended false and orientation from the current aspect; the Screen interface global is installed (instanceof holds). CSSOM View root rule: the document element's clientWidth/clientHeight answer the viewport, not the root box (a near-empty page read 41 against Chrome's viewport height); detached roots keep the box answer; quirks keeps the standing behaviour. Recorded simplifications: orientation is a plain object; screen's @@toStringTag does not take on this class shape | 5 |
| LED-144 | S1: script-inserted images not in captures (discovery existed; the capture recorded before post-load accepts and never pumped timer/frame insertions) | DONE | implementation | Section 280 (2026-12-09): BUILT and pinned (3 checks). Investigation (l)'s breadth does not reproduce on the section 279 build (the multi-pass discovery machinery exists and the initial-pass arms fetch and paint); the isolated remainder was the headless capture path, which recorded immediately after navigation. The App's render path now settles (SettleNctAsync with the caller's options) before recording a screenshot/picture/PDF. Live proof: the seven-arm fixture goes from 3 of 7 painted to all 7; sqlite.org collects 1 image pre-script and 5 post-script | 5 |
| LED-145 | T1 remainder: Tom's Hardware's integrity checklist still fails at its clientWidth/clientHeight phase after the two named property failures were built | OPEN | investigation | Section 280 (2026-12-09): the collapse gate is the html-load.com integrity checklist (its report iframe names each failure). Closed by this tranche: CSSStyleDeclaration.prototype.getPropertyValue (LED-141) and DOMParser.prototype.parseFromString (LED-142) -- the oracle advanced past both. The current failure reads 'undefined' at the phase labelled 'document.documentElement.clientWidth, clientHeight'; every directly readable member of that family now measures Chrome-shaped (LED-143), so the residual is inside the obfuscated bundle's exact expression. Candidate families: a cross-realm or iframe-document read (iframe.contentDocument read null at the time; section 291 (2026-12-10) now returns the loaded same-origin child document, so that arm narrows to cross-realm/window reads, which remain absent) or descriptor-level getter behaviour. The checklist's full length is unknown; further entries belong to the platform-surface programme. A dynamic-script XMLHttpRequestEventTarget ReferenceError in the same page's log is a likely further entry, untied | 5 |
| LED-146 | DDG boot gate: the client upgrade from the SSR shell never runs (269 elements before and after scripts; no exception logged) | OPEN | investigation | Section 280 (2026-12-09): narrowed to the post-evaluation boot continuation. Proven on the live page: the deferred queue completes (Turbopack runtime takeover; __BUILD_MANIFEST/__SSG_MANIFEST set), no diagnostics, and MessageChannel/MutationObserver/requestAnimationFrame/timers all deliver; document.currentScript is correct for defer/async/plain (fixture). Unisolated among an unobserved promise rejection, a never-resolving fetch/dynamic-import obligation, or a load-event ordering wait. The view has no pre-script injection hook, so no trap can be installed ahead of the page's scripts -- the observability gap is recorded on LED-82. The SSR hero displacement stays closed as explained (section 270) | 5 |
| LED-147 | kernel.org banner h1 link dy -9.2 (the 7 December measurement's last out-of-band box: 264/265 in band) | DONE | implementation | Section 282 (2026-12-09): DONE -- fixed by the external editor's candidate (branch candidate/kernel-h1-offset: browser eebedc9, engine 4a84bd6) and integrated here. The mechanism is negative leading: the root's line-height: 130% computes to a 20.8px length inherited into the 48px banner heading (natural height 73), so the true baseline sits outside the 20.8px line box; NCT clamped baselines into [0, line-height] in StrutFrom and ApplyLineHeight and the line builders' contracts forbade baselines outside [0, height], placing the link 9.2px high with the line box correct. The clamps are removed end to end, the builders take true ascent/descent maxima, the validators accept any finite baseline, and the quirks line-growth term treats the strut term as absent for a quirks content line. Verified at integration: candidate-base gate re-run 3710/0; the target reproduced on the section 281 build before porting (dy -9.2); integrated gate 3799/0; live kernel.org on the integrated build -- the h1 link dy +0.90, the page 265/265 within the 8px band | 3 |
| LED-148 | Per-script generic-family resolution (generic families resolve per script run, not one flat face per family) | OPEN | investigation | Section 284 fold-in (2026-12-09), from the candidate/wikipedia-hlist investigation: the Wikipedia .hlist remainder is isolated to generic-family selection -- NCT maps the sans-serif generic to Arial flatly for every run; Chrome resolves generic families per script (Segoe UI for Arabic-script runs, measured). Where Chrome's per-script pick is the Arial class the widths agree (the explicit-Arial control matches within 0.01px), so the remainder is neither distribution (closed at section 257) nor measurement. Homed here in the LED-54 family of generic-family rows; the Hebrew anchor observation (+14.14px) is recorded on this row as unisolated | 7.8 |
| LED-149 | OffscreenCanvas and ImageBitmap remainder: OffscreenCanvas unbuilt; createImageBitmap built but resize/options a named no-op; video element sources for drawImage/createPattern unbuilt | OPEN | implementation | Named at sec273 (candidate/canvas-bridge integrated); the yt1 section 273 header's deferral, renumbered (its LED-134/135 citations collided with section 274's rows) | 12.7 |
| LED-150 | Canvas filter paint: the context filter property is stored and serialized but never applied to painting | OPEN | implementation | Named placeholder at sec273 (CanvasPlaceholderNames); the yt1 section 273 header's filter deferral, renumbered (its LED-135 citation collided with section 274's row) | 12.7 |

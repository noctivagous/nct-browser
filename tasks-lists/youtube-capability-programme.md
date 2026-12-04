# YouTube capability programme — capability ledger

The capability record for the YouTube rendering-parity programme.
`tasks-lists/layout-compare.md` is the MEASUREMENT record (what
the headless layout-compare tooling can prove, and the parity
results); this file is the CAPABILITY record (what the browser
must be able to do, in what order, and what evidence promoted
each capability).

Rendering parity is defined measurably: layout boxes — NCT's
boxes vs headless Chrome's boxes on the same page state, through
the headless layout-compare flags. The programme goal is wider
than box parity alone: feature completeness judged against what
YouTube actually exercises, built through proper design on the
Tier 3 foundation. Box parity remains the measurable rendering
definition; this ledger tracks the completeness side.

## Promotion rule

A capability is promoted from this inventory to active
implementation ONLY on observed evidence (a measured first
causal failure on a real page state) or architectural dependency
(a promoted capability cannot work without it). No parallel
partial implementations ahead of the first causal blocker: the
inventory is deliberately wider than the work queue.

## Work order (adopted 2026-12-04)

1. Headless measurement audit + controlled validation
   (the layout-compare tooling; see layout-compare.md).
2. Frame-aware capture schema + CDP evaluation (the revised
   schema accommodates frames from its first revised version;
   CDP use is hybrid — DOMSnapshot for structure/layout/shadow/
   computed styles, CDP frame/target info for browsing-context
   identity, JS capture for client rects/landmarks, NCT internal
   capture for fragments/committed generation).
3. Tier 3 reconciliation vs main (integration/next -> main).
   DONE 2026-12-04: merge bf8862a + fixes c7e764c landed on
   main; full record in tier3-priority-slices.md (integration
   section). Checks 1,818/0 production defaults, 1,816/0
   all-opt-out; ParityChecks 0.
4. Animation / visual-effects / committed-state integration.
   DONE 2026-12-04 with item 3: visual-effect plans are
   generation-bound data in the committed bundle (revision
   domains as per the phase-4 guidance below); snapshot,
   indexed and ordinary painters pixel-equivalent on effect
   fixtures (Checks section 121). requestAnimationFrame as a
   script-visible frame loop remains absent (see Execution
   inventory) - the animation integration landed is the
   CSS/WAAPI sampling + committed-state side.
5. First instrumented YouTube attempt. DONE 2026-12-04
   (phase 5, main f9aaef6): homepage verdict INCOMPARABLE -
   the causal blocker chain is recorded in the phase-5
   section below and in layout-compare.md (phase-5 baseline).
6. Capability ledger from observed evidence (this file, seeded
   as a planning inventory in phase 1, becomes evidence-driven).
7. Browsing-context + Shadow DOM architecture consultations.
8. Capabilities in causal dependency order.
9. Continuous parity + behaviour measurement.
10. Expanded verified page states.
11. Acceptance.

## Phase 5 - first instrumented YouTube attempt (2026-12-04, main f9aaef6)

Build: worktree C:\dev\nct-yt1 at browser f9aaef6 / engine
70b61f4 (recorded pointer), Release app exe SHA-256
7D0CC064...CCC6B, custom JavaScriptCore 55FE02DF...84CF41.
UA pinned identically on both engines (desktop Chrome 158 UA);
viewport 1280x800, DSF 1; anonymous, fresh Chrome profile.
Full attempt record: layout-compare.md, phase-5 baseline.

Served state (both engines): final URL https://www.youtube.com/,
title "YouTube", NO consent wall, NO bot block. NCT was served
the same 960,201-byte desktop app document Chrome received;
NCT's resulting DOM is exactly that document's initial state
(ytd-app with only its served light children - ytd-masthead +
skip links - and the static #home-page-skeleton, 179
skeleton-class elements; 419 DOM elements, 205 boxed). Chrome
constructed the app from the same document (ytd-app,
ytd-page-manager, ytd-browse, ytd-rich-grid-renderer...).
The divergence is execution, not serving: no served-state
difference explains any blocker below.

NCT execution trace (homepage, 40 scripts in document order,
1-based as logged): scripts 1-40 all fetched and evaluated;
exactly three threw - script 6 (ytcsi) performance.timing,
script 7 (webcomponents-sd.js) NodeFilter, script 27 (base-js,
the main app bundle) requestAnimationFrame. After script 27
threw, no further script error occurred and no construction
followed: the bundle's execution had aborted. Watch page
(watch?v=aqz-KE-bpKQ, 48 scripts): the same script 6/7
failures, an exception thrown from inside the player base.js
at script 24 (minified throw site, cause unattributed), and
script 35 MessageChannel; the NCT capture then crashed in
layout (see blocker 7).

### The causal blocker chain (dependency order)

| # | Blocker | Cluster | First causal evidence | Size | Defect or served-state |
|---|---|---|---|---|---|
| 1 | requestAnimationFrame absent (script-visible) | execution platform | homepage script 27 (base-js, the main app bundle) threw ReferenceError: Can't find variable: requestAnimationFrame; bundle execution aborted; ytd-app never upgraded, skeleton never replaced. Source search at f9aaef6: 0 occurrences. Re-confirmed on the audit fixture the same day (#at-raf only-in-Chrome). | small - one API, but its driving semantics (callback cadence vs layout/paint, headless driving) are the bounded phase-4 frame-loop design question | browser defect |
| 2 | NodeFilter absent; createTreeWalker absent | DOM bindings | homepage + watch script 7 (webcomponents-sd.js, the ShadyDOM polyfill bundle) threw ReferenceError: Can't find variable: NodeFilter, aborting that bundle. Source: 0 occurrences of either name. Whether the dead polyfill matters once blocker 1 is fixed is unverifiable until then (NCT has native shadow roots; the app may take the native path). | small - a constants interface + TreeWalker are bounded, fully specified DOM surface | browser defect |
| 3 | performance.timing absent (performance exists; .timing is undefined) | execution platform (Performance API) | homepage + watch script 6 (ytcsi timing bootstrap) threw TypeError: undefined is not an object (evaluating 'w.performance.timing.responseStart'). Aborts the timing bootstrap only; not on the construction path. Source: 0 occurrences. | no-design-implication - a data object with the standard fields | browser defect |
| 4 | MessageChannel absent | execution platform | watch script 35 threw ReferenceError: Can't find variable: MessageChannel. Not reached on the homepage (the bundle died at blocker 1 first). Source: 0 occurrences. | small - a bounded API pair; port delivery rides the existing task/owner model | browser defect |
| 5 | Slot distribution absent (assignedNodes 0 source hits; :host/adoptedStyleSheets breadth unbuilt) | custom elements / shadow DOM | phase-5 fixture re-measurement at f9aaef6 (shadow.html): hosts now boxed on both sides and host-closed height matches; host-open is 18px short, and the two slottable light children (light-named, light-default) are ONLY-IN-CHROME - NCT gives them no boxes at all. On the real page this cluster is next in line behind blockers 1-4: it was not exercised because definitions never ran. | cluster-opening - slot assignment, :host/slotted cascade and shadow-tree sizing are one design (phase-7 consultation topic) | browser defect |
| 6 | WOFF2 webfont decode fails | networking / resources -> fonts | homepage: EVERY @font-face fetch failed "the font data did not decode" - Roboto and YouTube Sans, 135 failure lines across collection passes. Fonts never become usable; all YouTube text would measure/paint in fallback faces. Not on the construction path. | small - the decode path for one format (brotli is already in the tree for other consumers) | browser defect |
| 7 | Watch-page layout crash: ArgumentException "Available width must be finite and nonnegative (Parameter 'available')" | layout engine robustness | watch attempt produced NO dumps: the compare driver caught the exception and wrote a correct failure report (verdict incomplete, exit 2) - the tooling behaved as designed; the engine/capture path did not. Blocks watch measurement independently of blockers 1-6. Needs reduction to a fixture. | no-design-implication - a guard/reduction task | browser defect |
| 8 | @container queries not evaluated; @supports blocks skipped wholesale | styling breadth | style diagnostics on both pages: @container at-rules skipped (min/max-width forms incl. YouTube's component breakpoints), @supports skipped (incl. -webkit-line-clamp feature queries), @keyframes skipped. Will distort component layout once construction unblocks; not on the construction path. | small - bounded features; container size queries carry layout-invalidation implications to design once | browser defect |

REFUTED as first blockers (checked, not assumed):
- Workers: NO worker error anywhere in either page's trace
  and no worker was reached - homepage construction stalls
  three blockers earlier. Workers remain unverified, NOT a
  homepage first blocker.
- adoptedStyleSheets / :host as OBSERVED failures: not
  observed - execution never reached a definition that could
  exercise them. They stay source-absent, below blocker 5.
- Serving/consent/bot state: none (see served state above).
- The landmark marker css:ytd-rich-item-renderer timed out
  on BOTH engines (60s): not a valid landmark for the served
  homepage state - a measurement note, not a defect.

## Standing design guidance

- PHASE 4 (animation/visual effects): generation-bound
  visual-effect plans, with revision domains DISTINGUISHED —
  structure until a structure/style change; sampled animated
  parameters at presentation generation; geometry-dependent data
  at layout generation; resources at resource revision. Build
  the simplest coherent generation-bound plan first; profile
  before separating domains; no premature compositor; committed
  state must not force full layout for paint-only animation
  samples.
- MEDIA/PLAYBACK is not a permanent programme boundary:
  capabilities YouTube actually requires enter this inventory
  (implementation order may still defer them).
- BROWSING-CONTEXT ARCHITECTURE (realms, execution owners, VM
  groups, including workers) is an EARLY consultation topic —
  consult before the child-frame implementation is extended
  substantially.
- Cross-origin frame diagnostics come from privileged
  instrumentation only, never from weakening the page-visible
  same-origin model.

## Inventory (seeded 2026-12-04, phase 1 — planning state)

Status vocabulary: present / partial / absent / unverified.
"First causal failure" is filled from observed evidence only;
an empty cell means not yet observed, not "works".

### Document construction

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| HTML parsing (Lexbor) + DOM store | every page | present | | — | Lexbor import into the document store | HTML Standard (parsing) | Tier 1/2 baselines | Checks + comparison suite | quirks modes not represented (observed in headless diagnostics) |
| Custom elements (define, upgrade, reactions) | YouTube's ytd-* elements are custom elements | present on main (Tier 3 slice B, integrated 2026-12-04) | phase 5 (2026-12-04): ytd-app parsed with its served light children but NEVER UPGRADED on the real page - the constructing bundle aborted upstream (blocker 1, rAF); upgrade machinery itself not yet exercised by a real app | DOM store, execution | engine document store + JS bindings | Custom Elements | Tier 3 slice B files | Checks §118 (renumbered at integration) | slots NOT built; observed 2026-12-04: NCT reaches YouTube's skeleton state only |
| Shadow DOM (open/closed, encapsulation) | all YouTube app content lives in shadow trees | present on main (integrated 2026-12-04: shadow roots, scoped cascade, shadow layout + hit testing, Checks §118) | phase 5 fixture re-measurement at f9aaef6: hosts boxed on both sides, closed-host height matches; open host 18px short and the slottable light children get NO boxes in NCT (slot distribution, blocker 5) | custom elements, cascade scoping | shadow roots are detached store nodes, never light-tree children | DOM Standard (shadow trees) | Tier 3 slice B | audit fixture shadow.html + Checks §118 | slot assignment absent (slots NOT built in slice B) - now an OBSERVED failure (phase 5, above); real-page shadow sizing still unexercised (blockers 1-4 precede it) |
| Templates, declarative content | app frameworks | unverified | | parsing | — | HTML Standard | — | — | |

### Styling

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| Cascade + inheritance | every page | present | | document construction | engine cascade | CSS Cascade | Tier 1/2 | Checks, ParityChecks | recorded residuals (see task lists) |
| CSS custom properties (var()) | YouTube's theming is var()-driven | present (Tier 3 era) | | cascade | engine cascade | CSS Variables | Tier 3 | Checks | breadth unverified against YouTube's sheets |
| Scoped styles (shadow) | per-component styles | partial (slice B) | | shadow DOM | engine cascade scopes | CSS Scoping | Tier 3 slice B | Checks | :host/slotted breadth unverified |
| Container queries (@container) + @supports evaluation | YouTube's component CSS is container-query driven | absent (@container skipped as not evaluated; @supports blocks skipped wholesale) | phase 5 (2026-12-04): style diagnostics on both YouTube pages - every @container at-rule skipped, @supports skipped incl. -webkit-line-clamp queries (blocker 8) | cascade, layout | engine cascade | CSS Conditional / Containment | Tier 3 waves | YouTube diagnostics (phase 5) | size queries carry layout-invalidation implications |
| Web fonts (@font-face, Font Loading) | YouTube uses Roboto via webfont | present (slice C: FontFace/document.fonts) | phase 5 (2026-12-04): EVERY @font-face on youtube.com failed to decode (WOFF2 - Roboto, YouTube Sans; blocker 6). Earlier: delayed font arrival races capture (a measurement-settle issue, fixed tooling-side) | networking, layout measurement | host font registry + engine measurement | CSS Font Loading | Tier 3 slice C | audit fixtures fonts.html / fonts-slow.html | font-metric drift vs Chrome on some faces (Times standing difference) |

### Layout

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| Block/inline/flex/grid/table layout | every page | present | | styling, measurement | engine box generation + scaffolds | CSS layout modules | Tier 1/2 + Tier 3 waves | Checks, ParityChecks, layout-compare | residuals recorded in layout-compare.md (poll containment, iframe default height, collapsible-space trimming at inline edges) |
| Text measurement + line layout | every page | present | cumulative small-offset drift on text-heavy pages | fonts | HarfBuzz measurement via host | CSS Text | css-text (Tier 3) | comparison suite | metric drift on some faces |
| Transforms (2D) | app animations, thumbnails | present (paint/hit-test composed map; layout unaffected per spec) | — (measurement now separates layout vs client geometry) | layout | committed transform map | CSS Transforms 1 | transforms slices | audit fixture transforms.html | 3D transforms treated as none |
| Scrolling + scrollbars | every long page | present (scrolling programme) | | layout | committed state + band index | CSS Overflow | css-overflow (Tier 3) | scrolling programme record | scrollbar space is overlay in NCT; the compare tool pins Chrome to overlay too |

### Execution

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| Classic + module scripts | YouTube's app bundle is module-heavy | present | bare specifiers need import maps (unsupported — recorded in pipeline) | networking (checked transport) | custom JavaScriptCore + module shim | HTML Standard, ECMAScript | Tier 1/2, §110 dynamic import | Checks | import maps absent; data:/blob: module URLs reject |
| Task/microtask scheduling, timers | app bootstrap | present | | execution owners | execution-owner architecture (scrolling programme) | HTML Standard (event loops) | webappapis | Checks §§94–98 | — |
| Promises, fetch, XHR | app data loading | present (fetch same-origin for scripts; CORS implemented) | | networking | host Promise + checked transport | Fetch Standard | Tier 3 fetch slice | Checks §§33–34, §97 | — |
| Workers (dedicated/shared/service) | YouTube uses workers for playback/ABR | unverified | phase 5 (2026-12-04): REFUTED as a homepage first blocker - no worker error in either page's trace; construction stalls three blockers earlier | browsing contexts (realms, VM groups) | NOT designed yet — early consultation topic (phase 7) | HTML Standard (workers) | Tier 3 workers slice exists | — | no worker realm exists |
| DOM/BOM bindings breadth (events, observers, geometry APIs) | app frameworks depend on them | partial | phase 5 (2026-12-04): NodeFilter absent (script 7, both pages; createTreeWalker also 0 source hits) - blocker 2. Also: keyboard/wheel/pointer JS events absent (platform programme) | execution | DomBindings | DOM, UI Events | dom/, uievents/ | Checks | MutationObserver present; IntersectionObserver/ResizeObserver breadth unverified |
| Animation frame callbacks (requestAnimationFrame) | app animation and bootstrap sequencing | absent — no implementation anywhere in the source tree (verified by search, 2026-12-04) | phase 5 (2026-12-04): homepage script 27 - base-js, the main app bundle - threw ReferenceError: Can't find variable: requestAnimationFrame and its execution aborted; the app never constructed (blocker 1, the first causal failure of the attempt). Earlier the same day, audit fixture script-heavy.html: the rAF callback never runs; #at-raf is never created and the ReferenceError aborts the enclosing promise continuation | execution; a presentation/frame loop to hang callbacks on | not designed — phase 4 (animation / visual-effects / committed-state integration) owns the design | HTML Standard (animation frames) | webappapis, html | audit fixture via the layout-compare tool | the headless settle cannot drive frames until a frame loop exists; Chrome fires rAF during its settle, so rAF-driven page states currently diverge by construction |
| Performance timing (performance.timing) | ytcsi + app telemetry | absent (performance exists; .timing undefined; 0 source hits) | phase 5 (2026-12-04): script 6 on both pages threw TypeError on w.performance.timing.responseStart (blocker 3) | execution | DomBindings performance object | Navigation Timing | webappapis | YouTube (phase 5) | responseStart etc. are data fields; no design implication |
| Channel messaging (MessageChannel / MessagePort) | player + app messaging | absent (0 source hits) | phase 5 (2026-12-04): watch script 35 threw ReferenceError: Can't find variable: MessageChannel (blocker 4) | execution, task scheduling | not designed - port delivery rides the task/owner model | HTML Standard (channel messaging) | html | YouTube watch (phase 5) | not reached on the homepage (blocker 1 precedes it) |

### Browsing contexts

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| Child frames (iframe) | YouTube embeds (player, ads, accounts) | partial (frame collection exists; child contexts publish) | body-level iframe takes the 150px default replaced height where Chrome computes 1px (layout-compare record) | document construction, execution | child PageContexts under the parent | HTML Standard (browsing contexts) | html/browsing-the-web/ | audit + compare runs | frame internals not captured by the compare tool (schema accommodates them; capture is phase 2) |
| Navigation, history, session state | SPA + full navigations | present | | browsing contexts | navigation pipeline + history restore | HTML Standard | nav-history slice | Checks | — |
| Realms / VM groups | per-context script worlds | partial (one engine per context) | | execution | PageContext-owned engines | HTML Standard (realms) | — | — | cross-realm semantics unverified; workers extend this (phase 7 consultation) |

### Networking

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| HTTP fetch stack (redirects, cookies, compression) | every page | present | | — | PageFetcher (plain + checked transports) | HTTP, Fetch | Tier 1/2 | Checks | cookie persistence absent; no CSP/HSTS |
| CORS + private-network gate | cross-origin app resources | present (§§33–34) | | networking policy | PageNetworkPolicy + address gate | Fetch, PNA | Checks §§33–34 | Checks | top-level navigation exempt from the private-network gate |
| User-agent identity | serving is UA-driven | present (NctBrowser/0.1; headless tooling can pin both engines to one UA) | YouTube serves NCT a skeleton state and Chrome the app shell under their default UAs (observed 2026-12-04) | — | PageFetcher identity + tooling override | — | — | youtube baseline capture | product UA policy is a programme decision, not yet taken |

### Application state

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| localStorage / Web Storage | app persistence | present (in-memory; file-backed in the app) | | execution | WebStorage in the fetcher/session | Web Storage | Tier 3 | Checks | persistence semantics partial |
| IndexedDB | YouTube keeps client state in IDB | unverified | | execution, storage | — | IndexedDB | Tier 3 scope lists it | — | not built (scoped-not-built programme) |
| Cookies (persistence) | signed-in state | partial (session jar) | | networking | CookieJar | HTTP State Management | — | Checks | no persistence across runs |

### Input

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| Pointer/mouse + click routing | app interaction | present (owner-queue input for clicks) | | execution owners | shell input + owner queue | UI Events, Pointer Events | uievents/ | scrolling programme | JS PointerEvent/mouse event breadth partial |
| Keyboard events to script | search box, shortcuts | absent (recorded platform gap) | | input pipeline | — | UI Events | uievents/ | — | transferred to the DOM events/platform programme |
| Wheel events to script | scroll containers | absent (recorded platform gap) | | input pipeline | — | UI Events | uievents/ | — | wheel-event integration is a dependency of final scrolling acceptance |

### Media

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| Images (formats, sizing, lazy) | thumbnails everywhere | present | img width/height attributes not honoured in one audit case (natural size used) | networking, layout | image collection + decode | HTML Standard | Tier 1/2 | audit fixture images.html | dimension-attribute case to reduce in phase 5+ |
| Video/audio elements | the player | unverified | | media pipeline | — | HTML Media | Tier 3 scope | — | rendering-parity scope: poster/layout first; playback not required for box parity |
| MSE (Media Source Extensions) | YouTube playback | unverified | | media, execution | — | MSE | Tier 3 scope | — | in the inventory per the 2026-12-04 decision; not a box-parity prerequisite |

### Graphics

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| SVG (inline + external) | icons everywhere | partial (SVG painting present; child elements not boxed) | Chrome boxes svg>g/path/use children; NCT boxes the svg root only (observed on example.com) | document construction, layout | SvgRoots collection + painter | SVG 2 | Tier 3 | example.com compare | child-element boxing absent — a parity-visible gap |
| Canvas 2D | player/UI effects | unverified | | graphics | — | HTML Canvas | Tier 3 scope | — | breadth programme exists (scoped) |
| Compositing/paint | every page | present (Skia) | | layout committed state | snapshot paint + committed bundle; visual-effect plans generation-bound in the bundle since the 2026-12-04 integration | CSS Painting | — | Checks §§102–106, §121 | paint-only animation sampling does not force layout (publication-time plan; animation revision discipline preserved at integration) |

### Accessibility

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| Semantics/ARIA exposure | platform a11y tree | unverified | | document construction | — | ARIA, AccName | — | — | not on the parity path; inventoried for completeness |

### Security

| Capability | Observed use | Existing implementation | First causal failure | Dependencies | Architecture | Standards reference | WPT coverage | Application verification | Remaining limitations |
|---|---|---|---|---|---|---|---|---|---|
| Same-origin model, site isolation boundaries | every cross-origin interaction | partial (no process isolation) | | browsing contexts | one process; policy gates at the transport | HTML Standard, SOP | — | security inventory 2026-12-02 | cross-origin muted-error handling unimplemented (pre-Release assessment); frame diagnostics must never weaken the page-visible model |
| CSP/HSTS | server-driven policy | absent | | networking | — | CSP, HSTS | — | — | recorded in the security inventory |

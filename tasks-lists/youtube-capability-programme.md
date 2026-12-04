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

Phase-8 re-attempt (2026-12-04): see the phase-8 close-out
section at the end of this file - blockers 1-3 no longer
throw; the new first construction blocker is
HTMLTemplateElement (script 27); fonts register 135/135;
DOM/correspondence state unchanged (skeleton, 1 matched).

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
| 1 | requestAnimationFrame absent (script-visible) | execution platform | homepage script 27 (base-js, the main app bundle) threw ReferenceError: Can't find variable: requestAnimationFrame; bundle execution aborted; ytd-app never upgraded, skeleton never replaced. Source search at f9aaef6: 0 occurrences. Re-confirmed on the audit fixture the same day (#at-raf only-in-Chrome). | small - one API, but its driving semantics (callback cadence vs layout/paint, headless driving) are the bounded phase-4 frame-loop design question | browser defect - FIXED in phase 8 (see the phase-8 tranche record) |
| 2 | NodeFilter absent; createTreeWalker absent | DOM bindings | homepage + watch script 7 (webcomponents-sd.js, the ShadyDOM polyfill bundle) threw ReferenceError: Can't find variable: NodeFilter, aborting that bundle. Source: 0 occurrences of either name. Whether the dead polyfill matters once blocker 1 is fixed is unverifiable until then (NCT has native shadow roots; the app may take the native path). | small - a constants interface + TreeWalker are bounded, fully specified DOM surface | browser defect - FIXED in phase 8 (see the phase-8 tranche record) |
| 3 | performance.timing absent (performance exists; .timing is undefined) | execution platform (Performance API) | homepage + watch script 6 (ytcsi timing bootstrap) threw TypeError: undefined is not an object (evaluating 'w.performance.timing.responseStart'). Aborts the timing bootstrap only; not on the construction path. Source: 0 occurrences. | no-design-implication - a data object with the standard fields | browser defect - FIXED in phase 8 (see the phase-8 tranche record) |
| 4 | MessageChannel absent | execution platform | watch script 35 threw ReferenceError: Can't find variable: MessageChannel. Not reached on the homepage (the bundle died at blocker 1 first). Source: 0 occurrences. | small - a bounded API pair; port delivery rides the existing task/owner model | browser defect - FIXED in phase 8 (see the phase-8 tranche record) |
| 5 | Slot distribution absent (assignedNodes 0 source hits; :host/adoptedStyleSheets breadth unbuilt) | custom elements / shadow DOM | phase-5 fixture re-measurement at f9aaef6 (shadow.html): hosts now boxed on both sides and host-closed height matches; host-open is 18px short, and the two slottable light children (light-named, light-default) are ONLY-IN-CHROME - NCT gives them no boxes at all. On the real page this cluster is next in line behind blockers 1-4: it was not exercised because definitions never ran. | cluster-opening - slot assignment, :host/slotted cascade and shadow-tree sizing are one design (phase-7 consultation topic) | browser defect |
| 6 | WOFF2 webfont decode fails | networking / resources -> fonts | homepage: EVERY @font-face fetch failed "the font data did not decode" - Roboto and YouTube Sans, 135 failure lines across collection passes. Fonts never become usable; all YouTube text would measure/paint in fallback faces. Not on the construction path. | small - the decode path for one format (brotli is already in the tree for other consumers) | browser defect - FIXED in phase 8 item 5 (see the phase-8 item-5 record) |
| 7 | Watch-page layout crash: ArgumentException "Available width must be finite and nonnegative (Parameter 'available')" | layout engine robustness | watch attempt produced NO dumps: the compare driver caught the exception and wrote a correct failure report (verdict incomplete, exit 2) - the tooling behaved as designed; the engine/capture path did not. Blocks watch measurement independently of blockers 1-6. Reduced and FIXED in phase 8 items 6-7 (see the tranche record at the end of this file): the value was external script input - the player script writes width: NaNpx inline styles from its own measurements - and the engine's length parser accepted the .NET NaN/Infinity spellings the CSS number grammar does not have. | no-design-implication - a guard/reduction task | browser defect - FIXED in phase 8 (see the items 6-7 tranche record) |
| 8 | @container queries not evaluated; @supports blocks skipped wholesale | styling breadth | style diagnostics on both pages: @container at-rules skipped (min/max-width forms incl. YouTube's component breakpoints), @supports skipped (incl. -webkit-line-clamp feature queries), @keyframes skipped. Will distort component layout once construction unblocks; not on the construction path. | small - bounded features; container size queries carry layout-invalidation implications to design once | browser defect - @supports half FIXED in phase 8 items 6-7 (see the tranche record); @container half OPEN (still skipped as not evaluated, degradation pinned by Checks section 128) |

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
| Container queries (@container) + @supports evaluation | YouTube's component CSS is container-query driven | PARTIAL (phase 8 items 6-7): @supports evaluated at parse time against the engine's implementation registry (CssSupports) and recorded on each rule; @container still absent (skipped as not evaluated, degradation pinned by Checks section 128) | phase 5 (2026-12-04): style diagnostics on both YouTube pages - every @container at-rule skipped, @supports skipped incl. -webkit-line-clamp queries (blocker 8) | cascade, layout | engine cascade | CSS Conditional / Containment | Tier 3 waves | YouTube diagnostics (phase 5) | size queries carry layout-invalidation implications |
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

## Phase 8 - DOM-bindings cluster (2026-12-04, worktree C:\dev\nct-yt1, browser fd02d26 base, NO commit)

Blockers 1-4 implemented, fixture-first (Checks written first;
the first build failed on the new surface - CS1061
PulseAnimationFrame - and the first full runs failed in turn on
a walker REJECT-subtree bug, a check-ordering bug and a
structured-clone premise bug, each fixed before the gates
passed). New Checks sections: 122 (requestAnimationFrame, 12
checks), 123 (NodeFilter / TreeWalker / NodeIterator, 14),
124 (performance.timing, 7), 125 (MessageChannel / MessagePort,
11) - 44 new checks, no existing assertion changed.

1. requestAnimationFrame / cancelAnimationFrame (blocker 1):
   callbacks are page tasks posted to the JsTaskScheduler (they
   run on the execution owner, never synchronously). The frame
   clock is the view's existing animation clock - the injectable
   TimeProvider behind PageAnimationState sampling, exposed to
   the bindings as IAnimationBridge.NowMilliseconds - and the
   frame pulse is the view's presentation path: the layout pass
   fires the context's pending frame callback after animation
   sampling (BrowserPageView.PulseFrameCallback), and
   IAnimationBridge.RequestFrame is the one-shot registration.
   No second timer was added; engine-only contexts without a
   host bridge fall back to a 16 ms scheduler timer (the
   existing timer machinery). Timestamps are the animation
   clock's now, shared by one frame's callbacks; registration
   during a frame defers to the next frame; cancel of an
   unknown/spent id is a no-op; a retired document's callbacks
   are dropped by the disposed-bindings guard. Headless driving
   hook (recorded, minimal): BrowserPageView.PulseAnimationFrame()
   (internal) fires one pulse for the current page; checks drive
   it after advancing a ManualClock, so timestamps are exact
   (50 ms, then 80 ms in section 122).
2. NodeFilter + createTreeWalker + createNodeIterator
   (blocker 2): implemented in script over the live node
   surface (the structuredClone/geometry pattern), so traversal
   re-reads live accessors and observes DOM mutation as it
   happens (proven in section 123: an appended node is visited,
   a removed node is skipped). Standards constants on NodeFilter
   and on the walker/iterator objects; whatToShow masking;
   filter as a function or an {acceptNode} object; the walker's
   FILTER_REJECT prunes the subtree while the iterator's only
   skips the node. NodeIterator IS included (it fell out of the
   same traversal helpers). Recorded deviations: attribute /
   entity / notation nodes never occur in this DOM, so those
   SHOW_* bits are inert; TreeWalker.nextSibling does not climb
   to the parent's sibling when a sibling scan exhausts (the
   core navigation - nextNode / previousNode / parentNode /
   firstChild / lastChild - follows the spec algorithm).
3. performance.timing (blocker 3): a live PerformanceTiming
   object whose fields read the navigation bridge's snapshot
   of the view's REAL stage milestones - navigationStart =
   PageContext creation epoch (= performance.timeOrigin, which
   the bindings now adopt from the snapshot), fetchStart =
   fetch stage start, responseEnd = fetch stage end,
   domLoading = parse start, domInteractive = parse end,
   domContentLoadedEventStart = domInteractive,
   domContentLoadedEventEnd = domComplete, domComplete =
   loadEventStart = loadEventEnd = scripts stage end. Fields
   the pipeline does not produce read 0, recorded here as the
   standing truth: redirectStart/End, unloadEventStart/End,
   domainLookupStart/End, connectStart/End,
   secureConnectionStart, requestStart, responseStart.
   performance.timeOrigin pre-existed (section 83) and now
   equals navigationStart exactly.
4. MessageChannel / MessagePort (blocker 4): entangled pairs
   in script over ONE new host primitive, __nctPostTask, which
   posts a page task (owner task) invoking a function - so port
   delivery is never synchronous and a retired document's
   queued deliveries are dropped by the disposed guard.
   postMessage clones through the realm's structuredClone:
   cycles clone with identity preserved, uncloneables (a
   function) throw DataCloneError. (Note: window.postMessage
   itself still uses its legacy JSON path at DomBindings'
   PostMessage; the ports use structuredClone, the stronger of
   the two existing paths.) onmessage assignment implicitly
   starts the port; addEventListener does not; messages posted
   before start() queue on the receiving port and flush in
   order; close() drops the queue and delivers nothing
   further. Recorded limitations: message events are plain
   objects (type/data/origin/source/ports), not MessageEvent
   instances; transfer lists are ignored; ports are
   same-realm only.

Gates (worktree C:\dev\nct-yt1, build exit 0 recorded before
each run; Checks exe
src\Nct.Browser.Checks\bin\Debug\net10.0\Nct.Browser.Checks.exe
SHA-256 69AEC097...DC2AC6 - the apphost, identical across
builds; JavaScriptCore.dll SHA-256 55FE02DF...84CF41, the
custom build):
- Production defaults: 1862 ok / 0 failed, exit 0
  (baseline 1818 + 44 new).
- All-opt-out (NCT_OWNER_PUMP=0, NCT_SNAPSHOT_PAINT=0,
  NCT_OWNER_INPUT=0): 1860 ok / 0 failed, exit 0
  (baseline 1816 + 44 new).
- ParityChecks: exit 0.
- BASELINE DISCREPANCY (pre-existing, not phase 8): with
  NCT_FRAG_INDEX=0 also set, the suite dies at section 121
  ("the equivalence page commits an effects plan and a band
  index") on the PRISTINE fd02d26 tree as well as on the
  phase-8 tree - identical failure, identical 1627 ok before
  it. Cause: BrowserPageView only builds the committed
  fragment index when FragmentIndexEnabled (line ~4204), so
  the section-121 assertion cannot hold with the index opted
  out. The recorded 1816/0 all-opt-out baseline therefore
  does not reproduce at fd02d26 with all four opt-outs set;
  the three-opt-out run above is the strongest opt-out gate
  the current tree supports. Sections 122-125 sit after 121
  in the file, so they have no four-opt-out run; they pass
  in production defaults and in the three-opt-out regime.
- CORRECTION to the BASELINE DISCREPANCY entry above
  (tranche 2, 2026-12-04): the cause stated there is
  WRONG. Diagnosis on the landed b5b53f5 tree, following
  the advisor's sequence: with NCT_FRAG_INDEX=0 the suite
  reaches section 121 with 1629 ok and fails at exactly
  ONE assertion - the combined presence check demanding
  BOTH Committed.Effects AND Committed.FragmentIndex
  non-null. Instrumented probe on the same binary: the
  committed effects plan is NOT null with the index off
  (effectsNull=False, indexNull=True at 1002 fragments);
  it is built from UsesEffects independently of the index
  condition in BrowserPageView.cs (~lines 4253-4271) and
  published in the same CommittedState - the advisor's
  source reading was correct. The snapshot painter path
  was genuinely entered (debug log: "paint dispatch: gate
  busy at entry, snapshot path (gen=1)", plus "snapshot
  paint gen=1"; a gated paint verifiably blocked 500 ms
  behind the hold). Full-bitmap and culled-region
  equality hold in both index regimes, on the equivalence
  page and on a below-threshold page (9 fragments, blur +
  drop-shadow; effect pixels beyond the border box are
  retained by the culled snapshot paint).
  Classification: HARNESS ASSUMPTION ONLY - no product
  defect; no product code changed for part A. Corrections
  are Checks-only: the presence assertion is split per
  regime (effects plan present whenever effects exist, in
  every regime; index presence asserted only in the index
  regime; the opted-out regime asserts the index absent
  and the plan unaffected); RenderEq's unused snapshot
  argument is removed and snapshot selection is
  deterministic (the gate is held by a busy evaluation,
  the hold is proven by a gated paint verifiably blocking,
  and renders must complete promptly while the hold
  persists); a below-threshold block was added. Section
  121 is now 46 checks. One contaminated run is recorded
  as a trace-load flake, not a finding: NCT_FRAG_INDEX=0 +
  NCT_WHEEL_TRACE=1 died earlier at an iframe child-paint
  check (783 ok) while the synchronous debug log grew
  ~4.5 MB; the same tree with the trace unset passes that
  section. The full Checks suite with NCT_FRAG_INDEX=0
  now passes end to end (1939 ok / 0 failed) - see the
  tranche-2 record at the end of this file. The original
  entry above stands unedited, as the record of what was
  believed at the time.


## Phase 8 - item 5: WOFF2 webfont decoding (2026-12-04, worktree C:\dev\nct-yt1, browser fd02d26 base + the uncommitted bindings cluster, NO commit)

Blocker 6 fixed. Mechanism confirmed firsthand before any code:
SKTypeface.FromData returns null for every real WOFF2 file tried
(Roboto subsets from fonts.gstatic.com, Ahem, Inter var) - this
Skia build has no WOFF2 decoder - and, found along the way, for
every real WOFF1 file too (Ahem, LiebeTest, LinLibertine from the
WebKit test tree all null), despite the @font-face path's old
comment claiming woff was handled. Both decode sites now route
through one entry point, WebFontDecode.TypefaceFromBytes
(src/Nct.Browser.Rendering/Woff2Decoder.cs), which converts by
SIGNATURE ('wOF2' / 'wOFF', so a mislabelled source still
decodes) and hands Skia the reconstructed sfnt:

- Woff2Decoder: full WOFF2 (W3C) reconstruction - 48-byte
  header, table directory (known-tag table, UIntBase128,
  transform determination: glyf/loca transformed iff version 0,
  other tables iff version != 0), the single Brotli stream
  decompressed with System.IO.Compression.BrotliStream (the
  .NET runtime's brotli, already available to net10.0 - no new
  dependency), glyf/loca reconstruction (substream split, bbox
  bitmap with word-aligned length, triplet decoding per spec
  5.2, simple glyphs with computed-or-stream bbox, composite
  glyphs with mandatory stream bbox, overlap-simple bitmap,
  per-glyph instruction streams, loca rebuilt from 4-aligned
  glyph offsets), and the hmtx version-1 transform (LSB arrays
  rebuilt from glyph xMin values). All other tables must carry
  their null transform and are copied verbatim (so CFF-flavoured
  'OTTO' fonts work through the same path). Sfnt assembly is
  shared with the WOFF1 converter: tag-sorted directory,
  searchRange/entrySelector/rangeShift, per-table checksums
  with head's checkSumAdjustment zeroed, and the final
  checkSumAdjustment (0xB1B0AFBA minus the whole-font sum).
- Woff1Decoder (the sibling defect, fixed in the same pass
  because section 126(c) was specified against a WOFF1 path
  that turned out never to have worked): 44-byte header,
  20-byte directory entries, per-table zlib (ZLibStream) or
  verbatim storage, same sfnt assembly.
- Call sites: BrowserPageView's @font-face collection (sources
  now tried in DECLARATION order - the woff2-last reordering
  and its stale comment are gone) and PageFontBridge.
  RegisterBytes (the Font Loading API path).

Fixture-first evidence (real files, decoded on the rig before
the Checks were written): Roboto latin WOFF2 (43,136 bytes,
fonts.gstatic.com) reconstructs to an sfnt whose measurements
match the same family's TTF EXACTLY on every probe (QQQ
33.023, Hello World 82.430, 1234567890 89.922, eeee 33.938 at
16px; glyph ids H=44 Q=53 space=4 identical); Ahem WOFF2
measures exactly 1em per glyph (XX at 16px = 32.000); Inter
var, GenR102 (Gentium, 1,699 glyphs, 127,850 instruction bytes)
and Noto Sans Mongolian all decode and are accepted by Skia.
A sweep of all 299 WOFF2 files in the WPT css/WOFF2 support
directory: 274 decode to a Skia-accepted typeface, 0 invalid
files are accepted, and every rejection is a must-reject
conformance case (fontTools agrees on all but two, below), a
TTC, or a self-contradictory stream. Two implementation bugs
were caught by these fixtures, not by inspection: the
255UInt16 biases for codes 254/255 are +506/+253 (not
+253/+506 - proven byte-for-byte against GenR102's instruction
lengths), and reconstructed-table lengths legitimately differ
from origLength (glyf output is 4-aligned), so only the loca
length is validated, as in the reference decoder.

New Checks section 126 (14 checks, fixtures committed under
src/Nct.Browser.Checks/Fonts: ahem.woff2 2,188 B, ahem.woff
2,972 B, ahem.ttf 12,480 B, roboto-latin.woff2 43,136 B,
roboto-400.ttf 123,720 B; the csproj copies Fonts/** to the
output): the CSS @font-face path with WOFF2-ONLY sources
(Ahem pair converges at exactly 32; Roboto pair identical at
33.0234375), document.fonts statuses (including a source whose
format() label lies - signature detection), check(), no
diagnostics on the happy path, the truncated-WOFF2 face
producing the honest "did not decode" diagnostic and status
error, and the Font Loading API path (WOFF2 / WOFF1 / TTF
ArrayBuffer faces load; truncated and garbage bytes settle at
status error, never a crash or a hang).

Gates (worktree C:\dev\nct-yt1, build exit 0 recorded before
each run; Checks apphost exe SHA-256 69AEC097...DC2AC6 -
identical across builds, as recorded for the bindings cluster;
Nct.Browser.Checks.dll SHA-256 E98B34A1...A2A; JavaScriptCore.dll
SHA-256 55FE02DF...84CF41, the custom build):
- Production defaults: 1876 ok / 0 failed, exit 0
  (baseline 1862 + 14 new).
- Three-opt-out (NCT_OWNER_PUMP=0, NCT_SNAPSHOT_PAINT=0,
  NCT_OWNER_INPUT=0): 1874 ok / 0 failed, exit 0
  (baseline 1860 + 14 new).
- ParityChecks: build exit 0, run exit 0.

Recorded limitations (each fails CLEAN - the honest "did not
decode" path - never a partial or corrupt font):
- TTC-flavoured WOFF2 ('ttcf') is not converted: collections
  are rejected outright (the WPT available-002 font is one).
  Web @font-face traffic does not serve collections; supporting
  them means the per-font table-index directory work, not done
  here.
- glyf/loca transform versions other than 0, hmtx transform
  versions other than 1, and ANY transform on any other table
  are rejected (no such transforms are defined by the spec for
  other tables today).
- An hmtx version-1 stream whose flags byte claims LSB arrays
  that are not in the stream (WPT tabledata-transform-hmtx-004)
  is rejected as self-contradictory; fontTools tolerates that
  one file by ignoring its flags.
- Two deliberate leniencies versus the reference C++ decoder,
  both following fontTools and the WPT files themselves: an
  empty glyph with its bbox bit set has the 8 bbox bytes
  consumed and cleared (mustClearEmptyBBox) instead of
  rejecting the font, and the hmtx flags byte's reserved bits
  2-7 are ignored (transform-hmtx-003/004 set them, 0xFF
  included) since bits 0-1 fully determine the reconstruction.
- Metadata and private-data blocks are ignored, as before.

## Phase 8 - item 5 follow-up: classification of the 25 undecoded WOFF2 files (tranche 2, 2026-12-04)

Re-sweep on the current decoder (reflection probe over the
internal Woff2Decoder.TryConvertToSfnt + Skia typeface
acceptance + structural header/directory parse) reproduces
the tranche-1 sweep exactly: 299 files, 274 decode, 25
rejected. Each rejected file is classified against the
corpus's own expectation - the <meta name="assert"> of the
.xht test named after the font (corpus: the WebKit import
of WPT css/WOFF2; fonts in its support/ directory).

| file | classification | basis |
| --- | --- | --- |
| blocks-extraneous-data-001.woff2 | expected-invalid | corpus invalid set: extraneous data in a block |
| blocks-extraneous-data-002.woff2 | expected-invalid | corpus invalid set: extraneous data in a block |
| blocks-overlap-001.woff2 | expected-invalid | corpus invalid set: overlapping blocks |
| blocks-overlap-002.woff2 | expected-invalid | corpus invalid set: overlapping blocks |
| datatypes-invalid-base128-001.woff2 | expected-invalid | corpus invalid set: invalid base128 datatype |
| datatypes-invalid-base128-002.woff2 | expected-invalid | corpus invalid set: invalid base128 datatype |
| datatypes-invalid-base128-003.woff2 | expected-invalid | corpus invalid set: invalid base128 datatype |
| directory-mismatched-tables-001.woff2 | expected-invalid | assert: "Invalid TTF flavored WOFF font collection with two pairs of mismatched glyf/loca tables" - rejected at the ttcf gate; the required outcome (rejection) is met |
| header-length-002.woff2 | expected-invalid | corpus invalid set: header length field inconsistent |
| header-numTables-001.woff2 | expected-invalid | corpus invalid set: numTables mismatch |
| header-signature-001.woff2 | expected-invalid | corpus invalid set: bad WOFF2 signature |
| tabledata-bad-origlength-loca-001.woff2 | expected-invalid | corpus invalid set: loca origLength inconsistent |
| tabledata-bad-origlength-loca-002.woff2 | expected-invalid | corpus invalid set: loca origLength inconsistent |
| tabledata-brotli-001.woff2 | expected-invalid | corpus invalid set: corrupt brotli stream |
| tabledata-decompressed-length-001.woff2 | expected-invalid | corpus invalid set: decompressed length mismatch |
| tabledata-decompressed-length-002.woff2 | expected-invalid | corpus invalid set: decompressed length mismatch |
| tabledata-decompressed-length-003.woff2 | expected-invalid | corpus invalid set: decompressed length mismatch |
| tabledata-decompressed-length-004.woff2 | expected-invalid | corpus invalid set: decompressed length mismatch |
| tabledata-extraneous-data-001.woff2 | expected-invalid | corpus invalid set: extraneous table data |
| tabledata-glyf-bbox-002.woff2 | expected-invalid | corpus invalid set: glyf bounding-box inconsistency |
| tabledata-non-zero-loca-001.woff2 | expected-invalid | corpus invalid set: non-zero loca under a transform that requires it zeroed |
| tabledata-transform-bad-flag-001.woff2 | expected-invalid | corpus invalid set: head transform version 1 (invalid transform flag) |
| tabledata-transform-bad-flag-002.woff2 | expected-invalid | corpus invalid set: glyf transform version 3 (invalid transform flag) |
| tabledata-transform-hmtx-004.woff2 | expected-invalid | assert: invalid transformed hmtx table with 0 flags (spec anchor conform-mustCheckLSBFlags) - the corpus declares it invalid; fontTools' tolerance is the outlier |
| available-002.woff2 | unsupported VALID | assert: "Fonts must be loaded from font collections"; flavor ttcf - the standing TTC limitation recorded in the limitations list above, not a new gap |

Summary: 24 expected-invalid rejections, 1 unsupported
valid font (the already-recorded TTC limitation), 0
unexpected decoder failures. No tranche-3 candidate
arises from this classification; nothing was fixed in
this part, per the tranche brief.

## Phase 8 - items 6-7: watch-page layout crash + @supports (2026-12-04, worktree C:\dev\nct-yt1, browser fd02d26 base + the uncommitted bindings cluster and WOFF2 converter, NO commit)

### Item 6 - blocker 7 FIXED (watch-page layout crash)

Reproduction (phase-5 tooling, UA pinned, 1280x800, --settle stable):
the attempt re-ran and produced the identical verdict (incomplete,
exit 2, same message). The compare driver records only the message,
so the full stack was captured with a harness probe driving the same
BrowserPageView pipeline (NavigateAsync + Relayout(1280, 800)):

  ArgumentException at IntrinsicWidths.FitContent (IntrinsicSizing.cs:14)
  <- DocumentLayout LayoutBoxCore shrink-to-fit (DocumentLayout.cs:1264)
  <- ResolvePositionedCore (the positioned descendant's containing
     block is its positioned ancestor's padding box)
  <- plain block ancestors up to the root.

Root-cause chain (measured, not inferred): temporary engine
diagnostics named the first box whose content width went non-finite:
a block at a FINITE 806px containing block whose computed width was
the literal string "NaNpx" and whose margins were NaN. On the live
page that box is div#player-api, whose inline style - written by
YouTube's player script from measurements it takes - is
"style=\"width: NaNpx; height: NaNpx\"" (the <video> element likewise
carries "top: NaNpx"; in NCT the measurement the script consumes is
NaN, where Chrome's CSSOM would in any case drop the invalid
declaration). The value therefore ARRIVES FROM EXTERNAL INPUT
(script-written inline styles), and the defect is at the value
boundary: CssLength.Parse used double.TryParse, which accepts the
.NET spellings "NaN"/"Infinity" (and overflow literals such as
1e999, which parse to +Infinity) that the CSS number grammar does
not have. Length() returned NaN instead of null; the NaN width
poisoned the subtree (a width:100% child resolved NaN, the
position:relative wrapper's padding box became NaN) until a
positioned descendant's shrink-to-fit called FitContent(NaN) and
threw. The homepage does not crash because the served skeleton
carries no such script-written NaN style.

Reduction fixture (in Checks section 127): an 800px container, a
child with width/height/margin-left: NaNpx, a width:100% grandchild,
a position:relative wrapper and a position:absolute descendant -
throws the identical ArgumentException at the identical site before
the fix.

Fix (engine, CssValues.cs - the single boundary every length value
enters layout through, for inline styles, author sheets and hints
alike; NOT a catch at the throw site and NOT a blanket try/catch):
- CssLength.Parse rejects non-finite parsed numbers (NaN/Infinity
  spellings and overflow literals) as invalid lengths, so the
  declaration is dropped per CSS error handling and the property
  behaves as unset.
- CssCalc.Parse's bare-number fallback and CssCalc's number scanner
  reject non-finite numbers the same way.
- CssLength.Resolve and CssCalc.ResolveLength report a non-finite
  RESULT (overflow against a finite base, a percentage of a
  non-finite base) as unresolvable (null), which every call site
  already treats as "property unset" - the CSS Values 4
  invalid-at-computed-value-time outcome.
FitContent keeps its contract; after the fix no page content can
carry a non-finite length into layout. Post-fix, the fixture's
NaN box takes its auto width (fills its 800px containing block,
NaN margin dropped to 0) and the positioned descendant shrink-wraps
to a finite fit-content width; the real watch page completes
NavigateAsync + Relayout(1280, 800) in the probe (45 fragments -
the skeleton state blockers 1-5 still produce; layout itself no
longer throws). The stale phase-5 app exe was NOT rebuilt for this
verification; the probe drives the identical PageContext /
BrowserPageView pipeline from current source.

### Item 7 - blocker 8, @supports half FIXED (@container half OPEN)

@supports blocks previously fell into the generic skipped-at-rule
path and their rules never entered the cascade. Now
CssStylesheetParser parses them into supports-conditioned rules:
CssSupports.Evaluate runs ONCE at parse time (support truth is
static per build), the condition text + verdict are recorded on
each rule (CssRule.Supports, a new optional field mirroring Media),
an unsatisfied condition leaves a sheet diagnostic, and the cascade
applies a rule only when its recorded verdict is satisfied. Nested
@supports AND-combines (CssSupportsCondition.And) exactly the way
nested @media does, and @supports/@media cross-nesting composes
because both conditions thread through ParseRuleList independently.

Grammar: (property: value) declarations, not/and/or combinators
(one combinator per level, per the grammar - a mixed and/or level
is invalid and answers false), parenthesised groups, selector(...)
terms answered by BrowserSelector.Parse itself, and
font-format()/font-tech() terms, which answer FALSE with a
diagnostic - the recorded choice: this engine's font stack cannot
answer format/tech queries (the browser layer negotiates formats
by signature sniffing, not as a queryable capability).

Truth source: the brief assumed the declaration parser drops
unsupported properties somewhere and that table would be the
registry. It does not - the cascade carries every parsed
declaration through, and support knowledge lives in the consumers.
CssSupports.KnownProperties therefore makes that consumer knowledge
explicit in one place: the census of properties read via
ComputedStyle.Get / Length across the engine and the rendering
layer, plus the shorthand/longhand forms shorthand expansion feeds
them. Value forms are checked against the same consumers: display
against box generation's implemented keyword set (flow-root answers
false), position against the implemented set (sticky answers
false - it is parsed but never positioned), length properties
against the engine's own CssCalc parser (so NaNpx answers false,
tying into item 6), colors against CssColor. Unknown and
vendor-prefixed properties answer false (-webkit-line-clamp,
which YouTube's CSS queries, included); custom properties answer
true (any value is a valid custom-property value); a var() value
answers true for a known property (substitution is a
computed-value-time question).

@container: verified unchanged - blocks still degrade through the
generic skipped-at-rule path with the identical diagnostic
("at-rule skipped (not evaluated): @container ..."), produce no
rules and do not disturb following rules; Checks section 128 pins
this. The container half of blocker 8 stays OPEN.

Checks (inserted after section 126): section 127 covers item 6
(7 checks: the reduction fixture lays out, the NaN box's auto
width, the positioned descendant's finite fit-content width, the
1e999px overflow spelling, parser-level rejections, non-finite-base
resolution) and section 128 covers item 7 (15 checks: supported /
unsupported-value / unknown property application, the
-webkit-line-clamp query, not/and/or, selector(...), nested
@supports, @supports<->@media composition both directions, the
recorded condition on the rule, the unsatisfied diagnostic, and
the @container degradation pin).

Gates (worktree C:\dev\nct-yt1, Checks build exit 0 recorded
before the runs; Checks exe SHA-256 69AEC097...DC2AC6;
JavaScriptCore.dll SHA-256 55FE02DF...84CF41, the custom build):
- Production defaults: 1898 ok / 0 failed, exit 0
  (baseline 1876 + 22 new).
- Three-opt-out (NCT_OWNER_PUMP=0, NCT_SNAPSHOT_PAINT=0,
  NCT_OWNER_INPUT=0): 1896 ok / 0 failed, exit 0
  (baseline 1874 + 22 new).
- ParityChecks (the engine submodule's own suite): build exit 0,
  run exit 0.

## Phase 8 - close-out: phase-5 homepage re-attempt (2026-12-04, worktree C:\dev\nct-yt1, browser fd02d26 base + ALL phase-8 changes uncommitted, NO commit)

Re-run of the phase-5 homepage attempt (identical method:
yt-attempt tooling, UA pinned identically on both engines to
the desktop Chrome 158 UA, viewport 1280x800, DSF 1,
--settle stable 60 s, anonymous fresh profile; plus the
--dom census run). Run outputs: C:\dev\yt-attempts\home8-stable\
and home8-dom\ on the rig.

Build identity (fresh, this tree): Release app build exit 0
immediately before the attempt; app exe
C:\dev\nct-yt1\src\Nct.Browser.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe
SHA-256 2572621A...99057E (built 2026-12-04 06:43 local,
assemblies rebuilt from current source; the attempt tooling
references exactly this exe path); JavaScriptCore.dll
SHA-256 55FE02DF...84CF41 (the custom build, unchanged from
phase 5). The home8-dom report.json build stamp confirms it:
browser fd02d26, engine 70b61f4, Release, dirty=true,
builtUtc 2026-12-04T12:42:49Z.

Served state: final URL https://www.youtube.com/, title
"YouTube" on both engines, NO consent wall, NO bot block -
the same served state class as phase 5. NCT document size
954,402 bytes (HTTP 200) vs phase 5's 960,201: a different
serving of the same desktop app document (normal YouTube
variance), not a different page state; comparisons below are
made with that variance in view.

Execution - the phase-5 blockers 1-3 are GONE, and the chain
advanced exactly one link on each affected bundle:
- 40 scripts fetched and evaluated (as phase 5); exactly
  TWO threw (phase 5: three).
- Script 6 (ytcsi): NO error - performance.timing (blocker 3)
  no longer throws.
- Script 7 (webcomponents-sd.js, ShadyDOM polyfill): the
  NodeFilter ReferenceError (blocker 2) is gone; the bundle
  now runs further and throws TypeError: undefined is not an
  object (evaluating 'document.implementation.createHTMLDocument')
  - document.implementation / DOMImplementation.createHTMLDocument
  is absent (0 source hits). As in phase 5, whether the dead
  polyfill matters is unverifiable while the construction
  bundle also dies (NCT has native shadow roots).
- Script 27 (base.js, the main app bundle): the
  requestAnimationFrame ReferenceError (blocker 1) is gone;
  the bundle now executes past its rAF use and throws
  ReferenceError: Can't find variable: HTMLTemplateElement.
  Bundle execution aborted there; construction never started.

Construction / DOM outcome - UNCHANGED state, new cause:
- ytd-app present with only its served light children
  (ytd-masthead + skip links); ytd-app NEVER UPGRADED; no
  ytd-page-manager / ytd-browse / ytd-rich-grid-renderer
  created; the static #home-page-skeleton was never replaced
  (179 skeleton-class elements, identical to phase 5).
- DOM census (--dom run): 417 elements / 471 nodes (phase 5:
  419 / 473 - the delta tracks the served-document variance
  above, incl. 39 vs 40 script nodes in the census dump; the
  compare run itself ran 40 scripts).
- Boxed / correspondence (compare run): NCT 205 boxed
  (phase 5: 205), Chrome 200 boxed (phase 5: 201), matched 1
  (phase 5: 1) - the one matched pair is now ytd-masthead
  (id:masthead) at identical geometry on both engines
  (1280x56 at 0,0, IoU 1.0); only-in-NCT 204, only-in-Chrome
  199 (phase 5: 204 / 200 by the same accounting). Verdict
  INCOMPARABLE (exit 2), both sides settled - the captures
  are still different page states (skeleton vs constructed
  app), not a layout mismatch. Document height 12,234,
  identical to phase 5.

Fonts - blocker 6 FIXED on the real page: 135 @font-face
registrations succeeded (Roboto 36, YouTube Sans 99) and ZERO
"did not decode" failures (phase 5: 135 failures, 0 usable).
The exact 135 lines that failed in phase 5 now register.

NEW FIRST BLOCKER (construction path): HTMLTemplateElement
absent - script 27 (base.js) ReferenceError: Can't find
variable: HTMLTemplateElement; 0 source hits for
HTMLTemplateElement, createHTMLDocument or DOMImplementation
in the browser bindings. NOT slot distribution: blocker 5's
cluster is still next-but-one - it remains unexercised on the
real page because definitions still never run (the template
element global is on the construction path before any
definition/upgrade can happen). The script-7
createHTMLDocument failure is the polyfill bundle's new stop,
recorded alongside; which of the two a fix pass takes first
is a consultation question, NOT decided here. No fix was
attempted in this close-out (consultation-gated).

Phase 8 tranche status: COMPLETE as a tranche - blockers
1, 2, 3, 4 (bindings cluster, sections 122-125), 6 (WOFF2/
WOFF1, section 126) and 7 + the @supports half of 8
(sections 127-128) are fixed and now verified on the real
page where the page reaches them; Checks 1898 ok / 0 failed
at production defaults. Remaining open from the phase-5
chain: blocker 5 (slot distribution / shadow-DOM cluster,
consultation-gated), the @container half of blocker 8, and
the NEW blockers recorded above (HTMLTemplateElement;
DOMImplementation.createHTMLDocument).
## Phase 8 - tranche 2: HTMLTemplateElement + DOMImplementation (2026-12-04, worktree C:\dev\nct-yt1, browser b5b53f5 base, NO commit - parent lands)

Part A (section 121 diagnosis and corrections): see the
CORRECTION entry appended to the phase-8 gate record
above. Classification: harness assumption only; no
product code changed for part A. One further harness
correction of the same class was needed to complete the
NCT_FRAG_INDEX=0 gate: section 125's "delivery is not
synchronous" check posted in one Evaluate and asserted
in the next, racing the delivery task against the
assertion Evaluate itself (standalone probe: on a cold
view the delivery lands first in ANY regime; the FI0
suite run resolved the race the other way twice,
deterministically, dying at 1680 ok). The property is
now asserted inside one synchronous script, where a
queued delivery cannot interleave; the property asserted
is unchanged.

Part B - implementation (real semantics, no JS shims):

- Engine (BrowserDocument.cs): template contents live
  in side maps (templateByHost / hostByTemplate) beside
  the shadow maps - contents are NEVER children. The
  rendering rule is the opposite of shadow roots: the
  content is ordinary DOM, parented to the fragment.
  CreateElement auto-attaches a contents fragment for
  template elements; Insert refuses a contents fragment
  as a child; ReleaseDetached cleans the maps.
- Engine (HtmlImport.cs): template children import into
  the contents fragment; the "Template content was
  omitted" diagnostic is gone. ParityChecks' import
  transaction expectation was updated accordingly
  (diagnostics count 2 -> 1) and extended with a
  contents-fragment assertion.
- Native Lexbor shim (nct_lexbor_shim.c; rebuilt
  nctlexbor.dll, SHA-256 91EE17DA...41150): the node
  walk deliberately skipped descending into template
  elements (lexbor keeps the contents in a separate
  fragment), so parsed template contents arrived EMPTY.
  The walk now traverses the template element's content
  fragment as its children, for document and fragment
  parses alike.
- Bindings (DomBindings.cs): HTMLTemplateElement and
  DocumentFragment are real interfaces (prototype
  identity; instanceof via InterfaceHasInstance arms).
  template.content returns the contents fragment wrapper
  (nodeType 11, fragment splice semantics, so
  appendChild(template.content) stamps the content).
  Insertions into a template redirect to its contents,
  with adoption on insertion; innerHTML / textContent /
  clone operate on the contents for templates; deep
  clone clones the contents into the clone's fresh
  fragment. Inertness: content is unreachable from the
  document tree - content scripts do not execute,
  content produces no layout fragments, and elements
  inside content are not upgraded; the UA sheet's
  template{display:none} covers the host element.
- document.implementation: a stable per-document
  DOMImplementation object; hasFeature returns true
  (modern spec); createDocumentType returns a
  DocumentType object (recorded deviation: a plain JS
  object carrying DocumentType.prototype, not a facade
  node). createHTMLDocument(title?) returns an
  independent detached document (html / head / body; a
  title element only when an argument is given) with
  its own implementation object and createElement /
  createElementNS / createTextNode / createComment /
  createDocumentFragment / importNode / adoptNode /
  getElementById.
- Cross-document operations: importNode / adoptNode on
  the main document as well, via shared ImportNodeCore /
  AdoptNodeCore; adoption re-keys the subtree.
  Recorded deviations: detached documents share the
  page's facade store - cross-document identity is
  JS-object level, and importNode clones facade nodes
  rather than re-parenting foreign ones; template
  contents' ownerDocument resolves through the host;
  elements inserted into a detached (non-connected)
  subtree do not upgrade until they enter a connected
  context.
- PRODUCT DEFECT found by section 129 and fixed: an
  element that was wrapped before its definition
  registered, while sitting in inert content, was
  unreachable by the define sweep and never upgraded on
  insertion (the mutation handler only fired callbacks
  for already-customized nodes).
  OnDocumentMutatedForCustomElements now runs an
  upgrade pass when a subtree enters a connected
  context (connectedCallback fires inside the upgrade;
  the callback pass then skips just-upgraded nodes - no
  double-fire; probe-verified ctor=1, conn=1, exactly
  once).

Checks section 129 (28 checks, after section 128):
interface identity, content fragment identity and
nodeType, content-not-children plus
document-unreachability, script inertness, no layout
fragments for content, sibling rendering, inert wrap
(no constructor or callbacks), stamping (granular:
children inserted / content emptied / lifecycle exactly
once at stamping / the stamped script does not run),
clone deep and shallow, template innerHTML and
textContent, appendChild into a template,
ownerDocument, implementation stability and hasFeature,
createHTMLDocument structure / title / no-title,
detached-document independence, createDocumentType,
importNode deep and shallow, importNode of a template,
adoptNode in both directions, the advisor's named test
(a template built in a detached document, then
importNode, then stamping: no premature constructor or
connectedCallback, lifecycle exactly at stamping, the
content renders), and adoptNode of a detached template.

Gates (final tree; Checks exe
C:\dev\nct-yt1\src\Nct.Browser.Checks\bin\Debug\net10.0\Nct.Browser.Checks.exe,
apphost SHA-256 E0677712...D1; Checks DLL 638A44D4...;
Core DLL EBABDF46...32B; JavaScriptCore.dll
55FE02DF...57584CF41):

- Production defaults: 1939 ok / 0 failed (1898
  tranche-1 baseline + 13 section-121 delta + 28
  section 129).
- Three-opt-out (OWNER_PUMP / SNAPSHOT_PAINT /
  OWNER_INPUT = 0): 1937 ok / 0 failed.
- NCT_FRAG_INDEX=0: 1939 ok / 0 failed (section 121:
  46 checks; section 129: 28).
- Four-opt-out: 1937 ok / 0 failed.
- ParityChecks: exit 0.

Close-out - instrumented YouTube re-attempts (Release
app exe SHA-256 CD54F3A4...5293, UA pinned on both
engines, 1280x800, stable settle; outputs
C:\dev\yt-attempts\home-t2\, watch-t2\, home-t2-dom\):

Homepage:

- Script throws: 1 (tranche-1 close-out: 2 of 40).
  Script 27 (base.js) now executes past
  HTMLTemplateElement to completion - the tranche-1
  first blocker is FIXED on the real page. The polyfill
  bundle (script 7) gets past
  document.implementation.createHTMLDocument - the
  tranche-2 second target, FIXED - and now throws
  ReferenceError: Can't find variable: MouseEvent.
- ShadyDOM (the advisor's question): the page's own
  inline configuration sets window.ShadyDOM =
  {force:true, preferPerformance:true, noPatch:true} -
  YouTube FORCES the ShadyDOM polyfill path even when
  native shadow roots are available. The polyfill
  bundle is therefore on the construction path; NCT's
  native shadow implementation is not what this page
  exercises.
- Construction outcome UNCHANGED: ytd-app never
  upgraded, no ytd-page-manager / ytd-browse created,
  the static skeleton never replaced. Correspondence
  identical to tranche 1: NCT 205 boxed, Chrome 200
  boxed, matched 1 (ytd-masthead), only-in-NCT 204 /
  only-in-Chrome 199, verdict INCOMPARABLE - still
  different page states, not a layout mismatch. With
  base.js clean, the evidence points at the forced
  polyfill bundle's death as the construction blocker:
  NEW FIRST BLOCKER = the missing UI event constructors
  (MouseEvent first; KeyboardEvent also absent -
  probe-verified; Event and CustomEvent exist).

Watch (aqz-KE-bpKQ):

- Script throws: 3. Script 7: MouseEvent, as above.
  Script 36: TypeError: window.matchMedia is not a
  function (matchMedia absent entirely). Script 25 (the
  player bundle): the previously UNATTRIBUTED throw is
  now attributed - playerBootstrap -> create -> the
  player's createElement chain (player base.js line
  7001) -> document.createElementNS works, but the SVG
  <use> construction calls setAttributeNS, which NCT
  does not implement (probe: typeof
  element.setAttributeNS === 'undefined'; the call
  throws TypeError). Also noted on the same probe:
  element namespaceURI reads undefined.
- Correspondence: NCT 30 boxed vs Chrome 3281 boxed,
  matched 6, only-in-NCT 19 / only-in-Chrome 3270,
  verdict INCOMPARABLE (the player bootstrap is dead in
  NCT).

Tranche-3 candidates named by this close-out (not built
here): the UI event constructors (MouseEvent /
KeyboardEvent family), window.matchMedia, and
setAttributeNS (with the namespace surface generally:
getAttributeNS, namespaceURI).

## Phase 8 - tranche 3: UI event constructors, matchMedia, namespace attribute surface (2026-12-04, worktree C:\dev\nct-yt1, browser aa3d147 base, NO commit - parent lands)

All three items named by the tranche-2 close-out.
Checks were written fail-first (the pre-implementation
run passed everything before section 130 and halted at
"130: the UI event constructor family exists").

Item 1 - UI event constructors (Checks section 130,
18 checks). UIEvent / MouseEvent / PointerEvent /
KeyboardEvent / FocusEvent / WheelEvent / InputEvent /
CompositionEvent are real host-class interfaces over
the existing EventState machinery: one state record
gained a Kind tag plus the per-kind fields, each kind
has its own class beside the Event class, construction
dispatches on the kind (init dictionaries parsed per
kind: client/screen coordinates, button/buttons,
relatedTarget, modifier state via getModifierState;
key/code/location/repeat/isComposing; deltaX/Y/Z and
deltaMode; data/inputType/isComposing), and the
Symbol.hasInstance switch gained an arm per kind.
Prototype chains run MouseEvent -> UIEvent -> Event
(PointerEvent -> MouseEvent; KeyboardEvent / FocusEvent
/ WheelEvent / InputEvent / CompositionEvent ->
UIEvent), instanceof holds across the chain, and
constructed events flow through the existing dispatch
path with their init defaults. PointerEvent fell out
of the MouseEvent shape (pointerId / pointerType /
isPrimary added) and is included, not deferred.
Recorded deviations: InputEvent carries no
dataTransfer; KeyboardEvent carries no legacy
charCode / keyCode. WheelEvent is construction-only
here, as tasked - wheel DISPATCH integration belongs
to the DOM-events programme and is not pre-empted.

Item 2 - window.matchMedia (Checks section 131,
9 checks). MediaQueryList reuses the engine's ONE
media evaluator: the query is parsed by
CssStylesheetParser.TryParseMediaCondition and
evaluated by CssMediaContext against the live
viewport - the same code the cascade's @media uses;
no second evaluator exists. `matches` is read live on
every access; `media` returns the query string;
change events (a MediaQueryListEvent interface with
media / matches) are delivered from
NotifyLayoutChanged when an evaluation flips:
exactly one event per boundary crossing, none for a
resize that does not cross, removed listeners receive
nothing while `matches` still tracks. Two defects
were found by the checks and fixed during the item:
(a) onchange fired after addEventListener listeners
regardless of registration order - the handler store
is now ONE ordered list in which the onchange entry
sits at its set time, so delivery order is
registration order across both kinds; (b) the legacy
addListener was wired to the two-argument
addEventListener handler, whose arity check silently
skipped the one-argument legacy call - addListener /
removeListener now have dedicated one-argument entry
points (type implicitly "change"). Recorded
deviations: MediaQueryList.dispatchEvent delivers to
its own listeners but does not set the event's
target / currentTarget (those are node-shaped in
these bindings); the evaluator's feature set is the
width/height family, so e.g. orientation queries
evaluate false - pre-existing evaluator scope, not a
tranche-3 fork.

Item 3 - namespace attribute surface (Checks section
132, 13 checks). Engine (BrowserDocument.cs):
namespaced attributes are stored under U+0001-encoded
keys (namespace, localName, prefix) beside the plain
qualified-name entries; Node.GetAttribute falls back
to NS entries by qualified name, so plain-name
consumers (SvgPainter's GetAttribute("xlink:href"))
resolve namespaced values; the Attributes snapshot
excludes encoded keys; SetAttributeNS replaces the
same (namespace, localName) pair regardless of prefix
and records the mutation under the qualified name.
Bindings: setAttributeNS / getAttributeNS /
hasAttributeNS / removeAttributeNS /
getAttributeNodeNS / setAttributeNodeNS on Element,
Attr host objects (name / value / namespaceURI /
prefix / localName / ownerElement, value writes
through to the store), document.createAttribute /
createAttributeNS, and DOM validate-and-extract for
qualified names (InvalidCharacterError /
NamespaceError, including the xml / xmlns namespace
rules; a null or empty namespace takes the plain
path). Element namespaceURI / prefix / localName now
read from the store: parsed SVG elements carry the
SVG namespace and their local name, HTML elements
read the XHTML namespace, localName is lowercased for
HTML-namespace elements. The section's fixture builds
an SVG <use> end to end (createElementNS + setAttributeNS
xlink:href): it joins the tree, lays out, and the href
resolves through the plain-name lookup. Recorded
deviations: element.prefix reads null always (the
store keeps local names only; createElementNS strips
prefixes at creation - pre-existing); createElementNS
with an empty namespace reads namespaceURI as the
XHTML namespace (the store cannot distinguish the two
creations).

Gates (final tree; Checks exe
C:\dev\nct-yt1\src\Nct.Browser.Checks\bin\Debug\net10.0\Nct.Browser.Checks.exe,
apphost SHA-256 99BFF433...E1CA12; JavaScriptCore.dll
55FE02DF...57584CF41):

- Production defaults: 1979 ok / 0 failed (1939
  tranche-2 baseline + 40 new: section 130 = 18,
  section 131 = 9, section 132 = 13; per-section
  counts verified in the gate log, sections 121 = 46
  and 129 = 28 unchanged).
- Three-opt-out (OWNER_PUMP / SNAPSHOT_PAINT /
  OWNER_INPUT = 0): 1977 ok / 0 failed (the standing
  -2 regime delta).
- ParityChecks: exit 0.

Close-out - instrumented YouTube re-attempts (Release
app exe SHA-256 2D27307D...F17840, freshly built from
the tranche-3 tree; UA pinned on both engines,
1280x800, stable settle; outputs
C:\dev\yt-attempts\home-t3\, watch-t3\, home-t3-dom\,
watch-t3-dom\):

Homepage (39 scripts served this run; 40 in tranche 2
- serving variance):

- Script throws: 2 (tranche 2: 1 of 40) - but both
  moved DEEPER, and the tranche-2 throw is gone.
  Script 7 (webcomponents-sd.js, the forced ShadyDOM
  polyfill bundle) passes MouseEvent - tranche-3
  item 1 FIXED on the real page - and now dies at
  TypeError: undefined is not an object (evaluating
  'b.prototype'). Script 26 (a later bundle) now
  reaches the same shape of failure ('e.prototype').
- Identification of the script-7 failure, from the
  served bundle's own source (webcomponents-sd.vflset,
  desktop build 83407742): its interface patch table
  calls the patcher on window.HTMLSlotElement
  UNGUARDED (neighbouring entries are guarded with
  `window.HTMLSlotElement?null:...`; the patch call
  `N(a,M.HTMLSlotElement)` is not). NCT exposes no
  HTMLSlotElement global at all (the bindings contain
  no occurrence of the name), so the patcher reads
  .prototype of undefined - the exact error observed.
  Script 26's specific global is NOT identified; the
  error shape is the same.
- Construction outcome UNCHANGED: the DOM census
  finds 0 ytd-* elements (tranche 2 also 0); ytd-app
  never upgraded. Correspondence: NCT 205 boxed,
  Chrome 201 boxed, matched 1, only-in-NCT 204 /
  only-in-Chrome 200, verdict INCOMPARABLE - still
  the served skeleton vs the constructed app.

Watch (aqz-KE-bpKQ; 49 scripts, as tranche 2):

- Script throws: 2 (tranche 2: 3). Script 36's
  window.matchMedia throw is GONE - item 2 FIXED on
  the real page. The player bundle (script 25) no
  longer aborts in its createElement / setAttributeNS
  path - item 3 FIXED on the real page: it now
  executes to player base.js line 6016 (function yAa,
  player_es6_tcl build) before throwing an Error
  whose message the harness's exception
  stringification does not surface (it prints the
  stack head only). Script 7 dies as on the homepage.
- Correspondence: NCT boxed 30 -> 41, Chrome 3281 ->
  3299, matched 6 -> 7 (4 ambiguous in both runs),
  verdict INCOMPARABLE. The element growth is the
  player bootstrap getting further before it dies;
  the DOM census still finds 0 ytd-* renderers.

NEW FIRST BLOCKER: missing interface globals that
the forced polyfill patches unconditionally -
HTMLSlotElement identified by name (bundle source +
bindings evidence); the family plausibly has further
unidentified members (script 26). Size judgement:
SMALL as a surface item - expose the missing
interface objects as patchable constructors in the
bindings' interface table. What it unlocks is the
standing cluster, and the distinction matters: once
the polyfill installs, construction exercises
ShadyDOM's slot distribution and patching semantics
against our DOM, which remains the consultation-gated
cluster-opening item (slot distribution). The
blocker itself is not the cluster; it is the door
to it.

## Phase 8 - tranche 4: missing-interface census + exposure (2026-12-04, worktree C:\dev\nct-yt1, browser 9a12c1c base, NO commit - parent lands)

### Part A - census (evidence first)

Method: (1) the patch table and global references were
extracted from the served bundles themselves
(C:\dev\yt4-bundles\: webcomponents-sd.js desktop build
83407742, base.js POLYMER build ytmainappweb
.base_module_set.en_US.wxh6OQFZMuo, kevlar-base.js
ytmainappweb.kevlar_base.en_US.0b7WYLmuZlQ - YouTube
serves BOTH base builds across runs, so every bisection
result names its build; scheduler.js, spf.js,
network.js and the two large inline bundles were also
swept); (2) every candidate was probed against NCT's
window in a harness page (typeof === 'undefined');
(3) script 7's death order and script 26's failure were
established by stub progression - exposing candidates
one at a time in a harness context and observing which
throw surfaces next.

CORRECTION to the tranche-3 close-out: its attribution
of script 7's death to HTMLSlotElement alone was the
bundle-source read; the stub progression on the
downloaded build shows the FIRST hard deaths are
CDATASection, then Window, with HTMLSlotElement behind
them. All three are unguarded patch-table entries and
all three were blockers; the tranche-3 identification
of the family and its size judgement stand.

Script 7 (webcomponents-sd.js) - the patch table M,
read from the bundle: EventTarget, Node, Text, Comment,
CDATASection, ProcessingInstruction, Element,
HTMLElement, HTMLSlotElement, DocumentFragment,
Document, Window, CharacterData, XMLHttpRequest. Of
these NCT already exposed all but four. Missing,
load-time, UNGUARDED, in death order:

1. CDATASection - REFERENCED (patch target: the
   install loop does Object.create(b.prototype) over
   ["Text","Comment","CDATASection",
   "ProcessingInstruction"] with no guard). Death 1:
   TypeError: undefined is not an object (evaluating
   'b.prototype') - the exact error the real page
   reported in tranche 3.
2. ProcessingInstruction - REFERENCED (same loop).
   Death 2, same shape.
3. Window - REFERENCED (patch target: the installer
   calls E(Window.prototype, ["dispatchEvent",
   "addEventListener","removeEventListener"]) and the
   capture-listener installer Gb() reads the saved
   natives back as window.__shady_native_addEventListener
   etc.). Death 3: ReferenceError: Can't find variable:
   Window. Stub evidence adds a binding constraint: a
   FAKE Window object is not enough - with one, install
   proceeded and then died at 'window.__shady_native_
   addEventListener is not a function', because the
   polyfill saves the natives onto the prototype it
   patches and reads them back through the window.
   Window.prototype must therefore be the real global
   object's prototype (in window's own chain).
4. HTMLSlotElement - REFERENCED (patch target
   M.HTMLSlotElement, applied by the table walker).
   Behind deaths 1-3 in this build; the tranche-3
   record stands as the same family's identification.
5. CustomElementRegistry - REFERENCED, unguarded:
   the bundle ends its define-wrap with
   Object.defineProperty(window.CustomElementRegistry
   .prototype, "define", {value: bd, configurable:
   true}) immediately after assigning
   window.customElements.define = bd. Existence is
   required; coherence requires the registry object's
   prototype to BE CustomElementRegistry.prototype, so
   the two assignments describe one method.

Guarded in script 7 (absence SAFE, not blockers):
window.CSS (feature detection: !window.CSS ||
!CSS.supports || ... selects the no-native-CSS path).

Kevlar build (the other served base variant) -
class definitions carry decorator metadata
_.K("design:type", HTMLDivElement) as BARE identifier
references evaluated at definition time: a missing
global is a ReferenceError during script evaluation,
not a deferred failure. CONFIRMED by run: with only
CDATASection/ProcessingInstruction stubbed, the kevlar
run died 'script 27: ReferenceError: Can't find
variable: HTMLDivElement' after partial construction
(element census 433 -> 596). REFERENCED (metadata
values; not instantiated, not subclassed) counts in
kevlar-base.js: HTMLDivElement 21, HTMLImageElement
21, HTMLInputElement 10, HTMLTemplateElement 7
(already exposed), HTMLButtonElement 5,
HTMLAnchorElement 5, HTMLIFrameElement 5,
HTMLTextAreaElement 5, HTMLCanvasElement 4,
HTMLSelectElement 3, HTMLFormElement 2,
HTMLFencedFrameElement 2, HTMLVideoElement 1,
HTMLOptionElement 1, HTMLUnknownElement 1,
HTMLStyleElement 1, HTMLLinkElement 1.

Kevlar also: DOMException INSTANTIATED on a deferred
path (new DOMException(message, name) in the abort
machinery); CSS guard-referenced at load (typeof CSS
!== "undefined" && CSS.supports?.(...); !window.CSS
|| !CSS.supports || ...) with ONE deferred unguarded
call, CSS.escape(id) inside a query helper.

Polymer build (base.js): NO HTMLSlotElement reference
in any spelling, and no load-time bare interface
references at all. Its missing-interface references
are DEFERRED only: instanceof HTMLIFrameElement (3x)
and instanceof HTMLScriptElement (1x) inside
functions; instanceof DOMException inside a catch in
the storage-availability probe.

Script 26 - CONCLUSION: there is no distinct missing
interface in base.js. Its failure is the bundle's
polyfill-availability / retry complex: the registry
tests webcomponents availability as
typeof ShadyDOM?.Wrapper === "function" (plus the
custom-elements es5 adapter, Element.prototype
.animate, fetch, IntersectionObserver); on failure it
retries by re-loading webcomponents-sd.js through a
dynamically inserted script element and eventually
raises 'Required polyfill unavailable after retry'. A
harness run with an unhandledrejection listener
captured a rejection whose stack is confined to that
machinery (KT6/lVX/GJ6 in the polymer build), and in
stub runs where script 7 progressed past its first
deaths, script 26 threw nothing. The synchronous
'e.prototype' diagnostic appears and disappears
between runs - reporting variance of the same failure,
not a second missing global. Residual uncertainty,
recorded honestly: the exact minified throw site
inside the retry path was not isolated; the
conclusion rests on the rejection-stack evidence, the
source read of the availability test, and the stub
runs.

scheduler.js / network.js: no interface references.
spf.js: globalThis.trustedTypes, guarded
(if (!ma) return null) - absence safe. The two large
inline bundles: no references to any missing
interface.

Probed ABSENT in NCT but NOT referenced by any served
bundle (out of this tranche's scope by the census
rule; recorded so the absence is a decision, not an
oversight): Attr, NamedNodeMap, DOMTokenList,
CSSStyleDeclaration (all exist as host classes
internally; no global constructor), SVGElement and
the SVG interface family, Range, Selection, DOMParser,
XMLSerializer, the XPath family, indexedDB /
IDBKeyRange, MediaSource / ManagedMediaSource,
Worker, PerformanceObserver, ErrorEvent.

Architectural facts the exposure had to fit (measured
in the harness, not assumed): NCT's node wrappers are
JSClass objects whose JS prototype is Object.prototype
directly - Object.getPrototypeOf(element) is NOT any
interface prototype, and Element.prototype carries no
own appendChild. Interface prototype objects are
identity shells: instanceof resolves through a
name-based Symbol.hasInstance predicate, and members
are host-dispatched from the wrapper class's static
tables. 'Expose the real interface' in these bindings
therefore means: the constructor global exists with
the correct prototype chain AMONG the interface
objects, instanceof resolves for real nodes, members
page code calls are host-dispatched per node kind
(the template.content pattern), and the prototype
objects tolerate assignment/wrapping. Recorded
standing deviation (pre-existing, NOT introduced or
fixed here): because wrappers do not inherit the
interface prototypes, a script's patch ON a prototype
(e.g. the polyfill's wrapped appendChild) is stored
and readable but is not in any wrapper's lookup chain;
the polyfill's prototype patches are tolerated, not
yet effective. That is the wrapper-inheritance
question, separate from interface existence, and it
bounds what Part C can show.

### Part B - exposure (Checks section 133, 22 checks)

All in DomBindings.cs (browser repo only; no engine
change). The bindings' interface pattern is followed
throughout: MakeInterface for the constructor global +
prototype shell, the name-based Symbol.hasInstance
predicate for instanceof, host dispatch for members.

- CDATASection (parent Text.prototype) and
  ProcessingInstruction (parent CharacterData.prototype):
  patchable shells, Illegal constructors. instanceof is
  never true for an engine node - the DOM model has no
  such node kinds. Deviation recorded per Part A.
- Window (parent EventTarget.prototype): constructor
  global + prototype chain among the interface objects;
  the hasInstance predicate resolves the global object
  as a Window. The prototype CANNOT be placed in the
  global object's own chain on this JSC build - measured,
  not assumed: JSObjectSetPrototype on the global object
  is a silent no-op and Object.setPrototypeOf(window, ...)
  throws 'Cannot set prototype of immutable prototype
  object'. Consequence in Part C.
- HTMLSlotElement (parent HTMLElement.prototype) with
  real members, host-dispatched like template.content:
  `name` get/set reflects the name attribute (slot
  elements only; every other element kind keeps its
  pre-tranche undefined, so nothing else moved);
  assignedNodes() / assignedElements() return empty
  arrays; assignedSlot reads null on Element and Text
  wrappers. Interface-present, distribution-absent -
  distribution remains the consultation-gated cluster
  and was NOT built.
- The HTML*Element family for every element kind the
  engine creates (a tag->interface table of 65
  interfaces, HTMLMediaElement parenting Audio/Video):
  instanceof resolves per tag for real elements;
  HTMLUnknownElement implements the standard's
  create-an-element rule (HTML-namespace element, tag
  in no known set, not a valid custom element name,
  not customized). HTMLFencedFrameElement is a shell
  (kevlar metadata reference; no fenced-frame element
  kind exists - <fencedframe> resolves to
  HTMLUnknownElement, and the checks assert exactly
  that).
- CustomElementRegistry (Illegal): the registry
  object's prototype is set to
  CustomElementRegistry.prototype, so the bundle's two
  assignments (customElements.define = bd and
  defineProperty(CustomElementRegistry.prototype,
  'define')) describe one method on one chain;
  customElements instanceof CustomElementRegistry
  resolves by the ordinary prototype walk. The registry
  still defines and upgrades (checks).
- DOMException: a REAL constructible - the one census
  interface page code instantiates. Instances are
  objects built on DOMException.prototype (whose
  prototype is Error.prototype) carrying message /
  name / legacy code; the 25 legacy code constants sit
  on constructor and prototype; instanceof resolves
  against both DOMException and Error. Recorded
  deviation: instances carry no Error stack, and
  NCT's own host-thrown named errors are separate
  objects that do not resolve as DOMException.
- CSS namespace object: `escape` implemented to the
  CSSOM algorithm (a pure function - real semantics);
  `supports` deliberately ABSENT: every load-path use
  in the bundles is a feature-detection guard written
  to handle exactly that absence, and a fabricated
  supports would assert cascade knowledge the engine
  does not have in that form. The one deferred
  unguarded call (CSS.escape in a query helper) now
  works.
- Census amendments found by the close-out attempts
  and exposed in the same tranche: AbstractRange +
  Range (shells on the Object chain; no createRange,
  no boundary-point machinery - interface-present,
  range-machinery-absent) after home-t4's kevlar build
  (dj9j8Ua1l2Y) died evaluating a bare Range reference;
  AnimationEvent as a REAL event interface on the
  tranche-3 pattern (EventState kind, init dictionary
  animationName / elapsedTime / pseudoElement, parent
  Event.prototype per spec; construction-only - NCT
  fires no CSS animation events) after home-t4b and
  watch-t4 died on its bare metadata reference. A
  family sweep for other event interfaces
  (TransitionEvent, ErrorEvent, MessageEvent,
  ProgressEvent, PopStateEvent) found no other bare
  references in the downloaded bundles.

Checks section 133 (22 checks): per exposed interface -
existence, prototype chain, instanceof on real
elements, illegal-constructor throws, patch tolerance
(a script-assigned prototype member is stored and
invoked through the prototype; defineProperty on
Window.prototype stores on the prototype object),
slot name reflection + honest assigned* emptiness,
DOMException construction, CSS.escape cases, the
registry still upgrading, the Range chain, and
AnimationEvent construction.

Gates (final tree; Checks exe
C:\dev\nct-yt1\src\Nct.Browser.Checks\bin\Debug\net10.0\
Nct.Browser.Checks.exe, apphost SHA-256 939D9768...A73375;
JavaScriptCore.dll 55FE02DF...57584CF41):

- Production defaults: 2001 ok / 0 failed (1979
  tranche-3 baseline + 22 new, all in section 133).
- Three-opt-out (OWNER_PUMP / SNAPSHOT_PAINT /
  OWNER_INPUT = 0): 1999 ok / 0 failed (the standing
  -2 regime delta).
- ParityChecks: exit 0 (exe SHA-256 C3DD9785...8E7).

### Part C - close-out (instrumented re-attempts,
Release app freshly built from the tranche-4 tree;
app apphost SHA-256 5DF5F03D...B72ED, Nct.Browser.Core.dll
F6202FE7...2E6FC in the app output; UA pinned,
1280x800, stable settle; outputs
C:\dev\yt-attempts\home-t4*, watch-t4*)

Homepage (three runs - home-t4, home-t4b, home-t4c -
because YouTube served different builds across them):

- Script 7 (webcomponents-sd.js): the patch table now
  PASSES - no throw at CDATASection, Processing
  Instruction, Window or HTMLSlotElement in any run.
  The bundle dies one step later, inside its own
  installer: Gb() calls
  window.__shady_native_addEventListener(...) and it
  is not a function. The polyfill does NOT install.
- The base bundle's interface deaths are GONE in the
  final run: home-t4 (kevlar dj9j8Ua1l2Y) died on
  Range, home-t4b on AnimationEvent - both exposed
  under Part B's amendments - and home-t4c threw
  NOTHING outside script 7. The missing-interface
  family the census defined is closed for every build
  served during the tranche.
- Construction outcome UNCHANGED, and the reason is
  now precise: with the polyfill dead at Gb, ytd-app
  never upgrades and the DOM census still finds 0
  ytd-* renderers. home-t4c correspondence: NCT 205
  boxed, Chrome 200, matched 1, only-in-NCT 204 /
  only-in-Chrome 199, verdict INCOMPARABLE (home-t4's
  kevlar run boxed 249 NCT elements - partial class
  evaluation before the Range death; the variance is
  serving-side, recorded per run in the attempt dirs).

Watch (aqz-KE-bpKQ; watch-t4, watch-t4b):

- Script 7 dies at Gb, as on the homepage. Script 36's
  AnimationEvent death (watch-t4) is gone in watch-t4b.
  The player bundle (script 25) still throws the
  stack-only error (V7a, player_es6 build 05692067,
  base.js:5670:42; tranche 3 saw the same shape as
  yAa at 6016 in its build) - the harness's exception
  stringification surfaces no message, so no interface
  is evidenced there; it is NOT a census item.
- Correspondence (watch-t4b): NCT 85 boxed (tranche
  3: 41), Chrome 3302, matched 6 with 4 ambiguous,
  verdict INCOMPARABLE. The player bootstrap's DOM
  growth continues; 0 ytd-* renderers.

NEW FIRST BLOCKER: the polyfill installer's Gb step -
an ENGINE-EMBEDDING item, not an interface item. Its
anatomy, all measured in this tranche: (1) the
installer saves natives only from own descriptors on
the interface prototypes (E reads
Object.getOwnPropertyDescriptor(proto, name) and
tolerates absence); NCT's EventTarget.prototype
carries no descriptors - the methods are
host-dispatched from the wrapper classes and the
global's own properties - so nothing is saved even
onto the prototype; (2) Gb then reads the saved
native through `window`, and this JavaScriptCore
build's global object has an immutable [[Prototype]]
(setPrototypeOf throws; the C-API call no-ops), so
window can never inherit EventTarget.prototype or
Window.prototype and the read can never resolve.
What the polyfill itself would call next is also
known from its source: its distribution machinery
runs in JS over document.createTreeWalker, Mutation
Observer and createHTMLDocument (all present since
tranches 1-2) - but its patched prototype methods
only take effect if NCT's wrappers actually inherit
the interface prototypes, which today they do not
(the standing deviation recorded in Part A).
Size judgement: LARGE and cluster-opening. The fix
is realm construction in the JSC embedding (a global
object born with the Window -> EventTarget chain)
together with the wrapper-inheritance question -
the same architectural ground the slot-distribution
consultation was already circling, since patched
prototypes that no object inherits cannot distribute
anything. Under the proportionate-consultation rule
this is a full-design-discussion item BEFORE any
building; it is recorded here as the door the
programme now stands at, and nothing in this tranche
pre-empts it.


---

## BROWSING-CONTEXT INVENTORY (evidence only, 2026-12-04)

Measured current state of nested browsing contexts, taken against
browser main 7845e08 / engine 3921dd0 (worktree C:\dev\nct-yt1).
No implementation was changed for this inventory. Every row cites
source (file:line in the landed tree) plus, where marked [probe],
an empirical result from the fixtures in C:\dev\bc-fixtures and
C:\dev\bc-fixtures-b (outputs in C:\dev\bc-results: report.json,
diagnostics.txt, dom.txt, nct-dump.json, shot.png; Release app
built from this tree, --headless --settle stable, 1024x768,
parent at http://127.0.0.1:8931/parent.html, cross-origin child
at http://127.0.0.1:8932/xchild.html - a different port is a
different origin under PageOrigin). This section is the input to
the browsing-context architecture consultation the programme
charter already schedules early (see the standing note at the
top of this ledger: consult before the child-frame
implementation is extended substantially).

### 1. Document / frame model

- The ENGINE has no frame concept. An iframe is an ordinary
  element in the parent's BrowserDocument; box generation treats
  it as a REPLACED LEAF (with canvas and svg): content is "painted
  by the host, never walked as layout boxes", sized from the
  width/height attributes with the 300x150 default object size
  (engine BoxGeneration.cs:235-243). Engine ParityChecks proves
  the leaf sizing in isolation (200x80 from attributes,
  ParityChecks Program.cs:151).
- The HOST model is a "pilot": PageContext.ChildFrame
  (src/Nct.Browser.Rendering/PageContext.cs:25-35) is a plain
  record - Uri, Document (a separate BrowserDocument), Sheets,
  Styles, Layout, ContentRect. The parent PageContext holds them
  in ChildFrames, a Dictionary<string, ChildFrame> keyed by
  iframe node id, alongside FrameDiagnostics, FramesTask and
  FrameRevision/LaidOutFrameRevision (PageContext.cs:292-299).
- A child is NOT a PageContext. It has no JsEngine, no
  JsExecutionOwner, no capabilities, no navigation/history
  state, no CommittedState (census of every ChildFrame reference
  in src: collection, layout, paint, disposal, and the Checks -
  nothing else touches it).
- A child has NO JavaScript realm at all. Engines are created
  only for the top context (BrowserPageView.EnsureEngine,
  BrowserPageView.cs:3103-3107, which also creates its owner);
  RunScriptsAsync operates on the current context's document
  only (BrowserPageView.cs:2681-2687). No code path creates an
  engine, a context group or a global object for a child.
- Collection: BrowserPageView.StartFrameCollection
  (BrowserPageView.cs:1049-1097) has exactly ONE caller - the
  navigation pipeline (BrowserPageView.cs:638), before the
  script stage. It scans the top document for iframe elements
  with a non-empty src, and fetches each on a background task
  (context.FramesTask, which the headless settle counts as a
  pending resource) through the parent's checked transport
  (FetchCheckedAsync with PageNetworkPolicy.Check per hop and
  the address gate), parses the bytes into a child
  BrowserDocument, and collects the child's stylesheets
  (CollectChildSheetsAsync, style elements + linked sheets).

### 2. Lifecycle

- Initial load: present, for STATIC parse-time iframes with a
  src only (see collection above).
- srcdoc: ABSENT. Zero occurrences of "srcdoc" in product
  source (browser src + engine). The IDL attribute does not
  exist [probe: 'srcdoc' in el === false, el.srcdoc ===
  undefined], collection never targets a srcdoc iframe, and its
  content never renders [probe: srcdoc band of the screenshot
  is page white].
- about:blank initial document: ABSENT as a concept. An iframe
  without src gets no ChildFrame and no document object of any
  kind; its contentDocument reads null (not an empty Document)
  [probe].
- Navigation inside a frame: ABSENT. There is no per-frame
  navigation pipeline, location or history; ChildFrame.Uri is
  written once at collection. Child link activation cannot
  occur (children have no script or input surface at all).
- Dynamic insertion / src mutation: ABSENT. Collection runs
  once per parent navigation from a single call site; nothing
  re-scans on DOM mutation. [probe: a script-created iframe
  with a valid same-origin src is never loaded or painted -
  its band stays page white - though it does appear in the
  capture's frames list as an embedding element.]
- Frame removal: PARTIAL, by inspection only. Entries are
  pruned only when the whole PageContext is disposed
  (PageContext.cs:588, ChildFrames.Clear() in Dispose). If the
  iframe element leaves the DOM, LayoutChildFrames finds no
  fragment for the node id and sets frame.Layout = null
  (BrowserPageView.cs:1140), so it stops painting, but the
  entry and its document persist for the context's lifetime.
  No Checks cover removal.
- Iframe load events: ABSENT. No load/onload dispatch to
  iframe elements exists anywhere in src (grep over the tree).
- Nested frames: ABSENT. Collection scans only the top
  document; a child's own iframes are never collected.
  [probe: the grandchild area of the painted child shows the
  child's green, not the grandchild's blue.]
- sandbox / allow / referrerpolicy / loading attributes:
  ABSENT (no occurrences as attribute concepts in source).

### 3. Cross-frame surface (script-visible)

- contentDocument / contentWindow: one getter serves both
  (DomBindings.cs:4559-4560 property table; GetIframeRealm,
  DomBindings.cs:4686-4698): null on iframe elements,
  undefined on everything else - for EVERY iframe regardless of
  origin or load state [probe: same-origin, srcdoc, no-src,
  cross-origin and dynamic iframes all read null]. Checks
  section 78 pins this as intended pilot behaviour.
- window.frames / window.parent / window.top are all the
  window itself (DomBindings.cs:1166-1172, installed as
  same-realm aliases for a top-level page). frames.length
  reads undefined [probe]; there is no indexed frame access.
- window.postMessage is same-realm self-post only
  (DomBindings.cs:13791-13812): data through JSON
  serialization (the legacy path recorded in tranche 1), a
  message event whose origin is the page's own serialized
  origin and whose source is the window. The code comment
  defers cross-frame delivery to the frame-realm design.
  MessageChannel/MessagePort (tranche 1, section 125) are
  likewise same-realm only.
- Origin computation: PageOrigin (src/Nct.Browser.Rendering/
  PageOrigin.cs) computes a (scheme, host, effective port)
  tuple with WHATWG host canonicalization; Of() returns null
  for non-http(s) or hostless URLs and SameOrigin fails closed
  (a URL without an origin is never same-origin, even with
  itself). Per-frame origins are computed ONLY transiently, at
  collection time, for the load gate: before the fetch and on
  every redirect hop, a non-same-origin target is refused with
  a diagnostic and a cross-origin redirect throws
  (BrowserPageView.cs:1066-1079). No origin is stored on
  ChildFrame, exposed to script, or attached to any per-frame
  object - there is no per-frame object to attach it to.

### 4. Layout / paint

- Child layout runs INSIDE the parent's Relayout:
  LayoutChildFrames (BrowserPageView.cs:1128-1166) finds the
  iframe's fragment in the parent's fresh layout, takes its
  ContentBox as the child's viewport (ChildFrame.ContentRect),
  runs the child's full cascade against a CssMediaContext of
  the content box, then BoxGeneration + DocumentLayout at that
  size, and stores Styles/Layout on the ChildFrame (assigned
  as a pair once both have computed). A child cascade/layout
  exception becomes a diagnostic and Layout = null.
- CommittedState interaction: the committed record
  (PageContext.cs:480-487) carries the PARENT's Layout, Styles,
  Transforms, Background, LegendGaps, FragmentIndex and
  Effects ONLY. Child state is not in CommittedState:
  ChildFrame.Styles/Layout are mutable fields on the
  PageContext, outside the immutable published snapshot. What
  does integrate is invalidation: FrameRevision participates
  in the parent's relayout cache key (LaidOutFrameRevision,
  BrowserPageView.cs:4113 and 4222), so a late-arriving child
  forces a parent relayout.
- Fragment index: built from the parent layout's fragments
  only (BrowserPageView.cs:4254). Child fragments live in the
  child's own LayoutResult and are never indexed; child paint
  does its own full FragmentPainter walk.
- Snapshot paint: child frames are SKIPPED by PaintSnapshot by
  design (BrowserPageView.cs:5198-5201: "child frames ...
  are skipped for the frame (they walk the live document);
  the next gated paint repaints everything and is the
  recovery rendering"). PaintChildFrames (BrowserPageView.cs:
  1170-1185) runs from the gated paint path and from the
  gated fallback when no snapshot exists (lines 5335, 5299):
  Save / ClipRect to the content box / Translate /
  FragmentPainter.Paint. Consequence: during busy-callback
  snapshot paints - the scrolling programme's headline
  behaviour - iframe contents are absent until a gated paint
  recovers them.
- Child subresources: images and canvases inside children are
  NOT collected; PaintChildFrames passes images: _ => null
  and the pilot comment records the lookups come back empty
  (BrowserPageView.cs:1166-1169). Child fonts: no collection
  path exists (font collection is per top context); the
  child's layout uses the parent's measurer. A child's own
  internal scrolling: ABSENT (no per-child scroll state; the
  child is laid out at content-box size).
- Input / hit-testing into frames: ABSENT. No ChildFrame
  reference exists in any interaction code path (full
  reference census, section 1).
- [probe] Paint itself is real for the pilot case: the
  same-origin child's static styled background paints into
  its box (screenshot pixel rgb(0,200,0) at the child's body).

### 5. Execution-owner coverage - what the claim concretely means

- The scrolling programme's section 107 coverage matrix has a
  child-frame row ("No owner - see finding") whose finding
  (tasks-lists/scrolling-and-paint-performance.md:2848-2861)
  concludes child frames "inherit the parent's execution
  boundary" because ChildFrame carries no engine or owner and
  no code path calls EnsureEngine for a child. Section 107j's
  7/7 coverage figure is about top-level PageContexts across
  navigations, not frames; the frame row was verified by
  inspection, not by a frame check.
- Concretely, the claim is VACUOUS for execution today: child
  scripts do not run at all, so there is no child event loop
  for an owner to own. [probe: the child fixture's script
  would have turned the child's body red (rgb(220,0,0)) and
  set window.parent.__childRan; the painted body stayed
  green and the flag read undefined.] What actually executes
  under the parent's boundary is the child's fetch (a
  background task under the parent context's token) and the
  child's cascade/layout/paint (inside the parent's Relayout
  and paint).
- If child script execution is ever built, the current
  structure pre-decides nothing: the JsExecutionOwner doc
  (JsExecutionOwner.cs:56-59) asserts one engine is one VM
  group and one owner per PageContext "matches the actual
  sharing boundary", but no child engine exists in either
  shape - neither shared with the parent nor per-child.

### 6. Checks census (what the existing checks actually prove)

- Section 78 (Checks Program.cs:3999-4026) is the ONLY
  frame-behaviour section. Against a stub fetcher
  (FrameFetcher, Program.cs:10774-10794) it proves: one
  static same-origin child loads (ChildFrameCount == 1); a
  cross-origin child is refused with a diagnostic;
  contentDocument/contentWindow read null; the iframe element
  lays out at its attribute size (200x100); the child's
  styled content paints inside the frame (green pixel). It
  does NOT exercise: child scripts (its child fixture has
  none), srcdoc, nesting, dynamic frames, removal,
  snapshot-paint behaviour, or a real network fetch.
- Section 133's fixture includes a src-less iframe only as an
  interface-census element (instanceof HTMLIFrameElement -
  [probe] also true on the live page).
- Engine ParityChecks: the replaced-leaf sizing check only
  (section 4 above).
- The iframe check that surfaced in tranche 2's contaminated
  run was section 78's paint assertion inside a full-suite run
  under NCT_WHEEL_TRACE load (recorded there as a trace-load
  flake); it is a harness-load artefact, not frame evidence.
- Capture tooling: the layout-compare NCT dump records each
  iframe element in a frames list with internalsCaptured =
  false and coverage documentsCaptured = 1,
  frameInternalsCaptured = false (LayoutCompare.cs:43-49,
  224-248) - the schema accommodates frames, the capture is
  top-document only [probe: all five fixture iframes listed,
  element count covers the top document only; the srcdoc
  iframe's src reads null - the srcdoc attribute is not
  surfaced]. FrameDiagnostics surface only through
  BrowserPageView.FrameDiagnostics (Checks / debug surface):
  the headless diagnostics file and report JSON carry
  navigation/styles/images/scripts/layout diagnostics and NO
  frame section [probe: diagnostics.txt of the probe run has
  no frame entries despite a refused cross-origin child].

### 7. Gap table

| Capability | State | Evidence | Size |
|---|---|---|---|
| Static same-origin iframe: fetch, style, layout, paint | present (pilot) | StartFrameCollection/LayoutChildFrames/PaintChildFrames; Checks 78; [probe] green child painted | - |
| Iframe element box (replaced leaf, attribute size, 300x150 default) | present | engine BoxGeneration.cs:235-243; ParityChecks; Checks 78. Known residual: body-level iframe takes the 150px default height where Chrome computes 1px (layout-compare record) | bounded |
| Child script execution / child realm | absent | no engine creation path for children; [probe] child script never ran | CLUSTER-OPENING (realm construction; same ground as the tranche-4 realm item and this ledger's early-consultation note) |
| contentDocument / contentWindow exposure | absent (null by pilot design) | DomBindings.cs:4686-4698; Checks 78; [probe] | cluster (rides the realm design and cross-realm object access) |
| Cross-origin frame rendering | absent (refused at the load gate) | BrowserPageView.cs:1066-1079; Checks 78; [probe] xo band white | cluster (needs the realm/origin model before any cross-origin content is admitted) |
| srcdoc | absent | zero source occurrences; [probe] IDL absent, band white | bounded (parse-from-string into the existing ChildFrame path) |
| about:blank initial document | absent | [probe] no-src iframe has no document object | bounded alone; meaningful only with the realm surface |
| Nested frames | absent | collection scans the top document only; [probe] grandchild never painted | bounded (recursion of the existing path, plus depth/cycle guards) |
| Dynamic insertion / src mutation re-collection | absent | single collection call site; [probe] dynamic iframe never loaded | bounded (mutation-triggered collection) |
| Frame removal lifecycle | partial | inspection: entry persists, paint stops via Layout = null (BrowserPageView.cs:1140); pruned only at context disposal | bounded |
| Navigation inside a frame; per-frame history | absent | ChildFrame.Uri written once; no per-frame pipeline | cluster |
| Truthful window.parent / top / frames[] | absent (self-aliases) | DomBindings.cs:1166-1172; [probe] frames.length undefined | cluster (needs child realms to point at) |
| Cross-frame postMessage | absent (self-post only) | DomBindings.cs:13791-13812 | cluster (rides realm design) |
| Per-frame origin beyond the load gate | partial (gate only; nothing stored or exposed) | PageOrigin.cs; ChildFrame fields | bounded as bookkeeping; cluster as a security model |
| Snapshot-paint coverage of frame contents | absent (skipped by design; gated paint recovers) | BrowserPageView.cs:5198-5201 | bounded-to-cluster (child state lives outside CommittedState; including it is a committed-state design question) |
| Child subresources (images, canvas) | absent (paint lookups return null) | BrowserPageView.cs:1166-1169 | bounded |
| Child fonts | unverified (no collection path found by inspection) | StartFontCollection is per top context | bounded |
| Frame input / hit-testing / focus | absent | full ChildFrame reference census | cluster (rides layout + realm) |
| sandbox / allow / referrerpolicy enforcement | absent | zero source occurrences | bounded individually; permissions policy is a design topic |
| Layout-compare capture of frame internals | absent (schema accommodates) | LayoutCompare.cs:43-49, 224-248; [probe] | bounded (capture-side; already phase 2 of the adopted work order) |
| Frame diagnostics in headless/debug output | partial (view property only) | DebugInfo census; [probe] no frame section in diagnostics/report | bounded |

### 8. Corrections to earlier records (from this evidence)

- This ledger's Browsing-contexts table (Child frames row)
  describes the architecture as "child PageContexts under the
  parent" and the implementation as "child contexts publish".
  Both are inaccurate: children are ChildFrame records on the
  parent's single PageContext, with no PageContext, engine,
  owner or CommittedState of their own, and nothing child-side
  publishes in the committed-state sense (child Styles/Layout
  are mutable fields assigned during the parent's Relayout).
- JsExecutionOwner.cs:56-59 and the scrolling record
  (scrolling-and-paint-performance.md:2850-2861 and
  1641-1644) say "child frames run inside their parent's
  engine". No child script execution exists; the accurate
  statement is that child frames have no script execution,
  and the parent's engine is merely the only engine present.
  The DomBindings comment at 13797-13800 ("child realms live
  in separate JavaScriptCore context groups today") likewise
  describes an isolation rationale, not an existing structure:
  there are no child realms.
- The pilot's own doc comments (BrowserPageView.cs:1040-1048,
  DomBindings.cs:4686-4692) are accurate as far as they go -
  they record the realm non-exposure as a deliberate pilot
  boundary - and this inventory confirms the implementation
  matches them.

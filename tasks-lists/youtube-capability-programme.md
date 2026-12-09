> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 41 / PARTIAL 21 / OPEN 47 / SUPERSEDED 3 / DECISION OWED 1 / UNVERIFIED 6 (of 119 register entries: open-marked items and major arcs, as split by the Leg 2 pass).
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
> This ledger remains the capability record of record; the
> reconciliation dispositioned only its open/remainder/standing
> items and major arcs, not items it closed at their own entry.

# YouTube capability programme -- capability ledger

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

---

## SHADYDOM DESCRIPTOR INVENTORY (evidence only, 2026-12-04)

The advisor's question 6: the complete inventory of own-property descriptors the
ShadyDOM installer's native-save machinery reads/saves, from the served bundle's
own code, cross-checked dynamically against NCT. No fixes, no design proposals.

**Source bundle.** `https://www.youtube.com/s/desktop/83407742/jsbin/webcomponents-sd.vflset/webcomponents-sd.js`
(desktop build 83407742 — the build named in the tranche-3/4 captures).
78,940 bytes, SHA-256 `FE26C065DDDA2A478AD2C3CB5369987D8809D47FC97292020363E3B84A3DC756`.
The tranche-4 captured copy (`C:\dev\yt4-bundles\webcomponents-sd.js`, captured
2026-12-04 10:22) is byte-identical to a fresh fetch made 2026-12-04 13:07 CST —
the captured bundle is not stale. Analysis copy and probe harness live outside
the repo at `C:\dev\sd-inventory\`. Minified names below are this build's
(`E`, `Xa`, `bb`, `Gb`, `Ua`, `Va`, `Pc`, `M`, `Ta`, `$a`, `ab`, `la`).

### The save machinery

- `E(obj, names)` is the only `__shady_native_*` save function. For each name it
  calls `Object.getOwnPropertyDescriptor(obj, name)`; **only if a descriptor
  exists** does it `Object.defineProperty(obj, "__shady_native_" + name, desc)` —
  the save is an own property on the *same prototype object* it was read from.
  Every save is therefore individually descriptor-guarded, and a missing
  descriptor is skipped silently (there is no error path). Side registries: a
  data descriptor's value is also recorded in `Ua` (exposed as
  `window.ShadyDOM.nativeMethods`); an accessor descriptor instead creates
  `Va[name] = function(node){ return node["__shady_native_" + name] }`
  (exposed as `window.ShadyDOM.nativeTree`). `Ua` is pre-seeded with
  `querySelector`/`querySelectorAll` delegating wrappers.
- `Xa(obj, descriptorMap)` is the fallback used when `Ta` is false: it *installs*
  synthetic TreeWalker-based getter descriptors under the same
  `__shady_native_*` names (via `B(obj, map, "__shady_native_")`) and registers
  the same `Va` entries. It reads no native descriptors.
- `Ta` is the build's `w.l` flag: true iff `Node.prototype`'s `firstChild` own
  descriptor exists, is configurable, and has a getter (that descriptor read is
  a capability probe, not a save). `$a = [firstElementChild, lastElementChild,
  children, childElementCount]`; `ab = [querySelector, querySelectorAll, append,
  prepend, replaceChildren]`; `la()` returns `"elementsFromPoint"`, or
  `"msElementsFromPoint"` when `Document.prototype.msElementsFromPoint` exists.
- Not saves, for the record: `C(obj)` snapshots descriptors of the polyfill's
  *own* objects to build patch tables (`Kc`, `Mc`, `Nc`, `Hb`); `Pc("__shady_")`
  copies patch members onto prototypes under `__shady_` names (installs, not
  saves); the patch table `M` itself is keyed EventTarget, Node, Text, Comment,
  CDATASection, ProcessingInstruction, Element, HTMLElement, HTMLSlotElement,
  DocumentFragment, Document, Window, CharacterData, XMLHttpRequest.

### Table 1 — the `bb()` save list, in execution order (modern branch)

`bb()` runs first in the install sequence. Branch taken when
`window.EventTarget` exists and `Ta` is true (the configuration a current
browser presents, and the one NCT presents after tranche 4):

| # | Target prototype | Members saved (in order) | Guard / condition |
|---|---|---|---|
| 1 | `EventTarget.prototype` | dispatchEvent, addEventListener, removeEventListener | `window.EventTarget` exists (else fallback row F1) |
| 2 | `Window.prototype` | dispatchEvent, addEventListener, removeEventListener | only if `window.__shady_native_addEventListener === void 0` — the guard itself is read **through window** |
| 3 | `Node.prototype` | parentNode, firstChild, lastChild, previousSibling, nextSibling, childNodes, parentElement, textContent | `Ta` true (else fallback row F2) |
| 4 | `Node.prototype` | appendChild, insertBefore, removeChild, replaceChild, cloneNode, contains | unconditional |
| 5 | `HTMLElement.prototype` | parentElement, contains | unconditional |
| 6 | `Element.prototype` | firstElementChild, lastElementChild, children, childElementCount (`$a`) | `Ta` true (else F2) |
| 7 | `Element.prototype` | previousElementSibling, nextElementSibling, innerHTML, className | `Ta` true (else F2) |
| 8 | `HTMLElement.prototype` | children, innerHTML, className | `Ta` true (else F2) |
| 9 | `Element.prototype` | setAttribute, getAttribute, hasAttribute, removeAttribute, toggleAttribute, focus, blur | unconditional |
| 10 | `Element.prototype` | querySelector, querySelectorAll, append, prepend, replaceChildren (`ab`) | unconditional |
| 11 | `HTMLElement.prototype` | focus, blur | unconditional |
| 12 | `HTMLTemplateElement.prototype` | innerHTML | `window.HTMLTemplateElement &&` |
| 13 | `DocumentFragment.prototype` | firstElementChild, lastElementChild, children, childElementCount (`$a`) | `Ta` true (else F2) |
| 14 | `DocumentFragment.prototype` | querySelector, querySelectorAll, append, prepend, replaceChildren (`ab`) | unconditional |
| 15 | `Document.prototype` | firstElementChild, lastElementChild, children, childElementCount (`$a`) | `Ta` true (else F2) |
| 16 | `Document.prototype` | activeElement | `Ta` true (else F2) |
| 17 | `Document.prototype` | importNode, getElementById, elementFromPoint, elementsFromPoint (name from `la()`) | unconditional |
| 18 | `Document.prototype` | querySelector, querySelectorAll, append, prepend, replaceChildren (`ab`) | unconditional |

Total in this branch: 71 (interface, member) save attempts — EventTarget 3,
Window 3, Node 14, Element 20, HTMLElement 7, HTMLTemplateElement 1,
DocumentFragment 9, Document 14. No `E()` call targets CharacterData, Text,
Comment, CDATASection, ProcessingInstruction, or HTMLSlotElement prototypes.

Fallback branches (same build, not taken in the modern configuration):
- **F1** (no `window.EventTarget`): step 1 is replaced by unconditional
  `E(Node.prototype, [dispatchEvent, addEventListener, removeEventListener])`,
  `E(Window.prototype, same)`, `E(XMLHttpRequest.prototype, same)`.
- **F2** (`Ta` false): steps 3, 6–8, 13, 15–16 are replaced by `Xa()` installs
  of synthetic getters under the same names (Node: the 8 tree accessors;
  Element: the `$a` four plus previousElementSibling, nextElementSibling,
  innerHTML, className; DocumentFragment: the `$a` four; Document: the `$a`
  four). Nothing is read from the native prototypes in this branch.

### Table 2 — equivalent / adjacent descriptor mechanisms in the same bundle

All other `getOwnPropertyDescriptor` sites in the bundle (16 total; every one
accounted for — the remaining sites are `E` and `C` themselves, per-instance
reads during dispatch in `Ab()`/the listener wrapper, which read the *event
instance's own* currentTarget/eventPhase descriptors before redefining them on
that instance, and the five patch-gating probes below):

| Mechanism | What is read | Where it is kept / used | Guarded |
|---|---|---|---|
| Event composed | own descriptor of `Event.prototype.composed`; its getter is extracted (`kb`) | closure variable; builds the event wrapper's composed accessor | descriptor existence; if absent, `Lb()` falls back to probing `Event.prototype.isTrusted`'s descriptor |
| Event eventPhase | own descriptor of `Event.prototype.eventPhase` (`ub`) | defined verbatim as `__shady_native_eventPhase` on `tb`, the shared event-wrapper prototype (later snapshotted by `Hb = C(tb)` and copied onto patched event prototypes) | `w.l &&` descriptor exists |
| Node isConnected | own descriptor of `Node.prototype.isConnected`; its getter is extracted (`ac`/`bc`) | closure variable; called inside the patched `isConnected` getter | descriptor existence (`ac && ac.get`) |
| Node firstChild probe | own descriptor of `Node.prototype.firstChild` (`fa`) | sets `w.l` (= `Ta`); a probe, not a save | — |
| HTMLElement patch gating | own descriptors of `HTMLElement.prototype` for parentElement, contains, children, innerHTML, className | each existence check gates whether that member enters `L`, the HTMLElement patch object | per-member existence |
| Custom-elements part | `window.customElements.define` and `document.createElement` captured by direct reference (`ad`, `e`) | closure variables in the CE polyfill part | none (direct reads) |

A full-text scan confirms no `__shady_native` occurrence exists after the
ShadyDOM part of the bundle (offset > 54,700 of 78,940): the custom-elements
and shady-CSS parts use no descriptor-save mechanism.

### Read-backs through the global

Where the saved natives are later read *through the global object* rather than
through an instance's prototype chain:

1. `bb()` step 2's guard: `window.__shady_native_addEventListener === void 0`.
2. `Gb()`: `for (a in wb) window.__shady_native_addEventListener(a, handler, !0)`.
   `wb` is pre-seeded `{focus: !0, blur: !0}`, so at install time the ordered
   read-backs are exactly **focus, then blur** (a type is added to `wb` later
   only when the patched `addEventListener` first registers that type).
3. The `Kc` patch object's `activeElement` getter reads
   `document.__shady_native_activeElement` (when `w.l`), and its
   `elementsFromPoint` reads `document["__shady_native_" + la()]` — read-backs
   through the `document` instance, relying on the Document.prototype saves
   (steps 16–17).

All other consumption is `this.__shady_native_*` / `node.__shady_native_*`
through instance prototype chains, or via the `Ua`/`Va` registries.

Install order in the boot block (for context): `bb()` →
`Pc("__shady_")` → `Object.defineProperty(document, "_activeElement",
Kc.activeElement)` → `B(Window.prototype, Nc, "__shady_")` →
noPatch ? (on-demand only: `B(Element.prototype, Bc)`) : (`Pc()`, `Lb()`) →
`Gb()` → `window.Event`/`CustomEvent`/`MouseEvent`/`ShadowRoot` replaced by
wrapped constructors. Under YouTube's inline config (`force`,
`preferPerformance`, `noPatch: true`) the noPatch branch is taken: `Pc()` and
`Lb()` do not run; `Gb()` still runs.

### Dynamic cross-check against NCT (probe, 2026-12-04)

Probe page `C:\dev\sd-inventory\probe.html` (sets YouTube's ShadyDOM config,
loads the bundle, then enumerates own `__shady_native_*` properties per
interface prototype), run under the snapshot build `7845e08` via
`probe-run2.ps1`, served from `127.0.0.1:8940`. Outputs:
`probe2-dom.json`, `probe2-diag.json`.

- The bundle died at `Gb()` with the recorded failure, verbatim from the
  diagnostics: `TypeError: window.__shady_native_addEventListener is not a
  function. (In 'window.__shady_native_addEventListener(a,function(b){...},!0)',
  'window.__shady_native_addEventListener' is undefined)`.
- Saves that **landed** as own properties: Node.prototype 8 (exactly the
  step-3 accessor list, in `bb()` order), Element.prototype 8 (steps 6–7),
  DocumentFragment.prototype 4 (step 13), Document.prototype 4 (step 15).
- Saves that **did not land**: EventTarget 0/3, Window 0/3, Node methods 0/6,
  Element methods 0/12 (steps 9–10), HTMLElement 0/7, HTMLTemplateElement 0/1,
  DocumentFragment 0/5 (step 14), Document 0/10 (steps 16–18). Every landed
  save is an accessor NCT carries as a real own accessor property on the
  prototype; every missing save is a member NCT serves without an own
  descriptor on the prototype object, so `E()`'s descriptor read returned
  nothing and the save was silently skipped.
- After the failed install: `typeof window.__shady_native_addEventListener`,
  `__shady_native_removeEventListener`, `__shady_native_dispatchEvent` all
  `"undefined"`; `document.__shady_native_activeElement`,
  `__shady_native_elementsFromPoint`, `__shady_native_importNode` all
  `"undefined"`; `document._activeElement` **was** installed (that install step
  ran, after `Pc("__shady_")`).

### Direct answers

1. **Does the installer save anything beyond addEventListener/removeEventListener
   on EventTarget?** Yes — exactly one more: **dispatchEvent**. The EventTarget
   save list is `[dispatchEvent, addEventListener, removeEventListener]` and
   nothing else. (The same three-name list is also saved on `Window.prototype`,
   conditionally, and in the no-EventTarget fallback on `Node.prototype` and
   `XMLHttpRequest.prototype`.)
2. **The full ordered list of native saves before the Gb() read-back** is
   Table 1's 18 steps / 71 (interface, member) attempts, executed by `bb()` at
   the head of the install sequence, followed by the `__shady_` patch copies
   (not saves), the `document._activeElement` definition, and the
   `Window.prototype` `__shady_` copies; `Gb()` then performs the first
   read-backs through window: `window.__shady_native_addEventListener("focus",
   …, true)` and `window.__shady_native_addEventListener("blur", …, true)`,
   in that order.

---

## A0 SPIKE REPORT — constrained JSC realm construction (Agenda A, stage 0)

Date: 2026-12-04. Bounded experiment, no production code changed.
Harness: `C:\dev\a0-spike\` (standalone C# console, net10.0/x64, own
P/Invoke surface with signatures copied from DomBindings.cs /
JavaScriptCoreEngine.cs; all JSC calls on one thread, one context
group per realm, mirroring production's creation discipline in
JavaScriptCoreEngine.cs:383). Binary under test: the production
custom build, copied from
`src\Nct.Browser.Core\JavaScript\native\win-x64\` into the harness
output and hash-verified there:
JavaScriptCore.dll SHA-256
55FE02DF8BF69782B795FD80C23B105859025FCEBD650D9FD31B76A57584CF41.
All results below are against that binary only.

Question: can the existing JSC C API construct a browser realm — a
global object whose initial prototype infrastructure is the Window
chain, interface prototypes carrying real own descriptors, and
native wrappers that inherit interface prototypes while retaining
private managed data and brand identity — WITHOUT modifying
JavaScriptCore?

### Probe results

Baseline control (production's current form,
JSGlobalContextCreateInGroup with a NULL global class):

| Probe | Result | Evidence |
|---|---|---|
| P1 | measured | Object.getPrototypeOf(globalThis) === Object.prototype: true (native pointer compare and eval agree). There is no Window.prototype position in the chain at all today. |
| P4 | measured | The C API installs no window/self: typeof window = undefined, typeof self = undefined, typeof globalThis = object. |

Candidate A (JSGlobalContextCreateInGroup with a NON-NULL custom
JSClassRef for the global object; prototype infrastructure
populated natively):

| Probe | Verdict | Evidence |
|---|---|---|
| P1 | PASS (by adoption) | With a custom global class, getPrototypeOf(globalThis) === Object.prototype is FALSE: the global's prototype is a distinct object (the global class's prototype object). Replacing it fails both ways — JSObjectSetPrototype(global, winProto) silently no-ops, and Object.setPrototypeOf(globalThis, ...) throws "TypeError: Cannot set prototype of immutable prototype object" (the tranche-4 measurement, reproduced). BUT the distinct object can be ADOPTED as Window.prototype: re-chaining it to an EventTarget.prototype object SUCCEEDED (JSObjectSetPrototype on it works), and it accepts own properties. The custom class's own surface also lands on the global (a static function returned 42, a static value getter returned its value). |
| P2 | PASS | A host function installed as an own property of the EventTarget.prototype object resolves through the global (typeof globalThis.addEventListener = function; calling it through the global runs it). Object.getOwnPropertyDescriptor(globalThis, 'addEventListener') is undefined (correctly not an own property), while the descriptor is present on the prototype object itself — exactly the save-native-from-descriptor shape the ShadyDOM installer uses. A method on the adopted Window.prototype likewise resolves and runs through the global. |
| P3 | FAIL as posed / PASS as P3b | P3 (direct assignment): a fresh context where winProto -> etProto -> Object.prototype was formed natively and JSObjectSetPrototype(global, winProto) attempted before any script ran — the verifying eval fails, because the set on the global no-ops (consistent with P1); getPrototypeOf(globalThis) is still the class prototype object, not Object.prototype and not winProto. P3b (adoption): a fresh context where the ADOPTED prototype (the global's own) was re-chained to etProto -> Object.prototype and populated, all in native code before the first evaluation — the single verifying eval confirms the full chain (getPrototypeOf(globalThis) === adopted Window.prototype -> EventTarget.prototype -> Object.prototype) and a method placed on the adopted prototype resolving through the global. Ancestor relationships CAN be formed before page exposure, under the adoption arrangement. |
| P4 | PASS | After native installation of window/self as the global object itself: window === self === globalThis, window.window === window, top-level this === globalThis, and JSContextGetGlobalObject returns a stable pointer across calls. |
| P5 | PASS (with a measured cost) | A native wrapper (JSObjectMake with a class carrying private GCHandle data and NO reliance on its static table for the tested method) had its [[Prototype]] set to an interface prototype object: prototype identity confirmed, JSObjectGetPrivate intact, and a host method living on the prototype then resolved and ran on the wrapper, reading its private data. COST, measured: after JSObjectSetPrototype the wrapper's class static functions no longer resolve through it (typeof w.a0StaticFn: function -> undefined), because the statics live on the class's own prototype object that the set replaced. The loss is per-wrapper, not class-wide: a fresh sibling instance of the same class still sees its statics. This is the same mechanism production's custom-element repair pass works around (see Q5). |
| P6 | PASS | One managed callback installed on the prototype was reused with an inherited receiver both ways: wrapper.a0Describe() and NodeProto.a0Describe.call(wrapper) both returned the wrapper's private-data id. |
| P7 | PASS | Prototype replacement round-trip (wrapper -> other prototype -> interface prototype): private data intact throughout, the prototype method still returns the private id afterwards. Finalization: after the wrapper was unprotected, its global stash removed, and GC pumped, its finalize callback fired EXACTLY ONCE and freed the GCHandle. (First-run note: the same sequence initially showed finalize count 0 while a native pointer to the wrapper was still held in a live managed stack frame — conservative retention. Restructured so creation/retirement happens inside a NoInlining helper with no escaping pointer, finalization is prompt and exact. Reported because it is a real property of API-object lifetime, not a harness quirk to hide.) |
| P8 | PASS | 25 create/dispose cycles x 40 branded wrappers each (candidate-A contexts): created 1000, finalized 1000, process private memory flat across the loop (delta 0 MB), no crash, no use-after-dispose. Native handles and protected values retire correctly at realm teardown. |

Candidate B (reuse/configure JSC-generated prototype objects):

| Probe | Result | Evidence |
|---|---|---|
| P1 | no help | Giving the GLOBAL class a parentClass does not change the global's chain: getPrototypeOf(globalThis) is neither the base class's prototype, nor Object.prototype, nor a base instance. parentClass is not a lever for the global object. |
| P5 | works, and is the better wrapper mechanism | For ordinary wrapper classes, parentClass chaining is real: an instance of a child class (parentClass = an EventTarget class) has as its prototype the CHILD class's own prototype object (its own property names are exactly the child class's statics), whose prototype is the PARENT class's prototype object. Statics from both classes resolve on the child instance (child static returned its value; parent static returned its value), a host method placed on the parent prototype is callable through the child instance, and a brand-checked host method on the parent prototype read the child wrapper's private data correctly (P5c PASS). No JSObjectSetPrototype is involved, so the P5 statics-loss cost does not arise: each interface's methods can live on its own class prototype, chained by parentClass. |
| P5b | works | JSObjectMakeConstructor over a class yields a constructor whose .prototype IS the instance's [[Prototype]] (pointer-identical), and JSValueIsInstanceOfConstructor(child, ctor) is true natively — genuine instanceof is available for class-based wrappers without Symbol.hasInstance predicates. |

### Brand validation (acceptance item)

Demonstrated in the candidate-A context, with the native operation
a host callback that requires NodeTag private data and otherwise
throws via the realm's own TypeError constructor ("Illegal
invocation", production's MakeNamedError route):

- Object.create(Node.prototype).a0Describe() — correct prototype
  chain, NO native brand -> "TypeError: Illegal invocation".
- The same operation .call()'d on a genuine native wrapper of a
  DIFFERENT class (wrong brand tag in its private data) ->
  "TypeError: Illegal invocation".
- The same call on a genuine Node-branded wrapper -> succeeds,
  returns the wrapper's private id.

Brand is a private-data check at the native operation, independent
of the receiver's prototype chain. PASS.

### Q5 — how custom-element upgrade retains constructor identity and prototype methods today (from source, DomBindings.cs)

Mechanism, in order:

1. Registry: customElements.define stores a
   CustomElementDefinition record (name, ctor, observedAttributes,
   isClass) in customElementRegistry (DomBindings.cs:1067, :9720).
   isClass is decided by IsClassConstructor (:9771) — 
   Function.prototype.toString on the constructor starts with
   "class ".
2. One wrapper class for everything: MakeWrapper (:4427) creates
   every element wrapper with the single elementClass via
   JSObjectMake(context, elementClass, GCHandle to a Target
   {Bindings, Node}), cached per node id and JSValueProtect'ed.
   The wrapper deliberately keeps the prototype JavaScriptCore gave
   it — the comment at :4436-4445 records the measurement that
   JSObjectSetPrototype on a class object drops the class's static
   function table (document.createElement / addEventListener read
   as undefined afterwards). The A0 P5 result refines this: the
   loss is per-wrapper (the replaced class-prototype leaves that
   wrapper's chain), not class-wide.
3. Constructor identity via a pending-node bridge: the HTMLElement
   global is a JS function (MakeInterface, :8611) that forwards to
   the host __nctConstructHTMLElement; during upgrade,
   UpgradeElement (:9811) pushes the node on pendingUpgradeStack
   and calls the user constructor — for a class, via
   JSObjectCallAsConstructor, so the derived constructor's
   `super()` reaches ConstructHTMLElementFromHost (:9793), which
   pops the pending node and returns its EXISTING wrapper as
   `this`. servedUpgradeStack verifies the class actually consumed
   the pending node; if it did not, the upgrade is rejected with an
   error and the element stays uncustomized. Plain-function
   constructors are instead called with the wrapper as this.
4. Prototype methods via adoption + repair: after construction,
   UpgradeElement reads Ctor.prototype and applies it to the
   wrapper through a JS helper, setPrototypeHelper =
   Object.setPrototypeOf (:9557, applied :9865). Because that swap
   drops the element class's static-function-backed properties,
   repairStaticsHelper (:9558) then copies onto the wrapper any
   property present on a pristine template wrapper
   (elementStaticsTemplate, a div wrapper made at install, :9556)
   that the upgraded wrapper now lacks. Lifecycle callbacks are
   afterwards found by ordinary property lookup on the wrapper
   (CallLifecycleMethod), resolving through the adopted user
   prototype.

Limits of the current mechanism:

- instanceof for interfaces is NOT structural: wrappers never
  inherit the native interface prototypes, so MakeInterface
  installs Symbol.hasInstance predicates (InstallHasInstance,
  :9514) that answer from host-side node state. The prototype a
  customized element ends up with is the USER class's prototype,
  whose chain is the user's extends chain — not NCT's interface
  chain.
- The repair pass copies only what a `for...in` over the template
  wrapper reaches (enumerable, own and inherited) and only names
  missing on the upgraded wrapper; anything non-enumerable the
  swap dropped is not restored.
- Constructor identity is host-side bookkeeping (the registry's
  stored ctor + the customizedElements map), not a property of the
  wrapper's native class — there is one element class for all
  elements, customized or not.
- A throwing constructor, or a class whose super() never reaches
  the host bridge, leaves the element permanently uncustomized.
- Elements inside template contents are inert: upgrade is deferred
  until the node is stamped into a tree (MaybeUpgradeOnWrap, :4460,
  with the InTemplateContent guard).

### Explicit answers

- Q1 (global prototype identity): Under production's current NULL
  global class, Object.getPrototypeOf(globalThis) IS
  Object.prototype — there is no Window.prototype in the chain.
  Under candidate A (custom global class) it is a distinct object,
  the global class's prototype. It cannot be REPLACED (both the C
  API set and Object.setPrototypeOf fail; the immutability
  tranche 4 measured is real), but it does not need to be: adopted
  in place, populated with Window's members and re-chained, it IS
  the authoritative Window.prototype in the correct position.
- Q2 (descriptor visibility through the global): Yes. Own
  descriptors placed on the adopted Window.prototype and on
  EventTarget.prototype above it resolve through window;
  getOwnPropertyDescriptor(window, name) is undefined while the
  descriptor is retrievable from the prototype object that owns it.
  This is precisely the pattern the ShadyDOM installer's native
  saves require (its EventTarget save list — dispatchEvent,
  addEventListener, removeEventListener — can live as real own
  descriptors on a real EventTarget.prototype in the global's
  chain, and read back through window once the corresponding
  __shady_ copies are placed as own properties of the global).
- Q3 (ancestor chains before exposure): Yes, under the adoption
  arrangement — the whole Window -> EventTarget -> Object chain
  was formed in native code before the first script evaluation in
  a fresh context and verified by a single eval afterwards (P3b).
  The direct-assignment variant cannot form it (P3).
- Q10 (GC / realm disposal): Correct. 1000/1000 branded wrappers
  finalized across 25 realm create/dispose cycles, memory flat, no
  crashes; in-context collection also finalizes exactly once once
  no reference (including a conservatively-retained stack pointer)
  remains (P7, P8).

### Bottom line

Candidate A suffices for the global-object side, with one
construction rule the spike established: the Window prototype is
ADOPTED, not assigned — create the global with a custom class,
take the prototype object the global arrives with, populate it as
Window.prototype, and chain it to a real EventTarget.prototype
carrying real own descriptors. Candidate B covers the wrapper
side better than A's JSObjectSetPrototype route: a class
hierarchy wired with parentClass gives every interface its own
JSC-generated prototype object (statics = interface members,
preserved), genuine inheritance, native instanceof via
JSObjectMakeConstructor, and brand-checked private data throughout
— with no per-instance prototype surgery and no repair pass.
A and B compose (A for the realm, B for the interface classes),
and neither requires modifying JavaScriptCore. Candidate C (a
native realm-init extension) is therefore NOT needed and is not
specified; it would only have entered if the global's prototype
had been both immutable AND unusable in place, or if parentClass
inheritance had failed to carry brand — both failure modes were
tested for and did not occur.

## SLOT ARCHITECTURE DESIGN - AGENDA B STAGE 0 (design only, 2026-12-04)

Design only: no implementation, no product code changed for this
section. Evidence base: browser main 4b22ff9 / engine 3921dd0,
source inspection of the engine and bindings, and a journal probe
run against the built engine assembly (scratch harness outside the
worktree, C:\dev\b0-probe; method and full output summarised in
section 2 below). The agreed design basis is not relitigated here:
assignment is document-owned derived state implementing the DOM
Standard's slot-assignment and flattening algorithms directly;
assignment is observable independent of layout; the six traversals
stay distinct; cascade lands in the B1/B2/B3 staging.

### 0. Where the code stands today (evidence)

- Rendering: BoxGeneration.EffectiveChildren
  (engine BoxGeneration.cs:100-106) returns a host's SHADOW
  children instead of its light children; a <slot> renders its own
  children (fallback). There is no assignment anywhere: "No slot
  assignment: a <slot> element renders [its fallback]; light
  children without a slot produce no boxes" (comment, lines
  100-104). The phase-5 fixture result stands: slottable light
  children get no boxes at all (blocker 5, this ledger).
- Cascade: Cascade.ComputeShadowSubtree (Cascade.cs:317) cascades
  one shadow subtree with ancestor matching stopped at the root
  and the topmost shadow elements inheriting from the host's
  computed style (seeded). ":host, ::slotted and :host-context are
  not implemented" (Cascade.cs:315-316). Selectors.cs has no
  :host/::slotted matching; MatchesOrigin (Selectors.cs:348) is
  the scoped-matching entry point.
- Bindings surface: HTMLSlotElement exists (tranche 4) with
  host-dispatched members (DomBindings.cs:6271-6330): `name`
  reflects the attribute; assignedNodes/assignedElements return
  empty arrays and assignedSlot returns null - the recorded honest
  state, distribution absent. attachShadow reads ONLY `mode` from
  the init dict (DomBindings.cs CallAttachShadow, ~9608-9628);
  the init's slotAssignment option is not read anywhere. Shadow
  mode (open/closed) is stored BINDINGS-side in a shadowModes
  dictionary keyed by root id; the engine record for a root is
  just the two side maps (below).
- Engine store: BrowserDocument holds shadow roots in side maps
  shadowByHost/hostByShadow and template contents in
  templateByHost/hostByTemplate (BrowserDocument.cs). A shadow
  root is an Element node named "#shadow-root" in the same store,
  NEVER a child of its host; shadow children are ordinary tree
  children OF THE ROOT NODE. Tranche 2's template contents follow
  the identical discipline. Descendants() and IsConnected() walk
  tree parentage only, so neither reaches shadow content.
- Three incompatible hand-rolled "composed" walks already exist:
  (a) EffectiveChildren (shadow children XOR light children, no
  slots); (b) DomBindings.ForEachInComposedTree
  (DomBindings.cs:9950-9962 - light descendants AND shadow
  children, no slots; correct for custom-element upgrade sweeps,
  wrong as a rendering tree); (c) event dispatch's path
  (DispatchEventObject, DomBindings.cs:8259 - a plain node.Parent
  chain: no shadow crossing, no slot hop, no retargeting;
  state.Composed is parsed from init dicts but the path never
  consults a shadow boundary).

### 1. The assignment model in BrowserDocument

FOLLOW the tranche-2 side-map precedent, with one deliberate
divergence of kind: shadow roots and template contents are
ATTACHED state (created by an explicit operation, stored as
nodes); assignment is DERIVED state (a pure function of tree
state that already exists). The design therefore stores no
assignment nodes and mutates no parentage; it stores, per shadow
root, a CACHE of the derived result plus its invalidation state.

Per-root record, in a new side map on BrowserDocument:

    assignmentByRoot: Dictionary<rootId, RootAssignment>

    RootAssignment {
        SlotAssignmentMode Mode;            // automatic | manual
        bool Dirty;                          // inputs changed since compute
        Dictionary<slotId, List<nodeId>> BySlot;      // last computed
        Dictionary<nodeId, slotId> SlotOf;            // last computed (reverse)
        Dictionary<slotId, List<nodeId>> Manual;      // assign() lists (manual mode)
        HashSet<slotId> Signalled;           // slotchange batch, drained per microtask
    }

- Stored vs derived: the INPUTS are ordinary DOM state and are
  not duplicated - the host's child list, each element child's
  `slot` attribute, each text/comment child's lack of one, the
  shadow tree's slot elements and their `name` attributes, and
  (manual mode) the Manual lists, which are the one genuinely new
  stored input because assign() has no DOM reflection. Everything
  in BySlot/SlotOf is a cache of the standard's algorithms run
  over those inputs: "assign slottables" / "find a slot" for the
  forward direction, "find slottables" inverted for SlotOf.
- One algorithm, no incremental maintenance: recompute is a full
  per-root run of the standard's assignment algorithm over that
  root's host children and slot elements - O(light children +
  slots in tree). Incremental patching of BySlot per mutation
  class was considered and rejected: it duplicates the algorithm
  into a dozen mutation-shaped fragments that can drift from it
  (the exact failure mode the "implement the standard's
  algorithms directly" basis exists to prevent), and per-root
  recompute is bounded by component size, not document size.
- Access discipline: every consumer reads assignment through one
  accessor, GetAssignment(root), which recomputes iff Dirty and
  returns the cache. This is what makes assignment observable
  independent of layout: a bindings query at any moment -
  between layouts, before any layout - gets current state,
  because the query itself drives the recompute. Box generation
  never has a private, fresher copy.
- slotchange diffing falls out of recompute: the recompute
  compares each slot's new assigned list against the cached one
  (sequence equality by node id); slots whose list changed are
  added to Signalled. No separate change-tracking machinery.
- Root metadata: attachShadow's slotAssignment init option must
  reach the engine. AttachShadowRoot gains the mode as a
  parameter and RootAssignment is created with it (default
  automatic). The open/closed shadow mode stays bindings-side
  (shadowModes): assignment is mode-blind by design (section 4),
  and moving open/closed into the engine is not needed by any
  consumer named here. The two "modes" are distinct init fields
  and the design keeps them in distinct stores for that reason.
- Manual mode accommodation (no redesign later): when
  Mode == manual, the automatic pass is skipped and BySlot is
  taken from Manual (validated by the same code path: a manual
  entry naming a node that is not a child of the host, or naming
  the same node for two slots, is resolved exactly as the
  standard's "assign slottables" resolves it - the node belongs
  to the slot it was last assigned to; non-slottable entries are
  dropped). HTMLSlotElement.assign() is then a thin writer of
  Manual + dirty-marking. B1 stores the mode and the Manual
  field and suppresses automatic assignment in manual mode;
  assign() itself may land in B1 or B2 without touching the
  record shape.
- Release: ReleaseDetached must drop a root's RootAssignment
  with its maps (and see the hygiene finding in section 2).

### 2. Q9 SETTLED EMPIRICALLY: the mutation journal and scope identification

Question: does the current mutation journal carry enough
information to identify every affected host/shadow root for each
mutation class, WITHOUT a whole-document scan?

The journal: BrowserDocument.Record (BrowserDocument.cs) appends
a BrowserMutation(Kind, NodeId, OldParentId, OldIndex,
NewParentId, NewIndex, Version, TreeVersion, Attribute, OldValue)
and raises the Mutated event SYNCHRONOUSLY, post-change, for
every materialised (post-import) mutation. Kinds observed:
create, move (insert AND move are the one kind), detach, text,
attribute, shadow, template, release. The list itself is read
only by diagnostics (DebugInfo.cs:51, Cli/Program.cs:176); both
live consumers ride the event - MutationObserver
(DomBindings.cs:2145 subscription, OnDocumentMutated at 2236)
and the custom-elements lifecycle handler (subscription at 9550,
OnDocumentMutatedForCustomElements), and both already resolve
scope exactly the way this design needs: entry ids -> GetById,
parent chains walked (RegistrationMatches' ancestor loop;
IsEffectivelyConnected). The journal is never trimmed; consumers
track JournalBaseVersion offsets.

Probe (engine assembly as built at 3921dd0; fixture: host with
open root containing a container, a named slot with fallback
text, a default slot; resolver restricted to the entry plus O(1)
side-map lookups and O(depth) ancestor walks - no Descendants
call anywhere):

| Class | Journal evidence (probe) | Affected scope, resolved how |
|---|---|---|
| Light-child add | create (no parent) then move (NewParentId = host id) | host's root: NewParentId in shadowByHost keys, O(1) |
| Light-child remove | detach (OldParentId = host id) | same, O(1) |
| Light-child reorder | move (OldParentId = NewParentId = host id, indices differ) | same, O(1) |
| Light child moved host A -> host B | one move, OldParentId = A, NewParentId = B | BOTH roots, both ids in the entry, O(1) |
| Slottable `slot` attribute change | attribute (Attribute = "slot", node = light child; attribute entries carry NO parent id) | node's Parent at fire time -> host -> root, O(1)+O(1) |
| Slot `name` attribute change | attribute (Attribute = "name", OldValue carried) | ancestor walk from the slot tops out at the shadow root (its tree parent is null), O(depth) |
| Slot insert into shadow tree | create + attribute + move (NewParentId = an in-tree parent) | ancestor walk from NewParentId to the root, O(depth) |
| Slot remove from shadow tree | detach (OldParentId = in-tree parent) | ancestor walk from OldParentId, O(depth) |
| Fallback content change | move/detach/text with parent chain through the slot | same walk; marks the root flat-dirty (fallback feeds flattening) but assignment lists cannot change, so the recompute-diff signals no slotchange - one dirty bit suffices |
| Text change on a light text child | text (node id only) | NO assignment scope: character data never changes assignment (identity and parentage unchanged). Correctly a no-op for the invalidator |
| Shadow attach | shadow (NodeId = root id, NewParentId = host id) | names both directly; RootAssignment created here |
| Host moved within the document | move (node = host) | the host's OWN root assignment is unchanged (its light children did not move); the host's own assignedSlot in an OUTER root is covered by resolving the new parent chain (the resolver checks node-is-host AND parent-chain scopes) |
| Cross-document host/slottable move | IMPOSSIBLE at engine level: probe - Insert of a node owned by a second BrowserDocument throws ArgumentException "Node is not active in this document." Bindings adoptNode/importNode CLONE (tranche 2 record) | decomposes into detach (+release) in the source document and create/move in the target; each side sees ordinary classes; the clone's fresh ids get a fresh assignment. No cross-document journal requirement exists |
| Detached-tree mutations | identical entries; probe: light-child add under a never-connected host resolves parent-is-host | assignment is defined for detached trees (the standard does not condition it on connectedness); dirty-marking applies unchanged |
| Nested shadow trees | probe: slot name change in the INNER tree resolves to the INNER root (ancestor walk stops at the first root it tops out at) | correct scope: the outer root's flattening consumes the inner root's assignment through the inner host; each root carries its own dirty bit |
| Remove + ReleaseDetached before any consumer runs | probe N: after the host's release, the earlier slot-detach entry's OldParentId (the root id) resolves to a node whose HostOf is now NULL (ReleaseDetached cleaned the maps); the entry can no longer be attributed | THE ONE FAILURE - and only for LAZY (journal-list) resolution. A synchronous Mutated subscriber resolves the same entry at fire time, before the release exists (probe N2 resolved candidate-is-root at fire time) |

Corrections the probe makes to the mutation->scope table as a
starting point, against our machinery: (1) insert and move are
ONE journal kind ("move") - the table needs no separate insert
row, and a "create" entry never carries scope (the following
move does). (2) Attribute entries carry the attribute name and
old value but NO parent id - scope for attribute classes is a
parent/ancestor resolution at fire time, not an entry field.
(3) Attach is an explicit "shadow" kind naming host and root -
no inference needed. (4) There is no cross-document row: the
operation does not exist in the store.

VERDICT: YES, with one small extension. The event stream (the
journal, delivered synchronously) identifies every affected
root for every class in the table without a whole-document
scan, using only O(1) side-map lookups and O(depth) ancestor
walks - the techniques both existing Mutated consumers already
use. Two design consequences are mandatory, not optional:

1. The assignment invalidator is a SYNCHRONOUS Mutated
   subscriber inside BrowserDocument's owner (the engine-side
   assignment service), resolving scope and dirty-marking at
   fire time - never a journal-list poller, never a layout-time
   rediscovery. This matches the established consumer pattern
   exactly.
2. SMALLEST JOURNAL EXTENSION (for the one failure): stamp
   each materialised BrowserMutation with the scope resolved at
   record time - one optional field, ScopeHostId (the host id of
   the enclosing shadow scope, or null). Record runs
   synchronously post-change, so the stamp is exact even across
   a later release; cost is one ancestor walk per materialised
   mutation and zero during import (entries are not materialised
   then). This makes the journal list self-sufficient for lazy
   consumers (layout-compare tooling, debug surfaces, any future
   async invalidator) and closes the post-release attribution
   gap. No other journal change is needed: kinds, ids, indices,
   attribute name and old value already suffice for every class.

Adjacent hygiene finding from probe N (recorded, B1-adjacent,
not slot-specific): ReleaseDetached of a host cleans the shadow
MAP entries but leaves the shadow root NODE and its subtree in
the tree store - after release, GetById(root) still returns a
live wrapper whose HostOf is null. Releasing a host should
release its shadow root's store subtree with it; B1 includes
this fix because the assignment record's lifetime hangs off the
same maps.

### 3. The traversal service

VERDICT: the decision is CONFIRMED - flattened ancestry is
exposed through an engine-owned traversal service, not by
extending EffectiveChildren. Evidence:

- EffectiveChildren is an unexported local enumeration inside
  BoxGeneration.Generate with exactly TWO call sites, both
  box-generation-internal (BoxGeneration.cs:142, the
  block-in-inline classification probe; :308, the child walk).
  It is not callable by the cascade (which runs before box
  generation and needs flattened PARENTAGE for inheritance, not
  one node's children), by the bindings (a different assembly;
  assignedSlot is a parent-direction query no child enumeration
  can answer), by event dispatch, or by the committed-state
  publication (which needs the whole assignment snapshot, not
  per-node children).
- Extending it would fix exactly one of six traversals and
  leave the other five hand-rolled - and the codebase already
  shows that failure mode: three incompatible composed walks
  exist today (section 0), each correct for its one consumer and
  wrong for the others.
- The honest counter-consideration: box generation is the only
  RENDERING consumer today, and teaching EffectiveChildren slot
  substitution alone would render distributed components
  sooner. Rejected on the staging itself: B1's observability
  (assignedNodes/assignedSlot) is not a child enumeration at
  all, and B2's inheritance needs flattened parentage before B3
  renders anything. The service is the smaller total change
  across B1-B3. EffectiveChildren is not deleted by fiat: in B3
  it becomes a thin internal caller of the service's box-child
  operation and is retired when its two call sites move.

The service: a dedicated type in the engine
(Nct.Layout.Browser, beside BrowserDocument - working name
ComposedTree), stateless over a BrowserDocument plus its
assignment records. Six explicit operations, one per traversal,
never conflated:

| # | Operation | Definition | Consumers |
|---|---|---|---|
| 1 | DOM parentage | node.Parent / node.Children (existing) | everything's substrate; MutationObserver matching; lifecycle |
| 2 | Shadow-tree | ShadowRootOf / HostOf / root.Children (existing) | scoped cascade walk; shadow queries |
| 3 | Assignment | AssignedNodes(slot, flatten), AssignedElements(slot, flatten), AssignedSlotOf(node), SlotsOf(root) | bindings (assignedNodes/assignedElements/assignedSlot); cascade ::slotted (B2); capture identity |
| 4 | Flattened tree | FlattenedChildren(node), FlattenedParent(node), FlattenedDescendants(scope) | cascade inheritance (B2); box generation (B3, as op 5); focus/sequential navigation (later) |
| 5 | Generated-box ancestry | BoxChildren(node) = FlattenedChildren filtered by box generation's existing rules (display:none, template inertness, control classification stay box generation's) | BoxGeneration's two call sites (B3) |
| 6 | Event propagation path | ComposedPath(target): the shadow-including ancestor chain with each node's root marked, plus Retarget(target, listenerRoot) | event dispatch (adopts when the DOM-events work reaches it; the service lands in B1 so no redesign is owed then); hit-test-to-event hand-off |

FlattenedChildren semantics, per the standard's flattening:
for a host - the flattened children of its shadow root; for a
shadow root - its children with each slot child replaced by
that slot's flattened slotables; for a slot - its flattened
slotables (assigned nodes, or its own flattened children when
unassigned); for any other node - its light children, with the
recursion applied as the walk descends. FlattenedParent is the
inverse: a slottable's flattened parent is its assigned slot; a
fallback child's is the slot; a top-level shadow child's is the
host; an UNASSIGNED light child's flattened parent is null (it
is not in the flattened tree at all) - the fact B2's inheritance
and B3's box generation both key on.

CommittedState: flattened data enters at the existing
publication point (BrowserPageView.cs:4271, the
new PageContext.CommittedState(...) construction) as a new
positional member, Flattened, beside Effects:

    public sealed record CommittedState(
        LayoutResult Layout,
        IReadOnlyDictionary<string, ComputedStyle> Styles,
        ... Transforms, Background, LegendGaps,
        FragmentBandIndex? FragmentIndex,
        CssVisualEffects.Plan? Effects,
        CommittedFlattened? Flattened);

CommittedFlattened is built from the same locals the layout
consumed - for each shadow root: the slot->assigned-node-id
lists, the slottable->slot reverse map, and the flattened child
lists box generation actually walked. It stores node-id strings
and structure only - NOT a DOM copy (no nodes, no attributes, no
styles; those stay in Layout/Styles, keyed by the same ids).
Built whenever the document has shadow roots, null otherwise -
mirroring committedEffects' UsesEffects gate, and NOT gated on
fragment count: per the section-121 precedent, distribution
availability must never depend on an acceleration structure, so
gate-free snapshot paints and the layout-compare capture read
the committed generation's distribution, never a live-document
assignment that may already have moved on.

### 4. Algorithm behaviours in our structures

Each behaviour is the DOM Standard's, cited by algorithm name
("assign a slot", "assign slottables", "find a slot", "find
slottables", "find flattened slotables", "signal a slot
change"; CSS Scoping Module Level 1 for section 5/B2 items).

- Fallback content: a slot's flattened slotables are its
  assigned nodes if any, else the slot's own flattened children
  ("find flattened slotables"). In our store fallback children
  are ordinary tree children of the slot node - no special
  storage. Fallback changes dirty the root's flattening but
  cannot change assignment (probe class, section 2).
- Nested slots / reprojection: a slot element can itself be a
  slottable (a light child of an outer host, or assigned onward
  from an inner tree). Flattening recurses: an assigned node
  that is a slot is replaced by ITS flattened slotables. Our
  per-root records compose by recursion in the traversal
  service; no merged cross-root structure is stored. (WPT:
  untriaged/shadow-trees/reprojection/reprojection-001.html.)
- Text-node slottables: assignment iterates ALL child nodes of
  the host. An element child's name is its `slot` attribute;
  a non-element child (text, comment) has no slot attribute and
  matches only the default (unnamed) slot. Our store's Text and
  Comment kinds flow through the same child lists, so the
  literal algorithm costs nothing extra. Whether comment nodes
  surface in assignedNodes({flatten}) exactly as text nodes do
  is pinned by a Checks fixture measured against Chrome in B1
  (the layout-compare discipline: Chrome's behaviour is the
  contract where a reading is contestable). Whitespace-only text
  children ARE assigned (they are nodes); their rendering is
  box generation's existing whitespace business, not
  assignment's.
- Duplicate names: "find a slot" returns the FIRST slot with
  the name in the shadow tree's tree order; later duplicates
  receive nothing and render their fallback. No error, no
  merging.
- Closed roots: assignment, flattening and rendering are
  identical to open roots - the engine service is mode-blind,
  and rendering already never consults the mode (the closed
  root's content renders today; only the bindings' shadowRoot
  getter withholds it). assignedNodes on a slot inside a closed
  root is reachable only from inside that tree, which is the
  platform's own rule, not a special case here.
- Slots outside shadow trees: a <slot> whose root is not a
  shadow root has no assigned nodes and renders as an ordinary
  element (its light children). Assignment queries key off the
  root the slot belongs to; a document-tree slot resolves to no
  root and answers empty. (WPT: slots-outside-shadow-dom.html.)
  The bindings' IsSlotElement check (name reflection) is
  unaffected.
- A slot element that is a light child of a host with NO slot
  of its name in the host's shadow tree: unassigned; it is not
  in the flattened tree; FlattenedParent is null.
- Manual assignment (slotAssignment: "manual"): automatic
  assignment does not run; assign() lists (section 1) are the
  assignment. assign() on an automatic-mode root throws per the
  standard (NotSupportedError in the current spec text - pinned
  by fixture in the tranche that builds assign()).
- slotchange: when a recompute changes a slot's assigned list,
  "signal a slot change" for that slot. Delivery design: the
  engine service collects Signalled slots per root; the
  bindings drain them on the EXISTING native microtask path -
  the same EnqueueNativeMicrotask mechanism MutationObserver
  delivery uses (QueueMutationDelivery, DomBindings.cs:2305) -
  one queued microtask per batch, each signalled slot receiving
  exactly one slotchange event (bubbles: true, no capture-phase
  peculiarities), slots deduplicated across the batch and
  dispatched in shadow-including tree order. Relative order
  against MutationObserver delivery for the same mutation batch
  follows microtask queue order (the signalling happens inside
  the mutation's synchronous invalidator pass; MO records queue
  their delivery in the same pass) and is PINNED by a B1 Checks
  fixture measured against Chrome rather than asserted from
  spec text. A slot removed from its tree before the microtask
  runs still receives its event if it was signalled while in
  the tree (it remains a live wrapper; if its branch was
  released, the wrapper is gone and the signal is dropped with
  it - recorded as the honest consequence of ReleaseDetached
  semantics).

### 5. The tranches

B1 - assignment + rendering-tree relationships (engine +
bindings; NO rendering change, NO cascade change).
Engine: RootAssignment records + the standard's assignment
algorithms; the synchronous Mutated invalidator (section 2);
ScopeHostId journal stamp; ReleaseDetached shadow-subtree
hygiene; the ComposedTree service (operations 1-4 + 6's path
builder); attachShadow slotAssignment reaching the engine.
Bindings: assignedNodes/assignedElements honour {flatten};
assignedSlot answers from SlotOf; slotchange delivery per
section 4; the tranche-4 honest-empty comments replaced.
Checks (new section after 133): the section-2 mutation-class
matrix as fixtures (each class: mutate, assert assignedNodes/
assignedElements/assignedSlot WITHOUT any layout call in
between - observability independent of layout is itself under
test); fallback/nested/duplicate/closed/detached cases from
section 4; slotchange exactly-once per batch, batching across
several mutations in one task, ordering vs MutationObserver
(Chrome-measured); manual mode: automatic assignment
suppressed, record stored. WPT anchors: shadow-dom/slots.html,
Slottable-mixin.html, HTMLSlotElement-interface.html,
slotchange.html, slotchange-event.html,
assign-slottables-after-removing-shadow-tree-from-document.html.
Gates: both regimes + ParityChecks, counts accounted.

B2 - inheritance + scoped cascade. Slotted nodes inherit
through their flattened parent (the slot), per CSS Scoping's
flattened-tree inheritance; :host and :host(...) match the host
from inside the scope; ::slotted(...) matches assigned nodes
from the shadow scope's sheets with the standard's specificity
and encapsulation ordering (document rules still style
slottables as light DOM - they never stopped applying; shadow
rules reach them ONLY through ::slotted); the scoped cascade's
walk (Cascade.ComputeShadowSubtree + MatchesOrigin) consumes
the service's assignment/flattened operations instead of its
own Descendants-only walk where the two differ.
Checks: computed-style fixtures for inherit-through-slot,
:host variants, ::slotted matching + ordering against document
rules, reassignment restyle. WPT anchors: shadow-dom/
untriaged/styles/*, shadow-style-invalidation-vw-units.html,
slot-reassignment-with-pending-style-change.html.
CORPUS GAP, recorded plainly: the Tier 3 WPT extraction on the
rig (C:\Users\jprat\Documents\NCT-Browser-WPT-Files\
tier-3-real-browser) contains NO css/css-scoping directory -
its css tree is css-animations, css-font-loading, css-fonts,
css-transforms, css-transitions only. The shadow-dom corpus
(441 files) carries the slot behaviour above; :host/::slotted
reftest coverage must be extracted in a later wave or carried
by Checks fixtures alone. B2 does not block on the extraction;
it records which of its claims rest on fixtures only.

B3 - rendering integration. BoxGeneration's two
EffectiveChildren call sites move to the service's BoxChildren;
transforms, effects, clipping and overflow resolve over
flattened ancestry (a slotted node's containing/transform
context is its flattened position); hit testing keeps consuming
fragments by SourceNodeId (BrowserPageView.cs:4588) and gains
correct targets for slotted content, with ShadowNodesFor
attribution (BrowserPageView.cs:5012) unchanged in kind;
CommittedState.Flattened is published per section 3 and the
band index + snapshot painter consume committed distribution.
THE PAINTING-EQUIVALENCE MATRIX (the section-121 matrix
extended): gated paint / snapshot paint / indexed paint x
distribution states (named+default assignment live, fallback
shown, reassignment after mutation, nested slots, distribution
present below the fragment-index threshold, index disabled) -
bit-identical bitmaps asserted per cell, presence assertions
split per regime as section 121's correction taught.
WPT anchors: slot-fallback-content-001..009 (reftests),
invalidate-sibling-different-slots.html,
layout-slot-no-longer-assigned.html,
layout-slot-no-longer-fallback.html,
slot-display-contents-display-toggle.html,
declarative/declarative-shadow-dom-slot-assignment.html
(parser-created distribution).
Gates: both regimes + ParityChecks + the layout-compare
shadow fixture re-measured (blocker 5's fixture: the two
slottable light children must box, host-open height closes).

### 6. Interaction with the forced-ShadyDOM path

No detection, no special-casing: nothing in this design
branches on the presence, absence or configuration of any
polyfill, and no slot code path may consult a ShadyDOM global.
That is a correctness requirement, not hygiene: the same build
must serve pages that force ShadyDOM (YouTube's inline config:
force + noPatch + preferPerformance, tranche 2 record), pages
that use native shadow DOM, and pages that mix both across
components.

What the polyfill's emulation exercises, and what this design
must keep correct under it:

- Ordinary DOM mutation at high frequency: the polyfill's
  distribution is MutationObserver-driven and rewrites light
  DOM (it physically moves slottables and maintains its own
  assignment view). Every such operation is an ordinary
  mutation class from section 2's table; our assignment -
  derived state recomputed from the CURRENT tree - answers for
  the tree as it actually is after each polyfill rewrite. The
  polyfill layers its own semantics on top at the JS surface,
  exactly as it does over a native browser (where native
  slotchange also fires under it); our obligation is that the
  underlying operations stay spec-correct, not that the two
  views agree.
- MutationObserver fidelity: registration matching, subtree
  semantics and oldValue delivery are the polyfill's sensory
  system. They ride the same journal event this design's
  invalidator uses; B1 must not change MO-visible behaviour of
  any mutation class (the journal extension adds a field
  script cannot see).
- assignedNodes/assignedSlot honesty under patching: the
  polyfill patches interface prototypes (the tranche-4 realm
  problem is the current blocker there, Agenda A's ground, not
  this design's). B1's bindings members are host-dispatched
  like today's; if the polyfill wraps them, it wraps real
  answers. Nothing in B1-B3 may cache assignment state in the
  bindings where a patch could desynchronise it - assignment
  state lives in the engine, per section 1.
- slotchange coexistence: a native slotchange firing under the
  polyfill is what a real browser does; suppressing or
  duplicating it to "help" the emulation would be the
  special-casing this section forbids.

### 7. What this design does not decide

- Event retargeting rules and composed-path truncation in
  dispatch (operation 6 is provided; the dispatch consumer's
  semantics belong to the DOM-events work, Agenda A's realm
  ground included).
- Focus/sequential navigation over the flattened tree
  (FlattenedChildren is the substrate; the focus corpus in the
  shadow-dom WPT files is large and unscoped here).
- Declarative shadow DOM parsing (the parser path that creates
  roots and assignments from markup) - B3's WPT anchor uses it
  as a fixture source; building it is its own item if the
  parser does not already produce attachable roots.
- The browsing-context interaction (slots in iframe documents):
  assignment is per-BrowserDocument by construction, so frames
  inherit the design unchanged once child documents exist as
  real documents - no slot-specific frame work is created here.

---

## NATIVE CONSTRUCTION INVESTIGATION — advisor Q1–Q4 (evidence only, 2026-12-04)

Evidence and diagnosis only: no production code changed, no JSC
rebuild. Trees: the A1/A2 worktree `C:\dev\nct-yt1` (browser
5f0d4cf + the uncommitted A1/A2 implementation in
JavaScriptCoreEngine.cs + DomBindings.cs) and the pristine control
`C:\dev\nct-a12-base` (same HEAD, no A1/A2 changes). Every native
run below used the sanctioned JavaScriptCore.dll, SHA-256
55FE02DF8BF69782B795FD80C23B105859025FCEBD650D9FD31B76A57584CF41,
hash-verified in each harness output directory. Investigation
harnesses (scratch, outside the worktree): `C:\dev\mt-probe`
(raw C API), `C:\dev\mt-repro` (engine + bindings),
`C:\dev\viewrepro` (BrowserPageView), plus the A1/A2 session's own
`C:\dev\a12-checks-dbg` (an instrumented copy of this suite) and
`C:\dev\a12-repro2`.

### 1. Q1 — Option E feasibility (resetPrototype on a JSAPIGlobalObject)

**Pin verified.** `C:\dev\jsc-build\webkit` HEAD is e037ae1146
(= e037ae114683216e720af2f82f08b27a4bd2e516); its only working-tree
modification is `Source/JavaScriptCore/API/JSAPIGlobalObject.cpp`
— the existing NCT shim (module fetch/resolve bridges,
uncaught-exception bridge, promise-rejection tracker, native
microtask enqueue).

**The two construction paths at this pin are different cell types,
not one type with two prototypes.**
`JSGlobalContextCreateInGroup` (API/JSContextRef.cpp:138-163):

- NULL class (JSContextRef.cpp:146-152): creates a
  **JSAPIGlobalObject** — `final` class deriving directly from
  JSGlobalObject (API/JSAPIGlobalObject.h:40). Its constructor
  (API/JSAPIGlobalObject.cpp:498-499) passes its own
  GlobalObjectMethodTable (JSAPIGlobalObject.cpp:306-339), which
  carries every NCT hook: moduleLoaderImportModule / Resolve /
  Fetch / CreateImportMetaProperties (Fetch at :316),
  nctPromiseRejectionTracker (:319), and
  JSAPIGlobalObject::reportUncaughtExceptionAtEventLoop (:320,
  the Workstream A host forward).
- Non-NULL class (JSContextRef.cpp:154-158): creates a
  **JSCallbackObject<JSGlobalObject>** (s_info
  "CallbackGlobalObject", API/JSCallbackObject.cpp:47;
  StructureFlags at API/JSCallbackObject.h:140 include
  OverridesGetOwnPropertySlot, OverridesPut,
  ProhibitsPropertyCaching, GetOwnPropertySlotMayBeWrongAboutDontEnum).
  Its constructor (API/JSCallbackObjectFunctions.h:72-76) invokes
  JSGlobalObject(VM&, Structure*) with no method table, so the
  global runs with `baseGlobalObjectMethodTable()`
  (runtime/JSGlobalObject.cpp:670-693, selected at
  JSGlobalObject.cpp:877-897) — in which **all module-loader slots
  are nullptr** and promiseRejectionTracker /
  reportUncaughtExceptionAtEventLoop are the base implementations.

**The A1/A2 hidden cost, stated plainly:** the current A1/A2
construction (custom class "NctGlobalObject",
JavaScriptCoreEngine.cs) therefore does not merely change the
global's prototype. It silently replaces the global object's
dynamic type and drops the entire NCT method table — no module
loader at all, no rejection-tracker forward, no uncaught-exception
forward. (The free-function NCT exports in JSAPIGlobalObject.cpp —
NCTJSCEnqueueMicrotask, NCTJSCSetUnhandledRejectionCallback,
NCTJSCPromiseIsHandled — operate via toJS() on any JSGlobalObject
and are unaffected.) Any A1/A2 gate result obtained with the
custom-class construction was obtained with those hooks absent.

**resetPrototype exists and is the in-tree construction-time
mechanism.** Declared public at runtime/JSGlobalObject.h:1235;
defined at runtime/JSGlobalObject.cpp:2859-2867:

- early-out if the prototype is unchanged;
- `setPrototypeDirect(vm, prototype)` (ordinary structure
  transition);
- `fixupPrototypeChainWithObjectPrototype(vm)`
  (JSGlobalObject.cpp:2849-2857): walks `lastInPrototypeChain`
  (JSGlobalObject.cpp:2441-2447) and re-points the chain's last
  object at the realm's own `m_objectPrototype`;
- `setGlobalThis` with a **new JSGlobalProxy** whose structure
  carries the new prototype.

Call sites in the whole pinned tree (census, not sample):
API/JSContextRef.cpp:158 (the custom-class branch above — after
create()/finishCreation, under the JSLockHolder at
JSContextRef.cpp:144, before JSGlobalContextRetain/return) and
API/glib/JSCWrapperMap.cpp:108/110/112
(`WrapperMap::createContextWithJSWrapper`, applying it to a
JSCallbackObject<JSAPIWrapperGlobalObject> — an API-family global —
during context construction, before retain). The GLib API is not
compiled into NCT's JSCOnly build; it is cited as source precedent
that resetPrototype is the sanctioned way API front-ends set a
global's prototype at construction, including on JSAPIGlobalObject
family objects.

Invariants the operation assumes, from the definition and its
callers: (i) it operates on the global object itself — the
script-side immutability NCT measured in tranche 4
(Object.setPrototypeOf(window) throwing) is JSGlobalProxy
behaviour and does not bind this internal operation; (ii) it
**replaces m_globalThis with a fresh proxy**, so it must run
before the context is handed out and before any script exposure —
both in-tree callers do exactly this; (iii) the supplied chain's
tail is forcibly re-pointed to the realm's Object.prototype, so
the chain must be finite and object-valued to its tail (a chain
already ending at that Object.prototype is a no-op at the tail);
(iv) it is called with the API lock held, on the constructing
thread.

**E shape (not built; this investigation changes no code).** A new
extern "C" entry point inside API/JSAPIGlobalObject.cpp — the
existing shim file, which already includes APICast.h, JSLock.h,
StructureCreateInlines.h and hosts all NCT exports — that:

1. takes the group, holds JSLockHolder;
2. replicates JSContextRef.cpp:147 exactly:
   `JSAPIGlobalObject::create(vm, JSAPIGlobalObject::createStructure(vm, jsNull()))`
   — the global **remains a JSAPIGlobalObject**, method table and
   all NCT hooks intact;
3. builds the realm-local chain in-VM: a Window prototype object
   whose prototype is an EventTarget prototype object — plain
   objects on the realm's structures, or the prototype of a
   host-supplied JSClassRef obtained via
   `jsClass->prototype(globalObject)`, the same call
   JSContextRef.cpp:155 uses for the global class;
4. calls `globalObject->resetPrototype(vm, windowPrototype)` —
   the fixup appends the realm's Object.prototype at the tail,
   yielding Window.prototype -> EventTarget.prototype ->
   Object.prototype;
5. hands the two prototype objects back to the host (out-params)
   for population by the bindings, retains, and returns the
   context.

Diff isolation: one file, additive; JSContextRef.cpp untouched;
the production NULL-class path is preserved bit-for-bit for any
caller that does not opt into the new entry point.

**Named constraints.** (a) The chain objects must be created after
the global exists — they need its VM/structures, and a class
prototype needs the globalObject itself — so chain construction
belongs inside the entry point or in values it creates and hands
back; the host cannot pre-build them in another realm. (b)
resetPrototype must run before JSGlobalContextRetain hand-out and
before any evaluation; nothing may cache the pre-reset globalThis
proxy. (c) Per-realm: each realm gets its own chain objects; no
cross-realm sharing. (d) Obstacle check on JSAPIGlobalObject
itself: none found — it has no prototype-sensitive overrides, and
its createStructure prototype argument (jsNull,
JSAPIGlobalObject.cpp:510-518) is the same starting state the
custom-class branch is in when resetPrototype is called on it at
JSContextRef.cpp:158.

**B fallback, scoped against the same source** (stay with the
JSCallbackObject global; restore the hooks by sharing them).
Concretely it touches: runtime/JSGlobalObject.h (new per-global
applicability state), runtime/JSGlobalObject.cpp
(baseGlobalObjectMethodTable at :670-693 gains shared forwarders
where today the module slots are nullptr, plus the shared hook
bodies), API/JSAPIGlobalObject.cpp (hook bodies move or become
conditional), and API/JSContextRef.cpp (set the applicability flag
on both construction branches — a JSCallbackObject<JSGlobalObject>
is not a JSAPIGlobalObject, so a dynamic-type test cannot serve).
The advisor's named risk is concrete in the source: the NCT
callbacks are **process-global statics**
(JSAPIGlobalObject.cpp:68, :88, :106, :130), so a base-table hook
that consults them makes **every JSGlobalObject in the process**
route module fetches to NCT's host callback — the base table's
nullptr module slots are deliberate (a plain global has no
loader). B is a materially larger, less isolated diff than E, and
it still leaves the global a JSCallbackObject with callback-path
property semantics.

**Q1 verdict: E FEASIBLE, with the constraints above. B is not
needed if E is taken.**

### 2. Q2/Q3 — the microtask-ordering attribution

The disputed observation is the Checks assertion
`__o.join(',') == "q,p"` — "queueMicrotask orders with promise
continuations" (Checks Program.cs:354; the Check helper at
Program.cs:24-28 throws on failure). Script: `queueMicrotask(() =>
__o.push('q')); Promise.resolve().then(() => __o.push('p'))`, read
back by a separate Evaluate after RunScriptsAsync. q rides the
shim's NCTJSCEnqueueMicrotask -> NCTMicrotaskDispatcher -> the VM
microtask queue (API/JSAPIGlobalObject.cpp, NCTMicrotaskDispatcher
+ NCTJSCEnqueueMicrotask); p is an ordinary promise reaction on
the same queue.

**2.1 Construction alone: does NOT reproduce (mt-probe).**
Standalone raw-C-API harness, sanctioned DLL, no NCT bindings,
comparing JSGlobalContextCreateInGroup with a NULL class (path N,
JSAPIGlobalObject) vs an A1-shaped custom class (path C,
JSCallbackObject<JSGlobalObject>; name-only class definition
mirroring A1's CreateGlobalObjectClass). Exact ordered trace,
q-first scenario (identical on both paths, 3/3 repetitions):

```
host: context created
js: enter outer script
host __enqueueNative: NCTJSCEnqueueMicrotask -> True
js: enqueued q
js: enqueued p
js: leave outer script
js: execute q
host __enqueueNative: NCTJSCEnqueueMicrotask -> True
js: execute p
host __enqueueNative: NCTJSCEnqueueMicrotask -> True
js: execute q2 (nested native, enqueued by q)
js: execute p-from-q (promise, enqueued by q)
js: execute p2 (nested promise, enqueued by p)
js: execute q-from-p (native, enqueued by p)
host: outer evaluate returned
js: second evaluate (ping)
host: second evaluate returned
host: context released
```

The checkpoint runs inside JSEvaluateScript before it returns and
drains the single VM queue in strict FIFO order, nested jobs
interleaved by enqueue order. The p-first scenario inverts
cleanly (p, q, p2, q-from-p, q2, p-from-q) on both paths. The
Checks-shaped scenario reads back [q,p] on both paths. **The two
paths' traces are byte-identical in every scenario.** Source
reason: the microtask queue is a VM property, not a
global-object-type property — both global kinds take
`m_microtaskQueue(vm.defaultMicrotaskQueue())` from the same
JSGlobalObject constructor (runtime/JSGlobalObject.cpp:880), and
queueMicrotaskSlow (JSGlobalObject.cpp:3698+) enqueues onto it
identically.

**2.2 Engine + bindings, no view/owner: does NOT reproduce
(mt-repro).** The Checks script verbatim through the real
JavaScriptCoreEngine + BindDocument on an empty document, 8 cycles
per tree: [q,p] x8 on the A1/A2 tree AND [q,p] x8 on the pristine
base tree.

**2.3 View + owner, isolated §7 shape: does NOT reproduce
(viewrepro).** BrowserPageView + LoadBytesAsync (real HTML script)
+ RunScriptsAsync + immediate Evaluate readback, fresh view per
cycle and reused-view multi-navigation variants, both trees, owner
pump on and off: [q,p] in all 42 cycles; owner state at readback
was Claimed in the defaults cells.

**2.4 In situ (full suite): DOES reproduce — and the defect is
loss, not order.** The A1/A2 session's instrumented suite copy
(C:\dev\a12-checks-dbg; its only difference from the worktree
Checks is seven diagnostic lines inserted before the check)
captures the actual value before the check's own Evaluate:

- Owner pump OFF (dbg): `DBG __o = [p]` — the promise callback
  ran; the queueMicrotask callback **never ran**: not after the
  script, not after an extra Evaluate, not after PumpScriptTasks
  (returned 0), and a **fresh** queueMicrotask('q2') enqueued via
  Evaluate afterwards also never ran (`__o after fresh qmt = [p]`,
  `__o after pump = [p]`). Task errors and diagnostics empty;
  typeof queueMicrotask = function. The clean (uninstrumented)
  suite on the same tree and regime dies at the same check
  (stderr captured: CHECK FAILED at Program.cs:354).
- Owner pump ON / production defaults (dbg): `DBG __o = [q,p]`,
  fresh qmt extends it to [q,p,q2] — correct. (The dbg copy's own
  death at the check in this regime is an artefact of its
  instrumentation: the diagnostic q2 push makes __o "q,p,q2"
  before the check reads it. Any defaults-regime "failure"
  reported from the instrumented copy after that instrumentation
  was added — the 13:59:03 and 14:00:32 deaths — is stale by
  construction.) The clean suite at defaults on the A1/A2 tree
  passes the check (see §3.4).

**2.5 Mechanism classification** (against the advisor's candidate
classes):

- Queue-routing discrepancy at the JSC level: **refuted** — one
  VM default queue for both constructions (§2.1 + source).
- Shared-queue drain semantics: **refuted** — identical checkpoint
  position and FIFO behaviour on both paths (§2.1).
- Construction change alone: **refuted** — §2.1-2.3.
- Owner-scheduling interaction: **not supported in its original
  direction** — the in-situ failure occurs with the owner pump
  OFF; at defaults (owner on) the check passes on this tree.
- Stale observation: **partially sustained** — the
  defaults-regime dbg deaths were instrumentation artefacts
  (§2.4); the owner-off failure is real and current, so the
  observation is not wholly stale.
- Managed binding boundary: **the mechanism is narrowed to here.**
  In the full-suite §7 flow (FakeParser synthetic documents,
  multi-navigation view, owner-off regime) on the A1/A2 tree,
  native-enqueued callbacks for the live realm are **silently
  discarded** — the dispatcher's design discards exactly this way
  when the per-context alive state is down (NCTMicrotaskDispatcher
  run()/isRunnable() consult the state flipped by
  NCTJSCInvalidateMicrotaskContext, which DomBindings.Dispose
  calls on the engine's context — DomBindings-yt1.cs:14723; and
  JavaScriptCoreEngine.BindDocument disposes the previous bindings
  on every rebind of the engine's single context). Two
  sub-candidates remain at this seam, discriminated by one
  observation the fixer can make with a trace (this investigation
  changes no production code to make it): (a) an invalidation
  issued for a superseded bindings generation lands on the live
  realm's state (pointer-keyed state map + deferred disposal
  ordering), or (b) the enqueue targets a superseded context while
  the executing realm is a different one. What is established is
  the boundary and the failure mode (loss, not mis-ordering); the
  A1/A2 attribution to "the construction change" as a JSC property
  is **not** sustained.

### 3. Q4 — the silent deaths (0xE0434352)

**3.1 The suite's failure mode is a throw, by design.** The Checks
helper (Program.cs:24-28) throws
`System.Exception("CHECK FAILED: " + name)` on any failed check,
unhandled. The CLR terminates the process; KERNELBASE raises
0xE0434352 (signed exit -532462766); Windows logs Application
Error 1000 + a .NET Runtime 1026 naming the check + a WER report
+ a dump. Such a death is "silent" only when the runner does not
capture stdout/stderr — at OS level it is fully attributed. This
is the suite's ordinary red-run signature across all programmes
(28 .NET Runtime 1026 / 30 Application Error 1000 events for
Nct.Browser.Checks.exe on 2026-12-04, spanning every tranche's
development runs).

**3.2 Census of the A1/A2 window (2026-12-04 13:32-14:00).** Nine
Checks dumps in %LOCALAPPDATA%\CrashDumps (13:32:38, 13:40:45,
13:43:55, 13:44:37, 13:51:31, 13:53:52, 13:57:42, 13:59:05,
14:00:33). Corrections to the brief's premises: there is **no**
per-exe WER LocalDumps registry key and `C:\dev\a12-dumps` is
empty — the dumps went to the default CrashDumps location. Two
death signatures appear:

- **Signature A (CLR20r3, WER type 5, with 1026):** the harness
  Check throw of §3.1. Attested queueMicrotask deaths: 13:43:53
  and 13:44:35 (worktree Checks), 13:51:28 / 13:59:03 / 14:00:32
  (instrumented copy), 13:57:40 (worktree Checks) — the 13:59 and
  14:00 dbg deaths carry the §2.4 instrumentation caveat (regime
  not recorded for them; the value evidence in §2.4 was gathered
  fresh in this investigation under both regimes).
- **Signature B (APPCRASH, WER type 4, NO 1026, fault bucket
  1293748111845635676):** same exception code, same faulting
  module (KERNELBASE.dll) and offset (0xc569a), but **no managed
  unhandled-exception report at all**. Attested 13:32:36 and
  13:40:43 (worktree Checks; their specific failing point is not
  attested — no 1026 exists for them), and reproduced fresh in
  §3.4.

**3.3 Standalone §9 repro does not die.** `C:\dev\a12-repro2`
(40 engine bind/dispose churn cycles with EventTarget use, then
the §9-shaped view load/run-scripts/relayout/controls flow) runs
clean on the current A1/A2 tree (controls=2, exit 0).

**3.4 Four-cell reproduction (this investigation, exact hashes).**
Checks apphost SHA-256 0EC9FC9F...0314 in all cells;
JavaScriptCore.dll 55FE02DF...CF41 in all cells.

| Cell | Core.dll SHA-256 | Result |
|---|---|---|
| A1/A2 tree, production defaults | CB00D1F9...07A | queueMicrotask check **passed**; died in §9 — stdout ends at "Browser bidi checks passed" (66 ok), before the first §9 ok line; exit -532462766 (0xE0434352); **Signature B** (Application Error 14:21:17, PID 25096, dump Nct.Browser.Checks.exe.25096.dmp; no 1026; captured stderr empty) |
| A1/A2 tree, NCT_OWNER_PUMP=0 | CB00D1F9...07A | died at the §7 queueMicrotask check (Program.cs:354), 51 ok, **Signature A** (stderr: CHECK FAILED: queueMicrotask orders with promise continuations) |
| Pristine base, production defaults | 99C55B82...41 | **exit 0, 2001 ok / 0 failed**, 173 s |
| Pristine base, NCT_OWNER_PUMP=0 | 99C55B82...41 | **exit 0, 1999 ok / 0 failed**, 150 s |

**3.5 Owner-thread disposal hypothesis: tested, not supported.**
The advisor's candidate (the previously encountered intermittent
owner-thread disposal crash, scrolling programme §107k) predicts
deaths tied to owner machinery. Observed: the §7 death occurs
with the owner pump **off** (no owner thread exists); the §9
death's Signature B has no managed exception record, whereas the
§107k disposal crash manifested as an unhandled managed
ObjectDisposedException (which produces a 1026); and the pristine
tree does not die in either regime under the same suite. The
hypothesis does not explain this population.

**3.6 Classification.**

- §7 deaths (Signature A): **mechanism established** — the
  suite's own Check throw on a genuinely wrong readback (§2.4:
  __o=[p]); the underlying product defect is the §2.5 binding-
  boundary microtask loss. Not a crash in the native sense; not
  fixed by anything in this investigation.
- §9 defaults death (Signature B): **correlated with the A1/A2
  tree; mechanism unresolved with evidence.** It occurs only on
  the A1/A2 tree, only at production defaults, somewhere in §9's
  opening moves (view creation / LoadBytesAsync / RunScriptsAsync
  / Relayout / GetControls / first checks) after the bidi section
  — and not in the §9-shaped standalone repro (§3.3), so it needs
  full-suite context (prior sections' state). The absence of any
  managed exception record with a CLR exit code is consistent
  with an unhandled exception escaping a native->managed callback
  boundary, a FailFast, or a stack overflow; the evidence does not
  discriminate. No dump-analysis tooling exists on the rig (no
  dotnet-dump / cdb / windbg); the dump from the reproduction run
  is preserved at %LOCALAPPDATA%\CrashDumps\
  Nct.Browser.Checks.exe.25096.dmp for whoever takes the fix.
  It is **not** described as fixed by anything.

### Explicit answers

- **Q1 (Option E):** Feasible, with named constraints (§1). The
  internal `JSGlobalObject::resetPrototype` exists at this pin
  (runtime/JSGlobalObject.h:1235; runtime/JSGlobalObject.cpp:
  2859-2867), is called during construction by both API front-ends
  that set a global's prototype (API/JSContextRef.cpp:158;
  API/glib/JSCWrapperMap.cpp:108-112), and can be applied to a
  JSAPIGlobalObject by a narrowly scoped NCT entry point in the
  existing shim file — the global remains a JSAPIGlobalObject with
  its method table (and therefore all existing NCT hooks) intact.
  The B fallback is scoped at §1: it touches the core global-object
  class and both construction branches, and the advisor's named
  risk (every native global acquiring NCT services) is real in the
  source — the NCT callbacks are process-global statics and the
  base table's module slots are nullptr by design.
- **Q2/Q3 (microtask attribution):** The failure does **not**
  reproduce with the construction change alone — traces for the
  two global constructions are byte-identical (§2.1), and
  engine-level and view-level repros pass on both trees
  (§2.2-2.3). In situ it reproduces on the A1/A2 tree in the
  owner-off regime, and the defect is **loss, not mis-ordering**:
  __o=[p], native-enqueued callbacks never execute while promise
  jobs on the same realm do (§2.4). Mechanism narrowed to the
  managed binding boundary (dispatcher alive-state / context
  lifecycle at the DomBindings disposal seam), with two named
  sub-candidates and the discriminating observation recorded
  (§2.5). Queue-routing and drain-semantics explanations are
  refuted; the defaults-regime dbg deaths were instrumentation
  artefacts (stale observation, partially sustained).
- **Q4 (silent death):** Two populations, both correlated with
  the A1/A2 tree and absent on the pristine tree in both regimes
  (§3.4). The §7 deaths are the harness's Check throw (mechanism
  established; §3.1, §3.6) — "silent" only when output is not
  captured. The §9 defaults death shares the exit code but has no
  managed exception record (Signature B) and is unresolved with
  evidence (§3.6); the owner-thread disposal hypothesis was
  tested explicitly and is not supported (§3.5). Nothing in this
  section is described as fixed.


---

## NATIVE RUNTIME TRANCHE — stages 1–3 (Option E built, rebuilt, certified; 2026-12-04)

Execution record for the advisor-approved native sequence, stages
1–3. Stage 4 (managed reintegration) is separately briefed and has
NOT started. No browser-repo commits were made by this tranche; the
worktree carries: the updated patch file, the staged new DLL
(git-ignored), and this record.

### Stage 1 — Option E in the shim

`NCTJSCCreateRealmContext` added to
`Source/JavaScriptCore/API/JSAPIGlobalObject.cpp` (the only JSC
source change; the patch file `tools/javascriptcore/module-shim.patch`
was regenerated from the tree and is the source of truth). The entry
point:

- replicates the stock NULL-class creation exactly
  (`JSAPIGlobalObject::create(vm, JSAPIGlobalObject::createStructure(vm, jsNull()))`)
  — the global REMAINS a JSAPIGlobalObject; every NCT method-table
  hook (module loader, rejection tracker, uncaught-exception
  forward) is untouched;
- builds the realm-local chain in the new realm's VM with
  `constructEmptyObject`: EventTarget.prototype (prototype = the
  realm's Object.prototype), Window.prototype (prototype =
  EventTarget.prototype);
- calls `JSGlobalObject::resetPrototype(vm, windowPrototype)`
  BEFORE `JSGlobalContextRetain` and before any evaluation;
- returns the retained context plus three out-params: the FINAL
  JSGlobalProxy (`globalObject->globalThis()` read after
  resetPrototype — never an earlier cached pointer), the realm's
  Window.prototype, and the realm's EventTarget.prototype.

Contract (stated in the shim source): group may be nullptr (new
context group, as the stock function); out-param refs are borrowed,
rooted by the global object while the context is retained (callers
keeping them longer must JSValueProtect); the chain is per-realm,
never shared; out-params are nulled up front and the context is
handed out only after construction completes in full (JSC
allocation failure is a process abort by engine design — there is
no soft-failure path); no page-accessible prototype replacement is
added (the JSGlobalProxy immutability stands). The export is
additive; all existing exports and hooks are preserved, and the
managed side must REQUIRE this export for the new realm
architecture — absence fails loudly, no fallback to
JSGlobalContextCreateInGroup (proven in stage 3).

Two compile corrections during the build, both in the new code
only: `JSC::initialize` needs `InitializeThreading.h`, and the
out-params take the `toRef(JSObject*)` overload (the JSValue
overload yields the const JSValueRef).

### Stage 2 — rebuild + provenance

Built with `C:\dev\jsc-rebuild.ps1` (ninja, JSCOnly/Release,
clang-cl from VS 18 Community, ICU 77.1) on the pinned tree
(e037ae114683216e720af2f82f08b27a4bd2e516; only
JSAPIGlobalObject.cpp modified).

Environment findings (recorded because they will recur): (a) the
build does NOT run from an SSH Session-0 shell — the build tree's
header copies are CMake symlinks, and Windows refuses traversal of
those reparse points from the SSH session's trust context
("untrusted mount point"); the build ran in the user's interactive
session via the established self-unregistering scheduled-task
pattern. (b) The tree's precompiled header was stale against the
recopied headers; deleting `cmake_pch.cxx.pch` forced a 167-object
rebuild, which then completed clean (ninja exit=0).

- New JavaScriptCore.dll SHA-256:
  **EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52**
- Export diff vs the sanctioned DLL (dumpbin /exports): 5,025 →
  5,026 exports; the ONLY addition is `NCTJSCCreateRealmContext`;
  zero removed.
- The old DLL is preserved at
  `C:\dev\jsc-build\rollback\JavaScriptCore-55FE02DF.dll` with
  `ROLLBACK-NOTE.txt` (hash + restore instruction).
- The new DLL is staged ONLY in this worktree's native folder
  (`src\Nct.Browser.Core\JavaScript\native\win-x64\`); no other
  checkout's native folder was touched.

### Stage 3 — certification (standalone native harness)

Harness: `C:\dev\nct-cert\` (extends the A0 spike pattern; drives
the new entry point through the C API directly; production
bindings not involved). Logs: `cert-new.log` (run 1),
`cert-new2.log` (run 2) beside it; run directories `run-old\` /
`run-new\` carry the dependency set with the respective DLL.

Capability contract, proven first: against the OLD DLL the harness
exits 3 with "CAPABILITY ABSENT … NOT falling back to
JSGlobalContextCreateInGroup".

Run 1: 90 checks, 3 failed — all three classified as HARNESS
defects, not construction defects, with evidence: (i) an
absent-property probe compared JSObjectGetProperty against
IntPtr.Zero, but an absent property returns the undefined VALUE
(fixed to JSValueIsUndefined); (ii) a FIFO expectation was written
against the wrong enqueue order — the native callback was enqueued
before the promise reaction, and the engine delivered in enqueue
order, which is the correct order (expectation corrected);
(iii) a module fixture pushed to `globalThis.__order`, which that
realm had never initialised — the import settled and the module
itself threw on the harness's missing setup (setup added). The
harness was fixed and re-run in full; nothing in the shim or the
construction changed between runs.

Run 2: **90 checks, 0 failed — ALL GATES PASS.**

- **N1 construction/identity — PASS (24 checks).** The returned
  proxy IS what JSContextGetGlobalObject returns (pointer-equal);
  the native chain is exactly returned-Window.prototype →
  returned-EventTarget.prototype → the realm's Object.prototype,
  and JS agrees; a distinct Window position exists before page
  execution; `Object.setPrototypeOf(globalThis, …)` still throws
  the immutable-prototype TypeError and the chain is unchanged
  after the attempt; window/self/globalThis/top-level-this hold
  through the final proxy; a host method placed as an own property
  of EventTarget.prototype resolves and runs through the global
  while its descriptor lives on the prototype, not the global (the
  ShadyDOM save shape); Object.prototype and both chain objects
  are realm-local, and patching realm A's EventTarget.prototype
  does not reach realm B; classic scripts behave; brand validation
  repeated against this construction (genuine wrapper ok, forged
  receiver and wrong-brand wrapper both TypeError "Illegal
  invocation").
- **N2 module contract — PASS (24 checks).** On Option E realms:
  static order (dependency before importer), live bindings,
  single evaluation under repeated/concurrent imports (identical
  namespace), transitive and cyclic graphs, realm identity shared
  with classic scripts, nested dynamic import, top-level await
  success + rejection, import.meta.url, redirect-alias identity
  (requested and final URLs yield the identical module record;
  import.meta.url is the final URL), and the error paths (syntax,
  missing export, missing dependency through the fetch contract).
  A fresh realm re-evaluates the graph independently. The OLD
  construction passes the same contract subset — no regression.
  Documented residuals retained, not re-litigated: redirect
  identity for the first dynamic import; data:/blob: rejection.
- **N3 microtasks — PASS (21 checks).** Exact FIFO against native
  promise jobs (directly through NCTJSCEnqueueMicrotask and
  through the production-shaped JS queueMicrotask), nested drain
  within the checkpoint, enqueue from inside a reaction,
  non-callable → false from the export / synchronous TypeError
  from the JS surface, strict undefined receiver + zero arguments
  (A1), throwing callback forwarded once with the original value
  (Error, string, and number cases) while its successor runs,
  retirement (a retired context's queued callback never executes).
  MutationObserver is certified at harness level (a JS observer
  whose delivery rides the same native-backed queueMicrotask:
  two mutations batch into one 2-record delivery, ordered after
  an earlier promise job) — the bindings' own observer is managed
  code, outside this artifact. Under global Promise REPLACEMENT
  and under Promise.prototype.then PATCHING, native enqueue,
  intrinsic reactions, and module settlement all still deliver
  (the Sourcepoint shape). The original Workstream A fixtures —
  Checks §94's pinned Chrome reference traces — were re-run at
  native level (fixture scripts verbatim; DOM/timer scaffolding
  replaced by harness shims): reduction.html (fixture A),
  fixture-b.html, and fixture-c.html (combined) each reproduce
  their full reference log exactly, with no synchronous errors.
- **N4 rejection reporting — PASS (13 checks).** Tracker ordering
  (base before forward) is source-verified in the shim; its
  observable consequence is pinned here: unhandled rejection
  reported exactly once with identity preserved (the reported
  promise IS the rejected object), no double invocation across
  checkpoints, early-handled silent (Handle forward seen),
  later-handled produces the Handle forward after the report
  (this embedding's rejectionhandled signal), and
  NCTJSCPromiseIsHandled answers from native state both ways.
  Two live realms route to the owning realm only. Retired realm:
  a rejection created natively outside a script checkpoint was
  reported before/at disposal (the native call path checkpoints —
  count 1, recorded as observed), and after disposal no
  notification fires, none is routed to a later realm, and there
  is no crash.
- **N5 intrinsic host promises — PASS (3 checks, scoped).**
  fetch/Response/crypto/Blob are binding-provided surfaces
  (managed DomBindings), not exports of this DLL, so their
  promise construction cannot be exercised by a native harness —
  that part of the gate is NOT RUN here and is named for the
  managed Checks in the reintegration tranche. What this artifact
  owns is certified: host promises constructed from the realm's
  captured intrinsic Promise settle natively with the global
  Promise overwritten and with Promise.prototype.then patched.
- **ABI/lifecycle — PASS (5 checks + the stage-2 export diff).**
  Four simultaneous realms (three sharing one context group)
  evaluate independently with distinct chain objects; 25
  create/teardown cycles under load (pending microtask at
  retirement, a module evaluation in flight, rejection tracking
  during disposal) finalize all 250 branded wrappers exactly once,
  leak no rejection notification into later realms, and a fresh
  realm constructs and evaluates cleanly afterwards.

**Stage 1–3 verdict: Option E is built and the rebuilt artifact
is certified independently of the production binding migration.
The certified DLL (EB2ABB0F…) is staged in this worktree only;
managed reintegration is the next tranche.**


## Reintegration tranche — stage 4: the microtask loss, mechanism found (2026-12-04)

The investigation's two sub-candidates are both REFUTED by the
discriminating trace (`NCT_MICROTASK_TRACE=1`, env-gated
instrumentation in DomBindings/JavaScriptCoreEngine, kept in the
tree). In the failing full-suite run (owner-off, death at the
section-7 queueMicrotask readback exactly as recorded):

- Every `DomBindings.Dispose` invalidation was `isSelf=True`
  against its own already-releasing context; the failing
  generation (scriptView generation 4, bindings instance 6, a
  FRESH context) was never invalidated; its installed
  queueMicrotask read back the identical function pointer; yet no
  enqueue ever fired for its callback.
- Identity tracing (host-function object + its GCHandle private
  data) showed why: the failing generation's queueMicrotask
  object was created with one GCHandle value; ~1ms later
  `AbortSignal.abort`'s object was created with THE SAME value —
  impossible for two live handles. The page's call to the
  queueMicrotask object dispatched, per its private data, to the
  AbortSignal.abort host function, which consumed the callback
  as an abort reason and returned normally. The intrinsic
  promise job ran; the native callback was silently swallowed by
  the wrong handler: `__o = [p]`.

**Mechanism.** `OnFinalize` — the one shared finalize for every
private-data class — freed `GCHandle.FromIntPtr(priv)` with no
identity check. This JSC build delivers duplicate/stale
finalizes (393 FINALIZE lines in the traced run; the same object
finalized twice in one burst, the second finding its slot
already reallocated to a live object). The second free kills a
LIVE object's handle; the slot reallocates to the next host
function; the first object's private data then resolves to the
wrong handler. Four lifetimes were conflated: the private-data
HANDLE's lifetime was tied to an unreliable finalize instead of
to its object. Isolated repros (bare engine; a four-navigation
Lexbor view) do not reproduce — full-suite finalize pressure is
required, consistent with the investigation's earlier
non-reproductions.

**Fix (DomBindings.cs).** (1) `OnFinalize` keeps an
address-keyed exactly-once guard (a static `HashSet<IntPtr>`
under a lock): the first finalize per object address frees its
handle; duplicate/stale finalizes for the same address are
skipped. Sound by induction — a slot value is only reallocated
after its owner's first free, so no live object can ever hold a
value a stale finalize later frees. The residual failure mode
is a bounded handle leak if a finalized object's address is
ever reused (its finalize is then skipped) — a recorded
trade-off, in place of dispatch corruption. (2) Dispatch-time
identity validation: `HostFunction` records its JS object;
`CallHostFunction` drops a call whose receiver object is not
the recorded one (silent undefined) — defence in depth, so any
residual cross-talk can never execute the wrong handler. The
forbidden fixes were honoured: the Dispose invalidation call
stands; no alive-state is reactivated.

**Advisor close-out Q2 — answered.** The loss occurred at the
section-7 view's generation-3 → generation-4 transition, but
NOT via invalidation: during generation 4's OWN bindings
construction, a stale finalize (for an earlier object at a
recycled address) freed generation 4's freshly created
queueMicrotask handle; the slot reallocated ~1ms later to
AbortSignal.abort, created in the same construction. The
correction distinguishes generations by construction, not by
generation counters: a handle now lives exactly as long as its
object (exactly-once finalization per object address), and a
dispatch executes only when the receiver IS the object the
handler was created for — a callback can only ever reach its
own generation's handler.

**Regression evidence.** With the fix, the traced owner-off run
passes section 7; the trace shows 0 identity mismatches, 0
enqueue failures and 1,889 skipped duplicate finalizes (the
guard is heavily load-bearing under suite pressure). New Checks
section 135 (9 checks) pins the generation contract:
enqueue-while-valid executes; post-rebind FIFO with promise
jobs; a retired generation's pending timer and its microtask
never execute (fresh-generation positive control); three
successive rebinds lose nothing; an eight-cycle engine loop
under host-object finalize pressure (successor created and
bound before predecessor disposal) keeps [q,p]; full disposal
retires everything. Section 135 passes in both regimes (stage-6
gate records below).

**One correction to the investigation record.** The first
post-fix run died later, in the modules section ("Could not
import the module" for every import). Isolation assigned that
failure: pristine `5f0d4cf` managed code + the certified
EB2ABB0F DLL passes the full suite (exit 0, owner-off) — the
module failure belonged to the A1/A2 custom-class construction,
not to the stage-4 fix and not to the new DLL. Stage 5 removed
that construction.

## Reintegration tranche — stage 5: A1/A2 reintegrated onto Option E (2026-12-04)

- `JavaScriptCoreEngine` creates the realm through
  `NCTJSCCreateRealmContext` and REQUIRES it:
  `RealmConstructionAvailable` probes the export, and its
  absence throws `NotSupportedException` in the constructor —
  no fallback to `JSGlobalContextCreateInGroup` (that import,
  the A1 custom-class factory and the engine's
  `JSClassDefinition` struct are removed). The engine stores
  the construction-returned triple (final globalThis proxy,
  Window.prototype, EventTarget.prototype) and passes it to
  DomBindings at BindDocument.
- `DomBindings.InstallRealmInfrastructure` adopts the returned
  objects as authoritative and ASSERTS the chain at
  construction: the context's global object IS the returned
  final proxy; its prototype IS the returned Window.prototype;
  that object's prototype IS the returned
  EventTarget.prototype — a mismatch throws. The A1 adoption
  block (probe-instance class prototype as the
  EventTarget.prototype, global-prototype adoption,
  `JSObjectSetPrototype` re-chaining of the window prototype)
  is removed. The EventTarget class remains for what a plain
  object cannot provide — the private-data brand/finalization
  for standalone targets and the parentClass chain for the
  wrapper classes — with its own prototype object spliced
  ABOVE the authoritative object, so wrapper and standalone
  chains reach the same construction-returned
  EventTarget.prototype the window chain reaches. Carried over
  from the A1/A2 attempt, unchanged: the registry-grown
  EventTarget entry, explicit member descriptors (the audit
  result stands — JSC supplies no conforming member
  descriptors), one listener registry for all receivers, brand
  validation, and no `Symbol.hasInstance` compensation for
  EventTarget.
- First gate on the reintegrated tree (production defaults):
  Checks exit 0 at exactly the tranche-4 baseline, 2001 ok —
  the module section whole again (the A1 construction's
  failure mode gone with it), section 7 exact.

## Reintegration tranche — stage 6: integrated gates (2026-12-04)

All runs from `C:\dev\nct-yt1` with explicit paths; every run's
output directory carried JavaScriptCore.dll
EB2ABB0F…1767DB52 (the certified Option E artifact).

- Checks, production defaults: exit 0, 2001 ok (tree before
  sections 134/135; the final tree's defaults runs are the
  stage-7 set, at 2026).
- Checks, `NCT_OWNER_PUMP=0`: exit 0, 2008 ok = 1999 baseline
  + 9 (section 135).
- Checks, `NCT_FRAG_INDEX=0`: exit 0, 2026 ok = 2001 baseline
  + 9 (section 135) + 16 (section 134).
- Every delta from the 2001/1999/2001 baselines is accounted:
  the only additions are sections 134 and 135. Section 7's
  assertions are unchanged and pass in both regimes, including
  the [q,p] readback that died before the stage-4 fix.
  Sections 80/94–98/107/113–115/116–133 stand at full counts.
- ParityChecks: exit 0.
- N5 remainder (the part the native harness could not
  exercise): the binding-provided intrinsic-promise surfaces —
  fetch, Response body, crypto, Blob promises — are exercised
  by the managed Checks (the fetch, host-promise, CORS,
  fetch-origin and storage sections); all pass under the new
  construction in every regime above.
- Application smoke: the Release app was built from this
  worktree (exe 32CCE03C…22D, Core EDF82888…17A, the certified
  JavaScriptCore in the app output). The headless attempts
  below each navigated, rendered, settled and shut down clean
  (leftoverNct=0 in every result file).
- **Tom's Hardware sentinel: PASS on its named criterion.**
  The attempt settled stable in 52.5s inside the 60s bound and
  produced a full comparison (938 compared pairs; NCT 1108 /
  Chrome 1502 elements); the fwcdn modules evaluated (the
  fwn.js module graph and script); clean shutdown. Observed
  standing-class gaps on the page — two modules failing on
  `window.reliableDOMContentLoaded`, three "Unsupported
  selector syntax" throws — are named, not hidden: they are
  not settlement failures and not in this tranche's changed
  surface (the selector engine is untouched).
- Comparison suite / staircase: NOT re-run. Their
  live-session launcher scripts (launch-app.ps1,
  launch-chrome-ref.ps1, serve-testpages.ps1) are not present
  in this worktree, and the tranche changes no layout, paint
  or scroll code; the correspondence surface is covered by
  the headless layout-compare attempts (YouTube home/watch,
  Tom's Hardware) and ParityChecks. Recorded as a scoping
  decision for the advisor, not a silent skip.

## Reintegration tranche — stage 7: Signature B reassessment (2026-12-04)

Repeated full-suite runs on the final E tree (Checks DLL
3EAEFE87…F0EE, Core EDF82888…17A, JavaScriptCore
EB2ABB0F…DB52 in the output directory):

- Production defaults ×3: exit 0, 2026 ok each.
- `NCT_OWNER_PUMP=0` ×3: exit 0, 2024 ok each
  (1999 baseline + sections 134/135).
- No stderr output in any run; no new crash dumps (the
  CrashDumps folder's newest Checks dump is 15:17, from the
  day's pre-fix failing runs; the stage 5–7 runs produced
  none). Together with the stage-5/6 gates, that is nine
  consecutive clean full-suite runs on E-construction trees.

**Verdict: Signature B did not recur.** It is recorded as an
unresolved failure OF THE REJECTED A1 CANDIDATE (the
custom-class construction), not of the adopted design. The
evidence is preserved untouched: the dump
`%LOCALAPPDATA%\CrashDumps\Nct.Browser.Checks.exe.25096.dmp`
(14:21, 4,210,448 bytes) and the A1-era hashes in the
investigation record above. The hypothesis noted during
stage 4 — that the private-data handle cross-talk is a
plausible sibling mechanism for a no-managed-record native
death — remains a hypothesis: nothing in this tranche's
evidence links them, and the claim is not made. If a future
run on the E tree ever dies with 0xE0434352 and no managed
record, it reopens as its own blocker on sight.

## Reintegration tranche — stage 8: section 134, the A2 acceptance (2026-12-04)

Section 134 (16 checks) is written against the final Option E
construction and passes in the certification runs (stage 7's
set, which includes it). It asserts, on a live page realm:

- the global's chain is window → Window.prototype →
  EventTarget.prototype, the construction-returned objects;
- the node chain and the window chain reach the SAME
  EventTarget.prototype object, and the document's chain
  reaches it too (authoritative-prototype identity);
- the save/patch/restore cycle in LOOKUP-EFFECT form: a
  wrapper installed on EventTarget.prototype is what an
  existing wrapper's, a future wrapper's and the window
  receiver's `addEventListener` lookups resolve to; the
  wrapped original still registers; restoring the saved
  original restores lookup;
- the saved original is callable via apply on another
  receiver; an invalid receiver is rejected with a TypeError
  (brand validation);
- `new EventTarget()` constructs a functional standalone
  target; an own property shadows the prototype member for
  that instance only and deleting it restores lookup;
- registration/removal, propagation (child → parent),
  stopPropagation, and preventDefault (dispatch returns
  false, defaultPrevented set);
- realm separation: a second realm's EventTarget.prototype
  is a different object, untouched by the first realm's
  patch;
- global immutability: `Reflect.setPrototypeOf(window, {})`
  reports false and the chain is unchanged;
- a JS subclass of EventTarget constructs instances that
  resolve as EventTarget with working listeners
  (native-vs-JS instanceof both covered: wrappers and
  standalone targets natively, the subclass through JS).

**Checks-audit strengthening — disposition.** The audit's
target was the EventTarget patch path (the ShadyDOM Gb
read-back): assertions that a patch is STORED do not prove a
lookup RESOLVES to it. Section 134 carries the patch
assertions in lookup-effect form (items above). Section 133's
two storage-form assertions stand as written — they assert
storage, which is their stated claim — and are now backed by
134's stronger form for the interface the audit was about.
No existing assertion was weakened or removed.

**ProbeElement probe — A3 input, recorded not fixed.** In a
custom element's constructor, after `super()`,
`Object.getPrototypeOf(this)` is NOT yet the class prototype
(`ctor-not-visible`); after construction completes it IS
(`after-proto`). The upgrade path assigns the wrapper's
prototype after the constructor returns. This is the recorded
input for A3 (constructor-time prototype visibility), the
same species as the tranche-2 inert-content upgrade defect
but on the constructor path.

## Reintegration tranche — stage 9: YouTube remeasurement (2026-12-04)

Final tree (app exe 32CCE03C…22D, Core EDF82888…17A,
JavaScriptCore EB2ABB0F… in the app output; UA pinned,
1280×800, DSF 1, `--settle stable`, 60s bound). Outputs:
`C:\dev\yt-attempts\home-s9\`, `home-s9-dom\`, `watch-s9\`.
The measurement record is mirrored in
`tasks-lists/layout-compare.md`.

**Homepage.** Verdict INCOMPARABLE (exit 2); NCT 205 boxed,
Chrome 200, matched 1, only-in-NCT 204 / only-in-Chrome 199 —
correspondence IDENTICAL to tranche 4, because the page state
is unchanged. What changed is the failure mode: **script
throws fell from exactly one to ZERO.** The one throw in
tranche 4 was script 7's installer dying at its Gb step
(`window.__shady_native_addEventListener is not a
function`). This run's harness demonstrably logs synchronous
throws (it logged the watch run's, same session), and script
7 is an ordinary synchronous bundle: its synchronous
installer pass — the Gb save/read-back included — completed.
Section 134 proves the Gb pattern itself on this realm
(save the native from EventTarget.prototype, read it back
through window, patch it, restore it). DOM census (the
`--dom` dump): 418 elements; custom elements are the
skeleton's own ytd-masthead ×1 and ytd-app ×1; ytd-app
carries no attributes; no renderer elements; no shadow-root
nodes. **Construction still does not begin** — the block has
moved past the installer into non-throwing territory: no
descriptor group names itself, because nothing threw. The
standing candidate from the phase-5 inventory is slot
distribution (HTMLSlotElement exists; assignedNodes /
assignedElements return the honest empty state; no
distribution is implemented) — named as the leading
candidate for the next consultation, NOT established as the
cause: construction never reaches it observably, and this
run's evidence does not exercise it directly.

**Watch (aqz-KE-bpKQ).** Verdict INCOMPARABLE; NCT 85 boxed,
Chrome 3261, matched 6 (4 ambiguous), only-in-NCT 74 /
only-in-Chrome 3250 (tranche 4: 85 / 3302 / 6 / 74 / 3291 —
same class; the Chrome count is serving variance). Throws:
script 24's stack-only throw at player base.js:5670:42 —
the same species as tranche 4's watch run. Attribution was
attempted against the served file and is not obtainable (the
fetched copy's line layout does not match the stack's
numbering); no interface is evidenced. Script 7 did not
throw; the kevlar base evaluated (903ms).

**Census summary.** On both pages the only ytd-* elements
are the skeleton's (ytd-app, ytd-masthead; ytd-searchbox-spt
appears in the layout dump's tag set): 0 constructed
renderers, ytd-app never upgraded — as in every prior
tranche. What this tranche changed is the installer's fate:
the realm the consultation was convened to fix now carries
the polyfill's patch table AND its installer. The next
blocker is silent and sits between installer completion and
first construction; slot distribution is its leading
candidate.

## DIAGNOSIS — the silent construction block (evidence only, 2026-12-04)

Diagnosis pass on the landed tree (browser 0e0d58c, certified JSC
EB2ABB0F…DB52). No fixes. Instrumentation: env-gated tracing added
to DomBindings.cs only (uncommitted, +91/−8): NCT_CE_TRACE=1 logs
the custom-element registration/upgrade boundary (define entry /
acceptance / rejection, sweep candidates, pending-constructor
bridge, constructor completion/exception, prototype adoption
before/after, connectedCallback, first post-upgrade mutation and
shadow attach); NCT_DISPATCH_TRACE=1 keeps the CallHostFunction
silent-drop census; NCT_REJECTION_TRACE=1 additionally logs the
unhandled-rejection reason text and stack. The instrumentation
was verified live on a fixture (C:\dev\cefix.html) before any
YouTube conclusion was drawn from it: the full boundary trace
fires, in order, for a healthy define/upgrade/connected cycle.

### The headline: there are two served builds, and each dies at its own first blocker

YouTube serves (at least) two app builds per-request under the
pinned UA, and single-run comparisons across builds are invalid —
this invalidates the framing of the stage-9 record, which was a
base_module_set run. Sample this pass (headless, pinned UA,
1280×800, stable settle): 7 instrumented homepage attempts —
base_module_set ×5 (home-diag, home-diag3, home-diag5/6/7),
kevlar_base ×2 (home-diag2, home-diag4). Chrome's baseline run
(below) was also served base_module_set. Behaviour is perfectly
build-correlated in every measurement taken:

| | base_module_set | kevlar_base |
|---|---|---|
| define() calls | **0** (every run) | **1,032, all accepted, 0 rejected** |
| unhandled rejections | **exactly 1** (every run) | **0** |
| upgrade attempts | n/a (nothing registers) | 31 (skeleton-resident elements) |
| DOM elements at settle | ~418 (skeleton only) | 1,234 (app HTML parsed; still no renderers) |

### Area 1 — registry census at managed-boundary granularity

KEVLAR: define() is called for the full element set, ending with
ytd-app (16:25:13.322 in home-diag2). Every define was accepted;
the ytd-app sweep found the skeleton's element (ytd-app#84,
candidates=1); the pending-constructor bridge consumed exactly
the expected node. The failure is INSIDE initialization:

- 31 upgrade entries; **29 constructor exceptions**, all the same
  species: `TypeError: this._initializeProperties is not a
  function` (28 in home-diag4; all 29 in home-diag2) plus one
  `TypeError: this.createElement is not a function`
  (home-diag4). ytd-app's own constructor died with
  `_initializeProperties` at 16:25:13.325, 1ms after its upgrade
  entry.
- Exactly 1 upgrade completed (custom-style, whose constructor
  does not call prototype methods). **0 connectedCallbacks**
  (entry or completion) in either run. No shadow root was ever
  attached; the first post-upgrade mutation was a template
  creation from the library code, not app construction.
- Mechanism, from the trace order and the stage-8 record: the
  upgrade path runs the user constructor against the served
  wrapper and adopts the class prototype onto the wrapper only
  AFTER the constructor returns (protoBefore ≠ ctorProto ≠
  protoAfter, adoption verified in the fixture run). Polymer
  constructors call prototype methods on `this` during
  construction (`_initializeProperties` is the Polymer
  LegacyElement/PolymerElement constructor chain's own call), so
  the lookup misses and the constructor throws. This is the
  recorded A3 defect (stage 8, ProbeElement), now observed as
  the load-bearing failure on the real page. The legacy
  (non-class) constructor path fails identically
  (`x._initializeProperties` in the windowed session's
  iron-iconset-svg retries).
- After ytd-app's failed upgrade nothing else is pending: the
  remaining 1,031 definitions' instances are created by ytd-app's
  own initialization, which never runs. The app is not waiting
  for anything; it is dead at this element.

BASE_MODULE_SET: define() is never called (cetrace empty across
all 39–40 scripts, instrumentation fixture-proven). See Area 5
for what its bootstrap dies on.

### Area 2 — script completion / bootstrap globals

All scripts evaluate without synchronous throws in both builds
(stage-9 result, reconfirmed). On the live page (windowed debug
session): window.yt is an object, ytcfg is present with
INNERTUBE_CONTEXT populated (92 config keys), Polymer is a
function. The base bundle evaluates in ~75ms; the kevlar bundle's
registration spans its evaluation window (~1.5s of define calls).
The registry the page sees is NCT's own and is functional: a
live customElements.define('x-diag-probe', …) from the debug
console registered immediately (customElements.get → the ctor).

### Area 3 — network

NCT issued NO youtubei request and NO module-chunk request in
any run: the pipeline log's fetches are the document, stylesheets,
fonts and images only. (Observability limit, recorded: NCT's
performance resource timing is unpopulated — getEntriesByType(
'resource') returns 0 entries — so JS-issued requests are
visible only through the pipeline log and their absent effects.)
Chrome, same build (base_module_set): after the base script, the
loader fetches chunk variants `exm=app,base,late` (~+700ms) and
further module chunks, then youtubei/v1/guide, /feedback,
/att/log (~+1.2s). NCT's base runs never reach the chunk fetch —
the loader dies before it (Area 5); NCT's kevlar runs need no
chunks (monolithic build) and die before any data fetch (Area 1).

### Area 4 — async surface census (live windowed session, post-settle)

- setTimeout(0) and setTimeout(100): fired. MutationObserver:
  delivered (2 records for a probe mutation). ResizeObserver:
  fired. IntersectionObserver: delivered, but reported the
  ytd-app element as isIntersecting=false (its unconstructed
  skeleton box; Chrome's constructed app root intersects).
- requestAnimationFrame: **did not fire within ~6s** in the
  windowed debug session. Unverified as a product property —
  the session's window may not have been presenting; recorded
  as an open observation, not a conclusion.
- Absent surface (live probes): document.readyState is
  **undefined**, document.visibilityState is **undefined**,
  document.hasFocus does not exist, element.getAttributeNames
  does not exist, requestIdleCallback does not exist,
  document.scripts is **undefined** (Area 5).
- Lifecycle (managed record): NCT dispatches DOMContentLoaded
  (document, then window step) and load (window) synchronously
  AFTER the entire script batch and style recollection
  (BrowserPageView.cs:3034–3035). Its timing stamps reflect
  that shape: domInteractive/DCL-start at +340ms, DCL-end and
  load both stamped at +3,873ms (the batch + settle window).
  Chrome's shape for the same build: readyState=interactive and
  DOMContentLoaded at +514ms (an instant: start=end=515),
  defines begin +543ms, ytd-app defined +1,047ms, load at
  +1,281ms. The ordering difference is real and standing, but
  no observed failure in this pass names it: the base build
  dies on Area 5 before ordering can matter, and kevlar
  registers during evaluation, before either engine's DCL.

### Area 5 — async failures: the base build's one rejection, attributed

Every base_module_set run produces exactly ONE unhandled
rejection; every kevlar run produces none. Reason (captured
16:28–16:29, home-diag5/6/7, identical): `TypeError: Array.from
requires an array-like object - not null or undefined`. The
reason's stack is a single native frame (`from@[native code]`) —
JSC does not expose the caller — so the call site was found by
bundle analysis instead: the served base bundle contains
exactly one DOM-collection Array.from call site,
`Array.from(document.scripts)` in function p03, the module
loader's late-chunk locator: it scans the document's script
elements for a same-origin `/s/desktop/<build>/jsbin/<name>
.vflset/<name>.js` URL to construct chunk URLs for features
that are not yet available (xZZ: the "initialized"-phase gate —
features with requiredByLateChunk are loaded via p03/LBt and
initialization waits on Promise.all of the results). In NCT,
document.scripts is undefined (fixture-verified:
C:\dev\fix2.html — typeof document.scripts === 'undefined',
and Array.from(document.scripts) throws the byte-identical
TypeError; querySelectorAll/getElementsByTagName paths work).
The throw lands inside the gate's promise chain → the one
unhandled rejection → initialization never completes → no chunk
fetches, no defines, no construction. In Chrome the same scan
reads 47 script elements and the chunks follow (Area 3). The
kevlar bundle contains zero occurrences of `document.scripts`
(grep of the served 9.9MB build) — which is why the kevlar path
never hits this. Open sub-question, recorded: whether
document.scripts alone unblocks the base bootstrap — LBt's
fetch path (script/image load with timed retries) is
unexercised in NCT, so the gate may have further steps.

### Area 6 — silent dispatch census (advisor item 2): REFUTED for this surface

NCT_DISPATCH_TRACE census at bindings disposal, every
instrumented homepage run (both builds, 7 runs): **zero=0,
mismatch=0, disposed=0** — no private-data-zero, no
receiver-identity-mismatch, and no disposed-bindings drops in
CallHostFunction during the attempts. The stage-4 validation
never silently ate a call on this page. (Scope note: the census
covers the three validation returns only; the dispatch switch's
default arm, which returns undefined for an unimplemented host
name, is a separate surface and produced no observable symptom
in this pass.)

### Area 7 — descriptor re-census, three states (advisor item 3)

Fixture-controlled (C:\dev\sdprobe\: plain page vs the same
page with YouTube's config + the captured webcomponents-sd.js,
build 83407742; census = the inventory's 71 saves):

- Plain NCT page: **68 of 71 members have NO own descriptor**
  on their interface prototype. Only EventTarget.prototype's
  three methods carry own descriptors (the §134 construction).
  Everything else is served through the wrapper class tables
  without a JS-visible own property on the prototype object.
- With the installer run to completion (ShadyDOM.inUse=true,
  Wrapper/nativeMethods/nativeTree present, the Gb read-back a
  function): **(a) saved + lookup-effective: 3** — EventTarget's
  dispatchEvent/addEventListener/removeEventListener.
  **(b) saved but not native-effective: 24** — exactly the F2
  fallback group: the installer's Ta probe (own descriptor of
  Node.prototype.firstChild) is false in NCT, so bb() takes the
  legacy branch and Xa() installs synthetic TreeWalker-based
  getters under the __shady_native_* names for the accessor
  groups (Node 8, Element 8, DocumentFragment 4, Document 4).
  The saves exist; what they hold is shims, not natives, and
  the polyfill runs in its legacy tree mode.
  **(c) absent, save skipped: 44** — every method save
  (appendChild/insertBefore/…, setAttribute/…, querySelector/…,
  focus/blur, Document's importNode/getElementById/…) plus
  Window's three: E() found no own descriptor and skipped
  silently, as designed.
- The live YouTube page shows the same !nodesc pattern (68/71);
  its save dimension varies with how far that session's
  installer got, which is why the fixture is the controlled
  measurement. No failure in this pass is named by the
  descriptor gaps — kevlar registration proceeded past the
  install — but the polyfill's operating mode in NCT is
  measurably the legacy fallback, and any later app behaviour
  that consumes the 44 missing natives is unproven ground.

### Area 8 — ShadyDOM path

The installer completes in NCT (fixture + headless stage-9
evidence; the Gb pattern is §134-proven). The page force-enables
ShadyDOM (force/noPatch), so construction — when it is reached —
exercises the polyfill's distribution, not NCT's native shadow
machinery. In NCT no element ever reaches attachShadow in these
attempts (0 shadow hosts in every census), because construction
dies at Areas 1/5 first. In Chrome's baseline, renderers exist
by ~2s under the same forced-ShadyDOM configuration (the
polyfill's own roots; a native attachShadow hook does not
observe them).

### Chrome behavioural baseline (area 7 of the brief; CDP, pinned UA, 1280×800, base_module_set served)

Milestone ladder: DOMContentLoaded +514ms → first define
(dom-module) +543ms → define(ytd-app) +1,047ms → load +1,281ms
→ 1,032 defines total → youtubei/v1/guide ~+1.2s → 2,046
elements and first renderers present at the ~2s snapshot;
document.scripts = 47 entries; visibilityState 'visible';
hasFocus true; ShadyDOM inUse with Wrapper. NCT's corresponding
ladder stops at: scripts evaluated (both builds), then either
the Area 5 rejection (base) or the Area 1 constructor wall
(kevlar). First construction step in Chrome is module-chunk
fetch + registration — neither is a shadow/slot event.

### Sort

DESIGN:
- Constructor-time prototype visibility (A3): the upgrade
  bridge's adoption-after-construction is a design property of
  the current construction, and it is incompatible with
  constructors that use their prototype during construction —
  Polymer's, i.e. this page's entire element set.
- Descriptor registration scope: the realm construction
  descriptor-registers EventTarget only; the other interfaces'
  members exist as class-table entries, not prototype own
  properties. That single fact produces both the (c) skips and
  the Ta=false legacy branch.
- Script/lifecycle model: all-scripts-then-DCL+load (batch)
  vs Chrome's incremental model with the bootstrap running
  between DCL and load. Standing difference; not indicted by
  this pass's failures.

IMPLEMENTATION (bounded gaps):
- document.scripts absent (a live HTMLCollection of script
  elements) — the base build's proven blocker.
- document.readyState / document.visibilityState undefined;
  document.hasFocus, element.getAttributeNames,
  requestIdleCallback absent; performance resource timing
  unpopulated (also an observability gap for this programme).

KNOWLEDGE:
- Serving variance (two builds, per-request, both UAs sampled)
  invalidates single-run stage comparisons; the stage-9
  "installer completes, nothing constructs, slot distribution
  is the leading candidate" record was a base_module_set run
  and its candidate was never exercised by that evidence.
- Slot distribution is NOT the current block on either build:
  no shadow root is ever attached in NCT, because construction
  dies two causal steps earlier. It remains the expected wall
  after first construction (phase-5 fixture evidence), demoted
  to last here on evidence, matching the advisor's ordering.
- The windowed debug session (default UA, 43 scripts)
  registered only the 62 library defines and stopped — a
  third served variant; recorded as a variant observation,
  not used as primary evidence.

### Ranked first-blocker candidates (from this evidence)

1. **Kevlar path — constructor-time prototype visibility
   (A3).** Proven on the real page: 29/31 upgrades throw
   inside the constructor on prototype-method lookups
   (_initializeProperties ×28, createElement ×1), ytd-app
   among them; 0 connectedCallbacks; adoption trace shows the
   prototype arriving only after the constructor returns.
   Against: nothing observed. The single completion
   (custom-style) fits the rule.
2. **Base path — document.scripts absent → late-chunk gate
   rejection.** Proven chain: bundle call site (p03) →
   fixture-identical TypeError → exactly one unhandled
   rejection per base run (zero per kevlar run) → no chunk
   fetches (Chrome: chunks at ~+700ms) → no registration.
   Residual uncertainty: the gate's later steps (LBt fetch
   path) are unexercised, so this may be the first of a small
   series on this path rather than the whole of it.
3. **Descriptor gaps (44 skipped saves; Ta=false legacy
   mode).** Measured precisely (Area 7); no observed failure
   names them yet — registration proceeded past the install
   in kevlar. They decide the polyfill's operating mode and
   are the most likely next wall once construction starts
   consuming saved natives.
4. **Lifecycle/ordering model** (batch DCL+load vs
   incremental). Real, standing, unindicted by this pass.
5. **Async/visibility surface** (rAF unobserved firing in
   the windowed session; IO isIntersecting=false on the
   skeleton root; visibilityState/hasFocus absent). No
   bootstrap gate names them in the headless evidence;
   timers/MO/RO/IO all deliver. Environment-sensitive —
   needs a presenting-window test before it can rise.
6. **Silent native dispatch failure** — REFUTED for the
   CallHostFunction validation surface (census 0/0/0, all
   runs).
7. **Slot distribution** — not reached on either build;
   demoted to last on evidence (advisor's order agreed).

What the app is waiting for, per build: base_module_set —
nothing external; its initialized gate's promise rejected and
the bootstrap is dead, not waiting. kevlar_base — nothing;
registration completed and the app died at ytd-app's upgrade,
upstream of every later step.

---

## A3.1 — document.scripts landed; base-build ladder remeasured (2026-12-04)

Sequencing per the advisor's A3 refinement: item 2 of the A3
brief landed alone, Checks-green, before items 1/3, and the
base build was remeasured through the milestone ladder stage
by stage. (Concurrent-work note: the lifetime correction --
finalize on chain roots only, the live allocation record,
section 136 -- is in this worktree uncommitted alongside this
work; its gated baselines on this tree are 2031 defaults /
2029 opt-out / 2031 index-off, and every A3 delta below
accounts from those numbers. The advisor's standing invariant
for the rest of A3: no new wrapper class bypasses the central
allocation path or registers a finalize at a chained level.
A3.2/A3.3 introduce no new wrapper classes.)

### What landed

- `document.scripts`: a genuine live DOM HTMLCollection of
  the document's script elements in tree order -- the
  LiveCollection machinery (the getElementsByTagName
  mechanism) scoped at the document node, cached per
  (scope, kind, query) so identity is stable across reads.
  Entries are the shared per-node wrappers; indexed / item() /
  namedItem() access as the other collections; Array.from
  works over it. Leakage boundaries are structural:
  Descendants walks the light tree only, so shadow-tree
  scripts never appear and template-content scripts appear
  only once stamped into the light tree. The navigation
  pipeline's script inventory (BrowserPageView's own
  Descendants scan at RunScriptsAsync) is untouched and
  unrelated -- two concepts, kept separate as directed.
  Detached documents get their own collection scoped at
  their root element, over the same machinery.
- Lifecycle companions, recorded as UNINDICTED completeness
  (no observed failure names them; they are not blocker
  fixes): document.readyState with the real transitions --
  "loading" from bindings construction (what page scripts
  observe while they run), "interactive" set by the view at
  its DOMContentLoaded step, "complete" at its load step, in
  dispatch order, so the values read correctly inside the
  handlers themselves; detached documents read "complete".
  document.visibilityState reads "visible"; document.hasFocus()
  reports true (the single page surface is the focused one --
  the Chrome baseline's answer on this page).
- Checks section 137 (12 checks): existence, count excluding
  template content, the byte-identical Array.from locator
  pattern in tree order, src-based locator selection with the
  gate proceeding, stable identity + HTMLCollection
  instanceof, wrapper identity with getElementById /
  querySelector, item/namedItem (by name and by id), live
  insertion/removal with tree-order placement, shadow
  non-leakage + template appearance on stamping, the
  readyState sequence (loading during execution, interactive
  in DOMContentLoaded, complete in load and after),
  visibilityState/hasFocus, and the detached document's own
  live collection + complete readyState with no cross-talk.
- Gates (Checks exe SHA-256 AB59758F...EE1F0, certified JSC
  EB2ABB0F...DB52): production defaults 2043 ok / 0 failed
  (2031 + 12), three-opt-out 2041 (2029 + 12), FRAG_INDEX=0
  2043, ParityChecks exit 0. Every delta is section 137.

### Base-build ladder (per stage; runs a31-base1, a31-base2,
a31-census2 -- all served base_module_set, identified from
the served bundle URLs; Release app EXE_SHA E53DB957...255B;
UA pinned, 1280x800, stable settle; NCT_REJECTION_TRACE=1)

1. **document.scripts reads -- PASS.** The diagnosis's
   exactly-one unhandled rejection per base run (Array.from
   over undefined) is absent in all three runs. The silence
   is meaningful, not a reporting gap: a positive-control
   fixture (a31-posctl: a page with a deliberate
   Promise.reject) run through the identical headless harness
   produced the full tracker -> notify ->
   DeliverRejectionNotification trace, so the reporting path
   is live in this configuration.
2. **Locator selects the intended scripts -- PASS at the
   surface the fixture can prove, not directly observable on
   the page.** The scan's inputs are the real served script
   elements in tree order (final-DOM census: exactly the 40
   served script elements, the jsbin set among them), and
   section 137 proves src-based selection over the identical
   Array.from pattern. No rejection occurs at the gate.
3. **Late-chunk requests issued -- NO.** No chunk fetches in
   any run's log, no youtubei request, and no
   dynamically-inserted script elements in the final DOM
   (the census holds exactly the served 40). The bootstrap
   no longer dies at the gate; it stalls silently after the
   scan -- the gate's Promise.all now pends on a step that
   never settles or never starts. The diagnosis flagged the
   candidate in advance: LBt's load path (script/image load
   with timed retries) is unexercised in NCT, and dynamically
   inserted script elements are neither fetched nor executed
   by the pipeline's one-shot script collection. With
   current instrumentation the exact pending input is not
   attributable; that attribution is the base path's next
   diagnostic step, not a guess recorded here.
4. **Chunks evaluate and settle -- not reached.**
5. **ytd-app registers -- NO.** No define() activity is
   observable; the final DOM's only ytd-* elements are the
   parsed ytd-app and ytd-masthead (418 elements, the
   skeleton, as in the diagnosis).
6. **Components construct -- NO.** No renderers, no
   connectedCallbacks, no shadow roots.

New first blocker, base path: **silent stall after the
document.scripts scan -- no late-chunk requests are issued**
(stage 3). The rejection species that defined this path is
closed. Kevlar is untouched by this item and is remeasured
in A3.4 after items 1/3.

## A3.2 fix pass -- the section 118 failed-state failure: diagnosis and fix

Diagnosis was probe-driven (standalone harness at
C:\dev\a32-probe against the worktree build, loaded JSC
verified EB2ABB0F...DB52), not inferred from the suite.

**Section 118 mechanism -- the rollback never ran, on either
path.** `instanceof` is plain prototype-chain membership; it
did not lie. The A3.2 rollback in UpgradeElement reads the
pre-construction prototype through GetWrapperPrototype, whose
backing helper was installed by evaluating a source literal
carrying THREE closing parens (`...getPrototypeOf(o);})))`)
where its sibling setPrototypeHelper carries two -- a syntax
error. JSEvaluateScript returned NULL, EvaluateFunction
swallowed the exception, the helper field stayed zero
forever, and every GetWrapperPrototype call silently
returned zero, so the rollback guard (`PreviousPrototype !=
Zero`) never passed. The failure path itself was taken
correctly (the element was recorded failed, never marked
customized, no lifecycle callbacks fired); only the
prototype was left at the class prototype. Probe evidence,
pre-fix: after a throwing createElement construction,
`Object.getPrototypeOf(el) === BadCtor.prototype` was true
and `===` a plain element's prototype false; post-fix both
reverse, and the failed element's chain is identical to a
plain element's. Section 138 standalone (its first complete
verification) initially passed 9/10 on the strength of the
same fix; its throwing-constructor case (138-6, the
parser/upgrade path) pins the identical rollback.

**Section 138-3 mechanism -- a second, pre-existing defect.**
The single shared element class's static-value table claims
its names as OWN properties of every wrapper, ahead of the
[[Prototype]] walk (pinned WebKit source:
JSCallbackObject::getOwnPropertySlot consults the class
tables before the prototype chain). For a customized element
whose class chain defines an accessor under a table name
(the fixture's `value` on a mid-chain prototype), [[Get]]
returned the table's synthesized undefined and never reached
the accessor. [[Set]] was already correct (WebKit's put path
finds the prototype setter); plain objects on the same
prototype read the accessor fine; the accessor invoked
manually with the wrapper as receiver returned the right
value. Probe evidence: getOwnPropertyDescriptor(el, name)
returned a non-enumerable DATA descriptor for exactly the
table names (value, id, lang, textContent, innerHTML) and
none for non-table names.

**Fixes (DomBindings.cs, both in this pass's uncommitted
tree).**
1. GetWrapperPrototype now calls the native
   JSObjectGetPrototype (already P/Invoked, already trusted
   by the A2 chain assertions); the dead helper field and
   its broken assignment are removed.
2. Static-value getters are wrapped at BuildStaticValues,
   the single construction point for every class's value
   table: when the receiver is a customized element -- or
   one whose upgrade is in flight, the construction window
   itself, since the prototype is established before the
   constructor body runs -- whose prototype chain defines
   the entry's name, the getter returns null, and
   getStaticValue's documented fall-through continues the
   lookup into the chain, where the class accessor or data
   property answers with the wrapper as receiver.
   Non-customized receivers never decline; no static-value
   name collides with an Object.prototype member (verified
   across all tables), so the chain test is exact. The
   guard resolves its receiver through SafeTargetOf: plain
   TargetOf's unchecked cast throws for the other
   private-data target types (collections, class lists,
   ...), and an early version of the guard using it killed
   the full suite silently at ~205 checks -- exit
   0xE0434352, no printed exception, the signature of an
   exception escaping a JavaScriptCore callback -- bisected
   by toggling the guard (guard inert: the suite ran to
   section 138-3 at 2045 ok). Recorded limitation: static
   FUNCTIONS cannot decline (the function table claims by
   name), so a custom method named like a platform method
   remains shadowed; untested by section 138 and unchanged
   by this fix.

**Gates on the fixed tree** (Checks built and run as
separate steps with explicit worktree paths; JSC hash
verified in the Checks output directory): defaults **2053
ok, exit 0**; three-opt-out (NCT_OWNER_PUMP=0,
NCT_SNAPSHOT_PAINT=0, NCT_OWNER_INPUT=0) **2051 ok, exit
0**; NCT_FRAG_INDEX=0 **2053 ok, exit 0**; ParityChecks
**all passed, exit 0**. Expected counts met exactly (2026
baseline + 5 section 136 + 12 section 137 + 10 section
138); section 138 completes a full-suite run for the first
time. The early deaths at ~205 checks during this pass were
the guard defect above, not section 21's known intermittent
AbortSignal.timeout flake; no flake was observed in the
final gate runs.
## A3.3 + A3.4 - coherent descriptor migration, branch transition, integrated remeasurement (2026-12-04, worktree C:\dev\nct-yt1 at 7090c6c, NO commit - parent lands)

### Mechanism (validated by a standalone splice probe before product code)

Probe (C:\dev\a33-probe, 16/16 against the certified DLL
EB2ABB0F...DB52): JSObjectSetPrototype on a wrapper CLASS's
prototype object (not an instance) preserves the class's static
tables AND the parentClass table for instances (tables are
consulted as the instance's own slot, ahead of the chain), while
instances gain genuine chain lookup (accessors, data properties
and native functions resolve through the chain; receiver private
data flows into chain functions; patching/restoring the spliced
prototype governs lookup; private data intact). A name LEFT in a
class table shadows the chain (so migration requires removal);
absent from the table, the chain answers. Probe-side finding:
JSStaticValue.name is a raw UTF-8 char*, NOT a JSStringRef (the
managed mirror of the C headers makes the two look alike;
DomBindings' AllocUtf8 was already correct).

Construction: the A2 EventTarget pattern generalized. Class
prototypes are spliced onto the authoritative interface
prototypes (elementClass -> Element.prototype, whose chain the
A2 construction already built as Element -> Node -> EventTarget;
documentClass -> Document.prototype; shadowRootClass ->
ShadowRoot's interface prototype, whose MakeInterface parent was
corrected from Node to DocumentFragment per spec:
ShadowRoot -> DocumentFragment -> Node). Members are defined
through a general descriptor registry beside EventTarget's
dedicated DefineRegisteredMembers path (one discipline, two
definition paths; EventTarget's path untouched, section 134 pins
it): DefineRegisteredMethods / DefineRegisteredAccessors on
DomBindings, dispatching through brand-validating adapters
(InvokeRegisteredMethod/Getter/Setter) to the SAME managed
implementations that served the class tables. Methods are real
function objects via the existing MakeRegisteredFunction (Web
IDL name/length, attribute set 0); accessors are defined via an
evaluated defineProperty helper (enumerable + configurable,
spec shape). Brand = the wrapper's private data via SafeTargetOf,
never the chain (ReceiverBrand: Node = any node wrapper;
Document = document-node kind; Fragment = tracked fragmentIds
membership or a shadow-root host) - an invalid receiver throws
TypeError "Illegal invocation" from getters, setters and methods
alike. Migrated names were removed from the class tables in the
same change (ElementValues -10, ElementFunctions -13,
DocumentValues -1, DocumentFunctions -4, ShadowRootValues -7,
ShadowRootFunctions -5). Detached documents deliberately NOT
spliced or migrated (zero risk to section 129; recorded
boundary). A DocumentFragment/ShadowRoot surface is registered
on the DocumentFragment interface prototype (brand Fragment);
ShadowRoot.innerHTML is registered on the ShadowRoot interface
prototype itself (its own spec member; the first migrated gate
run caught its absence via section 118).

### What migrated (by group; existing implementations preserved)

1. Node traversal: parentNode, parentElement, firstChild,
   lastChild, previousSibling, nextSibling, childNodes,
   textContent - plus isConnected (beyond the 71: the polyfill
   extracts that getter when present, inventory Table 2; the
   implementation is the bindings' composed-tree
   IsEffectivelyConnected, NOT the facade's parent-only walk).
2. Node mutation: appendChild, insertBefore, removeChild,
   cloneNode + NEW replaceChild (spec reference adjustment:
   reference = oldChild.nextSibling, adjusted when it equals
   newChild; self-replace is a no-op returning oldChild;
   insertion rides InsertChild so fragment splicing and
   adoption apply) + NEW contains (inclusive light-tree
   ancestor walk; null -> false).
3. Element traversal: children, innerHTML, NEW className
   (get/set the class attribute), NEW firstElementChild,
   lastElementChild, childElementCount, previousElementSibling,
   nextElementSibling.
4. Element attributes: getAttribute, setAttribute, hasAttribute,
   removeAttribute, NEW toggleAttribute (force honoured;
   FireAttributeChanged discipline mirrors set/removeAttribute),
   querySelector, querySelectorAll, append, prepend, NEW
   replaceChildren (CallAppend's conversion over an emptied
   parent), focus, NEW blur.
5. Document operations: children, firstElementChild,
   lastElementChild, childElementCount, activeElement,
   importNode, getElementById, querySelector, querySelectorAll,
   append, prepend, replaceChildren, NEW elementFromPoint /
   elementsFromPoint (layout-bridge border boxes through
   ClientRectOf, viewport coordinates; candidates are light-tree
   elements with non-empty rects; topmost = LAST in document
   order, the recorded paint-order approximation; no layout ->
   honestly null / []). NOT migrated: the creation family (no
   creation member is in the inventory's Document saves),
   adoptNode, getElementsByTagName/ClassName.
6. HTMLElement base: the inventory's duplicate saves
   (parentElement, contains, children, innerHTML, className,
   focus, blur) as own descriptors on HTMLElement.prototype.
Plus: DocumentFragment ParentNode surface (group 3/4 analogues,
brand Fragment) and HTMLTemplateElement.innerHTML.
blur seam: IControlBridge gained BlurControl(nodeId); the
BrowserPageView bridge implementation clears the host focus
state when the named node holds it (focus had a host seam;
blur had none). children keeps its existing snapshot-array
implementation (preserved, not made a live HTMLCollection).

NOT migrated (recorded as the next slice's scope): nodeType,
nodeName, nodeValue, ownerDocument, tagName and the rest of the
element table (id, src, dataset, classList, the value/checked
family, style, shadowRoot, content, assignedSlot...), the NS
attribute variants, the getAttributeNode family, attachShadow,
getAnimations, CharacterData data methods, ChildNode.remove,
insertAdjacentHTML, click, the form/dialog methods.

### Advisor findings A / B / C (landed-implementation review)

A. PROTOTYPE-ESTABLISHMENT EXCEPTIONS - FIXED. SetWrapper-
Prototype and RepairWrapperStatics now return bool (helper
missing or exception out -> false); EstablishCustomPrototype
propagates. The class bridge (ConstructHTMLElementFromHost): on
failure the prototype is rolled back if the set half-landed, a
TypeError is recorded as the pending host exception, and
undefined is returned WITHOUT the wrapper - super() throws
inside the derived constructor, the body never runs, and
UpgradeElement's exception path marks the element failed. The
legacy path skips the constructor invocation entirely on
establishment failure, marks failed, records a scheduler error.
Section 140 pins it via the closest constructible failure:
Object.preventExtensions on a pre-existing element before
define (Object.setPrototypeOf then throws): constructor body
counter 0, no lifecycle, prototype not adopted - on BOTH the
class and legacy paths; the same class constructs normally on
an extensible element.

B. CONSTRUCTOR RETURN IDENTITY - MEASURED IN CHROME, THEN
PINNED. Chrome for Testing 158 (C:\dev\bprobe, CDP harness):
a constructor returning a DIFFERENT OBJECT - no exception
reaches page code on either path; the createElement product is
uncustomized (its prototype is neither the class's nor
HTMLElement.prototype's - it reads as an unknown element); the
parser product keeps the class-prototype residue but is equally
uncustomized in effect (connectedCallback never fires for
either; insertion does not retry). A PRIMITIVE return is
failed by Chrome too (constructor ran, element uncustomized,
no connectedCallback). NCT: UpgradeElement's class path now
captures the JSObjectCallAsConstructor return; a different
object fails the construction exactly as a throw does
(prototype rolled back, failed state, scheduler error) -
section 140 pins both NCT paths. The primitive case also lands
failed in NCT (section 140): the JSC [[Construct]] result for
a primitive-returning derived constructor is an object other
than the wrapper - so NCT matches the measured Chrome
behaviour on both return kinds. (An earlier draft of this
paragraph framed the primitive case as a bounded deviation;
the section 140 measurement corrected it.)

C. REPAIR MEASUREMENT + THE SETTER CASE. Section 139 pins the
advisor's completion measure: a customized element carries NO
repaired own property for any migrated name (16 names measured
across all groups) while an unmigrated table function
(getElementsByTagName / click) still repairs - per-group
repair dependence is ELIMINATED for every migrated group.
Custom method shadowing is REMOVED for migrated names (the
chain wins) and stands as a limitation for unmigrated names.
The previously unverified custom-SETTER case produced a real
fix: section 138's WrapStaticGet decline-to-chain guard
covered static GETTERS only, leaving setters bare, so the
table's id setter pre-empted a class-chain set id. BuildStatic-
Values now wraps every static setter in WrapStaticSet (decline
= return false, JSC continues the [[Set]] into the chain;
wrappers rooted in staticSetWrappers). Section 140's setter
fixture passes with the fix: the class setter runs and the
attribute is NOT written.

### Defect found by the new fixtures: contains(null) native crash

The first section 139 run died 0xC0000005 at the mutation
check. Bisection (C:\dev\a33-mutprobe, stepwise BrowserPageView
probe): contains(null) -> TargetOf(null) -> JSObjectGetPrivate
dereferences the null immediate (no cell) -> native fault.
CallContains and CallReplaceChild (both new implementations)
now guard null/undefined arguments BEFORE TargetOf. Recorded
as a latent hazard under every pre-existing implementation
that TargetOf's a possibly-null argument; contains met it
first because contains(null) is spec'd, common input. One
section 139 check was also the test's own artefact:
querySelectorAll('p, span') throws "Unsupported selector
syntax" - a PRE-EXISTING selector-engine limitation (comma
lists unsupported; CallQuerySelectorAll unchanged); the check
was rewritten to single selectors.

### Checks

Section 139 (33 checks): per group - descriptor ownership and
shape on the authoritative prototype, not-own-on-instances,
inherited lookup and behaviour, patch-and-restore in
lookup-effect form (Node firstChild, Node appendChild including
saved-native invocation, Element getAttribute, Document
getElementById, DocumentFragment querySelector through a
shadow-root receiver), invalid-receiver TypeErrors (plain
object; forged Object.create(Node.prototype) - get AND set;
Document brand against an element receiver; Fragment brand
against an element receiver), the item-C repair measurement
and contrast. Section 140 (6 checks): item A x3, item B x2
(object return, primitive return), the setter fixture x1.

GATES (mig8 series, loaded JSC hash EB2ABB0F...DB52 verified
in the gate meta): defaults 2092/0, three-opt-out 2090/0,
FRAG_INDEX=0 2092/0, ParityChecks 0. Baselines 2053/2051/2053/0
-> delta +39 = section 139 (33) + section 140 (6) exactly,
zero pre-existing losses. The section 21 AbortSignal.timeout
flake fired ONCE during this tranche's runs (mig6 died at 212
ok); re-run passed - the standing tolerated non-determinism.

### Branch transition (advisor Q4) - the census, re-run

Fixture-controlled, the diagnosis fixture unchanged
(C:\dev\sdprobe\sd.html + sd2.html, served over HTTP - see the
harness note below), Release app from this tree:

- Ta probe: Node.prototype.firstChild own descriptor exists,
  configurable, has a getter - Ta is now TRUE (was false).
  ShadyDOM.inUse = true; Wrapper = function; nativeMethods /
  nativeTree = objects; window.__shady_native_addEventListener
  is a function (the Gb read-back pattern works).
- Three-state counts: (a) saved + lookup-effective 3 -> 51
  (EventTarget 3, Node 14/14, Element 20/20, Document 14/14);
  (b) 24 -> 17; (c) absent 44 -> 3.
- The (b) group changed MEANING. In the diagnosis it held
  TreeWalker synthetics installed by the legacy branch. Now it
  holds real natives whose lookup from the FIXTURE's chosen
  instance resolves through a different prototype of the union
  chain: HTMLElement's 7 + HTMLTemplateElement.innerHTML (a
  plain div's chain reaches Element.prototype's descriptor,
  not HTMLElement.prototype's - the saves ARE effective for
  receivers whose chain passes through HTMLElement.prototype,
  e.g. customized elements) and DocumentFragment's 9 (a
  createDocumentFragment instance resolves Element.prototype's
  members first; through a SHADOW ROOT receiver the
  DocumentFragment descriptors govern - section 139's patch
  test proves exactly that path).
- The (c) group is Window's three - absent BY THE INSTALLER'S
  OWN DESIGN, as in Chrome: step 1 saves addEventListener via
  inheritance (the read-back is a function), so step 2's guard
  skips the window saves. Not a gap.
- Q4 - what the non-legacy branch additionally exercises:
  sd2.html compares, per member, the saved descriptor against
  the prototype's CURRENT descriptor: all 68 saved members are
  NATIVE-IN-PLACE (the prototype's descriptor IS the saved
  native; the installer substitutes nothing on the prototypes
  in this force/noPatch configuration). The operational
  difference from the legacy branch: Xa()'s synthetic
  TreeWalker getters are gone; nativeMethods / nativeTree now
  wrap NCT's REAL traversal and mutation natives - the saves
  that previously held shims (24) or were skipped entirely
  (41 methods: Node mutation 6, the Element attribute/query/
  append family, Document operations, focus/blur, the
  HTMLElement duplicates, template innerHTML) now hold the
  registered implementations, and the polyfill's tree layer
  consumes them.
- Harness note (measurement artefact, recorded so it is not
  re-hit): served over file://, the app does not fetch the
  fixture's external script subresource, and the census reads
  all-absent (the installer's bundle never executes). The
  diagnosis-era fixture evidently ran over HTTP; all counts
  above are from the HTTP-served fixture on the Release app.

### Reclassification (advisor, A3.1 follow-up)

document.visibilityState and document.hasFocus() are PARTIAL
implementations for the current host model: constant answers
("visible" / true) with no actual visibility or focus tracking
behind them - distinct from document.readyState, whose
transitions are real (loading -> interactive -> complete,
driven by the view's lifecycle steps).

### A3.4 - integrated remeasurement (per build, never aggregated)

Runs: ladder a33-base1..6 (stable settle) + census a34-census1..3
+ windowed debug-server probes (5 navigations) + marker attempts
a34-m2/m3 (base), a34-m4 (kevlar), a34-d1 (kevlar), a34-p2
(kevlar), a34-c1 (kevlar). Release app EXE_SHA 1F64220E...CD79A
from this tree; certified JSC EB2ABB0F...DB52; pinned UA,
1280x800, NCT_REJECTION_TRACE=1. Served build identified per
run from bundle URLs in the debug delta. The marker attempts
use the app's own settle-marker evaluation (a JS expression
polled in-page; the run ends early when it turns true, or at
the 45s settle timeout) - the markers ARE the probes below.

BASE build (base_module_set; ladder x4, census x1, windowed x5,
marker x2):
- document.scripts stage: unchanged from A3.1 (no rejection;
  the A3.1 ladder result stands).
- Registration never starts: customElements.get('ytd-app')
  === undefined after full settle on every windowed
  navigation; the composite marker (defined && upgraded &&
  shadowRoot) times out at 45s.
- DOM census: 417 elements / 471 nodes (skeleton; ytd-app +
  ytd-masthead parsed only), 40 script elements, 0 shadow
  roots, 0 renderers. Layout compare: incomparable (1 of 201
  elements correspond; different page states, not a layout
  mismatch).
- CONFIRMED, as the brief expected: the base build still
  stalls at the dynamic-script stage - dynamically inserted
  scripts are neither fetched nor executed (the A3.1 stage-3
  finding). No new base blocker ahead of it; ladder stages
  4-6 unreached. The dynamic-script tranche remains the base
  path's next work.

KEVLAR build (kevlar; ladder x2, census x1, markers x3):
- Registration completes: marker !!customElements.get(
  'ytd-app') OBSERVED (run a34-d1 settled at 10.1s on the
  marker). The define phase runs on the real bundle.
- Fresh construction through the real class completes:
  marker (createElement('ytd-app') carries the class
  prototype) OBSERVED (a34-c1, 14.1s). A constructor throw
  anywhere in the chain would roll the prototype back and the
  marker would never fire - so the ytd-app constructor,
  including Polymer's post-super() property initialization,
  runs to completion on a fresh element. Q2 ANSWERED YES at
  application level: kevlar constructors invoking
  Polymer-defined and inherited native methods immediately
  after super() now complete (fixture-level in section 138;
  here on the served bundle's own class).
- The PRE-EXISTING ytd-app never upgrades: marker (the parsed
  ytd-app's prototype === the class prototype) TIMED OUT at
  45s (a34-p2); the composite marker including shadowRoot
  TIMED OUT (a34-m4). connectedCallback never observably
  runs; 0 shadow roots; no youtubei requests in any delta;
  final light DOM 1,236 elements / 1,623 nodes (the parsed
  skeleton; the --dom dump is light-tree only, so shadow
  content is not observable through it either way - the
  markers above are the upgrade evidence, not the dump).
  Painted state is the raw skeleton, visually identical to
  the pre-A3.2 census screenshot. Layout compare:
  incomparable, 1 of 201 correspond - no correspondence
  improvement claimable yet. Q3 ANSWERED NO.
- NEW KEVLAR FIRST BLOCKER, staged by the markers: define()
  completes and fresh-element construction through the same
  class completes, but the define-time upgrade of the
  already-parsed elements does not land. The sweep itself
  exists (CustomElementsDefine upgrades every matching
  pre-existing element; MaybeUpgradeOnWrap is the second
  path) and is fixture-proven at sections 118/138 - so the
  failure is specific to the real elements/content, not the
  mechanism's absence. Leading candidate, recorded as a
  candidate: the constructor, run against the PARSER element
  (full attribute set, light-DOM children - unlike the bare
  createElement product), throws during initialization and
  the element is marked failed with its prototype rolled
  back. The discriminating evidence - the scheduler's
  recorded constructor error for the real element - is not
  surfaced by any headless output (scheduler.Errors /
  engine.TaskErrors reach only the in-app diagnostics
  surface); surfacing it is the next tranche's first
  instrumentation step. This blocker is causally downstream
  of the diagnosis's constructor-visibility wall, which the
  c1 marker shows is now passed; slot distribution remains
  unreached behind it, as the advisor's ordering predicted.

### Pipeline structure (advisor's question for the dynamic-script consultation)

From BrowserPageView.RunScriptsAsync as landed: the
orchestration is FUNDAMENTALLY ONE-SHOT - the script inventory
is a single Descendants snapshot taken once at the start of
the pass, context.ScriptsRun latches the context against any
second pass, and DOMContentLoaded/load fire once at the end
of the pass. A script element inserted after the snapshot is
never revisited by any execution path; nothing observes
insertions for execution purposes.

Inside that one-shot frame, the per-script machinery IS
factored as reusable units (local functions closing over the
context and engine): ExecuteSource(idx, source, label,
sourceUrl) evaluates one classic source with tracing and
diagnostics; FetchAndExecuteInOrder(script, idx) fetches one
external classic script through the checked transport and
executes it (draining completed async fetches first);
FetchAsyncScript / DrainAsync manage async fetch +
completion-order execution; ExecuteModuleElementAsync(script,
idx) + DiscoverModuleAsync perform per-element module graph
discovery (fetch-once, final-URL identity, alias recording),
registration (engine.SetModuleSources/SetModuleAliases) and
entry evaluation with a task-queue pump while the module
settles.

So the dynamic-script tranche's shape, from the structure: an
EXTRACTION plus a TRIGGER, not a rewrite - lift the
per-element units out of the closure (or add a public
run-one-element entry that reuses them), observe script
insertions post-pass (the mutation journal already records
them), and define ordering/defer semantics for late scripts
outside the already-fired lifecycle frame. The one-shot latch
and the snapshot inventory are the two orchestration facts a
design must confront; the fetch/decode/execute and module
preparation steps themselves carry over unchanged.

## Kevlar diagnosis: the parsed ytd-app's define-time upgrade (2026-12-04, post-A3.4)

### Step 1 -- the error, surfaced

New env-gated instrumentation (kept; a diagnosability
improvement, no behaviour change when unset): NCT_CE_TRACE=1
traces the custom-elements machinery at the managed boundaries
(define entry/acceptance/rejection, sweep candidates, upgrade
entry/success/every failure kind with the exception's
name/message/stack, bridge serve/reject, connectedCallback
delivery, lifecycle throws) to the debug log's cetrace channel,
following the NCT_REJECTION_TRACE pattern. This closes the gap
A3.4 named: the scheduler's recorded constructor errors
previously reached no headless-readable output.

Traced kevlar attempt kd-ce2 (served build
ytmainappweb.kevlar_base.en_US.1NYyrKxGiHU, the A3.4 kevlar
build): 1,032 define calls, all accepted, zero rejected; 32
upgrade entries, 31 SUCCESS, 30 connectedCallback deliveries,
exactly ONE failure -- the parsed ytd-app (node 86, attrs=0,
children=15):

- define ACCEPTED name='ytd-app' (57 observed attributes)
- define SWEEP name='ytd-app' candidates=1 [86]
- upgrade ENTRY node=86 -> bridge SERVED node=86
- upgrade FAILED node=86 kind=constructor-exception
  error=TypeError: undefined is not an object (evaluating
  'N.attributes.length') | stack:
  _parseTemplateChildNodes@.../m=kevlar_base_module,
  kevlar_main_module,kevlar_base_sync_mod_chunk:7530:126

### Step 2 -- discrimination: hypothesis (a), with a precise missing surface

The exact served chunk was read at the stack frame.
_parseTemplateChildNodes (Polymer's template-content parse)
walks a template's child nodes; for a nested
<template is="dom-if"|"dom-repeat"> child it clones the element
and migrates its attributes in a loop whose condition is
N.attributes.length (chunk line 7530, col 126). Every preceding
operation on the same node in that function (removeAttribute,
ownerDocument.createElement, parentNode.replaceChild,
appendChild) succeeded; JSC's error wording names the full
member expression, so the undefined base is N.attributes
itself.

Element.prototype.attributes (NamedNodeMap) was not implemented
at all: no NamedNodeMap anywhere in src, no "attributes"
property exposure; el.attributes read undefined on every
element. (The function's sibling reads are guarded and safe:
hasAttributes was also absent but is called as
x.hasAttributes && x.hasAttributes();
_parseTemplateNodeAttributes' Array.from(x.attributes) is
unguarded -- same root cause, unreached.)

Why the parsed element only: the parse runs over the
component's light-DOM template child during construction. The
parsed ytd-app carries that child (15 children); a fresh
createElement('ytd-app') has no light DOM, so the parse never
runs during its construction -- exactly A3.4's split (fresh
construction marker passed, parsed upgrade failed). Ruled out
on the trace: (b) the sweep demonstrably visits node 86; (c)
the failure is inside the constructor, before any later step;
(d) the same registry/definition serves fresh construction.

Probe confirmation (standalone harness): typeof div.attributes
=== undefined; the exact expression
document.getElementById('tpl').attributes.length threw the
byte-identical TypeError species; a miniature of the bundle
shape (parsed element + nested dom-if template + the
constructor parse) reproduced the failure (construction never
completed, no connectedCallback, not instanceof).

### Step 3 -- fix (in this worktree, uncommitted; parent lands)

- NamedNodeMap + Element.attributes (DomBindings.cs): a
  dedicated callback class NctNamedNodeMap mirroring the
  LiveCollection class shape -- hasProperty/getProperty over a
  per-element target, allocated through the recording
  JSObjectMake wrapper, finalized by the shared root finalize
  (no parentClass: single owner; the lifetime-correction
  invariant is preserved). length, item, getNamedItem(+NS),
  setNamedItem(+NS), removeNamedItem(+NS), indexed access and
  named access all resolve live against the facade's attribute
  store on every access; one cached, protected map per element,
  so el.attributes === el.attributes; entries are the same
  snapshot Attr wrappers getAttributeNode returns. setNamedItem
  reuses the element-side SetAttributeNodeCore; removeNamedItem
  throws NotFoundError when absent (staged through the
  host-exception channel). window.NamedNodeMap installed as an
  interface global with a brand-based instanceof predicate.
  Recorded boundaries: enumeration covers the facade's plain
  attribute snapshot -- namespace attributes stored under
  encoded keys do not enumerate (they stay reachable via
  getNamedItemNS / getAttributeNodeNS), the same boundary the
  facade's own serialization snapshot observes; and the fixed
  member names win over a same-named attribute in the dynamic
  lookup (an attribute literally named "length" or "item" is
  reachable through getNamedItem).
- Element.hasAttributes() (companion, same bundle function):
  the guarded sibling read in _parseTemplateChildNodes --
  without it the per-child attribute parse is silently skipped,
  diverging from Chrome in the very function that failed.
  Registered on Element.prototype beside hasAttribute.
- Checks section 141 (11 checks): the discriminated condition
  (parsed element, define-time upgrade, the Polymer-shaped
  parse in the constructor, its recorded reads verified) plus
  the direct map surface (identity, instanceof, enumeration
  order, item/named access, liveness, set/remove round-trip,
  NotFoundError, hasAttributes, bare-construction read).
- Gates: defaults 2103/0, three-opt-out 2101/0,
  FRAG_INDEX=0 2103/0 (the 2092/2090/2092 baselines + 11 in
  each regime), ParityChecks 0; the Checks output directory
  carried the certified JSC (EB2ABB0F...DB52). Probe post-fix:
  the exact expression reads len=3; the miniature upgrades
  (constructor completes, connectedCallback runs, instanceof
  true); the full surface checks pass.

### Remeasurement (per build, traced; NCT_CE_TRACE)

- Kevlar (kd-fix2): 1,032 defines accepted, 0 rejected; 49
  upgrade SUCCESS, 0 FAILED (was 31/1); the parsed ytd-app
  upgrades -- upgrade SUCCESS node=84 connected=True,
  connectedCallback DELIVERED. NEW KEVLAR FIRST BLOCKER, one
  step later: ytd-app's connectedCallback throws
  TypeError: {} is not iterable at
  ufQ@...kevlar_base_sync_mod_chunk:2812:86 -- ufQ builds an
  element path string (a diagnostics helper) and iterates
  for (let x of p.classList): DOMTokenList is not iterable in
  NCT (no Symbol.iterator on the classList object). The
  upgrade machinery is no longer the wall; the wall is now
  the iteration-protocol surface of the collection classes,
  starting with DOMTokenList. Not fixed here -- a distinct
  surface, recorded as the next kevlar blocker. Layout
  compare remains incomparable (only 4 of 200 elements on the
  smaller side correspond; different page states -- the app
  constructs and connects but does not reach rendering).
- Base (kd-fix1): unchanged -- 0 defines; still stalled at
  the dynamic-script stage, as expected (this fix does not
  touch the base path). The dynamic-script design
  consultation remains the base path's next step.

Correction to the A3.4 record, stated plainly: A3.4's Q3
answer (no) now has its cause. The constructor DID throw
against the parser element, but not over the element's own
attributes -- the parsed ytd-app is attributeless (attrs=0).
The throw was the missing NamedNodeMap surface inside
Polymer's template parse over the element's light DOM.

## Iteration protocols for the collection classes (2026-12-04, post-NamedNodeMap)

The kevlar first blocker out of the NamedNodeMap milestone:
ytd-app's connectedCallback iterating
for (let x of p.classList) threw "{} is not iterable" --
DOMTokenList had no Symbol.iterator. This tranche built the
iteration-protocol surface for ALL the collection classes as
one coherent surface, then remeasured.

### Census (NCT at 74a0c21, probe-measured)

- DOMTokenList: window.DOMTokenList was undefined. The
  classList object (CreateClass "NctClassList", class-table
  methods only) had add/remove/contains/toggle and NOTHING
  else -- no length, item, indexed access, value, forEach,
  keys/values/entries, Symbol.iterator. ClassesOf re-read the
  class attribute live on every call but did not dedup.
  classList identity was already stable (per-node cache).
- NodeList: MakeNodeList returned a real JS array + hidden
  item + __nctNodeList tag. childNodes was a per-access
  SNAPSHOT (a held reference never saw later mutations;
  identity unstable). querySelectorAll was static (correctly,
  by the same snapshot).
- HTMLCollection: the dedicated LiveCollection callback class
  -- live on every access, identity stable. No
  Symbol.iterator. children was NOT one: GetChildren returned
  a plain array snapshot (not live, not an HTMLCollection).
- NamedNodeMap (section 141): dedicated callback class, live,
  identity stable; its prototype was the class prototype, not
  NamedNodeMap.prototype. No Symbol.iterator.
- Absent entirely (nothing to iterate): CSSRuleList,
  StyleSheetList, DOMStringList, FileList (no cssRules /
  styleSheets surface exists in src). relList does not exist;
  classList is the only DOMTokenList source. DOMStringMap
  (dataset) and Storage exist but are NOT iterable per Web
  IDL -- correctly skipped. Headers / FontFaceSet already
  iterate via the snapshot ArrayIteratorOf precedent.

### Chrome reference measurements (Chrome for Testing 158, CDP fixtures)

- Surface matrix: DOMTokenList and NodeList carry
  values/keys/entries/forEach + Symbol.iterator (===
  values); HTMLCollection and NamedNodeMap carry
  Symbol.iterator ONLY (values/keys/entries/forEach all
  undefined) -- the advisor matrix, confirmed.
- IDENTITY: DOMTokenList.prototype.values ===
  Array.prototype.values -- literally the same function
  object; likewise NodeList.values, forEach on both, and
  HTMLCollection / NamedNodeMap [Symbol.iterator] ===
  Array.prototype.values. The returned iterators are genuine
  ArrayIterators (direct prototype %ArrayIteratorPrototype%).
- Mutation during iteration is pure index-based LIVE
  semantics in every live class: an appended item IS
  visited; removing the VISITED item skips the next;
  removing the next item means it is never yielded.
  querySelectorAll iteration is static. forEach is
  Array.prototype.forEach exactly: length snapshotted at
  entry (appends not visited), holes skipped.
- Invalid receivers do NOT brand-throw: values.call({})
  yields a done iterator, values.call(null) throws the Array
  TypeError ("Cannot convert undefined or null to object"),
  values.call({length:2,0:'x',1:'y'}) iterates x,y;
  values.call('ab') iterates the string's characters.
- DOMTokenList: class="x x y" parses to length 2 (ordered
  set); forEach passes (value, index, list) with the thisArg
  as receiver (undefined in strict mode without one);
  length/value are prototype accessors (length get-only,
  value get+set), enumerable + configurable; String(list)
  is the joined value.

### Design: the platform's own abstraction is the shared one

The advisor's point-3 investigation concludes: Web IDL's
iterable declarations are realized in Chrome by installing
the realm's Array iteration functions themselves, so the one
shared indexed-iteration abstraction is the realm
ArrayIterator over (current length, indexed value,
position), reading each class's NATIVE storage. No managed
iterator classes were built. The intrinsics are captured at
realm initialization (InstallInterfaces, before any page
script runs) and never re-looked-up from a possibly-patched
Array.prototype -- a Checks case pins that patching
Array.prototype.values afterwards does not reach classList
iteration. Installation is on the genuine realm-local
interface prototypes (A3.3 direction): each collection
class's class prototype is spliced onto its interface
prototype (SpliceClassPrototype), so NamedNodeMap's iterator
lives on NamedNodeMap.prototype after all -- no per-instance
installs, no migration remainder for these four classes.

### Implementation (this worktree, uncommitted; parent lands)

- DOMTokenList is now a dedicated callback class (the
  NamedNodeMap / LiveCollection shape) serving length, item,
  indexed access, value (get; the setter parses + dedups into
  the attribute), toString (the stringifier), and the four
  pre-existing methods rehomed as bound host functions over
  the same ClassesOf/SetClasses storage. ClassesOf now
  dedups (ordered-set parse). DOMTokenList interface created
  via MakeInterface; full mixin installed on its prototype.
- NodeList is now a dedicated callback class with two
  target kinds: STATIC (querySelectorAll -- the wrapped
  values snapshotted at creation, the old MakeNodeList
  contract) and LIVE (childNodes -- re-reads the scope's
  current children on every access; cached per node id, so
  identity is stable and a held reference is live). Full
  mixin on NodeList.prototype. instanceof NodeList answers
  from the brand (the __nctNodeList tag check is kept as the
  first branch). This retires the array-backed MakeNodeList,
  the named risk for the static/live distinction.
- HTMLCollection: the existing LiveCollection class is
  spliced onto HTMLCollection.prototype; Symbol.iterator
  only. children is now a LiveCollection kind ("children":
  direct element-kind children of the scope) -- a genuine,
  live, identity-stable HTMLCollection (was an array
  snapshot).
- NamedNodeMap: the section-141 class is spliced onto
  NamedNodeMap.prototype; Symbol.iterator only.
- Symbol.toStringTag defined on all four interface
  prototypes (Web IDL descriptor shape). Finding: this
  engine synthesizes an own @@toStringTag on callback-class
  objects from the C class name -- Object.prototype.toString
  on ANY NCT host object reads "[object <class name>]"
  (measured: NctElement, NctDocument). The four collection
  classes are therefore named after their interfaces
  (DOMTokenList / NodeList / HTMLCollection / NamedNodeMap),
  which makes their Object.prototype.toString results match
  Chrome exactly. The same renaming lever exists for every
  other host class; applied here only to the four in scope.
- Lifetime invariant held: all new classes allocate through
  the recording JSObjectMake wrapper, finalize only on chain
  roots (no parentClass), delegate fields are rooted statics.
  Sections 135-136 remain at full count (9 + 5).

### Defects found by the work itself

- ClassListHasProperty first called ToManagedString on the
  callback's JSStringRef name: native access violation in
  JSValueToStringCopy (the probe process died). The class
  callbacks' name parameter is a JSStringRef and must go
  through FromName, as every pre-existing callback does.
  Recorded as the same hazard class as section 141's
  contains(null): C-API argument-kind confusion crashes
  natively instead of throwing.
- document.createComment exists ONLY on detached documents
  (callDetachedCreateComment); the main Document has none.
  ShadyCSS calls document.createComment(" Shady DOM styles
  for ...") during define-time style shimming (standalone
  webcomponents-sd bundle, probe fixture) and the define
  threw. Small, real, and on the kevlar path's edge --
  recorded, not fixed here.
- Fixture observation (not a platform claim): with the
  standalone webcomponents-sd bundle loaded in a probe page,
  document.getElementById returned null for a parsed element
  while body.children traversal found it. Not reproduced in
  the app (which progresses past thousands of lookups);
  noted in case it recurs.

### Checks (142-143) and gates

- 142 (29 checks): DOMTokenList interface/instanceof/
  prototype chain; intrinsic identity incl. Symbol.iterator
  === values; descriptor shapes; toStringTag; basics;
  identity; for-of/spread/Array.from; entries/keys; forEach
  arguments + receiver; dedup; mutation-during-iteration
  (append visited, remove-visited skips, remove-next);
  forEach remove-current + append-not-visited; invalid
  receivers (plain object, null, array-like); empty list;
  value setter; captured-intrinsic patch survival. NodeList:
  intrinsic identity; childNodes instanceof/identity/
  basics; held-reference liveness; live iteration both
  mutation cases; forEach length snapshot; querySelectorAll
  static (held reference + iteration).
- 143 (14 checks): HTMLCollection instanceof/chain;
  iterator-only surface; intrinsic identity + tag; live
  iteration; document.scripts spread; children as a genuine
  live HTMLCollection (instanceof, identity, liveness,
  spread). NamedNodeMap: instanceof/chain; iterator-only
  surface; intrinsic identity + tag; for-of order; live
  iteration both mutation cases.
- Gates (explicit worktree paths, build/run separate, JSC
  SHA-256 EB2ABB0F...DB52 verified in the run meta):
  defaults 2146/0 (baseline 2103 + 43), three-opt-out
  2144/0 (2101 + 43), FRAG_INDEX=0 2146/0, ParityChecks 0.
  Probe harness (the same assertions against the worktree
  build): 64/64.
- DOMTokenList remainders (recorded, deliberate):
  replace / supports not implemented; add / remove keep
  their pre-existing single-token behaviour (not variadic);
  toggle ignores the force argument (pre-existing); length /
  value are served by the callback class rather than as
  prototype accessors (the NamedNodeMap shape; the
  descriptor difference vs Chrome is observable only via
  getOwnPropertyDescriptor on the prototype).

### Remeasurement (per build, traced; NCT_CE_TRACE)

- Kevlar (iter-kevlar3; bundle kevlar_base.en_US.1NYyrKxGiHU):
  49 upgrade SUCCESS, 0 FAILED; 47 connectedCallback
  DELIVER. ytd-app connectedCallback ENTERED (DELIVER) but
  did NOT COMPLETE: lifecycle THREW TypeError: {} is not
  iterable at ufQ@kevlar_base_sync_mod_chunk:2812:86. Two
  more connectedCallbacks threw the same error at
  3800:43 -- snackbar-container and yt-ephemeral-actions.
  One unhandled promise rejection (outstanding=1 at
  disposal; value not attributed by the trace). The sync
  chunk otherwise evaluated fully (1919ms). Final DOM is
  the served shell: 1,204 elements, contentHeight 12,234,
  the 10 parsed ytd/yt hosts, no renderer stamping, no
  constructed state.
- Attribution, stated at the strength the evidence supports.
  The two throw sites are now read verbatim from the served
  chunk: 2812 is ufQ -- if(p.classList)for(let x of
  p.classList) -- and 3800 is the Wiz wrapper's setUpProps --
  var m=this.attributes; for(let S of m). Both iterate
  genuine NCT collection objects by expression. But NCT's
  native objects now iterate correctly in EVERY harness
  built for this tranche: plain, parsed, shadow-tree and
  custom-element objects, and with the standalone
  webcomponents-sd bundle loaded and ShadyDOM inUse=true
  (probe: classList a,b,c and attributes id,class,data-x,
  title iterate; shadow-tree classList/attributes iterate).
  What the app has that the harnesses do not is kevlar's
  in-bundle SUNNYDOM layer (YouTube's ShadyDOM fork, inside
  the kevlar chunk): QQW node wrappers forwarding through
  __shady_native_* properties and patched Element.prototype
  accessors. That layer is ACTIVE in NCT (inUse=true
  measured) and inert in Chrome, where native shadow DOM
  stands it down. Conclusion: the iteration-protocol
  surface is no longer the kevlar blocker -- NCT's
  DOMTokenList and NamedNodeMap are iterable; the wall has
  moved one layer out, to the polyfill-activation layer:
  the objects the app actually iterates at these sites are
  reached through sunnydom's patched accessors, and its
  replacement/wrapped values are what lack the iterator.
  That is the same layer the B programme (slot/shadow
  foundations -- assignedNodes and friends are what this
  polyfill family exists to supply) stands down.
  Residual, plainly: the patched getter's return value was
  not directly observed in the app realm. A debug-server
  /eval harness is prepared on the rig (C:\dev\iter-eval\:
  iter-eval.ps1 + iter-eval-main.js ask exactly these
  questions -- ytd-app classList/attributes iteration,
  Element.prototype descriptor identity, __shady_native_*
  presence, ShadyDOM state), but the worktree Release build
  would not stay up windowed through the scheduled-task
  path this session (three attempts: the process exited
  before its first debug-log line; the console session is
  Active, so this reads as a build/session launch issue,
  not a seat absence), and headless --settle takes a mode
  string, not a hold duration. Run the harness when a
  windowed launch is available to close the attribution.
- Base (iter-kevlar1): base_module_set served; 40
  navigation scripts ran, the main bundle evaluated in
  111ms, no script errors, no rejections; no late-chunk
  requests were issued after the pass. The dynamic-script
  stall stands, unchanged, exactly as expected -- the DS
  programme is this build's path and is untouched by this
  tranche.
- Slot evidence: none reached and none forced --
  initialization still dies inside connectedCallback before
  any slot distribution could be observed.

### Polyfill-layer diagnosis + fix: the iterated operand was NCT's own collection, its spliced class prototype GC-collected (2026-12-04, worktree at 53a4008, uncommitted)

The advisor's operand questions, answered from inside the kevlar
app realm (channel: a standalone probe harness in the kd-probe
pattern, C:\dev\operand-probe -- BrowserPageView over the real
network with the pinned UA, pumping like the headless settle,
then full-string Evaluate; the settle-marker channel could not
exfiltrate values, and the windowed debug-server route cannot
present the pinned UA, so this harness was built as diagnosis
infrastructure):

- Q1/Q2: the failing operands ARE NCT natives. At both throw
  sites the values are genuine NCT collection objects --
  [object DOMTokenList] / [object NamedNodeMap] -- with correct
  live contents (lengths, indexed values, item order all right),
  identity-stable across accesses, and the realm Array intrinsic
  applied to them directly (Array.prototype.values.call(o))
  iterates them correctly. They are not app-created objects,
  not QQW/yf wrappers, not snapshots. The sunnydom layer does
  not patch classList/attributes (its FZ$ getters fall back to
  the native via ??), and ShadyDOM in this realm reports
  inUse=true, noPatch=true; __shady_native_classList /
  __shady_native_attributes exist nowhere.
- Q3: both failures share one mechanism, but it is not a
  forwarding layer: in the app realm EVERY collection class
  fails identically (DOMTokenList, NamedNodeMap, HTMLCollection
  incl. document.scripts, NodeList incl. childNodes/children),
  while in lightly-allocating harness realms all four iterate.
- Q4: the descriptor getter for attributes, called on the app
  element, returns the very same (broken) object as the
  property access -- savedAtIsProp=true; the defect is in the
  object, not in any patch. (Element.prototype carries no
  classList descriptor with a getter in NCT's design; classList
  is served from the element class's table -- pre-existing,
  unrelated.)
- The broken link, observed: an app-realm instance's prototype
  chain is [class levels] -> Object.prototype. The interface-
  prototype level that InstallCollectionIteration spliced in is
  ABSENT -- no level holds Symbol.iterator -- while
  window.DOMTokenList.prototype (and the other three) still
  carry the iterator and dtlIterIsArr=true. instanceof still
  reads true (the class brand, not the chain). So for-of finds
  no Symbol.iterator on the chain and JSC reports the operand
  as "{} is not iterable".

Mechanism (reduced to a controlled fixture, per the advisor's
reduction rule): a JSClass's prototype object is materialized
per context by JSC and is NOT rooted by the class definition.
InstallCollectionIteration (and the EventTarget splice in
InstallRealmInfrastructure) mutate that object
(JSObjectSetPrototype onto the interface prototype). While no
instance of the class is alive, a garbage collection can
reclaim the prototype object; the next instance materializes
with a FRESH prototype whose [[Prototype]] is the default --
the splice silently gone. The interface prototypes survive
(they are reachable from the global constructors), which is
why the realm looks installed when inspected through the
globals and broken when inspected through instances.
Reduction: in a clean fixture realm, 16M transient object
allocations BEFORE any collection is created reproduce the
exact app-realm chain shape; the same pressure after an
instance exists (and is cached/protected by the bindings)
does not; a probe that stashes a live classList on window
keeps the app realm's chains intact. YouTube's boot allocates
heavily before its components iterate, and no collection
instance is kept alive across that window on the paths the
app exercises first -- the app is the first NCT workload heavy
enough to collect the prototypes. This also retro-explains
the standalone-bundle harness passing: too little allocation
to trigger a collection in the vulnerable window. No app-side
defect: Chrome differs because a real browser roots its class
prototypes for the realm's lifetime; the polyfill layer is
exonerated (it never touches these accessors).

Fix (DomBindings.cs, uncommitted): every class prototype that
receives a splice is rooted for the bindings' lifetime --
RootSplicedClassPrototype JSValueProtects it at splice time
(SpliceClassPrototype, covering the four collection classes,
element, document and shadow-root classes; plus the manual
EventTarget splice in InstallRealmInfrastructure) and Dispose
unprotects them, matching the bindings' existing
protect/unprotect discipline for wrapper caches. No change to
the collection implementation itself, no special cases.

Fixture: Checks section 144 -- a fresh realm, 16M transient
allocations before any collection exists, then for-of /
spread over classList, attributes, document.scripts and
childNodes, plus the EventTarget chain beneath a fresh
element (6 checks). Pre-fix the section fails at the
DOMTokenList check with the suite's standard check-failure
exception (ok count stops at 2147); post-fix it passes.

Gates (worktree, explicit paths, build/run separate):
Checks 2152/0 defaults, 2150/0 opt-out, 2152/0
FRAG_INDEX=0 (baselines 2146/2144/2146 + 6 new), ParityChecks
exit 0.

Kevlar remeasurement (same harness, live page, NCT_CE_TRACE):
the exact expressions that threw now succeed
(for-of over ytd-app.classList, for-of over
snackbar-container.attributes, spread of ytd-app.attributes);
every probed operand carries Symbol.iterator === the realm
Array values intrinsic and iterates live values. Custom
elements: 50 upgrades SUCCESS / 0 FAILED, 47
connectedCallback DELIVER -- and the wall MOVES: the single
remaining lifecycle throw is ytd-app's connectedCallback, now
"TypeError: Illegal invocation" with stack
querySelector@[native code]. That is a different mechanism
(receiver/brand handling on the migrated querySelector path,
called from inside the component) and is the next first
blocker; it is not an iteration problem and no slot
distribution evidence was reached before it. Base build
unchanged (dynamic-script stall; the DS programme's path).

Process note: one early combined gate run appeared to stall
inside a gen=3 styles stage and was killed; three subsequent
sequential regime runs each completed in ~140-160s with no
recurrence, and no cause was established -- recorded as an
unexplained, unreproduced anomaly, not a gate result.
Diagnosis infrastructure left on the rig: C:\dev\operand-probe
(harness + probes), C:\dev\iter-eval (beacon/fixture files).


---

ILLEGAL-INVOCATION DIAGNOSIS, CONTINUATION (2026-12-05): the
receiver was the global Window; the chain that produced it is
fully traced, and the mechanism is TWO missing platform surfaces
the webcomponents bundle reads at load -- the Node interface
constants and Element.prototype.matches. Both are fixed; the
wall is down. Worktree C:\dev\nct-yt1 at feea755 + uncommitted
changes (parent lands). The previous run's NCT_QS_TRACE
instrumentation was kept and extended (a mutation-journal trace
handler, same env gate); disposition follows the NCT_CE_TRACE
precedent.

Q1 -- _.rb / _.iB semantics (decoded from the captured bundle,
kevlar_base_sync_mod_chunk). _.rb(p) wraps a node in kevlar's
yf class (ShadyDOM-aware host/root forwarder; root = the
element's shady root, host = its host). _.iB(p) wraps in QQW
unless already wrapped or a Document; QQW's constructor sets
this.node = p (or p.host for a ShadowRoot), and QQW.prototype
.querySelector calls HTMLElement.prototype.querySelector with
this.node as receiver. The throwing expression is
_.iB(_.rb(this.hostElement).querySelector("#button"))
.querySelector("yt-icon"). For the second call's receiver to be
the global Window, _.iB's node must be null/undefined -- i.e.
the FIRST query returned null/undefined, QQW stored it, and
JSC's host-function this-substitution presented the null this
as the global object at the native boundary (the QS trace's
receiver description matches: the Window, chain
Window>Window>EventTarget>Object). The brand rejection itself
was correct behaviour.

Q4 -- Chrome matrix (C:\dev\qs-chrome, output saved): Chrome's
brand contract is per-interface and NOT interchangeable, and
Window/null/undefined receivers throw "Illegal invocation" for
every method source. NCT's rejection of the Window receiver
matches Chrome exactly; the divergence is upstream, in what the
chain produces. The brand check was never the defect.

Q5 -- the element class is yt-icon-button (bundle class vI,
Polymer Sr-registered: a plain class with a separate controller;
this.hostElement is the host element; onPressedChanged_ is the
"pressed" property observer, flushed from _flushProperties
inside ytd-app's connectedCallback cascade).

Q3 -- the dump discrepancy is RESOLVED, and the premise was
wrong in an instructive way: there are no native shadow roots
in EITHER browser for this page (Chrome baseline, live:
ytd-app.shadowRoot = null, ytd-app.root = a DocumentFragment;
the page runs the polyfill's shady emulation in both). The
"shadowRoots=0" dump line was true and irrelevant. The real
question was whether the shady stamp lands. The mutation
journal (new QS-trace handler on document.Mutated) caught it in
the act for yt-icon-button #1903: its 3 served children detach,
then 5 template-clone children move in from the clone fragment
-- comments, BUTTON #2043, yt-interaction -- ~3ms before the
reject. Chrome's init-script capture shows the identical
sequence (clear, then a 5-child fragment append). The stamp
RUNS in NCT. What fails is the polyfill's own JS-level query
over its logical tree: in neither browser does the first query
reach a native querySelector (NCT QS trace + prototype hooks;
Chrome init-script capture agrees), and in Chrome it returns
the button while in NCT it returns null.

Minimal reproduction (operand-probe, real app realm): a fresh
host + ShadyDOM.wrap(host).attachShadow (emulated root) +
template-clone stamp throws INSIDE the bundle --
appendChild -> insertBefore -> Xb -> Qb -> Be:
"a.getAttribute is not a function (In 'a.getAttribute('class')')"
-- for ANY inserted node (element, fragment, text). Be is
ShadyCSS's scope-name extractor; Xb guards it with
a.nodeType !== Node.ELEMENT_NODE.

ROOT CAUSE: Node.ELEMENT_NODE -- and all twelve Node
constants -- were UNDEFINED in NCT (never installed on the
interface). The bundle classifies nodes with
node.nodeType === Node.ELEMENT_NODE everywhere (composed-tree
walk pc(), scope guards Xb/Wb, sibling walks, textContent
switches). With the constant undefined: (1) every real element
(nodeType 1) FAILS the === test, so the composed querySelector
search classifies every candidate as a non-element and returns
null -- the first query's null, hence the Window receiver,
hence the Illegal invocation; (2) the polyfill's own root
objects, whose nodeType is likewise undefined, PASS the !==
guard into Be, which calls getAttribute on them -- the stamp
append throw (in the app the physical moves land first; the
framework's flow reaches the flush anyway and dies at the
query). One missing surface explains both observed failures.

SECOND LAYER (revealed by fixing the first): the composed
search matches candidates with na.call(node, selector), where
na = Element.prototype.matches || ... captured at bundle load.
Element.prototype.matches did not exist in NCT at all (no
implementation anywhere), so na was undefined and the search
threw "undefined is not an object (evaluating 'na.call')" once
the constants let it walk. With both fixed, the fixture's
root.querySelector('#button') returns the stamped button.

FIXES (DomBindings.cs):
- InstallNodeConstants: the twelve WebIDL nodeType constants
  on the Node interface object and Node.prototype, WebIDL
  constant descriptors (read-only, enumerable,
  non-configurable), installed at realm setup.
- Element.matches: new CallMatches over
  BrowserSelector.Matches (document-node ancestor boundary),
  registered on the Element prototype with a new
  ReceiverBrand.ElementStrict (Element-kind, excluding the
  fragment/shadow-root nodes the engine models as elements --
  Chrome puts no matches on DocumentFragment at all).
- The rest of the Element surface deliberately KEEPS the
  A3.3 Node brand. An intermediate broadening of the brand to
  the whole Element/HTMLElement/template groups was tried and
  REVERTED on remeasurement evidence: Polymer's template walk
  calls hasAttributes() on COMMENT nodes, NCT's wrappers serve
  it, and the strict brand rejected it -- ytd-app's upgrade
  failed with that rejection (4 rejects, 1 upgrade failure).
  The suite did not catch this; the kevlar remeasurement did.
  Recorded as the standing caution for brand work: NCT's
  per-node service is broader than Chrome's per-interface
  brands, and frameworks depend on the broader service.

Fixture: Checks section 145 (12 checks) -- the constants'
values/descriptors/prototype read-through, nodeType coherence,
matches existence and dispatch identity, selector forms,
ancestor context, detached elements, both brand rejections,
and the reduced kevlar shape (template-clone stamp, then a
composed walk in the bundle's own form: nodeType-constant gate
+ matches). One check records a PRE-EXISTING engine gap found
on the way: BrowserSelector.Parse rejects comma selector lists
("Unsupported selector syntax"), identically from matches and
querySelector -- not a matches divergence; list support is an
engine-parser item for a later tranche.

Gates (worktree, explicit paths, build/run separate):
Checks 2164/0 defaults, 2162/0 opt-out, 2164/0 FRAG_INDEX=0
(baselines 2152/2150/2152 + 12 new). ParityChecks passed (the
engine submodule is untouched by this tranche). Diff: two
files (DomBindings.cs, Checks/Program.cs), zero new non-ASCII
bytes.

Kevlar remeasurement (final tree, single attempt): QS rejects
0 (was 8); custom elements 79 upgrades SUCCESS / 0 FAILED (was
50/0 at the rooting milestone); 87 connectedCallback DELIVER /
0 THREW -- ytd-app's connectedCallback COMPLETES. Post-settle
census: 1,345 elements (was 1,205), and the composed walk finds
a yt-icon-button whose light children are the stamped template
content ([#comment, #comment, #comment, BUTTON#button,
YT-INTERACTION#interaction]) -- the Chrome end-state shape for
that component. What this does NOT show: the full app tree
(ytd-app's light children are still close to the served
skeleton; renderer construction beyond the boot cascade is the
next territory, with the dynamic-script stall the recorded
prime suspect). Next candidates in the same defect class,
measured but deliberately NOT changed in this tranche:
Element.prototype.attachShadow and Node.prototype.getRootNode
are both absent from the prototypes (instance dispatch works
via class tables) -- they are the polyfill's two native-support
detection inputs, and flipping them changes the bundle's mode
detection, so they get their own measured step. Also recorded:
NodeFilter's constants exist on the constructor object only
(the polyfill reads them there; WebIDL would put them on the
prototype too), and document.createComment is still absent on
the main Document (pre-existing, from the iteration tranche).
Diagnosis infrastructure added: operand-probe modes evalfile /
eval2 / prehook + caphook/capdump, qs-chrome init-script
support + caphook capture on the Chrome side
(C:\dev\qs-chrome\cap-chrome-output.txt).

## DS1 - dynamic scripts: step 0, the advisor's opening questions (evidence, 2026-12-05)

The dynamic-script consultation (recorded in the programme
summary) opens DS1 by answering the advisor's questions from
source and bundle. Q1-Q4 are DS1's foundation; Q5-Q7 are
answered here too because the evidence was cheap, and their
builds belong to DS3 / DS2 / DS4 respectively.

### Q1 - the mutation journal's operation boundary: NONE at engine level; the boundary is a bindings-level fact

BrowserDocument.Record appends ONE BrowserMutation per
engine-level operation and raises Mutated synchronously,
post-change. Kinds: create, move (insert AND move are the one
kind), detach, text, attribute, shadow, template, release.
There is no begin/end or compound-operation marker anywhere in
the journal or the event stream: a DOM-level compound operation
(append of several nodes, innerHTML, replaceChildren) decomposes
into many engine calls, hence many entries, with nothing that
names the whole. The B0 probe (slot design section 2) settled
the adjacent question empirically: the synchronous event stream
identifies every affected scope at fire time with O(1) side-map
lookups and O(depth) ancestor walks, and LAZY resolution over
the journal list fails exactly one case (attribution across a
later ReleaseDetached). Both live consumers (MutationObserver,
the custom-elements lifecycle handler) therefore ride the event
and resolve at fire time.
CONSEQUENCE FOR THE COORDINATOR: candidates are collected from
a synchronous Mutated subscription (resolved at fire time, per
the probe-N lesson), and the post-operation boundary is
established where the operation is actually known to complete:
the bindings' own dispatch. All migrated members pass through
three adapter functions (InvokeRegisteredMethod / Getter /
Setter in DomBindings); the coordinator keeps an operation-depth
counter there and drains at the outermost return. The three
table-served mutators that can carry a script trigger
(el.remove(), insertAdjacentHTML, and the src value setter --
the base loader assigns .src as a property, so the table path
is load-bearing) take the same scope explicitly. One boundary
concept, drained in one place; no per-operation notification
scattering, no engine change.

### Q2 - reentrant classic-script execution: SUPPORTED, by construction and by precedent

- The engine gate is a Monitor (JavaScriptCoreEngine.gate;
  SyncRoot's own comment: "re-entrant for code already running
  under it"). Every engine entry point, Evaluate included, takes
  it. A host DOM callback runs on a thread already holding the
  gate; a nested Evaluate from inside the callback re-enters the
  Monitor on the same thread. The module shim's fetch callback
  documents the same flow in production ("The fetch runs on the
  evaluating thread, which already holds the engine gate through
  Evaluate -- Monitor is reentrant, so this cannot deadlock").
- No non-reentrant lock is held across page-script invocation.
  DomBindings' locks are short dictionary guards (microtaskGate,
  privateDataGate, the FontFace set) never held across an
  evaluation or a callback; the view holds no lock across
  RunScriptsAsync; PageContext.LayoutGate is taken inside layout
  operations only, is a Monitor, and the documented order is
  engine gate outer / LayoutGate inner. The SemaphoreSlim
  instances (image collection, fetch admission) are async
  admission gates, never held across evaluation.
- Precedent for nested VM entry from a host callback: custom
  element constructors and lifecycle reactions are invoked with
  JSObjectCallAsFunction from inside mutation host callbacks
  while an outer evaluation is on the stack (the whole kevlar
  boot cascade runs this way), and WebKit's own jsc shell exposes
  evaluate() as a host function that calls JSEvaluateScript
  inside an outer JSEvaluateScript.
- The one composition NOT previously exercised is a second
  JSEvaluateScript API entry from inside a DOM mutation
  callback. DS1's ordering fixture (before / script / after
  around an appendChild) is the by-construction verification on
  this build; it is part of section 146, not an assumption.

### Q3 - the base loader's actual gate dependencies (bundle evidence, C:\dev\yt4-bundles\base.js)

- assign script.async = false: YES, as a property. The
  polyfill loader (yv_): `var P = document.createElement(
  "script"); P.async = !1; P.addEventListener("load", ...);
  P.addEventListener("error", ...); bh(P, M);
  document.head.appendChild(P)`. The module system's script
  factory (Exh) does the same: `y.async = !1`. Other loaders
  assign async = true (the "za" loader D8b, the GTM snippet).
- src is assigned as a PROPERTY: bh(el, url) is
  `M.src = nj(l)` (plus a nonce attribute). Se1 sets inline
  text via textContent.
- load events: BOTH forms. addEventListener("load"/"error")
  (yv_, the player loader yos) AND the IDL properties
  (D8b: `e.onload = e.onreadystatechange = ...`,
  `e.onerror = ...`; D8b also reads e.readyState -- a surface
  NCT does not have; recorded for DS2, not in DS1's list).
- chunk-registration callbacks: YES for the app/late path.
  jA().loadMultiple(["late", "app"]); modules report through
  registerCallback / isLoaded(); the script elements come from
  the Exh factory (async=false, `y.crossOrigin = <mode>` set
  as a property). A capture-phase load listener on document
  (RMb) watches event.target (instanceof HTMLScriptElement,
  .src matching /\/m=late[,/]/) and calls stopPropagation --
  so script load events must REACH document-level listeners
  with the element as target.
- the late-chunk locator (KT6, the A3.1 rejection site) scans
  Array.from(document.scripts) reading P.src -- read-only;
  document.scripts (A3.1) already serves it.
- type="module" assignment: NONE in the base bundle (the
  module system is a JS-level system over classic script
  elements). document.currentScript reads: ZERO occurrences
  in base.js. crossOrigin property assignment: YES (Exh).
So DS2's acceptance shape is already concrete: ordered-queue
semantics for async=false, load/error delivered to BOTH
listener registrations and the IDL properties, load visible
at document capture with the element as target, and the .src
IDL setter as the preparation trigger (not setAttribute).

### Q4 - HTMLScriptElement today: a shell over the shared element table (probe-measured, C:\dev\ds1-probe)

The interface object exists (MakeInterface, Illegal
constructor, prototype chained to HTMLElement.prototype) but:
- HTMLScriptElement.prototype carries NO own members: src,
  async, type, text, defer, crossOrigin, referrerPolicy,
  integrity, noModule, onload, onerror are ALL absent as own
  descriptors, and the prototype is NOT in a script element's
  chain (HTMLScriptElement.prototype.isPrototypeOf(el) is
  false; instanceof works through the tag-based
  Symbol.hasInstance compensation).
- On instances, only src exists: the shared element class
  table's getSrc/setSrc (an own slot; the getter resolves the
  attribute against the page URL, the setter writes the
  attribute verbatim -- shared with img/iframe/input/audio/
  video/source/track/embed).
- async / type / text / defer / crossOrigin / referrerPolicy /
  integrity / noModule / onload / onerror all read undefined
  ('async' in el is false). Writes create plain own JS
  properties with NO attribute reflection and NO behaviour
  (el.type = 'text/plain' leaves getAttribute('type') null;
  el.text = '...' leaves textContent unchanged; el.async =
  false is attribute-independent). An inline parser script's
  text reads undefined (its content is only in textContent).
- document.currentScript does not exist (undefined).
- Content attributes all work as plain attributes; the
  navigation pass reads the async attribute (completion-order
  fetch) and the type attribute (executability); defer is
  honoured only in the pass's document-order sense.

### Q5 - module registration: replacement semantics confirmed (DS3's item)

JavaScriptCoreEngine.SetModuleSources / SetModuleAliases
Clear() their dictionaries and copy the input. The navigation
pass copes by re-registering its cumulative pass-local
dictionaries at every module element. The engine dictionaries
are plain Dictionary<string,string> under the gate and the
alias map (requested -> final URL) is consulted by the
shim's resolve callback, so an ADDITIVE registration path can
be introduced for DS3 without disturbing redirect identity;
the replacement methods stay for the pass.

### Q6 - the checked fetch's distinctions (DS2's item)

FetchCheckedForContextAsync composes the per-hop policy check
(PageNetworkPolicy: capability, scheme, mixed content) with
the private-network address gate, and fetches with
CookieJar.RequestKind.Subresource. Every hop is checked (the
check runs inside FetchCheckedAsync per redirect). It makes
no classic-script-specific distinctions -- correctly: classic
scripts are not CORS-gated, and there is no SRI enforcement
anywhere in the pipeline (integrity is an attribute surface
only in DS1; enforcement is explicitly out of scope until a
design takes it up), no referrer-policy control, no
credential-mode choice. What DS2 needs for dynamic classic
scripts (GET, per-hop policy, subresource cookies) is present
as-is.

### Q7 - load-delay accounting placement (DS4's item)

There is no accounting object today: the load delay IS the
pass. RunScriptsAsync awaits every parser fetch before it
fires DOMContentLoaded (readyState interactive) and load
(complete) through engine.SetDocumentReadyState + the
bindings' dispatch -- the only two ready-state transitions in
the system. DS4's accounting therefore lives with the
coordinator on PageContext (a pending dynamic-fetch count),
and the single consultation point is the pass's lifecycle
firing: insertions before it contribute, insertions after it
cannot (the events never re-fire). Nothing in DS1-DS3 may
grow a second firing path.

### DS1 build decisions taken from this evidence

- Script elements get a DEDICATED wrapper class (the
  Document / ShadowRoot precedent: own class, class prototype
  spliced onto the interface prototype), so the registered
  HTMLScriptElement members are genuinely in the instance
  chain. The class is named HTMLScriptElement, following the
  collection-class precedent, so the engine-synthesized
  @@toStringTag reads [object HTMLScriptElement]. Its static
  tables are the element tables MINUS src (a table name would
  shadow the registered accessor in the chain).
- Provenance is the execution gate, per the standard's own
  shape: the coordinator NEVER prepares a parser-inserted
  script (the navigation pass owns those, including when page
  code moves them), and fragment-parser scripts are marked
  already-started at creation EXCEPT template content, whose
  scripts are inert by connectedness, not by the started flag
  (so a stamped clone executes, as in Chrome). Clones carry
  the source's started flag through CloneNodeTree.
- The state record lives in DomBindings (the document-scoped
  bindings instance), keyed by node id -- the side-map pattern
  of the slot design, at the layer that owns preparation.
  PageContext owns the coordinator in the design's terms: the
  bindings instance is created per context, dies with it, and
  executes through the context's existing execution owner
  (the callbacks it runs inside already execute under the
  owner's claim in owner mode).

## DS1 - built: state record, genuine HTMLScriptElement, triggers, synchronous inline execution (2026-12-05)

Worktree C:\dev\nct-yt1 at 58c3105; five files changed
(DomBindings.cs, JavaScriptCoreEngine.cs, BrowserPageView.cs,
Checks Program.cs, this ledger). NOT committed -- the parent
lands. Gates (explicit worktree paths, build and run as
separate steps, certified JSC EB2ABB0F...DB52 verified in the
output directory): Checks defaults 2193/0, three-opt-out
2191/0, NCT_FRAG_INDEX=0 2193/0, ParityChecks all passed --
in each regime exactly the 2164/2162/2164 baseline plus
section 146's 29 checks. No section-21 flake fired.

### What was built

- THE STATE RECORD (DomBindings, per-document bindings
  instance, keyed by node id): ScriptState { Provenance
  (Parser / Created / Fragment), AlreadyStarted, ForceAsync,
  Preparation (Unprepared / Prepared / NotExecutable /
  ModuleDeferred), PreparationDocumentKey, FetchState
  (NotRequested -- the DS2 stub), LastError }. No record =
  the default record (Parser, unstarted, no force-async):
  the coordinator NEVER prepares parser-provenance scripts,
  so the navigation pass owns them outright, including when
  page code moves them.
- PROVENANCE STAMPING, all inside the operation, ahead of
  the drain: the synchronous Mutated subscription stamps
  "create" (Created + force-async); InsertFragment returns
  its inserted roots and both call sites (innerHTML,
  insertAdjacentHTML) re-stamp them Fragment +
  already-started -- except inside template content, where
  started stays false and inertness is connectedness, so a
  stamped clone executes; CloneNodeTree's call sites
  (cloneNode, importNode) carry the source's already-started
  into the clone (the standard's cloning steps). The pass
  reports each execution (engine.MarkScriptExecuted, from
  ExecuteSource and the module path), so a clone of an
  executed parser script does not execute either.
- THE ONE BOUNDARY: an operation-depth counter wrapped
  around InvokeRegisteredMethod / Getter / Setter (every
  registered dispatch, getters included, uniformly), plus
  the one table-served mutator that can carry a trigger
  (insertAdjacentHTML takes the scope explicitly).
  Candidates are collected by the Mutated subscription
  (create / move incl. subtree descendants and text landing
  in a script / text change under a script / src attribute),
  and drained at the outermost return, with full
  revalidation per candidate. Nested drains are by design:
  a script inserted by a running script executes inside the
  insertion call (Q2's reentrancy, fixture-proven below).
- PREPARATION (PrepareScript): skip unless unstarted,
  non-parser, effectively connected, page-document-owned.
  Non-JS type -> NotExecutable, NOT started (a later trigger
  reconsiders). type=module -> ModuleDeferred (DS3).
  Classic with src -> Prepared + already-started +
  FetchState NotRequested (DS1 does not fetch). Classic
  inline -> executes synchronously via a nested
  JSEvaluateScript under the coordinator's currentScript
  push; a throw is logged and recorded (LastError), never
  propagated into the DOM operation, and fires no element
  error event. An EMPTY inline script is not marked
  started: a later src or text change reconsiders it (the
  create -> append -> set src sequence depends on this).
- THE INTERFACE: a dedicated HTMLScriptElement wrapper
  class (element tables MINUS src, so the registered
  accessor is the instance path; class named for the
  interface), WrapElement dispatching non-SVG script
  elements to it, its prototype spliced onto
  HTMLScriptElement.prototype (captured in
  InstallElementInterfaces). Eleven members registered
  under a new ReceiverBrand.ScriptElement: src (the shared
  GetSrc/SetSrc logic through the brand adapter), async
  (force-async state OR content attribute; the setter
  mutates state only), defer / noModule (boolean attribute
  reflection), type / referrerPolicy / integrity (verbatim
  reflection; integrity is surface only -- no SRI
  enforcement exists in the pipeline, recorded scope),
  text (child-text walk; the setter replaces children and
  re-triggers preparation), crossOrigin (CORS settings
  reflection with sanitization, null removes), onload /
  onerror (handler properties in the one listeners
  registry, IsHandlerProp entries + a per-(node,type) value
  store, mirroring WindowHandlerSet; delivery is DS2's).
- document.currentScript: a coordinator-owned STACK in the
  bindings; a registered Document-brand accessor returns
  the top or null. The engine forwards Push/Pop; the pass's
  ExecuteSource takes the script node (the async drain's
  fetch tuple carries it too) and pushes around every
  classic Evaluate, so parser, async-parser and dynamic
  executions all carry the association, nested insertion
  restores the outer script, and modules / timers / event
  callbacks read null.

### Fixtures (Checks section 146, 29 checks)

Parser currentScript identity; pass order incl. the async
parser script's currentScript; null after the pass and
inside a timer; create-unconnected -> no execution; connect
inline -> before/script/after synchronous ordering with
currentScript === itself; empty connected script
reconsidered on textContent and on .text (with readback);
create -> append -> set src (property) and src-before-append
both prepare; document.scripts includes the dynamic
external; subtree insertion executes descendant inline
scripts (not while detached); innerHTML scripts never
execute, even moved into the body afterwards; remove +
reinsert -> no duplicate; clone of started -> no execution,
clone of unstarted -> executes; text/plain -> not
evaluated; dynamic module -> deferred, not executed;
template content inert, its stamped clone executes; the
currentScript nesting sequence 1,2,3,4; all eleven own
accessor descriptors on the prototype; isPrototypeOf /
instanceof / [object HTMLScriptElement]; async semantics
(created force-async, setter state-only, attribute reads,
parser with/without attribute); reflection round-trips
(type, defer, noModule, crossOrigin incl. sanitization and
null-removal, referrerPolicy, integrity); onload/onerror
round-trips; src reflection (empty, absolute resolution,
verbatim attribute); fetcher sanity (the pass DID fetch
the parser async script) + the dynamic external URLs were
NEVER requested.

One fixture lesson worth keeping: a stub fetcher serving a
page's subresources must override FetchCheckedAsync (the
checked path is real transport in the base class and never
routes through FetchAsync -- the first DS1 gate run failed
exactly there, "No such host is known", with the document
itself served fine). The ordering sections' fetchers are
the pattern; DS146Fetcher follows it, invoking the policy
check and recording every checked request.

### What DS2 inherits (explicit)

1. The prepared-external work queue: every dynamic classic
   script DS1 prepared sits in the state records with
   Preparation=Prepared, AlreadyStarted=true, FetchState=
   NotRequested, keyed by node id in the bindings. DS2's
   fetch must go through FetchCheckedForContextAsync (Q6:
   per-hop policy + address gate + Subresource cookies --
   everything a classic script fetch needs is already
   composed there).
2. Scheduling state is maintained NOW: ForceAsync on every
   record (created scripts true, the async setter mutates
   it, parser scripts attribute-driven). DS2 builds the
   async queue (execute on completion) and the ordered
   queue (async=false, document order of insertion) on it.
3. Event delivery: onload/onerror handler properties are
   registered in the one listeners registry, and
   addEventListener registrations work through the ordinary
   path. What does NOT exist: a non-bubbling dispatch. The
   bindings' internal DispatchEvent always bubbles; the
   base loader's watchdog (Q3, RMb) is a CAPTURE-phase load
   listener on document reading event.target -- DS2 must
   deliver script load/error at the target with document
   capture listeners reached and no bubble phase, or RMb's
   shape silently never fires.
4. Execution wrapping: DS2's executions must push/pop
   currentScript through the engine methods (as the pass
   now does) and must keep the error taxonomy apart --
   resource failure fires the element error event; an
   execution throw does not (it is the page's uncaught
   error; today the dynamic path logs it and records
   LastError -- window.onerror reporting for script errors
   is not wired on either path).
5. D8b's surface (Q3): it assigns onreadystatechange and
   reads readyState on script elements. Neither exists;
   the assignment is a harmless own property and the read
   is undefined, which the loader tolerates via onload.
   Not built; build only if a measurement says otherwise.
6. integrity: attribute surface only; SRI enforcement is
   explicitly unsupported scope until a design takes it up.
7. The recorded async-getter edge: a parser-inserted
   script carrying the attribute whose async property is
   set false still reads true here (no parser-side
   force-async distinction in the record); Chrome reads
   false. The loader population (created, attribute-less)
   is exact.
8. DS3's hooks are in place: dynamic modules classify to
   ModuleDeferred without starting; Q5's additive module
   registration path is the DS3 build. DS4's accounting
   (Q7) consults the coordinator at the pass's single
   lifecycle firing point; nothing in DS1 fires
   DOMContentLoaded / readystatechange / load for dynamic
   completions, and DS2 must not grow a second firing path.
9. Per the accepted sequence: base remeasurement comes
   immediately after DS2 lands.

## DS2 - built: external classic scripts -- checked fetch, async + ordered queues, load/error delivery (2026-12-05)

### What was built

- Fetch path: IPageNetworkBridge gains FetchClassicScript
  (a default interface method that fails closed; the view's
  PageNetworkBridge is the one implementer). It rides
  FetchCheckedForContextAsync -- per-hop policy, the
  private-network address gate, Subresource cookies (step 0,
  Q6) -- and returns a PageScriptFetchResult (status, final
  URL, raw bytes, charset). The completion is delivered
  through a sibling of QueueFetchCompletion: dropped when the
  context is disposed, otherwise posted via
  JsEngine.QueueTask. A fetch completion NEVER evaluates
  from a continuation thread; there is no second
  task-pumping authority. No CORS evaluation (classic
  scripts are not CORS-gated; the pass's stance, inherited).
  blob:/data: script URLs are not specially handled and
  fail as resource failures -- recorded scope.
- Coordinator (DomBindings): preparation's external branch
  now stamps the scheduling category from ForceAsync
  (snapshotted -- a later async toggle does not move a
  prepared script between queues), a preparation sequence
  number, and the resolved RequestUrl, sets
  FetchState=Fetching, enqueues ordered scripts, and starts
  the fetch. The state record carries the fetch outcome
  apart from the evaluation outcome (FetchError vs
  LastError -- the advisor's Q4 taxonomy in the record
  itself). A completion whose state instance or node
  wrapper no longer resolves is retired: discarded, but an
  ordered entry still releases its position. Removal from
  the tree is NOT retirement: a detached-but-live element's
  script still executes, as in browsers.
- Queues: ASYNC delivers on completion (each delivery its
  own scheduler task). ORDERED drains the runnable prefix in
  preparation order: a head still fetching holds everything
  behind it; a failed head posts its error delivery and
  releases its position. A non-ok HTTP status is a resource
  failure -- a 404 body never executes (the navigation pass
  does not status-check parser classics; the asymmetry is
  recorded, not hidden).
- Execution: ExecuteDynamicExternalScript revalidates
  identity, evaluates the decoded source through the same
  EvaluateDynamicScript helper the inline path uses (now
  shared), with the coordinator's Push/PopCurrentScript and
  the response's FINAL URL as the source URL. A throw is
  the page's uncaught error (logged, LastError) -- never an
  error event; the load event fires after execution whether
  it threw or not. window.onerror remains wired on neither
  path (recorded in DS1; not invented here).
- Event delivery: DispatchScriptEvent builds the event on
  the existing machinery with honorBubbles: true and
  Bubbles = false -- capture from the root (document capture
  listeners reached with the element as target, the RMb
  watchdog's shape; stopPropagation in capture prevents the
  target delivery, as in browsers), target phase at the
  element (listeners AND the onload/onerror handler
  properties, which live in the one listeners registry),
  NO bubble phase. It is the general non-bubbling dispatch,
  not a script special case; the historical always-bubbles
  DispatchEvent is untouched for its existing callers. One
  standing subset limit: window listeners are not on a
  node's propagation path in this codebase, so a window
  capture listener does not see resource events here.
  DS2 also fires load for DS1's dynamic INLINE scripts,
  synchronously after their execution in preparation.
- Load-delay: the coordinator maintains
  pendingDynamicScriptFetches (incremented at fetch start;
  decremented exactly once when the completion is
  processed -- success, failure and retirement alike).
  Nothing fires lifecycle events from it; DS4's accounting
  consults it at the pass's single firing point. No second
  firing path was grown.

### Fixtures (Checks section 147, 32 checks; DS147Fetcher)

Deterministic-delay checked fetcher (delays 50-800ms,
request log, a test-gated fetch). Coverage: async
completion order (B before A though A inserted/requested
first) and the request-order contrast with section 146; an
immediate response still never executes synchronously at
insertion; ordered insertion order with an async script
interleaved (midpoint state asserted at 450ms); ordered
failure (404) delivers the error event (element listener
target, onerror property, document capture reached,
document bubble NOT reached), releases the position, the
successor executes, the 404 body never runs; a network
failure (transport throws) delivers error; load event
shape (after execution, target the element, listener +
onload property, document capture, no bubble); a throwing
fetched script fires load and NOT error; currentScript is
the element during a dynamic external execution and null
after; Promise.all over two load promises settles; nested
insertion (a fetched script inserting another) schedules
and executes in order; removal after preparation does not
cancel; a dynamic inline script's load fires synchronously
after its execution; insertion after document completion
executes with DOMContentLoaded/load counts still exactly
1; navigation during a gated fetch retires the completion
(no execution in the replacement realm, proven through the
shared localStorage store).

One section-146 check was superseded by design: "DS1 does
not fetch dynamic external scripts" now asserts the fetch
DOES happen (DS2 owns it) -- the check text says so.

### Gates

Checks defaults 2225, opt-out 2223, FRAG_INDEX=0 2225,
ParityChecks 0 failures -- the 2193/2191/2193/0 baselines
plus section 147's 32 in every regime. (Gate-runner note:
the first gate run's PowerShell redirection masked the
section-146 failure above as exit 0 and miscounted a
UTF-16 log; the gates were re-run under cmd with raw exit
codes and byte-exact local counting. Two hung Checks
processes from that first run -- both verified as this
worktree's exe from the run window -- were stopped by PID.)

### Base remeasurement (immediately after, per the sequence)

Harness: C:\dev\ds2-probe (operand-probe pattern, pinned
UA, NCT_CE_TRACE on, 30s settle-style pump).

- The coordinator is LIVE in the real base page: a manual
  insertion (createElement + src + appendChild, evaluated
  in the settled page) produced the run's first dynamic
  preparation (seq=1), a checked fetch, and -- the URL
  being a 404 -- a delivered error event. The whole DS2
  pipeline functions against the real page.
- The base loader itself inserted NOTHING in 30s: no
  dynamic preparations before the manual one, no
  late-chunk requests (no m=late / exm= script URLs in
  document.scripts), ytd-app NOT defined, census 418
  elements (the DS1-era stall baseline was 417; the served
  skeleton varies slightly by response), ytElements 2,
  readyState complete, window.yt and window.ytcfg present.
  The log is silent around the stall: the base bundle
  evaluates cleanly (126ms), zero throws, zero unhandled
  rejections, zero XHR/fetch activity afterwards.
- NEW BASE FIRST BLOCKER, precisely scoped: the base
  loader's boot sequence stalls BEFORE its first dynamic
  script insertion. The DS1-era inference -- "the bootstrap
  inserts script elements dynamically and the pipeline
  neither fetches nor executes them" -- described Chrome's
  behaviour and the loader's design; in NCT the loader
  never reaches an insertion. Whatever the WIZ boot chain
  waits on after the base bundle and the config scripts
  evaluate (a promise, an event, or a condition inside the
  chain) never fires here. Diagnosing that wait is the
  next base tranche; it is not a DS2 defect -- DS2's
  mechanism is proven live in the very page where the
  loader stalls, and the fixtures pin its semantics.
- Kevlar regression check (same harness): 79 upgrade
  SUCCESS / 0 FAILED, 87 connectedCallback DELIVER /
  0 THREW -- exactly the pre-DS2 milestone numbers; census
  1,345 elements, ytd-app defined. No regression.

### What DS3 inherits (explicit)

1. Dynamic modules still classify to ModuleDeferred at
   preparation (unchanged); DS3 builds their preparation
   on the same coordinator: preparation state on the
   record, completions posted to the owner, the persistent
   realm-owned module registries replacing the Clear()
   semantics (step 0, Q5).
2. The classic queues' shape is the template for module
   scheduling: category snapshotted at preparation,
   deliveries as individual owner tasks, identity-based
   retirement.
3. The load-delay counter (pendingDynamicScriptFetches)
   counts classic fetches only; DS3's module fetches join
   the same accounting so DS4 consults one number.
4. Script readyState / onreadystatechange remains
   unbuilt (D8b tolerates via onload); SRI remains
   explicitly unsupported. Both stay build-only-on-
   measurement.


---

## Base-boot diagnosis tranche (2026-12-05, worktree nct-yt1 at 837c17c; async fix + section 148 UNCOMMITTED, for the parent to land)

Question (advisor's order): on the base build the pass evaluates all
40 navigation scripts cleanly and the loader then inserts nothing —
what does the WIZ boot chain wait on?

### Item 1 — initial script completion events: a real platform gap, consumption by the gate NOT established

The navigation pass fires NO per-script load events. Source:
BrowserPageView.ExecuteSource evaluates each collected parser
source and marks it executed; fetch failures only add diagnostics.
Fixture-confirmed (bb-fixture): a parser script's own
document-capture load listener recorded nothing for an external
parser script, while its DOMContentLoaded (readyState=interactive)
and window load (readyState=complete) listeners fired. Chrome
fires load for parser-inserted classic scripts. Whether the base
bootstrap's gate consumes any initial-script completion signal is
NOT established — the static chain analysis below found no such
consumption on the boot path (RMb consumes load events only for
late chunks, to stopPropagation them). Recorded as a platform gap
independent of this diagnosis; fixing it speculatively was NOT
done (advisor: no lifecycle/completion changes without the
mechanism).

### Item 3 (taken early) — the WIZ gate, from the captured bundle

Static analysis of the captured base bundle (yt4-bundles/base.js,
1,064,150 bytes) plus settled-page measurements on the live base
build (baseboot-probe, 2026-12-05 ~03:35 CST):

- Tail async IIFE: `l(await M(tFa)); GJ6(); mtw();` — tFa is a
  deferred (`mag.promise`); `mag.resolve()` is called from the
  module manager's initialization callback.
- GJ6 registers RMb (capture-phase document load listener for
  m=late script elements) and an app-module callback, then calls
  `jA().loadMultiple(["late","app"])` — directly when `lVX()`
  returns undefined, else in that promise's finally.
- lVX loads unavailable requiredByLateChunk polyfills by dynamic
  insertion. Measured on the settled NCT base page:
  custom-elements-es5-adapter NOT available but also NOT findable
  in document.scripts (KT6 returns null -> skipped, not loaded);
  webcomponents available (ShadyDOM.Wrapper is a function,
  inUse/noPatch) -> skipped. Consequence: IF GJ6 ran, lVX returned
  undefined and loadMultiple was called synchronously. The stall
  is therefore in {tFa never resolves} or {inside the manager's
  load path before any script-element creation} — NOT in lVX.
- The initialization callback chain: `_ModuleManager_initialize`
  is called at the bundle tail with an EMPTY initial-module list
  ([], vs kevlar's ~100 ids). Two manager implementations exist
  in the bundle: NQ (graph manager; empty list fires
  initialModulesLoaded_ immediately) and v_1 (facade installed by
  the boot IIFE via VA_); v_1.setAllModuleInfoString fires
  initialization only if its currentlyLoadingModule_ is still the
  "{base}" module info at that moment. The initialization callback
  itself runs IW1() (creates the script loader, JSC$13279_loader_)
  BEFORE mag.resolve(); IW1 can throw (e.g. Error("Rd") when
  _F_cssRowKey is set but window._F_installCss is not a function —
  _F_installCss is installed only when the web_enable_lazy_css
  experiment flag is on), and a throw there skips mag.resolve().
- The load path below loadMultiple (v_1): jbb enqueue -> LOu
  dequeue -> a2b -> dv6 -> sJ_ -> NV1.load -> Exh (creates the
  script element) -> S9b (insert + wire). dv6 defers silently if
  pendingModuleGraphUpdate_ is set.
- window._ is absent as a window property on the settled page
  (the bundle's `_` is a lexical global) — an early trace design
  that assumed window._ was discarded for that reason.

Surviving suspects, in order: S1 IW1 throws inside the
initialization callback (mag.resolve skipped); S2 v_1's "{base}"
check fails (currentlyLoadingModule_ changed between manager
installation and the initialize call — e.g. by a queued gpX
registration invoking beforeLoadModuleCode); S3 loadMultiple is
reached but the queue/loader stalls before Exh. S4 (lVX gate) is
eliminated by measurement.

### Item 2 — lifecycle ordering / traced comparison: NOT completed (capture-blocked)

The discriminating instrument is built and validated, but the
base build stopped being served: after the 03:35 CST baseboot
run, ~200 consecutive documents over ~2.5 hours were kevlar
(plain fetcher, recording fetcher, two capture loops). A slow
capture loop (60s rounds) was left running on the rig
(C:\dev\bb-capture\capture-loop2.ps1, log loop2.log); a
background-exec completion notice claiming a round-6 base
capture was NOT corroborated by files on disk
(C:\dev\baseboot-capture\current is empty) and is treated as no
capture.

Validated and ready (bb-replay, C:\dev\bb-replay): a stub-fetcher
replay of a captured document + resources through the real pass.
Kevlar replay (paired capture, C:\dev\baseboot-capture\kevlar)
boots identically to the live page: ytd-app defined, 40 scripts,
readyState complete, 0 pass diagnostics. When a base capture
lands, the protocol is: patch the captured base bundle at the
chain points (initialization-callback entry, IW1 in/out,
mag.resolve, v_1.setAllModuleInfoString with the
currently-loading id, GJ6 entry, loadMultiple entry, NV1.load,
Exh) with self-contained window.__bbt pushes; replay in NCT and
in Chrome (CDP Fetch interception, bb-chrome pattern); the first
divergent transition discriminates S1/S2/S3. Note the observability
constraint found this tranche: listeners registered from a
pre-pass view.Evaluate hook do NOT receive the pass's own event
dispatches (different bindings registry) — traces must ride a
parser script or patched bundle bytes, never a hook.

### Verification item 1 — currentScript microtask boundary: NO DIVERGENCE

The advisor's fixture (inserted inline script records
document.currentScript in its body, then in Promise.resolve().then
and queueMicrotask callbacks), measured in NCT (bb-verify) and in
Chrome for Testing 158 via CDP (bb-chrome):
NCT ["body:target","body-end","after-insert","promise:outer",
"micro:outer"] — byte-identical to Chrome. The microtasks queued
by the nested script observe the OUTER script as currentScript:
the checkpoint falls between the nested pop and the outer pop.
The null hypothesis (our native evaluation drains Promise jobs
before the coordinator pops) is refuted by Chrome measurement.
Pinned as checks in section 148.

### Verification item 2 — async setter matrix: THREE divergences, all ours, FIXED

Chrome's model (measured, bb-chrome, 12 cells): the async getter
is force-async OR content-attribute presence; the setter clears
force-async AND reflects into the content attribute; any async
attribute change through any path (setAttribute/removeAttribute,
no setter involved) also clears force-async. NCT divergences:
createdSetTrue (setter did not reflect to the attribute),
parserAttrSetFalse (parser-created script with async attribute,
setter false: NCT kept prop/attr true), createdAttrThenRemovedNoSetter
(attribute removal without the setter left force-async set, so the
getter stayed true). Fix (DomBindings.cs, uncommitted):
SetScriptAsync clears ForceAsync then sets/removes the attribute;
the script mutation trigger clears ForceAsync on any async
attribute change; PrepareScript's scheduling stamp uses the
combined getter expression (ForceAsync || hasAttribute). Section
148 (Checks, uncommitted): 14 checks — 2 currentScript + 12
matrix cells, each cell Chrome-measured.

### Gates (async fix + section 148, explicit worktree paths, build/run separate)

- Checks defaults: 2239 ok / 0 failed (baseline 2225 + 14).
- Checks three-opt-out: 2237 / 0 (baseline 2223 + 14).
- Checks FRAG_INDEX=0: 2239 / 0.
- ParityChecks: build + run exit 0 (an exit=1 in the batch script
  was the script's own cmd quoting; direct run exits 0).
- JSC in the Checks output verified EB2ABB0F...DB52.
- Kevlar regression via the baseboot harness was NOT re-run after
  the fix (the fix touches only script async semantics; DS2's
  kevlar numbers — 79 upgrades / 0 failed, 87 connectedCallback
  delivers / 0 threw — stand as the pre-fix baseline; re-run owed
  when the parent lands).

### State left

- DomBindings.cs + Checks/Program.cs modified, uncommitted, in
  C:\dev\nct-yt1 at 837c17c. Nothing else touched; the user's
  main checkout untouched.
- The boot gate is narrowed to S1/S2/S3 with the instrument
  built; the mechanism is NOT established, so no boot fix was
  attempted. DS3 is the next programme step after this record.
---

## 2026-12-05 — Dynamic scripts step 3 built: dynamic module scripts + the persistent realm-owned module registry (Checks §149, 36 checks; gates 2276/2274/2276, ParityChecks 0) [BUILT, gates green, awaiting landing]

Step 3 lands the advisor's DS3 design on the DS2 coordinator: a
dynamic `type="module"` script (inline or external) is prepared
through the same per-element module path as the pass's parser
modules, against a registry that is persistent for the realm's
lifetime, and the two DS2 qualifications are closed by Chrome
measurement (qualification 1 — with an implementation correction)
and by record (qualification 2).

### The registry, as built

- **Owner:** the engine's realm — `JavaScriptCoreEngine` implements
  `IModuleScriptHost`, and the bindings receive it at bind time.
  Registry state lives beside the native module sources, under the
  engine gate. A new realm starts with an empty registry; navigation
  retires the old engine (and its registry) whole — no cross-realm
  leakage of sources, aliases, or states.
- **Key:** `ModuleRegistryKey(string Url, string Type = "")` — the
  URL today, with a type slot carried in the key from the start so
  module-type/fetch-policy identity can join the key later without
  reshaping the registry (the advisor's "not URL alone forever").
- **States:** `ModuleRegistryState { NotRequested, Fetching,
  Available, Failed }` per key, plus a failure message for the
  Failed state. Availability is DERIVED from the native source
  tables (a key whose source a replacement registration removed
  demotes to NotRequested), so the registry can never claim
  available what the loader cannot serve. Fetching is a distinct
  state from Available (invariant 4): a graph-local walk that meets
  a Fetching key parks on `WhenModuleSettled`; it never treats
  in-flight as ready.
- **Additive registration, and the pass's tool left alone:**
  `SetModuleSources` / `SetModuleAliases` KEEP their replacement
  semantics — they are the navigation pass's bulk tool, invoked
  with the pass's full set, and DS3 deliberately does not change
  them. Coherence is achieved around them instead:
  `SetModuleSources` also marks its keys Available in the registry,
  and availability is derived from the sources actually present
  (the demotion rule above), so a pass replacement that removes a
  source is reflected honestly rather than leaving a stale
  Available behind. The INCREMENTAL path — the one dynamic
  registration uses — is additive with first-registration-wins:
  `RegisterModuleSource` (inline modules, provider-supplied
  sources) and `CompleteModuleFetch` (fetched modules) never
  overwrite an existing registration, so no incremental
  registration can lose module state (invariant 1).
- **Redirect aliases persist:** a completed fetch registers its
  source under the FINAL URL (first registration wins) and writes
  the requested→final alias into the same alias map the native
  shim canonicalizes through — so the loader's own resolution,
  not just the registry's, treats the final URL as the module's
  identity. Both keys become Available, and both later resolve
  from the registry without a second fetch (fixtured: the final
  URL is never fetched directly when reached via the alias).
- **Shared fetch records:** the first walk to meet a NotRequested
  key claims it (`TryBeginModuleFetch`); concurrent walks meeting
  the same key park on the shared claim and wake together when it
  settles. A claim ALWAYS settles the registry — even when the
  claiming element has retired by completion time — so no key can
  strand in Fetching.
- **Failure is a state:** a failed fetch or a CORS refusal marks the
  key Failed; later walks read the failure and complete their
  elements with error — no retry, no indefinite wait (fixtured: the
  failing dependency is fetched exactly once for two waiting
  elements, and both error).

### The dynamic module execution path

`PrepareScript`'s module branch (`PrepareModuleScript`) drives a
per-element graph walk (`ModuleWalk`): the element's own module and
its statically imported specifiers, resolved against each module's
canonical URL with the pass's own resolver, are claimed/fetched
through the checked module transport
(`IPageNetworkBridge.FetchModuleScript` — the view's CORS-mode
module fetch; a CORS refusal is a resource failure). The walk's
visited set is graph-local (invariant 4/6): cycles terminate the
walk, not the registry. When every reachable key is Available, the
walk KICKS the native entry (`IModuleScriptHost.StartModuleEntry` →
`EvaluateModuleEntryAsync`): linking, cycles, live bindings and
evaluation identity are the native loader's, for element-inserted
and runtime-imported modules alike — import() after an element and
an element after import() share one evaluation (both fixtured).
Inline dynamic modules take the same path with an empty discovery
set (registered source, no fetch).

Completion is per element (invariant 7): the element's load dispatch
is posted as a follow-up task at kick time — so the module's
synchronous prefix runs at the microtask checkpoint first, matching
Chrome's measured order — and the entry promise's settlement is
observed for the failure record only. Graph failure delivers an
error event to EVERY waiting element via the DS2 non-bubbling
dispatch. Module fetches join the coordinator's load-delay counter
(`pendingDynamicScriptFetches`), so DS4's lifecycle accounting sees
them. `document.currentScript` is null inside module evaluation
(fixtured). Navigation retires walks with their realm: a gated fetch
completing after navigation evaluates nothing in the replacement
realm (fixtured with the §147 localStorage technique).

Scheduling categories apply to modules: an ordered (async = false)
dynamic module's kick is gated on the previous ordered module's
kick; initiation order is insertion order (fixtured against the
async contrast, where initiation follows graph-completion order).

### Chrome measurements that shaped the tranche (CfT 158, local servers)

- **Dynamic INLINE classic scripts fire NEITHER load NOR error in
  Chrome** — in every form (text set before insertion, text assigned
  after insertion, handler attached after insertion, throwing body).
  See qualification 1 below: DS2's behaviour was corrected.
- A module whose evaluation THROWS fires **load**, not error (the
  throw surfaces as an uncaught page error).
- A module whose entry or dependency FETCH fails fires **error**.
- A module's load fires at **evaluation initiation**: with a
  top-level await, Chrome's timeline was prefix-run → load → (310ms)
  → continuation. Load does not wait for TLA settlement.
- Two elements naming one module: one evaluation, both elements
  fire load. `document.currentScript` inside a module is null.

### DS2 qualification 1 — inline load events: MEASURED, DS2 corrected

The advisor's doubt was right. DS2 dispatched a synchronous load
event after executing a dynamically inserted inline classic script;
Chrome fires no event at all for such scripts (measurement above,
four forms). The implementation is corrected in this tranche (the
dispatch is removed from the coordinator), and §147's fixture now
asserts the measured behaviour — no load in the inserting operation
and none after a pump (§147: 32 → 33 checks). Recorded plainly:
DS2's §147 inline-load check asserted behaviour the platform does
not have; the tranche that built it measured the external case
against Chrome but not the inline one.

### DS2 qualification 2 — classic-script CORS: recorded as incomplete request-policy integration

Alongside SRI, classic-script request policy is incompletely
integrated. The DS2 bridge receives only a URL and a completion
callback: without a `crossorigin` attribute a classic script is an
ordinary fetch, but `crossorigin="anonymous"` and
`crossorigin="use-credentials"` change the request's requirements,
and where CORS authorization is required, a missing or invalid
grant must be a resource failure (an error event, no execution).
None of that reaches the transport today. Per the advisor, DS3 does
NOT grow a second request path for classics; the shared
request-configuration resolution is DS3/DS4 scope. The MODULE path
built in this tranche is correct on this axis by construction:
module fetches are CORS-gated through the checked transport, and
§149 fixtures both directions (grant → loads; no grant → error,
source never used).

### The pre-pass Evaluate / bindings-replacement observation (advisor item, recorded)

The base page runs a pre-pass `Evaluate` for its early scripts and
later replaces the script bindings wholesale. What survives that
transition, by construction: the DOCUMENT and its element wrappers
are re-bound (new bindings object, new coordinator — DS1's
preparation state is coordinator-owned, so any element prepared
under the old bindings and not yet executed would lose its state at
the swap; in the observed base flow the swap happens before dynamic
insertion begins, so nothing was lost in practice, but the hazard
is structural, not hypothetical); page-level state installed by the
early scripts on the global object survives (it lives in the realm,
not the bindings); listeners registered through the old bindings on
elements are re-registered by the new bindings' install, while
listeners a page script added to elements it created itself ride on
the wrappers, which are recreated — the kevlar census (upgrade and
connectedCallback counts unchanged across the swap in the DS1/DS2
remeasurements) is the standing evidence that the observable surface
survives. DS4's lifecycle work should treat preparation-state
survival across a bindings replacement as an explicit question if
the base diagnosis ever shows an insertion straddling the swap.

### Base capture requirements (advisor item, recorded; no further active capture attempts)

When a base serving is next available to capture, capture it whole,
once: the full HTML; the exact response bytes; requested AND final
URLs; status and headers; the user agent, viewport and
configuration used; hashes of the original AND of any instrumented
variant; and replay the UNMODIFIED capture first, before any
instrumentation. Per the advisor, no engineering time goes to
re-requesting the homepage to manufacture a capture opportunity;
the base-boot diagnosis proceeds from the three recorded suspects
when it resumes.

### Fixture coverage (§149, 36 checks)

Dynamic external module (not synchronous; load; one evaluation;
currentScript null); dynamic inline module; two DISTINCT inline
modules in one document (both evaluate — the per-element key);
shared dependency identity (one fetch, one evaluation, same token);
concurrent overlapping graphs (shared slow dependency fetched once,
both complete); cyclic graph (completes; live binding reads the
cycle partner's assigned export); two elements / one module (both
load, one evaluation); runtime import after element (same module,
no second evaluation); element after runtime import (loads, no
re-evaluation); redirected module (import.meta is the final URL,
siblings resolve against it, both URL forms resolve from the
registry, final URL never fetched directly); failed dependency
propagation (every waiting element errors, no dependent evaluates,
failing dependency fetched exactly once); entry 404 → error;
evaluation throw → load (Chrome-measured); top-level await (load at
initiation with only the prefix run; continuation lands after);
ordered dynamic modules (insertion-order initiation) with the async
contrast; cross-origin module with and without a CORS grant;
lifecycle counts unmoved by module completions; navigation during a
gated fetch (fetch started; replacement page live; the retired
module never evaluated). The existing native-module and Promise
sections are retained at full count in the suite totals.

### Regression spot-checks (post-gates, same tree)

Kevlar remeasurement (operand-probe pattern, pinned UA, live
network): the kevlar build was served on the first attempt; the
post-settle census was 1,346 elements and the NCT_CE_TRACE census
held exactly — **79 upgrades SUCCESS / 0 FAILED, 87
connectedCallback DELIVER / 0 THREW**, ytd-app defined, present and
upgraded, readyState complete. Base build spot-check: the base
serving was reached on the second attempt; the post-settle census
was **418 elements — identical to the DS2-era base baseline**, with
ytd-app still undefined: the base stall is UNCHANGED, as expected
(it is upstream of modules — the WIZ boot chain, three suspects
recorded at `0ba940c` — and DS3 touched nothing on that path). The
probe's manual-insert liveness probe inserted and settled.

### What DS4 inherits

- The load-delay counter now includes module fetches; DS4's
  integrated lifecycle verification should fixture a dynamic module
  delaying the window load event end-to-end (the counter's
  consultation at the pass's single firing point is DS2's; the
  module side is proven at the coordinator, not yet at the event).
- Shared request-configuration resolution (qualification 2):
  crossorigin/SRI for classic scripts through the same
  configuration path the module transport uses — one request path,
  no second bridge.
- Preparation-state survival across a bindings replacement (above)
  if the base diagnosis ever shows an insertion straddling the swap.
- The registry key's Type slot is reserved for module-type
  (import-attribute) identity; import attributes themselves are not
  implemented.
- Inline dynamic modules register under a per-element synthetic
  entry key — the page URL plus `#module-dyn-` plus the element's
  node id — with their specifiers resolved against the page URL.
  Two distinct inline modules in one document therefore never
  collide in the registry (fixtured: both evaluate, each fires
  its own load). The cost is that `import.meta.url` inside a
  dynamic inline module reports the synthetic key, where Chrome
  reports the document URL — recorded as a known, deliberate
  difference.

#### DS4 -- lifecycle/load-delay integration, shared request configuration, closing verification (2026-12-05)

THE ACCOUNTING AUDIT (the advisor's framing: the counter must cover the FULL
preparation-to-completion lifetime). Three lifetime defects were found in the
DS1-DS3 accounting and fixed; the counter itself was never consulted anywhere.

1. THE COUNTER WAS NEVER READ. pendingDynamicScriptFetches was incremented and
   decremented at five sites in DomBindings and consulted by NOTHING: the
   navigation pass fired DOMContentLoaded/readystatechange/load on its own
   schedule regardless of dynamic obligations. DS4 wires the consultation at
   the pass's SINGLE lifecycle firing point (below).
2. THE ORDERED-BOUNDARY LEAK (the advisor's ordered-module concern, confirmed
   for classics first): CompleteDynamicScriptFetch decremented the counter at
   FETCH completion, before the posted terminal delivery -- an ordered script
   whose fetch completed behind a slow head released its obligation while its
   execution was still pending. The async path had the same gap by one task
   hop (decrement in the fetch-completion continuation, release owed at the
   delivery task).
3. MODULES COUNTED FETCHES, NOT OBLIGATIONS. DS3 incremented per fetch
   (StartModuleFetch) and decremented per fetch completion: a graph's fetch
   count is not the obligation's lifetime (a walk parked on another walk's
   Fetching key held no count at all, and a graph between its last fetch and
   its evaluation held a count only by accident of fetch overlap).

THE DS4 MODEL. The counter is renamed pendingDynamicScriptObligations and is
now PER ELEMENT: held at PREPARATION (HoldLoadDelay, flag-guarded on the
element's ScriptState) and released EXACTLY ONCE at the element's TERMINAL
DISPOSITION (ReleaseLoadDelay, same flag): after execution + load dispatch
for classics, after the error dispatch for failures, after the posted load
dispatch attempt for modules (success or graph failure alike), on the
no-base-URI / module-host-unavailable immediate-error paths after their
dispatch, and on walk retirement. Retirement needs no counter transfer: a
completion dropped on context disposal belongs to the dead bindings instance,
and the per-bindings counter dies with it, so a replacement document is never
contaminated (the DS3 claims invariant -- every fetch claim settles -- keeps
the transport side honest). §150 fixtures the full matrix, including the
ordered-classic pair (instant second script behind a slow head) and the
ordered-MODULE pair behind a slow ordered classic predecessor (and the reverse pair, after the cross-queue gate below).

4. THE TWO ORDERED QUEUES WERE ONE LIST (found by the DS4 ordered-module
   fixture, which failed on its first run). DS2/DS3 kept the ordered classic
   queue and the ordered module queue as independent sequences: an ordered
   module whose graph arrived instantly kicked ahead of a slow ordered
   classic inserted BEFORE it (and, symmetrically, an ordered classic could
   execute ahead of a still-discovering ordered module). The platform has
   ONE list of scripts that will execute in order. DS4 adds the cross-queue
   gate (OrderedCrossQueueBlocked, on the shared preparation sequence): an
   entry in either queue proceeds only when no smaller-sequence entry in
   the other queue is still waiting; an entry leaves its queue when its
   delivery is posted, and posted tasks run in order, so cross-queue order
   survives the posting. Each drain re-invokes the other when it made
   progress (progress-guarded; the queues are finite, so the pair always
   settles). Section 150 fixtures BOTH directions (modules behind a slow
   ordered classic; a fast ordered classic behind a slow ordered module).

THE CONSULTATION. In RunScriptsAsync's lifecycle block, between the
DOMContentLoaded dispatches and SetDocumentReadyState("complete"), the pass
now awaits WaitForDynamicScriptObligationsAsync: while the coordinator holds
obligations it pumps the page's task queue on the pass thread (navigation-
time pumping -- ownership settles only after the pass; the module settle
loop in the same pass is the precedent) and sleeps 10ms when nothing ran,
exiting on cancellation, disposal or supersession (the caller then discards
the firing with the page). Scripts inserted before that point -- during
initial execution, or by a DOMContentLoaded handler -- delay window load;
insertions after it cannot re-fire anything. There is no second firing path.
THE FIVE BOUNDARIES STAY DISTINCT (recorded at the firing point in code):
this wait is the pending-script obligation only -- not document readiness
(the readyState transitions bracket it), not any application bootstrap gate
(the base's WIZ gate is the app's own and is untouched by DS4), not a
headless settle state, not layout stability. DS4 does not hold document
readiness hostage to an application gate.

SHARED REQUEST CONFIGURATION (the DS2 qualification, closed). The classic
bridge contract now carries ONE configuration object,
PageClassicScriptRequest { Url, CorsMode }, resolved by the coordinator at
preparation from the element's crossorigin content attribute (absent -> None;
"use-credentials" -> UseCredentials; anything else present -> Anonymous --
the parser path's own sanitization). None rides the checked transport as
before. The CORS modes ride FetchCorsModeScriptAsync -- the shared
configuration path the module transport also uses (FetchModuleAsync is now
a delegate to it): the script transport with the credentials rule (omit for
anonymous, include for use-credentials), the per-hop policy check and the
address gate, and the CorsPolicy grant evaluation on a cross-origin final
response (exact origin; Access-Control-Allow-Credentials required when
credentialed; "*" rejected when credentialed). A grant failure is a resource
failure. The same-origin rule keeps the transport's legacy entry point,
which is that rule's specialization, so stub transports built on it keep
serving. §150 fixtures the matrix end to end, including the recorded
credentials modes at the transport.

SRI (built -- it composed cleanly). The coordinator snapshots the element's
integrity metadata at preparation and verifies it over the fetched bytes at
fetch completion, before any execution is posted: space-separated
algo-base64 tokens, "?options" suffixes and unrecognized tokens ignored, the
STRONGEST algorithm present decides (sha512 > sha384 > sha256), and the
digest must match at least one token of that algorithm; no metadata (or no
recognized token) is no constraint. A mismatch is a resource failure (error
event, no execution). Chrome-fixtured (match -> load + execution; mismatch
-> error, no execution). Scope: dynamic classic scripts. Parser-inserted
classics are NOT integrity-checked by the navigation pass (recorded; the
kevlar/base passes do not rely on it).

THE REGISTRY SEAM (the advisor's DS3-review item, recorded explicitly; also
stated in ModuleRegistry's own contract comments and at the engine's
registry). (1) BULK REPLACEMENT DEMOTES: SetModuleSources / SetModuleAliases
replace the source and alias tables wholesale (the navigation pass's tool);
any registry entry whose source a replacement removes demotes to
NotRequested, because availability is DERIVED from the sources actually
present (GetModuleState checks the tables first) -- a stored Available never
outlives its source. (2) ADDITIVE REGISTRATION NEVER DISCARDS:
RegisterModuleSource and CompleteModuleFetch are first-registration-wins and
never remove or overwrite a registered source. (3) IDENTITY IS DEFINED ONCE:
ModuleRegistryKey (canonical URL + type) in ModuleRegistry.cs; the source
tables key by the same canonical URL string (ordinal); aliases canonicalize
a requested URL to the one identity before any table is consulted. (4) ENTRY
POINTS SHARE THE IDENTITY: pass registration, a dynamic graph walk and a
runtime import's on-demand provider all read and register through the same
tables, so a module's identity -- and its single evaluation -- is preserved
whichever entry point reaches the native host callback first.

IMPORT.META.URL -- RECLASSIFIED: CONFORMANCE RISK (the advisor's DS3-review
item; this replaces DS3's "known, deliberate difference" wording). Chrome
(CfT 158, measured 2026-12-05 with the ds4-chrome probe) assigns a dynamic
INLINE module the document's base URL as import.meta.url, exactly; NCT
reports the synthetic per-element key (document URL + "#module-dyn-" +
nodeId). The synthetic key STAYS, on evidence: the native loader keys module
records by the resolved URL string alone, so two inline modules at the
document URL would be ONE native record -- the native system genuinely
cannot distinguish inline evaluation records at one URL today. Registering
the source under the document URL instead was considered and rejected (a
runtime import() of the document URL would then evaluate the inline module
-- a worse divergence). RELATIVE resolution is behaviourally Chrome's: the
synthetic key's fragment does not affect path resolution, and a dynamic
inline module importing './dep.js' resolves against the document URL and
evaluates, in both browsers (§150 fixtures NCT's side; the Chrome probe
recorded depToken 'dep-ok').

TLA LOAD-DELIVERY TIMING (the advisor's second pre-closing verification).
Chrome-measured (external dynamic modules, CfT 158): an immediately-
resolving TLA runs prefix -> CONTINUATION -> load (the continuation is
observed in the array when load fires); a timer-resolving TLA (60ms) runs
prefix -> LOAD -> continuation. NCT's posted-at-kick delivery lands in the
same positions in both cases (the kick's follow-up task runs after the
evaluation's microtask checkpoint and before any timer), so NO correction
was needed; §150 fixtures both orders. A FURTHER DIVERGENCE THE SAME
MEASUREMENT SURFACED: Chrome did not deliver a load event for dynamic
INLINE module elements at all (evaluation proceeded; no load within 6s and
a full settle; an external-module control in the same page/run delivered
promptly), while NCT delivers load for inline modules too (DS3's
posted-at-kick). Recorded as a conformance difference, NOT corrected in
DS4: it is a headless-Chrome observation against DS3's landed delivery
semantics, and changing those semantics wants its own measured step.

CHROME MEASUREMENTS OF RECORD (ds4-chrome probe, CfT 158, fixture origin
http://127.0.0.1:8941, saved at C:\dev\ds4-chrome\results.txt): dynamic
classic inserted during initial execution executes BEFORE window load
(order [dynclassic-exec, winload]); inline import.meta.url == the document
URL; relative import from an inline module resolves and evaluates; TLA
orders as above; SRI match -> load + execution, mismatch -> error + no
execution.

GATES (C:\dev\nct-yt1 at the DS3 landing + the DS4 changes; certified JSC
EB2ABB0F...DB52 verified in the output directory): defaults 2311 checks / 0 failed,
three-opt-out regime 2309 / 0, NCT_FRAG_INDEX=0 2311 / 0, ParityChecks build
0, run exit 0, 0 failed -- baselines were 2276/2274/2276/0; section 150 adds
35 checks. (The first frag0 attempt died at ok=212 on the pre-existing
AbortSignal.timeout wall-clock flake at Program.cs line 1057 -- the same
flake that killed an exploratory run before section 150 ran; the frag0
re-run passed in full.) Kevlar spot-check (operand-probe, NCT_CE_TRACE,
attempt 1 served the kevlar build): 79 upgrades SUCCESS / 0 FAILED, 87
connectedCallback DELIVER / 0 THREW. Base spot-check (ds4-base probe,
attempt 1 served the base build): census 418, ytd-app undefined (the parsed
element un-upgraded), document.readyState complete -- the WIZ stall is
upstream of dynamic scripts; DS4 touches nothing on that path, as designed.

#### DS programme -- CLOSING ACCOUNTING (2026-12-05)

Every item of the consultation's fixture programme, accounted as
built+fixtured / built-unfixtured / not built with reason. The programme
closes on this accounting.

PREPARATION / CLASSIC SET.
- create-unconnected -> no execution: built+fixtured (DS1, Checks 146).
- connect -> fetch + execute: built+fixtured (DS1/DS2, 146/147).
- src set after connecting an empty script -> prepares (an empty script
  connected before its src is set is NOT permanently started):
  built+fixtured (DS1, 146).
- inline -> synchronous execution at insertion: built+fixtured (DS1, 146;
  currentScript identity inside the nested evaluation included).
- subtree insertion: built+fixtured (DS1, 146).
- compound insertion where a script removes a later script -> the removed
  script is revalidated and does not execute: built+fixtured (DS1, 146).
- innerHTML -> no execution (provenance, not connectedness):
  built+fixtured (DS1, 146).
- remove + reinsert an already-started script -> no duplicate execution:
  built+fixtured (DS1, 146).
- clone of a started script -> cloning-state behaviour (already-started
  carries; the clone does not execute): built+fixtured (DS1, 146).
- non-JS type -> not evaluated: built+fixtured (DS1, 146).
- empty script later receiving source -> reconsideration: built+fixtured
  (DS1, 146; same machinery as the src-after-connect item).

SCHEDULING / EVENTS SET.
- slow A / fast B, default -> B,A (completion order): built+fixtured
  (DS2, 147).
- async=false -> A,B (insertion order): built+fixtured (DS2, 147).
- ordered A fails -> B proceeds (a failed script releases its ordered
  position): built+fixtured (DS2, 147).
- cached/immediate response -> no inappropriate synchronous external
  execution (delivery rides the task queue): built+fixtured (DS2, 147).
- load listener target/completion: built+fixtured (DS2, 147 -- the target
  is the originating element; the base loader's capture-phase document
  listener pattern included). Qualification recorded at DS3 and standing:
  dynamic INLINE classics fire neither load nor error (Chrome-measured);
  the item applies to external scripts. DS4 adds the lifecycle interplay
  (150: load-delay, exactly-once, post-completion insertion).
- error listener: built+fixtured (DS2, 147; DS4, 150 -- transport failure,
  404, CORS grant failure and SRI mismatch deliveries).
- classic throws -> element event vs global reporting: the element half is
  built+fixtured (a throw is the page's uncaught error, never an error
  event; load still fires -- DS2, 147). window.onerror delivery is NOT
  BUILT on either the dynamic or the parser path (recorded since DS2;
  the uncaught error is reported to the host's error channel only).
- script inserts another script -> nested scheduling: built+fixtured
  (DS2, 147; DS1 for the synchronous inline form).
- Promise.all over load promises settles: BUILT-UNFIXTURED as a literal
  fixture -- the load events and the promise machinery it composes are
  fixtured throughout 147/149/150 (every insertion in the 150 matrix
  reaches a terminal event), but no single check wraps the events in
  Promise.all. The substance is covered; the literal form is not.

MODULE / LIFETIME SET.
- dynamic module evaluates: built+fixtured (DS3, 149).
- shared dependency identity (one evaluation, one exports object):
  built+fixtured (DS3, 149).
- concurrent overlapping discovery (two walks sharing an in-flight
  dependency): built+fixtured (DS3, 149).
- redirects (identity is the final URL; the alias serves both forms):
  built+fixtured (DS3, 149).
- dynamic import after an inserted module (and the reverse): registry
  sharing in both directions: built+fixtured (DS3, 149).
- top-level await: built+fixtured (DS3, 149 -- load at initiation; DS4,
  150 -- the Chrome-measured immediate/timer orders).
- navigation during fetch/preparation -> no stale execution:
  built+fixtured (DS3, 149 -- the gated walk; DS4, 150 -- the full
  retirement matrix: pending classic fetches, an ordered queue mid-drain
  and a module walk in flight together, replacement lifecycle clean and
  on time).
- shutdown with pending ordered scripts: built+fixtured in its document
  form (the 150 retirement case -- navigation IS a document coordinator's
  shutdown: claims settle, completions drop with the disposed context,
  nothing executes into the replacement). A process-level shutdown with
  work in flight is the host's concern and is not separately fixtured.
- owner enabled AND disabled regimes: built+fixtured (the full Checks
  suite, 146-150 included, runs under production defaults and the
  three-opt-out regime at every DS landing; DS4's gates repeat both).

DS4 ADDITIONS ACCOUNTED.
- Load-delay full lifetime (ordered waiting, module preparation,
  failure/retirement exactly-once release), consulted at the single
  lifecycle firing point: built+fixtured (150).
- Shared request configuration for classic scripts (crossorigin matrix
  through the module transport's configuration path): built+fixtured
  (150). The DS2 request-policy qualification is closed on this axis.
- SRI for dynamic classic scripts: built+fixtured (150; Chrome-measured).
  Parser-script SRI: NOT BUILT (recorded above).
- import.meta.url for dynamic inline modules: the divergence stands as a
  CONFORMANCE RISK with its justification (above); relative resolution
  built+fixtured as Chrome's (150).
- Inline-module load delivery: a measured divergence from headless Chrome
  (above); NCT's DS3 delivery stands; NOT corrected in DS4.
- blob:/data: dynamic script URLs: NOT BUILT (recorded at DS2 -- they
  fail as resource failures; no fixture programme item requires them).
- Preparation-state survival across a bindings replacement: NOT BUILT,
  conditionally -- the DS3-recorded question was explicitly conditional
  on the base diagnosis showing an insertion straddling the swap; the
  diagnosis showed the stall is upstream of insertion, so no such flow
  exists to fixture. The coordinator's state is per-bindings by
  construction; a replacement retires the old document's scripts with
  it (the retirement semantics fixtured at 149/150).

THE DS PROGRAMME IS CLOSED on this accounting: a document-scoped script
execution coordinator owned by PageContext, element-owned preparation
state, one execution owner, persistent realm-owned module registries,
full-lifetime load-delay accounting at the single lifecycle firing point,
and one shared request-configuration path for classic and module scripts.
DS FOLLOW-UP ITEMS (advisor, recorded at DS closure review 2026-12-05 --
bounded post-closure qualifications; recorded, NOT built):

(A) CORS ANONYMOUS CREDENTIALS MAPPING. FetchClassicScript selects
Include for UseCredentials and Omit otherwise, while the module path
uses SameOrigin. Expected: anonymous = same-origin semantics
(same-origin credentials included, cross-origin omitted). Verify with
a same-origin cookie-bearing script fixture when the follow-up is
taken.

(B) SRI ELIGIBILITY. VerifyScriptIntegrity checks the fetched bytes
but not whether a cross-origin response is ELIGIBLE for integrity
verification (a matching hash does not authorize executing an opaque
cross-origin resource). Fixture set when taken: same-origin
match/mismatch; cross-origin with grant + match; cross-origin missing
authorization; strongest-algorithm selection across strengths;
integrity metadata separated by non-space ASCII whitespace (the
parser splits on literal spaces).

(C) REGISTRY BULK REPLACEMENT = INTEGRATION DEBT. The bulk
replacement semantics (demotion of entries whose sources a
replacement removes) are documented behaviour, not a verified
persistence invariant; the mixed parser/dynamic registration fixture
remains outstanding.


#### KEVLAR CONSTRUCTION DIAGNOSIS (2026-12-05): the first post-boot
divergence is ANIMATION-FRAME STARVATION in headless operation.
Fixed; the app now constructs. Recorded by the diagnosis tranche
(matched NCT/Chrome captures; harness C:\dev\operand-probe kc-*
modes + C:\dev\kc-chrome CDP probe; product fix + Checks 151 in
the worktree, landing is the parent's).

MATCHED COMPARISON (kevlar servings both sides, pinned UA,
pre-boot instrumentation in both engines: fetch/XHR/beacon
wrappers, error/rejection capture, 2.5s census series with
mutation counts and pending-network counts):
- P0(a) EMBEDDED DATA: the SAME. NCT's ytInitialData carries the
  identical top-level key set as the matched Chrome kevlar
  serving (responseContext, contents, header, trackingParams,
  topbar, frameworkUpdates), JSON length 15,985 vs Chrome's
  15,750 (per-request variance); ytcfg data_ keys 97 vs 103.
  The stall is NOT a served-data divergence.
- CHROME (kevlar): by the first census point (~2.5s) the tree is
  complete: 2,042 elements, ytd-app.data = the navigation object
  (keys page, endpoint, response, url, expirationTime), 944
  mutation records, all post-boot network settled. Post-boot
  JS-level network: youtubei/v1/player x5 (~1.1s),
  youtubei/v1/guide (200), feedback, att/log, the icon SVG
  batches; CDP additionally shows the two dynamic chunk scripts
  (exm=.../m=QlbBce,De8mUc and m=yTIahe) requested @1.7s and the
  player base.js. Chrome populates from BOTH embedded data and
  subsequent requests (P0(b)).
- NCT (kevlar, pre-fix): the census is FROZEN from the first
  point (~1s) to 30s: 1,344 elements, ONE mutation batch total,
  ZERO JS-level network (no youtubei, no icon fetches), ZERO
  dynamic script insertions, ZERO errors/rejections (window
  handlers and NCT_REJECTION_TRACE both silent), cetrace clean
  (79 upgrades SUCCESS, 87 connectedCallback DELIVER). ytd-app
  exists with its skeleton children (DIV#content present,
  masthead stamped, page-manager EMPTY), but ytd-app.data is
  NEVER ASSIGNED (P0(d): the data-consumption step does not
  execute) and no browse/rich-grid/watch renderer family stamps
  (P0(c): effectively every post-boot family; the divergence is
  the single data-application step, not a per-family failure).

THE LADDER: rung 1 (operation requested) is never reached for
any post-boot work -- and the reason is below the ladder's data
path entirely. The app's post-boot initialization is
FRAME-SCHEDULED, and NCT delivered no frames:
- A marker probe in the stalled realm: setTimeout fires,
  setInterval beats, IntersectionObserver delivers -- and a
  self-re-registering requestAnimationFrame callback fires ZERO
  times across 8s of pumping, even with an unconditional
  Relayout every 60ms.
- Source mechanism: DomBindings queues rAF callbacks behind a
  ONE-SHOT frame request on the PageContext (IAnimationBridge.
  RequestFrame). The presentation pulse that fires it
  (BrowserPageView.PulseFrameCallback) is invoked ONLY from
  inside an actual layout run (after the animation overlay) and
  from the explicit PulseAnimationFrame host hook (Checks).
  Relayout short-circuits on a clean document, so a clean page
  gets no layouts and therefore no frames. The product's own
  headless settle (LayoutCompare.SettleNctAsync) pumps tasks
  and relayouts only on resource arrival -- it never pulses,
  and can report "settled" over a frame-starved page.
- CAUSATION: delivering 23 pulses (the internal hook, via the
  harness) unstuck the app in one census interval: data
  assigned (obj:5), browse stamped, census 1,343 -> 1,711,
  mutations 1 -> 538, JS network 0 -> 90. Timers/observers
  were never the gate; frames were.
- ADVISOR P1 (slots): not implicated on this path. The serving
  runs the polyfill's shady emulation in BOTH engines (no
  native shadow roots; distribution is the polyfill's own JS),
  and with frames delivered the app constructs through it. The
  recorded remainders were checked, not assumed:
  attachShadow/getRootNode prototype absence and
  document.createComment's absence on the main Document
  produced no error and no stall in this run (err count 0).

THE FIX (BrowserPageView): the task pump turns the pulse.
PumpScriptTasks and PumpScriptTasksNonBlocking now call
PulseFrameIfRequested (both owner and direct branches, before
the task turn / owner signal): if the current context holds a
pending one-shot frame callback, the pump fires the pulse --
which only POSTS the delivery to the page scheduler, so rAF
delivery remains a page task on the execution owner. The pulse
rides the host's existing pump cadence (settle loop, shell
timer); no new clock; the one-shot slot makes pump pulses and
layout pulses compose without double delivery. Section 122's
contract is preserved (no synchronous delivery; explicit-pulse
semantics unchanged).

FIXTURE: Checks 151 (6 checks) drives a frame-gated page with
PumpScriptTasks ALONE (no explicit pulse, no relayout): no
delivery before the first pump; delivery by pump alone;
generations in order; timestamps non-decreasing; frame-gated
DOM construction completes; cancellation honoured through the
pump path. (One fixture artefact of record: the generations
check first asserted the EXACT array '0,1,2' and failed in the
owner regime, where the owner thread had already run further
generations -- a test bug, corrected to a prefix assertion;
the non-owner regime had passed the exact form by timing.)

GATES (worktree at 3655967 + the fix; certified JSC
EB2ABB0F...DB52 verified in the output directory): defaults
2317 / 0, three-opt-out 2315 / 0, NCT_FRAG_INDEX=0 2317 / 0,
ParityChecks exit 0 -- baselines 2311/2309/2311/0, +6 for
section 151 exactly. Product diff: zero non-ASCII bytes.

REMEASUREMENT (the product fix; STANDARD harness driving --
PumpScriptTasks + relayout-on-resource-arrival only, no
reflection, no forced frames): the frozen state breaks by the
second census point: t=3.3s data assigned (obj:5, the same five
keys as Chrome), browse stamped, 1,399 elements; t=6.5s 1,700;
t=11s 1,713 elements, 98 JS-level network calls, mutations
537, then quiet at the constructed state. ytd-app descendants
523 (Chrome 1,132); YT-ICON 12 (Chrome 17). The construction
stall is closed; what remains is downstream divergence,
recorded next.

DOWNSTREAM DIVERGENCES (measured, NOT chased in this tranche):
1. youtubei/v1/guide returns 400 in NCT vs 200 in Chrome, and
   it is the ONLY youtubei call NCT makes: Chrome also makes
   youtubei/v1/player x5, feedback and att/log calls; NCT
   makes none of them. NCT does insert the player base.js.
2. The home-feed family never stamps: no
   YTD-RICH-GRID-RENDERER / YTD-RICH-SECTION-RENDERER /
   rich items, no YTD-MINI-GUIDE-ENTRY-RENDERER, no
   YTD-BUTTON-RENDERER -- while the two-column browse results
   shell and the watch-flavoured renderers (present in both
   servings' initial data) do stamp. Total 1,713 vs Chrome
   2,042, the gap concentrated in the app subtree.
3. THE COMPARE PATH'S OWN FIRST BLOCKER: the product's
   headless layout compare of the constructed page reports
   INCOMPLETE (exit 2): "FormatException: Invalid declaration
   'top:'". Localized to the NCT capture side -- an NCT-only
   --layout capture of the same page throws the identical
   exception -- a CSS declaration-parsing robustness defect on
   the live page's styles, hit by the capture path. No boxed
   comparison exists yet for the constructed tree; boxed
   metrics were therefore NOT measured in this tranche (the
   census above is DOM-side only, kept separate as the
   advisor's method requires). The comparison suite scripts
   remain absent from this worktree (standing verification
   debt); the compare attempted here is the product binary's
   own --headless --layout-compare (stable settle, pinned UA,
   interactive-session launch), recorded as such, not as suite
   equivalence.


## CSS declaration recovery tranche (2026-12-05)

THE DEFECT (downstream divergence 3 of the kevlar construction
record, resolved): the layout-compare capture died with
FormatException: Invalid declaration 'top:'. Source path
established by a full-DOM style scan of the constructed kevlar
page (operand-probe, post-settle): INLINE STYLE ATTRIBUTES on
app-created elements -
  YTD-MINIPLAYER.ytdMiniplayerComponentHost:
    "top: ; right: 16px; bottom: 16px; left: ; width: NaNpx;
     height: NaNpx; transform: "
  DIV#i0 (searchbox suggestions container):
    "margin-left: 0; min-width: 0px; max-width: "
The served document's 19 style attributes are all clean; the
app writes these strings at runtime. The cascade's inline path
(ComputeCore) called CssStylesheet.ParseDeclarations - the one
strict parser in the building - which threw on the first
empty-valued declaration ('top:').

CHROME (CfT 158, CDP probe on the exact inputs): every path
drops the empty declarations and keeps the neighbours - the
stylesheet reduced fixture .example{position:relative;
top:12px;top:;left:20px;width:100px;} computes top 12px /
left 20px / width 100px (the invalid later top does NOT
override); the miniplayer string's CSSOM keeps only
right: 16px; bottom: 16px (top/left auto, NaNpx width/height
dropped at value level, transform none); the searchbox string
keeps margin-left/min-width and max-width computes none; a
rule after the bad rule applies (height 33px); the
el.style.cssText and sheet.insertRule paths recover
identically.

NEIGHBOURHOOD AUDIT (throw sites reachable from page CSS):
- Stylesheet declaration blocks: the tolerant parse drops the
  declaration and records a sheet diagnostic. Already correct.
- CSSOM style wrapper (DomBindings' own declaration parse):
  tolerant (skips colon-less parts). No throw.
- @keyframes blocks (CssAnimationTiming's parse): tolerant,
  top-level split. No throw.
- Value parsers (the throwing CssLength / CssCalc / CssColor
  primitives): every layout call site goes through TryParse
  or catches FormatException (DocumentLayout, Cascade,
  BoxGeneration, CssSupports). Guarded.
- Flex / grid shorthand parsers: called inside try/catch
  (FormatException) in DocumentLayout. Guarded.
- Selector parser: FormatException caught at the stylesheet
  parser; the rule is skipped with a diagnostic. Guarded.
- CssStylesheet.ParseDeclarations via CssStylesheet.Add:
  programmatic sheets only (user-agent sheet literals) -
  trusted input, same function, now tolerant too.
The strict declaration parser was the ONLY unguarded
page-reachable throw in the declaration path.

FIX (engine; per the advisor's placement ruling, the recovery
boundary is the parser, not a catch at the capture):
CssStylesheet.ParseDeclarations is now the tolerant recovery
itself, shared by every caller: top-level split (a ';' inside
strings or parentheses - a data URI - does not end a
declaration; the old naive Split(';') also truncated such
values), malformed declarations (no colon, empty property,
empty value after !important stripping) are dropped,
neighbours survive, and each drop is reported to an optional
diagnostics sink. The stylesheet parser's tolerant parse now
delegates to it (sheet diagnostics unchanged). The cascade's
inline path passes a sink; drops are published on
Cascade.LastInlineDiagnostics (the LastTimings pattern) and
BrowserPageView logs them on the "style" channel. Recovery is
bounded to the malformed shapes: a null source still throws
ArgumentNullException - internal defects are not suppressed.

FIXTURES: Checks section 152 (18 checks). Engine level: the
reduced fixture (earlier valid stands), unrelated-rule
survival + sheet diagnostic, the two live strings verbatim,
data-URI top-level split, colon-less drop, the !important
edge, earlier-valid at parse level, null still throws. Page
level (one fixture page through a real view): end-to-end
layout of the offending document, the diagnostics surface
naming the drop, box geometry against an all-valid control,
the miniplayer element's auto width, the following rule's
height, computed-style readbacks, the dynamically inserted
stylesheet (script-inserted, collected after scripts), and
the CSSOM cssText path (stored, read back, laid out). The
fifth path - the capture itself - is the remeasurement below.

GATES: defaults 2335/0, three-opt-out 2333/0,
NCT_FRAG_INDEX=0 2335/0, ParityChecks exit 0 (baselines
2317/2315/2317/0 + 18 from section 152, exact). Certified
JSC EB2ABB0F...DB52 verified in the gate and app outputs.

REMEASUREMENT (product binary built from this tree; the
product's own --headless flags, stable settle, pinned UA,
interactive-session launch - not suite equivalence):
- Fixture page carrying the exact live strings: the --layout
  capture completes, ok:true, settled in 390ms; #a boxed at
  x=28 y=20 w=100 (body margin + left 20 / top 12 - the
  recovered cascade, boxed).
- Live youtube.com --layout-compare: BOTH captures complete
  (NCT 258 boxed elements, Chrome 200; the FormatException
  is gone) and the tool renders its verdict: INCOMPARABLE,
  exit 2 - "only 45 of 200 elements on the smaller side
  correspond; the captures are different page states, not a
  layout mismatch". Matched pairs concentrate in the
  masthead/topbar (ytd-app, ytd-masthead, yt-searchbox);
  NCT-only elements include the masthead skeleton and the
  browse subtree; first divergent ancestor id:container.
  Client category over the 45 matched pairs: 3 within
  tolerance, 42 beyond; the layout category measured only
  4 pairs. This is the FIRST boxed measurement of the
  constructed tree: it establishes that the capture path
  works and that the two engines' settled states still
  diverge (downstream divergences 1 and 2 above are the
  known content-side causes). The DOM census (1,713, kevlar
  construction record) and boxed counts (258) are different
  metrics and are not interchangeable.

RECORDED DEVIATION (not fixed here): an empty-valued CUSTOM
property (--x:;) is valid in Chrome - it survives in cssText
with an empty value on both the inline and stylesheet paths
(measured, CfT 158). Both engine declaration paths drop it
(the stylesheet path always did; the shared parser keeps the
two uniform). Custom-property value semantics belong to the
var() programme; the live page's offending declarations are
ordinary properties and are unaffected.

LEDGER - advisor follow-ups from the rAF review (recorded,
not defects; no work taken in this tranche):
- Pump-driven frame delivery is accepted as the immediate
  mechanism; the presentation opportunity should eventually
  be modelled independently of script-task pumping.
- Coverage item: a pump pulse and a layout pulse in close
  succession must not double-deliver a frame.
- Coverage item: navigation with a frame pending must not
  deliver the frame into the replacement document.


## Guide-400 / home-feed joint diagnosis (2026-12-05)

Two symptoms, causal relationship tested: INDEPENDENT.
Both mechanisms established, both fixed, both remeasured.

SERVING CLASS (read first): the captured kevlar serving and
every live serving in this diagnosis are the logged-out /
no-history "empty feed" serving: ytInitialData.contents =
twoColumnBrowseResultsRenderer > tabRenderer (selected,
targetId browse-feedFEwhat_to_watch) > richGridRenderer
whose contents are exactly one richSectionRenderer holding
a feedNudgeRenderer ("Try searching to get started"). No
video items exist in this serving class. Nested initial-
data equivalence (advisor P0-ii): ESTABLISHED - both
engines' servings carry the identical contents inventory
{twoColumnBrowseResultsRenderer 1, tabRenderer 1,
richGridRenderer 1, richSectionRenderer 1,
feedNudgeRenderer 1}; the served data is not the
divergence. Same page/renderer configuration (P0-iii):
ESTABLISHED - ytd-app.data.page = 'browse' with the initial
response in both engines; page-manager children
[YTD-BROWSE, YTD-WATCH-FLEXY] in both.

PART A - guide 400: TRANSPORT, ours. The app gzips its
youtubei JSON body itself and sets Content-Encoding: gzip
as a fetch() author header. PageFetcher's script transport
composed author headers with
HttpRequestHeaders.TryAddWithoutValidation, which silently
REFUSES content headers in .NET's model - the header was
dropped while the gzip body was sent, and the server,
parsing compressed bytes as JSON, answered 400 "Invalid
JSON payload received. Expected a value." (449B, the gzip
magic bytes echoed in the error). Field diff (transmitted,
both engines): URL identical (no key= parameter on either
side - the missing key is NOT a difference), method POST,
credentials same-origin, author header set identical at the
app layer; the only wire difference that matters is the
dropped Content-Encoding (NCT also sends no Referer and no
sec-ch-* hints - recorded, not causal). Replay
discrimination from the rig with NCT's exact captured body
bytes (2,898B gzip / 4,851B JSON): without the header ->
400, byte-identical 449B error; with Content-Encoding:
gzip -> 200, 13,899B (exactly Chrome's guide body length).
The field is causal (advisor P0-i). App-side in NCT: the
promise resolved ok:400 and the body was read; no guide
entries stamped. Note: at the small headless window Chrome
itself makes no guide call in some runs and stamps no
ytd-guide-renderer in fresh profiles either - the guide
element's absence was never an NCT-only symptom; the
mini-guide is the consumer that matters (see
remeasurement).
FIX (PageFetcher.FetchForScriptRequestAsync): author
headers the request collection refuses are collected and
applied to the content's headers once the ByteArrayContent
exists (per redirect hop, since the content is rebuilt per
hop); Content-Type continues to travel via the contentType
parameter. Bodyless requests have no content to carry
entity headers - dropped there, matching browser
behaviour.

PART B - home feed: BINDINGS, ours. First divergent
transition: the browse -> two-column data handoff.
ytd-browse.data is set in NCT (Polymer accessor on its
class prototype); ytd-two-column-browse-results-renderer
never receives it. Descriptor evidence: twoCol carries an
OWN data descriptor {value: undefined, writable: false,
configurable: true} and NO prototype in its chain defines
data; a manual assignment silently no-ops. Platform
isolation (no app code): a plain div, a fresh twoCol
element, and an accessor-less custom element all show the
same own descriptor; a custom element WITH a class data
accessor works correctly. Mechanism: the shared element
wrapper class's static-value table carried CharacterData's
data and length for EVERY node wrapper. A class table is
consulted as the wrapper's own property slot, ahead of its
prototype chain, and the table setter's answer ends the
[[Set]] - SetData returned true (claimed) while discarding
the value for non-character-data targets, so
`element.data = x` could never create the expando a
browser creates. Kevlar's renderer-data idiom is exactly
that assignment for elements whose classes declare no
Polymer data accessor; twoCol is the first such element
on the home-feed path, and the whole subtree under it
(rich-grid, section, nudge) never stamped. This is the
recorded interface-exposure / receiver-brand coherence
debt with a proven instance. A one-line variant (SetData
returning false for non-CD targets) was tested and does
NOT unblock assignment - JSC's static-value claim does not
fall through to own-property creation on a declined raw
setter; the decline-to-chain guard only helps when the
chain defines the member.
FIX (DomBindings, the A3.3/DS1 pattern): data and length
leave the shared element table; a dedicated CharacterData
wrapper class (NctCharacterData, the shared tables minus
those names) serves text/comment wrappers and is spliced
onto CharacterData.prototype, where data/length are
registered as genuine accessors under a new
ReceiverBrand.CharacterData (text/comment targets).
CharacterData.prototype's parent becomes Element.prototype
(recorded inversion: character-data wrappers must keep
resolving the Element surface they reach today through the
shared class - frameworks call Element members on comment
nodes, the section-145 lesson; instanceof is
hasInstance-based and unaffected). WrapElement routes
Text/Comment to the new class; script elements keep the
DS1 class. CharacterData METHODS (substringData etc.)
remain table-served for all wrappers - the same coherence
debt, not implicated here, out of scope. form.length /
select.length remain unbuilt (undefined before and after,
unless an expando is set).

CHECKS section 153 (15 checks): Part A - a fetch POST with
author Content-Encoding: gzip arrives at a recording server
WITH the header, the control request header, and the exact
body bytes. Part B - the plat-probe shapes as fixtures:
div.data expando + own-descriptor shape, div.length
expando, no data member on Element.prototype, genuine
accessor on CharacterData.prototype, text data/length
get/set, read-only length, parsed-comment data/length,
class-accessor custom element unshadowed, accessor-less
custom element expando. (One fixture correction during
gating: the first draft used document.createComment, which
does not exist on the main Document - the separately
recorded gap from the iteration tranche; the fixture uses
a parsed comment, which passes.)
GATES: defaults 2350, opt-out 2348, FRAG_INDEX=0 2350,
ParityChecks 0 - baselines 2335/2333/2335/0 plus exactly
section 153's 15.

REMEASUREMENT (live kevlar, probe harness, 30s):
- Guide: 200, 13,891B real response; the mini-guide
  consumed it - ytd-mini-guide-renderer data
  [responseContext, items, trackingParams], 4 mini-guide
  entries, 81 descendants (was: shell, data undefined, 1
  descendant).
- Feed: twoCol.data = {tabs}; ytd-rich-grid-renderer
  exists WITH its data [contents, trackingParams, targetId,
  reflowOptions, layoutSizing]; button renderers 3; census
  1,828 total / 642 app descendants (was 1,709 / 523);
  mutations 797.
- Independence confirmed from the Chrome side too: with
  the guide response forced to a synthetic 400 (CDP Fetch
  domain), Chrome stamps the feed completely (section +
  nudge present, census 1,965 / 1,052) and the mini-guide
  takes an error state [error, errorMetadata] - the feed
  is not downstream of the guide response in either
  engine. The advisor's canned-guide-replay experiment is
  superseded: the app now receives a genuine 200 through
  the corrected transport, the strongest form of it.

REMAINING DIVERGENCES (narrowed; mechanisms NOT yet
established; next steps named):
- Rich-grid contents: the grid receives its data and
  stamps its shell (6 DIV children, as Chrome) but the
  section/nudge elements are never created in NCT (Chrome
  stamps them by 2.5s; NCT stable to 30s - not timing).
  Next: trace the grid's contents consumption (which
  callback stamps section renderers).
- Player thread (advisor item 2, four states): Chrome -
  player base.js INSERTED ~1.4s, FETCHED 200, EVALUATED
  (yt.player [Application, utils]), INITIALIZED (5 player
  POSTs 200, ytd-player subtree 405 descendants). NCT -
  insertion never happens (no player script in the
  insertion log in any run; yt.player absent; ytd-player
  shells only, 1 descendant). Most of the remaining
  app-subtree gap (642 vs 1,052) is this subtree.
  Candidate, NOT established: NCT has no
  requestIdleCallback anywhere in Core while the app
  bundle references it 5 times; lazy-load scheduling is
  the first place to instrument.
- Boxed comparison: see layout-compare.md - the verdict
  did not advance because the product's stable settle
  captured the skeleton plateau in both post-fix runs (a
  capture-state limitation, identified), not because
  construction regressed.

PRIVACY: no cookie values, authorization material, or
account identifiers recorded here - field presence/shape
only (visitor id and API key as presence/length). Full
request/response bodies stay on the rig under
C:\dev\guide-probe\, never in the repo.

LEDGER - advisor note from the CSS review (recorded, no
action): Cascade.LastInlineDiagnostics is a static
last-computation surface - acceptable as diagnostics, must
not become an authoritative per-document error record;
when the diagnostics architecture develops, these records
should carry document + generation identity as part of the
computation result.

## Rich-grid contents + player insertion traces (2026-12-05, worktree C:\dev\nct-yt1 at 5942843 + uncommitted changes; NO commit - parent lands)

Scope: the two remainders from the guide/feed tranche, kevlar
logged-out empty-feed serving class. Baselines 2350/2348/
2350/0. New Checks section 154 (24 checks). Final gates:
defaults 2374, opt-out 2372, FRAG_INDEX=0 2374, ParityChecks
pass/0.

### TRACE 1 - RICH-GRID CONTENTS: SOLVED, two stacked defects

Exclusions established first: data identity with the
two-column object proven; registry complete; a manually
created section stamps perfectly; a fresh grid with the same
data reproduces the stall; Polymer controller state
identical to Chrome; visibility NOT the gate (Chrome
ablation with a never-delivering IntersectionObserver still
stamps the section and inserts the player; NCT's IO computes
correctly post-settle); the grid's stampDom config is
identical in both engines -- the contents config key is
shownItems, no render priorities, the stamper runs
synchronously when its data observer fires;
hasDataPath_.shownItems === true in both engines. The grid
does not stamp from data.contents directly: reflowContent()
computes shownItems (first-row subset synchronously, full
set via a deferred completion), and refreshGridLayout() is
the boot entry that calls it.

DEFECT 1 - the CSSStyleDeclaration method surface was
claimed by the declaration store. Platform isolation (both
engines, every element): el.style.setProperty /
getPropertyValue / removeProperty all read as "" in NCT;
native functions in Chrome. The NctStyle callback class has
only dynamic get/set/has callbacks and no static function
table: StyleGetProperty treats every name as a CSS
declaration name, so the IDL method names were claimed by
the store. The kevlar renderer stamper calls
el.style.setProperty(k, v) while stamping (the COW component
style-prop path); the throw aborted stamps mid-fragment,
leaving the live tree untouched. The sibling computed-style
class had the same catch-all (getPropertyValue alone was
already shimmed). Found via a clone-assignment probe:
re-assigning grid.data to a deep clone threw
"b.style.setProperty is not a function".
FIX (DomBindings.cs): the method surface resolves FIRST in
StyleGetProperty -- setProperty / getPropertyValue /
getPropertyPriority / removeProperty / item return
bindings-cached JS shim functions forwarding `this` to new
realm-level host functions (the
GetComputedGetPropertyValueFn pattern, stable identity);
length answers the declaration count; parentRule null; a
canonical index answers the declaration name at that index
(declines out of range). StyleSetProperty declines the
method/structural names (no bogus declarations). Host
implementations operate on the parsed declaration store:
setProperty honours the priority argument (stored as
!important), getPropertyValue strips it, getPropertyPriority
reports it, removeProperty returns the old value. The named
getter now strips a stored !important too (Chrome:
style.marginTop reads "3px"). Computed style: its remaining
method names (setProperty no-op / removeProperty /
getPropertyPriority / item) are stubs via a bindings-cached
shim; computed length deliberately not answered (no
enumerable computed list in the bridge -- recorded
remainder).

DEFECT 2 - clientWidth / clientHeight absent.
refreshGridLayout() (bundle): var x =
this.hostElement?.clientWidth; this.containerWidth =
this.adjustRichGridWidth(x, !0); if (!this.data?.contents
|| !this.containerWidth) return; -- clientWidth was
undefined in NCT (only offsetWidth/offsetHeight existed),
so containerWidth stayed falsy and refreshGridLayout
early-returned forever; contentLengthChanged gates on
containerWidth too; dataChanged() (the data observer) is
the boot entry and also calls initResizeObserver(), which
is why the grid's resizeObserver stayed null. Direct-call
proof: invoking reflowContent() manually on the settled NCT
grid stamped the entire downstream (sections 1, nudges 1,
shownItems 1, gridDesc 28) -- everything below reflow
already worked.
FIX: geometry truth stays in the engine (the CSS-tranche
placement precedent). The engine's Fragment record gains an
optional PaddingBox, populated at the principal box-fragment
site and carried through the three sites that rebuild a
fragment's BorderBox (translate, table-cell resize, flex
stretch, each adjusted by the border-box/padding-box
delta). IElementLayoutBridge gains GetClientSize /
GetClientOffset (defaults fall back to the offset answers,
exact for borderless boxes; documented: this layout
reserves no scrollbar space inside element boxes, so none
is deducted). The host bridge answers from the union of the
node's fragments' padding boxes. Bindings: clientWidth /
clientHeight / clientLeft / clientTop join the element
static values, mirroring the offset getters.

REMEASUREMENT (natural boot, kevlar, final binaries): the
grid stamps UNAIDED at ~5.2s; grid subtree {DIV 21,
YTD-RICH-SECTION-RENDERER 1, YTD-FEED-NUDGE-RENDERER 1,
YT-IMG-SHADOW 1, IMG 1, H2 1, YT-FORMATTED-STRING 2} --
IDENTICAL to Chrome's grid subtree; section subtree
identical to Chrome's. Probe-harness census 1,657 total /
751 app descendants (probe counting differs from the
product harness's 1,828 -- do not conflate). One rejection
per run remains: this.hostElement.animate is not a function
(Element.animate / WAAPI absent -- recorded, separate
surface, not this tranche).

### TRACE 2 - PLAYER INSERTION: mechanism established to the last transition; two of its three platform defects fixed; the third is a defined follow-on build

Candidates discriminated, not assumed:
(a) requestIdleCallback REFUTED -- Chrome ablation with a
never-firing rIC stub still inserts the player; every bundle
rIC reference carries a setTimeout fallback.
(b) IntersectionObserver / visibility gate REFUTED -- Chrome
ablation with a never-delivering IO still inserts the
player; NCT's IO computes correctly post-settle.
(c) The actual chain, decoded from the bundle:
ytd-player.preparePlayer() -> readyState promise -> udS()
-> Promise.all([XWZ(), fyt()]). XWZ creates a <script> for
the player JS and resolves on its load event -- WORKS in NCT
(DS2). fyt creates <link id="player-css" rel="stylesheet">
and resolves on the link's load event. Only when BOTH
resolve does preparePlayer schedule initPlayerContainer_().
Post-Trace-1 state (natural runs): the player script IS now
inserted and fetched 200, and the bundle EVALUATES
essentially to completion (yt.player.Application exists;
Application is assigned ~3KB from the bundle's end). Which
of the two Trace-1 defects gated the loader's trigger was
NOT isolated -- recorded honestly. The remaining stall:
preparePlayerJobId_ stays "0", initPlayerPromise_ /
player_ / playerContainer_ null; no youtubei/v1/player
POSTs; ytd-player 1 descendant vs Chrome 405.

DEFECT A (fixed) - href / rel IDL reflection missing for
elements. The element static-values table reflected id and
src but not href or rel, so link.rel = 'stylesheet' /
link.href = url -- the exact shape fyt uses -- landed as
expandos; the stylesheet collection reads attributes, so
the link was not a stylesheet link in the document model at
all. FIX (DomBindings.cs): href reflects on link / a / area
/ base (getter resolves against the document URL, setter
writes the attribute verbatim -- the GetSrc shape); rel
reflects on link / a / area. Fixtured in 154C (property
writes land in the attributes; the getter answers the
resolved absolute URL). NOTE: anchor href reads now resolve
absolute where they previously read the expando/attribute
shape -- Chrome-correct, gate-verified.

DEFECT B (fixed) - stylesheet-link load/error never fired.
The style collection settled every fetch silently; nothing
dispatched the event. FIX: JavaScriptCoreEngine
.NotifyLinkSettled(node, href, success);
DomBindings.NotifyLinkSettled posts to the page scheduler
and at delivery checks not-disposed, node identity against
the live document, and that the current href attribute
still equals the settled href; a delivered-set keyed
(nodeId, href) fires each pair once; dispatch rides the
existing non-bubbling DispatchScriptEvent routine (link
load does not bubble in browsers either).
BrowserPageView's CollectAuthorStylesAsync now tracks
(element, href) per link slot alongside the sheets and
settles each link as its slot is applied (child-frame
sheets deliberately not settled -- frames have no JS
realm). Fixtured in 154C: a pass-script-inserted link fires
load exactly once and its sheet applies to the cascade at
the recollection; a refused connection fires error, not
load.

THE REMAINING GAP (not built; defined follow-on) - there is
NO post-pass stylesheet collection. CollectAuthorStylesAsync
is called only from the navigation pass (initial, LoadBytes,
and the post-script recollection). The app inserts the
player script + link together at page-time ~9.5-11.3s, long
after the pass; nothing recollects styles for post-pass
insertions, so fyt's link is never fetched for the cascade
and Defect B's settle never engages for it. Final
remeasurement (kevlar, natural boot): playerScriptsInDoc 1,
yt.player.Application present, ytdPlayerDesc 1, player POSTs
0 -- unchanged at the outcome level, with the mechanism now
proven to the last transition. The follow-on is a
DS-coordinator-shaped dynamic-stylesheet path: bindings
observe connected link insertions (the script coordinator's
trigger boundary is the model), fetch through the checked
transport, hand the sheet to the view for cascade
application AT ITS DOCUMENT POSITION (author-sheet order is
cascade-significant), and settle through the built
NotifyLinkSettled (its dedup already covers recollection
overlap). Design constraints recorded so the build does not
rediscover them: a mutation-triggered full recollection was
considered and rejected (re-fetches every sheet per mutation
batch; StyleRevision churn; the fetcher has no HTTP cache);
link.sheet population is a separate recorded gap (kevlar's
gate checks element existence, not .sheet -- not on this
path).

### Checks 154 (24 checks)

154A (12): CSSStyleDeclaration surface -- method typeofs,
set/get/priority/remove/item/length round-trips, indexed
names, named-access interplay, parentRule, fresh-element
setProperty (the stamper's exact case), computed-style
method stubs + bridged read. Two fixture corrections during
gating, both the fixture's own artefacts: the computed read
first targeted a script-written property (the Checks view
does not recompute the cascade between RunScriptsAsync and
the read -- it now reads the parsed top: 1px).
154B (7): client geometry -- bordered+padded content-box
(offset 130x80, client 120x70, left/top 5), border-box
control (same padding box), borderless equality,
display:none 0, typeof number.
154C (5): href/rel reflection (2), pass-script-inserted
link load (1), refused-connection error (1), sheet applied
to the cascade at the recollection (1; read after a
Relayout, the recompute the product's publication
performs). The 404-stylesheet case is deliberately NOT
fixtured: the pass does not status-check sheet fetches (the
DS2-recorded asymmetry), so a 404 sheet currently settles as
load with garbage rules -- recorded, not weakened.

GATES (final tree): Checks defaults 2374, opt-out 2372,
FRAG_INDEX=0 2374, ParityChecks pass/0. Baselines were
2350/2348/2350/0; section 154 accounts for the delta
exactly (24). Changed files: engine DocumentLayout.cs
(PaddingBox); browser IElementLayoutBridge.cs,
BrowserPageView.cs (client bridge + link settle),
JavaScriptCoreEngine.cs (NotifyLinkSettled), DomBindings.cs
(style surface, href/rel reflection, link settle), Checks
Program.cs (section 154). NO commits by the agent -- the
parent lands (engine commit + pointer bump first).

### Ledger-only items (advisor, recorded, no action this tranche)

(1) A transport fixture is still owed: author content
headers retained THROUGH a redirect (the guide-tranche fix
applies them per hop; section 153 fixtures the direct case
only).
(2) Interface-exposure coherence is promoted from open-ended
debt to a DEFINED FUTURE CLUSTER: correct node-kind
classification, correct prototype ancestry,
per-declaring-interface brands, static-table claim removal,
Text/Comment identity, the preserved conditional-traversal
fixture -- sequenced AFTER equivalent content + the first
equivalent-state comparison. The CharacterData -> Element
prototype inversion remains a transitional correction, not
a precedent. This tranche adds two data points to that
cluster's evidence: the style wrapper's catch-all getter
claimed the CSSStyleDeclaration method surface for every
element, and the shared table's missing href/rel reflection
hid a stylesheet link from the document model -- both fixed
locally by the established patterns, neither by a general
table audit (out of scope here, per the brief).

## Post-pass dynamic stylesheets (2026-12-05, worktree C:\dev\nct-yt1 at 4635dfa + uncommitted changes; NO commit - parent lands)

The recorded follow-on to section 154: stylesheet collection
ran only inside the navigation pass, so a <link
rel=stylesheet> inserted at page time was never fetched,
applied or settled -- the kevlar player's Promise.all([script
load, stylesheet-link load]) never resolved. BUILT: the
post-pass dynamic-stylesheet path, host-owned reconcile,
Chrome-measured semantics throughout (CfT 158.0.8127.88
probes).

THE PATH. Bindings keep a parallel stylesheet-candidate
queue fed by the same synchronous document.Mutated
subscription the script coordinator uses
(DomBindings.OnDocumentMutatedForStylesheets): create / move
/ detach / release enqueue the element; attribute mutations
enqueue only for link elements and only for href / rel.
Candidates drain at the script-operation boundary
(EndScriptOperation, after the script candidates) and
forward node ids through the new bridge method
IPageNetworkBridge.ReconcileStylesheetElement(nodeId)
(default no-op on the interface; the single host
implementation revalidates everything -- a forwarded id for
a since-released node is deliberate: the host cleans up by
id). The host (BrowserPageView.ReconcileStylesheetElement)
classifies by live state: node gone, or not in the main
document (the parent-walk never reaches the DocumentNode:
disconnected subtrees, shadow trees, template content) ->
retract any applied sheet for that id and drop state.
<style>: parse its current text and apply at document
position. <link>: rel without "stylesheet" retracts only
when no fetch is in flight (the Chrome mid-flight
measurement); empty href retracts; a fetch for the same
href in flight, or that href already applied from this
element, is a no-op; otherwise StartDynamicSheetFetch runs
the checked transport (FetchCheckedForContextAsync -- the
same per-hop policy + private-network gate as scripts),
rejects non-2xx as an error completion (Chrome fires error
for a 404 stylesheet; the pass collection does NOT
status-check -- the recorded DS2 asymmetry stays with the
collection as debt; the dynamic path takes the measured
behaviour, and the collection should eventually consume the
same rule), and delivers the completion through
JsEngine.QueueTask, never on a continuation thread. Each
dynamic fetch start resets the (nodeId, href) settle dedup
(JavaScriptCoreEngine.ResetLinkLoad ->
DomBindings.ResetLinkLoad), so every fetch cycle fires its
own load / error through the landed NotifyLinkSettled while
pass recollections of the same pair still dedup.

CASCADE APPLICATION AT DOCUMENT POSITION.
PageContext.AuthorSheets stays the flat document-ordered
list the layout consumes; two parallel lists
(AuthorSheetOrigins: the owning element node id, -1 for
pass-collected; AuthorSheetTexts: the source text) are
maintained in lockstep. InsertDynamicSheet replaces in
place when the element already owns a sheet, else inserts
at the index computed from the element's current document
position among sheet-owning elements
(ComputeSheetInsertIndex) -- arrival order never decides.
Retraction removes the origin's entry. Every insert /
retract runs RefreshSheetDerived: keyframes recomputed
from the sheet texts, font faces re-seeded, StyleRevision++,
font collection restarted when faces are declared,
ContentChanged published when the context is current. The
pass collection now records origins / texts for its slots
and syncs each dynamic state's AppliedKey as it applies, so
a later recollection rebuilds the same sheets in document
order without duplicating or dropping a dynamically
applied one (the cascade-application equivalent of the
settle dedup). @import inside dynamic sheets follows the
collection exactly (the shared parser skips it with a
diagnostic) -- no difference.

LIFECYCLE (Chrome-measured, CfT probes dynstyle-chrome /
dynstyle-chrome2). Insertion of a connected stylesheet link
fetches, loads, applies. Removal after load retracts the
sheet from the cascade. Removal before the fetch completes:
Chrome STARTS the fetch at insertion (the request fires);
the completion lands inert -- no load event, no
application. (This corrects the brief's "(no fetch)"
shorthand for the insert-and-remove-in-one-task case: the
fetch starts; only the settle / apply is suppressed. The
fixture asserts exactly that: request count 1, no load, no
apply.) A link inserted disconnected does not fetch until
connected. href change: the new cycle starts immediately;
the OLD sheet stays applied during the flight; success
replaces it and load refires; failure fires error and
REMOVES the old sheet (the element is left with none). href
change mid-flight: the old completion is inert; exactly one
load, for the new href. rel away from stylesheet AFTER load
retracts immediately; rel back refetches, reapplies,
refires load. rel change MID-FLIGHT does not disturb the
cycle -- Chrome's completion revalidation checks
connectedness and href identity, never rel; the host's
completion revalidation matches (connected + current href
== fetched href; rel is not consulted). Dynamic <style>:
Chrome applies synchronously (a same-task computed read
sees it); NCT's cascade inputs update synchronously at the
drain, but computed-style reflection follows the product's
layout-snapshot model (reads reflect the last published
layout) -- the fixture reads after a host relayout, the
section 154C pattern; the difference is the product's
general computed-style model, not this path. Load delay: a
dynamic sheet inserted at DOMContentLoaded (900ms sheet)
held window load to ~912ms; one inserted 30ms after
DOMContentLoaded held it to ~953ms -- dynamic fetches
inserted before load DO delay it. Composed with the DS4
obligation model: PageContext.PendingDynamicStylesheets
(incremented at fetch start, decremented exactly once per
completion / drop path) joins the
WaitForDynamicScriptObligationsAsync loop condition at the
same single lifecycle firing point; post-load insertions
settle without re-firing load.

THE BOUNDARY DEFECT FOUND BY THIS TRANCHE (separate from
the stylesheet path; affects the script coordinator too).
Candidates -- stylesheet AND script -- drain only at
EndScriptOperation, which wrapped only REGISTERED-member
dispatches. Class-table dispatches bypassed the boundary
entirely: the shared value accessors (ElementValues: href,
rel, src, id, ...) ran through WrapStaticSet /
WrapStaticGet with no operation wrap, and class-table
functions (ElementFunctions: remove(), setAttributeNS, the
CharacterData data mutators, ...) ran through
BuildStaticFunctions with no wrapper at all. A mutation
made through such a dispatch enqueued its candidate and
waited for some later registered dispatch to drain it; as
a task's last operation before an async wait, it starved
indefinitely. Proven by standalone repro (operand-probe
ds155 mode): after link.href = h2 (a class-table setter)
the fetch never started across 2.5s of pure-JS polls; a
single subsequent wrapped operation started it immediately.
In the Checks the same starvation killed exactly one
fixture (the failing-href error settle, whose post-set
steps were pure-JS polls); other href cases passed only
because a later wrapped call drained the queue incidentally.
FIX: WrapStaticSet and WrapStaticGet now run the raw
callback inside BeginScriptOperation / EndScriptOperation
when the target has bindings, and a new WrapStaticCall does
the same for class-table functions (rooted in a new
staticCallWrappers list; BuildStaticFunctions marshals
through it). The DS1 rule "the boundary has exactly one
definition" now actually holds for every dispatch kind.
Both drains are O(1) when empty, so the wrap is cheap. The
full gate set confirms no regression in the script sections
(148-150) or the custom-element sections.

ALSO IN THE DIFF (found during diagnosis; NOT the cause of
the fixture failure -- recorded as hardening):
PageContext.TryBeginOwnerCreation now refuses
PendingTransfer when an owner is already live, matching
the state machine's documented contract ("false when a
creation is already in flight or an owner is live"). The
duplicate-owner race it guards against was hypothesised
mid-diagnosis and DISPROVEN as this failure's cause (the
cause was the boundary gap above); the guard is kept
because the contract reading stands on its own and the
no-owner replay path is unaffected.

### Checks 155 (34 checks)

DS155Fetcher (stub): pages /ds155/main|pos|player|delay; a
checked-request table with per-path delays (h2 350ms, mid
400ms, player css 250ms, delay css 900ms) and a request
log. Cases: post-pass insertion (fetch once, load, applied
11px); document position (inserted before static s2: 22px
still wins; appended after: 44px wins); insert+remove in
one task (no load, no apply, exactly one request -- the
Chrome correction); disconnected insertion (no fetch
detached; fetch + load + 14px on connect); href change
(old sheet 15px during the 350ms flight; second load, 16px;
change to a refused address: error fires, old sheet
retracted); removal after application (cascade reverts)
and mid-flight (no load); the player-shaped case (a load
handler inserts script + link together; Promise.all
resolves READY; sheet applied 23px; script executed);
dynamic <style> (joins the cascade 31px, text change 32px,
removal retracts); load delay (window load fires once,
after the DOMContentLoaded-inserted sheet's stamp;
post-load insertion loads without re-firing); rel toggle
(off retracts an idle applied sheet; on refetches --
request count 2 -- second load, 19px). One fixture
correction during gating, the fixture's own artefact:
computed reads need the host relayout that publishes a
dynamic application (the section 154C pattern); Margin155
relayouts before reading. It is NOT a product defect.

GATES (final tree): Checks defaults 2408, opt-out 2406,
FRAG_INDEX=0 2408, ParityChecks pass/0. Baselines were
2374/2372/2374/0; section 155 accounts for the delta
exactly (34). Changed files: browser IPageNetworkBridge.cs
(ReconcileStylesheetElement), JavaScriptCoreEngine.cs
(ResetLinkLoad), DomBindings.cs (stylesheet candidates +
drain, ResetLinkLoad, the class-table boundary wrap),
PageContext.cs (sheet origins / texts, dynamic-sheet
state, the pending counter, the owner-creation guard),
BrowserPageView.cs (collection origin sync, the whole host
reconcile path, the lifecycle wait widening), Checks
Program.cs (section 155 + DS155Fetcher). NO engine change.
NO commits by the agent -- the parent lands.

KEVLAR REMEASUREMENT (live youtube.com natural boot,
operand-probe prehook mode, gp-hook3 + dyn155-post readout;
attempt 2 of 5 served kevlar): THE PLAYER CHAIN COMPLETES.
The player resource pair was inserted at ~9.8s page time
(SCRIPT /s/player/.../base.js and LINK
/s/player/.../www-player.css, both recorded by the hook)
and both settled: preparePlayerJobId_ = -280 (non-zero; the
init job was scheduled), initPlayerPromise_ present,
player_ CREATED. ytd-player descendants: 407 (Chrome ~405
-- at parity). Census 2012 elements, ytd-app descendants
1102 (the section 153 baseline was 1828 / 642; the growth
is the player subtree). Network: 98 requests; the recorded
POSTs (guide, feedback, stats) all complete. The one
rejection remains the recorded Element.animate (WAAPI)
absence -- one per run, unchanged, not on this path. No
further transition blocks the player on the homepage boot.

REMAINING RECORDED GAPS on this path: link.sheet
population (unchanged); the collection's
404-settles-as-load asymmetry (the dynamic path
status-checks; the collection should consume the same rule
eventually); the rel.Contains("stylesheet") simplification
inherited from the collection (e.g. "alternate stylesheet"
is treated as a stylesheet); dynamic <style> computed
reflection follows the layout-snapshot model rather than
Chrome's same-task visibility.


STATE-QUALIFIED SETTLE + FIRST EQUIVALENT-STATE COMPARISON
(2026-12-05; comparison tooling -- full record in
tasks-lists/layout-compare.md)

THE MARKER MECHANISM, INSPECTED FIRST: --settle marker
takes a JS expression or css:<selector>, polled on both
engines (~60 ms NCT / 200 ms Chrome), exceptions count as
not-met, with a stability tail per side. Local-page
experiments on the current binary prove it end to end
(from-parse, late-via-script, never, geometry-moving).
The guide tranche's both-engines marker timeout is not
reproduced through the product path on either engine:
Chrome settles css:ytd-rich-grid-renderer on the live page
in 4,414 ms; NCT settles it when the serving constructs
(18,338 ms, NCT-only run) and times out when the capture
sits at the unconstructed skeleton (the base-build WIZ
stall signature). Recorded as a harness/state-of-its-time
result, not a mechanism defect.

THE BUILD: --settle state, in the headless tooling surface
only (App/LayoutCompare.cs, App/LaunchOptions.cs;
production browsing untouched). Stages: (1) document
loaded (Chrome load milestone; NCT readyState polled to
"complete", verified not assumed), (2) application state
(the --settle-marker predicate, required for the mode),
(3) geometry stabilised afterwards (existing per-side
stability conditions), (4) capture committed from one
generation (the existing coherent-capture path). One
timeout budget across stages; a timeout's settle record
NAMES the unmet stage (SettleInfo.stage, serialized; the
parser tolerates its absence in older dumps) and the
compare verdict's incomplete reason repeats it per side.
Fixtures through the headless flags: late predicate
(stage 2 observed at 3,035 ms), moving geometry (stage 3
waits out 4 s of motion), never-predicate (Chrome names
stage application-state).

PRODUCT FINDING (recorded, not fixed -- production
behaviour, belongs to the lifecycle programme):
SCRIPTLESS documents never complete their lifecycle in
NCT. RunScriptsAsync early-returns when a document has no
script elements, skipping the pass's single lifecycle
firing point (readyState interactive/complete,
DOMContentLoaded, load, and the DS4 obligation wait).
Discriminator: a scriptless fixture's marker is observed
at 126 ms while readyState never reaches "complete" in
30 s; adding one empty <script> settles stage 1 at 2 ms.
Chrome completes the lifecycle for scriptless documents.

FIRST EQUIVALENT-STATE COMPARISON (live youtube.com,
kevlar serving drawn on both sides, 1280x800, pinned UA,
predicate: rich-grid + rich-section present and
ytd-player descendants > 100): both sides settle, stage
complete (NCT 16,419 ms -- stage 2 at 5,673 ms; Chrome
3,178 ms). Verdict INCOMPLETE (exit 2) on 2 ambiguous
identities (id:button, id:interaction -- duplicated
component ids) with the layout category measured for
fewer than half the pairs; NOT incomparable: 86 pairs
compared (was 45 mixed-state, 1 skeleton). Client
category: 12 within tolerance, 74 beyond, 18 disjoint.
Boxed counts (kept separate from DOM census): NCT 105,
Chrome 200. GEOMETRY BACKLOG, first production: (1)
heights -- beyond-tolerance pairs dominated by dh with
dx/dw at zero (|dh| median 23.6 px), NCT systematically
taller, the text/line-metric accumulation signature;
(2) capture coverage -- onlyInChrome 112 concentrated in
button-renderer internals (32) and SVG icon internals
(path x24, g, svg), which NCT's capture does not box;
(3) identity -- the duplicated component ids above;
(4) serving variance -- onlyInNct 17 (playlist header,
permission bottom bar, skeleton-icons remnant).
Slashdot under state settle: both stage complete,
verdict mismatch (758 compared) -- the tooling is
generic.

GATES: App build exit 0; Checks 2408 / 2406 / 2408,
ParityChecks 0 -- baselines exact (App-only change;
Checks does not exercise it). Certified JSC
EB2ABB0F...DB52 verified. Changed files:
src/Nct.Browser.App/LayoutCompare.cs,
src/Nct.Browser.App/LaunchOptions.cs, both task lists.
NO engine change. NO commits by the agent -- the parent
lands.
SCRIPTLESS LIFECYCLE -- FIXED (the defect the settle
tranche recorded above). The fix removes the early return
in RunScriptsAsync: zero scripts is the empty case of the
one pass, so a scriptless document now flows through
EnsureEngine, the (vacuous) script loop and drains, the
post-script recollection, and the pass's single lifecycle
firing point -- interactive, DOMContentLoaded (document,
then window), the DS4 obligation wait, complete, window
load -- plus the history-restore completion that follows
it. No parallel mini-lifecycle was built; the firing
block remains the only SetDocumentReadyState /
DOMContentLoaded / load call site in the product.

AUDIT of the early return's other skips: both pipelines
(NavigateCoreAsync, LoadBytesAsync) collect author
styles, SVG roots, images and fonts (navigations also
frames) over the parsed document BEFORE publication and
the pass, so the post-script recollection the return
also skipped is vacuous for a document no script mutated
-- the same treatment the one-empty-script control page
has always had. What was not vacuous: the firing itself;
CompleteHistoryRestore (a traversal's popstate/hashchange
now completes for scriptless pages too); and engine
creation itself -- the readyState surface lives on the
engine, so an engineless page could only ever report
"loading". The JSC-unavailable branch still returns
before the firing, audited and left alone: with no
JavaScriptCore there is no realm and nothing
JS-observable to fire into, and the pre-script layout
guarantee already sits ahead of that branch.

EDGE SHAPES, all fixtured: the early return keyed on the
parsed element count (a ToArray snapshot materialized
before any script ran -- dynamic removal during the pass
could never shrink it), so inert-only pages
(type=text/plain), module-only pages, and
all-fetch-failing pages already took the normal path and
completed; they still do, and the inert block still
never executes. A page whose only scripts sit inside a
child frame has an empty parent list (a child document
is not among the parent's descendants; child frames
carry no JS realm -- the recorded browsing-context
limitation) and is now the fixed scriptless case.

SECTION 156 (12 checks): scriptless readyState complete
(the firing block's single-call-site property makes the
terminal state a sound witness for the whole sequence on
a page with no script to record the steps); scriptless
styled page (the pipeline-collected sheet applies, the
lifecycle completes); the section 137 recorder control
landing on the identical terminal state with the full
in-page sequence (loading, interactive, complete;
dcl-document, dcl-window, load); inert-only; module-only;
fetch-failing (diagnosed, lifecycle completes);
frame-only. One fixture correction during gating, the
fixture's own artefact: the stub fetcher first served
only FetchAsync, but subresources travel the checked
transport whose base implementation is the real network
-- the sheet was fetched from the live example.com and
404'd; the fetcher now overrides FetchCheckedAsync and
delegates to the same table (the DS155 pattern).

CONSEQUENCE, recorded plainly: section 107i's
instantiation of the WS2 late-creation regression relied
on a scriptless page reaching the settle engineless.
That premise was this defect's flip side and is gone --
with JSC available every document now ensures its engine
in the pass, so a no-owner settle is reachable only in
the JSC-unavailable configuration, which has no late
creation either. 107i is re-instantiated, not dropped:
the WS2 invariant (a settle with no owner records
PendingTransfer and obliges the transfer replay at
creation) is pinned on the PageContext state machine
directly (RecordSettleOwnership / TryBeginOwnerCreation
/ OnOwnerCreated on a bare context), and the page-level
outcomes the old shape asserted -- Claimed under the
owner, exactly-once timer, host-task wake, transfer
idempotence -- are asserted for a scriptless page whose
owner is now created in its pipeline. 107i goes from 5
to 7 checks; 107j's cycle coverage is unchanged in
assertion (its scriptless cycles now create in-pipeline;
the Evaluate only sets the timer); the stale
SettleOwnership doc comment is corrected.

LIVE RE-VERIFICATION (product binary from this tree,
state settle): the settle tranche's scriptless fixture
shape -- stage complete, "stage 1 document loaded at
3 ms" (pre-fix: never in 30 s); a real scriptless page
(example.com) -- stage complete, exit 0. The App
output's JavaScriptCore.dll verified EB2ABB0F...DB52.

GATES: Checks 2422 / 2420 / 2422, ParityChecks 0 --
baselines 2408 / 2406 / 2408 plus section 156's 12 and
107i's net +2, exact in every regime. (The first gating
run died at the old 107i in all three regimes -- the
collision above, diagnosed from its own comment; the
frag-index-0 regime of that run also hit the known
AbortSignal.timeout wall-clock flake at Program.cs:1057
on its first attempt and reached 107i on the protocol
re-run. The final run is clean on first attempts.)
Certified JSC EB2ABB0F...DB52 verified in the Checks
output. Changed files:
src/Nct.Browser.Rendering/BrowserPageView.cs,
src/Nct.Browser.Checks/Program.cs, this list. NO engine
change. NO commits by the agent -- the parent lands.
- GEOMETRY BACKLOG CLUSTER 1 (HEIGHTS) CLOSED - THE MECHANISM WAS
  REM, NOT FONT METRICS (2026-12-05, Checks section 157):
  decomposition of the first equivalent-state comparison showed
  the height error was uniform per-subtree atoms over rem-sized
  text (mini-guide entries +23.6, nudge chain +71.2, page chain
  +95.2; label span 25.6 vs Chrome 16.0), with the guide-drawer
  (-800) and ytd-app (-528.8) outliers identified as a separate
  app-shell sizing cluster. Minimal-page discrimination exonerated
  font metrics, line-height:normal, strut/baseline, margin
  collapsing and per-line/block/stack accumulation for px lengths
  (nine controlled pages, all within tolerance in both engines)
  and isolated rem: on a 10px root NCT resolved 1rem as 16px
  everywhere - the cascade's font-size context, its line-height
  baking, and essentially every layout length context carried a
  hardcoded 16 (one transform path read rem as em). YouTube's CSS
  is rem-based on a 10px root, so text rendered at 1.6x - taller
  lines, extra wraps, taller stacks, exact container widths.
  FIX (engine): the root element's computed font size is tracked
  by the cascade (the root itself resolves against the initial
  16) and threaded through font-size, line-height and all layout
  length contexts. Section 157 (14 checks) pins the
  Chrome-measured contract including the root-in-rem re-basing
  rule and the no-root-rule default. Gates 2436/2434/2436/0
  (baselines 2422/2420/2422/0 + 14). REMEASUREMENT (same 86-pair
  state-settled comparison): median |dh| beyond tolerance
  23.6 -> 8.0, dh = 0 pairs 23 -> 36, the rem signature mass
  gone - every rem-driven text box exact (label 16.0, title 29,
  subtitle 17). Residual atoms recorded in the layout-compare
  record: yt-interaction +14 (positioned-overlay sizing),
  nudge +8 / grid-chain +24, ytd-logo +43 (pre-existing),
  guide-drawer/ytd-app structural set (separate cluster).
  Recorded scope limits: shadow-scope cascade keeps the initial
  16; the browser's paint-side parallel length resolvers carry
  the same hardcoded-16 pattern (no box movement; later tranche);
  engine TS port not updated (C#-first precedent). Slashdot
  state-mode unchanged in kind (MISMATCH, its own backlog).
  Changed files (engine): CssValues.cs, Cascade.cs,
  DocumentLayout.cs; (browser): src/Nct.Browser.Checks/Program.cs,
  tasks-lists/layout-compare.md, this list. NO commits by the
  agent - the parent lands.

- GEOMETRY RESIDUALS (2026-12-06): the post-rem atoms and the
  app-shell cluster, all mechanism-proven on minimal pages
  before fixing. (1) hidden had no IDL reflection: Polymer
  sets the property, kevlar hides [hidden] with an author
  !important rule, the assignment landed as an expando and the
  elements took layout space - the mini-guide entry +14, the
  rich grid +24, the feed nudge +8 were ONE atom. Fixed with
  the reflection (DomBindings) plus the UA [hidden] rule the
  engine also lacked (Cascade). (2) The app-shell cluster was
  the initial containing block sized by the root's content
  height plus percentage heights resolving against a null
  base: the fixed drawer measured 240 against Chrome's 1040,
  ytd-app's min-height:100% never resolved. Fixed by making
  the ICB the viewport and threading a definite containing-
  block height through block/flex/grid layout (indefinite
  parents still leave child percentages auto). (3) ytd-logo
  +43 was box generation's blockification treating the
  inline-flex KIND as block-level: an inline wrapping an
  inline-flex became a block container. Fixed on the outer
  display type; inline-level atomics now join runs. (4) A
  stretched column-flex container's main size was re-derived
  from its absent height property and cross stretch was a
  fragment-only resize: #guide-inner-content measured 0
  against 744. Fixed (definite-height fallback + stretch
  relayout). (5) Empty-valued custom properties now survive
  declaration parsing (the section 152 deviation, fixture-
  proven in the var() context). Section 158 (28 checks).
  Gates 2464/2462/2464/0 (baselines 2436/2434/2436/0 + 28).
  REMEASUREMENT (state-settled, 109 pairs): median |dh|
  8.0 -> 0, median |dy| 14.0 -> 0, dh = 0 pairs 36 -> 79;
  ytd-app, the drawer (1040), the mini-guide (744), the
  rich-grid chain, the nudge and ytd-logo's height are all
  exact. Two residuals remain, both app-state rather than
  layout: the page-manager dy -56 (computed values identical;
  seven faithful replicas pass; diagnosed to boundary) and
  the mini-guide entries at -30 (their guide icons carry the
  hidden attribute in NCT's constructed DOM and hide; in
  Chrome the attribute is absent - surfaced by the
  reflection fix, mechanism not isolated). Recorded side
  findings: the line-box strut extent sub-residual (the
  masthead +3 family), file: subresource loading in the
  headless path, fixed static-position x, the camelCase
  style setter. Changed files (engine): Cascade.cs,
  BoxGeneration.cs, DocumentLayout.cs; (browser):
  DomBindings.cs, Checks Program.cs (section 158), both
  task lists. NO commits by the agent - the parent lands.

- COMPARISON COMPLETENESS (2026-12-06): the three reasons the
  equivalent-state kevlar comparison still returned INCOMPLETE
  or rode the client category - all three diagnosed to
  mechanism; two fixed in the comparison tooling, the third
  recorded as an engine design boundary. (1) IDENTITY: the
  comparator paired duplicated identities (YouTube reuses
  id:button x5, id:interaction x3 across component instances)
  strictly by document-order index, so when one capture's
  construction contained an extra instance the other lacked,
  every later occurrence shifted and the tag/parent
  verification refused the shifted candidates - two ambiguous
  entries poisoned the 86-pair verdict. Fixed in
  LayoutCompare.cs: occurrences sharing tag AND parent identity
  pair in document order within that subgroup first; leftovers
  pair in document order under the same verification and only
  genuinely unverifiable leftovers stay ambiguous (a planted
  one survives in the offline fixture: compared 15 -> 17,
  ambiguous 3 -> 1). (2) LAYOUT-CATEGORY COVERAGE: NCT's
  capture always emitted layoutRect; ALL unmeasured pairs were
  Chrome-capture omissions (91 of 91 in the fresh pre-fix draw)
  - the offsetParent-chain reconstruction dropped every element
  inside a fixed-position subtree (masthead 30, mini-guide 29,
  drawer 8 of the 86-pair run's 68) plus fragmented inlines and
  SVG elements unconditionally. Fixed in LayoutCapture.js: a
  chain terminating at a fixed element is complete (offsets
  are relative to the initial containing block; document
  origin = scroll position), and fragmented inlines / SVG
  elements take their client-rect union only when the whole
  ancestor chain is transform-free. Fixture-proven exact
  (fx-fixed: 5/11 -> 11/11 layout-measured, every reconstructed
  box delta 0, including the transformed drawer's untransformed
  box). (3) CAPTURE COVERAGE: neither capture drops boxes -
  the engine's box generation never creates them. <svg> is a
  replaced leaf whose subtree is not walked (BoxGeneration.cs
  251-296, 351) and <button> is a control-contract replaced
  leaf whose content makes no child boxes (311-323, 351):
  the svg family (44) and button descendants (27) of the
  onlyInChrome inventory are generation-side by design, their
  own future tranches. The <svg> root itself boxes correctly
  in NCT (static and JS-stamped fixtures), but on kevlar the
  per-instance icon svgs are absent from NCT's CONSTRUCTED DOM
  entirely (a --dom dump: 29 svg nodes, all iron-iconset-svg
  definitions or zero-size sprites; zero under yt-icon/button/
  masthead, wrappers present) - the icon-stamping step does
  not land; a construction-parity gap recorded for that
  programme. REMEASUREMENT (state settle, predicate verbatim,
  109 pairs, same composition as the pre-fix draw): verdict
  mismatch with no completeness reasons, primary category now
  LAYOUT; layout category 18/109 -> 109/109 measured, within
  tolerance 1 -> 43, median edge error 56 -> 17.25, median
  |dh| 0, median |dy| 0, 82 height-exact; client category
  byte-identical (only the layout category moved); ambiguous
  0; onlyInChrome 92 (families per (3)). Slashdot state mode:
  800 pairs, layout 800/800 (sd3: 746 of 785, 39 unmeasured),
  mismatch on geometry as before. Gates 2464/2462/2464/0,
  unchanged (App tooling only; fixtures through the product
  flags per the settle-tranche precedent). Changed files
  (browser): src/Nct.Browser.App/LayoutCompare.cs,
  src/Nct.Browser.App/LayoutCapture.js, both task lists.
  NO commits by the agent - the parent lands.

## Construction-state residuals - ALL THREE CLOSED (2026-12-06)

Full record in tasks-lists/layout-compare.md (same heading);
this is the capability summary. Sections 159-161 added;
gates 2489/2487/2489/0 (baselines 2464/2462/2464/0).

(1) Icon stamping: the earlier record (per-instance icon
svgs absent from NCT's constructed DOM) is SUPERSEDED for
the settled state - live census shows stamping at parity
(14 of 16 yt-icons stamped; the 2 unstamped are unstamped in
Chrome too); the dump behind the record was a thinner
construction state. The capture-side absence was real and
was a platform defect: CSS-wide keywords (inherit / initial
/ unset / revert) were never resolved by the cascade, so
the stamped svg's display:inherit reached box generation
unresolved and the svg got no box. FIXED in the engine
cascade at computed-value time (post-substitution), with
the shorthand and custom-property cases; revert takes the
unset path (recorded approximation). The stamped svgs now
capture and pair at dy 0 dh 0. Svg internals (path/g)
remain the recorded replaced-leaf boundary.
(2) Mini-guide icon hidden: document.all did not exist.
Resin's sanitizer guard (`value !== document.all`) then
took its sanitize branch for genuinely-undefined binding
values and substituted its innocuous string into the
icons' boolean hidden property. FIXED: document.all as a
live HTMLAllCollection (browser, DomBindings.cs). NOT the
[[IsHTMLDDA]] undetectable object - that needs a native
MasqueradesAsUndefined factory beside the realm factory in
the module-shim patch (recorded native follow-up; kevlar
insensitive - its three document.all uses are all the ===
idiom). Trusted Types remains entirely absent.
(3) Page-manager dy -56: bisected on a frozen replay of
the real tree to the fixed, inline-block mini-guide: box
generation wraps it in an anonymous block, and the layout
margin-chain scan terminated at the wrapper, losing the
page-manager's collapsed margin-top entirely. FIXED in the
engine (DocumentLayout ChainMargin looks through anonymous
boxes holding nothing in flow; in-flow inline content
still ends the chain). Live: page-manager, #content and
ytd-browse all dy 0; mini-guide entries dy 0 dh 0.
Remeasurement (kevlar-csr4, settled both sides; three
base-serving draws timed out first - the standing lottery):
101 pairs, within tolerance 73 (was 43 of 109 at the
comparison-completeness baseline), median edge error 0,
height-exact 95/102, ambiguous 0. Slashdot: 779/779
measured, top exact, standing line-metrics drift below -
no regression in kind. Changed files: (browser)
DomBindings.cs, Checks Program.cs (159-161); (engine)
Cascade.cs, DocumentLayout.cs; both task lists. NO commits
by the agent - the parent lands.

---

## Box generation for SVG descendants + button internals (2026-12-06)

The comparison-completeness tranche's Part 3 residue is
built: the two replaced-leaf subtrees now generate boxes.

SVG descendants (engine + browser): <svg> is no longer a
leaf when the host supplies geometry. The engine walks the
subtree (pruning the paint-layer set - defs, title, desc,
metadata, style, script, clipPath, mask, pattern, marker,
symbol, filter - and display:none), takes leaf bounds from
an ISvgGeometryProvider implemented by the browser host
over the paint slice's existing SvgGeometry (tight Skia
fill bounds, use resolution, transforms - reused, not
duplicated; only the transform-attribute parser is new,
engine-side), and lays the subtree out in a dedicated SVG
pass: viewBox mapping, transform attributes composed,
containers union their children, nested svg honoured
(x/y + viewBox when both size attributes are present;
the 100%-default case is a recorded approximation).
Fragments are hit-test-transparent and parents-first, so
getBoundingClientRect / the geometry bridge now answer for
path, g, rect, circle, ellipse, line, polyline, polygon
and use. The provider's bounds variant does not suppress
for visibility (Chrome boxes visibility:hidden SVG
elements); display:none still suppresses. Measured and
recorded, NOT built: SVG <text> boxes (Chrome boxes them;
kevlar does not exercise them). docs/GEOMETRY-CONTRACT.md's
Class 2 decision (SVG internals are paint-layer geometry,
no fragments, permanently) is SUPERSEDED for capture and
comparison by this tranche; painting is unchanged.

Button internals (engine): ControlKind.Button walks its
content as ordinary flow inside the button's content box
(other controls stay leaves). Content-derived intrinsic
widths, FitContent sizing, height growth to content,
vertical centring of the block-flow stack under definite
heights (incl. flex stretch), no margin collapse-through
for any control; the UA sheet's button rule gains
text-align: center (Chrome's UA behaviour). The browser
host stops painting a label for <button> elements (layout
paints the content; <input> buttons keep the host label).
A design reversal is part of the record: the walk was
first gated to element content to preserve the metrics
contract for text-only buttons; a Chrome fixture (wrapping
label growing the button to 51px against the gated metrics
height of 21) refuted the compromise, so the walk is full
and two ParityChecks assertions moved to the new contract
(content-sized stub button; the label fragment exists).
Childless buttons keep the host metrics contract. The new
content fragments exposed a latent interaction defect -
clicks resolved the control by the hit text node's own id
and never activated - fixed by ancestry resolution (the
Checks gate's reset-button check was the finder).

Supporting mechanism fixes (each probe-diagnosed, all
general, none SVG/button-specific in effect): a 0.01px
tolerance at the three inline fit tests (an exact
content-width tie eroded ~1 ulp by the border-box
round-trip and wrapped the last fragment; mirrors Chrome's
1/64px LayoutUnit quantization); flex line cross sizing
floored at min-height (align-items:stretch never stretched
auto-height items - proven on a plain div); single-node
inline flex runs relaid out on stretch (multi-node runs
keep the fragment-resize fallback).

Verification: Chrome fixtures fx-svg 54/54 within
tolerance with every edge exact, fx-button 46/46,
fx-flexprobe 5/5; Checks section 162 (17 checks);
gates 2506/2504/2506, ParityChecks 0 (baselines
2489/2487/2489/0 + 17). Kevlar remeasurement: the session's
boot lottery was severe - five of six interleaved 60s
attempts timed out on the NCT settle including all three
pristine-419c3dc attempts, and a fixed-bytes replay shows
both builds reaching identical states, so the stall is
environmental, not this tranche. The one settled draw:
146 pairs, within 102, median edge error 0, height-exact
137/146, onlyInChrome 44 (csr4 baseline 99), onlyInNct 25
(baseline 5). SVG in kind: 18 svg-family pairs pair (paths
new), path/g onlyIn counts near-symmetric (19/2 Chrome,
18/2 NCT) - the boxes exist on both sides; the residue is
pairing/set-membership for shadow-stamped icon subtrees,
which belongs to the comparison line. Button internals
pair (5 buttons, 3 within; div/span onlyInChrome 7/2,
was 12/8). Open: arc-bearing icon path bounds vs Skia
TightBounds (unfixtured); SVG <text>; nested-svg 100%
approximation. Slashdot: 787 pairs settled both sides,
standing drift, no regression in kind. Changed files:
(engine) BoxGeneration.cs, DocumentLayout.cs, Cascade.cs,
InlineFormatting.cs, DynamicScaffolds.cs, LineBuilder.cs,
ParityChecks/Program.cs; (browser) SvgGeometry.cs,
BrowserPageView.cs, Checks Program.cs (section 162);
both task lists. NO commits by the agent - the parent
lands.

## Interface-exposure coherence -- AUDIT phase (2026-12-06, worktree nct-yt1 at ab138c0; audit only, NO migration built, NO commits -- parent lands)

The advisor-defined cluster (correct node-kind wrapper classification; correct prototype ancestry; per-declaring-interface receiver brands; static-table claim removal preserving expando behaviour; Text/Comment interface identity; the preserved Polymer conditional-traversal fixture), taken now that its preconditions are met (equivalent content + the first equivalent-state comparison). The advisor channel is unavailable, so this phase produces the evidence and a recorded design proposal for review; it does not execute the migration.

### Method

One measurement page and one expectations page, each run in BOTH engines: NCT through the BrowserPageView harness (certified JavaScriptCore.dll, SHA-256 EB2ABB0F...DB52) and Chrome for Testing 158.0.8127.88 over CDP, same page state, same UA family. Probe pages landed in the repo at `tools/interface-exposure-probe.html` (measurement: prototype parents, per-prototype own members, per-kind instance chains / instanceof / member presence, call behaviour, idioms) and `tools/interface-exposure-expectations.html` (35 Chrome-correct expectations). Checks section 163 (21 checks) pins the behaviour that is correct today. Source inventory read directly from `src/Nct.Browser.Core/JavaScript/DomBindings.cs` at ab138c0 and verified against the measurements.

### Headline

The behavioural idioms the programme depends on match Chrome exactly; the interface FORM diverges comprehensively.

- Polymer conditional traversal over mixed node kinds (elements, text, comments; body and template content): identical outcome in both engines (the walk completes; exactly the attribute-bearing elements are reported).
- The kevlar renderer-data expando idiom (`el.data = obj` read back by identity): matches.
- The resin / document.all guard takes the same branch in both engines (section 159's fix holding).
- The section-154 style method surface and the CharacterData service on text/comment (`data`/`length`/`substringData`/`splitText`): match.
- Of the 35 Chrome-correct interface-form expectations (validated 35/35 in Chrome for Testing), **NCT passes 0**: every probed identity, prototype-placement and brand expectation fails today. The divergence is in form -- who claims a member, where it lives, what brand guards it, what a node's chain and instanceof say it is -- not in the outcomes the current tranches were gated on. That is precisely the debt the advisor named.

### A. Inventory -- the binding layer as it stands (source + measurement)

**Wrapper classes (the classification layer).** Four class shapes wrap every node: `NctElement` (the shared element class), `HTMLScriptElement` (dedicated, DS1), `NctCharacterData` (dedicated, guide-400/home-feed), `NctShadowRoot` (dedicated), plus `NctDocument` / `NctDetachedDocument` for documents and `NctAttr` for attributes. `WrapElement` chooses: script elements (non-SVG) take the script class; Text/Comment kinds take the character-data class; **everything else -- elements, DocumentFragment nodes, template contents, DocumentType-shaped nodes -- takes the shared `NctElement`**. Fragment and shadow-root nodes are Element-kind in the facade (`BrowserDocument` has no fragment node kind) with side flags (`fragmentIds`, the shadow map) carrying their real classification. Attr wrappers take `NctAttr`, whose class is never spliced to any interface prototype and has no parent class.

**The shared static tables (the claim layer).** `ElementValues()` (47 accessor names) and `ElementFunctions()` (38 function names) are installed identically on `NctElement` and `NctCharacterData`; the script class takes the same tables minus `src`. A class-table name is consulted as the wrapper's own property slot, ahead of its prototype chain, and a table setter's answer ends the [[Set]] (the A3.3 shadowing rule, probe-measured in that tranche). By declaring interface (Web IDL), the 47 accessors are: Node 5 (namespaceURI, nodeType, nodeName, nodeValue, ownerDocument), Element 7 (tagName, prefix, localName, id, classList, shadowRoot, assignedSlot), HTMLElement 4 (dataset, lang, hidden, style), geometry 6 (offsetWidth/Height, clientWidth/Height/Left/Top), and 25 names declared by specific element interfaces (iframe contentDocument/contentWindow; src/href/rel reflections; label control/labels; value/checked/selection*/validity/validationMessage/selectedIndex; the meter gauge family; details/dialog open/returnValue; template content; slot name). The 38 functions are: Element/ParentNode/ChildNode 16 (the getAttributeNS/getAttributeNode families, remove, getElementsByTagName/ClassName, getBoundingClientRect, getClientRects, attachShadow, getAnimations, insertAdjacentHTML), CharacterData 5 (substringData, appendData, insertData, deleteData, replaceData), Text 1 (splitText), canvas 2 (getContext, toDataURL), slot 2 (assignedNodes, assignedElements), SVG 1 (getBBox), HTMLElement 1 (click), and 10 form-family names (checkValidity, reportValidity, setCustomValidity, requestSubmit, submit, show, showModal, close, setSelectionRange, select). The callbacks kind-gate individually: many accessors return undefined on wrong kinds (so `div.value` reads absent, as in Chrome), some return neutral values (tagName reads "" on a text node, clientWidth reads 0), and the functions are present on every kind, kind-gating to silent answers (below).

**The registered members (the migrated layer, A3.3 + DS1 + the CharacterData fix).** Real own descriptors on authoritative interface prototypes, dispatched through brand adapters over the wrapper's private data (never the prototype chain -- a forged `Object.create(Node.prototype)` receiver resolves to no target and throws): Node prototype -- 9 accessors + 6 methods, brand Node; Element prototype -- 9 traversal accessors + 13 methods, brand **Node**, plus `matches` under brand ElementStrict; Document prototype -- 5 + 9 + currentScript, brand Document; DocumentFragment prototype -- 4 + 5, brand Fragment; HTMLElement prototype -- duplicate saves of 4 accessors + 3 methods, brand Node; HTMLTemplateElement -- innerHTML; HTMLScriptElement -- 11 accessors, brand ScriptElement; CharacterData prototype -- data/length, brand CharacterData. Six brands exist (Node, Document, Fragment, ElementStrict, ScriptElement, CharacterData); exactly one member in the whole surface (matches) carries a kind-strict brand.

**Prototype ancestry (measured).** Interface prototypes: Node->EventTarget, Element->Node, HTMLElement->Element, Document->Node, DocumentType->Node, DocumentFragment->Node, ShadowRoot->DocumentFragment, HTML*->HTMLElement -- all per spec. Three deviations: **CharacterData.prototype's parent is Element.prototype, not Node.prototype** (the recorded inversion -- it is how character-data wrappers reach the Element registrations through their chain); **Text.prototype and Comment.prototype parent to Node.prototype, not CharacterData.prototype** (spec), and no wrapper's chain passes through them at all (text/comment wrappers splice onto CharacterData.prototype via the dedicated class). Instance chains contain the wrapper class's own prototype, never the per-kind interface prototype: `Object.getPrototypeOf(text) === Text.prototype`, `=== HTMLDivElement.prototype` for a div, `=== DocumentFragment.prototype`, `=== ShadowRoot.prototype`, `=== Comment.prototype` are **all false** (all true in Chrome); instanceof is `Symbol.hasInstance`-mediated throughout, which is why the results still read correctly for the main kinds. **The Attr interface does not exist**: no `window.Attr` global, no Attr.prototype, attr wrappers chain to Object.prototype only. Detached documents are an un-migrated island by A3.3's recorded design (their class is not spliced; their table is small; they are the only documents with createComment).

**Measured presence (typeof !== 'undefined', per node kind).** Names present in NCT but absent in Chrome: on a div, 25 (the CharacterData/Text methods, canvas pair, slot pair, getBBox, the form family, label control/labels); on a text node, 72; on a comment, 73; on a fragment, 74 (in each case essentially the whole Element surface, functions plus neutral-value accessors). Names present in Chrome but absent everywhere in NCT (absences, a different ledger column): the Node utility members before/after/replaceWith, getRootNode, hasChildNodes, isEqualNode, normalize, compareDocumentPosition -- and on Node.prototype itself, own accessors for nodeName/nodeType/nodeValue/ownerDocument/baseURI and the DOCUMENT_POSITION_* constants (the instance constants exist; the prototype homes do not).

**Prototype placement (measured own-property sets).** CharacterData.prototype's own members in NCT are exactly {constructor, data, length} -- the five CharacterData methods live in the class table, so `CharacterData.prototype.substringData` is undefined. Element.prototype lacks every table-served member (getAttributeNS family, getBoundingClientRect, attachShadow, classList, id, tagName, ...): `Element.prototype.getAttributeNS` is undefined while `div.getAttributeNS` works. Document.prototype lacks the creation members (table-served on the document instance). Node.prototype lacks the own accessors listed above. HTMLElement.prototype carries the A3.3 duplicate saves (children, className, contains, innerHTML, parentElement) and, with Element.prototype, the only NCT-only own members found: focus/blur sit on Element.prototype as well as HTMLElement.prototype (Chrome: HTMLElement only).

**Brand behaviour (measured calls).** `Element.prototype.matches.call(comment)` and `.call({})` throw TypeError in both engines. Forged receivers (`Object.create(Node.prototype)` into appendChild, `Object.create(Element.prototype)` into getAttribute) throw TypeError in both engines. But `Element.prototype.getAttribute.call(textNode)` returns null in NCT (Chrome: TypeError) and `Element.prototype.hasAttributes.call(comment)` returns false (Chrome: TypeError) -- the Node brand accepts every genuine node wrapper for the whole Element group. Direct access is the same dispatch: `comment.hasAttributes()` returns false and `comment.getAttribute('id')` returns null in NCT; in Chrome both members are absent on a comment (a direct call throws "not a function"). Wrong-kind table calls answer silently: `div.substringData(0,1)` returns "", `div.splitText(0)` returns null, `div.getContext('2d')` returns undefined, `div.getBBox()` returns a zero rect object, `text.click()` is callable.

**instanceof (measured).** The main kinds match Chrome (div/text/comment/detached-text matrices identical). The divergences: a fragment and a template content answer **true** to instanceof Element, HTMLElement and HTMLUnknownElement (Chrome: all false); a shadow root answers true to Element/HTMLElement/HTMLUnknownElement and **false** to DocumentFragment (Chrome: false, false, false, true); and `x instanceof Attr` **throws ReferenceError for every x** because the Attr global does not exist.

**Adjacent measurements (recorded here, owned elsewhere).** `typeof document.all` is 'object' in NCT, 'undefined' in Chrome (the [[IsHTMLDDA]] residual from section 159 -- needs the native undetectable factory). `Node.prototype.appendChild` onto a text node throws a generic Error in NCT, a HierarchyRequestError DOMException in Chrome (error-name fidelity in the mutation path). `document.createComment` is absent on the main document (detached documents only). `document.doctype` is always null (the HTML import omits doctype nodes).

### B. Divergence classification

**(i) Load-bearing today -- programme evidence depends on the current shape (4).**
1. The Element surface's service on CharacterData wrappers under the Node brand (direct access and .call alike). Polymer's template walk calls hasAttributes()/getAttribute() on comment nodes; the A3.3 strict-brand attempt rejected them and ytd-app's upgrade failed -- Checks did not catch it, the kevlar remeasurement did (the cluster's calibration regression). Section 163 now pins the traversal's outcome.
2. The CharacterData->Element prototype inversion: it is the mechanism that delivers item 1 through the chain today.
3. hasInstance-mediated instanceof: every instanceof answer in the realm rides it, because wrapper chains cannot carry the interface prototypes (setting a prototype on a class object drops the class's static table -- measured 2026-12-02).
4. The HTMLElement duplicate registered saves: the polyfill extracts and saves members from HTMLElement.prototype (the A3.3 inventory's Table 2 rationale).

**(ii) Benign (the bulk of the 85 table claims).** Kind-gated accessors that read undefined on wrong kinds (the 25 specific-interface accessors, on kinds that cannot use them, behave as absent); neutral-value accessors whose truthiness agrees with Chrome's absence (tagName "" / clientWidth 0 / dataset and style objects on text nodes -- `typeof` detection reads differently, recorded, no programme evidence of harm); the Text/Comment prototype parents (observable only through Object.getPrototypeOf(Text.prototype) -- no wrapper chain passes there); focus/blur's extra own home on Element.prototype; the detached-document island (recorded A3.3 scope).

**(iii) Live hazards -- demonstrated by the probe (5).**
- H1. CharacterData/Text methods claimed on elements, with silent plausible answers: `div.substringData(0,1) === ""`, `div.splitText(0) === null`. Duck-typing and feature checks take the CharacterData branch on any element and receive a wrong answer instead of an absence. (6 names.)
- H2. `x instanceof Attr` throws ReferenceError for every x (no Attr global exists). Any bundle that names Attr in an instanceof test or a patch table breaks when the expression evaluates.
- H3. Fragment / shadow-root misclassification: instanceof Element/HTMLElement/HTMLUnknownElement true for fragments and shadow roots; instanceof DocumentFragment false for shadow roots. Kind-discrimination code (serializers, tree walkers, `node instanceof Element` gates, fragment handling) takes wrong branches on the two non-element container kinds -- the facade's Element-kind representation showing through the hasInstance arms.
- H4. Prototype patching does not govern table claims: assigning `Element.prototype.getAttributeNS` does not change `div.getAttributeNS` (the class table is consulted ahead of the chain), and `CharacterData.prototype.substringData` is undefined, so the standard polyfill move -- patch the prototype -- silently fails for all 85 table-claimed names. For migrated members the patch DOES govern (section 163 pins that half); the asymmetry is the hazard.
- H5. The .call face of load-bearing item 1: `Element.prototype.getAttribute.call(textNode)` answering null instead of throwing removes the try/catch kind test as a discrimination tool. Recorded as both load-bearing (the direct service) and hazardous (the .call acceptance); the migration must separate them if it can, or keep both knowingly.

### C. The Chrome contract (the migration's target, measured on Chrome for Testing 158)

Prototype parents: CharacterData->Node, Text->CharacterData, Comment->CharacterData, and per-kind instance chains that pass through the kind's own interface prototype (getPrototypeOf(text) === Text.prototype, etc.). Own-member placement: every member an own property of its declaring interface's prototype (CharacterData.prototype carries the five data methods; Text.prototype carries splitText/wholeText/assignedSlot; Element.prototype carries the NS/attribute-node/geometry members; Document.prototype carries the creation members; Node.prototype carries nodeName/nodeType/nodeValue/ownerDocument/baseURI accessors, the DOCUMENT_POSITION_* constants and the utility methods). Brands: a member's brand is its declaring interface -- Element members reject CharacterData receivers with TypeError, CharacterData members are absent from elements (not present-and-silent), and absence (not a rejecting function) is what non-member kinds see, which is why guarded idioms like Polymer's take the skip branch. Attr is a Node: attr instanceof Attr/Node/EventTarget all true, its chain Attr->Node->EventTarget.

### D. Preserved fixtures -- Checks section 163 (21 checks)

Pins, all passing today and required to keep passing through the migration: the Polymer conditional traversal over body and over template content (outcome-identical to Chrome); the kevlar expando idiom plus per-instance expando isolation; CharacterData service on its own kinds (data/length, substringData, splitText); the section-154 style method surface and style-wrapper identity; the brand rejections that already match Chrome (matches on comment/forged receivers throws; forged Node/Element prototype receivers throw); the instanceof matrix's correct arms; the migrated members' prototype homes and patch-governance for migrated members; the attribute service round-trip on elements. The 35 Chrome-correct expectations NCT fails are deliberately NOT in the gate -- they live in `tools/interface-exposure-expectations.html`; measured today: Chrome 35/35, NCT 0/35. Gates with section 163 (explicit worktree paths, build and run separate, certified JSC): **Checks 2527 / 2525 / 2527** across production defaults, the three-opt-out regime and NCT_FRAG_INDEX=0, **ParityChecks exit 0** -- baselines 2506/2504/2506/0 plus section 163's 21, first-attempt clean in every regime (the known AbortSignal.timeout flake did not fire). One fixture correction during gating, the fixture's own arithmetic error: `'page'.substringData(1, 3)` is `'age'`, not `'ag'`, in both engines -- the product behaviour was correct and the expectation was fixed.

### E. Design proposal (recorded for advisor review -- NOT built)

**Direction.** Complete the A3.3 migration rather than invent a new mechanism: every member gets (a) its home on its declaring interface's prototype as a real descriptor, (b) a brand for its declaring interface, (c) removal from the class tables in the same change (a table name shadows the chain). New brands as needed: Element generalized from ElementStrict (Element-kind, non-fragment, non-shadow -- today's ElementStrict semantics), Text for splitText, an HTMLElement brand for the HTML base group; CharacterData/ScriptElement/Document/Fragment brands already exist in the right shape.

**The Polymer constraint, stated precisely.** What kevlar needs is that the conditional traversal does not throw and produces Chrome's outcome. Two conforming shapes exist: Chrome's own (members absent on CharacterData; the guard skips) and today's (present-and-serving). The A3.3 incident was the third shape -- present-but-rejecting. The migration targets Chrome's shape for the Element surface on CharacterData wrappers, with the section-163 traversal fixture AND a kevlar remeasurement as hard gates at every step: both historical regressions in this surface (the A3.3 strict brand; the section-141 expando swallow) escaped Checks and were caught by page-level measurement, so page-level measurement is a gate, not a spot check.

**Wrapper classification and ancestry, in one move.** Per-kind wrapper classes spliced onto their interface prototypes (element and character-data classes exist; add fragment and attr), so the instance chain gains the per-kind prototype position the class prototype occupies anonymously today; CharacterData.prototype re-parented to Node.prototype and the character-data class splice retargeted in the same change (the inversion leaves when its reason -- item (i)1 -- is served by the new shape); Text/Comment prototypes re-parented to CharacterData.prototype. Attr: create the interface (`MakeInterface("Attr", nodePrototype)`), splice NctAttr onto Attr.prototype, add the hasInstance arm.

**The facade prerequisite, sequenced last.** Fragments and shadow roots are Element-kind nodes with side flags; WrapElement and InterfaceHasInstance both key off that. The migration needs one classification function (bindings-level, over node + fragmentIds + shadow map + template contents) used by both, so fragments stop answering as elements -- or, if the evidence demands it, a facade node-kind distinction in BrowserDocument. This is the riskiest step (engine-side node model, many consumers of fragmentIds/HostOf) and goes last among the structural steps, behind a census of those consumers.

**Sequencing.** S1: the 38 table functions, one declaring interface per landing (CharacterData/Text first -- smallest, and H1 is the sharpest hazard; then canvas/slot/SVG/form families to their HTML* prototypes where those prototypes exist as shells today; the Element family last, behind the Polymer gates). S2: the 47 table accessors likewise (reflections become registered accessors on their declaring prototypes). S3: ancestry (inversion out; Text/Comment re-parenting; per-kind classes for fragment/attr; the Attr interface). S4: facade classification for fragments/shadow roots + the instanceof arms. S5 (rides any step): Node-prototype completeness -- the own accessors and constants and the absent utility members, which are absences, not claims. Each step: Checks (with section 163 green throughout), ParityChecks, a kevlar remeasurement, and a re-run of the expectations page (the 0/35 count is the migration's progress meter; it should fall monotonically and reach 35/35 only when the form actually matches).

**Constraints (the advisor's standing invariants, binding on every step).** Finalize only at chain roots; every wrapper allocation through the single centralized JSObjectMake registration path (MakeWrapper); every spliced class prototype rooted (RootSplicedClassPrototype / JSValueProtect) with an explicit lifetime owner; the registry represents currently-owned resources only. Plus the A3.3 descriptor discipline (real own descriptors, Web IDL attributes, migrated names leave the tables in the same change) and the WrapStaticGet/Set custom-prototype decline guard, whose section-140 fixture must keep passing as table names leave (fewer table names = fewer decline decisions, a behaviour change in itself).

**Risks.** The two calibration regressions were both silent in Checks and loud on the real page -- hence the remeasurement gates. ShadyDOM's patch tables patch prototypes by name: each step changes what its saves find (the step-0 census method should be re-run per affected interface). Custom elements: a customized element's own prototype members already decline table claims; as claims move to prototypes, the decline surface changes shape -- section 138/140 fixtures are the guard. The document.all [[IsHTMLDDA]] residual and the error-name fidelity item are explicitly NOT in this cluster's scope; they are recorded above as adjacent.

### F. Relation to capability-map.md (the advisor's by-product framing)

This audit is the broad platform inventory the advisor suggested capability-map.md be produced as a by-product of, and the raw material for the map now exists in mechanical form: the divergence table (85 table-claimed names classified by declaring interface and hazard class, plus the registered layer's brand map), the Chrome contract tables (prototype parents and own-member placement for the eleven core interfaces, and the brand-rejection matrix), the 35-expectation probe as a pass/fail surface census, and section 163's preserved-behaviour fixtures. A capability map over this surface can be generated from those tables (per interface: members present / absent / misplaced / misbranded, with verification stated separately) rather than re-measured. Per the advisor's recommendation the map itself is produced when the user decides, as a by-product of the migration work -- this audit deliberately does not create it.

## DS follow-ups A + B + C-scoped (2026-12-06, worktree C:\dev\nct-yt1 at fc807b5 + uncommitted changes; NO commit - parent lands)

The advisor's three recorded post-closure follow-ups to the dynamic-scripts programme (sections 146-150), taken as one tranche. Fixtures: new Checks section 164 (24 checks: 164A 8, 164B 4, 164C 7, 164D 5), plus one section-150 expectation updated for (A). Chrome contract for (A) and (B) measured on Chrome for Testing 158.0.8127.88 via CDP against a dual-origin fixture server (cookies are host-scoped, origins are port-scoped); NCT behaviour measured on the wire (164A: real PageFetcher + real servers) and through the checked fetch entries (164B-164D stubs).

### (A) CORS anonymous credentials mapping -- DIVERGENCE FOUND AND FIXED

Chrome contract (wire-measured): a classic script with crossorigin=anonymous SENDS the page origin's cookies on a same-origin fetch (both cookies observed server-side, with an Origin header) and sends NO cookies cross-origin (ACAO * grant; Origin still sent); crossorigin=use-credentials sends cookies cross-origin; a no-cors cross-origin subresource script sends cookies (same-site). NCT pre-fix: FetchClassicScript resolved anonymous through ScriptCredentials.Omit, so the same-origin hop carried no cookie -- the section-164A wire fixture failed at exactly that assertion pre-fix (anonymous same-origin Cookie header absent; every other hop conformed). The module transport has always used SameOrigin for the same mode; the classic path was the outlier, and the PageScriptCorsMode doc comment in IPageNetworkBridge.cs misdescribed anonymous as "no cookies". Fix: FetchClassicScript maps Anonymous to ScriptCredentials.SameOrigin (credentialedGrant stays false -- the grant test is unchanged), and the doc comments at the call site and on the enum now state the same-origin rule. Section 150's credentials expectation was updated to the corrected configuration: anonymous classics now arrive through the legacy script entry (that entry IS the same-origin specialization in the real transport), use-credentials still arrives as an "Include" request entry; DS150Fetcher serves the two anonymous cases on the legacy entry with their grants. 164A post-fix: same-origin anonymous sends the cookie, cross-origin anonymous sends none, use-credentials cross-origin sends, no-cors cross-origin sends, all four load.

### (B) SRI response eligibility + metadata whitespace -- TWO DIVERGENCES FOUND AND FIXED

Chrome matrix (17 cases, CDP-measured): same-origin match loads / mismatch errors; cross-origin no-CORS with a MATCHING hash ERRORS (the response is opaque and not eligible for integrity verification -- the headline case); cross-origin no-CORS with no integrity, or with metadata naming only an unrecognized algorithm (md5), LOADS (no recognized token is no constraint, even for an opaque response); cross-origin anonymous and use-credentials matches load, mismatches error, a missing grant errors; metadata split on TAB and on LF with the strongest algorithm deciding (good sha256 + tab + bad sha512 errors; bad first token + good second token after tab/LF/multiple spaces loads; a ?options suffix is ignored). NCT pre-fix (established from the verifier's source and confirmed in the debug log of the pre-fix run): VerifyScriptIntegrity had NO eligibility gate -- xo-nocors-match EXECUTED -- and split metadata on the space character only -- tab-strong-bad EXECUTED (the tab-joined metadata parsed as one unparseable token, i.e. no constraint). All other cases already conformed. Fix, at the owning layer (DomBindings, the DS2/DS4 SRI path): the metadata split is on ASCII whitespace (space, tab, LF, FF, CR); before any digest is consulted, SriEligible requires a CORS-mode fetch (any mode: the host enforced the grant for a cross-origin final URL before delivering) or, for a no-CORS fetch, a final URL same-origin with the page (scheme + host + port; fails closed when no page origin is establishable); an ineligible response with at least one recognized token is a resource failure with its own failure text, distinct from a digest mismatch. 164B asserts the full 17-case load/error/executed sets. Adjacent scope, unchanged and still recorded: parser-script SRI is unbuilt; dynamic-module SRI is not verified by the module coordinator (module fetches are CORS-mode) -- an observation, not measured here.

### (C) Registry bulk replacement -- FIXTURE AUTHORED; MEASURED COST IS THE DOCUMENTED SEAM, NOT FIXED

164C mixes the registration orders in one page: a parser classic inserts two dynamic modules (one slow direct, one reached through a redirect alias) BEFORE two parser module elements run, so the parser pass's per-element bulk registrations land after the dynamic registrations; a second dynamic insertion of both modules after load then measures the seam. Outcome, exactly as the ModuleRegistry header documents: both dynamic modules are DEMOTED by the later bulk replacements (the shared source/alias tables are cleared wholesale; the never-cleared on-demand cache cannot restore availability, which is derived from source presence) and each is REFETCHED once on re-request -- while the native loader's identity holds, so each module still evaluates exactly ONCE and the page-visible results are correct. The alias half is affected identically. Verdict: correct page-visible behaviour at an architectural cost (one redundant fetch per demoted module per navigation). The remedy (epoch- or generation-scoped tables) changes DS4 seam rule 1 and is NOT taken here; it goes to advisor review with this measurement attached.

### (C, owed transport fixture) Author content headers through a redirect -- SAME-ORIGIN CONFIRMED; CROSS-ORIGIN PATH UNBUILT

164D (real transport, two servers): a fetch() POST with an author Content-Encoding: gzip header, a custom header and an exact body, sent through a same-origin 307, arrives at the target as POST with the author Content-Encoding, the custom header and the byte-exact body -- the section-153 debt is closed for the case the transport supports. The cross-origin control found a platform limitation instead of a header answer: cross-origin fetch redirects are not implemented in BrowserPageView.Fetch (per-hop CORS checks and redirected preflights are unbuilt; CheckScriptHop denies any cross-origin hop before it is sent), so the promise rejects and the target is never contacted -- 164D pins that behaviour. Consequence recorded: the transport loop's author-header strip on cross-origin redirect hops is unobservable on the fetch() path today; it becomes testable only when cross-origin fetch redirects are built.

### Fixture-artefact note (the tranche's one false alarm)

The first post-(A) gate run failed 164B's loads check -- a fixture defect, not a product one: after fix (A), anonymous classics travel the legacy script entry, and DS164Fetcher initially served the cross-origin anonymous cases only on the request entry (they arrived header-less and failed the host grant check). The stub now serves the CORS-mode cases on both entries (the fixture measures SRI outcomes, not the entry taken; section 150 pins the entry configuration explicitly). The pre-fix (B) divergences above were read from that same run's debug log, where the no-CORS cases -- which do travel the request/checked entries -- executed as recorded.

### Gates + kevlar smoke

Checks (explicit worktree paths, build and run separate, certified JSC EB2ABB0F...DB52 verified in the output directory): **2551 / 2549 / 2551** across production defaults, the three-opt-out regime and NCT_FRAG_INDEX=0, **ParityChecks exit 0** -- baselines 2527/2525/2527/0 plus section 164's 24, first-attempt clean in every regime (the known AbortSignal.timeout flake did not fire). Kevlar smoke (bb-replay on the captured pair, rebuilt against the fixed tree): ytd-app defined, 40 scripts, readyState complete, 0 pass diagnostics -- identical to the recorded replay baseline on every recorded dimension; no geometry content moved, so layout-compare.md is not cross-referenced by this tranche. Delivery state: uncommitted in nct-yt1 -- parent lands.

## Interface-exposure coherence -- advisor consultation (2026-12-06)

The audit above was put to the advisor; the consultation's decisions are recorded here and govern the migration. The audit's evidence stands as measured; what follows changes classifications, contract details, sequencing and gating, and settles H5.

**Classification -- accepted with qualifications.** The four load-bearing items in B(i) are TRANSITIONAL mechanisms, not requirements: the requirement is the Polymer conditional-traversal outcome (the walk does not throw and produces Chrome's outcome), not any particular mechanism that delivers it today. The B(ii) class is renamed "no demonstrated application impact": an undefined-valued claim is distinguishable from absence (via in / hasOwnProperty / descriptor inspection), so membership in that class records that no application impact has been demonstrated, not that safety has been established.

**Contract corrections (apply before implementation).** (1) namespaceURI belongs on Element and Attr, not Node -- the audit's declaring-interface table for the 47 accessors files it under Node; the migration's ownership inventory must use the corrected placement. (2) Census wording: the expectations census is stated as passing expectations increasing from 0 of 35, not as a count that falls.

**H5 -- settled.** There is ONE authoritative operation per member, guarded by strict declaring-interface brands; there is no direct-access vs .call split to preserve. Exposure removal (the class-table claims) and brand tightening land together in the same gated structural change. If the Polymer traversal then fails, the branch difference is investigated -- the invalid (permissive) brand is NOT restored as the remedy.

**Sequencing -- accepted with adjustments.** S1: the table functions, by declaring interface/mixin. S2: the table accessors and reflection. S3: ancestry, per-kind exposure and brands together where they are interdependent. S4: fragment/shadow classification across consumers, last for managed-model changes. S5: Node-prototype completeness. One addition, placed EARLY because S1-S3 all depend on it: an authoritative bindings-level node-interface classification seam -- one classification governs wrapper selection, interface membership and receiver validation; WrapElement, InterfaceHasInstance and BrandTarget must not carry separate classifications. For fragments and shadow roots the distinction is made at the bindings level first; escalation to the managed node model happens only if the current representation prevents a coherent implementation.

**Prerequisite -- the ownership inventory must account for WebIDL mixins.** ParentNode, ChildNode, NonDocumentTypeChildNode and the geometry, form, slot, canvas and SVG member groups have no single concrete interface home. A shared managed implementation is acceptable; the observable placement and brand must match the exposing interface. The migration is therefore not a mechanical transformation of the 85 table names: each name's exposing interface is determined in the inventory first.

**S3 distinction.** Inherited interface ancestry (the prototype chain's interface sequence) and exact immediate instance-prototype identity (getPrototypeOf(instance) === the kind's interface prototype) are separate targets. The class splice may not deliver the second; the rooted-prototype and finalizer invariants are not compromised to raise census counts.

**Gating.** The audit's dual gating (Checks section 163 plus a kevlar remeasurement at every step) is approved, with two additions: a ShadyDOM patch census per step (migrated members must remain patchable -- the patch tables must find what they save), and live acceptance judged by semantic landmarks (initialization complete, feed constructed, player chain reached) in a comparable serving class, not by the exact comparison census count; for material regressions the first divergent transition is retained as the diagnostic. The 35 expectations stay fixed as the form census: expectations that pass are promoted into the regression suite; an intermediate landing need not improve the total, but a once-correct expectation regressing requires investigation.

**DS item (C) -- referred, ruling pending.** The registry bulk-replacement measurement (dynamic modules demoted by later bulk registrations; refetch-once, evaluate-once, page-correct) was referred to the advisor from the DS follow-ups entry above, which was recorded after this consultation's message was composed; the consultation did not rule on it.

**Capability map.** The advisor directs producing proj-mgmt/capability-map.md now, as this audit's by-product; it lands with this record. This supersedes the audit section F's "produced when the user decides" framing.

## Interface migration S0 -- contract corrections, mixin-aware ownership inventory, classification seam (2026-12-06)

Behaviour-neutral preparation for the interface-exposure migration, executed in worktree nct-yt1 at b07f231 (engine c5d8f62), certified JSC EB2ABB0F...DB52. One product file changes (DomBindings.cs, the Part 3 seam); Parts 1, 2 and 4 are records and verification. Delivery state: uncommitted in nct-yt1 -- parent lands.

### Part 1 -- contract corrections

(1) namespaceURI: the audit's declaring-interface table for the 47 accessors files it under Node; the corrected placement is Element (and Attr), and the Part 2 inventory below uses it. Artefact check: the expectations page encodes neither error (it carries no namespaceURI expectation; it reports __pass/__total only) -- no edit needed. The probe page lists namespaceURI as a measured member but files it under no interface -- no edit. proj-mgmt/capability-map.md does NOT repeat the error (the string appears nowhere in the map; its Node row names only nodeName/nodeType/nodeValue/ownerDocument as table-served) -- no flag or edit from this worktree. One wording observation, recorded not edited: the map's HTMLElement row still calls the duplicate saves "load-bearing today"; the consultation reclassified those saves as transitional mechanisms. (2) Census wording: passing expectations INCREASE from 0 of 35; the audit section's "should fall monotonically" phrasing is the error. The audit section is not rewritten; the corrected wording is used in this entry and in all S1+ reporting.

### Part 2 -- mixin-aware ownership inventory

Method: the two class tables and InstallMigratedMembers read from source; correct homes measured in Chrome for Testing (own-property sweeps of the interface prototypes plus instance checks), with WebIDL mixin attribution. "Table" below means the shared class tables ElementValues()/ElementFunctions(), installed identically on the NctElement and NctCharacterData wrapper classes (the script class takes the same tables minus src); table members have NO receiver brand today -- dispatch is the class table itself, with kind gates inside individual implementations where noted. Correct brand throughout is the strict declaring-interface (or mixin-exposing interface) brand per the H5 ruling, except Node members, which keep the Node brand.

**Table accessors (47) -- S2 unless noted.** Element: tagName, id, classList, namespaceURI, prefix, localName, clientWidth, clientHeight, clientLeft, clientTop, shadowRoot. Node: nodeType, nodeName, nodeValue, ownerDocument (correct home Node.prototype; S5-adjacent). HTMLOrForeignElement mixin (HTMLElement + SVGElement + MathMLElement): dataset. ElementCSSInlineStyle mixin (same three): style. HTMLElement: lang, offsetWidth, offsetHeight, hidden (hidden measured on HTMLElement ONLY -- not SVG/MathML). HTMLIFrameElement: contentDocument, contentWindow. HTMLLabelElement: control. Labelable interfaces (HTMLInputElement, HTMLButtonElement, HTMLTextAreaElement, HTMLSelectElement, HTMLOutputElement, HTMLMeterElement, HTMLProgressElement): labels -- NCT's GetLabels returns an empty array on ANY target today. src: HTMLImageElement, HTMLScriptElement, HTMLIFrameElement, HTMLInputElement, HTMLSourceElement, HTMLTrackElement, HTMLEmbedElement, HTMLMediaElement -- NCT's gate set matches. href: HTMLAnchorElement, HTMLAreaElement, HTMLBaseElement, HTMLLinkElement, SVGAElement -- NCT's gate matches. rel: HTMLAnchorElement, HTMLAreaElement, HTMLLinkElement, HTMLFormElement, SVGAElement -- NCT's gate (link/a/area) MISSES form; recorded. value: per-interface -- HTMLInputElement, HTMLButtonElement, HTMLTextAreaElement, HTMLSelectElement, HTMLOutputElement, HTMLDataElement, HTMLLIElement, HTMLOptionElement, HTMLMeterElement, HTMLProgressElement; NCT serves it via IsFormControl (string) plus IsGauge (number), a narrower population. checked: HTMLInputElement ONLY; NCT over-serves all IsFormControl. selectionStart, selectionEnd, selectionDirection: HTMLInputElement + HTMLTextAreaElement; NCT over-serves IsFormControl. validity, validationMessage: HTMLInputElement, HTMLButtonElement, HTMLTextAreaElement, HTMLSelectElement, HTMLFieldSetElement, HTMLOutputElement (NOT form -- instance-verified). selectedIndex: HTMLSelectElement. max: HTMLInputElement + HTMLMeterElement + HTMLProgressElement. min: HTMLInputElement + HTMLMeterElement (NOT progress). low, high, optimum: HTMLMeterElement. position: HTMLProgressElement (NCT's progress-only gate is correct). open: HTMLDetailsElement + HTMLDialogElement (NCT's gate is correct). returnValue: HTMLDialogElement (correct). content: HTMLTemplateElement (Chrome also has an own content on HTMLCanvasElement -- a different, unrelated member; no action). name: the table implementation is the slot name; its correct home is HTMLSlotElement (name exists on many interfaces with per-interface semantics). assignedSlot: Slottable mixin -- Element + Text; NCT's gate already matches this exposure (null for Element/Text kinds, undefined for Comment).

**Table functions (38) -- S1.** HTMLCanvasElement: getContext, toDataURL (NCT's name==canvas gate is the correct population). HTMLSlotElement: assignedNodes, assignedElements (gate correct). Element: getAttributeNS, setAttributeNS, hasAttributeNS, removeAttributeNS, getAttributeNode, getAttributeNodeNS, setAttributeNode, setAttributeNodeNS, getBoundingClientRect, getClientRects, attachShadow, insertAdjacentHTML. ChildNode mixin (Element + CharacterData + DocumentType): remove. Document + Element (NOT DocumentFragment -- instance-measured): getElementsByTagName, getElementsByClassName. getAnimations: Element + Document + ShadowRoot (Animatable / DocumentOrShadowRoot). SVGGraphicsElement: getBBox -- NCT has NO kind gate today (returns a zero rect for any target; H1-adjacent). CharacterData: substringData, appendData, insertData, deleteData, replaceData. Text: splitText. HTMLElement: click -- NCT has no kind gate today. checkValidity, reportValidity: the validity set above PLUS HTMLFormElement; setCustomValidity: the validity set WITHOUT form (NCT gates check/report via IsFormControl||form and setCustomValidity via IsFormControl). HTMLFormElement: requestSubmit, submit (gate correct). HTMLDialogElement: show, showModal, close (gate correct; Document.close is a different member). HTMLInputElement + HTMLTextAreaElement: setSelectionRange, select (NCT gates these only through the controls bridge, no kind gate).

**Registered layer (83 members, InstallMigratedMembers) -- homes mostly correct; brand corrections are S3.** Node accessors x9 (parentNode, parentElement, firstChild, lastChild, previousSibling, nextSibling, childNodes, textContent, isConnected) and Node methods x6 (appendChild, insertBefore, removeChild, replaceChild, cloneNode, contains): home Node, brand Node -- correct, no move. Element accessors x9, brand Node today: children, firstElementChild, lastElementChild, childElementCount are ParentNode mixin (exposed on Element + Document + DocumentFragment; NCT registers on all three -- exposure correct); previousElementSibling, nextElementSibling are NonDocumentTypeChildNode (Element + CharacterData; NCT registers ONLY on Element.prototype -- character-data wrappers reach them only through the class-chain inversion; S3 note); attributes, className are Element (className also exists on SVGElement with a different type); innerHTML is Element (also own on ShadowRoot in Chrome; NCT has no ShadowRoot home). Element methods x13, brand Node today: getAttribute, setAttribute, hasAttribute, hasAttributes, removeAttribute, toggleAttribute are Element; querySelector, querySelectorAll, append, prepend, replaceChildren are ParentNode; focus, blur are HTMLElement (+ SVGElement) -- NCT also registers them on Element.prototype (the audit's extra own home) and as HTMLElement duplicate saves. matches: Element, brand ElementStrict -- the one strict brand today; stays. Document accessors x5 + currentScript, brand Document (correct): the children group is ParentNode; activeElement is Document (also ShadowRoot in Chrome; NCT lacks that home); currentScript is Document. Document methods x9, brand Document: importNode is Document; getElementById is NonElementParentNode mixin (Document + DocumentFragment + SVGSVGElement; NCT registers ONLY on Document.prototype -- fragment getElementById is absent in NCT and present in Chrome, a registered-layer absence); querySelector group is ParentNode; elementFromPoint, elementsFromPoint are Document (+ ShadowRoot in Chrome). DocumentFragment accessors x4 + methods x5, brand Fragment: all ParentNode -- exposure correct; the brand's population question is disagreement X1 (S4). HTMLElement duplicate saves x7 (accessors parentElement, children, innerHTML, className; methods contains, focus, blur), brand Node: transitional mechanism per the consultation; their homes are Node / ParentNode / Element / HTMLElement respectively; resolved in S3 with exposure and brand changes together. HTMLTemplateElement innerHTML save x1, brand Node: transitional; S3. HTMLScriptElement accessors x11, brand ScriptElement: correct home and brand (several of the names have additional per-interface homes; for this population HTMLScriptElement is the home). CharacterData data, length, brand CharacterData: correct -- the model S1 follows.

**Measured absences (Chrome own members, NCT absent).** Node.prototype: baseURI accessor; getRootNode, hasChildNodes, isEqualNode, isSameNode, normalize, compareDocumentPosition, lookupPrefix, lookupNamespaceURI, isDefaultNamespace -- S5. ChildNode before, after, replaceWith (Element + CharacterData + DocumentType) -- absent; the kevlar polyfill installs them on Element.prototype at runtime (see the patch census). Text: wholeText -- absent; adjacent to the S1 family (scope decision in Part 4). Element: getAttributeNames, closest -- absent. HTMLElement + SVGElement: nonce, tabIndex -- absent. The form accessor on form-associated elements -- absent. getElementsByTagNameNS -- absent entirely (Chrome: Document + Element). Document creation members are served on the document instance and absent from Document.prototype (audit section A) -- recorded, no step assigned here.

### Part 3 -- the classification seam

One authoritative classification now serves all three consumers. DomBindings.Classify(BrowserDocument.Node) returns a NodeInterfaceClassification record computed from the node's actual identity records: Kind, Name, Namespace, InSvgSubtree, plus the facade/bindings identity records IsFragment (the bindings fragmentIds set), IsTemplateContent (facade TemplateHostOf), IsShadowRoot (facade HostOf), IsTemplateElement; computed views IsElement, IsDocument, IsCharacterData, IsText, IsComment, IsScriptElement, IsHtmlElement. Rewired consumers: WrapElement (wrapper class selection: script class, character-data class), BrandTarget (ElementStrict, Document, ScriptElement, CharacterData, Fragment arms, including the querySelector-trace rejection line), InterfaceHasInstance (the Target arm: tag interfaces, Document, Element, HTMLElement, ShadowRoot, HTMLTemplateElement, DocumentFragment, CharacterData, Text, Comment), and IsHtmlUnknownElement (kind/name/namespace/SVG inputs; tag knowledge stays at the call site). Availability conditions (a dedicated class being installed) deliberately stay at the call sites -- installation state is not classification. GetNodeType also reads fragmentIds directly (nodeType 11); it is a fourth direct consumer but not one of the three named consumers, and it was NOT rewired -- recorded here so S3/S4 meet it knowingly. The doc comment on the classification states the rule: consumers compose the fields; they do not re-derive classifications of their own.

**Consumer disagreements found (recorded as S3/S4 inputs; NOT resolved in S0).** X1: the Fragment BRAND population (fragmentIds OR shadow host) strictly contains the DocumentFragment MEMBERSHIP population (fragmentIds OR template host): shadow roots are served by Fragment-brand members, yet shadowRoot instanceof DocumentFragment is false (audit H3, half). X2: Element/HTMLElement membership accepts every Element-kind node -- fragments, template contents and shadow roots are instanceof Element and HTMLElement (audit H3) -- while the ElementStrict brand excludes fragmentIds members and shadow hosts: matches rejects nodes that instanceof calls Elements. X3: template contents are classified by access history: membership's DocumentFragment test adds TemplateHostOf, but the brands consult only fragmentIds (+ HostOf for Fragment), and fragmentIds registration is LAZY (on .content access) -- a template content reached before registration is a DocumentFragment by membership yet passes ElementStrict as a plain element. X4: shadow roots have two wrapper entry points: WrapShadowRoot (attachShadow return, shadowRoot accessor) gives the dedicated NctShadowRoot class; generic WrapElement gives the shared NctElement class for the same node. X5: detached documents: the hasInstance marker arm answers Document/Node/EventTarget true, but BrandTarget's Document arm requires a Target whose Kind is Document, and detached documents carry a DetachedState, not a Target -- Document-brand members reject them (the A3.3 detached island). X6: availability asymmetry: WrapElement's script/character-data arms additionally require the dedicated class to be installed (class != Zero); BrandTarget and hasInstance have no such condition (structural; the classes are installed before page scripts run). X7: hasInstance "Element" includes SVG-subtree elements while "HTMLElement" excludes them (both spec-correct); ElementStrict does not exclude SVG-subtree elements -- consistent with Element membership; noted for S3's brand design.

**Neutrality evidence.** Baselines measured on the pristine b07f231 tree immediately before the change, same scripts, same worktree: Checks 2551 / 2549 / 2551 across production defaults, the three-opt-out regime and NCT_FRAG_INDEX=0, ParityChecks exit 0, JSC certified EB2ABB0F...DB52 in the Checks output. Post-change (full worktree build, build and run separate): Checks 2551 / 2549 / 2551, ParityChecks exit 0 -- identical to baseline in every regime, first-attempt clean (the known AbortSignal.timeout flake did not fire). Expectations census (iec-probe over a local HTTP server; NCT PageFetcher does not support file://): NCT 0/35 before and after -- the post-change output is byte-identical to baseline, every expectation FAIL both times, JSC hash certified in the output; Chrome re-verified 35/35. ShadyDOM patch census (instrumented capture: own-property descriptors of 13 interface prototypes snapshotted before any page script runs; the kevlar replay diffs before/after): the post-change patch census JSON is byte-identical to baseline, member for member. The baseline census: the polyfill patches Node.prototype (appendChild, insertBefore, removeChild, replaceChild), Element.prototype (setAttribute, removeAttribute, toggleAttribute, append, prepend), Document and DocumentFragment (append, prepend); it stores __shady_native_* saves for the registered surfaces on Node, Element, HTMLElement, Document, DocumentFragment, HTMLTemplateElement and EventTarget prototypes and __shady_* accessors widely; it ADDS before/after/replaceWith/remove/insertAdjacentElement on Element.prototype and __shady_after/before/remove/replaceWith on CharacterData.prototype (no native saves there -- CharacterData's methods are table claims, not prototype members, so there was nothing to save); Text and Comment prototypes gain only __shady_patchedProto/__shady_assignedSlot markers; ShadowRoot and DocumentType untouched. Kevlar landmarks (bb-replay on the captured pair): post-change identical -- pass completes with 0 diagnostics, settled state {ytd-app defined: true, scripts: 40, readyState: complete, elements: 1315}; the instrumented run's landmarks are also identical ({defined: true, browse defined: true, player defined: true, scripts: 41, elements: 1316}). The only differing lines anywhere in the replay outputs are live-fetch log lines (which font resource URLs the live fetcher retrieved; LIVE fetch count 284 post-change vs 286 baseline) -- fetch noise, not product behaviour; every semantic line (diagnostics, settled landmarks, the patch census) is byte-identical. Ceiling, stated plainly: this captured pair's replay does not reach the feed/player landmarks in either run (grid and rich-section absent, player descendants 0) -- that is the pair's replay ceiling, not a regression signal; the neutrality experiment is the A/B identity (same bytes in, same landmarks and same census out), as the consultation's gating permits. A live-landmark attempt through the raw headless harness did not construct the app at all (the raw harness does not drive the post-pass machinery the product drives) -- recorded as a harness ceiling, not product evidence.

### Part 4 -- S1 worklist (recorded; S1 not started)

First family: the CharacterData/Text functions. substringData, appendData, insertData, deleteData, replaceData leave ElementFunctions() and register on CharacterData.prototype as registered methods under the existing CharacterData brand (the Call* implementations already kind-gate via IsCharacterData; they become brand adapters on the section-139 pattern). splitText leaves ElementFunctions() for Text.prototype under a NEW Text brand. Brand machinery prerequisite: NONE native -- brands are the managed ReceiverBrand enum plus the DefineRegisteredMethods/Accessors adapters over Target private data; adding Text is one enum member plus one BrandTarget arm (classification.IsText), and Text.prototype is already an installed interface prototype. The splice/rooting invariants bind any class-prototype splice S1 performs; S1 as scoped performs none for Text. The one real S1 design problem: instance chains do not pass through Text.prototype today (the character-data class splices onto CharacterData.prototype), so registering splitText on Text.prototype does not by itself make text.splitText resolve -- options are (a) also register splitText on CharacterData.prototype (wrong home; defeats the census), (b) accept splitText resolving only where the chain reaches it and record the gap for S3, or (c) pull S3's per-kind splice forward for Text only. Recorded for the S1 step to decide; not solved here. wholeText (Text) is an ABSENT member adjacent to the family, not a table claim -- an S1 scope decision, not part of the move. Table-removal discipline (A3.3): both wrapper classes share ElementFunctions(), so each removal lands for NctElement and NctCharacterData in the same change; on elements the five CharacterData names become ABSENT (Chrome's shape), and on text/comment wrappers they resolve through the chain to CharacterData.prototype. Polymer gate for S1: section 163, the kevlar remeasurement, and the patch census re-run -- CharacterData.prototype gaining real members may change the polyfill's save behaviour there; the census diff is the watch.

## Interface migration S1 -- the CharacterData/Text function family moves home (2026-12-06)

The first S1 family, executed per the S0 worklist (Part 4) and the consultation's rulings: exposure removal and brand tightening in the same gated change, one authoritative operation per member, the classification seam as the single source for brand populations, the standing lifetime invariants. Worktree nct-yt1 at 0016539 (engine c5d8f62), certified JSC EB2ABB0F...DB52. Two product files change: DomBindings.cs (the moves) and Checks Program.cs (section 165). Delivery state: uncommitted in nct-yt1 -- parent lands.

**The moves.** substringData, appendData, insertData, deleteData, replaceData are out of ElementFunctions() and registered on CharacterData.prototype via DefineRegisteredMethods under the existing CharacterData brand, at their Web IDL lengths (2, 1, 2, 2, 3); the Call* implementations are unchanged -- their kind gates remain as the second line behind the brand adapter, the data/length pattern of group 8. splitText is out of the table and registered on Text.prototype (length 1) under a NEW Text brand: one ReceiverBrand enum member plus one BrandTarget arm composed from the classification (IsText) -- no native prerequisite, as S0 measured. On the S0 design problem (instance chains did not pass through Text.prototype), this step took option (c), as directed: a dedicated Text wrapper class (CreateTextClass -- parented on the EventTarget class like its siblings, so private-data finalization stays at the chain root; named for the interface per the DS1 script-class precedent) is spliced onto Text.prototype by the section-144 machinery (SpliceClassPrototype roots the class prototype with its explicit owner), WrapElement routes text nodes to it ahead of the character-data arm, and Text.prototype's parent is now CharacterData.prototype. That re-parenting is the spec chain and the splice's coherence condition: without it, the registered CharacterData members (data/length, the five methods) and the NonDocumentTypeChildNode accessors (registered on Element.prototype) would have left the text chain. Comment keeps the character-data class; Comment.prototype keeps its Node parent (S3). wholeText stays absent (the S0 scope decision, pinned in section 165). The splice proved bounded in practice: it did not disturb the character-data class's remaining population (comments) or any other fixture population -- every gate below is first-attempt clean, including sections 91 (the table-era CharacterData fixtures), 138-145, 163 and 164.

**Three faces, measured against Chrome for Testing 158** (dual-engine probe over the same page state; artefacts in C:\dev\s1-work\faces-*). 51 of 55 probe points are identical to Chrome after the move; at baseline the family diverged on every face. Absent: all six names are undefined on a div, and splitText is undefined on a comment. Serving: substringData, the four-method composition and splitText return Chrome-identical results on text and comment; instance lookup is identity-equal to the registered members (text.substringData === CharacterData.prototype.substringData; text.splitText === Text.prototype.splitText); a text node's chain now contains both Text.prototype and CharacterData.prototype, and data/length plus previous/nextElementSibling still serve through it. Borrowed: CharacterData.prototype.substringData.call(div) and .call({}) throw TypeError, as do appendData.call(div) and Text.prototype.splitText.call(comment) / .call(div); borrowed onto their own kinds, both operations serve -- the consultation's H5 shape for this family, one authoritative operation with no direct/.call split. Function lengths match Chrome exactly. A page patch of CharacterData.prototype.substringData now governs text-node lookup (at baseline the table claim shadowed the prototype, so the patch did not govern). One bonus identity: Object.prototype.toString on a text node now reports [object Text] (the interface-named class), matching Chrome. The four probe points still divergent are all outside this family's scope and already recorded: Comment.prototype's parent (S3), immediate instance-prototype identity for a text node (the consultation's S3 distinction -- the splice does not deliver it, and the rooting/finalizer invariants were not compromised to chase it), wholeText (absent by decision), and a comment's @@toStringTag ([object NctCharacterData]; the Comment wrapper-class question is S3's).

**Expectations census: passing expectations increase from 0 of 35 to 4 of 35** (Chrome re-verified 35/35 in the same run; no expectation regressed -- none was passing). The four newly passing: "div.substringData is absent", "div.splitText is absent", "Text.prototype chains to CharacterData.prototype", "CharacterData.prototype.substringData is a function". All four are promoted into Checks section 165 in this same change (the consultation's promotion rule). Section 165 (22 checks) pins the family's three faces, the promoted expectations, the Web IDL lengths, the chain service the re-parenting preserved, patch governance for a moved member, the Polymer conditional traversal unchanged (both section-163 expressions re-run on the section's own page), and wholeText's recorded absence.

**ShadyDOM patch census: byte-identical to the S0 baseline** (the raw census line compares equal; no per-interface diff in the patched/added sets). The reading, stated exactly: no save changed, because the polyfill's patch tables do not patch the CharacterData data methods -- its CharacterData surface is the ChildNode additions (__shady_after/before/remove/replaceWith, unsaved in both runs). Patchability of the moved members is nonetheless now real, in the form the census exists to watch: the members are genuine prototype members that a patch governs (measured above; section 165 pins it). CharacterData.prototype gaining real members changed nothing the polyfill saves.

**Kevlar landmarks** (bb-replay on the captured pair -- the evidence class the consultation's gating accepts; semantic landmarks, not census counts). Pristine capture: pass completes with 0 diagnostics, settled state {ytd-app defined: true, scripts: 40, readyState: complete, elements: 1315} -- identical to baseline. Instrumented capture: DIAGS=0, landmarks identical ({defined: true, browse defined: true, player defined: true, scripts: 41, elements: 1316}). Initialization complete and settled state are met on the replay evidence; the pair's replay ceiling stands (it reaches neither the feed nor the player landmarks in either run), and no live draw was attempted through the raw headless harness (the S0-recorded harness ceiling, not product evidence). The Polymer traversal fixtures (sections 163 and 165) pass, so no branch-difference investigation was triggered.

**Gates.** Checks 2573 / 2571 / 2573 across production defaults, the three-opt-out regime and NCT_FRAG_INDEX=0 (baselines 2551 / 2549 / 2551 + section 165's 22), ParityChecks exit 0 -- first-attempt clean in every regime; the known AbortSignal.timeout flake did not fire; the Checks output's JavaScriptCore.dll is the certified EB2ABB0F...DB52. Added lines carry no non-ASCII bytes in either file.

**Capability map.** Updated in this same change per the map's maintenance rule: the CharacterData row note (the five methods are now registered own properties under the CharacterData brand; the remaining divergence is the ancestry inversion), the Text table row (exposure Surface only -> Partial; verification gains section 165), the Text row note (splitText homed, chains pass through Text.prototype, parent corrected; immediate identity and wholeText remain), exception 1 (the CharacterData/Text family is closed; the claim pattern remains for the un-migrated names) and exception 7 (the Text half resolved; Comment's half stands). Exception 4's "85 table-claimed names" is the audit's count and is left as the audit-dated figure (the table now carries 79 names); flagged here rather than edited, as it is not a CharacterData/Text row.

## Front-info capture crashes -- diagnosis and fix (2026-12-06)

Dedicated entry for the three 0xC0000005 access violations in the
2026-12-06 front-info fresh capture run (published snapshot
bfd8e84 / engine c5d8f62), the WHATWG timeout from the same run,
and the weather.gov "Invalid float" compare failure.

### Reproduction (rig, WER LocalDumps full dumps enabled for Nct.Browser.App.exe)

- en.cppreference.com: did NOT reproduce standalone on the current
  tree (2db4e50) -- 3/3 clean captures, ~2 s each. (In the capture
  run it died at ~4.8 s with the LoopCore stack; see mechanism --
  the trigger is page-timing dependent.)
- nasa.gov: reproduced on the CURRENT build (2db4e50), 4/4 runs
  (the first three via the capture-flag path at ~17-23 s, exit
  masked by the harness; the fourth direct, exit -1073741819).
- nps.gov: reproduced on the current build, 1/1, exit
  -1073741819, same faulting stack (via RunTasks from
  WaitForDynamicScriptObligationsAsync, which is why the capture
  run's tail looked like a thread-pool stack).
- JSC in all builds: SHA-256
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52
  (the certified build).

### Dump analysis (dotnet-dump on the WER full dump)

Faulting thread (OSID 0x65f4, thread-pool worker): IL_STUB_PInvoke
into JavaScriptCore at DomBindings.JSObjectIsFunction, called from
DomBindings.SetXhrHandler (DomBindings.cs:16809), entered through
the WrapStaticSet reverse-P/Invoke from JSObjectCallAsFunction,
from DomBindings.FireXhrEvent (line 17094), from CompleteXhr
(line 17205, the "load" dispatch), from the XhrSend completion
callback via BrowserPageView.QueueFetchCompletion,
JsTaskScheduler.RunDue, JavaScriptCoreEngine.RunTasks. The nasa
error-path variant runs FinishXhrWithErrorEvent -> FireXhrEvent
("error") the same way, on JsExecutionOwner.LoopCore. The runtime
records it as ExecutionEngineException (HResult 80131506) -- the
.NET fatal-error print of a native AV.

### Mechanism (proven, not hypothesised)

JSObjectIsFunction takes a JSObjectRef -- a heap object. SetXhrHandler
passed the assigned JSValue straight to it with no JSValueIsObject
test. When a page assigns an IMMEDIATE value (null, undefined, a
boolean, a number) to an XMLHttpRequest on* handler property, the
"pointer" is an encoded immediate, and JavaScriptCore dereferences
an invalid address: 0xC0000005. Assigning `xhr.onerror = null` --
the ordinary way to clear a handler -- is itself a trigger.

Minimal repro (local page, pre-fix build, deterministic):
`var y = new XMLHttpRequest(); y.onerror = null;` (also
undefined / 42 / true) access-violates at
JSObjectIsFunction <- SetXhrHandler <- WrapStaticSet <-
JSEvaluateScript. String, plain object, array, symbol and function
values do NOT crash (they are heap values; IsFunction simply
answers false). On live pages the assignment happens inside an
XHR completion callback (a library clearing/replacing handlers as
requests settle), which is why the stacks sit inside FireXhrEvent
dispatch on the owner loop or on a RunTasks continuation.

The same latent fault sat at every unguarded JSObjectIsFunction
call site receiving page values (setTimeout/setInterval, rAF,
scheduler.postTask, Mutation/Intersection/ResizeObserver
constructors, AbortSignal abort listeners, MQL onchange /
addListener, XHR + XHR-upload handler setters -- 22 call sites in
DomBindings.cs), and in listener STORAGE: addEventListener (generic,
XHR, XHR-upload) stored immediates unexamined and dispatch later
passed them to JSObjectCallAsFunction -- separately reproduced:
element addEventListener('click', null) + click() AVs in
DeliverTo; XHR addEventListener('load', null) + completion AVs in
FireXhrEvent on LoopCore. NOT a realm/lifetime defect: no disposed
context or wrapper is involved; the lifetime programme's
invariants are untouched by this one.

### Fix (DomBindings.cs, owning layer)

- New IsFunctionValue(ctx, value): value != Zero &&
  JSValueIsObject && JSObjectIsFunction. ALL 22 JSObjectIsFunction
  call sites in DomBindings.cs now go through it (the P/Invoke
  itself is only called from the helper).
- Listener storage drops non-object listeners instead of storing
  them for dispatch: DomBindings.AddListener (generic/window),
  CallXhrAddEventListener, CallXhrUploadAddEventListener.
- Checks section 166 (new) is the fixture form: immediate
  assignments to XHR and XHR-upload on* handlers; the nasa/nps
  shape (assigning immediates from inside load and error handlers
  during completion dispatch); XHR and element addEventListener
  with null/number listeners; setTimeout/setInterval and observer
  constructors with non-function callbacks. On pre-fix code the
  Checks process itself access-violates at the first check.
- Post-fix live verification (fresh yt1 App build): all local
  crash fixtures exit 0; nps.gov and en.cppreference.com capture
  cleanly (exit 0, screenshot written). nasa.gov no longer
  crashes -- it now runs to the screenshot stage and fails there
  with "Could not encode Webp image." (exit 1), a separate
  pre-existing defect the AV used to mask; cause not established
  in this tranche (candidate, unverified: full-page height beyond
  the WebP 16383px limit).

### WHATWG timeout -- NOT explained by this mechanism; own open item

html.spec.whatwg.org still does not finish on the fixed build
(>200 s, vs the capture run's 150 s timeout; Chrome 8.6 s). A 35 s
instrumented run (NCT_SPIN_TRACE / NCT_WHEEL_TRACE) shows: fetch
0.9 s, parse of the 16,074,859-byte single-file spec by 3.4 s,
styles by 4.0 s, published 4.2 s, images/fonts by 5.1 s, then
"stage scripts-start" and ONE wheeltrace line
(relayoutcore enter gen=1 width=1024) -- and no further log lines
for the remaining ~30 s. The wedge is inside the scripts stage
(script execution / a relayout it drives), not in the XHR
immediate-value path. Recorded as its own open item; the spin
trace produced no spin lines in the window, so even the
owner-loop-spin family is unproven for this one.

### weather.gov "Invalid float" -- separate defect, fixed

Not a NaN/Infinity and not in compare output: the value is a
FINITE NEGATIVE width. Stack (instrumented build):
ArgumentException "Invalid float." at
Nct.Layout.Browser.FloatFormatting.Place
(FloatFormatting.cs:98 -- the engine's own finite/non-negative
guard), from DocumentLayout.LayoutBlockChildren
(DocumentLayout.cs:1865), during a relayout inside the post-
publication script run; the exception surfaces as the capture's
exit 2 "layout compare incomplete: Invalid float." (and as exit 1
on a screenshot-only run -- it precedes all capture output).
Instrumented values: Place(id=box12, side=Left, w=-576, h=60,
top=0). The element is weather.gov's .header-noaa (weatherstyle.css:
float:left; width:60px; height:60px; margin-left:-636px): its
margin box is 60 + (-636) = -576 wide -- legal CSS that other
engines place. Fix at the owning layer: DocumentLayout's float
branch clamps the margin-box size to >= 0 before Place (engine
csharp/Nct.Layout/Browser/DocumentLayout.cs); placement
translation still applies the real margins, so the border box
lands where the negative margin puts it. Fixture: the
.header-noaa shape in Checks section 166 (float, width 60,
margin-left -636: lays out 60x60 at a < -600 left offset instead
of throwing). Cross-reference: tasks-lists/layout-compare.md is
NOT implicated -- the compare machinery never ran; the failure was
upstream in layout during page load.

### Gates

Checks (build and run as separate steps, explicit yt1 paths,
counted byte-exact from the raw output files): production
defaults 2583 ok / 0 FAIL, three-opt-out regime
(NCT_OWNER_PUMP=0, NCT_SNAPSHOT_PAINT=0, NCT_OWNER_INPUT=0)
2581 ok / 0 FAIL, NCT_FRAG_INDEX=0 2583 ok / 0 FAIL -- each
exactly the baseline (2573 / 2571 / 2573) plus section 166's 10
new checks, all 10 passing in every regime. ParityChecks exit 0
(the engine margin-box clamp does not disturb parity). The known
AbortSignal.timeout wall-clock flake did not fire. JSC in the
Checks and App build outputs is the certified
EB2ABB0F...DB52. Changed files, all uncommitted in nct-yt1 for
the parent to land: src/Nct.Browser.Core/JavaScript/
DomBindings.cs (the IsFunctionValue fix + listener-storage
guards), src/Nct.Browser.Checks/Program.cs (section 166),
external/nct-layout-engine csharp/Nct.Layout/Browser/
DocumentLayout.cs (the margin-box clamp -- an ENGINE change,
flagged as such for the landing), and this entry. WER
LocalDumps for Nct.Browser.App.exe (full dumps to
C:\dev\crash-dumps) was enabled on the rig for this diagnosis
and left in place; the dumps themselves were deleted after
analysis. dotnet-dump was installed on the rig as a user tool
for the analysis.


## Interface migration S2 -- the 47 accessors move home; the landmark deficit and the pulled-forward CharacterData re-parenting (2026-12-06)

### The move

ElementValues() returns empty: all 47 table accessors left the
shared class tables in this step. Node's four (nodeType,
nodeName, nodeValue, ownerDocument) are registered on
Node.prototype under the Node brand. Element's eleven plus
assignedSlot are registered on Element.prototype under the
Element brand; assignedSlot is also registered on
Text.prototype under the Text brand. dataset and style are
registered on HTMLElement.prototype under the Element brand
(their declaring mixins cover every element kind); lang,
hidden, offsetWidth and offsetHeight on HTMLElement.prototype
under the HTMLElement brand. The per-element-interface tail is
registered on its individual interfaces under per-interface
brands, behind 28 new dedicated wrapper classes (the S1 Text
precedent, generalized): created parented on the EventTarget
class like their siblings, so private-data finalization stays
at the chain root; spliced onto their interface prototypes in
InstallMigratedMembers; WrapElement routes a node to its tag's
class from the S0 classification (Element-kind, outside any
SVG subtree, HTML namespace, routed tag name). The shared
element class is re-spliced onto HTMLElement.prototype, so
character-data chains no longer pass a serving copy of the
HTMLElement-homed members: a comment's dataset is genuinely
absent, not present-but-throwing.

The S0 inventory's over-serving corrections landed in the same
change, in the implementations: checked is HTMLInputElement
only (was: all form controls); the selection trio is input +
textarea only; the validity set is the six candidates (form
excluded, fieldset and output included -- fieldset and output
synthesize the all-clear ValidityState); the rel gate gains
HTMLFormElement; labels serves the labelable set only (was:
any target); value's population extends to data, li, option
and output; input's max/min are string reflections; the media
src accessor is homed on HTMLMediaElement.prototype. Checks
section 167 (46 checks at the end of this step) pins the three
faces per family -- absent where Chrome leaves them absent,
present and serving on the declaring kinds, TypeError when
borrowed onto wrong receivers -- plus the corrections and
patch governance for Element.prototype.id and
HTMLElement.prototype.dataset.

Two branch differences were found by the gates and fixed in
the branches (the H5 protocol: the branch was wrong; no
exposure was restored). (1) Section 123: the TreeWalker shim's
filter order -- the whatToShow test now runs before the page's
filter is invoked, the spec's order. The pre-S2 order invoked
the filter on every visited node; a filter reading an Element
member (n.id) on a text node was answered harmlessly by the
shared class table then, and throws Illegal invocation now
that id is a branded Element.prototype accessor -- the branch
difference, not a reason to restore the table. (2) Section
129: createDocumentType's masquerade assigns its own
properties before re-prototyping onto DocumentType.prototype,
not after.

Three-face measurement (dual-engine probe, the S2 faces page):
134 of 152 probe points identical to Chrome. The 18 remaining
differences were classified at measurement time as non-S2: the
PutForwards setter form, text.clientWidth (the recorded S3
face -- retired by the re-parenting below), pre-existing style
serialization differences, S2b's SVG anchor href/rel, and
baseline-proven implementation values.

### The landmark deficit, told straight

The kevlar landmark gate caught what the Checks gate could
not. A/B replay on the captured pair (baseline build vs S2
build, back to back, repeated): the S2 build settled at 1233
elements / 15 app children against the baseline's 1315 / 12,
deterministically in both builds, 0 diagnostics in either. The
tree diff localized it: ytd-app stamped the masthead and bare
anchors but lost the manager and page-manager subtrees (about
82 elements) -- the app template's stamp aborted partway. The
QS trace (NCT_QS_TRACE=1) showed exactly 4 brand rejections in
the whole boot, all one shape: localName reads on
template-content fragments rejected by the new strict Element
brand, the accessors having just been homed on
Element.prototype under it. NCT fragments are Element-kind
facade nodes whose chains reach Element.prototype, so a name
Chrome leaves absent on a fragment threw instead -- and the
stamp walk, which reads localName on every node it visits,
aborted on the throw.

Decision (H5 protocol; the branch, not the exposure): the
Element brand's population became Element-kind && !shadow-root
-- broader than ElementStrict's population by exactly the
fragment / template-content population (ElementStrict, matches'
brand, is unchanged). The divergence is recorded here as an S3
input, in the X-disagreement family: the brand population is
wider than Chrome's interface membership, deliberately,
because the facade's fragment kind is Element-shaped. A
section 167 check pins template-content localName service as
the boot-critical face.

The lost first application: the arm decision was taken and
reported during the S2 build, but it did not survive into the
tree -- a stash-pop restore in the A/B treediff work overwrote
the edit (the file's modification time predated the supposed
application, and the brand arm in the tree still excluded
fragments). The completion pass caught it because the brief
sequenced the replay BEFORE the gates: the rebuilt tree
reproduced 1233 / 15 exactly, the trace showed the same 4
rejections, and inspection found the arm unedited. Stated
plainly because it is the programme's evidence discipline
working as designed -- and because the Checks gate could not
have caught it either: no section 167 check then read localName
on a template-content fragment. The pin exists now.

### The Comment population, and the pulled-forward re-parenting

With the arm applied for real, the template-content rejections
were eliminated -- and the landmark did not recover (1233 /
15, identical counts). The trace showed why: the stamp walk,
proceeding past the fragments, now reached Comment nodes in
the template content, whose localName reads rejected under the
Element brand through the CharacterData ancestry inversion
(the comment chain ran through CharacterData.prototype into
Element.prototype, its recorded parent). In Chrome a comment's
localName is simply absent; in NCT the getter was reached and
threw. Same walk, same abort, two nodes later.

Parent decision (the S1 Text precedent applied again): S3's
CharacterData re-parenting was pulled forward into S2.
CharacterData.prototype's [[Prototype]] is now Node.prototype:
MakeInterface's parent argument for CharacterData changed from
elementPrototype to nodePrototype. Comment keeps the
character-data class (no dedicated Comment class in this step;
that remains S3's if still needed). No new class, no new
splice, no new finalizer was introduced -- the change is the
interface prototype's parent pointer plus one registration
group, so the lifetime invariants (chain-root finalization,
the section 144 rooting) are untouched.

One correction to the decision's own premise, found in the
code and recorded here: the decision expected the
NonDocumentTypeChildNode accessors to keep serving on
text/comment because they were believed registered on
CharacterData.prototype. They were not -- group (3) registered
them on Element.prototype under the Node brand, and section
165 pins their service on a text node, so a bare re-parenting
would have broken a standing gate. The pair is therefore homed
on CharacterData.prototype in the same change (group 8b: the
same getters, under the CharacterData brand) -- the WebIDL
shape, since NonDocumentTypeChildNode is included by
CharacterData as well as by Element; one authoritative
operation per including interface. The homing is part of the
re-parenting, not a separate scope item: it is what makes the
re-parenting deliver the decision's stated consequence.

Verified consequences (measured, not assumed): text and
comment localName read absent, no throw (section 167); the
other Element accessors read absent on character data
(text.clientWidth is the pinned face); data / length, the five
CharacterData methods and the sibling pair serve on text and
comment through the new chain (sections 165 and 167); the
Polymer conditional traversal is unchanged on both sections'
pages; and the guarded traversal idiom (c.hasAttributes && ...,
c.getAttribute && ...) is unaffected by hasAttributes /
getAttribute becoming absent on character data -- the census
promotions below pin those absences.

Fixture expectations updated in this change, named: (1)
section 167's recorded interim face -- "text.clientWidth
throws TypeError until S3 removes the CharacterData ancestry
inversion" -- is retired: the check now pins text.clientWidth
absent, marked as the promoted census expectation it became.
(2) Section 165's chain-service check: its EXPECTATION is
unchanged (data/length and the sibling accessors serve on a
text node); its comment and message were updated -- the chain
is Text -> CharacterData now, the pair homed on
CharacterData.prototype, not Text -> CharacterData -> Element.
No other fixture expectation changed.

### Census

Expectations census (iec-probe / Chrome for Testing, the 35
fixed expectations; Chrome re-verified 35/35 in the same run):
4 of 35 after S1; 6 of 35 after the accessor move (promotions:
comment.dataset is absent; Node.prototype carries nodeValue as
an own accessor); 12 of 35 after the re-parenting. The six
newly passing are all direct consequences of the chain change:
text.hasAttributes is absent, text.getAttribute is absent,
comment.hasAttributes is absent, comment.getAttribute is
absent, text.clientWidth is absent, CharacterData.prototype
chains to Node.prototype. All six are promoted into section
167 in this same change (the advisor's rule), alongside the
four re-parenting face checks (template-content localName
service; text/comment localName absence; comment CharacterData
service intact; the sibling pair on text and comment) --
section 167 stands at 46 checks. The H5 .call expectations
(Element.prototype.getAttribute.call(text) throws TypeError)
still fail, as recorded: group (4)'s Node brand is unchanged
by this step, and its unification is S3's.

### Patch census

ShadyDOM patch census (instrumented replay on the captured
instrumented pair): the census line is byte-identical to the
S0 baseline after the whole S2 change -- the accessor move,
the re-parenting and CharacterData.prototype's two new
registered accessors included. The polyfill's CharacterData
surface remains its unsaved ChildNode additions, and nothing
it saves moved. Instrumented landmarks identical in shape to
the S0/S1 records (defined / browse / player true, scripts 41,
elements 1316, 0 diagnostics); pristine landmarks 1315 / 12 /
0 diagnostics, the baseline's own numbers, with zero QS-trace
rejections in the whole boot.

### S2b worklist (recorded, complete)

SVGAElement href/rel only. No SVG interface chain exists in
the bindings to home them on; the name-based gates that served
SVG anchors from the table went with the table, and section
167 pins the absence. Expected to fold into S3's per-kind
class work.

### Gates

Checks (build and run as separate steps, explicit yt1 paths,
counted byte-exact from the raw output files): production
defaults 2629 ok / 0 FAIL, three-opt-out regime
(NCT_OWNER_PUMP=0, NCT_SNAPSHOT_PAINT=0, NCT_OWNER_INPUT=0)
2627 ok / 0 FAIL, NCT_FRAG_INDEX=0 2629 ok / 0 FAIL -- the
baselines at 44c5aff (2583 / 2581 / 2583) plus section 167's
46 checks, all passing in every regime. ParityChecks exit 0.
The known AbortSignal.timeout wall-clock flake did not fire
in any regime of this step's gate runs. JSC in the Checks
output is the certified EB2ABB0F...DB52. Added lines across
the two code files carry zero non-ASCII bytes (addedNA=0).
Changed files, all uncommitted in nct-yt1 for the parent to
land: src/Nct.Browser.Core/JavaScript/DomBindings.cs (the
move, the corrections, the arm change, the re-parenting, group
8b), src/Nct.Browser.Checks/Program.cs (section 167; the
section 165 wording above), proj-mgmt/capability-map.md (the
rows this step changes) and this entry. No engine change; the
submodule stays at 4492a5c.

## Interface migration S3 -- ancestry correction, brand unification, and the Attr interface (2026-12-06)

The consultation's S3, as reduced by S1/S2's pull-forwards
(CharacterData re-parenting and the Text splice were already
done). Four sub-items: the H5 brand unification, the Attr
interface, ancestry + exact immediate identity for the
remaining kinds, and S2b (the minimal SVG chain). All four
landed; no sub-item hit the managed-model boundary. The
measurements behind the entry: a 89-point faces probe
(tools-style page run in iec-probe and in Chrome for Testing
158.0.8127.88 through iec-cdp), the 35-expectation census, the
ShadyDOM patch census, and the kevlar landmark remeasurement,
all recorded below.

### Brand unification (H5 remainder)

One receiver-enforcement path for the registered layer: a
member's direct invocation and its .call/.apply invocation
enforce the identical declaring-interface brand, because
there is only the one dispatch and now only the one
population per interface.

- Groups (3) and (4) move from the Node brand to the Element
  brand; matches moves from ElementStrict to the Element
  brand, and the ElementStrict brand is retired (enum member
  and BrandTarget arm removed). The Element brand's
  population is the classification's new IsPureElement view
  (Element-kind, carrying none of the fragment /
  template-content / shadow-root records) -- the same
  predicate Element membership now composes, so brand and
  membership finally agree.
- S2 widened the Element brand to serve fragment and
  template-content receivers because their chains reached
  Element.prototype and a rejection aborted kevlar's template
  stamp walk. This step removes the reach itself (the
  ancestry work below: those kinds take the fragment class,
  whose chain never passes Element.prototype), so the members
  now read ABSENT on those kinds -- Chrome's shape -- and the
  strict population costs the walk nothing: its reads are
  guarded, and absence is what its guards compose with. The
  section 168 traversal checks and the landmark
  remeasurement are the evidence.
- The Fragment brand's population becomes exactly
  DocumentFragment membership: fragment record, template
  content (the facade record, not the lazy bindings record),
  or shadow root.
- focus/blur leave Element.prototype (group 4) for their
  declaring homes: HTMLElement.prototype under the
  HTMLElement brand (group 6) and SVGElement.prototype under
  the SVGElement brand (group 11). Chrome places the pair on
  exactly those prototypes.
- The A3.3 duplicate saves are resolved by removal: children,
  innerHTML and className lose their HTMLElement.prototype
  registrations, and HTMLTemplateElement.prototype loses its
  innerHTML save. One authoritative operation per member,
  homed on Element.prototype, which every element chain
  reaches through HTMLElement.prototype; Chrome's
  own-descriptor landscape for HTMLElement.prototype carries
  none of the three (faces-measured), and the polyfill
  installer's save reads tolerate the absence (the A3.3
  diagnosis measured the tolerance). parentElement and
  contains KEEP their HTMLElement.prototype registrations:
  Node is their declaring interface and their brand, and the
  installer's saves against this prototype were recorded as
  lookup-effective in the A3.3 inventory.

### The Attr interface

Attr is a genuine interface. MakeInterface creates it with
Node.prototype as parent (the spec chain Attr -> Node ->
EventTarget), and the Attr class's class prototype is
ADOPTED as Attr.prototype (AdoptClassPrototype, below), so
attribute wrappers carry exact immediate identity; the class
is named Attr, so the inherited @@toStringTag reads
"[object Attr]". The membership arms answer from the
AttrState: an attribute object is an Attr, a Node and an
EventTarget, and nothing else. namespaceURI lives on Element
and on Attr (the consultation's contract correction).

The section 141 limitations, addressed as far as the
bindings layer honestly reaches:

- Stable identity: a canonical-wrapper cache keyed by
  (owner node id, namespace, local name). Every element-owned
  producer routes through the one AttrFor: getAttributeNode,
  getAttributeNodeNS, the NamedNodeMap's indexed and named
  entries and getNamedItem(NS), and setAttributeNode's
  replaced return. el.attributes[i] === el.getAttributeNode
  (name) === el.attributes.getNamedItem(name). Created
  attributes (createAttribute(NS)) are never cached and stay
  unowned, per spec shape.
- Live reflection: the value and ownerElement getters read
  through to the owner's store while the attribute is owned,
  so setAttribute moves a held Attr's value, and an attribute
  whose entry has left the store reports a null owner.
- Detach on removal: removeAttribute, removeAttributeNS,
  toggleAttribute's removal branch, both NamedNodeMap
  removal calls and setAttributeNode's replacement path
  detach the canonical object (last value kept as a snapshot,
  owner nulled) -- Chrome's shape for a removed Attr.
  setAttributeNode registers the incoming attribute as
  canonical in the same operation.
- What remains: nothing in the section 141 record is left
  open for element-owned attributes. Attr instances answer
  instanceof EventTarget through the membership arms; whether
  addEventListener on an Attr instance should DO anything is
  unmeasured in both engines by this step and is recorded as
  unmeasured, not claimed.

### Ancestry + immediate identity

The instrument is AdoptClassPrototype: where the splice sets
a class prototype's [[Prototype]] to the interface prototype
(leaving the anonymous class prototype as the instance's
immediate prototype), adoption makes the class prototype
object itself the interface prototype -- the constructor's
prototype property is repointed to it, its [[Prototype]] is
set to the interface's spec parent, and it is rooted under
the section 144 discipline. Ancestry and identity become one
object graph, Chrome's shape. Applied to:

- Text: the class prototype is adopted as Text.prototype
  (parent CharacterData.prototype); the S1 splice call in
  InstallMigratedMembers is removed (there is no second
  object to splice onto). getPrototypeOf(text) ===
  Text.prototype now holds.
- Comment: a dedicated Comment class (created on the S2 tag
  classes' pattern); Comment.prototype is the adopted class
  prototype, parented on CharacterData.prototype (until this
  step it was the plain MakeInterface object parented on
  Node.prototype, and comment wrappers took the
  character-data class). Comment chains now run Comment ->
  CharacterData -> Node with exact immediate identity.
- DocumentFragment: a dedicated fragment class adopted the
  same way (parent Node.prototype). WrapElement routes
  fragment records AND template contents to it, so their
  chains never reach Element.prototype: the Element surface
  reads absent on both kinds, nodeType still reads 11, and
  the DocumentFragment (ParentNode) surface serves through
  the adopted prototype (group 5 registrations land on it).
- ShadowRoot: the shadow class's prototype is adopted as
  ShadowRoot.prototype (parent DocumentFragment.prototype),
  replacing the splice in InstallCustomElements; the class is
  renamed ShadowRoot (from NctShadowRoot), so its
  @@toStringTag reads "[object ShadowRoot]".

WrapElement's routing is classification-driven throughout
(the S0 seam): script, shadow root, text, comment,
character data, fragment/template-content, SVG, per-tag,
shared element. GetNodeType is rewired to the classification
(the S0 record's fourth fragmentIds consumer): fragment
record, template content or shadow root all read 11.

Membership (InterfaceHasInstance) composes the same pure
populations the brands validate: Element is IsPureElement;
HTMLElement is IsPureElement outside an SVG subtree in the
HTML (or null) namespace; DocumentFragment is fragment /
template-content / shadow-root; HTMLUnknownElement excludes
the three fragment-shaped records; SVGElement / SVGAElement
arms serve the new chain; Attr answers from the AttrState.

### The X-list dispositions (S0's consumer disagreements)

- X1 (fragment brand population vs DocumentFragment
  membership): RESOLVED. The Fragment brand and the
  DocumentFragment membership arm compose the identical
  three records.
- X2 (membership arms wider than the brands): RESOLVED. The
  Element / HTMLElement / HTMLUnknownElement arms compose
  the classification's pure populations, the same predicates
  BrandTarget validates.
- X3 (template contents classified by access history):
  RESOLVED at the bindings layer. The Fragment brand and
  GetNodeType now consult Classify's IsTemplateContent,
  which reads the facade's TemplateHostOf record, not the
  lazy fragmentIds side record; the answer no longer
  depends on whether the content was previously accessed.
- X4 (two shadow-root wrapper entry points): RESOLVED.
  WrapElement routes shadow-root records to the shadow
  class; WrapShadowRoot (the facade path) consults the same
  routing, and MakeWrapper's per-node cache makes the
  wrapper unique -- section 168 pins host.shadowRoot ===
  attachShadow's return.
- X5 (detached documents): RECORDED, not fixed. A detached
  document is a managed-model island (DetachedState private
  data; there is no facade document node for the registered
  Document implementations to operate on) -- the A3.3
  recorded island boundary. It needs S4's facade work, not a
  bindings change; this step does not force it.
- X6 (class-availability guards at call sites): RECORDED as
  structural and standing. The guards in WrapElement test
  installation state (whether a class has been created yet),
  which is not classification; they stay at the call sites by
  design.
- X7 (SVG-subtree elements and the Element brand):
  DECIDED consistent, no change. SVG-subtree elements ARE
  Elements in Chrome; IsPureElement includes them, and brand
  and membership agree.

### S2b: the minimal SVG chain

SVGElement (parent Element.prototype) and SVGAElement
(parent SVGElement.prototype) are genuine interfaces, with
dedicated wrapper classes spliced onto their prototypes and
WrapElement routing SVG-subtree elements to them -- an SVG
element's chain no longer passes HTMLElement.prototype, so
hidden/lang read absent (Chrome's shape; until this step
the shared element class borrowed the surface and its brand
rejected on read). Group (11) homes the members:
dataset/style dual-homed on SVGElement.prototype under the
Element brand (the mixins include SVGElement; one
authoritative operation per including interface, the group
8b shape), focus/blur on SVGElement.prototype under the
SVGElement brand, and on SVGAElement.prototype href and rel
under the SVGAElement brand. href is an SVGAnimatedString
object, cached per node (a.href === a.href): baseVal is the
RAW attribute value -- Chrome-measured on the faces page,
NOT resolved against the document URL (the HTML anchor's
href property resolves; the SVG one's baseVal does not) --
animVal mirrors baseVal (no SMIL machinery exists to
diverge them), and setting baseVal writes the attribute.
rel reflects through the existing implementation.

Recorded deviation: Chrome interposes SVGGraphicsElement
(and the SVGURIReference mixin) between SVGElement and
SVGAElement; they are NOT built, so
getPrototypeOf(SVGAElement.prototype) is SVGElement.prototype
where Chrome's is SVGGraphicsElement.prototype. The rest of
the SVG surface (geometry, transform, the remaining element
interfaces) remains unbuilt, as before this step.

### Faces vs Chrome

The 89-point faces probe (Attr interface/identity/liveness,
Comment/Text identity, fragment/shadow classification and
identity, the H5 borrowed faces, the SVG chain incl. the
baseVal measurement): at the S2 baseline 32 of 89 points
were identical to Chrome; after this step 88 of 89 are
identical. The one remaining difference is the recorded
SVGGraphicsElement parentage above.

### Census

The expectations census moves from 12 of 35 to 27 of 35
(Chrome re-verified 35 of 35 in the same runs). The fifteen
newly passing, all promoted into Checks section 168 in this
same change: getPrototypeOf(text) === Text.prototype;
getPrototypeOf(comment) === Comment.prototype;
Comment.prototype chains to CharacterData.prototype;
getPrototypeOf(fragment) === DocumentFragment.prototype;
getPrototypeOf(shadowRoot) === ShadowRoot.prototype;
window.Attr is a constructor; attr instanceof Attr; attr
instanceof Node; getPrototypeOf(attr) === Attr.prototype;
fragment is not instanceof Element; fragment is not
instanceof HTMLElement; shadowRoot instanceof
DocumentFragment; shadowRoot is not instanceof Element;
Element.prototype.getAttribute.call(text) throws TypeError;
Element.prototype.hasAttributes.call(comment) throws
TypeError. The eight still failing are the recorded
remainder: div.getBBox, div.getContext and text.click (the
un-migrated function-table claims -- the later
function-family step), getPrototypeOf(div) ===
HTMLDivElement.prototype (per-tag immediate identity: the
per-tag classes still splice; standing), Element.prototype
.getAttributeNS is a function and its patch-governance pair
(the function-family step), Document.prototype.createElement
own placement (the function-family step), and
document.createComment on the main document (the adjacent
absence, exception 11).

### Patch census

Re-run on the instrumented capture and diffed against the
S0 baseline (byte-identical through S1 and S2). Four deltas,
each the intended landscape change and nothing else: (1)
Attr appears as a real row (was "(interface absent at
snapshot)"), with no patches; (2) Element loses the
__shady_native_focus / __shady_native_blur saves (the pair
is no longer homed there); (3) HTMLElement loses the six
duplicate saves (__shady_native_children / className /
innerHTML and __shady_children / className / innerHTML) --
the parentElement / contains / focus / blur saves remain;
(4) HTMLTemplateElement loses __shady_native_innerHTML.
Every other prototype's census is byte-identical to the
baseline.

### Landmarks

bb-replay on the pristine captured pair: settled tree els
1315, scripts 40, readyState complete, 0 diagnostics -- the
S2 baseline exactly. s0-replay on the instrumented capture:
DIAGS=0, defined / browse / player landmarks true, scripts
41, els 1316, appChildren 12 -- the S0 baseline exactly. QS
trace over the pristine capture: REJECT_COUNT=0 across the
whole boot. Evidence class: captured-pair headless replay,
the same class as S0-S2's remeasurements.

### Pins superseded in this step

Three standing pins described the landscape this step
deliberately changes; each was rewritten in place with its
supersession recorded, per the programme's discipline
(investigate the branch difference; never restore the
invalid shape): Checks section 139's duplicate-descriptor
pin (now: focus and contains own on HTMLElement.prototype,
the duplicates absent); section 167's template-content
localName face (now: absent under S3 ancestry); section
167's S2b absence face (now: href is an SVGAnimatedString,
rel reflects). One further correction was the test's own
artefact, said plainly: section 168's first Attr-identity
check compared attributes[0] on a parsed fixture element
whose index 0 is its id attribute; the check now builds its
element in script. The product behaviour was correct on the
probe page throughout.

### Gates

Checks (build and run as separate steps, explicit yt1 paths,
counted byte-exact from the raw output files): production
defaults 2653 ok / 0 FAIL, three-opt-out regime
(NCT_OWNER_PUMP=0, NCT_SNAPSHOT_PAINT=0, NCT_OWNER_INPUT=0)
2651 ok / 0 FAIL, NCT_FRAG_INDEX=0 2653 ok / 0 FAIL -- the
baselines at bfa3593 (2629 / 2627 / 2629) plus section 168's
24 checks, all passing in every regime. ParityChecks exit 0
(all suites passed, no FAIL lines). JSC in the Checks output
is the certified EB2ABB0F...DB52. Added lines across the
changed files carry zero non-ASCII bytes (addedNA=0).
Changed files, all uncommitted in nct-yt1 for the parent to
land: src/Nct.Browser.Core/JavaScript/DomBindings.cs (the
unification, the Attr interface, the adoptions and routing,
the SVG chain), src/Nct.Browser.Checks/Program.cs (section
168; the section 139 and 167 pin supersessions),
proj-mgmt/capability-map.md (the rows this step changes) and
this entry. No engine change; the submodule stays at
4492a5c.

### Migration step S4 -- facade classification across consumers (2026-12-06)

The consultation's fourth step: the consumers of node-kind truth, across both repositories, brought onto the one classification the S0 seam established -- at the bindings level, escalating to the managed node model only where the representation prevents coherence. Outcome in one paragraph: the census (below) found the seam already load-bearing almost everywhere -- wrapper selection, every brand arm, interface membership and GetNodeType all compose Classify since S3, and the structural consumers navigate the facade's own maps, the same records Classify reads, so they are coherent by construction. Three product consumers still answered classification questions from raw records or private derivations; all three now compose the classification (changes 1-3, fixtures in Checks section 169). Template-content inertness in the engine was verified, not assumed (probe + fixtures + census rows E3/E5/E8/R1). Exactly one place met the consultation's escalation test -- X5, detached documents -- and there the representation does prevent a bindings-level resolution, so S4 records the boundary precisely instead of building the managed-model step (below). No engine change: the engine submodule stays at 4492a5c; ParityChecks exit 0.

#### The consumer census

Bindings (browser repository; DomBindings.cs unless noted). "Composes Classify" means the consumer reads the seam's classification record; "structural" means it navigates the facade's side maps (shadowByHost/hostByShadow, templateByHost/hostByTemplate) -- the same records Classify itself reads, so the answers cannot diverge from the classification's.

| # | Consumer | Asks | Source trusted |
|---|---|---|---|
| B1 | Classify (the seam itself) | computes the classification record | facade Kind/Name/Namespace + InSvgSubtree walk + bindings fragmentIds + facade TemplateHostOf + facade HostOf + facade IsTemplateElement |
| B2 | WrapElement (wrapper-class selection) | which wrapper class a node takes | composes Classify (class-availability guards at call sites are X6, standing) |
| B3 | BrandTarget (every ReceiverBrand arm) | the receiver population of a registered member | composes Classify |
| B4 | InterfaceHasInstance | interface membership | composes Classify for node wrappers; separate state checks for non-node objects (AttrState, the detached-document marker, EventState, collection states) |
| B5 | IsHtmlUnknownElement | unknown-element test | composes Classify fields + tag knowledge at the call site |
| B6 | GetNodeType | nodeType 11 vs the kind-derived type | composes Classify (rewired in S3) |
| B7 | InsertChild -- the single insertion funnel behind appendChild / insertBefore / replaceChild / append / prepend / replaceChildren | is this child a fragment (splice its children) or a node (insert it)? | WAS the bindings fragmentIds set alone -- change 1: composes Classify (IsFragment or IsTemplateContent) |
| B8 | CallPrepend's splice-count arithmetic | the same question, for argument-index bookkeeping | WAS fragmentIds alone -- change 1: composes Classify |
| B9 | The fragmentIds producers and carry-overs: GetTemplateContent (the .content getter registers on access), CallCreateDocumentFragment, CallDetachedCreateDocumentFragment, CallCloneNode, ImportNodeCore | maintain the bindings fragment record | producer side of the seam's input; the clone/import carry-overs were consumers too -- change 2 |
| B10 | InTemplateContent (the upgrade inertness guard) | is this node inside a template contents fragment? | structural (facade TemplateHostOf ancestor walk) |
| B11 | ForEachInComposedTree (connected/disconnected delivery, upgrade-on-entry) | composed-tree membership | structural (facade ShadowRootOf hops over Descendants) |
| B12 | IsEffectivelyConnected | connectedness, including shadow trees | structural (Parent walk + facade HostOf hop at the top) |
| B13 | Event dispatch (DispatchEventObject's path construction) | the propagation path; retargeting inputs | the Parent chain ONLY: the path stops at a shadow root (no HostOf hop), there is no composed-path crossing and no target retargeting -- a recorded ABSENCE (the DOM events programme owns it), not a classification source conflict; not changed |
| B14 | MutationObserver RegistrationMatches | subtree observation matching | the Parent chain only: shadow / template-content mutations match only observers rooted inside the same tree -- Chrome's tree scoping; consistent, not changed |
| B15 | The customElements.define sweep | pre-existing elements to upgrade | Descendants(document) -- the light tree by design; shadow / template populations enter through B11 on insertion and upgrade-on-wrap behind B10 |
| B16 | Serialization (SerializeNode; the innerHTML / textContent getters) | a template's content for output and text | structural (facade TemplateContentOf redirection) |
| B17 | Template redirection in the mutation operations (InsertChild's parent side, CallReplaceChildren, the textContent setters) | act into the contents, not the element | structural (facade TemplateContentOf) |
| B18 | GetNodeName | the node's name | WAS DisplayName's case mapping for fragments (uppercase "#DOCUMENT-FRAGMENT") with a HostOf special case for shadow roots -- change 3: the fragment-shaped names answer from the classification |
| B19 | GetShadowRoot / GetShadowHost / attachShadow / WrapShadowRoot | the shadow root of a host; the host of a root | structural (facade ShadowRootOf / HostOf) + the bindings shadowModes record (mode only); the two wrapper entry points converged on the one shadow class in S3 (X4) |
| B20 | The slot surface (GetAssignedSlot, CallSlotAssignedNodes) | slot assignment | no source -- honestly unimplemented (assignedSlot null, assignedNodes empty); the recorded platform absence (slot distribution), not a classification conflict; not changed |
| B21 | CallGetElementById | the id lookup's scope | structural (a shadow-root receiver searches its own subtree via the facade HostOf test; otherwise the facade document search) |
| B22 | GetActiveElement / CallElementFromPoint / ElementsFromPoint / GetCurrentScript | document-level services | the PAGE document unconditionally (page focus state, the layout bridge, the script coordinator) -- main-document-bound; X5 evidence (c) |
| B23 | Detached documents (DetachedDocumentState, the island class, DocumentKeyOf / detachedRoots / nodeDocumentKeys) | which document owns this node or object? | bindings-side key records; a detached document object carries NO facade node at all, so the classification has nothing to classify -- X5, below |
| B24 | QS-trace diagnostics (DumpComposedStateForQsTrace, OnDocumentMutatedForQsTrace, CallQuerySelector's trace line) | diagnostics only | mixed raw reads, including a Name == "#document-fragment" test -- trace-only, no product behaviour; not changed |

Engine (layout-engine repository) and rendering (browser repository).

| # | Consumer | Asks | Source trusted |
|---|---|---|---|
| E1 | The BrowserDocument facade itself | the records every consumer reads | four node kinds (Document, Element, Text, Comment); fragments, shadow roots and template contents are Element-kind nodes named #document-fragment / #shadow-root held in the side maps, NEVER children -- so no tree walk reaches shadow content or template contents except by starting inside them |
| E2 | The facade Insert guards | may this node be inserted as a child? | the side maps directly: inserting a shadow root or a template content throws -- the behaviour change 1's fall-through relies on, unchanged |
| E3 | Facade Descendants / GetElementById / IsConnected | tree reachability | Children only (see E1) |
| E4 | HtmlImport | where a template item's children go at import | structural, producer side: routed INTO the contents fragment (facade TemplateContentOf) -- the one deliberate engine entry into template contents, and it writes, never renders |
| E5 | Cascade.Compute (document scope) | the elements to style | Descendants(scope) + Kind == Element: template contents unreachable; shadow content excluded (separate scope, E6) |
| E6 | Cascade.ComputeShadowSubtree | a shadow subtree's styles | called by the view per shadow root (R1) with the shadow root as scope |
| E7 | The engine selector engine (Match / QueryAll) | matching and scoping | Kind == Element tests + Parent walks; ancestor walks stop at a shadow root (its Parent is null), so tree scoping falls out of E1's store discipline; :host / ::slotted are not implemented (recorded in the engine's own comment) |
| E8 | BoxGeneration.Generate + EffectiveChildren | which children render | structural (facade ShadowRootOf): a host generates its shadow children in place of its light children -- with NO slot assignment, so a slot element renders its fallback children (the recorded slot-distribution absence); template contents never reached (E3); a template element boxes as an empty element |
| E9 | DocumentLayout and paint | geometry and paint of boxes | the box tree only -- node-kind blind |
| R1 | BrowserPageView's style collection (browser repo, Rendering) | the shadow subtrees to cascade | structural (facade ShadowRoots + HostOf per root); template contents are never cascaded -- no TemplateContents consumer exists in the view |
| R2 | BrowserPageView hit-testing and the layout-capture snapshot (browser repo, Rendering) | what is at a point; geometry | layout fragments only: template contents have no fragments (never hit; zero rects -- Chrome's unrendered answer); shadow content hit-tests through its boxes |
| T1 | The Checks harness itself | test-side structure reads | facade accessors directly -- test code, not product |

#### Coherence changes (product; Checks section 169, 19 checks)

1. **The insertion funnel composes the classification.** InsertChild's splice test and CallPrepend's splice-count arithmetic read the bindings fragmentIds set alone; the classification's fragment population is tracked fragments PLUS template contents (the facade record). The two answers agreed only because of a producer-maintained invariant -- every script door to a template content (the .content getter, the clone/import carry-overs) registers its id in fragmentIds first, an invariant maintained by three separate sites rather than by the seam (the X3 pattern). For shadow roots the outcomes already coincided (the facade Insert throws, as Chrome throws). Both sites now compute Classify(child) and splice on IsFragment or IsTemplateContent; shadow roots deliberately fall through to the facade rejection, unchanged. Section 169 pins the splice orders (appendChild / insertBefore / replaceChild / prepend, fragment and template-content arguments) and the shadow-root rejection.
2. **The clone and import carry-overs compose the classification, and a shadow root's clone takes the fragment name.** CallCloneNode carried a clone's fragment classification over only when the source id sat in fragmentIds; ImportNodeCore tested fragmentIds or the facade template record; and CloneNodeTree copied the source's store name onto the clone. Measured before the change (probe, this tranche): a shadow root's clone and import read nodeType 1, instanceof Element true, instanceof DocumentFragment false -- an "element" named #shadow-root -- where Chrome produces a DocumentFragment. Both carry-overs now read the source's classification (IsFragment or IsTemplateContent or IsShadowRoot registers the clone in fragmentIds), and CloneNodeTree creates a shadow root's clone under the "#document-fragment" store name. The clone classifies IsFragment (its own HostOf is null -- it does not read as a shadow root), nodeType 11, DocumentFragment identity, children carried. Template-content and fragment clones already classified correctly (the .content door had registered them) and still do.
3. **GetNodeName answers the fragment-shaped names from the classification.** DisplayName uppercases a null/HTML-namespace element's name, so a fragment's nodeName read "#DOCUMENT-FRAGMENT" (measured; Chrome: "#document-fragment"); the shadow-root name came from a separate HostOf special case. GetNodeName now consults the classification: IsShadowRoot answers "#shadow-root"; IsFragment or IsTemplateContent answers "#document-fragment"; everything else keeps DisplayName. No fixture pinned the uppercase form.

Recorded non-changes, with reasons: the structural consumers (B10-B12, B16, B17, B19, B21, E2, E4-E6, E8, R1) read the same facade records Classify reads -- there is no second source to diverge from, so there is nothing to migrate; event dispatch (B13) and slot assignment (B20/E8) are recorded absences owned by their own programmes, not classification incoherence; the trace-only raw reads (B24) carry no product behaviour.

#### X5 -- detached documents: the boundary, recorded as S4's outcome

The consultation's escalation test, applied: a bindings-level distinction resolves X5 only if some bindings record can give the Document brand a truthful receiver population for detached documents. The census evidence says the representation prevents it:

- (a) The facade has exactly ONE Document-kind node, created by the BrowserDocument constructor. No public engine API mints a Document-kind node, so a detached document's tree is rooted at an Element (html) in the same forest; its "document" exists only as bindings-side records (detachedRoots, nodeDocumentKeys, DetachedDocumentState).
- (b) A detached document object is a separate class (NctDetachedDocument, parented on the EventTarget class), created with DetachedDocumentState private data -- it is NOT a Target, so BrandTarget's Document arm, which is classification-driven and requires a Target, rejects it; while InterfaceHasInstance's marker arm (the __nctDetachedDocument marker) answers Document, Node and EventTarget membership TRUE. That asymmetry IS X5, and it is structural: there is no facade node for a classification record to describe.
- (c) The registered Document implementations are not receiver-scoped: CallGetElementById falls back to the facade document search (it searches from the main DocumentNode), GetActiveElement searches the main document and the page focus state, CallElementFromPoint / ElementsFromPoint use the page layout bridge and ignore the receiver, and CallImportNode hardcodes the adopter key "". Handing the island the Document brand would expose main-document answers under a detached receiver -- worse than the island.
- (d) Fabricating a Target over the detached tree's html element gives wrong semantics, not approximate ones: ParentNode children would read head/body rather than [html], and querySelector could never match the documentElement.

The island's own curated surface (nodeType, nodeName, ownerDocument, doctype, documentElement, head, body, title, implementation, scripts, all, readyState; createElement, createElementNS, createTextNode, createComment, createDocumentFragment, importNode, adoptNode, getElementById) serves its own tree correctly -- probe-verified this tranche (its getElementById finds its own element and not the main document's; a node it creates carries ownerDocument === the island). The coherent fix is the managed-model step the consultation reserves for last: the engine grows a creatable Document-kind root, documents from createHTMLDocument / DOMParser receive real document nodes, WrapNode routes Document-kind nodes to the document class, and the main-bound implementations become receiver-scoped. That is a model change, not a bindings distinction, and it is NOT built here; section 169 pins the island's face as it stands (membership trio, nodeType 9, the curated surface present, the registered Document surfaces absent, borrowed Document/Node members throwing TypeError) so the boundary is under regression and any future change to it is deliberate.

#### Template content in the engine -- verified inert, not assumed

Measured on the live page (probe, this tranche; the same faces pinned in section 169): document queries (Polymer's conditional traversal, querySelector, getElementById) do not reach template content; the content's client rect is 0x0 beside a laid-out light-tree element (the template element itself generates one empty box, per E8); a script inside template content does not execute at parse NOR after its content is stamped into the document (40 task pumps); a custom element inside content is not upgraded while inert and upgrades on entry when stamped. The census explains why: no engine or rendering consumer can reach contents (E1/E3/E5/E8/R1/R2); the only deliberate entries are the import routing (E4, writes only) and the bindings' own template redirection (B16/B17), which is the specification's treatment of a template's contents as its content for serialization, text and insertion.

#### Verification

- Checks: defaults 2672 / 0 failures, three-opt-out 2670 / 0, FRAG_INDEX=0 2672 / 0 -- baselines at 5921e6d measured this tranche were 2653 / 2651 / 2653 / ParityChecks 0; section 169's 19 checks are the only additions. ParityChecks exit 0 (no engine change; run as the control).
- Expectations census: 27 of 35 (unchanged from S3) -- the JSON result is byte-identical to the S3 run's, so no expectation moved in either direction. No promotions: S4 changes no prototype surface, so nothing new passes; per the consultation's gating a once-correct expectation regressing would have required investigation -- none did. The eight still failing are S5's list.
- ShadyDOM patch census: byte-identical to the S3 run's census (which carries the four recorded S3-vs-S0 deltas: the Attr row appears; Element loses the focus/blur saves; HTMLElement loses six duplicate saves; HTMLTemplateElement loses the innerHTML save). S4 moves no prototype surface, so no delta was expected and none appeared.
- Kevlar landmarks: the pristine replay's settled line is byte-identical to S3's (1,315 elements, 40 scripts, readyState complete, 0 diagnostics); the instrumented landmarks are identical (1,316 elements, 41 scripts, appChildren 12, def/browse/player landmarks true, DIAGS=0); the QS trace reports REJECT_COUNT=0.
- Evidence classes: the Checks fixtures and the probe are harness evidence on the Checks page model; the kevlar replay is the paired state-qualified capture (pristine + instrumented + QS trace) -- the same classes as S1-S3's gating.

Changed files: src/Nct.Browser.Core/JavaScript/DomBindings.cs (changes 1-3) and src/Nct.Browser.Checks/Program.cs (section 169), this entry, and the capability-map rows S4 moves. No engine change; the user's main checkout untouched.
### Migration step S5 -- Node completeness, the function-table remainder, per-tag identity (2026-12-06)

The consultation's fifth and final migration step. Outcome in one paragraph: Node.prototype is complete (baseURI and the eight utility methods the S0 inventory measured absent, plus the DOCUMENT_POSITION_* constants); the 32 function-table claims at S3's count are homed on their declaring interfaces under their declaring brands, and the ElementFunctions and DocumentFunctions tables are EMPTY -- no wrapper class claims a function its interface does not declare, so the H4 over-claim exception closes; SVGGraphicsElement takes its spec place between SVGElement and SVGAElement (S3's recorded parentage deviation closes) as getBBox's home; per-tag identity lands in full (TagInterfaceByTag covers the whole mapping and every tag class's prototype is adopted as its interface prototype, so getPrototypeOf(div) === HTMLDivElement.prototype and unknown elements take an adopted HTMLUnknownElement class); createComment joins the main document. The expectations census reads 35 of 35 (from 27 of 35): the eight remaining expectations pass and are promoted into Checks section 170 (51 checks). A 66-point three-face probe (NCT vs headless Chrome, same page) reads 66 of 66 identical, from 7 of 66 at this step's baseline. No engine change: the engine submodule stays at 4492a5c; ParityChecks exit 0.

#### Node completeness (Checks section 170)

- baseURI: an own accessor on Node.prototype under the Node brand. The bindings resolve no <base> element anywhere in the codebase, so the value is the current navigation URL -- the source GetDocumentURL reads -- for main-document nodes, and "about:blank" for a detached document's nodes (DocumentKeyOf non-empty). document.baseURI follows through the chain. Nodes of the detached-document island do not reach Node.prototype (the island's class carries its own surface; S4's recorded boundary), so their baseURI is the island's absence, unchanged.
- The utility methods, all on Node.prototype under the Node brand with new implementations: getRootNode (Parent walk; HostOf hops only under { composed: true }), hasChildNodes, isSameNode (wrapper identity), isEqualNode (deep comparison over kind, namespace, name, text data, the attribute map and the child list; the attribute map is the facade's plain snapshot -- the enumeration boundary el.attributes observes), normalize (adjacent text runs merged through the facade's SetText/Remove, empty text nodes removed, over the subtree), compareDocumentPosition (same-tree tree order; Chrome's measured values pinned: siblings 4/2, ancestor 20, descendant 10, self 0, and 37 = DISCONNECTED | IMPLEMENTATION_SPECIFIC | FOLLOWING for disconnected pairs -- cross-tree ordering beyond the disconnected bit is implementation-specific by definition), lookupPrefix / lookupNamespaceURI / isDefaultNamespace (xmlns declaration walks over the node and its element ancestors, with the predefined xml and xmlns namespaces answered directly; the facade stores no per-node prefix, so an element's own prefix is not a source -- declarations are, which is the case page content exercises).
- DOCUMENT_POSITION_* (1/2/4/8/16/32) join the node-type constants on Node and Node.prototype, in InstallNodeConstants' existing defineProperties style.

#### ChildNode (Checks section 170)

before / after / replaceWith are new implementations on the ParentNode pattern: arguments convert as CallAppend converts (nodes, or strings as text nodes); an inclusive-ancestor argument throws; the reference for after/replaceWith is the first following sibling not among the arguments; self-arguments are excluded (el.before(el) is a no-op; el.replaceWith(el) leaves el in place; el.replaceWith() removes el). The insertion arithmetic applies the facade's post-detachment index convention (below). remove reuses CallRemove. Homes: Element.prototype (Element brand), CharacterData.prototype (CharacterData brand) and DocumentType.prototype -- the last bespoke: doctype wrappers are marker objects carrying no Target, so the brand machinery cannot see them; a small marker-validating adapter registers the same four implementations there. Every reachable doctype is parentless (the facade has no doctype node kind; document.doctype is always null; HTML import omits doctype nodes), so the shared implementations' no-op-on-parentless is the correct service; detached-implementation doctypes are the recorded edge. Document and DocumentFragment receivers read the four names absent, Chrome's shape.

One adjacent measured fix, bounded to CallInsertBefore: a same-parent move from before the reference inserted one slot late (facade Insert counts positions after the moved child detaches; [A,B,C].insertBefore(A, C) read [B,C,A] where Chrome reads [B,A,C]). CallInsertBefore now decrements the index for that case; the ChildNode insertions apply the same convention per insertion; section 170 pins both.

#### Text wholeText; Element getAttributeNames and closest

wholeText is an own accessor on Text.prototype under the Text brand: the concatenation of the contiguous text-sibling run (an element or comment sibling breaks the run). getAttributeNames (Element brand) returns the facade snapshot's keys in store order -- the same enumeration el.attributes observes, so namespace attributes under encoded keys do not enumerate, the recorded facade boundary. closest (Element brand) walks self and element ancestors through CallMatches' selector core. getElementsByTagNameNS (Document and Element, length 2) is new: a live collection of a new "tagns" kind whose namespace axis normalizes the store's null to the XHTML URI (an empty namespace argument therefore matches nothing in an HTML document, as in Chrome), with "*" wildcards on both axes and the local-name comparison case-insensitive exactly for XHTML-namespace nodes. DocumentFragment.getElementById (Fragment brand) searches the receiver's own subtree -- for a shadow root, the shadow tree; the document receiver keeps CallGetElementById. SVGSVGElement's NonElementParentNode members are NOT built (no SVGSVGElement home distinct from the graphics chain exists in this step's reach) -- recorded as a remainder, not forced.

#### The function-table remainder (Checks section 170)

All 32 names homed in InstallMigratedMembers group (12), at Chrome's measured lengths: the namespace attribute family (getAttributeNS 2, setAttributeNS 3, hasAttributeNS 2, removeAttributeNS 2, getAttributeNode 1, getAttributeNodeNS 2, setAttributeNode 1, setAttributeNodeNS 1), getBoundingClientRect, getClientRects, attachShadow, insertAdjacentHTML, getElementsByTagName, getElementsByClassName and getAnimations on Element.prototype (Element brand); getBBox on SVGGraphicsElement.prototype (new SvgGraphicsElement brand; the SVGGraphicsElement interface is created in InstallInterfaces and SVGAElement's parent becomes it, and WrapElement routes the graphics tag set -- svg, g, switch, image, path, rect, circle, ellipse, line, polyline, polygon, text, tspan, textPath, use, foreignObject, and the anchor through its own class -- to a dedicated SVGGraphicsElement class spliced onto it); getContext (1) and toDataURL (0) on HTMLCanvasElement.prototype (new HtmlCanvasElement brand; home only -- the context surface they return is unchanged); assignedNodes / assignedElements on HTMLSlotElement.prototype; click on HTMLElement.prototype (HtmlElement brand); requestSubmit / submit / checkValidity / reportValidity on HTMLFormElement.prototype (form does NOT take setCustomValidity -- Chrome has none there); checkValidity / reportValidity / setCustomValidity on each validity interface (input, button, textarea, select, fieldset, output) under its own brand, with the implementations' internal gates widened to match (IsValidityTarget becomes the accessor population plus form; CallSetCustomValidity's gate becomes the accessor population -- fieldset and output receivers now consult the bridge instead of reading the benign default); show / showModal / close on HTMLDialogElement.prototype; setSelectionRange (2) / select on HTMLInputElement.prototype and HTMLTextAreaElement.prototype; ShadowRoot.prototype takes getAnimations inside InstallCustomElements (it runs after InstallInterfaces). The Document family homes on Document.prototype: createElement (1), createElementNS (2), createTextNode (1), createComment (1, new -- the main document's, through the S3 Comment class), createDocumentFragment (0), createAttribute (1), createAttributeNS (2), getElementsByTagName, getElementsByClassName, getElementsByTagNameNS, getAnimations (the document implementation), and adoptNode / hasFocus / getSelection with them -- those three were not census-named, but leaving a three-name residue table would have kept the Document class claiming members off-prototype for no remaining reason; homing them empties the table at the same discipline. getAnimations on Element uses the per-element implementation; on Document the document one; on ShadowRoot the per-node one (a shadow root is Element-kind in the facade's store, so it serves the shadow tree).

With the migrations done, ElementFunctions() and DocumentFunctions() return empty tables (the methods remain only as the classes' now-empty table arguments), and ShadowRootFunctions() empties as well: its getElementById is served by the DocumentFragment.prototype registration through the shadow chain, and its getElementsByTagName / getElementsByClassName were class-table claims ahead of the chain -- Chrome has both absent on shadow roots, and they now read absent. A descriptor-level pin in section 170 confirms the end state: a plain element resolves getElementsByTagName identically to Element.prototype's registered function and carries no own copy.

Recorded scope notes: the implementations keep their internal kind gates as the second line (the S1 pattern -- the brand adapter is the receiver gate). The validity widening changes behaviour on fieldset/output receivers from the benign default to bridge consultation; in the app the bridge answers for those ids as it does for form controls.

#### Per-tag identity (Checks section 170)

TagInterfaceByTag is extended from S2's 27 tags to the full TagInterfaces mapping (audio -> HTMLAudioElement and video -> HTMLVideoElement over the HTMLMediaElement parent; td/th -> HTMLTableCellElement; h1-h6 -> HTMLHeadingElement; ins/del -> HTMLModElement; blockquote/q -> HTMLQuoteElement; tbody/thead/tfoot -> HTMLTableSectionElement; col/colgroup -> HTMLTableColElement; template kept; "script" deliberately excluded -- DS1's dedicated script class owns that population, and a second class claiming the name would fork the prototype the DS machinery splices). InstallElementInterfaces now ADOPTS every tag class's prototype via the S3 AdoptClassPrototype helper (the class prototype object becomes the interface prototype, spec parent set, section 144 rooting), replacing InstallMigratedMembers' splice loop; adopted objects land in tagInterfacePrototypes before any registration reads them, and the templateElementPrototype field is kept in step. HTMLUnknownElement gains a dedicated class, adopted the same way, and WrapElement routes the classification's unknown population to it ahead of the tag arm. Before this step every element reported "[object NctElement]" (probe-measured); now the chain, constructor and @@toStringTag are the tag's interface ([object HTMLDivElement] and so on). The measured set the census and kevlar exercise is pinned in section 170 (div, canvas, span, p, a, template, td, h2, audio, unknown); the mechanism is general over the mapping.

#### Superseded standing pins (updated in place, counts unchanged)

Four standing checks pinned the pre-S5 shapes this step's worklist replaces; each is updated in place with its supersession recorded in its own text: (1) the SVG-geometry check "a non-SVG element reads the defined zero rect" -- getBBox is absent on a non-SVG element now (it homes on SVGGraphicsElement.prototype); (2) section 165's "wholeText remains absent (recorded S1 scope decision)" -- S5 builds wholeText, the pin flips to presence and service; (3) section 139's repair contrast, whose premise was an unmigrated class-table function (getElementsByTagName or click) still repairing onto a customized element -- both names are migrated and the table is empty, so the contrast now pins that a customized element resolves both through the prototypes, identically the registered functions; (4) section 167's "an unrouted element's constructor is HTMLElement" -- every mapped tag routes now; a div's constructor is HTMLDivElement and its immediate prototype is that interface's prototype object.

#### Verification

- Checks: defaults 2723 / 0 failures, three-opt-out 2721 / 0, FRAG_INDEX=0 2723 / 0 -- the baselines at 63d35cc were 2672 / 2670 / 2672; section 170's 51 checks are the only additions, and the four superseded pins above were updated in place (count-neutral). ParityChecks exit 0 (no engine change; run as the control). Certified JSC hash verified in the gates output (EB2ABB0F...DB52).
- Expectations census: 35 of 35 (from 27 of 35 at S4). The eight promotions are pinned in section 170: div.getBBox absent, div.getContext absent, text.click absent, getPrototypeOf(div) === HTMLDivElement.prototype, Element.prototype.getAttributeNS is a function, a patch of Element.prototype.getAttributeNS governs lookup, Document.prototype.createElement is a function, typeof document.createComment is function. No expectation remains failing, so no named remainder carries forward from the census.
- Three-face probe (66 points, NCT vs headless Chrome on one page): 66 of 66 identical, from 7 of 66 at the step's baseline. The points cover the Node faces and constants, the ChildNode homes and behaviours, wholeText, getAttributeNames / closest, the collection homes and liveness, the 32-name presence matrices on six receiver classes (div, text, comment, fragment, canvas, SVG rect), the homed families' own-property homes and Chrome-measured lengths, the SVG chain, the Document creation placement, and per-tag identity. One length was corrected against the live Chrome measurement during the step: setAttributeNodeNS reads length 1 (one required argument), not the 2 the step's working table carried.
- ShadyDOM patch census: a diff against the S0 baseline was EXPECTED at this step (ChildNode arriving natively changes the polyfill's patch landscape) and is exactly accounted. Against the S4 run (byte-identical to S3's), S5's delta is one interface: Element.patched gains [after, before, remove, replaceWith] and Element.added loses the same four plain names -- at S4 the polyfill ADDED its own ChildNode implementations to Element.prototype because the natives were not on the prototype; now it PATCHES the registered natives in place, which is the patchability semantics the migration exists to produce (a native exists, the patch governs lookup, the save machinery composes). Node, CharacterData and DocumentFragment are byte-identical to S4: the polyfill's landscape there already carried its __shady_ entries for getRootNode, the CharacterData ChildNode names and fragment getElementById in the same form whether the native is present or not, so the arrivals change no save there. Against the S0 baseline the cumulative delta is S3's four (the Attr row appears as an empty census object -- the baseline recorded "(interface absent at snapshot)"; Element loses the __shady_native_focus / __shady_native_blur saves; HTMLElement loses the six children/className/innerHTML duplicate saves; HTMLTemplateElement loses the __shady_native_innerHTML save) plus S5's one above. No other interface moved in either comparison.
- Kevlar landmarks: the pristine replay's settled line is identical to S4's (1,315 elements, 40 scripts, readyState complete, 0 diagnostics); the instrumented landmarks are identical (1,316 elements, 41 scripts, appChildren 12, def/browse/player landmarks true, DIAGS=0); the QS trace reports REJECT_COUNT=0.
- Evidence classes: the Checks fixtures and the two probes (faces, census) are harness evidence on the Checks page model; the kevlar replay is the paired state-qualified capture (pristine + instrumented + QS trace) -- the same classes as S1-S4's gating.

#### The migration cluster -- closure summary

S5 is the last step of the interface-exposure migration the S0 inventory opened and the advisor consultation sequenced as S1-S5. The cluster's end state: every DOM member the platform serves is a genuine registered member on its declaring interface's prototype -- real own data or accessor descriptors with Web IDL attributes, correct names and Chrome-measured lengths, receiver validation by brand from private data (never from the prototype chain), one authoritative operation per member per including interface -- and the class static tables that used to claim members wholesale are empty for elements, the document and shadow roots. The census that opened the cluster at 0 of 35 closes at 35 of 35; the faces probe closes at 66 of 66 against headless Chrome; the patch census's final delta is the ChildNode patch-in-place recorded above. What the cluster deliberately did NOT close, each recorded at its own step and still standing: X5 (detached documents are a bindings island whose Document surface cannot be made receiver-truthful without the managed-model step -- a creatable Document-kind root and receiver-scoped Document implementations; S4's boundary, pinned in section 169); X6 (the structural disagreements the S0 inventory recorded as standing); Node-surface service on Attr receivers (Attr wrappers carry an AttrState, not a Target, so Node-branded members reject on them -- the same unmeasured-service class S3 recorded for the event-target surface on Attr instances); SVGSVGElement's NonElementParentNode members (no home distinct from the graphics chain); getAttributeNames / isEqualNode reading the facade's plain attribute snapshot (namespace attributes under encoded keys do not enumerate -- the facade boundary el.attributes also observes); baseURI without <base> resolution (no such resolution exists in the codebase); compareDocumentPosition's cross-tree ordering (implementation-specific by definition) and shadow-tree-including order; and the namespace utilities' declaration-only sources (the facade stores no per-node prefix). None of these is a prototype-surface incoherence of the kind the cluster existed to remove; each is a recorded platform boundary with its own owner or programme.

Changed files: src/Nct.Browser.Core/JavaScript/DomBindings.cs (Node completeness, ChildNode, the group-12 homes, the SVGGraphicsElement level, per-tag adoption, the emptied tables, the validity gate widening, the CallInsertBefore arithmetic) and src/Nct.Browser.Checks/Program.cs (section 170; the four superseded pins updated in place), this entry, and the capability-map rows and exceptions S5 moves. No engine change; the user's main checkout untouched.

## Front-info capture residuals: the nasa.gov WebP encode failure and the WHATWG scripts-stage wedge (2026-12-06)

Diagnosis tranche over the two product failures remaining from the fresh front-info capture run at bfd8e84 (the run's other three failures were closed by section 166). Worktree nct-yt1 at cf64a42; nothing committed in this tranche (the landing follows).

### Defect 1 -- nasa.gov: "Could not encode Webp image." (Checks section 171)

Mechanism (proven end to end). nasa.gov lays out 33,551px tall in this engine (report contentHeight 33550.198). The headless screenshot (App Program.cs, RenderAsync) rasterizes the recorded picture at the full content height and encodes it in the format the file extension names; front-info requests .webp. libwebp refuses any dimension above 16,383 (the WebP canvas limit): a standalone probe on the product's SkiaSharp 3.119.1 encodes a 1280x16383 WebP (38,270 bytes) and returns null at heights 16384 and 33551. SKImage.Encode therefore returned null and Program.cs threw InvalidOperationException("Could not encode Webp image.") -- exit 1, and because the report is written after the screenshot block, the capture produced neither artifact. The same probe measured the JPEG encoder's cap in this Skia build at 65,500 (its own message: "Maximum supported image dimension is 65500 pixels"; past it the failure is a native fatal error, not a null), and PNG encoded the full 33,551px without incident. Chrome's front-info shot for the same page is viewport-only (1280x800 -- capture.py never attempts full height); NCT's full-page capture is the product's own design, so the fix preserves it with a cap rather than switching to viewport shots.

Fix (product layer, so every headless consumer inherits it). New PageScreenshot in Nct.Browser.Rendering: MaxDimension(format) (Webp 16383, Jpeg 65500, otherwise unbounded) and EncodeFullPage(picture, width, contentHeight, format, quality), which caps the raster height at the format's limit, returns the encoded bytes with the encoded height and a Truncated flag, and throws the same "Could not encode {format} image." only on a genuine encode failure at a legal size. The cap also bounds the raster allocation itself. App Program.cs encodes through it; on truncation it writes the note to stderr and appends it to the diagnostics list that lands in the report JSON: "Screenshot: the page is 33551px tall, above the Webp encoder limit of 16383px; the image holds the first 16383px (truncated)." Width stays caller-controlled (a >16383 width is not page-derived; recorded, not handled). The PDF and .skp paths carry no such cap and are untouched.

Fixture: Checks section 171 (4 checks) -- a local page 20,058px tall: the WebP encode succeeds capped at 16,383 with the truncation reported and the result decodes at the capped height; PNG encodes the same page at full height, untruncated.

Acceptance: nasa.gov end to end with the fixed build -- 29.2s wall, clean exit, the WebP artifact at 951,638 bytes decoding at 1280x16383, and the report JSON written with the truncation note in diagnostics.navigation and on stderr. Before the fix the same run exited 1 with neither artifact. The front-info tooling needed no change: the fix is product-side.

Side observation (recorded, not chased): a report-only nasa run on the pre-fix snapshot completed its work and printed its capture line, but the process then did not exit (idle CPU, killed after minutes) -- consistent with the standing recorded limitation on indefinite-script shutdown resilience.

### Defect 2 -- html.spec.whatwg.org: the scripts stage never finishes

The document was captured hermetically (16,074,859 bytes) and replayed from a local server; the wedge reproduced exactly: stages through images complete, "scripts-start", one relayout line, then silence. The page's own scripts were ruled out first: the document carries four (one trivial inline definition block, three small deferred externals -- listener registration only), and the wedge precedes their execution: the busy thread sits in the section 156 pre-script layout checkpoint (RunScriptsAsync -> Relayout -> RelayoutCore -> Cascade.ComputeWithPseudos).

Mechanism (proven; one root pattern at three sites). The engine's selector and layout machinery repeatedly paid O(siblings) or O(document) facade materialization per candidate, on a document with 342,102 elements, 729,927 nodes, and a body with 20,726 children (10,621 elements):

1. Structural pseudo-classes. BrowserSelector.SiblingPosition read parent.Children -- a fresh wrapped array (a registry dictionary lookup per child) plus a full scan -- on every invocation. The cascade's matched-set pass runs it per candidate for every structural-pseudo rule, and the no-key pseudo-only rules (.note > :first-child and kin, ~12 distinct texts across the four author sheets) test all 342,102 elements each. Measured on the real tree: one full structural pass is 241,020,521 wrapped-child visits, and ~12 such rules put a single cascade pass in 10^9-visit territory before the keyed structural rules are counted. The wedged process burned 372 CPU-seconds inside the cascade without finishing it (full-dump stacks: Cascade.ComputeCore -> ComputeMatchedSet -> Matches -> MatchesPseudo -> SiblingPosition -> Node.get_Children -> BrowserDocument.Wrap -> Dictionary.TryGetValue). Ruled out by the same evidence: the deferred scripts' own code (never reached -- the wedge is upstream of script execution); deadlock or lock wait (one thread burning CPU in managed code, all others idle/waiting); an infinite loop inside a single SiblingPosition (finite array iteration; two dumps minutes apart show the same call family progressing); layout geometry (no layout frames on the busy stack -- the cascade matched-set pass is the whole story at dump time). Inferred, not proven: the computation is finite by construction and would presumably have finished in minutes to tens of minutes; it is a complexity blow-up, not a hang.
2. Sibling combinators. MatchCore's +/~ branch made the same Children materialization plus a linear self-scan (string id comparisons) per candidate. A per-rule timing probe replicating ComputeCore's matched-set pass over the real document and sheets (705 rules after the media filter, 599 distinct) measured the pass at 300,610ms with part 1 fixed: the top of the table was entirely sibling-combinator rules -- the six ".X > .self-link:first-child + *" rules at 24.9-33.6s each (~170s combined; no index key, so 342,102 candidates each), ".dfn-panel > * + p" 15.2s, ".mdn-anno > .feature > p + p" 14.4s, ".mdn-anno > .feature > .support + div" 10.3s, the "dd dl + p" / "dd table + p" family at 10.5-12.1s each.
3. Control metrics. With parts 1+2 fixed, the checkpoint advanced into box generation and stalled again (stack: BoxGeneration.Build -> BrowserPageView.GetControlMetrics -> BrowserDocument.Descendants -> Wrap). GetControlMetrics resolved its node with a full Descendants scan per call; the document carries 1,207 form controls (1,064 buttons, 106 inputs, 18 selects, 19 textareas) -- 1,207 full 730k-node walks.

Fixes (engine, plus one host call site; semantics preserved exactly, including the historical fallbacks):

- BrowserDocument.SiblingPositionOf(node, ofType): positions are computed from one pass over the parent's tree children (the tree store's child data read directly -- no Wrap, no wrapper array), cached per node id in a table invalidated by StructuralVersion -- the exact key, since positions depend only on tree structure (attribute and text changes cannot move a position). Parentless -> (1, 1); a node that is not an element child of its parent -> (1, max(counted siblings, 1)), the of-type count from the same-name counts of the same pass -- the per-call computation's answers, kept. BrowserSelector.SiblingPosition delegates to it.
- BrowserDocument.ElementSiblingContext(node): the node's element-sibling id list with its own 0-based place among them, or null when it has no parent or is not an element child -- from the same version-keyed fill (FillSiblingData). MatchCore's sibling branch walks that list, wrapping each tested sibling through FindNodeById; the element-only list plus the cached index reproduce the old scan's semantics (text nodes never counted; not-found -> no match).
- BrowserDocument.FindNodeById(id): the public O(1) live-node lookup (tree store TryGet + the wrapper registry). BrowserPageView.GetControlMetrics uses it instead of the Descendants scan.

Measured effect (the same probe, final tree): the matched-set pass over the WHATWG document and its sheets takes 19,848ms -- from 300,610ms with part 1 alone, and from a pre-fix state whose total was never measurable because the pass did not complete. The self-link rules fall to ~250ms each; no sibling-combinator rule remains in the top 25, whose head is now ordinary unkeyed full-walk rules at 200-725ms each (~0.5-2us per candidate over 342,102 candidates).

Acceptance, and its honest limit. Local replay with the fixed build: fetch 134ms, parse 2,958ms, styles 3,436ms, published 3,687ms, images 4,055ms, scripts-start 4,205ms -- and the scripts stage, the stage that never finished, completes at 125,790ms elapsed. Later stack samples show ordinary progress: box generation, then deep block layout with text measurement. The end-to-end headless capture does NOT complete on this rig: during the post-navigation capture passes the process died with "Insufficient memory to continue the execution of the program." (stderr; working set ~7.1GB observed; total wall 1,319.7s, including ~4 minutes of dump-collection freezes this diagnosis imposed). So the wedge is fixed and the page's own scripts run, but a full capture of this 342,102-element document exhausts memory in the capture phase, and the front-info harness's 150s timeout would still fail the site -- now on layout throughput and memory (the wider responsiveness programme's recorded territory), not on a stall in the scripts stage. The memory mechanism was not established in this tranche -- locus and symptom only (growth across repeated full-document passes; the checkpoint relayout inside the scripts stage fits, a later capture pass does not) -- and is recorded as the bounded unknown. The live URL was not re-run: the replay is byte-identical to the captured live document and would reach the same capture phase.

Follow-ups recorded, not built: the engine's TypeScript port has the same facade shape in both selector paths (its structural-pseudo and sibling-combinator code read the same per-call children materialization); BrowserDocument.GetElementById answers by Descendants scan per call (the DOM API surface -- not indicted by this evidence); HasMatch's sibling space iterates facade Children (no :has appears in these sheets; same pattern, unmeasured); a >16383 screenshot width is not page-derived and stays caller-controlled.

### Verification

- Checks: defaults 2727 / 0 failures, three-opt-out 2725 / 0, FRAG_INDEX=0 2727 / 0 -- the baselines at cf64a42 were 2723 / 2721 / 2723; section 171's 4 checks are the only additions. ParityChecks exit 0 (its pseudo-class selector checks cover both selector changes, and its structural-pseudo pins at lines 156-163 hold). Certified JSC hash verified in the gates output (EB2ABB0F...DB52). The gates were run on the final tree (both engine fixes, the control-metrics call site, PageScreenshot, section 171).
- Measurement-integrity note: the first post-fix-2 probe run silently measured the pre-fix-2 binary -- its build had failed on output DLLs locked by the still-running first probe (MSB3027/MSB3021), and the run proceeded with the stale exe, reporting 257,535ms. The corrected re-run is the 19,848ms figure above; the stale run stands as a second sample of the fix-1-only state, consistent with the first probe's 300,610ms under contention.
- Changed files: engine -- csharp/Nct.Layout/Browser/BrowserDocument.cs (SiblingPositionOf, the shared sibling fill, ElementSiblingContext, FindNodeById), csharp/Nct.Layout/Browser/Selectors.cs (SiblingPosition delegation; the MatchCore sibling walk); browser -- src/Nct.Browser.Rendering/PageScreenshot.cs (new), src/Nct.Browser.App/Platforms/Windows/Program.cs (the screenshot encode through PageScreenshot; the truncation note to stderr and the report diagnostics), src/Nct.Browser.Rendering/BrowserPageView.cs (GetControlMetrics via FindNodeById), src/Nct.Browser.Checks/Program.cs (section 171), this entry. No front-info tooling change (the Defect 1 fix is product-side). The user's main checkout untouched.

## Screenshot mode: viewport capture joins the headless facility (Checks section 172, 2026-12-06)

Context. The front-info comparison pairs NCT screenshots with Chrome's, but the two sides framed the page differently: capture.py's Chrome shots are viewport-only (1280x800 -- Page.captureScreenshot without captureBeyondViewport), while the NCT headless screenshot rasterized the full content height (section 171 preserved that design with an encode cap when the mismatch surfaced as the nasa.gov failure). The corrective sequence (advisor-directed, after the first publish) closes the framing gap on the NCT side: the headless facility gains an explicit screenshot mode, and the front-info scripts capture both engines in viewport mode from a shared configuration.

Product change. ScreenshotMode (FullDocument = 0, Viewport = 1) lives in Nct.Browser.Rendering, next to PageScreenshot. LaunchOptions gains a ScreenshotMode property defaulting to FullDocument, so every existing caller -- the app, the layout-compare harness, the probes -- captures exactly what it captured before; --screenshot-mode viewport|full-document parses through PageScreenshot.ParseMode, which throws ArgumentException on any other value (the launch fails loudly with usage, exit 1; there is no silent default), and --screenshot-mode without --headless is rejected like the other capture options. In Program.cs RenderAsync the screenshot branch selects on the mode: FullDocument keeps the section 171 EncodeFullPage path unchanged (caps and the truncation note as before); Viewport calls the new PageScreenshot.EncodeViewport(picture, width, viewportHeight, format, quality) with the layout viewport (options.Width x options.Height -- the size the page was laid out at). EncodeViewport paints the recorded picture into a viewport-sized bitmap: the raster itself is 1280x800, the canvas clips the rest of the page away, no full-document raster is allocated, and nothing is cropped or resized after the fact. The .skp and PDF outputs are unaffected (they remain full-page artifacts by design).

Fixture: Checks section 172 (8 checks) -- the enum default is FullDocument; ParseMode accepts both names and rejects a third; on a local page 3,050px tall the viewport encode yields exactly 1280x800 as PNG and as WebP, the PNG's centre pixel is the fixture's top band colour (the image shows the top of the page), and the full-document encode of the same picture still yields the full 3,050px height untruncated.

### Verification

- Checks: defaults 2735 / 0 failures -- the baseline at f9867af was 2727; section 172's 8 checks are the only additions. ParityChecks exit 0 (no engine change; run as the control). Certified JSC hash verified in the gates output (EB2ABB0F...DB52). The gates ran on the final tree with explicit worktree paths (C:\dev\nct-yt1).
- Changed files: src/Nct.Browser.Rendering/PageScreenshot.cs (ScreenshotMode, ParseMode, EncodeViewport), src/Nct.Browser.App/LaunchOptions.cs (the ScreenshotMode property, --screenshot-mode, usage), src/Nct.Browser.App/Platforms/Windows/Program.cs (the mode branch in RenderAsync), src/Nct.Browser.Checks/Program.cs (section 172), this entry. The front-info script half of stage B (capture_config.py; --screenshot-mode in both capture scripts) lands separately in the front-info commit that follows. The user's main checkout untouched.

## Website access: the standing position, the Microsoft classification, and the simple-first reprioritisation (2026-12-06)

Three records from the front-info corrective sequence, none of them a code change: the position the programme takes on website refusals, the first classification made under it, and the order in which the geometry backlog is worked from here.

### The standing position

The user's position, recorded 2026-12-06: "NCT makes requests that are correct and complete for a browser, and identifies itself honestly. Every refusal that traces to our incorrectness gets fixed; refusals that remain are recorded as access limitations, not engineered around." The reservation is part of the position, not a footnote to it: this is the goal for now -- the no-impersonation line is current policy, not a permanent vow, and it reopens on evidence that ordinary users are being refused ordinary sites. The Microsoft classification below is the first thing judged against this position.

### The Microsoft classification (2026-12-06 diagnostic)

microsoft.com serves NCT a block page, and the refusal is the server's, not ours. The diagnostic (bounded, standalone): in the morning capture run, the first-publish run and three repeats on 2026-12-06, microsoft.com answered NCT with Microsoft's own block page, delivered over its Akamai edge with HTTP 200 -- a persistent, server-issued refusal, stable across the day. The discriminator is not the user-agent string: curl from the same host was refused identically carrying NCT's UA, Chrome's exact UA and curl's default UA, so the UA is positively excluded. No evidence of an NCT request defect surfaced (the requests are correct and complete for a browser, and the refusal precedes any rendering question). What the server actually keys on was not determined: the untested set is the TLS fingerprint and the protocol/header profile, neither observable from the captures taken. Under the standing position the outcome is recorded as an access limitation, not engineered around: no impersonation, no header forgery, no workaround. Corpus disposition is pending the user's decision; microsoft.com stays in the corpus, in the rich group, until that decision lands.

### Simple-first reprioritisation

The geometry backlog is worked simple-first, by common causes across a group rather than site by site. Group A (document-centred) goes first, and inside it the five foundational sites -- Wikipedia, Hacker News, kernel.org, arXiv, Project Gutenberg -- before the rest of the group (GNU, SQLite); then the rich group; then the application group. The kevlar/YouTube comparison anchor is retained as the regression reference throughout. No site-specific exceptions: a fix lands as a mechanism, or it does not land. The corpus itself now carries the grouping (front-info/sites.json, a group field -- document / rich / application -- with the array order as the presentation order), and the published comparisons page shows the three groups under their own headings.

## Stylesheet-relative @font-face resolution (Checks section 173, 2026-12-06)

Context. Step 2 of the simple-first geometry stage works the census's clusters in backlog order; K2 (block/text height accumulation, ~970 own-size boxes across the five foundational sites) is first. The census left K2's mechanism split open -- line-height vs margin collapse vs padding vs text measurement. The fixture reduction came first, per the stage's method: three local pages through the controlled instrument. A local-font battery (line-height normal and explicit, inline rects, a padded table cell, sibling margin collapse, parent/first-child collapse-through) matches Chrome exactly, and a self-hosted-font page matches exactly once its font loads -- line-height computation, margin collapse, padding, and text measurement/line-breaking are each refuted as causes. The kernel.org-shaped fixture (a sheet at theme/css/main.css declaring @font-face sources at ../fonts/*.woff2, the Font-Squirrel pattern, with the real kernel.org font files) reproduces the census signature exactly: the table-cell link measures 17px tall in NCT vs 23 in Chrome, the heading 55 vs 73, while an inline-<style> control face on the same page loads and matches. NCT's debug log shows why: the external faces fail with HTTP 404 and the inline one registers. The stylesheet-relative URLs return 200; the document-relative resolution 404s.

Product change. A fetched stylesheet's relative URLs now resolve against the stylesheet itself, per CSS. The engine's CssStylesheet gains BaseUri (the URL the sheet was fetched from; null for inline and built sheets), stamped by a new CssStylesheetParser.Parse(css, baseUri) overload. The browser stamps it at every fetched-sheet parse site (initial collection in both regimes, the dynamic-stylesheet path, child-frame sheets) and CollectFontFacesAsync resolves each @font-face source against its declaring sheet's BaseUri, falling back to the document URL for inline sheets. No other resolution changes: the Font Loading API's FontFace constructor keeps the document base, as specified.

Fixture: Checks section 173 (6 checks) -- a fetcher serving the kernel.org shape (sheet in /theme/css/, the font served only at /theme/fonts/, the document-relative path a 404, every requested path recorded): the external face reaches document.fonts status loaded, the font is requested at the stylesheet-relative path and never at the document-relative one, no @font-face diagnostic is recorded, the loaded face's text measures with the face's own metric, and an inline relative-source control still resolves against the document and measures identically.

### Verification

- Checks: defaults 2741 / 0 failures -- the baseline was 2735; section 173's 6 checks are the only additions. ParityChecks exit 0 (the engine change is additive: a new property and a Parse overload). Certified JSC hash verified in the build output (EB2ABB0F...DB52). Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean (the known AbortSignal.timeout flake did not fire).
- Kevlar anchor: bb-replay on the captured pair, rebuilt against this tree -- pass completes with 0 diagnostics, settled state {ytd-app defined: true, scripts: 40, readyState: complete, elements: 1315}, identical to the last recorded state.
- Re-measurement: snapshot 20261207-020829-a594ccb6 (browser fbed08f, engine 917632d, dirty=false) published via tools\refresh-shortcuts.ps1 from the worktree; the six census URLs re-run with the census instrument settings (raw outputs in C:\dev\sf-census2 on the rig). Before/after on one consistent recomputation from the two compare files (paired / within-tolerance / median edge error / height-exact / boxes with |dh| > 1): Wikipedia 1117/20/490.95/914/197 -> 1117/19/325.29/913/198; HN 706/3/173.17/666/40 -> identical (verdict invalid in both runs, as at census); kernel.org 265/0/56/11/251 -> 265/0/117/116/149; arXiv 351/0/26.94/332/18 -> 351/1/26.94/333/18; Gutenberg 333/3/219.49/171/158 -> identical; sqlite 103/1/81.44/74/29 -> identical. Reading: kernel's own-size error collapses (height-exact up tenfold; median |dw| 2.44 -> 0.45) while its median |dy| rises 54 -> 111 -- with the font component gone, kernel's position error is the unmasked K5 margin accumulation, and within-tolerance stays 0 there until K5 lands (every box still carries the 8px body offset). arXiv's 404s are gone and its faces register from their stylesheet-relative URLs, but its heights ride on explicit line-heights, so its measures do not move. Gutenberg does not move at all and attempts no Open Sans fetch during its capture: its @font-face rules never reach the fetch stage, a separate mechanism recorded in investigation (h) as the next K2 tranche's first fixture question. Wikipedia's median improvement is indicative only (the Main Page's content rotates between captures). Fixture re-run after the fix: the kernel-shaped fixture's cell link and heading now match Chrome exactly (23 and 73); the local-font battery and the self-hosted page remain exact.
- Changed files: engine 917632d (csharp/Nct.Layout/Browser/Cascade.cs -- CssStylesheet.BaseUri; csharp/Nct.Layout/Browser/CssStylesheetParser.cs -- the Parse overload); browser fbed08f (external/nct-layout-engine pointer, src/Nct.Browser.Rendering/BrowserPageView.cs -- the fetched-sheet parse stamps and the sheet-carrying font collection, src/Nct.Browser.Checks/Program.cs -- section 173 and its fetcher), this entry and the investigation (h) addendum. The user's main checkout untouched.

## Unimplemented display values dropped; flow-root implemented (Checks section 174, 2026-12-06)

Context. Step 2 of the simple-first geometry stage, K2 tranche 2: the two questions tranche 1 left open. (A) Gutenberg: the tranche-1 premise -- @font-face rules that never reach the fetch stage -- does not survive inspection of the delivery. Gutenberg serves no @font-face at all (one linked sheet, gutenberg-globals.css, 849 rules; no @import, no inline styles, no font-service links); Open Sans exists only as the first name of the :root font-family stack, and no faces exist to fetch. An isolated fixture with the sheet's exact :root and body rules matches Chrome element for element, so the font mechanism is correct and the mass decomposes elsewhere: the card titles are display:-webkit-box with -webkit-line-clamp:3 (Chrome clamps to 3 lines, 57px; NCT implements neither, so the title wraps in full, 195px -- a missing feature, transferred out of K2), and the slogan pair is sized by clamp(), which the engine's value layer does not implement (CssValues documents min()/max()/clamp() as not part of the type; fixture-pinned: NCT 17.6px against Chrome 38.7px on the reduced rule -- also transferred, implementation shape recorded in investigation (h)). (B) Wikipedia: the dominant signature in its 451-box mass is the ten .mp-h2 headings at dh -5.32 each. Delta-debugging the real load.php bundle against a fixture carrying the real ancestor chain isolated the interacting pair -- the skinning rule .mw-heading,h1,h2,...{display:flow-root} and the headings' line-height:1.375 rule -- and declaration-level reduction pinned display:flow-root alone as the trigger (display:run-in and any unknown value reproduce identically; rule order is irrelevant).

Product change. Box generation's kind table defaulted every display value it did not recognize to an inline box, so a flow-root heading laid out as an inline box: height from font metrics alone, the block's line-height never applied. The engine now treats a display value it does not implement as an invalid declaration, per CSS error handling: the cascade drops it at offer time (CssSupports.IsImplementedDisplayValue is the registry test), so the next declaration in the cascade -- typically the UA sheet's -- stands. flow-root itself is implemented as the block box it is (the BoxGeneration kind table; the @supports registry gains the value, so @supports (display: flow-root) now applies). The two-value display syntax (block flow-root, inline flex, ...) normalizes to its legacy single-keyword form at the same seam (CssSupports.NormalizeDisplayValue). A display value arriving through var() is judged after substitution on the same rule; there the UA declaration has already lost the winner competition, so an unimplemented result takes the initial value instead -- a recorded approximation in the code comment. The drop rule is display-only: display is where an unimplemented value was being silently reinterpreted instead of dropped.

Fixture: Checks section 174 (10 checks) -- cascade-level: flow-root computes to flow-root; run-in and an unknown value on a div drop to the UA block; an unknown value on a span drops (no UA display); block flow-root normalizes to flow-root; inline flow-root normalizes to inline-block; @supports (display: flow-root) applies. Layout-level (a served fixture page, heights read back through getBoundingClientRect): a flow-root h2, a run-in div and a banana div at font-size 20px / line-height 2 each measure 40px, the block height. Section 128's unimplemented-value example moves from flow-root to run-in, flow-root being implemented now.

### Verification

- Checks: defaults 2751 / 0 failures -- the baseline was 2741; section 174's 10 checks are the only additions, plus section 128's one edited example. ParityChecks exit 0. Certified JSC hash verified (EB2ABB0F...DB52). Gates ran with explicit worktree paths (C:\\dev\\nct-yt1), build and run as separate steps, first attempt clean (the known AbortSignal.timeout flake did not fire).
- Kevlar anchor: bb-replay on the captured pair, rebuilt against this tree -- pass completes with 0 diagnostics, settled state {ytd-app defined: true, scripts: 40, readyState: complete, elements: 1315}, identical to the last recorded state.
- Re-measurement: snapshot 20261207-030522-b428b2f2 published via tools\\refresh-shortcuts.ps1 from the worktree (browser 60511f8, engine 917632d, dirty=true -- the engine changes were uncommitted at measurement time; the code measured is the code gated); Wikipedia, kernel.org and Gutenberg re-run with the census instrument settings (raw outputs in C:\\dev\\sf-census3 on the rig). Wikipedia's ten H2 boxes: dh -5.37 -> +0.03 each (H2 boxes with |dh| > 1: 10 -> 0); page height-exact 908 -> 919 (the Main Page rotates between captures, so page-level medians are not compared). kernel.org, the no-regression control, is unchanged in every measure; Gutenberg is unchanged in every paired measure (its -webkit-box spans were inline boxes before the change and are dropped-to-inline after it -- the same geometry until line-clamp exists).
- Changed files: engine fc31da0 (csharp/Nct.Layout/Browser/CssSupports.cs -- flow-root in the registry, two-value normalization, the implemented-value test; csharp/Nct.Layout/Browser/Cascade.cs -- the offer-time drop and the post-substitution judgement; csharp/Nct.Layout/Browser/BoxGeneration.cs -- flow-root in the kind table); browser bab51fa (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 174 and the section 128 example), this entry and the investigation (h) addendum. The user's main checkout untouched.


## img width/height attributes reach the cascade as presentational hints (Checks section 175, 2026-12-06)

Context. Step 2 of the simple-first geometry stage, cluster K1 (replaced-element intrinsic sizing), signature 1: the uniform overscale. Fixture reduction (local pages through the controlled instrument, one sizing input varied at a time, snapshot 20261207-030943) proved the mechanism before any code moved: an img with width/height attributes and a 960x640 natural size laid out at 960x640 in NCT against Chrome's 400x267; the same with srcset (single 2x candidate, or a picture source) -- NCT always took the loaded file's natural size. The cascade's presentational-hints block mapped the width/height attributes to CSS only for td/th/table/col; img was absent from the list, and layout's img branch preferred the host's intrinsic size whenever one existed. The fixtures also proved plain hints are the COMPLETE mechanism: with both attributes present, both dimensions are specified and no ratio derivation ever runs (Chrome keeps an attribute height under a CSS width -- 200x267, not a re-derived 200x133); with one attribute, Chrome derives the other from the natural ratio, which the existing layout derivation already did (a width-only case matched to 0.01 px once the hint landed). No aspect-ratio-from-attributes plumbing was needed. Census share: all 21 Wikipedia boxes.

Product change. img joins the dimension-hint tag list in the cascade (engine Cascade.cs): the width/height attributes are offered as width/height presentational hints at the established hint position (below every author rule, above UA defaults). Nothing else changes -- BoxGeneration's attribute fallback for unloaded images and the layout ratio derivations already behaved correctly once the attributes reached the computed style.

Fixture: Checks section 175 (5 checks) -- cascade-level: an img's attributes compute to px width/height; a CSS width overrides the width hint while the height hint stands. Layout-level (a served fixture page through a fetcher that also supplies exact-size PNGs): an attributed img measures at its attributes (400x267 against a 960x640 file), and under a CSS width of 200 the height stays the attribute's 267.

### Verification

- Checks: defaults 2756 / 0 failures -- the baseline was 2751; section 175's 5 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Changed files: engine 9b17231 (csharp/Nct.Layout/Browser/Cascade.cs -- img in the dimension-hint list); browser 274d6a3 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 175 and the shared K1 fetcher), the investigation (h) K1 addendum and the section 175-179 entries. The user's main checkout untouched.

## Replaced-element ratio transfer and the aspect-ratio property (Checks section 176, 2026-12-06)

Context. Cluster K1, signature 2 (width-only blowout where CSS fixes the height) plus the replaced half of the aspect-ratio case. Fixtures: a 576x360 image under CSS height:120px, width:auto measured 576x120 in NCT against Chrome's 192x120 -- the width direction never derived through the ratio (the height direction did); a viewBox-only SVG img under height:39px measured 300x39 against Chrome's 86.67x39, the same mechanism (the rasterizer's 300x150-fitted intrinsic size is the ratio source). And the aspect-ratio property existed nowhere in the engine: a replaced box with width:86px and aspect-ratio:2/3 measured 86x43 (natural ratio) against Chrome's 86x129; height:60px with the ratio measured the natural width against Chrome's derived 40; the ratio alone transferred nothing. Census share: the Gutenberg and arXiv logos (2-3 of the 42); the property itself is the same sizing-algorithm family and interacts with the transfer (the height-only case), so it landed in the same section.

Product change. DocumentLayout gains the effective-ratio rule: aspect-ratio parses as auto and/or a ratio in any order; auto && <ratio> defers to the natural ratio when one exists, a bare specified ratio replaces it, invalid values yield no ratio. The definite-height computation is hoisted above the width resolution; a replaced box with a definite height and no specified width derives its width through the effective ratio (a style ratio transfers between the box-sizing-selected boxes, the natural ratio between content boxes) before falling back to the intrinsic width or 300; the height derivation runs through the same effective ratio, the legacy formula preserved as its fallback. Form controls other than image buttons have no intrinsic ratio and are excluded from both derivations.

Fixture: Checks section 176 (6 checks, served page, rects read back after the images decode and a relayout -- the layout snapshot the JS bridge reads predates image decoding otherwise): 576x360 at height 120 -> 192x120; 300x134 at height 39 -> 87.31x39; width 86 + ratio -> 86x129; height 60 + ratio -> 40x60; ratio alone on a 200x100 file -> 200x300; viewBox-only SVG at height 39 -> 86.67x39.

### Verification

- Checks: defaults 2762 / 0 failures -- the baseline was 2756; section 176's 6 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps; the first gate attempt failed on the harness fact recorded in the Fixture line (rects read from the pre-decode snapshot), the section was corrected to poll the decoded-image count and relayout before measuring, and the re-run was clean.
- Changed files: engine bd2f660 (csharp/Nct.Layout/Browser/DocumentLayout.cs -- the effective-ratio helper, the hoisted definite height, both transfer directions); browser cb1351d (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 176 and the fetcher's 176 routes), the investigation (h) K1 addendum and the section 175-179 entries. The user's main checkout untouched.

## aspect-ratio on non-replaced boxes; the replaced-height derivation gated to replaced boxes (Checks section 177, 2026-12-06)

Context. Cluster K1's transferred case: Gutenberg's 14 cover images. The ratio is not on the img -- it is on the container div (.cover_img { width:100%; aspect-ratio:2/3 }), and the img inside is width/height:100%. Fixtures pinned the block semantics against Chrome: an empty 86-wide ratio div measures 86x129 (NCT produced no box at all); a ratio div wrapping a 100%x100% img measures 133 (img 129 + the line strut; NCT 47); a one-line ratio div measures its ratio height; a definite-height ratio div in a 1280 container measures 60 wide, not 1280 (the width derives through the ratio); six lines of text in a 16/9 div keep the content height (108 > 67.5 -- the ratio height is a preference, content grows past it); min-height clamps after the ratio. Building the section also exposed a defect in section 176's height derivation: it ran for any box carrying a style ratio, so a plain block's content height was REPLACED by the transferred height (a 150 px child inside a 120 px 16/9 block measured 67.5); the derivation is a replaced-element rule and is now gated to replaced boxes.

Product change. DocumentLayout: for a non-replaced box with a specified aspect-ratio and an auto height, the ratio height (used width over ratio) is computed as the preferred height -- the final height selection takes max(ratio height, content height) with min/max clamping after, exactly as fixtures pinned -- and the ratio height counts as definite for children's percentage heights (the cover img's height:100% resolves against it). A plain block with a definite height and an auto width derives its width through the ratio instead of filling its container. The section-176 replaced-height derivation is gated on the box being replaced (intrinsic size, control, or SVG viewport present).

Fixture: Checks section 177 (6 checks, served page): the empty ratio div at 86x129; the cover shape (frame 129-136, img exactly 86x129); height 90 + ratio -> 60x90; content at 150 grows the box to 150; content at 40 leaves the ratio height 67.5.

### Verification

- Checks: defaults 2768 / 0 failures -- the baseline was 2762; section 177's 6 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps; the first attempt failed the growth check (150 px content measuring 67.5), which is how the section-176 derivation leak above was found and gated.
- Changed files: engine 054efd0 (csharp/Nct.Layout/Browser/DocumentLayout.cs -- the block ratio terms and the replaced gate); browser 2278908 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 177 and the fetcher's 177 routes), the investigation (h) K1 addendum and the section 175-179 entries. The user's main checkout untouched.

## The ex length unit (Checks section 178, 2026-12-06)

Context. Cluster K1, signature 3 -- refuted as an SVG sizing defect. The sqlite sponsors are raster images built by an inline script (no dimension attributes, order randomized per load); NCT's census heights were exactly the natural-ratio heights and Chrome's were the natural heights plus ~14.3 px on both axes: twice 1ex of padding (.onesponsor a img { width:200px; padding:1ex }), which NCT dropped because the ex unit did not exist -- CssLengthUnit had no Ex, so 1ex failed to parse and the length resolved to nothing. Fixture: a 200px-wide image with padding:1ex measured 214.31 wide in Chrome, 200 in NCT; the delta is twice the 16 px font's x-height (0.4472 ratio), on both axes.

Product change. The unit is implemented the way ch already was: CssLengthUnit gains Ex (appended, so calc term indexing by unit value is unchanged) in the parse suffix table, the Resolve switch and the calc scanner; CssLengthContext carries ExSize beside ChSize; ITextMeasurer gains a default XHeight (null -- an ex length then resolves to unset, the treatment ch gets without a measured context); DocumentLayout's length context measures and caches the x-height through the measurer beside the "0" advance; the host's HarfBuzz measurer supplies it from Skia font metrics, with the CSS half-em fallback when a font carries no x-height.

Fixture: Checks section 178 (6 checks) -- unit-level: calc 2ex and plain 1.5ex resolve against a context x-height of 7 (14 and 10.5); ex without a measured x-height is unset. Layout-level (served page): padding:1ex on a 200x100 image adds the same total on both axes (twice the x-height, in the measured band), and width:10ex uses the same x-height (five times the 2ex padding total).

### Verification

- Checks: defaults 2774 / 0 failures -- the baseline was 2768; section 178's 6 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps. (One gate attempt before this one failed at build because the Checks section landed ahead of the engine patch in the same working session; the re-run with both applied was clean.)
- Kevlar anchor: bb-replay on the captured pair, rebuilt against this tree -- pass completes with 0 diagnostics, settled state {elements: 1315}, identical to the last recorded state.
- Changed files: engine a794014 (csharp/Nct.Layout/Browser/CssValues.cs -- the Ex unit end to end; csharp/Nct.Layout/Browser/TextMeasurement.cs -- ITextMeasurer.XHeight; csharp/Nct.Layout/Browser/DocumentLayout.cs -- the context threading); browser 56fae76 (external/nct-layout-engine pointer, src/Nct.Browser.Rendering/HarfBuzzTextMeasurer.cs -- the Skia x-height, src/Nct.Browser.Checks/Program.cs -- section 178 and the fetcher's 178 routes), the investigation (h) K1 addendum and the section 175-179 entries. The user's main checkout untouched.

## Picture dimension hints follow source selection (Checks section 179, 2026-12-06)

Context. Found by the K1 re-measurement: Wikipedia's two footer buttons were the only Wikipedia own-size boxes left after sections 175-178 (25x25 against Chrome's 88x31 and 84x29). The markup is a picture whose source carries media (min-width: 500px), an SVG srcset, and width/height 88x31 (84x29), over an img whose own attributes say 25x25 for the compact fallback. Five probes through the instrument separated selection from hints: with no img attributes, NCT sized from the SELECTED image's natural size (176x62 on the probe's wide PNG) -- the host's source selection already works; what never reached the cascade was the selected source's dimension attributes. Chrome's rule, probe-pinned: a selected source carrying either attribute displaces the img's pair wholesale (a dimension the source lacks stays auto -- a width-only source gives 88 wide with the height derived from the natural ratio, not the img's height attribute); a selected source carrying neither leaves the img's pair standing; a source whose media fails is not selected.

Product change. The cascade's img dimension hints (section 175) now resolve through the picture: for an img whose parent is a picture, the first preceding source whose media matches the computation's media context and which carries a srcset is the selected source for hint purposes; if it carries a width or height attribute, its pair replaces the img's pair (each absent dimension staying auto), otherwise the img's own attributes stand. The cascade mirrors selection on the two inputs it can see (media, srcset presence); the host's file selection additionally weighs the source type and candidate validity -- a recorded divergence for sources the host would pass over on those grounds.

Fixture: Checks section 179 (5 checks, served page): the Wikipedia shape -> 88x31; media-failing source -> the img's 25x25; no img attributes -> 88x31; width-only source -> 88x31 (height from the natural ratio); attributeless source -> the img's 25x25.

### Verification

- Checks: defaults 2779 / 0 failures -- the baseline was 2774; section 179's 5 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Kevlar anchor: bb-replay on the captured pair, rebuilt against this tree -- pass completes with 0 diagnostics, settled state {elements: 1315}, identical to the last recorded state.
- Re-measurement: snapshot 20261207-050225-977dbe03 published via tools\refresh-shortcuts.ps1 from the worktree (browser 53d2831, engine f3cb960, dirty=false); Wikipedia, Gutenberg, arXiv and sqlite re-run with the census instrument settings (raw outputs in C:\dev\sf-census-k1-final on the rig). Own-size IMG/SVG boxes: Wikipedia 21 -> 0, Gutenberg 15 -> 0, arXiv 1 -> 0, sqlite 4 -> 2 paired rows that are the sponsors' random-order artifact (as a multiset the sponsor heights are exact: NCT {54.7, 58.0, 62.0, 91.3, 101} = Chrome's). The five picture probes match Chrome exactly, and the full K1 fixture suite matches within 0.01 px on every case except the recorded remainder (a bare viewBox-only SVG img: Chrome fills the container width, NCT gives the 300x150-based default -- the intrinsic contract cannot yet express ratio-only; investigation (h) K1 addendum).
- Changed files: engine f3cb960 (csharp/Nct.Layout/Browser/Cascade.cs -- picture hint resolution); browser 53d2831 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 179 and the fetcher's 179 routes), the investigation (h) K1 addendum and the section 175-179 entries. The user's main checkout untouched.

## The flex shorthand expands in the cascade (Checks section 180, 2026-12-06)

Context. Cluster K3, flex family. Fixture reduction (the Bulma shape): a base rule flex-basis:0 / flex-grow:1 plus a media-query (min-width:1024px) flex:none / width:50% produced a 1280-wide column in NCT against Chrome's 664; the same-rule variant failed identically, while the longhand controls, flex:0 0 auto, flex:initial, flex:none standalone and the width-under-basis control all matched, and media evaluation itself is fine. The shorthand was wired into none of the cascade's expansion sites, and DocumentLayout's reader let any longhand override the shorthand unconditionally, so a shorthand declaration never landed at all.

Product change. CssShorthand.ExpandFlex implements the CSS Flexbox expansion (none = 0 0 auto, auto = 1 1 auto, initial = 0 1 auto; numeric tokens are grow then shrink; the remaining token is the basis; omitted shrink defaults to 1, omitted basis to 0%; a third numeric token is a basis only when unitless zero; negative factors or surplus tokens make the declaration invalid), and flex is wired into all three cascade sites (the offer branch, the var() pending pass, the wide-keyword pass), as section 174 did for display.

Fixture: Checks section 180 (8 checks -- 6 cascade-level, 2 layout-level on a served page): the media-query shape and the same-rule shape both give 664-wide columns at a 1280 viewport.

### Verification

- Checks: defaults 2787 / 0 failures -- the baseline was 2779; section 180's 8 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Kevlar anchor: not re-run at this landing; the tranche-boundary run is recorded under section 188.
- Changed files: engine 0795aed (csharp/Nct.Layout/Browser/CssValues.cs -- ExpandFlex; csharp/Nct.Layout/Browser/Cascade.cs -- the three wiring sites); browser c10a47c (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 180 and the K3 fetcher). The user's main checkout untouched.

## Flex automatic minimum size; the column container takes its min-height (Checks section 181, 2026-12-06)

Context. Cluster K3, flex family -- Gutenberg's shape. A column flex item with flex-basis 0 / 0% in an indefinite-height container (height auto, even with min-height:100vh on the container) collapsed to zero height: the item was absent from the layout dump, the container's height ignored its content, and the following item sat at y=0. In the live page (.container{flex:1} in a min-height:100vh column body) the container box is absent, the body stands at 800 and the footer sits at the document top. With basis auto, or a definite container height, every fixture matched. Two sub-defects: flex items had no automatic minimum size, and the column container's main size never took min-height.

Product change. In LayoutFlexChildren the item's content main size is measured once and serves both the basis-auto base size and the automatic minimum size: when min-width/min-height is auto or absent and the item's overflow in the main axis is visible, the minimum is the content size (capped at a finite maximum); non-visible overflow gives a zero minimum. The column containerMain now falls back height -> definite content height -> min-height -> indefinite. The min-height resolves in a context carrying the real viewport dimensions (the first gate's one failure traced to 100vh resolving against a zero viewport height in the height read's context; the container had still come out right through LayoutBoxCore's own clamp).

Fixture: Checks section 181 (5 checks, served page): the Gutenberg shape keeps its 3000 px content height with the container at 3083 and the footer offset by 3000; flex-grow distributes a min-height floor (item 717, container 800); overflow:hidden zeroes the automatic minimum (717/800); the longhand flex-basis:0% form keeps the content height.

### Verification

- Checks: defaults 2792 / 0 failures -- the baseline was 2787; section 181's 5 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps; the first attempt failed the one min-height check described above and the re-run after the context fix was clean (both attempts recorded in the investigation (h) K3 addendum's gate note).
- Kevlar anchor: not re-run at this landing; the tranche-boundary run is recorded under section 188.
- Changed files: engine 035deef (csharp/Nct.Layout/Browser/DocumentLayout.cs -- LayoutFlexChildren); browser d40ba46 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 181 and the fetcher's 181 routes). The user's main checkout untouched.

## Intrinsic sizing skips out-of-flow children (Checks section 182, 2026-12-07)

Context. Cluster K3, flex family. A relative flex item containing a 32 px in-flow child and a 186 px absolutely-positioned child measured 186 wide in NCT against Chrome's 32: the out-of-flow child contributed to its parent's max-content width (its own placement was already correct). This is half of the Vector dropdown signature (the abspos hidden label sizing its wrapper).

Product change. The intrinsic-sizing walks skip out-of-flow children: MaxContentOuterCore, MinContentOuterCore and InlineInfo skip a child whose style positions it out of flow, and InlineMinWidth filters them the same way. In-flow measurement is unchanged.

Fixture: Checks section 182 (3 checks, served page): the positioned ancestor measures 32 wide, the next flex item offsets by 32, and the abspos panel itself still measures 186.

### Verification

- Checks: defaults 2795 / 0 failures -- the baseline was 2792; section 182's 3 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Kevlar anchor: not re-run at this landing; the tranche-boundary run is recorded under section 188.
- Changed files: engine 8a2e331 (csharp/Nct.Layout/Browser/DocumentLayout.cs -- the intrinsic-sizing walks); browser e428cd1 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 182 and the fetcher's 182 routes). The user's main checkout untouched.

## Inline-level flex and grid boxes shrink to fit (Checks section 183, 2026-12-07)

Context. Cluster K3, flex family. An inline-flex box with width:auto took the full containing-block width (1280) instead of shrinking to fit (Chrome: 34 for an icon-only button, ~101.3 with in-flow text), and its icon then centred inside the too-wide box -- the Vector dropdown's other half. The block-level display:flex control matched. Box generation blockifies flex/grid items under flex/grid parents and flex items take a forced width, so the gap was only the inline-level atomic case in normal flow.

Product change. LayoutBoxCore's shrink-to-fit width branch admits inline-level Flex/Grid boxes (display inline-flex / inline-grid) alongside the existing atomic cases.

Fixture: Checks section 183 (3 checks, served page): the icon-only button measures 34 wide with its icon centred at offset 7; the text button measures ~101.3.

### Verification

- Checks: defaults 2798 / 0 failures -- the baseline was 2795; section 183's 3 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Kevlar anchor: not re-run at this landing; the tranche-boundary run is recorded under section 188.
- Changed files: engine 2506981 (csharp/Nct.Layout/Browser/DocumentLayout.cs -- LayoutBoxCore); browser 6e08a67 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 183 and the fetcher's 183 routes). The user's main checkout untouched.

## Floats: containing-block placement, BFC scoping and narrowing (Checks section 184, 2026-12-07)

Context. Cluster K3, float family. Three fixture-proven defects: an overflow:hidden block beside a 200x101 float stayed (0,0,800x54) where Chrome narrows it to (200,0,600x54); floats were placed against the root containing block (a right float in an 800-wide container at x=980, the ICB's edge, instead of 500; in a margin-offset container the floats ignored the offset); and floats were neither scoped to nor contained by a block formatting context. The basic float shape (block box full width, text narrows) and vertical stacking already matched.

Product change. FloatFormatting.Place takes the containing block (the parent block's content box) and AvailableIn answers against it; LayoutBlockChildren passes the parent's content box at the float branch. A box that establishes a BFC (positioned out-of-flow, floated, display:flow-root, or overflow hidden/auto/scroll) gets a fresh float context: its floats are scoped to it, and its height contains them. In-flow block children that narrow beside floats (BFC boxes and flex/grid containers; tables excluded) are probe-laid at full width to settle definite sizes, then re-laid into the float-free interval -- a definite-width child that cannot fit drops below the blocking floats.

Fixture: Checks section 184 (4 checks, served page): the BFC block narrows to offset 200 / width 600; a right float lands at offset 500 in its 800 container; an offset container's floats land at 100/600; a BFC contains its float (height 101).

### Verification

- Checks: defaults 2802 / 0 failures -- the baseline was 2798; section 184's 4 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, on the third attempt: the first hit the recorded AbortSignal.timeout wall-clock flake (run aborted at ok=212; re-ran), the second failed one check whose expectation was the tranche's own error (a float inside a non-BFC container legitimately avoids an earlier float in the shared context, so the expected x was wrong, not the engine; the check page was fixed to clear the earlier float's band).
- Kevlar anchor: not re-run at this landing; the tranche-boundary run is recorded under section 188.
- Changed files: engine 4494c61 (csharp/Nct.Layout/Browser/FloatFormatting.cs -- containing-block placement and availability; csharp/Nct.Layout/Browser/DocumentLayout.cs -- the float branch, BFC scoping/containment, narrowing); browser 70da3b7 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 184 and the fetcher's 184 routes). The user's main checkout untouched.

## A float inside inline content takes the float path (Checks section 185, 2026-12-07)

Context. Cluster K3, float family -- the sqlite header's +105. An <a> wrapping only a floated img generated an in-flow box for the link at (0,87,200x17) in NCT, pushing the following block to y=105 and growing the container to 115; Chrome generates no box for the link, the following block sits at y=0 and the container is 10. A float inside an inline element contributed in-flow height because LayoutRun collected it as inline content. (A link wrapping a float plus text reported the full line width in NCT against Chrome's text-only fragment; the block below was already right in both.)

Product change. LayoutRun's collection routes a floated node down the float path before the inline/atomic branches: the node is laid out via LayoutBox, placed into the run's float context at the run's top against the run's rect (clearance applied), and its fragments are merged as float fragments -- it contributes no line item and no inline fragment, so a tracked inline element left with no parts gets no union fragment. A float that follows wrapped lines within its run is placed at the run's top (recorded approximation in the code).

Fixture: Checks section 185 (3 checks, served page): the floated img inside a link lands at (8,8) at 200x101; the following block sits at top 8 (no phantom); a link wrapping a float plus text reports only its text (left 208, width in the text band).

### Verification

- Checks: defaults 2805 / 0 failures -- the baseline was 2802; section 185's 3 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Kevlar anchor: not re-run at this landing; the tranche-boundary run is recorded under section 188.
- Changed files: engine 4ed13e0 (csharp/Nct.Layout/Browser/DocumentLayout.cs -- LayoutRun collection); browser 1291f87 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 185 and the fetcher's 185 routes). The user's main checkout untouched.

## Intrinsic width transfers a replaced element's definite height through its ratio (Checks section 186, 2026-12-07)

Context. Cluster K3, flex/replaced. The arXiv logo: the img itself measured 86.67x39 correctly in NCT, but its flex link (display:flex, flex-shrink:0) measured 300 wide against Chrome's 86.66 -- the intrinsic (max-content) measure took the img's raw intrinsic width instead of transferring its definite height through the ratio. The live logo is a viewBox-only SVG (viewBox 0 0 246.98 111.12, no dimension attributes, CSS height:39px / width:auto); under the section 65 host contract a viewBox-only SVG rasterizes into the default object size preserving ratio, so the reported intrinsic size (300x135 for the fixture's 200x90 logo) carries the correct ratio but is not a content width. Section 176's used-layout transfer already applied the rule; the intrinsic path did not. A probe gate run separated the two exactly: the img check passed at 86.7 while the link check failed at 300. The inflated measure is also what collapses arXiv's header nav (its script collapses the nav when the header measures too wide).

Product change. MaxContentOuterCore and MinContentOuterCore resolve a replaced element's specified width through a transfer helper: when the element reports a positive intrinsic size, is an image (or image button), has a definite CSS height (percentage heights do not transfer) and an effective aspect ratio (section 176's, style ratio over intrinsic), the intrinsic width is the height transferred through the ratio, with section 176's box-sizing math mirrored exactly.

Fixture: Checks section 186 (3 checks, served page): the img measures 86.7, its flex link measures 86.7, and the next flex item offsets by 86.7.

### Verification

- Checks: defaults 2808 / 0 failures -- the baseline was 2805; section 186's 3 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps; the probe run described in Context preceded the fix and the full gate after it was clean.
- Kevlar anchor: not re-run at this landing; the tranche-boundary run is recorded under section 188.
- Changed files: engine fca245d (csharp/Nct.Layout/Browser/DocumentLayout.cs -- the transfer helper and its two call sites); browser b19904d (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 186 and the fetcher's 186 routes, including the /logo.svg route). The user's main checkout untouched.

## Grid: templates, areas and track sizing replace the stacked fallback (Checks section 187, 2026-12-07)

Context. Cluster K3, grid family. The .mw-body shape (grid-template shorthand or longhands plus grid-template-areas, an item spanning rows 2-4 by grid-area) stacked every item in one full-width column in DOM order in NCT. Four defects: grid-template-rows was never read (rows always content-sized; the container's height came from content alone -- a 50px/70px rows fixture gave rows 10/10 and container ~20 against Chrome's 50/70 and 120); grid-template-areas and grid-area were ignored (pure row-major auto-flow, no spanning, no stretch to the area); the track parser threw on minmax() / min-content / max-content / repeat(), discarding the whole columns template to a single full-width column; and the grid-template shorthand was never expanded by the cascade. (One fixture family's empty NCT dump is not a crash: with the rows template ignored, empty items make every box 0-height, and the dump omits 0-height boxes in both engines.)

Product change. GridFormatting's parser is parenthesis-aware and accepts the full track grammar: fixed, percent, fraction, min-content, max-content, minmax() between any two ends, and repeat() with a numeric count (auto-fill/auto-fit are rejected); named-line tokens are skipped. Track resolution measures content-sized tracks from their span-1 items, grows tracks toward their growth limits with the free space (the maximize step), then divides the remainder among fraction tracks, floored at their minmax minimums; on an indefinite axis, fraction and percent tracks fall back to content measures. Fraction tracks take no part in the maximize step. DocumentLayout parses grid-template-areas into named rectangles, places fully-placed items first, then one-axis items, then auto items in row-major flow (implicit rows created), stretches auto-sized items to their area, and keeps the pre-change stacked layout verbatim as the fallback for a grid with no columns template and no areas. The grid-template, grid-area, grid-row and grid-column shorthands expand in the cascade (grid-template splits rows/columns at the top-level slash and pairs area strings with the size token that follows them; grid-area copies missing trailing values across the diagonal). Negative line numbers and named-line placement are not supported.

Fixture: Checks section 187 (6 checks, served page): the .mw-body shape places the spanning item at (972,0) at 196x1053 with the titlebar at width 948 and the grid at height 1053; fixed 50/70 rows give a 120 container with items stretched to their rows; a shorthand with area strings and a minmax(0,1fr) column resolves (offsets 220/520, width 580, height 550); repeat(3, 100px) offsets the third item by 200.

### Verification

- Checks: defaults 2814 / 0 failures -- the baseline was 2808; section 187's 6 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, on the third attempt: the first failed at build (the stacked fallback referenced a variable outside its signature -- the tranche's own error, fixed by passing the box in); the second failed one check (a minmax(0,1fr) column resolved to width 0: the maximize step had grown the fraction-maxed track by all the free space and the fraction step then divided a remainder of zero -- fraction tracks are now excluded from maximize) and ParityChecks' own grid check failed on the same defect independently; the third attempt was clean.
- Kevlar anchor: not re-run at this landing; the tranche-boundary run is recorded under section 188.
- Changed files: engine 2a7dcb3 (csharp/Nct.Layout/Browser/GridFormatting.cs -- the track grammar and resolution; csharp/Nct.Layout/Browser/CssValues.cs -- the grid shorthand expansions; csharp/Nct.Layout/Browser/Cascade.cs -- the wiring; csharp/Nct.Layout/Browser/DocumentLayout.cs -- areas, placement, the stacked fallback); browser d0f8e74 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 187 and the fetcher's 187 routes). The user's main checkout untouched.

## The static position of an out-of-flow flex child is its sole-item position (Checks section 188, 2026-12-07)

Context. Cluster K3, absolute family. An absolutely positioned child of a flex container with auto insets takes its static position, which for a flex container is its position as the sole flex item; NCT recorded the container's content origin, so a centred 1x1 hidden span in a 400x60 centred flex container sat at (0,0) against Chrome's (199.5,29.5) -- the Vector hidden label's placement half, and arXiv's sr-only skip link ((23,5) against Chrome's (1256,25)). Containing-block resolution through a static intermediate already matched. This closes the K3 tranche: sections 180-188, nine landings.

Product change. LayoutFlexChildren's out-of-flow collection site computes the sole-item position: the child is measured at its fit-content size (an intrinsic width when its width is auto, then a probe layout at that width in a throwaway PositionedScope, which registers nothing), and the recorded static position applies justify-content along the main axis and align-items / align-self across it, on margin-box extents. With an indefinite container height the extent falls back to the child's own outer size, which centres nothing; the definite cases (fixed-height bars and buttons) are exact.

Fixture: Checks section 188 (2 checks, served page): the centred 1x1 abspos span lands at (199.5,29.5); a flex-end container's 10x10 abspos child lands at the end offsets (390,50).

### Verification

- Checks: defaults 2816 / 0 failures -- the baseline was 2814; section 188's 2 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Kevlar anchor: bb-replay on the captured pair, rebuilt against this tree -- pass completes with 0 diagnostics, settled state {elements: 1315}, identical to the last recorded state.
- Re-measurement: snapshot 20261207-065444-7d782ae7 published via tools\refresh-shortcuts.ps1 from the worktree (browser a62bb4c, engine acece6b, dirty=false); arXiv, Wikipedia, Gutenberg and sqlite re-run with the census instrument settings (raw outputs in C:\dev\sf-census-k3 on the rig). Paired / within / median edge / height-exact, census -> K3: arXiv 351/0/26.94/318 -> 351/271/0.43/320 (median |dy| 26.94 -> 0.09; the page ride is gone); Wikipedia 1117/20/490.95/881 -> 1120/202/5.24/962 (median |dy| 452.37 -> 3.05; the Main Page rotates between captures); Gutenberg 333/3/219.49/138 -> 334/11/218.65/166 (no box displaced by more than ~365 px and none at the document top -- the footer-at-top signature is gone; the remaining error is a card-rail height ride, the line-clamp transfer's territory and the K2 tail, not positioning); sqlite 103/1/81.44/74 -> 104/47/4.04/75 (median |dy| 81.44 -> 0.38; the +105 header shift is gone; the tail is content-height accumulation below the header plus K6/K7). Fixture spot re-runs on the final snapshot: f3b, x1a, x5 and d1 exit 0 (all failed before the tranche); the full sqlite header fixture f4b matches Chrome box for box on every element and exits 1 only on the BODY layoutRect convention (NCT (8,8) vs Chrome (0,0); client rects identical -- the census's standing root-box capture asymmetry). The K3 remainder is named in the investigation (h) K3 addendum: a replaced element as a flex child takes the inline-run path (+4 px line-box height; the arXiv header link's 43 vs 39), the section 185 mid-run float approximation, grid negative lines / named lines, and this section's indefinite-height fallback.
- Changed files: engine acece6b (csharp/Nct.Layout/Browser/DocumentLayout.cs -- the flex collection site); browser a62bb4c (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 188 and the fetcher's 188 routes), the investigation (h) K3 addendum and the section 180-188 entries. The user's main checkout untouched.

## Compatibility mode is represented; text-align stops at table boundaries (Checks section 189, 2026-12-07)

Context. Step 2 of the simple-first geometry stage, cluster K4 (quirks-mode table behaviour, Hacker News). The census's HN run carried the instrument's INVALID verdict, and step 0 of this cluster root-caused it before any fix was called measured: the compare judges page.layoutViewport, the Chrome capture fills it from documentElement.clientHeight, and CSSOM View gives the root element the viewport special case only in no-quirks documents (in quirks mode it moves to body, and the root's clientHeight is its own padding-box height -- probe-pinned: a quirks page with 2000px of content records 2016 while its body clientHeight and innerHeight read 800; standards probes read 800 throughout). Both engines laid HN out against 1280x800, and the field is metadata only (the root element is excluded from both dumps). The run setup was corrected -- the Chrome dump's layoutViewport set to the same dump's page.viewport (innerWidth/innerHeight, DSF 1, device metrics pinned) before the offline compare; no product change -- giving the valid baseline: paired 712 / within 3 / median edge error 179.24 / height-exact 671 / only-in-Chrome 32 / only-in-NCT 0. Fixture reduction (fourteen local pages: quirks and standards variants of seven shapes, C:\dev\k4-fix on the rig) plus a Chrome computed-style probe then refined the census's standard explanation. The center element computes text-align: -webkit-center, a distinct value returned verbatim by getComputedStyle; a table's inherited text-align reads start when the inherited value is -webkit-center (either mode) or the document is quirks (any value); a plain author center inherits into a standards-mode table normally but never moves a table box in either mode -- only -webkit-center centres block-level children, tables and fixed-width blocks alike, through plain descendants and inside cells. NCT represented none of it: no compatibility mode anywhere (the importer dropped the doctype with the diagnostic "compatibility mode is not represented"), center computed plain center, and block layout centred a table child under any center-valued container, so the fixture shapes diverged from Chrome in five distinct ways (a styled div centred its table; the nested HN-shaped table centred inside its cell; cell content centred through the table in both modes; quirks inheritance not cut; a center inside a cell did not centre its block child).

Product change. The mode is represented end to end: lexbor computes it (its document compat_mode, tokenizer force-quirks included), the native shim emits it as event kind 7 ahead of the walk, ParsedHtml carries it as HtmlCompatMode, HtmlImport records it on BrowserDocument.CompatMode, and script reads it as document.compatMode (BackCompat for quirks, CSS1Compat otherwise -- limited-quirks included, Chrome-probed). The center element's UA rule yields text-align: -webkit-center; the cascade cuts text-align inheritance into a table box when the document is in quirks mode (any value) or the inherited value is -webkit-center (any mode) -- the table's own cascaded text-align is untouched and inherits into its cells normally, and an explicit inherit/unset on the table resolves as the initial value under the same cut; block layout centres block-level children only under -webkit-center; inline layout maps -webkit-center to center. The doctype node itself is still not kept (document.doctype stays null); only the mode is recorded.

Fixture: Checks section 189 (14 checks, two served pages -- the quirks and standards variants of the fixture shapes): compatMode reads BackCompat / CSS1Compat; the center element centres its table child (left 490) while an author center does not move one (left 0); the nested table sits at its cell's left edge (140); cell content is not centred through a table in either mode under center, is centred under an author center only in standards mode, and is centred when set on the cell itself; a center inside a cell centres its block child (inset 280); the center element computes -webkit-center and the standards-mode table computes the inherited center.

### Verification

- Checks: defaults 2830 / 0 failures -- the baseline was 2816; section 189's 14 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Changed files: engine 9feaefd (csharp/Nct.Layout/Browser/HtmlImport.cs -- HtmlCompatMode and ParsedHtml.CompatMode; BrowserDocument.cs -- the CompatMode property; Cascade.cs -- the center UA value and the inheritance cut; DocumentLayout.cs -- block centring under -webkit-center only and the inline alignment mapping); browser a3fe72d (external/nct-layout-engine pointer; src/Nct.Browser.Core/Lexbor/native/nct_lexbor_shim.c -- event kind 7; the rebuilt win-x64/nctlexbor.dll; src/Nct.Browser.Core/Lexbor/LexborHtmlParser.cs -- the mode reaches ParsedHtml; src/Nct.Browser.Core/JavaScript/DomBindings.cs -- document.compatMode; src/Nct.Browser.Checks/Program.cs -- section 189 and the fetcher's 189 routes). The user's main checkout untouched.

## A table row's own height is its minimum height (Checks section 190, 2026-12-07)

Context. Cluster K4's third signature: NCT boxed none of Hacker News's empty spacer rows (only-in-Chrome 32: thirty 5px story spacers, the 10px row in #hnmain and the 10px morespace row -- all cell-less rows carrying a specified height), and the story rows drifted -5 per story (body dh -174 in the census). The fixture (a five-row table in quirks and standards variants) showed the general shape: Chrome boxes cell-less rows, and rows whose only cell is empty when the height is on the row, in both modes; NCT generated row heights from cells alone, so both shapes collapsed to zero height and vanished. Mode-independent -- not a quirks mechanism.

Product change. TableFormatting.Layout takes per-row minimum heights and seeds the row tracks with them before cell content grows them; the table layout site resolves each row element's height into those minimums (lengths only; a percentage row height resolves against the table's height, indefinite at that point, so it behaves as auto). A row's specified height is a minimum, never a cap: taller cell content still wins (CSS 2.1 17.5.3).

Fixture: Checks section 190 (10 checks, quirks and standards pages): the cell-less row takes its specified 5px; the empty-cell row keeps the row's 7px, the cell included; a cell's own 9px still sizes its row; later rows sit below the spacers (next content row top 39, table height 57); a 5px row carrying a text cell stands at the content's 18px.

### Verification

- Checks: defaults 2840 / 0 failures -- the baseline was 2830; section 190's 10 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Kevlar anchor (the K4 tranche boundary, after both landings): bb-replay rebuilt against this tree -- pass completes with 0 diagnostics, settled state {elements: 1315}, identical to the last recorded state.
- Re-measurement: snapshot 20261207-073634-fa95aa6b published via tools\refresh-shortcuts.ps1 from the worktree (browser 327a193, engine 295d713, dirty=false); Hacker News re-run with the census instrument settings and the step-0 run-setup correction (raw outputs in C:\dev\k4-work on the rig). Paired / within / median edge / height-exact / only-in-Chrome, valid baseline -> K4: 712/3/179.24/671/32 -> 744/523/0.40/707/0 (HN rotates between captures, so the paired count moves). All three census signatures are gone from the live page; body dh -174 (census) -> -4. The K4 remainder is named in the investigation (h) K4 addendum: the header logo cell's anchor measures 42.8 wide against Chrome's 20 (the img itself is 20x20 in both; all 13 beyond-20px boxes are that cell and its dependents), one footer table at dy +6 with dh 0, the font-metric drift class, the unrepresented doctype node, and the table align-attribute hint.
- Changed files: engine 295d713 (csharp/Nct.Layout/Browser/TableFormatting.cs -- the row minimum heights; DocumentLayout.cs -- the table site resolves them); browser 327a193 (external/nct-layout-engine pointer, src/Nct.Browser.Checks/Program.cs -- section 190 and the fetcher's 190 routes), the investigation (h) K4 addendum and the section 189-190 entries. The user's main checkout untouched.

## Imported stylesheets are fetched and spliced in at the import position (Checks section 191, 2026-12-07)

Context. Step 2 of the simple-first geometry stage, cluster K5 (@import stylesheet loading): kernel.org was the census's only fully displaced site -- 265 of 265 paired boxes beyond tolerance -- because its styling arrives through main.css's @import of normalize.css, and NCT's parser skipped every @import with the diagnostic "at-rule without a block skipped", so the imported rules never applied: the body margin survived (client rect (8,8,1264) against Chrome's (0,0,1280)), the banner stood 33px taller, and after cluster K2's font fix the residual dy growth on kernel was attributed to exactly these missing rules. Code-level, the parser is synchronous and pure (text to sheet) and cannot fetch; the cascade's source order is a rule's flattened position across the sheet list and within its sheet's rule list, so an imported sheet's rules spliced into the importing sheet at the import point are order-exact; and the only consumer of a sheet's BaseUri was font-face collection. Fixture reduction (twelve local pages through the controlled instrument, Chrome 158 references) pinned the full rule before implementation: ordering against the importing sheet's later rules and later document sheets; media-qualified imports matching and not; nested imports; a cycle cut with both sheets' own rules standing; a late import ignored; an @layer statement before an import valid, an @layer block before one fatal to it (Chrome-confirmed); supports-qualified imports in the bare-declaration form Chrome accepts; a layered import losing to an unlayered rule of the importing sheet; an inline <style> import resolving against the document; and an imported sheet's @font-face resolving its source against the imported sheet (the section-173 interaction).

Product change. The engine parser records @import rules in their valid position -- only @charset rules, @layer statements and other imports may precede; the first style rule, block at-rule or other statement closes the window, and an import inside a block is never valid -- and, given an import resolver, splices each imported sheet in at the import's position (layer order registered, font faces and rules appended in order, diagnostics carried over). ParseImported parses an imported sheet's text under the import's layer / supports / media conditions as its initial context, so the conditions ride on the spliced rules; the supports() argument admits the bare-declaration form, wrapped for the shared evaluator. @font-face rules carry their declaring sheet's base URI (CssFontFaceRule.BaseUri, stamped at parse) and font collection prefers it. In the browser, every collection path (linked sheets, inline <style>, iframe children) and the dynamic link path expand imports the same way: a probe parse finds the valid imports, each is fetched through the checked transport resolved against the importing sheet's URL (the document's for inline styles), and a second parse splices the expanded sheets in; a URL already on the expansion chain is cut as a cycle, and a failed or non-2xx import splices nothing and is diagnosed. Imported texts join the stored sheet text, so imported @keyframes survive. A dynamic <style> element's imports are not expanded (its sheet applies synchronously; the parser records and diagnoses them), and shadow-tree sheets have no import resolution.

Fixture: Checks section 191 (25 checks: 8 parser-contract checks without a page, and 17 on a served page): the kernel signature (imported body margin gone, the first box at the top, height 30); the importing sheet's own rule after the import; import ordering (200x40 against the imported 100 wide, a later document sheet's 99 over the imported 111); media imports at 1280 (height 22) and at 2400 (70x70); nested imports (44/15); the cut cycle (11/13, each sheet fetched once per collection); late imports ignored and never fetched; the @layer statement (66x12) and block (height 5, import never fetched) window cases; supports (height 21, no 88px width); the layered import (44x33); the inline import (17); the 404 import (own rules stand at 14, diagnostic recorded); and the imported sheet's @font-face loaded from the imported sheet's own relative path, its text measuring 32 with the face's metric.

### Verification

- Checks: defaults 2865 / 0 failures -- the baseline was 2840; section 191's 25 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, third attempt clean: attempt 1 failed section 191's supports assertion (the bare-declaration supports form, fixed in the engine before attempt 2), and attempt 2 stopped at the section 115 picker-intent check (events=0) that attempts 1 and 3 pass -- a flake, not a regression.
- Kevlar anchor: bb-replay rebuilt against this tree -- pass completes with 0 diagnostics, settled state {elements: 1315}, identical to the last recorded state.
- Fixtures: all twelve K5 fixture pages exit 0 through the controlled instrument on the post-fix build (pre-fix, ten failed or incomplete and the two ignore-cases passed by accident); NCT's boxes are identical to Chrome's on every measured box, including the imported-face text span.
- Re-measurement: snapshot 20261207-083201-b46d0f65 published via tools\refresh-shortcuts.ps1 from the worktree (browser 8ea8b6b, engine 4cb78d6, dirty=false); kernel.org and arXiv re-run with the census instrument settings (raw outputs in C:\dev\sf-census-k5 on the rig). Paired / within / median edge / height-exact (the median is the max of the four edge deltas): kernel census -> post-K2 -> K5: 265/0/56/11 -> 265/0/117/116 -> 265/35/7.76/116; the run's stderr no longer carries the @import diagnostic, the root box sits at dx 0 / dy 0, and 247 of 265 boxes now intersect their Chrome pairs (19 at census). The arXiv control is unmoved: 351/271/0.43/320 (post-K3) -> 351/270/0.43/319, page-rotation noise. Kernel's remainder is not import-shaped: body dh +52 of content-height accumulation (the K2 residue / font-metric class) and one placement cluster -- the #latest table and its button ~103px left of Chrome's at dy ~0 -- named in the investigation (h) K5 addendum for the generalisation gate.
- Changed files: engine 4cb78d6 (csharp/Nct.Layout/Browser/CssStylesheetParser.cs -- import recording, the valid-position window, resolver splicing, ParseImported, the supports bare-declaration form; Cascade.cs -- CssImportRule, CssStylesheet.Imports, CssFontFaceRule.BaseUri); browser 8ea8b6b (external/nct-layout-engine pointer; src/Nct.Browser.Rendering/BrowserPageView.cs -- the expansion pass on the collection, child-sheet and dynamic-link paths, font-face resolution preferring the rule's base; src/Nct.Browser.Checks/Program.cs -- section 191 and its fetcher), the investigation (h) K5 addendum and this entry. The user's main checkout untouched.

## An SVG image document gets its own cascade (Checks section 192, 2026-12-07)

Context. Step 2 of the simple-first geometry stage, cluster K6 (SVG image paint): sqlite.org's header logo -- an Inkscape-exported banner (images/sqlite370_banner.svg) whose paint lives entirely in style attributes (the file carries zero fill attributes) -- had an exact box (200x101 in both engines) but painted solid black in NCT: the logo crop measured 97.0% #000000 with 5 distinct colours against Chrome's white 69.4% / #003b57 8.4% / #0f80cc 6.2% with 509. Fixture reduction (eleven local SVG-as-img pages through the controlled instrument, pixel samples, Chrome 158 references) isolated the mechanism: presentation attributes paint; everything carried by a style attribute or a <style> element -- a fill, an inherited fill through a <g>, a stroke with fill:none, opacity, currentColor -- fell to the SVG initial values or lost to the presentation attribute it should have beaten; a gradient fill painted nothing (the painter's documented not-in-v1 boundary: no paint rather than black paint). Code-level, SvgImageRasterizer handed SvgPainter an empty style map, so a fetched SVG received no cascade at all, and the painter's resolution (computed style, then presentation attribute, then inherited/initial) had nothing to read.

Product change. The rasterizer now cascades the image document itself before painting: the UA sheet (CssStylesheet.CreateUserAgent) plus the document's <style> elements in document order, parsed against the image's URL, resolved by the engine Cascade with the raster size as the media viewport -- the treatment a child frame's document gets -- and the computed styles go to SvgPainter in place of the empty map. Presentation attributes still carry whatever the cascade leaves unset (the painter's fallback is unchanged); external references are still never fetched (an @import inside an image sheet is recorded unresolved, like any parse without a resolver); a failure in the cascade falls back to the empty map rather than losing the image.

Fixture: Checks section 192 (9 checks, pixel assertions in section 65's idiom): all six fixture images land; the styled image's box is its attribute size; the attribute fill paints (the control); the style-attribute fill paints, not the black initial value; the <style> element rule paints; the <g> style fill reaches its children; the style attribute beats the presentation attribute; the style-carried stroke paints and its fill:none interior stays unpainted.

### Verification

- Checks: defaults 2874 / 0 failures -- the baseline was 2865; section 192's 9 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps. Two tranche-own gate incidents on the way: the first combined build failed on a wrong Rect namespace in the new checks (fixed before this gate), and a stale Checks process from that killed attempt held DLL locks on one rebuild (stopped; the re-run was clean). The AbortSignal.timeout flake did not fire.
- Kevlar anchor (the K6/K7 tranche boundary, after both landings): bb-replay rebuilt against this tree -- pass done, 0 diagnostics, settled at 1315 elements, identical to the recorded state.
- Fixtures: the eleven-page SVG battery re-run on the post-fix build matches Chrome on every sampled pixel (the opacity blend within one channel on one sample); the local banner copy's crop reads white 68% / #0f80cc 18% / #003b57 11% with 95 distinct colours against Chrome's 69% / 6% / 8% with 505 -- the share difference is the gradient remainder named below.
- Re-measurement: snapshot 20261207-090340-e807d732 published via tools\refresh-shortcuts.ps1 from the worktree (browser 4e3c86a, engine 4cb78d6, dirty=false); sqlite.org re-run with the census instrument settings plus viewport screenshots in both engines (raw outputs in C:\dev\k67-fix\final on the rig). The live logo crop: white 68.2% / #0f80cc 17.6% / #003b57 11.0%, 95 distinct colours (Chrome 69.4% / 6.2% / 8.4%, 509) -- the solid black is gone. Page geometry is capture-variant on this page (the sponsor script rotates): the pre-tranche baseline read 104 paired / 52 within / median edge 0.90-1.02 / 75 height-exact and the final read 104/47/4.04/75, with the beyond-2px structure identical in both runs (a uniform dy +64.38 ride on the content link list below the header -- the standing below-header accumulation, not a header mechanism); neither landing in this tranche can move a box (192 is paint-path only, 193 is checks only).
- Changed files: browser f41979e (src/Nct.Browser.Rendering/SvgImageRasterizer.cs -- the image document's own cascade; src/Nct.Browser.Checks/Program.cs -- section 192 and its fetcher). No engine change. The user's main checkout untouched.
- Remainder: gradient fills (with patterns, markers, filters, masks and clip paths) remain SvgPainter's documented not-in-v1 boundary -- the banner's one gradient-filled path of ten paints nothing, which is the whole remaining pixel difference in the crop; a linear-gradient slice is separable and unbuilt. The cascade's diagnostics statics (LastTimings / LastInlineDiagnostics) are shared with the page path, so an image decode on another thread can overwrite them between a page cascade and its read -- diagnostics only; no computed result is affected.

## The sqlite menubar's missing padding was the ex unit (Checks section 193, 2026-12-07)

Context. Step 2 of the simple-first geometry stage, cluster K7 (menubar text/padding metrics): the census read sqlite's menubar items uniformly ~24px narrower and ~12px shorter than Chrome's (47x19 against 71x31) with cumulative dx drift along the row to -154, and left the branch inferred (padding not applied vs font metrics vs the menubar CSS block not applied). The live stylesheet settles the shape: .mainmenu ul li floats left, and each item is a block link carrying padding: 0.7ex 1.4ex (.menu ul li a), in a Verdana stack at the default 16px. The branch resolves to the mechanism section 178 fixed for the sponsors on the same page: the ex unit did not exist, an ex length resolved to nothing, and the padding was zero on both axes. The arithmetic is exact -- Verdana's x-height at 16px measures ~8.7px, so 2 x 1.4ex ~ 24px of width and 2 x 0.7ex ~ 12px of height. The other branches are refuted: the sheet applied (the items float, the links are block) and the text measures within the standing drift class.

Product change. None -- section 178 landed the mechanism in cluster K1. This landing identifies it for K7, proves the shape, and pins it: Checks section 193 (4 checks) codifies the menubar shape end to end (floated li, block link, two-value ex padding): the first item's width and height against the Chrome-measured fixture values (71.23 / 31.19), the items tiling, and the fourth item's x against the no-drift expectation (289.27; the broken padding would put it near 216).

### Verification

- Checks: defaults 2878 / 0 failures -- the baseline was 2874 after section 192; section 193's 4 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Kevlar anchor: shared with section 192's entry (the tranche boundary) -- 1315 elements, 0 diagnostics, the recorded state.
- Fixture: a local page carrying the exact menubar shape (the live texts, the Verdana stack) through the controlled instrument matches Chrome on every item (71.23/71.45/146.58/103.34 wide, 31.19 tall, tiling from x 0; NCT within 0.07px on each), identically before and after this tranche.
- Re-measurement: the live page's menubar items pair within 0.6px in both tranche runs, with no cumulative drift; the uniform dh +0.22 across the bar is the recorded font-metric drift class. The page-level reads are in section 192's entry.
- Changed files: browser 4e3c86a (src/Nct.Browser.Checks/Program.cs -- section 193 and its fetcher), the investigation (h) K6/K7 addendum and these entries. The user's main checkout untouched.

## The generalisation gate: the K1-K7 sequence measured end to end (2026-12-07)

Context. Block step 1 of the advisor's post-K7 order, plus the step-2 re-clustering: the exact landed tree (browser a03a132 / engine 4cb78d6; snapshot 20261207-091847-94e051cb, dirty=false) measured with the controlled instrument (Chrome for Testing 158.0.8127.88, UA pinned, 1280x800, settle stable, tolerance 1px, layout category), the original five as the final post-K7 acceptance census, SQLite re-measured, GNU attempted, kevlar replayed, and the stage's fixture batteries re-run. Measurement only -- no product change, no new Checks section in this landing. The full record is the investigation (h) gate addendum; raw outputs in C:\dev\sf-gate on the rig.

### Verification

- Census comparison (paired / within / median edge / height-exact; census -> gate): Wikipedia 1117/20/490.95/881 -> 1120/202/5.24/962 (same rotation served to both engines; headlines identical to the K3 re-measurement). Hacker News (census-indicative; the K4-clean baseline 744/523/0.40/707) -> 744/523/0.43/707/740 intersecting/0/0. kernel.org 265/0/56.00/11 -> 265/35/7.76/116. arXiv 351/0/26.94/318 -> 351/271/0.43/320. Gutenberg 333/3/219.49/138 -> 334/11/218.65/166. SQLite 103/1/81.44/74 -> 104/47/3.97/75, with the sponsor height multiset {54.7, 58.0, 62.0, 91.3} and widths {200 x4} exactly equal in both engines (equivalent-state evidence; per-slot differences are the randomised order). The metric definitions were re-derived and verified to reproduce all six census headlines exactly from the census raw compares before any gate number was taken.
- GNU: NOT MEASURED. www.gnu.org was unreachable from the rig for the whole gate window (capture fetch connection-timeout; three independent probes over ~25 minutes timed out for www.gnu.org and gnu.org alike; it captured normally on 2026-12-06 and failed the 2026-12-07 00:00 publish capture the same way). A rig-egress condition; no product conclusion drawn; the GNU verdict is deferred to the first window in which the host answers.
- Kevlar anchor: bb-replay rebuilt against this tree -- pass done, 0 diagnostics, settled at 1315 elements, identical to the recorded state.
- Fixture batteries: K5 import matrix 12/12 exit 0. K1 sizing 6/7 (the svg page's divergent set is byte-identical to the K1-era compare -- the ratio-only remainder, unchanged). K3 39/51 exit 0 with the 12 exits diffed against their tranche-era compares: 8 identical to their recorded states, x2c/x4/x4d better than their stored compares (sections 186/183), d5c improved; no regressions. K4: all measured content boxes match Chrome; exits are the BODY root-box convention only. New finding from the K4 battery: <pre> white-space handling (family D) -- a static 3-line <pre> lays out as one line in NCT (18px) against Chrome's three (45px); author white-space:pre works, pre-line is not honoured; zero live Group A share as captured.
- The five discriminating answers (fixtures measured; details in the addendum): Q1 grid minmax fractions -- NCT 100/100, Chrome 150/150 (the advisor's expectation of current behaviour confirmed). Q2 nested @import -- the enclosing FALSE media and supports conditions are both dropped at the second level in NCT (nested rules apply: 333x33 and 111x11 against Chrome's unapplied 1264x18); the true-condition control applies correctly in both. Q3 anonymous layers -- they collide across separately parsed sheets in NCT (150 against Chrome's 200). Q4 speculative-layout isolation -- one exposed site measured: the section 184 float-narrowing probes register positioned descendants into the shared scope with no rollback, so an abspos descendant of a narrowed BFC is laid out once per probe attempt (fragment unions 250 wide and 130 tall against Chrome's single 50x30 boxes); the section 188 flex probe (throwaway scope) and the BFC float contexts are clean by construction and by fixture. Q5 SQLite's +64 -- acquired at the nested-UL boundaries inside the sidebar list (2 items x 2 x 16px UA margins), NOT one upstream float contribution; the advisor's prior is refuted on the boundary (the header is entirely within tolerance).
- Re-clustering: all residuals now sit in the advisor's families A (formatting-context height/flow: Wikipedia's first divergent child is #mp-sister-content -- a 3-vs-2 column outcome; kernel's +51.7 decomposes exactly as 4.9 + 32.1 + 14.7, boundary-introduced plus two local growths; Gutenberg's tail is fully accounted by families C+D), B (replaced-element participation: the HN logo link reproduced and bisected -- an inline wrapper of a block replaced element measured at the cell's distributed width when the cell has a specified width), C (value evaluation: min()/max()/clamp() not evaluated, calc() arithmetic works), D (line construction: line-clamp, the section 185 float placement now fixture-pinned at a 40px difference, the <pre> finding). K-origin bookkeeping is retired.
- Changed files: none in product code. This entry and the investigation (h) gate addendum only. The user's main checkout untouched.

## Interface-exposure migration: closure accepted by the advisor (2026-12-07)

The advisor reviewed the landed migration (browser cf64a42) and ACCEPTED the closure: the interface-form census stands at 35/35, the behavioural probe at 66/66, and the static-table claims at 0. The X5 detached-documents item, X6, and the documented limitations stand as separately owned platform debt, outside this programme. The interface-exposure programme (sections 163-170, S0-S5) is closed on both sides.

## Stage distinction: the correction sequence is not the acceptance criterion (2026-12-07)

Recorded at the advisor's direction: K1-K7 complete the simple-first geometry stage's planned correction sequence; they do not satisfy its acceptance criterion. The stage remains open pending generalisation -- the gate above is its first generalisation measurement, and the stage completes only with the final Group A acceptance measurement and the Group B census in the advisor's block order.
## DS item (C): diagnostic fixtures for the bulk-replacement seam -- promotion, and the additive fix (Checks section 194, 2026-12-07)

Context. The DS programme closed with one recorded seam (section 164C, DS4): the navigation pass bulk-replaces the module registry's source/alias tables before each parser module element's evaluation, so sources registered dynamically (runtime-inserted module elements, dynamic imports) are demoted -- availability is derived from source presence -- and a later request refetches them. The advisor's ruling at the (C) review: DEFER the epoch-scoped redesign; the seam is reclassified from a performance cost to measured architectural debt with a potential correctness exposure, to be settled by three diagnostic fixtures -- (a) a refetch-after-demotion answering 404, (b) a refetch returning different source, (c) a bulk registration overlapping an outstanding dynamic fetch -- under a binding promotion rule: any page-visible failure promotes (C) to a bounded correctness slice immediately, the minimal fix preferred being the advisor's simpler candidate (make the bulk registration additive). The architectural direction stands either way: module identity stays realm-owned; a parser-pass snapshot is a registration accumulation only and must not invalidate established dynamic-module identity. The work ran in a dedicated worktree (C:\dev\nct-dsc, from a03a132) because the geometry tranche's worktree was in parallel use.

Fixtures and observed behaviour (probe form, against the pre-fix tree; the rest of the suite at 2878/0 throughout). (a) A dynamic module evaluated once inside a mixed pass, demoted by the parser elements' bulk registrations, then re-inserted with the transport answering 404 on the second fetch: the re-inserted element fired ERROR, and a third insertion errored again with no further fetch (the failed refetch parked the key Failed -- not silently retried), while the control module whose refetch succeeded fired load with two fetches and one evaluation, and a runtime import() of the 404'd module still resolved with the evaluated module's exports and no fetch at all. A successfully evaluated module had become unavailable to the element path purely because a redundant refetch failed -- PAGE-VISIBLE. (b) With the refetch returning different source (a new token; an import of a dependency the evaluated module never had): the re-inserted element fired load, but the managed walk had consumed the replacement -- the phantom dependency was fetched (never natively evaluated), the registry's stored source diverged from the native loader's evaluated module (import() still served the original), and when the phantom dependency answered 404 the re-inserted element fired ERROR on a dependency of a module that was never evaluated -- PAGE-VISIBLE in that form. (c) Both page-level overlaps settled correctly: with the bulk set excluding the fetching module, a second element parked on the claim and both completed (one fetch, one evaluation, window load fired); with the bulk set including it, the pass fetched its own copy (discovery does not join the registry claim) and the module still evaluated exactly once. The engine-level probes pinned the seam's mechanics: a bulk call not naming a key demoted it (Available to NotRequested, source gone); a waiter parked on a claimed fetch is released with the SETTLING call's state (a fetch failing after an including bulk registration released its waiter Failed while the state read derived Available from the bulk source -- not page-visible, because the coordinator's walk continuation ignores the released state and re-reads the derived state); first registration wins when a bulk registration and a completing fetch name the same module. One probe artefact, recorded so it is not mistaken for a finding: the first probe round's runtime import() calls used relative specifiers inside BrowserPageView.Evaluate, which carries no source URL, so they rejected without any fetch; re-probed with absolute specifiers, they returned the results above.

THE PROMOTION TRIGGERED, on (a) and on (b)'s 404 form. The minimal fix is the additive candidate, as the investigation supported: the pass already supplies its accumulated sources before each parser-module evaluation (RunScriptsAsync's module stage builds one local source/alias set per run, accumulated across that run's elements by DiscoverModuleAsync, and calls the engine's bulk setters before each element's evaluation), and each final URL is discovered once per pass, so merging instead of replacing is indistinguishable for pass-owned entries. JavaScriptCoreEngine.SetModuleSources / SetModuleAliases now merge first-registration-wins and never remove an entry (previously Clear() then copy); ModuleRegistry's seam rule 1 is amended to say so. Cost: sources and aliases are never forgotten within a realm -- bounded because the engine is per page context (one JavaScriptCoreEngine per PageContext; a new navigation creates a new context), so the retention is page-scoped and cannot leak across pages; the pass's discovery-failure removals of its local set lose their engine-side effect (the failing element still errors through moduleFailures, and a module a dynamic walk registered keeps its working source -- the truthful state). Section 164C's expectations are amended accordingly (refetch count 2 to 1; the demotion language marked as the as-landed record). The waiter-release pairing in (c) is NOT changed -- it is not page-visible through the coordinator, and the minimal-fix discipline leaves it pinned as recorded behaviour (section 194E). The epoch-scoped redesign stays deferred.

Fixture: Checks section 194 (28 checks). 194A pins (a)'s corrected contract (re-insertion loads with the 404 armed and never fetched; a third insertion loads; import() agrees with the element path). 194B runs (b) in both dependency variants (no refetch; the phantom dependency never fetched; the replacement source never evaluated; import() serves the original module). 194C / 194D pin (c)'s two overlaps as observed. 194E pins the engine-level claim/waiter semantics, including the amended no-demotion outcome. The fixtures' transport still changes its answer on a second fetch, so a regression that reintroduced the refetch would be measured, not masked.

### Verification

- Checks: defaults 2906 / 0 failures -- the baseline was 2878; section 194's 28 checks are the only additions (164C's count unchanged, two expectations and its header comment amended). ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-dsc), build and run as separate steps. One tranche-own gate incident: the first post-fix run failed one check (194D) on a case error in the check's own expected string (a JS String() boolean compared against a .NET-style literal); corrected and the re-run was clean, 2906/0. The known AbortSignal.timeout flake did not fire.
- Kevlar anchor: bb-replay rebuilt against this tree (a harness copy retargeted at C:\dev\nct-dsc; the stock harness points at the parallel worktree) -- pass done, 0 diagnostics, settled at 1315 elements, identical to the recorded state.
- Changed files: browser f273a7d (src/Nct.Browser.Core/JavaScript/JavaScriptCoreEngine.cs -- additive bulk registration; src/Nct.Browser.Core/JavaScript/ModuleRegistry.cs -- seam rule 1 amended; src/Nct.Browser.Core/JavaScript/DomBindings.cs -- one walk comment updated to the amended rule; src/Nct.Browser.Checks/Program.cs -- section 194, its fetcher, and 164C's amended expectations; this entry). No engine change. The user's main checkout untouched; the parallel geometry worktree (C:\dev\nct-yt1) untouched.
- Remainder: the seam now stands as additive registration with the waiter-release semantics pinned -- recorded behaviour, not an open exposure; the epoch-scoped redesign stays deferred on the advisor's ruling. The interface-exposure acceptance is recorded with the generalisation gate's records, not here.

## Grid repeat() expansion is bounded; a nested repeat() is invalid (Checks section 195, 2026-12-07)

Context. Step 3 of the advisor's post-K7 order (the bounded correctness block), item 1 (IMMEDIATE): grid repeat() expansion for untrusted CSS. Probes first (the controlled instrument; fixtures in C:\dev\cb-fix\r1 on the rig): NCT's ParseTemplate expanded repeat() eagerly -- a template of N repeated tracks materialised N track objects at parse time -- and matched Chrome's item positions exactly at 3, 1,000, 50,000, 100,000, 200,000 and 1,000,000 tracks (NCT's full run of all sizes took 5.0s). Two divergences measured. (1) A nested repeat() -- repeat(2, repeat(3, 10px)) -- is invalid grammar (a repeat() body is a track list without repeat()); Chrome drops the declaration (its items stack at full width, 1264px) while NCT expanded it (items 10px wide at x 8/18). (2) The hostile count: Chrome, probed directly over CDP, honours repeat(2147483647, 10px) -- its items render 10px wide -- because it sizes repeated tracks lazily; NCT's eager expansion of that declaration set out to allocate on the order of a hundred gigabytes of track list at parse time, so one hostile declaration was a memory denial of service against any page load.

Product change (engine 2acff95). GridFormatting.ParseTemplate now caps expansion at 1,000,000 tracks per template (GridFormatting.MaxExpandedTracks): the count is on expanded TRACKS, so multi-track bodies and multiple repeat()s in one template share it, and the check runs before any expansion of the offending repeat(). A nested repeat() raises FormatException, as does an over-bound template; both reach the existing unreadable-template handling (the grid falls back to the stacked single column with a diagnostic). Chrome stays exact far past the bound (measured at 10,000,000 tracks and at the hostile count), so past the bound NCT diverges by design: the bound is a robustness limit, not a behaviour match, and the class documentation says so. NCT is exact through the bound.

Fixture: Checks section 195 (10 checks). Eight parser-contract checks (ordinary and multi-track expansion; the at-bound template expanding in full; one past the bound rejected; the hostile count rejected; the bound shared across repeats; the bound counting tracks not repetitions; nested repeat() rejected) and two page-level checks (the hostile template falling back to the stacked single column on a real page while an ordinary repeat grid beside it lays out as tracks).

### Verification

- Checks: defaults 2916 / 0 failures -- the baseline was 2906 (after section 194); section 195's 10 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Fixture re-runs through the worktree build: the nested-repeat page now stacks its items at full width (1264px), matching Chrome exactly; the hostile page renders in ~3s with its items stacked at the container width and the rest of the page laid out normally.
- Changed files: engine 2acff95 (csharp/Nct.Layout/Browser/GridFormatting.cs -- the expansion bound and the nested-repeat rejection); browser 9605117 (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 195 and its fetcher); this entry and the investigation (h) correctness-block addendum. The user's main checkout untouched.
- Remainder: none for this item. Templates past the bound diverge from Chrome by design (recorded above); auto-repeat (repeat(auto-fill / auto-fit, ...)) remains the separate standing not-implemented diagnostic.

## Speculative layout no longer leaks positioned registrations (Checks section 196, 2026-12-07)

Context. Step 3 of the advisor's post-K7 order (the bounded correctness block), item 2 (IMMEDIATE): the generalisation gate's Q4. The gate measured one exposed site -- the section 184 float-narrowing path in block layout probes a child up to seven times against the real PositionedScope with no rollback, so an abspos descendant registers once per attempt and ResolvePositioned lays out every registration (fragment unions of 250 wide beside a float and 50x130 in the drop-below case, against Chrome's single 50x30 boxes). The brief asked for the fix shape (throwaway scope or snapshot/rollback) applied consistently to every speculative-layout site, so the work began with an audit of every LayoutBox / LayoutRun call site in the layout engine. Five speculative sites: the section 184 attempts; the flex column content measure (ContentMain -- a height only, the item re-laid at placement); the flex column run-entry measure (a height only, re-laid at placement); the flex stretch re-layout (the natural layout discarded); the grid stretch re-layout (the natural measure discarded). Clean and unchanged: the section 188 flex abspos probe (throwaway scope by construction), the BFC float contexts (a probed child is itself a BFC), table cells and captions (laid once), grid natural measures (kept unless stretched), run floats and inline-blocks (kept), the intrinsic sizing walks (pure).

Product change (engine 9a78d9f). Two primitives in DocumentLayout: RollbackScope drops a discarded attempt's registrations from the scope's tail (the section 184 attempts roll back to the entry count before each attempt, so only the kept attempt's registrations survive), and ReplaceScopeRange removes a discarded layout's mid-list registration range, registers the replacement layout in its place and restores the tail after it, leaving registration order unchanged (the flex and grid stretch re-layouts record each item's range during layout and replace it when they re-lay). The two pure measures run against a throwaway scope, the section 188 discipline.

Fixture: Checks section 196 (8 checks). A no-probe control (an abspos element ends with exactly one fragment), the three gate shapes pinned by Chrome's geometry (one 50x30 box at the final position in each: beside-float auto-narrow, beside-float definite-fit, drop-below), and the four flex / grid sites pinned by fragment count (exactly one fragment for the positioned descendant). Run against the unfixed engine first, the section's first geometry check read the gate's failure verbatim (8/58, 250x30, 2 fragments) and the control read 1 -- the checks bite on exactly the measured defect.

### Verification

- Checks: defaults 2924 / 0 failures -- the baseline was 2916 (after section 195); section 196's 8 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps. First attempt stopped at ok=212 on the known AbortSignal.timeout flake ("timeout signal is not aborted synchronously", an early section unrelated to this change); the re-run was clean. Both attempts reported.
- Fixture re-runs through the worktree build: q4a / q4b / q4e through the controlled instrument now match Chrome exactly on the abspos descendant (208/58, 208/76, 8/158, all 50x30).
- Changed files: engine 9a78d9f (csharp/Nct.Layout/Browser/DocumentLayout.cs -- the two scope primitives and the five sites); browser 9e967aa (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 196 and its fetcher); this entry and the investigation (h) correctness-block addendum. The user's main checkout untouched.
- Remainder: an adjacent finding, recorded in the addendum and NOT part of this item -- a no-inset positioned descendant of a flex or grid item takes its static position from the item's measure-origin layout (items are laid out at (0,0) and translated; the descendant's registration is not), reading (0,50) / (0,0) / (0,20) / (0,20) against Chrome's (8,58) / (8,8) / (8,28) / (8,28) on the audit fixtures. That is the kept layout's own registration -- a static-position mechanism question, separate from isolation.

## Nested @import conditions propagate through the expansion (Checks section 197, 2026-12-07)

Context. Step 3 of the advisor's post-K7 order (the bounded correctness block), item 3 (EARLY): the generalisation gate's Q2. An import nested inside a media/supports-conditioned import lost the enclosing condition at the second level: the gate chain (page links main.css; main.css imports mid.css under (max-width: 100px), FALSE at the gate viewport; mid.css imports inner.css unconditionally) applied inner.css's rules in NCT (333x33) where Chrome applies nothing (1264 wide, natural height). Traced root cause: the expansion recursion parses each imported sheet under the import rule as recorded in the importing sheet's probe parse, and that recorded rule is the one written in the mid sheet's text -- condition-free. The outer conditions lived only in the mid sheet's initial parse context. The review's direction was one shared provenance+conditional-context representation rather than reconstruction from flattened text.

Product change (engine 86d7bbf; browser b1f79f3). CssImportRule.ComposeInside(media, layer, supports) AND-composes media and supports (null-aware) and dotted-composes layers; the parser composes the enclosing context into every import rule at record time (ProcessImport, before the import is recorded or handed to a resolver), so the probe parse, the expansion parse and the rule splice all carry the same fully-composed rule, and composition is uniform at every level because an imported sheet's initial context is its composed import rule. The context reaches the two text-derived consumers through the same representation: @font-face rules are stamped with the parse context at parse (they previously carried no conditions at all -- a face inside @media was collected unconditionally), and the font collection evaluates the stamp -- a blocked face is never fetched, the filter runs before the fetch dedup so an unconditioned twin rule still fetches, and a blocked rule whose entry no fetchable twin shares is settled back to unloaded (FontFaceSet.MarkUnloaded), since seeding marks entries loading in anticipation of the fetch pass and an unsettled entry would hold document.fonts.ready open. @keyframes are rebuilt from per-sheet segments recorded during the expansion (imported text paired with its composed import rule; PageContext.AuthorSheetKeyframeSegments; dynamic sheets thread segments through the completion queue), parsed through a context-aware KeyframesParser.Parse that drops a segment whose import context fails and gates @media / @supports wrappers inside a segment; the historical single-string parse is unchanged for its other callers.

Fixture: Checks section 197 (15 checks). Seven engine-level checks (nested media composed onto the second level's rules and matching only where it holds; the mid sheet's own rules keeping the same condition; nested supports; layer paths composing as outer.inner; a sheet recording its own imports composed; @font-face stamped from an enclosing @media and from an import's conditions) and eight page-level checks through the gate's chain (the false media chain applying nothing -- #t 1264x18, Chrome 1264x18; the false supports chain applying nothing -- #t3 1264, Chrome 1264; the true control chain applying -- #t2 222x22; the conditioned face never fetched and left unloaded in document.fonts while the unconditional control face loads; keyframes through the false chain producing no animation and no animated value, keyframes through the true chain animating).

### Verification

- Checks: defaults 2939 / 0 failures -- the baseline was 2924 (after section 196); section 197's 15 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps. The section's first two gate attempts stopped on build breaks in this change (a shadowed local in the keyframes wrapper scan; three further ParseSheetExpandingImportsAsync call sites -- child frames and the dynamic link path -- converted to segment lists), and the third attempt ran 12 of the section's checks before the conditioned-face check read "loading" instead of "unloaded", which exposed the seeding behaviour fixed by MarkUnloaded; the final attempt was clean. All attempts reported.
- Fixture re-runs through the worktree build: the gate's imp chain over loopback HTTP matches Chrome exactly on all three elements (#t 1264x18, #t2 222x22, #t3 1264x18); the K5 @import matrix stays 12/12 (every fixture's measured elements identical to Chrome).
- Changed files: engine 86d7bbf (csharp/Nct.Layout/Browser/Cascade.cs -- ComposeInside and the font-face condition stamps; csharp/Nct.Layout/Browser/CssStylesheetParser.cs -- composition at record time, the font-face context); browser b1f79f3 (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 197 and its fetcher; src/Nct.Browser.Rendering/BrowserPageView.cs -- the segment-recording expansion, the font filter, MediaContextNow; src/Nct.Browser.Rendering/PageContext.cs -- the segments list; src/Nct.Browser.Rendering/CssAnimationTiming.cs -- the context-aware keyframes parse; src/Nct.Browser.Rendering/FontFaceSet.cs -- MarkUnloaded); this entry and the investigation (h) correctness-block addendum. The user's main checkout untouched.
- Remainder: condition evaluation for faces and keyframes happens at collection time against the view's current viewport (1024x768 fallback before the first layout, mirroring the image pass); a later resize does not re-evaluate already-collected faces or keyframes. An explicit document.fonts.load() of a condition-blocked face uses the entry-driven JS load path, which does not re-check the rule's conditions.

## Anonymous layers are keyed per stylesheet occurrence (Checks section 198, 2026-12-07)

Context. Step 3 of the advisor's post-K7 order (the bounded correctness block), item 4 (EARLY): the generalisation gate's Q3. Anonymous-layer names were minted from a per-sheet counter (CssStylesheet.NextAnonymousLayerName), so every sheet's first anonymous layer had the same name. Two sheets in one cascade merged their anonymous layers into one layer whose order position was the first sheet's: the gate fixture (three style elements -- anonymous width 100, then a named layer at 150 beside an anonymous 200) read 150 in NCT against Chrome's 200, where three distinct layers put the last anonymous layer on top.

Product change (engine ab55233; browser 2c5dd12). The parser stamps each sheet with a host-supplied occurrence key (CssStylesheet.AnonymousLayerKey, from the new sheetKey parameter on Parse / ParseImported), and minted anonymous-layer names carry the key when one is present; unkeyed parses (built sheets, engine-level parses) mint exactly the historical names, so single-sheet behaviour is unchanged. Both minting sites (an anonymous @layer block; the bare layer keyword in an @import prelude) go through the sheet, so one seam covers both. The browser keys a collected sheet by its element id -- stable across the probe and expansion parses and every re-parse of the same element -- and composes an imported sheet's key as the importer's key plus the import's position, so the same URL imported from two places is two occurrences while one sheet's two parses agree (imports enumerate in the same order in both). Child-frame sheets are keyed under a frame prefix, dynamic sheets by their element, shadow sheets by host and style element.

Fixture: Checks section 198 (7 checks). Four engine-level checks (two keys mint different names for identical text; the same key mints the same name across parses; an unkeyed parse keeps the historical name; an imported sheet's key composes with its layer path) and three page-level checks (the gate fixture verbatim reads 200; the same shape with the second sheet linked reads 200; two imported sheets' anonymous layers stay distinct -- the last import's layer wins at 60, where a collision reads 45).

### Verification

- Checks: defaults 2946 / 0 failures -- the baseline was 2939 (after section 197); section 198's 7 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps. The section's early attempts stopped on Checks-authoring breaks (a fetcher written against the raw fetcher interface instead of the suite's PageFetcher base; a view-construction idiom corrected to the suite's session form) and one real harness lesson: the fetcher must override FetchCheckedAsync, whose base implementation is the real network -- the linked shape first failed on a DNS lookup for the fake host, not on the layer logic. The final attempt was clean. All attempts reported.
- Fixture re-runs through the worktree build: the gate's Q3 fixture reads 200 (Chrome 200) and the linked variant reads 200 through the App over loopback HTTP, NCT and Chrome identical.
- Changed files: engine ab55233 (csharp/Nct.Layout/Browser/Cascade.cs -- the occurrence key and keyed minting; csharp/Nct.Layout/Browser/CssStylesheetParser.cs -- the sheetKey parameters); browser 2c5dd12 (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 198 and its fetcher; src/Nct.Browser.Rendering/BrowserPageView.cs -- key supply at every parse site); this entry and the investigation (h) correctness-block addendum. The user's main checkout untouched.
- Remainder: none for this item. Keys are per element occurrence within one collection; a sheet re-collected after a DOM move keeps its element id and therefore its key, which is the intended occurrence identity.

## Stylesheet base is the final response URI; the font dedup key gains the base (Checks section 199, 2026-12-07)

Context. Step 3 of the advisor's post-K7 order (the bounded correctness block), item 5 (EARLY). Two related base-identity defects. (1) A stylesheet's base must be its final response URI after redirects (the CSSOM/fetch rule). Probe (a custom redirect server; fixtures in C:\dev\cb-fix\r5): a sheet at /redir/main.css answering 302 to /real/main.css, whose relative @import names different files in the two directories -- Chrome read 222 (the import resolved against /real/), NCT read 111. The transport already carried the final URI (FetchedPage.FinalUri, populated from the response's request message); every fetched-sheet parse used the request URI as the sheet URI instead. (2) The section 173 font dedup key (family + sources + weights + style, sources as written) deduped the same family declared with the same relative source under two different stylesheet bases into one face.

Product change (browser da187b8; no engine change). The five fetched-sheet parse sites (the collection's legacy and scheduled fetches, the import expansion, dynamic links, child frames) pass FetchedPage.FinalUri into the expansion, so the sheet's BaseUri -- and everything resolved from it (nested imports, url()s, font sources) -- is the final URI; the import cycle-cut chain still keys on request URIs, since it tracks the expansion in flight rather than bases. The font dedup key is now built by PageFontFace.RuleKey with the rule's stamped BaseUri appended, and the FontFaceSet entry identity (GetOrAddRule) matches on the base as well, with PageFontFace carrying it -- so the same family + relative source under two bases seeds two entries and fetches both sources; the section 197 blocked-face shared-entry test compares the base too.

Fixture: Checks section 199 (6 checks), through a fetcher that simulates the redirect exactly as the real transport reports it (the /redir/main.css response carries FinalUri /real/main.css): the redirected sheet's import resolves against the final URI (#t 222; the request base reads 111) and the request-directory import is never fetched; the same family + relative source under two bases is two document.fonts faces, both loaded, with both bases' sources fetched once each; a face declared in the redirected sheet loads from the final base while the request-base source (undecodable bytes) is never fetched.

### Verification

- Checks: defaults 2952 / 0 failures -- the baseline was 2946 (after section 198); section 199's 6 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Fixture re-runs through the worktree build: the redirect probe over real HTTP now reads 222 in NCT, matching Chrome (was 111).
- Changed files: browser da187b8 (src/Nct.Browser.Rendering/BrowserPageView.cs -- FinalUri at the five parse sites, the RuleKey-built dedup key; src/Nct.Browser.Rendering/FontFaceSet.cs -- RuleKey's base parameter, PageFontFace.BaseUri, the entry identity; src/Nct.Browser.Checks/Program.cs -- section 199 and its fetcher); this entry and the investigation (h) correctness-block addendum. The user's main checkout untouched.
- Remainder: none for this item. FetchedPage.FinalUri from the suite's fake fetchers is the request URI by construction, so only transports that follow redirects (the real one) observe the change.

## Grid fractions: find-the-size-of-an-fr with freezing; fr minimum rejected; real length context (Checks section 200, 2026-12-07)

Context. Step 3 of the advisor's post-K7 order (the bounded correctness block), item 6 (EARLY): the generalisation gate's Q1, with the brief's two riders. Probes first (one fixture, four grids; C:\dev\cb-fix\r6): (a) minmax(100px,1fr) 1fr in 300px read 100/100 in NCT against Chrome's 150/150 -- the fraction step subtracted the flexible tracks' own base sizes from the space they share. The freezing shape minmax(200px,1fr) 1fr read 200/50 against Chrome's 200/100. (b) minmax(1fr, 100px) laid out as two columns in NCT (the fractional minimum silently mapped to 0); Chrome drops the declaration (items stack full width). (c) 10em tracks in a font-size:10px grid read 160 in NCT against Chrome's 100: track lengths resolved against a hard-coded CssLengthContext(16, 16, null, 0, 0).

Product change (engine c45228e; browser f5a21c8). GridFormatting.ResolveTracks' flexible step is now the spec's find-the-size-of-an-fr: the sharable space is what remains after the non-flexible tracks and the gaps; each flexible track takes the larger of its base and factor x the fr size; a track whose base exceeds its share freezes at its base, leaves the pool, and the fr size is recomputed over what remains; with no space left, flexible tracks take their bases. ParseEnd rejects a fractional minimum with FormatException (the min end's grammar admits no <flex>), so the whole template falls back as for any unreadable template. ParseTemplate gains a context overload and DocumentLayout's grid layout passes the container's own width context for both axes; the context-free overload keeps the historical default context for its other callers.

Fixture: Checks section 200 (8 checks). Four engine-level checks (150/150; the freezing shape 200/100; the fr minimum rejecting; 10em at a 10px font resolving to 100 under an explicit context) and the same four shapes on a page through a fetcher (item widths 150/150 and 200/100; the dropped template's items stacked at 400 with the second below the first; the em tracks at 100/100).

### Verification

- Checks: defaults 2960 / 0 failures -- the baseline was 2952 (after section 199); section 200's 8 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, first attempt clean.
- Fixture re-runs through the worktree build: the probe fixture is byte-identical to Chrome on all eight items (positions and widths). The K3 fixture battery re-run against this build reads identical compare summaries to its recorded state on all 50 recorded fixtures (the recorded residuals stand; no regressions from the sizing change).
- Changed files: engine c45228e (csharp/Nct.Layout/Browser/GridFormatting.cs -- the flexible step, the fr-minimum rejection, the context overload; csharp/Nct.Layout/Browser/DocumentLayout.cs -- the context at the two template parse sites); browser f5a21c8 (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 200 and its fetcher); this entry and the investigation (h) correctness-block addendum. The user's main checkout untouched.
- Remainder: the maximize step still runs before the flexible step with flexible tracks held at their bases (the spec's order); percentage and content-sized flexible bases keep their existing readings. Indefinite-axis fraction sizing (content-sized) is unchanged.

## Front-info corpus: GNU removed, National Archives admitted in its slot (2026-12-07)

User decision, 2026-12-07: gnu.org is removed from the front-info corpus and archives.gov takes its exact slot -- document group, position 6 of the group (after Project Gutenberg, before SQLite). The corpus counts are unchanged (document 7 / rich 15 / application 3) and the array order is otherwise untouched. The new entry is {"name":"National Archives","url":"https://www.archives.gov/","group":"document"} in front-info/sites.json; its derived slug is archives-gov, and the template index list carries "National Archives" at entry 06.

Reason: availability, not rendering. GNU was unreachable from the rig across the whole generalisation-gate window -- the gate's GNU verdict was deferred for exactly that reason -- and it failed the 2026-12-07 00:00 publish capture the same way (network no-response; the exit-2 transport failure whose mislabelled failure line the pipeline fix has since corrected). A generalisation target that will not answer cannot serve. This is an availability removal, not a rendering verdict on GNU: no NCT rendering conclusion about gnu.org is recorded or implied, and the gate's deferred GNU measurement is moot, not failed.

Generalisation-gate transfer: Archives.gov becomes the independent document-centred generalisation target in GNU's place. At the next gate opportunity it is measured unadapted -- no engine change aimed at its structure first -- with discrepancies classified before any product change, the same discipline the gate applied to GNU.

Admission check (2026-12-07, from the rig, through the capture scripts' own path; NCT snapshot a03a132 / engine 4cb78d6): a direct fetch of https://www.archives.gov/ returned 200 with the real homepage (title "National Archives | Home", served via CloudFront). Chrome for Testing 158 captured it ok (httpStatus 200, finalUrl unchanged, screenshot written). NCT captured it ok (exit 0, finalUrl unchanged, screenshot written; the report carries the site's own stylesheets). Both engines received the intended site; neither met a challenge or a block page.

USA.gov remains a recorded reserve: it was the advisor's reserve candidate for this slot, and the user chose Archives.gov as the more document-like candidate. The advisor was not re-consulted on the swap; this entry is the record for the next check-in.

Changed files: front-info/sites.json (the GNU entry replaced in place), front-info/index.html (index entry 06), this entry. publish.ps1 needed no change: its validation is fully generic (the 25-site count and the document,rich,application group-order check; no site membership is named anywhere in it). No manual publish: the next 4-hourly run picks the new corpus up through the repo-head gate. The gnu.org screenshots already on the server stay there as unreferenced orphans under the additive-only publish rule.

## NormalizeDisplayValue validates the display grammar (Checks section 201, 2026-12-07)

Context. Step 3 of the advisor's post-K7 order (the bounded correctness block), item 7 (EARLY, sequenced before line-clamp per the review). NormalizeDisplayValue mapped the CSS Display two-value syntax by dropping parts it did not recognize: a trailing list-item was stripped and the remainder mapped alone, so "flex list-item" and "none list-item" silently became a plain list-item, while unrecognized orderings ("flex block") fell out as unimplemented. Chrome's acceptance was probed value by value over CDP (59 values; inline retention plus computed display) and follows the grammar exactly: a list-item form is a set -- one list-item, at most one outside (block / inline), at most one inside (flow / flow-root), in any order; a two-keyword form is one outside and one inside (flow / flow-root / flex / grid / table / ruby) in either order; everything else (flex list-item, none list-item, inline block, block flow flow, block table-cell, inline-grid block, run-in combinations) is dropped as an invalid value.

Product change (engine 3718336; browser 8601d95). NormalizeDisplayValue validates the grammar: a valid form maps to its legacy keyword (order-free pairs included); an invalid combination is returned unchanged, so IsImplementedDisplayValue rejects it and both cascade paths -- the offer-time filter and the var() computed-value-time recheck -- drop the declaration as an invalid value under the section 174 rule. Every valid list-item form maps to the engine's one list-item kind (Chrome computes inline and flow-root list items to two-value forms; box generation has no separate kind -- a recorded approximation). "inline table" still normalizes to inline-table and fails the implemented-set test, as before.

Fixture: Checks section 201 (14 checks). Nine engine-level checks (order-free pairs preserved; flow-root pairs mapped; inline table normalized; all valid list-item forms mapping to list-item; flex list-item, none/contents list-item, and the two-outsides / two-insides / internal / legacy combinations rejected; single keywords judged as before) and five page-level checks through computed style (flex list-item and none list-item dropping to the earlier block declaration; flex block computing to flex; inline flow-root list-item taking the list-item kind; a var() resolving to flex list-item unset at computed-value time).

### Verification

- Checks: defaults 2974 / 0 failures -- the baseline was 2960 (after section 200); section 201's 14 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps. The first attempt ran 13 of the section's checks and read an EMPTY computed value on the var() shape where the check expected the initial "inline"; the check now pins the measured landing (below) and the re-run was clean.
- Landing note: browser main moved during this item (a front-info corpus commit, d764fae, touching no code in this change); the browser commit was rebased onto it and the gates re-ran on the rebased tree (2974 / 0, ParityChecks 0) before the push.
- Changed files: engine 3718336 (csharp/Nct.Layout/Browser/CssSupports.cs -- the validating normalizer); browser 8601d95 (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 201 and its fetcher); this entry and the investigation (h) correctness-block addendum. The user's main checkout untouched.
- Remainder: inline-level and flow-root list items take the block-level list-item kind (no separate box kind); a var() resolving to an invalid display combination leaves the property unset and its computed value reads empty in NCT, where Chrome computes the initial "inline" -- the var path's standing landing from section 174, observed and pinned here, not changed.

## Bounded correctness block closed (sections 195-201, 2026-12-07)

The advisor's step 3 is complete: all seven items landed as their own sections, each fixture-first where a question was open, each with its own gates (Checks defaults + ParityChecks, explicit worktree paths; flakes and build breaks reported per landing in the entries above). Section 194 was the parallel DS tranche's (additive module registration), landed alongside. Checks moved 2906 / 0 to 2974 / 0 over the block (68 new checks: sections 195-201 at 10 + 8 + 15 + 7 + 6 + 8 + 14); ParityChecks exit 0 at every landing. The K5 @import matrix stayed 12/12 through the import work; the K3 fixture battery re-read identically after the grid sizing change.

Block boundary: the kevlar anchor holds -- bb-replay against the baseboot capture: pass done, 0 diagnostics, settled at 1315 elements. Refresh-shortcuts from the geometry worktree: the verified Debug snapshot is 20261207-120006-e85ffa14 (browser 7377361 / engine 3718336, dirty=false), carrying this block and the DS tranche's section 194 change, as intended.

Final heads: browser main 7377361; engine main 3718336. Open items recorded by the block and not taken (each in its item entry): the flex/grid kept-layout static-position finding beside section 196 (unowned); section 197's collection-time condition evaluation (no resize re-evaluation; the JS load path does not re-check a blocked face); section 201's two pinned landings (the single list-item kind; the empty computed value on the var path). Next per the advisor's order: step 4 -- calc min() / max() / clamp() in the shared value layer.

## Front-info corpus: Microsoft removed, USA.gov admitted in its slot (2026-12-07)

User decision, 2026-12-07: microsoft.com is removed from the front-info corpus and usa.gov takes its exact slot -- rich group, last position of the group (after Library of Congress, before the application group). The corpus counts are unchanged (document 7 / rich 15 / application 3) and the array order is otherwise untouched. The new entry is {"name":"USA.gov","url":"https://www.usa.gov/","group":"rich"} in front-info/sites.json; its derived slug is usa-gov, and the template index list carries "USA.gov" at entry 22.

This removal closes Microsoft's corpus disposition. The diagnostic of record (entered 2026-12-06 with the front-info residuals) classified the refusal as (A) a server-issued persistent refusal: microsoft.com answers NCT with Microsoft's own block page over its Akamai edge, HTTP 200, stable across repeated captures, and the user-agent string is positively excluded as the discriminator (curl from the same host was refused identically under NCT's UA, Chrome's exact UA and curl's default UA); what the server keys on was not determined (the TLS fingerprint and the protocol/header profile were not observable from the captures taken). Under the standing website-access position the outcome is recorded as an access limitation, not engineered around: no impersonation, no header forgery, no workaround. The user's stated reason for the removal matches the classification: the site shows an anti-bot wall. Removal from the corpus is not forgetting: Microsoft is preserved as a named website-access investigation outside the corpus, and the diagnostic record stands.

USA.gov was the advisor's original .gov recommendation for a corpus slot and the recorded reserve; the user has now specified a .gov replacement, so this supersedes the earlier Lobsters-into-Group-A contingency, which was conditional on a non-.gov replacement.

Admission check (2026-12-07, from the rig, through the capture scripts' own path; NCT snapshot 20261207-120006, browser 7377361 / engine 3718336): a direct fetch of https://www.usa.gov/ returned 200 with the real homepage (title "Making government services easier to find | USAGov"). Chrome for Testing 158 captured it ok (httpStatus 200, finalUrl unchanged, screenshot written; one subresource failed with net::ERR_BLOCKED_BY_ORB, an ordinary ORB note). NCT captured it ok (exit 0, finalUrl unchanged, screenshot written; the report is a 1.9 MB layout dump of the real page). Both engines received the intended site; neither met a challenge or a block page.

Changed files: front-info/sites.json (the Microsoft entry replaced in place), front-info/index.html (index entry 22), this entry. publish.ps1 needed no change: its validation is fully generic (the 25-site count and the document,rich,application group-order check; no site name or group membership is named anywhere in it). No manual publish: the next 4-hourly run picks the new corpus up through the repo-head gate. The microsoft.com screenshots already on the server stay there as unreferenced orphans under the additive-only publish rule.

## Calc min()/max()/clamp() in the shared value layer (Checks section 202, 2026-12-07)

Context: block step 4 of the simple-first geometry stage (the advisor's order after the bounded correctness block). The generalisation gate's family C measured the gap: min()/max()/clamp() were not evaluated in the shared value layer -- clamp(20px, 5vw, 40px) as a font-size gave an 18px line box against Chrome's 47; width: min(200px, 50%) read 1264 against Chrome's 200; width: max(200px, 50%) read 1264 against 632 -- while basic calc() arithmetic agreed (calc(100px + 10%) = 226.4 in both). The live share was the Gutenberg slogan pair (~-36 from font-size: clamp(2rem, 3.8vw, 2.2rem)). The K2 tranche-2 addendum had recorded the implementation shape: CssCalc gains function nodes resolved at ResolveLength time, because a linear sum cannot order mixed units before a resolution context exists.

Fixture first: a 35-probe matrix against Chrome for Testing (widths, a padding, a negative margin, font sizes, line heights, a flex gap, nesting in both directions, arithmetic over function results, the invalid set). Chrome's edges: clamp(300px, 100px, 200px) = 300 (a minimum above the maximum yields the minimum); a percentage argument against an indefinite base leaves the value unresolvable -- height: min(200px, 50%) in an auto-height parent behaves as automatic (its 30px content height), the percentage does not resolve to zero; mixed number/length arguments, wrong argument counts, empty argument lists and untypeable arguments (an angle) are invalid values, dropped by both engines. NCT pre-fix dropped every function probe.

Product change (engine 7cb1de8; browser 59cd5e9). CssCalc keeps its linear-sum representation and gains an optional node tree: plain sums and folded numbers as leaves, min/max and clamp nodes, and product/quotient nodes for arithmetic over function results. Ordering happens in ResolveLength against the caller's resolution context, so percentage arguments resolve deferred, exactly as plain calc terms already did. All-number functions fold to a plain number at parse time. Arguments must agree in type (all numbers, or all lengths/percentages); an invalid argument set is an invalid value under the section 174 rule, and an unresolvable argument makes the whole function unresolvable, which the property layer reads as unset -- the indefinite-base behaviour is the deferred design's consequence, not a special case. Every property resolving through the shared layer gains the functions with no property-specific code (widths, heights, margins, paddings, font sizes, line heights, flex gaps, media features, supports validity). Two boundaries: grid track sizes do not share the layer (GridFormatting parses track tokens through CssLength directly; minmax() is grid grammar), so math functions in track sizing remain unsupported there; the layer carries no angle/time/frequency types, so angle-typed functions stay unparseable exactly as angle calc() terms were.

Fixture: Checks section 202 (24 checks). Sixteen value-level checks (min/max basics, clamp both directions and the min-above-max case, single- and many-argument forms, em resolution against the context font, nesting in both directions and function-in-function, arithmetic over nodes, folded number functions, the Gutenberg slogan resolving to 35.2px through CssFontSize.Resolve, the deferred-percentage null behaviour, the zero-factor product, negative arguments, the invalid set) and eight page-level checks (widths 200 / 300 / 410, an invalid min leaving the box automatic at 1000, the slogan line box at 38.72, line-height min(2, 3) reading 20, the indefinite-base height reading its 30px content, the padding clamp reading 130). Post-fix the fixture matrix matches Chrome on all 42 compared elements.

### Verification

- Checks: defaults 2998 / 0 failures -- the baseline was 2974 (after section 201); section 202's 24 checks are the only additions. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps, ok lines counted from raw output.
- Kevlar anchor: bb-replay against the baseboot capture -- pass done, 0 diagnostics, settled at 1315 elements.
- Gutenberg re-measurement (census instrument settings, the new snapshot): the slogan pair is closed -- H1 38.72 against Chrome's 38.72 (gate: 17.60 against 38.72); sub-slogan 84.48 against 84.47 (gate: 69.60 against 84.47) at width 1152, Chrome's width (gate: 960). Headline 334 paired / 15 within / median edge 246.36 / 168 height-exact against the gate's 334 / 11 / 218.65 / 166; the body height delta +417.76 is the gate's decomposition with the slogan term removed (gate: +382 = slogan -36 + card growth +418) -- the residual is the recorded family D card growth, and the median's rise is that mass distributing across this run's rotated card content.
- Landing note: browser main moved during this item (4535fe1, the front-info corpus change -- Microsoft removed, USA.gov admitted; no code overlap); the browser commit was rebased onto it and the Checks gate re-ran on the rebased tree (2998 / 0) before the push. Refresh-shortcuts from the geometry worktree: verified Debug snapshot 20261207-122528-921086f9 (browser 59cd5e9 / engine 7cb1de8, dirty=false).
- Changed files: engine 7cb1de8 (csharp/Nct.Layout/Browser/CssValues.cs -- the CssCalc function nodes); browser 59cd5e9 (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 202 and its fetcher); this entry and the investigation (h) step-4 addendum. The user's main checkout untouched.
- Remainder: math functions in grid track sizing (the track grammar does not share the value layer); angle/time/frequency-typed arguments (the layer carries no such types). Next per the advisor's order: step 5 -- line-clamp as real line construction.

## Line-clamp as real line construction (Checks section 203, 2026-12-07)

Context: block step 5 of the simple-first geometry stage, item 1 (family D, line construction). The generalisation gate's accounting put ~+418 of Gutenberg's body growth on the Latest Books cards: each .cover_title title grew past its clamp (dh +138..+148 per title at census), and each .cover_image cell carried the same growth again by flex stretch. The live rule (gutenberg-globals.css) is the legacy combination: display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 3; overflow: hidden. NCT dropped all three declarations (the display value unimplemented, the two properties unknown), so titles laid out at natural height. The advisor's shape for the fix, binding: implement the combination as line construction, not container-height arithmetic -- the box lays out its lines, clamps to N, the last kept line carries Chrome's ellipsis treatment, clipped content contributes nothing beyond the clamped box, and the clamped box participates in flex/stretch contexts at its clamped size.

Fixture first: a 15-fixture matrix pinned against Chrome for Testing before the fix (Arial 20px/25px, a 200px box, 20 four-letter words = 5 natural lines). Chrome's combination is exact: box-orient absent means NO clamp (the natural 125 in both engines); horizontal orient is inert; no -webkit-box display is inert; line-clamp: none is inert; overflow: hidden is NOT required (Chrome clamps at 50 with overflow visible). Heights: clamp 1/2/3 read 25/50/75 against NCT's pre-fix 125 for all; a flex sibling stretches to the clamped height (50/50 against NCT's 100/100); padding 10 + border 2 read 74; content shorter than the clamp and content exactly filling it take no ellipsis and keep natural height. The ellipsis rule was pinned three ways (CDP Range probes, screenshot pixel analysis, exact string-width probes): the last kept line is truncated character by character from its end until kept width + ellipsis width fits the line interval; the ellipsis (U+2026, advance 1em -- 20.00px at Arial 20px) takes the place of the first dropped character, after any space preceding the cut; a word that cannot lose even one character within the interval drops whole (the c2 line-2 case), a word with room keeps its characters plus the ellipsis appended (cplus), and a single over-wide word truncates mid-word (cwide: 16 of 30 characters). Two surface divergences recorded, not geometry: Chrome's Range/line records still report all lines of a clamped box (clipped lines remain in its layout tree at unclamped positions) where NCT removes them -- painted output and element boxes agree, Range-based line lists differ; and Chrome computes display as "flow-root" for a clamped -webkit-box ("-webkit-box" when horizontal or unclamped) where NCT reports "-webkit-box".

Product change (engine bc12ced; browser 5eb82fc). The cascade learns the pieces: -webkit-box and -webkit-inline-box join the implemented display values, -webkit-box-orient and -webkit-line-clamp join the known properties, and box generation maps -webkit-box to a block box and -webkit-inline-box to an inline-block. In DocumentLayout, OwnLineClamp reads the combination off a box's style (the -webkit-box display, vertical orientation, a positive integer clamp; anything else is no clamp); LayoutBoxCore computes the effective clamp (a box's own combination wins; an anonymous box passes an inherited clamp through; any real child box stops the pass-through) and threads it through LayoutBlockChildren into LayoutRun. In LayoutRun, after collection and the edge-glue pass, a present clamp first runs the ordinary layout once to learn the lines; when they exceed N, ApplyLineClamp keeps lines 1..N-1, truncates line N by the pinned rule (character drops, batched while the excess is large and single-stepped at the boundary; a non-word item drops whole), removes every clipped item and the inline-element parts referencing them (the truncated item's parts are clamped to its new text length), and appends a synthetic ellipsis word item carrying the last word's font. The normal layout then runs on the clamped item list, so block height, flex stretch and baselines all see the clamped size by construction. Intrinsic sizing is untouched (Chrome agrees: the clamp does not change max-content).

Fixture: Checks section 203 (12 checks). One value-level check (the two display values implemented) and eleven page-level checks through a fetcher mirroring the fixture matrix: clamp 1/2/3 heights (25/50/75), no-ellipsis natural heights for short and exact-fit content, the padded+bordered 74, the flex sibling stretching to the clamped 50, the inert shapes (no box, horizontal orient, clamp: none), and the painted line texts of the clamped lines read through the layout records (line 1 "aaaa bbbb cccc ddd" + ellipsis; line 2 of clamp 2 ending "hhhh" + space + ellipsis; the mid-word truncation at 16 characters). Post-fix all 15 fixtures pass with heights exact and NCT's line texts identical to Chrome's painted lines. One existing check amended: section 128's "@supports (-webkit-line-clamp: 2) does not apply" pin now asserts the block applies, its text recording that section 203 superseded the pinned absence.

### Verification

- Checks: defaults 3010 / 0 failures -- the baseline was 2998 (after section 202); section 203's 12 checks less the amended section 128 pin are the movement. ParityChecks exit 0. Gates ran with explicit worktree paths (C:\dev\nct-yt1), build and run as separate steps.
- Landing note: browser main moved during this item (645ab55, the investigation (i) records from the parallel leads worktree; no code overlap); the browser commit was rebased onto it and the full Checks gate re-ran on the rebased tree (3010 / 0) before the push.
- Changed files: engine bc12ced (csharp/Nct.Layout/Browser/CssSupports.cs, BoxGeneration.cs, DocumentLayout.cs); browser 5eb82fc (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 203, its fetcher, and the section 128 amendment). The user's main checkout untouched.
- Remainder: the clamp applies per inline run through LayoutBlockChildren, so a -webkit-box whose content is block-level children interleaved with runs clamps each run independently -- unpinned by fixtures and absent from the live target (the cover titles are pure runs); RTL clamp truncation unpinned; a last kept line ending in a forced break carrying the ellipsis is unpinned. The live-target verification is in the block-closing entry below.

## A float inside inline content takes its line's position (Checks section 204, 2026-12-07)

Context: block step 5, item 2 -- the section 185 revisit the gate fixture-pinned: a float inside inline content after ~3 lines of text sat at the run's top in NCT (y16) against its line's top in Chrome (y56), the paragraph height identical (80 both). The diagnosis corrected the exploration note: in the common shape the misplaced floats never reach Collect's float branch at all. LayoutBlockChildren's run-collection loop broke the run at any floated candidate, and the floated child was then placed by the block-level float path at the block cursor -- the preceding run's BOTTOM. Collect's branch (which anchored at the run's top) only ever saw floats nested inside inline elements, the section 185 link-wrapped shape.

Fixture first: a 7-fixture set pinned against Chrome (300px paragraphs, Arial 20px/20px, 50x30 floated spans). Pre-fix, the leading float, the one-line and three-line shapes, the after-a-break shape and the section 185 shape all passed; two failed: the six-line shape read the float at y120 against Chrome's y100, and the both-sides shape read the floats at y40/y80 with the paragraph at 140 against Chrome's y20/y60 at 120. Chrome's rule, verified numerically from CDP line probes on every fixture: the float anchors to the top of the line it is encountered on when it fits in that line's remaining width (the interval's right edge minus the accounted right edge of the content before it, trailing hangs excluded); when it does not fit it anchors to the following line's top, exactly as an item that wraps. (One line, no room: +20. Three lines, no room on the third: +60. Six lines, 63.2px of room against the float's 50: the same line, +100. Both sides: the right float's anchor accounts the left float already placed, +60, and the paragraph closes at 120.)

Product change (engine 7875e51; browser 13f31a5). DocumentLayout only. (1) The block-level float path in LayoutBlockChildren is gated to non-inline-level children: a floated span or image no longer takes the block cursor. (2) The run-collection loop no longer breaks a run at a floated inline-level candidate (a positioned candidate still breaks it; a block-level float never reaches the test). Floated inline-flex/grid children keep the block path when they head an iteration and join the run when they surface mid-run, as other atomic content does. (3) In Collect's float branch the placement top is computed before placing: when items precede the float in its run, they are laid out provisionally -- the run's own layout call (LayoutAroundFloats when a float context is live), this float not yet placed -- and the anchor is the last provisional line's top; when the last collected item ends in a forced break, or the float does not fit in the last line's remaining width (content right edge, hangs excluded, against the floats-aware line interval), the anchor is that line's bottom. A float leading its run anchors at the run's top, as before, so the section 185 shapes are untouched by construction.

Fixture: Checks section 204 (7 checks) through a fetcher mirroring the fixture set: the leading float at the paragraph's top with the paragraph at 100; after one full line at +20; after three lines at +60; after six lines WITH room on the sixth at +100 (the run-bottom rule read +120); both sides at +20/+60 with the paragraph at 120 (was 40/80/140); after a forced break at +20; and the section 185 shape unchanged (the container reads its following block's 20). Post-fix all 7 fixtures pass with positions exact, and the full clamp fixture set re-ran clean under the same build (the shared line-construction ground with section 203 undisturbed).

### Verification

- Checks: defaults 3017 / 0 failures (baseline 3010; section 204's 7 are the only additions). ParityChecks exit 0. Gates with explicit worktree paths, build and run separate.
- Changed files: engine 7875e51 (csharp/Nct.Layout/Browser/DocumentLayout.cs); browser 13f31a5 (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 204 and its fetcher). The user's main checkout untouched.
- Remainder: none for the pinned rule. The provisional layout runs once per mid-run float; a run dense with floats pays it per float -- a construction cost, not a behaviour gap, and no live page in the corpus exercises it.

## Pre white-space and pre-line (Checks section 205, 2026-12-07)

Context: block step 5, item 3 -- the gate's family D findings D1/D2. D1: the UA/default white-space: pre for <pre> did not reach line construction (a <pre>'s newlines collapsed to one line: 1280x18 on one line against Chrome's three), while author white-space: pre on a div worked -- the gap was the UA value's path, not the line builder. Source-confirmed: the UA sheet carried pre's display and its 1em margin but no white-space and no font-family, so the cascade handed line construction the collapsed default. D2: white-space: pre-line was not honoured in line construction at all (a pre-line div read one line against Chrome's two).

Fixture first: a 7-fixture set. Pre-fix: parser-delivered and script-set <pre> text both collapsed (D1 confirmed); pre-line collapsed its newlines (D2 confirmed); a pre-line soft-wrap fixture passed by height coincidence only (four lines either way, different line texts -- the Checks therefore assert line texts, not heights, for that shape); pre-wrap PASSED pre-fix (its preserved path already worked; reported, not fixed); a long-line <pre> soft-wrapped in NCT against Chrome's overflowing line; the author-pre control div (white-space: pre + monospace) read 57 in NCT (3 lines at Courier New 16px) against Chrome's 45 -- the standing UA-monospace class (Chrome: Consolas at its 13px fixed size; NCT: Courier New at the inherited size), recorded in tools/compare/README.md as not-yet-adopted and out of this item's scope.

Product change (engine ef59ef5; browser 30b5d48). (1) The UA sheet gains Chrome's rule for the pre-formatted elements: pre takes white-space: pre and font-family: monospace (xmp and listing take the same rule with their block display and margin). (2) pre-line in Collect: the collapsing scan is extracted unchanged into a local function (ScanCollapsed over a text segment with its base offset -- the same code path normal flow uses, so collapsing behaviour cannot drift between the modes), and a pre-line text node is split at its newlines (LF, CRLF, CR, FF), each segment scanned, with a forced break emitted between segments. Two incidental normalizations ride the extraction, behaviour-identical: the moved scan's literal ideographic-space characters (U+3000 in a char literal and a measure string) are written as \u3000 escapes and one moved comment's em dash as --, so the landing's added lines are ASCII (the guard counts moved lines as added).

Post-fix: the parser and script-set <pre> fixtures both read 57 at the 16px margin offset -- geometrically identical to the author-pre control, which is the fix's acceptance shape; the residual against Chrome (45 at 13) is the recorded monospace class, untouched. Pre-line reads Chrome's lines exactly (collapse + forced breaks + soft wrap); the long-line <pre> no longer wraps; pre-wrap is unchanged. One harness observation, recorded not fixed: in the Checks view, a post-navigation textContent set on an initially empty <pre> does not rebuild its text boxes (its height stays 0), so the script-set shape is asserted at app level by the fixture (fx205 p2, 57 post-fix) and the Checks assert the parser-delivered shape; whether the staleness is the harness's snapshot or a product invalidation gap is not established by this item's evidence.

Fixture: Checks section 205 (7 checks): the parser <pre>'s three line texts through the layout records; a <pre> geometrically identical to the author pre+monospace div; pre-line's collapsed line texts; pre-line's soft-wrap line texts with the forced break in place; pre-wrap pinned as found (two lines, 50); and the UA white-space and monospace family reaching <pre>'s computed style.

### Verification

- Checks: defaults 3024 / 0 failures (baseline 3017; section 205's 7 are the only additions). ParityChecks exit 0. Gates with explicit worktree paths, build and run separate. The ASCII guard over the engine diff reads 0 non-ASCII in added lines after the normalization above.
- Changed files: engine ef59ef5 (csharp/Nct.Layout/Browser/Cascade.cs -- the UA rule; DocumentLayout.cs -- ScanCollapsed and the pre-line branch); browser 30b5d48 (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 205 and its fetcher). The user's main checkout untouched.
- Remainder: the UA-monospace class stands as its own decision (Chrome's fixed default size and family for monospace text), not taken here; plaintext takes no UA rule in this change (unexamined).

## Block step 5 closed: family D (sections 203-205, 2026-12-07)

The advisor's step 5 is complete: line-clamp as real line construction (203), the section 185 float-placement revisit (204), and pre white-space / pre-line (205), each its own landing with its own Checks section, fixture-first, gates per landing (Checks defaults + ParityChecks, explicit worktree paths; no gate flakes this block -- the two Checks failures met were the section 128 pin section 203 superseded and this block's own section 205 harness shape, both resolved in their entries). Checks moved 2998 / 0 to 3024 / 0 over the block (26 new checks: 12 + 7 + 7); ParityChecks exit 0 at every landing.

Tranche boundary: the kevlar anchor holds -- bb-replay against the baseboot capture: pass done, 0 diagnostics, settled at 1315 elements. Refresh-shortcuts from the geometry worktree: the verified Debug snapshot is 20261207-134332-6ba97fcb (browser 30b5d48 / engine ef59ef5, dirty=true -- the dirt is the untracked tools/compare/__pycache__ directory in the worktree; the code is exactly the landed commits).

Gutenberg re-measurement (census instrument settings, the new snapshot; gutpost pipeline as at step 4): headline 334 paired / 18 within / median edge 97.54 / 168 height-exact, against step 4's 334 / 15 / 246.36 / 168. The title-cell accounting, the item the tranche aimed at: all 20 .cover_title cells read dh -0.02 (NCT median height 57.02 against Chrome's 57.05), where the gate read dh median +58.15 over a +13.17..+173.35 range (NCT 115.20 against 57.05); all 20 .cover_image cells and all 20 card containers read the same -0.02 (gate: the same +58.15 median, carried by flex stretch). The ~+418 of card growth in the gate's decomposition is gone in full. The slogan pair stays closed (38.72 against 38.72; 84.48 against 84.47). What remains on the page is not the cards: the body height delta is +122.21, carried by below-fold sections outside this family (the largest single remaining height deltas are +65.80 and a band of +/-24 items), which is why the within count and the height-exact count barely move while the median edge falls by 60% -- the remaining mass belongs to the families the advisor's order takes next (step 6, height/flow).

Final heads: browser main 30b5d48; engine main ef59ef5. What remains of family D, precisely: (a) the block-children boundary of the clamp -- a -webkit-box with block-level children interleaved clamps each inline run independently; unpinned, and absent from the live target; (b) RTL clamp truncation and the last-kept-line-ends-in-a-break ellipsis case, both unpinned; (c) the two recorded surface divergences of section 203 (Range visibility of clipped lines; the computed display of a clamped -webkit-box reading "-webkit-box" against Chrome's "flow-root"); (d) the UA-monospace class behind the <pre> cross-engine delta (its own decision, recorded in tools/compare); (e) the section 205 harness observation on post-navigation textContent (unattributed). Next per the advisor's order: step 6 -- the remaining height/flow mechanisms (family A residuals).

## Front-info corpus: Slashdot and Tom's Hardware admitted, corpus 25 to 27 (2026-12-07)

User decision, 2026-12-07: the front-info corpus grows by two. slashdot.org is appended at the end of the document group (after SQLite) and tomshardware.com is appended at the end of the rich group (after USA.gov). The corpus counts become document 8 / rich 16 / application 3, total 27; the array order is otherwise untouched. The new entries are {"name":"Slashdot","url":"https://slashdot.org/","group":"document"} and {"name":"Tom's Hardware","url":"https://www.tomshardware.com/","group":"rich"} in front-info/sites.json; their derived slugs are slashdot-org and tomshardware-com, and the template index list carries "Slashdot" at entry 08 and "Tom's Hardware" at entry 24, with the entries after each insertion renumbered to match. The template's three corpus-count lines (the framing count, the index range and the footer range) and the README's corpus counts move from 25 to 27 in the same commit; on the three template lines the pre-existing typographic separators (middle dot, em dash, en dash) are written as HTML entities (&middot;, &mdash;, &ndash;) so the landing's added lines stay plain ASCII -- the rendered page is unchanged.

Classification, under the standing capability definition (document: served-HTML-led, readable without its scripts; rich: document-based but script- and ads-heavy). Slashdot is document: its homepage is 150 KB of served story and discussion HTML, and the content is the document. Tom's Hardware is rich: a 1.79 MB HTML shell on a script-driven publishing platform (Future's Vanilla stack) under a heavy advertising layer; the served document alone is not the product. Both placements match the starting expectation; no divergence to flag.

Admission check (2026-12-07, from the rig, through the capture scripts' own path in a scratch directory; NCT snapshot 20261207-162204, browser eec0248 / engine ef59ef5). Slashdot: a direct fetch of https://slashdot.org/ returned 200 with the real homepage (title "Slashdot: News for nerds, stuff that matters"). Chrome for Testing 158 captured it ok (httpStatus 200, finalUrl unchanged, load 678 ms; the failed subresources are advertising endpoints -- two 502s from the site's own ad service and one net::ERR_FAILED). NCT captured it ok (exit 0, finalUrl unchanged, load 4,241 ms, screenshot written; the report is a 4.9 MB layout dump of the real page, and its diagnostics record ordinary gaps -- document.write unimplemented, a few selectors skipped, one tracking pixel failing to fetch). Both engines received the intended site; neither met a challenge or a block page.

Tom's Hardware: a direct fetch of https://www.tomshardware.com/ returned 200 with the real homepage (title "Tom's Hardware: For The Hardcore PC Enthusiast", 1.79 MB of HTML, no redirect). Chrome captured it ok (httpStatus 200, finalUrl unchanged, load 31,012 ms; the failed subresources are one net::ERR_BLOCKED_BY_ORB and one advertising pixel at 403). NCT received the intended site and then failed on it: two captures (15,354 ms and 6,655 ms) both end at exit 1 with the error "Index was outside the bounds of the array" and no screenshot written. The debug log shows the document fetched and the page context published for the real URL, six @font-face registrations from the site's own CDN (vanilla.futurecdn.net), the load proceeding through its images stage, and the exception raised in a script run after publication, with no failed requests and no redirect. That is NCT's own script processing failing on the page's scripts -- a platform failure on a site that was received, not a wall: the server served NCT the same document it served Chrome, and no challenge or block page is being admitted. The site's row will show the generic failure line on the NCT side until the platform defect is fixed. This is the page the user has commissioned a targeted loading diagnosis for (sequenced after the Group B census); the December 4 sentinel had NCT loading it in 52.5 s with 938 paired elements, two module failures and three selector exceptions, so today's deterministic script-stage exception is itself a datum for that diagnosis. Admission stands on the standing rule: both engines must receive the intended site, not a challenge -- NCT rendering success is not the admission condition.

Changed files: front-info/sites.json (the two entries appended at their group ends), front-info/index.html (the index list regenerated at 27 entries; the three count lines), front-info/README.md (the corpus counts), this entry. publish.ps1 changes in the workshop only: ExpectedSites 25 -> 27, the bare count in its config (a backup is kept beside it as publish.ps1.bak-20261207-corpus27; the file otherwise carries the metrics tranche's state as landed). daily.ps1 carries no count rule -- its one "25-site" mention is a prose comment, left as is. No manual publish: the next 4-hourly run picks the new corpus up through the repo-head gate.

## Nested lists carry no UA block margins (Checks section 206, 2026-12-07)

Step 6 item 1 (gate Q5's open sub-mechanism): the SQLite sidebar's +64 displacement. Fixture-first verdict (eight shapes, s1a-s1h): NOT the site sheet's reset failing to reach nested ULs (author resets -- child and descendant forms -- reach them in NCT exactly as in Chrome) and NOT a margin-collapsing difference (a plain collapsing control agrees in both engines). Chrome's UA sheet zeroes the block margins of a list nested inside another list ("nested lists have no top/bottom margins"), with the descendant combinator -- it reaches a list nested through an intermediate div, and across the ul/ol boundary; NCT's UA sheet lacked the rule, so each nested UL cost its 1em above (inside its li) and 1em below (displacing the next item): 2 items x 2 x 16px = the gate's +64.

Fix: Cascade.CreateUserAgent gains the rule as four separate sheet.Add calls ("ul ul", "ul ol", "ol ul", "ol ol" -> margin-top: 0; margin-bottom: 0). Recorded trap: CssStylesheet.Add parses ONE complex selector and throws FormatException on a comma list; the first attempt at this section used a single comma-list Add, CreateUserAgent threw, the UA sheet broke pipeline-wide and the Checks run died deterministically in section 4. The four-Add form is the only safe spelling until Add learns lists.

Also landed in this section's browser commit, a test correction with its own evidence: section 205's pre-wrap pin ("preserved spaces wrap to two lines at 50") failed deterministically on the step-6 base tree. A/B (the engine change stashed) reproduced the failure identically, so it pre-exists step 6. Chrome measures the fixture's sequence at 87px in its 90px box -- one line, height 25 -- and NCT agrees at 25; the pin recorded a font-state-dependent wrap within 3px of the threshold. The fixture now uses a 60px box, where both engines wrap decisively to the pinned two lines (verified in the harness in both engines before the change). The same re-measurement found a real defect, recorded here as an open item for family D's white-space leg: NCT's pre-wrap INTRINSIC measure under-counts preserved spaces (a shrink-to-fit probe reads 75.6 against Chrome's 87.0 max-content).

Surface note: the section's computed-style check pins the surface's specified-token echo ("0"; a top-level list reads "1em"); Chrome resolves both to px ("0px", "16px") -- a standing surface difference of the class the generalisation gate recorded for textAlign, not a layout difference. All eight geometric checks are relational and unaffected.

### Verification

- Checks: defaults 3033 / 0 failures (baseline 3024; section 206's 9 are the only additions, and the corrected 205 pin passes). ParityChecks exit 0. Live-shape verification: the s1a fixture's sidebar height delta fell from +64.4 to +0.4 (the standing font-metric class).
- Changed files: engine fd41545 (csharp/Nct.Layout/Browser/Cascade.cs); browser 2761a06 (the engine pointer; src/Nct.Browser.Checks/Program.cs -- section 206, its fetcher, and the section 205 pin correction).

## Flex line breaking uses the clamped hypothetical size (Checks section 207, 2026-12-07)

Step 6 item 2 (gate family A): the Wikipedia sister-projects columns. Fixture-first verdict: the real construction is display:flex with flex-wrap:wrap, items flex: 1 0 25% with min-width: 20em. ResolveMain's line breaking summed the UNCLAMPED flex base (238.5 in the 954px container), packing three items per row before the size array clamped each to 320 and overflowed; its own size array already started from the clamped value. Chrome breaks on the hypothetical main size -- the base clamped by min/max (flexbox 9.3) -- and lays two grown 477px items per row.

Fix: ResolveMain's line breaking computes each item's outer size through the existing ClampMain. A max-width shape pins the other clamp direction; an unclamped control guards the plain path.

### Verification

- Checks: defaults 3039 / 0 failures (section 207's 6 added). ParityChecks exit 0. The w1a fixture (the real construction) is exact post-fix: 12 items at 477, two per row, the list 954x306 identical to Chrome.
- Changed files: engine 7f93e16 (csharp/Nct.Layout/Browser/FlexFormatting.cs); browser 04ab580 (pointer; Program.cs section 207 + fetcher).

## Flex auto margins absorb free space (Checks section 208, 2026-12-07)

Step 6 item 6 (the leads investigation's arXiv side finding). Fixture-first verdict: an auto margin on a flex item absorbed nothing -- Edges() resolves auto to 0 and ResolveMain had no auto-margin concept -- so margin-right: auto packed the items at the start, margin-left: auto did not push its item, and justify-content: flex-end won over an auto margin that should have eaten the free space first.

Fix (flexbox 9.7): FlexItem gains main-axis auto flags; ResolveMain distributes a line's remaining free space equally among its auto margins after grow/shrink, before justify-content (which then sees none); the placement loop resolves cross-axis auto margins the same way (both share -- the item centres; one takes all) and they pre-empt alignment and stretch for the item. MarginAuto now answers for every side (its shorthand switch previously answered for left/right only; the existing left/right answers are unchanged).

### Verification

- Checks: defaults 3046 / 0 failures (section 208's 7 added). ParityChecks exit 0. The f208 fixture set (end-push, start-push, both-sides centring, cross-axis push, column main axis, auto-over-justify, no-auto control) agrees with Chrome on every element post-fix (compare verdict clean).
- Changed files: engine 229f152 (FlexFormatting.cs; DocumentLayout.cs -- MarginAuto, the marginAutos record, the placement loop); browser de0fd06 (pointer; Program.cs section 208 + fetcher).

## Replaced leaves are flex/grid items; whitespace-only runs are not items (Checks section 209, 2026-12-07)

Step 6 item 5 (the leads investigation's OpenStreetMap item). Two mechanisms, both fixture-proven. (1) BoxGeneration blockifies inline-level children of flex/grid parents BEFORE the element branches, and the img/canvas/iframe/svg branches then re-assign InlineBlock for display:inline -- so a display:inline image inside a flex container kept an inline-level kind, joined the container's inline run as a run member instead of becoming an item, and stacked with the run's text: the OSM title anchor measured 63 tall against Chrome's 35, and two images in a plain flex row picked up the run's strut descent (39 against 35). The replaced leaves are blockified again just before the box is added; form controls are NOT re-blockified (their run-entry path in flex layout is established, section 188). (2) A whitespace-only text run between two items became an item and attracted gaps (+4.4 on its anchor, +4.3 on the next item); per item construction an anonymous item containing only whitespace is not rendered. Chrome drops it under white-space: pre and pre-wrap too (measured), so the flex and grid entry loops drop such runs unconditionally -- in grid the phantom run took a track and wrapped the next item to a second row. The containers' own intrinsic measures walk the same children, so Max/MinContentOuter skip whitespace-only text children of flex/grid containers too, and such children no longer count for the flex gap term -- an inline-flex anchor's fit-content width carried the same +4 phantom after its items were already right.

Observation recorded, not taken: in a definite-width grid container Chrome stretches auto tracks to fill (the f209 grid shape reads tracks of 626/650 against NCT's content-sized 31/54). Item placement is exact; track stretching is a separate grid-sizing mechanism.

### Verification

- Checks: defaults 3051 / 0 failures (section 209's 5 added). ParityChecks exit 0. The f209 shapes (OSM anchor, whitespace between items, image pair, grid whitespace, pre/pre-wrap) match Chrome post-fix except the recorded track-stretch widths.
- Changed files: engine 464b323 (BoxGeneration.cs; DocumentLayout.cs); browser 2d44185 (pointer; Program.cs section 209 + fetcher; rebased over the concurrent front-info landing 5d79d25).

## vertical-align: middle for atomic inline items (Checks section 210, 2026-12-07)

Step 6 item 3(i) (gate family A, the kernel decomposition). Fixture-first verdict: Collect mapped vertical-align only for top/bottom and treated everything else as baseline, so a middle-aligned image sat its bottom margin edge on the baseline and the line grew by the strut's descent beneath it: the kernel #latest button cell read 52 against Chrome's 48, and the #donors logos' centres missed each other by 5.

Fix (CSS 2.1 10.8.1): for a middle-aligned atomic item (inline-block or replaced), Collect substitutes a synthetic baseline of half the item's margin-box height plus half the PARENT's x-height (the measurer's XHeight, fontSize/2 fallback) -- the item centres on baseline - xHeight/2 and grows the line by exactly its extents above and below that point, in both line paths, since both consume the item's baseline. Remainders, recorded: vertical-align on text-bearing inline elements is not modelled, and neither are the text-top/text-bottom/sub/super/length values.

### Verification

- Checks: defaults 3054 / 0 failures (section 210's 3 added). ParityChecks exit 0. The f210 fixture set (table-cell button shape, two-logo centre shape, top-aligned control) is pixel-exact against Chrome post-fix.
- Changed files: engine 936363e (DocumentLayout.cs); browser 063ed17 (pointer; Program.cs section 210 + fetcher).

## An inline element's union spans the margin box (Checks section 211, 2026-12-07)

Step 6 item 3(iii-b) (gate family A, the kernel decomposition). Fixture-first verdict: the union loop in LayoutRun converted an atomic part's placed rect -- its margin box -- down to the border box before taking the element's horizontal extents, so an anchor wrapping a margined image reported the image's border width and started at its border edge: every kernel #donors anchor read 16 narrow and 6 right of Chrome (their logos carry 8px side margins; Chrome's anchor spans the full margin box, 151 for a 135 logo).

Fix: the conversion is removed; the margin box is the extent, for replaced and inline-block children alike. The element's vertical extent remains its own font box, as before.

### Verification

- Checks: defaults 3057 / 0 failures (section 211's 3 added). ParityChecks exit 0. Live confirmation at the tranche boundary: the #donors anchors' width deltas on kernel.org read 0.00 (was -16).
- Changed files: engine e35a79f (DocumentLayout.cs); browser d3b4c24 (pointer; Program.cs section 211 + fetcher; rebased over the concurrent front-info landing 53b1977).

## A table's intrinsic widths come from the table algorithm (Checks section 212, 2026-12-07)

Step 6 item 3(iv) (gate family A, the kernel decomposition). Fixture-first verdict: the kernel #latest table (floated, a colspan=2 label over a link and a button cell) measured 305.9 wide against Chrome's 205 while every cell's own width was exact. The cells were laid out by the table algorithm, but the floated box's shrink-to-fit width came from MaxContentOuter's GENERIC child walk, which reads rows and cells as inline content -- summing rows that should stack, dropping cell padding, and never adding border-spacing. The same walk under-measured a plain floated table by its spacing (74 against 80) and a padded single-cell table by its padding plus spacing (91 against 115), its cell overflowing the box.

Fix: a TableIntrinsicWidths helper collects the grid exactly as LayoutTableChildren collects it, contributes each cell's intrinsics the same way, and reads TableFormatting's own measure (edge spacing included); Max/MinContentOuter use it for tables. A table with no grid keeps the generic walk. Captions are not part of the helper's measure (recorded approximation; the captioned shrink-to-fit shape is not in the target set).

Remainder observed on the verification fixture: a block-level table with a definite width (width: min-content) beside a float does not move to avoid the float in NCT, where Chrome shifts it right of the float; its width is exact. Position only; a float-avoidance question for block-level replaced/BFC-adjacent boxes, not the intrinsic path.

### Verification

- Checks: defaults 3061 / 0 failures (section 212's 4 added). ParityChecks exit 0. The k1a fixture (the real kernel shape) reads 204.9 against Chrome's 205.0 post-fix (was 305.9).
- Changed files: engine 3630cdf (DocumentLayout.cs); browser 8ab60c0 (pointer; Program.cs section 212 + fetcher).

## Clearance absorbs the top margin (Checks section 213, 2026-12-07)

Step 6 item 3(ii) (gate family A, the kernel decomposition). Fixture-first verdict: LayoutBlockChildren applied clearance to the bare cursor and then added the child's collapsed top margin on top, so a cleared box landed at the float's bottom PLUS its margin -- the kernel footer's +32.1 boundary step (a 2em margin over the floated #latest table).

Fix (CSS 2.1 9.5.2): the margin-collapsed position is computed first, and clearance floors it at the float's bottom margin edge -- the margin is absorbed, not added. Controls pinned: clear with no float (the margin applies whole), a float with no clear (the box slides under at its margin), and a margin larger than the float's height (the margin wins outright; no clearance is added).

Remainder, precisely: through a non-BFC ancestor chain the cleared box's margin still escapes upward by the collapse-through chain (the chain helpers cannot see the float context, so they cannot know clearance will bind and inhibit the collapse). The direct shapes -- the kernel's among them -- are exact.

### Verification

- Checks: defaults 3065 / 0 failures (section 213's 4 added). The gate run's local session was interrupted by a runtime restart mid-run; the run itself survived on the rig and its output file records the full 3065 / 0 -- no re-run was needed and none was counted twice. ParityChecks exit 0. The f213b fixture set (BFC-wrapped shapes) is exact against Chrome post-fix.
- Changed files: engine 81311ac (DocumentLayout.cs); browser fd0149f (pointer; Program.cs section 213 + fetcher).

## A floated block-level box after inline content shares its line (Checks section 214, 2026-12-07)

Step 6 item 4 (leads 6a, cppreference). Fixture-first verdict: section 204 routed floated inline-level children into the run they sit in, but a floated block-level child still took the block path at the preceding run's bottom -- one line too low (the cppreference title floats, y 26 against Chrome's 8) -- and box generation's anonymous-run wrapping stranded the float as the run's sibling, outside the run entirely.

Fix, two halves: WrapInlineRuns now wraps a floated block-level box WITH the run it sits in (an out-of-flow positioned box never joins), so the sequence reaches layout whole; and LayoutBlockChildren's run collection accepts a floated candidate of any kind, Collect's kind-agnostic float placement anchoring it to its line's position while the run's lines shorten around it through the shared float context. A float after a block sibling never reaches the run loop and keeps the block path at the cursor. A left float after text shifts the text right of itself, as Chrome does.

### Verification

- Checks: defaults 3069 / 0 failures (section 214's 4 added; the section 184/185/204 float fixtures re-ran clean in the same gate, as the item required). ParityChecks exit 0. The f214 fixture set (right float, left float with text shift, after-block control, cannot-fit control) is exact against Chrome post-fix.
- Changed files: engine d5e428a (BoxGeneration.cs; DocumentLayout.cs); browser 8bbdee5 (pointer; Program.cs section 214 + fetcher).

## Positioned registrations travel with translated items (Checks section 215, 2026-12-07)

Step 6 item 7 (the section 196 adjacent finding). Fixture-first verdict: a flex, grid or table item is laid out at the origin and its fragments are translated into place, but a positioned descendant registered during that origin layout kept its origin-space static position in the shared scope, so ResolvePositioned placed a no-inset abspos descendant at the item's measure-origin -- (0,50)/(0,0)/(0,20)/(0,20) against Chrome's (8,58)/(8,8)/(8,28)/(8,28) in the section 196 shapes. The table-cell descendant leaked the same way ((0,20) against (20,120) on the verification fixture).

Fix: a TranslateScopeRange helper beside the section 196 scope machinery moves an item's registration range by the same delta as its fragments. It is applied in the flex placement loop (element and run entries, across stretch re-layouts via the existing scope-shift bookkeeping), in the grid final loop (template and stacked paths, run entries included), and in table cell placement. A block-flow control was and stays exact.

### Verification

- Checks: attempt 1 died at the known AbortSignal wall-clock flake (Program.cs line 1057, ok=212); attempt 2, defaults 3074 / 0 failures (section 215's 5 added). Both attempts reported. ParityChecks exit 0. The f215 shapes (flex deep, flex direct, block control, grid item, table cell) are exact against Chrome post-fix.
- Changed files: engine da1a228 (DocumentLayout.cs); browser 2cb114f (pointer; Program.cs section 215 + fetcher).

## Block step 6 closed: family A (sections 206-215, 2026-12-07)

The advisor's step 6 is complete: all seven items landed, each fixture-first with its own Checks section and gates per landing (Checks defaults + ParityChecks, explicit worktree paths). Checks moved 3024 / 0 to 3074 / 0 over the block (50 new checks: 9+6+7+5+3+3+4+4+4+5). ParityChecks exit 0 at every landing. Two gate incidents, both recorded in their entries: the section 205 pre-wrap pin correction at section 206's gate (a stale pin, A/B-proven to pre-date the block), and one AbortSignal flake at section 215's first attempt (re-run clean). Two landings were rebased over concurrent front-info commits (5d79d25, 53b1977); one engine push needed a single retry after a transient proxy failure, verified by ls-remote before the browser pointer was relied on.

Tranche boundary: the kevlar anchor holds -- bb-replay against the baseboot capture: pass done, 0 diagnostics, settled at 1315 elements, identical to every prior landing. Refresh-shortcuts from the geometry worktree: the verified Debug snapshot is 20261207-183701-309ab05e (browser 2cb114f / engine da1a228, dirty=false).

Live re-measurement (census instrument settings, the new snapshot; gate figures from the generalisation gate for comparison):

- SQLite: 112 paired / 96 within / median edge 0.38 / 86 height-exact, against the gate's 104 / 47 / 3.97 / 75. The nested-UL signature is gone from the divergence list; what remains is the sponsors line's small dy class and metric-class deltas (the BODY height delta is the standing root-box capture convention, not a layout difference).
- Wikipedia: 1112 / 220 / 4.43 / 970, against 1120 / 202 / 5.24 / 962. The sister-projects construction is exact in its fixture; the page's remaining mass is the recorded font-metric drift and other families (paired count moved with live page variance).
- kernel.org: 265 / 87 / 5.38 / 121, against 265 / 35 / 7.76 / 116. The #latest table, the #donors anchors (width deltas 0.00) and the #contentinfo boundary no longer appear in the divergence list -- items 3(i), 3(iii-b), 3(iv) and 3(ii) closed their shapes on the live page.
- cppreference (Group B preview; not in the gate set, no before figures): 709 / 20 / 26.78 / 462. The section 214 float mechanism is fixture-exact; the live page's dominant remaining deltas are its header-tools cluster and other rich-page mechanisms -- Group B census territory (step 10), not family A residue.

What remains of family A, precisely: (a) the kernel #releases table's column distribution -- many cells at dw -5..-27 under the table's content-sized auto layout; a distribution difference distinct from section 212's intrinsic path (the #latest shape is closed), unreduced; (b) the kernel banner h1 link at dy -9.2, unreduced; (c) clearance through a non-BFC collapse-through ancestor chain (section 213's remainder: the chain helpers cannot see floats); (d) float avoidance for a definite-width block table (section 212's remainder: position only); (e) vertical-align's remaining values and its text-bearing inline form (section 210's remainders); (f) grid auto-track stretching in a definite-width container (section 209's observation); (g) the SQLite sponsors line's dy -4.3 class, unreduced. Side findings recorded for their own families: the pre-wrap intrinsic under-measure (family D's white-space leg, section 206's entry) and the computed-style specified-token echo (a surface difference, section 206's entry). Final heads: browser main 2cb114f; engine main da1a228. Next per the advisor's order: step 7 -- family B, replaced-element sizing and participation.

## Staged tolerance: banded page-level acceptance (policy, 2026-12-07)

User direction, 2026-12-07, recorded as programme policy. Two tolerances, kept distinct:

- FIXTURE tolerance stays 1px, permanently. A reduced case is expected to match exactly; no stage band ever applies to a fixture, and no fixture expectation is ever loosened by a band change.
- PAGE-LEVEL acceptance is banded by stage. The foundation band is 8px on every edge: a paired box counts toward a page's within-band share when all four of its edge differences are within the band. The band tightens as stages firm -- 8 -> 4 -> 2 -- and each tightening is declared in advance for the stage it governs, never applied retroactively to claim a win. Stage claims and gate verdicts state the band in force; a verdict quoted without its band is incomplete.

The foundation band (8px) is in force from the generalisation gate onward. The 1px figures stay in the internal records (this ledger and investigation (h)); the public page prints the banded summary (see the front-info parity summary entry that follows this policy's landing).

Note for the advisor at its next check-in: its "don't relax tolerance" ruling was anti-goalpost-moving; a declared staged band is the opposite -- the bands and their tightening order are fixed in advance, in writing, here. Noted for the record, not re-litigated.

## A replaced flex/grid child stands at its own height (Checks section 216, 2026-12-07)

Step 7 item 1 (family B): the K3-era remainder -- a flex-child img picking up strut descent (43 against Chrome's 39). Fixture-first verdict: ALREADY CLOSED by section 209's re-blockification of replaced leaves, and this section is the pin, not a fix (the section 193 precedent: a checks-only section for a behaviour an earlier section landed). The probe battery through the controlled instrument: a flex raster img at CSS height 39 measures 39 in both engines; the exact arXiv shape (a flex link whose only child is a viewBox-only SVG img at CSS height 39) measures 39 in both; the section 209 control shape measures 35 in both. An img inside a span flex item measures 43 in BOTH engines -- correct line-box behaviour (the item is the span; its line box carries the strut), not a divergence. Live arXiv re-measured on the step-6 snapshot: the header logo link reads height 39 in both engines (the gate-era 43/39 is gone); page totals 351 paired / 282 within / median 0.41.

Found by the same probes, recorded as a remainder outside family B (line construction, section 210-adjacent): an inline-flex or inline-grid atomic as a line's sole content -- NCT's line box is the container's height (40 including a 1px border), Chrome's is the height plus the strut's descent (44), because Chrome counts the strut descent below a baseline-aligned atomic whose baseline is its bottom margin edge. Four shapes diverge identically (40 against 44); the inline-block and bare-inline-img controls agree (44 in both), so the gap is specific to flex/grid atomics' line participation.

### Verification

- Checks: defaults 3078 / 0 failures (section 216's 4 added). ParityChecks exit 0. No product code changed.
- Changed files: browser e4061ac (Program.cs section 216 + fetcher).

## Picture selection has one authority (Checks section 217, 2026-12-07)

Step 7 item 4 (family B): the section 179 recorded divergence, given its exact shape. Fixture-first verdict (five picture shapes through the controlled instrument): the cascade's section 179 mirror (the media condition and srcset presence) and the host's file selection (which additionally weighs the source's type and its srcset's candidate validity) are two selectors of one fact, and they disagree exactly when a source fails the host's type or validity tests: an unsupported-type source (image/x-future-format) or a no-valid-candidate source (srcset "bad.png 0w") still lent its width/height attributes to the box in the cascade, so the img measured 88x31 for an image that never loads, where Chrome reads the fallback's 25x25 or the next source's 60x20. The section 179 control shape (a media-matching source) read 88x31 in both engines throughout.

Fix: selection is the engine's, once. New ImageSelection in the engine carries the full rule -- SelectSource returns the winning source (media against the caller's context, a supported type, a srcset yielding a valid candidate) and SelectImageUrl returns the URL that loads; the host's selection logic moved whole (its srcset parser and candidate choice with it). The cascade's picture hints follow SelectSource; the host fetches through SelectImageUrl and its own ImageSourceSelection is deleted. Section 58's host-behaviour checks stay green on the moved code.

### Verification

- Checks: defaults 3084 / 0 failures (section 217's 6 added: the four divergent shapes at Chrome's values, the control, and the fetch assertions -- the passed-over sources are never requested). ParityChecks exit 0.
- Changed files: engine a58a172 (ImageSelection.cs new; Cascade.cs); browser 08f38b6 (pointer; BrowserPageView.cs; ImageSourceSelection.cs deleted; Program.cs section 217 + fetcher).

## Ratio-only default sizing (Checks section 218, 2026-12-07)

Step 7 item 3 (family B): the K1 remainder. Fixture-first verdict: a bare viewBox-only SVG img (no width/height attributes, no CSS size) measured 300x135 in NCT against Chrome's 1279.98x575.89 at this viewport (399.97x179.95 in a 400px container; the same divergence inside an inline wrapper). The host's rasterizer fits a viewBox-only SVG within the default object size (300x150) preserving ratio to paint it, and that fitted size was reported as the image's natural size -- but the intrinsic contract could not express "a ratio and no size", so layout took the fit for a fact. The governed controls (dimension attributes, a CSS width, the definite-height transfer of section 176, a one-absolute-dimension SVG) agreed in both engines throughout.

Fix: the contract expresses ratio-only end to end. SvgImageRasterizer.IsRatioOnly reads the SVG root (a viewBox, and neither an absolute width nor height -- one absolute dimension plus the ratio is a real natural size and stays one); the view records it per node at accept and answers the engine's new IImageInfoProvider.IsRatioOnly (a default-interface method, false for natural sizes); box generation carries ReplacedRatioOnly on the box; and in the replaced-width rule a ratio-only element with no definite height to transfer from takes the containing block's width -- the same fill the inline-SVG viewport rule already applied -- with the height derived through the ratio by the existing transfer. The raster itself is unchanged (still fitted within 300x150 for paint). Recorded approximation: the intrinsic (max/min-content) measure still contributes the fitted size for a ratio-only img -- a shrink-to-fit context has no containing width to fill at measure time.

Also in this landing, a test correction with its own evidence: section 65's pin ("a viewBox-only SVG fits 300x150") asserted the BOX at the fitted size -- the pre-218 contract this section supersedes. The raster still fits 300x150 (the decode-side fact section 65 exists to pin); the pin now asserts the box under the new rule (784x784 at its 800px layout: the containing width, the height through the square ratio), and its header comment says which is which.

### Verification

- Checks: attempt 1 died at the known AbortSignal wall-clock flake (ok=212); attempt 2, defaults 3091 / 0 failures (section 218's 7 added). Both attempts reported. ParityChecks exit 0.
- Changed files: engine 7b13d59 (BoxGeneration.cs; DocumentLayout.cs); browser 63f2870 (pointer; BrowserPageView.cs; PageContext.cs; SvgImageRasterizer.cs; Program.cs section 218 + fetcher + the section 65 pin).

## A table cell measures by content; its width property belongs to the table algorithm (Checks section 219, 2026-12-07)

Step 7 item 2 (family B): the Hacker News logo-link cell, bisected at the generalisation gate. Fixture-first verdict: three defects compounded, and a fourth surfaced at this section's own gates. (1) The intrinsic cores read a cell's width property as the cell's intrinsic width -- LayoutBoxCore has always nulled it at layout -- so a specified-width cell measured ITSELF at the property plus padding whatever it held. (2) The specified width reached the distribution in content space while every other width there is track (border-box) space. (3) The under-full distribution grew every column pro-rata to desired, specified columns included, so the phantom measure absorbed a share of the table's excess: the HN shape measured 47.63 against Chrome's 24, the anchor filling the inflated cell at 43.63 against 20. (4) At the gates, section 215's table shape regressed (its 30px first column in an auto-width table collapsed to the content's 9px): a shrink-to-fit table's target comes from the cells' max-content contributions, which the specified width must also raise -- the fold below.

Fix, stated as the contract: a cell measures by its content in every context; the width property is consumed only by the table algorithm. The cores exclude the property for TableCell boxes; CellSpecifiedOuterWidth states the specified width in track space (the resolved width plus padding and border under content-box sizing) and both intrinsic consumers fold it into the cell's max-content contribution (at least the specified width); and in TableFormatting a specified column holds at its desired width in the distribution -- under-full, the excess belongs to the un-sized columns; over-full, a px-specified column still holds and the un-sized columns absorb the whole deficit toward their min-content (fixture-pinned against Chrome at the gates: a 100px column beside an over-long text column stands at 104, a 500px one at 504). Percentage columns keep their existing hold. Two fixture corrections at the gates, both evidence-led: the section's own fixture first expected 24 where both engines read 25 -- the UA default 1px cell padding, which the fixture now zeroes in its own sheet (with it zeroed, Chrome reads the pinned 24/104/64 exactly); and the width-over-content case was itself the over-full shape, which is what produced the Chrome probes behind the over-full hold.

### Verification

- Checks: defaults 3097 / 0 failures (section 219's 6 added), first clean attempt of the final code; the three gate iterations that bisected defects (4) and the fixture corrections are recorded in the verdict above. ParityChecks exit 0.
- Changed files: engine 46a685b (DocumentLayout.cs; TableFormatting.cs); browser c846ca1 (pointer; Program.cs section 219 + fetcher), rebased over the concurrent front-info commit 8c2bfd3 and push-verified.

## Object-fit and object-position in the replaced paint (Checks section 220, 2026-12-07)

Step 7 item 5 (family B): the leads item 5b (DebConf). Fixture-first verdict (from the leads investigation, re-confirmed at this section's fixture): the img BOX is exact and the PAINT stretches -- FragmentPainter drew every replaced image into its content box unconditionally (its own doc comment said object-fit: fill), so a contain banner letterboxed in Chrome stretched full-bleed in NCT (content spanning x 8..602 against Chrome's 33..577 in a box both engines agreed on).

Fix: the replaced paint computes the concrete object size per CSS Images and places it per object-position, clipped to the content box: fill stretches (the default, unchanged); contain scales the whole image inside (letterboxed); cover scales to fill and crops the overflow; none paints at natural size; scale-down is none when the natural size fits, else contain. object-position supports keywords, percentages (which align the same relative point of object and box) and lengths, including the keyword-plus-offset forms. One helper (PaintReplacedImage) serves both the img path and the image-button control path (the fragment's style threaded through PaintControl). Pixel-pinned at the paint level in the section 65 manner: a 100x100 source, red left half / blue right half with a white dot at (25,25), lands its dot in a different place under each fit -- stretched to (50,25) under fill in a 200x100 box, letterboxed at (75,25) under contain and none, cropped to (50,0) under cover -- on a dark page so unpainted box area is distinguishable from the dot.

### Verification

- Checks: attempt 1 died at the known AbortSignal wall-clock flake (ok=212); attempt 2, defaults 3104 / 0 failures (section 220's 7 added). Both attempts reported. ParityChecks exit 0.
- Changed files: browser e61226d (FragmentPainter.cs; Program.cs section 220 + fetcher). No engine change.

## Block step 7 closed: family B (sections 216-220, 2026-12-07)

The advisor's step 7 is complete: family B worked as one contract -- natural dimensions, natural ratio, preferred author sizing, and formatting-context participation of replaced elements -- across block, flex, grid, table and inline contexts. Five items, each fixture-first with its own Checks section and gates per landing (Checks defaults + ParityChecks, explicit worktree paths). Checks moved 3074 / 0 to 3104 / 0 over the block (30 new checks: 4+6+7+6+7). ParityChecks exit 0 at every landing. Gate incidents, all recorded in their entries: the AbortSignal wall-clock flake took the first attempt at sections 218 and 220 (both re-run clean); section 219 took three gate iterations, each bisecting a real interaction (the section 215 shrink-to-fit fold, the fixture's UA-padding expectation, the over-full hold) rather than a flake; section 219's browser commit was rebased over a concurrent front-info commit (8c2bfd3). One push retry was needed at section 216 (SSH argument quoting in the landing wrapper, before anything was staged).

Item 6 (the consistency sweep): no second implementation of the replaced contract exists to consolidate. In the engine, Max/MinContentOuter live only in DocumentLayout, no file outside DocumentLayout and BoxGeneration reads the replaced fields, and the only other default-size sites are BoxGeneration's own 300x150 generation fallbacks for elements with no image data. In the host, exactly one intrinsic-size writer (AcceptImage into ImageSizes, from the decoded image), one reader (GetIntrinsicSize), and one SVG natural-size computation (the rasterizer's) exist. The web (JS) side of the engine carries no Browser layer at all. The consolidation points were exactly items 3 and 4 (the ratio-only expression, the single selection authority) and item 2's measure alignment.

Tranche boundary: the kevlar anchor holds -- bb-replay against the baseboot capture: pass done, 0 diagnostics, settled at 1315 elements, identical to every prior landing. Refresh-shortcuts from the geometry worktree: the verified Debug snapshot is 20261207-194344-591f89c9 (browser e61226d / engine 46a685b, dirty=false).

Live re-measurement (census instrument settings, the new snapshot):

- Hacker News: the logo cell is exact -- the header cell reads 24.00x20.00 in both engines, its anchor's img 20.00x20.00 in both (gate-era cell 47.63, anchor 43.63). Page totals: 732 paired / 527 within / median edge 0.40 / 696 height-exact (the gate measured 744 paired; the difference is live page variance).
- Wikipedia (control): 1112 / 222 / 4.43 / 970, against step 6's close 1112 / 220 / 4.43 / 970 -- held.
- SQLite (control): 112 / 96 / 0.38 / 86 -- identical to step 6's close.
- arXiv: 351 / 282 / 0.41 / 321 height-exact; the header logo link at 39 in both engines (item 1).

What remains of family B, precisely: (a) the ratio-only intrinsic contribution (section 218's recorded approximation: a shrink-to-fit context measures a ratio-only img at its fitted size, there being no containing width at measure time); (b) object-fit on an inline <svg> element itself (SvgPainter paints the viewport into the content box; the element's object-fit is not applied) and object-position's remaining forms (three-value and calc forms do not resolve); (c) the inline-flex/inline-grid atomic line-participation residual found by section 216's probes (Chrome adds the strut descent below a baseline-aligned flex/grid atomic as a line's sole content: 44 against NCT's 40) -- a line-construction item, recorded with family A's section 210 adjacencies, not a replaced-sizing one. Sharpening evidence for family A remainder (a), found by item 2's probes: with NO specified width anywhere, Chrome distributes a table's excess in proportion to max-content (a 24px-max cell read 51.78 = 24 x 1280/593.2), where NCT's plain branch distributes in proportion to (max - min) and the cell stays 24 -- the unsized-column distribution is its own question, distinct from section 219's specified-column rules. Final heads before this records commit: browser main e61226d; engine main 46a685b. Next per the advisor's order: step 8 -- SVG linear gradients.

## SVG gradients in SvgPainter (Checks section 221, 2026-12-07)

Step 8 (the section 192 / K6 remainder): gradient fills painted nothing -- ResolvePaintValue returned null for any fill or stroke that was not a plain colour, so the one gradient-filled path of the SQLite banner's ten was the whole remaining pixel difference in its crop, and the leads investigation (lead 4) confirmed minimal gradient rects painting nothing as <img> and inline alike.

The contract was measured against Chrome 158 before product code (a probe corpus of 28 inline fixtures and 6 SVG image documents, 97 sampled pixels; probe pages, manifests and samples preserved in the tranche scratch):

- The ramp parameter is evaluated in GRADIENT space: the shader's points live in gradient space and its local matrix carries the whole gradient-to-user map. A diagonal (0,0)->(1,1) black-to-white ramp on a 200x60 box reads grey 136 at the top-right (unit-space t 0.53), not the 230 a user-space projection gives; the bottom-left reads 121 (unit 0.47, not user 0.10).
- gradientTransform composes INSIDE the bounding-box map (gradient space first, then the box map): translate(100,0) on a 200-wide box moves the unit axis wholly off the box (pure start colour at x 50, 150 and 199); rotate(90) reads t 0.25 / 0.75 down a 200x60 box's height.
- userSpaceOnUse percentages resolve against the nearest viewBox viewport's size in user units; a nested <svg> without a viewBox keeps the OUTER viewport basis (t 0.125 / 0.375 read, not 0.25 / 0.75).
- The object bounding box is the path's TIGHT bounds: a cubic arch reads t 0.19 at the discriminator point, where the control-point box would read 0.36.
- Stop offsets clamp to [0,1] then go monotone (an out-of-order 0.2 after 0.8 piles into a hard edge at 0.8; duplicate offsets make a hard transition). stop-color and stop-opacity agree across presentation attribute, style attribute and style rule; translucent stops blend as unpremultiplied interpolation over the page (centre sample (159,65,162) matches the unpremultiplied computation).
- spreadMethod maps directly (pad clamps, reflect mirrors, repeat wraps). href and xlink:href both inherit stops and attributes (an own attribute beats the inherited one; two-hop chains compose). A zero-length axis paints the last stop's colour solid; one stop paints solid; zero stops paint nothing; a missing reference paints its fallback colour, or nothing without one. CSS-carried fill:url() (style attribute and style rule) resolves identically.
- Radial gradients are covered by the same machinery and are IN: centre/mid/edge samples match the unit-space circle model on a non-square box (an ellipse on the page), and an offset focal point matches the two-point conical model exactly (centre sample grey 168 against a computed 170; above-centre 75 against 73) -- so radial paints through the two-point conical shader, degenerating to the plain radial when the focal point is the centre with radius 0.

Implementation (SvgPainter.cs only; no engine change): Draw builds its paints through MakePaint -- a plain colour, a gradient shader for url(#id), or the fallback colour after the url(), else nothing. Templates resolve through the href chain (first specifier wins per attribute; stops come from the first chain element that has stop children; the walk is cycle-guarded). A ViewportSize basis is threaded through the paint walk: an <svg> with a viewBox establishes it, a viewBox-less nested svg leaves it unchanged, and a viewBox-less ROOT takes it from its nearest svg ancestor (AncestorViewportSize). That last rule exists because the page painter paints a nested svg both as a subtree member and as its own root (CollectSvgRoots registers every svg element): the two paints disagreed on the basis (110 against Chrome's 220) until the root call inherited the ancestor's. The gradient builders take the object bounding box from SKPath.ComputeTightBounds -- SKPath.Bounds is the control-point box, which the a21 fixture caught.

### Verification

- Checks: section 221 adds 37 checks (30 inline, 7 in SVG image documents), expectations sampled from Chrome 158 with tolerance bands. Gate attempts: a and c died at the known AbortSignal wall-clock flake (ok=212 both); attempt b reached section 221 and failed fixture a20 for real (the nested-svg basis above; fixed by AncestorViewportSize); attempt d failed fixture a21 for real (control bounds; fixed by ComputeTightBounds); attempt e, defaults 3141 / 0 failures. All attempts reported. ParityChecks exit 0.
- Changed files: browser 0362cf0 (SvgPainter.cs; Program.cs section 221 + two fetchers). No engine change.
- The live case, in section 192's manner. The fixture banner at 200x101: NCT distinct colours 95 -> 172 (Chrome 505), #0f80cc share 17.6% -> 7.3% (Chrome 6.2%), white 68.2% (Chrome 69.4%), #003b57 11.0% (Chrome 8.4%). The live https://sqlite.org/ page crop moves the same way: 172 distinct, #0f80cc 7.3%, white 68.5%, #003b57 10.8% against Chrome's 508 / 6.2% / 69.8% / 8.3%. Sampled down the ramp at x=30 the two engines track within about 10 per channel unadjusted; after warping NCT's crop onto Chrome's content band the profile matches within 0-3 per channel, several samples byte-identical -- the residual is the section 192-era rasterizer model (the SVG image is rasterized at its intrinsic 392x177 and stretched into the img box, where Chrome renders the vector at the used size with the viewBox letterboxed: a ~5px content-band offset plus resampling antialiasing), not the gradient mechanism. The banner's own shape at 1:1 (Checks fixture i2: the same unit userSpaceOnUse axis folded by the same matrix gradientTransform, stops carried in style attributes) reads (142,211,243) / (49,150,215) / (15,128,204) in NCT against Chrome's (142,211,243) / (49,150,214) / (15,128,204).
- Tranche boundary: the kevlar anchor holds -- bb-replay against the baseboot capture: pass done, 0 diagnostics, settled at 1315 elements, identical to the step 7 boundary. Refresh-shortcuts from the geometry worktree: the verified Debug snapshot is 20261207-203012-fd6a961e (browser 0362cf0 / engine 46a685b, dirty=false).

## Block step 8 closed: SVG gradients (section 221, 2026-12-07)

With step 8 the advisor's planned correction sequence (K1-K7, the DS item, the bounded correctness block, calc, families D, A and B, gradients) is complete. Per the advisor's recorded distinction this completes the planned sequence, NOT the stage's acceptance criterion: the stage remains open pending step 9, the final Group A acceptance measurement (Archives.gov measured unadapted like the rest) at the foundation band in force (8px on every edge), and then step 10, the Group B census.

What remains of the SVG paint boundary, precisely: patterns, markers, filters, masks and clip paths still paint nothing -- SvgPainter's documented not-in-v1 boundary, unchanged; dash arrays and SVG text likewise remain unbuilt. Inside gradients: radial r% in userSpaceOnUse resolves against the normalized diagonal per the spec but was not probe-measured; gradient attribute values carried as presentation attributes on shapes other than through computed styles were not separately probed (stop-color/stop-opacity through all three style sources were). object-fit on an inline <svg> element itself (family B remainder (b)) is unchanged. The rasterizer-model difference recorded in the verification above is a property of SVG-as-img rasterization, not a gradient remainder. Final heads before this records commit: browser main 0362cf0; engine main 46a685b. Next: step 9 -- the final Group A acceptance measurement.

## Block step 9 closed: Group A acceptance measurement at the foundation band (2026-12-07)

Step 9 (measurement only -- no product change, no new Checks section): the full current Group A measured with the controlled instrument at the gate run's settings (snapshot 20261207-203012-fd6a961e, browser 0362cf0 / engine 46a685b, dirty=false, vs Chrome for Testing 158.0.8127.88, UA pinned, 1280x800, settle stable, tolerance 1px, layout category), three runs per site, per-metric medians. Gates on the measured tree: Checks defaults 3141 / 0 failures, ParityChecks exit 0. Kevlar: bb-replay pass done, 0 diagnostics, settled at 1315 elements -- identical. The band in force is the foundation band (8px on every edge, staged-tolerance policy). Full record: investigation (h) step-9 addendum; raw outputs in C:\dev\sf9 on the rig.

Per-site verdicts (paired / within 1px / within-band share / median edge / height-exact; gate -> step 9): Hacker News 744/523/98.0%/0.43/707 -> 726/524/99.7%/0.40/690 -- AT BAND (the paired delta is story rotation; the out-of-band set is the 2-box search form pair, the control-metrics class). SQLite 104/47/52.9%/3.97/75 -> 112/101/99.1%/0.38/86 -- AT BAND (one out-of-band box: BODY dh -132, follow-up S9-6). arXiv 351/271/91.7%/0.43/320 -> 351/282/95.2%/0.41/321 -- AT BAND on geometry mechanisms; its out-of-band mass is the recorded script-state header item from investigation (i). Wikipedia 1120/202/60.2%/5.24/962 -> 1112/222/70.4%/4.43/970 -- NOT at band (W9-1 dropdown intrinsic width, W9-2 mp-upper reflow, W9-3 footer lists). kernel.org 265/35/52.8%/7.76/116 -> 265/87/61.1%/5.38/121 -- NOT at band; the whole residual is family A remainder (a), the #releases unsized-column distribution, measured as 103 of 103 out-of-band boxes. Gutenberg 334/11/4.5%/218.65/166 -> 334/96/40.4%/16.14/169 -- NOT at band (G9-1 the 67px column distribution, G9-2 the search form). archives.gov, measured unadapted: 246/13/5.3%/29.14/85 -- NOT at band (A9-1 the boxless logo anchor, A9-2 floated-region displacement). slashdot.org, measured unadapted: 775/119/18.7%/36.95/505 -- NOT at band (S9-1 inter-article spacing, S9-2 byline float offset, S9-3 sidebar list participation, S9-4 hidden-label pairing, S9-5 form controls).

Aggregate: 3921 paired, 2407 within band (61.4%); the original gate six 2900 paired, 2249 within band (77.6%). No regressions: every site's within-1px count and median edge improved or held against the gate, and paired-count deltas are live-content rotation corroborated by the step 6/7 closes.

STAGE VERDICT: at the foundation band in force (8px), three of eight Group A sites are at band; Group A in aggregate does not yet meet the foundation band. The planned correction sequence (closed at step 8) generalised across the gate six's constructions; the two unadapted sites show it did not generalise to theirs. The stage remains open on the named follow-ups (A9-1..2, G9-1..2, W9-1..3, S9-1..6, and family A remainder (a) as kernel's whole residual) -- recorded in the investigation (h) step-9 addendum -- and proceeds to step 10, the Group B census. The front-info measurements record (front-info/measurements.json) gains this run as its newest entry (id group-a-acceptance-2026-12-07) in the parity tranche's format. Final heads before this records commit: browser main bcfa2f3; engine main 46a685b.

## Front-info parity summary: the measurement of record published (2026-12-07)

User direction, 2026-12-07, landed with the staged-tolerance policy above (browser 8c2bfd3): the public comparisons page gains a Layout comparison block, and the programme gains the durable measurements record it is assembled from. No sample of the block was recoverable from the records; the block was built to the direction's specification.

The record. front-info/measurements.json (in the repo): a band in force (foundation, 8px) and a list of controlled-measurement runs; the page prints the latest. Each run carries its provenance (date, both revisions, reference browser, viewport, band) and one entry per corpus site -- measured (paired boxes, within-band count and share, median edge difference) or not-measured. The first entry is the generalisation gate run (browser a03a132 / engine 4cb78d6, snapshot 20261207-091847-94e051cb). Its within-8px shares were computed from the gate's stored raw outputs (C:\dev\sf-gate; per-element layout deltas, no re-measurement): the derivation reproduces the gate's recorded paired / within-1px / median figures for all six sites before any band number was taken. Wikipedia 1120 paired, 674 within band (60.2%), median 5.24; Hacker News 744, 729 (98.0%), 0.43; kernel.org 265, 140 (52.8%), 7.76; arXiv 351, 322 (91.7%), 0.43; Gutenberg 334, 15 (4.5%), 218.65; SQLite 104, 55 (52.9%), 3.97. The stored deltas are rounded to two decimals (the six 1px-boundary flag disagreements are that rounding); boxes whose stored largest edge difference is exactly 8.00 are counted within the band, the band including its edge. National Archives, Slashdot and all rich/application sites stand as not-yet-measured entries in that run. (Both have since been measured by the step 9 acceptance run, the record's second entry.)

The page. publish.ps1 (workshop; backup publish.ps1.bak-20261207-parity) assembles the block from the record at the template head: a heading stating the band in force, a conditions paragraph (run date, revisions, reference browser, viewport, the independent-load caveat with equivalent-state handling, the band definition, and the geometry-only disclaimer), and one row per site in corpus order. No 1px figure appears in the block. The record is validated at assemble (version, band agreement between record and run, exactly one entry per corpus site, counts in range, each stored share consistent with its counts) and the printed figures are pinned against it at validate; a malformed record aborts the publish (verified against a tampered share before the first run). Cadence: the block changes only when a new controlled measurement is appended to the record; the 4-hourly capture rounds re-assemble it unchanged.

Publish and live verification. Three full captures were taken (13:38, 14:11, 14:42 CST); each completed, and each publish-from-capture aborted at assemble on the pipeline's own guard -- browser main moved during the run, under the step 7, step 8 and step 9 landings in turn -- exactly as designed. The third capture (run-20261207-144248, taken by snapshot 0362cf0 / 46a685b) was then published from its completed run directory: at that moment the snapshot pointer still named its capturing build, and front-info at the new head (dd34270) differed from the capture head only in the record itself (step 9's appended run). Exit 0 at 15:13 CST: 27 rows, 27 load lines, validate OK, upload and live verify green, stamp written. Because step 9's Group A acceptance measurement (e9c4378) had landed as the record's latest run, the live block prints the acceptance figures, not the gate's: Wikipedia 1,112 compared, 70.4% within 8px, median 4.43; Hacker News 726, 99.7%, 0.40; kernel.org 265, 61.1%, 5.38; arXiv 351, 95.2%, 0.41; Gutenberg 334, 40.4%, 16.14; National Archives 246, 5.3%, 29.14; SQLite 112, 99.1%, 0.38; Slashdot 775, 18.7%, 36.95; the other 19 sites read Not yet measured. Independently verified on the live page: the block and its conditions text and band, the acceptance figures against the record, the 27 load lines undisturbed, the capture provenance (rev 0362cf0 / 46a685b), and a shot serving Cache-Control: public, max-age=300, must-revalidate. The 4-hourly cadence inherits the block; it will next change when a new controlled measurement is appended to the record.


## Block step 9 follow-ups: the generalisation blockers (sections 222-229, 2026-12-07)

The step 9 acceptance named its follow-ups; this tranche worked them in the recorded order, fixture-first, one Checks section per landing, gates per landing (defaults + ParityChecks, explicit worktree paths). Eight sections landed (222-229; the number 230 was assigned during the work and withdrawn -- see S9-3 below). Final Checks count 3180 / 0.

- Section 222 (A9-1, archives.gov #logo): the mechanism was not the addendum's replaced-content question. The anchor is a block box with height:0 and padding-top:13.1124% under a global border-box rule; Chrome's anchor stands 62.02 tall because under border-box sizing the border box GROWS to the padding+border sum when they exceed the specified size -- NCT took the specified size as final and the box (and its zero-height ancestors' dump boxes) vanished. DocumentLayout's width and height selection now floors the border box at the padding+border sum, and the min/max-height clamp re-derives from the floored content height (Chrome: min-height:10 and max-height:30 both stand 40 under padding-top:40). Engine c71b4ef, browser dd34270.
- Section 223 (family A remainder (a), kernel.org #releases): the plain table distribution interpolated by (max-min) in every regime; beyond the max-content sum Chrome scales the columns in proportion to max-content (the section 219 probe arithmetic: 24 x 1280/593.2 = 51.78). TableFormatting's plain branch now scales by max-content past the max sum; between the sums the (max-min) interpolation stands, and section 219's specified-column fixtures re-ran green in the same gate. Engine cb1a7bb, browser e8e9096.
- Section 224 (A9-2, archives.gov homepage row): not a float question -- the row is a CSS table (display:table, cells at 37/37/26%). A percentage column's desired width is its percentage of the table floored at min-content; NCT let max-content raise it, the desired sum busted the budget, and all three columns fell into the over-full shrink (352.9/352.9/574.3 against Chrome's 473.6/473.6/332.8). Percentage columns now hold at their desired width while un-sized columns can absorb a deficit, and when they cannot, the percentage columns are satisfied in document order from what remains (Chrome: two 60% columns stand 600 and 400, not 500 and 500). Engine d6b22ca, browser fb3950d (rebased over the front-info footer landing 80d6fbe after a non-fast-forward rejection).
- Section 225 (S9-1, slashdot article tails): the -10.1 steps were the articles' own heights, not spacing between them. A floated article (grid_24 floats) whose last child is a zero-height footer carrying a clearfix ::after: NCT's self-collapse test looked only at the box itself, so the footer collapsed through itself and its bottom margin merged into the preceding 20px chain; Chrome keeps the margins apart because the ::after is a real in-flow child (a line box, a specified height). ContentCollapsesThrough now walks the in-flow content -- a block child must itself collapse through on both sides (a specified height of exactly zero does not by itself separate margins: the empty ::after still collapses), and no text, replaced box, control, forced break or atomic inline may appear. Live verification at the boundary: the article dh -10.1 values are gone (all -0.1..+0.4) and the dy steps with them. Engine 1b185fe, browser 9c72ad0.
- Sections 226-227 (W9-1 and W9-3, Wikipedia): a single-line column flex container's line now takes the container's resolved content width (the mirror of the row direction's definite-height rule), so a shrink-to-fit item (a Codex radio's inline-flex label) stretches to the full row width; the same landing teaches the placement loop the item's align-self (a flex-start label beside stretching siblings keeps its natural width -- without it, the wider line stretched it too). And a run of consecutive floated children contributes its SUM to a box's max-content width, not its widest member: the floated #footer-icons list of floated items measured 114 against Chrome's 224 and its items wrapped inside it. Engine 9dfc2a9, browser 552cf15.
- Section 228 (G9-1 and G9-2, Gutenberg): two flex defects. (1) ResolveMain started every item at its min-clamped size, so two flex:1 (basis 0) info boxes with different min-contents split 1152 as 586.79/535.21 instead of 561/561 -- the automatic minimum now travels separately (FlexItem.AutoMinMain) and floors targets and final sizes without inflating the base; specified minima still clamp the hypothetical (section 207's line breaking unchanged). (2) Every element child of a flex container is now an item in its own right: inline-level children were gathered into one anonymous run item measured by inline size alone, so the search form's input (width:100%) kept its control-metrics width, never shrank against its button, and the button wrapped; bare text still gathers into anonymous items. Engine 901365b, browser 42d3d94. Gate note: the first s228pre run died at the known AbortSignal wall-clock flake (ok=212, "a: timeout signal is not aborted synchronously"); the sanctioned re-run was green, both attempts on record.
- Section 229 (S9-2, slashdot byline): an inline-level absolutely positioned box after an inline run now takes its static position at the run's last line end (the line's top edge, computed from the run start plus preceding line heights), where the block loop registered every positioned child at the block cursor -- the next line's start, a full line low and a line-start left (fixture: Chrome (189.38, 5), NCT was (20, 27.4)). When the box would not fit on the line, the block-cursor position stands. Engine 429b4b2, browser 4228d89.

Boundary. Kevlar anchor holds: bb-replay rebuilt against this tree, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261207-224414-814c84c3 (browser 4228d89 / engine 429b4b2, dirty=false). Re-measurement of all eight acceptance sites at the step 9 settings (median of 3; raw outputs in C:\dev\sf9f\m1..m3 on the rig): Hacker News 726/524/724 (99.7%) / 0.40 / 690 -- AT BAND, unchanged. kernel.org 265/225/264 (99.6%) / 0.43 / 121 -- AT BAND (step 9: 61.1%). archives.gov 247/244/245 (99.2%) / 0.40 / 87 -- AT BAND (step 9: 5.3%). arXiv 351/290/342 (97.4%) / 0.40 / 321 -- improved (step 9: 95.2%); its residual remains the recorded script-state header item. Gutenberg 334/127/287 (85.9%) / 5.23 / 173 -- large improvement (step 9: 40.4% / 16.14), not yet at band: the residual is a long tail of small offsets (the header dropdown wrap, the category-grid basis, sponsor-band items), no single named mechanism left. Wikipedia 1112/222/799 (71.9%) / 4.22 / 971 -- small improvement (step 9: 70.4%); the residual mass is W9-2, still open (below). SQLite 112/101/104 (92.9%) / 0.38 / 86 -- the median slipped from step 9's 99.1% on capture noise, not geometry: the out-of-band set is the BODY box (S9-6, unchanged at dh -128..-132) plus the sponsor image boxes, whose heights swing by run (dh -33..+36 across the three runs as the images load or not); within-1px and median edge held exactly. Slashdot 781/104/119 (15.2%) / 27.60 / 498 -- the median edge improved (36.95 -> 27.60) and the S9-1/S9-2 geometry is verified fixed on the live page (article heights exact, the dy steps gone, one constant -27.5 offset remaining from the sponsored article's interior); the share is not comparable across days because the story list rotated (paired 775 -> 781, 54-60 Chrome-only boxes per run), and the remaining mass is S9-3 and S9-4, still open (below).

Aggregate: 3928 paired, 2884 within band (73.4%; step 9: 61.4%); the gate six 2900 paired, 2520 within band (86.9%; step 9: 77.6%). REVISED STAGE VERDICT at the foundation band (8px): five of eight sites at or near the band (Hacker News, kernel.org and archives.gov at band; arXiv at band on geometry with its script-state residual; SQLite's residual non-geometry noise plus the one BODY box) -- Group A still does not meet the foundation band in aggregate: Wikipedia (71.9%), Gutenberg (85.9%) and Slashdot (15.2%) remain below it. The stage stays open on the precisely recorded remainders below; the step 10 Group B census is the next planned step and is untouched by this tranche.

What remains open, precisely. W9-2 (Wikipedia): the #mwLg language panel -- each outer item's header band is a three-cell row whose middle cell wraps in NCT (113-99 wide against Chrome's 168-154, dh +26 per item, #mwLg dh +72 overall) and the inner language list's items drift in column-like runs (dx -10..-27) with one item's box at dw +454; the construction (table vs flex vs columns) was not reduced to a fixture in this tranche, and #mwKA's table-cell paragraph reflow (one link at dx -368/dy +28.6, one at dw -143/dh -26) and #mp-itn's single displaced link (dx +261.2) ride with it. S9-3 (slashdot #mostdiscussed): reduced to its trigger but not fixed -- an inline element containing a BLOCK-LEVEL child (the .cmntcnt span holding the display:block .slant badge): fixture bisection shows the parent span widening to the full line (252 against 28) and the following link dropping a line, with float and positioning each irrelevant (abspos+float with inline display is clean; block display with either, or neither, triggers it) -- the block-in-inline path, not the float branch (a section-230 attempt on the float reading was built, gated, and withdrawn when the bisection isolated display:block as the trigger; the number stays unused). S9-4 (slashdot hidden labels): two mechanisms, neither fixed -- (a) negative text-indent image replacement (the #logo_nf span at Chrome x -999976, the nav heading span at -9986): text-indent is not implemented anywhere in the engine, positive or negative (fixture: the span keeps its natural position in NCT at -999999px and at -50px alike); (b) the seven 1x1 visually-hidden spans inside nav anchors: NCT places all at the containing block's corner (-1,19), Chrome at their in-flow positions inside the links -- the static position of positioned boxes nested inside inline elements, which section 229 does not reach (it covers block-level children). S9-5: the search-input height class (Slashdot dh -17, HN dy +9) is the standing control-metrics calibration item, recorded as such at step 9 and unchanged here -- no blind fix attempted. S9-6 (SQLite BODY dh -128..-132): not reduced -- on the step 9 capture NCT's body height equals the in-flow content bottom (603) plus margins (622) while Chrome's equals the floated sidebar's margin-box bottom (741.3 + 1ex = 750.1); synthetic replicas of the shape (floated sibling taller than the in-flow tail, with and without margins, float first or after a header block) agree in both engines, so some further property of the real page is the trigger and it was not isolated. The sponsored-article residual on Slashdot (the constant -27.5 dy after the third article) is the ntv article's interior (its disclaimer line metrics and the byline's flow participation in that variant), not the S9-1/S9-2 mechanisms, both verified fixed on the same page. Final heads: browser main 4228d89; engine main 429b4b2. The front-info record gains this run as group-a-followups-2026-12-07.
## Block step 9 residue: the four open items (sections 230-234, 2026-12-07)

The follow-ups block closed with four open items (W9-2, S9-3, S9-4, S9-6) and one standing item (S9-5, control metrics). This tranche worked the four, fixture-first, one Checks section per landing, gates per landing (defaults + ParityChecks, explicit worktree paths). Five sections landed (230-234; S9-4 took two). Final gates: defaults 3202 / 0 failures, ParityChecks exit 0.

- Section 230 (W9-2, Wikipedia #mwLg language panel): the mechanism was white-space:nowrap not reaching line construction or min-content measurement, in two coupled parts. The count cell (.wikipedia-languages-count, nowrap) wrapped in NCT because no fragment carried a no-break flag for nowrap text and InlineMinWidth measured its min-content as its longest word; Chrome freezes the count at its nowrap automatic minimum (167.66) and the two width:100% bars split the rest (345.47 each). Fragments emitted under effective nowrap now carry NoBreakBefore (word pieces, merged segments, atomic items, element edges, the gap item, the <br> item itself -- a forced break still wins in every grouping path), and min-content of nowrap/pre text is its max-content, threaded through the flex automatic-minimum and grid column-measure sites. Live: #mwLg dh +72 -> 0.0. Two riders were characterized but not isolated, and stand as residue: the #mp-itn single link (Chrome wraps the last link to line 3, NCT keeps it on line 2; text measurement is identical in both engines and every isolated replica -- float+margin line shortening, the trailing-period backtracking case, the li/ul path, flex and grid ancestors -- agrees with Chrome, so the live trigger, a roughly 3px band where NCT's available width reads larger, was not isolated); and the .hlist language lists (the inner div/ul are display:inline; NCT's second line holds all 12 remaining items where Chrome wraps after 10 -- NCT's effective line width for that run reads ~991 against the outer li's 954; replicas agree with Chrome apart from a ~2.1px centering offset, NCT including a trailing separator in the centering width where Chrome trims it). A side observation, recorded not chased: a flex/grid item's height in Chrome extends to contain an overflowing floated descendant; NCT's item height is its in-flow content only (family: BFC float containment).
- Section 231 (S9-3, Slashdot #mostdiscussed, dw +224): the trigger was two coupled defects. (a) BoxGeneration promoted an inline element to a block container when ANY child was block-level; an out-of-flow child (position absolute/fixed, or floated) no longer promotes -- CSS 2.1 9.2.1.1 splits an inline box only around an in-flow block-level box. (b) DocumentLayout's Collect had no positioned handling inside inline content: an abspos/fixed element nested in a run now emits a zero-size marker fragment, and after line layout registers at the marker's placed position in the run's scope; a position:relative/sticky inline element scopes its positioned descendants against its union box. Live: #mostdiscussed dw +224 -> 0.0 (the ul reads 252 in both engines; the .cmntcnt span reads 28 with the badge inside it). Bounded remainder: an IN-FLOW block child of an inline element still takes the promotion path (the block-container approximation stacks the span as its own block); true 9.2.1.1 splitting (pieces joining the surrounding lines, the element's union including the block child's box as Chrome reports) is not built -- fixture s93k stands as its evidence.
- Section 232 (S9-4a, text-indent): the property was unimplemented anywhere in the engine; it is now implemented end to end. text-indent joins the cascade's inherited set; the used value resolves as a length or a percentage of the containing width and indents the first formatted line in both line builders (the scaffold path and the float-aware LineBuilder), with the text-align shift pass centring/right-aligning the first line within the indented segment; a block container spends it on its first run only (a solid block child consumes the position; the flex-item, grid-item and table-cell run sites resolve their own). Fixture-exact in all three forms: +50px (first line only), 25% of a 400px container (100), and the negative image-replacement form (-999999px: the span reads x -999999 in both engines -- the Slashdot #logo_nf shape). Remainders: the hanging and each-line keywords are not supported; RTL indent (from the right edge) is not implemented; percentage resolution uses the block's own content width as the basis (the containing block's width whenever the block fills its container, the common case).
- Section 234 (S9-4b completion, static position inside atomic inlines): section 232's fixture pinned the text-bearing anchor shape and it held; the live Slashdot sr-only spans still read the containing block's corner (-1,19). Bisection isolated the difference: the spans sit inside anchors inside INLINE-BLOCK list items (and the same applied to floats inside runs) -- Collect lays such an item out at a local (0, 0) and translates its fragments into place, but positioned descendants registered during the local layout kept their local static positions in the shared scope. The registrations now ride the item's placement translation (the section 215 mechanism, extended to both branches). Live: all seven sr-only spans sit at their in-flow points; the fixture shapes (icon-first, alone, after text) read exactly, one remainder -- a static position after a trailing collapsible space keeps the space's advance (+4.79, inside the foundation band; Chrome trims it).
- Section 233 (S9-6, SQLite BODY dh -128..-132): the trigger was on the real page all along, at its very end: a trailing <br clear="both">. The floated sidebar is a direct child of body; Chrome's body height equals the sidebar's margin-box bottom because the final break's line clears both floats, and NCT implemented clearance for block boxes (section 213) but not for a clearing line break -- and did not map the br clear attribute at all. br[clear] is now a presentational hint for the clear property (all -> both), and in LayoutRun the line following a clearing break is pushed below the floats it clears; a trailing clearing break extends the run (and so its container) to the floats' margin-box bottom without adding a line's height. Fixture-exact in both shapes (content after the break: the span's line top at the floats' margin-box bottom, 320/510 across two margin variants; trailing: container height 320 = the floats' bottom). Live: BODY dh -128..-132 -> +0.11 in all three boundary runs. This also answers the follow-ups dip question: SQLite's within-band share dipped 99.1 -> 92.9 at the follow-ups measurement on the strength of this box plus sponsor-image height swings; with the box fixed the share reads 93.8, the remaining out-of-band set being the sponsor boxes whose heights swing by run as images load or not (within-1px counts 96-106 across runs at a stable within-band 105) -- the dip was this mechanism plus capture state, in that order. Remainders: lines after a cleared line are broken at their natural (float-narrowed) widths and then shifted, not re-broken at the cleared position (the common shapes -- break last, short tail -- are exact); positioned registrations after a clearing break keep their unshifted line tops. A companion finding was characterized and NOT fixed: in quirks mode, a collapse-through margin chain reaching the root whose value derives from UA-sheet margins (p/h1/ul) does not position body in Chrome (body sits at its own margin, the chain discarded), while author-margin chains position body normally and UA margins collapse normally mid-document; NCT applies the standard chain in both modes. An absorption fix keyed on the root was built, gated, and withdrawn -- it broke the author-chain case (Checks 106a: a first-child link with margin-top:300px must move) and a synthetic-root ParityChecks fixture; the proper fix needs margin-origin tracking in the cascade. SQLite is a standards-mode document, so the quirk does not bear on S9-6; it stands as a characterized open item (the leading-chain class on quirks pages, Slashdot's mode among them).

Boundary. Kevlar anchor holds: bb-replay rebuilt against this tree, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-022339-0cb94fe2 (browser 801137d / engine f13dc74, dirty=false). Re-measurement of the four affected sites (median of 3, gate settings; raw outputs in C:\dev\sf9r\runs on the rig) is appended to the front-info record as group-a-residue-2026-12-07: Hacker News (control) 729 paired, 727 within band (99.7%), median edge 0.40 -- identical to the acceptance and follow-ups runs; SQLite 112 paired, 105 within band (93.8%), median 0.38, BODY dh +0.11; Slashdot 789 paired, 130 within band (16.5%), median edge 20.10 (follow-ups: 15.2% / 27.60); Wikipedia 1083 paired, 605 within band (55.9%), median 5.24.

REVISED PER-SITE VERDICTS at the foundation band (8px): Hacker News at band, unchanged (control). SQLite: S9-6 closed; the site reads 93.8% with the residual in the sponsor-image capture-state class, not a layout mechanism. Slashdot: S9-3 and S9-4 closed in their specific boxes (#mostdiscussed dw 0.0; the seven labels at their in-flow points); the site's remaining mass is S9-5 (standing control metrics), the sponsored-article interior dy class recorded at the follow-ups, and the #fhft footer nav (dx -623, one box, not yet reduced). Wikipedia: W9-2 closed in its specific box (#mwLg dh 0.0); the aggregate share (55.9% against the follow-ups' 71.9%) is NOT a residue regression -- the out-of-band mass concentrates below y=2000 as a vertical displacement in the day's rotated main-page content (the paired set itself changed, 1112 -> 1083), while the page's top 2000px reads at the follow-ups level and every residue mechanism verifies exact on the live page. The stage remains open on exactly: S9-5 (standing), the W9-2 riders (mp-itn link, hlist distribution, the 2.1px centering offset), the section 231 in-flow block-in-inline split remainder, and the quirks-mode UA-margin root chain characterized at section 233. Final heads: browser main 801137d; engine main f13dc74.
## Leads backlog block A: the paint layer (sections 235-239, 2026-12-07)

Investigation (i) closed with a paint-layer backlog: background-image painted nothing anywhere in the corpus, visibility/opacity subtrees were computed but painted, single-side borders and outline never painted, and mask-image was not applied. This tranche worked the four in corpus-share order, fixture-first at the paint level (pixel sampling, the sections 192/220/221 pin style), one Checks section per landing, gates per landing (defaults + ParityChecks, explicit worktree paths). A fifth section (239) completes item 1's live evidence. Final Checks count 3252 / 0.

- Section 235 (background-image): the drop was in three places at once. The cascade's background shorthand expansion offered only background-color and background-image, dropping repeat/position/size/origin/clip; the painter handed the image to the gradient path, which read the first layer and only linear gradients, so url() layers were dropped there; and resource collection enumerated only img and image-input elements, so background images were never fetched at all. The engine gains a full per-layer background shorthand expansion (all eight longhands always offered, preserving the shorthand's reset semantics, on both the direct and var()-resolution cascade paths) and the background/mask/outline longhands join the supported-property list. The browser gains background and mask image collection (synthetic per-node keys), and a background painter: layers painted back to front over the colour, url layers drawn with their concrete tile size (auto/cover/contain/lengths/percentages), position (percentages against area minus tile) within the origin box, tiled per background-repeat (including space and round), clipped to the clip box; the colour honours the bottom layer's clip; gradient layers keep painting through a per-layer entry, and the default gradient geometry moves from the border box to the origin (padding) box, which is spec-correct and identical when the border width is zero. Fixture: a generated tile fetched through the view pins fetch plus no-repeat/repeat/repeat-x/repeat-y, cover, contain, percentage size, keyword and 50% positions, layer order both ways, clip and origin at content-box, space, round, and a shorthand-carried gradient control. Engine 78cd2c4, browser c8984f5; gates 3220 / 0.

- Section 236 (visibility and opacity): the painter never consulted either property. Visibility now culls the fragment in the painter loop when the effective computed value is hidden or collapse, with one correction the first gate run exposed: text fragments carry their text node's id, and text nodes have no computed style, so visibility resolves through the document ancestry to the nearest element carrying a value -- a visibility:visible descendant of a hidden ancestor still paints, pinned by fixture. Opacity joins the effect plan as the element's outermost own op with group semantics (the element renders with its mask, clip and filters, then blends once), pushed as a save-layer with an alpha paint in the SvgPainter idiom; the fixture pins group against per-element blending at an overlap. Hit testing is unaffected, as it should be. Browser 2c85c37; gates 3229 / 0.

- Section 237 (borders and outline): the painter stroked one rectangle in the single border-color when a single border width was set, so a lone side, a per-side colour override, and every outline painted nothing. Borders now resolve per side (longhands, else the shorthand's edges; keyword widths thin/medium/thick at 1/3/5; colour defaulting to currentColor) and paint as mitered trapezoid bands inside the border box -- solid, double (two third-bands) and groove/ridge (two tone bands) sharing one band geometry -- with dashed and dotted as centerline strokes, inset/outset single-tone per side, and the fieldset legend gap cut from the top side. Outline paints from its longhands or shorthand: a solid ring at the offset, double as two rings, dashed/dotted stroked. The first gate run failed its first check on the fixture's own samples (content-box sizing puts the borders outside the 100x40 content box, so the bottom band sits at y 40..42, not inside it); the product code was correct and the samples were corrected, recorded here as a fixture artefact. Browser 59943d7; gates 3242 / 0.

- Section 238 (url() mask-image): the mask parser accepted linear gradients only, so a url() mask left the element unmasked (the Commons solid block). The effect plan gains an image mask form, read from mask-image or -webkit-mask-image: the mask plane is pre-rendered at push time in local box coordinates -- the natural size is only known once the image is in hand, so tiling (concrete size, position, repeat) resolves there through the section 235 machinery -- and applied at pop with a destination-in composite over the device box; luminance mode converts through a colour matrix (alpha becomes luminance times alpha). A mask image that has not arrived leaves an empty mask: the element stays hidden until its mask lands. Collection fetches the mask's first-layer url under the node's mask key. Recorded boundaries: hit testing still resolves gradient masks only, so an image-masked element hit-tests as unmasked; the mask shorthand's url() form is not read; the plane renders at 1x user units and may soften under device scaling. Browser 48a6dbf; gates 3248 / 0.

- Section 239 (stylesheet-relative url() resolution; completes item 1): the live weather.gov evidence split item 1 in two. The body rule in /css/weatherstyle.css -- background:#C5E5F5 url(images/bg.png) repeat-y center -- is exactly the section 235 fixture shape, and the fixture passed while the live margins stayed flat: the debug log showed the image failing to decode as images/bg.png resolved against the DOCUMENT base (https://www.weather.gov/images/bg.png, 404) instead of the stylesheet's (https://www.weather.gov/css/images/bg.png, 200). The cascade keeps no per-declaration sheet provenance, so collection cannot recover the declaring sheet; the parser now absolutizes url() targets against the sheet's base URI at parse time, in the one funnel every sheet-parsed declaration passes through (an imported sheet's rules against the imported sheet, a style element's against the document). Inline style attributes do not pass through that funnel, so their urls keep resolving against the document at use, as before; same-document references (url(#id)) and non-hierarchical targets are left alone. This also matches Chrome's computed-style behaviour, which reports absolute urls. The fixture pins all three bases by fetch log and pixels: sheet-relative, style-element document-relative, inline absolute-path. Engine 156c23c, browser e4d2a67; gates 3252 / 0.

Boundary. Kevlar anchor holds on the final tree: bb-replay rebuilt, pass done, 0 diagnostics, settled at 1315 elements -- identical (it also held at the section 238 boundary). Refresh-shortcuts from the worktree: verified snapshot 20261208-034336-95b9c258 (browser e4d2a67 / engine 156c23c, dirty=false). Live pixel evidence (before: snapshot 20261208-022339, the pre-block build; after: the final snapshot; captures and samplers in C:\dev\paintA on the rig). cppreference: the header fade strip now descends exactly as Chrome -- NCT reads (253,253,253), (249,249,249), (246,246,246), (243,243,243), white down the strip against Chrome's (253,252,253), (249,249,250), (246,246,246), (243,243,243), white, within one unit per channel everywhere; before, NCT was pure white at every height. nps.gov: the hero band's distinct colours go 58 -> 4195 in NCT (Chrome 5249) and the sample points read as photograph colours; exact pixels differ from Chrome's because the hero photograph rotates per load -- the fetch, cover sizing and paint are proven, pixel equality is not claimable on a rotating hero. weather.gov: the body strip now paints from the stylesheet-resolved image (section 239) -- the margin points read (201,231,246) and (202,232,245) with the tile's white centre at mid-viewport, exactly Chrome's readings, and the run's image diagnostics are empty. (The first post-239 capture batch raced the shortcut refresh and ran the previous snapshot, so its flat margins measured the old build; the verification was re-run on the verified snapshot above.) The same re-run cleared nps.gov's remaining stylesheet-relative failures (its ../images/ banner and pattern urls now resolve against their sheets). Wikimedia Commons: the hamburger zone's dark count goes 27 -> 106 (Chrome 90) -- the masked glyph paints; the dropdown zone's dark count is unchanged at 2308 against Chrome's 1861 although some 14% of its sampled pixels changed (the header's other backgrounds now paint). The dropdown residual is NOT a paint miss: section 236 proves suppression when the computed style carries the hiding value, so the live menu's hiding rule is not reaching the computed style -- investigation (i)'s item (c), the Codex stylesheet-application gap on the JS-built menu's delivery path, whose exact failing rule was never isolated. It stands with block B, stated here so the unchanged count is not misread as this block failing.

What remains of the paint layer, precisely. Radial-gradient CSS backgrounds still paint nothing (the background gradient path is linear-only; SVG radial gradients exist in SvgPainter but the CSS path does not consume them). background-attachment:fixed is parsed but painted as scroll. background-clip:text is not resolved (the colour clip falls back to the border box). Border radius is not applied to the per-side borders (nor was it to the old stroke); rounded-corner border geometry is unbuilt. Dashed and dotted border patterns use the house 3:2 pattern and round-cap dots, not measured against Chrome's exact dash proportions; groove/ridge tone fractions (0.55 darken, 0.45 lighten) are the house model -- only the band ordering is fixture-pinned. Image masks: hit testing resolves gradient masks only; the mask shorthand's url() form is unread; the mask plane renders at 1x user units. General overflow paint clipping is still unbuilt: a height:0, overflow:hidden box's painted overflow is not clipped -- the leads' w1 symptom is covered by the visibility fix, but the clipping mechanism itself is not. Final heads: browser main e4d2a67; engine main 156c23c.
## Leads backlog block B: UA sheet, value layer, and the cascade gap (sections 240-245, 2026-12-07)

Investigation (i) left five items standing after block A: bare links painting black with no underline (no UA `a` rule anywhere), list markers absent as a capability (no list-item display, no list-style-type, no marker generation or paint), range-syntax media queries never evaluated (the MDN fold), logical properties unresolved (the Apple hero), and the Codex stylesheet-application gap on Wikimedia Commons. This tranche worked the five in that order, fixture-first, one Checks section per item (242 was never used), gates per landing (defaults + ParityChecks, explicit worktree paths). Final Checks count 3309 / 0 failures, ParityChecks exit 0.

- Section 240 (UA link defaults): two defects. The UA sheet (Cascade.CreateUserAgent) had no anchor rule at all, so a bare link inherited the body colour (0,0,0) and no decoration; and `:-webkit-any-link` could never match, because the selector parser bucketed a pseudo-class whose name starts with '-' as a pseudo-element and returned never-match. The parser now aliases -webkit-any-link to the any-link test. The UA sheet gains Chrome's rules: `a:-webkit-any-link { color: rgb(0, 0, 238); text-decoration: underline }` and `a:-webkit-any-link:active { color: rgb(255, 0, 0) }`, plus the u/ins underline and s/strike/del line-through rules the sheet also lacked. `:visited` deliberately stays never-match: NCT keeps no history, so Chrome-with-empty-history is the behaviour matched (investigation (i) lead 2b's own finding); the visited colour is a browser-chrome concern, not a page-style one. The fixture also needed the machinery the rule exercises: the text-decoration shorthand is now expanded (line/style/color/thickness longhands, all reset by the shorthand, an invalid token voiding it) on the direct, var()-pending and wide-keyword cascade paths, and the painter draws decorations -- it consulted text-decoration nowhere before. A text fragment's decoration resolves through its ancestry to the first element whose computed text-decoration-line is present and not "none" (an element's own none adds nothing but does not erase an ancestor's line), stopping at float, abspos and inline-block boundaries; the colour is the carrier's text-decoration-color, else its color, else the text colour; the thickness is the carrier's text-decoration-thickness else the font's underline metrics. Remainder: non-solid styles (double, dotted, dashed, wavy) paint as solid; text-decoration-skip-ink and underline-offset are not modelled. A standing trait the fixture writing exposed, recorded not fixed: getComputedStyle returns declared values verbatim (no canonicalization), so a rule written rgb(200,0,0) reads back without Chrome's spacing.

- Section 241 (list markers): the block's one new capability, built in four parts. (a) UA defaults: li is display:list-item (its own rule; the block-tag loop no longer claims it), ul is disc, ol is decimal, a ul with one list ancestor is circle and with two is square (the four 3-compound combinations), menu/dir are block with disc. (b) Values: the list-style shorthand expands like the other shorthands (a lone none sets the type); the ol/ul `type` attribute is a presentational hint (1/a/A/i/I, disc/circle/square). The fixture caught a real bug on the way: list-style-position and list-style-image were missing from the cascade's inherited set (only the type was there), so position:inside set on a list never reached its items; both are inherited now. (c) Generation: BoxGeneration assigns markers at the end of Generate -- flex and grid items (blockified) and list-style-type:none get none; ordered counters run per DOM-parent sibling group from the nearest list ancestor (ol@start, default 1; reversed without start counts down from the group size), and li@value reseeds the counter for itself and its followers (the first implementation's start-plus-index formula failed exactly this and the fixture caught it: value=9 followed by a plain item must read 10). Formats: decimal, decimal-leading-zero, lower/upper-alpha (bijective base-26), lower/upper-roman to 3999, out-of-range falling back to decimal, string types used as the marker text; the counter suffix is ".". Group scoping is the recorded approximation for items scattered through wrapper elements. list-style-image url() is not painted; the type marker stands in. (d) Layout and paint, with the geometry MEASURED from Chrome for Testing rather than taken from the spec text: a disc's ink is about 0.3em across, its left edge at the item's BORDER-box left minus 0.6em minus 6.5px (proven the border edge, not the content edge, by bordered probes), its centre on the first line's baseline minus 0.3em; an outside counter's box is the counter text's advance plus one space, its right edge at the border edge, text left-aligned in it; inside position puts the marker at the content edge and shifts the first line by the marker box (glyph box 0.9em + 6.5px). RTL mirrors to the right edge. The painter draws the three glyphs as shapes in the item's colour; markers are hit-test transparent. The fixture pins the disc at x 23.9 w 4.8 for a 16px font with content-left 40, and the li box itself unmoved at x 40 -- the marker lives outside the item's box, as Chrome's does.

 A follow-up in the same block, found by the boundary captures: the layout dump (and the layout comparison's NCT side) unions an element's fragments into its reported rect, so the marker fragment initially widened every reported li rect by the marker's extent (x 40 -> 23.9 on the control page); Chrome's getBoundingClientRect, the comparison's other side, excludes the marker. Marker fragments are now skipped in that union (browser 8668eff); the item's own box never moved, as the fixture pins.

- Section 243 (range-syntax media queries): a parenthesized media term containing a comparison operator has no colon, so ParseMediaCondition returned null for the whole condition and the @media block was dropped at every width (the MDN fold); matchMedia shared the same parse path and the same failure. The condition record gains a range list (feature, operator, value), concatenated by `and`; the parser accepts the Media Queries 4 forms -- feature-first ((width > 400px)), value-first ((400px < width), operator flipped), and chained ((400px <= width <= 1200px), two range terms) -- and a bare (width) reads as a boolean term. Evaluation covers width and height (strict operators plain, >= and <= with a small slack, = within 0.01, boolean as value > 0; unknown features fail the query). Both consumers (@media at cascade time, matchMedia in the bindings) ride the one path. The fixture pins the MDN fold shape at both widths (500px at 1280, 200px at 800) with matchMedia agreeing at each.

- Section 244 (logical properties): nothing translated the logical sets, so inset-inline-start:50% left the Apple hero at its static position (left:50% worked). Two halves. The shorthands expand: margin/padding/inset -inline/-block to their -start/-end longhands, border-inline/block to the six longhands of both sides, and the side shorthands (border-inline-start etc.) through the existing border-side expansion under the logical side name -- on all three cascade paths, like the other shorthands. Then a translation pass in ResolveStyle, after the wide-keyword pass, maps each logical longhand onto its physical property under horizontal-tb: inline-start is left in ltr and right in rtl (direction read from the element's own winning or inherited value), block-start is top; the map covers margins, paddings, the border side and axis properties (an axis property lands on both physical sides), insets, inline/block-size with their min/max forms, and the four logical corner radii. The physical and logical winners compete by cascade position: the logical entry carries its own winner's key, or -- for shorthand products -- the key of the shorthand it expanded from, found by stripping trailing name components; a physical winner whose key is at least the logical key stands. The fixture pins the Apple shape (inset-inline-start:50% + inset-block-start:10px puts the box at x 640, y 10 at 1280), the rtl variant (x 540), margin-inline-start, the two-value margin-inline (start first in both directions), border-inline-start onto border-left-width, inline/block-size, padding-inline-start's content inset, and the equal-strength ordering both ways (left then logical: the logical wins, x 640; logical then left: left wins, x 10). Scope: vertical writing modes are not translated (the logical entries remain in the computed style under their own names); recorded as out of scope for this block.

- Section 245 (the Codex stylesheet-application gap): the investigation ran in three steps, and the answer is not the one the lead supposed. (1) The failing content: the appearance menu's radio rules live in the codex-styles ResourceLoader module (170,818 bytes fetched and read): `.cdx-radio__input` is an absolutely positioned, opacity:0 input of calc(var(--font-size-medium, 1rem) + 4px); the icon states hang off `:enabled` sibling selectors, which NCT's selector engine supports; the sheet has no @layer, and its one @media and one @supports sit far from these rules. (2) The delivery path, read from MediaWiki's startup source: the loader buffers module CSS (addEmbeddedCSS) and flushes it on requestAnimationFrame as ONE plain <style> element inserted before the ResourceLoaderDynamicStyles meta marker; modules with styles are not "ready" until the flush callbacks fire. Chrome's DOM for the page shows exactly that (11 style elements, the Codex CSS as text in plain style elements). NCT's dynamic-stylesheet machinery exists end to end (mutation collection, bridge reconcile, sheet insertion with cascade position). (3) The fixture, which reproduces the loader's shape exactly -- a sheet buffered in script and flushed from a requestAnimationFrame callback -- PASSES: the flushed sheet applies after the frame pulse (a control inserted directly applies at once), and the real .cdx-radio__input rule delivered the same way gives the input its 20px width. The cascade and collection machinery is not the gap. The live probe then located the stall: on the real page, driven with frames and tasks pumped, skins.vector.clientPreferences reaches the loader's "ready" state, the CSS flush DOES occur (9 style elements in the DOM, one carrying cdx-radio rules), but the appearance menu's radio inputs are never built (0 in the DOM), because skins.vector.js -- the module that wires the menu -- sits in the loader's "error" state while all five of its dependencies read "ready" and no resourceloader.exception is tracked: its own script body fails under NCT's JavaScript host in a way the loader records only as the bare error state, and @wikimedia/codex and codex-styles are never advanced past "registered" because the errored module never requests them. So the gap is not stylesheet application, not the cascade, and not adoptedStyleSheets (no evidence points there; shadow-DOM styling was not built): it is a script-execution failure in one module, upstream of both menu construction and style delivery. Naming the exact throwing statement needs the module's execution instrumented -- the loader does not surface the exception object through its public state -- and that step belongs to the JavaScript-host programme, recorded here as this item's precise remainder. The headless app captures agree with the probe's shape: even a 120-second settle concludes with no loader-inserted style element and no menu, because the capture's settle lifecycle ends before the loader's later module rounds complete.

Boundary. Kevlar anchor holds: bb-replay rebuilt against this tree, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-053719-4196a66b (browser 8668eff / engine 74f3878, dirty=false). Live before/after evidence (before: snapshot 20261208-034336-95b9c258, the pre-block build; after: the final snapshot; captures in C:\dev\blkb on the rig): arXiv: pixels in the UA link blue (0,0,238) go 0 -> 527 in the sampled capture -- the bare links paint Chrome's colour, with the underline the decoration paint now draws. Lists, on a controlled page through the app itself (ul, ol start=3, an inside list): marker-zone ink goes 0 -> 69 dark pixels, and after the section 241 follow-up the reported li rects are bit-identical to the pre-block build (x 40, width 760) -- markers paint, item boxes do not move. On the live pages the li sets are unchanged in count (Wikipedia 213 matched, Slashdot 66); the boxes that moved there (Wikipedia 27 of 213, max 16.1px; Slashdot 4 of 66, max 14.3px) moved under the logical-property and range-query corrections in those pages' sheets, not under the marker mechanism, which the fixture and the control page pin as box-neutral. MDN: the range-gated rules were dropped at EVERY width before, and the captures show it -- at 800px, 55 of 306 matched elements move more than 40px from a collapsed stack (boxes at x 0, full width) to the structured layout; at 1280, 281 of 592 move, the (width > 1044px) side of the fold landing as well; the fixture pins the fold widths exactly (500px at 1280, 200px at 800). Apple: the first hero image shifts +640px (x -290 -> 350) -- the inset-inline-start:50% resolving against the 1280 viewport; the second section's images shift +317. Commons: unchanged, as section 245's disposition predicts -- the after capture's DOM still contains no cdx-radio content; the menu is unbuilt because skins.vector.js sits in the loader's error state, not because a sheet fails to apply.

What remains, precisely. Item 5's remainder as recorded in its bullet (the skins.vector.js throwing statement, owned by the JavaScript-host programme). Text-decoration: non-solid styles paint as solid; skip-ink and underline-offset unmodelled. Lists: list-style-image url() unpainted (the type marker stands in); ordered counters are scoped to DOM-parent sibling groups, an approximation when items are scattered through wrappers. Logical properties: vertical writing modes untranslated. getComputedStyle returns declared values verbatim rather than canonicalized (a standing trait, fixture-visible). Final heads: browser main 8668eff (the block code at 8f5f9cc, the section 241 follow-up at 8668eff); engine main 74f3878.

## Block step 10: Group B (rich) census (2026-12-08)

Measurement and classification only; no product change. All
sixteen rich sites under the controlled instrument (snapshot
20261208-053719-4196a66b, browser 8668eff / engine 74f3878;
median of 3; foundation band 8 px). Fourteen measured: 6423
paired, 763 within band (11.9%), 1041 only-in-Chrome, 1531
only-in-NCT. rust-lang.org is the best rich site (176 paired,
71.6% within band); weather.gov 40.1%, Commons 29.8%. Two
failure states, recorded not engineered around: WHATWG's NCT
capture does not complete (two bounded attempts, peak 9.4 GB
private, no dumps -- the lead-7 item with fresh numbers), and
Tom's Hardware's capture fails deterministically in ~7 s with
the script-stage exception "Index was outside the bounds of
the array" (3 of 3 runs; the commissioned diagnosis now has a
seconds-fast reproduction). The out-of-band mass clusters as
R1 multi-column rows stacking to one column (nps/nasa/loc/
usa.gov/MDN, ~1300+ boxes), R2 collapsed or hidden content
laid out in flow (Commons' language list, Apple's nav
flyouts, the USWDS banner on two .gov sites, python's #nojs,
~1500 boxes plus page-wide steps), R3 script-state DOM
divergence (mozilla.org pairs at only 20 boxes -- the two
engines build different structures of the page; loc.gov's
carousel clones and modal only-in-Chrome; Commons'
#mf-content-links), R4 family-D text/line construction
(cppreference's main table row accumulation -- which REFUTES
the step-6 preview's "header-tools cluster" attribution;
weather/rust/python), R5 a 1265 px layout basis on MDN and
nasa.gov only (dw +15 on every full-width box), R6 flex rows
distributing by content (debian/gov.uk/python), R7 SVG
internals present in Chrome's dump only (instrument class),
R8 control metrics (four live shapes added to S9-5's item),
R9 table column distribution (Commons tagline), R10 gov.uk's
visually-hidden skip link (+40 step). The R-order is the fix
order for the next correction block. Full census:
investigations (j); the run is appended to
front-info/measurements.json as group-b-census-2026-12-08.
Gates on the measured tree: Checks defaults 3309 / 0
(attempt 1 the known AbortSignal flake at ok=212, attempt 2
green; both on record), ParityChecks exit 0, kevlar 1315 / 0.

## Tom's Hardware targeted loading diagnosis (investigation (k), 2026-12-08)

The diagnosis commissioned at the corpus admission (the 2026-12-07 entry: two failed captures, 15,354ms and 6,655ms, and this commission) is complete; the full account is investigation (k). The deterministic ~7s exit-1 failure ("Index was outside the bounds of the array.", no outputs written) was a LAYOUT crash, not a script failure: the stack, surfaced by new debug-log instrumentation, is IndexOutOfRangeException at DocumentLayout.LayoutGridChildren, thrown at RunScriptsAsync's PRE-SCRIPT layout checkpoint -- no script ever ran, and the harness's own unprotected Relayout threw the same exception fatally. Mechanism: the grid column count is max(template count, areas count) but the track widths are sized from the template alone; the Tom's masthead is spec-valid -- six grid-template-areas columns (set via an inline custom property) over two explicit grid-template-columns tracks, the extra columns implicit. NCT changed, not the page: engine 2a7dcb3 (section 187, areas implemented instead of stacked, 2026-12-07 00:50) introduced the hazard after the December 4 sentinel (52.5s, 938 paired) had passed the page; the row axis already padded its template, the column axis never did. The seven commissioned items, in brief: (1) the served HTML is byte-identical under NCT's and Chrome's user agents (200, 1,789,924 bytes, one SHA-256); (2) timings separated in (k) -- NCT fetch 222ms / parse 270ms / styles 719ms / scripts stage 7686ms against Chrome responseEnd 191ms / DOMContentLoaded end 868ms / load end 6393ms; (3) post-fix, the first script failure is the LocaleSelector module on window.reliableDOMContentLoaded (item 4's mechanism); no classic script throws before it; (4) reliableDOMContentLoaded is defined by inline classic script 35 (a Promise resolving on DOMContentLoaded; Chrome trap evidence: set at readyState "loading", 216ms) and consumed at module top level by the LocaleSelector (document position 18) and RegionRedirectBanner (position 23) modules -- NCT executes modules when their element is reached in document order, BEFORE classic script 35 runs, where HTML deferral evaluates them after parsing completes; this ordering divergence, a stated model simplification in the code's own comment, is the mechanism of the sentinel's two module failures, and re-scheduling module evaluation after the classic pass is recorded as its own tranche with a ready reduction in (k); (5) the selector exceptions are top-level selector LISTS, which BrowserSelector.Parse rejects: the diagnostics' two are '[x-data],[x-init]' (module 25, the comma at offset 8) and 'a.kiosq-allow-user, a.kiosq-allow-granted' (script 87), with four more thrown-and-caught in dynamic scripts, all named in (k) via the new [selector] log line; the one non-list rejection is the page's own malformed champagne selector, which Chrome rejects too; (6) both external stylesheets are fetched exactly 2x -- the post-script recollection re-fetches and re-parses linked sheets (23 sheets / 5682 rules, then 28 / 5940) -- while modules and dynamic scripts fetch once each; the consent bundles are fetched from literal /undefined/ URLs and 404; (7) with JavaScript disabled the principal editorial content renders in BOTH browsers (Chrome: section headings and 544 links; NCT with the engine absent: 3229 elements, 2669 text fragments, content height 11,037px) -- it is server-rendered. With JS enabled in NCT after the fix, the capture completes (exit 0, ~9s) but the laid-out page is the consent framework's full-viewport iframe alone (6 elements, content height 16); why the CMP bundle base resolves to "undefined" under NCT is recorded as the next Tom's investigation's opening question, mechanism unproven.

Landed. Engine 07c2663: LayoutGridChildren pads the column template with implicit auto tracks to the area-derived column count (five lines, mirroring the row padding). Browser be29676: Checks section 246 (the masthead shape, Chrome-measured boxes; fixture-first proof: the pre-fix full run passed all 3309 baseline checks and then died at section 246 with the same exception) plus the engine pointer. Browser 570773f: the diagnostic surfacing this diagnosis needed -- the two script-stage catch sites log the full exception, and the four script-facing selector parse sites log the rejected selector text; no behaviour change. Gates on the landed state: Checks 3315 / 0, ParityChecks exit 0, kevlar anchor 1315 / 0. Refresh-shortcuts from the worktree: verified snapshot 20261208-065615-5fd12d38 (browser 570773f / engine 07c2663, dirty=false); the snapshot exe's own Tom's capture reproduces the post-fix state exactly. Recorded remainders, in (k)'s order: module-deferral re-scheduling; top-level selector lists in the script-facing parse; the post-script stylesheet refetch; the consent-wall /undefined/ base; auto-track free-space stretch in grid sizing (Chrome-measured, deliberately outside section 246's exact-fit containers). Unadvised throughout (no advisor consultation; no blocker rose to that bar). Final heads: browser main 570773f; engine main 07c2663.

## Diagnosis remainders: selector lists, stylesheet refetch, grid auto-track stretch (sections 247-249, 2026-12-08)

Investigation (k) closed with five recorded remainders in its own order; this tranche worked items 2, 3 and 5 (the brief's order: selector lists, stylesheet refetch, grid stretch), fixture-first, one Checks section per landing, gates per landing (defaults + ParityChecks, explicit worktree paths). Item 1 (module-deferral re-scheduling) is the next tranche; item 4 (the consent-wall /undefined/ base) is untouched. Final Checks count 3342 / 0 failures, ParityChecks exit 0.

- Section 247 (top-level selector lists): BrowserSelector.Parse rejected a comma-separated list at the top level, which is what the Tom's diagnostics' two selector exceptions and the four thrown-and-caught dynamic-script lists were. Semantics measured against Chrome 158 first (probe pages on the rig): a list matches if ANY member matches; querySelectorAll returns the union in document order regardless of member order, duplicates removed; querySelector returns the first in document order across the whole list; a comma inside a quoted attribute value is not a separator; ANY invalid member invalidates the whole list (SyntaxError), as do a trailing comma and an empty selector; matches and closest accept lists. The engine gains BrowserSelector.ParseList (splitting on the existing top-level splitter, which also learned to skip escaped characters) and BrowserSelectorList (Matches is any-member; QueryAll is one descendant walk, so document order and dedup hold by construction); DomBindings' one parse entry now returns the list, so querySelector, querySelectorAll, matches, closest and the querySelector trace replay all take lists. The cascade is untouched -- CssStylesheetParser splits rule preludes itself and parses each member with Parse, and the Source-keyed matched-set memo is unaffected. The section 145 pin that recorded the missing list support is amended to the new behaviour (the section 128 precedent). One correction to investigation (k): its item 5 states the page's malformed champagne selector ('script[src="https://champagne.futurecdn.net/champagne.js]') is rejected by Chrome too. Measured false on Chrome 158: the unterminated string and bracket are auto-closed at end of input and the selector returns no-match (the ']' lands inside the string value, so the real script element does not match). NCT's Parse throws "Unterminated attribute value" -- a small divergence of NCT's own, deliberately NOT fixed here (end-of-input recovery in the shared Parse would change stylesheet parsing, where an unterminated string must drop the rule) and not pinned in the fixture; it stands as its own remainder below. Engine 70eff03, browser c34a815; gates 3329 / 0.

- Section 248 (post-script stylesheet refetch): the post-script recollection re-fetched and re-parsed every linked sheet (Tom's: both external sheets exactly 2x; 23 sheets / 5682 rules, then 28 / 5940). The collection passes and the dynamic-stylesheet path now share one per-navigation sheet-resource cache on the page context: the stored value is the fetch task itself, keyed by the element occurrence, the resolved target and the collection base, so racing consumers share the one flight, two elements pointing at one URL keep distinct cascade slots and section 197/198 parse contexts, and a sheet's parse keeps its own final-response-URI base (section 199). The legacy and scheduled collection fetches and the dynamic fetch became factories for the shared resource; each consumer keeps its own policy over it -- the collection applies any completed response (and parses a stored non-2xx body on demand, once, into the resource), the dynamic path treats a non-2xx as an error and does not parse it. A retraction ends the element's fetch cycle and evicts its resources, which preserves section 155's measured rel-toggle refetch (the first gate run failed exactly there; the eviction is the reconciliation). Fixture-first proof: the pre-fix run died at the first section 248 check with the counts at (a 2, b 2). The fixture pins fetch counts across both collections and a further recollection, the script-added sheet fetched once and applied, an href change fetching the new sheet once, and all widths live. Browser ec526ff (no engine change); gates 3334 / 0.

- Section 249 (grid auto-track free-space stretch): the track sizing algorithm's stretch-auto-tracks step was missing -- an auto track's growth limit was its max-content measure, so the maximize step could never grow one (Chrome-measured in (k): 100px auto auto in 600px reads 100/250/250; NCT read 100/50/50). ResolveTracks gains the step as its final phase, caller-gated: the free space the maximize and fraction steps leave is distributed equally among the tracks whose growth limit is automatic (a plain auto track, or a minmax() whose max end is auto; a max-content track does not stretch; fraction tracks consume their share first, so 1fr auto reads 550/50), and the gate is the container's content alignment for the axis -- the step runs only when justify-content (columns) / align-content (rows) is unset, normal or stretch, per the Chrome probes (start and space-between leave the tracks at content size; gaps come out of the free space before the shares; the row axis stretches the same way under a definite height). NCT does not implement content-distribution alignment of tracks at all, so under a non-normal value the tracks pack at the start at their sized values -- the fixture pins track SIZES, which is this item's scope. Fixture-first proof: the pre-fix run passed all 3334 prior checks and failed the first section 249 check at (fixed 100, auto 50, want 100/250). The section 246 exact-fit fixture and the section 187/200/212 grid fixtures pass unchanged in the gate. Engine 291bdec, browser 2879f99; gates 3342 / 0.

Boundary. Kevlar anchor holds on the final tree: bb-replay rebuilt, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-080107-52255c2b (browser 2879f99 / engine 291bdec, dirty=false). Tom's Hardware capture re-run on that snapshot (outputs in C:\dev\toms-rerun on the rig): the capture completes (report, screenshot and run log written, ~11s); the debug-log delta shows exactly two stylesheet fetch lines -- one per external sheet (ecomwidgets 1057 rules, main-styles 984 rules) -- across both collections, which still report 23 sheets / 5682 rules then 28 / 5940 (the five script-added sheets joining without a re-fetch); the only script-facing selector rejection in the run is the champagne selector (the corrected remainder above; it also surfaces as one dynamic script's thrown "Unterminated attribute value"); none of the six list selectors appears anywhere in the delta; and the report's script diagnostics are exactly the two reliableDOMContentLoaded module failures (LocaleSelector, RegionRedirectBanner) -- item 1's tranche, as expected. The page's laid-out state is unchanged (the consent framework's interstitial), item 4's question.

What remains, precisely. (k) item 1, module-deferral re-scheduling -- the next tranche, reduction recorded in (k). (k) item 4, the consent-wall /undefined/ base -- unproven, the next Tom's investigation's opening question. The champagne end-of-input selector recovery (corrected above): Chrome auto-closes an unterminated attribute string and bracket at end of input and returns no-match where NCT's Parse throws; a fix belongs in the script-facing parse only, not the shared one. Grid content-distribution alignment (track offsets under justify-content / align-content values other than normal) is unbuilt, as this block's scope note records. Unadvised throughout (no advisor consultation; no blocker rose to that bar). Final heads: browser main 2879f99; engine main 291bdec.

## Front-info corpus: Internet Archive admitted, corpus 27 to 28 (2026-12-08)

User decision, 2026-12-08: the front-info corpus grows by one. archive.org is appended at the end of the application group (after OpenStreetMap). The corpus counts become document 8 / rich 16 / application 4, total 28; the array order is otherwise untouched. The new entry is {"name":"Internet Archive","url":"https://archive.org/","group":"application"} in front-info/sites.json; its derived slug is archive-org, and the template index list carries "Internet Archive" at entry 28. The template's three corpus-count lines (the framing count, the index range and the footer range) and the README's corpus counts move from 27 to 28 in the same commit, and front-info/measurements.json gains an archive-org entry in every recorded run, marked not-measured: the publish pipeline validates that every measurements run covers the whole corpus, and the site's first controlled measurement will supersede the marker. publish.ps1's ExpectedSites follows in the workshop (below).

Classification, under the standing capability definition (document: served-HTML-led, readable without its scripts; rich: document-based but script- and ads-heavy; application: app-class). Archive.org is application, and this diverges from the brief's starting expectation of rich, on the admission evidence: the served document is a 2,224-byte application shell (an <app-root> custom element, the site's offshoot stylesheet and module bundle, and a <noscript> fallback) with no readable content in the served HTML at all; the only body text served is the noscript line "Javascript is required for this site. Consider enabling Javascript or upgrading to a modern browser." Nothing on the page is document-based as served: every part of the homepage Chrome renders is built by the module application, and the page carries no advertising, so the rich group's document-based, script-and-ads-heavy description does not fit either. What is served is a web application, of the same kind as the application group's existing members. The placement follows the evidence and the definition, as the brief instructed; the group is one field if the user judges the portal character differently.

Admission check (2026-12-08, from the rig, through the capture scripts' own path in a scratch directory; NCT snapshot 20261208-080107, browser 2879f99 / engine 291bdec, dirty=false). A direct fetch of https://archive.org/ returned 200 with no redirect and a 2,224-byte document titled "Internet Archive: Digital Library of Free & Borrowable Texts, Movies, Music & Wayback Machine", with no challenge markers. Chrome for Testing 158 was served the identical document, verified byte for byte through CDP (Network.getResponseBody: status 200, 2,224 bytes, containing the app-root element and the offshoot assets, and not containing the homepage's hero text, which exists only after the application runs); Chrome executed the application and captured the built homepage ok (finalUrl unchanged, load 576 ms on the full capture, load-event median 1,832 ms across three attempts, zero failed requests; the screenshot shows the full front page: the masthead, the Wayback Machine search box, the collection counts and the Archive News column). NCT received the same document (its run log records the fetch of https://archive.org/ at status 200, bytes=2224, and the page context published for the real URL) and captured ok (exit 0, finalUrl unchanged, load-event median 1,721 ms across three attempts, the same two ordinary diagnostics). Both engines received the intended site; neither met a challenge or a block page: the server serves every client the same shell.

NCT's rendering of the received document is a separate matter, recorded so the blank frame is not misread later: the shell's main module (offshoot_assets/main-B6Ik9mDx.js) fails in NCT with "Can't find variable: CSSStyleSheet" (constructable stylesheets are not implemented; the standing adoptedStyleSheets gap family), so the application never builds, the document's content height is 0 and NCT's screenshot is blank. That is a platform failure on a site that was received, not a wall, and admission stands on the standing rule: reception of the intended content is the condition, not NCT rendering success. The site's row will show the blank NCT frame until that platform gap closes.

Changed files: front-info/sites.json (the entry appended at the application-group end), front-info/index.html (the index list at 28 entries; the three count lines), front-info/README.md (the corpus counts), front-info/measurements.json (the not-measured markers), this entry. publish.ps1 changes in the workshop only: ExpectedSites 27 -> 28, the bare count in its config (a backup is kept beside it as publish.ps1.bak-20261208-corpus28). daily.ps1 carries no count. No manual publish: the next 4-hourly run picks the new corpus up through the repo-head gate.

Module deferral (investigation (k) item 1) -- the remainders list's last mechanism item, and the December 4 sentinel's two module failures' mechanism. Fixture-first, one Checks section, gates per landing (defaults + ParityChecks, explicit worktree paths). Item 4 (the consent-wall /undefined/ base) is untouched. Final Checks count 3348 / 0 failures, ParityChecks exit 0.

- Section 250 (module deferral): NCT executed each parser-inserted module when its element was reached in document order; HTML defers module scripts -- evaluation waits until the document is parsed, in one document-ordered list shared with classic defer scripts, before DOMContentLoaded. Chrome 158 measured first (rig probe server, delay-controlled fetches): in the Tom's shape the module reads the later classic's global defined, at readyState "interactive"; an interleaved module / defer-classic / module set evaluates in document order among themselves at "interactive", after the parser-blocking classics at "loading"; a dependency evaluates before its importer, both deferred; a throwing module does not stop the deferred set and DOMContentLoaded still fires; a slow async classic lands AFTER DOMContentLoaded in Chrome (see the standing divergence below). RunScriptsAsync's pass now builds a deferred queue during the walk: a module element's preparation (registry key, base, inline source or fetch target) is computed when the element is reached and its graph discovery starts then, chained in document order behind the previous module's discovery (the DS programme's fetching behaviour unchanged; only evaluation waits); a classic defer script (external src with the defer attribute; async still wins over defer, and an inline defer script keeps its in-order execution, defer being defined for external scripts) enqueues a fetch-and-execute at its document position. After the walk, the pass sets readyState "interactive" (the lifecycle block no longer sets it) and evaluates the queue in order, ahead of the final async drain -- moved behind the queue, which preserves section 54's pin exactly -- and ahead of the DOMContentLoaded firing. A throwing entry is diagnosed and the queue continues (250d); an entry returning false stops the pass, as an in-order failure did. One structural hazard the re-scheduling created: discoveries now run ahead of evaluations over the pass's shared registry dictionaries, and a discovery's completion releases its evaluation and the next discovery together, so the next discovery's adds can race the engine's enumeration of the dictionaries for the previous module's registration. The first two gate attempts died at section 194A on exactly this (the debug log names an enumeration-modified InvalidOperationException 929ms into the pass, at depslow's 900ms discovery boundary); a registration barrier re-imposes the fused path's sequentiality -- the next discovery also waits for the previous module's evaluation to hand the dictionaries to the engine, released on every evaluation exit -- and the third attempt is the gate of record, 3348 / 0. Fixture-first proof: the pre-fix run passed all 3342 baseline checks and failed 250a with the module reading its global undefined at readyState "loading" (got modA:undefined:loading,classic:loading). No DS-era pin amended: sections 54, 164C and 194 pass unchanged. Browser ccd32f1 (no engine change); gates 3348 / 0.

Boundary. Kevlar anchor holds on the final tree: bb-replay rebuilt, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-084043-7c92a283 (browser ccd32f1 / engine 291bdec, dirty=false). Tom's Hardware capture re-run on that snapshot (outputs in C:\dev\toms-rerun250 on the rig): the report's script diagnostics are EMPTY -- the two reliableDOMContentLoaded module failures are gone. The debug-log delta shows 14 module evaluations started, in document order, LocaleSelector (module 19) and RegionRedirectBanner (module 24) among them, and no module failure anywhere in the run. The page's laid-out state is unchanged (the consent framework's full-viewport iframe alone, content height 16), and the CMP bundles are still fetched from literal /undefined/ URLs (unified/4.42.0 usnat-uspapi and gdpr-tcf) and answer 404 -- item 4's question, now directly observable in the run log, still unproven and untouched.

What remains, precisely. (k) item 4, the consent-wall /undefined/ base -- the next Tom's investigation's opening question. The champagne end-of-input selector recovery (recorded in the section 247 block): Chrome auto-closes an unterminated attribute string and bracket at end of input and returns no-match where NCT's Parse throws; a fix belongs in the script-facing parse only. Grid content-distribution alignment (track offsets under justify-content / align-content values other than normal) is unbuilt. Two standing divergences recorded at section 250, neither in this tranche's scope: (1) async timing -- Chrome evaluates an async script whose fetch completes after parsing AFTER DOMContentLoaded fires (measured with a 600ms async; even an instant async landed after DOMContentLoaded in one probe run, async timing being racy in Chrome), while NCT's standing model drains outstanding asyncs before the firing point (250e pins NCT's model); (2) parser-inserted async module scripts take the deferred queue like all parser-inserted modules here (their fetch still begins at reach), where HTML gives an async module async timing -- not separated. Unadvised throughout (no advisor consultation; no blocker rose to that bar). Final heads: browser main at this records commit (the code commit was rebased onto the front-info corpus landing at push time; the boundary snapshot above was built from its identical pre-rebase tree); engine main 291bdec.

## Group B correction block: census items R1-R10 worked in census order (2026-12-08)

The step-10 census backlog (investigation (j)) worked fixture-first, one Checks section per landing. Two landings: sections 251-252 (browser bd6fb26, engine 0cc0326; Checks 3359 / 0, ParityChecks exit 0, kevlar replay exit 0) and sections 253-254 (browser 32ae864, engine 7b97797; Checks 3365 / 0, ParityChecks exit 0, kevlar replay exit 0). Before fixturing R3, its four sites were re-measured on the post-section-250 tree (snapshot 20261208-084043): Commons' census mass collapsed (onlyN 1025 -> 2 -- the Vector language list is no longer boxed; section 250's deferral was the mechanism), mozilla.org and loc.gov unchanged, MDN unchanged within noise. The block's boundary re-measurement of all sixteen rich sites is recorded in investigation (j)'s correction-block addendum and appended to front-info/measurements.json as run group-b-corrections-2026-12-08.

- Section 251 (flex-flow shorthand): the shorthand was never expanded anywhere in the cascade, so a media-gated flex-flow: row wrap -- the only row switch on usa.gov's how-button list (base direction column) -- never engaged and the rows stayed stacked in their column direction. CssShorthand.ExpandFlexFlow now expands flex-flow into flex-direction and flex-wrap (either keyword order; an omitted group resets to its initial value, row / nowrap; an invalid token drops the declaration), wired through the cascade's shorthand chain, the var() resolution pass and the CSS-wide keyword pass. Fixture-first proof: the pre-fix gate run passed all 3348 baseline checks and failed the section's first check with the stacked values (item width 1264, steps 0, list height 200 against the wanted 316 / 316 / 948 / 50). One adjacent observation parked for R6: flex items at flex: 0 0 25% with 1px borders read dw -2 (basis applied to the border box where Chrome sizes the content box); USWDS's global border-box rule masks it on usa.gov.

- Section 252 (escapes in selector identifiers): BrowserSelector's identifier reading took a plain run of identifier characters -- attribute values honoured escapes, identifiers did not -- so .desktop\:grid-col-3 stopped at the backslash, the compound fell out of the parse, and every rule naming a colon class failed to describe its elements. USWDS names its whole breakpoint grid system that way (desktop:grid-col-3, tablet:grid-col-6, mobile-lg:grid-col-*), and NASA's HDS grid is USWDS-derived, so the failure stacked columns across usa.gov, nps.gov and nasa.gov at once. Ident() is now escape-aware anywhere in the identifier (plain, hexadecimal with its whitespace terminator, at the start), and a type selector may begin with an escape; the stylesheet parse and the script-facing parse share the one parser (section 247). Live effect at the section's own re-measurement: nps.gov median edge 5376.64 -> 115.64 and nasa.gov 8188.64 -> 100.58 (single runs against the census medians of three), with nasa's onlyN falling 18 -> 0. usa.gov did not move (median 849.00, identical): its remaining mass is two other mechanisms, multi-column layout (below) and script state (investigation (j) addendum).

- Section 253 (the gov.uk skip link, census R10): GOV.UK Frontend hides the skip link until focus with .govuk-skip-link:not(:active):not(:focus):not(.\:focus) -- the third :not() argument is a class selector whose name carries the escaped colon, so the pre-252 parse dropped the whole visually-hidden rule and the link boxed at 1280x40 in flow where Chrome reads 1x1. Section 252's parse fix closes R10; this section pins the construction in its exact live form (all hidden declarations !important, clip and clip-path) so it cannot silently reopen. The plain visually-hidden forms and the :not(:focus) / :not(:hover) forms were probe-verified exact as controls.

- Section 254 (scrollbar-gutter, census R5): the census found Chrome laying MDN and NASA out at 1265 inside a viewport both dumps reported as 1280. Fixtures settled the model question the census posed: plain overflow reserves nothing in the reference Chrome, overflow-y: scroll reserves nothing, but html { scrollbar-gutter: stable } reserves the classic scrollbar's 15px inside the initial containing block -- a width:100% block reads 1265, while 100vw still reads 1280 and media queries still evaluate at 1280 (a (min-width:1270px) rule applies). It is a product mechanism, not a harness artefact, and the product now follows it: DocumentLayout.Layout reads the root element's computed scrollbar-gutter and narrows only the root's layout call (stable: viewport - 15; both-edges: - 30 with a 15 offset), leaving the engine's viewport for unit resolution and the cascade's media context at the full width. The boundary table shows the item's movement: NASA's median falls again across this section (100.58 in the pre-section spot check to 82.00 at the boundary), while MDN's median does not register the basis correction -- it is bound by the sidebar mass recorded under R1, and its within-band count rises only 10 -> 14.

Boundary. Kevlar anchor holds on the final tree: bb-replay pass done, 0 diagnostics, 1315 elements -- identical at both landings. Refresh-shortcuts from the worktree: verified snapshot 20261208-092921-f1e5a70d (browser 32ae864 / engine 7b97797, dirty=false). Final gates: Checks 3365 / 0 at production defaults, ParityChecks exit 0.

What remains, precisely (the full per-item account is investigation (j)'s correction-block addendum). R1's largest single residue is CSS multi-column layout, which is not implemented at all: reduced to an exact fixture contract in this block (column-count 4 over 1124px with a 32px gap reads 257px columns at 289px steps -- the usa.gov identifier list's exact census signature, dw 867 / dx -289 -578 -867; column-width resolves count as floor((W + gap) / (cw + gap)); balancing fills each column until the next item would exceed the balanced height), and the same mechanism accounts for loc.gov's footer columns (a two-column pattern, dx -607). It is a formatting-context-sized build in the layout engine and stands as its own tranche. R1 also leaves: loc.gov's tile section (a 12,888px NCT ul against 915 in Chrome; the construction did not reduce from the fetched sheets -- the trending-items rules are not in the 2.9MB base.css under that name), MDN's sidebar construction (site unchanged overall), and usa.gov's card list (dh +2126; not the flex-flow or escape mechanisms, both probe-proven against the live sheet and the exact footer chain). R2: the layout side is thinner than the census suggested -- the plain visually-hidden forms, the [hidden] UA rule and display/visibility collapse all verify; the usa.gov banner content (+96) is script state, not layout: the served markup carries no hidden attribute, and Chrome's collapsed state is the USWDS accordion script's doing, which does not complete in NCT (the usa-js-loading off-screen positioning does not land either) -- recorded under R3. Apple flyouts and python.org's #nojs block were not fixtured in this block and stand as census-stated. R3 (post-250 re-measurement): mozilla.org is unchanged and extreme (20 paired against 421 Chrome-only and 261 NCT-only) -- its divergence is DOM-population class, not yet classified to a mechanism; loc.gov's carousel clones and campaign modal and MDN's popup halves stand as census-stated. R4 (text/line) and R6 (flex distribution), R8 (control metrics) and R9 (table distribution) were not reduced in this block; their census statements stand, with one R6-adjacent datum added (the flex-basis border-box observation at section 251). R7 is accounted, not fixed: 197 of the census's 1041 Chrome-only boxes are SVG internals (TSPAN 103 and TEXT 5 -- SVG text, unbuilt since section 221; USE 14 -- shadow content the dump does not emit; PATH / RECT / POLYGON / G 73 emitted inconsistently), against 5 NCT-only; the recommendation recorded in (j) is that the compare instrument classify SVG-internal elements as a coverage category split by those three classes rather than as layout divergence. Unadvised throughout (no advisor consultation; no blocker rose to that bar).

## R8 pilot: childless-button host metrics (section 255, 2026-12-08)

Section 255 lands through the first Muse Code pilot under the adopted supervised-execution workflow: session a1e0f2ed, run C, executed under the :unrestricted profile after run B's :auto-review sandbox refused the Checks harness its listening socket (run B's workspace-local NuGet staging had fixed run A's config read; the socket denial is what moved the run to the pre-authorised (C) fallback). The session proposed; its candidate commit (49607d9) was verified against its exported session record and landed by cherry-pick (0a4c0e4), per the block-end push rule.

- Section 255 (mechanism): the host's control metrics, BrowserPageView.cs GetControlMetrics, default case (ControlKind.Button: the <button> element and the button/submit/reset inputs). The old derivation assumed one text line unconditionally -- bh = textHeight + 6, width max(24, label + 16) -- so a childless <button> carried a phantom content line plus a 24px floor even with no label at all. Chrome's derivation: a content line exists only if content exists; a childless <button> is padding and border alone, while an empty <input> keeps one text line. The fix returns ControlMetrics(0, 0) for an empty label on a <button> element (null baseline: the documented bottom-edge fallback); everything else is unchanged, and the engine -- read-only to the session, and unchanged -- already rebuilds the total from author-aware padding and border given a zero intrinsic (DocumentLayout's width padding floor and button-grow). No fitted values: 0 means no content line. The UA sheet is untouched.

- Section 255 (fixtures, 8 checks): unstyled button/input line (21), the gov.uk padding case (38), childless (16x6), styled empty (24x19), zeroed empty (0x0), content-box specified height (116x56), border-box specified height (100x50) -- every case Chrome-measured and exact after the fix. One existing pin corrected in the same landing: section 162's bt162f asserted the buggy 24 width exactly; Chrome reads 16x6, font-independent, so no Chrome-correct fix can satisfy the old pin -- it is updated to 16x6, its message reworded, its architecture framing kept.

- Gates: Checks 3373 / 0 (3365 baseline + section 255's 8; the updated section 162 passes), ParityChecks exit 0.

- Standing caveat, stated plainly: the census's live-page figure -- gov.uk buttons at 57px in NCT against 38 in Chrome -- was NOT reproduced offline. The session had no network for gov.uk, and every isolated with-text construction it tried (unstyled; the gov.uk construction itself; inner span, comment, <br>, hidden, &nbsp;, newlines; a flex row; forced wrap; Times) already matched Chrome exactly, before and after the fix; the gov.uk construction in isolation reads 38 = 38. The +19 signature is two content lines, which points at live-page context -- likely flex/button-group interplay, R6 territory -- not at the isolated mechanism. R8 therefore remains PARTIALLY open on the live-page case; the defect this landing fixes (the childless-button phantom content line and 24px floor, in the same host-metrics mechanism) is Chrome-verified exact.

- Fenced findings, recorded for later blocks: (1) empty-input width 24 in NCT against 16 in Chrome (delta 8, pre-existing): narrowing it needs an input UA-padding change (NCT 1px 2px against Chrome 1px 6px, JS-observable) -- a later input-family pilot item, not this block's. (2) The neutral-font empty-button y-offset (NCT y8 against Chrome y11) is in-band and sits in engine strut territory; noted only, no engine change.

## In-flow block-in-inline splitting: Group A closure item 1.3 closed (section 256, 2026-12-08)

Section 256 lands the section 231 remainder. Section 231 stopped an inline element from being promoted to a block container by OUT-OF-FLOW children; an IN-FLOW block-level child still took the promotion path, so the inline stacked as its own block container (fixture s93k: the wrapper read 300x100 over five lines against Chrome's 300x60 over three, the span itself a stacked 300x60 block below the preceding line). CSS 2.1 section 9.2.1.1's model is now built: the inline breaks around the block. Browser 76a517b, engine bd1f07e; gates per landing (defaults + ParityChecks, explicit worktree paths).

- Section 256 (mechanism, engine): BoxGeneration gains BuildSplitSequence. In a block-container context (block, inline-block, table cell/caption, and the table-internal parents whose misplaced-content wrapping then groups the sequence into one anonymous cell), an inline element whose in-flow children include a block-level box is no longer built as one box: the walk emits one inline piece box per in-flow segment, in document order, with the block-level children hoisted between the pieces as siblings in the parent container. Nested split inlines splice recursively. Out-of-flow and floated children stay inside the segments (the section 231 behaviour, unchanged); flex and grid items are excluded by design (the item is blockified, and the split then applies inside the item's own block flow). Empty segments generate no piece (empty-part elision); ::before rides the first piece and ::after the last, or form pieces of their own when the element has no in-flow segment at all. Each hoisted block is built with its split ancestors' source ids (BoxData.SplitAncestors, outermost first); LayoutBoxCore stamps them on the block's own fragment (Fragment.SplitUnionFor), and the two geometry consumers fold the block's rect into every split ancestor's reported union -- LayoutCompare.BuildNctDump (layout and client boxes, the ancestor's own transform applied) and the layout bridge's GetBorderBoxRect behind getBoundingClientRect -- so the broken inline reports the union of its pieces AND the block between them, as Chrome reports it. Painting, hit testing and scrollable overflow are untouched: the block paints once, as itself. Pieces carry SplitContinuation / SplitContinued, and Collect applies the element's horizontal edges (margin, border, padding) only at its true start and end pieces -- the box-decoration-break: slice model (Chrome's bordered case reads the union at y -2 for the 3px top border, height 63, exact). The whitespace neighbour test is split-aware: a collapsible space before a split span that starts with text is a real in-line space (s93k's line 1 reads "before aa" with the space), while one before a span that starts with its block trims at the run edge.

- Section 256 (relative positioning): Chrome shifts the whole broken inline by a position:relative ancestor's offset, the intervening block included (measured: left:7px / top:4px moves the block by the same 7/4). Two changes follow it. LayoutBlockChildren now rides the split ancestors' relative offsets (font sizes chained as their inheritance runs) onto the hoisted block's fragments and lines. And the inline union's vertical extent in LayoutRun now rides the element's own relative dy: the horizontal extents already rode the shifted part rects, but the baseline-derived vertical extent dropped the offset -- a gap measured on the pre-change snapshot for a PLAIN relative inline too (y 1 against Chrome's y 5; now y 5). No section 231 pin moves (its relative span carries no offsets).

- Section 256 (fixtures, 10 checks, all Chrome-measured through the controlled instrument before and after): the s93k case (wrapper 60; span 300x57 at dy 1; block at dy 20; trailing link at 20.45 / dy 41); multiple blocks in one inline (span height 97; blocks at dy 20 and 60); nested split inlines (both ancestors report height 57 over the shared block); the border/padding case (dy -2, 300x63); empty parts (block-first: union height 38 starting at the block; block-last: dy 1, height 39; block-only: the span reports the block's own 20px box); the relative case (span d 7,5 height 57; block d 7,24); and the shrink-to-fit parent (an inline-block parent sizes to the 120px block, not the pieces). On the compare instrument every id'd element in all seven fixtures reads delta 0 against Chrome after the fix; the one remaining beyond-1px box per fixture is BODY's height (Chrome reports the viewport height on these short pages), which predates the tranche and is not its subject. One engine parity check changed contract in the same landing: ParityChecks' "block children of an inline element get their own boxes" now reads the span's box through the split-union (its blocks keep their own fragments; the geometry assertions are unchanged).

- Gates: Checks 3383 / 0 at production defaults (3373 baseline + section 256's 10), ParityChecks exit 0. The gate took several attempts under a heavily loaded rig (two Stage 2 sessions running concurrently): attempts died in sections unrelated to this change -- the AbortSignal.timeout wall-clock flake (ok 212), the section 82 concurrent-paint stress race ("Node is not active in this document", ok 812), and one death past section 147 with no failure line -- before the clean run of record; two clean full passes over the changed code at 3373 / 0 were also recorded on the way (before section 256 was added). Kevlar anchor holds on the final tree: bb-replay rebuilt, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-150613-15c4806b (browser 2aee04e / engine bd1f07e, dirty=false).

What remains of item 1.3: nothing in the fixture set -- the item is closed. Boundaries recorded, none fixtured in this landing: (1) a positioned descendant of a hoisted block that registers into an OUTER scope carries its static position from the block's unshifted layout (the block's fragments ride the split ancestor's relative shift; the registration does not); (2) a positioned descendant inside a split relative inline's piece resolves against that piece's run union (the section 231 per-run model), not against the full cross-run union including the block; (3) a split element inside a flex or grid item splits within the item, never into the flex/grid container (blockification, by design). Unadvised (no advisor consultation; no blocker rose to that bar).

## The W9-2 riders: Group A closure item 1.2 closed (section 257, 2026-12-08)

Section 257 lands the three remainders section 230 recorded from the step-9 residue work (register LED-58, LED-59, LED-60). Each was characterized but never isolated; each is now reduced to its mechanism and fixed in the engine, with the disposition recorded per rider. Browser 00cbe60, engine 8a182d0; gates per landing (defaults + ParityChecks, explicit worktree paths).

- Section 257a (mechanism, engine; LED-58, the #mp-itn single link): the live construction reproduces exactly (the last link of the second list item reads dx +261.20 against Chrome: NCT keeps it on the float-narrowed second line, Chrome wraps it to the third). The stop after the link is its own text node and does not merge into the link's fragment (a color change breaks the shaping context), and the fragment carried NoBreakBefore=false because that flag was stamped from the fragment's own node alone -- its white-space value -- instead of describing the boundary BEFORE the fragment. Collect now computes the boundary: a collapsed space carries the opportunity (suppressed only when the space itself was recorded under nowrap); with no intervening space, the UAX #14 character rules across the boundary decide (no break before closing punctuation and friends, no break after an opening bracket or quote); failing those, the boundary is suppressed exactly when both sides belong to the same nowrap element's span -- nowrap suppresses opportunities inside its span, so the boundary at the span's own start, after a space outside the span, stays a real opportunity (that half is rider (b)'s distribution mechanism). LineBuilder also backtracks now: when an item cannot fit but its own break is suppressed, the line ends at the last permitted opportunity and the glued unit moves to the next line whole, instead of the greedy add-anyway overflowing the line with the unit's head while its tail wraps. On the replica the link wraps with its stop to the third line: dx -1.12 (the list item's own pre-existing offset), dy 0.71, from dx +261.20 / dy -25.29 before.

- Section 257b (mechanisms, engine; LED-59, the .hlist): three parts. (1) Distribution: a nowrap item's first fragment carried NoBreakBefore=true purely because its node sat under nowrap, vetoing the legitimate break at the item's start boundary -- after the preceding separator's trailing space, which is outside the nowrap span. The span-scoped boundary rule above restores the break: the recorded list now distributes 13 items on the first line as Chrome does (the fourteenth item's union previously spanned both lines at 523 wide; it now reads 85.38 at dx 0 on the second line). (2) The line-final item's union width: the union pass decided the line's direction from its first visual word, so a mixed line opening with an RTL word received no right-side hang trim; the direction now comes from the run's base level, and the line-final item reads 89.88 against Chrome's 89.89 (94.33 before). (3) Centring: text-align center and right anchored on the content extent including the line-final trailing hang; the hang run at the line's logical end now comes off the extent (off the right for LTR, off the left for RTL, whose logical-last item lands at the visual left), and in the isolated fixture the centred list's first item reads x 21.27 against Chrome's 21.23 (19.05 before -- the offset was half the 4.45 hang). What remains on the live list: per-item text-measurement deltas in the Arabic-script items (widths -14.0 and -6.4 on two items) accumulate into the centred line's start (first-line items read dx about -8 after the fix, from -10.2); that is the font-measurement family, not the distribution or centring mechanisms, and stays open with it.

- Section 257c (mechanism, engine; LED-60, flex/grid-item float containment): the recorded observation is a DEFECT, not conforming behaviour. Flex and grid items establish an independent formatting context, but EstablishesBfc did not know item-hood: an item's floats were placed in a fresh context (the item's LayoutBox receives no ambient context) yet its auto height never extended to contain them, because the height extension is gated on the same predicate -- the grid item and the definite-width flex item read 22.4 against Chrome's 100. EstablishesBfc now answers true for a box whose parent box is a flex or grid container (item-hood is already how box generation blockifies these boxes), and both read 100. The controls hold: the plain block still reads 22.4 (no containment, correct) and the BFC wrapper 100 with its item at 22.4, as before. A second, distinct defect fell out of the same fixture: an auto-width flex item's max-content took the wider of the float run and the inline content (100) where at max-content width the content sits BESIDE the float (Chrome 131.1). MaxContentOuterCore now adds inline content that follows a float run to that run (the beside-sum, including the first chunk's leading space), flushing by max at the next block-level child, forced break, or the end of the walk as before. The item measures 128.0 and its height reads 100, its text beside the float at the summed width; the remaining 3.1 of width is NCT's measure of the word "short" at 14px against Chrome's (28.0 against 31.1) -- the text-measurement family again -- so the fixture pins the height, not the width.

- Section 257 (fixtures, 5 checks, Chrome-measured through the controlled instrument): (a) the float-narrowed list item whose last link and its full stop wrap together to the third line (link x 25.59, dy 56 from the item, width 86.28, item height 78); (b) the centred hlist (first item x 21.23; the thirteenth item on the first line at width 56.03 with its separator's hang excluded; the fourteenth on the second line at dy 26; list height 52) -- the isolated fixture's compare verdict is a full match at the 1px tolerance after the fix; (c) the containment set (flex item 300x100, grid item 400x100; plain block 22.4, BFC wrapper 100 with its item at 22.4; auto-width flex item height 100).

- Observational remainder, recorded not hidden: on the full Wikipedia main-page replica, three of the four regions whose heights change move toward Chrome (mwLg dh -31.8 to -5.8; mp-bottom dh -31.8 to -5.8; the footer wrapper dh -43.6 to +0.4) and the horizontal aggregate improves sharply (sum |dx| 17492 to 2738 against a same-session base-build control), but #mw-content-text gains one line against Chrome (dh +2.9 to +28.9) with no child box changing size -- a container-level height effect not isolated to a single block in this tranche -- and the page's within-8 count falls (1615 to 555) on the accumulated +26 shifts under a +35 dy offset at mwLg that predates the tranche in both builds. The fixture gate is the tranche's criterion, not the replica; the mw-content-text line is named here for the rendering programme's Group A remainder work (item 1.6's long tail is its natural home).

- Gates: Checks 3388 / 0 at production defaults (3383 baseline + section 257's 5), ParityChecks exit 0 -- one clean pass each, first attempt. Kevlar anchor holds on the final tree: bb-replay rebuilt, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-163132-32cd85e8 (browser d73f17d / engine 8a182d0, dirty=false).

What remains of item 1.2: nothing in the three riders -- the item is closed. Boundaries recorded, none fixtured in this landing: (1) FlowScaffold, the non-float line path used inside flex/grid items and inline-blocks, keeps the greedy no-backtrack shape and has no hang concept; both line riders' constructions live in block flow, which always builds through LineBuilder -- if a glued-unit straddle is ever measured on the scaffold path, the backtrack ports with the hang model as its own tranche. (2) The max-content beside-sum covers inline content after a float run; a block-level child after floats still flushes the run by max -- no fixture in this tranche separates the two. (3) Min-content beside floats is untouched. Unadvised (no advisor consultation; no blocker rose to that bar).

## The quirks-mode UA-margin root chain: Group A closure item 1.4 closed (section 258, 2026-12-08)

Section 258 lands the proper fix for the defect the step-9 residue work characterized and left open (register LED-62): in quirks mode NCT collapsed the body's first-child margin chain by the ordinary rules, so an unstyled first paragraph pushed the body to y 16 where Chrome puts it at 8. The root-keyed absorption built in that era was withdrawn because it could not tell a UA-origin chain from an author-origin one and broke the author chain pinned at section 106a. Browser 6331220, engine aad8148; gates per landing (defaults + ParityChecks, explicit worktree paths).

- The measured rule (Chrome 158, a 38-case CDP matrix over root chains, mid-document controls and bottom chains; every case reproduced in NCT before and after): in a quirks document, a user-agent-origin margin in the body element's first-child top collapse chain contributes ZERO -- the chain is discarded, the body sits at the collapsed author part of the chain alone (a mixed chain of body 8 / div author 10 / p UA 16 positions the body at 10), and the discarded margins do not reappear as inside gaps when the body's own border or padding stops the collapse (body padding-top 1px: the first paragraph sits at the content edge, y 9, not 25). Author-origin chains -- author sheet, inline style, the section 106a shape at 300px -- position the body normally. UA margins collapse normally everywhere else: mid-document chains, sibling gaps, non-first children, and any chain an intermediate box's border or padding shields from the body. The bottom chain is asymmetric: a UA margin there counts when it collapses through the body (html height 44 with the paragraph's 16 included, even against a zeroed body bottom margin) and is zeroed only when the body's own bottom border or padding keeps it inside (body height 21, not 37). Standards mode is untouched throughout.

- Margin-origin tracking (cascade, engine): ComputedStyle now carries MarginTopFromUserAgent / MarginBottomFromUserAgent. ResolveStyle replays, for those two properties only, the competitions the used value already passed: the physical longhand winner; a var()-carrying margin shorthand whose pending-pass expansion beats the longhand winner (its substitution must succeed); and the logical longhand the logical pass maps onto the physical side under horizontal-tb, its cascade key found by the same prefix walk. A wide-keyword winner competes as a non-UA supply -- the used value is then the parent's or the initial, never the UA sheet's own value. Winner tiers 0 and 5 are the UA origin; presentational hints never offer margins in this cascade, so the tier test is exact for margins. No other property carries an origin, and the cascade is otherwise unchanged.

- The layout rule (engine): DocumentLayout.Layout takes the document's quirks flag and the body element's source node id from the host (BrowserPageView supplies both, for the main document and for child frames; the animation overlay preserves the origin flags when it rebuilds a style). EffectiveTopMargin / EffectiveBottomMargin / ChainMargin take a chain flag: a flagged chain member whose margin is UA-origin contributes zero. The flag turns on when the top chain descends out of the body box (so the html-level placement of the body sees the discarded chain) and at the body's own first-child gap when the body's border or padding keeps the chain inside; it never turns on for the bottom chain's descent out of the body (the measured asymmetry), and enters the bottom arithmetic only through a parallel trailing-margin value LayoutBlockChildren keeps for a quirks body whose bottom collapse is blocked -- sibling gaps keep the ordinary value.

- Section 258 (fixtures, 22 checks, Chrome-measured): the discard set (p, h1, a deep div chain, a zeroed body margin, a mixed chain, an author html margin), the blocked-at-body set (body padding, body border, the padded chain), the author set (inline 50, sheet 40, the 106a shape at 300, an author winner over a UA member), the standards control, and the controls that must NOT move (a mid-document chain, a shielded chain, a non-first child, sibling collapse, the bottom chain counting through the body, the bottom-blocked and bottom-shielded pair).

- Gates: Checks 3410 / 0 at production defaults (3388 baseline + section 258's 22), ParityChecks exit 0 -- one clean pass each, first attempt; section 106a's guard green in the same run. Kevlar anchor holds on the final tree: bb-replay rebuilt, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-170355-ff78c2d6 (browser 33ac216 / engine aad8148, dirty=false).

What remains of item 1.4: nothing -- the item is closed. Boundaries recorded, none fixtured in this landing: (1) a self-collapsing empty block at a quirks body's blocked bottom edge merges its two chains into the trailing value under the same zeroing (implemented by symmetry with the measured cases, not separately measured in Chrome); (2) the chain model itself does not cross a self-collapsing sibling (ChainMargin descends first/last children only), a pre-existing shape the flag follows rather than extends; (3) limited-quirks documents take the standards path -- the rule is armed on full quirks only, matching the compatMode split. Unadvised (no advisor consultation; no blocker rose to that bar).

## The S9-4 remainders: Group A closure item 1.5 closed (section 259, 2026-12-08)

Section 259 lands the three remainders the step-9 residue work left open after sections 232-234 (register LED-63, LED-64, LED-65), each reproduced against Chrome 158 through the controlled instrument before any code moved. Browser 6413f7f, engine 55b0f5e; gates per landing (defaults + ParityChecks, explicit worktree paths).

- text-indent (LED-63). Before: the hanging and each-line keywords failed the length parse outright (CssCalc.Parse on "50px hanging" throws, the indent read as 0), so no line was ever indented by them; an RTL paragraph's indent was applied at the left edge. The cascade now splits the keywords off the length into a TextIndentSpec (length, hanging, each-line), and the indent is one per-line rule at the inline-start edge -- the first-line set (the first line, plus after-break lines under each-line), inverted under hanging -- shared by both breakers and the align pass, applied from the right when the paragraph is RTL. Measured after: hanging (first line 0, second line +50), each-line (first +50, after-break +50, wrapped +0), hanging each-line (first 0, after-break 0, wrapped +50), RTL hanging (the non-first line inset 50 from the right) -- all exact against Chrome. The percentage basis is verified conforming, not fixed: Chrome resolves 25% against the block's own 200px content width inside a 400px container (50), exactly as NCT already did; section 259 pins it as a lock. A run that follows a forced break in an earlier run of the same block keeps the rule through a line-index base the block loop now threads into LayoutRun. Boundaries: flex and grid items keep their existing percentage bases (the container's content width, the cell, the track); table cells ride the block path with the cell width, as before.

- Cleared lines and registrations (LED-64). (a) Before: lines after a clearing <br> were broken at the float-narrowed width and then shifted below the float (the tail took 4 lines, the paragraph 420 tall, against Chrome's 3 lines and 380). The break item now carries its clear side into the breaker, and the line after a clearing break is queried below the cleared floats, so it re-breaks at the cleared width: word positions and the 380 height are exact. (b) Before: a positioned registration read its line's pre-shift top on both paths -- the run path ignored the per-line shift table, the block-loop path summed fragment heights instead of the grown line box -- and a registration after a clearing break sat at the end of the broken line (414.45, its top) where Chrome puts it at the cleared line's start (0, 500). Registrations now read the finally-placed line top on both paths, and when the preceding run ends at the break itself the block loop's continuation is the following line's start point at its own top (its indent under the block's rule included). The section 233 tiny-span registration now rides its line exactly as Chrome's does (one half-leading above its word); its absolute +1.50 is the line's own placement, item (2) below.

- Static position after a trailing space (LED-65). Before: a positioned box whose marker ended its line kept the trailing collapsible space's advance in its static x (33.79 against Chrome's 29.34). The run path now trims the hang when nothing in flow follows the marker on its line, and keeps the space when content follows (the interior case is pinned as a no-trim lock at 33.80). A second face of the same remainder: a run of pure collapsible content between two positioned siblings reset the block loop's continuation point, dropping the second box to the block cursor (0, next line); it now leaves the continuation in force, and both boxes read 29.34 on the same line.

- Section 259 (one fixture page, 11 checks, Chrome-measured): the hanging / each-line / hanging-each-line set, the percentage lock, the RTL hanging inset, the cleared re-break (word at 333.61, paragraph height 380), the after-clearing-break registration (0, 120), the strut-grown-line registration (x 32.91, one half-leading above its word), the trailing-space trim (29.34), the space-only-run continuation (29.34 / 29.34), and the no-trim lock (33.80).

- Gates: Checks 3421 / 0 at production defaults (3410 baseline + section 259's 11), ParityChecks exit 0 -- one clean pass each, first attempt; neither known flake fired. Kevlar anchor holds on the final tree: bb-replay rebuilt, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-182541-6ba484d9 (browser 6413f7f / engine 55b0f5e, dirty=false).

What remains of item 1.5: the three named remainders are closed. Four observations were measured along the way; none is a 1.5 sub-item, and none is closed here. (1) The block-level run-split family: a positioned child of a block container is registered by the block loop and splits the surrounding run, so in-flow text after it starts a new line where Chrome continues the line (a 300px div reading "Alpha <abspos> bravo charlie" is 40 tall in NCT, 20 in Chrome). Three faces ride it: text after a block-level marker wrapping to a new line; a <br> landing at the start of a tail run leaving an empty first line; and the mirror of LED-65 -- a space before a block-level marker whose following text sits in the next run is interior in Chrome (kept) but trimmed in NCT, because the continuation cannot see the following run. Proposed home: its own tranche -- route inline-level positioned children of blocks through the run's marker path instead of the block loop -- or alongside item 1.1 (LED-57). (2) Line-box placement when a line's content is entirely smaller than the block strut: the line and everything registered on it sit 1.5-2px low (the section 233 tiny-span shape: the small words +2.00, the following line +1.50, in the before and after states alike). A strut/baseline modelling question; no home claimed. (3) An atomic inline-block whose text holds an abspos child mid-text shrink-wraps too narrow and wraps (40.90 wide against Chrome's 70.25 in the section 234 variant fixture); observed, not isolated further. (4) The section 257 family's RTL line-edge space artifacts are unchanged: indented RTL lines now move by exactly the indent, and their residual (+-4.4 to 4.5 on wrapped RTL lines) is that family's. The run-path trailing-space trim is LTR-only by construction (an RTL line's trailing space hangs at the visual left, where the marker's x is not downstream of it); RTL static positions after trailing spaces are unmeasured. Unadvised (no advisor consultation; no blocker rose to that bar).

## The run-split family and the S9-5 control-metrics calibration: Group A closure item 1.1 closed (sections 260-261, 2026-12-08)

Sections 260-261 land the last of Group A's acceptance blockers: the S9-5 general remainder (register LED-57) and the block-level run-split family section 259's observation (1) isolated and proposed for this tranche. Each sub-item was reproduced against Chrome 158 through the controlled instrument before any code moved. Browser bbc3816 (rebased over the refs-only 8de8afb, tree-identical to the gated a7d38b6), engine bb94846; gates per landing (defaults + ParityChecks, explicit worktree paths).

- The run-split family (section 260). Before, every face reproduced: a positioned child of a block container was registered by the block loop and split the surrounding run, so in-flow text after it started a new line (a 300px div reading "Alpha <abspos> bravo charlie" is 40 tall in NCT, 20 in Chrome); a <br> at the start of the tail run left a phantom line (60 for 40); and the mirror of LED-65 -- a space before a block-level marker whose following text sat in the next run was trimmed (29.34) where Chrome keeps it as interior (33.80). The block loop's run gather now breaks the run for a positioned candidate only when nothing has been gathered yet (the section 229 seating); with content gathered, the candidate joins the run whatever its display kind -- a display:block positioned span routes the same way, as Chrome's does -- and the run's marker path carries it (the zero-size #pos item, registrations at the finally-placed line top). Two companion rules in the same mechanism area: the breaker's trailing-space test treats a following break item as no content, so the space before a marker whose line ends at a <br> trims (marker at 40.92, as Chrome) instead of surviving into the marker's static x; and FlushPendingSpace's collapse checks look past trailing #pos markers to the last content fragment, so a space on each side of a marker (or two) collapses to one advance (45.38, as Chrome) instead of two (49.81). After: every arm of the fixture within 0.45px of Chrome, most exact. Section 260 pins 6 checks. Section 259's observations (2)-(4) are untouched.

- The width unit (261a). NCT rounded the text-input unit to even (the 13px x advance 6.5 read as 6, losing 7px per size step). Chrome's unit is the ceiling of the x advance for a proportional face (the size sweep 5/20/40 differs by exactly 7 per unit at 13px) and the exact advance for a monospace face (20 x 7.15 + 7 = 150 at 13px; a ceiling overshoots by the size count). Host fix. Recorded residue: Chrome's allowance reads 1px under the ceiling model at 11/14/15px -- the integer platform-metrics class; the Hacker News live input below sits in it.

- Line-height (261b). Chrome's rule, proven by four arms: a control's used line-height is normal unless line-height is set on the control itself; an ancestor's never inherits in. NCT inherited it into a button's content line (26 for Chrome's 21 under a 20px body line; 32.67 for 21 under line-height:2) and ignored a control's own line-height in the metrics entirely (input at lh:30px measured 21 for 36; a textarea at lh:2 measured 36 for 59.31). The UA sheet now carries line-height: normal on button/input/textarea/select; the engine resolves the control's own definite line-height (ResolveLineHeightPx in BoxGeneration, the StrutFrom idiom) and passes it through IControlInfoProvider.GetControlMetrics; the host spends it on the text-input height (the date/time fits included), the textarea row height and the file height. Proven non-followers, unchanged: submit inputs (21 under lh:2 -- button-kind inputs do not follow line-height) and selects (19 under lh:2 and under lh:30px). A button's height follows through its content line.

- Metrics terms, box-sizing, and the Slashdot mechanism (261c). The host's returns mix semantics -- button/select/color/checkbox/radio/range returns are border-box totals; text input, textarea, file, image and the date/time family are content sizes -- and the engine ran both through the same box-sizing conversion as CSS-specified sizes, so under an author * { box-sizing: border-box } reset an auto-sized text input collapsed to its content size, its padding and border never added. Proven end to end on Slashdot: the real sheets (app.css, classic.css, fetched from the CDN) and the ancestor chain from the app's own DOM dump give the search input width:100%, padding 5px 35px 5px 5px, border 1px, font 1em/1.5 in a 13px/1.5 body -- Chrome's 33 is a 21px line (1.5 x 14px) plus 12 of edges; NCT's 16 was the 14px natural line height treated as the border-box total, the author line-height ignored as in (b). The reduced construction (both sheets inlined over the real header markup) reproduced the live pair exactly (16 for 33) before the fix and measures 33 after. ControlMetrics gains a BorderBox flag (BoxData.ControlMetricsBorderBox carries it); layout converts between the metrics' terms and the element's box-sizing at the metrics assignment, in the height selection (the flag, not the box-sizing, now gates the total path) and in the intrinsic-width paths; box-sizing itself governs only CSS-specified sizes. Companions: a button WITH content no longer takes the metrics height as a floor -- it sizes from its content plus the author edges, as its width already did (with zeroed author padding a content button measured 21 for Chrome's 19, with zeroed border 21 for 17; both exact after) -- and the submit/reset/button input rules gain Chrome's button padding (1px 6px), so an author content-box width:150 on a submit measures 166, not 158. The specified-size reading is modal, which the calibration's first pass got wrong in one direction and the probes then separated: Chrome reads a specified size on an input or textarea as a CONTENT size in standards mode (height:30px -> 36, width:100px -> 108, height:24px with 9px author padding -> 46) and as the border box in QUIRKS mode (150/30/60 read as totals); an author box-sizing of either value wins in both modes (158 and 150 in quirks, as in standards). The UA sheet therefore carries no box-sizing on the text-entry kinds, and Cascade computes border-box for them in quirks documents whose box-sizing no author declaration supplied (the section 258 origin test: a winner at tier 0 or 5 is not an author supply).

- Textarea width (261d). NCT's addend was the line height, which mimics Chrome only near the default size. Cols sweeps (10/20/40) at four sizes decompose Chrome's width into a per-column unit plus a CONSTANT 21 in total (a 15px scroll reserve + 6 of UA edges) at every size; the monospace unit is the exact advance except where Chrome's platform metrics lift it to the next integer -- exactly the sizes whose advance fraction exceeds a half, 28 of 28 swept sizes from 8 to 30px (the hinted-advance class, kin to (a)'s allowance residue and (e) below). The host now carries the constant reserve and the monospace quantization; textarea widths are exact at every swept monospace size after. Recorded residue: a proportional-face textarea follows Chrome's average-width term, not the 0 advance (Arial at 14px: unit 7.0 against the 7.78 advance; NCT +17 on that arm).

- Select height (261e). textHeight + 4 is exact at 15px and below (19 at the 13.3333 default) and 1px over at 16px and up (22 for 21 at 16px, 26 for 25 at 19px, 27 for 26 at 20px). No constant or single-rounding model fits the sweep -- the same integer platform-metrics class as (a) and (d) -- so the formula stands and section 261 pins the exact size. Select widths are within 0.83 everywhere: no change.

- Live verification (the rebuilt app against Chrome 158 through the controlled compare): slashdot.org's search input measures 156.75 x 33.00 at y 16.87 against Chrome's 156.75 x 33.00 at y 16.88 -- the S9-5 shape (dh -17.0) is closed on the live page. www.python.org's search field measures 224 x 37.20 against 224 x 37.19 (was 18 tall, dh -19); its position delta is the page-layout divergence above the control, not this tranche. news.ycombinator.com: the S9-5 pair's heights are equal (21 = 21) and the input's width improved from dw -7 to dw -1.38 (the (a) residue class); the form's dy +9.0 is NOT a control delta -- it accumulates above the form in the footer table (+6/+8/+9 across the three footer elements) and is recorded here as a page-layout divergence, homed with the HN page in the Group 3 census family. The Slashdot header's abspos icon button (45.6 x 33 against Chrome's 43.6 x 32) is unchanged by this tranche and is not a metrics shape.

- Section 261 (a standards page and a quirks page, 11 checks, Chrome-measured): the default and 13px widths, the size-40 and monospace units, the standards specified sizes, the line-height arms (own, ancestor, button, textarea rows, file, date), the childless button and the non-followers, the textarea sweep and cols points, the zeroed-edge content buttons, the Slashdot construction (120 x 33), and the quirks set (totals, the author box-sizing pair, the unchanged default).

- Gates: Checks 3438 / 0 at production defaults (3421 baseline + sections 260-261's 17), ParityChecks exit 0, kevlar anchor identical (bb-replay: pass done, 0 diagnostics, settled at 1315 elements). Gate history, stated plainly: the first Checks attempt died at section 261's first check -- two pin values (a 13px input at 177, a size-40 input at 317) had been taken from a different fixture context; in this fixture Chrome and NCT both measure 176 and 316, the pins were corrected to the fixture's own Chrome values, and the second attempt passed clean. ParityChecks needed one pin correction of its own: the button-baseline check's root height 24 encoded the metrics floor for a content button; under (c)'s content sizing the FixedMeasurer construction measures 22 (the button still tops at y 0, its line still takes no strut descent -- the check's claim is unchanged), and the pin now reads 22. The staged JavaScriptCore.dll hash in the Checks bin equals the sanctioned value. Refresh-shortcuts from the worktree: verified snapshot 20261208-194154-fb0aeaf2 (browser bbc3816 / engine bb94846, dirty=false).

What remains of item 1.1: the item is closed -- its named shapes (the Slashdot input, the python.org field, the HN pair's control part) are fixed at the mechanism, and the general calibration is pinned at section 261. With 1.1 closed, Group A's exit contract (items 1.1-1.5) is met; items 1.6 and 1.7 are the bounded conformance gaps the register already carries as may-outlive-acceptance. Named remainders, none of them 1.1 sub-items: the gov.uk cookie-banner buttons, the nps.gov toggle and the loc.gov toggle the census grouped under R8 belong to queue 3.6 and the Group 9 control-family pilots, not to this item, and stay open there; section 255's fenced findings keep their homes (the empty-input width and UA padding at 9.1, the neutral-font empty-button offset at 9.5); the (a)/(d)/(e) integer-metrics residues and the (d) proportional-textarea unit stand as recorded; the HN form's dy +9 is homed at Group 3 as page layout; and the wrapper line-box heights around bottom-aligned controls (a pre-existing +3..+5 on the fixture wrappers, the controls' own boxes matching) are unchanged by this tranche and unpinned. Unadvised (no advisor consultation; no blocker rose to that bar).
## Stage 2 R7: SVG coverage classes in the layout-compare instrument (sections 262-263, 2026-12-08)

Sections 262-263 land through a Stage 2 Muse Code session under the adopted supervised-execution workflow: session be91b015, :unrestricted, in its own worktree from 7b52f0d. The session proposed; its candidate commit (7f8ef63) was verified against its exported session record before integration (the record shows one git add of the three claimed files and one commit; no push, no merge, no snapshot refresh; every file edit confined to the three committed files and untracked fixture scratch) and was integrated by Kavi under the block-end push rule. Integration renumbering, named here rather than silent: the candidate pinned sections 256-257, but main had since landed sections 256-259 (blocks 1-4) and 260-261 (block 5), so the candidate's sections are renumbered at integration -- 256 to 262 and 257 to 263 -- throughout the checks, the fixture fetcher (Svg256Fetcher to Svg262Fetcher), the local identifiers (view256 to view262, B256 to B262, chrome257 to chrome263, nct257 to nct263 and the rest of each family), the fixture host (svg256.test to svg262.test) and the check messages; the landed commit (2c0020a after the records rebase onto 9610c3f, tree-identical to the gated 747b142) keeps the session's subject line and carries an integration note recording the same. The Program.cs cherry-pick conflicts were union resolutions -- both sides' section blocks kept, in order -- not behaviour reconciliations. This closes the recorded recommendation of reconciliation item 3.8 (Group B R7): the compare instrument now reports unpaired SVG-internal elements as a named coverage class instead of layout divergence.

- Section 262 (emit arm, 19 checks): NCT's layout boxes the SVG-internal classes its geometry provider evaluates -- shapes, g-unions, nested-svg unions and boxable uses -- and the layout dump emits each as the union of its fragments by source node, like any other box. The section pins the emission at the dump's inputs (path, rect, polygon, polyline, circle, line and ellipse at their geometry bounds; a use at its target bounds plus x/y, through href and xlink:href alike; a g as the union of its children with transforms composed; a nested svg at the mapped union, its child with it; the svg roots at their viewports) and at the selection rule (the emitted set is exactly the emitted classes: text, tspan and textPath make no fragment -- the provider has no text case -- and neither do empty containers, defs originals, display:none subtrees, dangling uses, uses of text, or zero-area shapes), plus the script surface (getBoundingClientRect reads the emitted path, use and g-union boxes).

- Section 263 (classify arm, 10 checks): the new SvgCoverage unit in Nct.Browser.Core routes each side's unpaired boxes by tag into text (text / tspan / textpath), use-shadow (use) and shape (svg, g and the geometry leaves), case-insensitively; HTML tags, the empty tag and a missing tag are not coverage and stay divergence. The section pins the classification table and the partition (per-class buckets in input order, symmetric on the Chrome and NCT sides, empty unpaired sets to empty buckets) against SvgCoverage itself -- the exact unit the layout-compare instrument calls -- so a future change that silently re-folds a coverage class into divergence fails.

- The instrument (LayoutCompare): unpaired boxes are partitioned by SvgCoverage out of the only-on-one-side lists, and the verdict runs on the divergence remainder only; paired boxes of any tag still compare geometrically. Compare report schema 2 adds coverage.svg (the per-class only-in lists for both sides) and the summary counts coverageOnlyInNct / coverageOnlyInChrome; the top-level only-in lists and counts now carry divergence only.

- Gates (integration figures, Kavi's own runs on the landed tree -- not the session's): baseline on unmodified main (bbc3816) is 3438 / 0 (attempt 1 died at ok 212 on the AbortSignal.timeout wall-clock flake at Program.cs:1057, signature-exact, no CHECK FAILED on stdout; attempt 2 clean). Final: Checks 3467 / 0 at production defaults (3438 baseline + sections 262-263's 29; section 262 reads 19 ok lines, section 263 10, and main's own section 256 intact at 10), ParityChecks exit 0, Checks stderr empty. Kevlar anchor holds on the final tree: bb-replay rebuilt against it, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the integration worktree: verified snapshot 20261208-195942-0edbac70 (browser 747b142 / engine bb94846, dirty=false).

What remains of R7: the instrument half is closed -- the 197 Chrome-only SVG-internal boxes of the Group B census (TSPAN 103, TEXT 5, USE 14, PATH 30, RECT 24, POLYGON 13, G 6, CIRCLE 1, LINE 1, against 5 NCT-only) are now accounted as named coverage instead of divergence in every compare report. The underlying product gap is unchanged and stays where the census put it: the geometry provider has no text case (per the contract recorded in SvgCoverage, the painter paints no SVG text either), use targets NCT cannot evaluate (text targets; symbol targets, whose viewBox scaling is not implemented) produce no stable box, and an unpaired shape box is named coverage, not a comparison. Those are provider items, not instrument items; no section here claims them. Register fold-in in the same records commit: LED-61 (item 1.3) corrected to DONE -- section 256 closed it in block 1 and the row still read OPEN. Unadvised (no advisor consultation; no blocker rose to that bar).

Section 264 lands Group A item 1.7, the Slashdot residue (register LC-19, LC-21, LED-67), worked fixture-first against Chrome 158 through the controlled instrument, with the live page re-measured before and after each fix. Browser b608e89 (over the Stage 2 landings at 2a679fb, which took sections 262-263 while this tranche was being briefed -- the section here is 264 throughout, and the renumber is named rather than silent), engine a6af2cd; gates per landing (defaults + ParityChecks, explicit worktree paths).

- LED-67's #fhft displacement (fixed). Before: the footer nav measured (13, 7750.6) against Chrome's (636.2, 7754.5), dx -623, while every nav child matched. The nav is display:inline and wraps an inline ul whose items all float, so the ul's only line item is its end edge (16.2 wide, zero tall). The reduced fixture (a 100px float, the inline nav, the inline ul of floated items) reproduced it exactly: NCT placed the nav at the container's left edge (0) where Chrome places it after the float and the floated content (200). Mechanism: the breaker's float band and interval queries took their height from the line's first item and the running item heights -- zero for an edge-only line -- and a zero-height band overlaps no float, so no float intruded. A line box always contains the block strut, so the queries now take the strut height as their floor (LayoutRun computes the strut once and threads it through LayoutAroundFloats into the breaker's band search and per-item interval query; the float-placement probe and the line-clamp first layout pass the same floor). After: the fixture is exact and the live nav reads dx +0.2.

- LC-19's poll (fixed). The register's 20-vs-530 containment figure does not reproduce on the current page -- the poll article now diverges the other way (+19.5) -- and the live mechanism is a phantom first line inside the form: the form's run opens with two hidden inputs and whitespace before the first label, and label 1 sat one line-height below the form's top in NCT, at the top in Chrome. Two defects in the hidden-control machinery, both fixture-isolated (the poll shape needed the ambient line-height: with line-height normal there is no phantom; with an inherited factor of 1.5 the phantom is exactly the specified height, 19.5). (a) The align pass withheld the strut from a line whose items are all hidden controls but still applied the specified line-height floor to it; the floor is void-exempt now, as the strut already was. (b) Hidden controls were not transparent to white-space collapsing: a space after a hidden input rode it as hang, counted as line width, and -- before a full-width inline-block label -- forced the wrap that made the phantom line visible, and in a plain arm pushed the first real item 3.2px off the line edge where Chrome trims the space as line-leading. FlushPendingSpace's collapse probe now looks past hidden items exactly as it already looked past positioned markers (section 260), and a space with no real predecessor is dropped. After: the live poll form matches Chrome (form dh 0.0, was +19.5; the labels' own boxes were always right), and the srandblock third item's bold/small extra-line deltas from the same pre-fix runs (+19.5 each) are absent after (item and link at dh 0.0).

- LC-19's body iframe (fixed). The live body iframe measured 300x150 in NCT against 1x1 in Chrome and is script-inserted, so the static page carries no sizing for it. Fixture arms separated the paths: attribute, style, dynamic setAttribute (before and after insertion) all sized correctly in NCT; only IDL property assignment (iframe.width = 1) did not -- it wrote an own property on the JS wrapper and the layout never saw it. HTMLIFrameElement now carries width/height accessors reflecting the content attributes, in the established GetId/SetId shape. Companion: Chrome gives an unstyled iframe a default 2px inset border per side (attribute 10 measures 14; border:0 removes it exactly), which the UA sheet now carries; before, every unstyled iframe measured 4px small per dimension in NCT. Two standing pins encoded the old model and were corrected to their fixtures' own Chrome measures, named here: Checks section 78's iframe box 200x100 -> 204x104 (verified through the instrument for that construction) and ParityChecks' iframe leaf 200x80 -> 204x84.

- LC-21 and the down-page drift (PARTIAL, with the mechanism map redrawn). The drift is step-shaped, not cumulative: the poll step (+19.5) and the footer step were its named instances and both are fixed above. Repeat live compares in this tranche also showed the article offsets swinging +539 and -632 between consecutive runs of the same build pair while the fixed mechanisms held in both -- ad content served differently to the two sequential loads, not a layout divergence -- so the live page's band share is not a usable drift instrument at that scale and no band figure is claimed for this landing. One stable remainder: the first article's pull-quote block (a display:block <i>) measures one line taller (+19.0) in every run, old build and new. Its text, extracted verbatim, wraps identically in both engines at every width and font arm tried (760-821px at 13/15/16px), so the divergence needs live context the reduction strips; the page's real font stack is the standing candidate, the font-measurement family that already carries section 257's Arabic remainder. It stays open under LC-21 on that evidence.

- Observation, not a 1.7 item: #bottomadtable (dx -442 in every run, NCT 14x14 at the container's left against Chrome's 10x10 centred) reduces to two table mechanisms, fixture-proven. Auto margins on a shrink-to-fit table are not resolved (a fixed-width block control in the same fixture centres correctly), and the collapsing border model's table geometry is not implemented: in collapse mode Chrome ignores the table's padding outright (a collapsed table with padding 10px measures grid-size exactly) and shares the table's border with the grid edge (a 3px border grows the grid by 3, half in / half out), where NCT applies the separate model (padding and border-spacing inset the grid; the separated arm matches Chrome exactly). Homed to the Group 3 table family alongside the HN footer-table item; no fix attempted here.

- Gates: Checks 3472 / 0 at production defaults (3467 baseline + section 264's 5), ParityChecks exit 0, Checks stderr empty. Gate history, stated plainly: the first Checks attempt died at section 78's iframe pin and the first ParityChecks run at its sibling leaf pin, both for the UA-border reason above; the pins were corrected to the fixtures' Chrome measures and the second attempts passed clean; neither known flake fired. Kevlar anchor holds on the final tree: bb-replay rebuilt, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-204648-6efd8337 (browser b608e89 / engine a6af2cd, dirty=false).

What remains of item 1.7: LC-19 is DONE -- both of its named observations are fixed at the mechanism and pinned at section 264. LC-21 and LED-67 stand PARTIAL: LED-67's headline displacement is fixed and pinned, and the residue both rows now carry is the single pull-quote extra-line case (isolated as above, font-measurement family) plus the bottomadtable table mechanisms homed to Group 3. Item 1.7's other named boundaries are untouched and keep their homes: SD3's shrink-to-fit wrap (Group 3), the abspos icon button +2/+1 (unchanged in this tranche's live runs), SD1's border-radius (Group 7). Register fold-in in the same records commit: LC-19 UNVERIFIED -> DONE, LC-21 OPEN -> PARTIAL, LED-67 OPEN -> PARTIAL, bases rewritten to this entry. Unadvised (no advisor consultation; no blocker rose to that bar).

Section 265 lands Group 2 item R1, multicolumn layout (register LED-68), worked fixture-first against Chrome 158 (the C:\dev\mc1 probe set, fixtures f1-f19) with the two open checks from the grounding resolved before implementation. Browser aa84ea1 (rebased onto the front-info landings at 8ebb060, which took no section; the section here is 265 throughout), engine b607b23; gates per landing (defaults + ParityChecks, explicit worktree paths).

- Open check 1 (fragment-union consumers): the host's GetBorderBoxRect (BrowserPageView) and the compare instrument's NCT dump both union all fragments per source node, so a block sliced across columns reports exactly the union rect Chrome reports for the fragmented element; the design relies on it and section 265 pins it (the split items' union boxes span both columns at the container's full balanced height).

- Open check 2 (inline multicol): Chrome probes f15/f16 show `columns` on a display:inline element is inert -- no blockification, the text flows as ordinary inline content -- so the implementation hooks only Block/InlineBlock boxes in the block-children path, which is where an inline box never arrives.

- Mechanism: strip + slice. A multicol container's children are laid out once by the ordinary block flow at the used column width (the strip), then SliceMulticol maps the strip into columns: the segment walk slices at the column height, snapping each break back to a line top or a break-inside:avoid fragment boundary, truncating top margins at breaks (the next segment starts at the next direct child's top when nothing is split -- capped at the next line top, since the half-leading gap between one line's fragments and the next line's top edge is inside the line). Splittable blocks clip per segment, their pieces keeping the box id so the union consumers above report Chrome's fragmented rect; text and marker fragments move whole with their line. A multicol container establishes a BFC and does not collapse through. The walk's line ranges are the raw scaffold line boxes, plumbed out of LayoutBlockChildren as a sixth return (a line record's own Bounds are its fragments' union, a half-leading below the line's top edge -- the section 259 distinction); wordless raw lines join the snap set on their own.

- Per property: column-count / column-width resolve by the CSS Multicol pseudo-algorithm (width alone derives the count by floor((W+gap)/(cw+gap)) and re-derives the used width; count alone divides; both take the smaller count). The `columns` shorthand expands in the cascade at all six shorthand sites (literal chain, pending-var list, expansion and candidates switches, wide-keyword list and switch); two values from one group or a percentage token invalidate it. column-gap: `normal` is 1em; a percentage resolves against the container's content width. A percentage column-width is invalid (Chrome drops the declaration; the box is not a multicol container) and is pinned as such. Balancing starts at ceil(strip / N) and holds there whenever the walk fits (Chrome's rule -- a shorter feasible split does not lower it); only an infeasible walk searches upward, and the search result is rounded up to the nearest fragment bottom within a hair, because the search converges ~1e-9 below the true boundary and left there the slice's fit test shifts the boundary line a column over. column-fill:balance (the default) against a definite height slices at that height and overflows into further columns; column-fill:auto with a definite height fills sequentially the same way; column-fill:auto with an auto height is the one unsliced case (a single column, the box grows to the strip).

- Contract and dependents, before/after. The contract fixture (1124px, count 4, gap 32) is exact: 257px columns at 289px steps, height 100. usa.gov identifier list (live, paired compare, snapshot build b608e89/a6af2cd against the section 265 build): the UL measured 1124x88 in NCT against Chrome's 1124x24 before -- its items stacked full-width -- and 1124x24 after, its items at Chrome's exact boxes (257 wide at 289 steps: x 78 / 367 / 656 in both engines). LOC footer list (live, same pairing): the UL measured 879x216 against Chrome's 879x72 before and 879x72 after, its nine items moving from a single full-width stack (x 20, width 879) to Chrome's three columns (x 20 / 323.7 / 627.3, width 271.7, exact). Both pages carry large unrelated divergences above the footer (their document heights differ by thousands of px), so the lists' absolute y positions differ while their own boxes and their items' relative geometry match Chrome exactly; no page-level band figure is claimed for this landing.

- Gates: Checks 3490 / 0 at production defaults (3472 baseline + section 265's 18), ParityChecks exit 0. Gate history, stated plainly: the section's own fixture caught three implementation defects on the way (a fixture-side cssText misuse, corrected to a property assignment; the line-range and margin-skip defects above; the balance rounding) and the known intermittents fired repeatedly during the tranche's runs (the AbortSignal.timeout wall-clock flake at Program.cs:1057 four times, the standing "Collection was modified" enumeration exception once) -- every failed attempt is attributable to one of those two signatures or to a section 265 pin under correction, and the final two full runs (pre- and post-rebase trees) are both clean at 3490 / 0, first-attempt on the gated code. Kevlar anchor holds on the final tree: bb-replay rebuilt, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261208-223330-3105299f (browser aa84ea1 / engine b607b23, dirty=false).

What remains of R1: LED-68 is DONE. Named remainders, recorded not built: column-span:all (Chrome's measure exists in the probe set -- f11, a spanner at (0,40,400,30) in a 110-tall container -- but the register contract does not require it and no proven dependent uses it); nested multicol containers, floats and absolutely-positioned descendants inside multicol, and intrinsic (min/max-content) sizing of multicol containers are unchanged from before this tranche. LED-69 and LED-70 stay investigations with their recorded bases: the MDN sidebar, usa.gov cards and LOC tiles were not proven multicol dependents -- the proven dependents were the two lists above, and both are closed by this landing. Register fold-in in the same records commit: LED-68 OPEN -> DONE, basis rewritten to this entry. Unadvised (no advisor consultation; no blocker rose to that bar).

Section 266 lands Stage 3's first CSSOM block, queue item 8.1 (constructable stylesheets: the CSSStyleSheet constructor and the replace surface), worked as the ruled subagent/workflow TRIAL through a Muse Code session under the adopted supervised-execution workflow: session 033bf618, :unrestricted, in its own worktree from 2a679fb, launched under the user's scoped go-ahead for the Stage 2 launch pattern. The session proposed; its candidate commit (822881f) was verified against its exported session record before integration (the record shows exactly one git add of the two claimed files and exactly one commit; no push, no merge, no publish, no snapshot refresh; three named read-only children -- census, spec, verifier -- spawned under two workflow invocations, every run on muse-spark-1.3, neither the silent-model-fallback nor the general-purpose trap; the lead's 258 tool batches match the stop-report's census tool for tool) and was integrated by Kavi under the block-end push rule. Integration renumbering, named here rather than silent: the candidate pinned section 264, but main had since landed section 264 (block 6) and section 265 (multicolumn), so the candidate's section is renumbered at integration -- 264 to 266 -- throughout the checks (the S264/B264/view264/WaitFor264 helper family and the __*264 script globals to their 266 forms, the "264:" check messages, the section header and skip line) and the two DomBindings comments. Probe counts verify the scope: Program.cs carried 131 lines containing "264" before the pass (25 of main's own + 106 of the candidate's) and 25 after, with 106 lines at "266"; DomBindings.cs 3 before (1 of main's + 2 of the candidate's) and 1 after, with 2 at "266"; main's own identifiers (M264, s264, SlashdotResidue264Fetcher) are untouched. The cherry-pick applied cleanly -- no conflicts -- and the landed code commit (58cfb9e) is the candidate's tree with only the renumber applied.

- What is built (ED CSSOM-1, living draft). The constructor with CSSStyleSheetInit runs the create-a-constructed-CSSStyleSheet steps (6.1/6.1.2): location and stylesheet base URL from the document base URL / baseURL init, media through create-a-MediaList (a string used directly, a MediaList copied by text, anything else stringified), disabled as a boolean; a non-dictionary init and a call without new both throw TypeError, null/undefined init builds the defaults. replace() returns a native promise resolving to the sheet itself; replace and replaceSync both parse the contents, strip @import, install, and clear the in-flight flag, with the measured Chrome 158 ordering (every call resolves, last write wins); the refusals are implemented (replace on a non-sheet rejects NotAllowedError, unbound replaceSync throws TypeError on the brand, zero-arg replaceSync throws TypeError). The reading surface (6.1.1/6.1.2/6.4.1/6.4.2/4.4/2.1): the StyleSheet base (type, href, null owner/parent/title, SameObject media with PutForwards, disabled), the live SameObject cssRules list, CSSRule (cssText with a no-op setter, type, parentRule, parentStyleSheet, the eight historical constants on constructor and prototype), CSSRuleList and MediaList with their indexed/item surfaces; serialization follows the ED (style/media/supports/keyframes shapes, from/to normalized to 0%/100%, ED 2.1 quoted url()). The rule subclasses (Style/Media/Supports/FontFace/Page/Keyframes/Keyframe/Namespace) exist nominally -- constructor.name, instanceof and toStringTag fidelity -- and carry no members. Unknown and @charset rules are dropped at parse; @layer is dropped silently.

- The ED-vs-Chrome deviation, kept as built and named: ED 6.1.1 gives a constructed sheet's href as the document base URL; Chrome 158 returns null (the session probed it, even for adopted sheets). The implementation follows the ED and section 266 pins href === document.URL. Basis: the spec-library rule for this lane -- the living ED is normative where it and a /TR/ snapshot or a single engine's behaviour differ; Chrome is the outlier against the current spec text here, and the deviation is pinned so a future change to either side fails loudly rather than drifting.

- Boundary: nothing of 8.5 or 8.6 was taken -- no insertRule/deleteRule, no rules/addRule/removeRule, no document.styleSheets or link.sheet, no cascade application (constructed sheets do not yet affect layout or paint; adoption is 8.2) -- and no 8.6 piece proved inseparable (@import is stripped at parse and never reaches a refusal path). The engine fence held: DomBindings.cs + Program.cs only, the engine submodule untouched.

- Gates (integration figures, Kavi's own runs on the landed tree -- not the session's): Checks 3535 / 0 at production defaults (3490 baseline + section 266's 45; the section reads its full 45 ok lines and main's sections 264 and 265 stand intact at 5 and 18), ParityChecks exit 0. The companion regimes agree: frag-index-off 3535 / 0, and three-opt-out 3533 / 0 (that regime's own baseline is 3488; section 266 reads its full 45 there too). Gate history, stated plainly: the first defaults attempt died at ok 212 on the AbortSignal.timeout wall-clock flake at Program.cs:1057 -- signature-exact, the known flake, in section 21's territory long before section 266 executes -- and the re-run passed clean at 3535 / 0; both attempts are the record. The JavaScriptCore.dll staged in the Checks bin hashes to the sanctioned value.. Kevlar anchor holds on the final tree: bb-replay rebuilt against it, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the integration worktree: verified snapshot 20261208-233022-080f3c5f (browser 58cfb9e / engine b607b23, dirty=false).

What remains of item 8.1: the constructor/replace surface the item named is DONE -- the archive.org admission failure ("Can't find variable: CSSStyleSheet") is answered at the surface it named. Register fold-in in the same records commit: new row LED-121 records 8.1 DONE for this slice, its basis rewritten to this entry. The lane's remaining items keep their own homes and are untouched by this landing: 8.2 adoptedStyleSheets (a constructed sheet has no rendering effect until adoption exists), 8.3 slot distribution (T3-04, WPA-45, MBF-19, PTL-39), 8.4 shadow-DOM breadth, 8.5 link.sheet (LED-117), 8.6 stylesheet error semantics (LED-118). A named breadth remainder inside this slice: the rule subclasses carry no members -- selectorText, style and nested cssRules (a keyframes rule's child list) are unbuilt, and stay CSSOM-lane breadth under LED-121's basis. Unadvised (no advisor consultation; no blocker rose to that bar).

Section 268 fixes the deterministic member of the layout-compare intermittent exception class (register LC-69): the vertical-align: middle zero-height atomic. Source: the exception investigation of 2026-12-08, which separated the class's three signatures into two mechanisms -- an ungated document walk racing the page's script thread (signatures 1 and 2) and this one, a deterministic engine defect (signature 3). Two preserved field firings are this clause: fx-slashdot box203 (20x0, baseline 3.111) and a live rust-lang.org run box8 (80x0, baseline 6.551); both abort the whole compare run (exit 2, FailureReport incomplete). Blast radius of the class is abort-only: no corrupted parity data can be published from a firing. Engine 6bc3b58; browser dbfdae9; gates per landing (defaults + ParityChecks, explicit worktree paths).

- Mechanism. In DocumentLayout's atomic-inline construction, the plain path computes the item height as max(margin-box height, baseline), so the baseline is contained by construction. The vertical-align: middle branch then replaces the baseline with the synthetic middle baseline -- (margin-box height)/2 + xHeight/2 -- without re-applying that containment. For an atomic shorter than the x-height (about 7.16px at the default 16px font), and in the limit for a zero-height atomic (an empty inline-block; a replaced element at height 0 before its load completes), the item handed to the line builder is (width, 0, positive baseline), and LineBuilder's entry validation throws "Invalid or duplicate line item" on the baseline clause (baseline outside [0, Height]). The investigation's reduction is deterministic (1/1): a float, a paragraph, and an empty 80px inline-block under vertical-align: middle throw at baseline 3.578125 = xHeight 7.15625/2; removing middle or giving the span content lays out clean; removing the float still fires.

- The fix (engine, one statement). Immediately after the middle branch assigns the synthetic baseline, the containment is re-applied: ibHeight = Math.Max(ibHeight, ibBaseline) -- the same expression the plain path already uses, so the middle branch's geometry is unchanged wherever the atomic is at least x-height tall (the section 210 cases, 48px and 30px atomics, are arithmetically unaffected, and section 210's pins stand unmoved). The LineBuilder validator is untouched: it keeps catching real defects; this change stops the engine from manufacturing the invalid shape. The item's box grows to contain its baseline, which is also what the geometry requires -- the middle-aligned atomic's baseline sits xHeight/2 above the line's middle, and a zero-height box cannot contain a positive baseline.

- Defence-in-depth candidate, assessed and left. The investigation also named ApplyLineHeight (DocumentLayout.cs) passing a positive baseline through unchanged when the measured height is 0. Assessed from the code: it cannot produce the invalid shape. All five call sites pass only ITextMeasurer.Measure results; the measurer contract (engine TextMeasurement.cs) requires finite, nonnegative sizes with 0 <= Baseline <= Size.Height, so a zero height forces a zero baseline; the sole production implementation (HarfBuzzTextMeasurer) returns height = round(ascent) + round(descent) + round(gap) >= ascent = baseline, with height 0 only when every metric is 0 (baseline 0). The passthrough can therefore only emit (0, 0) or (0, null), both valid; the height > 0 branch clamps the baseline into the box, and StrutFrom clamps likewise. The observed signature-3 items were atomic-path box ids, never text fragments. No change made; if a second measurer implementation ever appears, this assessment must be revisited.

- Pins (section 268, 4 checks). The family page (Va268Fetcher): an empty 80px inline-block under vertical-align: middle, a baseline-aligned empty control, and a 6px middle-aligned inline-block. Chrome 158 measures (headless rect dump, 2026-12-08): every paragraph 18 tall (the 16px strut), line baseline 14 below the paragraph top, xHeight/2 = 3.578 -- cross-checking the engine's 3.578125 exactly. The empty middle span's top sits 10.422 below its paragraph's top (14 - 3.578); the baseline-aligned control's top sits at 14; the 6px span's top at 7.422 (14 - 3.578 - 3). The pins assert the paragraph heights (18), the zero height and 80 width of the empty atomic, and the three offsets, all at the standing 0.6 tolerance. The investigation fixture's four arms (base, no-float, no-middle, with-content) all complete under the fixed build; the only out-of-tolerance element in every arm is BODY, with clientDelta exactly 0 and the standing layoutRect-origin artifact (8,16) that the investigation's own non-throwing arms also show -- not related to this fix. A replaced-element member of the family is covered by mechanism, not by a pin: the construction and branch are identical for replaced atomics, the live rust-lang firing was a pending-load height-0 img, and the Checks harness fetcher resolves immediately, so that state is not deterministically reproducible in Checks. A separate pre-existing divergence the probes exposed is recorded, not fixed here: a src-less or failed img sizes about 150 tall in NCT where Chrome gives height 0 (dw +64 / dh +134 on a missing-src probe) -- replaced-element default sizing, its own item when a tranche takes it.

- Gates: Checks 3539 / 0 at production defaults (3535 baseline + section 268's 4), first attempt clean -- no known flake fired, the signature-1 enumeration exception did not fire in this run, and section 210's pins stand unmoved in the same run (the fix's arithmetic cannot move them: it bites only when the x-height exceeds the atomic's margin-box height). ParityChecks exit 0. Kevlar anchor holds on the final tree: bb-replay rebuilt against this worktree in a scratch copy (the standing copy references yt1, which another tranche is using), pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261209-001758-26793bd7 (browser dbfdae9 / engine 6bc3b58, dirty=false).

What remains of the exception class: signature 3 is DONE. Signatures 1 and 2 (the ungated BuildNctDump walk racing the script execution owner; the generation bracket converts only mutations completing between enumerations into the retried IncoherentCaptureException, so in-flight mutations escape as raw collection/dictionary exceptions) stay OPEN under the investigation's proposed fix, queued for the next free slot and deliberately not stacked on this tranche's gate: (a) take JsEngine.SyncRoot around the dump walk in the App's capture loop, and (b) treat the family's raw exceptions as retryable alongside IncoherentCaptureException in the compare driver, bounded by the existing three attempts. Register fold-in in the same records commit: new row LC-69 records the class with the split disposition (signature 3 DONE at section 268; signatures 1 and 2 OPEN). Unadvised (no advisor consultation; no blocker rose to that bar).

Section 269 closes the layout-compare intermittent exception class (register LC-69): signatures 1 and 2, the ungated live-document walks racing the page's script thread. Source: the exception investigation of 2026-12-08, which proved the mechanism from code and reproduced it in the field (live Wikipedia, the exact capture invocation: 6 of its 20 runs across two series aborted with the compare-incomplete escape). The fix is the investigation's proposal -- the capture path's walks take the engine gate, and the family's raw exceptions become retryable at the App's existing retry site -- with one correction the stack evidence forced: the field firings escape through the screenshot's paint walk, which runs before the compare walk in the headless flow, not through the compare walk itself. Browser a5f671b; engine unchanged at 6bc3b58; gates per landing.

- The defect. In the headless capture flow (App Program.RenderAsync) several walks enumerate the page's live document with no engine gate, while the page's script runs on a dedicated owner thread that self-wakes when timers come due and mutates the document under JsEngine.SyncRoot: LayoutCompare.BuildNctDump (Descendants, Children, the BrowserDocument wrapper store), BrowserPageView.RecordPicture and RenderPng (the painter's live reads, among them FieldsetLegendGap's Descendants over a fieldset's subtree), and the DebugInfo dumps (DomJson, DomDump, StylesDump, CaptureJson, ControlsJson, LinesJson -- Descendants enumerations and BuildPaths/DumpNode Children recursions). A timer firing mid-enumeration produces the family: "Collection was modified; enumeration operation may not execute", "Operations that change non-concurrent collections must have exclusive access", and "Node is not active in this document." BuildNctDump's generation bracket converts only mutations completing between enumerations into the retried IncoherentCaptureException, so in-flight mutations escaped raw and aborted the run (exit 2; the top-level handler reports every escape as "layout compare incomplete", whatever stage threw).

- The escape site, corrected by the stack. This tranche's first series gated BuildNctDump alone and still aborted (3 in 20, then 1 in 12 diagnostic runs). A diagnostic build printing the full exception (diagnostics reverted before landing) captured the firing stack: Program.RenderAsync -> BrowserPageView.RecordPicture -> FragmentPainter.Paint -> FieldsetLegendGap -> BrowserDocument.Descendants, List<T>.Enumerator.MoveNext throwing "Collection was modified". The screenshot is recorded before the compare block runs, so a paint-walk firing pre-empts the compare entirely -- in the diagnostic abort the gated compare walk was never reached (its gate-acquisition trace is absent from that run's stderr and present in a clean run's, engine present, gate object held). The investigation indicted the compare walk from the message text alone, the App printing only the message; both walks carried the identical defect, and the record now names the proven site.

- The gate (mechanism). BrowserPageView gains WithEngineGate<T>: it captures the view's current page context once and runs the delegate under context.JsEngine.SyncRoot when an engine exists, directly otherwise -- the acquisition idiom Relayout and Paint already use, factored once. BuildNctDump, RecordPicture and RenderPng each delegate to a Core body inside it, and the six DebugInfo dumps wrap the same way, so every live-document enumeration in the capture/tooling surface is mutually excluded with script execution by construction. The interactive Paint already held the gate and is untouched. Named cost, accepted: a WHATWG-class walk now holds the gate for its duration, delaying the captured page's due timers; a capture chooses a delayed timer over a torn document.

- The retry (defence). BrowserPageView.IsDocumentWalkRace classifies the family by type and message: an InvalidOperationException whose message starts with "Collection was modified" or "Operations that change non-concurrent collections", or an ArgumentException whose message is exactly "Node is not active in this document." The App's compare loop gains a second catch on that classifier under the same attempt < 2 bound -- the same three attempts as the bracket's own failure, no new retry loop. The screenshot and the dumps have no retry site; the gate is their protection, and a firing there would still abort honestly rather than be swallowed.

- Pins (section 269, 9 checks). Gate acquisition is a threading property and is not pinnable as such; pinned instead: the classifier on six cases -- a REAL caught List<int> enumerator exception ("Collection was modified") classifies true; the dictionary-corruption message true; the stale-node ArgumentException (exact message) true; an unrelated InvalidOperationException false; the stale-node message with a suffix false (exact match, not a prefix); a plain Exception carrying the enumerator message false (the type gate matters, because unrelated code can produce the same words) -- and the plumbing on a live view: WithEngineGate returns the delegate's value with no page loaded; a delegate exception propagates unwrapped (the same instance); and on a navigated page with an engine (Gate269Fetcher, a trivial page with an inline script) the gated delegate observes the live document. The App-side retry loop itself is not exercised from Checks (Checks does not reference the App project), so the retry's proof is the live series below, recorded plainly.

- Live series (the reproduction, inverted). The investigation's loop and argument set exactly, this tranche's own build, live https://en.wikipedia.org/, the rig under concurrent load from the 1.6 tranche throughout. Gated-compare-only build: 3 aborts in 20 runs and 1 in 12 diagnostic runs, each the raw "Collection was modified" escape. Final build: 20 of 20 runs completed their compares, and a 10-run confirmation series on the final tree (after the DebugInfo wraps) went 10 of 10 -- 0 aborts in 30 runs. (Exit 1 is this invocation's completed-with-differences verdict; the investigation's non-abort runs exit identically.) Against the investigation's 6 aborts in 20 on the ungated snapshot build, the firing rate collapsed to zero on the evidence of 30 consecutive clean runs.

- Gates: Checks 3548 / 0 at production defaults (3539 baseline + section 269's 9), first attempt clean in all three regimes -- three-opt-out 3546 / 0 (the two-line delta is section 7's pump suite running its alternate form under the opt-outs, accounted line by line) and frag-index-0 3548 / 0. No family firing inside the Checks process in any regime: the single "Collection was modified" match in each output is section 269's own pin text. ParityChecks exit 0. Kevlar anchor holds on the final tree: bb-replay rebuilt against this worktree in a scratch copy, pass done, 0 diagnostics, settled at 1315 elements -- identical. (The replay copy's first two runs reported 1 diagnostic and an empty settle because its bin lacked the staged JavaScriptCore.dll, so no engine ever started; proven a staging omission in the scratch copy -- the sanctioned-hash natives staged in, the anchor then held, and the previous tranche's replay binary settled 1315 / 0 under the same conditions -- not a product behaviour.) Refresh-shortcuts from the worktree: verified snapshot 20261209-012747-fc8cdb16 (browser a5f671b / engine 6bc3b58, dirty=false). Register fold-in in the same records commit: LC-69 PARTIAL -> DONE (signature 3 at section 268; signatures 1-2 here, on the live-series evidence). Unadvised (no advisor consultation; no blocker rose to that bar).

Section 267 lands Group A item 1.6, the Gutenberg long tail (register LED-66, the register's only 1.6 entry), worked fixture-first against Chrome 158 in worktree C:\dev\nct-yt1 from main bc5a5ef. (Landing note: the LC-69 tranche landed sections 268-269 and engine 6bc3b58 while this tranche was in flight; this work was rebased onto browser d28c712 / engine 6bc3b58 before pushing -- engine rebase clean, the browser rebase's only conflict the submodule pointer -- and re-gated on the combined tree, figures below. Section 267 was free throughout; LC-69's closure of the layout-compare exception class is recorded at sections 268-269, and this tranche's gate history below predates it.) Grounding: the recon named three threads (header-dropdown wrap, category-grid basis, sponsor-band items) under the verdict "no single named mechanism left", and section 257 named a fourth -- a container-level one-line gain on the full Wikipedia main-page replica, homed to this long tail. A fresh live compare of gutenberg.org on the section 266 build (browser 58cfb9e / engine b607b23, 1280x800, settle stable, the Chrome 158 UA pinned for both engines) measured 334 paired boxes, 130 within 1px, 295 within the 8px band, median edge 2.79 -- already improved from the section 228 census (287 within band, median 5.23) by the sections between. The 39 out-of-band boxes formed four clusters; fixture reduction isolated five mechanisms in the Gutenberg residue and a sixth in the replica thread, all in DocumentLayout.cs. Engine commit and browser commit per the landing record below.

- M1, flex and grid runs sized text at the font's natural height. LayoutRun takes the container's effective line-height from its caller; block flow threads it, but LayoutFlexChildren and LayoutGridChildren never received it, so their runs passed lineHeight: null and a text run in a flex or grid item sized at the font's natural line height instead of the used line-height. Fixture: a flex row at 17.6px stood 21.0 tall at line-height 1.0, 1.5, 1.6 and 2.0 alike in NCT, against Chrome's 17.6 / 26.4 / 28.14 / 35.2 tracking the property; the block control and the line-height:normal control agreed in both engines. Fix: both functions take the effective line-height from LayoutBoxCore and thread it into every inner LayoutRun/LayoutBox call (flex out-of-flow probes, the column run measure, the placement run, item boxes, stretch relayouts; the grid natural path, the stacked path, item boxes, stretch relayout). Live dependents: the category-grid tiles (330x65.6 against Chrome's 330x71.0) and the donate, social and info-box flex text heights.

- M3, flex-basis ignored box-sizing. The basis branch used the resolved length directly as the border-box main size; under content-box sizing Chrome adds the main-axis padding and border. Fixture: flex:0 0 280px with 20px padding and a 1px border measured 322 in Chrome, 280 in NCT; under border-box both read 280. Fix: a content-box basis gains the main-axis padding and border edges, mirroring the adjacent width/height branches. The live homepage's global border-box reset made the live tiles exact on this axis, so the recon's "category-grid basis" thread closes on the reduced fixture for the basis mechanism and on M1 for the live tile heights.

- M4, hidden form controls leaked collapsible spaces into intrinsic measurement. A display:none control contributes no box in layout, but the intrinsic walks (MaxContentOuterCore, InlineInfo, InlineMinWidth) treated a hidden input as inline content, resetting the pending-space state so each neighbouring collapsible space was added as a real space. Fixture: a form as a flex item holding whitespace, two hidden inputs and a 74px image measured 82.89 in NCT against Chrome's 74.00 -- the excess is two space advances; the image-only and no-whitespace controls agreed in both engines. Fix: all three walks skip ControlKind.Hidden nodes, the same signal LayoutRun's hidden-item handling uses. Live dependent: the header donate form and its container, +9.4 wide.

- M5, positioned shrink-to-fit ignored the positioned offsets in the available width. The shrink-to-fit branch computed FitContent(cbWidth - margins); Chrome's available width for an absolutely positioned box is the containing block minus the resolved left and right offsets, so a panel parked at left:-9999px gets its full preferred width. Fixture: a min-width:200px panel in a 90px containing block measured 200 wide in NCT with its long link wrapped (52 tall), against Chrome's 204.67 with the link on one line (36); the left:0 and wide-containing-block controls agreed in both engines, and a bold-text measure control refuted a text-measurement cause (204.67 in both). Fix: for absolute/fixed boxes the available width is reduced by the resolved left and right offsets before FitContent. Live dependents: the header dropdown panel (200x332 against Chrome's 206x308 class) and its seven links.

- M6, flex containers reported no baseline. LayoutFlexChildren returned only height and fragments, so a flex container used as an inline-block fell back to its bottom margin edge as its baseline, and a strut's below-baseline extent inflated the enclosing line. Fixture: a wrap over an inline-block over a flex container with a tall item and text measured 100.00 in Chrome, 107.80 in NCT -- the +7.8 is exactly the strut's descent below the flex item's last-line baseline; plain-block arms agreed. Fix: LayoutFlexChildren also returns first/last baselines, computed from the placed items' own baselines at their final positions (relative-offset shifts and stretch relayouts included), and LayoutBoxCore adopts them for flex and grid dispatches (grid returns none -- the status quo, no 1.6 evidence). Live dependents: both .library rails (+7.4/+7.8 high) and every box riding below them. Two boundaries are named, not built: grid containers still report no baseline, and one opposite-sign arm -- an inline-block whose scroller child holds text directly, where Chrome uses the bottom edge and NCT the scroller's internal line -- diverges the other way; both are recorded here as boundaries of the baseline rules, not 1.6 items.

- M7, the replica thread: the collapsing border model charged the table's own padding and border-spacing. On the replica the section 257 gain stood at +28.86 on the section 266 build, unchanged by M1/M3-M6; a subtree bisect located the whole excess in one box, the POTD table #mwKA (border-collapse:collapse; padding:0.9em), +34.8 -- its tbody started 16.7 low inside the table, sat 16.4 above the table's bottom edge, and its two rows stood 2px apart (the rest of the container's figure was that table riding inside its ancestors; mp-bottom's own -5.8 runs the other way and was masked by it). Chrome measures a collapsed table at exactly its grid size: the table's own padding is not part of the table box and border-spacing does not exist in the collapsing model. Fixture: collapse + 20px padding -- Chrome 100x100 with the grid at the border edge, NCT 144 with the grid inset 22; the separated-model control reads 144 in both engines, grid inset 22; two collapsed rows stand 50 apart in Chrome, 52 in NCT. Fix: under border-collapse:collapse the grid is laid out from the border edge across the border box's inner width (LayoutBoxCore's table branch), the generic height composition's padding term comes off the table's natural height, border-spacing resolves to zero in LayoutTableChildren and TableIntrinsicWidths, and the intrinsic walks add only the border edges to a collapsed table's measure. Border conflict resolution between cells is still not modelled, and the engine note now says so; a specified height on a collapsed, padded table still composes generically -- no fixture evidence covers that corner. After the fix the fixture passes at the 1px tolerance in full, and the replica's #mw-content-text reads -5.94 -- inside the band; the residue is the sum of the subtree's other standing divergences (mp-bottom's -5.8 among them), not this mechanism. The replica's remaining out-of-band boxes (86, from 1497) are the page's other standing divergences, outside item 1.6.

- Re-homed, not fixed: the shelf title's width. span.pgx-shelf-title measures +5.17 wide in NCT, exactly -0.02em x 21.6px x 12 characters: letter-spacing is not implemented anywhere in the text pipeline -- the measurer seam carries no spacing parameter and no LetterSpacing value reaches layout -- and word-spacing is in the same state by the same evidence. That is a feature gap, not a measurement defect; it leaves 1.6 with this fixture evidence, homed to Group 7's text/paint remainders in the register fold-in below. The "sponsor-band" phrase in the recon names no distinct band in the current live residue: its referents are the library rails (M6), the info-box and donate heights (M1) and the donate form (M4), and the disposition states that mapping rather than leaving the phrase standing.

- Pins and gates. Section 267 carries 20 checks (M1 x7, M3 x2, M4 x2, M5 x3, M6 x3, M7 x3), each a fixture page served to BrowserPageView with Chrome-measured expectations; every mechanism fixture also passes the layout-compare instrument at the 1px tolerance on the fixed build. Live gutenberg.org after the fixes, two runs with identical counts: 334 paired, 305 within 1px, 334 within the 8px band, median edge 0.29 -- the long tail's 39 out-of-band boxes are gone, and what remains inside the band is the font-measurement family's standing sub-2px noise plus the re-homed letter-spacing width. Gates on the final combined tree (this tranche's work rebased onto d28c712 / engine 6bc3b58), Kavi's own runs: Checks 3568 / 0 at production defaults (the LC-69 tree's 3548 + section 267's 20), three-opt-out 3566 / 0, frag-index-0 3568 / 0, ParityChecks exit 0 -- all first attempts. Gate history on this tranche's own tree before the rebase, stated plainly: the final pre-rebase tree gated clean at defaults 3555 / 0, three-opt-out 3553 / 0, frag-index-0 3555 / 0, ParityChecks exit 0, all first attempts; the engine-only tree (M1, M3-M6) gated clean (defaults 3535 / 0, three-opt-out 3533 / 0, ParityChecks 0) with frag-index-0 dying once at ok 212 on the known AbortSignal.timeout wall-clock flake at Program.cs:1057 and passing on re-run; the 17-check tree's first defaults run stalled at ok 27 -- every thread in a synchronization wait, CPU frozen, killed after ten minutes, in the same early territory as the ok 27 / ok 212 flake deaths -- and its re-run passed 3552 / 0 with the companion regimes clean at 3550 / 0 and 3552 / 0. Neither anomaly is attributable to this tranche's code (the engine changes were already proven green, and section 267's checks execute at the end of the run, long past both stall points). Kevlar anchor holds: bb-replay rebuilt against the final tree, pass done, 0 diagnostics, settled at 1315 elements -- identical. Refresh-shortcuts from the worktree: verified snapshot 20261209-015058-bf367a9b (browser c9f1f5f / engine 0b3c4b2, dirty=false).

What remains of item 1.6: LED-66 is DONE -- every thread it and the recon named is fixed at the mechanism and pinned (dropdown wrap by M5, category-grid basis by M3 on the fixture and M1 on the live tiles, the sponsor-band referents by M6/M1/M4, the replica's one-line gain by M7), except the shelf title's letter-spacing width, which leaves as a named feature gap homed to Group 7 (letter-spacing and word-spacing unimplemented in the text pipeline; fixture evidence in this entry). Named boundaries recorded, not built: grid-container baselines unreported, the opposite-sign scroller-baseline arm, border conflict resolution in the collapsing model, and the specified-height collapsed-table corner. Register fold-in in the same records commit: LED-66 OPEN -> DONE, basis rewritten to this entry, and a new Group 7 row for the letter-spacing gap (LED-122). Unadvised (no advisor consultation; no blocker rose to that bar).

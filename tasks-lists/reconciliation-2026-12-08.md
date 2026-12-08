# Tasks-lists reconciliation -- 2026-12-08 (Leg 1)

This file is the reconciliation record for the whole tasks-lists/
directory. It was produced by going through every file item by item
against the current record and assigning each item a disposition
with evidence. Leg 2 (an advisor review of this reconciliation) is
a separate step and is not pre-empted here; this leg stands on the
records alone.

## Basis

- tasks-lists/youtube-capability-programme.md (the capability
  ledger) through section 255 -- code 0a4c0e4, records 7b52f0d.
- proj-mgmt/investigations.md (h) simple-first census, (i) user
  leads, (j) Group B census including the correction-block
  addendum, (k) Tom's Hardware diagnosis.
- front-info/measurements.json runs: generalisation-gate,
  group-a-acceptance, group-a-followups, group-a-residue,
  group-b-census, group-b-corrections (all 2026-12-07/08).
- The git history of browser main through 7b52f0d (500 commits
  surveyed), proj-mgmt/status.md (2026-12-05), proj-mgmt/facts.md,
  proj-mgmt/capability-map.md.
- The stage ladder used for ordering (Stage 2 in flight; Stage 3
  CSSOM lane; Stage 4 feasibility; Stage 5 measured concurrency)
  and the follow-on control-family pilot series are the user's
  settled directives recorded in the Muse Code workflow directory
  (2026-12-08), NOT in the repo record; they are named here as an
  ordering basis so the record does not pretend a repo source.

## Method

Dispositions: DONE (landing commit and/or Checks section named),
SUPERSEDED (the later record that replaced it named), PARTIAL
(exact remainder stated), OPEN (stands as written), UNVERIFIED
(no disposition could be evidenced from the records -- never
guessed). No item was silently dropped and no item's wording was
silently rewritten: every file keeps its original text and gains
only a dated reconciliation header at its head. Where a listed
form no longer matches reality, the FORM DRIFT section below says
so and states the current form.

## Counts by file (entries as counted item by item)

| File | DONE | PARTIAL | OPEN | SUPERSEDED | UNVERIFIED | Total |
|---|---|---|---|---|---|---|
| browser-priority-backlog.md | 1 | 8 | 2 | 0 | 0 | 11 |
| priority-task-lists.md | 38 | 7 | 7 | 1 | 0 | 53 |
| priority-programme-record.md | 25 | 6 | 2 | 3 | 0 | 36 |
| tasks-12-4.txt | 1 | 2 | 0 | 0 | 6 | 9 |
| tier3-priority-slices.md | 8 | 5 | 2 | 1 | 0 | 16 |
| major-browser-feature-programmes.md | 9 | 18 | 6 | 0 | 1 | 34 |
| web-platform-api-programme.md | 29 | 24 | 2 | 0 | 0 | 55 |
| javascript-module-scripts.md | 11 | 8 | 1 | 2 | 1 | 23 |
| page-work-model.md | 3 | 8 | 17 | 0 | 1 | 29 |
| page-work-scheduler.md | 21 | 2 | 0 | 1 | 0 | 24 |
| responsiveness.md | 13 | 3 | 8 | 2 | 0 | 26 |
| layout-compare.md | 38 | 9 | 10 | 7 | 4 | 68 |
| scrolling-and-paint-performance.md | 23 | 7 | 4 | 1 | 3 | 38 |
| youtube-capability-programme.md | 38 | 17 | 41 | 3 | 9 | 108 |
| TOTAL | 258 | 124 | 102 | 19 | 27 | 530 |

Notes on the counts: entry granularity differs by file (a Priority
section, a checkbox, a ledger bullet), so the totals are a census
of listed items, not a progress percentage. Two of the backlog's
OPEN entries are standing rules/procedure, not work. The ledger's
counts cover only items carrying an open/remainder/standing marker
plus its major arcs; items the ledger itself closed at their own
entry were not re-dispositioned. Current gate state at the
reconciliation point: Checks 3373 / 0, ParityChecks exit 0
(section 255 landing, 0a4c0e4 / records 7b52f0d); kevlar anchor
1315 elements / 0 diagnostics.

## The ordered open residue

Ordered inside the existing strategy: simple-first (Group A
generalisation completes the stage before complexity), staged
tolerance bands declared in advance (foundation band 8px still in
force), the stage ladder, R1-multicolumn as the largest single
item with its fixture contract, Group B corrections continuing in
census order, and the pre-approved control-family pilot series.
Every OPEN and PARTIAL item from the passes appears below.

### Group 1 -- Close the simple-first stage (Group A)

The stage acceptance criterion itself is OPEN: after the follow-ups
and residue blocks, 5 of 8 Group A sites stand at or near the
foundation band and the stage remains open on exactly items
1.1-1.5 (ledger step-9 residue entry).

- 1.1 S9-5 general control-metrics calibration: the buttons family
  closed by section 255; the general tranche is still owed
  (carried as Group B R8; see also Group 9).
- 1.2 W9-2 riders (section 230): the #mp-itn single-link wrap is
  characterized but not isolated (a ~3px available-width band;
  every isolated replica agrees with Chrome); the .hlist
  distribution and ~2.1px trailing-separator centring offset; the
  flex/grid-item height vs overflowing floated descendant
  observation (BFC float containment in flex/grid items).
- 1.3 Section 231 remainder: true in-flow block-in-inline
  splitting (CSS 2.1 section 9.2.1.1) is not built; fixture s93k
  stands as its evidence.
- 1.4 Quirks-mode UA-margin root chain: characterized and NOT
  fixed; the absorption fix was built, gated and withdrawn; the
  proper fix needs margin-origin tracking in the cascade.
- 1.5 S9-4 remainders: text-indent hanging/each-line keywords
  unsupported, RTL indent not implemented, percentage basis is the
  block's own content width (section 232); static position after a
  trailing collapsible space keeps a +4.79 advance, in-band
  (section 234); lines after a cleared line are not re-broken at
  the cleared width, and positioned registrations after a clearing
  break keep unshifted tops (section 233).
- 1.6 Gutenberg long tail after section 228: header-dropdown
  wrap, category-grid basis, sponsor-band items -- "no single
  named mechanism left", not reduced in the residue block.
- 1.7 Slashdot residue: the #fhft footer nav dx -623 is not yet
  reduced; the sponsored-article interior dy class (ntv article
  disclaimer/byline) stands; the standing down-page line-metrics
  drift (dy to -430) recorded in layout-compare.md is unclosed.

### Group 2 -- R1-multicolumn tranche (largest single item)

Fixture contract recorded in the ledger's Group B correction-block
entry: column-count 4 / 1124px container / 32px gap gives 257px
columns at 289px steps; the column-width count formula; the
balancing rule.

- 2.1 CSS multi-column layout itself: not implemented at all;
  stands as its own tranche (investigation (j) addendum R1(a)).
- 2.2 Dependents: MDN sidebar construction unreduced; usa.gov
  card list (dh +2126) unreduced; the usa.gov identifier list and
  loc.gov footer columns carry the multicolumn signature.
- 2.3 loc.gov tile section (ul 12,888 NCT vs 915 Chrome) did not
  reduce; its rules are not in base.css under the trending-items
  name (investigation (j) addendum R1(b)).

### Group 3 -- Group B continuation, census order

- 3.1 R3 mozilla.org mechanism classification: unchanged and
  extreme (20 paired / 421 Chrome-only / 261 NCT-only, median
  4984.74). NCT's early scripts throw (a TypeError on t.indexOf;
  window.Mozilla.gpcEnabled and window.Mozilla.Cookies.enabled
  read as undefined), consistent with initialization failing
  before content population; whether the server also varies the
  document by client was not separated. Mechanism unclassified
  beyond that evidence.
- 3.2 R3 census-stated remainders: loc.gov carousel clones and
  campaign modal; MDN popup halves; Commons #mf-content-links.
  usa.gov's USWDS accordion initialization joins R3 (banner +96,
  reclassified from R2: Chrome's collapsed state is
  script-produced and the init does not complete in NCT).
- 3.3 R2 remainders: Apple flyouts (44px steps) and python.org
  #nojs (+48) are unfixtured; the census statements stand. (The
  [hidden] UA rule, plain visually-hidden forms and collapse
  handling all verify by fixture; Commons' share dissolved under
  section 250.)
- 3.4 R4 family D, not reduced in the correction block; census
  statements stand: cppreference main-table dy accumulation
  (-15 to -54 by row 3), weather.gov footer +32, rust-lang
  heading widths (dw -12..-34), python.org PRE 240 vs 120.
- 3.5 R6 flex distribution, not reduced; one datum added: flex
  items at flex: 0 0 25% with 1px borders read dw -2 (basis
  applied to the border box; Chrome sizes the content box),
  parked at section 251.
- 3.6 R8 live-page case: the census's gov.uk buttons at 57px in
  NCT against 38 in Chrome were NOT reproduced offline (the
  isolated gov.uk construction reads 38 = 38 before and after
  section 255); the +19 signature is two content lines, pointing
  at live-page context, likely the flex/button-group interplay
  of 3.5. R8 remains partially open on this case.
- 3.7 R9 table column distribution, not reduced: Commons tagline
  td 546/426 vs 588/384; adjacent to sections 219/223 as recorded.
- 3.8 R7 SVG internals in the dumps, accounted not fixed: 197 of
  1041 Chrome-only boxes are SVG internals (TSPAN 103, TEXT 5,
  USE 14, PATH 30, RECT 24, POLYGON 13, G 6, CIRCLE 1, LINE 1)
  against 5 NCT-only. The recorded recommendation: the compare
  instrument should report SVG-internal elements as a coverage
  class (text / use-shadow / shape) instead of layout divergence.
  No instrument change landed in the correction block. (A Stage 2
  session on this item is an ordering fact from the stage ladder,
  not a repo record.)

### Group 4 -- Tom's Hardware (k) remainders and sections 195-201/246-250 leftovers

- 4.1 (k) item 4, standing: why the consent framework's bundle
  base resolves to "undefined" under NCT (the bundles fetch from
  literal /undefined/ URLs and 404; with JS enabled the page's
  final state is the consent wall). Recorded as the next Tom's
  investigation's opening question; unproven and untouched.
- 4.2 Champagne selector EOF recovery: Chrome 158 auto-closes
  the unterminated string/bracket at end of input and returns
  no-match; NCT's parse throws "Unterminated attribute value".
  The fix belongs in the script-facing parse only, not the
  shared parser (section 247 correction).
- 4.3 Grid content-distribution track alignment: track offsets
  under justify-content / align-content values other than normal
  are unbuilt; NCT packs tracks at the start under non-normal
  values (sections 249/250, "What remains").
- 4.4 Section 195 remainder: grid auto-repeat
  (repeat(auto-fill/auto-fit, ...)) is a standing not-implemented
  diagnostic.
- 4.5 Section 200 remainder: indefinite-axis fraction sizing
  (content-sized) unchanged.
- 4.6 Section 196 adjacent finding, unowned at the bounded-
  correctness block close: static position of a no-inset
  positioned descendant of a flex/grid item from a measure-origin
  layout.
- 4.7 Section 197 remainder: collected @font-face / @keyframes
  conditions are not re-evaluated on viewport resize
  (collection-time evaluation stands).
- 4.8 K5 remainder: @import inside dynamic <style> stays
  unexpanded; the parser records and diagnoses such imports
  (section 191 covers collected sheets).

### Group 5 -- Script-host standing items

- 5.1 Section 245 remainder: name the exact throwing statement
  in skins.vector.js; this needs the module's execution
  instrumented and belongs to the JavaScript-host programme.
- 5.2 Section 250 divergence 1: Chrome fires DOMContentLoaded
  before a slow async script completes; NCT drains asyncs before
  the firing point (section 250e pins NCT's model).
- 5.3 Section 250 divergence 2: parser-inserted async module
  scripts take the deferred queue; HTML gives async modules
  async timing -- not separated.
- 5.4 window.onerror delivery: NOT BUILT on either the dynamic
  or the parser path (DS closing accounting).
- 5.5 Parser-script SRI: NOT BUILT (dynamic-script SRI is done,
  section 150).
- 5.6 Parser-script completion events: the initial-script load
  events gap of investigation (b) stands as a platform gap.
- 5.7 blob:/data: dynamic script URLs fail as resource failures
  (NOT BUILT, DS closing accounting); import maps absent;
  import-attribute/type distinctions not implemented (the Type
  slot is reserved only, DS4).
- 5.8 Cross-origin fetch() redirects unimplemented (section
  164D): the script-hop policy denies any cross-origin hop, the
  promise rejects and the target is never contacted; author
  headers through a cross-origin redirect are therefore unbuilt
  (the section 154 transport fixture confirmed the same-origin
  path only).
- 5.9 DS closing-accounting remainders: the inline-module
  load-delivery divergence (measured against headless Chrome,
  NOT corrected in DS4); the literal Promise.all-over-load-
  promises fixture (built, substance covered, no literal
  fixture); import.meta.url for dynamic inline modules stands
  as a conformance risk (synthetic key vs Chrome's document URL).
- 5.10 Module-programme verification remainders
  (javascript-module-scripts.md): Checks fixtures for the
  missing-export and syntax-error cases exist at spike level
  only; the section 3.3 concurrency / failure-caching breadth is
  not evidenced as a named suite; the formal IJsEngine module
  adapter of section 2.1 was not built (the runner composes the
  existing engine and bindings directly).

### Group 6 -- WHATWG long-document strategy (decision owed)

Investigation (i) lead 7 measured the WHATWG single-page spec at
~130-144s per full layout pass with repeated passes per capture
and private bytes growing 5.2 to 8.7 GB; the capture still does
not complete (Group B boundary run: operator-stopped at 324s,
recorded not-measured). Options recorded, analysis only, nothing
built: (1) settle/capture criteria -- one full pass plus a
bounded quiet window (harness-sized); (4) capture-path streaming
or tiling of the report/dump serialisation plus a
viewport-capped paint surface (harness-sized); (3) cascade
selector indexing (rule bucketing by tag/id/class -- bounded,
helps every large page; shared with item 10.3); (2) incremental
layout and (5) viewport-windowed layout/paint (programme-level,
to be chosen deliberately). No decision is recorded in the
ledger or the git history.

### Group 7 -- Paint-layer and value-layer remainders

From leads block A/B "What remains" and the in-section remainders:

- 7.1 CSS radial-gradient backgrounds paint nothing;
  background-attachment:fixed is painted as scroll;
  background-clip:text is unresolved.
- 7.2 Border-radius is not applied to per-side borders
  (rounded-corner border geometry unbuilt); general overflow
  paint clipping is unbuilt (the w1 symptom was covered by the
  section 236 visibility fix, the mechanism was not built).
- 7.3 Mask remainders (section 238 boundaries): image masks do
  not affect hit testing (gradient masks do); the mask
  shorthand url() form is unread; mask planes are pre-rendered
  at 1x user units.
- 7.4 SVG paint boundary after section 221: patterns, markers,
  filters, masks and clip paths still paint nothing; dash
  arrays and SVG text likewise remain unbuilt; radial r%
  userSpaceOnUse was not probe-measured; gradient presentation
  attributes on shapes were not separately probed; object-fit
  on an inline <svg> itself (family B remainder (b)) unchanged.
- 7.5 Section 240 remainders: non-solid text-decoration styles
  paint as solid; skip-ink and underline-offset are
  unmodelled. Standing trait: getComputedStyle returns declared
  values verbatim, with no canonicalisation.
- 7.6 Section 241 remainders: list-style-image url() is
  unpainted; ordered counters are scoped to DOM-parent sibling
  groups (an approximation of counter scoping).
- 7.7 Section 244 scope remainder: vertical writing modes are
  untranslated (logical properties resolve under horizontal-tb
  only).
- 7.8 Section 202 remainders: math functions in grid track
  sizing (the track grammar does not share the value layer);
  angle/time/frequency-typed calc arguments unsupported.
  Section 203 remainder: line-clamp applies per inline run;
  block-level interleaved children are unpinned. Section 205:
  the monospace residual is a recorded class, untouched.

### Group 8 -- Stage 3 CSSOM lane (stage ladder order)

- 8.1 Constructable stylesheets: the CSSStyleSheet constructor
  is not implemented -- a live failure on archive.org ("Can't
  find variable: CSSStyleSheet"), recorded at the site's corpus
  admission.
- 8.2 adoptedStyleSheets: not built (the standing gap family
  with 8.1).
- 8.3 Native slot distribution: assignedNodes/assignedSlot,
  ::slotted, :host/:host-context -- design only (B0); the
  HTMLSlotElement interface is exposed but distribution is
  unbuilt (Tier 3 slice B not-built list; ledger S4 census:
  "no source -- honestly unimplemented"). This item also gates
  YouTube-class construction.
- 8.4 Shadow-DOM breadth remainders: declarative shadow DOM,
  ElementInternals, customized built-ins, autonomous
  new Ctor(), child-frame cascade, ::before/::after in shadow,
  filter/clip extension into shadow content.

### Group 9 -- Control-family pilot series (pre-approved, R8 pattern)

One family per brief, same fences as the buttons pilot:

- 9.1 Text inputs -- carrying section 255 fenced finding (1):
  empty-input width 24 vs Chrome 16 (UA padding NCT 1px 2px vs
  Chrome 1px 6px; JS-observable), left alone by the pilot.
- 9.2 Textareas. 9.3 Selects. 9.4 Checkboxes/radios.
- 9.5 Section 255 fenced finding (2), noted only: neutral-font
  empty-button y-offset, NCT y8 vs Chrome y11, in-band, engine
  strut territory; no engine change in the pilot block.

### Group 10 -- Responsiveness programme

The scrolling workstream itself closed 2026-12-04 (combined
activation e717167, record 3feca17, Checks 1582/0); what follows
is the wider programme's standing residue.

- 10.1 Resize / individual layout cost: the primary objective,
  still open; the background layout pilot for resize was not
  built. Cascade is ~270-285ms of the ~480-500ms relayout in the
  first-milestone record.
- 10.2 WS4 measurement-cache prototype: the full prototype patch
  is authored in scrolling-and-paint-performance.md Report 8
  and was NEVER RUN ("NOT RUN - blocked on an execution
  approval... no verdict"). The advisor's decision metric:
  layout-duration improvement on BOTH fixtures.
- 10.3 Cascade cost: selector match ~4-5s remains dominant on
  NVIDIA-class pages (responsiveness.md isolated runs); the
  selector-indexing lever is shared with item 6.1 option (3).
- 10.4 User/rig items: the user's thumb-drag hand verification
  (both axes) is still owed; the 150% display-scale cell was
  never run; direction-reversal and diagonal measurements were
  never taken; the deterministic captured NVIDIA fixture with a
  matched Chrome comparison was deliberately not done (live
  captures only); the windowed Slashdot first-scroll/resize
  capture is not evidenced.
- 10.5 Measurement gaps (responsiveness.md, recorded "Not
  done"): direct UI-thread occupancy / event-loop latency
  measurement; formal responsiveness targets beyond the measured
  NVIDIA outcomes; the per-page/process memory and resource
  limits review; the bounded-retry review; fixture breadth
  (infinite scripts, slow-network, input latency).
- 10.6 Spin incident: UNRESOLVED. No recurrence is not a fix;
  the section 166 crash was a different mechanism.
- 10.7 Indefinite-script resilience: in-process interruption is
  impossible (JavaScriptCore exports no watchdog symbol); the
  designed answer is process isolation (item 12.5).
- 10.8 Paint-triggered relayout on the UI thread (responsiveness
  programme residual, assigned to page-work model work).

### Group 11 -- Page-work model (Priority 5 remainder)

- 11.1 The observe-only page-work model itself is entirely
  unbuilt: page-work-model.md sections 2.1-5.3 stand as written
  (bounded page-context-owned model, demands/work items,
  Activity-drawer snapshot, deterministic tests). The substrates
  it must build on landed under the scheduler programme
  (NavigationProgress, FontsTask, BrowserWorkScheduler,
  generation/revision contracts, sections 43-49).
- 11.2 Scheduler remainders: CPU/memory/interaction latency were
  not instrumented for the priority experiment (evaluated,
  inconclusive, not retained); the growing-document fixture does
  not exist (no post-pass collection trigger); the near-viewport
  image prioritisation experiment named in the model file was
  not the experiment run.
- 11.3 Baseline measures still unticked in priority-task-lists:
  CPU + memory baselines (P5-3, "the baseline box stays unticked
  for those two measures"); the full gated-fixture set for late
  discovery / viewport changes / superseded navigation (P5-4)
  beyond the coverage that exists.

### Group 12 -- Platform programmes, dependency order

- 12.1 Dedicated-worker pilot: defined in full (realm, origin,
  messaging, task queue, limits, termination), pilot not built;
  module workers staged separately. Service workers are
  hard-blocked on this pilot. (Stage 4 feasibility item.)
- 12.2 IndexedDB: not built (scoped-not-built programme; the
  SQLite candidate is named Preferred in the components record,
  which does not establish implementation). (Stage 4 item.)
- 12.3 Media pilot: audited, nothing built -- no media pipeline
  exists to exercise; local synthetic media first, MSE later;
  the GStreamer candidate is Preferred only. (Stage 4 item.)
- 12.4 Browsing contexts: cross-origin isolation, sandbox
  attributes and frame APIs are open (the same-origin pilot,
  section 78, refuses cross-origin children;
  contentDocument/contentWindow are null); frame-internal
  capture/identity is phase 2 in the compare instrument
  (layout-compare.md advisor items 1/4 remainders; DOMSnapshot
  for structure/shadow/styles is a recorded phase-2 direction).
- 12.5 Process isolation: the design document stands
  (docs/process-isolation-design.md); no implementation exists
  and no sandbox may be claimed. Script interruption (10.7)
  rides on this.
- 12.6 Security and storage slices: CSP/HSTS absent;
  cross-origin muted-error handling unimplemented
  (release-readiness transfer from the web-platform programme);
  cookie persistence absent; the private-network gate's
  top-level-navigation exemption stands; localStorage
  persistence semantics partial; storage quota/privacy policy
  undefined; storage events dispatch synchronously where
  browsers use a task queue.
- 12.7 Web-platform breadth: @container evaluation (incl.
  size-query layout invalidation); keyboard and wheel script
  events; X5 detached documents beyond the curated island;
  the minimal-SVG interface chain breadth; Tier 3 not-built
  sets -- Slice A: color(), relative colour, hwb(), gamut
  mapping and the small named-colour set; Slice C: FontFace
  onloading* events, unicodeRange/feature/variation descriptors,
  local()/data: sources, weight/style matching in load/check;
  Slice D: WebKitCSSMatrix, live SVGMatrix source,
  preMultiplySelf/setMatrixValue/rotateFromVector/rotateAxisAngle/
  scale3d, DOMQuad.getPoint and the recorded deviations; Slice
  E: backdrop-filter, clip-path:url(), inset() round /
  geometry-box forms, content-visibility:auto skipping, filter
  url(). Element.animate: the WAAPI surface runs but
  Element.animate itself is absent (YouTube exercises it).
  Canvas 2D breadth: gradients/paths/image drawing, resize
  semantics, readback security verification. Web Streams first
  slice (scoped in P8: pull-based ReadableStream over the fetch
  body; needs a new transport contract). Cache API / offline
  (scoped in P8).
- 12.8 Document/application remainders: MutationObserver
  reentrancy and page-replacement fixtures (transient registered
  observers are out of scope); history scroll restoration and
  full structured clone for state (JSON-subset state only
  today); the page text-selection programme (geometry /
  invalidation / interaction fixtures scoped, not built --
  PageSelectionState + getSelection exist); the platform
  accessibility bridge and real assistive-technology
  verification (never performed); IME and file-picker proof.
- 12.9 Engine/host follow-ups: the construction-state
  module-shim patch native follow-up; section 171 follow-ups
  (the TS port has the same selector facade shape; GetElementById
  by Descend); Cluster-1 scope limits (paint-side rem resolvers
  carry the same defect class, shadow-scope rem keeps 16, the
  TS port was not updated); section 159 remainders
  (document.all's [[IsHTMLDDA]] undetectable form needs a native
  MasqueradesAsUndefined, named-getter multi-match
  subcollections, document.all() call behaviour, Trusted Types
  absent); section 160 approximation (revert/revert-layer read
  as unset; true revert semantics need the pre-cascade origin
  stack); section 162 remainders (arc-tight bounds, nested-svg
  100% approximation; SVG <text> measured not built -- see 3.8);
  construction side findings recorded not chased
  (createElement('yt-icon') throws, matches(':defined') throws,
  title IDL does not reflect, getComputedStyle '' vs 'inline');
  the section 251 flex-basis datum is counted at 3.5.
- 12.10 YouTube-parity construction remainders (ledger):
  guide-400 / player-call parity and home-feed completeness are
  not closed by the construction tranches; the third
  player-insertion platform defect is a defined follow-on build
  with no landing named; the base-WIZ traced comparison of
  investigation (a)/(b) stands as a platform gap, "not a boot
  cause", with no closure entry.

### Group 13 -- Standing items and verification debt

- 13.1 The per-slice completion checklists (browser-priority-
  backlog.md, priority-task-lists.md, web-platform-api-
  programme.md per-slice items) are standing procedure; they
  apply to every future slice and are not closable items.
- 13.2 Verification debt: the comparison suite / staircase
  restoration recorded in the ledger's standing items; the
  Phase 5 second viewport in layout-compare.md was NOT RUN (its
  comparable-state condition was not met); the
  conformance-at-scale WPT census (corpora live outside the
  repo and never enter it).
- 13.3 State note, not an item: at the Group B corrections
  boundary (measurements run group-b-corrections-2026-12-08)
  the rich-site aggregate stands at 6462 paired / 817 within
  band (12.6%); WHATWG and Tom's Hardware stand not-measured in
  that run. Group A acceptance shares are run-specific (see
  FORM DRIFT 16).

## FORM DRIFT -- listed forms that no longer match reality

Each entry quotes the listed form, then states the current form
as recorded. The original texts are unchanged in their files.

1. Tom's selector verdict. Listed (investigation (k) item 5 and
   the ledger's Tom's entry): the champagne selector is "the
   page's own malformed selector... Chrome rejects it too. Not
   an NCT gap." Current form (section 247, measured on Chrome
   158, and the (k) correction addendum at 6caecec): Chrome
   auto-closes the unterminated string and bracket at end of
   input and returns no-match; NCT's parse throws. It is NCT's
   own remainder -- item 4.2 above.
2. The Commons Codex gap. Listed ((i) item (c), leads block A
   entry): the Commons dropdown residual is "the Codex
   stylesheet-application gap". Current form (section 245 and
   the (i) block B addendum): a fixture carrying the real
   .cdx-radio__input rule applies correctly; the live failure
   is a script-execution failure in skins.vector.js, upstream
   of both menu construction and style delivery -- not a
   cascade defect and not adoptedStyleSheets. Remainder at 5.1.
3. Ledger seeded inventory. Listed: requestAnimationFrame,
   performance.timing and MessageChannel "absent". Current
   form: built in Phase 8 (sections 124-125) and section 151
   (the rAF task-pump fix). The inventory rows were never
   updated in place.
4. Process isolation tick. Listed (priority-task-lists.md P1-6,
   ticked [x]): "Define renderer/shell process isolation and
   IPC authority... before claiming a sandbox." Current form:
   the tick covers the definition only; the design document
   stands and no implementation exists (item 12.5). The same
   tick-means-scoped pattern holds at P8-2/P8-3 (Web Streams,
   service workers) and P6-5 (defined; implementation came
   later via Tier 3).
5. Tier 3 slice forms. Listed (tier3-priority-slices.md slice
   headings): sections 108-112. Current form: on main they are
   sections 116-121 (integration renumber at f9aaef6; branch
   gate 1622/0 became integrated 1818/0). Within the file:
   Slice E's "visibility:hidden for HTML boxes is
   unimplemented... still paints" is superseded by 2c85c37;
   "non-gradient masks ignored" is partially superseded by
   48a6dbf (url() mask-image); "snapshot paints skip effects"
   was closed in the reconciliation itself (c7e764c); the
   integration verdict "the WAAPI surface runs" overstates --
   Element.animate is absent (ledger sections at L7258/L7622).
6. Layout-compare tolerance. Listed (layout-compare.md flags):
   "--layout-tolerance default 1" as the page verdict. Current
   form: fixture tolerance stays 1px permanently; page-level
   acceptance is banded by stage -- the foundation band is 8px
   on every edge (measurements.json bandPx 8, bandStage
   foundation; the staged-tolerance policy at 8c2bfd3).
7. Scrolling programme framing. Listed
   (scrolling-and-paint-performance.md): an open workstream
   whose top checklist leaves the script-ownership, viewport
   surface and rapid-resize items unticked. Current form: the
   scrolling workstream CLOSED 2026-12-04 (combined activation
   e717167, record 3feca17, Checks 1582/0 at production
   defaults); the owner/snapshot/viewport items were built and
   default-on; the checklist was never re-ticked. Only the
   wider responsiveness programme remains open (Group 10).
8. R8 in the (j) addendum. Listed: "R8 -- not reduced; census
   statement stands." Current form: the same day, the R8 pilot
   landed section 255 (0a4c0e4, records 7b52f0d) -- the
   childless-button host-metrics mechanism is closed and the
   census statement stands only for the live-page case (3.6)
   and the general calibration (1.1).
9. Web-platform section 4.3. Listed: ticked [x] for
   Blob/File/FormData staged, with its own inline note "File
   and FormData remain staged with XMLHttpRequest in slice
   4b". Current form: FormData landed in slice 4b (section
   87); a distinct File type (name/lastModified) did not. The
   tick, the note and reality are three different forms.
10. Module-scripts header. Listed (javascript-module-
    scripts.md objective): an experimental transform with "no
    live bindings, snapshot bindings, cycles rejected".
    Current form: native ES modules on NCT's own JavaScriptCore
    build; the transform was retired (23cd1af); live bindings,
    cycles, top-level await and import.meta are engine
    semantics (Checks section 70). Three completion-record
    boundaries in the same file were each superseded: "async
    not honoured" by section 250; "dynamic import resolves only
    inside the discovered graph" by DS3 (932419e); "bulk
    replacement" registry semantics by section 194 (f273a7d,
    additive first-registration-wins).
11. Priority record P6 states. Listed: "There is no
    page-visible history object at all"; custom elements and
    Shadow DOM "Neither exists anywhere in the stack". Current
    form: session history built (cfaaf50: pushState, traversal,
    popstate) with shell navigation history merged (eca321a);
    custom elements + Shadow DOM built in Tier 3 slice B
    (f5af898), on main at f9aaef6 as sections 116-121.
12. Priority record P4 Tom's state. Listed: live Tom's
    re-capture at height 9,288 with content rendering. Current
    form (investigations (k) and (j)): with JS enabled the page
    captures but renders its consent wall (a single
    full-viewport iframe; 6 elements, content height 16); the
    full editorial content renders with JS disabled in both
    browsers; the /undefined/ CMP bundles still 404 (item 4.1).
13. Unchecked-but-built checkboxes. Listed
    (major-browser-feature-programmes.md sections 3/6/10 and
    web-platform-api-programme.md sections 7/8): every box
    unchecked. Current form: the iframe pilot (section 78),
    custom elements/Shadow DOM (sections 109/118), session
    history (section 85) and storage events (section 76) are
    built. priority-task-lists.md's own header already warns
    that unchecked means not yet verified for the programme,
    not necessarily unimplemented; P6-3 there is the same
    pattern (its substance landed while the box stayed unticked
    because the combined check set was never closed as one
    suite).
14. DS follow-up (C) first record. Listed: "MEASURED COST IS
    THE DOCUMENTED SEAM, NOT FIXED." Current form (section
    194): the promotion triggered and additive registration
    landed (f273a7d); the epoch-scoped registry redesign stays
    deferred on the advisor's ruling.
15. Step-9 mechanism attributions. Listed ((h) step-9 addendum
    fixture questions): A9-1 as replaced-content participation,
    A9-2 as a float, S9-1 as inter-article spacing. Current
    form (sections 222-225): A9-1 is the border-box padding
    floor; A9-2 is CSS-table percentage columns raised by
    max-content; S9-1 is the articles' own self-collapse. The
    ledger carries both forms.
16. Measurement shares as state. Listed (in several places):
    the Group A acceptance shares (HN 99.7%, SQLite 99.1%,
    arXiv 95.2%) read as current state. Current form: they are
    the group-a-acceptance-2026-12-07 run's figures; the later
    group-a-residue run reads Wikipedia 55.9% (on rotated
    main-page content; its top 2000px stands at follow-ups
    level) and Slashdot 16.5%. Shares are per-run measurements,
    not standing claims.

## UNVERIFIED -- dispositions that could not be evidenced

Flagged rather than guessed, per the reconciliation method:

- tasks-12-4.txt: the shadcn/tailwind scenario-optimisation
  question (the nearest record is (k) item 5's note of Tailwind
  arbitrary-value escaped-class stylesheet gaps, recorded as
  already-known, not a programme); built-in TypeScript/React
  support; the page-construction / z-index architecture review;
  the website-analyzer page (the front-info page is a progress
  tracker, not evidenced as this analyzer); the browser-shell
  separate directory; model-generated LUTs/Q-tables.
- javascript-module-scripts.md section 2.6: bounded Activity
  tracing for module discovery/graph/link/eval/failure/cancel
  (only an env-gated module trace is evidenced).
- page-work-model.md section 7.1: the research-leads audit of
  JSC/Lexbor/CSS/NCT before new mechanisms -- no audit record.
- responsiveness.md: Head-1, the Tom's fwn.js 15s module wait,
  closure as written (the (k) Tom's modules are a different
  page/module set); the cascade selector-text memoisation lever
  (its landing and NVIDIA re-measurement are not evidenced).
- layout-compare.md: the tools/compare suite's current status;
  the Slashdot poll containment (#poll-content 20 vs 530) and
  body-iframe 150px-default residuals; the Phase 5 Attempt-3
  watch-crash fixture reduction ("reduction to a fixture is
  owed", no closing fixture cited); the Tom's fwcdn
  advisor-queue item as recorded in that file.
- scrolling-and-paint-performance.md: a discrete closure for
  coalescing redundant invalidations; the nct-layout-engine
  thread-safety audit verdict; the live-site programme
  (2026-12-02 evening) still-open items, individually.
- Ledger items: the N5 remainder (Stage 6); the ProbeElement
  probe (Stage 8, "recorded not fixed"); the section 155
  product finding and its INCOMPLETE compare verdicts; the DS
  process-level shutdown fixture (document form fixtured,
  process form not separately); the section 201 remainder
  (var() to invalid display reads an empty computed value vs
  Chrome); the dash/groove paint proportions (only the band
  ordering is fixture-pinned; the fractions are a house model);
  the section 245 capture-side rider (headless settle ending
  before the loader's later module rounds); the NASA
  WebP/process-not-exit side observation; the UA policy
  decision (inventory: "programme decision, not yet taken");
  the TTC/font-collection (ttcf) standing limitation; the
  inventory's own "unverified" breadth rows (Canvas 2D breadth,
  MSE, ARIA/semantics, video/audio playback).
- major-browser-feature-programmes.md 5.1: the streaming-design
  reconciliation record (no evidence in any source surveyed).

## Closing state

The reconciled tasks-lists stand as of browser main 7b52f0d,
Checks 3373 / 0, ParityChecks exit 0. The open residue above is
the programme's work queue in strategy order; Leg 2 reviews it.

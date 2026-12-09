# Tasks-lists reconciliation -- 2026-12-08 (Leg 1)

This file is the reconciliation record for the whole tasks-lists/
directory. It was produced by going through every file item by item
against the current record and assigning each item a disposition
with evidence. Leg 2 (an advisor review of this reconciliation) is
a separate step and is not pre-empted here; this leg stands on the
records alone.

## Leg 2 correction pass (2026-12-08)

The advisor's challenger review accepted Leg 1 as a substantial
reconciliation but returned it for a bounded correction pass.
That pass has been applied to this record: the item-level
disposition register now exists as the companion file
tasks-lists/reconciliation-2026-12-08-register.md, and every
count below regenerates from it. The corrections, each with its
evidence, are listed in the LEG 2 CORRECTIONS section near the
end of this file; the residue, the FORM DRIFT list and the
UNVERIFIED / DECISION OWED sections below are the corrected
forms. No original task-list text was rewritten in this pass
either; the per-file reconciliation headers were updated only
where the register's counts changed.

## Adoption (2026-12-08)

The user ruled on 2026-12-08 that the corrected reconciliation
package at commit f5c7381 -- this record plus the 541-row item
register in tasks-lists/reconciliation-2026-12-08-register.md --
is ADOPTED as the AUTHORITATIVE WORK QUEUE for NCT Browser. The
queue's corrected ordering governs dispatch from here: Group 1
under its stated exit contract; WHATWG (Group 6) as a decision
checkpoint, not a queue position; Group 2's proven multicolumn
dependents only; structured clone as Group 12's shared
prerequisite; the Stage 3 CSSOM lane in its ladder position.
The seven DECISION OWED items (the six tasks-12-4 questions and
the product UA policy question) remain the user's, undecided:
they are not adopted as work and not dropped, and stay carried
as decisions owed until the user takes them up.

## Lane policy (user ruling, 2026-12-09)

The user clarified the standing arrangement on 2026-12-09.
The adopted queue is worked in TWO LANES IN PARALLEL: the
Muse Code lane carries the Stage 3 / Group 8 blocks,
and the Groups lane carries this queue's groups. Neither
lane waits for the other; integration stays serial through
Kavi in both lanes (sessions propose, Kavi integrates).
Within the Groups lane, priority is RENDERING IMPROVEMENTS
ON THE PAGE -- the rendered output of the 28-site front-info
corpus -- ordered by on-page rendering impact, STARTING
WITH GROUP 7 (the paint-layer and value-layer remainders).
The paint tranche (LED-72 first) is Group 7's opening; the
font-measurement family (Group 7 rows LED-52/53/54 PARTIAL,
LED-110, LED-122 letter-spacing) follows inside the same
group; then the box-generation remainders
(LED-125/127/124/128), the Group B census causes, and the
corpus-visible Group 4/5 items, per the sequence proposed
2026-12-09. First instance of the parallel shape: 8.2
(adoptedStyleSheets) dispatched 2026-12-09 in parallel
with the Groups lane's paint tranche, under the user's
ruling of the same date; 8.3-8.6 remain behind the
rendering push until their turn or the user's further
word. This note changes no item's status and no group's
membership; it records the lanes and the order the
Groups-lane work is taken in.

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

| File | DONE | PARTIAL | OPEN | SUPERSEDED | DECISION OWED | UNVERIFIED | Total |
|---|---|---|---|---|---|---|---|
| browser-priority-backlog.md | 1 | 8 | 2 | 0 | 0 | 0 | 11 |
| priority-task-lists.md | 38 | 7 | 7 | 1 | 0 | 0 | 53 |
| priority-programme-record.md | 25 | 6 | 2 | 3 | 0 | 0 | 36 |
| tasks-12-4.txt | 1 | 2 | 0 | 0 | 0 | 6 | 9 |
| tier3-priority-slices.md | 8 | 5 | 2 | 1 | 0 | 0 | 16 |
| major-browser-feature-programmes.md | 9 | 18 | 6 | 0 | 0 | 1 | 34 |
| web-platform-api-programme.md | 29 | 24 | 2 | 0 | 0 | 0 | 55 |
| javascript-module-scripts.md | 11 | 8 | 1 | 2 | 0 | 1 | 23 |
| page-work-model.md | 3 | 8 | 17 | 0 | 0 | 1 | 29 |
| page-work-scheduler.md | 21 | 2 | 0 | 1 | 0 | 0 | 24 |
| responsiveness.md | 13 | 5 | 8 | 0 | 0 | 0 | 26 |
| layout-compare.md | 39 | 9 | 10 | 7 | 0 | 3 | 68 |
| scrolling-and-paint-performance.md | 23 | 7 | 4 | 1 | 0 | 3 | 38 |
| youtube-capability-programme.md | 41 | 21 | 47 | 3 | 1 | 6 | 119 |
| TOTAL | 262 | 130 | 108 | 19 | 7 | 15 | 541 |

Counts by item kind (register): implementation 297,
investigation 93, verification-debt 102, decision-owed 27,
standing-obligation 22.

Notes on the counts: entry granularity differs by file (a Priority
section, a checkbox, a ledger bullet), so the totals are a census
of listed items, not a progress percentage. The Leg 2 register
holds 541 rows against Leg 1's 530 entries: the correction pass
split several grouped Leg 1 entries into their named items (the
section 155 INCOMPLETE verdicts; the ledger inventory group) and
added five rows for residuals that had no item-level home
(register LED-115 to LED-119). Leg 1's central table also
mis-stated responsiveness.md (SUPERSEDED 2 / UNVERIFIED 0): the
file's own header (SUPERSEDED 0 / UNVERIFIED 2) was the correct
side, as the UNVERIFIED section's contents showed; the register
regeneration corrects the table, and the two responsiveness
items then moved to PARTIAL under the Leg 2 corrections. Two
of the backlog's OPEN entries are standing rules/procedure,
not work. The ledger's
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

Exit contract (item kinds, per the Leg 2 pass): items 1.1-1.5 are
the stage's ACCEPTANCE BLOCKERS -- the stage does not close
while they stand. Within them, 1.2's riders are DIAGNOSIS
RESIDUALS (characterized, not yet isolated to a mechanism) and
the rest are implementation remainders. Items 1.6 and 1.7 are
BOUNDED CONFORMANCE GAPS recorded in this group but NOT named in
the ledger's stage-open statement: they may remain after the
stage is accepted, and closing the stage does not close them.

- 1.1 S9-5 general control-metrics calibration: section 255
  closed ONE defect in this family -- the childless-button
  intrinsic-metrics defect (see the narrowed closure at FORM
  DRIFT 8) -- not the buttons family and not this tranche; the
  general calibration is still owed (carried as Group B R8;
  see also Group 9).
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
- 2.2 Dependents with the ESTABLISHED multicolumn signature:
  the usa.gov identifier list and the loc.gov footer columns
  carry the measured signature of 2.1 and close with it.
- 2.3 R1 INVESTIGATIONS (dependent hypotheses, not proven
  multicolumn cases): the MDN sidebar construction and the
  usa.gov card list (dh +2126) are unreduced and stay
  investigations under R1 until a mechanism is proven; the
  loc.gov tile section (ul 12,888 NCT vs 915 Chrome) did not
  reduce and its rules are not in base.css under the
  trending-items name (investigation (j) addendum R1(b)) --
  it likewise stays an R1 investigation, not a dependent.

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
  of 3.5. The case keeps its R8 classification; 3.5 (R6) is a
  CANDIDATE dependency, not a proven mechanism, and ONE
  investigation -- the R8 live-page investigation -- owns the
  case. R8 remains partially open on this case.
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
- 4.9 Section 197 sibling remainder: an explicit
  document.fonts.load() of a condition-blocked face uses the
  entry-driven JS load path, which does not re-check the rule's
  conditions (ledger section 197 remainder; register LED-115).
  Homed here with 4.7 by the Leg 2 pass.
- 4.10 Section 201 remainders: (a) a var() resolving to an
  invalid display value reads an EMPTY computed value where
  Chrome reads the initial "inline" -- a measured defect, OPEN
  (register LED-104); (b) the single list-item box-kind is a
  pinned landing of section 201, PARTIAL as recorded (register
  LED-116). Both were named in the bounded-correctness close
  without a residue home; the Leg 2 pass homes them here.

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

### Group 6 -- WHATWG long-document strategy (DECISION CHECKPOINT)

This group is a decision checkpoint, not a queue position: no
work starts from it until the objective is established. The
objective to be decided is one of: bounded capture (the page is
measured within a stated bound), faster full-document layout
(the whole document lays out, quicker), or incremental
presentation (the reader sees a usable page before the full
layout completes). The options below serve different objectives
and are not interchangeable.

Investigation (i) lead 7 measured the WHATWG single-page spec at
~130-144s per full layout pass with repeated passes per capture
and private bytes growing 5.2 to 8.7 GB; the capture still does
not complete (Group B boundary run: operator-stopped at 324s,
recorded not-measured). Options recorded, analysis only, nothing
built: (1) settle/capture criteria -- one full pass plus a
bounded quiet window (harness-sized); (4) capture-path streaming
or tiling of the report/dump serialisation plus a
viewport-capped paint surface (harness-sized); (3) profile and
improve the EXISTING cascade selector indexing -- Cascade.cs at
engine 7b97797 already buckets rules by RightmostIndexKey
across tag/id/class and memoises matched selector sets, so the
lever is profiling and improving that indexing, not introducing
it (bounded, helps every large page; shared with item 10.3);
(2) incremental layout and (5) viewport-windowed layout/paint
(programme-level, to be chosen deliberately). No decision is
recorded in the ledger or the git history.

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
- 7.9 Font capability backlog: TTC-flavoured WOFF2 -- OPEN,
  deferred. Woff2Decoder.cs rejects the 'ttcf' flavor
  explicitly (line 50: collections unsupported), on the
  recorded ground that web @font-face never serves
  collections. Homed here by the Leg 2 pass (register
  LED-110); the ledger carried it as a standing limitation.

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
- 8.5 link.sheet population: not built (recorded gap at
  sections 154/155; kevlar's gate checks element existence,
  not .sheet). Homed in this lane by the Leg 2 pass (register
  LED-117).
- 8.6 Stylesheet error semantics: the collection path settles
  a 404 as load while the dynamic path status-checks -- the
  collection should consume the same rule (section 155
  remaining gaps). Homed in this lane by the Leg 2 pass
  (register LED-118).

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
  lever is profiling and improving the existing indexing
  (shared with Group 6 option (3)): Cascade.cs at engine
  7b97797 already buckets by RightmostIndexKey and memoises
  matched selector sets (the selector-text memoisation item
  therefore stands PARTIAL -- the memo exists; its NVIDIA
  improvement is unverified, register RSP-26).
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
- 11.4 Incremental HTML parsing (home assigned by the Leg 2
  pass): the streaming-HTML implementation items of
  major-browser-feature-programmes.md section 5 -- the
  incremental input/import prototype with bounded buffers and
  chunk-gated fixtures (register MBF-16, OPEN) and the
  unsupported-behaviour record with the full-buffer fallback
  retained (MBF-17, PARTIAL) -- belong to the page-work /
  lifecycle family and are queued here. The section 5.1
  design-reconciliation record is a separate item of
  verification debt (register MBF-15), not part of this
  implementation item.

### Group 12 -- Platform programmes, dependency order

Dependency note (Leg 2 pass): STRUCTURED CLONE is a shared
platform prerequisite, not a per-programme detail -- the
dedicated-worker pilot (12.1), IndexedDB (12.2) and page
messaging must build on ONE serialization mechanism and must
not define incompatible ones; the Stage 2 feasibility work on
structured clone (stage ladder) therefore gates the shape of
all three. Media (12.3) is INDEPENDENT of IndexedDB: neither
waits on the other. Structured clone for history state stands
at 12.8 (register LED-119).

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

### Group 13 -- Standing obligations and verification debt

- 13.1 PERMANENT STANDING OBLIGATIONS (not closable, not
  executable work): the per-slice completion checklists
  (browser-priority-backlog.md, priority-task-lists.md,
  web-platform-api-programme.md per-slice items) are standing
  procedure; they apply to every future slice and are not
  closable items.
- 13.2 EXECUTABLE VERIFICATION WORK (verification debt with
  named items): the comparison suite / staircase restoration
  recorded in the ledger's standing items; the Phase 5 second
  viewport in layout-compare.md was NOT RUN (its
  comparable-state condition was not met); the
  conformance-at-scale WPT census (corpora live outside the
  repo and never enter it); the section 155 INCOMPLETE compare
  verdicts (register LED-120, separated as measurement debt
  by the Leg 2 pass).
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
   landed section 255 (0a4c0e4, records 7b52f0d) -- the closure
   unit is the childless-button INTRINSIC-METRICS defect (the
   phantom content line and the 24px floor in GetControlMetrics),
   not the buttons family and not host metrics generally
   (narrowed by the Leg 2 pass); the census statement stands
   for the live-page case (3.6) and the general calibration
   (1.1).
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
    not honoured" by section 250 -- CORRECTED by the Leg 2
    pass: section 250 implemented DEFAULT module deferral
    (parser-inserted modules and classic defer scripts evaluate
    in document order); parser-inserted ASYNC module scheduling
    remains incomplete and stands at residue 5.3, so the
    boundary was superseded for the default/defer path only;
    "dynamic import resolves only inside the discovered graph"
    by DS3 (932419e); "bulk replacement" registry semantics by
    section 194 (f273a7d, additive first-registration-wins).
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

Flagged rather than guessed, per the reconciliation method.
This is the CORRECTED set after the Leg 2 pass: items the pass
evidenced have moved (see LEG 2 CORRECTIONS); what remains here
could still not be evidenced from the records.

- javascript-module-scripts.md section 2.6: bounded Activity
  tracing for module discovery/graph/link/eval/failure/cancel
  (only an env-gated module trace is evidenced). Register
  JMS-10.
- page-work-model.md section 7.1: the research-leads audit of
  JSC/Lexbor/CSS/NCT before new mechanisms -- no audit record.
- layout-compare.md: the tools/compare suite's current status;
  the Slashdot poll containment (#poll-content 20 vs 530) and
  body-iframe 150px-default residuals; the Tom's fwcdn
  advisor-queue item as recorded in that file. (The fourth
  Leg 1 entry from this file, the Phase 5 Attempt-3 watch
  crash, is DONE -- Checks section 127; see LEG 2
  CORRECTIONS.) Register LC-13, LC-19, LC-24.
- scrolling-and-paint-performance.md: a discrete closure for
  coalescing redundant invalidations; the nct-layout-engine
  thread-safety audit verdict; the live-site programme
  (2026-12-02 evening) still-open items, individually.
- Ledger items retained UNVERIFIED by the Leg 2 pass: the DS
  process-level shutdown fixture (document form fixtured,
  process form not separately -- process-specific, retained
  as flagged); the section 245 capture-side rider (headless
  settle ending before the loader's later module rounds --
  retained as recorded); the NASA WebP/process-not-exit side
  observation; the section 155 INCOMPLETE compare verdicts,
  separated as MEASUREMENT DEBT (register LED-120; the
  section 155 mechanism itself is DONE, see LEG 2
  CORRECTIONS); the inventory breadth rows for Canvas 2D
  (LED-111) and ARIA/semantics (LED-113), retained unverified
  and separated from the MSE and video/audio rows, which are
  OPEN implementation programmes (LED-112, LED-114).
- major-browser-feature-programmes.md 5.1: the streaming-design
  reconciliation record (no evidence in any source surveyed)
  -- verification debt, separated from the OPEN streaming
  implementation items homed at 11.4. Register MBF-15.

## DECISION OWED -- questions for the user, not records work

Carried as DECISION OWED by the Leg 2 pass: records work cannot
disposition these; each waits on a user decision.

- UA policy (register LED-109): the ledger inventory records
  the product UA policy as "programme decision, not yet
  taken". Question: what user-agent policy does the product
  adopt?
- tasks-12-4.txt, six entries (register T124-04 to T124-09),
  the file's own questions stated plainly:
  (1) Should the browser optimise for the CSS and JS scenarios
  represented by libraries like shadcn and Tailwind --
  scenarios, not specific libraries?
  (2) Should there be built-in support for TypeScript, React,
  and similar toolchains?
  (3) Is a page-construction software architecture review
  needed -- are enough modules in place, and how are page
  z-indexes / the rendering stack tracked, front-facing and
  internally?
  (4) The website-analyzer page (task 1): a page that breaks
  websites down by HTML/JS/CSS file sizes, count, tree,
  resulting DOM, DOM demands, and DOM changes by end of page
  ready -- is it to be built? (The front-info page is a
  progress tracker, not evidenced as this analyzer.)
  (5) The browser-shell task (task 2): a browser shell in a
  separate directory, linking engine features to a browser
  application -- is it to be built as scoped?
  (6) Model-generated LUTs and Q-tables (task 4): at locations
  for routing, decisions, efficiency and optimisation across
  layout, rendering and page rebuild -- are they to be
  pursued?

## LEG 2 CORRECTIONS -- what the correction pass changed

Each correction below was verified against the named record
before it was applied; the register carries the same evidence
per row.

1. Register created (checklist item 1): the companion register
   holds every reconciled item with original file, stable
   identifier, disposition, supporting record and residue
   reference. Counts in this file regenerate from it.
2. Responsiveness discrepancy resolved (item 2): Leg 1's
   central table printed responsiveness.md as SUPERSEDED 2 /
   UNVERIFIED 0; the file's own header (SUPERSEDED 0 /
   UNVERIFIED 2) was correct -- the two UNVERIFIED items are
   named in this record's UNVERIFIED section as Leg 1 wrote
   it. The table is corrected; both items then moved to
   PARTIAL under correction 3.
3. Disposition corrections (item 3):
   - N5 remainder -> DONE for the named verification
     obligation: the ledger's reintegration stage 6 entry
     itself records the remainder surfaces (fetch, Response
     body, crypto, Blob promises) exercised by the managed
     Checks, all passing in every regime. Register LED-100.
   - Section 201 invalid display after var() -> OPEN, a
     measured defect: the section 201 entry pins the landing
     (an EMPTY computed value where the check expected the
     initial "inline"). Register LED-104, homed at 4.10.
   - TTC-flavoured WOFF2 -> OPEN/deferred: Woff2Decoder.cs
     line 50 rejects the 'ttcf' flavor explicitly. Register
     LED-110, homed at 7.9 (font capability backlog).
   - Selector-text memoisation -> PARTIAL: Cascade.cs at
     engine 7b97797 holds the matched-selector-set memo
     (matchMemo, line 605); the NVIDIA improvement from it is
     unverified. Register RSP-26.
   - WHATWG selector indexing -> PARTIAL, and the wording
     corrected at Group 6 and item 10.3: Cascade.cs already
     buckets by RightmostIndexKey across tag/id/class
     (lines 566-614) -- the lever is profiling and improving
     existing indexing, not introducing it.
   - Section 155 player-insertion mechanism -> DONE for the
     named construction: the section 155 entry's kevlar
     remeasurement records the player chain completing
     (player created; ytd-player descendants 407 vs Chrome
     ~405). Broader parity stays PARTIAL (register LED-41).
     The INCOMPLETE compare verdicts are separated as
     measurement debt (LED-120). Register LED-102.
   - Streaming HTML: the section 5.1 design-reconciliation
     record is verification debt (MBF-15, UNVERIFIED); the
     implementation items are OPEN and homed at 11.4
     (MBF-16, MBF-17).
   - Phase 5 Attempt-3 watch crash -> DONE: Checks section
     127 is its reduction ("the NaN-width reduction fixture
     lays out without throwing (was: ArgumentException from
     FitContent)"). Register LC-47.
   - ProbeElement -> DONE (closure candidate CONFIRMED): the
     exact original probe -- constructor-time
     Object.getPrototypeOf(this) against the class prototype,
     in the probe's own ctor-visible/ctor-not-visible terms --
     stands as a Checks section 134 fixture asserting
     "ctor-visible/after-proto" (Program.cs, the probe134
     check), and passes in the current 3373/0 gate. Register
     LED-101.
   - Tom's fwn.js (responsiveness Head-1) -> PARTIAL: the
     module-wait mechanism class was closed on Tom's by
     investigation (k) and section 250; the Head-1 item as
     written was never re-measured on its own terms.
     Register RSP-01.
   - Dash/groove paint proportions -> PARTIAL (section 237):
     band geometry built and ordering fixture-pinned; the
     proportions are the house model. Register LED-105.
   - Retained as the advisor directed: the DS shutdown
     fixture UNVERIFIED (process-specific); the section 245
     settlement rider as recorded; Canvas 2D and ARIA
     breadth UNVERIFIED, separated.
   - UA policy -> DECISION OWED (above). MSE and video/audio
     -> OPEN implementation programmes of Group 12.3.
4. Form drift 10 corrected and the section 255 closure
   narrowed (item 4): see the corrected FORM DRIFT 10 text
   and FORM DRIFT 8 / item 1.1 -- the closure unit is the
   childless-button intrinsic-metrics defect.
5. Omitted residuals homed (item 5): section 201 box-kind
   and empty-display at 4.10; section 197 document.fonts.load
   at 4.9; section 155 link.sheet and stylesheet error
   semantics in the Stage 3 CSSOM lane at 8.5/8.6; incremental
   HTML parsing in page-work/lifecycle at 11.4; structured
   clone as the shared platform prerequisite in the Group 12
   dependency note; TTC WOFF2 in the font capability backlog
   at 7.9.
6. Mechanisms separated from hypotheses (item 6): Group 2
   now carries only the usa.gov identifier list and the
   loc.gov footer columns as established-signature
   dependents; MDN sidebar, usa.gov cards and loc.gov tiles
   are R1 investigations. The R8 live-57 case keeps its R8
   classification with R6 as candidate dependency and one
   owning investigation (item 3.6).
7. Item kinds distinguished (item 7): the register carries a
   kind per item; Group 1 states its exit contract
   (acceptance blockers vs diagnosis residuals vs bounded
   conformance gaps); Group 13 is split into permanent
   standing obligations (13.1) and executable verification
   work (13.2); Group 6 is a decision checkpoint, not a
   queue position.
8. The six tasks-12-4.txt entries are carried as DECISION
   OWED with their questions stated plainly (item 8), in the
   DECISION OWED section above.

DISPUTES: none. Every challenge in the review that this pass
could test against the records held -- the Cascade indexing
and memoisation, the Woff2Decoder rejection, the section 127
reduction, the section 134 ProbeElement fixture, the stage 6
N5 discharge, the section 201 empty computed value, the
section 155 player-chain completion and the section 237 house
model are each in the records as the review stated. Where the
review's phrasing went beyond the record (the fwn.js PARTIAL),
the register states the basis on which the disposition rests.

## Closing state

The reconciled tasks-lists stand as of browser main 7b52f0d,
Checks 3373 / 0, ParityChecks exit 0. The open residue above is
the programme's work queue in strategy order, as corrected by
the Leg 2 pass; the register
(tasks-lists/reconciliation-2026-12-08-register.md) is the
item-level companion. The corrected ordering against Leg 1:
Group 6 is a decision checkpoint rather than a queue position;
Group 2's dependents are split into proven cases and R1
investigations; items 4.9, 4.10, 7.9, 8.5, 8.6 and 11.4 are
new homes for residuals that had none; no other group moved.

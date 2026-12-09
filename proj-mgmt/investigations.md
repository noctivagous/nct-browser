# NCT Browser — investigations (live questions and negative evidence)

Open causal questions, and the hypotheses already eliminated so they are
not re-investigated. A failed hypothesis is engineering knowledge.

**Maintainer rule:** update an entry when a hypothesis is established,
refuted, blocked or resolved — not per attempt. When an investigation
closes, the entry shrinks to a one-line outcome plus a reference to the
detailed ledger record; the diagnostic narrative stays in the ledger
(`tasks-lists/youtube-capability-programme.md`), not here.

Format per entry: Subject / Status / Established / Eliminated /
Remaining candidates / Next discriminating evidence / Evidence
reference. Closed entries keep only Subject / Status / Outcome /
Evidence reference.

---

## (a) Base WIZ bootstrap — the base build never starts

- **Status:** Capture-blocked.
- **Established:** On the base YouTube build, the application bundle
  and config evaluate cleanly — zero throws, zero unhandled rejections,
  zero network activity afterwards — yet the base loader **never
  reaches its first dynamic script insertion**. The DS2 dynamic-script
  pipeline provably works in the real base realm (a manual insertion
  produced a preparation, a checked fetch, and a delivered error
  event), so the stall is upstream of insertion, inside the WIZ
  initialization gate: the deferred the boot chain waits on resolves
  only from the module manager's initialization callback.
- **Eliminated:**
  - The polyfill gate (the web-components polyfill completes; it is
    not what the boot chain waits on).
  - Initial-script completion (`load`) events as the demonstrated boot
    cause — see (b); static analysis of the boot chain found no
    consumer of that signal (RMb consumes load events only for late
    chunks).
  - DS2 / the dynamic-script coordinator as the cause — refuted by the
    manual-insertion measurement above.
- **Remaining candidates:**
  - **S1** — the initialization callback throws while first building
    the script loader (`IW1`); a CSS-flag path inside `IW1` is the
    named example. The throw skips the deferred's resolve.
  - **S2** — the `v_1` facade's `"{base}"` check fails, so the
    initialization path is never taken.
  - **S3** — `loadMultiple` stalls before creating an element.
- **Next discriminating evidence:** a traced replay of a **verified
  base capture**. The replay harness (`bb-replay`) is built and
  validated against a kevlar capture, with the bootstrap patch points
  recorded in the ledger. No base capture exists yet: YouTube served
  the kevlar build in all 40 rounds of the capture loop (~200
  consecutive kevlar servings). No capture loop is left running.
- **Evidence reference:** base-boot diagnosis tranche in
  `tasks-lists/youtube-capability-programme.md` (2026-12-05); browser
  main `0ba940c` at diagnosis time.

## (b) Initial-script `load` events — a platform gap, not a boot cause

- **Status:** Open (platform gap, independent of the base-boot
  diagnosis).
- **Established:** The navigation pass fires **no per-script `load`
  events** for parser-inserted classic scripts (it evaluates and marks
  executed; fetch failures only add diagnostics). Fixture-confirmed:
  a parser script's own document-capture load listener recorded
  nothing for an external parser script, while its DOMContentLoaded
  and window-load listeners fired. Chrome fires `load` for
  parser-inserted classic scripts. DS2 delivers load events for
  dynamically inserted scripts only.
- **Eliminated:** consumption of an initial-script completion signal
  anywhere on the YouTube base boot path (static chain analysis) — so
  this gap is **not established as a boot cause**, and no speculative
  fix was made for the diagnosis.
- **Remaining candidates:** none — the gap itself is the finding.
- **Next discriminating evidence:** none required for the gap; the fix
  belongs to independent lifecycle work (parser-script completion
  signalling, ordered against DOMContentLoaded), not to the base-boot
  diagnosis.
- **Evidence reference:** base-boot diagnosis tranche, item 1, in
  `tasks-lists/youtube-capability-programme.md` (2026-12-05).

## (c) Microtask loss / duplicate finalizers

- **Status:** CLOSED.
- **Outcome:** The loss was JSC's documented finalize-at-every-class-
  level contract: `OnFinalize` had been registered on every class, so
  handles were retired multiple times; a stale finalize freed a live
  object's handle, its slot was reallocated, and a page's
  `queueMicrotask` dispatched into `AbortSignal.abort`'s handler.
  Fixed by chain-root-only finalize registration plus the live
  allocation record (validate-before-dereference) — commit `749da70`.
- **Evidence reference:** §136; facts.md §5.

## (d) Prototype rooting (kevlar)

- **Status:** CLOSED.
- **Outcome:** The spliced prototype level was not surviving in the
  real app realm — the unrooted objects were the JavaScriptCore-
  generated class prototypes carrying the splice to the interface
  prototypes, and they were collected under real-app GC pressure
  while a test realm kept them; the interface prototypes themselves
  survived through the global constructors. Fixed in `feea755`; the
  standing rule is recorded: every modified native class prototype
  has an explicit lifetime owner. (Terminology corrected on the
  advisor's review, 2026-12-05: the lifetime rule applies
  specifically to the modified class prototype objects.)
- **Evidence reference:** §144; facts.md §5.

## (e) Kevlar querySelector rejection

- **Status:** CLOSED.
- **Outcome:** The brand check was correct. The receiver was the
  global Window because the chain's first query returned null and the
  polyfill stored it; the second query then rejected on the Window
  receiver. Resolved upstream by Node constants + `Element.matches`
  (commit `58c3105`); querySelector rejections went to zero.
- **Evidence reference:** §145; the querySelector diagnosis record
  (NCT_QS_TRACE instrumentation retained in `13f6482`).

## (f) Native slot distribution as a YouTube blocker

- **Status:** Not established.
- **Established:** The stage-9 "slot distribution is the leading
  candidate" framing came from a **base-build run**; under the
  two-build discovery (YouTube serves kevlar and base per request
  under the same pinned UA), that candidacy was **never exercised**
  by the evidence that produced it. On the kevlar path, YouTube
  force-enables ShadyDOM, so distribution there is performed by the
  polyfill in JavaScript.
- **Eliminated:** slot distribution as a *demonstrated* current
  YouTube blocker (either build).
- **Remaining candidates:** native distribution correctness itself —
  untested as a causal factor, not exonerated as an implementation.
- **Next discriminating evidence:** exercise distribution directly
  when the slot tranche (B1) begins, on the B0 design (facts.md §9).
- **Evidence reference:** two-build discovery, programme record
  2026-12-04; B0 slot architecture record in the ledger.

## (g) §9 Signature B crash (0xE0434352)

- **Status:** Open — mechanism unresolved.
- **Established:** A second death population in the Checks §9 runs,
  distinct from the §7 deaths (those were the microtask loss, (c)).
  Signature B presents as `0xE0434352` with **no managed record**; a
  dump is preserved. It is correlated with construction. The pristine
  tree passes both regimes under repetition.
- **Eliminated:** the owner-disposal hypothesis — tested, **not
  supported**.
- **Remaining candidates:** not narrowed beyond the construction
  correlation.
- **Next discriminating evidence:** not yet recorded as an adopted
  plan. The advisor's suggested entry, recorded 2026-12-05 for when
  this investigation next becomes active: analyze the preserved
  crash dump with managed and native stack inspection against the
  exact originating binaries and runtime; establish the exception
  origin and construction-stage call stack before selecting another
  implementation hypothesis. (Its accompanying caution: the
  exception code alone does not establish a purely native failure
  mechanism, and the absence of a managed diagnostic record is an
  observation, not a classification of the crash.)
- **Evidence reference:** stage-4 diagnosis record in the ledger
  (2026-12-04).

## (h) Simple-first geometry census -- the five foundational sites (+ sqlite)

- **Status:** Census complete (step 1 of the simple-first geometry
  stage, 2026-12-06). Fix order set by the census; no product change
  in this step.
- **Method (controlled instrument):** snapshot
  `20261206-235913-1321d7c5` (browser a616d24 / engine 63f1526,
  dirty=false) vs Chrome for Testing 158.0.8127.88; UA pinned
  identically on both engines (desktop Chrome 158 UA); 1280x800,
  DSF 1; `--settle stable`, 60 s timeout; tolerance 1 px; metrics
  are the layout category. Runs 2026-12-06 19:26-19:28 CST, outputs
  in `C:\dev\sf-census` on the rig. The daily public captures were
  NOT used as the measurement. Sqlite was added to the set at the
  user's direction (generalisation-gate site; the backlog order
  still derives from the five).
- **Headline metrics** (paired / within tolerance / median edge
  error / height-exact (dh = 0) / intersecting / only-in-Chrome /
  only-in-NCT):
  - Wikipedia: 1117 / 20 / 490.95 / 881 / 100 / 5 / 3.
  - Hacker News: 706 / 3 / 173.17 / 666 / 29 / 32 / 1 (see the
    validity caveat below).
  - kernel.org: 265 / 0 / 56.00 / 11 / 19 / 0 / 0.
  - arXiv: 351 / 0 / 26.94 / 318 / 39 / 1 / 2.
  - Project Gutenberg: 333 / 3 / 219.49 / 138 / 66 / 1 / 0.
  - Sqlite: 103 / 1 / 81.44 / 74 / 11 / 1 / 1.
  Coverage is essentially complete everywhere (no truncation;
  element counts match within a few boxes per site). The geometry
  is what diverges: heights are usually right (dh = 0 for most
  boxes on four sites) while positions are displaced, and the
  displacement accumulates down the page.
- **The four user leads, as the instrument answers them:**
  1. *Hacker News centred text + container* -- CONFIRMED, both
     halves, with exact arithmetic. The story table (728 px wide in
     both engines) sits at the cell's left edge in Chrome (x = 103)
     and centred in NCT (x = 276): the shift is exactly
     (1074 - 728) / 2 = +173. Inside the cells, NCT also centres
     the inline content: the first story's title span sits at inset
     (692 - 233) / 2 = 230 in NCT vs inset 0 in Chrome. HN has no
     doctype and wraps the page in a `<center>` element; NCT's own
     capture diagnostic states "Document type was omitted;
     compatibility mode is not represented." The standard
     explanation is the quirks-mode rule that text alignment is
     not inherited into a table from outside it, which NCT does
     not apply (cluster K4). Separately, NCT produces no box for
     HN's empty spacer rows: only-in-Chrome = 32 (the 10 px
     `#hnmain` spacer row plus the 30 story spacer rows at 5 px),
     and the story rows' dy drifts by exactly -5 per story
     (-10, -15, -20, ...), totalling the body dh of -174. That is
     a table-row height defect, not a text defect.
  2. *Wikipedia + Gutenberg images at the wrong size* --
     CONFIRMED (cluster K1). Wikipedia content images render at
     2.0-3.4x their Chrome size with aspect preserved (e.g.
     `#mwJA` img 960x640 vs 400x267; featured-article img 330x323
     vs 141x138; sister-project icons 120x120 vs 35x35). A second
     signature is width-only: where CSS fixes the height, the
     width blows out to intrinsic (arXiv header logo 300x39 vs
     87x39; Gutenberg main logo 576x120 vs 192x120). A third is
     SVG aspect: sqlite sponsor logos at fixed 200 px width carry
     heights off by -50..+23 px. The oversized Wikipedia images
     are the largest single identified contributor to that page's
     dy growth (~+1500 px gross dh inside `#content`).
  3. *Sqlite: black image + no nav bar* -- the two symptoms do
     NOT share a cause. The black image is the header logo, an
     SVG (`images/sqlite370_banner.svg`): its box is exact
     (200x101 in both engines) but the NCT screenshot paints it
     solid black -- an SVG-image paint failure, invisible to the
     geometry instrument (cluster K6). The missing nav bar is a
     layout failure in the header (cluster K3): the menubar
     container overlaps the logo block in Chrome (y = 0..139)
     but is laid out in flow below it in NCT (y = 105), shifting
     the page by +105; its list items are additionally ~24 px
     narrower and 12 px shorter than Chrome's (47x19 vs 71x31,
     cluster K7), and the bar's dark background does not appear
     in the NCT screenshot. The nav's boxes exist (the single
     only-in-Chrome box is the UL itself, a pairing artifact --
     its LIs pair), so this is displacement + paint, not missing
     content.
  4. *Content outside containers / not present* -- the
     containment half is REFUTED as a distinct epidemic:
     parent-escape rates (boxes extending > 1 px outside their
     parent's box) are NCT 4% / 0% / 4% / 1% / 4% / 6% vs Chrome
     4% / 0% / 10% / 0% / 2% / 4% across the six sites -- at
     Chrome's level. The observed impression is produced by the
     displacement clusters (K2/K3) and the oversized images (K1),
     not by a containment failure; the one genuine containment
     case is Wikipedia's grid column (K3). The missing-content
     half is also mostly refuted: outside HN's spacer rows,
     genuine only-in-Chrome content is two Wikipedia subtrees
     (`id:mp-otd-img`, `id:footer-icons`; two further Wikipedia
     entries and the arxiv/gutenberg/sqlite singles are
     nth-of-type pairing duplicates, with counterparts in
     only-in-NCT).
- **Clusters** (cause / sites / scale / signature / confidence):
  - K1 Replaced-element intrinsic sizing (IMG/SVG): Wikipedia,
    Gutenberg, arXiv, sqlite. 42 paired IMG/SVG boxes carry an
    own-size error (21 / 15 / 2 / 4); three signatures as in
    lead 2. Pattern PROVEN by the rects; which input (width /
    height attributes, CSS size, srcset density, viewBox) is
    dropped per signature is INFERRED -- the fixture question.
    Step 2 (2026-12-06): the fixture question is ANSWERED and
    the cluster is worked. Fixture reduction first (six local
    pages, one sizing input varied at a time, through the same
    instrument, Chrome 158 references): the three census
    signatures decompose into five mechanisms; two of the
    census's attributions do not survive the fixtures, and one
    signature is not a sizing defect at all.
    (S1) img width/height attributes never reached the cascade
    -- the presentational-hints block mapped dimension
    attributes for td/th/table/col only -- so every attributed
    image sized from the decoded file's natural size alone.
    Share: all 21 Wikipedia boxes (content photos at their
    srcset candidates' natural sizes, 960x640 for a 400x267
    slot; sister-project icons 120 wide for Chrome's 31-47).
    Plain hints are the COMPLETE mechanism: with both
    attributes present both dimensions are specified and no
    derivation runs; with one, Chrome derives the other from
    the NATURAL ratio, which the existing derivation already
    did (fixture: a width-attribute-only image matches Chrome
    to 0.01 px). FIXED, section 175 (engine 9b17231, browser
    274d6a3).
    (S2) A replaced box's width was never derived from a
    specified height: the height direction derived through the
    ratio, the width direction fell back to the intrinsic
    width (or 300). Share: the Gutenberg logo (576x120 for
    Chrome's 192x120 under height:120px, width:auto) and the
    arXiv logo (300x39 for 87x39) -- and the same mechanism for
    an SVG-as-img, whose rasterizer reports a 300x150-fitted
    size (fixture: 86.67x39 once derived). FIXED, section 176
    (engine bd2f660, browser cb1351d), together with (S4r) the
    CSS aspect-ratio property, which existed nowhere in the
    engine: on replaced boxes a specified ratio replaces the
    intrinsic ratio in both transfer directions (auto &&
    <ratio> defers to a natural ratio when one exists; a lone
    ratio with no specified size transfers against the natural
    width). Section 176's height derivation at first ran for
    ANY box carrying a style ratio, so a plain block's content
    height was replaced by the transferred height; section 177
    gates the derivation to replaced boxes (proven by a 150 px
    child inside a 120 px 16/9 block measuring 67.5).
    (S4b) aspect-ratio on non-replaced boxes: the Gutenberg
    covers (14 of its 15) are this, not a replaced-element
    case -- the ratio sits on the container div (.cover_img,
    width:100%, aspect-ratio: 2/3) and the img inside is
    width/height:100%. Fixture-pinned semantics: the ratio
    height is the PREFERRED height (content taller than the
    ratio grows the box -- max(ratio height, content height),
    min/max clamping after), the ratio height is definite for
    children's percentage heights, and a definite height
    derives a plain block's width through the ratio instead of
    filling its container (60x90 in a 1280 container, not
    1280x90). FIXED, section 177 (engine 054efd0, browser
    2278908).
    (S5) Signature 3 is REFUTED as an SVG/sizing defect: the
    sqlite sponsors are RASTER images (png/gif) built by an
    inline script with no dimension attributes, and the script
    randomizes their order on every load. NCT's census heights
    were exactly the four natural-ratio heights; Chrome's were
    the natural heights plus ~14.3 on both axes -- twice 1ex
    of padding (.onesponsor a img { padding:1ex }) that NCT
    dropped because the ex unit did not exist: CssLengthUnit
    had no Ex, 1ex failed to parse, and the length resolved to
    nothing. FIXED as a unit, section 178 (engine a794014,
    browser 56fae76): Ex resolves against the font's x-height,
    measured through the text measurer beside ch (the host
    supplies Skia font metrics, with the CSS half-em fallback
    when a font carries no x-height); without a measured
    x-height an ex length resolves to unset, the treatment ch
    already had.
    (S1b) The re-measurement exposed one more S1-family input:
    in a <picture>, the SELECTED source's dimension attributes
    are the img's hints. Wikipedia's two footer buttons carry
    source width/height 88x31 and 84x29 under a
    (min-width: 500px) media over an img whose own attributes
    say 25x25 for the compact fallback; the host's selection
    already weighed media and srcset (the selected file
    loaded -- fixture p3 sized from the selected image's
    natural size proves it), but the cascade read only the
    img's own pair. Fixture-pinned rule: a selected source
    carrying either attribute displaces the img's pair
    wholesale (a dimension it lacks stays auto -- the height
    then derives from the natural ratio); a selected source
    carrying neither leaves the img's pair standing. FIXED,
    section 179 (engine f3cb960, browser 53d2831); the cascade
    mirrors selection on media + srcset presence, while the
    host additionally weighs type and candidate validity when
    picking the file to load.
    REFUTED outright: the SVG attribute/viewBox conflict (the
    attributes are the intrinsic dimensions and the viewBox
    ratio only completes a missing dimension -- the rasterizer
    already did exactly this; three fixture cases equal) and
    srcset as a geometry mechanism (a no-attribute srcset image
    matched Chrome before any fix; the attributed srcset cases
    are S1).
    WPT: the rig corpus holds no css/css-sizing aspect-ratio
    suite and no html/rendering subtree -- the dimension-
    attribute and aspect-ratio reftests were never extracted
    (the same class as the known Tier 3 extraction gaps). The
    128 aspect-ratio-named files present sit in tier-1
    css-flexbox and css-grid and target flex/grid formatting
    contexts, outside this tranche's block/replaced scope;
    cited as existing-but-out-of-scope, not run. The fixture
    evidence and the Chrome 158 references stand as the
    tranche's proof.
    K1 REMAINDER (one item, fixture-proven, not fixed): a
    ratio-only replaced element with no specified size and no
    attributes (a bare viewBox-only SVG img) fills its
    containing block's width in Chrome (1279.98x575.89 in a
    1280 container); NCT gives the 300x150-based default
    (300x135). The intrinsic contract cannot yet express "a
    ratio and no dimensions"; the CSS default-sizing rule for
    that case is its own slice. Census share: 0 of the 42.
    Re-measurement (census instrument settings; snapshot
    20261207-050225-977dbe03, browser 53d2831 / engine
    f3cb960, dirty=false; raw outputs in
    C:\dev\sf-census-k1-final on the rig): own-size IMG/SVG
    boxes -- Wikipedia 21 -> 0, Gutenberg 15 -> 0, arXiv 1 ->
    0 (the census headline said 2 for arXiv; the second box
    appears in neither side's paired extraction, before or
    after), sqlite 4 -> 2 paired rows that are the sponsors'
    random-order artifact: as a multiset the sponsor heights
    are exact (NCT {54.7, 58.0, 62.0, 91.3, 101} = Chrome
    {54.7, 58.0, 62.0, 91.3, 101}). Whole-page reads move only
    where K1 displacement dominated: Wikipedia paired/within/
    median-edge 1112/20/490.85 -> 1113/19/408.31 (228.72 in
    the section-178-state run; the Main Page rotates between
    captures), Gutenberg 333/3/219.80 -> 333/4/210.84, arXiv
    unchanged at 351/1/26.93, sqlite 103/1/81.10 ->
    103/1/92.87 (its median is other clusters' displacement,
    not a K1 read). The fixture suite re-run on the final
    snapshot matches Chrome within 0.01 px on every case
    except the remainder case above, and the five picture
    probes match exactly. Kevlar anchor at the tranche
    boundary: bb-replay pass done, 0 diagnostics, settled at
    1315 elements -- the recorded state.
  - K2 Block/text height accumulation (the earlier "heights"
    bucket, attributed): all six sites. Own-size-error boxes:
    Wikipedia 451, kernel.org 251, Gutenberg 181, HN 48, arXiv
    36, sqlite 32. Signatures: many small per-box height deltas
    (kernel TD median dh -3, A median dh -6; Gutenberg DIVs with
    |dh| > 1 have median dh +54) whose sum displaces everything
    below (pure-displacement vertical boxes: Wikipedia 633,
    Gutenberg 143, kernel 14). The accumulation is MEASURED; the
    split between line-height, margin non-collapse and padding
    per site is INFERRED.
    Step 2 tranche 1 (2026-12-06): the split is now MEASURED
    for the largest sub-cause. Fixture reduction (three local
    pages through the same instrument): a local-font battery
    (line-height normal vs explicit, inline rects, a padded
    table cell, sibling and parent/child margin collapse)
    matches Chrome exactly -- line-height computation, margin
    collapse, padding and (with a font actually loaded) text
    measurement and line-breaking are all REFUTED as causes.
    The dominant proven sub-cause is webfont loading:
    @font-face source URLs declared in EXTERNAL stylesheets
    were resolved against the DOCUMENT base URL instead of the
    stylesheet's own URL, so the Font-Squirrel pattern (a
    sheet in theme/css/ declaring ../fonts/...) 404'd and the
    page fell back to a local font's metrics (kernel.org
    oxygen/oswald, arXiv IBM Plex + STIX: NCT's own
    diagnostics recorded the 404s; URL probes return 200 only
    at the stylesheet-relative path). A fixture mirroring
    kernel.org's shape reproduced the census signature
    exactly (TD link h 17 vs Chrome 23) and its
    inline-stylesheet control matched Chrome. FIXED: fetched
    sheets carry their URL as the resolution base (engine
    CssStylesheet.BaseUri; CollectFontFacesAsync resolves
    each source against its declaring sheet; inline sheets
    keep the document base) -- Checks section 173, ledger
    entry of the same date. Re-measurement (snapshot
    20261207-020829-a594ccb6, same instrument settings, raw
    outputs C:\dev\sf-census2): kernel.org height-exact
    boxes 11 -> 116 of 265, boxes with |dh| > 1 down
    251 -> 149, median |dw| 2.44 -> 0.45; the 404 diagnostics
    are gone and the debug log shows the faces registering
    from their stylesheet-relative URLs (kernel, arXiv).
    Kernel's median |dy| rose 54 -> 111: with the font
    component removed, the still-missing normalize.css
    margins (K5) accumulate unmasked -- own-size measures all
    improved; position error on kernel is now K5/K3
    territory. arXiv's numbers are unchanged (its text
    heights ride on explicit line-heights; the loaded faces
    change nothing measurable there). Gutenberg is UNCHANGED
    in every measure and no Open Sans fetch is attempted
    during its capture at all: its @font-face rules never
    reach the fetch stage, a distinct mechanism (the
    declaration's home -- possibly an @import chain, K5, or
    a sheet the collector does not surface) that the next
    K2 tranche fixtures first. Wikipedia's median edge error
    improved 490.95 -> 325.29 with paired count identical;
    the Main Page's rotating content makes that movement
    indicative, not attributed. HN and sqlite are unchanged,
    as expected (no webfont dependence). Remaining in K2:
    the Gutenberg font-delivery mechanism; Wikipedia's
    own-size mass (451 census boxes; no webfont failure
    observed there); the displacement tail insofar as it is
    not K5/K3 fallout.
     Step 2 tranche 2 (2026-12-06): the two questions
    tranche 1 left open, taken in order. (A) Gutenberg's
    font delivery -- the tranche-1 premise is REFUTED.
    There is no @font-face anywhere in Gutenberg's
    delivery: the homepage links exactly one stylesheet
    (gutenberg-globals.css, 91,785 bytes, 849 rules), no
    inline style blocks, no @import, no font-service
    links; the only Open Sans mention is the :root
    font-family stack ("Open Sans", Helvetica, Arial,
    sans-serif), for which no faces exist to fetch --
    NCT's capture log agrees (sheet fetched and parsed,
    font collection completes with no @font-face
    activity). The stack is unresolvable on the rig (Open
    Sans and Helvetica are not installed; Arial is), and
    an isolated fixture carrying the sheet's exact :root
    and body rules matches Chrome on every element
    (inherited line-height 1.6 applied, identical
    fallback widths), so the font mechanism itself is
    correct and Gutenberg's height mass is not a
    font-delivery defect. Its decomposition: the largest
    single component, the latest-books card titles
    (SPAN.h5 dh +138..+148, driving the +182 card and
    +376 rail deltas), is the rule display:-webkit-box
    with -webkit-line-clamp:3 and overflow:hidden --
    Chrome clamps the title to 3 lines (57 px); NCT
    implements neither -webkit-box nor line-clamp, so the
    title wraps in full (195 px). A missing feature, not
    a K2 mechanism: TRANSFERRED out of K2 (line-clamp, a
    slice of its own). The header slogan pair
    (H1#slogan dh -21.4, P#sub-slogan dh -14.4) is PROVEN
    a second missing feature: both rules size type with
    clamp(), which the engine's value layer does not
    implement (CssValues documents min()/max()/clamp()
    as not part of the type). Fixture-pinned exactly:
    font-size clamp(2rem, 3.8vw, 2.2rem) at a 1280 px
    viewport measures 17.6 px tall in NCT (the inherited
    16 px at line-height 1.1 -- the declaration never
    lands) against Chrome's 38.7 (35.2 px applied). Also
    TRANSFERRED (implementation shape recorded: CssCalc
    gains function nodes resolved at ResolveLength time;
    a linear sum cannot order mixed units before a
    resolution context exists). The .cover_img delta
    (+10.5) is aspect-ratio: 2/3 not applied (NCT sizes
    from the image's intrinsic ratio) -- noted for K1's
    fixture list. What remains of Gutenberg's 181 after
    these attributions is the card rails' long tail of
    small DIV deltas, not yet reduced. (B) Wikipedia's
    own-size mass -- PROVEN and FIXED. The dominant
    signature is the ten .mp-h2 section headings, each
    dh -5.32 (NCT 30.68 vs Chrome 36.05). Delta-debugging
    the real load.php bundle against a fixture carrying
    the real ancestor chain isolated the interacting
    pair: the skinning rule .mw-heading, h1, h2, h3, h4,
    h5, h6 { display: flow-root; ... } and the headings'
    own line-height: 1.375 rule -- the second applies in
    isolation and stops applying whenever the first is
    present. Reduced to one declaration: display:
    flow-root alone reproduces (30.68), as do display:
    run-in, display: contents and any unknown value
    (display: banana); rule order and intervening rules
    are irrelevant, and flow-root alone already sits 1 px
    below the no-rule baseline. Mechanism (source-
    confirmed in BoxGeneration.KindFor): box generation's
    kind table mapped EVERY display value it did not
    recognize to an inline box, so the heading laid out
    as an inline box -- its height came from font metrics
    alone and the block's line-height never applied.
    FIXED as the general rule, in the engine: a display
    declaration whose value box generation does not
    implement is invalid, and the cascade drops it at
    offer time, so the next declaration (typically the UA
    sheet's) stands -- the CSS error-handling rule, and
    what a browser does with an unsupported value;
    flow-root itself is implemented as the block box it
    is; the two-value display syntax (block flow-root,
    inline flex, ...) normalizes to its legacy
    single-keyword form; a var() resolving to an
    unimplemented value is invalid at computed-value
    time on the same rule (the UA declaration has
    already lost by then, so that path takes the initial
    value -- a recorded approximation in the code).
    Checks section 174 (7 cascade-level + 3 layout-level
    checks); section 128's unimplemented-value example
    moves from flow-root to run-in, flow-root being
    implemented now. Gates: defaults 2751/0,
    ParityChecks 0, kevlar anchor identical (1315
    elements, 0 diagnostics). Re-measurement (snapshot
    20261207-030522-b428b2f2, same instrument, raw
    outputs C:\dev\sf-census3): all ten Wikipedia H2
    boxes dh -5.37 -> +0.03 (H2 boxes with |dh| > 1:
    10 -> 0); page height-exact 908 -> 919; the page
    median edge error is not compared across runs (the
    Main Page rotates; the heading boxes are the
    mechanism's own measure). kernel.org, the
    no-regression control, is unchanged in every
    measure; Gutenberg is unchanged in every paired
    measure (its -webkit-box spans were inline boxes
    before and are dropped-to-inline now -- the same
    geometry until line-clamp exists). Remaining in K2:
    Wikipedia's small pure-height residue (the SPAN
    dh -4 group, the H1 +1 class), Gutenberg's rail
    tail, and the displacement tail insofar as it is
    not K5/K3 fallout. The two transferred features
    (line-clamp, the calc math functions) leave the
    cluster as their own slices.
  - K3 Positioning -- floats / grid / flex / absolute placement:
    Wikipedia, arXiv, Gutenberg, sqlite. Rect-proven cases:
    Wikipedia's `.vector-column-end` grid column sits at x = 44,
    h = 480 in NCT vs x = 1040, h = 3679 in Chrome (grid items
    stack instead of taking their column; the sticky child is
    479 px tall in both), and the Vector header's visually
    hidden dropdown label takes 124 px of flex width in NCT
    (dropdown 156 vs 32 wide; ~68 divergent boxes under the
    header; everything right of it shifts +124). arXiv: a
    floated companion does not narrow the intro block in NCT
    (div 1260 vs 654 wide), so the intro paragraph takes 2 lines
    instead of 4 (dh -31.7) and the whole page rides at
    dy = -26.9 (315 pure-displacement boxes); the ds header nav
    stacks vertically (134 vs 29 tall). Gutenberg: the footer
    nav block (18 boxes, dh = 0) sits at the document top in
    NCT (dy = -3189). Sqlite: the header float/absolute case in
    lead 3.
    Step 2 (2026-12-06/07): the fixture question is ANSWERED
    and the cluster is worked. Fixture reduction first: some
    sixty local pages (C:\dev\k3-fix on the rig) through the
    same instrument, one input varied at a time, Chrome 158
    references, run against the K1-final snapshot. The four
    census cases decompose into eight mechanisms; no two
    census cases share one, except that sqlite's header
    exercises two float defects at once. Per family:
    FLOATS. The basic shape is correct (a float beside a
    block: the block's box stays full width, its text narrows
    -- fixture f1 matches). Three defects: (i) a block that
    establishes a block formatting context (overflow:hidden)
    did not narrow beside a float -- it stayed full width
    under it (f1b: 800 wide at x=0 vs Chrome's 600 at x=200);
    (ii) floats were placed against the root containing
    block, not their own -- a right float in an 800-wide
    container sat at the ICB's x=980 instead of 500, and in a
    margin-offset container the floats ignored the offset
    entirely (f2/f2b); vertical placement was already
    correct (the census-era guess that floats stack wrongly
    is refuted); (iii) a float inside an inline element took
    the inline path and contributed in-flow height: an <a>
    wrapping only a floated img generated a phantom in-flow
    box (200x17) that pushed the following block down and
    grew the container (f3b) -- this is the sqlite header's
    +105: the logo's <a> wrap is exactly that shape. Clear
    itself works (f4, the .menu::before shape, matches), so
    the census displacement does not come from clear.
    FIXED: (i)+(ii) in section 184 -- float placement takes
    the containing block (the parent block's content box),
    a box that establishes a BFC gets a fresh float context
    (its floats are scoped to it and contained by it), and a
    BFC / flex / grid block narrows beside floats of the
    surrounding context; (iii) in section 185 -- LayoutRun's
    collection routes a floated node down the float path
    (laid out, placed into the run's float context, no line
    item, no fragment contribution), so a link wrapping a
    float and text reports only its text. The full sqlite
    header shape (f4b: logo float in a link, right tagline
    float, menu with a clearing ::before, floated LIs) now
    matches Chrome box for box on every element -- body,
    logo, tagline, menu, search and both LIs identical; the
    fixture's compare still exits 1 on the BODY element's
    layoutRect alone (NCT reports it at its document offset
    (8,8), Chrome at (0,0); the client rects are identical)
    -- the standing root-box capture-convention asymmetry
    from the census caveats, not a layout difference.
    FLEX. Four defects. (i) The flex shorthand lost to the
    flex longhands regardless of cascade order or
    specificity: the shorthand was wired into none of the
    cascade's expansion sites, and the layout reader let any
    longhand override it -- Bulma's base flex-basis:0 /
    flex-grow:1 plus a media-query flex:none / width:50%
    produced a 1280-wide column where Chrome gives 664
    (x1a/x1c; the longhand controls x1b/x1f/x1g/x1h and the
    width-under-basis control x1d all match, and media
    evaluation itself is fine). FIXED, section 180:
    CssShorthand.ExpandFlex (the CSS Flexbox expansion:
    none = 0 0 auto, auto = 1 1 auto, initial = 0 1 auto,
    omitted shrink defaults to 1, omitted basis to 0%) wired
    into all three cascade sites, as section 174 did for
    display. (ii) A column flex item with flex-basis 0 / 0%
    in an indefinite-height container collapsed to zero
    height and took the container's height accounting with
    it (x5 family; with basis auto, or a definite container
    height, all correct) -- this is Gutenberg's shape
    exactly (.container{flex:1} between a header and a
    footer in a min-height:100vh column body: the container
    box was absent from the dump, the body stood at 800 and
    the footer sat at y=0). Two sub-defects: no automatic
    minimum size for flex items, and the column container's
    main size never took its min-height. FIXED, section 181:
    the item's content main size is measured once and serves
    both the basis-auto base and the automatic minimum
    (visible overflow only, capped by a finite max), and the
    column containerMain falls back to min-height. (iii)
    Absolutely-positioned children contributed to their
    parent's intrinsic (max-content) width: a relative flex
    item with a 32 px in-flow child and a 186 px abspos
    child measured 186 (x3). FIXED, section 182: the
    intrinsic-sizing walks (max-content, min-content,
    inline info, inline min width) skip out-of-flow
    children. (iv) Inline-level flex/grid containers did not
    shrink to fit: an inline-flex button with width:auto
    took the full containing-block width (1280 vs Chrome's
    34 icon-only / 101.3 with text) and then centred its
    icon inside the too-wide box (x4 family; the block-level
    control matches) -- the Vector dropdown's second half.
    FIXED, section 183: the shrink-to-fit width branch
    admits inline-level Flex/Grid boxes.
    FLEX / REPLACED. One more, proven against the live
    arXiv header: the logo img itself measured correctly
    (86.67x39) but its flex link measured 300 wide (x2c;
    the definite-width control x2d matches) -- the
    intrinsic measure took the img's raw intrinsic width
    instead of transferring its definite height through
    the ratio. For a viewBox-only SVG the host's intrinsic
    size is the default object size fitted to the ratio
    (the live logo: viewBox 0 0 246.98 111.12, no dimension
    attributes, CSS height 39px), so the ratio is right and
    the width is not a content width; section 176's used-
    layout transfer already used it correctly and the
    intrinsic path did not. FIXED, section 186: max-content
    and min-content measure a replaced element at
    height-times-ratio when a definite CSS height and an
    effective ratio both exist (the section 176 rule,
    box-sizing included). The inflated 300 px measure is
    also what collapsed arXiv's header nav (its script
    collapses the nav when the header overflows), so the
    census's stacked ds nav rides on this fix.
    GRID. The .mw-body shape stacked every item in one
    full-width column in DOM order (d1/d2 identical for the
    shorthand and the longhands; d4 the same). Four defects:
    grid-template-rows was never read (rows always sized to
    content; the container's height came from content alone
    -- d7: rows 10/10 and container ~20 against Chrome's
    50/70 and 120); grid-template-areas and grid-area were
    ignored (placement was pure row-major auto-flow; no
    spanning; items not stretched to their area); the track
    parser threw on minmax() / min-content / max-content /
    repeat(), discarding the whole columns template to a
    single full-width column (the Vector case); and the
    grid-template shorthand was never expanded by the
    cascade. (The d5 family's empty NCT dump is not a
    crash: with the rows template ignored, empty items make
    every box 0-height and the dump omits 0-height boxes in
    both engines.) FIXED, section 187: the parser accepts
    the full track grammar (named-line tokens skipped;
    auto-fill/auto-fit repeats rejected); track sizing
    measures content tracks from their span-1 items, grows
    tracks toward their growth limits with the free space
    (the maximize step), then divides the remainder among
    fraction tracks -- fraction tracks take no part in
    maximize, which the first full gate caught consuming
    the very space the fraction step divides (ParityChecks'
    own grid check failed on the same defect independently);
    areas are parsed and items placed into them with
    spanning and stretch, one-axis and auto placement
    flowing around the placed items; the grid-template,
    grid-area, grid-row and grid-column shorthands expand
    in the cascade. The pre-change stacked layout is kept
    verbatim as the fallback for a grid with no columns
    template and no areas.
    ABSOLUTE. Containing-block resolution through a static
    intermediate is correct (a2 matches). One defect: the
    static position of an out-of-flow flex child was the
    container's content origin, where Chrome places it as
    the sole flex item (a1: a centred 1x1 span in a 400x60
    centred flex container at (0,0) vs Chrome's
    (199.5,29.5)) -- the Vector hidden dropdown label's
    placement half, and arXiv's sr-only skip link ((23,5) vs
    Chrome's (1256,25)). FIXED, section 188: the flex
    collection site measures the child at its fit-content
    size (a probe layout in a throwaway scope, which
    registers nothing) and records the sole-item position
    (justify-content along the main axis, align-items /
    align-self across it); with an indefinite container
    height the extent falls back to the child's own size,
    which centres nothing -- the definite cases are exact.
    Gates: each landing green on defaults + ParityChecks
    (2779 -> 2816 over the nine sections, 37 checks);
    section 184 took three gate attempts (the recorded
    AbortSignal.timeout wall-clock flake once; once a check
    expectation of the tranche's own that was wrong --
    cross-container float avoidance is correct CSS, and the
    check page was fixed, not the engine) and section 187
    two (a build error in the tranche's own fallback
    signature, then the maximize/fraction defect above).
    Kevlar anchor at the tranche boundary: bb-replay pass
    done, 0 diagnostics, settled at 1315 elements -- the
    recorded state.
    Re-measurement (census instrument settings; snapshot
    20261207-065444-7d782ae7, browser a62bb4c / engine
    acece6b, dirty=false; raw outputs in C:\dev\sf-census-k3
    on the rig; paired / within / median edge / height-exact,
    census -> K3): arXiv 351/0/26.94/318 -> 351/271/0.43/320
    (median |dy| 26.94 -> 0.09; boxes with |dy| > 1: 345 ->
    21 -- the page ride is gone); Wikipedia
    1117/20/490.95/881 -> 1120/202/5.24/962 (median |dy|
    452.37 -> 3.05 -- the stacking catastrophe is gone; the
    Main Page rotates between captures, so the paired count
    moves); Gutenberg 333/3/219.49/138 -> 334/11/218.65/166
    (no box is displaced by more than ~365 px and none sits
    at the document top -- the footer-at-top signature is
    gone; the remaining error is a height ride of ~+210
    below a card rail whose links each carry dh +21.6 from
    chromeY ~771 down: the line-clamp transfer's territory
    and the K2 rail tail, not a positioning mechanism);
    sqlite 103/1/81.44/74 -> 104/47/4.04/75 (median |dy|
    81.44 -> 0.38 -- the +105 header shift is gone; the
    remaining tail is content-height accumulation below the
    header plus K6/K7, not positioning). Wikipedia's tail
    is likewise a height shortfall, not displacement: the
    page container is dh -193 at the top with dx/dy ~ 0 and
    the error accumulates downward -- the K2 residue class.
    Fixture spot re-runs on the final snapshot: f3b, x1a,
    x5 and d1 exit 0 (all failed before the tranche); f4b
    exits 1 on the root layoutRect convention alone, above.
    K3 REMAINDER (named, fixture-proven where stated):
    (i) a replaced element as a flex child takes the
    inline-run path, so a flex container whose only child
    is an img stands 43 tall against Chrome's 39 (x2e; the
    img itself is 39 in both, a plain-div child matches,
    and a block container's 43 is correct line-box
    behaviour) -- box generation does not blockify replaced
    elements under flex/grid parents, so the img enters
    flex layout as a run entry and picks up the line box's
    strut descent; census share: the arXiv header link's
    height (43 vs 39). (ii) Section 185 places a float
    that follows wrapped lines within its run at the run's
    top (recorded approximation in the code). (iii) Grid:
    negative line numbers and named-line placement are not
    supported, and a grid longhand written after the
    shorthand overrides it only through cascade expansion
    order. (iv) Section 188's indefinite-height fallback,
    above. The K1 remainder (ratio-only default sizing) is
    unchanged.
  - K4 Quirks-mode table behaviour: Hacker News only (of the
    five), but 703 of HN's 706 boxes trace here (lead 1):
    alignment inherited into the table (table placement +
    cell text) and empty spacer rows given no height. Pattern
    PROVEN (exact centring arithmetic, the missing-row
    inventory, and the -5-per-story drift all agree); the
    quirks inheritance cut-off is the standard mechanism and is
    the fixture question.
    Step 2 (2026-12-07): the fixture question is ANSWERED
    and the cluster is worked -- and the owed viewport-clean
    HN re-run came first, because it changed what the census
    numbers mean. THE INVALID VERDICT, ROOT-CAUSED: the
    compare judges each dump's page.layoutViewport; the
    Chrome capture fills that field from
    documentElement.clientWidth/clientHeight, and CSSOM View
    gives the root element the viewport special case only in
    no-quirks documents -- in quirks mode the special case
    moves to body, and the root's clientHeight is its own
    padding-box height. Probe pages through both engines
    (C:\dev\k4-fix on the rig) pin it exactly: quirks mode
    with 2000px of content records 1280x2016 on the Chrome
    side while its body clientHeight and innerHeight read
    800; standards probes read 800 throughout. Both engines
    laid HN out against 1280x800; the field is metadata only
    (the root element is excluded from both dumps). RUN-SETUP
    FIX (no product change): the Chrome dump's layoutViewport
    is set to the same dump's page.viewport (innerWidth /
    innerHeight; DSF 1, device metrics pinned) before the
    offline compare. VALID BASELINE (2026-12-07, snapshot
    20261207-065444-7d782ae7, browser a62bb4c / engine
    acece6b): paired 712 / within 3 / median edge error
    179.24 (layout category, max of the four edge deltas) /
    height-exact 671 / only-in-Chrome 32 / only-in-NCT 0.
    The census's indicative numbers (706/3/173.17/666/32)
    stand as read.
    FIXTURES (fourteen local pages: quirks and standards
    variants of seven shapes, C:\dev\k4-fix): the census's
    standard explanation is confirmed for one signature,
    refined for the second, and the third is not a quirks
    mechanism at all. Chrome's computed styles settle the
    model: the center element computes text-align:
    -webkit-center (a distinct value, returned verbatim by
    getComputedStyle); a table's INHERITED text-align reads
    start when the inherited value is -webkit-center (either
    mode) or the document is quirks (any value); a plain
    author center inherits into a standards-mode table
    normally; and an author text-align: center never moves a
    table box in either mode -- only -webkit-center centres
    block-level children, tables and fixed-width blocks
    alike, and it keeps centring through plain descendants
    (a div inside center centres its own block child) and
    inside a cell (HN's vote-arrow center centres its div in
    Chrome; NCT placed it at the cell edge). NCT before the
    fix had none of this: no compatibility-mode
    representation anywhere (the importer dropped the
    doctype with the diagnostic "compatibility mode is not
    represented"), center computed plain center, and block
    layout centred a TABLE child under any center-valued
    container -- the fixture shapes diverged from Chrome in
    five distinct ways.
    FIXED, section 189 (engine 9feaefd, browser a3fe72d):
    the mode is represented end to end -- lexbor computes
    it (its document compat_mode, tokenizer force-quirks
    included); the native shim emits it as event kind 7
    ahead of the walk; ParsedHtml carries it; HtmlImport
    records it on BrowserDocument.CompatMode; script reads
    it as document.compatMode (BackCompat for quirks,
    CSS1Compat otherwise, limited-quirks included --
    Chrome-probed). The center UA rule yields
    -webkit-center; the cascade cuts text-align inheritance
    into a table box under quirks (any value) or an
    inherited -webkit-center (any mode), the table's own
    cascaded value untouched and inheriting into its cells
    normally; block layout centres block-level children
    only under -webkit-center; inline layout maps
    -webkit-center to center. The doctype NODE is still not
    kept (document.doctype stays null); only the mode is
    recorded.
    SPACER ROWS. HN's 32 missing boxes are exactly its
    cell-less rows: thirty spacer rows at height:5px, the
    10px row in #hnmain and the 10px morespace row. Chrome
    boxes them in BOTH modes, as it boxes a row whose only
    cell is empty when the height is on the row; NCT
    generated row heights from cells alone, so both shapes
    collapsed to zero height and vanished from the dump.
    FIXED, section 190 (engine 295d713, browser 327a193):
    a row element's specified height is the row's minimum
    height (CSS 2.1 17.5.3) -- TableFormatting seeds the
    row tracks with the minimums the table site resolves
    from each row's height (lengths only; percentages
    behave as auto against the indefinite table height);
    taller cell content still wins.
    Gates: each landing green (Checks 2816 -> 2830 ->
    2840, 0 failures; ParityChecks exit 0 at both).
    Kevlar anchor at the tranche boundary: bb-replay pass
    done, 0 diagnostics, settled at 1315 elements -- the
    recorded state, unchanged.
    Re-measurement (same instrument settings and the same
    run-setup correction; snapshot 20261207-073634-fa95aa6b,
    browser 327a193 / engine 295d713, dirty=false; raw
    outputs in C:\dev\k4-work on the rig; HN rotates between
    captures, so the paired count moves): 712/3/179.24/671
    with 32 only-in-Chrome -> 744/523/0.40/707 with 0
    (paired / within / median edge / height-exact /
    only-in-Chrome). Body dh: census -174 -> -4 (its dx/dy
    of 8 is the recorded Chrome-side capture artifact). All
    three census signatures are gone from the live page.
    K4 REMAINDER (named): (i) the header logo cell: the
    anchor wrapping the 20px logo img measures 42.8 wide in
    NCT against Chrome's 20 (the img itself is 20x20 in
    both), the cell follows it (46.8 vs 24), and the
    header's inline content shifts ~22.6px -- all 13
    beyond-20px boxes in the after run are this cell and
    its dependents. Not a quirks mechanism and not one of
    the cluster's signatures: an inline-measurement question
    around an anchor wrapping a block replaced element,
    mechanism not isolated. (ii) One footer table sits at
    dy +6 with dh 0 (four boxes, its row and cell included).
    (iii) The remaining beyond-tolerance mass is the
    recorded font-metric drift class (157 of 228 beyond-1px
    boxes at <= 2px by the max-edge measure). (iv) The
    doctype node itself is not represented (document.doctype
    null); only the mode is. (v) A table's align attribute
    still maps to text-align as a presentational hint where
    a browser maps align=center on a table to auto margins
    -- unprobed, no HN share.
  - K5 Stylesheet loading -- `@import` dropped: kernel.org.
    NCT's own stderr diagnostic: `Style: at-rule without a
    block skipped: @import "normalize.css"`. Proven
    consequences: the body margin survives in NCT (client rect
    (8, 8, 1264 wide) vs Chrome (0, 0, 1280)), the banner is
    33 px taller (h1 metrics from the missing sheet), and all
    265 paired boxes are beyond tolerance. PROVEN.
    Step 2 (2026-12-07): the cluster is worked. TODAY'S
    HANDLING, AS FOUND (code-level): the engine parser is
    synchronous and pure (text -> sheet) and cannot fetch;
    an @import is a `;`-terminated at-rule, so it fell into
    the generic "at-rule without a block skipped" diagnostic
    and was dropped whatever its position; nothing anywhere
    resolved one. The cascade's source order is a rule's
    flattened position across the sheet list, then position
    within the sheet's rule list (BrowserSelector.Order is
    stamped at parse but never consumed for ordering), so
    splicing an imported sheet's rules into the importing
    sheet at the import point is order-exact; the only
    consumer of a sheet's BaseUri was font-face collection.
    FIXTURES (twelve local pages, C:\dev\k5-fix on the rig,
    served over loopback HTTP through the same instrument;
    Chrome 158 reference values): the kernel signature
    (imported body margin: Chrome's first box at (0,0) vs
    NCT's (8,8)); ordering (imported rules lose ties to the
    importing sheet's later rules and to later document
    sheets, and stand otherwise); media-qualified imports
    (the max-width import applies at 1280, the min-width
    one does not); nesting; a cycle (both sheets' own rules
    apply, the chain cut); a late import (ignored); an
    @layer statement before an import (valid, applies); an
    @layer BLOCK before an import (the import is dropped --
    only statements may precede, Chrome-confirmed); a
    supports-qualified pair (bare-declaration form:
    supports(display: block) applies in Chrome, an unknown
    value's does not); a layered import (loses to the
    importing sheet's unlayered rule, keeps its other
    property); an inline <style> import; and an imported
    sheet's @font-face with a stylesheet-relative src (the
    section-173 interaction: Chrome measures the face's own
    metric, NCT the fallback's). Pre-fix NCT failed every
    case but the two ignore-cases it matched by dropping
    everything; post-fix all twelve fixtures exit 0 with
    NCT's boxes identical to Chrome's on every measured
    box. FIXED, section 191 (engine 4cb78d6, browser
    8ea8b6b): the parser records @import rules in their
    valid position (the window: only @charset rules,
    @layer statements and other imports may precede; the
    first style rule, block at-rule or other statement
    closes it; inside a block an import is never valid)
    and, given an import resolver, splices the imported
    sheet in at the import point (layer order registered,
    font faces and rules appended in order, diagnostics
    carried over). ParseImported parses the imported text
    under the import's layer / supports / media conditions
    as its initial context. The supports() argument admits
    the bare-declaration form Chrome accepts, wrapped for
    the shared evaluator (the first Checks attempt failed
    exactly here: CssSupports wants the parenthesised
    term). @font-face rules carry their declaring sheet's
    base URI (stamped at parse), and font collection
    prefers it, so an imported sheet's faces resolve
    against the imported sheet. In the browser, collection
    (linked, inline <style>, iframe child) and the dynamic
    link path expand imports through a probe parse plus an
    expansion pass: each import is fetched through the
    checked transport against the importing sheet's URL
    (the document's for inline styles), cycles cut by the
    chain of sheets being expanded, a failed or non-2xx
    import splicing nothing; the imported texts join the
    sheet's stored text so imported @keyframes survive.
    Gates: Checks 2840 -> 2865 ok / 0 failed (third
    attempt: attempt 1 the supports form above, attempt 2
    the section-115 picker-intent flake that attempts 1
    and 3 pass); ParityChecks exit 0. Kevlar anchor at the
    boundary: bb-replay pass done, 0 diagnostics, settled
    at 1315 elements -- the recorded state, unchanged.
    Re-measurement (snapshot 20261207-083201-b46d0f65,
    browser 8ea8b6b / engine 4cb78d6, dirty=false; raw
    outputs in C:\dev\sf-census-k5): kernel.org, census ->
    post-K2 -> K5: 265/0/56/11 -> 265/0/117/116 ->
    265/35/7.76/116 (paired / within / median edge /
    height-exact; the median is the max of the four edge
    deltas). The stderr no longer carries the @import
    diagnostic; the root box sits at dx 0 / dy 0, and 247
    of 265 boxes intersect their Chrome pairs (19 at
    census). The control, arXiv, is unmoved (351/271/
    0.43/320 post-K3 -> 351/270/0.43/319; page-rotation
    noise). K5 REMAINDER (named): (i) kernel's residual is
    not import-shaped: body dh +52 of content-height
    accumulation (the K2 residue / font-metric class), and
    one table cluster -- the #latest table and its button
    sit ~103 px left of Chrome's with dy ~0 -- a placement
    question for the generalisation gate to cluster.
    (ii) A dynamic <style> element's imports are not
    expanded (its sheet applies synchronously; the parser
    records and diagnoses them); shadow-tree sheets are
    likewise unexpanded (no fetch context). (iii)
    Anonymous-layer names are minted per sheet, so an
    anonymous layer in an imported sheet can share a name
    with one in the importing sheet -- the standing
    multi-sheet approximation, unchanged. (iv) An import
    fetch is a checked fetch like any other: a page
    without the network capability fails its imports
    closed, with the parser's not-loaded diagnostic.
  - K6 SVG image paint: sqlite logo (lead 3). Correct box,
    black paint. Paint-side, recorded for the generalisation
    gate; separable from K1's sizing signatures (same
    subsystem).
    Step 2 (2026-12-07): the cluster is worked. BASELINE,
    PIXEL-LEVEL (the geometry instrument cannot see paint): on
    the K5 snapshot the logo crop -- the box is (9,1) 200x101 in
    BOTH engines' dumps -- measures 97.0% #000000 with 5
    distinct colours in NCT against Chrome's white 69.4% /
    #003b57 8.4% / #0f80cc 6.2% with 509 distinct colours.
    FIXTURE REDUCTION (eleven local SVG-as-img pages through
    the same instrument, pixel samples, Chrome 158 references;
    C:\dev\k67-fix on the rig): the control (fill as a
    presentation attribute) paints; every shape whose paint
    lives in a style attribute or a <style> element falls to
    black or loses -- a style-attribute fill, a <style> rule, a
    style inherited through a <g>, a style-carried stroke with
    fill:none (its interior filled black too), style opacity,
    currentColor against a style-carried color, and a style
    attribute competing with a presentation attribute (the
    attribute won, against the cascade order). A gradient fill
    paints NOTHING (the sample stays page white) -- the
    painter's documented not-in-v1 boundary, a separate
    feature, not this mechanism. MECHANISM (code-level):
    SvgImageRasterizer handed SvgPainter an empty style map,
    so a fetched SVG got no cascade at all; the painter
    resolves computed style, then the presentation attribute,
    then the inherited/initial values, so an element styled
    only by a style attribute or a sheet fell back to the SVG
    initials (fill black, stroke none). The banner is the pure
    case: an Inkscape export carrying ALL its paint in style
    attributes (zero fill attributes in the file). FIXED,
    section 192 (browser f41979e; no engine change): the
    rasterizer cascades the image document itself -- the UA
    sheet plus the document's <style> elements in document
    order, parsed against the image's URL, resolved by the
    engine cascade with the raster size as the media viewport
    (the treatment a child frame's document gets) -- and hands
    the computed styles to the painter. Presentation
    attributes still carry whatever the cascade leaves unset;
    external references are still never fetched (an @import
    in an image sheet records unresolved, as any parse without
    a resolver); a cascade failure falls back to the empty
    map rather than losing the image. POST-FIX: every fixture
    sample matches Chrome (the opacity blend within one
    channel on one sample); the local banner copy reads white
    68% / #0f80cc 18% / #003b57 11% with 95 distinct colours
    against Chrome's 69% / 6% / 8% with 505 -- the dominant
    structure matches, and the share difference is the
    gradient remainder below. GATES: Checks 2874/0 (section
    192's 9 checks), ParityChecks 0; kevlar anchor at the
    tranche boundary identical (1315 elements, 0
    diagnostics). RE-MEASUREMENT (snapshot
    20261207-090340-e807d732, browser 4e3c86a / engine
    4cb78d6, dirty=false; raw outputs in C:\dev\k67-fix\final):
    the live logo crop is white 68.2% / #0f80cc 17.6% /
    #003b57 11.0%, 95 distinct colours (Chrome 69.4% / 6.2% /
    8.4%, 509) -- the black is gone. The page's geometry reads
    are capture-variant (the sponsor script rotates): the
    pre-tranche baseline read 104/52/0.90-1.02/75 and the
    final read 104/47/4.04/75 (paired / within / median edge
    / height-exact), with the beyond-2px structure identical
    in both runs (a uniform dy +64.38 ride on the content link
    list below the header -- the standing below-header
    accumulation the K3 addendum named, not a header
    mechanism); neither landing in this tranche can move a
    box (192 is paint-path only, 193 is checks only). K6
    REMAINDER (named): (i) gradient fills -- with patterns,
    markers, filters, masks and clip paths -- remain
    SvgPainter's documented not-in-v1 boundary: the banner's
    one gradient-filled path of ten paints nothing, which is
    the whole remaining pixel difference in the crop
    (Chrome's gradient intermediates are its extra ~410
    colours); a linear-gradient slice is separable and
    unbuilt. (ii) The cascade's diagnostics statics
    (LastTimings / LastInlineDiagnostics) are shared with the
    page path, so an image decode on another thread can
    overwrite them between a page cascade and its read --
    diagnostics only, no computed result is affected;
    recorded, not fixed.
  - K7 Menubar text/padding metrics: sqlite. Menubar items
    uniformly ~24 px narrower and ~12 px shorter with
    cumulative dx drift along the row (to -154); branch
    (padding not applied vs font metrics vs the menubar CSS
    block not applied) INFERRED.
    Step 2 (2026-12-07): the branch is ANSWERED and the
    cluster is worked -- the mechanism is section 178's,
    already landed in K1; this step identifies it, proves the
    shape on a fixture, and pins it (Checks section 193; no
    product change). THE SHAPE (from the live stylesheet):
    .mainmenu ul li { float: left }; each item a block link,
    .menu ul li a { display: block; padding: 0.7ex 1.4ex };
    body font Verdana at the default 16px. THE MECHANISM:
    before section 178 the ex unit did not exist, so an ex
    length resolved to nothing and the padding was zero on
    both axes; the arithmetic is exact -- Verdana's x-height
    at 16px measures ~8.7px, so 2 x 1.4ex ~ 24px of width and
    2 x 0.7ex ~ 12px of height, the census's deltas to the
    pixel. The other two branches are refuted: the sheet
    applied (the items float, the links are block) and the
    text measures within the standing drift class. FIXTURE
    PROOF: a local page carrying the exact shape (floated li,
    block link, the two-value ex padding, the live texts, the
    Verdana stack) through the controlled instrument matches
    Chrome on every item -- 71.23/71.45/146.58/103.34 wide,
    31.19 tall, tiling x 0 / 71.23 / 142.69 / 289.27, NCT
    within 0.07px on each -- identically before and after
    this tranche, and the live page's items pair within
    0.6px in both tranche runs with no cumulative drift (dx
    within +-0.6 on every paired item). PINNED, section 193
    (browser 4e3c86a; 4 checks: the first item's width and
    height against the Chrome-measured fixture values, the
    items tiling, the fourth item's x against the no-drift
    expectation). Gates: Checks 2878/0, ParityChecks 0. K7
    REMAINDER: the uniform dh +0.22 on every menubar item is
    the recorded font-metric drift class, not this cluster;
    nothing else of K7 remains.
- **Generalisation gate (2026-12-07) -- measurement only,
  no product change:** the exact landed tree measured --
  snapshot 20261207-091847-94e051cb (browser a03a132 /
  engine 4cb78d6, dirty=false; a03a132 is records-only on
  4e3c86a, so the tree is the K6/K7 landing tree) vs
  Chrome for Testing 158.0.8127.88, UA pinned identically,
  1280x800, --settle stable, tolerance 1px, layout
  category. The census metric definitions were re-derived
  and verified to reproduce all six census headlines
  exactly from the census raw compares before any gate
  number was taken. Raw outputs in C:\dev\sf-gate on the
  rig.
  PER-SITE VERDICTS (paired / within / median edge /
  height-exact / intersecting / only-Chrome / only-NCT;
  census -> gate):
  - Wikipedia: 1117/20/490.95/881/100/5/3 ->
    1120/202/5.24/962/757/3/3. The same main-page
    rotation was served to both engines (headlines
    identical to the K3 re-measurement); the verdict
    rests on the paired boxes plus the structural
    decompositions below, not on rotation-sensitive
    aggregates.
  - Hacker News: census-indicative 706/3/173.17/666 ->
    744/523/0.43/707/740/0/0 (the K4 viewport-clean run
    read 744/523/0.40/707/0/0; the median difference is
    rotation noise). The layoutViewport metadata
    correction (the Chrome dump's layoutViewport set to
    its viewport, the K4 rule) was applied; the root box
    is excluded on both sides.
  - kernel.org: 265/0/56.00/11 -> 265/35/7.76/116/247/0/0,
    identical to the K5-final read.
  - arXiv: 351/0/26.94/318 -> 351/271/0.43/320/328/1/2.
    NCT alone generates the #ds-nav-toggle button
    (44x44) and its SVG -- a script/media responsive-state
    difference at the header; Chrome's capture shows the
    full nav with no toggle.
  - Gutenberg: 333/3/219.49/138 ->
    334/11/218.65/166/68/0/0, identical to the K3 read;
    the page is now a two-feature page (below).
  - SQLite: 103/1/81.44/74 -> 104/47/3.97/75/78/0/0.
    Sponsor equivalent-state: the height multiset
    {54.7, 58.0, 62.0, 91.3} and widths {200 x4} are
    exactly equal in the two engines; per-slot pairing
    differences are the randomised sponsor order, as
    established in K1.
  - GNU (www.gnu.org): NOT MEASURED. The host was
    unreachable from the rig for the whole gate window
    (the capture fetch failed on a connection timeout;
    three independent probes over ~25 minutes also timed
    out, for www.gnu.org and gnu.org alike). It captured
    normally on 2026-12-06 (the stage-D publish) and
    failed the 2026-12-07 00:00 publish capture the same
    way. A rig-egress/network condition; no product
    conclusion is drawn and the GNU verdict is deferred
    to the first window in which the host answers.
  KEVLAR: bb-replay rebuilt against the landed tree --
  pass done, 0 diagnostics, settled at 1315 elements,
  identical to the recorded state.
  FIXTURE BATTERIES on the landed tree: K5 import matrix
  12/12 exit 0. K1 sizing 6/7 exit 0; the svg page exits
  1 with a divergent set byte-identical to the K1-era
  compare -- the ratio-only remainder case and its
  displacement tail, unchanged, not a regression. K3
  battery 39/51 exit 0; the 12 exits were diffed
  box-by-box against their tranche-era compares: 8 are
  identical to their recorded states (f4b is the BODY
  layoutRect convention only; the x2e family is the
  recorded dh +4 flex-child-replaced strut remainder),
  x2c/x4/x4d are BETTER than their stored compares
  (sections 186 and 183; the stored compares predate
  those landings), d5c improved (paired 0 -> 2). No K3
  regressions. K4 battery: every fixture's measured
  content boxes match Chrome; the exits are the BODY
  root-box convention (height:100%) only. Two K4 surface
  notes: (i) the cs probes' computed values match Chrome
  except the table-cut elements' textAlign, where NCT's
  getComputedStyle returns "" where Chrome returns the
  resolved initial "start" -- the section 189 layout
  effect is intact (all geometry matches; live HN is at
  its K4-final state); whether NCT returned "start" at
  section 189 time is not established by surviving
  evidence, so this is recorded as a computed-style
  surface difference, not a proven regression. (ii) NEW
  FINDING, family D: a static 3-line <pre> lays out as
  ONE line in NCT (18px) against Chrome's three (45px),
  identically for parser-delivered and script-set text;
  author white-space:pre on a div matches Chrome
  exactly, and white-space:pre-line gives 1 line in NCT
  against 3 in Chrome. Two mechanisms: (D1) the
  UA/default white-space:pre for <pre> does not reach
  line construction (author-specified pre works);
  (D2) white-space:pre-line is not honoured in line
  construction at all. Live Group A share as captured
  is zero (no paired PRE boxes on any of the six gate
  compares); <pre> is the canonical code element, so
  Group B's documentation sites would meet it
  throughout.
  RE-CLUSTERING into mechanism families (replacing
  K-origin bookkeeping):
  A. Formatting-context height and flow participation.
     - Wikipedia -193.4 (the .mw-page-container dh):
       FIRST DIVERGENT CHILD IDENTIFIED. Flow is exact
       (all deltas <= +0.3) through #mp-topbanner,
       #mp-upper, #mp-middle and #mp-lower; the first
       divergence is inside #mp-bottom:
       #mp-sister-content -192.0, partly offset by
       #mwKg (language links) +72.0, netting #mp-bottom
       -119.8. The sister-projects list: Chrome lays
       its 12 items in 2 columns x 6 rows (items 477
       wide, list 384 tall); NCT lays them in 3 columns
       (items 320 wide, list 192 tall) -- a
       column-count / flex-basis width outcome, the
       single largest Wikipedia contributor. #mwLA's
       +72 has identical row/column structure in both
       engines (65 items, 10 rows): a within-list
       height difference (margins/line-height per
       group), not a column outcome. Above that level:
       content container -149.5 = content-text -115.5
       + ~-32 elsewhere in #bodyContent (incl. the
       language button -2.0; the remaining ~-30 not
       decomposed to one child in this pass); footer
       container -44.0 is a NET of #footer-icons +56.0
       (its list wraps to 2 rows in NCT against
       Chrome's 1; the footer PICTUREs +8.0/+9.7,
       family B) offset by ~-118 in the footer's
       remaining components (not decomposed below the
       container in this pass). Page total -193.4 =
       -149.5 + -44.0 (+0.1 rounding). Above
       #mp-bottom every displacement is inherited; the
       growth is local to the two lists named.
     - kernel.org +51.7 (body dh): BOUNDARY-INTRODUCED
       plus two local growths, NOT distributed; the
       decomposition is exact (4.9 + 32.1 + 14.7 =
       51.7). (i) +4.9 from ONE row of the #latest
       table: the button link inside #latest_button is
       4.9 taller (metrics/button class); everything
       mid-page then rides at a constant +4.9/+5.0
       (inherited), with a further +0.9 within-line
       baseline offset on the #releases rows' inline
       contents (drift class). (ii) A +32.1 boundary
       step in the spacing immediately above
       #contentinfo: no box with Chrome-y in [560,800]
       differs in height except the footer itself --
       a margin/spacing contribution at the footer
       boundary. (iii) The footer's own +14.7, all
       inside #donors: the donor logo links measure
       dw -16 / dx +6 each and the address block grows
       +14.7 (the logo line reflows taller). The
       K5-named #latest placement cluster is pinned:
       the table's dx = -102.6 with dw = +102.6 and
       the RIGHT edges aligned -- NCT computes the
       table 102.6 wider and it grows leftward; both
       named cells (#latest_link, #latest_button) are
       width-exact.
     - SQLite +64 (this capture; +64.38 in the K6-era
       capture) -- Q5 ANSWERED, and the advisor's
       prior REFUTED: it is not one upstream float
       contribution, and the header contributes
       nothing (every header box is within tolerance).
       The displacement is acquired inside the right
       sidebar's navigation list (div.rightsidebar
       dh +64.0 at dy 0), in quanta at the only two
       list items (of 14) that contain nested ULs:
       each contributes +32 of flow displacement but
       only +16 of own height -- +16 above its nested
       UL (inside the item's height; the nested UL
       sits exactly +16 lower relative to its item in
       both items) and +16 more below the item (not
       in its height; it displaces the next sibling).
       Item-top dy: item5 0 -> item6 +32 -> item7 +64,
       constant thereafter. The signature is the
       nested UL's UA margins (1em = 16.0 at the
       sidebar's 16px) surviving in NCT where Chrome's
       are zeroed or collapsed through -- margin-top
       held inside the item's height, margin-bottom
       collapsing through the item's bottom. The exact
       sub-mechanism (the site sheet's reset not
       reaching nested ULs vs a margin-collapsing
       difference) is the correctness block's fixture
       question; the gate pins the boundary (the
       nested-UL boundaries inside the sidebar list),
       the quantum (2 x 16 per item) and the count
       (2 items).
     - Gutenberg rail tail: after the two transferred
       features are accounted, NO third mechanism of
       size remains. This capture: body dh +382.0.
       The slogan pair ~-36 is family C (clamp()).
       The card growth ~+418 roots in the unclamped
       card titles (family D): the title spans sum
       +1322.9 gross over 20 cards, the first rail's
       card links each carry dh +173.4, the
       .cover_title cells carry the same growth, and
       the .cover_image cells carry it again by flex
       stretch -- the same growth counted in a
       stretched sibling, not a separate mechanism;
       the 66 card-link boxes' +3170 dh sum is the
       same growth aggregated at the link level
       (ancestor counting). Remaining after C and D:
       .category-grid +65.6, .info-box +48.1 over 4,
       per-card sub-10px tails.
  B. Replaced-element sizing and box participation.
     - HN logo link (the K4 remainder): REPRODUCED and
       bisected. The bare shape (an anchor wrapping
       only an 18x18 bordered img, in a table cell)
       measures 20 wide in BOTH engines in all
       variants (plain cell, whitespace around the
       img, plain div). The live shape -- the img is
       y18.svg with display:block, in a cell carrying
       style="width:18px;padding-right:4px" inside a
       padded width:100% table -- reproduces at 221.9
       wide in NCT against Chrome's 20, for an
       SVG-with-attributes img, a viewBox-only SVG img
       and a raster GIF alike: not an SVG mechanism.
       Bisection: removing the cell's specified width
       restores NCT to 20 (Chrome then reads 236.9,
       its own distribution); the doctype (quirks vs
       standards) and the <center> wrapper are not
       factors. Mechanism: when a table cell has a
       specified width, NCT measures the inline-level
       wrapper of a block replaced element at (or
       near) the cell's distributed width instead of
       the replaced element's width -- the live +22.8
       (anchor 42.8 vs 20) and the fixture's +201.9
       are the same mechanism at different
       distributions. The advisor's hypothesis is
       SUPPORTED with that refinement: this family's
       intrinsic-width / inline-contribution axis,
       triggered by the specified-width cell.
     - Carried family-B items, states unchanged:
       flex/grid blockification of replaced children
       (the K3 remainder; container 43 vs 39 on the
       arXiv header link); the ratio-only default
       sizing remainder (the K1 svg fixture case,
       byte-identical at the gate); picture-source
       authority (the section 179 recorded divergence:
       the cascade mirrors selection on media/srcset
       presence, the host also weighs type/candidate
       validity -- two selectors of one fact); the
       Wikipedia footer PICTUREs (+8.0/+9.7, above);
       height-constrained transfer (closed in K1 for
       the measured shapes).
  C. CSS value evaluation -- MEASURED STATE (fixture,
     1280 viewport): font-size clamp(20px, 5vw, 40px)
     gives an 18px line box in NCT against Chrome's 47
     (clamp() not evaluated; the size falls back to the
     default); width min(200px, 50%) gives 1264 (full
     width) against 200; width max(200px, 50%) gives
     1264 against 632. calc(100px + 10%) gives 226.4 in
     BOTH engines -- basic calc() arithmetic works;
     the min()/max()/clamp() functions are not
     evaluated in the shared value layer. Live share:
     the Gutenberg slogan pair ~-36.
  D. Line construction -- MEASURED STATE: (i)
     line-clamp: the Gutenberg accounting above (the
     card-title growth is this family's whole live
     mass). (ii) The section 185 approximation, now
     fixture-pinned: a float inside inline content
     after ~3 lines of text sits at the run's top in
     NCT (y 16) against its line's top in Chrome
     (y 56) -- a 40px placement difference (2 lines x
     20px) with the paragraph's total height identical
     (80 in both). (iii) The <pre> finding above
     (D1/D2).
  THE FIVE DISCRIMINATING QUESTIONS:
  Q1. minmax(100px,1fr) 1fr in a 300px grid: NCT reads
      100/100; Chrome reads 150/150. The advisor's
      expectation of current behaviour is confirmed
      exactly -- 100px of the container is left
      undistributed; the minmax track's fraction
      growth never happens.
  Q2. Nested @import conditions: DROPPED in NCT, for
      both condition kinds. Under an enclosing
      (max-width: 100px) import (false at 1280), the
      nested sheet's rules apply in NCT (target
      333x33) and not in Chrome (1264x18); under an
      enclosing supports(not (display: block)) import
      (false), the nested rules likewise apply in NCT
      (111x11) and not in Chrome. The true-condition
      control ((min-width: 100px)) applies correctly
      in both engines (222x22). One level of
      conditions is honoured (the K5 matrix); the
      second level loses the enclosing context.
  Q3. Anonymous layers across sheets: THEY COLLIDE in
      NCT. Sheet 1's anonymous layer carries width
      100; sheet 2 declares a named layer (150)
      before its own anonymous layer (200). Chrome
      reads 200 (distinct layers; the later anonymous
      layer is last). NCT reads 150: the second
      sheet's anonymous rules joined the FIRST
      sheet's anonymous layer (position 1), below
      the named layer -- the per-sheet minted name
      collides in the shared layer registry, as the
      K5 remainder suspected.
  Q4. Speculative-layout isolation: ONE EXPOSED SITE,
      measured. Code audit: the section 188 flex
      probe runs in a throwaway PositionedScope with
      floats null (clean by construction; its fixture
      matches Chrome exactly, the abspos child at the
      same box); a BFC's floats get a fresh context
      inside layout (section 184), and a fixture with
      a float inside a narrowed BFC matches Chrome on
      every box -- no float leak. BUT the section 184
      float-narrowing path in block layout probes the
      SAME child up to seven times against the REAL
      PositionedScope with no rollback: an abspos
      descendant of the probed block (with no
      positioned ancestor) registers once per attempt,
      at each attempt's static position, and
      ResolvePositioned lays out every registration.
      Fixtures: beside a 200px float, a narrowed
      BFC's abspos descendant (50x30, static position)
      reads as one box spanning width 250 (the union
      of the probe-position and final-position
      fragments) against Chrome's single 50-wide box
      at the final position; in the drop-below case
      the same descendant reads 50x130 spanning both
      positions against Chrome's 50x30 at the final
      one. The BFC's own box is exact in both
      fixtures -- the leak is confined to the
      positioned registrations of abandoned
      candidates. (The dump reports the union of an
      element's fragments, which is what makes the
      double layout visible as one fat box; in paint
      the descendant is drawn once per registration.)
  Q5. Answered in family A (SQLite): the nested-UL
      boundaries inside the sidebar list, 2 x 16px
      per item, 2 items -- not one upstream flow
      contribution.
  STATE LIMITATIONS per verdict: Wikipedia -- one
  rotation served to both engines (headlines identical
  to the K3 run); structural claims rest on paired-box
  decomposition. HN -- rotation noise on the median
  only (0.43 vs 0.40); the metadata correction is a
  dump correction, not a product behaviour. SQLite --
  sponsor order randomised; the verdict rests on the
  multiset equality plus the non-sponsor structure.
  Gutenberg / kernel / arXiv -- independently loaded
  pages; no rotation-sensitive content identified in
  the compared boxes. GNU -- unmeasured (above). All
  geometry is settle-stable geometry; equivalent
  content beyond the noted cases is not established.
- **Reprioritised backlog** (stage rule: causes shared across
  several of the five first, then boxes affected; this is the
  fix order for step 2):
  1. K2 block/text height accumulation -- 5 of 5 sites, ~970
     own-size-error boxes among the five plus the displacement
     tail.
  2. K1 replaced-element intrinsic sizing -- 3 of 5 sites
     (+ sqlite); the largest single contributor to Wikipedia's
     dy growth.
  3. K3 positioning (floats / grid / flex / absolute) -- 3 of
     5 sites (+ sqlite); carries arXiv's 315 displaced boxes
     and Wikipedia's grid/header cases.
  4. K4 quirks-mode table behaviour -- 1 of 5 sites but 703
     boxes on HN; the mechanism is general (any no-doctype
     table page).
  5. K5 `@import` loading -- 1 of 5 sites, 265 boxes, narrow
     mechanism, already diagnostic-proven.
  6. K6 / K7 sqlite paint + menubar metrics -- the
     generalisation-gate site's residuals.
- **Capture-state caveats (recorded so the numbers are read
  correctly):**
  - The instrument returned an INVALID verdict for Hacker News:
    Chrome's effective layout viewport measured 1280x1214 vs
    NCT's 1280x800 (the other five sites match at 1280x800).
    Layout widths agree (1280 both), both sides settled, and
    the HN signatures are exact-arithmetic and corroborated by
    the user's independent viewport observation, so the HN
    evidence is reported as indicative; a viewport-clean HN
    re-run is owed before any HN fix is called measured.
  - Root-box heights are not comparable on Wikipedia and
    Gutenberg: NCT reports the BODY box at the 800 px viewport
    height where Chrome reports the full document height (a
    capture-convention asymmetry on `height: 100%` bodies).
    Cluster evidence above uses child boxes, not body heights.
  - Gutenberg's footer pairing (dy = -3189) is read as
    placement (the block's own dh = 0 and its children pair
    consistently), not as a pairing error.
- **Next discriminating evidence:** one reduced fixture per
  cluster in backlog order (K2 line-height/margin pair, K1
  sized-image trio, K3 float + grid pair, K4 quirks table,
  K5 @import page), each run through the same instrument
  before and after its fix; the Group A generalisation gate
  (GNU, sqlite) closes the stage.
- **Evidence reference:** this entry; raw compare/layout/report
  outputs in `C:\dev\sf-census` on the rig (2026-12-06);
  snapshot `20261206-235913-1321d7c5`.
- **CORRECTNESS-BLOCK ADDENDUM (advisor step 3, 2026-12-07):**
  the block works the gate's confirmed correctness items in
  the advisor's priority order; each item lands with its own
  Checks section (195 onward -- 194 was taken by the DS
  tranche's additive-registration landing) and its own entry
  here and in the ledger.
  ITEM 1 -- GRID repeat() BOUND (Checks section 195,
  LANDED). Probes first (fixtures in C:\dev\cb-fix\r1 on the
  rig; the controlled instrument, Chrome for Testing
  158.0.8127.88): NCT's eager expansion matched Chrome's
  item positions exactly at repeat counts making 3 / 1,000 /
  50,000 / 100,000 / 200,000 / 1,000,000 tracks (the full
  NCT run of all sizes took 5.0s). Two divergences. (1) A
  nested repeat() -- repeat(2, repeat(3, 10px)) -- is
  invalid grammar (a repeat() body admits no repeat());
  Chrome drops the declaration (its items stack at 1264px
  full width) while NCT expanded it (items 10px wide at
  x 8/18). (2) The hostile count: Chrome, probed directly
  over CDP, honours repeat(2147483647, 10px) -- its items
  render 10px wide -- because it sizes repeated tracks
  lazily; NCT's eager expansion of that declaration set out
  to allocate on the order of a hundred gigabytes of track
  list at parse time, so one hostile declaration was a
  memory denial of service against any page load. Fix
  (engine 2acff95): GridFormatting.ParseTemplate caps
  expansion at 1,000,000 tracks per template -- counted in
  expanded tracks, so multi-track bodies and multiple
  repeats share it, checked before the offending repeat()
  expands -- and a nested repeat() raises FormatException;
  both reach the existing unreadable-template handling (the
  stacked single-column fallback with a diagnostic). Chrome
  stays exact far past the bound (10,000,000 tracks
  measured exact; the hostile count honoured), so past the
  bound NCT diverges BY DESIGN: the bound is a robustness
  limit, not a behaviour match, and the engine's class
  documentation says so; NCT is exact through the bound.
  Post-fix fixture re-runs through the worktree build: the
  nested page stacks at 1264px, matching Chrome; the
  hostile page renders in ~3s, items stacked at the
  container's width, the rest of the page normal. Checks
  2916/0 (section 195's 10 the only additions), ParityChecks
  exit 0.
  ITEM 2 -- SPECULATIVE-LAYOUT STATE ISOLATION (Checks
  section 196, LANDED). The gate's Q4 named the section 184
  float-narrowing probes; the audit covered every LayoutBox /
  LayoutRun call site in DocumentLayout. FIVE speculative
  sites found: (1) the section 184 attempts in block layout
  (an initial probe, up to five definite-width attempts, up
  to two auto-width attempts, all against the real
  PositionedScope); (2) the flex column content measure
  (ContentMain -- its result is a height only, the item is
  laid out again at placement); (3) the flex column run-entry
  measure (height only, re-laid at placement); (4) the flex
  stretch re-layout (the natural layout is discarded when
  align-items: stretch re-lays the item at the line's cross
  size); (5) the grid stretch re-layout (the natural measure
  is discarded when the item is re-laid at its area height).
  Clean by construction or by fixture, unchanged: the
  section 188 flex abspos probe (throwaway scope), the BFC
  float contexts (a probed child is itself a BFC, so its
  subtree's floats stay inside it), table cells and captions
  (laid once), grid natural measures (kept unless stretched),
  run floats and inline-blocks (kept layouts), the intrinsic
  sizing walks (pure, no layout). Fix (engine 9a78d9f): two
  primitives -- RollbackScope (drop a discarded attempt's
  registrations from the scope's tail; the section 184
  attempts roll back before each attempt so only the kept
  attempt's survive) and ReplaceScopeRange (remove a
  discarded layout's mid-list range, register the
  replacement in its place, restore the tail after it, so
  registration order is unchanged; the stretch re-layouts
  record each item's range as they lay out and replace it
  when they re-lay). Pure measures (2) and (3) run against a
  throwaway scope instead. Evidence: the new section's first
  geometry check, run against the unfixed engine, read the
  gate's failure verbatim (8/58, 250x30, 2 fragments); the
  control shape (no probes) read 1 fragment in both states.
  Post-fix the three gate shapes match Chrome exactly
  through the instrument (208/58, 208/76, 8/158, all 50x30)
  and every audited site ends with exactly one fragment for
  its positioned descendant. Checks 2924/0 (section 196's 8
  the only additions; the first gate attempt stopped at
  ok=212 on the known AbortSignal.timeout flake, the re-run
  was clean), ParityChecks exit 0.
  ADJACENT FINDING (not this item; recorded for the stage):
  a positioned descendant with no insets inside a flex or
  grid item takes its static position from the item's
  MEASURE-ORIGIN layout (items are laid out at (0,0) and
  their fragments translated into place; the descendant's
  registration is not translated). Fixtures f1-f4
  (C:\dev\cb-fix\r2): NCT reads the descendant at (0,50) /
  (0,0) / (0,20) / (0,20) against Chrome's (8,58) / (8,8) /
  (8,28) / (8,28) -- the kept layout's own registration, not
  an abandoned candidate's, so it is a static-position
  mechanism question (registration-time translation or
  resolution against the final position), separate from
  isolation. It affects any no-inset abspos descendant of a
  flex/grid item, probe or no probe.

  ITEM 3 -- NESTED @import CONDITIONS (Checks section 197,
  LANDED). The gate's Q2: an import nested inside a
  media/supports-conditioned import lost the enclosing
  condition at the second level. Root cause, traced: the
  browser's expansion recursion parses each imported sheet
  under the import rule AS RECORDED IN THE IMPORTING SHEET'S
  PROBE PARSE -- and the inner import rule, as written in the
  mid sheet's text, carries no conditions; the outer import's
  conditions lived only in the mid sheet's own initial parse
  context and were never composed into the rules the mid
  sheet recorded. The engine's splice appends an imported
  sheet's rules verbatim, so composition belongs at record
  time: the import rule a sheet records must already carry
  every condition enclosing it. Fix (engine 86d7bbf):
  CssImportRule.ComposeInside(media, layer, supports) --
  media and supports AND-composed (null-aware), layers
  dotted-composed (outer.inner); ParseRuleList hands its
  current context to ProcessImport, which composes BEFORE
  recording the import and before the resolver sees it, so
  the probe parse, the expansion parse and the splice all
  carry the same fully-composed rule -- one shared
  provenance + conditional-context representation, no
  reconstruction from flattened text. Because an imported
  sheet's initial context IS its (composed) import rule,
  composition is uniform at every level. The same context
  now reaches the two text-derived consumers. @font-face:
  faces previously carried NO conditions at all (a face
  inside @media was collected unconditionally);
  ParseFontFace stamps the parse context on the rule
  (CssFontFaceRule.Media / Supports), and the browser's
  font collection evaluates it: a blocked face is never
  fetched, the filter runs before the fetch dedup (an
  unconditioned twin rule still fetches), and a blocked
  rule whose FontFaceSet entry no fetchable twin shares is
  settled back to unloaded (FontFaceSet.MarkUnloaded) --
  seeding marks entries loading in anticipation of the
  fetch pass, and an unsettled entry would hold
  document.fonts.ready open forever. @keyframes: the
  expansion now records per-sheet segments (imported text
  paired with the composed import rule that produced it,
  PageContext.AuthorSheetKeyframeSegments parallel to the
  sheet lists; dynamic sheets thread their segments through
  the completion queue too), and SetKeyframes is built per
  segment through a context-aware KeyframesParser.Parse:
  a segment whose import context fails contributes nothing,
  and @media / @supports wrappers inside a segment gate
  their blocks the same way (the historical single-string
  parse keeps its documented unconditional behaviour for
  its other callers). Evidence: the gate fixtures through
  the worktree App over loopback HTTP read exactly Chrome
  (#t 1264x18 unapplied through the false media chain, #t3
  1264 through the false supports chain, #t2 222x22 through
  the true control chain); the K5 @import matrix stays
  12/12. Recorded approximations, not silent: condition
  evaluation for faces and keyframes happens at collection
  time against the view's current viewport (1024x768
  fallback before the first layout, mirroring the image
  pass) -- a later resize does not re-evaluate already
  collected faces or keyframes; an explicit
  document.fonts.load() of a condition-blocked face goes
  through the entry-driven JS load path, which does not
  re-check the rule's conditions.

  ITEM 4 -- ANONYMOUS-LAYER IDENTITY (Checks section 198,
  LANDED). The gate's Q3: CssStylesheet.NextAnonymousLayerName
  minted from a per-sheet counter, so every sheet's first
  anonymous layer had the SAME name; two sheets in one cascade
  merged their anonymous layers into one, and the merged
  layer's order position was the first sheet's -- the gate
  fixture (three style elements: anonymous 100, then named
  150 + anonymous 200) read 150 in NCT against Chrome's 200.
  Only two minting sites exist (an anonymous @layer block;
  the bare layer keyword in an @import prelude), both through
  the sheet, so the fix keys the sheet: the parser stamps an
  occurrence key (CssStylesheet.AnonymousLayerKey, from the
  new sheetKey parameter on Parse / ParseImported) and minted
  names carry it when present; unkeyed parses (built sheets,
  engine-level parses, the UA sheet) mint exactly the
  historical names, so single-sheet behaviour is unchanged.
  The browser supplies the keys: a collected sheet is keyed
  by its element id -- stable across the probe and expansion
  parses and every re-parse of the same element, unique per
  element; an imported sheet's key is its importer's key plus
  the import's position in the importing sheet, so the same
  URL imported from two places is two occurrences (and the
  probe and expansion parses of one sheet enumerate its
  imports in the same order, so the keys agree). Child-frame
  sheets are keyed under a frame prefix, dynamic sheets by
  their element, shadow sheets by host + style element.
  Evidence: the gate fixture reads 200 in Checks and through
  the worktree App over loopback HTTP (Chrome 200); the
  linked variant reads 200; two imported sheets' anonymous
  layers stay distinct (60, where a collision reads 45).
  Checks-writing note: the section's fetcher must override
  FetchCheckedAsync -- the PageFetcher base implementation
  is the real network, and the checked stylesheet path takes
  it (the first linked-shape attempt failed on a DNS lookup
  for the fake host, not on the layer logic).

  ITEM 5 -- FINAL-RESPONSE-URI BASE + FONT DEDUP KEY
  (Checks section 199, LANDED). Probe first (custom
  redirect server on the rig, C:\\dev\\cb-fix\\r5): a sheet at
  /redir/main.css answering 302 to /real/main.css, whose
  relative @import names different files in the two
  directories -- Chrome resolved against the FINAL URI
  (222 wide), NCT against the REQUEST URI (111): the
  transport already carried the final URI
  (FetchedPage.FinalUri, from the response's request
  message), but every fetched-sheet parse used the request
  URI as the sheet URI. Fix (browser da187b8): the five
  fetched-sheet parse sites (collection legacy + scheduled,
  import expansion, dynamic links, child frames) pass
  fetched.FinalUri into the expansion, so the sheet's
  BaseUri -- and everything resolved from it (imports,
  url()s, font sources) -- is the final URI. The cycle-cut
  chain still keys on request URIs (it tracks the expansion
  in flight, not bases). Font dedup: the section 173 key
  (PageContext.FontFacesFetched, built inline) and the
  FontFaceSet entry identity both gain the rule's stamped
  BaseUri -- the key is now built by PageFontFace.RuleKey
  with the base appended, GetOrAddRule matches on it, and
  PageFontFace carries it; the section 197 blocked-face
  shared-entry test compares it too. Same family + same
  relative source under two bases is now two entries, two
  fetches (Checks: both /a/dup.woff2 and /b/dup.woff2
  fetched once, two Dup199 faces loaded; the redirected
  sheet's face loads from the final base and the
  request-base source is never fetched). Post-fix the
  redirect fixture reads 222 in NCT, matching Chrome.

  ITEM 6 -- GRID FRACTION ALLOCATION (Checks section 200,
  LANDED). The gate's Q1 plus the brief's two riders, each
  probed first (one fixture, four grids; fixtures in
  C:\\dev\\cb-fix\\r6): (a) minmax(100px,1fr) 1fr in 300px --
  Chrome 150/150, NCT 100/100: the fraction step computed
  the sharable space as available minus ALL track sizes
  INCLUDING the flexible tracks' own bases, then handed
  each flexible track max(base, its share of that reduced
  remainder). The step is now the spec's find-the-size-of-
  an-fr: the sharable space is what remains after the
  NON-flexible tracks and the gaps; each flexible track
  takes max(base, factor x fr size); a track whose base
  exceeds its share freezes at its base, leaves the pool,
  and the fr size recomputes -- the freezing shape
  minmax(200px,1fr) 1fr reads 200/100 in Chrome and now in
  NCT (was 200/50). (b) A fractional minmax MINIMUM was
  silently mapped to Fixed 0 behind a comment claiming the
  spec ignores it; the min end's grammar admits no <flex>,
  so minmax(1fr, 100px) is invalid -- ParseEnd now throws
  and the template falls back (Chrome drops the
  declaration: the probe's items stack full width, 400/400
  in one column; NCT read 100/100). (c) Track lengths
  resolved against a hard-coded CssLengthContext(16, 16,
  null, 0, 0): 10em tracks in a font-size:10px grid read
  160 against Chrome's 100, and viewport units resolved
  against a zero viewport. ParseTemplate gains a context
  overload (the context-free one keeps the historical
  default for its other callers) and grid layout passes the
  container's own width context for both axes. Post-fix
  the probe fixture is byte-identical to Chrome on all
  eight items, and the K3 fixture battery re-run reads
  identical summaries to its recorded state on all 50
  recorded fixtures (no regressions; the recorded residuals
  stand).

  ITEM 7 -- DISPLAY GRAMMAR VALIDATION (Checks section 201,
  LANDED). NormalizeDisplayValue mapped the two-value
  display syntax by DROPPING parts it did not recognize: a
  trailing list-item was stripped and the remainder mapped
  alone, so "flex list-item" and "none list-item" silently
  became a plain list-item, and order variants it had no
  switch entry for ("flex block") fell out as unrecognized.
  Chrome's acceptance, probed value by value over CDP
  (59 values; inline retention + computed display), follows
  the CSS Display grammar exactly: a list-item form is a
  SET -- one list-item, at most one outside (block/inline),
  at most one inside (flow/flow-root), in ANY order -- and
  a two-keyword form is one outside + one inside (flow /
  flow-root / flex / grid / table / ruby) in either order.
  Combinations outside the grammar are dropped by Chrome as
  invalid values: flex/grid/table/ruby list-item, none /
  contents list-item, inline block, block flow flow, block
  table-cell, inline-grid block, run-in forms. Fix (engine
  3718336): the normalizer validates -- a valid form maps
  to its legacy keyword; an invalid one is returned
  unchanged, so IsImplementedDisplayValue rejects it and
  both cascade paths (the offer-time filter and the var()
  computed-value-time recheck) drop the declaration as an
  invalid value per the section 174 rule. Every valid
  list-item form maps to the engine's one list-item kind:
  Chrome computes "inline list-item" and "flow-root
  list-item" as two-value forms, and box generation has no
  separate kind for them (recorded approximation). "inline
  table" still normalizes to inline-table and then fails
  the implemented-set test, as before. Landing note: the
  browser commit was rebased over a front-info corpus
  commit (d764fae) that landed on main during this item;
  gates re-ran on the rebased tree (2974/0, ParityChecks 0).
  Also recorded from the checks: a var() resolving to an
  invalid display combination is unset at computed-value
  time and the computed value reads EMPTY in NCT (the var
  path's standing landing), where Chrome computes the
  initial "inline".

  BLOCK CLOSED. All seven items landed (sections 195-201;
  section 194 was the DS tranche's, landed in parallel).
  Checks moved 2906 -> 2974 over the block (68 new checks:
  10 + 8 + 15 + 7 + 6 + 8 + 14), ParityChecks 0 at every
  landing. Kevlar anchor at the block boundary: pass done,
  0 diagnostics, settled at 1315 elements. Refreshed Debug
  snapshot 20261207-120006-e85ffa14 (browser 7377361 /
  engine 3718336, dirty=false). Open items the block
  recorded but did not take: the section 196 adjacent
  finding (a flex/grid item's no-inset abspos descendant
  takes its static position from the item's measure-origin
  layout -- the kept layout's own registration, unowned);
  section 197's collection-time condition evaluation for
  faces/keyframes (no re-evaluation on resize; the JS
  document.fonts.load path does not re-check a blocked
  face's conditions); section 201's pinned landings
  (inline/flow-root list items take the block list-item
  kind; a var() invalid at computed-value time reads an
  empty computed display where Chrome computes "inline").
  Next per the advisor's order: step 4, calc min()/max()/
  clamp() in the shared value layer.

  STEP 4 -- calc min()/max()/clamp() in the shared value layer
  (section 202). The gate's family C: the functions were not
  evaluated anywhere in the shared layer. A fixture matrix
  against Chrome (35 probes: widths, paddings, margins, font
  sizes, line heights, a flex gap, nested and arithmetic
  combinations, the invalid set) pinned the behaviour before the
  fix, including the two edges the brief named: clamp with min
  above max yields the minimum (Chrome reads 300 for
  clamp(300px, 100px, 200px)), and a percentage argument against
  an indefinite base leaves the whole value unresolvable --
  Chrome's height: min(200px, 50%) in an auto-height parent
  behaves as automatic (30px of content); the percentage does
  NOT resolve to zero. NCT pre-fix dropped every function probe
  (widths read the 1000px container); the invalid set (mixed
  number/length, wrong argument counts, an angle argument the
  layer cannot type) was already dropped by both engines.

  The fix is in CssCalc (engine CssValues.cs) only. A calc value
  keeps its linear-sum representation and gains an optional node
  tree (plain sums and numbers as leaves; min/max, clamp and
  product/quotient nodes above them); ordering happens in
  ResolveLength, against the caller's context, so percentages
  stay deferred exactly as plain calc terms already were. All-
  number functions fold to a plain number at parse time (min(2,
  3) * 100px works, and a folded zero divisor is division by
  zero). Arguments must agree in type -- all numbers or all
  lengths/percentages; a mixed argument, a wrong count or an
  empty list is an invalid value, and an unresolvable argument
  makes the whole function unresolvable, which the property
  layer already reads as unset -- the indefinite-base behaviour
  falls out of the deferred design rather than a special case.
  Every property that resolves through
  CssCalc.Parse(...).ResolveLength(...) gains the functions with
  no property-specific code: widths, heights, margins, paddings,
  font sizes, line heights, flex gaps, media features, supports
  validity. Two boundaries, stated precisely: grid track sizes
  do NOT share this layer (GridFormatting parses track tokens
  through CssLength directly; minmax() is grid grammar), so math
  functions in track sizing remain unsupported there -- a
  separate bounded gap; and the layer carries no
  angle/time/frequency types (no such CssLengthUnit members), so
  an angle-typed function stays unparseable exactly as an angle
  calc() term was before this change.

  Post-fix the fixture matrix matches Chrome on all 42 compared
  elements (the compare verdict itself reads match). Section 202
  carries 24 checks (16 value-level, 8 page-level). Gutenberg
  re-measured with the census instrument: the slogan pair is
  closed -- the H1 reads 38.72 against Chrome's 38.72 (gate:
  17.60 against 38.72) and the sub-slogan 84.48 against 84.47
  (gate: 69.60 against 84.47), its width now 1152, Chrome's
  width (gate: 960); the pair's ~-36 is gone. Headline: 334
  paired / 15 within / median edge 246.36 / 168 height-exact,
  against the gate's 334 / 11 / 218.65 / 166. The body height
  delta is +417.76, which is the gate's own decomposition with
  the slogan term removed (gate: +382 = slogan -36 + card growth
  +418); the residual is the recorded family D card growth, and
  the median's rise is that same unclamped-title mass
  distributing across this run's rotated card content. Gates:
  Checks defaults 2998 / 0 (baseline 2974; section 202's 24 are
  the only additions), ParityChecks exit 0, kevlar pass done / 0
  diagnostics / 1315 elements. Landing note: browser main moved
  during the item (the front-info corpus commit 4535fe1 --
  Microsoft removed, USA.gov admitted; no code overlap); the
  browser commit was rebased onto it and the Checks gate re-ran
  on the rebased tree (2998 / 0) before the push. Heads: engine
  7cb1de8, browser 59cd5e9; refreshed Debug snapshot
  20261207-122528-921086f9 (dirty=false).

  STEP 5 -- family D, line construction (sections 203-205).
  Three items, each fixture-first with its own landing and
  Checks section; the programme split and per-item detail are
  in the ledger entries for sections 203, 204 and 205. What
  follows is the mechanism record.

  (1) LINE-CLAMP (section 203). The live Gutenberg rule is the
  legacy combination -- display: -webkit-box; -webkit-box-
  orient: vertical; -webkit-line-clamp: 3; overflow: hidden --
  and NCT dropped all of it (the display value unimplemented,
  the two properties unknown to the cascade). The fixture
  matrix (15 fixtures, Chrome-pinned) established the
  combination's exact shape: box-orient absent or horizontal
  is inert, no -webkit-box display is inert, line-clamp: none
  is inert, and overflow: hidden is NOT part of the trigger
  (Chrome clamps with overflow visible). The ellipsis rule was
  pinned by three independent probes (CDP Range geometry,
  screenshot pixels, exact string widths): the last kept line
  truncates character by character from its end until kept
  width + the ellipsis advance (U+2026, 1em) fits the line
  interval; the ellipsis takes the place of the first dropped
  character, after any space preceding the cut; a word that
  cannot shed one character within the interval drops whole;
  an over-wide word truncates mid-word. The construction is
  the advisor's shape: LayoutRun learns its lines from an
  ordinary layout pass, truncates the item list (clipped items
  and their inline-element parts removed, the truncated item's
  parts clamped to its new length, a synthetic ellipsis word
  appended), and the real layout runs on the clamped list --
  so the clamped size is what block height, flex stretch and
  baselines see, with no container-height arithmetic anywhere.
  The clamp count threads from the box's style (OwnLineClamp:
  the combination test) through LayoutBlockChildren, with
  anonymous boxes passing an inherited clamp through and any
  real child box stopping it. Intrinsic sizing is untouched.
  Two surface divergences recorded: Chrome's Range/line
  records still report a clamped box's clipped lines (they
  remain in its layout tree at unclamped positions) where NCT
  removes them -- painted output and element boxes agree; and
  Chrome computes display: flow-root for a clamped -webkit-box
  where NCT reports -webkit-box. Remainder: block-level
  children of a -webkit-box clamp per inline run (unpinned,
  absent from the live target); RTL truncation and the
  kept-line-ends-in-a-break case unpinned.

  (2) SECTION 185 REVISIT (section 204). The gate's shape (a
  mid-run float at the run's top, y16 against Chrome's y56,
  paragraph height equal) had TWO candidate mechanisms in the
  code, and the fixtures showed the common one is not
  Collect's: LayoutBlockChildren broke the run at a floated
  child and placed it on the block cursor -- the preceding
  run's BOTTOM -- so a float after one full line already sat a
  line low, and the error compounded with the run's length
  (six lines: y120 against y100; both sides: 140 of paragraph
  against 120). Collect's run-top anchor only governed floats
  nested inside inline elements (the section 185 shape
  itself). Chrome's rule, verified numerically on every
  fixture from CDP line probes: a float anchors to its line's
  top when it fits in the line's remaining width (interval
  right edge minus the accounted content right edge, trailing
  hangs excluded) and to the next line's top when it does not
  -- it behaves as an item that wraps. The fix routes floated
  inline-level children into the run (the block-cursor path
  keeps block-level floats) and has Collect compute the anchor
  from a provisional layout of the items collected so far --
  the run's own layout call with this float not yet placed --
  taking the last line's top, or its bottom when the last item
  breaks or the float does not fit. All seven fixtures exact
  post-fix, the section 185 shapes unchanged, and the clamp
  fixture set re-ran clean on the same build (the two items
  share the line-construction ground, as the advisor directed
  they be explored).

  (3) PRE WHITE-SPACE (section 205). D1 was a UA-sheet gap,
  not a line-builder gap: CreateUserAgent carried pre's
  display and margin but neither white-space: pre nor
  font-family: monospace, so the cascade handed line
  construction the collapsed default while an author's
  white-space: pre on a div worked through the same builder.
  The UA rule now matches Chrome's for pre (xmp/listing share
  it). D2: pre-line had no path in Collect at all. The fix
  extracts the collapsing scan into a shared local function
  over a text segment (ScanCollapsed) -- one code path for
  normal flow and for each pre-line segment, so the modes
  cannot drift -- and splits a pre-line node at its newlines
  with a forced break between segments. Post-fix a <pre> is
  geometrically identical to the author-styled control div
  (57 at the 16px margin offset); the residual against Chrome
  (45 at 13) is the standing UA-monospace class (Consolas at
  Chrome's 13px fixed size against Courier New at the
  inherited size), recorded in tools/compare and NOT taken
  here. pre-wrap was measured correct pre-fix and is pinned
  as found. One observation recorded unattributed: a
  post-navigation textContent set on an initially empty <pre>
  does not rebuild its text boxes in the Checks view (height
  stays 0); the app-level fixture with the same set during
  load reads correctly (57), so the script-set shape is
  asserted there.

  Tranche boundary. Kevlar anchor: bb-replay pass done, 0
  diagnostics, 1315 elements. Gutenberg re-measured (census
  instrument, gutpost pipeline): 334 paired / 18 within /
  median edge 97.54 / 168 height-exact, against step 4's 334 /
  15 / 246.36 / 168. The cover accounting in full: all 20
  .cover_title cells at dh -0.02 (NCT 57.02 against Chrome
  57.05), all 20 .cover_image cells and all 20 card
  containers at the same -0.02 -- the gate's +58.15 median
  (range +13.17..+173.35) and its ~+418 decomposition term are
  gone. The page's remaining body delta (+122.21) sits in
  below-fold sections outside this family; the within and
  height-exact counts barely move because that mass still
  shifts what follows it. Checks 2998 -> 3024 over the block
  (sections 203/204/205 at 12/7/7, the section 128 pin amended
  by 203); ParityChecks exit 0 at every landing. Heads:
  engine ef59ef5, browser 30b5d48; refreshed Debug snapshot
  20261207-134332-6ba97fcb (dirty=true -- an untracked
  __pycache__ directory in the worktree; the code is exactly
  the landed commits). Next per the advisor's order: step 6,
  the remaining height/flow mechanisms (family A residuals).

  STEP 6 -- family A, formatting-context height and flow
  participation (sections 206-215). Seven items from the gate
  and the leads record, each fixture-first with its own Checks
  section; Checks 3024 -> 3074 over the block, ParityChecks
  exit 0 at every landing, the kevlar anchor identical at the
  boundary (1315 elements, 0 diagnostics).

  (1) NESTED-LIST UA MARGINS (section 206; gate Q5's open
  sub-mechanism, the SQLite +64). Neither of the gate's two
  candidate mechanisms: author resets reach nested ULs in NCT
  exactly as in Chrome (child and descendant forms both), and
  plain margin collapsing agrees. The missing piece was a UA
  rule -- Chrome's sheet zeroes the block margins of a list
  nested inside another list, descendant combinator (it
  reaches through an intermediate div, and across ul/ol).
  CreateUserAgent carries it now, as four separate Add calls:
  CssStylesheet.Add parses one complex selector and throws on
  a comma list, and the first attempt's comma spelling broke
  the whole UA sheet (the gate died in section 4) -- recorded
  as a trap for the next UA edit. Two side findings: section
  205's pre-wrap pin was stale (A/B-proven pre-existing;
  Chrome and NCT both read one line at the 90px box, and the
  fixture now pins the decisive 60px wrap), and NCT's pre-wrap
  intrinsic measure under-counts preserved spaces (75.6
  against Chrome's 87.0 max-content) -- an open item for
  family D's white-space leg.

  (2) FLEX LINE BREAKING (section 207; the Wikipedia
  sister-projects columns). ResolveMain broke lines on the
  raw flex base while its own size array started clamped --
  an internal inconsistency, not a missing concept. The
  breaking now clamps through the existing ClampMain
  (hypothetical main size, flexbox 9.3); the real
  construction is exact in its fixture (12 items at 477, two
  per row, the list 954x306 as Chrome).

  (3) KERNEL +51.7 DECOMPOSITION (sections 210-213). The four
  sub-mechanisms were four separate defects, none of them the
  height-accumulation class they were booked under:
  (i) vertical-align: middle unhandled for atomic inline
  items -- a synthetic baseline (half the margin-box height
  plus half the parent's x-height) reproduces Chrome's model
  in the shared ascent/descent line paths (210);
  (ii) clearance applied to the bare cursor with the margin
  added on top -- the margin-collapsed position is now
  computed first and clearance floors it (213; the
  collapse-through-chain corner is recorded as a remainder:
  the chain helpers cannot see floats);
  (iii) the inline union trimmed a child atomic box's
  margins, reading the #donors anchors 16 narrow -- the
  union spans the margin box (211; live width deltas 0.00);
  (iv) the #latest table's width came from the generic
  intrinsic walk (rows read as inline content, summed;
  padding and border-spacing dropped) while its cells were
  laid out by the table algorithm -- a table's intrinsic
  widths now come from TableFormatting itself (212).

  (4) FLOAT-LINE SHARING (section 214; leads 6a). A floated
  block-level box after inline content took the block path
  at the run's bottom; section 204's run routing covered
  only inline-level floats, and WrapInlineRuns stranded the
  float outside the anonymous run wrapper entirely. Both
  halves fixed: floated block-level boxes wrap WITH their
  run, and the run collection accepts a floated candidate
  of any kind. The 184/185/204 fixtures re-ran clean.

  (5) INLINE-FLEX REPLACED+TEXT STACKING (section 209; the
  leads OSM item). Two mechanisms: the replaced-leaf
  branches in BoxGeneration re-assign InlineBlock for
  display:inline AFTER the flex/grid blockification has
  run, so the image joined the run instead of becoming an
  item (controls deliberately not re-blockified, section
  188's path); and a whitespace-only run between items
  became an item attracting gaps -- dropped now in the
  flex/grid entry loops and in the containers' intrinsic
  measures, under pre/pre-wrap too (Chrome measured).
  Observed, not taken: grid auto tracks do not stretch to
  fill a definite-width container.

  (6) FLEX AUTO MARGINS (section 208; the arXiv side
  finding). No auto-margin concept existed in flex layout.
  ResolveMain now distributes a line's remaining free
  space to its auto margins before justify-content; the
  placement loop resolves cross-axis autos against
  alignment and stretch; MarginAuto answers for every side
  (it previously answered for left/right only).

  (7) POSITIONED REGISTRATION ORIGIN (section 215; the
  section 196 adjacent finding). Items laid out at the
  origin (flex, grid, table cells) had their fragments
  translated into place but their positioned descendants'
  registrations left in origin space. TranslateScopeRange
  moves each item's registration range by its fragments'
  delta, in the flex placement loop, both grid paths, and
  table cell placement.

  Tranche boundary. Kevlar anchor: bb-replay pass done, 0
  diagnostics, 1315 elements. Refreshed Debug snapshot
  20261207-183701-309ab05e (browser 2cb114f, engine
  da1a228, dirty=false). Live re-measurement (census
  instrument): SQLite 112/96/0.38/86 against the gate's
  104/47/3.97/75 -- the nested-UL signature is gone from
  the divergence list; Wikipedia 1112/220/4.43/970 against
  1120/202/5.24/962; kernel.org 265/87/5.38/121 against
  265/35/7.76/116 -- the #latest table, the #donors
  anchors and the #contentinfo boundary no longer appear
  in its divergence list; cppreference (Group B preview, no
  gate baseline) 709/20/26.78/462, its remaining mass in
  the header-tools cluster and other rich-page mechanisms.
  What remains of family A, precisely: the kernel
  #releases table's column distribution (dw -5..-27, a
  distribution difference distinct from section 212's
  intrinsic path); the kernel banner h1 link at dy -9.2;
  clearance through a non-BFC collapse-through chain
  (213's remainder); float avoidance for a definite-width
  block table (212's remainder, position only);
  vertical-align's remaining values and text-bearing form
  (210's remainders); grid auto-track stretching (209's
  observation); the SQLite sponsors line's dy -4.3 class.
  Heads: engine da1a228, browser 2cb114f. Next per the
  advisor's order: step 7, family B.

- **Staged tolerance + the gate at the foundation band
  (2026-12-07):** the staged-tolerance policy is recorded in
  the ledger (fixture tolerance 1px permanently; page-level
  acceptance banded by stage -- foundation band 8px on every
  edge, tightening 8 -> 4 -> 2, each declared in advance,
  never retroactively). The generalisation gate above is the
  first measurement of record under the band. Its within-8px
  shares, derived from the stored compares in C:\dev\sf-gate
  (per-element layout deltas; a box is within band when its
  largest edge difference is at most 8px; the derivation
  reproduces the gate's recorded paired / within-1px /
  median figures for all six sites): Wikipedia 1120 paired,
  674 within (60.2%), median 5.24; Hacker News 744, 729
  (98.0%), 0.43; kernel.org 265, 140 (52.8%), 7.76; arXiv
  351, 322 (91.7%), 0.43; Gutenberg 334, 15 (4.5%), 218.65;
  SQLite 104, 55 (52.9%), 3.97. Two derivation notes: the
  stored deltas are rounded to two decimals, which explains
  the six 1px-boundary disagreements with the files' own
  within-tolerance flags (boxes whose stored largest edge
  reads exactly 1.00 but were flagged beyond); and boxes
  whose stored largest edge difference is exactly 8.00 are
  counted within the band -- the band includes its edge --
  their full-precision values are not recoverable from the
  stored outputs. The shares now live in
  front-info/measurements.json (the durable record the
  controlled runs append to) and are published as the
  front-info page's Layout comparison block; the sites the
  gate did not measure (National Archives, Slashdot and all
  rich/application sites) stand in the record and on the
  page as not-yet-measured entries.

- **Step 7 addendum -- family B, replaced-element sizing and
  participation (sections 216-220, 2026-12-07):** the family
  closed as one contract. Item 1 (the K3 flex-child strut
  remainder) was already closed by section 209 and is pinned
  checks-only by section 216; the live arXiv header logo link
  reads 39 in both engines. Item 4 consolidated picture-source
  selection into the engine (ImageSelection): the cascade's
  section 179 mirror and the host's selector disagreed exactly
  on sources failing the type/validity tests, which lent their
  dimension attributes to boxes for images that never load
  (88x31 against Chrome's 25x25 / 60x20). Item 3 gave the
  intrinsic contract a ratio-only expression end to end
  (rasterizer, view, box, layout): a bare viewBox-only SVG img
  fills its containing block's width, the height through the
  ratio (300x135 against Chrome's 1280x575.89 before). Item 2
  aligned the table-cell measure: a cell measures by content,
  its width property is the table algorithm's (track-space,
  folded into max-content, held at desired in both the
  under-full and over-full distributions) -- the HN logo cell
  is exact on the live page (24.00 cell, 20.00 img, both
  engines; gate-era 47.63 / 43.63). Item 5 implemented
  object-fit / object-position in the replaced paint (the
  DebConf shape: box exact, paint stretched). Checks
  3074 -> 3104 / 0; kevlar 1315 / 0; snapshot
  20261207-194344-591f89c9 (browser e61226d / engine
  46a685b, dirty=false). Controls held: Wikipedia
  1112 / 222 / 4.43 / 970, SQLite 112 / 96 / 0.38 / 86.
  Two residuals recorded by the step's probes: (i) an
  inline-flex / inline-grid atomic as a line's sole content
  takes the container's height in NCT (40 with a 1px border)
  where Chrome's line box adds the strut descent below the
  baseline-aligned atomic (44) -- line construction, section
  210-adjacent, NOT family B; the inline-block and bare-img
  controls agree in both engines. (ii) Sharpening evidence
  for family A remainder (a): with no specified width
  anywhere, Chrome distributes a table's excess in
  proportion to max-content (a 24px-max cell read 51.78 =
  24 x 1280/593.2 in the probe) where NCT's plain branch
  distributes in proportion to (max - min) and the cell
  stays 24. Family B's own remainders: the ratio-only
  intrinsic contribution (the fitted size stands in
  shrink-to-fit measures), object-fit on an inline <svg>
  element itself, and object-position's three-value and
  calc forms.

- **Step 8 addendum -- SVG gradients (section 221, 2026-12-07):**
  the section 192 remainder closed. Gradient fills and strokes
  painted nothing in SvgPainter (any non-colour paint value
  resolved to null); now linearGradient and radialGradient
  paint as Chrome 158 paints them, in inline SVG and in SVG
  image documents alike. The model was measured before it was
  built (28 inline + 6 image probe fixtures, 97 samples): the
  ramp is parameterized in gradient space with
  gradientTransform composed inside the bounding-box map; the
  object bounding box is the path's TIGHT bounds; userSpaceOnUse
  percentages resolve against the nearest viewBox viewport,
  which a nested viewBox-less svg inherits from its outer svg.
  Two fixture-caught implementation facts: SKPath.Bounds is the
  control-point box (the builders use ComputeTightBounds), and
  the page painter paints a nested svg both as a subtree member
  and as its own root, so a viewBox-less root now takes its
  percentage basis from its nearest svg ancestor
  (AncestorViewportSize) and the two paints agree. Radial is in
  through the two-point conical shader (an offset focal point
  matches the model exactly). Checks 3104 -> 3141 / 0 (gate
  attempts a/c the known AbortSignal flake at ok=212; b and d
  each bisected one real fixture failure, a20 then a21);
  ParityChecks exit 0; kevlar 1315 / 0; snapshot
  20261207-203012-fd6a961e (browser 0362cf0 / engine 46a685b,
  dirty=false). The live banner: NCT distinct colours in the
  200x101 crop 95 -> 172 and the #0f80cc share 17.6% -> 7.3%
  (Chrome 505 / 6.2%); warped onto Chrome's content band the
  ramp profile matches within 0-3 per channel -- the residual
  is the standing rasterizer model (rasterize at intrinsic
  392x177, stretch into the img box) against Chrome's direct
  render at the used size, not the gradient. The SVG paint
  boundary that remains: patterns, markers, filters, masks,
  clip paths, dash arrays and SVG text paint nothing (the
  documented not-in-v1 set); radial r% under userSpaceOnUse is
  implemented per spec (normalized diagonal) but unprobed.
  With step 8 the planned correction sequence is complete;
  the stage's acceptance is step 9's Group A measurement at
  the foundation band.

- **Step 9 addendum -- Group A acceptance measurement at the
  foundation band (2026-12-07):** MEASUREMENT ONLY, no product
  change. The step-8 tree measured -- snapshot
  20261207-203012-fd6a961e (browser 0362cf0 / engine 46a685b,
  dirty=false; HEAD bcfa2f3 is records-only on 0362cf0) vs
  Chrome for Testing 158.0.8127.88, UA pinned identically,
  1280x800, --settle stable, tolerance 1px, layout category --
  the gate run's settings exactly. Gates on the measured tree:
  Checks defaults 3141 / 0, ParityChecks exit 0; kevlar
  bb-replay 1315 elements / 0 diagnostics, identical. Three
  runs per site; the figures below are the per-metric medians
  (the three runs agreed closely on every site; raw outputs
  in C:\dev\sf9 on the rig). The band in force is the
  FOUNDATION BAND: 8px on every edge (staged-tolerance
  policy, ledger). A site is called AT BAND when at least
  95% of its paired boxes are within band and every
  out-of-band cluster is a recorded non-mechanism item; the
  shares are printed either way, so the verdicts can be
  re-read against any threshold.
  PER-SITE (paired / within 1px / within band (share) /
  median edge / height-exact; gate -> step 9):
  - Hacker News: 744/523/729 (98.0%) /0.43/707 ->
    726/524/724 (99.7%) /0.40/690. AT BAND. The paired-count
    delta is front-page story rotation (the step-7 close
    read 732 paired); the entire out-of-band set is two
    boxes, the search FORM and its INPUT at dy +9.0 -- the
    form-control class (follow-up S9-5).
  - SQLite: 104/47/55 (52.9%) /3.97/75 ->
    112/101/111 (99.1%) /0.38/86. AT BAND. Section 206's
    nested-list UA margins were this page's whole geometry
    story. One out-of-band box remains: BODY itself at
    dh -132 with every content box within band (follow-up
    S9-6).
  - arXiv: 351/271/322 (91.7%) /0.43/320 ->
    351/282/334 (95.2%) /0.41/321. AT BAND on geometry
    mechanisms. The out-of-band mass (17 boxes) is the
    #ds-site-header-nav cluster and its search toggle --
    the script-state divergence recorded in investigation
    (i) (NCT renders the header's collapsed state from
    unreduced script state), a leads-backlog item, not a
    layout mechanism; the footer nav spans ride at dy -9.9
    in the same header/footer area.
  - Wikipedia: 1120/202/674 (60.2%) /5.24/962 ->
    1112/222/783 (70.4%) /4.43/970. NOT at band. The steps
    6-7 gains held exactly (the step-7 close read
    1112/222/4.43/970). Residuals: W9-1, W9-2, W9-3 below.
  - kernel.org: 265/35/140 (52.8%) /7.76/116 ->
    265/87/162 (61.1%) /5.38/121. NOT at band, and the
    residual is a single mechanism: all 103 out-of-band
    boxes are #releases table cells and their links
    (dx -23..-27, dw +5..+6) -- family A remainder (a),
    the unsized-column distribution (Chrome distributes
    the excess in proportion to max-content; NCT's plain
    branch in proportion to (max - min)), sharpened by
    step 7's probes and now measured as this page's whole
    remainder.
  - Gutenberg: 334/11/15 (4.5%) /218.65/166 ->
    334/96/135 (40.4%) /16.14/169. NOT at band. Sections
    202 (calc) and 203 (line-clamp) transformed the page
    (median edge 218.65 -> 16.14); what remains is G9-1
    and G9-2 below.
  - archives.gov -- MEASURED UNADAPTED (first controlled
    measurement): 246/13/13 (5.3%) /29.14/85. NOT at band.
    Decomposition A9-1 and A9-2 below; 196 of its 233
    out-of-band boxes carry only the uniform dy -29.1
    displacement those two items produce.
  - slashdot.org -- MEASURED UNADAPTED (first controlled
    measurement; admitted to the document group
    2026-12-07): 775/119/145 (18.7%) /36.95/505. NOT at
    band. Decomposition S9-1..S9-5 below.
  AGGREGATE: 3921 paired, 2407 within band (61.4%); the
  original gate six: 2900 paired, 2249 within band (77.6%).
  REGRESSIONS: none. Every measured site's within-1px
  count and median edge improved or held against the gate;
  paired-count deltas (Wikipedia -8, Hacker News -18,
  SQLite +8) are live-content rotation, corroborated by
  the step 6/7 closes reading the same counts.
  STAGE VERDICT at the foundation band (8px): three of the
  eight Group A sites are at band (Hacker News, SQLite,
  arXiv with its script-state caveat); Group A in aggregate
  does NOT yet meet the foundation band. The planned
  correction sequence generalised across the six gate
  sites' constructions; it did not generalise to the two
  unadapted sites, whose residuals are float displacement,
  list participation, inter-article spacing and form
  controls -- constructions the K-families touched only in
  their gate-site forms. The stage remains open on the
  follow-up items below, not closed over them.
  FOLLOW-UP ITEMS (named; fixture questions; no fixes in
  this step):
  - A9-1 (archives, header logo): #logo holds an <a>
    (Chrome h 62.0) that generates NO box in NCT's dump;
    #logo reads h 50 against Chrome's 112.0, and the page
    header's dh -29.1 starts the page-wide dy cascade.
    Fixture question: a block div > inline anchor >
    replaced content (the site logo image) -- why does
    the anchor contribute no height (and no box) in NCT?
    Family B participation / box generation.
  - A9-2 (archives, floated regions): #home-news reads
    dx -241.3 / dw +241.3 with right edges aligned (a
    241px left displacement Chrome applies and NCT does
    not; the section's links reflow at the wider width,
    dh -19.8 each), and the homepage feature blocks read
    dw -121.2. Fixture question: a floated 241px left
    region beside an auto-width block -- does the block's
    box fail to be displaced? Family A float placement.
  - G9-1 (gutenberg, column distribution): the two
    category columns trade exactly 67px (column 1 dw +67,
    column 2 dx +67 / dw -67); the narrower column's
    lists gain a line (ul dh +24), the wider column's
    lose one (li dh -24), and 115 boxes below ride the
    dy+ consequence. Fixture question: what construction
    (flex, grid, multicol, floats) distributes the pair,
    and which share rule differs by 67px?
  - G9-2 (gutenberg, search form): the header search
    INPUT reads dw -177.4 / dh -22.0 and its BUTTON
    dx -424. Fixture question: the form's sizing and
    placement rule for the input and the button that
    follows it -- the control-metrics class plus the
    form's own layout.
  - W9-1 (wikipedia, dropdown intrinsic width): the two
    Vector dropdown panels' labels read dw -105..-110
    (149 boxes): the panels' shrink-to-fit width is ~108
    narrower in NCT with no height change. Fixture
    question: max-content measurement of the panels'
    form/label content.
  - W9-2 (wikipedia, mp-upper reflow): inline links in
    the #mp-upper table cells displace by up to dx +492 /
    dy +28, one link at dh -26 (a line lost), and one
    #mwLg language-list item reads dw +454 / dh +26.
    Fixture questions: line breaking of a long inline run
    inside a table cell at near-identical cell widths
    (family D), and the language list's column rule.
  - W9-3 (wikipedia, footer lists): #footer-icons reads
    dx +108 / dh +56 and #footer-poweredbyico dy +99 --
    the footer icon/places lists wrap or stack where
    Chrome keeps a row. Family A list/float participation.
  - S9-1 (slashdot, inter-article spacing): the 19
    article boxes are height-exact (dh +0.4) yet their dy
    drifts 0 -> -77.5 in ~-10 steps -- ~10px is lost
    BETWEEN articles, and a subset of article HEADERs
    reads dh -10.1. Fixture questions: margin collapsing
    across the article boundary (or a separator element's
    height), and what distinguishes the -10.1 headers.
  - S9-2 (slashdot, byline offset): inside the first
    articles, at article dy 0, the #details byline row
    reads dy +22.4 / dx -30. Fixture question: float
    participation in the article head (the story icon) --
    does the byline clear a float in NCT that it rides
    beside in Chrome? Family A float/line sharing,
    adjacent to section 214.
  - S9-3 (slashdot, sidebar list): #mostdiscussed item
    spans read dw +224 with dy growing +19 per item.
    Fixture question: the span's inline/block
    participation and the per-item height it produces.
  - S9-4 (slashdot, hidden labels): ~10 spans carry
    dx +/-9999 or -1087..-1227 -- visually-hidden label
    spans the two engines place at different off-canvas
    positions. A pairing class for offscreen-positioned
    text; small, recorded for completeness.
  - S9-5 (slashdot + hacker news, form controls): the
    search INPUT reads dh -17.0 (Slashdot), and the HN
    search FORM/INPUT pair reads dy +9.0 -- the standing
    control-metrics backlog item, now measured on two
    Group A pages.
  - S9-6 (sqlite, body tail): BODY dh -132 with all
    content within band. Fixture question: what
    contributes the last 132px of Chrome's body height
    (trailing margin, out-of-flow content) that NCT's
    body does not carry?


- **Step 9 follow-ups addendum -- the named blockers worked
  (2026-12-07):** sections 222-229 of Checks; the ledger's
  follow-ups section carries the landings. The addendum's
  fixture questions, corrected where the evidence went the
  other way: A9-1 was not replaced-content participation --
  the #logo anchor is height:0 with padding-top:13.1124%
  under border-box, and the missing rule was the border-box
  padding floor (the border box grows to the padding sum).
  A9-2 was not a float -- the homepage row is a CSS table,
  and the defect was the percentage column's desired width
  (max-content must not raise it; percentage columns hold,
  then satisfy in document order). Kernel (a) confirmed as
  stated: beyond the max-content sum the plain distribution
  scales by max-content. S9-1 was not inter-article spacing:
  the -10.1 lives in the articles' own heights -- a floated
  article whose zero-height footer holds only a clearfix
  ::after collapsed through itself, because the self-collapse
  test never looked at the content; a content walk
  (ContentCollapsesThrough) is the fix, with the empty
  ::after (content:"") still collapsing and the text-bearing
  one not. S9-2: the byline's static position was the block
  cursor; it now continues the preceding run's last line.
  W9-1/W9-3 shared no mechanism: the dropdown labels were a
  column-flex line measuring its widest item (plus an
  unhonoured align-self), the footer icons a max-content
  walk taking the widest float instead of the row sum.
  G9-1/G9-2 shared the flex family but not a mechanism: the
  automatic minimum inflated flex bases in ResolveMain, and
  inline-level children of a flex container were one
  anonymous run item, so the search input's width:100%
  never engaged (its height difference to Chrome, 38 vs 16
  at step 9, was the same item seen from the other side --
  as a flex item it stretches to the row; the control-metrics
  class does not own it). Still open, precisely: W9-2 (the
  #mwLg header-band row and list columns; not reduced to a
  fixture), S9-3 (block-in-inline: an inline element holding
  a block-level child widens to the full line -- trigger
  isolated by bisection to the child's display:block, float
  and position irrelevant; not fixed), S9-4 (text-indent is
  unimplemented in the engine, either sign; and positioned
  boxes nested in inline elements take the containing
  block's corner as their static position), S9-5 (control
  metrics, standing), S9-6 (body height vs the floated
  sidebar's margin-box bottom; replicas agree, trigger not
  isolated). Boundary re-measurement (median of 3, step 9
  settings, snapshot 20261207-224414-814c84c3): kernel.org
  and archives.gov join Hacker News at the foundation band;
  aggregate 73.4% within band (gate six 86.9%); the stage
  verdict is revised in the ledger. Raw outputs in
  C:\dev\sf9f\m1..m3 on the rig.


### Step 9 residue addendum (sections 230-234, 2026-12-07)

The four open items from the follow-ups addendum, worked in order.
W9-2 (section 230): white-space:nowrap reached neither line
construction nor min-content measurement; fragments under nowrap
now carry NoBreakBefore through every grouping path (a forced
break still wins) and nowrap/pre min-content is max-content --
#mwLg dh +72 -> 0.0 live. Two riders stand characterized and
unisolated (the #mp-itn link wrap, a ~3px available-width band
where every isolated replica agrees with Chrome; the .hlist
inline-list distribution, NCT's effective line width ~991
against the li's 954, plus a ~2.1px trailing-separator centering
offset), and a flex/grid-item float-containment observation
(Chrome's item height contains an overflowing floated
descendant; NCT's is its in-flow content) is recorded with them.
S9-3 (section 231): out-of-flow children no longer promote an
inline parent to a block container, and positioned elements
nested in inline content register at a zero-size marker's placed
position (a relative inline ancestor scopes them against its
union box) -- #mostdiscussed dw +224 -> 0.0 live; the in-flow
block-child split (true CSS 2.1 9.2.1.1) remains unbuilt, with
fixture s93k as its evidence. S9-4 (sections 232 + 234):
text-indent is implemented end to end (inherited; length and
percentage forms; the -999999px image-replacement form reads
exactly in both engines), and positioned descendants of
inline-blocks and run floats now ride the item's placement
translation (section 215's mechanism extended) -- the seven
Slashdot sr-only labels read at their in-flow points live; a
trailing-space static position keeps the space's advance
(+4.79, inside the band) as the bounded remainder. S9-6
(section 233): the real page's trigger is its trailing
<br clear="both"> -- br[clear] now maps to the clear property,
and the line after a clearing break is pushed below the floats
it clears (a trailing break extends its container to the
floats' margin-box bottom); BODY dh -128..-132 -> +0.11 in all
three boundary runs, and the follow-ups dip (99.1 -> 92.9) is
thereby attributed to this box plus sponsor-image capture
swings, in that order (share now 93.8, within-band stable at
105 while within-1px swings 96-106). Characterized alongside
and NOT fixed: the quirks-mode root chain sourced from
UA-sheet margins (discarded by Chrome at the root; author
chains and mid-document UA collapsing behave standardly) --
an absorption implementation was built, gated and withdrawn
for breaking the author-chain case; the fix needs margin
origin in the cascade. Boundary re-measurement (median of 3,
gate settings, snapshot 20261208-022339-0cb94fe2) is appended
to the front-info record as group-a-residue-2026-12-07:
Hacker News 99.7% (control, identical), SQLite 93.8%,
Slashdot 16.5% (median edge 20.10, from 27.60), Wikipedia
55.9% on the day's rotated main page with the out-of-band
mass below y=2000 (page state, not a residue mechanism;
#mwLg exact). The stage remains open on S9-5 (standing
control metrics), the W9-2 riders, the section 231 split
remainder, and the quirks-mode root chain. Raw outputs in
C:\dev\sf9r\runs on the rig.

## (i) User leads from the front-info page -- per-lead verdicts (2026-12-07)

Source: the user's reading of the published front-info page, relayed
as seven leads plus five follow-on instances (MDN and Apple navs,
weather.gov gradient, Apple hero, OpenStreetMap title wrap, three
Wikimedia Commons items, the Gutenberg slogan heading, the NPS wolf
background). Diagnosis only; no product code changed. Measuring
tree: snapshot 20261207-120133-b496c271, built from worktree
C:\dev\nct-leads at browser 7377361 (correctness block through
section 201) with the engine pinned at 37183361 (source staged from
the nct-yt1 checkout of the same pin; the snapshot self-reports
engine 028a8b14 / dirty=true from the staging, not from content).
Instrument: the controlled layout-compare (Chrome for Testing
158.0.8127.88, UA pinned, 1280x800, settle stable) plus pixel
sampling of both engines' viewport screenshots. Fixture battery:
C:\dev\leads-fix (46 pages, five batteries). Family letters are the
gate addendum's (A flow/height, B replaced elements, C CSS values,
D line construction).

Lead 1 -- list markers: CONFIRMED, three levels deep. The engine UA
sheet (Cascade.CreateUserAgent) gives ul/ol margins and padding but
no list-style-type disc/decimal rules; li is display:block (no
list-item concept); nothing in box generation or paint produces a
marker. Fixtures m1 (bare lists), m2 (author list-style-type:
square / upper-roman), m3 (list-style:none control): boxes identical
to Chrome's in all three; the marker zone is pixel-empty in NCT for
m1 and m2 (Chrome paints disc and square respectively), and m3's
control is empty in both. New capability item, not in families A-D:
marker box generation + paint, with the UA defaults in front of it.

Lead 2a -- vertical navs, three sites, three DIFFERENT mechanisms;
the one-shared-mechanism hypothesis is refuted with fixtures.
- MDN: range-syntax media queries are never evaluated. .menu is
  display:flex only inside @media (width > 1044px); fixture n4
  reproduces the vertical stack exactly (tabs full-width in NCT,
  one row in Chrome), and matchMedia probe n6 q3 reads
  (width > 1044px) as false at the same viewport where classic
  queries read correctly. Discriminator n14: (min-width:1200px),
  (min-width:1100px) and (width:1280px) all match in NCT, and
  (width:1024px) does not -- the media evaluator's width is 1280
  and classic forms are correct; only the range forms (>, >=, <,
  <=, chained) fail, in @media and in matchMedia alike. The live
  MDN dump shows the tabs stacked (menu__tab rows 1280 wide).
  Family C (media evaluation is value-layer adjacent; recorded as
  its own item: range-syntax media features).
- arXiv: NOT a stylesheet mechanism. Fixtures n7 (collapsed,
  nav display:none honoured), n7b (collapsed+open column, matches
  Chrome), n8 (uncollapsed row, matches Chrome) exonerate the DS
  cascade; n6/n13 exonerate the phone-fold script path
  (matchMedia("(max-width: 599px)") reads false at head-script and
  body-script time). But the live NCT dump carries
  is-nav-collapsed on the header AND is-open on the nav, where the
  served markup carries neither: the divergence is in the page's
  script-measured state (the fit-based React-hosted header variant
  is the remaining path; its bundle was not reduced here). A
  script-state divergence, recorded as such; not family A-D.
  Side observation from n7/n8: a flex item's margin-right:auto
  does not absorb free space in NCT (the logo packs right with
  justify-content:flex-end instead of staying left) -- a small
  family A flex item for the backlog. Side observation from n13:
  NCT reports window.innerWidth 1024 at a 1280 window (the host
  window is physical pixels under 125% display scaling) while
  layout and media evaluate at 1280 -- pages branching on
  innerWidth see a different width than pages branching on media
  queries.
- Apple: the nav list itself is correct (fixtures n3, n10, n12
  match Chrome box for box, and the live dump has the list at
  1040x44 horizontal). The symptom is the closed flyout painting:
  NCT computes visibility:hidden on the flyout subtrees (live
  report styles) but paints them anyway (the flyout lays out at
  949x484 and its rows are the vertical list the user saw). Same
  mechanism as Commons (a) below: hidden-state paint. New
  paint-layer item: visibility and opacity do not suppress paint.

Lead 2b -- arXiv links black: CONFIRMED, UA-sheet gap (joins lead
1's UA class). NCT's UA sheet has no a rule at all: fixture v1
(no author CSS) paints links (0,0,0) in NCT against Chrome's
(0,0,238); v2 proves author a{color} works in NCT; v3 proves
a:link is honoured and a:visited is NOT matched on unvisited
links (correct). The :visited framing is a red herring -- both
captures use fresh profiles; the live links carry no author
colour, so the difference is the missing UA link colour and
underline. Family: UA sheet completeness (with lead 1).

Lead 3 -- Gutenberg "New Releases": CONFIRMED as the recorded
family D line-clamp item, not a new one. There is no text-overflow
declaration in the sheet; the user's three observations map to
the flex rail's overflow-x:auto (the "horizontal overflow"), the
clamp's ellipsis (the "ellipsis"), and the height the clamp
imposes (the "fixed height"). Fixture g1 (the rail shape): title
spans 73.0 high in NCT against 57 in Chrome; g2 (clamp alone):
92.0 against 57 -- NCT wraps past three lines, no clamp. g3 adds
a sibling finding: with white-space:nowrap + overflow:hidden +
text-overflow:ellipsis, NCT WRAPS the text (3 lines, box 54
against Chrome's 18) -- white-space:nowrap does not reach line
construction, joining the gate's family D white-space leg (pre,
pre-line) with a third value. Placement: family D, the line-clamp
slice, with nowrap named as part of the same line-construction
block.

Lead 4 -- SQLite logo gradient: CONFIRMED as the K6 remainder,
unchanged. The real sqlite370_banner.svg carries two fills
referencing url(#linearGradient51); fixture s1 (the real banner
as <img>) shows the gradient region pixel-white in NCT where
Chrome paints the ramp, while the solid #0f80cc path paints in
both; s2/s3 (minimal linearGradient rect) paint nothing in NCT
as <img> and as inline SVG alike. SvgPainter's gradient boundary
is the whole mechanism; family: SVG paint (K6 remainder, the
separable linear-gradient slice).

Lead 5a -- Debian header logo absent: REFUTED on the measuring
tree. The real openlogo-50.png (interlaced) and a de-interlaced
copy both paint identically in NCT and Chrome (fixture d1/d1b,
same dominant colours including the swirl red); the live
debian.org run generates the 50x61 box at the header and the
swirl's red pixels are present in NCT's live screenshot. The
published capture's alt-text rendering is consistent with a
one-off load failure in that capture (the same night's runs
record network failures on other sites), not a code path. No
mechanism reproduces; recorded as refuted with the transient
caveat.
Lead 5b -- DebConf photo stretched: CONFIRMED, family B paint
leg. Fixture d2 (the page's exact declarations: max-width:96%,
max-height:400px, object-fit:contain, attrs 1024x751 in a 620px
column): the BOX matches Chrome exactly (595x420 both), and the
d3 constraint variants match Chrome on every leg -- the K1
sizing contract is intact. The difference is paint: Chrome
letterboxes the photo inside the box (content spans x 33..577),
NCT stretches the raster to the full content box (x 8..602).
object-fit:contain is not applied in replaced-element paint.
Family B, paint leg (the sizing axes are proven good).

Lead 6a -- cppreference header floats: CONFIRMED. The header's
right side is two float:right divs (search, then personal)
after an inline h5 in a 780px relative container. Fixture c1:
Chrome puts both floats on the title's line (y=8); NCT puts
both on the NEXT line (y=26, below the 18px container, which
does not grow). Float placement does not share the current
line with preceding inline content. Family A (float placement;
adjacent to section 184's float work, a distinct sub-mechanism:
float vs the line it is floated from).
Lead 6b -- the C++ reference box border: CONFIRMED, refined by
fixtures. The box outline is composed of single-side cell
borders (.mainpagetable tr.row td border-bottom, first/last
child border-left/right). NCT paints a border only when all
four sides are set: c4 (td{border:2px solid} paints; td and div
border-bottom alone do not), c5 (border-top alone: 0 red pixels
against Chrome's 802 across the battery; border-left alone: 0
green against 80; all-sides by shorthand or by longhands paints
in both; a single-side colour override on a four-side border is
also lost). Outline does not paint either (c2 b3: white in NCT,
red in Chrome). New paint-layer item: single-side borders and
outline. (c2's div with border:solid 1px silver paints a lighter
grey in NCT, 223 against Chrome's 192 -- a colour-value shade
difference recorded as a minor side observation.)
Lead 6c -- header gradient / weather.gov: the two named sites
share ONE mechanism, and it is not a gradient mechanism.
cppreference's fade is a background-image strip (page-fade.png,
repeat-x, positioned bottom); weather.gov's falloff is a
background-image strip (bg.png 1600x50, white-centred, repeat-y
center on body over #C5E5F5). Fixtures c3 and b2/b3 reproduce
both absences exactly. The general fixture b5 shows ANY
background-image (no-repeat or repeat) paints nothing in NCT;
b4 (NPS, below) the same. And b1 proves CSS linear-gradient
backgrounds paint CORRECTLY in NCT (both the background
shorthand and background-image forms, samples identical to
Chrome's) -- so the gradient primitive exists; what is missing
is background-image paint altogether (fetch state unmeasured;
the paint leg is absent regardless). One paint-layer capability
gap with corpus-wide share: background-image. Gutenberg's sheet
also uses real linear-gradient functions (rail fade, cover
shading) -- those are on the working primitive and are not part
of this gap. The SVG gradient of lead 4 is a SEPARATE mechanism
(SvgPainter), sharing only the word.

NPS wolf (background-image instance): CONFIRMED as the same
background-image gap. The hero is a div.picturefill-background
with an inline-style background-image (1024x300 crop) and
background-size:cover; fixture b4 paints nothing in NCT (white
at every sample) against Chrome's photo, in both the cover and
the auto variants. Corpus sizing of the background-image gap,
from the gate/census material and this battery: material on
cppreference (header fade), weather.gov (page background),
nps.gov (hero), Wikimedia Commons (several furniture images),
and Gutenberg (cover/rail shading uses gradients, which work;
its photographic covers are <img>) -- at least four of the 25
corpus pages use background-image materially, plus any page
using it for icons and sprites.

Apple hero image off-centre: CONFIRMED, logical properties.
The construction: an absolutely positioned img at
inset-inline-start:50% with transform:translate(-50%), height
100% of an absolute wrapper. Fixture h1 (exact): Chrome centres
(the image's centre stripe lands at x 620..659); NCT puts the
image at its static position with only the transform applied
(stripe clipped at x 0..27). Discriminators: h2 (left:50%
instead of the logical property) centres CORRECTLY in NCT, and
h4 proves transforms paint correctly in NCT (a translated div
lands identically in both). So inset-inline-start is not
resolved to left in positioned layout; the transform leg is
sound. Not the K4 -webkit-center model (this is standards-mode
logical-property resolution). Family: positioned layout /
logical properties (A-adjacent; recorded as its own item).

OpenStreetMap title wrap: CONFIRMED, and NOT the gate's family
B cell mechanism. The construction: h1{display:flex} > a{
display:inline-flex; gap; align-items:center} > img 30x35 +
text. Fixture o1: the anchor's WIDTH matches Chrome (171 both)
but its HEIGHT is 63 in NCT against 35 -- the img and the text
stack inside the inline-flex anchor instead of forming a row.
Controls o2 (plain inline anchor) and o3 (bare inline run)
match Chrome; o4 (a simplified HN-cell shape) also matches, so
the specified-width table-cell mechanism does not reproduce
here and is not implicated. The live OSM dump shows the same
stack (anchor 167x64). Mechanism: flex item placement for a
replaced element plus a bare text run inside an inline-flex
container -- the text's anonymous item goes below the replaced
item. Family A / flex (new sub-mechanism, beside the n7 auto-
margin observation).

Wikimedia Commons (a) -- three-dot menu: the icon is a CSS
mask-image glyph (see (b)); the menu items showing inline is
the hidden-state paint gap: Vector hides dropdown content with
visibility:hidden + height:0 + opacity:0 until the checkbox is
:checked. Fixture w1 (the exact construction): boxes identical
in both engines, but NCT paints the items (758 non-white pixels
in the items region; Chrome 0). Fixture w2 isolates the legs:
visibility:hidden text and opacity:0 text both paint in NCT and
neither paints in Chrome. Joins the Apple flyout finding: one
paint-layer item (visibility/opacity do not suppress paint;
overflow clipping of the painted overflow also absent in w1).
Commons (b) -- hamburger icon: the glyph is a span whose image
is -webkit-mask-image / mask-image (an SVG served by load.php)
over a background-color. Fixture w5: NCT paints the span as a
solid 20x20 block (400/400 pixels of the background colour)
where Chrome paints only the mask's bars (96 pixels) -- mask-
image is not applied, so no glyph shape exists. The "alt text"
the user saw is the label's text span, which Codex visually
hides on icon-only buttons; the box for it generates in NCT
(w1's label text box matches Chrome's; its paint suppression
rides on the same hidden-state class). Distinct primitive from
background-image: CSS masking. New paint-layer item.
Commons (c) -- Appearance radios: REFUTED as a form-control
paint class. NCT's live DOM contains the full Codex structure
(input.cdx-radio__input + span.cdx-radio__icon 18x18 + labels,
all with boxes), and fixture w3 shows native radios, checkboxes
and text inputs all paint in NCT, as do Codex-shaped controls
in w4 and var()-bordered rings in w6. But in the live shot the
icon ring's zone is pure white, and the live input's box is
28x26 -- NCT's generic UA input box, not Codex's 18px -- i.e.
on the live page the Codex styles for this JS-built menu are
not reaching the elements (the icon span's 18x18 size lands;
its ring does not paint, and the input's sizing does not
land). A stylesheet-application gap for that menu's delivery
path, not a control-painting gap; the exact Codex rule that
fails was not isolated here and is the fix tranche's fixture
question.

Gutenberg slogan heading: CONFIRMED, family C -- the same
clamp() item the gate measured, on the hero instance. The rule
is .homepage #slogan{font-size:clamp(2rem, 3.8vw, 2.2rem); ...}
over a base #slogan{color:#9a772b; font-size:32px}. NCT's
computed style on the real sheet (fixture gh1, report): colour
#9a772b applied, font-size 16px -- the clamp() declaration does
not evaluate, and the property falls to the inherited size
rather than to the base rule's 32px (an unevaluatable function
value behaves as unset in NCT's cascade, it does not drop to
the next winner). Live corroboration: the slogan box is 17.6
high in NCT. Isolated rules behave (gh2/gh5 match Chrome;
gh4 refutes a selector-parse abort theory: :checked ~ rules do
not disturb later rules). Note: section 202 (the shared math-
functions slice) landed on main during this investigation and
its record re-measures this very pair closed (38.72 against
38.72); the verdict above describes the measuring tree.

Lead 7 -- WHATWG long documents: phase profile and options.
Measured on the real WHATWG single-page spec (reachable in the
instrument) plus three synthetic scaling documents (2k / 8k /
32k sections of h2+p), from the app's own [layout] phase
timings in the debug log and process sampling. Per full layout
pass: big32000 (128,006 elements, 94 rules, 896,002 fragments,
content height 2,374,416px): cascade 2.0s (selector match 0.3s),
boxes 1.1s, geometry 26.8s, total 29.8s. WHATWG (342,102
elements, 705 rules / 581 distinct selectors, 1,050,003
fragments): cascade 49.7-53.5s (match 22.5-23.2s, element loop
27.3-30.3s), boxes 9.3-9.8s, geometry 72.3-81.5s, total
131.9-144.3s PER PASS. Geometry is ~0.21ms/element at both
scales (linear); cascade grows with rules x elements (match
cost per element rises ~25x from the 94-rule sheet to the
705-rule sheet). Passes repeat: big32000 logged 9 full passes
in 8 minutes under one capture (the settle/capture path re-runs
whole-document layout), and WHATWG logged two 130s+ passes
inside its window. Memory: the WHATWG worker's private bytes
climbed 5.2 -> 6.2 -> 8.7GB across three minutes of passes
(working set 6.7GB at last sample) and the run ended with NO
outputs (no report, dump or screenshot written) -- the bounded
unknown from the front-info captures is narrowed to this:
repeated full-price passes over a ~1M-fragment tree, with
retained state growing per pass, on a document whose single
pass already costs ~130s; the 150s capture timeout and any
settle window are unreachable, and memory death precedes
completion. The capture path adds its own scaling costs: the
report JSON for big32000 is 455MB (big8000 113MB, big2000
28MB -- ~3.5KB per element) and the capture paints a full-
document surface (the log records captures at 1280x593616 and
1280x2374417 for the 8k/32k documents).
Options (analysis only, nothing built): (1) Settle/capture
criteria: let a capture complete after ONE full pass plus a
bounded quiet window instead of repeated stability passes --
cheap, removes the multiplier, risks capturing a mid-mutation
state on script-heavy pages; does not touch the 130s pass cost
or the memory growth. (2) Geometry cost: the 0.21ms/element is
the pass; incremental layout (dirty-region re-layout) is the
real fix for mutation-driven re-passes and the largest
engineering item here; a cheaper partial is memoising subtrees
whose inputs are unchanged across passes (the DS (C) record's
architectural direction is adjacent). (3) Cascade: selector
match at 22s over 342k elements x 581 selectors wants an index
(rule bucketing by tag/id/class is the classical answer);
bounded, well-understood, helps every large page. (4)
Capture-path: stream or tile the report/dump serialisation
(the 455MB JSON is built as a string in memory), and cap the
paint surface to the viewport plus a margin for screenshot
purposes -- removes the capture's own memory term; does not
help layout. (5) Viewport-windowed layout/paint (lay out only
the visible region plus overscan, defer the rest): the
structural answer for spec-class documents, and the largest
risk -- it changes every relative-position and percentage
invariant that assumes a complete tree, and parity measurement
would need a windowed mode of its own. Recommendation shape:
(1) and (4) are capture-harness sized; (3) is a bounded engine
item with broad benefit; (2)/(5) are programme-level and
should be chosen deliberately, not as capture fixes.

Summary of new items for the backlog, by layer. UA sheet: link
colour/underline, list markers (generation + paint behind it).
Value layer: range-syntax media features (@media + matchMedia).
Cascade: Codex-menu stylesheet application (unisolated).
Layout: float vs its own line (6a); flex auto margins (n7);
inline-flex replaced+text stacking (OSM). Paint layer:
background-image (wide share); visibility/opacity suppression;
single-side borders + outline; object-fit; mask-image; SVG
gradients (already recorded). Script state: arXiv fit-header
divergence (unreduced); innerWidth vs layout viewport
inconsistency (1024 vs 1280).
### Block A follow-up addendum: the paint layer (sections 235-239, 2026-12-07)

The paint-layer backlog this investigation closed with was worked as
leads backlog block A, fixture-first at the paint level, one Checks
section per landing; the full record is the ledger's block A entry.
Per-lead dispositions:

- Lead 6c and the follow-on background instances (cppreference fade,
  weather.gov strip, NPS hero, Commons furniture): CLOSED, sections
  235 + 239. The drop was threefold -- the background shorthand
  expansion dropped every longhand but colour and image, the painter
  handed the image to the linear-gradient path which dropped url()
  layers, and collection never fetched background images at all.
  Live: the cppreference fade profile matches Chrome within one unit
  per channel; the NPS hero band reads as photograph (distinct
  colours 58 -> 4195 in NCT against Chrome's 5249; the hero rotates
  per load, so the mechanism is proven, not pixel equality);
  weather.gov's strip needed the second half of the fix -- its url
  was stylesheet-relative and NCT resolved it against the document
  (404), which section 239 answers by absolutizing url() targets
  against the declaring sheet's base at parse time; the live margin
  points now read exactly Chrome's (201,231,246) / (202,232,245).
- Commons (a) visibility/opacity: the PAINT side is CLOSED, section
  236 (suppression in the painter, visible descendants of hidden
  ancestors still paint, opacity as a group blend). The live
  dropdown zone's dark count did not move (2308 against Chrome's
  1861) although the header's other paint changed around it: with
  suppression proven by fixture, the live menu's hiding rule is not
  reaching the computed style -- that is this investigation's item
  (c), the Codex stylesheet-application gap on the JS-built menu's
  delivery path, still unisolated, and it stands with block B. The
  Apple flyout instances share the paint-side closure; their
  logical-properties half also stands with block B.
- Lead 6b borders and outline: CLOSED, section 237 (per-side
  width/style/colour as computed; outline with offset).
- Commons (b) mask-image: CLOSED, section 238 (url() mask planes,
  alpha and luminance). Live: the hamburger zone's dark count goes
  27 -> 106 (Chrome 90) -- the masked glyph paints.
- Overflow paint clipping (the w1 rider): the symptom is covered by
  the section 236 visibility fix, but general overflow clipping at
  paint is still unbuilt and stands as a paint-layer remainder,
  with radial-gradient CSS backgrounds, background-attachment:fixed
  painted as scroll, border-radius on per-side borders, and image
  masks in hit testing -- the ledger's block A entry carries the
  precise list.

### Block B addendum: UA sheet, value layer, and the cascade gap (sections 240-245, 2026-12-07)

The block A addendum left four leads standing with block B, plus item
(c) itself. All five were worked fixture-first; the full record is the
ledger's block B entry. Per-lead dispositions:

- Lead 2b (arXiv bare links black, no underline): CLOSED, section 240.
  Two defects: the UA sheet had no anchor rule, and :-webkit-any-link
  could never match (the parser bucketed the '-'-prefixed name as a
  pseudo-element). The UA sheet now carries Chrome's link rules
  (rgb(0,0,238) + underline; :active rgb(255,0,0)) and the u/ins and
  s/strike/del decoration rules; the text-decoration shorthand expands
  and the painter draws decorations resolved through the fragment's
  ancestry. :visited stays never-match by design: NCT keeps no
  history, so Chrome-with-empty-history is the matched behaviour.
  Remainder: non-solid decoration styles paint as solid.
- Lead 1 (HN/Wikipedia/Slashdot lists without markers): CLOSED,
  section 241 -- the block's one new capability. UA defaults (li
  display:list-item; ul disc, nested circle then square; ol decimal;
  menu/dir disc), the list-style shorthand, the ol/ul type attribute
  as a presentational hint, ordered counters with start/reversed/
  value (value reseeds the run), alpha/roman/leading-zero formats,
  and marker layout + paint with geometry measured from Chrome for
  Testing (disc ink ~0.3em, left edge at the item's border-box left
  minus 0.6em minus 6.5px; outside counter box = text advance + one
  space, right edge at the border edge; inside markers shift the
  first line). The fixture also caught list-style-position and
  list-style-image missing from the inherited set; both inherit now.
  Remainders: list-style-image url() unpainted (type marker stands
  in); counters scoped to DOM-parent sibling groups.
- Lead 2a (MDN fold; range-syntax media queries): CLOSED, section
  243. A range term has no colon, so the whole condition parsed to
  null and the @media block dropped at every width; matchMedia
  shared the path. The condition record gains range terms (feature,
  operator, value); feature-first, value-first and chained forms
  parse; width/height evaluate; both consumers ride the one path.
  The fixture pins the fold shape at 1280 and 800 with matchMedia
  agreeing.
- Apple flyouts / hero (logical properties): CLOSED, section 244.
  The logical shorthands expand, and a translation pass in
  ResolveStyle maps the logical longhands onto physical properties
  under horizontal-tb (direction from the element's own or inherited
  value), competing with physical winners by cascade position --
  shorthand products carry their shorthand's key. The Apple shape
  (inset-inline-start:50%) and its rtl variant are fixture-exact.
  Out of scope, recorded: vertical writing modes.
- Item (c) (Commons Codex menu): RE-DIAGNOSED, section 245. The
  supposed stylesheet-application gap is not in the stylesheet path
  at all. The Codex rules live in the codex-styles loader module;
  MediaWiki's loader flushes buffered module CSS on
  requestAnimationFrame as a plain <style> element, and a fixture
  reproducing that shape exactly -- including the real
  .cdx-radio__input rule -- applies correctly through NCT's
  mutation collection, reconcile and cascade. On the live page,
  driven with frames and tasks pumped, the flush occurs (a style
  element carrying cdx-radio rules is present) and
  skins.vector.clientPreferences reaches "ready", but the menu is
  never built: skins.vector.js sits in the loader's "error" state
  with all five dependencies "ready" and no tracked
  resourceloader.exception -- its script body fails under NCT's
  JavaScript host, recorded by the loader only as the bare state,
  and @wikimedia/codex / codex-styles never advance past
  "registered". The failing step is a script execution, upstream of
  menu construction and of style delivery both; it is not a cascade
  defect and not adoptedStyleSheets (no evidence points there).
  Precise remainder: identify the throwing statement inside
  skins.vector.js by instrumenting its execution (the loader does
  not expose the exception through its public state) -- owned by
  the JavaScript-host programme, not by a stylesheet block.

## (j) Group B (rich) geometry census -- the sixteen rich sites

- **Status:** Census complete (block step 10 of the simple-first
  programme, 2026-12-08). Measurement and classification only; no
  product change in this step. The backlog below (R1-R10, ordered
  by share) is the fix order for the next correction block.
- **Method (controlled instrument):** snapshot
  `20261208-053719-4196a66b` (browser 8668eff / engine 74f3878,
  dirty=false) vs Chrome for Testing 158.0.8127.88; UA pinned
  identically on both engines (desktop Chrome 158 UA); 1280x800,
  DSF 1; `--settle stable`, 60 s settle timeout; tolerance 1 px;
  metrics are the layout category; the foundation band in force
  is 8 px on every edge. Three runs per site; the recorded
  figures are the median run's (by median edge error). The three
  runs agree almost exactly per site (most are identical to the
  box; commons' within-band count varies 396/402/396 and usa.gov's
  paired count 283/296/296 on rotating content). Outputs in
  `C:\dev\sf10` on the rig. Gates on the measured tree: Checks
  defaults 3309 / 0 (attempt 1 died at the known AbortSignal
  wall-clock flake at ok=212, exit 0xE0434352; attempt 2 green --
  both attempts on record), ParityChecks exit 0, kevlar bb-replay
  1315 elements / 0 diagnostics, JSC hash the sanctioned value.
- **Headline metrics** (paired / within 1 px / within band /
  band share / median edge error / height-exact / only-in-Chrome /
  only-in-NCT):
  - rust-lang.org: 176 / 24 / 126 / 71.6% / 3.67 / 55 / 0 / 0.
  - weather.gov: 192 / 6 / 77 / 40.1% / 8.75 / 62 / 42 / 42.
  - commons.wikimedia.org: 1327 / 117 / 396 / 29.8% / 25.59 /
    1132 / 91 / 1025.
  - debian.org: 196 / 18 / 27 / 13.8% / 301.64 / 73 / 2 / 0.
  - loc.gov: 247 / 14 / 16 / 6.5% / 156.47 / 136 / 114 / 67.
  - en.cppreference.com: 709 / 42 / 44 / 6.2% / 26.60 / 463 /
    0 / 0.
  - developer.mozilla.org: 227 / 9 / 10 / 4.4% / 355.36 / 135 /
    133 / 24.
  - apple.com: 1261 / 11 / 43 / 3.4% / 315.18 / 1073 / 51 / 9.
  - gov.uk: 436 / 8 / 8 / 1.8% / 131.35 / 323 / 1 / 0.
  - nasa.gov: 663 / 10 / 11 / 1.7% / 8188.64 / 206 / 59 / 18.
  - usa.gov: 296 / 4 / 5 / 1.7% / 849.00 / 86 / 3 / 19.
  - python.org: 437 / 0 / 0 / 0.0% / 265.07 / 119 / 32 / 12.
  - nps.gov: 236 / 0 / 0 / 0.0% / 5376.64 / 30 / 92 / 54.
  - mozilla.org: 20 / 0 / 0 / 0.0% / 4984.74 / 9 / 421 / 261.
  - Aggregate over the fourteen measured sites: 6423 paired,
    263 within 1 px, 763 within band (11.9%), 1041
    only-in-Chrome, 1531 only-in-NCT. Two sites produced no
    measurement at all (failure states below). For scale: Group A
    closed its acceptance at 73.4% aggregate within band; the
    rich group's 11.9% is a different population (script-heavy
    marketing and application pages), not a regression -- no
    Group A site moved.
- **Failure states (no measurement exists):**
  - **WHATWG (html.spec.whatwg.org): the NCT capture does not
    complete.** Two attempts this census: the first ran 7.5
    minutes to 9.0 GB private memory and was terminated by the
    operator to protect the rig; the second, bounded at 240 s
    by a watchdog, was killed at 240.8 s at 9,366 MB peak
    private memory. Neither produced a dump. This is the lead-7
    item with fresh numbers: a single layout pass over the
    342k-element document costs ~130 s and the capture runs
    repeated full passes while retaining memory. Recorded, not
    engineered around; the options stand in investigation (i)
    lead 7 ((1)+(4) harness-sized, (3) selector indexing
    bounded, (2)/(5) programme-level).
  - **Tom's Hardware: the NCT capture fails deterministically.**
    All three runs exit 1 in ~7 s with stderr "NCT Browser:
    Index was outside the bounds of the array." and no dumps --
    the script-stage exception the corpus admission check found
    (2026-12-07), now firing earlier than the admission
    attempts (15.4 s / 6.7 s) and identically every run. The
    December 4 sentinel had NCT loading this page in 52.5 s.
    Owned by the commissioned Tom's Hardware diagnosis, which
    now has a deterministic, seconds-fast reproduction.
- **Clusters** (cause / sites / scale / signature / confidence).
  The rich group's mass is NOT one mechanism: it is two
  structural classes (column rows and collapsed content), one
  DOM class (script state), and a tail of text, width-basis,
  control and instrument items.
  - R1 **Multi-column rows stack to a single full-width
    column.** nps.gov, nasa.gov, loc.gov, usa.gov, MDN. The
    largest geometry class: nps.gov's card grid is 379 px
    columns in Chrome, 1136 px stacked in NCT (#main dh
    +5376 of the page's +5748); nasa.gov's article blocks
    repeat the shape down the page (#primary dh +23844; the
    hero's two 608 px columns become one 1232 px column);
    loc.gov's section-4 grid (ul 915 tall in Chrome, 12888 in
    NCT, dh +11973); usa.gov's icon-link row (li 256 px across
    in Chrome, 1024 px stacked in NCT) and its footer nav;
    MDN's content sits at x=0 full width where Chrome has a
    248 px sidebar offset and a 768 px column. The
    constructions differ per site -- USWDS grid classes
    (usa.gov), CommonSpot gridRow/gridCol (nps.gov), WordPress
    block columns (nasa.gov), MDN's sidebar grid, loc.gov's
    card grid -- so the fixture question is per construction:
    a minimal page in that construction at 1280; does the
    column mechanism (grid template/span, flex basis, float)
    engage in NCT, and if not, which input (the template
    value form, the span form, a min-width gate) is dropped?
    Pattern PROVEN by the rects on five sites; the per-site
    input is the fixture's job. ~1300+ out-of-band boxes.
  - R2 **Collapsed or hidden content is laid out in flow.**
    commons.wikimedia.org, apple.com, usa.gov, nps.gov,
    python.org. The Vector language list on Commons: the ul
    is 268 tall in Chrome, 10305 in NCT; ~341 items (1023
    li/a/span boxes) have no Chrome counterpart, and
    #vector-main-menu is 837 tall in Chrome, 10833 in NCT.
    Apple's globalnav flyouts: the submenu panels all sit at
    y=0 in Chrome; in NCT they take successive in-flow
    positions 44 px apart down the nav, their inner content
    lays out ~950 px wide where Chrome's is ~46 px, and the
    four largest submenu clusters alone own 220 out-of-band
    boxes (the search submenu's height differs by -160). The USWDS banner on usa.gov is
    52 tall in Chrome, 148 in NCT (its collapsed content in
    flow, +96 step over the whole page), and its
    #gov-banner-default subtree (19 boxes) exists only in
    NCT; nps.gov carries the same banner (+112 step at the
    page head). python.org boxes its #nojs banner (the page
    head sits +48). The hiding inputs differ (a JS-managed
    collapse -- the Commons menu system is the section 245
    errored skins.vector.js module's territory; a USWDS
    hidden region; Apple's flyout positioning) -- fixture
    per input: the served markup and sheet for the region;
    which rule bounds or positions it in Chrome, and why
    that rule does not reach NCT's layout. PROVEN as a class
    by the rects; per-input cause is the fixture's job.
    ~1500 boxes plus three page-wide steps.
  - R3 **Script-state DOM divergence** (content one engine's
    DOM has and the other's does not, beyond R2's in-flow
    cases). mozilla.org is the extreme: 20 paired, against
    441 Chrome boxes and 281 NCT boxes --
    Chrome's main is 6098 tall built of div sections and a
    #gallery (73 boxes only-in-Chrome); NCT's main is 1224
    tall built around a single section subtree (162 boxes
    only-in-NCT); the trees are two structures of the same
    page and pair only at the wrapper. loc.gov: the rotating
    banner's cloned slides exist only in Chrome, its
    campaign modal only in Chrome (114 only-in-Chrome total),
    while NCT boxes a different banner subtree (26).
    Commons: the #mf-content-links blocks (~88 boxes) exist
    only in Chrome. MDN: the navigation popup's two halves
    split across the engines (NCT boxes the popup nav,
    Chrome the search button and user menu). nasa.gov: a
    mobile navigation trigger exists only in NCT, a second
    header only in Chrome. Fixture question (shared with the
    Tom's diagnosis's item 1): for each site, is the served
    HTML equivalent, and which script round builds the
    divergent subtree in the engine that has it? PROVEN as
    a class; per-site reduction is the diagnosis-shaped work,
    not a layout fix.
  - R4 **Text measurement and line breaking (family D).**
    en.cppreference.com, weather.gov, rust-lang.org,
    python.org. cppreference's mass is its main content
    table: a -15 step at #bodyContent's head, then row
    heights lose a few px per row (tr dh -10 on a 590 px
    row) accumulating to dy -54 by the third row and a
    -28 total content height -- per-line loss inside table
    cells full of link lists. weather.gov: the footer legal
    text takes two more lines in NCT (+32), the topnav's
    ninth item wraps to a second row, a forecast link wraps
    at 69 px against Chrome's 110. rust-lang.org (the best
    rich site at 71.6%): heading blocks measure 12-34 px
    narrower in NCT and one paragraph wraps one line fewer
    (dh -27) -- shrink-to-fit text widths. python.org's
    slideshow code block: the pre is 442 wide / 120 tall in
    NCT against 422 / 240 in Chrome. Fixture: multi-line
    link-list table cells, a narrow legal column, and
    heading text in the sites' fonts; is the per-line delta
    in the line-height, the text advance, or the wrap
    choice? ~700 boxes.
  - R5 **A 1265 px layout basis on MDN and nasa.gov.** On
    exactly these two sites Chrome's body is 1265 wide
    against the stated 1280 viewport and every full-width
    box carries dw +15 (NCT uses 1280); on the other twelve
    measured sites both engines lay out at 1280. MDN: 227
    paired, most carrying the +15. nasa.gov: the same +15
    under its R1 mass. Fixture: a minimal long page under
    this instrument -- when does Chrome lay out at 1265
    (a classic-scrollbar basis the page itself triggers?),
    and should NCT's layout width follow the same rule?
    PROVEN as an observation; cause open.
  - R6 **Flex rows distribute by content instead of the
    container.** debian.org, gov.uk, python.org. debian's
    two-column section is 640/640 in Chrome and 942/1066 in
    NCT (the pair overflows the 1280 container); its
    article strip follows (articles 900 against 598, their
    images at a different ratio, 855x420 against 568x371).
    gov.uk's header search form is 960 wide in NCT against
    630 (its button wrapper takes the full row and pushes
    the button to the next line). python.org's nav wraps
    its sixth item to a second row and its header search
    region is 155 tall against 101. Fixture: a flex row of
    content-rich columns and a search form row; which of
    basis, shrink, or the min-content floor NCT mis-states.
    (debian's image ratio is a second fixture: the article
    figure's aspect rule against the img's natural ratio.)
  - R7 **SVG internals in the layout dumps (instrument
    class).** Chrome's dump boxes SVG child elements that
    NCT's dump does not emit: MDN 103 TSPAN (+ TEXT /
    TEXTPATH), nps.gov 19 PATH + 15 SVG + 10 USE, nasa.gov
    G elements. These inflate only-in-Chrome and depress
    pairing without any geometry being wrong. Fixture: an
    inline SVG with text and paths; which child boxes does
    each dump emit? Owned by the dump, not the engine's
    layout. ~150 boxes.
  - R8 **Control metrics (the S9-5 standing item, now with
    census shares).** gov.uk's cookie-banner buttons are
    57 tall in NCT against 38 (+19 of its page-head step);
    python.org's search field is 18 against 37; nps.gov's
    nav toggle 60 against 42; loc.gov's header toggle 48
    against 38. Small box counts, but each sits at a page
    head and its delta becomes a page-wide dy step. The
    calibration fixture set already exists as S9-5's
    question; the census adds four live shapes.
  - R9 **Table column distribution (commons tagline).**
    The Commons header table's two cells are 546/426 in
    Chrome, 588/384 in NCT (dw -/+42, and the inner list
    rides 42 higher). Sections 219/223 closed the unsized
    and specified forms this resembles; this instance's
    input mix is the fixture question. ~50 boxes, one site.
  - R10 **The gov.uk skip link (visually-hidden utility).**
    body > a is 1x1 in Chrome and a 1280x40 in-flow bar in
    NCT: +40 of gov.uk's +59 header step (the cookie
    banner's controls own the other +19, R8). One element,
    one site, page-wide downstream. Fixture: the
    govuk-skip-link class shape (absolute positioning +
    1 px size + clipping); which declaration NCT drops.
- **Instrument notes.** (i) weather.gov's 42/42 unpaired
  boxes are a pairing offset, not missing content: one extra
  body-level div early in NCT shifts every sibling's
  nth-of-type index (the tag histograms of the two unpaired
  sets are identical: DIV 25 / A 9 / IMG 7 / SPAN 1); the
  underlying div difference is real (NCT's div is 60 tall at
  y=0, Chrome's corresponding sliver 10 at y=60) and is
  recorded with weather's R4/R2 shares. nasa.gov's header
  pairing offset (header:nth-of-type(2) in Chrome against
  nth-of-type(1) in NCT) is the same class. (ii) The batch's
  first, aborted attempt produced one Chrome-side capture
  failure (debian.org's Chrome dump was an about:blank page)
  -- transient; the three recorded runs are clean and agree.
  (iii) apple.com's delta-carrying element count (1317)
  exceeds its paired count (1261); the headline figures use
  the summary's compared count, as every prior record does.
- **Movement against prior partial measurements.**
  cppreference: the step-6 preview read 709 paired / 20
  within / median 26.78 / height-exact 462 and attributed
  the residue to a "header-tools cluster". The census reads
  709 / 42 / 26.60 / 463 -- within-1px doubled across the
  blocks A/B era, median and height-exact unchanged -- and
  the drill REFUTES the preview's attribution: the mass is
  the main content table's row accumulation (R4), not the
  header tools. The leads' observations all reproduce:
  Apple's flyouts (R2), the Commons menu state (R2/R3,
  section 245's module), MDN's fold (its layout engages --
  MDN's residue is the sidebar grid and the popup, R1/R3,
  not the range-query fold section 243 fixed), weather.gov
  and nps.gov's background strips paint (their residue is
  geometry, R1/R4). mozilla.org is the census's surprise:
  no prior record suggested the page would pair at only 20
  boxes.
- **What the census does not show.** Paint is not measured
  here (the block A/B paint items stand on their own pixel
  evidence). Script-state clusters (R3, and R2's JS-managed
  inputs) are classified, not reduced: reducing them is the
  JavaScript-host programme's work, and the Tom's Hardware
  diagnosis is its first commissioned instance. The band
  verdict for Group B is not a stage gate: no rich site is
  at the foundation band, and the stage's acceptance remains
  a Group A question; Group B's correction block works the
  R-order above.

Correction-block addendum (2026-12-08). The backlog above was worked in census order. Landings: sections 251-252 (browser bd6fb26 / engine 0cc0326) and 253-254 (browser 32ae864 / engine 7b97797); Checks 3365 / 0, ParityChecks exit 0, kevlar 1315 / 0 at the boundary. R3 was re-measured first on the post-250 tree: Commons onlyN 1025 -> 2 (section 250 closed the census's Commons R2 mass), mozilla / loc / MDN unchanged.

Per-item disposition:
R1 -- two mechanisms landed. flex-flow shorthand expansion (section 251) and escape-aware selector identifiers (section 252) close the USWDS constructions: nps median 5376.64 -> 115.64, nasa 8188.64 -> 100.58 (single-run spot checks), and the boundary table below carries the medians of three. Remaining: (a) multi-column layout is entirely unbuilt -- fixture contract measured (recorded in the ledger's Group B correction block, under What remains): usa.gov identifier list and loc.gov footer columns carry its signature; (b) loc.gov's tile section (ul 12,888 NCT vs 915 Chrome) did not reduce -- its rules are not in base.css under the trending-items name; (c) MDN's sidebar grid and usa.gov's card list (dh +2126) stand unreduced; the live USWDS sheet and the exact footer chain both probe exact, so usa.gov's remainder is not a stylesheet-parse failure.
R2 -- mostly script state wearing a layout costume. The [hidden] UA rule, the plain visually-hidden forms and collapse handling all verify by fixture. usa.gov's banner content (+96) has no hidden attribute in the served markup; Chrome's collapsed state is script-produced (USWDS accordion init, which does not complete in NCT) -- moved to R3. Commons' share dissolved under section 250. Apple flyouts (44px steps) and python #nojs (+48) unfixtured, census statements stand.
R3 -- post-250 state: mozilla.org unchanged and extreme (20 paired / onlyC 421 / onlyN 261 / median 4984.74). The two captures are substantially different documents: NCT's DOM holds 281 elements, navigation- and footer-dominated (114 anchors, 110 list items; the m24 navigation and colophon), against Chrome's 441 with the homepage's main sections (home / gallery / media / newsletter) present. NCT's script diagnostics show the page's early scripts throwing (a TypeError on t.indexOf; window.Mozilla.gpcEnabled and window.Mozilla.Cookies.enabled read as undefined), consistent with the page's initialization failing before content population; whether the server also varies the document by client was not separated in this block. Mechanism unclassified beyond that evidence. usa.gov's USWDS script initialization joins this item (banner). loc.gov carousel clones + campaign modal, MDN popup halves, Commons #mf-content-links: census statements stand.
R4 -- not reduced in this block. Census statements stand (cppreference dy accumulation, weather footer +32, rust heading widths, python PRE 240 vs 120).
R5 -- SETTLED and landed (section 254): scrollbar-gutter: stable on the root element; the product reserves the 15px gutter at the root layout call; vw and media queries keep the full viewport. Not a harness artefact.
R6 -- not reduced; one datum added: flex items at flex: 0 0 25% with 1px borders read dw -2 (basis applied to the border box; Chrome sizes the content box) -- parked at section 251.
R7 -- accounted: 197 of 1041 onlyC are SVG internals (TSPAN 103, TEXT 5, USE 14, PATH 30, RECT 24, POLYGON 13, G 6, CIRCLE 1, LINE 1) vs 5 onlyN. Recommendation: the compare instrument should report SVG-internal elements as a coverage class (text / use-shadow / shape) instead of layout divergence. No instrument change landed in this block.
R8 -- not reduced; census statement stands (the control-metrics calibration tranche is still owed, now also carrying the nps toggle 42 -> 60 and loc toggle 38 -> 48 readings).
R9 -- not reduced; census statement stands (Commons tagline td 546/426 vs 588/384), adjacent to sections 219/223 as recorded.
R10 -- CLOSED by section 252, pinned by section 253 (the :not(.\:focus) form in the live rule).

Revised per-site table (median-of-3, snapshot 20261208-092921-f1e5a70d, band 8px; step-10 census figures beside):
| site | census paired / within band / median | boundary paired / within band / median |
|---|---|---|
| rust-lang.org | 176 / 126 / 3.67 | 176 / 126 / 3.67 |
| weather.gov | 192 / 77 / 8.75 | 192 / 77 / 8.75 |
| commons.wikimedia.org | 1327 / 396 / 25.59 | 1328 / 435 / 22.00 |
| debian.org | 196 / 27 / 301.64 | 196 / 27 / 301.64 |
| loc.gov | 247 / 16 / 156.47 | 247 / 16 / 156.47 |
| cppreference.com | 709 / 44 / 26.60 | 709 / 44 / 26.60 |
| developer.mozilla.org | 227 / 10 / 355.36 | 227 / 14 / 355.36 |
| apple.com | 1261 / 43 / 315.18 | 1262 / 43 / 315.18 |
| gov.uk | 436 / 8 / 131.35 | 436 / 9 / 91.35 |
| nasa.gov | 663 / 11 / 8188.64 | 712 / 14 / 82.00 |
| usa.gov | 296 / 5 / 849.00 | 284 / 12 / 849.00 |
| python.org | 437 / 0 / 265.07 | 437 / 0 / 265.04 |
| nps.gov | 236 / 0 / 5376.64 | 236 / 0 / 115.64 |
| mozilla.org | 20 / 0 / 4984.74 | 20 / 0 / 4984.74 |
| html.spec.whatwg.org | not measured | not measured (capture does not complete) |
| tomshardware.com | not measured | not measured (consent-wall state: NCT capture holds 1 element against Chrome's 1496) |

Aggregate over the fourteen measured sites: 6423 paired / 763 within band (11.9%) at the census; 6462 paired / 817 within band (12.6%) at the boundary. Commons' boundary figures are the median of the two runs whose compares were produced (both agree with the R3 spot re-measurement). usa.gov's paired count fell 296 -> 284 on live-content rotation; its median is unchanged. WHATWG's boundary capture was operator-stopped at 324 s in run 1 (the standing long-document behaviour) and the site was excluded from runs 2-3 rather than stall the boundary; it stands not-measured, as at the census.

## (k) Tom's Hardware targeted loading diagnosis (2026-12-08)

Commissioned at the corpus admission of Tom's Hardware (ledger, 2026-12-07):
the NCT capture of https://www.tomshardware.com/ exited 1 in ~7 seconds,
stderr exactly "NCT Browser: Index was outside the bounds of the array.",
deterministic across runs, where the December 4 sentinel had loaded the
page in 52.5s with 938 paired elements, two module failures and three
selector exceptions. The brief's seven establishment items, answered in
order, then the endpoint.

### Reproduction and the shape of the failure

The snapshot exe (browser 8668eff / engine 74f3878, dirty=false) reproduced
it in ~7.1s: exit 1, the one-line stderr, and NO screenshot, report or
diagnostics files. The debug log showed the pipeline reaching the images
stage (130 images collected, fonts registered) and then, at 3806ms,
"[script] script run after publication failed: Index was outside the bounds
of the array." -- with no "JavaScriptCore engine created" and no
"running N script(s)" line. The script-stage failure is caught inside the
pipeline (script failures are diagnostics, never navigation failures), so
the process death came later: the harness's own unprotected Relayout threw
the same exception. One layout exception, thrown twice.

Minimal diagnostic surfacing was added (see "Instrumentation" below): the
script-stage catch sites now log the full exception. The instrumented run's
stack: IndexOutOfRangeException at DocumentLayout.Engine.LayoutGridChildren
(DocumentLayout.cs:3430), reached from Layout() via RelayoutCore from
RunScriptsAsync line 3310 -- the PRE-SCRIPT layout checkpoint. No script
ever ran. The failure is a layout-engine crash, not a JS-host failure;
investigation (i)'s section-245 Wikimedia case is a different mechanism
(that page passed layout and reached script execution).

### The first causal divergence (proven)

LayoutGridChildren derives the column count as
max(grid-template-columns count, grid-template-areas column count), sizes
the explicit tracks from grid-template-columns alone, and then indexes the
track-width array by the area-derived count. When grid-template-areas
names MORE columns than grid-template-columns lists, the array is shorter
than the loop. The row axis already pads its template to the area-derived
row count (DocumentLayout.cs:3463-3464); the column axis never got the
same padding. LayoutGridStacked derives its count from its own tracks and
is internally consistent -- the hazard is only the main grid path.

The page's trigger is spec-valid. The masthead element
([data-component-name="SiteHeader:Masthead"]>div) carries
grid-template-areas: var(--site-header-grid-template-areas,
"logo locale-selector social-icons sign-in search") and
grid-template-columns: var(--site-header-grid-template-columns,
minmax(25%,1fr) auto); its inline style sets ONLY the areas variable, to
'logo locale-selector social-icons subscribe sign-in search' -- six area
columns against two explicit tracks. The extra area columns are implicit
tracks (grid-auto-columns, initial value auto). Chrome lays it out; NCT
crashed. A mobile variant (7 areas vs 3 tracks) sits behind a
max-width:699px media query.

Sentinel comparison: NCT changed, not (only) the page. Engine commit
2a7dcb3 ("Grid layout implements the template instead of stacking",
section 187) landed 2026-12-07 00:50 CST -- after the December 4 sentinel.
Before it, every grid took the stacked fallback and this crash was
impossible. The section-187 areas implementation introduced the hazard.

### Item 1 -- served HTML equivalence

Fetches of https://www.tomshardware.com/ with NCT's user agent
(NctBrowser/0.1) and with a Chrome 158 user agent are byte-identical:
HTTP 200, 1,789,924 bytes, SHA-256
9F0BFB5E7474B648BBD7604AEF8D380707A909391A8A7AB3134DE5C3A6815173 -- also
matching NCT's own fetch log ("bytes=1789924"). The server serves NCT the
identical document.

### Item 2 -- timings, separately

NCT (post-fix run, pipeline stage stamps on the navigation clock): fetch
222ms; parse complete 270ms; styles 719ms (23 author sheets, 5682 rules);
published 723ms; images 1173ms; the scripts stage's pre-script layout
checkpoint took 3462ms; scripts stage end (incl. the dynamic-obligation
wait) 7686ms; whole capture process 9126ms. Pre-fix, the run died at the
3806ms mark inside the scripts stage: DOMContentLoaded and load never
fired and readyState never left "loading".

Chrome 158 (PerformanceNavigationTiming, same machine): responseEnd
191ms; domInteractive 708ms; DOMContentLoaded end 868ms; domComplete
6378ms; loadEventEnd 6393ms. (The admission record's Chrome load of
31,012ms was the census's cold full-settle measurement under different
conditions; both figures stand in their own contexts.)

### Item 3 -- first script exception, first failing module

Post-fix, the script pass runs 93 scripts. In execution order the first
failure is module 19 (NCT numbering), the LocaleSelector vite chunk
(.../Region/LocaleSelector/LocaleSelector.ts-DYXdd1RJ.js), at 2ms after
its evaluation started: "undefined is not an object (evaluating
'window.reliableDOMContentLoaded.then')". Module 24
(RegionRedirectBanner) fails identically. Module 25 (an inline module)
fails on a selector list (item 5). No classic script throws before them.
Later dynamic-script failures, logged but not in the page diagnostics:
a ReferenceError for XMLHttpRequestEventTarget (dynamic inline), a
ReferenceError for PerformanceObserver, a TypeError on
'n.pathname.charAt', and the champagne script's own malformed selector
(item 5). The page diagnostics carry exactly four entries: the two
reliableDOMContentLoaded module failures and the two selector throws --
the sentinel's named gaps, reproduced.

### Item 4 -- window.reliableDOMContentLoaded: definer, consumers, order

Definer: inline classic script, document position 35 of 93 -- a Future plc
bootstrap IIFE that assigns window.reliableDOMContentLoaded = a Promise
resolving on DOMContentLoaded (with a thenable fallback when Promise is
absent), alongside reliablePageLoad and ccpaAppliesPromise. Chrome CDP
trap evidence: the global is set at readyState "loading", 216ms into the
navigation (assignment from the inline script at page line 2605), and is
an object at DOMContentLoaded (827ms) and at load.

Consumers: the LocaleSelector module (module script element at document
position 18) and the RegionRedirectBanner module (position 23); both call
window.reliableDOMContentLoaded.then(...) at module top level.

The divergence is execution ORDER. HTML defers module scripts: in Chrome
all modules evaluate after parsing completes, i.e. after classic script
35 has run, so the global exists. NCT's script pass executes each script
as its element is reached in document order -- the code says so in terms
("Modules are deferred in HTML; in this architecture everything runs
post-parse in document order, so the module's graph executes when its
element is reached"). Modules at positions 18 and 23 therefore evaluate
BEFORE classic script 35 executes, and the global is still undefined.
This is the mechanism behind the sentinel's two module failures: a
general platform divergence (module deferral), not a page defect and not
a JS-engine defect. A fix means re-scheduling module evaluation after the
classic pass in RunScriptsAsync, with the async-interleaving and
dynamic-obligation semantics re-pinned -- a tranche of its own, NOT
attempted here. Ready-to-build reduction: a page whose module element
precedes an inline classic script that sets window.__lateGlobal = {};
the module reads it at top level. Spec result: defined. NCT today:
TypeError at evaluation.

### Item 5 -- the exact selectors

Script-side selector rejections were previously invisible (the
diagnostics carried only "Unsupported selector syntax at N."); the new
[selector] debug-log line (below) names them. Every rejection on this
page except one is a comma-separated selector LIST, which
BrowserSelector.Parse does not accept at top level:

- module 25 (diagnostics): '[x-data],[x-init]' -- fails at the comma,
  offset 8. (Alpine.js's bootstrap query.)
- script 87 (diagnostics): 'a.kiosq-allow-user, a.kiosq-allow-granted'
  -- comma at offset 18.
- thrown and caught inside dynamic scripts (log only):
  'link[rel="stylesheet"],link[rel="preload"],style' (comma at 22),
  '.close-btn, #close-bnt' (10),
  '.hawk-placeholder,.hawk-nest,.hawk-base,.hawk-root,.ecom-root' (17),
  '#article-body a, #gallery-body a, .article-body a,
  .p-body-pageContent a' (15).
- the exception: 'script[src="https://champagne.futurecdn.net/
  champagne.js]' -- "Unterminated attribute value"; the page's own
  selector is malformed (missing closing quote) and Chrome rejects it
  too. Not an NCT gap.

The sentinel's "three selector exceptions" are this same class; today
two reach the page diagnostics and four more are thrown-and-caught in
dynamic scripts. Selector lists are valid input to querySelector,
querySelectorAll, matches and closest; supporting them means
BrowserSelector.Parse (or the four DOM binding sites) accepting a list --
an engine change with cascade-specificity and memoisation surface (the
type's Source-keyed matched-set memo and the ParityChecks selector pins).
Proven mechanism, deliberately not fixed in this tranche; the reduction
is any of the strings above against querySelectorAll.

(For completeness: the hundreds of [style] "selector skipped" lines are
the stylesheet path -- Tailwind arbitrary-value classes with escaped
brackets/colons -- a separate, already-known stylesheet-side gap, not
script exceptions.)

### Item 6 -- duplicate fetches, incl. the post-script collection pass

Stylesheets: BOTH external stylesheets (the vite main-styles sheet and
the hawk ecomwidgets sheet) are fetched exactly 2x -- once by the
pre-publish collection (23 author sheets, 5682 rules) and once by the
post-script recollection (28 sheets, 5940 rules; scripts added five).
The post-script pass re-fetches and re-parses linked sheets instead of
reusing the first pass's text. Images are re-collected in three passes
(130, then 131, then 131) -- collection passes, with no evidence of
duplicate image network fetches. Modules: each module evaluates once;
dynamic script fetches (17, sequence-numbered) are each fetched once.
The two consent bundles are fetched from URLs containing a literal
"undefined" path segment (www.tomshardware.com/undefined/unified/...)
and 404 in NCT; the same construction in Chrome does not produce those
URLs (item 7's consent wall is the visible correlate; the base-URL
mechanism is unproven and is the next investigation's opening question).

### Item 7 -- JavaScript disabled, both browsers

Chrome with script execution disabled (CDP Emulation): the page
completes; the server-rendered editorial structure is present --
masthead, News Stream, Quick Takes, Reviews, Best Picks, CPUs,
Graphics Cards headings; 544 links.

NCT with JavaScriptCore.dll absent (scripts skipped cleanly, the
build's own no-JS path): capture exit 0; the full document lays out --
3229 elements, 2669 text fragments, content height 11,037px -- masthead,
navigation (Best Picks, CPUs, GPUs, News, Laptops) and article
headlines all present as laid-out text. The principal editorial content
is server-rendered and renders in both browsers with JS disabled.

With JS ENABLED in NCT the picture differs, and this is the page's
state after this tranche's work: the capture completes (exit 0, ~9-10s)
and the scripts run, but the final laid-out page is a single
full-viewport fixed iframe (100vw x 100vh, z-index 2147483647) over an
overflow:hidden body -- the consent framework's interstitial; the
editorial content produces no boxes (6 elements, content height 16).
The sentinel's 938 compared pairs say the December 4 page under NCT
rendered content; whether the page's consent behaviour changed since,
or the sentinel harness's settle path differed, is not established by
this diagnosis. The /undefined/ bundle 404s (item 6) are the standing
correlate.

### Endpoint -- fixture and fix (landed)

Fixture first: Checks section 246 ("grid areas wider than template")
pins the masthead shape against Chrome-measured boxes: areas
"a b c d e f" over grid-template-columns:100px 100px in an exact-fit
400px container -- explicit tracks place their items (a 0/100, b 100/100)
and the four implicit columns size to content (c 200/50, d 250/50,
e 300/50, f 350/50); a one-track/three-area variant; an areas==template
control; a row-axis control. Pre-fix, the full Checks run passed all
3309 baseline checks and then DIED at section 246 with the same
IndexOutOfRangeException (Program.cs, section 246's Relayout) -- the
fixture-first proof.

Fix (engine, general): in LayoutGridChildren, pad the column template
with implicit Auto tracks up to the area-derived column count -- the
grid-auto-columns initial value, mirroring the row axis's existing
padding five lines below. Five added lines, no other change. Chrome
also STRETCHES auto tracks into free space (measured: explicit
100px auto auto in a 600px container gives 250px auto tracks, not
their 50px max-content base); NCT's track sizing does not do this
stretch -- recorded here as a separate remainder, deliberately kept
out of section 246 (its containers are exact-fit so no free-space
distribution is in play).

Gates on the landed state: Checks 3315/0 (3309 baseline + 6 new),
ParityChecks exit 0, kevlar anchor 1315/0. Landed as engine 07c2663
(the padding), browser be29676 (section 246 plus the engine pointer)
and browser 570773f (the instrumentation below); refresh-shortcuts
verified snapshot 20261208-065615-5fd12d38, dirty=false. The Tom's
capture after the fix: exit 0 in ~10s with screenshot, report and
diagnostics written (state as item 7 describes).

### Instrumentation (landed with this diagnosis)

Two diagnostic-surfaced additions, no behaviour change: (1) the two
"script run after publication failed" catch sites in BrowserPageView
now log the full exception to the debug log -- without this, the crash
was a bare message with no stack; (2) the four script-facing selector
parse sites in DomBindings (querySelector, querySelectorAll, matches,
closest) log the rejected selector text before the FormatException
continues to the script -- the stylesheet path always logged its
skipped selectors; the script path was silent, which is why the
sentinel's three selector exceptions were never named until now.

### Not attempted here (recorded, in order)

1. Module deferral re-scheduling (item 4) -- the sentinel's two module
   failures' mechanism; its own tranche with the reduction above.
2. Top-level selector lists in the script-facing parse (item 5).
3. Post-script stylesheet recollection refetch (item 6) -- reuse the
   first pass's sheet text.
4. The consent-wall state (item 7): why the CMP bundle base resolves
   to "undefined" under NCT -- opening question for the next Tom's
   investigation.
5. Auto-track free-space stretch in grid track sizing (endpoint
   remainder).

### Disposition of the recorded remainders (2026-12-08)

The remainders tranche (ledger sections 247-249) closed items 2, 3
and 5 of the "Not attempted here" list: item 2 (top-level selector
lists) at section 247 (engine 70eff03, browser c34a815), item 3
(post-script stylesheet refetch) at section 248 (browser ec526ff),
item 5 (auto-track free-space stretch) at section 249 (engine
291bdec, browser 2879f99). Gates at the tranche boundary: Checks
3342 / 0, ParityChecks exit 0, kevlar 1315 / 0; the Tom's capture
re-run on the boundary snapshot shows the stylesheet fetches at
1x, no list-selector rejections, and exactly the two module
failures remaining. Item 1 (module deferral) stands as the next
tranche; item 4 (the consent-wall /undefined/ base) stands as
recorded.

One correction to this investigation's item 5 record: the
champagne selector is NOT rejected by Chrome. Chrome 158
(measured 2026-12-08) auto-closes the unterminated attribute
string and bracket at end of input; the ']' lands inside the
string value, so the selector matches nothing and querySelector
returns null without throwing. NCT's parser throws
"Unterminated attribute value", which on the re-run capture also
surfaces as one dynamic script's thrown exception. The
divergence is NCT's; it was deliberately left unfixed by section
247 (end-of-input recovery in the shared Parse would change
stylesheet parsing, where an unterminated string must drop the
rule) and stands as its own remainder, owned by the script-facing
parse.


### Item 1 closed (2026-12-08)

The module-deferral tranche (ledger section 250) closed item 1 of
the "Not attempted here" list: parser-inserted module evaluation
is re-scheduled to HTML semantics (browser ccd32f1, no engine
change; gates Checks 3348 / 0, ParityChecks exit 0, kevlar
1315 / 0). The reduction above is the fixture (Checks 250a): the
pre-fix run reproduced it exactly (the module read its global
undefined at readyState "loading"); post-fix the module reads it
defined at "interactive", the deferred set (modules and classic
defer scripts in one document-ordered queue) evaluates after the
in-order classic pass and before DOMContentLoaded, and graph
order within a module (dependencies before importers) is
unchanged. The Tom's capture re-run on the tranche's boundary
snapshot shows empty script diagnostics: LocaleSelector and
RegionRedirectBanner evaluate, no module in the run fails. Item
4 (the consent-wall /undefined/ base) stands as recorded -- the
re-run's log shows the CMP bundles still fetched from literal
/undefined/ URLs and answering 404, so the question is now
directly observable but still unproven.


## (l) User leads batch 2 -- visible-needs pass over the published screenshot pairs (2026-12-08)

Method: the user's own pass over the live front-info screenshot
pairs, taken as leads in the standing sense -- each reduced to a
minimal fixture that reproduces or refutes, confirmed or refuted
by measurement (the controlled layout-compare instrument plus
pixel/paint evidence), never fixed on impression, no site-specific
code. INVESTIGATION ONLY: no fixes in this pass. Instrument build:
Debug snapshot 20261208-163132-32cd85e8 (browser d73f17d / engine
8a182d0), Chrome for Testing 158.0.8127.88, 1280x800. Fixtures
were served over HTTP from C:\dev\leads2\fx (the app's --file
mode gives fixtures no base URI, so network subresources are
refused there); fixture outputs are in C:\dev\leads2\out. The
batch-2 append (NASA, Apple, Tom's Hardware, DuckDuckGo) is
investigated in the same pass and recorded here alongside batch 1.

### K1-K3 (kernel.org bold) -- cluster PARTIALLY PROVEN; the suspected weight-resolution failure REFUTED

Fixtures: fx-bold, fx-bold2, fx-bold3 (the last loads kernel.org's
real stylesheet and fonts; identical strings across weight arms).

- The webfonts apply. On every fixture row NCT's text advances
  match Chrome's within 1px (oxygen and oswald, plain and bold),
  so neither family selection nor registration fails for kernel.
- Weight applies. With the same string in oxygen, NCT's ink
  density rises from 0.194 (plain) to 0.330 (strong / b /
  font-weight:700 / keyword bold), the same structural step as
  Chrome's 0.265 to 0.378. An h1 in oswald (UA weight 700) is
  likewise heavier than the 400 arm in both engines. Weight
  resolution and synthesis for a 400-only webfont are NOT the
  defect.
- K3 is a distinct, confirmed defect: <th> is not bold in NCT.
  Width proof from fx-bold2 (cell text "Protocol"): NCT th =
  75.4px, identical to the plain <td> at 75.4px; Chrome th =
  83.1px against its td at 75.4px. The UA default font-weight
  for th is missing; strong/b/h1 UA weights are present.
- K1/K2's residual is a rasterization delta: at identical
  advances, NCT's ink density is 0.05-0.08 lower than Chrome's
  on EVERY row including plain text (plain oxygen 0.194 vs
  0.265; bold oxygen 0.330 vs 0.378), and glyph ink height runs
  about 2px shorter at 20px. Bold is present in NCT but reads
  as regular at small sizes -- which is what the pair shows for
  the version column (K2) and the header (K1).

Queue homes: K3 -- NEW item, UA default style gaps (th
font-weight proven), proposed Group 7. Rasterization lightness --
NEW investigation item, text rasterization weight vs Chrome at
identical advances, proposed Group 7 (paint/value remainders).

### K4 + SD1 (border-radius) -- cluster PROVEN, one paint mechanism

Fixture fx-radius, seven arms (shorthand px, em 0.5em, 50%,
two-value 12px 24px, per-corner longhands, with border, with
inset box-shadow -- arm e is the kernel #latest shape). Boxes are
identical in both engines. Corner paint: measured as the white
fraction of the 20x20 corner square, NCT scores 0.00 on every
rounded corner of every arm; Chrome matches the design value on
every arm (about 0.06 for 12px, 0.64 for 50%, and for the
longhand arm the square-by-design top corners read 0.00 in
Chrome too while its rounded bottom corners read 0.06 against
NCT's 0.00). Border-radius has no effect on painted corners in
NCT in any tested form -- a paint-stage defect, layout correct.
This covers K4 (kernel #latest, #banner, #content) and SD1
(Slashdot search input 5px + border, nav-secondary 4px) with one
mechanism.

Queue home: Group 7 -- already names border-radius on per-side
borders; this finding widens it: radius is ignored in paint
generally.

### A1 (arXiv nav stacking) -- CONFIRMED; mechanism is classList.toggle's force argument

Fixture fx-arxiv (real header markup, real design-system CSS,
real header.js) reproduces the live geometry exactly: NCT nav at
(0,51,1280x134) with links stacked in 44px rows and the toggle
button present (onlyInNct); Chrome nav inline in the bar at
(1042,11,214x29), header 52px in both.

header.js folds the nav from matchMedia("(max-width: 599px)"):
fold() calls classList.toggle("is-nav-collapsed", phone.matches)
and setNav(false) calls classList.toggle("is-open", false).
Fixture fx-classlist proves the host defect: toggle(token, false)
on an element WITHOUT the class ADDS it in NCT (width arm 333 vs
Chrome's 111); the other four arms (force=true absent, force=false
present, bare toggle present/absent) all match Chrome. So with
matches correctly false, NCT's fold ADDS is-nav-collapsed and
setNav(false) ADDS is-open -- exactly the class state in NCT's
live dump. matchMedia itself is exonerated (fx-media below).

Two co-findings from fx-media2 / fx-media3: (1) page scripts,
inline and deferred alike, execute while window.innerWidth is
1024 -- the pre-script checkpoint viewport -- not the final 1280
(innerWidth/4 encoded as 256 vs Chrome's 320; at script time
(max-width: 1100px) matches and (min-width: 1200px) does not, in
NCT only); at a stable final viewport both matchMedia and CSS
@media evaluate correctly (fx-media: all arms match Chrome).
(2) No MediaQueryList change event was observed after the app
resized 1024 to 1280 (the change-listener arm never fired), so a
page that folds once at script time stays folded. Separately,
@container rules are skipped entirely in NCT (three logged for
the arXiv header: 26rem / 30rem / 40rem) -- a recorded co-gap on
the same header, not needed to explain the end state.

Queue homes: Group 5 script-host -- classList.toggle force
semantics (the A1 mechanism); MediaQueryList change dispatch and
script-time viewport (1024 checkpoint) as named companions.
@container non-evaluation stands as already recorded.

### AP1 (apple.com nav stacking) -- CONFIRMED; the A1 cluster is REFUTED

Fixture fx-apple (real globalnav markup + real globalheader.css,
NO Apple scripts) reproduces the stacking: the menu items are
949px wide, stacked at 44px steps in NCT, against Chrome's
single row at y=0; the nav bar itself is 44px in both. Because
the fixture carries no scripts, AP1's mechanism is on the CSS
side, not the classList defect -- the A1+AP1 shared-mechanism
candidate is REFUTED. What is established: the menu's desktop
presentation is media-gated in the real sheet (@media
(min-width: 834px) carries display:inherit for the flyout and
menu-list; a flex-direction:column rule is the small-screen
form), while the simple forms of both gates are sound in NCT --
fx-media's @media arms (including (min-width: 834px) and
(max-width: 833px)) all match Chrome, and fx-inherit's
display:inherit chains (plain, media-gated, inline-style) all
resolve to flex correctly. The exact cascade step that fails
inside the real 170KB sheet is NOT yet isolated; that isolation
is the item. On the live page there is a second, independent
script-host gap: Apple's scripts throw on navigator.platform
('A.platform.indexOf' / 'e.platform.indexOf' on an undefined) --
fx-python arm r4 proves navigator.platform is missing/empty in
NCT (see P1).

Queue homes: AP1 -- NEW investigation item (Apple globalnav
cascade isolation), proposed Group 3 (Group B continuation).
navigator.platform -- Group 5 script-host (host surface
completeness), shared with P1's family.

### D1 (DuckDuckGo) -- CONFIRMED; the most severe single-site lead; TWO stages

The served page is the SSR "home-minimal" shell (257,451 bytes;
the search form is server-rendered, the H1 and cards are
client-rendered). NCT's final DOM has 120 elements against
Chrome's 1313: the client-side upgrade to the desktop homepage
never happens in NCT. That is the SCRIPT stage, and it is where
most of the page is lost. NCT's log records 29 scripts running
and only the Turbopack runtime chunk as evaluated, with no script
exception -- the gate that blocks the upgrade is not yet isolated
(candidate family: the app's environment checks; note the
script-time viewport finding under A1).

The LAYOUT stage loses what the script stage left: even the SSR
hero is displaced. NCT: heroContent at (0,-326,1280x1070) --
height 1070.5, both hero variants' markup displayed -- inside a
column-flex MAIN of exactly 800px (min-height:100vh treated as
definite); Chrome's (desktop) heroContent sits at (0,86,1280x616).
The arithmetic is exact: hero 1070.5 + pull-tab 56 = 1126.5
against the 800 container is 326.5 of overflow, and the stack
from the hero down is end-anchored (hero bottom and pull-tab
flush with the container bottom at 744..800) while the header
alone sits at 0. Reduced fixtures do NOT reproduce the placement:
fx-flexcol (plain column overflow) and fx-flexcol2 (four variants
-- definite height, min-height, flex-grow middle child, two-child)
all match Chrome exactly, so the placement defect needs the live
construction and is recorded as its own item. Also on the page:
"display:contents approximated as inline; child promotion is not
implemented" x4, and the capture run's Chrome layout dump for
this site was invalid (about:blank, 1 element) -- a capture-side
quirk, not page evidence; a fresh live run supplied both sides.

Queue homes: script stage -- Group 5 (named: DuckDuckGo client
upgrade never runs; Turbopack app gate). Layout stage -- NEW item
(column-flex end-anchoring under overflow, live construction),
proposed Group 3.

### G1 (Gutenberg search input) -- CONFIRMED

Fixture fx-gutenberg (real search form + real gutenberg-globals
CSS): the form/input/button boxes are NCT (390,18,500x24) /
(390,18,424x24) against Chrome's (390,11,500x38) /
(390,11,424x38) -- the control's height ignores the author
vertical padding (9px) and border (2px) the stylesheet sets, so
the field is squashed and, on the live pair, the "Quick search"
placeholder paints clipped at the field's top edge. The capsule
outline additionally depends on radius paint (the K4 mechanism).

Queue home: Group 9.1 (text inputs, control-family pilots),
with the radius cross-reference to Group 7.

### G2 (Gutenberg New Releases rail) -- CONFIRMED on the live pair; fixture partial

On the live pair the book covers paint past the card's right
edge onto the page, and the :hover-gated "Read free" overlays
paint on every book without hover. The reduced fixture
(fx-gutenberg rail) matches boxes and shows no paint beyond the
rail's own box, but NCT's in-band ink is 0.079 against Chrome's
0.041 -- consistent with the unhidden overlay paint. Mechanism
as far as proven: paint-stage clipping of overflow-x:auto
content is not enforced, with hover-gated overlay visibility
attached; the exact clip step is not yet isolated.

Queue home: Group 7 (overflow clipping already named there).

### S1 (SQLite sponsors) -- CONFIRMED; mechanism is image-collection timing

The sponsors row is built by an inline script assigning
innerHTML into #sponsors (span.onesponsor > a > img). Fixture
fx-innerhtml (the page's exact script) reproduces the shape:
all inserted elements get correct boxes in NCT (10/10 compared,
none missing), but NCT's ink is 0.0011 against Chrome's 0.0064 --
the logos do not paint. NCT's log for the fixture states the
cause: at the images stage it "collected 0 image(s)", because
image collection runs once BEFORE script execution, when the
DOM has no sponsor images yet. Images inserted by script are
never collected or fetched, so they lay out and never paint.
The live sqlite log shows the same pipeline (1 then 5 images
collected; the sponsors are not among them).

Queue home: NEW item (fetch/decode for script-inserted images),
proposed Group 11 (page-work model: post-script resource
discovery), cross-reference Group 5.

### SD2 / SD3 (Slashdot header) -- CONFIRMED; wrap + float placement, not missing content

Live boxes: the nav-site UL is NCT (194,12,596x80) against
Chrome (194,12,600x40) -- NCT's inline-block items wrap to two
rows inside a 40px bar, which is why the links do not show.
The UL is a floated shrink-to-fit box; NCT measures it 4px
narrower than Chrome and then wraps items inside its own
measurement, pointing at an inconsistency between the
max-content (shrink-to-fit) pass and the line-breaking pass --
a whitespace/gap accounting difference of about one space width.
SD2: the logo's box is displaced to (13,52) in NCT against
Chrome's (13,12) -- the float drops below the bar once the row
no longer fits; its wordmark is a background-image SVG behind
text-indent:-9999px, and the "/." the user saw sits at the
displaced position. The links and logo are laid out; they are
wrapped/displaced, not absent.

Queue home: NEW item (shrink-to-fit vs line-break whitespace
accounting for floated inline-block rows), proposed Group 3;
SD1's radius is the proven K4 mechanism (Group 7).

### P1 (python.org nav) -- CONFIRMED; mechanism chain complete, host surface

NCT renders python.org's own no-JS fallback (its banner says
interactive scripts did not run; #mainnav is absent from NCT's
dump, present in Chrome's at (56,161,1168x55)). The chain, each
link measured: fixture fx-python's probes show window.
getComputedStyle EXISTS in NCT and returns correct values
(arms r1/r2 true in both engines), but document.defaultView is
NOT === window in NCT (r3 false; Chrome true). python.org's
modernizr build dereferences document.defaultView.
getComputedStyle; NCT's log for the fixture reproduces the live
throw verbatim -- "script 2 threw: TypeError: undefined is not
an object (evaluating 'h.getComputedStyle')" -- Modernizr never
registers (r5 false in NCT, true in Chrome), the main script
hits "ReferenceError: Can't find variable: Modernizr", and the
page stays in fallback. One missing host property explains the
whole lead.

Queue home: Group 5 script-host (document.defaultView), with
navigator.platform (AP1) as the sibling surface gap.

### R1 / R2 (rust-lang.org webfonts) -- CONFIRMED; late registration is never applied

The faces are NOT a selection failure. Fixture fx-fonts (the
real Alfa Slab One woff2 files) runs five arms -- plain
@font-face, +unicode-range, +local() sources, +font-display:
swap, and the full real declaration form: all five render in
Alfa in NCT with ink widths identical to Chrome (125/126px).
The unicode-range and local() hypotheses are REFUTED. The live
mechanism is timing: in the capture log the stylesheet parses
at 64ms and "font collection complete" closes at 1428ms, but
the Alfa and Fira faces only REGISTER afterwards (Alfa latin at
about 1650ms, the Fira subsets later still), and text already
laid out in fallback is never re-set when the faces arrive.
NCT paints the whole page in fallback sans, as the pair shows.

Queue home: Group 7.9 font backlog -- NEW named item (font-load
invalidation: faces registering after the initial collection
must re-layout/re-paint affected text), cross-reference the
section 197 fonts.load item homed at 4.9.

### N1 (NASA hero text) -- CONFIRMED; paint-stage foreground loss; the background-image kinship REFUTED

Live pair: the nebula background image paints fully in NCT;
the entire foreground subtree (headline "New Views of the
Cosmos", paragraph, red button, bottom nav columns) does not
paint, while its boxes are correct -- H2 at (24,262,608x151) in
NCT against (24,211,608x151) in Chrome, the y delta being the
taller NCT header. Bright-text fraction in the headline band:
Chrome 0.208, NCT 0.0008. This is NOT the Group A-era
background-image paint gap recurring: there the image was lost;
here the image paints and the foreground is lost -- the kinship
is refuted, the mechanism is a sibling at most. Reduced fixtures
do NOT reproduce: fx-nasa's three arms (background-image wrapper
with plain, position:relative, and z-index:400 foregrounds) paint
identically in both engines (ink fractions equal to 2 decimal
places). Named candidate contributor, unproven: the hero is a
jQuery-driven slick carousel and jQuery fails on this page in
NCT (scripts 30/31 "Can't find variable: jQuery"; scripts 11/18
also throw). The isolation is open.

Queue homes: NEW item Group 7 (foreground-subtree paint loss
over a background-image wrapper, NASA construction; isolation
open); the jQuery load failure cross-references Group 5.

### T1 (tomshardware.com top bar) -- CONFIRMED, and worse than the pair suggested; records kept distinct

A fresh live instrument run (2026-12-08) shows NCT's final
document for tomshardware.com has ONE element (an IFRAME at
1280x800) against Chrome's 1425, and NCT's screenshot is blank
(ink fraction 0.0). The capture run instead rendered the page
without its top bar (red promo bar at top, hero stories
overlapping) -- so the missing top bar is one symptom of a
document-level instability: the page's document collapses to a
single iframe element in NCT, at the page-construction stage
(script-driven document/frame handling), varying by run. This
record is kept DISTINCT from investigation (k)'s items: the
section 246 grid family and the CMP /undefined/ base are
downstream records, and no evidence joins them to the collapse,
which is upstream of both.

Queue home: Group 4 -- NEW named item (tomshardware.com
document collapse to a single iframe element;
investigation-first).

### W1 (WHATWG) -- annotation only, against queue Group 6

The user's framing, recorded against the Group 6 decision
checkpoint (WHATWG is a decision checkpoint, not a queue
position): "a very long document doesn't load, indicating it
might need to be handled specially in a heuristic -- an
independent investigation topic." No investigation was run
under this lead; the objective question (bounded capture vs
faster full-document layout vs incremental presentation) stands
as Group 6 records it.

### Cluster verdicts

- Bold-weight K1-K3: PARTIALLY PROVEN. One shared contributor
  (globally lighter text rasterization) plus one distinct
  defect (th UA weight). The suspected weight-resolution /
  synthesis failure is REFUTED.
- Border-radius K4+SD1: PROVEN -- one paint mechanism (radius
  ignored in paint, all forms).
- Webfonts R1+R2: PROVEN one family -- late @font-face
  registration never applied; selection itself sound.
- Nav-stacking A1+AP1: REFUTED as shared. A1 is a script-host
  classList.toggle(force) defect; AP1 is CSS-cascade-side in
  the real sheet (its fixture has no scripts), isolation open.
- Missing-content family (S1, SD2, SD3, P1, N1, T1): REFUTED
  as one mechanism. Six leads, five distinct stages: image
  collection timing (S1), float/wrap layout (SD3 with SD2),
  script-host surface (P1), paint/stacking (N1), document
  construction (T1). The shared symptom shape is the only
  thing they have in common.

### Instrument note

The layout-compare stage threw "Invalid or duplicate line
item: id=boxN..." on three runs in this tranche (fx-slashdot,
fx-ddg, and a live rust-lang.org run) -- the same exception
family as the recorded queue item on intermittent compare
failures on Wikipedia; three occurrences are added to its
evidence. Separately, one gated-stylesheet stall regime seen in
earlier tranches did not recur here.


## (m) Re-census on the section 278 build + the collapse-through fix (2026-12-09)

The step-4 re-census of the Groups lane: the controlled
layout-compare instrument (1280x800, the pinned Chrome 158 UA,
--settle stable, fixture tolerance 1px, page band 8px) over the
28-site front-info corpus on browser 63f9714 / engine 7e84fa2
(the section 278 build), three runs per site, the median run by
median edge error recorded. The last census-share ordering was
investigation (j), taken before sections 270-278 closed most of
what it ranked; this entry rebuilds the ordering, classifies the
causes, and spends the tranche's fix budget on the largest
stable layout-attributable step it proves (LED-129, fixed at
section 279).

### Corpus totals

27 of 28 sites measured (WHATWG produced no measurement in any
run). 11,414 paired boxes; 2,387 within 1px; 3,585 within the
8px band (31.4%); 7,829 out of band; 2,941 only in Chrome; 468
only in NCT. Runs were strikingly stable -- most sites identical
to the box across all three runs; the wobbles are recorded per
site below (slashdot only-in-Chrome 74/76 across runs, usa.gov
paired 285/298/285, arxiv band 95.7-97.4%, sqlite 92.9-98.2%).

### Per-site table (median run)

| site | paired | within 1px | within 8px band | median edge | only in Chrome / only in NCT | verdict |
|---|---|---|---|---|---|---|
| gutenberg-org | 334 | 304 | 100.0% | 0.29 | 0 / 0 | mismatch |
| news-ycombinator-com | 741 | 545 | 100.0% | 0.40 | 0 / 0 | invalid (instrument note below) |
| kernel-org | 265 | 225 | 99.6% | 0.44 | 0 / 0 | mismatch |
| archives-gov | 247 | 232 | 98.0% | 0.40 | 2 / 2 | mismatch |
| arxiv-org | 351 | 282 | 97.4% | 0.42 | 1 / 1 | mismatch |
| sqlite-org | 112 | 96 | 92.9% | 0.39 | 0 / 0 | mismatch |
| openstreetmap-org | 36 | 11 | 97.2% | 3.00 | 80 / 0 | mismatch |
| weather-gov | 204 | 3 | 44.6% | 9.86 | 42 / 42 | mismatch |
| duckduckgo-com | 127 | 43 | 42.5% | 21.00 | 779 / 13 | mismatch |
| slashdot-org | 757 | 135 | 34.1% | 8.65 | 74 / 31 | mismatch |
| apple-com | 1318 | 67 | 33.7% | 15.75 | 46 / 8 | mismatch |
| commons-wikimedia-org | 1322 | 234 | 28.9% | 261.27 | 95 / 2 | mismatch |
| debian-org | 196 | 18 | 13.8% | 301.64 | 2 / 0 | mismatch |
| loc-gov | 253 | 18 | 10.3% | 95.81 | 114 / 68 | mismatch |
| github-com | 1511 | 91 | 8.7% | 493.47 | 133 / 205 | incomplete (settle timeout; full geometry) |
| developer-mozilla-org | 233 | 13 | 7.3% | 275.25 | 37 / 1 | mismatch |
| en-cppreference-com | 709 | 39 | 5.8% | 26.44 | 0 / 0 | mismatch |
| mozilla-org | 388 | 8 | 4.9% | 338.35 | 2 / 14 | mismatch |
| usa-gov | 298 | 13 | 4.4% | 849.00 | 1 / 17 | mismatch |
| gov-uk | 439 | 8 | 2.1% | 41.35 | 1 / 0 | mismatch |
| rust-lang-org | 176 | 2 | 1.7% | 13.70 | 0 / 0 | mismatch |
| nasa-gov | 723 | 0 | 1.0% | 42.09 | 10 / 0 | mismatch |
| archive-org | 1 | 0 | 0.0% | 3196.71 | 1 / 4 | mismatch |
| en-wikipedia-org | 0 | 0 | 0.0% | 0.00 | 0 / 0 | incomplete (IntrinsicWidths throw) |
| nps-gov | 236 | 0 | 0.0% | 1127.33 | 45 / 47 | mismatch |
| python-org | 437 | 0 | 0.0% | 629.14 | 32 / 12 | mismatch |
| tomshardware-com | 0 | 0 | 0.0% | 0.00 | 1444 / 1 | incomparable (T1) |
| html-spec-whatwg-org | - | - | - | - | - | no measurement (watchdog, all runs) |

Instrument note (HN): the verdict reads INVALID on an
instrument quirk, not a geometry failure -- Chrome in quirks
mode reports documentElement.clientHeight = 1217 (the content
height) against NCT's 800, tripping the effective-viewport
gate; widths match (1280) and the paired geometry (741 paired,
545 within 1px, 741 within band) is sound. Recorded as (j)
recorded its instrument notes.

### Failure states

- WHATWG: watchdog-killed at 240s in all three runs, peak
  working set 5,732 / 6,791 / 8,372 MB (growing across runs;
  (j) saw 9,366 MB at 240.8s). The standing long-document
  behaviour; Group 6 / LED-89, the objective still the user's.
- en.wikipedia.org: the compare fails identically in all runs
  (Main Page) and on the France article (two dedicated runs,
  20.1s each): "the comparison could not run:
  ArgumentException: Intrinsic widths must be finite and
  0 <= min-content <= max-content." The throw site is the
  IntrinsicWidths constructor (engine IntrinsicSizing.cs:11):
  some element's intrinsic computation returns min-content >
  max-content (or a non-finite value) on Wikipedia pages.
  Pre-existing (first observed at section 277 on the France
  article, reproduced there on the section 276 build). New
  register row LED-137; the element is not isolated -- that is
  the classification the evidence reaches.
- tomshardware.com: INCOMPARABLE in all runs (0 paired; NCT 1
  element against Chrome ~1444) -- the T1 document-collapse
  state (Group 5 / investigation (l)), not a layout cause.
- archive.org: 1 paired box -- NCT's DOM never builds (script
  state, Group 5).

### Cause ranking (step sources, not displaced boxes)

The dominant signature corpus-wide is dy: whole subtrees
displaced by a few step sources per page. Displaced-box counts
overstate causes, so the ranking counts STEP SOURCES -- the
boxes where a delta originates, with everything below them
inheriting it.

1. Script-state DOM divergence (Group 5, not layout): the
   only-in masses at DDG (779 only-in-Chrome), github (133 /
   205), openstreetmap (80), loc.gov (114 / 68) and the
   archive.org / Tom's states. The single largest share of the
   corpus's remaining delta, and not this lane's mechanism.
2. Per-page head/header steps (layout): cppreference -14.8
   (LED-129 -- FIXED at section 279, see below); nps +120.3
   (USWDS banner/header class); nasa +14.5/+17.5 compound with
   WordPress column arms (dw 765); gov.uk header dh +15
   (header 77 NCT against 62 Chrome; distinct from LED-128's
   cookie buttons, the external editor's candidate); rust nav
   component dh +28.6 (the section 276-recorded remainder,
   displacing 173 of 176 boxes at dy +13.7).
3. Named single-mechanism remainders: debian's flex
   distribution (median edge 301.64, IDENTICAL to (j) -- the
   R6 case, unmoved by everything since); apple's section 277
   flex-distribution residual plus flyout submenu state
   (clusters of 65-77 boxes); commons' compound (content
   dh -281, header-table dy -42 -- the section 276 intrinsic
   residue -- langbar displacement); nps #main dh +1127
   (CommonSpot gridRow/gridCol columns not engaging -- the
   (j) R1 remainder (c) class); python's +48.4 head step is
   the #nojs banner class (script-state; classified, not
   chased) with #content dh +582 below it (the Masonry family).
4. cppreference's in-table accumulation (-12.2 inside
   #bodyContent, in table rows: first table dh -12.0, another
   row dh -10.2): survives the section 279 fix (the fixed
   build's #content still reads dh -12.2 with #bodyContent's
   dy at +0.2). Re-homed to LED-126's index as a named
   remainder; mechanism unisolated (the per-paragraph losses
   section 271 recorded do not reproduce as paragraphs -- the
   accumulation sits in table rows).

### The fix (LED-129, section 279)

The cppreference head-zone step reproduced exactly on the
census build: #bodyContent dy -14.8 (Chrome top 89.23, NCT
74.2); #content's top at 66.2 in both; the head-zone gap 23.0
in Chrome against 8.0 in NCT. Isolation ran against live
Chrome 158 (CDP probes) and a captured fixture (the live DOM
with all six stylesheets' text, 127,960 bytes, which
reproduces the gap standalone): every preceding element is
display:none in both engines or floats clear of the zone;
removing each in Chrome changes nothing; emptying
#bodyContent kills the gap. The producer is #contentSub: an
empty div (height 0) whose margin-bottom is 15.0528px (the
skin's margin: 0 0 1.4em 1em at its 10.752px font-size). Per
CSS 2.1 8.3.1 its own margins adjoin, so the bottom margin
collapses through #bodyContent and positions it; NCT's margin
chain stopped at the first child's near margin and the far
margin applied nowhere. The reduced fixture (eight arms:
bottom-margin-only, top+bottom, nested empties, non-empty
control, bordered-parent control, parent-margin competition,
empty LAST child, consecutive empties) confirmed the shape in
both engines before the fix and matches Chrome to the pixel
after it. Live proof on the fixed build: #bodyContent dy
-14.8 -> +0.2; cppreference within-8px 5.8% -> 19.2% and
median edge 26.44 -> 11.59 (single run).

### What the corpus's remaining delta is now made of

After section 279: seven sites stand at 92.9% band or better
(gutenberg at 100%). The rest is, in share order: script-state
DOM divergence (Group 5's programme, the largest single
share); a long tail of per-page step sources (header steps,
flex distribution, grid engagement, the cppreference table
accumulation) with no further corpus-wide mechanism among
them -- each is one site's or one component family's cause;
the page-failure states (WHATWG's long-document cost, the
Wikipedia IntrinsicWidths family, T1, archive.org's DOM).
The census's honest headline: the corpus no longer has a
ranked list of shared layout mechanisms waiting behind
LED-129; it has Group 5's script programme and a tail.

## (n) Scanline instrument -- prototype validation and adoption (2026-12-09)

Built under the user's go-ahead on fixed terms (read-only
analysis over existing run data; no worktrees, builds, gates
or repo writes in the prototype phase): a scanline evaluation
over the paired layout dumps from the (m) re-census. Boxes
are clustered adaptively by Chrome position (a new cluster
when the successive gap exceeds the 8px stage band); a
cluster's median delta is its step estimate, admitted as a
step only under a coherence test (|median| >= 4.0 and >= 60%
of boxes within 2.0px); per-box residuals after step removal
are the local error; intended-line grouping separates
same-line offsets (the baseline/leading class) from
whole-line displacement.

Validation first, against three known answers, on the (m)
dumps (provenance established three ways: the section 278
build, pre-section-279): the cppreference / LED-129 step
read -14.26 at #bodyContent (the element itself -14.81), as
a step; the kernel.org banner link (-9.20 against its h1's
+0.00) was classified line-internal, not a step; the nps.gov
USWDS header step was found cold at +120.17 (hand-measured
+120.3). Three of three, identical in all three runs of each
page, no parameter changes. Corpus output over the same
dumps: raw delta mass 3,468,723 -> residual 795,516 after
step removal -- 77.1% of the corpus's paired-box delta mass
is step structure, and boxes beyond the 8px band fall 7,829
-> 3,293. Caveats recorded with the result: the instrument
decomposes paired-box geometry and does not certify cause --
the thousand-pixel "steps" on loc.gov, github, python and
usa.gov coincide with script-state DOM divergence and are
pairing artefacts in substance; on near-clean pages the
decomposition is noise (arxiv's residual exceeds its raw
mass); DuckDuckGo's mass is 2.6% steps, not step structure
at all.

ADOPTED (user decision 1a, 2026-12-09): the scanline
instrument is a standing census instrument, landed in the
repo at tools/scanline/ (the instrument, its validation
record and a corpus summary), on five terms: (1) it runs at
the next census against that census's fresh dumps
(post-section-284 build); (2) steps whose paired boxes'
content differs across engines are labelled pairing
artefacts in the output, not presented as layout steps --
DDG's 2.6% is the calibration case; (3) step share is
reported only where a page's mass is large and structured
(a stated threshold, in the spirit of the coherence test) --
near-clean pages report no step decomposition; (4) the
census output gains the per-page step table (location, size,
box count) plus residual mass after step removal, alongside
the existing band-share figures; (5) the resulting
first-step table orders the document-page layout
investigations that follow the current integration queue's
drain -- loc.gov, commons, nps, the cppreference in-table
deepening under LED-126, slashdot, gov.uk and rust's +16.7
step are the known heads of that list, re-measured on the
fresh dumps before any ordering is treated as final.

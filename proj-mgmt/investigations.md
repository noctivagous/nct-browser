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
  - K4 Quirks-mode table behaviour: Hacker News only (of the
    five), but 703 of HN's 706 boxes trace here (lead 1):
    alignment inherited into the table (table placement +
    cell text) and empty spacer rows given no height. Pattern
    PROVEN (exact centring arithmetic, the missing-row
    inventory, and the -5-per-story drift all agree); the
    quirks inheritance cut-off is the standard mechanism and is
    the fixture question.
  - K5 Stylesheet loading -- `@import` dropped: kernel.org.
    NCT's own stderr diagnostic: `Style: at-rule without a
    block skipped: @import "normalize.css"`. Proven
    consequences: the body margin survives in NCT (client rect
    (8, 8, 1264 wide) vs Chrome (0, 0, 1280)), the banner is
    33 px taller (h1 metrics from the missing sheet), and all
    265 paired boxes are beyond tolerance. PROVEN.
  - K6 SVG image paint: sqlite logo (lead 3). Correct box,
    black paint. Paint-side, recorded for the generalisation
    gate; separable from K1's sizing signatures (same
    subsystem).
  - K7 Menubar text/padding metrics: sqlite. Menubar items
    uniformly ~24 px narrower and ~12 px shorter with
    cumulative dx drift along the row (to -154); branch
    (padding not applied vs font metrics vs the menubar CSS
    block not applied) INFERRED.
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

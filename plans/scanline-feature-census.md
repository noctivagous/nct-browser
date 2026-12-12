# Scanline feature census -- 28 corpus sites on the current build

Committed on branch candidate/scanline-census. Primary deliverable of
the scanline item's step 2 (the run doubles as a feature census).

## Provenance

- Build: browser HEAD 879a6c9 (step-0 scanline commit), engine
  submodule 0c24ae9, Debug, built detached 2026-12-12
  (scan-build.log: APP_BUILD_EXIT=0, tree clean). Natives at build:
  JavaScriptCore.dll SHA-256 EB2ABB0F...1767DB52 (certified),
  recorded in scan-build.log.
- Dumps: run-dir dumps/ (<slug>-r{1,2,3}.json, 84 files; 81 with
  JSON, 3 html-spec watchdog kills with none), same headless
  --layout-compare loop, settle stable 60 s, width 1280, UA pinned.
  Median run per site by median edge error (cen1-analyze selection).
- Analysis: tools/scanline (term-2 label + term-3 floor) over the
  fresh dumps: run-dir scanline-out/corpus-table.txt and
  corpus-steps.json. Band shares: run-dir dumps/band-table.txt
  (median-run aggregate 34.2% in-band at 8 px).
- Method: per site, the features the page exercises (programme
  records in front-info/site-notes.json plus what the fresh dump
  shows: verdict, settle, onlyIn counts, divergent clusters, step
  locations), each called built / partial / absent with the
  evidence for the call: a Checks section, a code path, or a
  measured absence in this run's dumps. Steps do not certify
  cause; a step is a place to investigate.

Disposition counts across the per-site rows below: built 37,
partial 55, absent 7. (A feature counts once per site that
exercises it; cross-site roll-up follows the per-site sections.)

## Cross-site roll-up (feature -> exercising sites -> reading)

- Block/inline flow, floats: built. exercised by all document and
  rich sites. evidence: conformance-inline-block 10/10 pass
  (tools/compare/README), gutenberg/clamp fixes as general rules.
- Table auto layout incl. proportionate excess distribution:
  built. exercised by kernel-org, en-cppreference-com, archives-gov.
  evidence: kernel-org releases table at band on this run
  (paired 265, 0 out-of-band); site-notes kernel-org.
- Table fixed layout, edge border-spacing, percentage columns:
  partial. exercised by en-cppreference-com, commons-wikimedia-org,
  debian-org, archives-gov. evidence: compare-README residuals
  (t2/t3 fixed, t5 percent, t6 edge spacing) still open; fresh
  commons header-table steps (-21.30/-21.60, mf-content-links).
- Table structure boxes (tr/tbody/col emission): absent.
  exercised by kernel-org, en-cppreference-com, slashdot-org,
  arxiv-org. evidence: GEOMETRY-CONTRACT class 1 (named slice,
  compare keeps reporting them chrome-only on purpose).
- Flexbox: partial. exercised by debian-org, gutenberg-org,
  openstreetmap-org. evidence: compare-README residuals (baseline
  f8, button metrics); fresh debian two-column steps
  (H +695.10 16 boxes, article strip wide); site-notes debian-org.
- Grid: partial. exercised by loc-gov, nps-gov, nasa-gov,
  developer-mozilla-org, usa-gov. evidence: Checks 246 (areas wider
  than columns); fresh steps (loc card-grid section-4 V -132.69,
  nps card V +281..+851 series, nasa block columns V +72..+73
  over 90-117 boxes, MDN sidebar H -249.00 98 boxes, usa icon-row
  H -849.00/-566.00/-283.00); per-construction fixture questions
  in site-notes for all five.
- Positioning (absolute/relative/fixed, visually-hidden pattern):
  partial. exercised by gov-uk, python-org, usa-gov, nps-gov.
  evidence: fresh gov-uk V +14.55 (content header) with skip-link
  laid in-flow; site-notes gov-uk (skip link 1280x40 vs 1x1),
  python-org (hidden #nojs banner steps page +48), usa-gov
  (banner collapsed content in flow, +96 page step).
- CSS transforms, paint and hit-test: built.
  exercised by loc-gov (rotating banner), apple-com (panels).
  evidence: src/Nct.Browser.Rendering/CssTransform.cs, overflow
  accounting since Report 7.
- CSS transforms, script measurement (getBoundingClientRect):
  absent. exercised by the same transform users. evidence: named
  lead (a): DomBindings.cs ClientRectOf reads the untransformed
  GetBorderBoxRect; the composed map is stored but not applied.
  Fix territory in this item (step 3).
- Text measurement and line breaking: partial. exercised by
  en-cppreference-com, weather-gov, rust-lang-org, en-wikipedia-org.
  evidence: Checks 284 (cache); compare-README intrinsic-sizing
  residual; fresh steps (cppreference in-table V -13.70..-10.05
  over 226+ boxes, weather footer/legal wraps V +19.14/-13.11,
  rust H +14.00/-13.24 nav); family-D fixture questions.
- Intrinsic sizing (min/max-content): partial, with one defect.
  exercised by rust-lang-org, debian-org, weather-gov,
  en-wikipedia-org. evidence: rust shrink-wrap 8% narrow
  (site-notes); fresh rust nav H steps; en-wikipedia-org-r2
  incomplete: ArgumentException "Intrinsic widths must be finite
  and 0 <= min-content <= max-content" (measured absence as a
  crash, step-3 fix).
- SVG paint (shapes, paths, use, gradients): built. exercised by
  sqlite-org, loc-gov, apple-com, github-com. evidence: Checks 27
  service plus painter; sqlite banner gradient paints.
- SVG script surface (getBBox): partial. exercised by sqlite-org,
  developer-mozilla-org, github-com. evidence: Checks 27
  (SvgGeometry.cs; text/unknown leaves read the zero rect);
  MDN only-in-Chrome SVG internals are the instrument bucket.
- SVGElement.createSVGRect: absent. exercised by script-driven SVG
  pages (openstreetmap-org map, github-com). evidence: no
  registration in DomBindings.cs (grep); named lead (b). Fix
  territory in this item (step 3).
- Form-control metrics: partial (present, uncalibrated).
  exercised by gov-uk, nps-gov, python-org, news-ycombinator-com,
  slashdot-org, loc-gov. evidence: compare-README residual plus
  host GetControlMetrics; fresh deltas (gov-uk buttons 57 vs 38,
  nps toggle 60 vs 42, python search 18 vs 37, HN search +9,
  slashdot search input ~17, loc toggle 48 vs 38).
- HTML media (audio/video elements, MediaError/MSE surface):
  partial. exercised by loc-gov (#mep_0 player steps V -72.39,
  H -44.00 caption tracks). evidence: Checks 287 (null backend
  bridge); painted/recorded surface exists, media does not play.
- calc()/clamp()/line-clamp: built. exercised by gutenberg-org.
  evidence: site-notes gutenberg-org (generalisation-gate fixes).
- details/summary: built. exercised by slashdot-org
  (id:details-* boxes pair). evidence: GEOMETRY-CONTRACT class 3;
  fresh slashdot V +4.05 details rows.
- Picture/source selection: partial. exercised by apple-com.
  evidence: site-notes apple-com (hero units 692 vs 580, two
  fixture questions); fresh apple section-3 steps.
- SVG-as-image rasterisation: partial. exercised by sqlite-org.
  evidence: site-notes sqlite-org (rasterise-at-intrinsic then
  stretch vs render-at-box).
- Script modules (deferred, in order, before DOMContentLoaded):
  built. exercised by archive-org, tomshardware-com, github-com,
  commons-wikimedia-org. evidence: site-notes tomshardware-com
  (re-scheduling made: modules evaluate after parsing); fresh
  archive-org dump (1 paired, shell received; app fails later on
  CSSStyleSheet, not on modules).
- Constructable stylesheets (CSSStyleSheet constructor):
  absent. exercised by archive-org. evidence: fresh archive-org
  dump (paired 1, verdict mismatch on the shell) with site-notes
  record: module fails with "Can't find variable: CSSStyleSheet";
  Checks 275 covers adoptedStyleSheets plumbing only, no
  constructor in DomBindings.cs.
- document.write: absent. exercised by slashdot-org.
  evidence: site-notes slashdot-org (capture diagnostics list it
  among the gaps); no implementation in the parser pipeline.
- Script-measured viewport (innerWidth under display scaling):
  partial. exercised by arxiv-org, nasa-gov, developer-mozilla-org.
  evidence: site-notes arxiv-org (1024 vs 1280) and the 1265 px
  basis question; fresh news-ycombinator-com-r2 invalid: chrome
  layout viewport 1280x1217 vs NCT 1280x800 (instrument refuses
  the comparison rather than comparing across widths).
- Workers, fetch, IndexedDB, Cache Storage: built. exercised by
  application-group sites (github-com react-partial, archive-org
  module fetch, tomshardware-com consent-bundle fetch).
  evidence: Checks 289, 296, 300, 301, 302, 303, 304, 305, 306.
- Canvas 2D: built. exercised by none of the 28 as a primary
  feature (openstreetmap-org map tiles are images). evidence:
  Checks 273. No census call needed; listed so the map is
  complete.
- DOM bindings surface (Node/Element/Document families):
  partial. exercised by all script-built pages. evidence:
  capability-map.md (Element implemented / partial exposure;
  Node/HTMLElement/CharacterData/Text/Comment/ShadowRoot/Attr/
  SVGElement partial rows); Checks 163, 165, 167, 168, 169, 170.
- URL, encoding, Fetch/CORS, storage: built. exercised by every
  page load in this census (all 81 JSON dumps fetched, settled,
  and compared through the same pipeline). evidence: Checks 22,
  33, 34, 35, 64, 94, 86, 95, 96, 164, 298, 299.

## Per-site sections

Group letters from front-info/sites.json: D document, R rich,
A application. Share = step share of mass removed (n/a below the
1000.0 mass floor or with zero mass); band = share of paired
boxes within 8 px on the median run.

### D group (served documents)

- en-wikipedia-org (D): NO paired boxes on any of the 3 runs.
  Verdict incomplete: the compare ends as "Intrinsic widths must
  be finite and 0 <= min-content <= max-content"
  (en-wikipedia-org-r2.json verdict reasons; app out line).
  Features: block/inline flow built (page lays out; the throw is
  in intrinsic sizing, not flow); table auto layout partial
  (infobox/sister tables unmeasured against Chrome); table
  structure boxes absent (GEOMETRY-CONTRACT class 1); text and
  line breaking partial (family D, unmeasured here); intrinsic
  sizing partial with a defect (the throw; step-3 fix);
  DOM bindings partial (capability-map). (B1 P4 A1)
- news-ycombinator-com (D): verdict invalid on all 3 runs:
  chrome layout viewport 1280x1217 vs NCT 1280x800, instrument
  refuses (band-table.txt). Paired 738, 0 out-of-band where
  comparable. Features: block/inline tables built (the whole
  page pairs); table auto layout built (#hnmain pairs);
  form-control metrics partial (search form +9 px, the only
  divergent cluster; S9-5 record). (B2 P1)
- kernel-org (D): mismatch, paired 265, 0 out-of-band, share n/a.
  The famous delta is line-internal (link -9.2, line box +0.0;
  step-0 validation case 2). Features: table excess distribution
  built (releases table at band); block/inline built; banner
  displacement mechanism partial (recorded, not reduced;
  site-notes kernel-org). (B2 P1)
- arxiv-org (D): mismatch, paired 352, 0 out-of-band, share n/a.
  Header state diverges by script measurement, not stylesheet.
  Features: block/inline built; script-measured header state
  partial (is-nav-collapsed set from measured state;
  site-notes); script viewport (innerWidth) partial (1024 vs
  1280 record). (B1 P2)
- gutenberg-org (D): mismatch, paired 334, 0 out-of-band, share
  n/a. Features: calc/clamp/line-clamp built; flex distribution
  and automatic minimum built (generalisation-gate fixes);
  residual text partial (47/334 unitemised, site-notes). (B3 P1)
- archives-gov (D): mismatch, paired 247, 5 out-of-band both
  sides. Features: border-box padding floor built; percentage
  table columns built (both fixed as general rules, site-notes);
  2-box residue partial (not itemised). (B2 P1)
- sqlite-org (D): mismatch, paired 112, band 93.8%, share n/a.
  Features: SVG paint built (banner gradient); nested-list
  margins built (UA-sheet rule); SVG-as-image rasterisation
  partial (intrinsic-then-stretch); sponsor-image capture state
  is not a capability call. (B2 P1)
- slashdot-org (D): mismatch, paired 753, share 81.8%, oob
  463 -> 67. Largest real steps: V +23.56 (233 boxes,
  text-187039796) and V +18.38 (28 boxes, footer); the old
  -27.6 firehose step is gone. Features: details/summary built;
  form-control metrics partial (search input ~17 px); in-flow
  block-in-inline splitting absent (CSS 2.1 9.2.1.1, recorded);
  document.write absent (capture diagnostics record).
  (B1 P2 A2)

### R group, first half

- debian-org (R): mismatch, paired 198, share 50.1%, oob
  170 -> 105. Largest real steps are H +913/+906/+905 (1-2
  boxes) with H +695.10 over 16 boxes; H +1509..+1516 are
  thousand-pixel artefacts. Features: block/inline built; flex
  row distribution partial (columns 942/1066 vs 640/640);
  replaced-element aspect rule partial (fixture-adjacent).
  (B1 P2)
- en-cppreference-com (R): mismatch, paired 709, share 57.9%
  (was 80.2% pre-279: the -14.8 LED-129 step is gone, the fix
  holds), oob 573 -> 166. Largest real steps V -13.70..-10.05
  in the main table (226 boxes). Features: LED-129 head step
  built (fixed as a general rule); dense-cell text and line
  construction partial (family-D fixture question); in-table
  deepening partial (same class). (B1 P2)
- html-spec-whatwg-org (R): NO DATA on all 3 runs (watchdog,
  240 s each; app working set ~9.5 GB). Features:
  long-document throughput absent (repeated full-price passes,
  retained growth; settle-after-one-pass, selector indexing,
  report streaming all unbuilt; structural options are
  programme-level). No other call is measurable. (A1)
- python-org (R): mismatch, paired 390, share 83.1%, oob
  372 -> 125. Largest real steps V +329 series over the
  success-story/site-map/footer region (80 boxes at +329.00)
  plus H -426.00 (launch-shell). Features: block/inline built;
  hidden-banner bounding partial (fixture question); header nav
  flex partial; slideshow text partial; form-control metrics
  partial (search 18 vs 37). (B1 P4)
- rust-lang-org (R): mismatch, paired 176, mass below floor
  (share n/a), oob 44 -> 25. Steps are narrow H deltas
  (+14.00/-13.24 nav). Features: block/inline built; heading
  shrink-to-fit text partial (8% narrow); nav intrinsic widths
  partial (same class). (B1 P2)
- gov-uk (R): mismatch, paired 440, share 83.4%, oob 408 -> 55.
  Largest real step V +208.35 (section cards); the header step
  persists (+58.35 over 138 boxes, +57.55, +53.36). Features:
  block/inline built; visually-hidden pattern partial (skip
  link in flow); cookie-banner button metrics partial
  (57 vs 38). (B1 P2)
- developer-mozilla-org (R): mismatch, paired 233, share 49.0%,
  oob 216 -> 121. Largest real steps H -843.00 (2 boxes,
  navigation popup) and V -434.65/-284.65 (footer). Features:
  block/inline built; sidebar grid construction partial
  (fixture question); layout-width basis partial (1265 px
  question); popup script state partial (halves split across
  engines). (B1 P3)
- mozilla-org (R): mismatch, paired 437, share 72.0%, oob
  367 -> 160 (was: different documents at 20 boxes; the app
  now builds much more of the page). Largest real steps
  H -507.00 (media list) and V +484.74/+476.49 (colophon).
  Features: block/inline built; script-built document partial
  (JS host builds more, still diverges); colophon/media grid
  partial (same construction class). (B1 P2)

### R group, second half

- commons-wikimedia-org (R): mismatch, paired 1330, share
  89.2%, oob 965 -> 265. Largest real steps V -281.60 (37
  boxes) and the langbar series V -279..-264 (172/112/108/102
  boxes); the expanded-menu layout persists. Features:
  block/inline built; Vector menu script state partial (JS host
  never builds the menu system); header-table distribution
  partial (588/384 vs 546/426, fixture question). (B1 P2)
- weather-gov (R): mismatch, paired 237, share 49.2%, oob
  138 -> 33. Largest real steps are wrap deltas (V +19.14,
  -17.86, -15.69, -13.36, -13.11). Features: block/inline
  built; narrow-column text and wrapping partial (family D);
  extra-div pairing shift partial (real, recorded with the
  text items). (B1 P2)
- nps-gov (R): mismatch, paired 236, share 87.5%, oob
  236 -> 109 (0% in band). The validated header step persists
  (V +120.29 at top 68, 40 boxes, real); the +1232..+1299
  footer/main compounds are thousand-pixel artefacts; largest
  real steps below the header are V +851.97 (2 boxes) and
  H -757.00 (25 boxes). Features: block/inline built; CommonSpot
  gridRow/gridCol partial (cards 1136 vs 379); USWDS banner
  hidden region partial (+112 page step); toggle metrics partial
  (60 vs 42). (B1 P3)
- nasa-gov (R): mismatch, paired 739, share 74.2%, oob
  732 -> 231. Largest real steps V +73.36 (90 boxes) and
  V +72.78 (117 boxes) in block columns, H -505.01 footer.
  Features: block/inline built; WordPress block-columns partial
  (hero 2x608 becomes 1x1232); layout-width basis partial
  (1265 px question); header script state partial (split
  mobile trigger). (B1 P3)
- apple-com (R): mismatch, paired 1356, share 44.0%, oob
  911 -> 581. Largest real steps V -770.00 (31 boxes,
  section-3) and H -608.00/-592.00 (gallery); media-gallery
  H -343 series. Features: transforms paint built; transforms
  measurement absent (lead a); flyout positioning partial
  (fixture question); picture source selection partial (hero
  units); block/inline built. (B2 P2 A1)
- loc-gov (R): mismatch, paired 266, share 89.4%, oob
  239 -> 84. The +5932..+11842 steps are thousand-pixel
  artefacts; largest real steps are H -600.00 (17 boxes, id:3
  carousel) and V -132.69 (section-4 grid). Features:
  block/inline built; card-grid columns partial (fixture
  question); banner/modal script subtrees partial (JS host);
  header toggle metrics partial (48 vs 38); media elements
  partial (#mep_0 steps). (B1 P4)
- usa-gov (R): mismatch, paired 303, share 56.5%, oob
  290 -> 175. The +1744 compound is the thousand-pixel
  artefact; largest real steps are H -849.00/-566.00/-283.00
  (icon-link row, 24/36/36 boxes) and V -382.03. Features:
  block/inline built; USWDS grid classes partial; banner hidden
  region partial (+96 page step); hero script-state partial
  (recorded candidate). (B1 P3)
- tomshardware-com (R): verdict incomparable on all 3 runs,
  paired 0, onlyInChrome 1453 (the consent interstitial alone
  pairs). Features: grid template areas built (the 246-class
  crash fixed; capture completes with scripts running);
  selector-parse strictness partial (deliberately left
  divergent); consent-bundle base resolution absent (the
  'undefined' segment; unproven, next investigation). (B1 P1 A1)

### A group (application entry points)

- duckduckgo-com (A): mismatch, paired 133, share 2.3%,
  DIVERGED (unpaired 796). All 7 steps are pairing artefacts;
  no real steps. Features: block/inline built (pairs agree
  where states agree); script-state divergence partial (the two
  engines capture different page states; calibration case for
  the term-2 label). No layout call is measurable. (B1 P1)
- github-com (A): verdict incomplete (chrome settle timeout on
  all 3 runs; NCT settled), paired 1511, share 76.1%, oob
  1379 -> 921. H steps at -1222..-1610 and +1143 are
  thousand-pixel artefacts; largest real steps V +928.00 (29
  boxes, react-app main region) and the V +606..+629 figure
  series. Features: block/inline built (pairs agree locally);
  application grid/flex partial (same construction class as
  the R-group grids); unsettled-page script state partial
  (chrome never settles; compare against a moving target);
  workers/fetch built (Checks 289-306; react-partial ships).
  (B2 P2)
- openstreetmap-org (A): mismatch, paired 60, mass 16006,
  share 18.5%, oob 25 -> 28 (residual exceeds raw: no step
  structure; no steps detected). Features: inline-flex row
  built (the title-link row fix); script-built map partial
  (56 chrome-only boxes, JS host); blob/data-URL workers built
  (Checks 296; the OSM map diagnosis). (B2 P1)
- archive-org (A): mismatch, paired 1 (the app shell only),
  share 0.0%. Features: module fetch and evaluation built (the
  shell arrives and its module runs); CSSStyleSheet constructor
  absent (module throws, front page never builds; Checks 275
  is plumbing only); DOM bindings partial (capability-map).
  (B2 P1 A1)


> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 25 / PARTIAL 6 / OPEN 2 / SUPERSEDED 3 / UNVERIFIED 0 (of 36 entries).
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

# Priority programme — execution record

Running record for the work ordered 2026-12-02 ("do everything in
browser-priority-backlog.md, commit + push at the end"). Per-priority
evidence lives in the topical documents (page-network-access,
PRIVILEGE-BOUNDARY, slashdot.md, standards-backlog); this file is the
index and the baseline.

## Priority 0 — baseline (2026-12-02)

- Browser: `a361a81` (main; includes the user's headless launch/export
  flags, the snapshot shortcut refresh tooling, and the AGENTS.md
  build/launch rules). Engine pin: `7c34fc2` ("Size viewBox-only SVGs
  to their container"), submodule checked out at the pin, both trees
  clean in the sandbox and on the rig (rig reconciled to the same
  revisions before the baseline run).
- Baseline gate on the rig at those revisions: **build green (0
  errors), Browser.Checks exit 0 (§§1–65), ParityChecks exit 0.**
  Comparison suite and staircase were last run at `722b74c` (23/25,
  same two residuals; staircase 7/7) and re-run at this programme's
  exit.
- Native dependencies unchanged: Lexbor (HTML/CSS), JavaScriptCore
  WinCairo r2403 (bundled), SkiaSharp + HarfBuzzSharp, .NET 10 MAUI
  shell. Executable provenance is embedded BuildInfo, read from the
  binary (docs/builds-and-shortcuts.md); per repo AGENTS.md the Debug
  shortcut is refreshed by `tools\refresh-shortcuts.ps1` and Release
  is published only on request.
- Site evidence reconciled: testref-websites/slashdot.md is current
  through the follow-on programme (jQuery runs; URL/Image landed;
  SVG-as-image landed; Tom's height scoped to nav ≈58% / listing
  layout ≈42%; module scripts scoped-only). The engine's new
  viewBox-only sizing concerns inline SVG in the engine's formatting
  layer; the browser's §65 SVG-as-image rasterizer sizing is a
  separate path and is unchanged.
- Ownership / concurrency map (current, verified against code):
  - **Page**: `PageContext` (Rendering) owns one loaded page —
    document, styles, resources, script realm — under a generation
    counter; superseded generations are disposed and their late
    results dropped at acceptance checks.
  - **JS realm**: one JavaScriptCore context per page context
    (Core/JavaScript); scripts, the page task queue and microtask
    checkpoints run on the pipeline's script path; bindings recover
    per-context state from the context pointer, never statics that
    outlive the context (the §64 constructor registry is cleared on
    Dispose).
  - **Scheduler**: the browser work scheduler/coordinator
    (Rendering; docs/page-work-*.md) owns eligible page work under
    shared budgets (bounded fetch fan-out, gated probes); components
    (parser, style, image, script, layout) do the work; the page
    owner validates and publishes.
  - **Resources**: fetched through PageFetcher (Core) under the
    page's capability + network policy (private-network gate, CORS
    for script fetch); per-resource ownership is the collecting
    context's snapshot; stale results are discarded by revision
    checks at integration.
  - **Layout/paint**: `BrowserPageView` (Rendering) owns the layout
    snapshot; layout runs on the paint path and the pre-script
    checkpoint; the shell (App, UI thread) owns navigation, the
    surface and input. Known gap recorded at the follow-on exit:
    scriptless pages lay out only via paint (the 0/25 invalid-run
    cause) — a P5/P4 candidate fix, not yet scheduled.
  - **Cancellation**: navigation supersedes by generation bump +
    context disposal; scheduler items carry cancellation tokens;
    fetch aborts propagate to the transport where the API exposes
    them (AbortSignal slice landed in the controls programme).
- First reduced issues, in backlog order: P1's script-initiated
  navigation vs the private-network gate (recorded follow-up since
  2026-12-01), cookie SameSite (recorded absent), then P2's
  MutationObserver (Slashdot script 25's current frontier).

## Priority 1 — safety boundaries (2026-12-02)

- **Script-initiated navigation — FIXED (Checks §66).** The
  location bridge ran on the exempt navigation transport. It now
  runs the one navigation pipeline over the checked transport:
  `PageNetworkPolicy.CheckNavigation` (capability + scheme; no
  mixed-content rule, deliberately) composed with the
  private-network gate keyed on the navigating page
  (`BrowserPageView.NavigateScriptInitiatedAsync`). A public
  page's script navigation to a loopback target sends no request
  and the page stays; a loopback page's script navigation
  completes. User-initiated navigation keeps the plain transport
  and its exemption. The view's gates gained a resolver test seam
  (`SetAddressResolverOverride`, Rendering InternalsVisibleTo for
  Checks) so §66 is deterministic without DNS. Two pre-existing
  stub fetchers (§25/§53) gained checked-transport overrides —
  script navigation now exercises them through the checked path.
  Side finding, carried to P2: `window.location = url`
  (assignment to the global itself) is inert in NCT — the global
  is a plain value with no setter; only `location.href =`,
  `assign` and `replace` navigate. §66's first fixture draft used
  the inert form and its denied arm passed vacuously; the
  allowed arm exposed it. Fixtures now use `location.href`.
- **Cookies / SameSite — IMPLEMENTED (Checks §67).** The checked
  handlers run with handler cookies off; the fetch loops compose
  the Cookie header and store Set-Cookie manually through
  CookieJar per hop, with initiator + request kind threaded from
  the view (subresource / form / script navigation). SameSite is
  enforced on the schemeful site (last-two-labels registrable
  heuristic, documented): Strict never cross-site; Lax and the
  Lax default only on top-level GET/HEAD; None requires Secure
  and is storage-rejected without it. `System.Net.Cookie` has no
  SameSite property — the jar records modes itself, keyed by the
  container-reported identity. The interface
  `IResourceFetcher.FetchCheckedAsync` gained the initiator/kind
  parameters (defaults preserve old behavior); all 21 Checks stub
  overrides were re-signed. Residuals recorded in
  docs/page-network-access.md (navigation-client storage
  unscreened, no persistence, script-fetch credentials unchanged).
- **Proxy/DNS audit — recorded, no code change.** No explicit
  proxy configuration; the platform default applies. Behind a
  proxy the gate classifies by local resolution while the proxy
  resolves the origin — denial fails closed, allowance is
  unverifiable locally; recorded as the proxy residual in
  docs/page-network-access.md. Without a proxy, pinning closes
  rebinding by construction (§33).
- **Debug exposure — re-verified live** on the current build:
  no token 403, wrong token 403, foreign Host 403, Origin
  present 403, valid token + exact Host 200 (debug-probe.ps1).
- **Process isolation — designed, not implemented:**
  docs/process-isolation-design.md (shell/renderer split, IPC
  authority, lifetime, crash behavior, job-object limits,
  phasing; the split alone is a crash boundary, not a sandbox).
- PRIVILEGE-BOUNDARY.md corrected in place (script fetch is CORS
  not same-origin-only; subresources DO have the private-network
  restriction; script-initiated navigation no longer a gap;
  SameSite noted). Full Checks §§1–67 exit 0 after each slice.

## P2 — scripts and dynamic DOM foundations (2026-12-02)

- **window.location assignment — FIXED (Checks §68).** `location`
  is a [LegacyUnforgeable]-shaped accessor on the global object,
  installed natively (Object.defineProperty with host-function
  get/set): reading returns the one Location object, assigning
  navigates. §68 asserts the descriptor shape, live reads and
  navigation on assignment.
- **MutationObserver — IMPLEMENTED (Checks §69).** The engine
  facade gained a synchronous `Mutated` hook (never during initial
  import) and the journal records attribute name + old value;
  bindings capture records at mutation time and deliver them
  batched per observer at the microtask checkpoint. Options
  (childList/attributes/characterData/subtree/attributeFilter/
  oldValue flags) follow the spec's implications; takeRecords and
  disconnect covered. Not in scope: transient registered
  observers; observer reentrancy and page-replacement fixtures
  remain uncovered (the P2 task-list box stays unticked for
  those). AbortController/AbortSignal were converted to real
  constructors in the same slice, closing the §64 `instanceof`
  follow-on. Verified live on slashdot.org: script 25's
  MutationObserver ReferenceError is gone; the newly exposed
  frontier in the same capture (location-read TypeErrors in
  scripts 25/29 whose plain shapes pass in the harness, and
  document.write) is recorded separately in
  testref-websites/slashdot.md, not conflated with this slice.
- **Module scripts — SPIKE CONCLUDED, experimental transform
  IMPLEMENTED (Checks §70).** The bundled JavaScriptCore (Playwright
  WebKit r2403) exposes no C API module entry point (5,299 exports
  enumerated; module machinery is C++-only, and the bundle ships
  no headers/import library), so a native bridge is not
  maintainable; the strictly limited transform was selected.
  Modules rewrite to strict IIFEs over a hidden realm registry,
  evaluate dependency-first, once per page, fetched in CORS mode
  with a JavaScript-MIME requirement. Cycles, dynamic import(),
  import.meta and bare specifiers are rejected with diagnostics;
  live bindings are the named deviation (snapshot bindings).
  Full spike record and decision:
  tasks-lists/javascript-module-scripts.md. The Tom's Hardware
  module revisit is carried to P4. Full Checks §§1–70 exit 0.

## P3 — request, response and resource pipeline (2026-12-02)

- **fetch() surface extended (Checks §71):** any method, author
  headers (plain object or array of pairs), string bodies,
  credentials omit / same-origin / include, mode cors /
  same-origin, AbortSignal settlement, and Response.json(). The
  bridge interface now carries a PageFetchRequest; the transport
  gained FetchForScriptRequestAsync (per-hop credentials,
  SameSite-filtered cross-origin cookie composition under
  include, author headers dropped when a redirect crosses a
  scheme/authority boundary) while the legacy GET entry point —
  and the stub transports built on it — keep their behavior.
- **CORS preflight — IMPLEMENTED:** a non-safelisted cross-origin
  request is preceded by an uncredentialed OPTIONS preflight
  (FetchPreflightAsync), evaluated by
  CorsPolicy.EvaluatePreflight (allow-origin/credentials,
  allow-methods, allow-headers). Failures reject with the stage
  named ("CORS preflight failed: …; the actual request was not
  sent") — the per-stage diagnostics the backlog asked for.
  §71's two-origin fixtures cover the granted, denied and
  never-sent paths, simple-vs-preflighted requests, the three
  credentials modes against real cookie storage, mode
  'same-origin' rejection before sending, pre- and mid-flight
  aborts, and the late gated response not overwriting an abort
  settlement. Two §34 assertions pinning the old fail-closed
  POST/header rejections were updated to the supported behavior.
  Subset boundaries are recorded in docs/cors-design.md (Range
  preflights, string bodies only, no preflight cache, 2xx
  preflight required). One native crash was found and fixed on
  the way: ReadFetchHeaders called JSObjectIsFunction on a
  possibly-undefined property value; object-typed guards now
  precede it (and SignalOf).
- **Image source lifecycle — FIXED (Checks §72):** collection
  acceptance was keyed on the node alone, so an img whose src a
  script rewrote was never refetched. PageContext now records
  the source each node's image was collected from
  (ImageSources); both collection paths (scheduler and legacy)
  skip only source-identical targets, accept a changed source as
  a replacement, and retire the replaced image for disposal
  with the context. §72 proves the replacement paints, and that
  each source — including the untouched image's — is fetched
  exactly once. Font lifecycle needed no change: post-script
  style re-collection already fetches changed @font-face
  identities (FontFacesFetched is identity-keyed). Full Checks
  §§1–72 exit 0.

## P4 — rendering and interaction correctness (2026-12-02)

- **Scriptless-page layout guarantee (Checks §73):** the scripts
  pass's layout guarantee moved to the head of RunScriptsAsync,
  so a published page holds a layout snapshot even when nothing
  paints (the 0/25 suite run's mechanism, recorded in the
  follow-on programme).
- **Tom's cascade causes — ESTABLISHED, three generic fixes.**
  The scoped nav excess was not media-gated display rules:
  `.hidden{display:none}` lives in `@layer tw-utilities` and
  @layer was skipped wholesale, taking the page's utility CSS
  (nav hiding AND the listing cards' flex/width utilities) with
  it. (1) **@layer implemented** — parser registers statement and
  block order (nested paths compose, anonymous blocks get
  generated names), rules carry their layer, and the cascade's
  competition key gained a layer component (unlayered beats
  layered; later layer beats earlier; !important reverses both)
  — ParityChecks layer cases + Checks §74 (the Tom's-shaped
  fixture: layered display:none removes the nav's box).
  (2) **Media `only`/`not` implemented** — `only` is a no-op,
  `not` negates its query (CssMediaQuery.Negated; an AND pairing
  involving a negation drops out, documented); the vanilla
  sheet's `only screen and (min-width:700px)` gates previously
  dropped whole — ParityChecks. (3) **Flex clamp** — with real
  utilities applying, one item's min (595) exceeded its max
  (391.626) and Math.Clamp threw on every paint, leaving the
  page with no layout at all; ResolveMain now applies CSS
  Sizing's rule (the min wins) — ParityChecks + Checks §75 with
  the live numbers.
- **Live Tom's re-capture after the fixes:** 4,014 fragments,
  content height **9,288** (was 75,773; Chrome ~14.9K in the
  earlier matched run), zero @layer / not-only diagnostics,
  `.meganav-mobile` fragment-free, 130 images, and a script run
  with **no recorded diagnostics** — the module scripts execute
  (P2) and the page did not self-navigate in this capture. The
  height now sits BELOW Chrome's earlier figure; that downward
  difference is observed, not decomposed (page content churns
  between loads), and a matched region-level comparison remains
  open — recorded in testref-websites/slashdot.md.
- **Percentage-cell table distribution — FIXED (engine):** in
  auto layout, an under-full table distributed its excess to
  percentage columns too, inflating a 25% column past half the
  table; percentage columns now hold their percentage and the
  excess goes to the non-percentage columns (CSS 2.1
  distribution; the all-percentage case still scales
  proportionally). One ParityChecks assertion written against
  the old distribution was corrected to the exact new values
  (99 of 396) with its text updated; the Chrome-measured
  verification is the comparison suite's conformance-tables page
  at the programme exit gate.
- **Not closed in P4:** the metrics-fixture Times New Roman
  ~1px/line drift (font-metrics territory, no reduced cause
  established in this programme) and the Tom's downward height
  difference above. The P4 task-list boxes for residuals and
  the final suite re-run stay unticked until the exit gate.

## P5 — progressive work and concurrency (2026-12-02)

- **Reconciliation:** the scheduler programme's landed work
  (work contracts, pilot integration for image fetch/decode,
  Checks §§43–49, docs/page-work-inventory.md /
  page-work-contracts.md / page-work-evaluation.md) stands as
  the current state; page-work-scheduler.md's remaining open
  items are fixture breadth (viewport/anchor demands,
  growing documents). The page-work-MODEL list (an observation
  and demand model with an Activity surface) is entirely
  unbuilt — it is a design programme of its own, not something
  this programme closes, and it is recorded here as P5's
  principal remainder rather than absorbed silently.
- **Baseline + bounded trial (rig bench, tools/compare/
  run-bench.ps1, 2 reps after warm-up, bench-server fixtures):**
  legacy vs scheduler vs priority configurations produce
  IDENTICAL geometry on all three fixture classes (image-heavy
  40×30ms-delayed images, script-populated shell, 300-paragraph
  long text at 6,902 fragments). First presentation is 3–5ms in
  every configuration. Image completion is fetch-bound: ~350ms
  (scheduler) vs ~385ms (legacy) on heavy, at the server's
  observed peak concurrency of 4 in all configurations (the
  per-page fetch bound) — the difference is inside the
  delay-floor's noise at this repetition count. The priority
  variant (post-script images deprioritized) shows no
  measurable benefit on any fixture.
- **Trial verdict:** the priority experiment is NOT retained
  (it stays an opt-in env flag, default off, as before); the
  scheduler remains the default path with the legacy path as
  its switchable fallback, with no measured regression either
  way. CPU and memory were not captured by this bench — the
  baseline box stays unticked for those two measures, and the
  late-discovery box stays unticked beyond the coverage that
  already exists (§72's source-change pass, the gated-image
  sections, and the shell fixture here).

## P6 — document and application capabilities (2026-12-02)

- **sessionStorage — IMPLEMENTED (Checks §76).** A second
  WebStorage owned by the view (one per tab, in-memory only)
  fronts a sessionStorage global through the same storage class
  as localStorage; the object carries its store (StorageHolder),
  and method dispatch resolves the store from the call's
  this-object. The session store survives same-tab navigations
  (new contexts, same view) and is invisible to other views.
- **Storage events — IMPLEMENTED (Checks §76).** WebStorage
  raises a mutation record (origin, key, old/new values, source)
  after each set/remove/clear; bindings turn mutations from
  OTHER documents of the same origin into a window `storage`
  event carrying key, oldValue, newValue, the mutating
  document's URL and the matching storageArea object. The
  mutating document is never echoed. Recorded difference from
  browsers: dispatch is synchronous with the mutation (script
  execution here is pumped on one thread per view) where
  browsers queue it as a task. §76 covers set/overwrite/remove/
  clear payloads, the no-echo rule, and session isolation.
- **History / same-document navigation — AUDITED, not
  implemented.** There is no page-visible `history` object at
  all. Session history exists only as the shell's list-plus-
  index over full document navigations (MainPage), every
  traversal refetching and rebuilding the document; the view
  has no session-history model, no per-entry state or scroll
  restoration, and no popstate. A pushState slice is
  mechanically approachable (context.Uri is read live by the
  location bridge) but correct traversal semantics need the
  joint shell↔view history model first — scoped here, left as
  the P6 remainder; the combined task-list box stays unticked
  on the history half.
- **Custom elements / Shadow DOM — SCOPED, not implemented.**
  Neither exists anywhere in the stack (no customElements
  registry; the document model has no shadow-tree concept).
  The boundary, if built: ownership in the engine facade (a
  shadow tree attached to its host node, invisible to the
  ordinary Descendants walks; cascade and layout enter only
  through the host with the shadow tree's own sheets), lifecycle
  callbacks driven by the P2 mutation hook, event retargeting
  at the bindings' dispatch. Style scoping is the hard part and
  is why this is staged rather than sliced.
- **Accessibility — staging audited, unchanged.** Page content
  still has no platform accessibility bridge (the shell's own
  controls are MAUI-native); no assistive-technology
  verification was performed in this programme, and the box
  that asks for it stays unticked. Page text selection stands
  at its existing slice (PageSelectionState + getSelection);
  the geometry/invalidation fixture work the list asks for was
  scoped but not built.

## P7 — embedded contexts and rich surfaces (2026-12-02)

- **Iframe pilot — IMPLEMENTED (Checks §78).** Ownership: the
  parent PageContext owns ChildFrame records (document, sheets,
  styles, layout, content rect), torn down with the context.
  Policy: children load through the parent's checked transport,
  SAME-ORIGIN only — a cross-origin child is diagnosed and left
  empty; the sandbox attribute is not interpreted in the pilot.
  The child's cascade runs against its content box as viewport;
  its layout is computed during the parent's Relayout (a frame
  revision joins the staleness tuple) and paints composited,
  clipped into the content box, in Paint and RecordPicture
  (RenderPng does not composite frames in the pilot). Child
  scripts do NOT run, child images/canvases are not collected,
  child-initiated navigation does not exist yet, and
  contentDocument/contentWindow read as null: every engine owns
  a separate JavaScript context group, so no live object can
  cross realms — exposing the child realm needs a shared-group
  engine redesign, recorded as the pilot's boundary. §78 proves
  load, refusal, realm nulls, geometry and painted child
  content. Engine support: iframe (and canvas) are now replaced
  leaves sized by their attributes (BoxGeneration; ParityChecks).

## P8 — advanced platform scoping (2026-12-02)

- **Scoping document:** docs/advanced-platform-scoping.md.
  Web Streams (a pull-based ReadableStream over the fetch body
  as the first slice — the current bridge completes once with a
  buffered body, so this needs a new transport contract);
  service workers and Cache APIs (hard-blocked on the P7 worker
  pilot; lifecycle, origin isolation, a 50 MB per-origin cache
  quota sketch and the bridge as the interception seam);
  IndexedDB (SQLite via a maintained library as the candidate,
  per-origin quota, persistence designed before any persist()
  claim); accessibility breadth (the P6 UIA staging);
  graphics/media (WebGL's host-integration question named,
  WebGPU out of scope, media's host-adapter decision named as
  a product decision).
- **Prioritization:** no capability in this priority has a
  measured scenario in this programme — the measured ones
  (Slashdot, Tom's) were closed by P2/P4 — so P8 correctly ends
  at scoping. The expansion box (implementation) stays
  unticked.
- **Extraction evaluation:** no new extraction. The layout
  engine's existing package boundary is the one justified case
  (a second consumer from the start); Core/Rendering have a
  single consumer and no distribution requirement. The trigger
  to revisit is named in the scoping document.

## Programme exit gate (2026-12-02)

Run on the rig at the programme's final source (browser base
a361a81 + this programme's changes, engine pin 7c34fc2 + this
programme's changes):

- App build: exit 0. Browser Checks §§1–78: exit 0.
  ParityChecks: exit 0.
- **Comparison suite: 24/25** — conformance-tables now passes
  against Chrome (the P4 percentage-distribution fix, verified
  end to end). The one remaining failure is metrics-fixture,
  the Times New Roman ~1px/line drift recorded as open since
  before this programme; no reduced cause was established for
  it here, and the P4 residuals box stays unticked for it.
- Staircase: 7/7 cases ok.
- Live sites at the final build: Tom's Hardware 4,014
  fragments / 9,288px with a clean script run (P4 record);
  Slashdot's frontier stands as recorded in
  testref-websites/slashdot.md (MutationObserver closed in P2;
  document.write and the context-specific location-read
  TypeErrors remain open and unreduced).
- Honest remainders, all recorded in place above: the
  page-work observation model (P5), history/same-document
  navigation (P6), the worker pilot and media pipeline (P7),
  all P8 implementation, MutationObserver reentrancy /
  page-replacement fixtures (P2), and the TNR drift (P4).
- **Canvas 2D — IMPLEMENTED (Checks §77).** Ownership: the
  bindings own the context state (path, parsed styles) and
  forward commands over ICanvasBridge; the page context's
  CanvasStore owns the bitmaps in the rendering layer (the
  scripting core names no raster types), capped at 4096px per
  side, disposed with the context, painted through the ordinary
  replaced-element image lookup. Surface: fillRect, strokeRect,
  clearRect, path fill/stroke, fillStyle/strokeStyle/lineWidth,
  toDataURL (PNG). Non-2D contexts return null. The backing
  store's size is fixed at creation (attribute changes do not
  resize it in this slice).
- **Media — AUDITED, nothing built.** There is no media
  pipeline: no codec integration (Skia does not decode media),
  no media element behavior beyond ordinary element layout, no
  permissions surface. Synthetic-media control fixtures have
  nothing to exercise yet; the audit is the deliverable and the
  box stays unticked.
- **Dedicated workers — DEFINED, pilot not built.** The shape
  a pilot would take: a Worker global whose script is fetched
  through the checked transport (same-origin or CORS-granted,
  like module scripts); a dedicated JavaScriptCoreEngine on its
  own thread (engines are context-group owners, so a worker
  realm is naturally separate); messaging as JSON-serialized
  values over the engine task queues in both directions (no
  shared objects — context groups again); terminate() disposing
  the engine; errors surfaced as error events on the Worker
  object. Not built in this programme — the box stays unticked
  rather than claim a design as a pilot.

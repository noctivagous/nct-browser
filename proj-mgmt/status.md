# NCT Browser — status as of 2026-12-05

Where the programme stands. Items marked **[measured]** are established by
gates, captures or traces on the rig. Items marked **[planned]** are
intentions from the programme record, not results. Commit hashes are
browser-repo `main` unless stated. Checks counts are the production-default
regime unless stated.

## Landed and closed

### Scrolling workstream — closed [measured]
- Reports 1–9 landed (final fix state `3fbf0e8`, Checks 1574/0), then:
  - Test-isolation correction — `1623333`, Checks 1580/0. Tests had been
    restoring feature switches to hardcoded `false`; 25+ sites corrected
    to save/restore-in-finally (advisor's repo-review find).
  - **Combined activation** — `e717167` (record commit → main `3feca17`).
    Owner pump, snapshot paint, owner-input default-on, each with an
    independent opt-out. Landed-tree gates: Checks 1582/0, ParityChecks 0.
    Click during an 8 s busy callback acknowledged in 221 ms (was
    14,907 ms synchronous). Scrolling workstream closed; its leftovers
    (resize/layout cost, 150% scale, thumb-drag hand test, spin incident,
    indefinite-script resilience) belong to the wider responsiveness
    programme.

### Measurement — headless audit landed [measured]
- Layout-compare audit and rebuild — `6dcb8e0`, gates 1582/0 on the exact
  tree, adversarial acceptance suite 20/20. Contract details in facts.md
  §10. The capability ledger (`tasks-lists/youtube-capability-programme.md`)
  was established alongside it.

### Tier 3 — on main [measured]
- 2026-12-03, to `integration/next` only: animations merge `fccfdf2`
  (§107), then five priority slices (§108 CSS Color, §109 Custom Elements
  + Shadow DOM, §110 Font Loading, §111 Geometry, §112 Visual Effects),
  branch tip `1e6ab6b`, Checks 1622/0 on the branch.
- 2026-12-04, landed on main — `f9aaef6`. Engine history was linear (no
  engine merge, no duplicated colour work). Sections renumbered §116–121
  with all assertions preserved. Integrated gates: **Checks 1818/0** at
  production defaults, 1816/0 all-opt-out. Slice E landed as designed:
  visual-effects plan as generation-bound committed-state data;
  1,002-fragment effect page bit-identical across painters.

### YouTube phase 5 and tranches 1–4 [measured]
- **Phase 5** (first instrumented YouTube attempt; records `fd02d26`):
  no served-state problem — both engines received the identical 960 KB
  document, same final URL/title, no consent wall or bot block. NCT
  rendered the served skeleton (205 boxed elements) because script
  execution died early. Eight ordered blockers recorded, workers
  refuted as a first blocker.
- **Tranche 1** (§122–128): requestAnimationFrame, NodeFilter/TreeWalker,
  performance.timing, MessageChannel, WOFF2+WOFF1, the CSS non-finite
  (`NaNpx`) parser fix, @supports. Checks 1898/0. All 135 @font-face
  registrations load; a 299-file WPT font sweep decodes 274 with zero
  invalid files accepted (the 25 classified in tranche 2: 24
  expected-invalid, 1 unsupported-valid TTC flavour, 0 decoder failures).
- **Tranche 2** (§129 + §121 resolution): HTMLTemplateElement and
  DOMImplementation with real semantics. Checks 1939/0. The §121
  "effects plan lost when the index is off" claim was **corrected**: it
  was a harness assumption only — the plan was never index-dependent;
  the check's own combined assertion was. The advisor's dispute of the
  original diagnosis was right on every point.
- **Tranche 3** (§130–132): UI event constructors (MouseEvent first),
  window.matchMedia, setAttributeNS and the namespace surface.
- **Tranche 4** (§133): missing-interface census and exposure.
  Checks 2001/0 at the realm-consultation point (browser `7845e08`,
  engine `3921dd0`).

### Realm programme [measured]
- **A0** construction spike and **B0** slot architecture design —
  complete (recorded in the ledger; the B0 design was swept into commit
  `5f0d4cf`).
- **Option E native construction + N1–N5 certification** — the rebuilt
  JavaScriptCore (with `NCTJSCCreateRealmContext` as its only source
  change; export diff exactly one addition) certified independently:
  90 checks / 0 failures.
- **Reintegration (A1/A2)** — landed `0e0d58c`; Checks 2026/0 defaults,
  2024/0 opt-out, 2026/0 index-off; ParityChecks 0. Includes §134
  (EventTarget acceptance, 16 checks) and §135 (microtask generation
  contract, 9 checks). Tom's Hardware live sentinel passed.
- **Lifetime correction** — landed as its own commit `749da70` (§136);
  advisor verified the landed source line by line and closed the item.
  Mechanism in facts.md §5.
- **A3.1 document.scripts** and **A3.2 constructor-time prototype** —
  landed together in `7090c6c` (gates 2053/2051/2053). A3.2's fix pass
  also repaired a silently-dead rollback helper (a source literal with
  three closing parens instead of two).
- **A3.3 descriptor migration + A3.4 remeasurement** — landed `52b8337`
  (gates 2092/2090/2092 at completion). Wrapper-class prototypes spliced
  into the genuine interface chains; members as real descriptors over the
  same managed implementations; ShadyDOM saved-and-effective census rose
  from 3/71 (EventTarget only) to 51.
- **NamedNodeMap** — landed `74a0c21` (gates 2103/2101/2103): real
  `Element.attributes` (live, cached per element, brand-checked) and
  `hasAttributes()`; §141 pins the parsed-element condition. Recorded
  limitations stand as DOM work: snapshot Attr identity, namespaced-
  attribute enumeration, live Attr semantics.
- **Iteration tranche** — landed `53a4008` (gates 2146/2144/2146):
  `Symbol.iterator` and the iterable surface across DOMTokenList,
  NodeList, HTMLCollection, NamedNodeMap, with per-class surfaces per
  the advisor's matrix (HTMLCollection/NamedNodeMap: iterator only;
  DOMTokenList/NodeList: full mixin).
- **Prototype rooting** — landed `feea755` (§144; gates 2152/2150/2152):
  the spliced interface-prototype level was not surviving in the app
  realm; every modified native class prototype now has an explicit
  lifetime owner.
- **Node constants + Element.matches** — landed `58c3105`.

### Dynamic scripts [measured]
- **DS1** — landed `32724b4` (gates 2193/2191/2193): the script-execution
  coordinator, the script-state record, the genuine `HTMLScriptElement`,
  synchronous inline execution under a coordinator-owned currentScript
  stack. Advisor accepted with three recorded qualifications.
- **DS2** — landed `837c17c` (gates 2225/2223/2225): external classics
  through the checked fetch, both scheduling queues, load/error delivery
  (including minimal correct non-bubbling dispatch as a general
  mechanism). Full advisor fixture set passed. Advisor accepted
  provisionally.

## The kevlar milestone [measured]

The census quantities below are **separate measures from different
instruments** and are not a single progression: the 205 is a
boxed-element census from the layout capture of the served skeleton
(Phase 5); the 1,345 is a DOM-element census on the kevlar path after
application construction.

| Quantity | Value | Source |
|---|---|---|
| Boxed elements (served skeleton) | 205 | layout capture, Phase 5 |
| DOM elements (kevlar path, after construction) | 1,345 | DOM census at the milestone |
| Successful upgrades | 79 (0 failures) | custom-element lifecycle |
| connectedCallbacks delivered | 87 (0 threw) | custom-element lifecycle |
| Lifecycle completion | ytd-app's `connectedCallback` **completes** | milestone run |

- Zero querySelector rejections at the milestone.
- The DOM census growth (skeleton → 1,345 elements) is evidence of
  further application construction.
- The application has **not** yet finished initializing into the full
  rendered page, and **layout-box parity has not yet been measured on a
  constructed app** — the boxes cannot be meaningfully compared until
  the same application exists on both sides. That measurement is the
  programme's next big threshold. [planned]

## In flight

- **Base-boot diagnosis — landing in progress** (as of 2026-12-05
  ~05:06 CST): the diagnosis record is complete in the ledger; its
  landing (including the owed kevlar regression re-run after the async
  fix) was running. Findings [measured]:
  - The base loader never inserts anything in NCT — it stalls before
    its first insertion, silently (bundle evaluated cleanly; zero
    throws, zero rejections, zero network after). The DS2 pipeline
    provably works in the real page (manual insertion → preparation,
    checked fetch, delivered error event).
  - The advisor's lead hypothesis (parser-script completion events) did
    **not** survive as the boot cause: parser scripts get no `load`
    events in NCT — a real platform gap, recorded as such — but nothing
    on the boot path consumes an initial-script completion signal. No
    speculative fix was made.
  - The **WIZ initialization gate is narrowed to three suspects**,
    mechanism not established: the module manager's initialization
    callback can throw while building the script loader (`IW1`),
    skipping the deferred's resolve; or the facade's `"{base}"` check
    fails; or `loadMultiple` stalls before creating an element. A
    fourth suspect was eliminated by measurement.
  - Discriminating between the three needs a traced replay of a
    captured **base** document. None exists: YouTube served kevlar in
    all 40 capture rounds (~200 consecutive kevlar servings). The
    replay harness (bb-replay) is built and validated against a kevlar
    capture, patch points recorded; it runs when a base serving
    appears. No capture loop is left running.
  - Both bounded verifications resolved: the currentScript
    microtask-boundary fixture shows **no divergence** (Chrome produces
    the identical sequence); the async setter matrix found three
    divergences, all ours, all fixed — §148 pins all twelve cells.
    Gates after the fix: 2239/2237/2239.

## Next [planned]

In programme order:

1. **DS3** — dynamic module scripts (after the base-boot diagnosis
   landing), with the advisor's registry invariants; then **DS4** —
   lifecycle verification.
2. **Base traced replay** — when a base serving is captured; resolves
   the WIZ gate suspects.
3. **Slot consultation, then B1–B3** — the composed-tree build-out on
   the B0 design (facts.md §9). Expected to become the live blocker
   once application construction advances; not yet established as
   causal on the kevlar path.
4. **Container-query consultation** — after slots, before large
   geometry corrections that depend on it.
5. **Browsing-context architecture** — iframes as real realms (facts.md
   §4 anticipates it); the inventory proceeds in parallel. Includes
   origin security, postMessage, frame navigation and compositing.
6. **Kevlar initialization completion → first layout-compare attempt on
   a constructed app** — the parity threshold above.

## Standing capability inventory [planned]

Promoted to active work only on observed evidence or architectural
dependency (facts.md §12):

- Workers (dedicated/shared/service) — refuted as a first YouTube
  blocker; still a platform requirement, riding on the realm factory.
- Storage: localStorage, IndexedDB, Cache API, storage buckets.
- Networking completeness: fetch streaming, full CORS (script-facing
  fetch is currently same-origin-only by design decision), WebSocket,
  EventSource.
- Media: HTMLMediaElement, Media Source Extensions, protected-media
  interfaces if required.
- Graphics breadth: Canvas 2D completeness, SVG completeness, WebGL /
  WebGPU on evidence.
- Input and accessibility: full pointer/keyboard/touch fidelity, focus
  management, the accessibility tree and semantics.
- Application state and platform APIs: permissions, notifications,
  push, WebAuthn, WebRTC — inventory only at this point.
- Interface-exposure / receiver-brand coherence debt (facts.md §3).
- Performance: incremental layout, compositor path, long-session
  memory discipline; the responsiveness programme's open items.
- Product shell: tabs, navigation UI, downloads, find, zoom, settings,
  crash recovery — after the engine earns it.
- Conformance at scale: standing WPT census runs from the external
  corpora, beyond per-blocker selections.

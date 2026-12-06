# NCT Browser — fixed items and facts

The settled architecture, concepts and decisions of the NCT Browser programme.
Facts are drawn from the programme record (memory logs 2026-12-03 – 2026-12-05
and the curated MEMORY.md). Where a decision carries a date, the date is the
date the record gives for it.

## 1. What the browser is

- NCT Browser is a lightweight web browser built natively on the project's own
  layout engine (nct-layout-engine). Architecture decided 2026-11-30:
  - The DOM is a **data tree**, never a tree of UI controls.
  - HTML/CSS parsing, URL and encoding: **lexbor**, bound via thin P/Invoke.
  - JavaScript: **JavaScriptCore** (WebKit's engine, WinCairo lineage) behind
    an `IJsEngine` interface; SpiderMonkey is the named fallback.
  - Text measurement/shaping: **HarfBuzz** (HarfBuzzSharp); painting:
    **SkiaSharp**.
  - Networking: .NET `SocketsHttpHandler`.
  - **MAUI is only the shell** (window/host), never the document renderer.
- Repositories: `noctivagous/nct-browser` (browser) and
  `noctivagous/nct-layout-engine` (engine, a submodule of the browser repo).
  Execution and verification run on the user's Windows rig
  (desktop-499qg3d, .NET SDK 10.0.404, `verify-browser.ps1`, ParityChecks).
- WPT (web-platform-tests) corpora are **never** committed to the nct-browser
  repo (user decision, 2026-12-03). They live in the external rig workspace
  `C:\Users\jprat\Documents\NCT-Browser-WPT-Files`. The repo holds code, its
  own Checks suite, and task-list records of results.

## 2. The engine in layers

A page is processed by six cooperating layers:

1. **Networking** — fetching bytes: HTTP, redirects, cookies, TLS, caching,
   with per-hop policy checks on the browser's own fetch path.
2. **Parsing** — HTML bytes become the DOM tree (lexbor); CSS becomes rules.
3. **Style and layout** — the cascade decides which rules win for each
   element; the layout engine (guideline-based geometry: every positioning
   decision is an attachment of UI edges to named guidelines) produces boxes.
4. **JavaScript execution** — JavaScriptCore runs the page's programs inside
   a realm (see §4).
5. **Painting** — laid-out boxes become pixels via Skia, including filters,
   clips and masks (the visual-effects plan, §5).
6. **Platform services** — timers, fonts, images, storage, events, and the
   rest of the web platform surface, exposed to script through the bindings.

## 3. The bindings border

The DOM and layout live in managed code (C#). JavaScriptCore is a native
(C++) engine with its own memory management. The **bindings** are the border
between them, and most platform correctness lives or dies there.

- **Wrappers.** Page script never holds a managed object directly; it holds a
  JS **wrapper** object that stands for it. One DOM node maps to exactly one
  wrapper (identity is observable: `el === el`).
- **Brand checks.** When a method is invoked, the binding validates that the
  receiver is a genuine wrapper of the declaring interface before touching
  managed state. Brand validation is **independent of prototype
  inheritance**: `Object.create(Node.prototype)` must fail receiver
  validation. Dispatch order (settled in the realm consultation,
  2026-12-04): real prototype lookup → the prototype's native
  function/accessor → receiver validation → the existing managed operation.
  *Design: settled — receiver checks enforce the declaring interface.
  Implementation: a known compromise remains — broad `Node`-branded
  `Element` members do not yet all validate against the declaring
  interface (part of the interface-exposure / receiver-brand coherence
  debt below).*
- **Prototypes and descriptors (current model).** Every DOM method is a real
  property **descriptor** on the correct interface prototype
  (`EventTarget.prototype`, `Node.prototype`, `Element.prototype`, …), and
  wrappers inherit their interface prototypes, so prototype patches by page
  code are *effective in lookup*, not merely stored.
  *Design: settled — this is the target architecture. Implementation:
  partial — the descriptor migration (A3.3) is complete for the migrated
  exposure groups; not every interface/member has been migrated yet.*
- **Host dispatch (retired model).** Previously, methods were not descriptors
  anywhere; a shared host class intercepted calls and dispatched them in
  managed code. Ordinary page code could not tell the difference; framework
  and polyfill code could, because it reads descriptors, patches prototypes,
  and depends on the patches taking effect. The descriptor migration
  (A3.3, 2026-12-04) retired host dispatch as the exposure model **for the
  migrated exposure groups**; legacy class tables remain in place for
  groups not yet migrated. The managed implementations behind the
  descriptors did not change.
- A related recorded debt: **interface-exposure / receiver-brand coherence** —
  the shared wrapper class historically exposed `Element` methods on
  non-Element wrappers (e.g. `Comment` objects), so page code could discover
  methods Chrome never exposes there. The eventual fix exposes methods only
  through the correct hierarchy (Comment is CharacterData, not Element).

## 4. Realm construction

- A **realm** is one complete JavaScript world: a global object (`window`),
  its own built-in prototypes, its own interface prototypes.
- The global object's prototype is **immutable by specification**
  (WindowProxy semantics). The original defect was construction, not the
  immutability: the realm was created with a null global-object class (a
  generic JS global) and equipped afterwards, so `window` never sat in the
  Window prototype chain and `Object.setPrototypeOf(window, …)` threw.
  A general patch disabling immutable-prototype enforcement was considered
  and **rejected**.
- **Option E (decided 2026-12-04, advisor-confirmed)** is the settled
  construction: the global remains a `JSAPIGlobalObject` (so all existing
  NCT method-table hooks — module loader, promise-rejection tracker — stay
  intact), and a narrow entry point added to the project's existing JSC shim,
  `NCTJSCCreateRealmContext`, establishes the distinct Window prototype
  natively at construction time via the internal `resetPrototype` operation,
  before retain and before any evaluation. It returns the final
  `JSGlobalProxy` and the authoritative `EventTarget.prototype`; the managed
  side asserts the chain at construction (global === returned proxy; its
  prototype === returned `Window.prototype`; whose prototype === returned
  `EventTarget.prototype`) and requires the export — absence throws.
  Option B (amending the shim's hooks to apply to any API global) remains
  the accepted fallback, unneeded unless E reveals a new constraint.
- Realm construction must anticipate browsing contexts: browsing context,
  WindowProxy, global object, Document, JSC context, context group and
  execution owner are **never permanently identified** with one another.
  The realm factory is general, with realm-owned binding state and no
  process-global Window prototype.

## 5. Lifetimes: two garbage collectors

- Managed (C#) and native (JSC) memory are reclaimed by two different
  collectors. A wrapper holds a native handle to a managed object; when JSC
  destroys a wrapper it invokes a **finalize** callback so the handle can be
  retired exactly once.
- **Settled mechanism (the lifetime correction, landed 2026-12-04 as commit
  749da70):** JSC's documented contract is that a callback object's
  destructor invokes finalize at **every level of the class chain**. NCT had
  registered its finalize handler on every class, so objects of the five
  classes chained to the EventTarget class were finalized twice; the first
  free released a live object's handle, the slot was reallocated, and a
  page's `queueMicrotask` silently dispatched into `AbortSignal.abort`'s
  handler, which swallowed the callback. The correction:
  - finalize is registered **only on chain roots** (single class-level
    owner per managed private handle);
  - a **live allocation record** (object → handle, written at allocation
    through one centralized registration path) replaces the earlier
    address-keyed tombstone guard; a finalize retires an allocation only
    when the record names exactly the private-data value the object
    carries — address reuse is safe by construction, and the registry
    represents currently-owned resources only, never historical addresses;
  - dispatch validates the allocation record **before** dereferencing any
    managed state.
- Standing rules that came out of this:
  - Every modified native class prototype must have an **explicit lifetime
    owner** (advisor standing rule, 2026-12-04/05). Installation-time checks
    prove nothing about survival under GC pressure.
  - A disposed binding must not imply the native context never needs
    microtasks again; the invalidation call itself stands — deleting it
    reopens the stale-callback defect. Four lifetimes are distinguished:
    native context, DOM binding, document generation, queued callback.
- The certified JavaScriptCore build is identified by SHA-256
  `EB2ABB0F…DB52`. The DLL is git-ignored (not tracked); the landed code
  requires its new export and fails loudly without it.

## 6. Execution owner and committed generations

- Page JavaScript runs on a dedicated **execution owner** thread; the UI
  thread owns layout and painting. Settled pages do not execute script on
  the UI thread.
- The JS side publishes **committed generations**: complete, immutable
  document/layout states. Painters read only committed states, never
  half-mutated ones. Visual effects are part of the committed state: the
  **visual-effects plan** (filters, clips, masks) is prepared at
  committed-state publication as generation-bound data, consumed identically
  by the ordinary, snapshot and indexed painters (a 1,002-fragment
  effect-bearing page renders bit-identical bitmaps from all three).
  Effect-plan availability must never depend on an acceleration structure
  (e.g. the spatial/band index) — feature independence is distinct from
  revision-domain separation.
- The owner pump, snapshot paint and owner-input paths are **default-on**
  since the activation commit `e717167` (2026-12-04), each with an
  independent `=0` opt-out. Measured effect: a click during an 8-second
  busy callback is acknowledged in 221 ms queued (Report-6 synchronous
  baseline: 14,907 ms).

## 7. Script execution

- **Parser scripts** (in the initial HTML) are evaluated by the navigation
  pass. **Dynamic scripts** (created and inserted by page code) are handled
  by a **document-scoped script-execution coordinator owned by
  PageContext** (advisor design, accepted in full, 2026-12-04) — not a
  second module loader, transport or execution path.
  *Design: settled — PageContext-owned. Implementation: the coordinator
  currently spans PageContext and DomBindings (the coordinator itself
  sits in DomBindings); see source-map.md §4.*
  - Preparation state lives on the managed DOM side, keyed by node
    identity, so execution identity survives removal, reinsertion, cloning
    and re-wrapping. `already-started` is distinct from "succeeded".
  - The trigger is an engine-owned post-mutation notification at a
    completed-operation boundary (built at the bindings layer with an
    operation-depth counter), not MutationObserver and not raw journal
    entries.
  - Inline classic scripts execute **synchronously at insertion**;
    reentrancy is supported (the evaluation gate is a Monitor; nested
    evaluation has precedents).
  - Two queues: async-by-default (completion order) and the ordered queue
    when `async = false`; a failed script releases its ordered position.
    `document.currentScript` is a stack owned by the coordinator.
  - The module registry is persistent and realm-owned; the earlier
    `SetModuleSources`/`SetModuleAliases` clear-on-call behaviour was a
    lost-state bug under incremental dynamic registration.
    *Design: settled. Implementation: the persistent, realm-owned
    registry lands with DS3 (dynamic module scripts); it is not yet
    the behaviour of the shipped code.*
  - `HTMLScriptElement` is a genuine interface (the loader pattern is
    property assignment — `src`, `async = false` — not `setAttribute`).
- Known recorded gap (not a boot cause — see status.md): the navigation
  pass fires **no per-script `load` events** for parser-inserted classic
  scripts; Chrome fires them. Nothing on YouTube's boot path was found to
  consume that signal.

## 8. Custom elements

- A custom element's class prototype must be **established at the
  host-bridge boundary, before the constructor body runs** — Polymer-style
  constructors call inherited initializers (`this._initializeProperties()`)
  during construction. The original bridge adopted the prototype only
  after the constructor returned (29 of 31 kevlar upgrades threw inside
  their constructors for exactly this reason).
- Elements parsed from HTML carry light-DOM children that constructor-time
  template machinery reads; bare `createElement` elements do not. Parse and
  create are therefore different test conditions, and fixtures must
  discriminate them (§141 pins the parsed condition).
- Upgrade failure semantics match Chrome (measured first): a constructor
  returning a different object, or a primitive, fails the upgrade silently
  — element uncustomized, no lifecycle callbacks.
- Template content is **inert**: scripts do not execute, no layout
  fragments are generated, no upgrades occur while content is inert;
  elements entering a connected context from inert content get an upgrade
  pass on insertion.

## 9. Shadow DOM and slots

- A host element may carry a **shadow tree**; the page's light-DOM children
  are **distributed** into the shadow tree's **slots**. The rendered tree
  (composed/flattened tree) is a derived structure — neither the DOM tree
  nor the shadow tree.
- **Settled design (B0, 2026-12-04):** slot assignment is **document-owned
  derived state**, implementing the DOM Standard's assignment/flattening
  algorithms directly; it is observable through the DOM APIs
  (`assignedNodes()`, `assignedElements()`, `assignedSlot`) **independent
  of layout** — never a side effect of box generation, and never
  implemented by physically reparenting DOM nodes. Automatic named/default
  assignment first; manual assignment is accommodated in the architecture.
  Recomputation is per-shadow-root, scoped by relevant mutations.
- Distinct traversals are kept distinct: DOM parentage, shadow,
  assignment, flattened, box ancestry, event path. Flattened/rendering
  ancestry is served by an **engine-owned traversal service**, not by
  extending `EffectiveChildren` (a box-generation enumeration).
- Cascade staging: B1 assignment + rendering relationships → B2
  inheritance + scoped cascade → B3 rendering integration. `slotchange`
  rides the microtask/MutationObserver foundation, exactly-once per batch.
  Distribution correctness must hold with the spatial index on, off, and
  below its threshold.
- YouTube **force-enables ShadyDOM** (`window.ShadyDOM = {force: true}`):
  on YouTube, distribution is performed by the polyfill in JavaScript, not
  by native shadow DOM. Native distribution is still required — for pages
  that do not force the emulation, and because the layout-compare schema
  assumes a composed tree. There is no ShadyDOM detection or special-casing
  anywhere in the browser.

## 10. The measurement contract

Rendering parity is defined as **layout-box parity against headless
Chrome**, measured through the headless flags (`--layout`,
`--chrome-layout`, `--layout-compare`; record:
`tasks-lists/layout-compare.md`). The contract, as rebuilt by the audit
landed 2026-12-04 (`6dcb8e0`):

- Geometry is compared **like-for-like** in labelled categories: layout
  border boxes (primary) and transformed client bounds are separate
  categories and are never compared against each other. (The pre-audit
  comparator compared Chrome's transformed client bounds against NCT's
  untransformed fragment boxes.)
- No element cap (the pre-audit comparator silently compared a
  2,000-element prefix of larger pages).
- Effective viewport and device scale factor are enforced; a mismatch is
  an **invalid** verdict, not a footnote (the pre-audit comparator reported
  `viewportMatch: true` while a classic-scrollbar difference offset every
  box by 15 px).
- Three settle modes (load / stable / marker). A settle timeout yields
  **incomplete**, never a parity verdict.
- Strict parsing: malformed records are counted and listed, never
  zero-filled.
- NCT capture is one **committed generation**, version-checked (the
  pre-audit capture read document and layout in separate reads and could
  tear mid-walk).
- Verdict ladder, with distinct exit codes: pass, mismatch, partial,
  invalid, incomplete, incomparable.
- Element correspondence is staged (strong / structural / semantic /
  ambiguous / missing); geometry is never the primary matcher; frame scope
  is an explicit component of element identity.
- Chrome CDP `DOMSnapshot` was evaluated as a geometry source and
  **refuted by probe evidence** (its bounds are the client-rect category;
  its tree is the composed tree — a different identity space).
- The adversarial acceptance suite for the comparator passes 20/20.

## 11. The two YouTube builds

YouTube serves **two different application builds** under the same pinned
user agent, per request: **kevlar** and **base** (`base_module_set`).
Behaviour correlates perfectly with the build. Consequences, recorded as
knowledge findings:

- Single-run comparisons across builds are invalid. Metrics are kept
  per-build, with served-build identification.
- The two builds have different first blockers (kevlar: constructor-time
  prototype visibility; base: the loader's initialization gate — see
  status.md).
- Serving is not controllable from the client: on 2026-12-05 YouTube
  served kevlar ~200 consecutive times, so no base capture existed for
  traced replay.

## 12. Method

- **Capability ledger** (`tasks-lists/youtube-capability-programme.md`):
  every capability carries fields — capability, observed use, existing
  implementation (present / partial / absent / unverified), first causal
  failure, dependencies, architecture, standards reference, WPT coverage,
  application verification, remaining limitations. A capability is
  promoted to active implementation only on observed evidence or
  architectural dependency.
- **Engineering discipline** (standing, regardless of who supplies the
  tasks): fixture first, per-slice gates (Checks + ParityChecks, in the
  default regime and the opt-out regimes), delete on evidence, not-built
  lists recorded, separate activation commits, pushes batched and landed
  with exact-tree re-verification.
- **Advisor model** (user decisions, 2026-12-04): the advisor (a ChatGPT
  conversation with GitHub repo access) is an engineering **colleague**
  under a **dynamic consultation** model — not a mechanical
  report→ruling loop and not the source of the task list. Consultation is
  **proportionate**: no design implication → noted in the normal
  after-work update and the fix proceeds; small implication → brief
  exchange, decide, build; real design implication or cluster-opening
  blocker → full design discussion **before** building. After every big
  piece of work the advisor is informed so it can respond. The user
  remains the principal; out-of-scope or destructive directions are
  surfaced to the user first.
- **Programme goal** (user directive, 2026-12-04): work with the advisor
  to build out Tier 3 into main and add the capabilities and design for
  NCT Browser to load YouTube with rendering parity; scope widened the
  same day to **all features YouTube exercises, through proper design,
  with Tier 3 as the foundation** — iframes and embedded content in scope;
  media/playback capabilities enter the inventory (implementation order
  deferrable). The user is hands-off on this programme (2026-12-04):
  decisions are made and recorded by the agent, surfacing only genuine
  blockers, contradicting evidence, or destructive/out-of-scope steps.

## 13. External component sourcing

- NCT retains ownership of its defining browser architecture — the
  document model, bindings, guideline layout engine, rendering
  architecture, execution ownership, browsing-context model, and
  web-platform security semantics — and adopts mature specialist
  machinery through controlled integration boundaries (database
  storage, media processing, codecs, real-time communications,
  graphics acceleration) rather than reproducing it.
- Working components are retained; **JavaScriptCore remains the
  settled JavaScript engine** (user fixed point, 2026-12-05).
- Candidates, adoption decisions, upstream evidence, and integration
  mappings are maintained in `components/` (policy and index:
  `components/README.md`). A prospective record there does **not**
  establish adoption, and adoption of a component does not establish
  that the corresponding capability is implemented — capability state
  lives in the ledger.

# NCT Browser — source map (implementation and ownership)

Where the settled architecture (facts.md) currently lives in the code: per
subsystem, the main files and classes, the owning layer, key dependencies,
and what must not cross the boundary.

**Maintainer rule:** update this file when an implementation boundary
changes — an extraction, a migration, or an architectural landing. Routine
bug fixes need no update unless ownership or entry points change. Symbol
names are preferred over line numbers; paths are relative to the
nct-browser repo root unless stated.

## 1. Realm construction

- **Files/classes:** `JavaScriptCoreEngine.cs` (managed side); the JSC shim
  patch `tools/javascriptcore/module-shim.patch`; the native entry point
  `NCTJSCCreateRealmContext`, added in the JSC source at
  `Source/JavaScriptCore/API/JSAPIGlobalObject.cpp` (the only JSC source
  change in the certified build).
- **Owning layer:** the engine binding, over the native shim.
- **Key dependencies:** the certified JavaScriptCore build (see
  verification.md); the managed side asserts the constructed chain at
  construction (global === returned proxy; its prototype === returned
  `Window.prototype`; whose prototype === returned
  `EventTarget.prototype`) and throws if the export is absent.
- **Boundary:** the global remains a `JSAPIGlobalObject` so the existing
  method-table hooks (module loader, promise-rejection tracker) stay
  intact. Browsing context, WindowProxy, global object, Document, JSC
  context, context group and execution owner are never permanently
  identified with one another; the realm factory is general, with
  realm-owned binding state and no process-global Window prototype.
  Option B (amending the shim hooks for any API global) is the accepted
  fallback and remains unneeded.
- **Component sourcing:** JavaScriptCore is an adopted component —
  `components/existing-components.md`.

## 2. DOM bindings

- **Files/classes:** `DomBindings.cs` — wrapper identity (one wrapper per
  DOM node), prototype descriptors, brand/receiver validation, and the
  managed operations the descriptors dispatch to.
- **Owning layer:** the bindings layer, between JavaScriptCore and the
  managed DOM.
- **Key dependencies:** realm construction (§1) for the interface
  prototype roots; the native lifetime rules (§3); BrowserDocument (§6)
  for the managed nodes behind the wrappers.
- **Boundary:** dispatch order is fixed — real prototype lookup → the
  prototype's native function/accessor → receiver validation → the
  managed operation. Brand validation is independent of prototype
  inheritance. Managed implementations sit behind the descriptors;
  page-visible exposure happens only through genuine interface
  prototypes. Known debt: the shared wrapper historically exposed
  `Element` methods on non-Element wrappers (interface-exposure /
  receiver-brand coherence, facts.md §3).
- **Component sourcing:** value serialization/transfer for bindings
  (IndexedDB exposure, messaging) is the subject of a prospective
  investigation — `components/structured-clone.md`.

## 3. Native lifetime

- **Files/classes:** the native class creation and finalize path used by
  `DomBindings.cs` / `JavaScriptCoreEngine.cs` (`OnFinalize`, the shared
  finalize handler for private-data classes); the **live allocation
  record** (object → handle, written at allocation through one
  centralized registration path); `JSValueProtect` at install /
  unprotect in `Dispose` where handles are held across calls.
- **Owning layer:** the bindings/native-lifetime layer.
- **Key dependencies:** JSC's documented finalize contract — a callback
  object's destructor invokes finalize at **every level of the class
  chain**.
- **Boundary:** finalize is registered **only on chain roots** (a single
  class-level owner per managed private handle); a finalize retires an
  allocation only when the live record names exactly the private-data
  value the object carries; dispatch validates the allocation record
  **before** dereferencing managed state. Every modified native class
  prototype has an **explicit lifetime owner**. Address-keyed historical
  records (the retired tombstone approach) must not come back: the
  registry represents currently-owned resources only.

## 4. Script execution

- **Files/classes:** the script-execution coordinator — **currently in
  `DomBindings.cs`** (preparation state keyed by node identity, the two
  scheduling queues, the coordinator-owned `currentScript` stack);
  `BrowserPageView.cs` (the navigation pass, which evaluates parser
  scripts via `ExecuteSource`; the view's `PageNetworkBridge`);
  `IPageNetworkBridge.cs` (`FetchClassicScript` for external classic
  scripts, riding the checked fetch — §10).
- **Owning layer:** **intended owner: PageContext** (settled design,
  facts.md §7). **Current implementation spans PageContext and
  DomBindings** — the coordinator itself sits in DomBindings. This is
  the known intended-vs-current placement gap; it is recorded here
  rather than smoothed over.
- **Key dependencies:** the engine-owned post-mutation trigger at
  completed-operation boundaries (bindings layer, operation-depth
  counter); the checked fetch path (§10); the execution owner (§5) as
  the only task-pumping authority — fetch completions are posted to the
  engine task queue, never evaluated from a continuation thread.
- **Boundary:** no second module loader, transport or execution path.
  Preparation keeps fetch outcome and evaluation outcome as separate
  fields; retirement is identity-based (state instance + node wrapper
  must still resolve), and a retired completion still releases its
  ordered-queue position.

## 5. Execution ownership

- **Files/classes:** `JsExecutionOwner.cs`; the ownership state machine
  (Uncreated → Creating → PendingTransfer → Claimed → Retiring →
  Retired) held authoritatively in `PageContext` under a lock, mirrored
  by the owner.
- **Owning layer:** PageContext / the page pipeline.
- **Key dependencies:** realm construction (§1) — the owner runs the
  realm's tasks; committed-state publication, which painters consume.
- **Boundary:** page JavaScript executes on the owner thread, never on
  the UI thread for settled pages. There is one task-pumping authority
  per page context; no competing pump thread and no nested settle loop.
  Painters read only **committed generations**, never half-mutated
  state. Child frames carry no engine/owner path of their own — they
  inherit the parent's execution boundary (per the browsing-context
  inventory; real child realms are future work).
- **Component sourcing:** worker messaging and cross-realm transfer
  will consume the outcome of the prospective structured-clone
  investigation — `components/structured-clone.md`.

## 6. Mutation handling

- **Files/classes:** `BrowserDocument` — the managed document façade
  owning creation/insert/remove/move and publishing a **mutation
  journal** (kind, node, old/new parent + index; façade-built, with
  stable never-reused node ids); binding subscriptions in
  `DomBindings.cs`.
- **Owning layer:** the browser layer, over the generic tree.
- **Key dependencies:** the bindings (§2) consume journal/subscription
  notifications for reactions and script triggers; style/layout consume
  the browser-owned mutation version (non-structural changes advance the
  browser version and invalidate style/layout without advancing the
  generic tree's structural version).
- **Boundary:** callers never mutate the tree directly — all changes go
  through the façade. The invalidator is a **synchronous mutation
  subscriber**, never a journal poller (settled by probe in the B0
  work: the journal scopes every live mutation class without a document
  scan). Detached subtrees stay intact and traversable from their own
  root but invisible to document-level traversal; `ReleaseDetached` is
  final.

## 7. Layout

- **Files/classes:** the **nct-layout-engine** submodule (separate repo,
  `noctivagous/nct-layout-engine`): the cascade (`Cascade.cs`), box
  generation, and the guideline-based geometry (every positioning
  decision is an attachment of UI edges to named guidelines).
- **Owning layer:** the engine; the browser consumes it.
- **Key dependencies:** BrowserDocument (§6) supplies the data tree;
  committed generations (§5) carry layout results to painting.
- **Boundary:** the DOM is a data tree, never a tree of UI controls.
  Engine changes land in the engine repo and are consumed through the
  submodule pin; the browser does not fork engine behaviour locally.
- **Component sourcing:** lexbor (parsing) and the engine itself are
  recorded in `components/existing-components.md`; Stylo is a deferred
  alternative for the cascade — index entry in
  `components/README.md`.

## 8. Painting

- **Files/classes:** the browser rendering path — the fragment painter,
  committed-state publication, the generation-bound **visual-effects
  plan** (filters, clips, masks), and the fragment index
  (`NCT_FRAG_INDEX`, default-on with `=0` opt-out).
- **Owning layer:** the browser rendering layer, over SkiaSharp.
- **Key dependencies:** committed generations (§5); layout (§7).
- **Boundary:** the ordinary, snapshot and indexed painters consume the
  **same** committed state, including the effects plan — effect-plan
  availability never depends on the fragment index or any other
  acceleration structure (the §121 correction established this the hard
  way: the one failure was a harness assertion, not the plan).
  Snapshot paint reads a committed generation, not live document state.
- **Component sourcing:** Skia is an adopted component —
  `components/existing-components.md`. WebRender (deferred alternative
  backend) and ANGLE (prospective WebGL candidate) are index entries
  in `components/README.md`; both are prospective — neither is part of
  the current painting path.

## 9. Layout comparison

- **Files/classes:** the headless capture/compare tooling behind the
  `--layout`, `--chrome-layout` and `--layout-compare` flags; the
  measurement record is `tasks-lists/layout-compare.md`.
- **Owning layer:** tooling, outside the page pipeline.
- **Key dependencies:** committed-generation capture (§5/§8) on the NCT
  side; headless Chrome (Chrome for Testing) as the reference.
- **Boundary:** geometry is compared like-for-like in labelled
  categories (layout border boxes primary; transformed client bounds a
  separate category); correspondence is staged (strong / structural /
  semantic / ambiguous / missing) and geometry is never the primary
  matcher; verdicts come from the verdict ladder (pass, mismatch,
  partial, invalid, incomplete, incomparable) with distinct exit codes.
  Chrome CDP `DOMSnapshot` is not a geometry source (evaluated and
  refuted by probe evidence).

## 10. Security / resource policy

- **Files/classes:** `IPageNetworkBridge.cs` / the view's
  `PageNetworkBridge` (`BrowserPageView.cs`); the checked transport —
  `FetchCheckedForContextAsync` → `PageFetcher.FetchCheckedAsync`;
  `PageNetworkPolicy` and `PageOrigin`, composed in the checked
  transport's per-hop callback; the private-network **address gate**
  (checked before each hop is sent).
- **Owning layer:** the browser's network/policy layer; the bindings
  reach the network only through the bridge.
- **Key dependencies:** the page context's capability grants and origin;
  the script coordinator (§4) consumes the checked fetch for external
  classic scripts.
- **Boundary:** every checked fetch re-runs policy (capability ∧
  scheme/mixed-content ∧ origin) **per hop, before send**, including
  every redirect target; the address gate runs before a hop is sent, so
  private-network targets are never addressed by an ungranted page.
  Denials fail closed and are delivered through the page task queue —
  no late results reach a disposed or superseded page. Classic scripts
  are not CORS-gated; script-facing `fetch()` rules are recorded in the
  capability ledger.
- **Component sourcing:** where an external component would handle
  resources, this boundary governs — see the prospective media record,
  `components/gstreamer-media.md` (NCT fetches through the checked
  transport and supplies bytes; external machinery is never handed a
  page URL to fetch itself).

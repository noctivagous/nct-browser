> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 29 / PARTIAL 24 / OPEN 2 / SUPERSEDED 0 / UNVERIFIED 0 (of 55 entries).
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

# Web platform API compatibility programme

This is the inventory and implementation queue for browser APIs used by websites. It complements the [priority backlog](browser-priority-backlog.md), which sets the order across safety, responsiveness, rendering and platform work. Detailed module, scheduling and responsiveness work stays in [module scripts](javascript-module-scripts.md), [page work scheduler](page-work-scheduler.md) and [responsiveness](responsiveness.md). Unchecked tasks are not claims that a feature is absent.

Before each slice, inspect the current source, pinned engine, working trees, active JavaScriptCore rebuild and latest evidence. Record the implementation and its limits, the first causal site failure or controlled fixture, dependencies, lifecycle and security requirements, reference-browser behavior, regression results and remaining gaps. Mark capabilities present, partial or verified with supporting evidence. Preserve other ongoing changes.

## 0. Establish evidence and architecture

- [ ] Inventory existing JS bindings, DOM and event interfaces, host bridges, page lifecycle and native runtime capabilities. Record paths, supported behavior and gaps; reconcile older task lists with current code.
- [ ] Choose representative sites and controlled local applications; record source and build provenance, viewport, logs, first causal failures and resource conditions. Compare equivalent state with a reference browser.
- [ ] Define the ownership and lifetime of a page realm and its host services. Keep JavaScriptCore language and native module execution in the runtime; expose browser APIs through page-owned bindings in the same realm.
- [ ] Reconcile the existing event loop, scheduler and microtask checkpoints before adding APIs. Define ordering, cancellation, exception handling, navigation replacement and shutdown across callbacks.
- [ ] Record decisions that change boundaries, ownership or contracts in [architecture](../docs/ARCHITECTURE.md); identify whether each slice needs an architecture decision before implementation. Do not add a new subsystem without demonstrated need.

## 1. Window and basic utilities

- [x] Investigate Tom's Hardware's observed `self`, `atob`, `Element`, `performance.mark` and secure-crypto failures in causal order. Reproduce each against the current build; distinguish primary failures from downstream exceptions.
- [x] Implement and verify `window`, `self`, `globalThis` and related global identity and property behavior for a page realm.
- [x] Implement and verify `atob` and `btoa`, including byte-string rules, invalid input and errors; audit text encoding and decoding needs separately.
- [x] Provide `crypto.getRandomValues()` and `crypto.randomUUID()` through a secure operating-system random source, with type, size and secure-context behavior verified. Never substitute `Math.random()`.
- [x] Extend `performance` with the timing and mark/measure operations needed by observed sites, including bounded entry storage and time origins.
- [ ] Audit timers, cancellation and `requestAnimationFrame` ordering and throttling against the existing scheduler, page visibility and navigation teardown.

## 2. DOM, interfaces and events

- [ ] Audit and implement the `EventTarget`, `Node`, `Element`, `HTMLElement`, `Document` and relevant event interface hierarchy. Preserve wrapper identity, prototype relationships, `instanceof` and cross-realm rules.
- [ ] Expand document and element creation, lookup, selectors, attributes, collections, tree mutations and common convenience methods based on reduced failures. Cover live versus snapshot collections and detached nodes.
- [x] Verify event creation, propagation, capture and bubbling, listener options, cancellation, focus, input and exception behavior. Cover reentrancy and teardown.
- [x] Reconcile MutationObserver behavior with the mutation journal and microtask ordering; cover records, subtree options, batching and disconnect.

## 3. Navigation, URLs and application state

- [ ] Audit location, URL and URLSearchParams behavior and implement demonstrated gaps, including encoding, relative resolution, fragments and origin rules.
- [x] Implement page-visible history and session-history state: `pushState`, `replaceState`, back/forward, `popstate`, hash navigation and navigation replacement. Define browsing-context ownership and state cloning.
- [ ] Verify localStorage, sessionStorage and storage events across origins and views, including persistence, quota, privacy and page teardown.

## 4. Networking and data

- [ ] Audit Fetch, Request, Response, Headers, body consumption, credentials, CORS, redirects and AbortSignal against current code and controlled multi-origin cases. Verify each redirect hop and response exposure.
- [x] Add demonstrated XMLHttpRequest behavior with event ordering, abort, response types, credentials and the same network policy boundaries.
- [x] Stage Blob, File, FormData, ArrayBuffer and text encoding support needed by requests and responses; specify ownership, limits and conversion rules. — Blob and text encoding landed in slice 4a (below); File and FormData remain staged with XMLHttpRequest in slice 4b.
- [x] Preserve private-network checks, origin isolation, cookie policy, resource limits and cancellation across all transports. Test allowed and denied cases without weakening existing gates.

## 5. Script lifecycle and scheduling

- [ ] Verify classic, async, defer and native module fetch/evaluation ordering, readiness events, dynamic insertion and errors. Track module graph and redirect work in [module scripts](javascript-module-scripts.md).
- [ ] Make long waits and active script execution observable and cancellable where supported; investigate interruption and renderer process isolation for non-cooperative scripts. Track observed stalls in [responsiveness](responsiveness.md).
- [x] Verify task and microtask ordering across promises, timers, observers, networking and lifecycle events with navigation replacement and page teardown.

## 6. Layout-aware APIs

- [ ] Audit geometry, `getBoundingClientRect`, computed style, viewport, scrolling and `matchMedia` against coherent layout snapshots and observed application needs.
- [x] Implement ResizeObserver and IntersectionObserver in measured slices, with correct delivery timing, invalidation, batching and teardown.
- [ ] Prevent uncontrolled repeated layout from API reads; define ownership, snapshot validity and safe fallback through the existing page work model.

## 7. Frames and messaging

- [ ] Reconcile the existing iframe pilot with browsing-context ownership, same-origin and cross-origin isolation, sandboxing, navigation, resource limits and teardown.
- [ ] Stage `frames`, `parent`, `contentWindow`, `contentDocument` and `postMessage` with origin checks, structured cloning and correct event delivery. Use controlled same-origin and cross-origin fixtures.
- [ ] Align frame authority and lifecycle with the renderer process-isolation design before exposing cross-origin access.

## 8. Components and background work

- [ ] Audit custom elements and Shadow DOM needs, then stage registration, upgrade, lifecycle, slots, style and event boundaries, focus and accessibility.
- [ ] Define and pilot dedicated workers with separate realms, origin policy, structured messaging, scheduling, termination and resource limits; stage module workers separately.

## 9. Rich content and offline applications

- [ ] Audit Canvas 2D and prioritize missing operations, backing-store lifetime, origin cleanliness and readback limits from real fixtures.
- [ ] Scope media playback, codecs and controls separately from streaming, Media Source Extensions and protected media.
- [ ] Prioritize WebSockets, IndexedDB, service workers and caching against site evidence; define origin, persistence, quota, permissions and lifecycle before exposing each capability.

## Per-slice completion

- [ ] Record the standard, source/build revisions, current support, causal failure and a reduced reproducible case.
- [ ] Define ownership, lifetime, cancellation, event ordering, security, limits and whether the change needs an architecture decision.
- [ ] Verify normal, failure and teardown behavior with focused regressions, relevant WPT where practical and a reference browser. Record commands, skipped cases and actual results.
- [ ] Re-run the affected site and report newly exposed failures without claiming full compatibility from a single page or screenshot. Update this inventory and relevant detailed lists.

## Programme record — slice 1: window and basic utilities (2026-12-02)

Baseline: browser `3742717` (scrolling milestone), engine `6087b4f`, custom JavaScriptCore shim v2. Inventory first, per the standing rule: `window` and `performance.now`/`timeOrigin` existed; `self`, `atob`/`btoa`, `crypto`, `performance.mark`/`measure` and every interface constructor (`Node`, `Element`, `HTMLElement`, `Document`, `Event`, `CustomEvent`, `EventTarget`) were absent — the observed Tom's Hardware and NVIDIA first failures, in that causal order.

Implemented in `DomBindings.cs`:

- `self` aliases the global object; `globalThis` is JavaScriptCore's own.
- `atob`/`btoa` with the HTML forgiving-base64 rules (whitespace stripped, missing padding supplied, byte-string semantics, `InvalidCharacterError` by name).
- `crypto.getRandomValues` (OS randomness via `RandomNumberGenerator`, integer typed arrays only, 65,536-byte quota as `QuotaExceededError`), `crypto.randomUUID` (v4 shape), and `crypto.subtle.digest` for the SHA family resolving with a real ArrayBuffer. No secure-context gating: the surface is exposed on every page context, matching how localStorage is treated today; gating is a §0/§3 policy decision, not made here.
- `performance.mark`/`measure`/`clearMarks`/`clearMeasures`/`getEntries`/`getEntriesByType`/`getEntriesByName` over a bounded store (1,000 entries, oldest dropped); unknown-mark measures throw `SyntaxError`, as do negative mark times.
- The interface constructors as real JavaScript functions (see the measured findings below), with `instanceof` answered by `Symbol.hasInstance` from the wrapper's private data: elements in an SVG subtree are `Element` but not `HTMLElement`; constructed events carry an is-custom flag so `Event`/`CustomEvent` discriminate. `dispatchEvent` on elements and the document dispatches constructed events honoring `bubbles`, and returns false when a cancelable event was prevented.
- Three JavaScriptCore behaviours measured on this build, each found by a Checks probe, not assumed: (1) `JSObjectSetPrototype` on a class object drops the class's static function table — `document.createElement` and `document.addEventListener` read as undefined afterwards while callback-backed values (`document.body`) survive; this is why `instanceof` goes through `Symbol.hasInstance` instead of the prototype chain. (2) The `JSObjectGetTypedArrayBytesPtr`/`JSObjectGetArrayBufferBytesPtr` out-parameters read length 0; lengths come from the dedicated `JSObjectGetTypedArrayByteLength`/`JSObjectGetArrayBufferByteLength` functions. (3) `JSObjectMakeConstructor` objects report `typeof` "object", so the interface constructors are evaluated one-line functions (illegal ones throw `TypeError: Illegal constructor`; the event ones return the object a host bridge builds with the event class).

Tests: Checks §83 (28 assertions) covers identity, base64 round-trips and error names, randomness fill/quota/type rejection, the SHA-256 "abc" vector, mark/measure/entries/clearing, constructor existence, the `instanceof` matrix, and constructed-event dispatch (bubbling with detail, preventDefault return, non-bubbling containment). Full gate after the slice: Checks §§1–83, 834 ok / 0 failed.

Remaining gaps recorded, not claimed: prototype relationships are nominal (`Object.getPrototypeOf` on a wrapper does not return the interface prototypes; page-side prototype extension of `Element.prototype` does not reach wrappers); `TextEncoder`/`TextDecoder` absent (§4 staging); `performance` has no navigation/resource timing entries, entry `detail`, or `toJSON`; `crypto.subtle` is digest-only; events have no capture phase, listener options, `stopImmediatePropagation`, `timeStamp` or `composedPath` (§2 continues); the §1 timers/`requestAnimationFrame` audit is not done.

## Programme record — slice 2: event phases, listener options, MutationObserver reentrancy (2026-12-02)

Implemented in `DomBindings.cs`:

- Listener registrations now carry capture and once (`ListenerEntry`); `addEventListener`/`removeEventListener` parse the options argument in both forms (boolean capture, or `{capture, once, passive}` — passive accepted, no effect in this subset) on elements, the document and the window bucket. Registration dedups on (function, capture); removal matches on the same pair.
- Dispatch is phased: capture from the root to the target's parent, target (all listeners in registration order), bubble back up. Capture runs even for non-bubbling events, as in browsers; only the bubble phase honors `bubbles`. Internal dispatches keep their always-bubble behavior. `stopPropagation` now leaves the current node's remaining listeners alone (the previous loop stopped them too — a deviation the new Checks pin against); `stopImmediatePropagation` and the `eventPhase` getter (1/2/3, reset to 0 after dispatch) are new. once listeners are removed before they run, so a re-entrant dispatch cannot re-enter them.
- The MutationObserver fixtures the priority programme's P2 left uncovered are now covered: a callback that mutates again is delivered a second batch in order, and a disconnected observer stays silent. (Records, subtree options and batching were §69.)

Tests: Checks §84 (11 assertions) pins the phase order and `eventPhase` values, capture for non-bubbling events, both stop semantics, once, capture-aware removal, dedup, and the two MutationObserver fixtures. Full gate after the slice: Checks §§1–84, 845 ok / 0 failed.

Remaining gaps recorded: no focus/blur or input-event specific behavior beyond the generic dispatch; listener exception reporting still collects into `DispatchErrors` without a page-visible error event; `composedPath()` and capture-phase delivery to window listeners are absent (window listeners remain a separate bucket fired by the pipeline, not a path step); transient registered observers (removed-node observation) remain out of scope, as recorded in §69.

## Programme record — slice 3: session history (2026-12-02)

Ownership (the joint model the priority programme's P6 audit required before any pushState work): the VIEW owns the session-history list for its browsing context, because it outlives every document realm. Entries carry URL, state, and the generation of the document that created them; cross-document entries append at publish (forward entries truncated, as in browsers), pushState entries share the current generation. The shell's own URL list is deleted — its back/forward buttons now call the view's traversal and its address bar follows the view's HistoryChanged event, so script-initiated and pushState navigations are reflected too (the old shell list silently missed both).

Implemented:

- Bindings: a `history` object (`length`, `state`, `scrollRestoration` accepted with no scroll behavior, `pushState`/`replaceState`/`back`/`forward`/`go`; `go(0)` reloads through the normal navigation path). State is serialized with the realm's own `JSON.stringify` and stored as text — the structured-clone subset for this browser: JSON-shaped values round-trip exactly, `undefined` stores as null, cyclic or BigInt state raises `DataCloneError`, functions and symbols drop per JSON rules. Cross-origin (or unresolvable) state URLs raise `SecurityError`; the document URL itself (`PageContext.Uri`) follows the current entry, so `location`, fetch base resolution and the shell all read the traversed/pushed URL.
- View: in-place traversal for same-generation targets (index move, URL update, popstate queued on the page's task queue, hashchange when the fragment moved); cross-generation traversal reloads through the pipeline and, once the restored document's scripts and lifecycle events have run, fires popstate with the entry's state (and hashchange on a fragment move). A restore is bound to the next publish by a serial, so a superseding navigation cannot consume it; a failed traversal navigation clears the pending restore.
- popstate/hashchange are window events whose payload (`state`, `oldURL`/`newURL`) is set as own properties on the event object at dispatch.

Tests: Checks §85 (14 assertions): entry/state basics, SecurityError and DataCloneError by name, replaceState, in-place back/forward/go with popstate state, out-of-range no-op, forward truncation, hashchange on fragment traversal, cross-document append, and cross-document traversal restoring state into the reloaded document (observed through localStorage, which outlives the realm). Full gate after the slice: Checks §§1–85, 859 ok / 0 failed; the App (shell changes) builds clean.

Remaining gaps recorded: no scroll-position restoration (`scrollRestoration` is a stored string only); state is the JSON subset, not full structured clone (no Date/Map/Set/Blob/ArrayBuffer states, no identity preservation); a traversal that crosses several entries reloads the target document directly rather than stepping; `history` traversal initiated while a navigation is building is not queued against it.

## Programme record — slice 4a: TextEncoder/TextDecoder and Blob (2026-12-02)

Implemented in `DomBindings.cs` (constructors are evaluated functions, per the slice-1 finding):

- `TextEncoder` (UTF-8 only, as the standard requires) and `TextDecoder` for the UTF-8 labels and the Latin1 family of labels (decoded as ISO-8859-1; the standard maps them to windows-1252 — the 0x80–0x9F range differs and is recorded as a gap). Unknown labels throw `RangeError` from the constructor; `fatal: true` decoding throws `TypeError` on invalid sequences; the UTF-8 BOM is stripped unless `ignoreBOM` (stripped by hand — .NET's `GetPreamble` only returns it for emit-BOM instances). `decode` accepts typed arrays, ArrayBuffers and DataView-shaped objects; buffer-source lengths come from the dedicated ByteLength functions (slice 1's measured quirk), shared now through one `BytesFromBufferSource` helper.
- `Blob`: parts accept strings (UTF-8), buffer sources and other Blobs; the type is lowercased and dropped unless printable ASCII. `size`/`type`, `slice` with the standard clamping, and promise `text()`/`arrayBuffer()` readbacks (the arrayBuffer is a real ArrayBuffer over a CRT-owned copy, the digest path's ownership pattern). Blobs are realm objects whose state (bytes + type) lives in their private data — no registry, no cross-realm handles.

Tests: Checks §86 (12 assertions): constructor shapes, UTF-8 round-trip, label normalization, RangeError/TypeError names, BOM both ways, the §83 digest tie-in now written the way a page writes it (`subtle.digest` over `TextEncoder` output, known vector), Blob assembly/type/slice/readbacks, Blob-in-Blob. Full gate after the slice: Checks §§1–86, 871 ok / 0 failed.

Remaining gaps recorded: `TextEncoder.encodeInto` and streaming decode (`{stream: true}`) absent; decoder labels beyond UTF-8/Latin1 absent (no UTF-16); windows-1252's printable range for 0x80–0x9F not reproduced; `File` is not yet distinct from Blob (no name/lastModified); Blob URLs (`URL.createObjectURL`) not yet provided.

## Programme record — slice 4b: XMLHttpRequest and FormData (2026-12-02)

Implemented in `DomBindings.cs`:

- `XMLHttpRequest` over the same `IPageNetworkBridge` as fetch(), so the capability grant, per-hop policy checks, CORS (including preflight), redirect rules and the private-network gate apply unchanged — §4's transport-preservation box is satisfied by construction and exercised by the failure fixture. The classic surface: `open`/`setRequestHeader` (duplicate headers combine)/`send`/`abort`, `readyState` with the constants on constructor and instance, `status`/`statusText` (reason phrases from a built-in table), `responseText`, `response` for responseType text/json/arraybuffer/blob (document → null), `getResponseHeader`/`getAllResponseHeaders` (set-cookie excluded, names lowercased and sorted), handler properties (`onload`, `onerror`, …) alongside `addEventListener` listeners, `withCredentials` mapped to the fetch credentials modes, and `timeout` enforced on the page's task scheduler (a late completion is discarded by generation, the fetch-abort pattern). Because the transport completes once with the full body, the completion walks readyState 2 → 3 → 4 and fires one progress event with the real length; `loadstart` fires at send. Synchronous XHR is refused with `InvalidAccessError` rather than emulated, and state errors are `InvalidStateError` by name.
- `FormData`: the entry list (`append`/`set`/`get`/`getAll`/`has`/`delete`; file entries keep their filename for encoding but read back as Blob) and multipart encoding with a per-send boundary. fetch() bodies now also accept Blob, FormData and buffer sources alongside strings (previously strings only), with the body's content type supplied by the part or the multipart header unless the author set one.

Tests: Checks §87 (16 assertions): constructor/constants, both named refusals, the exact `rs1,rs2,rs3,rs4,load,loadend` sequence, status/header reads, json responseType + the responseText refusal, multipart field/file encoding observed at the transport, FormData entry operations, the error → loadend sequence with status 0, and abort settling an in-flight request. Full gate after the slice: Checks §§1–87, 887 ok / 0 failed. One fixture lesson recorded: script requests enter through `FetchForScriptRequestAsync`, whose base implementation is the real HTTP loop — stub transports must override it (or `FetchForScriptAsync`), never just `FetchAsync`.

Remaining gaps recorded: no streaming (progress is a single event; `responseText` is empty until done); XHR upload events and `overrideMimeType` absent; event objects for XHR carry no `target` (the EventState target is node-shaped); FormData has no iterators (`entries`/`keys`/`values`/`forEach`, `Symbol.iterator`) and cannot be built from a form element; multipart names are written raw (no quote/newline escaping); the fetch audit box (§4 first box) remains open beyond the body-type extension.

## Programme record — slice 5: geometry and layout observers (2026-12-02)

The §6 audit found a plain absence first: `getBoundingClientRect` did not exist at all (offset sizes did, through the layout bridge). Implemented:

- The layout bridge gained the element's border-box rect in document coordinates (the fragment union the offset sizes already used) and the viewport rect; the view now tracks the shell's scroll offset (`SetScrollOffset`, fed from the shell's Scrolled handler next to the sticky-surface work) and queues a layout notification on the page's task queue after every new layout and every scroll change.
- `getBoundingClientRect`/`getClientRects` (plain rect objects; no DOMRect constructor yet), and `innerWidth`/`innerHeight`/`scrollX`/`scrollY`/`pageXOffset`/`pageYOffset` as natively defined accessors on the global object, the window.location pattern, so they cannot go stale.
- `IntersectionObserver`: viewport or element roots, `rootMargin` in px and %, thresholds with delivery only when the crossed-threshold bucket changes (the spec rule — a ratio move inside one bucket does not deliver), entries with target/boundingClientRect/rootBounds/intersectionRect/isIntersecting/intersectionRatio/time. `ResizeObserver`: border-box sizes with contentRect and borderBoxSize/contentBoxSize (content box reads as the border box in this subset — the fragment union does not separate padding). Both deliver the initial observation, batch per notification, and honor unobserve/disconnect; delivery reads only the published snapshot, so observer reads never force a layout.

Tests: Checks §88 (10 assertions) against exact styled geometry: rect values, the display:none zero case, window metrics, initial IO delivery, scroll-driven flips through the shell's own offset path, a threshold-bracketed 0.5 ratio, RO initial delivery, and RO re-delivery after an inline-style change plus relayout. Full gate after the slice: Checks §§1–88, 897 ok / 0 failed; the App builds clean with the scroll feed.

Remaining gaps recorded: no `DOMRect`/`DOMRectReadOnly` constructors and no `getComputedStyle` audit in this slice; `matchMedia` as a JS API not audited; ResizeObserver has no loop-limit error reporting and observes border-box only (`box: 'content-box'`/`'device-pixel-content-box'` options not read); IntersectionObserver has no `trackVisibility` and zero-area edge-adjacency follows the area rule, not the spec's edge-touch rule; scroll offsets are shell-reported, so a view that is never scrolled by the shell reports 0.

## Programme record — slices 6–7: postMessage staging and ordering verification (2026-12-02)

Slice 6 (§7, staged): `window.postMessage` for the same realm — delivery as a task (never synchronous), `message` events at window listeners with `data` (the JSON serialization subset shared with history state; cyclic data is a `DataCloneError`), `origin` (this page's serialized origin) and `source` (the window). targetOrigin follows the standard rules: `*` and `/` deliver, a mismatched absolute origin drops the message silently, a malformed one is a `SyntaxError`. Cross-frame delivery is NOT staged further: the iframe pilot's child realms live in separate JavaScriptCore context groups (its recorded boundary), so `contentWindow`/`contentDocument` stay null and there is no shared heap to deliver into; §7's remaining work is the shared-group realm redesign, which belongs with the process-isolation design, not with this programme's slices. Checks §89 (5 assertions); full gate at the slice: §§1–89, 902 ok / 0 failed.

Slice 7 (§5, verification only): Checks §90 pins the event-loop ordering the earlier programmes built piecemeal — one script interleaving a promise continuation, `queueMicrotask`, a MutationObserver delivery and a timer observes `sync, promise, micro, mo, timer`, and each timer task drains its own microtask checkpoint before the next task runs. No code changed; §5's first box (classic/async/defer/module ordering) rests on §§54/70 from the earlier programmes and was not re-run as a separate fixture here. Full gate: §§1–90, 905 ok / 0 failed.

## Programme record — sections 8 and 9: audit outcomes, no build (2026-12-02)

- Custom elements / Shadow DOM (§8): audited against the bindings' model and NOT staged. The wrapper layer has no upgrade machinery (elements are bound to engine nodes at creation; a registry would need definition-time upgrade walks over the live tree), and shadow trees conflict with the engine's single-tree fragment/layout model — a shadow root's content would need layout and paint participation the box tree does not have. Both are architecture decisions for the owner, not slices; nothing was built.
- Dedicated workers (§8): the priority programme's definition stands (separate realm per worker, origin policy, structured messaging, termination). A pilot needs a second engine instance whose context group and task queue are independent of any page, plus the JSON-subset message channel slice 6 built — the channel now exists, so the pilot's remaining work is realm plumbing and lifecycle, estimated as its own programme item.
- Rich content (§9): the Canvas 2D pilot surface (§77) stands as the audit baseline; breadth (gradients, paths beyond the current op set, image drawing) is the first §9 build candidate. WebSocket is the second: `ClientWebSocket` behind the network bridge's policy checks, with the JSON/text/binary message shapes mirroring XHR's completion model — designed here, not built. IndexedDB keeps the advanced-platform-scoping conclusion (SQLite via a maintained library); media playback stays scoped separately, per the P7 audit. None of §9 was built in this programme.

## Live-site follow-through — 2026-12-02 evening (Checks §§91-92; 939 ok / 0 failed)

The §0 inventory's Tom's Hardware blockers were re-verified
against live captures at cd1803a before any code changed (the
audit and captures agreed): location properties were already
fixed (§53/§68/§69); the rest were real and are now closed, each
reduced to controlled fixtures in Checks §91:

- **NodeList** — the global did not exist; Tom's main module died
  on `Can't find variable: NodeList`. NodeList and HTMLCollection
  are now installed interfaces (Symbol.hasInstance answered from
  wrapper identity/tags); querySelectorAll and childNodes return
  a static NodeList (a real array carrying a non-enumerable
  item()); live collections answer instanceof HTMLCollection.
  Live re-capture: the main module failure is gone.
- **CharacterData** — global and surface both absent (script 35).
  CharacterData/Text/Comment interfaces installed (Text and
  Comment are constructible); text/comment wrappers carry data,
  length, nodeValue, nodeName and substringData/appendData/
  insertData/deleteData/replaceData/splitText with IndexSizeError
  on out-of-range offsets. nodeValue is null on elements;
  tagName/nodeName now uppercase HTML names (foreign elements
  keep case). Live re-capture: script 35 advanced to DocumentType.
- **DocumentType** — global installed; document.doctype returns
  null (the import omits the doctype node; its diagnostic says
  so). Live re-capture: script 35's failure is gone.
- **document.head** — was undefined in all cases (scripts 57,
  66). Getter added, mirroring document.body. Script 66 closed;
  script 57 advanced to Element.append, also added (ParentNode
  append, mirroring prepend) and verified live: both failures
  are gone from the after-capture.
- **window.dispatchEvent** — was not installed. Now delivers a
  page-constructed event to the window listener bucket and
  returns false when a cancelable event is prevented.
  window.frames/parent/top are the window itself (same-realm
  subset; Tom's consent stubs read window.frames during init —
  those failures are gone).
- **Host functions and Function.prototype** — host functions are
  callable class instances, which do not inherit
  Function.prototype on this JavaScriptCore build, so .bind /
  .call / .apply were undefined on every host function (the
  crypto.randomUUID.bind shape). MakeHostFunction now sets
  Function.prototype as the prototype (the host-function class
  carries no static table, so the recorded SetPrototype hazard
  does not apply). §91 pins bind on crypto.randomUUID and atob.
- **Module settle (§92)** — the script stage now pumps the page
  task queue while a module entry evaluates. At cd1803a nothing
  pumped during the wait, so a module whose top-level await waits
  on a timer task could never settle; §92's fixture (TLA on a
  30ms timer) settles, and a TLA dynamic import outside the
  discovered graph rejects instead of hanging.

Newly exposed live failures, recorded separately (not fixed
here): Tom's window.reliableDOMContentLoaded / reliablePageLoad
(site promises an earlier site script was expected to define —
downstream ordering, not a platform global); Tom's inline module
25 now fails on an unsupported selector syntax at position 8
(it previously died earlier on Alpine); the fwcdn module below.

The fwcdn module (asset.fwcdn3.com/js/module/fwn.js) STILL does
not settle within 15 seconds after the pump fix, and the timeout
is not treated as success: its entry is a 204-byte stub importing
one chunk; discovery succeeds and the chunk's static import is
registered. What it waits on is not a page timer task (§92's
fixture class settles) and no fetch/policy activity is logged
during its window. Remaining candidates: a dynamic import kicked
from inside evaluation whose promise the native shim never
settles, or a promise tied to an event/API that never fires in
this pipeline (child-frame load, an observer). Next step is a
shim-level probe that logs dynamic-import requests during that
module's evaluation.

Slashdot's two location-read TypeErrors (scripts 25 and 29)
still reproduce live and remain unreduced (superseded: the
fwcdn investigation below found the root cause; live Slashdot
re-verification is still owed): replays of the same
scripts in isolation (inline-only and full-script bisects) do
NOT reproduce them — location reads succeed there and the
scripts proceed to the known document.write frontier. The
live-only trigger is unidentified; Tom's script 36 shows the
same shape (window.location.href.indexOf). No site-specific
patch was attempted.

## Advisor direction on the fwcdn module wait (2026-12-03)

The advisor accepted the header close-out and directed the
fwcdn investigation next, with this probe specification: first
establish exactly what the 15-second limit is waiting on —
module graph loading, linking, evaluation, a dynamic import, or
a promise returned by top-level await. Log module identity,
referrer, request and settlement times, and rejection details
at the shim boundary, without logging script contents or
credentials. Capture the module graph and relevant responses
for a controlled replay if feasible; compare the same captured
inputs in Chrome, then reduce the earliest difference to a
fixture before changing the loader. If there are no
dynamic-import requests during the wait, follow the pending
promise and host callbacks rather than assuming dynamic import
is the cause. Report whether the timeout still fires, whether
the remaining scripts actually run, and any changes to module
ordering or cancellation. Keep the 15-second guard observable
while investigating; it is an escape path, not evidence of
successful evaluation.

## fwcdn investigation - findings (2026-12-03)

The probe specification above was carried out. What the
15-second limit waits on is now established: not module graph
loading (the shim-boundary trace, NCT_MODULE_TRACE, shows the
whole fwcdn graph served in ~7ms: 38 fetches, 68 resolves,
zero misses), not a dynamic import (zero dynamic-import
traffic during the wait), and not a page-scheduler task (the
settle pump finds no work). The chunk has no top-level await
of its own (AST-verified). The same captured inputs settle in
Chrome (~1.5s) and in this browser on a bare page (81ms); the
hang is environment-dependent.

Bisect on the live Tom's document (stubbing at the checked
transport - classic scripts are fetched through
FetchCheckedAsync, not the script-request path) named the
trigger: the Sourcepoint consent wrapper
(cdn.privacy-mgmt.com/unified/wrapperMessagingWithoutDetection.js).
Hawk ecomwidgets is cleared. The wrapper alone, on the
stripped document, reproduces the wedge.

Mechanism, confirmed with pre-wrapper trusted captures and a
clean-realm predicate probe:

- The wrapper's bundled core-js 3.10.2 REPLACES the global
  Promise. Its forcing predicate was extracted from the
  captured bundle: replacement fires when the source is not
  already core-js AND NOT node AND NOT PromiseRejectionEvent.
  This browser has no PromiseRejectionEvent (and no
  document.createEvent), so the clause fires. Every other
  predicate passes: the exact species expression
  ((e.constructor = {})[Symbol.species] = t;
  e.then(noop) instanceof t) is TRUE against the native
  Promise, finally exists, Promise.all().catch runs. The UA
  (NctBrowser/0.1) yields no engine version, so the version
  early-pass never applies here. In Chrome the event exists,
  the clause does not fire, and the exact stripped fixture
  runs 30s with Promise never replaced.
- core-js also patches the native prototype in place
  (AUTOPSY6/7): Promise.prototype.then no longer holds the
  native function; it holds a core-js wrapper that settles a
  replacement promise through the captured original then and
  returns the replacement. Constructor, species, resolve and
  the prototype chain are intact. The native drain itself
  works: a reaction registered by calling the captured
  original then directly still delivers in the wedged realm.
- NCT's queueMicrotask was (function (fn) {
  Promise.resolve().then(fn); }) - it resolves Promise
  dynamically at call time, so after replacement every host
  microtask enters the replacement's engine, whose reactions
  schedule through the global queueMicrotask: a circular
  deferral in which no callback ever runs. MutationObserver
  delivery rides the same function. Native promises reached
  through the patched prototype starve for the same reason;
  timers (host scheduler) keep running throughout.

A second, independent defect was found by the same bisect:
the Location object was the one JS value in DomBindings held
natively without JSValueProtect and reachable only through
its accessor's getter, so under real-page GC pressure JSC
collected it and the stale pointer later read as unrelated
objects (observed: an NctEvent, a module URL string). That
is the mechanism behind the Tom's script 36 and Slashdot
scripts 25/29 location TypeErrors. Fixed by protecting the
value at install and unprotecting at dispose; verified on
the reduced Tom's configurations (module settles,
location.href correct). Live Slashdot re-verification is
still owed.

Reductions (preserved under tools/fixtures/microtask/):

- Fixture A (reduction.html): a minimal replacement Promise
  whose reactions schedule through queueMicrotask reproduces
  the cycle only - replacement reactions, direct
  queueMicrotask, MutationObserver and the caught rejection
  never run; native reactions deliver in all control
  positions; Chrome delivers everything. Switching only NCT's
  queueMicrotask to a closure-captured native Promise
  (diagnostic NCT_QM_NATIVE=1) makes fixture A match Chrome
  entry for entry.
- Fixture B (fixture-b.html): patch ONLY
  Promise.prototype.then with the AUTOPSY6-shaped wrapper
  (replacement engine queue flushed via the global
  queueMicrotask). This reproduces the native starvation:
  under BOTH the baseline and the diagnostic queueMicrotask,
  a normal .then on a native promise, direct queueMicrotask
  callbacks, MutationObserver delivery and the replacement
  chain's rejection observation never run, while captured-then
  calls and async-function continuations deliver and timers
  advance. Chrome delivers every channel (reference order in
  the fixture README). Two consequences: (1) the diagnostic
  captured-Promise queueMicrotask is NOT a viable permanent
  fix - it still routes through Promise.prototype.then, which
  is exactly what core-js patches; the permanent scheduling
  fix must enqueue without touching any page-visible Promise
  surface (a native enqueue primitive via the JSC shim is the
  direction under examination). (2) Fixture B does not spin
  under either configuration, so the spin seen on the full
  page under the diagnostic switch (traced to freyr.js's
  Evaluate call, its body or its drain) needs more than the
  prototype patch alone; bounded in-Evaluate instrumentation,
  not more watchdog runs, is the next step there.
- Variations C (delete prototype.constructor) and D (species
  changes) were not built: AUTOPSY6 shows neither premise
  occurs (constructor present and identical, species true).

What lands on main with this record: the Location fix, and
the env-gated diagnostic instrumentation used above
(NCT_MODULE_TRACE, NCT_SPIN_TRACE, NCT_QM_NATIVE) - inert by
default, kept for the remaining freyr and replay work; the
NCT_QM_NATIVE switch is diagnostic only, not the fix.

Still open: the two permanent corrections, in the advisor's
order - (A) trusted microtask scheduling that never resolves
page-replaceable globals, with the ordering/exception/
lifecycle regression battery (fixtures A and B become Checks
sections); (B) Promise rejection reporting
(PromiseRejectionEvent, unhandledrejection/rejectionhandled
with HTML timing), which also removes the reason core-js
replaces Promise on real pages at all. Then:
four-configuration validation, captured wrapper + fwcdn
replay, live Tom's with the 15s guard retained (report actual
module settlement, not absence of a timeout), live Slashdot
location verification, and a GC-pressure regression for the
Location fix. The Chrome-side predicate readout via the CDP
probe's pred mode is still owed (that harness branch
currently emits no predicate lines; the NCT values stand on
the Step-19 probe run recorded in the investigation notes).

Addendum 2026-12-03 (later): the JSC capability inventory and
the bounded freyr spin trace are done, and Report 9 has gone to
the advisor. The full inventory is
docs/jsc-capability-inventory.md; the headlines: the microtask
queue at the pinned revision is the 2025 MicrotaskQueue design
(per-VM shared queue, drained at API-lock drop via
VM::drainMicrotasks; jobs are QueuedTask records - internal enum
jobs or JSMicrotaskDispatcher tasks; the queue's marked deque
roots queued callbacks, so a native enqueue cannot repeat the
Location failure mode); job exceptions route to the method
table's reportUncaughtExceptionAtEventLoop, never to a rejected
promise, and that hook is currently a no-op for the API global;
rejection tracking needs no new JSC hook - the method table's
promiseRejectionTracker is already wired (base implementation
feeds the VM's delayed notification list) and the VM already
implements the HTML-timing callback via the realm's
unhandledRejectionCallback at checkpoint exhaustion. Workstream
A is a shim export (NCTJSCEnqueueMicrotask) plus a dispatcher;
workstream B is a tracker override (preserving the base call)
plus an install export for the realm callback, with
PromiseRejectionEvent built in DomBindings. The bounded spin
trace (one 60 s run, diagnostic JSC counters, reverted after)
shows the freyr spin is a single microtask checkpoint that never
exits: entered with one job queued, depth 1 throughout,
3.6 million jobs executed in ~34 s of process CPU, queue empty
at every dequeue - a one-for-one self-perpetuating job chain.
That rules out a stuck job body, a synchronous script loop,
checkpoint recursion and a growing backlog; which job
self-perpetuates is the replay-under-corrected-scheduling
question, as sequenced. Next: the advisor's architecture
selection on Report 9, then implementation of A, then the
fixture battery, then the replay, then B.

## Workstream A implemented (2026-12-03)

Native microtask enqueue is built and gated. The shim
(module-shim.patch, still one file, now +356/-4) adds
NCTJSCEnqueueMicrotask (a file-local MicrotaskDispatcher whose
tasks ride the VM queue; callback invoked with this = undefined,
zero arguments; exceptions forward through
reportUncaughtExceptionAtEventLoop), NCTJSCInvalidateMicrotaskContext
(a per-context alive flag the dispatcher checks - the liveness
mechanism, since the shared queue roots queued tasks) and
NCTJSCSetUncaughtExceptionCallback (the event-loop hook now also
forwards the original thrown value to the host's page error
reporting). New DLL: 34,818,048 bytes, SHA-256 64752A1A....
DomBindings' queueMicrotask is a host function over the export;
the Promise-based body and the NCT_QM_NATIVE diagnostic variant
are deleted; MutationObserver delivery enqueues through the same
native path. Checks section 94 (42 checks) pins fixtures A and B
to their Chrome reference logs entry-for-entry, adds the combined
fixture C (global replacement AND prototype patch; NCT order
pinned, Chrome trace still owed), and covers FIFO vs native jobs,
nesting, reaction enqueue, the A4 checkpoint boundary, strict
this/arguments, synchronous TypeError, original-value exception
forwarding (Error, string, number), no spurious rejection report,
GC pressure while queued, and disposal/cross-engine isolation.
Full Checks: 1040 ok / 0 failed; ParityChecks exit 0. A-only
replay (fwn-probe2, full Tom's pass, no diagnostic switches): the
fwcdn chunk re-import is SETTLED at the first 2 s poll - the
one-for-one self-perpetuating chain does NOT persist under
corrected scheduling; it was a product of the defective
queueMicrotask, not of freyr's own machinery. Still owed:
Workstream B (rejection reporting, per the advisor's amended
design), the four-configuration matrix, live Slashdot Location
verification, the deferred staircase + comparison suite, and
Report 10 to the advisor.

## Workstream B implemented (2026-12-03)

Promise rejection reporting is built and gated, per the
inventory's section 10B as amended by advisor reply 9 and the
Report 10 ruling. Before the shim was touched, the A-only build
was preserved on the rig at
C:\dev\nct-browser-snapshots\a-only-0afa57d\ (JavaScriptCore.dll
verified 34,818,048 bytes, SHA-256 64752A1A..., plus the verified
A snapshot binaries, the Checks binaries, a full SHA-256
manifest and reproduction commands).

Shim (module-shim.patch, still one file, now +429/-5): the method
table's promiseRejectionTracker slot is overridden
(nctPromiseRejectionTracker) — it calls the BASE implementation
first (required, or the VM's about-to-be-notified list never
populates) and then forwards the operation (0 = Reject,
1 = Handle), the promise and its reason to a host callback
(NCTJSCSetPromiseRejectionCallback). NCTJSCSetUnhandledRejectionCallback
installs a JS function as the realm's unhandledRejectionCallback
(the VM calls it at checkpoint exhaustion with (promise, reason));
NCTJSCPromiseIsHandled is the native handled-state query (a
checked inherits<JSPromise>() + isHandled(); page-visible Promise
methods are never consulted). New DLL: 34,818,048 bytes, SHA-256
55FE02DF....

Browser side: the VM callback does NOT dispatch inside the
checkpoint (the advisor's critical amendment): it protects the
promise/reason temporarily and posts a notification task to the
page scheduler (JsTaskScheduler). At task time the task rechecks
handled state natively and suppresses if handled — including
handling between checkpoint and task, and handling during the
dispatch itself (which then schedules rejectionhandled as a
subsequent task). After dispatch, reported promises are tracked
WEAKLY in an outstanding set (bare pointers, no JSValueProtect —
the HTML list may be forgotten at any time); a later Handle for
an outstanding promise schedules rejectionhandled as a subsequent
task carrying the tracker's live promise/reason. preventDefault
suppresses the default report (one DispatchErrors entry) without
marking the promise handled. PromiseRejectionEvent is a real
interface: Event inheritance, required init dict (promise/reason
members, TypeError otherwise), the promise member typed as
object (any value, identity preserved — no Promise validation),
and window.onunhandledrejection / window.onrejectionhandled
handler properties alongside addEventListener. Disposal cancels
pending notification tasks and releases the temporary protects.
NCT's error reporting has no cross-origin muting path, so the
muted-restrictions item has no separate surface: notifications
route through the same DispatchErrors sink as all page errors.

Checks section 95 (48 checks): the advisor's 25-item battery —
event interface 4, timing/tracking 8, correctness/security 7,
lifetime/compatibility 6 — including the core-js outcome: the
forcing clause no longer fires in a real page realm and the
native Promise is retained (pred fixture), and fixtures A, B and
C re-run under A+B through section 94. Full Checks: 1089 ok /
0 failed (section 94: 43, section 95: 48); ParityChecks exit 0;
app build 0 errors. Fixture C's Chrome reference trace was also
captured this pass (Chrome for Testing 158.0.8127.88, CDP
probe): identical to NCT's pinned order, entry for entry — the
pin now stands as measured Chrome behavior. One real defect was
found and fixed during the bring-up: clearing a window handler
property passed a null JSValue to JSObjectIsFunction, which
faulted in the engine; the setter now checks JSValueIsObject
first. A bounded Sourcepoint replay attempt was made with
fwn-probe2 against the stripped wrapper page, but the probe
ignored the fixture arguments (it ran its default mode; the
fixture readouts came back empty), so no controlled wrapper
replay under A+B is claimed — the pred/core-js check in section
95 is the recorded detection evidence, and a harness-ready
wrapper replay remains owed. Still owed after B: the
four-configuration matrix (the B-only configuration needs an
isolated historical build), live Slashdot Location
verification, the deferred staircase + comparison suite, and
Report 11 to the advisor.
## Final verification units (2026-12-03, after Workstream B)

Measured with the fwn-probe2 fixture harness against the repo
fixtures served locally (127.0.0.1:8078, C:\dev\fwn-replay),
each configuration in an isolated build on the rig; the rig
checkout and the canonical probe were left in the A+B state
afterwards (native-folder DLL verified SHA-256 55FE02DF...).

### Four-configuration matrix

Configurations: Baseline = f692a2b code + production DLL
CAB2C160...; A only = preserved 0afa57d snapshot binaries
(app-snapshot set; DLL 64752A1A...); B only = isolated test
build, never committed: A+B managed code with
CreateQueueMicrotaskFunction and QueueMutationDelivery
reverted to the baseline Promise-based bodies (DLL 55FE02DF...,
the native enqueue export present but unreachable - its only
managed callers are the reverted paths); A+B = 2426a0f.

| Cell | Baseline | A only | B only | A+B |
|---|---|---|---|---|
| (a) core-js retains native Promise (stripped wrapper) | NO - replaced (same:false) | NO - replaced (same:false) | YES - retained (same:true) | YES - retained (same:true) |
| (a) pred readout: PromiseRejectionEvent | undefined | undefined | function | function |
| (b) fixture A | FAIL (starvation log, as recorded) | PASS (Chrome log entry-for-entry) | FAIL (log identical to baseline) | PASS |
| (c) fixture B | FAIL (starvation log, as recorded) | PASS (Chrome log entry-for-entry) | FAIL (log identical to baseline) | PASS |
| (d) fixture C | FAIL (only direct-then + async deliver) | PASS (pinned log) | FAIL (log identical to baseline) | PASS |
| (e) Sourcepoint wrapper reaction delivery (stripped wrapper monitor) | NONE (lastOrig/lastCur/lastQm stay 0; only timers advance) | DELIVERS (all monitor channels advance) | DELIVERS (all channels advance) | DELIVERS |
| (f) freyr spin present | no (starvation without spin; probe exits, ticks advance) | no | no | no |
| (g) fwcdn captured-graph settlement (bare graph page) | SETTLED | SETTLED | SETTLED | SETTLED |
| (h) rejection events | absent (PRE:undefined, no events) | absent (PRE:undefined, no events) | unhandledrejection fires | unhandledrejection fires; see the rejectionhandled note below |

The advisor's expected pattern holds in every cell: B-only
still fails fixtures A, B (and C) - rejection reporting alone
does not repair the intentionally broken scheduling - while
B-only's real-page detection cell flips (the wrapper no
longer replaces Promise, so its reactions deliver through the
retained native engine even on the old queueMicrotask). A-only
passes the scheduling fixtures but the wrapper still replaces
Promise there; delivery survives because the replacement
engine flushes through the native queueMicrotask. Cell (g) is
not discriminating on the bare graph (it settled in ~81 ms
even during the original investigation); the discriminating
settlement evidence is cell (e) plus the live pass below.

REJECTIONHANDLED NOTE (new, measured): in the bare-engine
Checks harness (section 95) late handling of a reported
promise dispatches rejectionhandled correctly. In the full
page pipeline (fwn-probe2 / BrowserPageView), it does not: a
probe page that lets unhandledrejection fire for three
promises and then attaches handlers from three different
contexts (timer callback, promise reaction, MutationObserver
callback) sees all three attaches run, and no
rejectionhandled event within 12 s of pumping. The
unhandledrejection side works identically in both harnesses.
The routing difference between the harnesses (the tracker
Handle forward is routed through the engine registry, while
the notify callback is installed per realm) is the leading
hypothesis, not yet proven. This is a defect candidate in the
B machinery as exercised by real pages, and it is the one
cell of (h) that does not match the Checks record.

### B corrections (2026-12-03, after Report 11 and the advisor's ruling)

The defect is diagnosed, fixed, and the advisor's three further
corrections are landed with it, as one B-corrections change set
(uncommitted at this writing; the parent lands it separately
from B itself).

DIAGNOSIS (proven by an env-gated routing trace,
NCT_REJECTION_TRACE, now permanent in DomBindings — context
pointer, bindings instance id, registry result, outstanding
membership, task post and delivery logged per hop): in the page
pipeline the trace shows ONE bindings instance on ONE context,
all three probe promises notified and added to outstanding,
disposal only at teardown — and ZERO tracker forwards of either
operation for the whole run. The superseded-bindings hypothesis
is therefore disproven. In the bare-engine Checks process the
same trace shows the forwards flowing. The difference:
JavaScriptCoreEngine's constructor forces the Lazy registration
for modules and for Workstream A's uncaught-exception callback,
but never for RejectionReportingAvailable — and the ONLY
evaluation of that property in the tree was section 95's own
first assertion. In any real page process
NCTJSCSetPromiseRejectionCallback was never called, the shim's
forward pointer stayed null, the base tracker still ran (hence
unhandledrejection worked identically in both harnesses), and
no Handle forward ever reached the host. Sorted: design — the
registration split (per-realm notify installed by DomBindings'
own export probe vs the process-global tracker behind an
engine Lazy nobody in production evaluated); implementation —
one missing forcing line in the engine constructor, now added;
knowledge — see the harness lesson below.

FIX AND VERIFICATION: with the constructor forcing added, the
fwn-probe2 fixture run of rejection-probe3.html logs the full
hop chain (Reject forwards, Handle forwards for the timer,
promise-reaction and MutationObserver attaches, outstanding
hits, delivery tasks) and the page's own log now records all
three rejhandled entries in order. Section 95 gains a
PAGE-PIPELINE case (BrowserPageView + LoadBytesAsync +
RunScriptsAsync + PumpScriptTasks, a timer-callback attach)
placed FIRST in the section, before anything evaluates
RejectionReportingAvailable. Full Checks 1099 ok / 0 failed
exit 0 (1089 at B + 10 net new); ParityChecks exit 0.

HARNESS LESSON: an availability assertion that performs the
registration it checks makes the harness self-priming — section
95 could not see this defect because its first act switched on
the machinery under test. Any future process-global registration
must be forced by the engine constructor (the A pattern), and
at least one regression must exercise the feature through the
production path (BrowserPageView) before any test touches the
availability property.

WEAK IDENTITY (advisor P0): the outstanding set's bare pointers
were non-rooting but not GC-aware — a collected promise's
address could in principle be recycled and match an unrelated
promise (a potential failure, never observed). The set is now
only a candidate filter; the authoritative membership test is
an intrinsic WeakSet held natively (created at install,
protected for the bindings' lifetime, never exposed to page
script, its add/has/delete captured at creation so prototype
patching cannot reach them), consulted inside the posted
delivery task so no JS runs on the tracker call stack. WeakSet
membership is engine object identity: the GC removes a
collected promise itself, and a recycled address is a different
object that cannot match. (The C API's JSWeakObjectMap was
evaluated and rejected: its Set contract restricts values to
API callback objects and the map is intentionally leaked.)
Section 95 pins identity isolation: a reported promise dropped
and collected under churn, then 2,000 never-reported promises
handled before their own notification — no spurious
rejectionhandled, deterministically.

TIMING CORRECTION (the advisor corrects its own earlier
instruction): a handler attached synchronously DURING
unhandledrejection dispatch no longer schedules
rejectionhandled — under the current HTML algorithm the
promise is never inserted into the outstanding list in that
case. Chrome for Testing 158, four-case comparison page
(rejection-timing-chrome.html in the replay set, read through
the CDP probe): handled before the checkpoint — silent;
handled before the notification task — silent; handled during
dispatch — unhandledrejection only, no rejectionhandled;
handled after outstanding registration — both events. Section
95's during-dispatch case is reversed to pin the corrected
behaviour; all four timings are now pinned in NCT.

CONSTRUCTOR: PromiseRejectionEvent's promise member now
rejects primitive values (number, string, boolean, null,
undefined) with a TypeError, while accepting any object —
including non-Promise objects and callables — by identity.
Section 95 pins both directions.

PROTECT BOUNDEDNESS (for programme D's record): everything B
protects is released at delivery or at bindings Dispose
(pending notification protects, constructor-held event values,
and now the WeakSet and its three captured methods); the
outstanding WeakSet roots nothing. Retention is therefore
bounded by context destruction on every path the trace
exercised; no contrary evidence appeared.

### Captured wrapper + module replay under A+B (Unit 2)

The B-era attempt's failure was an invocation error, not a
probe defect: fwn-probe2's fixture mode is args[0]="fixture",
args[1]=page URL (Program.cs:14,31,61); the earlier attempt
did not pass the mode argument and the probe ran its default
live-Tom's mode. With the correct invocation, against an
observational copy of the stripped wrapper page (a trailing
script copies the trusted monitor into window.__log):
Promise retained (same:true), PromiseRejectionEvent present,
every monitor channel (original-Promise reaction, current-
Promise reaction, queueMicrotask, timer) advancing, probe
exits normally - no spin. The captured fwcdn graph page
settles (SETTLED in the fixture log).

### Live verifications (Unit 3)

- Live Tom's Hardware, A+B, full probe pass, 15 s guard
  retained in the settle pump: navigation completed in
  5.7 s; the fwcdn entry and chunk re-imports were SETTLED at
  the first 2 s poll and stayed settled; window._fwn gained
  globalStore (the chunk body ran); the live realm's Promise
  is the native one (statics include any/withResolvers/try;
  Function.prototype.toString shows [native code] for Promise
  and Promise.prototype.then); every autopsy channel ran
  (native reaction, host crypto digest promise, queueMicrotask,
  setTimeout, MutationObserver, async function).
- Live Location, Tom's: location typeof object,
  location.href and String(location) =
  https://www.tomshardware.com/, descriptor get/set are
  functions, document.URL matches - no Location TypeError.
- Live Slashdot, A+B app headless capture (1024x9031, full
  page): the only script TypeError in diagnostics is
  script 29's "document.write is not a function" (an
  unsupported-API error); no Location TypeError appears
  anywhere in the run's diagnostics or debug-log slice - the
  scripts 25/29 Location failures from the investigation do
  not recur.
- Location GC-pressure regression (the owed Location-specific
  one; section 94's GC case covers microtask callbacks): a
  local page that snapshots location.href / String(location) /
  protocol / host, then churns 1,000,000 objects plus 100,000
  promise reactions and queueMicrotask callbacks, then
  re-reads after a timer: all three snapshots identical, no
  exception, clean teardown (probe exits, no errors).

### Audits (Unit 4)

(a) Host scheduling / dynamic reads of page-replaceable
globals, DomBindings + engine + rendering at 2426a0f:
- queueMicrotask: host function over NCTJSCEnqueueMicrotask
  (DomBindings.cs:997-1012) - native-safe. MutationObserver
  delivery rides the same native enqueue (:1799-1809) -
  native-safe. Timers: host functions over the managed
  JsTaskScheduler (:809-811, :900-901); callbacks are
  JSValueProtect'd values invoked directly - native-safe.
  window.postMessage: scheduler.Post of a managed closure
  (:7447) - native-safe. Module settle: __nctModuleSettle
  host function (JavaScriptCoreEngine.cs:366-382) -
  native-safe. No requestAnimationFrame exists in the tree.
  The checkpoint itself is JSC's (API-lock drain); the
  managed RunMicrotaskCheckpointCore stays empty.
- FLAGGED (value construction, not scheduling): host promise
  creation reads the CURRENT global Promise dynamically -
  fetch() (DomBindings.cs:2500, JSObjectCallAsConstructor on
  GetGlobalProp("Promise")), Response.json() (:2662),
  Response.text() (:2682), crypto.subtle.digest (:6135,
  :6150), and the ResolvedPromise helper (:6302). Settlement
  always calls the executor-captured resolve/reject
  (protected at :2608-2609), so a replacement Promise would
  receive the host's promises and own their reactions; under
  A that still delivers (the replacement flushes through the
  native queueMicrotask), and under A+B on real pages the
  replacement no longer occurs - but these remain dynamic
  reads of a page-replaceable global, the class the user's
  audit targets. Also noted: JsonStringify/JsonParse read
  the global JSON dynamically (:1334, :1349, :2663);
  MakeNamedError evaluates `new Error(...)` against the
  current realm (:2410) with a string fallback; several
  helpers read the global Object (:1421, :1976, :5071,
  :7067). The remaining JSEvaluateScript sites in
  DomBindings (:359, :5748, :5832) are install-time
  defineProperty snippets and function factories evaluated
  before page scripts run.

(b) Native-reference (JSValueProtect/Unprotect) audit:
symmetric at install/Dispose for node wrappers, classLists,
liveCollections, datasets, URLSearchParams wrappers,
listeners, timer callbacks, host function objects (including
queueMicrotaskFunction, rejectionNotifyFunction and the
hasInstance helper), AbortSignal wrapper/reason/onabort/
listeners, MutationObserver wrapper/callback, fetch
resolve/reject, canvas context objects, the Location object
(:1214 protect / Dispose unprotect - the 279a54a fix), and
Workstream B's pendingRejectionProtects and
constructedRejectionValues (paired, with Dispose release).
Intentional exception: the outstanding-rejection sets hold
bare pointers by design (weak tracking; identity at Handle
time comes from the tracker's live forward). Flagged
(leak-class only - values stay rooted, so this is the
opposite failure mode from Location's stale pointer; each is
bounded by context teardown): styleWrappers values are
protected at creation (:3584) with no Dispose unprotect
loop; functionPrototype is protected via EvaluateFunction
(:872) with no Dispose unprotect; the engine's
__nctModuleSettle function is protected at install
(JavaScriptCoreEngine.cs:374) with no unprotect anywhere in
the engine; XHR handler/listener protects are released on
replace/remove but not at state finalization. Held without
protect but globally rooted (reachable through data
properties on the global object, which the GC scans - not
the Location accessor pattern): localStorage/sessionStorage
objects and the constructor objects (URL, Image,
MutationObserver, AbortController/Signal); the storage
objects are also read back from a field at :4819, which
depends on the global property remaining intact.

### Deferred staircase + comparison suite (Unit 5)

Run 2026-12-03 (no user app window was open; the gate-prep
precondition was met): the gates chain (gate-prep, flight
staircase, comparison suite) ran end to end. Staircase:
7/7 cases ok (enter: search input found, focus after click,
query typed, results navigation, results state; button:
input and button found, results navigation). Comparison
suite: 25 passed, 1 failed of 26 - the only failure is
metrics-fixture.html (exit 1), the known standing
Times New Roman ~1px/line drift; every other page, including
edge-glue and metrics-reduced, is clean. This closes the
staircase + suite deferral recorded at the Workstream A
landing.

Still open after these units: the rejectionhandled-in-page-
pipeline defect candidate above; the flagged dynamic-Promise
reads in audit (a) (a fix would capture the realm's native
Promise constructor at bindings install for host promise
creation); the four leak-class protect asymmetries in audit
(b); Report 11 to the advisor. The Chrome-side CDP pred
readout remains as recorded (the NCT pred values now stand
on the per-configuration probe readouts above: baseline and
A-only report PromiseRejectionEvent undefined, B-only and
A+B report function).

### Workstream C (2026-12-03, after Report 11 and the advisor's ruling)

The audit-(a) flag is closed: no host code constructs a promise
through the page-replaceable Promise global any more.

MECHANISM: the advisor's first preference — a native
Promise-capability API on the pinned JSC — exists and needs no
shim. JSObjectMakeDeferredPromise is declared in the public C
API header (JSObjectRef.h:490 in the pinned tree) and exported
by the production DLL (verified in its export table on the
rig). It creates a genuine native JSPromise of the realm — the
intrinsic %Promise% by construction — and returns its resolving
functions, which is exactly the executor-captured settlement
pattern fetch already used. The captured-constructor fallback
was therefore unnecessary: nothing is captured at install, so
there is no constructor reference to protect, leak, or go
stale, and no statics or prototype methods are ever looked up
on a captured value. (The B-corrections WeakSet pattern remains
the model for the outstanding-rejection set, its own case.)

SITES CHANGED (DomBindings.cs; found by search, line numbers
are the post-B-corrections tree): fetch() — the
JSObjectCallAsConstructor(GetGlobalProp("Promise")) construction
and its executor host function are replaced by one deferred
creation whose resolve/reject are stored and protected exactly
as the executor-captured pair was; Response.json() and
Response.text() — the dynamic Promise.resolve/Promise.reject
member reads are replaced by settling a deferred promise
(json keeps the realm's JSON.parse for the parse itself; only
the Promise reads were in scope); crypto.subtle.digest — both
the resolve path and the NotSupportedError reject path;
ResolvedPromise — now a deferred settled through its captured
resolve, with a RejectedPromise sibling on the same helper
(SettledNativePromise). A tree-wide search confirms no
GetGlobalProp("Promise") read remains anywhere in src/. Audit
for other sites of the same class: XHR, timers, postMessage
and the module-settle path construct no promises; the JSON /
Object / Error dynamic reads noted in audit (a) are value
reads, not promise construction, and stay as recorded there.

ACCEPTANCE (Checks section 96, new): for EACH affected API —
crypto.subtle.digest (fulfillment and rejection) and
Blob.text (the ResolvedPromise helper) at engine level, fetch
(fulfillment and rejection), Response.text and Response.json
at view level — under (1) global Promise replacement, (2) a
replacement constructor that throws, (3) patched
Promise.resolve/Promise.reject, (4) patched native
Promise.prototype.then: fulfillment and rejection deliver,
observed through the ORIGINAL prototype's then captured before
the sabotage, and every host promise tests instanceof the
captured original constructor. Plus: an unhandled host-promise
rejection (digest with an unsupported algorithm) fires
unhandledrejection with the host's reason; a host promise
survives 200k-object GC churn and delivers; disposal with host
promises outstanding delivers nothing afterwards and a fresh
engine is unaffected. Three harness artifacts were found and
fixed during the battery's construction, none a product
defect: the expected log interleaved the instanceof probes
(they all record synchronously, before any reaction); the
fetcher served a "text:" body that parses as an origin-less
text document, so the fetch bridge failed closed as designed;
and script fetch's legacy subset runs through
FetchForScriptAsync, not the checked entry point — the
fetcher now overrides the script entry point, matching the
section-22 stub's shape.

### Final acceptance pass (2026-12-03, A+B+C)

- Full Checks: 1111 ok / 0 failed, exit 0 (1099 at the
  B-corrections landing + 12 new in section 96). App build
  exit 0. ParityChecks exit 0.
- Fixtures A/B/C: PASS — the section 94 cases (which pin the
  three fixtures' logs) are inside the 1111.
- Page-pipeline rejection reporting regression (section 95's
  head case, BrowserPageView timer-callback attach): PASS,
  first in its section as placed by the B corrections.
- Captured wrapper + module replay under A+B+C (fwn-probe2,
  fixture mode with the correct args[0]="fixture",
  args[1]=URL invocation; probe rebuilt against the A+B+C
  tree): the stripped wrapper page retains the native Promise
  (same:true), PromiseRejectionEvent is present
  (pre:function), every monitor channel (original-Promise
  reaction, current-Promise reaction, queueMicrotask, timer)
  advances across all polls, no errors, probe exits normally —
  no spin. The captured fwcdn graph page reads SETTLED from
  the first poll.
- Live Tom's Hardware, full probe pass, the 15 s guard
  retained in the settle pump (an escape path; it did not
  fire): navigation completed in 5.6 s; the fwcdn entry and
  chunk re-imports were SETTLED at the first 2 s poll and
  stayed settled; window._fwn gained globalStore (the chunk
  body ran); the live realm's Promise is native (statics
  include any/withResolvers/try; [native code] for Promise
  and Promise.prototype.then); the autopsy readout "Promise
  proto of digest: true/true" shows the host crypto promise
  is a genuine native promise on the live page; every autopsy
  channel ran; Location reads correctly with no TypeError.
- NOT rerun, preserved as ordered: the staircase (7/7) and
  the comparison suite (25/26 — the one failure is the
  standing metrics-fixture Times New Roman ~1 px/line drift,
  not a pass). No gate-prep was run; no user app window was
  open during this pass (verified before the builds).

Still open after this pass: Workstream D (the four leak-class
protect asymmetries from audit (b), a separate follow-on
programme per the advisor); the Chrome-side CDP pred readout
gap (harness backlog, P3); clean-machine packaging
verification of the custom JSC build. The fwcdn programme's
implementation and acceptance work is otherwise complete:
Workstreams A, B (+ corrections) and C are landed with their
batteries, and the four-configuration matrix, wrapper/module
replay and live verifications all stand at A+B+C.

## Programme closure (2026-12-03, advisor final ruling on Report 12)

The fwcdn programme is CLOSED for engineering. Final commits on
main: A 0afa57d; B 2426a0f; verification record 418f65a;
B corrections 26a7044; C a5cb968; scratch cleanup e3aa499;
this closure record follows. Advisor tracker: 22/23 after this
reconciliation - the remaining milestone (event constructor and
security semantics) is partially satisfied and its outstanding
part is formally TRANSFERRED below, not marked passed.

Final acceptance results, recorded accurately: full Checks
1111 ok / 0 failed, exit 0 (progression 939 -> 1041 A -> 1089 B
-> 1099 B corrections -> 1111 C; includes the intervening
nav-history section); ParityChecks exit 0; app build exit 0;
fixtures A/B/C pass; four-configuration matrix measured with
the advisor's expected pattern in every cell; captured wrapper
+ module replay passed; live Tom's Hardware settled under the
15s guard (guard not fired). Staircase 7/7 and comparison
25/26 are PRESERVED results from the verification pass, not
reruns; the comparison failure is the standing metrics-fixture
Times New Roman drift and remains open in the rendering
backlog. Investigation baselines preserved: diag/fwcdn-baseline
branch; the A-only build archive on the rig
(C:\dev\nct-browser-snapshots\a-only-0afa57d, manifest +
reproduction commands); fixtures and Chrome reference logs in
tools/fixtures/microtask/.

TRANSFERRED / OUTSTANDING (not passed, not part of this
programme's closure):
- Cross-origin muted-error handling: HTML requires rejection
  tracking to return without notification when the applicable
  classic script has muted errors. NCT has no cross-origin
  script-error muting surface, so this standards requirement is
  UNIMPLEMENTED - a security-related platform limitation.
  Recorded here as an outstanding release-readiness item: its
  exposure must be assessed before a public Release.
- Workstream D (separate follow-on programme; do not begin
  automatically): the four leak-class protect asymmetries
  (styleWrappers values, functionPrototype, the engine
  module-settle function, XHR handler/listener values) - when D
  begins, verify their context-lifetime boundedness directly;
  the B lifetime tests do not independently establish it for
  those four implementations. PLUS the weak-rejection
  candidate-filter growth question: the intrinsic WeakSet
  resolves identity correctness, but the bare-pointer candidate
  filter may accumulate addresses of collected promises in
  long-lived documents; measure its long-lived behaviour.
- Clean-machine packaging verification of the custom JSC
  build: outstanding release-readiness task.
- CDP probe pred-readout gap: harness backlog (P3).

Scratch-file record: the Workstream C commit (a5cb968) was
staged with a broad git add that swept in the untracked local
folder tools/compare/testpages-local/ (54 HTML files, local
layout-comparison fixtures derived from public page markup).
Content check at closure: no credentials, tokens, personal
data or confidential material found. The files were removed
from the tree in e3aa499; they remain in a5cb968's history.
Per the advisor's disposition, history is NOT rewritten
(disproportionate for accidentally committed test material);
the directory is now excluded via .gitignore, and staging in
this repo is named-files-only with a staged-diff review.

## Slice integration (2026-12-03, advisor-ruled, user-authorised)

Executed on the rig in the isolated worktree C:\dev\nct-integration
(branch integration/reconcile); the user's main checkout, its
uncommitted .gitignore edit and front-info/ were never touched.

Ancestry (Gate 0, recorded before merging): origin/main f24eba1;
origin/integration/next f041ca4; slice/url-platform fa87780
(local-only until this integration pushed it); merge-base
main/integration = 0afa57d (Workstream A only — integration lacked
B 2426a0f, B-corrections 26a7044 and C a5cb968). Baselines:
main 1111 Checks ok; integration 1057 ok on the stock DLL, and on
the custom DLL the integration code threw in its section 94b at
"the queueMicrotask TypeError is a genuine TypeError" — the first
evidence of the host error-shape defect fixed below.

DLL identities: custom B-era JavaScriptCore.dll 34,818,048 bytes,
SHA-256 55FE02DF8BF69782B795FD80C23B105859025FCEBD650D9FD31B76A57584CF41
(all NCTJSC exports present); stock bundle DLL 35,557,376 bytes,
SHA-256 872E54FEA25F904F594AD44CD496B2021CB93279034B3AA42E6432A77504C9B6
(no NCTJSC exports at all; JSObjectMakeDeferredPromise present).
Note for future DLL swaps: the build copies the native DLL with
PreserveNewest — a swap only takes effect when the incoming file
is newer or the bin copies are deleted; one stock run in this
integration initially measured the custom DLL for exactly that
reason and was rerun (1057 ok, section 94 self-skips, section
95's head page-pipeline case fails — rejection reporting does not
exist on stock).

Stock-JSC contract (decision 2A outcome (b)): no correct
scheduling primitive exists on stock JSC — the plain-C API has no
microtask enqueue, a Promise-based path fails fixtures A/B, and
the managed task scheduler cannot provide microtask timing/FIFO.
Stock is retained only as an explicitly documented limited
development configuration (contract in
tools/javascriptcore/README.md); the custom build is the sole
production configuration. The hybrid Promise fallback survives
only behind that gate (absence of every NCT export); a custom
build missing NCTJSCEnqueueMicrotask surfaces a capability
failure instead of degrading. On the merged tree, dynamic Promise
reads in src/ are zero outside that gated fallback.

Reconciliation (merge commit 5fa29b1): scheduling per Workstream
A (native-only on custom); fetch slice surface preserved with ALL
host promises — including fetch(Request) and the constructor
Response/Request body paths — built by JSObjectMakeDeferredPromise
(the slice helpers settle through SettledNativePromise; section
96's sabotage battery extended to those entry points, 4 new
checks); B + B-corrections preserved including the
constructor-forced registration and the page-pipeline case at the
head of section 95. Two genuine defects found and fixed on the
way: host errors are now genuine instances for the standard Error
subclass names (MakeNamedError built Error-plus-name, failing
instanceof TypeError), and queueMicrotask carries its Web IDL
name/length on the native path (Object.defineProperty; the host
object's defaults are non-writable '' and 0).

Section mapping as landed: main's 94 (native microtask), 95
(rejection reporting), 96 (intrinsic host Promise) preserved;
fetch slice 94 -> 97; webappapis 95 + its JS-level 94b -> 98;
url-platform 94/95/96 -> 99/100/101. No section needed 102.

Gate 1 (5fa29b1 content, custom DLL): app build 0; Checks 1210
ok / 0 failed (94=43, 95=58, 96=16, 97=30, 98=65, none skipped);
ParityChecks 0; fixtures A/B/C and the page-pipeline
rejectionhandled case pass inside sections 94/95.

URL merge (73e3913): constructor/dispose unions as recorded in
the commit message; the slice's FileAPI construction supersedes
MakeBlobObject. Gate 2 (custom DLL): app build 0; Checks 1356
ok / 0 failed (99=45, 100=47, 101=54 added); ParityChecks 0;
captured fwcdn module replay SETTLED; Sourcepoint wrapper replay
clean (monitor identity same:true); live Tom's Hardware: fwcdn
entry and chunk imports SETTLED within 2 s of kick (15 s guard
not approached), _fwn globalStore present; Location GC-pressure
regression: snapshots identical before/after 1M-object churn;
first-flight staircase 7/7 against the candidate build (app
reports commit 5fa29b1); comparison suite 25/26 — the only
mismatch is metrics-fixture (10 boxes, the standing Times New
Roman ~1px/line metrics drift), accepted as the baseline for
this landing by decision 3A and STILL OPEN, not a pass. One
suite row (hidden-inputs) failed its first run with a debug
server HTTP 500 and passed cleanly on re-run; recorded as a
transient harness hiccup, not a defect.

Landing: the candidate was pushed to origin/integration/next and
slice/url-platform pushed for preservation; main was re-fetched
immediately before landing and the candidate fast-forwarded to
main only after merge-base --is-ancestor verified main had not
advanced beyond the tested ancestry (see the landing entry
appended below this record if landing completed in this run).

Landing addendum (2026-12-03): the candidate (5a2c1e2) was
pushed to origin/integration/next (f041ca4..5a2c1e2) and
slice/url-platform was pushed for preservation. origin/main was
re-fetched immediately before landing and was still f24eba1,
verified an ancestor of the candidate
(merge-base --is-ancestor), so main fast-forwarded
f24eba1..5a2c1e2 by normal push — no untested combination was
landed. Post-landing verification: origin/main ==
origin/integration/next == candidate tip; a final pass on the
landed tree gives app build 0, Checks 1356 ok / 0 failed,
ParityChecks 0 (the one app-build failure in that pass was the
just-tested app still running and locking its outputs; exit 0
once stopped). Final diff review f24eba1..5a2c1e2: 19 files, no
front-info/, no scratch files, .gitignore identical to f24eba1's
own version, no native DLL (gitignored). The user's main
checkout still carries only its own uncommitted .gitignore edit
and untracked front-info/, untouched by this integration.

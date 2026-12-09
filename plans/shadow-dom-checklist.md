# Shadow-DOM checklist (spec-led)

Spec-first row list for the NCT Browser shadow-DOM sweep. Every row names
the spec section it came from. Status values: `BUILT` (implemented per
spec), `PARTIAL` (present but incomplete), `ABSENT` (measured in the code,
not assumed). The starting state below was measured against origin/main
(browser `e96a857`, engine `cc44153`) before any sweep edits.

Reference texts (section anchors, living standards):
- WHATWG DOM Standard, shadow trees: `attachShadow`, `ShadowRoot`,
  slot assignment, `getRootNode`, events (composed flag, retargeting),
  `slotchange`.
- CSS Scoping Module: `:host`, `:host()`, `:host-context()`, `::slotted()`,
  shadow-tree style scoping and inheritance into the shadow tree.
- WHATWG HTML Standard: the `slot` element, custom-element reactions
  touching shadow roots, declarative shadow DOM
  (`<template shadowrootmode>`).

Sourcing-record note: the brief's starting-state claim that shadow roots
and the scoped cascade are built (§109) checks out against the §118 checks
and the code cited per row. Its claim that adoptedStyleSheets is built
(§§266/275) ALSO checks out, but the evidence postdates the Tier-3 slice
record: the slice doc lists adoptedStyleSheets as NOT BUILT, while
`Program.cs` carries the section-275 adoptedStyleSheets pins and
`DomBindings.cs` registers the member on both `Document` and `ShadowRoot`
(see section 7). No live Chrome was reachable from this session, so where
the spec text leaves a reading open the tiebreak is the existing
Chrome-158-measured comments in the code, per the brief.

## 1. `attachShadow` / `ShadowRoot` IDL (DOM shadow trees)

| Item | Spec section | Behaviour in NCT | Status |
|---|---|---|---|
| `attachShadow({mode:'open'})` attaches; `.shadowRoot` returns it | attachShadow steps | `CallAttachShadow` (`DomBindings.cs` ~16279); `AttachShadowRoot` (`BrowserDocument.cs` ~210) | BUILT |
| `attachShadow({mode:'closed'})` attaches; `.shadowRoot` reads null; renders identically | attachShadow steps, ShadowRootMode | closed stored in `shadowModes`, getter returns null (~16304); box generation never consults mode | BUILT |
| second `attachShadow` throws `NotSupportedError` | attachShadow step (already a shadow host) | `AttachShadowRoot` throws; mapped to `NotSupportedError` (~16298); pinned §118 | BUILT |
| non-element receiver throws `NotSupportedError` | attachShadow (Element interface) | kind gate (~16286) | BUILT |
| missing/non-`open`-`closed` mode throws `TypeError` | ShadowOptions `mode` (required) | (~16295); pinned §118 pattern | BUILT |
| valid shadow host names only (article/aside/blockquote/body/div/footer/h1-h6/header/main/nav/p/section/span + custom names); others `NotSupportedError` | attachShadow step (valid shadow host name) | any element accepted; no name allowlist | ABSENT |
| `ShadowOptions` beyond `mode`: `delegatesFocus`, `slotAssignment`, `clonable`, `serializable` parsed, validated, stored | ShadowOptions dictionary | silently ignored (mode-only read ~16288) | ABSENT |
| `ShadowRoot.mode`, `.host` | ShadowRoot IDL | `GetShadowMode`, `GetShadowHost` (~16317) | BUILT |
| `ShadowRoot` nodeName `#shadow-root`, nodeType, toStringTag | DocumentFragment chain | (~7705), class named `ShadowRoot` (~16209) | BUILT |
| `ShadowRoot.innerHTML` get/set | ShadowRoot IDL (own member) | registered (~16220); pinned §118 | BUILT |
| `ShadowRoot.adoptedStyleSheets` | DocumentOrShadowRoot, CSSOM | registered (~16227); section 7 | BUILT |
| `ShadowRoot.getAnimations()` | Web Animations | registered (~16234) | BUILT |
| `ShadowRoot` ParentNode surface (appendChild/removeChild/insertBefore/childNodes/children/querySelector(All)/getElementById/textContent) | DocumentFragment chain | spliced chain (~16199); pinned §118 | BUILT |
| `ShadowRoot.getHTML` / `setHTML` (incl. shadow options) | HTML serialization | no such members | ABSENT |
| `onslotchange` IDL handler | GlobalEventHandlers | no `on*` IDL family exists at all (not shadow-specific) | ABSENT |

## 2. Tree traversal: `getRootNode`, `isConnected` (DOM)

| Item | Spec section | Behaviour in NCT | Status |
|---|---|---|---|
| `getRootNode()` returns the shadow root from inside | getRootNode steps | `RootOf` without composed stops at the parentless root (~6138) | BUILT |
| `getRootNode({composed:true})` crosses into the host tree | getRootNode composed flag | host hop (`HostOf`) loop (~6144); options object read (~6155) | BUILT |
| `isConnected` true inside a connected shadow tree | isConnected (shadow-including) | host-walking `IsEffectivelyConnected` (~16783) | BUILT |
| connect/disconnect callbacks fire across the shadow boundary on insert/remove | custom-element reactions (shadow-including tree) | `ForEachInComposedTree` walks into shadow roots (~18272); pinned §118 | BUILT |
| `cloneNode` on a host drops the shadow (non-clonable default) | clone steps (clonable) | clone covers `Children` only (~8238); no shadow copy | BUILT |
| `cloneNode` with `clonable:true` roots copies them | clone steps (clonable shadow roots) | options form ignored; shadow never copied | ABSENT |
| cloning a shadow root itself yields a hostless fragment (Chrome shape) | clone steps | fragment store name + classification carry (~8228, ~8259) | BUILT |
| `adoptNode` of a shadow root throws | adopt steps | throws (~8612; name mapping pinned in §283) | BUILT |

## 3. Slot IDL and assignment (DOM shadow trees)

| Item | Spec section | Behaviour in NCT | Status |
|---|---|---|---|
| `HTMLSlotElement` interface; `slot` element mapping | HTMLSlotElement IDL | tag map (~284), brand (~12080), prototype registrations (~13219, ~13377) | BUILT |
| `slot.name` reflection (slot elements only; undefined elsewhere) | HTMLSlotElement `name` | `GetSlotName`/`SetSlotName` with `IsSlotElement` gate (~8421) | BUILT |
| `slot.assignedNodes()` / `assignedElements()` answer honest-empty (no distribution) | assign-a-slot algorithm (unimplemented) | empty arrays on slot elements, undefined elsewhere (~8450); documented honest (~8415) | BUILT |
| `Element.assignedSlot` / `Text.assignedSlot` answer honest-null | assigned slot | null for Element/Text, undefined elsewhere (~8442) | BUILT |
| `flatten` option on assignedNodes | assignedNodes options | moot while lists are empty | BUILT |
| slot assignment / distribution (named slots, fallback vs assigned, reassignment on mutation) | assign-a-slot + distribution | NOT built (consultation-gated); `<slot>` renders fallback children; host light children produce no boxes (`BoxGeneration.cs` ~213) | ABSENT |
| `slotchange` listener registration | slotchange event | generic `addEventListener('slotchange')` works (type-string keyed) | BUILT |
| `slotchange` firing | signal-a-slot-change | never fires: no distribution change can occur (honest) | PARTIAL |

## 4. Events: composed flag, path, retargeting (DOM)

| Item | Spec section | Behaviour in NCT | Status |
|---|---|---|---|
| `composed` init dictionary member read | EventInit / CustomEventInit | read in both constructors (~786, ~15099) | BUILT |
| `Event.prototype.composed` getter | Event IDL | no `composed` in `EventValues` (~11348) or `UIEventValues` (~15250) | ABSENT |
| `Event.prototype.composedPath()` | Event IDL | no such method; internal path is the parent chain (~11647) | ABSENT |
| dispatch crossing the shadow boundary for composed events | dispatch (composed path) | path never leaves the tree; host never receives | ABSENT |
| target/currentTarget retargeting | retargeting | no retargeting computation; correct-by-construction while nothing crosses | ABSENT |
| synthetic `click()` composed flag | UI event composed flags | internal `DispatchEvent` leaves `Composed=false` | ABSENT |
| same-tree capture/target/bubble, stopPropagation semantics | dispatch | parent-chain path (~11642) | BUILT |

## 5. Custom-element reactions touching shadow roots (DOM/HTML)

| Item | Spec section | Behaviour in NCT | Status |
|---|---|---|---|
| `attachShadow` inside the constructor (pending-node bridge) | custom-element reactions + attachShadow | works through the generic machinery; pinned §118 (constructor attaches) | BUILT |
| upgrade/lifecycle of shadow content on define/parse/wrap | upgrade reactions | per-document registry; pinned §118 | BUILT |
| cloned-host upgrade lazily on first wrap | clone + upgrade | recorded in the slice design; carried by the wrap path | BUILT |
| autonomous `new Ctor()` outside upgrade | custom-element constructor | throws `TypeError` (recorded) | BUILT |
| customized built-ins (`is=`) | customized built-in elements | not built (recorded) | ABSENT |

## 6. Style scoping and selector matching (CSS Scoping)

| Item | Spec section | Behaviour in NCT | Status |
|---|---|---|---|
| shadow `<style>` cascade scoped to the subtree; matching stops at the root | scoping, `ComputeShadowSubtree` | `Cascade.cs` ~561; pinned §118 (tint styles shadow, document rule styles light only) | BUILT |
| inheritance (incl. custom properties) from the host's computed style | inheritance into the shadow tree | host style threaded in (~564); root font-size limitation recorded (~851) | BUILT |
| document selectors/queries cannot see shadow content | scoping | falls out of the store discipline; pinned §118 | BUILT |
| shadow sheets never enter the document cascade; `s:` scope keys for shadow adopted sheets | scoping | scopeKey (`DomBindings.cs` ~14747); §275 isolation pins | BUILT |
| `:host` matching | `:host` | named NOT built (`Cascade.cs` ~568, `DomBindings.cs` ~16161) | ABSENT |
| `:host()` with selector argument | `:host()` | same | ABSENT |
| `:host-context()` | `:host-context()` | same | ABSENT |
| `::slotted()` | `::slotted()` | same; hangs off assignment (no assigned nodes to match) | ABSENT |

## 7. `adoptedStyleSheets` document/shadow isolation (CSSOM)

| Item | Spec section | Behaviour in NCT | Status |
|---|---|---|---|
| `Document.adoptedStyleSheets` get/set with validation, identity, atomicity | CSSOM §6 (section-275 pins) | `Program.cs` §275 (31 checks); `DomBindings.cs` ~14713 | BUILT |
| `ShadowRoot.adoptedStyleSheets` same surface, `s:`-scoped | DocumentOrShadowRoot | registered (~16227); scopeKey (~14747) | BUILT |
| document/shadow isolation in both directions | cascade integration | §275 join-order/reorder/clear/replaceSync/disabled/media-gating pins | BUILT |

## 8. `slot` element and declarative shadow DOM (HTML)

| Item | Spec section | Behaviour in NCT | Status |
|---|---|---|---|
| `slot` element fallback rendering | `slot` element | renders fallback children like any element (`BoxGeneration.cs` ~215) | BUILT |
| custom-element reactions touching shadow roots (parser/create/innerHTML paths) | custom-element reactions | pinned §118 | BUILT |
| declarative shadow DOM (`<template shadowrootmode>`, clonable/delegatesfocus/serializable attrs, direct-child + single-root rules) | template `shadowrootmode` / parser integration | no `shadowrootmode` handling anywhere in `src` | ABSENT |
| `ElementInternals` / form-associated custom elements | ElementInternals | not built (recorded) | ABSENT |
| `getHTML`/`setHTML` family | HTML serialization | not built (out of scope for this sweep) | ABSENT |

## 9. Slot-distribution boundary census (the STOP item)

Present machinery: host→shadow maps on `BrowserDocument` (`BrowserDocument.cs`
~210); `EffectiveChildren` shadow-vs-light switch at every box-generation
call site (`BoxGeneration.cs` ~218); fallback-only `<slot>` rendering;
honest-empty `assignedNodes`/`assignedElements`/`assignedSlot`; no firing of
`slotchange` because no distribution change can occur.

What the distribution algorithm needs that the engine does not have:
assignment state per slot (which light children are assigned where,
including re-assignment when children or `slot` names mutate); an
invalidation point on light-DOM and slot-name mutation (`document.Mutated`
exists but no slot subscriber); box generation over assigned nodes instead
of shadow children (including nested slots and fallback-vs-assigned
rendering); `::slotted()` matching over assigned nodes; firing
`slotchange` exactly when a slot's assigned set changes; flattened-tree
traversal for event and selector paths crossing assigned slots.

Outcome: NOT built in this sweep. It needs a design the codebase does not
yet contain (where assignment state lives, what invalidates it, how box
generation consumes it), so per the brief the sweep STOPS here for this
item: the census above plus the named design question below are the
deliverable. `::slotted()` and `slotchange` firing stay deferred with it.

NAMED DESIGN QUESTION: where does per-slot assignment state live
(`BrowserDocument` record vs computed-on-demand), what mutation invalidates
it, and how does box generation render assigned nodes (with fallback and
nesting) while keeping fragments' real node ids?

## 10. Checklist diff: spec-vs-brief flags

| Flag | Divergence | Reason |
|---|---|---|
| D1 | adoptedStyleSheets was listed NOT BUILT in the slice record but IS built (§275 pins + both registrations) | built after the slice record; the record is stale, the code rules |
| D2 | `assignedNodes`/`assignedElements`/`assignedSlot` answer empty/null rather than distributing | honest empty: no distribution exists, so empty IS the current state, never a fake |
| D3 | `slotchange` never fires | honest: no distribution change can occur; listeners still register |
| D4 | closed shadow content renders identically to open | spec-visible rendering is identical; mode gates script visibility only |
| D5 | light children of a shadow host produce no boxes even when a matching slot exists | spec divergence WITHOUT distribution; recorded, resolved by the design in section 9 |
| D6 | `adoptNode` of a shadow root throws a plain string, not a `HierarchyRequestError` | the shared `Guard` maps `InvalidOperationException` to a string exception; renaming the mapping is out of this sweep, so §283 pins only that it throws |

## Sources

- `https://dom.spec.whatwg.org/#shadow-trees` (attachShadow, ShadowRoot, slot assignment, getRootNode, events, slotchange)
- `https://drafts.csswg.org/css-scoping/` (`:host`, `:host()`, `:host-context()`, `::slotted()`, scoping and inheritance)
- `https://html.spec.whatwg.org/multipage/scripting.html#the-slot-element` (slot element, declarative shadow DOM, custom-element reactions)

# NCT Browser -- platform capability map (audited surface)

Purpose: the current, evidence-grounded statement of what the DOM
binding layer implements, how it is exposed, and where the known
limitations are, for the surface covered by the interface-exposure
coherence audit. It answers "what can the platform do today, and what
is known to be wrong with its shape" as two separate questions.

Grounding rule: every entry derives from the interface-exposure
coherence audit in the engineering ledger
([youtube-capability-programme.md](../tasks-lists/youtube-capability-programme.md),
audit section of 2026-12-06, measured at browser `ab138c0`) and its
two probe pages
([interface-exposure-probe.html](../tools/interface-exposure-probe.html)
and
[interface-exposure-expectations.html](../tools/interface-exposure-expectations.html)).
Implementation and exposure states are taken from the audit's
measurements only; support is never inferred from an interface or
member name. Where the audit did not measure, the state is
Unverified.

Maintenance rule: update the affected rows as migration steps S1-S5
land (the audit's design proposal, as amended by the advisor
consultation recorded with it). Do not expand this map into a
browser-wide inventory during this cluster; surfaces the audit did
not cover stay out of scope until an audit covers them.

Note on `components/`: the records under `components/` describe
external machinery that may SUPPLY a capability (a library, a native
module, a sourced component). That is a different claim from NCT
implementing the capability in its own bindings. This map records
only the second claim.

## States

Implementation and exposure/conformance are recorded as SEPARATE
fields. An operation may work on a valid receiver while being exposed
on the wrong interface; the two fields must not be blended into a
single status. Verification is a third field: the evidence the first
two rest on.

- **Implemented** -- the capability works on valid receivers, in the
  shape the contract requires.
- **Partial** -- the capability works in substance but with recorded
  gaps: missing members, a wrong prototype home, a wrong receiver
  brand, or missing sub-behaviour.
- **Surface only** -- the name or interface object exists so that
  references resolve, but it does not carry the capability: its
  members live elsewhere, or its answers are constants.
- **Absent** -- the capability or interface is not present.
- **Unverified** -- no measurement in the audit; no claim is made.

No percentage-complete figures appear in this map, by design.

## Interface summary (audited surface)

| Interface | Implementation | Exposure / conformance | Verification |
|---|---|---|---|
| Node | Partial | Partial | Probe (prototype parents, own members, call behaviour); Checks section 163 pins the forged-receiver rejections |
| Element | Implemented | Partial | Probe; expectations census (0 of 35 passing at audit time); Checks section 163; kevlar remeasurement history |
| HTMLElement | Partial | Partial | Probe; Checks sections 154/159-era fixtures; Checks section 163 |
| CharacterData | Implemented | Partial | Probe; Checks sections 163 and 165 |
| Text | Partial | Partial | Probe (identity equalities, own members); expectations census; Checks section 165 |
| Comment | Partial | Surface only | Probe (identity equalities, own members); expectations census |
| DocumentFragment | Partial | Partial | Probe (instanceof matrix); expectations census; Checks section 163 traversal pins |
| ShadowRoot | Partial | Partial | Probe (instanceof matrix, attachShadow); expectations census |
| Attr | Absent | Absent | Probe; expectations census; hazard H2 |
| HTMLScriptElement | Implemented | Partial | Probe inventory; Checks sections 146-150 and 164 |

### Row notes

- **Node -- Partial / Partial.** The core traversal and mutation
  members are registered on Node.prototype under the Node brand and
  behave per contract (forged receivers are rejected in both
  engines). But nodeName, nodeType, nodeValue and ownerDocument are
  served by the shared class tables, not as own accessors on
  Node.prototype; baseURI and the DOCUMENT_POSITION_* prototype
  constants have no prototype home (the instance constants exist);
  and the utility methods (before/after, replaceWith, getRootNode,
  hasChildNodes, isEqualNode, normalize, compareDocumentPosition)
  are absent on every kind. Error fidelity also diverges:
  appendChild onto a text node throws a generic Error, not a
  HierarchyRequestError.
- **Element -- Implemented / Partial.** The measured operations
  (attribute service, traversal accessors, matches, geometry reads)
  behave per Chrome on valid receivers, and the Polymer conditional
  traversal and the kevlar expando idiom produce Chrome's outcomes.
  The exposure diverges: the table-served members are not own
  properties of Element.prototype; the surface is claimed on every
  node kind, with neutral or silent answers on text, comment and
  fragment receivers; the brand for the Element group is Node, not
  Element (matches alone carries the strict Element brand); and
  prototype patching does not govern table-served names (H4, H5).
- **HTMLElement -- Partial / Partial.** Registered duplicate saves
  (4 accessors, 3 methods, Node brand) exist on HTMLElement.prototype
  because the polyfill extracts members from it; that shape is
  load-bearing today. dataset, lang, hidden and style are
  table-served (the hidden reflection and the style method surface
  are verified working). focus/blur additionally sit on
  Element.prototype (Chrome: HTMLElement only).
- **CharacterData -- Implemented / Partial.** On its own kinds the
  service is complete: data/length are registered on
  CharacterData.prototype under the CharacterData brand, and
  since S1 the five data methods are registered there too, as
  own properties under the same brand (borrowed onto an element
  or a plain object they throw TypeError; Checks section 165).
  The remaining exposure divergence is the ancestry:
  CharacterData.prototype's parent is Element.prototype, not
  Node.prototype (the recorded inversion; exception 6 below).
- **Text -- Partial / Partial.** Since S1, splitText is an own
  property of Text.prototype under the Text brand, and text
  wrappers take a dedicated Text class spliced onto
  Text.prototype, so instance chains pass through it;
  Text.prototype's parent is CharacterData.prototype.
  getPrototypeOf(text) is still not Text.prototype (the class
  prototype intervenes -- the consultation's S3 distinction
  between ancestry and immediate instance-prototype identity).
  wholeText remains absent.
- **Comment -- Partial / Surface only.** The same shape as Text: the
  CharacterData service works on comment nodes, while
  Comment.prototype is parented to Node.prototype, carries no own
  members, and no instance chain passes through it. Comment nodes
  additionally receive the Element surface (exceptions 1 and 5).
- **DocumentFragment -- Partial / Partial.** A registered group
  (4 accessors, 5 methods, Fragment brand) exists on
  DocumentFragment.prototype, and fragment operations -- including
  the template-content walk -- behave correctly. Instances are
  Element-kind facade nodes: getPrototypeOf(fragment) is not
  DocumentFragment.prototype, and a fragment answers true to
  instanceof Element, HTMLElement and HTMLUnknownElement (Chrome:
  false on all three; exception 3).
- **ShadowRoot -- Partial / Partial.** attachShadow produces a
  working shadow root through the dedicated class, and
  ShadowRoot.prototype's parent is DocumentFragment.prototype, per
  contract. The instance does not chain through ShadowRoot.prototype;
  a shadow root answers true to instanceof Element and false to
  instanceof DocumentFragment (Chrome: the reverse; exception 3).
- **Attr -- Absent / Absent.** The interface does not exist: no
  window.Attr global, no Attr.prototype. Attribute objects are
  produced by the element attribute service and function through it,
  but they chain to Object.prototype only, attr instanceof Node is
  false, and any `x instanceof Attr` expression throws
  ReferenceError (exception 2).
- **HTMLScriptElement -- Implemented / Partial.** A genuine
  interface from the dynamic-scripts programme: 11 registered
  accessors under the ScriptElement brand, with the dynamic classic
  and module machinery behind it gated by Checks sections 146-150
  and 164. Its exposure inherits the Element row's state: the script
  class also carries the shared tables (minus src), so the general
  over-claim applies to script elements as it does to other
  elements.

## Member-specific exception inventory

Only material exceptions are listed. Each entry names the audit
evidence rather than restating it; the full measurements live in the
audit section of the ledger.

1. **CharacterData/Text methods claimed on elements (H1) --
   family closed by S1; the pattern remains for other names.**
   substringData, appendData, insertData, deleteData, replaceData
   and splitText were present on elements and answered silently
   (div.substringData(0, 1) === ""; div.splitText(0) === null);
   S1 removed the claims (the names are now absent on elements,
   registered on their declaring prototypes; Checks section 165).
   The same claim shape persists for the un-migrated table names
   (getBBox on any element, click on text nodes), which later S1
   families address. Audit: section B(iii), H1; probe call
   behaviour.
2. **The Attr interface is absent (H2).** `x instanceof Attr` throws
   ReferenceError for every x; bundles that name Attr in an
   instanceof test or a patch table break when the expression
   evaluates. Audit: section B(iii), H2.
3. **Fragment and shadow-root misclassification (H3).**
   instanceof Element/HTMLElement/HTMLUnknownElement is true for
   fragments and shadow roots; a shadow root is not instanceof
   DocumentFragment. Kind-discrimination code takes wrong branches
   on the two non-element container kinds. Root cause: fragments and
   shadow roots are Element-kind nodes in the facade, with side flags
   carrying their real classification. Audit: section B(iii), H3;
   probe instanceof matrix.
4. **Prototype patching does not govern table claims (H4).**
   Assigning Element.prototype.getAttributeNS does not change
   div.getAttributeNS: the class table is consulted ahead of the
   prototype chain, for all 85 table-claimed names. For migrated
   (registered) members the patch does govern; the asymmetry is the
   hazard. Audit: section B(iii), H4; Checks section 163 pins the
   migrated half.
5. **The .call face of the Element service (H5).**
   Element.prototype.getAttribute.call(textNode) returns null and
   Element.prototype.hasAttributes.call(comment) returns false
   (Chrome: TypeError in both cases), because the Element group is
   guarded by the Node brand. The advisor consultation settled this:
   one authoritative operation per member under strict
   declaring-interface brands, no direct-access vs .call split, and
   exposure removal and brand tightening land together. Audit:
   section B(iii), H5; consultation record in the ledger.
6. **Ancestry inversion.** CharacterData.prototype's parent is
   Element.prototype; the contract parent is Node.prototype. The
   inversion is the transitional mechanism that delivers the Element
   surface to character-data wrappers through their chain. Audit:
   sections A (prototype ancestry) and B(i), item 2.
7. **Text/Comment identity.** Comment.prototype is parented to
   Node.prototype (contract: CharacterData.prototype), and no
   wrapper chain passes through it. Text.prototype was in the
   same position until S1 parented it to CharacterData.prototype
   and spliced the dedicated Text class onto it, so text chains
   pass through it. More generally, immediate
   instance-prototype identity still fails for every kind:
   getPrototypeOf(instance) never equals the kind's interface
   prototype (Chrome: it does). instanceof is hasInstance-mediated
   throughout, which is why the main kinds still answer correctly.
   Audit: sections A (prototype ancestry) and C.
8. **Node-prototype incompleteness.** Node.prototype carries no own
   accessors for nodeName, nodeType, nodeValue, ownerDocument or
   baseURI, and none of the DOCUMENT_POSITION_* constants; the
   utility methods listed in the Node row note are absent on all
   kinds. These are absences, not claims; they are migration step
   S5. Audit: section A (measured presence and placement).
9. **Over-claim census.** Names present in NCT but absent in Chrome,
   by receiver kind: 25 on a div, 72 on a text node, 73 on a
   comment, 74 on a fragment -- in each case essentially the whole
   Element surface, functions plus neutral-value accessors. Audit:
   section A (measured presence).
10. **focus/blur extra home.** focus and blur are own properties of
    Element.prototype as well as HTMLElement.prototype (Chrome:
    HTMLElement only) -- the only NCT-only own members found on
    those prototypes. Audit: section A (prototype placement).
11. **document.createComment absent on the main document.** It
    exists only on detached documents. Recorded by the audit as an
    adjacent absence and counted in the expectations census. Audit:
    section A (adjacent measurements); expectations page.

Adjacent items the audit recorded but that sit outside this surface:
`typeof document.all` is 'object' (Chrome: 'undefined'; the
[[IsHTMLDDA]] residual, which needs a native undetectable factory),
and `document.doctype` is always null (the HTML import omits doctype
nodes). Audit: section A (adjacent measurements).

## Progress reference

The migration's form census is the expectations page's 35 fixed
expectations: at audit time Chrome passes 35 of 35 and NCT passes 0
of 35. Passing expectations increase as S1-S5 land; expectations that
pass are promoted into the regression suite (Checks), and this map's
affected rows are updated at the same landing.

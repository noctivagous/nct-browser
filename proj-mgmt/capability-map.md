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
| Node | Partial | Partial | Probe (prototype parents, own members, call behaviour); Checks section 163 pins the forged-receiver rejections; Checks section 167 pins the homed accessors; Checks section 170 pins the completed prototype |
| Element | Implemented | Partial | Probe; expectations census (35 of 35 passing after S5); Checks sections 163, 167 and 170; kevlar remeasurement history |
| HTMLElement | Partial | Partial | Probe; Checks sections 154/159-era fixtures; Checks section 163 |
| CharacterData | Implemented | Partial | Probe; Checks sections 163, 165 and 167 |
| Text | Partial | Partial | Probe (identity equalities, own members); expectations census; Checks sections 165, 167, 168 and 170 |
| Comment | Partial | Partial | Probe (identity equalities, own members); expectations census; Checks sections 167, 168 and 170 |
| DocumentFragment | Partial | Partial | Probe (instanceof matrix); expectations census; Checks sections 163, 168, 169 and 170 |
| ShadowRoot | Partial | Partial | Probe (instanceof matrix, attachShadow); expectations census; Checks sections 168, 169 and 170 |
| Attr | Implemented | Partial | Probe; expectations census; Checks section 168 |
| SVGElement | Partial | Partial | Probe (S3 faces page); Checks sections 168 and 170 |
| SVGAElement | Partial | Partial | Probe (S3 faces page); Checks sections 168 and 170 |
| HTMLScriptElement | Implemented | Partial | Probe inventory; Checks sections 146-150 and 164 |

### Row notes

- **Node -- Partial / Partial.** The core traversal and mutation
  members are registered on Node.prototype under the Node brand and
  behave per contract (forged receivers are rejected in both
  engines). Since S2, nodeName, nodeType, nodeValue and
  ownerDocument are own registered accessors on Node.prototype
  under the Node brand (Checks section 167). Since S5 the
  prototype is complete (Checks section 170): baseURI is an own
  accessor (the navigation URL; no <base> resolution exists in
  the codebase, and a detached document's nodes read
  "about:blank"), the DOCUMENT_POSITION_* constants stand on
  Node and Node.prototype, and the utility methods (getRootNode,
  hasChildNodes, isEqualNode, isSameNode, normalize,
  compareDocumentPosition, lookupPrefix, lookupNamespaceURI,
  isDefaultNamespace) are registered under the Node brand;
  ChildNode's before/after/replaceWith/remove home on Element,
  CharacterData and DocumentType, not here. What keeps the row
  Partial: error fidelity diverges (appendChild onto a text
  node throws a generic Error, not a HierarchyRequestError);
  the namespace utilities answer from xmlns declarations only
  (the facade stores no per-node prefix); isEqualNode reads the
  facade's plain attribute snapshot; and Node-branded members
  reject on Attr receivers, whose wrappers carry no Target
  (the standing Attr-service boundary).
- **Element -- Implemented / Partial.** The measured operations
  (attribute service, traversal accessors, matches, geometry reads)
  behave per Chrome on valid receivers, and the Polymer conditional
  traversal and the kevlar expando idiom produce Chrome's outcomes.
  The exposure still diverges, less far since S2: the eleven
  accessors and assignedSlot are own registered accessors of
  Element.prototype under the Element brand, and character-data
  receivers no longer reach them at all (S2's re-parenting;
  text.localName and text.clientWidth read absent, Checks
  section 167). Since S3 the whole registered Element surface
  (traversal, attributes, mutation, matches) validates against
  one population -- the classification's pure elements -- for
  the direct face and the .call face alike (the H5
  unification, exception 5 resolved), and fragments, template
  contents and shadow roots no longer reach this prototype at
  all. Since S5 the function surface is homed here too: the
  namespace attribute family, getAttributeNames, closest,
  getElementsByTagName(NS), getBoundingClientRect,
  getClientRects, attachShadow, insertAdjacentHTML and
  getAnimations are own registered members of Element.prototype
  under the Element brand at Chrome's measured lengths, and
  the class function table is empty (exceptions 1 and 4
  closed; Checks section 170).
- **HTMLElement -- Partial / Partial.** Since S2 the members are
  genuinely homed here, behind the shared element class's splice
  onto this prototype: dataset and style are registered accessors
  under the Element brand (their declaring mixins cover every
  element kind), and lang, hidden, offsetWidth and offsetHeight
  are registered under the HTMLElement brand (Checks section
  167). Since S3, focus/blur home here only (their
  Element.prototype registration is gone; exception 10
  resolved), and the A3.3 duplicate descriptors for children,
  innerHTML and className are removed -- one authoritative
  operation per member, on Element.prototype (Checks sections
  139 and 168).
- **CharacterData -- Implemented / Partial.** On its own kinds the
  service is complete: data/length are registered on
  CharacterData.prototype under the CharacterData brand, and
  since S1 the five data methods are registered there too, as
  own properties under the same brand (borrowed onto an element
  or a plain object they throw TypeError; Checks section 165).
  The ancestry divergence is closed: since S2's pulled-forward
  piece, CharacterData.prototype's parent is Node.prototype, the
  NonDocumentTypeChildNode pair (previousElementSibling,
  nextElementSibling) is homed here as registered accessors
  under the CharacterData brand, and the Element surface no
  longer reaches character-data receivers through the chain
  (exception 6, resolved). Sections 165 and 167 pin the faces.
- **Text -- Partial / Partial.** Since S1, splitText is an own
  property of Text.prototype under the Text brand, and text
  wrappers take a dedicated Text class spliced onto
  Text.prototype, so instance chains pass through it;
  Text.prototype's parent is CharacterData.prototype. Since
  S3 the Text class's class prototype is ADOPTED as
  Text.prototype, so getPrototypeOf(text) === Text.prototype
  (exact immediate identity, the consultation's ancestry /
  identity distinction). Since S5, wholeText is an own
  accessor on Text.prototype under the Text brand (the
  contiguous text-sibling run; Checks section 170).
- **Comment -- Partial / Partial.** Since S3 a comment takes a
  dedicated Comment class whose class prototype is adopted as
  Comment.prototype, parented on CharacterData.prototype:
  getPrototypeOf(comment) === Comment.prototype, and the chain
  runs Comment -> CharacterData -> Node (Checks section 168;
  expectations census). The CharacterData service works on
  comment nodes, and the Element surface reads absent on them
  (S2's re-parenting). Since S5 the class-table claims are
  gone everywhere (the tables are empty): a comment carries
  the CharacterData surface and ChildNode's members through
  CharacterData.prototype, and nothing else (Checks section
  170's presence matrices).
- **DocumentFragment -- Partial / Partial.** A registered group
  (4 accessors, 5 methods, Fragment brand) exists on
  DocumentFragment.prototype, and fragment operations -- including
  the template-content walk -- behave correctly. Since S3,
  fragment records and template contents take a dedicated
  fragment class whose class prototype is adopted as
  DocumentFragment.prototype: getPrototypeOf(fragment) ===
  DocumentFragment.prototype, and a fragment answers false to
  instanceof Element, HTMLElement and HTMLUnknownElement
  (exception 3 resolved; Checks section 168). The Fragment
  brand's population is exactly this membership (X1 resolved).
  Since S5, DocumentFragment.getElementById is registered
  here under the Fragment brand and searches the receiver's
  own subtree (a shadow root's shadow tree included; Checks
  section 170). Since S4 the last raw-record consumers compose the
  classification: the insertion funnel splices on the
  classification's fragment population (tracked fragments plus
  template contents), the clone/import carry-overs register a
  clone's fragment classification from the source's
  classification, and GetNodeName answers the fragment-shaped
  names from the classification (a fragment's nodeName is
  "#document-fragment"; before S4 the case-mapped store name
  read "#DOCUMENT-FRAGMENT"). Template contents are verified
  inert in the engine (Checks section 169): no engine or
  rendering consumer reaches them; they take no boxes, no
  cascade and no script execution, at parse or after stamping.
- **ShadowRoot -- Partial / Partial.** attachShadow produces a
  working shadow root through the dedicated class, whose class
  prototype is adopted as ShadowRoot.prototype since S3
  (parent DocumentFragment.prototype, per contract):
  getPrototypeOf(shadowRoot) === ShadowRoot.prototype, a
  shadow root answers true to instanceof DocumentFragment and
  false to instanceof Element (exception 3 resolved; Checks
  section 168), and the two wrapper entry points converge on
  the classification (X4 resolved). Since S4, a shadow root's
  clone and import are DocumentFragments (the clone has no
  host); before S4 they read as elements named #shadow-root.
  Inserting a shadow root stays rejected by the facade (Checks
  section 169). Since S5 the shadow class's function table is
  empty: getElementById is served by the DocumentFragment
  registration through the chain, getElementsByTagName and
  getElementsByClassName read absent (Chrome's shape), and
  getAnimations is registered on ShadowRoot.prototype (Checks
  section 170).
- **Attr -- Implemented / Partial.** Since S3 the interface is
  genuine: window.Attr exists, Attr.prototype parents on
  Node.prototype, and the Attr class's class prototype is
  adopted as Attr.prototype, so attribute objects are Attr /
  Node / EventTarget instances with exact immediate identity
  (exception 2 resolved; Checks section 168). Element-owned
  attributes have one canonical wrapper per (owner, namespace,
  local name) shared by getAttributeNode and the NamedNodeMap,
  with live value and ownerElement reflection and detach on
  removal -- the section 141 limitations are closed for owned
  attributes. Exposure stays Partial: whether event-target
  service on an Attr instance does anything is unmeasured, and
  the interface's constructor is illegal per contract while
  the class behind it is host-shaped, as everywhere here.
- **SVGElement / SVGAElement -- Partial / Partial.** Built in
  S3 as the minimal chain (the recorded S2b closure):
  SVGElement parents on Element.prototype, SVGAElement on
  SVGElement.prototype, SVG-subtree elements route to
  dedicated classes, and href (an SVGAnimatedString whose
  baseVal is the raw attribute value, Chrome-measured) and
  rel home on SVGAElement.prototype; dataset/style and
  focus/blur home on SVGElement.prototype for SVG receivers
  (Checks section 168). Since S5, SVGGraphicsElement stands
  between SVGElement and SVGAElement (the S3 parentage
  deviation is closed): the graphics tag set routes to a
  dedicated class spliced onto SVGGraphicsElement.prototype,
  getBBox homes there under its own brand, and graphics
  elements answer SVGGraphicsElement membership (Checks
  section 170). The rest of the SVG surface remains unbuilt,
  and SVGSVGElement's NonElementParentNode members have no
  home distinct from the graphics chain (recorded, not
  built).
- **HTMLScriptElement -- Implemented / Partial.** A genuine
  interface from the dynamic-scripts programme: 11 registered
  accessors under the ScriptElement brand, with the dynamic classic
  and module machinery behind it gated by Checks sections 146-150
  and 164. Its exposure inherits the Element row's state: since
  S5 the shared function table the script class also carried
  is empty, so script elements carry no table over-claim (the
  src accessor's own home is unchanged).

## Member-specific exception inventory

Only material exceptions are listed. Each entry names the audit
evidence rather than restating it; the full measurements live in the
audit section of the ledger.

1. **CharacterData/Text methods claimed on elements (H1) --
   family closed by S1; the whole pattern closed by S5.**
   substringData, appendData, insertData, deleteData, replaceData
   and splitText were present on elements and answered silently
   (div.substringData(0, 1) === ""; div.splitText(0) === null);
   S1 removed the claims (the names are now absent on elements,
   registered on their declaring prototypes; Checks section 165).
   S2 closed the accessor half of the pattern (the values table
   is empty; the 47 accessors are homed, Checks section 167).
   S5 closed the function half: the remaining 32 table names
   are homed on their declaring interfaces (getBBox on
   SVGGraphicsElement.prototype only, click on
   HTMLElement.prototype only, and so on), and the function
   tables are empty -- no name in the audited surface is
   claimed on a receiver its interface does not declare
   (Checks section 170's presence matrices). Audit: section
   B(iii), H1; probe call behaviour.
2. **The Attr interface is absent (H2) -- resolved by S3.** The
   interface is genuine (see the Attr row note): `x instanceof
   Attr` evaluates, attribute objects are Attr instances, and
   the section 141 identity / liveness limitations are closed
   for element-owned attributes. Audit: section B(iii), H2.
3. **Fragment and shadow-root misclassification (H3) --
   resolved by S3.** Membership composes the classification's
   pure populations: fragments, template contents and shadow
   roots are DocumentFragments, not Elements, and their chains
   and immediate identity are spec-shaped (see the
   DocumentFragment and ShadowRoot row notes). The facade still
   stores them as Element-kind nodes with side records; the
   classification seam is what every consumer now reads
   (S4 completed that sentence: the insertion funnel, the
   clone/import carry-overs and GetNodeName were the last
   consumers reading raw records or private derivations; the
   S4 entry's census enumerates every consumer in both
   repositories).
   Audit: section B(iii), H3; probe instanceof matrix.
4. **Prototype patching does not govern table claims (H4) --
   resolved by S5.** Assigning Element.prototype.getAttributeNS
   did not change div.getAttributeNS: the class table was
   consulted ahead of the prototype chain, for all 85
   table-claimed names at audit time (79 after S1; 32 function
   names after S2 emptied the values table). Since S5 the
   function tables are empty and every member of the audited
   surface is a registered prototype member, so a page patch
   governs lookup for all of them -- the census's patch
   expectation passes and Checks section 170 pins it (with the
   Document.prototype.createElement patch face). The asymmetry
   is gone. Audit: section B(iii), H4; Checks sections 163
   and 170.
5. **The .call face of the Element service (H5) -- resolved
   by S3.** The registered Element surface validates against
   the one pure-element population for direct and .call access
   alike: Element.prototype.getAttribute.call(textNode) and
   Element.prototype.hasAttributes.call(comment) throw
   TypeError, as in Chrome (Checks section 168). The
   consultation's terms were followed: one authoritative
   operation per member, strict declaring-interface brands, no
   direct vs .call split, exposure removal and brand
   tightening in the same change. Audit: section B(iii), H5;
   consultation record in the ledger.
6. **Ancestry inversion -- resolved by S2 (pulled forward from
   S3).** CharacterData.prototype's parent was Element.prototype;
   it is Node.prototype since S2's pulled-forward re-parenting.
   The Element surface the inversion delivered to character-data
   wrappers is now either homed (the NonDocumentTypeChildNode
   pair, registered on CharacterData.prototype) or absent on
   character-data receivers, per Chrome; the kevlar landmark
   evidence that forced the timing is in the ledger's S2 entry.
   Audit: sections A (prototype ancestry) and B(i), item 2.
7. **Text/Comment identity -- resolved in full by S5.**
   Text, Comment, DocumentFragment and ShadowRoot instances
   carry exact immediate identity since S3 (their classes'
   class prototypes are adopted as the interface prototypes),
   and Comment.prototype parents on CharacterData.prototype
   per contract. S5 generalizes the adoption to the per-tag
   kinds: TagInterfaceByTag covers the full mapping, every
   tag class's prototype is adopted as its interface
   prototype, and unknown elements route to an adopted
   HTMLUnknownElement class -- getPrototypeOf(div) ===
   HTMLDivElement.prototype, and the constructor and
   @@toStringTag agree (Checks section 170). instanceof
   remains hasInstance-mediated throughout. Audit: sections
   A (prototype ancestry) and C.
8. **Node-prototype incompleteness -- resolved by S5.** At
   audit time Node.prototype carried no own accessors for
   nodeName, nodeType, nodeValue or ownerDocument; S2 homed
   those four (Checks section 167). S5 homes the rest:
   baseURI, the DOCUMENT_POSITION_* constants and the utility
   methods listed in the Node row note are registered on
   Node.prototype under the Node brand, and ChildNode's
   members home on their mixin's populations (Checks section
   170). The recorded value-semantics boundaries stand with
   the Node row note (no <base> resolution; declaration-only
   namespace sources). Audit: section A (measured presence
   and placement).
9. **Over-claim census.** Names present in NCT but absent in Chrome,
   by receiver kind: 25 on a div, 72 on a text node, 73 on a
   comment, 74 on a fragment -- in each case essentially the whole
   Element surface, functions plus neutral-value accessors. The
   counts are the audit's: S2 removed the accessor claims from
   character-data receivers (the Element accessor surface no
   longer reaches text and comment chains), and S5 removed the
   function-table claims (the tables are empty; the 32-name
   presence matrices match Chrome's exactly on the six
   receiver classes the S5 faces probe measures -- div, text,
   comment, fragment, canvas, SVG rect; 66 of 66 probe points
   identical to Chrome). A fresh over-claim census in the
   audit's full 85-name form has not been run. Audit: section
   A (measured presence).
10. **focus/blur extra home -- resolved by S3.** focus and blur
    home on HTMLElement.prototype (and SVGElement.prototype
    for SVG receivers) only; the Element.prototype
    registrations are gone. Audit: section A (prototype
    placement).
11. **document.createComment absent on the main document --
    resolved by S5.** It existed only on detached documents;
    since S5 it is registered on Document.prototype with the
    creation family, and its product is a Comment of the S3
    class (Checks section 170). Audit: section A (adjacent
    measurements); expectations page.
12. **Detached documents are a managed-model island (X5) --
    recorded as S4's outcome.** A detached document object is a
    separate class, not a facade node: instanceof Document
    answers true (a bindings marker) while the Document brand
    -- classification-driven, requiring a facade node --
    rejects its receivers, and the registered Document
    implementations are main-document-bound, so the island
    keeps its own curated surface, which serves its own tree
    correctly (Checks section 169 pins the face). The
    representation prevents a bindings-level resolution: the
    facade has exactly one Document-kind node and no API mints
    another. The coherent fix is the managed-model step (a
    creatable Document-kind root; receiver-scoped Document
    implementations), recorded in the ledger's S4 entry; not
    built. Audit: S0's consumer list (X5); S4 census.

Adjacent items the audit recorded but that sit outside this surface:
`typeof document.all` is 'object' (Chrome: 'undefined'; the
[[IsHTMLDDA]] residual, which needs a native undetectable factory),
and `document.doctype` is always null (the HTML import omits doctype
nodes). Audit: section A (adjacent measurements).

## Progress reference

The migration's form census is the expectations page's 35 fixed
expectations: at audit time Chrome passes 35 of 35 and NCT passes 0
of 35. Passing expectations increase as S1-S5 land: 4 of 35 after
S1, 6 of 35 after S2's accessor move, 12 of 35 after S2's
pulled-forward CharacterData re-parenting, 27 of 35 after S3,
27 of 35 after S4 (no movement: S4 is consumer coherence, and
its census result is byte-identical to S3's run), and 35 of 35
after S5 -- the census closes; the eight S5 promotions are
pinned in Checks section 170 (Chrome
re-verified 35 of 35 at each step). Expectations that pass are promoted into
the regression suite (Checks), and this map's
affected rows are updated at the same landing.

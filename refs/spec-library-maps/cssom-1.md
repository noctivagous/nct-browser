# Section map - CSS Object Model (CSSOM) (cssom-1) - Stage 3 CSSOM lane

Stored texts in this directory: `cssom-1-TR-20210826.txt` (W3C Working
Draft, 26 August 2021) and `Overview.bs` (living Editor's Draft source,
pinned - see PROVENANCE.md). Section numbers below are the same in both
texts. NORMATIVE for Stage 3: the living Editor's Draft
(https://drafts.csswg.org/cssom-1/) - see PROVENANCE.md for the two
material differences (insertRule error semantics; replace parsing) and
the reasoning.

This map is an index into the stored texts, not a summary of them.

## The Stage 3 contract sources

- CSSStyleSheet interface and its constructor - queue 8.1
  - Section 6.1 "CSS Style Sheets": the constructor steps ("create a
    constructed CSSStyleSheet", 14 steps) and the associated state items
    Stage 3 must model: constructed flag, constructor document,
    stylesheet base URL, origin-clean flag, disallow modification flag,
    disabled flag, media, CSS rules.
  - Section 6.1.1: the StyleSheet base interface (type, href, ownerNode,
    parentStyleSheet, title, media, disabled).
  - Section 6.1.2: the CSSStyleSheet IDL itself - constructor(optional
    CSSStyleSheetInit), ownerRule, cssRules, insertRule, deleteRule,
    replace, replaceSync - and the CSSStyleSheetInit dictionary
    (baseURL, media, disabled).

- replace()/replaceSync() and the constructable-stylesheet machinery -
  queue 8.1
  - Section 6.1.2: the replace(text) steps (promise, disallow
    modification flag set/unset around the in-parallel parse) and
    "synchronously replace the rules of a CSSStyleSheet" for
    replaceSync. Both strip @import rules; both reject/throw
    NotAllowedError when the constructed flag is unset or modification
    is disallowed.
  - ED-vs-TR: the parse step differs (see PROVENANCE.md, difference 2) -
    implement to the ED's "parse a stylesheet's contents" (CSS Syntax 3,
    stored at tier-a/css-syntax-3).
  - Section 6.1.2.1: deprecated members (rules, addRule, removeRule) -
    compat surface, defined in terms of cssRules/deleteRule/insertRule.

- cssRules / insertRule / deleteRule - queue 8.1, 8.6
  - Section 6.1.2: the cssRules getter steps (SecurityError when the
    origin-clean flag is unset; returns a read-only live CSSRuleList),
    insertRule steps, deleteRule steps.
  - ED-vs-TR: insertRule step 4 differs (see PROVENANCE.md, difference
    1) - the ED throws SyntaxError; implement to the ED.
  - Section 6.4: "insert a CSS rule" and "remove a CSS rule" algorithms
    (IndexSizeError, HierarchyRequestError, InvalidStateError cases).
  - Section 6.4.1: the CSSRuleList interface.
  - Section 6.4.5: CSSGroupingRule - the same cssRules/insertRule/
    deleteRule trio for nested rules.

- Stylesheet lists and link.sheet - queue 8.5, 8.6
  - Section 6.2 "CSS Style Sheet Collections": the document or shadow
    root CSS style sheets list, the final CSS style sheets list,
    create/add/remove a CSS style sheet, style sheet sets.
    ED-vs-TR: the ED's add steps add script-blocking set maintenance
    (PROVENANCE.md, difference 3).
  - Section 6.2.2: the StyleSheetList interface (item, length).
  - Section 6.2.3: extensions to the DocumentOrShadowRoot mixin -
    styleSheets (SameObject StyleSheetList) and adoptedStyleSheets
    (see the companion-documents note below).
  - Section 6.3.2: the LinkStyle mixin - the sheet attribute (this is
    link.sheet / style.sheet for queue 8.5).
  - Section 6.3.1: fetch a CSS style sheet (queue 8.6 error semantics:
    network error and unsupported styling language return an error);
    section 6.3.4: xml-stylesheet processing instruction requirements
    and style-sheet-blocking-scripts definitions.

- Serialization - cssText and rule serialization
  - Section 2.1: common serializing idioms (escape a character,
    serialize an identifier / a string / a URL / a LOCAL, comma- and
    whitespace-separated lists). ED adds "serialize a function".
  - Section 5.2: serializing selectors (feeds CSSStyleRule
    selectorText, section 6.4.3).
  - Section 4.2: serializing media queries (feeds MediaList mediaText,
    section 4.4).
  - Section 6.4: "serialize a CSS rule" per rule type (CSSStyleRule,
    CSSImportRule, CSSMediaRule, CSSFontFaceRule, CSSNamespaceRule,
    CSSKeyframesRule, CSSKeyframeRule) - this is CSSRule.cssText
    (section 6.4.2; note the cssText setter does nothing).
  - Section 6.6: "serialize a CSS declaration" and "serialize a CSS
    declaration block" (shorthand reconstruction, preferred order) -
    this is CSSStyleDeclaration.cssText (section 6.6.1).
  - Section 6.7.2: serializing CSS values and component values.

## Companion documents - read this before looking for adoption here

The Stage 3 brief's remaining items (8.2 adoptedStyleSheets, 8.3 native
slots, 8.4 shadow breadth) are NOT specified by CSSOM-1 alone:

- The DocumentOrShadowRoot mixin itself, shadow roots and the shadow
  tree, slots and the flat tree are defined by the DOM Standard
  (WHATWG, living): https://dom.spec.whatwg.org/ - stored at
  tier-a/dom in this library (flagged there as WHATWG, not W3C).
  HTML's own shadow-DOM integration is in the HTML Standard
  (https://html.spec.whatwg.org/), which this library does not store.
- One nuance the brief must not get wrong in the other direction:
  CSSOM-1 DOES carry part of the adoption surface - section 6.2.3
  declares adoptedStyleSheets on the DocumentOrShadowRoot mixin
  (ObservableArray<CSSStyleSheet>, in both the TR and the ED) with its
  set-an-indexed-value algorithm (constructed flag + constructor
  document checks), and section 6.2 defines the final CSS style sheets
  list that adoption feeds. So: the attribute's IDL home and its
  ordering semantics are here in CSSOM-1 section 6.2/6.2.3; the shadow
  machinery it operates on is DOM's. A Stage 3 session implementing 8.2
  needs both documents open.

# Iframe-surface checklist (spec-led)

Spec-first row list for the NCT Browser iframe block-out: `HTMLIFrameElement`
plus the browsing-context, sandboxing-model, and accessor semantics it rests
on. Every row names the spec section it came from. Status values: `planned`
(this slice builds it), `real` (already true, stays true), `data`
(data-shaped placeholder), `named` (named placeholder only), `deferred`
(named in checklist, deliberately not built), `N/A` (spec step unreachable
behind the null/pilot backend).

Reference texts (fetched 2026-12-09, used instead of memory):
- WHATWG HTML Living Standard `multipage/iframe-embed-object.html` (4.8.5)
- WHATWG HTML Living Standard `multipage/browsers.html` (7.1.5 sandboxing)
- WHATWG HTML Living Standard `multipage/document-sequences.html` (7.3 navigables, browsing contexts, content document/window)
- WHATWG HTML Living Standard `multipage/nav-history-apis.html` (7.2.3 WindowProxy exotic object; 7.2.1 cross-origin objects)
- WHATWG HTML Living Standard `multipage/obsolete.html` (16.3.2 frames, 16.3.3 iframe partial)

Sourcing-record note: the child-realm architecture does not exist yet and
designing it is out of scope for this block-out (brief STOPPING RULE). Every
engine instance owns a separate JavaScript context group
(`JavaScriptCoreEngine` creates one group per engine), so no shared heap
exists across which a child realm's live objects could be exposed. The bridge
is therefore the seam where a future shared-context-group realm plugs in;
nothing above the bridge interface may assume it.

## 1. `HTMLIFrameElement` IDL (WHATWG 4.8.5)

| Item | Spec section | Null/pilot-backend behaviour | Status |
|---|---|---|---|
| `constructor()` | 4.8.5 IDL | constructs element | planned |
| `src` ReflectURL USVString | 4.8.5 IDL | resolves against document URL on read, verbatim on write (existing `GetSrc`/`SetSrc` shared with img/script/input) | real |
| `srcdoc` (TrustedHTML or DOMString) | 4.8.5 IDL | content-attribute reflection; TrustedHTML branch unreached (no Trusted Types machinery) | planned |
| `name` Reflect DOMString | 4.8.5 IDL | content-attribute reflection | planned |
| `sandbox` SameObject, PutForwards=value, Reflect DOMTokenList | 4.8.5 IDL | parsed token list (the token set is data even where enforcement is a named gap) | data |
| `allow` Reflect DOMString | 4.8.5 IDL | content-attribute reflection; no permissions-policy effect | planned |
| `allowFullscreen` Reflect boolean | 4.8.5 IDL | content-attribute reflection; no fullscreen effect | planned |
| `width` Reflect DOMString | 4.8.5 IDL | existing DOMString reflection (`GetIframeWidth`, section 264) | real |
| `height` Reflect DOMString | 4.8.5 IDL | existing DOMString reflection (`GetIframeHeight`, section 264) | real |
| `referrerPolicy` Reflect, limited to known values | 4.8.5 IDL | stored and reflected; empty string for unknown values | planned |
| `loading` Reflect, limited to known values | 4.8.5 IDL | stored and reflected (`lazy`/`eager`); empty string for unknown values | planned |
| `contentDocument` readonly Document? | 4.8.5 IDL, getter steps return this's content document | real child `BrowserDocument` object when a same-origin child is genuinely loaded; null otherwise | planned |
| `contentWindow` readonly WindowProxy? | 4.8.5 IDL, getter steps return this's content window | null: no child realm exists, so no `WindowProxy` can honestly be exposed (spec-vs-brief flag F2) | named |
| `getSVGDocument()` Document? | 4.8.5 IDL | null: the pilot only ever produces HTML documents, so no SVG/XML child document is reachable | N/A |
| obsolete partial: `align`, `scrolling`, `frameBorder`, `longDesc`, `marginHeight`, `marginWidth` | obsolete 16.3.3 | plain content-attribute reflections, same one-line pattern as `name` | planned |

## 2. Element definition (WHATWG 4.8.5)

| Item | Spec section | Null/pilot-backend behaviour | Status |
|---|---|---|---|
| categories (flow/phrasing/embedded/interactive/palpable), embedded-expected context, content model nothing, neither tag omissible | 4.8.5 definition | parser-level facts; unchanged | N/A |
| represents its content navigable | 4.8.5 definition | the pilot's `ChildFrame` record on the parent's `PageContext` is the content navigable's stand-in (document, styles, layout; no realm) | data |
| `src` gives the resource address; `srcdoc` gives the child document; `name` is the navigable target name | 4.8.5 attrs | `src` fetched through the checked transport; `srcdoc` parsed inline; `name` stored only (no targeting machinery) | planned |
| no `src`/`srcdoc`: content navigable stays at initial `about:blank` | 4.8.5 | child record absent; `contentDocument` null | planned |
| `srcdoc` takes priority when both specified | 4.8.5 process steps 1-2 | srcdoc branch wins in the pilot loader | planned |
| `srcdoc` value must be HTML syntax (doctype/body implied) | 4.8.5 srcdoc | parsed with the session HTML parser, same as fetched bytes | planned |
| potentially delays the load event | 4.8.5, load steps | child load failure/success surfaces only as diagnostics; no load-event delay machinery | named |
| `allow`/`allowfullscreen` only take effect on navigate; dynamic change is a no-op on a loaded document | 4.8.5 allow | stored only; permissions policy is a named gap, so the timing rule is vacuous | named |
| `sandbox` + `srcdoc` combined example shape (blog-comment pattern) | 4.8.5 example | parses; sandbox enforcement is per-section-5 gaps | N/A |

## 3. Navigate an iframe / process the iframe attributes (WHATWG 4.8.5)

| Item | Spec section | Null/pilot-backend behaviour | Status |
|---|---|---|---|
| insertion steps: parse sandboxing directive into the iframe sandboxing flag set; navigate on `src`/`srcdoc` insert | 4.8.5 insertion | initial collection pass runs once per navigation pre-scripts (`StartFrameCollection`); tokens parsed into data set | planned |
| attribute-change steps: sandbox emptied/re-parsed; `loading` eager resumption; navigate on `srcdoc`/`src` change | 4.8.5 attr-change | NO dynamic re-navigation in the pilot (collection runs once; script-inserted iframes and post-load `src` writes are not picked up) | named |
| navigate: ancestor-URL equality returns null (no self-embedding) | 4.8.5 navigate 3 | same check is honest to add at the bridge: refuse with diagnostic | planned |
| navigate: `about:blank` + initialInsertion updates URL/history in place | 4.8.5 navigate 4 | N/A (no history/session machinery in the pilot) | N/A |
| navigate: historyHandling replace when active document not completely loaded | 4.8.5 navigate | N/A (no session history) | N/A |
| navigate: referrerPolicy captured from the content attribute | 4.8.5 navigate | stored; transport uses its own fixed policy (spec-vs-brief flag F5) | named |
| navigate: srcdoc resource + `about:srcdoc` document | 4.8.5 navigate | child parsed from the attribute bytes; child URI recorded as the parent URI, not `about:srcdoc` (spec-vs-brief flag F7) | planned |
| sandbox example matrix (A/B/C/D nesting, flag inheritance) | 4.8.5 sandbox example | nested-iframe loading is unreached (children have no collection pass of their own) | N/A |

## 4. Browsing contexts: navigables, containers, accessors (WHATWG 7.3)

| Item | Spec section | Null/pilot-backend behaviour | Status |
|---|---|---|---|
| navigable = user-facing sequence of documents; iframe holds a child navigable; traversable navigable owns session history | 7.3 intro, 7.3.1 | `ChildFrame` record is the navigable stand-in: document plus sheets/styles/layout, no history, no realm | data |
| browsing contexts are developer-facing, 1:1 with `WindowProxy`; switches under defined circumstances | 7.3 intro | no browsing context exists for a child (no realm); switches unreached | deferred |
| content navigable: null until the container creates it | 7.3.1, container steps | null until the collection pass stores the `ChildFrame` | planned |
| child navigable creation at insertion (container steps) | 7.3.1 | initial-load only; no per-insert navigable creation (see section 3 dynamic row) | named |
| container document of a navigable / of a document | 7.3.1 | the parent `PageContext` document is the container document | data |
| content document: null when no content navigable; active document otherwise; null when origins are not same origin-domain | 7.3.1 content-document steps | same-origin loaded child returns the real document object; cross-origin refused at load so never present; sandboxed same-origin child still returns the document (no opaque origin; spec-vs-brief flag F3) | planned |
| content window: null when no content navigable; else the active `WindowProxy` | 7.3.1 content-window steps | always null: a `WindowProxy` needs a realm and none exists (spec-vs-brief flag F2) | named |
| nested browsing context / container / container document relations | 7.3.2 | structural only: iframe node id keys the `ChildFrames` record | data |
| creating browsing contexts; groupings (agent clusters, browsing-context groups) | 7.3.2.1, 7.3.2.3 | deferred: the shared-context-group design is the named boundary of this brief | deferred |
| fully active documents | 7.3.3 | unreached (no session-history/traversal machinery) | N/A |

## 5. Sandboxing model (WHATWG 7.1.5)

| Item | Spec section | Null/pilot-backend behaviour | Status |
|---|---|---|---|
| parse a sandboxing directive: split on ASCII whitespace; always set sandboxed navigation; conditional flags per keyword | 7.1.5 parse steps | parsing implemented as the `sandbox` token set (data); flag effects per rows below | data |
| token set: `allow-downloads`, `allow-forms`, `allow-modals`, `allow-orientation-lock`, `allow-pointer-lock`, `allow-popups`, `allow-popups-to-escape-sandbox`, `allow-presentation`, `allow-same-origin`, `allow-scripts`, `allow-top-navigation`, `allow-top-navigation-by-user-activation`, `allow-top-navigation-to-custom-protocols` | 4.8.5 sandbox, 7.1.5 | all thirteen tokens parsed and round-tripped; enforcement per flag rows | data |
| sandboxed navigation / auxiliary navigation / top-navigation (with and without user activation) / custom-protocols flags | 7.1.5 flags | named gaps: no auxiliary navigables, no top-navigation machinery, no external-protocol handoff | named |
| sandboxed origin flag (-> opaque origin unless `allow-same-origin`) | 7.1.5 flags | named gap: same-origin child keeps its real origin even when sandboxed (spec-vs-brief flag F3) | named |
| sandboxed forms / pointer lock / scripts / automatic features flags | 7.1.5 flags | scripts: de-facto enforced (child scripts NEVER run, sandboxed or not; spec-vs-brief flag F1); forms/pointer-lock/automatic: named gaps | named |
| sandboxed `document.domain` flag (always set; `document.domain` throws `SecurityError`) | 7.1.5 flags | child has no script, so the throw is unobservable; recorded, not enforced | named |
| sandbox propagates to auxiliary browsing contexts (unless `allow-popups-to-escape-sandbox`) | 7.1.5 flags | N/A: no auxiliary browsing contexts exist | N/A |
| sandboxed modals / orientation lock / presentation / downloads flags | 7.1.5 flags | named gaps: no dialogs, orientation, presentation, or download machinery for child content | named |
| iframe sandboxing flag set per element; active sandboxing flag set per `Document` (empty at creation, populated by navigation) | 7.1.5 | parsed token set stored per element; no per-Document active set (no realm to attach it to) | data |
| popup sandboxing flag set on top-level contexts | 7.1.5 | N/A: no popups | N/A |
| conformance errors: `allow-top-navigation` + `allow-top-navigation-by-user-activation`; custom-protocols redundancy combos | 4.8.5 sandbox | parsed, not diagnosed (no conformance checker in the pilot) | named |
| sandbox escape warning (`allow-scripts` + `allow-same-origin` lets the child remove `sandbox` and reload) | 4.8.5 sandbox | moot: nothing runs in the child to remove anything | N/A |

## 6. `WindowProxy` (WHATWG 7.2.3, 7.2.1)

| Item | Spec section | Null/pilot-backend behaviour | Status |
|---|---|---|---|
| `WindowProxy` exotic object + `[[GetPrototypeOf]]`, `[[SetPrototypeOf]]`, `[[IsExtensible]]`, `[[PreventExtensions]]`, `[[GetOwnProperty]]`, `[[DefineOwnProperty]]`, `[[Get]]`, `[[Set]]`, `[[Delete]]`, `[[OwnPropertyKeys]]` | 7.2.3.1-10 | deferred wholesale: fabricating one would pretend cross-realm identity works | deferred |
| cross-origin objects: `SecurityError` on access, `CrossOriginProperties`/`CrossOriginGet`/`CrossOriginSet` limited surface, `Location` | 7.2.1, 7.2.4 | deferred with the realm (no Window, no Location, nothing to guard) | deferred |
| indexed/named access on `Window` (`window[0]`, `frames`, `parent`, `top`, `length`) | 7.2.2.2-4 | deferred: parent-window accessors need the realm graph | deferred |

## 7. Related frame surface (out of scope, named for completeness)

| Item | Spec section | Null/pilot-backend behaviour | Status |
|---|---|---|---|
| `frame`/`frameset`/`noframes` elements, `HTMLFrameElement` (name/scrolling/src/frameBorder/longDesc/noResize/contentDocument/contentWindow/marginHeight/marginWidth) | obsolete 16.3.2 | the brief is `iframe` only; `frame` inside `frameset` is not collected or laid out | deferred |
| cross-frame `postMessage` delivery | pilot comment, 9.x messaging | parent can post to itself only; cross-frame delivery waits on the frame-realm design | deferred |
| `getSVGDocument` on `frame`/`object` | mixed | same N/A as section 1 (no SVG/XML child documents) | N/A |

## 8. Checklist diff: spec-vs-brief flags

Where the pilot diverges from the spec text above, the divergence is flagged
here with its reason. All eight are consequences of the single named boundary
(no child realm / no shared context group), not independent design choices.

| Flag | Divergence | Reason |
|---|---|---|
| F1 | child scripts never run, even with no `sandbox` attribute (spec would run them) | engine fact: one `JSContextGroup` per engine, no shared heap; script execution is the named boundary |
| F2 | `contentWindow` is null even for a loaded same-origin child (spec returns its `WindowProxy`) | a `WindowProxy` needs a realm; fabricating one would pretend cross-realm identity works |
| F3 | a sandboxed same-origin child keeps its real origin: `contentDocument` still returns the document instead of null | no opaque-origin machinery without a realm to attach the active sandboxing flag set to |
| F4 | `sandbox` enforcement beyond F1 is absent (forms, popups, top-navigation, downloads, modals, pointer/orientation lock, presentation, `document.domain`) | no machinery exists for any of these in child content; tokens are data |
| F5 | `referrerPolicy` is stored and reflected but the fetch uses the transport's fixed policy | the checked transport does not take per-element referrer policy |
| F6 | `allow`/`allowFullscreen` are stored and reflected with no effect | no permissions-policy machinery exists |
| F7 | a `srcdoc` child is recorded under the parent URI, not `about:srcdoc` | the `ChildFrame` record keys origin by URI; inventing `about:srcdoc` routing is realm-adjacent design, out of scope |
| F8 | no navigation on dynamic insert or attribute change (spec navigates on insert and on `src`/`srcdoc` change) | the collection pass runs once per navigation pre-scripts; a live mutation-observing frame loader is future work above the same bridge |

## Sources

- `https://html.spec.whatwg.org/multipage/iframe-embed-object.html` (4.8.5 element, IDL, insertion/attribute-change/navigate steps, sandbox keywords)
- `https://html.spec.whatwg.org/multipage/browsers.html` (7.1.5 sandboxing flags and parse algorithm)
- `https://html.spec.whatwg.org/multipage/document-sequences.html` (7.3 navigables, content navigable/document/window)
- `https://html.spec.whatwg.org/multipage/nav-history-apis.html` (7.2.1 cross-origin objects, 7.2.2 window accessors, 7.2.3 WindowProxy)
- `https://html.spec.whatwg.org/multipage/obsolete.html` (16.3.2 frames, 16.3.3 `HTMLIFrameElement` partial)

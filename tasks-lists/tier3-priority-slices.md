# Tier-3 priority slices (2026-12-03)

Programme: the five priority features from the Tier-3 scope table,
built on integration/next after its reconciliation with main
(merge 2c5338c over fccfdf2 + origin/main dddda87). WPT corpora
stay in the external workspace (user decision); every behaviour
below is pinned by local Checks fixtures. Sections start at §108.

## Slice A — CSS Color 4/5 forms (§108)

Defect (Report 4): hsl() colours painted NOTHING — CssColor knew
no hsl at all, so the value fell out of the cascade as invalid and
no paint was ever emitted. Hex/rgb/named verified working.

Built (engine, CssColor in CssValues.cs):
- hsl()/hsla(): legacy comma syntax and modern space/slash
  syntax; hue as number or angle (deg/grad/rad/turn); `none`
  components; alpha as number or percent.
- rgb()/rgba(): modern space/slash syntax added alongside the
  legacy comma form; percent alpha.
- lab()/lch() (CIE Lab/LCH, D50 white, Bradford adaptation to
  D65) and oklab()/oklch(), converted to sRGB with gamut clip.
- color-mix(): `in srgb` (premultiplied-alpha mix) and
  `in oklab`/`in oklch` (via the OKLab round trip); percentage
  distribution per spec (omitted side takes the remainder; a sum
  under 100% scales the resulting alpha).
- #rgba (4-digit hex) added; #rgb/#rrggbb/#rrggbbaa unchanged.

Not built / recorded: the `color()` function (display-p3 and
other predefined spaces), relative color syntax, hwb(), and
gamut *mapping* (results clip to sRGB, they are not mapped).
The named-colour set stays the existing small set.

Checks: engine ParityChecks gained 14 assertions over the new
forms (one expectation corrected during the build: an OKLab
white/black midpoint is sRGB ~0.39, not 0.5). Browser Checks
§108: 6 parser-level + 6 end-to-end painted-pixel assertions
(hsl green (0,255,0), modern-syntax blue, hsla blend
(255,127,127), color-mix (128,0,128), oklch white, hsl in the
background shorthand). Full gate after the slice: Browser Checks
1,487 ok / 0 failed, ParityChecks exit 0.

## Slice B — Custom Elements + Shadow DOM (§109)

Design (settled before code, per the §8 scoping record): a
shadow root is a node in the engine's existing id-keyed store
(name "#shadow-root"), held in a host->shadow map on
BrowserDocument — NOT in the host's children. Encapsulation
falls out: document traversal never reaches shadow content, so
document selectors/queries cannot see it. Box generation
enumerates EffectiveChildren (shadow children when a shadow
root exists, light children otherwise) — the fragment tree
stays single and flat, fragments keep their real node ids, and
paint/hit-testing needed no new machinery. Shadow-local
<style> children of the root are computed as a scoped cascade
(Cascade.ComputeShadowSubtree: matching stops at the shadow
root; inherited properties and custom properties inherit from
the host's computed style) and merged by the view into the
same style map layout consumes.

Built: customElements define/get/whenDefined with spec-shaped
name validation and named errors; upgrade on define (document
walk), on createElement/parser/innerHTML wrapper creation, via
a pending-node bridge — `new Ctor()` with the host-bridged
HTMLElement base returning the pending node's wrapper, so ES
class constructors run with the real element as `this`;
connected/disconnected/attributeChanged callbacks (observed
attributes read once at define; pre-upgrade attributes replayed
at upgrade; same-value sets do not fire); attachShadow open +
closed (closed reads null, renders identically); a ShadowRoot
wrapper riding the existing node machinery (innerHTML,
querySelector(All), getElementById scoped, childNodes...).

NOT BUILT (recorded, not faked): slot assignment/distribution
(light children of a shadow host do not render; a <slot>
renders its fallback children — the spec behaviour absent
distribution), :host / ::slotted / :host-context,
::before/::after inside shadow trees, adoptedStyleSheets,
ElementInternals / form-associated elements, declarative
shadow DOM, customized built-ins (`is=`), autonomous
`new Ctor()` outside upgrade (throws TypeError), child-frame
cascade shadow handling. Clones upgrade lazily on first wrap.

Checks §109: 40 checks (registry validation, upgrade paths,
lifecycle, shadow rendering vs light children, style scoping,
document-query invisibility). Full gate after the slice:
Browser Checks 1,527 ok / 0 failed, ParityChecks exit 0.
Engine companion: BrowserDocument shadow maps, BoxGeneration
EffectiveChildren, Cascade scoped computation.

## Slice C — Font Loading API (§110)

Built on the existing machinery: FontResolver's owner-keyed
web-font registry and BrowserPageView's background @font-face
fetch. New per-context model (Rendering/FontFaceSet.cs):
PageFontFace (family, source, weight range, style, status
unloaded/loading/loaded/error) in an insertion-ordered
FontFaceSet on PageContext; a Core-side IFontLoadingBridge
keeps the layering (same grain as IAnimationBridge).

document.fonts is that set: add/delete/clear/has/forEach/
size, keys/values/entries iteration, load(font) -> Promise of
the loaded faces (starts loads on matching faces), check(font)
(never starts a load; true iff every set face for the family
is loaded; families with no entry count as system-available),
ready (fresh promise per access; resolves with the set once
no loads are pending). @font-face rules seed entries at style
collection — before publish, so scripts see pending faces —
and the existing background fetch settles them on the same
completion, so scripts gating on document.fonts.ready resolve
when the page's fonts land. new FontFace(family, source,
descriptors): source is a URL string (or url(...) form) or
ArrayBuffer/typed view; load() fetches URL sources through
the page's checked network bridge (the fetch() path — no raw
HttpClient), decodes via SKTypeface.FromData, registers with
FontResolver under the context owner; `loaded` is a stable
promise; status transitions are observable.

NOT BUILT (recorded): onloading/onloadingdone/onloadingerror
events (no EventTarget machinery on plain host objects);
unicodeRange/featureSettings/variationSettings descriptors;
local()/data: sources (rejected); load/check matching is
family-name only (weight/style parsed, not matched); the
`text` argument of load/check is accepted and ignored (no
unicode-range filtering exists to apply it against).

Checks §110: 26 checks (ready gating, seeded @font-face
entries reaching loaded, ArrayBuffer FontFace load + register
+ FontResolver resolution, check() false->true flip, set
operations, iteration, 404 -> NetworkError + error status).
Full gate after the slice: Browser Checks 1,553 ok / 0
failed, ParityChecks exit 0. No engine changes in this slice.

## Slice D — CSS Geometry Interfaces (§111)

Built in the bindings as an evaluated setup script (the
geometry types are pure math over stored components; the
script-installed classes carry real prototype chains,
@@toStringTag, and instanceof): DOMPointReadOnly/DOMPoint,
DOMRectReadOnly/DOMRect, DOMQuad, DOMMatrixReadOnly/
DOMMatrix with full 4x4 multiply and inverse (Gauss-Jordan),
transformPoint with homogeneous divide, translate/scale/
rotate/skew/flip (+Self variants on the mutable flavour),
sequence / CSS-transform-string / dict / matrix construction,
toFloat32Array/toFloat64Array (column-major), toJSON, and
matrix()/matrix3d() serialisation. getBoundingClientRect()
and getClientRects() now return genuine DOMRect instances
(host code constructs through the captured original
constructor, so a page overwriting window.DOMRect cannot
divert layout answers); observer entry rects became DOMRect
through the same path.

NOT BUILT (recorded): DOMMatrix from a live SVGMatrix (no
SVGMatrix type exists in the bindings; an SVGMatrix-shaped
dict copies through duck-typing), WebKitCSSMatrix alias,
preMultiplySelf / setMatrixValue / rotateFromVector /
rotateAxisAngle / scale3d methods (the string parser accepts
scale3d/rotate3d/perspective), DOMQuad.getPoint (the spec
surface is p1..p4, which is built). Recorded deviations:
unparseable transform strings throw TypeError rather than
SyntaxError; transform-string percentages resolve as bare
numbers (no reference box in the constructor context);
cross-realm instances fail the instanceof brand gate.

Checks §111: 40 checks (constructors, derived edges incl.
negative sizes, getBoundingClientRect instanceof + values,
hand-computed matrix compositions, inverse round trip,
serialisation, TypeError probes). Full gate after the slice:
Browser Checks 1,593 ok / 0 failed, ParityChecks exit 0.
No engine changes in this slice.

## Slice E — Visual effects: filter, clip-path, mask, content-visibility (§112)

Built in the paint layer (Rendering/CssVisualEffects.cs, consumed
by FragmentPainter.Paint and BrowserPageView.HitFragment; no
cascade or layout-engine changes — the properties already flow
through the generic computed-style string map).

Paint seam: one open effect stack across the fragment loop, synced
to each fragment's chain by common prefix. An element's group is
its subtree (found by walking BrowserDocument parents); a filter
applies to the whole rendered group through one saveLayer per
function, never per fragment. Order inside one element,
outermost first: mask, clip, then filter functions in reverse CSS
order, so sequential saveLayers compose exactly left-to-right and
a same-element blur is cut by its own clip (filter, then clip,
then mask). Clip geometry is baked to device space with the
owner's composed transform; hit-testing inverse-maps the page
point through each clip/mask owner's own transform.

Built: filter brightness/contrast/saturate/grayscale/sepia/invert/
opacity/hue-rotate (SKColorFilter colour matrices; the hue-rotate
row-1 coefficients were corrected against the normative SVG
matrix in Filter Effects 1 §13 — the first draft had the wrong
middle row, caught by review, not by a failing check), blur and
drop-shadow (SKImageFilter saveLayer groups; an invalid function
voids the whole declaration, identity functions skip the layer);
clip-path inset (plain, percentages against the border box),
circle/ellipse (length/percentage/closest-side/farthest-side,
at-position) and polygon (nonzero/evenodd), painted via
canvas.ClipPath and excluded from hit-testing; mask-image and
bare-gradient mask shorthand limited to linear/repeating-linear
gradients (stop alpha, or stop luminance via mask-mode:luminance,
precomputed into a DstIn alpha ramp), applied at paint and
excluded from hit-testing below 0.5 alpha; content-visibility:
hidden (whole subtree neither paints nor hit-tests; layout still
generates and sizes the boxes, so layout cost is unchanged),
auto (renders normally). visibility:hidden for HTML boxes is
unimplemented, as before this slice (still paints and hit-tests
normally); the slice changes nothing there.

NOT BUILT (recorded, not faked): backdrop-filter (no cheap
backdrop snapshot at this seam); clip-path:url() (SvgPainter has
no clip-path machinery, so a parallel clipPath-unit mapping would
be a second slice); inset() round, geometry-box-only and unknown
clip shapes (drop to no clipping); non-gradient masks, mask layer
lists, unknown mask-modes (mask ignored); content-visibility:auto
off-screen skipping (content is never lost); filter url() (voids
the declaration); positioned descendants filter in their own
layer rather than their ancestor's group run; snapshot (gate-free,
document-less) paints skip effects; a host's filter/clip does not
extend into its shadow content; blur under a non-uniform transform
filters in device pixels.

Checks §112: 29 checks (per-function painted pixels incl.
invert #336699→#cc9966, contrast(0)→mid-grey pinning the 0..1
colour-matrix offset scale, drop-shadow silhouette pixel,
sepia exact (100,89,69); inset 25%/50%, polygon in/out; hidden
paints nothing while keeping its layout box, auto normal;
clip/hidden overlays falling through to under-links via
HitTestLink with overlap guards, filtered link still resolving;
alpha and luminance gradient masks). Full gate after the slice:
Browser Checks 1,622 ok / 0 failed (exit 0). No engine changes
in this slice.

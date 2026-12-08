> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 8 / PARTIAL 5 / OPEN 2 / SUPERSEDED 1 / UNVERIFIED 0 (of 16 entries).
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


## Integration onto main (2026-12-04, YouTube parity programme step 2)

Reconciled in the dedicated worktree C:\dev\nct-tier3-merge
(branch t3/reconcile); the user's main checkout and the Tier-3
side chat's checkouts were not touched.

FROZEN BASES. Browser main 6dcb8e0; integration/next 1e6ab6b;
merge-base dddda87 (next 33 ahead / 8 behind at freeze time -
the branch had absorbed an earlier main merge). Engine
pointers: main 70b61f4, next 028a8b1. Engine history is linear
(613c361 -> 32180c6 slice-A colour -> 028a8b1 slice-B shadow ->
337ad84 ScrollableOverflow -> 70b61f4 layout ownership), and
next's pointer is a strict ancestor of main's, so the merge
takes main's engine pointer with no engine merge, no duplicated
colour work and no lost overflow work. (Worktree note: a fresh
submodule clone resolves through the user checkout's module
store, whose origin is a local path and which lacks 70b61f4;
the object was fetched from a sibling worktree. A fresh clone
of the browser repo from GitHub resolves it normally - Gate D
verified that path.)

CENSUS (fresh runs at the frozen bases). Main at production
defaults: 1,582 ok / 0 failed. Next: 1,622 ok / 0 failed, its
Tier-3 sections 107:85, 108:12, 109:40, 110:26, 111:40,
112:29. Every shared section identical on both sides; the
unnumbered delta (783 vs 778) is fully explained by main's
regime-aware section 7 replacing next's five lines. Expected
integrated census constructed per-section: 1,814, with the
Tier-3 groups renumbered 116-121 at exactly their branch
counts.

MERGE. git merge of main into the Tier-3 line: five conflict
hunks only (Program.cs 1, BrowserPageView.cs 2,
FragmentPainter.cs 1, PageContext.cs 1); DomBindings and the
JS engine auto-merged. Merge commit bf8862a. Resolutions kept
main's committed-generation architecture authoritative:
PageContext concatenated (Tier-3 Fonts/Animations and the
animation revision fields alongside the LayoutGate/owner state
machine); the two mid-computation context.Styles writes in
BrowserPageView were dropped (locals compute, the publication
block assigns); Checks renumbered 107-112 -> 116-121 for the
Tier-3 groups only, every assertion preserved.

SLICE E RESOLUTION - IMPLEMENTED, not defect-recorded. The
branch's known divergence (slice E record above: "snapshot
paints skip effects") is closed by generation-binding the
plan: CommittedState gains an Effects field carrying the
CssVisualEffects.Plan built at publication from the committed
styles/layout/transforms, and the snapshot paint path reads
the plan from the bundle under the same ReferenceEquals
discipline as the band index. The plan is pure derived data
(per-fragment skip flags, effect chains, in-filter flags), so
it generation-binds without holding live document references;
the live-build fallback remains for non-committed paints
(RenderPng, picture recording, child frames). The effect type
cluster was widened internal -> public, following the
FragmentBandIndex precedent for committed-state data. The
fragment painter walks fragment indices when the band index
supplies a candidate subset, keeping the plan's per-fragment
arrays aligned under the index.

STAGE VERDICTS (integrated tree, production defaults).
Animations section 116: 85/85 - sampling, transitions and the
WAAPI surface run under the claimed execution owner; the
animation revision gates committed republication exactly as
on the branch, and paint-only samples do not force layout.
Slice A colour section 117: 12/12, plus engine ParityChecks
exit 0 (the engine colour work was already on engine main).
Slice B section 118: 40/40 (lifecycle, scoped cascade, shadow
layout and hit testing on the committed architecture).
Slice C section 119: 26/26. Slice D section 120: 40/40.
Slice E section 121: 33/33, including four reconciliation-
added equivalence checks (commit c7e764c): one generated
effect-bearing page (1,002 fragments - the band index engages;
filter, clip-path, gradient-mask and content-visibility rows
inside the compared region) rendered by the gated paint, the
gate-free snapshot paint and the band-index paint - full-
bitmap equality snapshot vs gated, region equality for the
indexed paints, and for snapshot+index composed.

FULL GATES. Checks at production defaults: 1,818 ok / 0
failed - the constructed census 1,814 plus the four added
section-121 checks; every main section at its frozen count,
isolation guard 6/6. Checks with all three scrolling opt-outs
(NCT_OWNER_PUMP=0, NCT_SNAPSHOT_PAINT=0, NCT_OWNER_INPUT=0):
1,816 ok / 0 failed; the only per-section delta against the
production run is section 7 (12 vs 10, the regime branch), so
every Tier-3 section is regime-insensitive. ParityChecks exit
0. The step-1 layout-compare tooling re-run on the integrated
App build (conformance-flex.html at 1024x768): exit 0, 45
compared, 0 beyond tolerance, 0 disjoint, 0 only-in-either -
the measurement path survived integration unchanged.

FLAKES OBSERVED (recorded, not hidden). Two pre-existing
main-side Checks assertions of the instantaneous-readback
class failed intermittently under load in the owner regime:
section 21's AbortSignal.timeout(0) (first frozen main census
run; passed on re-run) and the preflight event-loop microtask
check (one run). The neighbouring checks had already been
converted to bounded waits during Gate D; the event-loop
check received the same Checks-only conversion in c7e764c
(order contract asserted throughout the wait). Section 21's
assertion is recorded here as an observed flake of the same
class, not converted in this landing.

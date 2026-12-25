# Parked — animation-frame pump absent in live operation (NASA hero controls remainder)

Item 2(a) (NASA hero pause/progress controls) splits into two mechanisms.
The first — stack-key prefix ties burying positioned boxes under deeper
in-flow tails — is FIXED by the phase-extension rule in
`CompareStackKeys` (engine) and pinned by gate §382. This record files
the second, which is PARKED as a design change: the live shell never
drives the animation clock, so frame-scheduled page machinery freezes
and its transient inline stacking sticks.

## Mechanism chain (all observed live, Dec 2026)

1. The active hero slide carries JS-set inline `z-index: 999`
   (`.slick-slide.slick-current`, Slick init; trapped setting at
   ~0.8 s after scripts start, still present 45+ s later, never
   cleared on loads where the slider initialises).
2. Per CSS painting order the (3,999) slide context correctly paints
   above the z-auto control chrome, so on full-bleed slides the
   opaque slide media covers the buttons. (Local pin `zorder6.html`:
   opaque (3,999) over z-auto paints slide-on-top — spec-correct.)
   Chrome's captures show the settled state (999 cleared as autoplay
   advances); NCT keeps the init state.
3. NCT's slider never advances: the progress ring's
   `stroke-dashoffset` stays 0 across minutes, one `.slick-slide`
   exists at a time, and autoplay never ticks over.
4. Root: `requestAnimationFrame` never fires in the live shell
   (`raftest.html`: 21 interval pumps, 0 frame callbacks) although
   the page reports `visibilityState: "visible"` with focus, and CSS
   transitions never interpolate or complete (`transtest*.html`).
   The gate covers rAF semantics with an explicitly pulsed clock
   (§122, `PulseAnimationFrame`); nothing pulses it in live
   operation, so frame-scheduled work (Slick's transition cleanup
   that would clear the 999) starves while timers run normally.

## Why parked, not forced

Auto-driving the animation clock in live operation (a periodic pulse
while frame/transition/animation work is pending, idle otherwise) is
a design change: it affects capture determinism (animated pages paint
differently per capture moment), power/CPU in headless serve, and the
whole timing-sensitive gate surface. It needs its own design and
gate-impact review, not a drive-by inside a paint-order fix.

## Repro (all under C:\dev\shot-tmp)

- `raftest.html` + serve: register chained rAF + interval counter;
  intervals run, callbacks never do.
- `transtest.html` / `transtest2.html`: rAF-gated style set never
  applies; direct set applies; transition never completes.
- NASA live probes (`nasaprobe32/35/37/38.js` pattern): poll
  `document.querySelector('.slick-slide').style.zIndex` — stuck
  `999` on initialised loads, absent on others (Slick init itself
  races per load; `jQuery` ReferenceErrors in diagnostics are
  steady-state deferred-script noise, not the variance).
- Publish round rev f2eb12d / 6f6833b, `shot-nasa-gov.webp` vs
  `nct-shot-nasa-gov.webp`: same slide, Chrome shows the controls,
  NCT hides them under the full-bleed opaque slide media.

## Unblocks

When the live pump exists, re-verify: fresh nasa.gov capture should
show the controls on every load (not only 999-free ones), the ring
dashoffset should cycle, and Slick should build multiple slides.

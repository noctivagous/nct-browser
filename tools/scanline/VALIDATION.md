# Scanline prototype -- validation record (2026-12-09)

The prototype was trusted on unknown pages only if it reproduced
three known answers from hand investigations. It reproduced all
three, identically in all three runs of each page, with no
parameter changes. This file is the trimmed record; the full
workings (validation.txt, corpus.log.txt) were run outputs of the
prototype session and are not landed.

## Data provenance (established, not assumed)

The dumps are the investigation (m) re-census paired dumps
(C:\dev\cen1-census\<slug>-r{1,2,3}.json; 81 files;
html-spec-whatwg-org produced none -- watchdog kills, exactly as
(m) recorded). Build: the SECTION 278 build -- PRE-section-279-fix.
Proof, three ways:

1. The section 279 records commit in the census worktree states
   verbatim "the census rebuilt on the section 278 build".
2. Every census JSON is timestamped 04:53-05:26 on 2026-12-09;
   the fix commit is timestamped 05:56, and the worktree exe was
   rebuilt at 05:43 for the separate cpp-fixed.json verification
   run.
3. The data itself carries the pre-fix signature (case 1 below).

Consistency check: the corpus run's paired total is 11,414 --
exactly (m)'s published figure.

## Parameters (set before validation, never changed)

BAND 8.0 (stage band; successive-position gap that starts a new
sweep cluster), STEP_MIN 4.0 (half-band reporting threshold),
COHERENCE_TOL 2.0, COHERENCE_FRAC 0.6 (a level is a step only if
>= 60% of its boxes agree within tolerance), RUN_AGREE 2.0.

The only mid-course change was a loader robustness fix: 453 of
34,216 elements (1.3%) carry only the alternate rect family; they
are positioned from it and none are excluded. Not a clustering
change; validation was re-run after it with identical results.

## Case 1 -- cppreference / LED-129: a step, found

Expectation (pre-fix data): a STEP of about -14.8 localised at
#contentSub / #bodyContent. (On post-fix data the same case must
read about +0.2, i.e. no step.)

Recorded, all three runs identical: paired=709; #bodyContent
dy -14.81 at Chrome top 89.0; the first step run starts exactly
at its top with level -14.26 over 34 boxes (id:bodyContent,
id:mw-content-text, ...) against about 0 above. PASS.

The instrument also separates the step from the deeper in-table
deepening (-24.55 at tops 180-199, -28.47 at 662-667, -28.75 at
720-723 -- the LED-126 accumulation, a different structure).

## Case 2 -- kernel.org banner h1: line-internal, not a step

Expectation: a SAME-LINE misalignment -- dy -9.2 on the link
inside the banner heading, the line box itself correct (the
section 282 negative-leading case). Must classify LINE-INTERNAL.

Recorded, all three runs identical: h1 dy +0.00; link dy -9.20;
zero step runs anywhere above top 160; the link's own sweep
cluster is non-coherent (median -4.60, n=2) so no step is
reported; its line-internal mate is exactly the h1
(path:#banner>h1, ctop 45.0, dy +0.00). PASS.

## Case 3 -- nps.gov USWDS header step: found cold

Expectation: a step of about +120.3 localised at the header,
found with no location hints beyond the page's own boxes.

Recorded (median run r2, paired=236, 16 step runs): the first
step run in top order is level +120.17 at tops 68-75, 35 boxes,
first boxes id:GlobalNavButtonContainer and id:GlobalNav-toggle
-- the USWDS global-nav header (hand-measured +120.3). PASS.

The instrument cleanly separates it from the much larger #main
compound deeper down (+1233.42 at top 2385, the grid-engagement
displacement riding on top of the header step).

## Verdict

3 of 3, no misclassifications, no parameter changes needed or
made. The corpus output over the same dumps is summarised in
CORPUS-SUMMARY.md.

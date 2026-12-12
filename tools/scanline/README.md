# Scanline -- step / line-internal analysis over paired layout dumps

A census instrument. It decomposes a page's paired-box layout delta
(NCT vs Chrome, from the layout-compare dumps a census run produces)
into STEP structure -- whole regions of the page displaced together
by one amount -- and the residual local error that remains once the
steps are removed. Its purpose is ordering: a page whose delta is
mostly one or two steps has one or two causes; a page whose delta is
residual has many.

## How it works

- Boxes are sorted by their Chrome position (top for the vertical
  sweep, left for the horizontal) and clustered adaptively: a new
  cluster starts when the gap between successive positions exceeds
  the stage band (8px). A cluster's level is the MEDIAN of its
  boxes' deltas.
- A cluster level counts as a STEP only if |median| >= 4.0 (half the
  band) and at least 60% of its boxes sit within 2.0px of the median
  (the coherence test -- this is what stops a two-box cluster from
  manufacturing a phantom half-step). Consecutive agreeing step
  clusters (within 2.0px) form one step run.
- Residual mass = the census edge error (sum over paired boxes of
  max(|dx|,|dy|,|dw|,|dh|)) recomputed after removing each box's
  vertical-cluster median dy and horizontal-cluster median dx.
  Step share = (raw mass - residual mass) / raw mass.
- Intended-line grouping separates whole-line displacement from
  LINE-INTERNAL offsets: a deviant box is line-internal when a
  line-mate exists whose Chrome span is contained in its span, no
  taller than it, with a materially different delta -- the
  negative-leading shape (the true line box sits inside the
  displaced box and did not move).

All parameters are named constants at the top of scanline.py
(BAND, STEP_MIN, COHERENCE_TOL, COHERENCE_FRAC, RUN_AGREE). They
were set before the prototype's validation and were not tuned
afterwards; any future change is a named change with a reason,
and the validation self-check is re-run after it.

## Usage

    python scanline.py validate   # the three known-answer cases
    python scanline.py corpus     # the per-page step table

Two path constants at the top of scanline.py are repointed per run:
CENSUS (the directory holding the census run's paired dumps,
<slug>-r{1,2,3}.json) and OUTDIR (where validation.txt,
corpus-table.txt and corpus-steps.json are written). The corpus
mode takes the median run per site by median edge error, the
cen1-analyze selection.

## The self-check

`validate` is the instrument's proof, not a demo. It re-runs the
three known answers from hand investigations:

1. cppreference / LED-129: a STEP of about -14.8 localised at
   #bodyContent on pre-fix dumps (on post-fix dumps it reads about
   +0.2, i.e. no step -- judge by the dumps' provenance).
2. kernel.org banner h1: a SAME-LINE misalignment (dy -9.2 on the
   link, the line box itself correct) -- must classify
   LINE-INTERNAL, not a step.
3. nps.gov: the USWDS header step +120.3, localised at the header,
   found cold.

Expectations and the recorded 2026-12-09 outcome are in
VALIDATION.md. The prototype is trusted on unknown pages only
because it reproduced all three; any future parameter change
re-runs all three before any corpus output is believed.

## Adoption (user decision 1a, 2026-12-09)

Adopted as a standing census instrument, on five terms:

1. It runs at the next census against that census's fresh dumps
   (post-section-284 build), from this repo copy.
2. Steps whose paired boxes' content differs across engines (the
   script-state divergence signature) are labelled PAIRING
   ARTEFACTS in the output, not presented as layout steps.
   DuckDuckGo's 2.6% step share is the calibration case.
   IMPLEMENTED 2026-12-12 (scanline.py): a step is labelled when
   its level reaches PAIRING_ARTEFACT_PX (1000.0, the README
   Caveats' thousand-pixel signature) or its page diverged
   (unpaired elements at least PAIRING_DIVERGENCE_FRAC = 1.0 of
   paired -- the two engines captured different page states).
   The dump carries no per-box content, so divergence is read at
   page level; detection is unchanged and the label never filters.
   Term 3 is implemented alongside it: step share is shown only
   where raw mass reaches SHARE_MIN_MASS (1000.0).
3. Step share is reported only where a page's mass is large and
   structured (a stated threshold, in the spirit of the coherence
   test); near-clean pages report no step decomposition.
4. The census output gains the per-page step table (location,
   size, box count) plus residual mass after step removal,
   alongside the existing band-share figures.
5. The resulting first-step table orders the document-page layout
   investigations that follow the integration queue's drain --
   re-measured on the fresh dumps before any ordering is treated
   as final.

The full adoption record is in proj-mgmt/investigations.md,
entry (n). The prototype's first corpus output (over the
investigation (m) dumps) is summarised in CORPUS-SUMMARY.md.

## Caveats

- The instrument decomposes paired-box geometry; it does not
  certify cause. The thousand-pixel "steps" on loc.gov, github,
  python and usa.gov coincide with script-state DOM divergence --
  boxes paired across different content states. Geometrically
  steps; in substance pairing artefacts (term 2 exists for this).
- On near-clean, non-step-structured pages the removal is noise:
  in the prototype run arxiv-org's residual exceeded its raw mass
  (5,985 -> 7,316, -22.2%). Step share is meaningful only where a
  page's mass is large and structured (term 3 exists for this).

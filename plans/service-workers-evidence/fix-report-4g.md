# Fix report 4g: correct section-286 statement 15's expectation casing (fixture-only; assertion substance unchanged)

## HEADs

- HEAD before the fix: 54123d0649b56c33abe88301312570ab0336334b
  (Fix Batch 4f).
- HEAD after the fix: one commit on top of 54123d0 (post-commit
  hash recorded after the push).
- Worktree C:\dev\nct-fix-sw stayed detached for the whole
  batch; the branch candidate/service-workers was not checked
  out here and main was never touched. No rebase: the tree stays
  on the stacked base (candidate/workers-pilot at b7977dc,
  engine submodule at 52e6b15, untouched).
- No product file changed. No other pin changed.

## Kavi's authorization and its ground

This batch moves a pin's expectation, which earlier batches'
briefs forbade. It runs under KAVI'S CALL on Batch 4f's probe
evidence (recorded 2026-12-10, on the Batch 4d ground). The
ground, in full: Batch 4f's read-only scratch probe PROVES the
expectation text is the defect -- the pin expects "True:False",
but unregister() resolves genuine JS booleans, so the only
value correct behaviour can produce is "true:false" (the
probe's instrumented variant reports
boolean:boolean:true:false). The product behaviour is correct
(true once, then false); the assertion's substance is
unchanged -- it still asserts first-true, second-false, in
order. The Batch 4d precedent is pin 22's "404:False",
corrected to "404:false" on Kavi's call on the same ground.

## The fixture diff as committed (Program.cs only)

Statement 15's pin only (lines 21032-21033), two changes,
nothing else:

1. Expectation casing corrected: "True:False" becomes
   "true:false" -- first-true, second-false, in order, exactly
   as the label says.
2. Saw-value added on the statement-7 local-capture pattern:

    var swUnreg = await SW286("var r; navigator.serviceWorker.getRegistration('/v/').then(function (reg) { r = reg; return r.unregister().then(function (first) { return r.unregister().then(function (second) { window.__sw286 = first + ':' + second; }); }); });");
    Check(swUnreg == "true:false",
        "286: unregister answers true once, then false (saw: " + (swUnreg ?? "none") + ")");

Every added line is plain ASCII.

## Verification figures

Coordinator's independent verification figures. The session
ended abnormally -- its foreground Checks run was cancelled
under contention on the rig, and the session closed without
re-running, committing, or pushing. The work was recovered
from the worktree and verified by the coordinator; this
completion (report figures, commit, push) follows the
Batch 4d precedent.

- Checks build: exit 0; JavaScriptCore.dll SHA-256
  EB2ABB0F...DB52 verified in the build output.
- Checks attempts 1 and 2 died at ok 830 on the documented
  section-82 walk-race signature (the harness's own walk;
  not a product failure). Protocol re-runs; raw files
  fxsw7-verify-checks-attempt1.txt and
  fxsw7-rerun-checks-attempt2.txt.
- Checks attempt 3: exit 0 -- 3,885 ok / 0 CHECK FAILED.
  Section 285: 29/29 green. Section 286: 39 ok lines
  (22 pins + 17 statements), executed END TO END for the
  first time, closing with "Browser service-worker pilot
  checks passed". Statement 15 GREEN (saw: true:false).
  Statements 16 and 17 GREEN on first execution.
- ParityChecks: build exit 0, run exit 0.
- Kevlar: 0 diagnostics, settled els 1315 (scratch copy;
  canonical harness hash verified unmodified).

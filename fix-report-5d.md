# Fix report: Batch 5d -- pin 20687 re-staged as a relayout split (GREEN); run advances to a WB-semicolon pin-text stop

Candidate: `candidate/web-animations` (browser only; engine gitlink untouched at cc44153).
Worktree: `C:\dev\nct-fix-wa`, detached.

## Commits

- HEAD at dispatch (verified `git rev-parse HEAD` at session start):
  `8e719b22a78683e8e67035fb4d448b1bf398dac6`
- This session's commit (Program.cs relayout-split re-staging + this report):
  `d696acc17e9cdccb115fc3626a7bb0c3cdbedacd`
- Tracked tree at dispatch was clean (only pre-existing untracked raw gate
  files from earlier batches; staging directories untracked, never committed).

Pushed with `git push agent HEAD:candidate/web-animations`; ls-remote value
recorded below.

Every added line in every file is plain ASCII ("section 283", never the
section sign).

## Kavi's authorization and ground (relayout-split staging)

Kavi's call (recorded 2026-12-10) authorizes re-staging pin 20687 as a
relayout split; the product-change alternative (synchronous CSS-animation
registration on script insert) is expressly NOT authorized. Ground, as
measured in Batch 5c and recorded in fix-report-5c.md:

- The same-evaluation shape (create a fresh CSS animation and read its
  pending in one script) is IMPOSSIBLE in this harness: five synchronous
  style-application variants (shorthand set-then-append, append-then-set,
  longhands, cssText, setAttribute style) ALL list zero animations, and a
  computed-style read in the same evaluation does not register one either.
  CSS animation records for script-inserted elements are created at style
  recalc (relayout), never synchronously at insert. Architectural, not a
  sample-size question.
- The relayout-split lifecycle IS measured: create + append, ONE Relayout,
  read gives [1 animation | pending true] (shorthand and longhand agree);
  after TWO Relayouts the read is [1 | false] -- the next frame resolves
  it, exactly mirroring the load-time cssA lifecycle (true after
  RunScriptsAsync, false after the setup frame).
- The expectation value "true" was never the defect; the staging was (the
  setup Relayout at line 20655 resolves the load-time animation before the
  old pin reads it).

## The re-staged pin as committed

Program.cs lines 20687-20692 (replacing the old two-line pin quoted in
fix-report-5c.md section "Correction 1 as committed"):

    WEv("var cssA = document.getElementById('c').getAnimations()[0]; var waCssFreshEl = document.createElement('div'); waCssFreshEl.style.animation = 'waCss 2s linear'; document.body.appendChild(waCssFreshEl); 'x'");
    waView.Relayout(400, 300);
    var waCssFreshPending = WEv("String(waCssFreshEl.getAnimations()[0].pending)");
    WEv("document.body.removeChild(waCssFreshEl); 'x'");
    Check(waCssFreshPending == "true",
        "283: a fresh CSS animation reports pending until the next frame (Chrome 158)");

Constraints honored: the cssA binding is the verbatim first clause of the
staging evaluation (pins at 20706-20712, 20841-20867 and 20933 read cssA
as #c's load-time animation); label byte-identical; expectation "true";
the waCss keyframes are the section page's own (line 20653 stylesheet);
exactly ONE Relayout between creation and read; no clock advance; the
fresh element is removed with removeChild (the engine binds no el.remove()
method -- Batch 5c finding) BEFORE the Check, so later pins see an
unchanged page. Mechanism adapted only in variable names and statement
grouping; the create / one-Relayout / read / remove split and the
assertion are as authorized. No third staging shape was improvised.

Harness outcome: GREEN -- the raw output records
`ok: 283: a fresh CSS animation reports pending until the next frame
(Chrome 158)` (checks-raw-5d.txt line 4017). The stop rule did NOT fire:
the fresh animation was present after one Relayout and its pending read
"true", on the pin's own terms. The pin stands committed in this form
(no revert). No named question from the stop rule.

## How far section 283 executed in the harness

Last green pin before the stop: "283: the frame update resolves the
pause task" (Program.cs lines 20696-20697). Pins 1-12: all green, no
regression (see below).

Pin 20687: GREEN on the re-staged form (above).

Newly reached past 20687, by name with harness outcome:

- "283: pause() applies synchronously and pends (Chrome 158)"
  (lines 20693-20694): PASS (raw line 4018).
- "283: the frame update resolves the pause task" (lines 20696-20697):
  PASS (raw line 4019).
- "283: play() applies synchronously and pends (Chrome 158)"
  (lines 20698-20699): ABORT -- uncaught
  `Nct.Browser.Core.JavaScript.JavaScriptException: SyntaxError:
  Unexpected token ';'. Expected ')' to end an argument list.`
  thrown from WB at Program.cs line 20698. Stack in the raw file:
  JavaScriptCoreEngine.EvaluateCore (JavaScriptCoreEngine.cs line 991)
  <- Evaluate (line 970) <- Evaluate (line 953) <-
  BrowserPageView.Evaluate (BrowserPageView.cs line 5531) <- WEv
  (Program.cs line 20656) <- WB (Program.cs line 20658) <- Main
  (Program.cs line 20698). This is the EXPECTED-style deterministic stop
  for this batch (an uncaught pin-evaluation exception aborts the run),
  NOT a hazard signature: no section-82 walk race, no early stall, no
  section-272 AV, no AbortSignal flake. No re-run owed or taken.

Stopping-point mechanism (pin text, not product): `WB(s)` is defined as
`WEv("String(" + s + ")")` (line 20658), and this pin passes
`"waP0.play(); waP0.pending"`, so the engine is asked to parse
`String(waP0.play(); waP0.pending)` -- a top-level semicolon inside a
call expression, a parse-time error independent of any DOM or animation
state. My extra Relayout cannot cause a SyntaxError; the failure is
structural in the pin text. That text is original (Batch 5b Q1 rephrase
era, commit bf185f1), untouched by this batch (the git diff touches only
lines 20687-20692), and never executed in any earlier batch because every
prior run stopped at 20687. Reported as found; not remedied per the
brief.

Same-shape pins visible downstream (by inspection only -- none executed,
reported as found for the next batch): line 20704
`WB("waP1.play(); waP1.pause(); waP1.pending")`, line 20706
`WB("waP1.cancel(); waP1.pending")`, line 20712
`WB("cssA.pause(); cssA.pending")`, line 20716
`WB("cssA.play(); cssA.pending")`, line 20931
`WB("gA.commitStyles(); String(waGrp.getAttribute('style')).includes('opacity: 0.75')")`.
Each embeds a top-level `;` inside the `String(...)` wrapper and will
throw the same SyntaxError when reached. (Other WB pins in the section
wrap single expressions or IIFE function bodies and are not this shape.)

NOT reached -- no harness execution in this batch either, stated plainly:

- "283: the frame update resolves the play task" and every pin after it.
- The Q2 arms (lines 20762, 20763, 20764, 20767, 20768): still
  probe-verified only (Batch 5b: all matching on unchanged expectations).
- Pin 20760 (computed progress is eased, constant 0.31535681257253945
  corrected in Batch 5c): still solve-verified only (independent double
  solves agree to all 17 digits; product read agrees inside 1e-9). Its
  first harness execution is still pending -- the run stops before it.
- The 20859 / 20861 / 20866 family: NOT the stopping point this batch
  (the brief's expected stop assumed the run would get there; it stops
  earlier at the play()-pends pin). Remains probe-known only.
- Pin 20863, the fill-auto default pin, the sequence-seek pin, and
  Batch 5's 13 new pins at the section's end: probe-known only, no
  harness execution in any batch so far.

## Batch 5's 13 new pins

No harness execution in this batch -- the run stops at the play()-pends
pin, long before them. Stated plainly as required.

## No-regression statement

Pins 1-12 green in the harness on the committed tree with identical
labels to the Batch 5b/5c trees. Ok-count delta 3811 -> 3814 is fully
explained: +1 (pin 20687 now green instead of CHECK FAILED) +2 (the two
newly reached greens). Nothing that passed before fails now. No product
code touched; engine gitlink untouched at cc44153.

## Gates (on the exact tree committed)

- Natives: `src/Nct.Browser.Core/JavaScript/native/win-x64/JavaScriptCore.dll`
  SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`
  (verified by direct hash; 52-DLL native set untouched; no DLLs fetched).
- Checks build: separate step, exit 0, 0 errors (`checks-build-5d.txt`,
  untracked, never staged).
- Checks full run at defaults (`checks-raw-5d.txt`, untracked, never
  staged): 3814 `^ok: ` lines counted from the raw file, zero
  `CHECK FAILED` (case-sensitive scan), abort by the uncaught
  SyntaxError quoted above after raw line 4019. No hazard signature in
  the raw file, so no re-run. Read from the file, never through a
  buffering tail.
- ParityChecks build and run from
  `external\nct-layout-engine\csharp\ParityChecks`: build exit 0
  (`parity-build-5d.txt`), run exit 0 (`parity-raw-5d.txt`, tail lines
  all pass, no FAIL/Exception lines).
- Kevlar from a scratch copy (`$env:TEMP\bb-replay-5d`: copied
  `C:\dev\bb-replay`, deleted bin/obj, rewrote both project references to
  `C:\dev\nct-fix-wa`; canonical `C:\dev\bb-replay` unmodified): exit 0,
  `[replay] pass done, 0 diagnostics` (`kevlar-out-5d.txt` in the scratch
  dir).

## Named questions

None from the stop rule -- the relayout-split staging passed on its own
terms. One report-as-found item for Kavi: the pin at lines 20698-20699
(and the same-shape pins at 20704, 20706, 20712, 20716, 20931) cannot
execute as written -- a top-level `;` inside the `WB(...)` wrapper is a
static SyntaxError. Whether those pins get reworded (e.g. to WEv form) is
a staging decision for a later batch; this batch remedies nothing past
pin 20687.

## Push record

- Commit: Program.cs (relayout-split re-staging only) and
  fix-report-5d.md (named files only; raw gate files untracked, never
  staged).
- `git push agent HEAD:candidate/web-animations` -- pushed
  `8e719b2..d696acc`; verified with
  `git ls-remote agent candidate/web-animations` =
  `d696acc17e9cdccb115fc3626a7bb0c3cdbedacd`.
- Record commit (this file only): verified with the same ls-remote value.

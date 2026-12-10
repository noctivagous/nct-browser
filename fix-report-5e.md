# Fix report: Batch 5e -- the six WB-semicolon pins rephrased (five execute green; run advances to a finish() product stop)

Candidate: `candidate/web-animations` (browser only; engine gitlink untouched at cc44153).
Worktree: `C:\dev\nct-fix-wa`, detached.

## Commits

- HEAD at dispatch (verified `git rev-parse HEAD` at session start):
  `faaca2db9b486f4f0b657d1a6336aebf01b58cd2`
- Tracked tree at dispatch was clean (only pre-existing untracked raw gate
  files from earlier batches; staging directories untracked, never committed).
- This session's fix commit (six pin rephrases + this report):
  `116b55f3d5c3b0aa745838cdefdd3a46ca3568df`
- A record commit follows with the push verification, on the Batch 5b/5c/5d
  precedent (fix commit, then record commit).

Pushed with `git push agent HEAD:candidate/web-animations`; ls-remote value
recorded below.

Every added line in every file is plain ASCII ("section 283", never the
section sign).

## The six rephrased pins

The tree text of all six pins matched the brief's quotations byte for byte;
no quotation differed from the tree. Each pin keeps its expected value and
label byte-identical; only the defective WB arm is re-staged to the WEv
idiom. Companion arms (WEv playState reads, WB single-expression reads)
are untouched; pin 5's first arm is untouched.

1. Lines 20698-20699, "283: play() applies synchronously and pends
   (Chrome 158)". Committed arm:
   `WEv("waP0.play(); String(waP0.pending)") == "true"`.
   First harness outcome: PASS (raw line: `ok: 283: play() applies
   synchronously and pends (Chrome 158)`).
2. Lines 20704-20705, "283: play-then-pause pends with paused state
   (Chrome 158)". Committed arm:
   `WEv("waP1.play(); waP1.pause(); String(waP1.pending)") == "true"`.
   First harness outcome: PASS.
3. Lines 20706-20707, "283: cancel() clears pending (Chrome 158)".
   Committed arm:
   `WEv("waP1.cancel(); String(waP1.pending)") == "false"`.
   First harness outcome: PASS.
4. Lines 20712-20713, "283: CSS pause() pends (Chrome 158)". Committed arm:
   `WEv("cssA.pause(); String(cssA.pending)") == "true"`.
   First harness outcome: PASS.
5. Lines 20715-20717, "283: CSS play() repends and resumes". First arm
   `WB("cssA.pending")` unchanged (healthy single expression). Committed
   second arm:
   `WEv("cssA.play(); String(cssA.pending)") == "true"`.
   First harness outcome: PASS.
6. Lines 20931-20932, "283: commitStyles writes the group's sampled value".
   Committed arm:
   `WEv("gA.commitStyles(); String(String(waGrp.getAttribute('style')).includes('opacity: 0.75'))") == "true"`,
   mirroring the line-20837 nested-String idiom. First harness outcome:
   NONE -- the run stops at line 20736 (see below), long before this pin,
   so it has no harness execution in this batch either. The rephrase stands
   as written, unexecuted.

No pin was left unrephrased under the stop rule; every rephrase kept its
pin's statements, order, arguments, expectation and label. No named
question from the stop rule.

## How far section 283 executed in the harness

33 section-283 pins green in the harness on the committed tree, ending at
"283: replaceState reads active ...". In order past the Batch 5d stopping
point, by name with harness outcome (all PASS):

- "283: play() applies synchronously and pends (Chrome 158)"
  (rephrased pin 1)
- "283: the frame update resolves the play task"
- "283: pause-then-play pends with running state (Chrome 158)"
- "283: play-then-pause pends with paused state (Chrome 158)"
  (rephrased pin 2)
- "283: cancel() clears pending (Chrome 158)" (rephrased pin 3)
- "283: finish() clears pending (Chrome 158)"
- "283: the frame resolves the CSS pending task"
- "283: CSS pause() pends (Chrome 158)" (rephrased pin 4)
- "283: CSS play() repends and resumes" (rephrased pin 5)
- "283: the script animation samples on the page clock (saw 0.5)"
- "283: getAnimations lists the script animation with live state"
- "283: listing wrappers share the live effect"
- "283: document.timeline reads the page clock with stable identity"
- "283: script animations default to the document timeline"
- "283: ready and finished are genuine promises"
- "283: ready settles on the microtask checkpoint"
- "283: ready resolves for a running animation"
- "283: replaceState reads active (generation-ordered replace machine;
  remove never fires -- Chrome 158)"

That is 18 newly green pins past the 5d stop; 3814 + 18 = 3832 matches the
raw `^ok: ` count exactly.

The stopping point: Program.cs lines 20736-20737,

    Check(WEv("wa.finish(); wa.playState") == "finished" && WNum("wa.currentTime") == 1000,
        "283: finish() jumps to the end");

CHECK FAILED. The raw output records exactly:

    Unhandled exception. System.Exception: CHECK FAILED: 283: finish() jumps
    to the end
       at Program.<<Main>$>g__Check|0_0(Boolean condition, String name) in
    C:\dev\nct-fix-wa\src\Nct.Browser.Checks\Program.cs:line 27
       at Program.<Main>$(String[] args) in
    C:\dev\nct-fix-wa\src\Nct.Browser.Checks\Program.cs:line 20736

The Check helper throws on a failed assertion, so this CHECK FAILED aborts
the run at the first failing arm, both arms unrecorded individually: the
raw output does not say whether playState was not "finished" or
currentTime was not 1000. This is a product finding (the pin asserts new
behavior), NOT a pin-text defect and NOT a hazard signature: no
section-82 walk race, no early stall, no section-272 AV, no AbortSignal
flake. No re-run owed or taken. Reported as found; not remedied per the
brief. The run never reaches the lines past 20736, so every pin after the
stop -- including rephrased pin 6 at 20931 -- has no harness execution in
this batch.

NOT reached -- no harness execution in this batch, stated plainly:

- The Q2 arms (reverse/progress/iterationStart/localTime pins): still
  probe-verified only (Batch 5b: all matching on unchanged expectations).
- Pin 20760 (computed progress is eased, constant 0.31535681257253945
  corrected in Batch 5c): still solve-verified only. Its first harness
  execution is still pending -- the run stops before it.
- The 20859 / 20861 / 20866 family, pin 20863, the fill-auto default pin,
  the sequence-seek pins: probe-known only. The brief's expected stopping
  point (the 20859 family) was NOT reached; the run stops earlier at the
  finish() pin above.
- Batch 5's 13 new pins at the section's end: no harness execution in any
  batch so far.

## Batch 5's 13 new pins

No harness execution in this batch -- the run stops at the finish() pin,
long before them. Stated plainly as required.

## No-regression statement

Pins 1-12 green in the harness on the committed tree with identical labels
to the Batch 5b/5c/5d trees; pin 20687 green on its Batch 5d re-staged
form; the two Batch 5d greens ("pause() applies synchronously and pends",
"the frame update resolves the pause task") green. Ok-count delta
3814 -> 3832 is fully explained: the 18 newly reached greens listed above
(5 rephrased pins executing green plus 13 untouched pins executing green).
Nothing that passed before fails now. No product code touched; engine
gitlink untouched at cc44153.

## Gates (on the exact tree committed)

- Natives: `src/Nct.Browser.Core/JavaScript/native/win-x64/JavaScriptCore.dll`
  SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`
  (verified by direct hash; 52-DLL native set untouched; no DLLs fetched).
- Checks build: separate step, exit 0, 0 errors (`checks-build-5e.txt`,
  untracked, never staged).
- Checks full run at defaults (`checks-raw-5e.txt`, untracked, never
  staged): 3832 `^ok: ` lines counted from the raw file, one
  `CHECK FAILED` (case-sensitive scan) -- the finish() pin quoted above --
  aborting the run after raw line 4046. The only `Collection was modified`
  and `AbortSignal` hits in the raw file are passing pin labels in other
  sections ("ok: 269: ...", "ok: a: AbortSignal.abort() ...",
  "ok: mutation: AbortController/AbortSignal ..."), not hazard events, so
  no re-run. Read from the file, never through a buffering tail.
- ParityChecks build and run from
  `external\nct-layout-engine\csharp\ParityChecks`: build exit 0, 0 errors
  (`parity-build-5e.txt`); run exit 0, zero FAIL/Exception/CHECK FAILED
  lines (`parity-raw-5e.txt`).
- Kevlar from a scratch copy (`$env:TEMP\bb-replay-5e`: copied
  `C:\dev\bb-replay`, deleted bin/obj, rewrote both project references to
  `C:\dev\nct-fix-wa`; canonical `C:\dev\bb-replay` unmodified): exit 0,
  `[replay] pass done, 0 diagnostics` (`kevlar-out-5e.txt` in the scratch
  dir).

## Named questions

None from the stop rule -- all six rephrases preserved their pins'
expectations and labels exactly, so none was left unrephrased. One
report-as-found item for Kavi: "283: finish() jumps to the end"
(lines 20736-20737) CHECK FAILEDs in the harness on the committed tree;
the raw output does not isolate which arm (playState "finished" vs
currentTime 1000) failed. Product question for diagnosis in a later batch;
this batch remedies nothing past the six pins.

## Push record

- Fix commit: Program.cs (six WB-arm rephrases only) and fix-report-5e.md
  (named files only; raw gate files untracked, never staged).
- `git push agent HEAD:candidate/web-animations` -- pushed
  `faaca2d..116b55f`; verified with
  `git ls-remote agent candidate/web-animations` =
  `116b55f3d5c3b0aa745838cdefdd3a46ca3568df`.
- Record commit (this file only): verified with the same ls-remote value.

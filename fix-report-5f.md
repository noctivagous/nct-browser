# Fix report: Batch 5f -- the Animation state getters read the record, not the listing (Shape A)

Candidate: `candidate/web-animations` (browser only; engine gitlink untouched at cc44153).
Worktree: `C:\dev\nct-fix-wa`, detached.

## Commits

- HEAD at dispatch (verified `git rev-parse HEAD` at session start):
  `e19a5e80a30ce6bf68fd7c22b2491c832099941a`
- Tracked tree at dispatch was clean (only pre-existing untracked raw gate
  files and staging directories from earlier batches; staging directories
  untracked, never committed).
- This session's fix commit (product code only, listed below, plus this
  report):
  `76f4dfb984eaecb206cd67d895d0c9372bf8e16c`
  (first committed as 18144ce, then amended once, unpushed, to record the
  hash in the report itself).
- A record commit follows with the push verification, on the Batch
  5b/5c/5d/5e precedent (fix commit, then record commit).

Pushed with `git push agent HEAD:candidate/web-animations`; ls-remote value
recorded below.

Every added line in every file is plain ASCII (verified by scanning the
diff for non-ASCII bytes: none found; "section 283" written out, never the
section sign).

## The fix: Shape A (a bridge state query), and why

Chosen shape: A, the diagnosis's preferred shape. Reasoning: the defect is
that two getters consult a filtered listing for a record-level question, so
the repair belongs at the query layer -- one new bridge method that answers
"this record's own play state and current time at the page clock" -- rather
than at the shared lookup. A separate bridge query leaves `LookupAnimation`
and every one of its consumers byte-identical in behaviour, so there is no
per-consumer analysis to get wrong; the blast radius is exactly the two
defective arms. Shape B would have required proving a fallback harmless at
six unrelated call sites (including the `CallAnimationPlay` restart check at
line 8365, whose listing-miss branch is load-bearing). Shape A scopes the
change to the two arms the diagnosis names.

### Files and loci changed (33 insertions, 0 deletions)

1. `src\Nct.Browser.Rendering\PageAnimations.cs` -- new producer method
   `GetScriptAnimationState(string id, TimeSpan now)` next to
   `GetScriptStartTime` (lines 413-424 after the edit). It does
   `scripts.TryGetValue` (null when the record is gone), computes
   `tl = (now - record.TimelineOrigin).TotalMilliseconds`, and returns an
   `AnimationSnapshot` built with exactly the listing row's expressions:
   `record.PlayState(tl)`, `record.LocalMs(tl)`, `record.StartMs(tl)`,
   `record.Generation`, `record.ScriptId` -- but WITHOUT the finished +
   fill-None skip. The listing's skip (lines 196-201) is untouched in code
   and behaviour.
2. `src\Nct.Browser.Rendering\BrowserPageView.cs` -- internal
   `GetScriptPageAnimationState` passing `AnimationNow` (the bridge's own
   clock, the same `now` the listing path samples), plus the
   `AnimationBridge.GetScriptAnimationState` one-line forward.
3. `src\Nct.Browser.Core\JavaScript\IAnimationBridge.cs` -- the new
   `AnimationSnapshot? GetScriptAnimationState(string animationId)` query
   with its doc comment (null = no record).
4. `src\Nct.Browser.Core\JavaScript\DomBindings.cs` -- the two getter arms:
   `GetAnimationPlayState` (lines 7543-7553 after the edit) and
   `GetAnimationCurrentTime` (lines 7555-7566). Each keeps its
   `SettleAllScriptAnimations()` head call, then: when the target is a
   script animation with a bridge id and the bridge returns a record, use
   the record's own `PlayState` / `CurrentTimeMs`; otherwise fall back to
   exactly today's listing path (`LookupAnimation(...)?.PlayState ??
   "idle"`, and JS null when the snapshot is null).

### Which arms changed, and which deliberately did not

- Changed: the SCRIPT arms of `playState` and `currentTime` only, and only
  when a record exists. For a LISTED animation the read returns exactly
  today's values by construction: the new method evaluates the same
  `PlayState(tl)` / `LocalMs(tl)` expressions at the same timeline-now the
  listing loop uses (`AnimationNow` on both paths; on the harness
  ManualClock the two samples are the identical frozen instant).
- Not changed: the CSS arms of both getters (target.Js null falls through
  to the listing path, exactly as before); `GetAnimationStartTime`'s script
  arm (already record-direct via `GetScriptStartTime`; the report notes it
  stays as it was); `GetAnimationPending` (already record-direct);
  `LookupAnimation` itself and ALL its other consumers -- `GetAnimationName`
  (7615), `GetTransitionProperty` (7624), `GetAnimationEffect`'s CSS arm
  (7665), the `SetAnimationEffect` CSS arm (7739), and the
  `CallAnimationPlay` restart check (8365) -- none of which this batch
  touches, so no per-consumer behaviour change is possible.
- Not changed: `PageAnimations.GetAnimations` produces exactly the listing
  it produced before for every input; the finished + fill-None skip stands.
- Not changed: `src\Nct.Browser.Checks\Program.cs` at all; the finish() pin
  passes UNMODIFIED. No pin, expectation, label, staging, or constant
  anywhere in Program.cs was touched. Pin 20687 stands as re-staged in
  Batch 5d, pin 20760's constant stands as corrected in Batch 5c, and the
  six Batch 5e rephrases stand as committed.
- Not changed: the record's unclamped `LocalMs` past the end (the recorded
  remainder). The probe below shows it manifesting exactly as diagnosed;
  it is reported, not fixed.

The tree text at every locus matched the brief's quotations (line numbers
shifted only after my own insertions above them).

## The finish() pin's harness outcome

Program.cs lines 20736-20737, unmodified:

    Check(WEv("wa.finish(); wa.playState") == "finished" && WNum("wa.currentTime") == 1000,
        "283: finish() jumps to the end");

executes GREEN on the committed tree (raw line:
`ok: 283: finish() jumps to the end`). The first genuine product finding in
the section's tail is fixed by the diagnosed mechanism.

## Regression arms (all hold on the fixed tree)

- Pins 1-33 of section 283 (Batch 5e's green set): no regression. Section
  283 ok count moved 33 -> 36, and the full-run ok count moved 3832 ->
  3835; the delta is exactly the three newly green pins named below, and
  every previously green label is still green in the raw file.
- The getAnimations listing pins stay green -- including the pins that
  assert a finished animation's ABSENCE from listings (the fixed tree still
  unlists finished fill-auto records; probe cell 1 reads
  `waEl.getAnimations().length` = 0 and cell 2 reads listed = false, n = 0).
  Line 20743-20745 ("the id option round-trips and shows in listings") is
  NOT reached in the harness (the run stops at 20741), so its harness
  outcome is still none; the listing behaviour it pins is untouched in
  code.
- "finish() clears pending" (line 20708) and the ready/finished promise
  pins (lines 20730-20740, now including "finished settles async" and
  "finished resolves after finish()") stay green.
- Natural-finish probe arm against the FIXED build, replicated faithfully
  from `C:\dev\fxfin-probe` (read-only reference; not modified) in my own
  directory `C:\dev\nct-fix-wa\fx5f-probe` (untracked, never staged),
  `fx5f-probe-out.txt` (untracked). Actuals:
  - Cell 1 (the pin's own shape: fill auto, 500 ms run, finish(), frozen
    read): no-throw; playState "finished"; currentTime 1000 (number);
    pending false; listed n = 0. Matches the pin exactly.
  - Cell 2 (faithful natural-finish cell: fill auto, clock advanced 1100
    past the 1000 end, no finish() call, Relayout, frozen read): playState
    "finished"; currentTime 1100 (number); listed false, n = 0;
    computedTiming local = 1100, end = 1000.
  - Cell 3 (supplementary exact-end cell: fill auto, clock advanced exactly
    1000): playState "finished"; currentTime 1000; unlisted.
  - Cell 4 (fill "forwards" control, finished identically): no-throw;
    playState "finished", currentTime 1000; listed true.
  - Reading of the arm: playState "finished" holds for the natural finish;
  the finished fill-auto animation is still UNLISTED; the forwards control
  still reads "finished" / 1000 and stays listed. The one deviation from
  the arm's letter is cell 2's currentTime 1100 rather than the effect end
  1000 -- that is the RECORDED REMAINDER (unclamped `LocalMs` past the end,
  diagnosed pre-batch as computed localTime 1100), manifesting exactly as
  diagnosed, deliberately NOT clamped in this batch per the out-of-scope
  rule. Pre-fix the same cell read null; the getter now reads the record.
  At a frozen-at-end read (cell 3, like the harness pin) it reads exactly
  1000.

## How far section 283 executed in the harness

36 section-283 pins green, ending past the Batch 5e stop. In order past
"283: replaceState reads active ...", by name with harness outcome:

- "283: finish() jumps to the end" -- PASS (the batch's fix).
- "283: finished settles async" -- PASS (first harness execution).
- "283: finished resolves after finish()" -- PASS (first harness
  execution).

Stopping point: Program.cs lines 20741-20742,

    Check(WEv("window.__waEv = []; wa.addEventListener('finish', () => window.__waEv.push('ev')); wa.onfinish = () => window.__waEv.push('on'); wa.play(); wa.finish(); window.__waEv.slice().sort().join(',')") == "ev,on",
        "283: play() restarts a finished animation and finish() dispatches to listeners and onfinish");

CHECK FAILED. The raw output records exactly:

    Unhandled exception. System.Exception: CHECK FAILED: 283: play() restarts a finished animation and finish() dispatches to listeners and onfinish
       at Program.<<Main>$>g__Check|0_0(Boolean condition, String name) in C:\dev\nct-fix-wa\src\Nct.Browser.Checks\Program.cs:line 27
       at Program.<Main>$(String[] args) in C:\dev\nct-fix-wa\src\Nct.Browser.Checks\Program.cs:line 20741

The Check helper throws on a failed assertion, so this CHECK FAILED aborts
the run at the pin; the raw output does not isolate which part of the
expectation (play-restart state vs event dispatch) diverged. This pin plays
and re-finishes wa, so it exercises this batch's read path on a live
sequence -- but the failure is in the event/play-restart path, which this
batch did not touch (no change to play, finish, settle, or event code, and
no change to the `CallAnimationPlay` restart check). Reported as found, not
remedied, per the stop rule. Not a hazard signature (no section-82 walk
race, no early stall, no section-272 AV, no AbortSignal flake): no re-run
owed or taken.

NOT reached -- no harness execution in this batch, stated plainly:

- "283: the id option round-trips and shows in listings" (20743-20745).
- The cancel pins (20746-20751), pause/play/seek/rate pins (20753-20761).
- The Q2 arms (20762, 20763, 20764, 20767, 20768): still probe-verified
  only (Batch 5b). Pin 20760 (computed progress is eased, constant
  0.31535681257253945 corrected in Batch 5c): still solve-verified only.
- Rephrased pin 6 (line 20931, "commitStyles writes the group's sampled
  value"): still unexecuted in the harness.
- The 20859 / 20861 / 20866 family, pin 20863, the fill-auto default pin,
  the sequence-seek pins (20933-20936): still probe-known only. The brief's
  expected stopping point (the 20859 family) was NOT reached; the run stops
  earlier at the play-restart/event pin above.
- Batch 5's 13 new pins at the section's end: no harness execution in any
  batch so far.
- No newly reached pin's outcome in this batch plausibly changed BECAUSE of
  this fix: the two newly green promise pins assert only promise settlement
  (untouched code), and the stopping pin asserts event dispatch (untouched
  code). Both values and mechanism are as recorded above.

## Gates (on the exact tree committed)

- Natives: `src/Nct.Browser.Core/JavaScript/native/win-x64/JavaScriptCore.dll`
  SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`
  (verified by direct hash; 52-DLL native set untouched; no DLLs fetched).
- Checks build: separate step, exit 0, 0 errors (`checks-build-5f.txt`,
  untracked, never staged).
- Checks full run at defaults (`checks-raw-5f.txt`, untracked, never
  staged): 3835 `^ok: ` lines counted from the raw file (section 283: 36),
  one `CHECK FAILED` (case-sensitive scan) -- the play-restart/event pin
  quoted above -- aborting the run after raw line 4041 of 4044. The only
  `Collection was modified` hit in the raw file is a passing pin label in
  another section ("ok: 269: ..."), not a hazard event, so no re-run. Read
  from the file, never through a buffering tail.
- ParityChecks build and run from
  `external\nct-layout-engine\csharp\ParityChecks`: build exit 0, 0 errors
  (`parity-build-5f.txt`); run exit 0, zero FAIL/Exception/CHECK FAILED
  lines (`parity-raw-5f.txt`).
- Kevlar from a scratch copy (`$env:TEMP\bb-replay-5f`: copied
  `C:\dev\bb-replay`, deleted bin/obj, rewrote both project references to
  `C:\dev\nct-fix-wa`; canonical `C:\dev\bb-replay` unmodified): exit 0,
  `[replay] pass done, 0 diagnostics`.

## Named questions

One report-as-found item for Kavi (no stop-rule question was triggered --
the fix keeps every pin's expectation and label intact): "283: play()
restarts a finished animation and finish() dispatches to listeners and
onfinish" (lines 20741-20742) CHECK FAILEDs in the harness on the committed
tree; the raw output does not isolate which part diverged. Product question
for a later batch; this batch remedies nothing past the finish() pin. The
recorded `LocalMs`-unclamped-past-end remainder manifests in probe cell 2
(currentTime 1100 when advanced 1100 past a 1000 end) exactly as diagnosed;
clamping it stays out of scope.

## Push record

- Fix commit: four product files (DomBindings.cs, IAnimationBridge.cs,
  BrowserPageView.cs, PageAnimations.cs) and fix-report-5f.md (named files
  only; raw gate files, probe directory and probe output untracked, never
  staged).
- `git push agent HEAD:candidate/web-animations` -- pushed
  `e19a5e8..76f4dfb`, verified with
  `git ls-remote agent candidate/web-animations` =
  `76f4dfb984eaecb206cd67d895d0c9372bf8e16c`.
- Record commit (this file only): its own push likewise verified with
  `git ls-remote agent candidate/web-animations`.

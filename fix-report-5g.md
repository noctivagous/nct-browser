# Fix report: Batch 5g -- play() re-arms the finished cycle; the IDL on* handlers single-register

Candidate: `candidate/web-animations` (browser only; engine gitlink untouched at cc44153).
Worktree: `C:\dev\nct-fix-wa`, detached.

## Commits

- HEAD at dispatch (verified `git rev-parse HEAD` at session start):
  `511db29587a26a9e4f7c3ff40a4956706838764c`
- Tracked tree at dispatch was clean (only pre-existing untracked raw gate
  files, probe directories and staging directories from earlier batches;
  staging directories untracked, never committed).
- This batch's fix commit (product code only, listed below, plus this
  report) is recorded in the push record at the end of this file.
- A record commit follows with the push verification, on the Batch
  5b/5c/5d/5e/5f precedent (fix commit, then record commit).

Pushed with `git push agent HEAD:candidate/web-animations`; ls-remote value
recorded in the record commit.

Every added line in every file is plain ASCII (verified by scanning the
diff for non-ASCII bytes: none found; "section 283" written out, never the
section sign).

## How this batch completed (stated plainly)

The dispatched session (fix-batch-wa7, session
56211cae-6107-45d5-a3a8-05bbc7abd0dd, launched 2026-12-11 08:13 -06:00)
implemented the fix and ran the probe arms green, then launched the full
Checks run as a background process and closed its turn at 08:33 expecting
an automatic completion notice. The runtime stopped the background
process when the run ended (the batch's stderr.log records "muse:
stopping 1 background process still running after the run ended"). No
stop-report, commit, or push came from the session: the 8.2 shape.

The coordinator recovered the work from the worktree: read the full diff
(DomBindings.cs only, +46/-15), let the session's orphaned Checks-build
csc finish on its own (about 137 CPU-minutes total; the compile is the
programme's known long burn, not a defect), then ran the gates itself on
the exact tree committed (Checks build exit 0 on the incremental tree;
the full Checks run; ParityChecks; kevlar from a scratch copy -- raw
files under C:\dev\wa7-gates), wrote this report, and executed the
commit and push. The probe figures below are the session's own exported
output (`fx5g-probe-out.txt`, untracked, never staged); every other gate
figure is the coordinator's run.

## The fix (all in src\Nct.Browser.Core\JavaScript\DomBindings.cs)

Defect (A) -- play() re-arms the finished cycle, in CallAnimationPlay:

- Restart branch (the listing lookup misses): the old lifecycle's key
  (`o:js:{Seq}#{Lifecycle}` before the bump) and state are captured
  first; after `Lifecycle++` and StartScriptRecord, EnsureObserver
  creates the observer state for the post-play lifecycle (fresh
  deferred promises, FinishedSettled clear by construction). The old
  state's OnHandlers are migrated into the fresh state, and the old
  state is REMOVED from animationObservers, so it can never settle or
  fire for the new record (the brief's disarmament requirement; the
  old state shares the same Js object, so its snapshot lookup would
  otherwise find the new record).
- Listed PlayAnimation branch (no lifecycle bump -- the
  fill:forwards replay): restructured from a single statement into a
  block; after PlayAnimation it ensures the observer and, when the
  state's FinishedSettled is set, re-arms it in place through the new
  ReissueFinishedPromise helper (a fresh deferred, protected, with
  FinishedSettled cleared), so a second finish fires and the promise
  read after play() is the new, pending one.
- Handler storage choice: MIGRATION at the re-arm (over
  lifecycle-independent keying). The listener registrations already
  survive a bump (their key is the Seq, not the lifecycle); only the
  OnHandlers bookkeeping is per-lifecycle-state, and migration moves
  exactly that bookkeeping at exactly the moment the lifecycle turns
  over, leaving every other reader of OnHandlers untouched.
- Ready promise: deliberately left settled. A settled ready promise
  read after play() resolves at once, which matches a running
  animation's ready state; the reasoning is recorded in
  ReissueFinishedPromise's doc comment in the tree.
- The never-started branch is untouched: no observer is ensured
  there (a re-arm is meaningless before any settle; the first-touch
  getters create the state exactly as before).

Defect (B) -- single registration, in FireAnimationEvent: the separate
OnHandlers invocation is removed. The setter's listener-list
registration (AddListener, with RemoveListener on replacement) is THE
registration; OnHandlers remains readback and replacement bookkeeping
only. The design comment that asserted the false premise ("IDL event
handlers are not listeners in this engine...") is replaced with the
correct one. The early-out guard is unchanged: it reads OnHandlers as
a presence check, not an invocation, and under single registration an
on*-only handler is in the listener list, so every case that fired
before still dispatches -- evidenced by probe arms P5/P6/P7/P8 below,
each firing exactly once.

Defect (C) -- the getter readback follows from the migration: after a
restart, GetAnimationOnHandler looks under the current lifecycle and
finds the migrated handler (probe arms P2/P3 read back typeof
"function").

The listing's finished + fill-None skip is unchanged in code and
behaviour. No file outside DomBindings.cs changed; Program.cs is
untouched (no pin, expectation, label, staging, or constant adjusted).

## The play-restart pin's harness outcome

Program.cs lines 20741-20742, unmodified:

    Check(WEv("window.__waEv = []; wa.addEventListener('finish', () => window.__waEv.push('ev')); wa.onfinish = () => window.__waEv.push('on'); wa.play(); wa.finish(); window.__waEv.slice().sort().join(',')") == "ev,on",
        "283: play() restarts a finished animation and finish() dispatches to listeners and onfinish");

executes GREEN on the committed tree (raw line: `ok: 283: play()
restarts a finished animation and finish() dispatches to listeners and
onfinish`). The batch's target defect is fixed by the diagnosed
mechanism.

## Regression arms (all hold on the fixed tree)

- The 36 previously green section-283 pins stay green. Section 283 ok
  count moved 36 -> 44 and the full-run ok count moved 3835 -> 3843;
  the delta is exactly the eight newly green pins named in the next
  section, and every previously green label is still green in the raw
  file.
- The getAnimations listing pins stay green, including the pins that
  assert a finished animation's ABSENCE from listings (the listing is
  untouched in code; probe cell P9b reads the fill:auto twin unlisted
  after finish).
- Pin 20751, "cancel() dispatches the cancel event to listeners and
  oncancel": first harness execution, GREEN -- as the brief predicted
  from defect (B)'s fix.
- Probe arms against the fixed build, replicated from
  `C:\dev\fxplay-probe` / `C:\dev\fxplay2-probe` (read-only reference;
  not modified) in the session's own directory
  `C:\dev\nct-fix-wa\fx5g-probe` (untracked, never staged),
  `fx5g-probe-out.txt` (untracked). Actuals:
  - P0 (the pin's exact replication): setup finished promise ok;
    playState|currentTime "finished|1000"; the pin expression reads
    "ev,on"; the raw unsorted array is "ev,on"; post reads
    "finished|1000".
  - P2 (split reads): nothing fires at play() alone (array empty);
    the onfinish readback after play() reads "function" (defect C's
    arm); after finish() the array is exactly "ev,on", and stays
    "ev,on" after pump+frame.
  - P3 (the masking-read shape -- a .finished read between play()
    and finish()): readback "function"; finish#2 "ev,on"; the
    restarted lifecycle's finished promise resolves "ok"; after pump
    "ev,on". Identical to the no-read shapes: the masking reads no
    longer matter.
  - P4 (the late-read shape): play()+finish() back to back reads
    "ev,on" immediately; the .finished read after finish#2 resolves
    "ok" after a pump; the array stays "ev,on".
  - P5 (plain first finish, listener then onfinish): "ev,on"
    immediately and after pump -- once each (defect B's arm).
  - P6 (plain first finish, onfinish then listener): "on,ev" --
    once each, in registration order.
  - P7 (natural finish, listener + onfinish): playState settles to
    "finished"; the array is "ev,on" -- once each.
  - P8 (cancel control, the pin 20751 shape): oncancel readback
    "function"; after cancel the array is "on,ev" -- once each. The
    diagnosed build read "on,ev,on".
  - P9 (fill:forwards restart): finish#1 "ev,on", still listed; the
    .finished read right after play() PENDS ("?") -- the promise was
    reissued, not the settled one; nothing new fires at play() alone;
    readback after play() "function"; finish#2 fires again
    (cumulative "ev,on,ev,on"); the reissued promise resolves "ok"
    after a pump. P9b controls: the fill:forwards animation stays
    listed after finish#2; the fill:auto twin is unlisted after
    finish.

## How far section 283 executed in the harness

44 section-283 pins green. Newly reached past the Batch 5f stopping
point, by name with harness outcome:

- "283: play() restarts a finished animation and finish() dispatches
  to listeners and onfinish" -- PASS (the batch's fix).
- "283: the id option round-trips and shows in listings" -- PASS
  (first harness execution).
- "283: cancel() idles with null current time" -- PASS (first
  harness execution).
- "283: cancel() settles finished async" -- PASS (first harness
  execution).
- "283: cancel() rejects finished with AbortError (Chrome 158)" --
  PASS (first harness execution).
- "283: cancel() dispatches the cancel event to listeners and
  oncancel" -- PASS (first harness execution; the brief's regression
  arm).
- "283: pause() and play() work on script animations" -- PASS (first
  harness execution).
- "283: currentTime seeks (paused)" -- PASS (first harness
  execution).

Stopping point: Program.cs line 20757,

    Check(WNum("waS.startTime = 200; waS.currentTime") == -200, "283: startTime shifts currentTime (Chrome 158: 200 -> -200)");

CHECK FAILED. The error stream records exactly:

    Unhandled exception. System.Exception: CHECK FAILED: 283: startTime shifts currentTime (Chrome 158: 200 -> -200)
       at Program.<<Main>$>g__Check|0_0(Boolean condition, String name) in C:\dev\nct-fix-wa\src\Nct.Browser.Checks\Program.cs:line 27
       at Program.<Main>$(String[] args) in C:\dev\nct-fix-wa\src\Nct.Browser.Checks\Program.cs:line 20757

The Check helper throws on a failed assertion, so this CHECK FAILED
aborts the run at the pin (run exit -532462766, the unhandled-exception
abort; the raw stdout consequently records 0 CHECK FAILED lines -- the
failure lives in the error stream, per the programme's counting
discipline). The raw output does not isolate the actual value the
startTime read produced. This is NOT a hazard signature (no section-82
walk race, no early stall, no section-272 AV, no AbortSignal.timeout
flake): no re-run owed or taken. The pin is reported as found, not
remedied, per the stop rule; it is named for a follow-on batch below.

NOT reached -- no harness execution in this batch, stated plainly:

- The playbackRate pins (20758-20761).
- "reverse() flips the rate and jumps to the end" (20762-20763).
- Pin "computed progress is eased (Chrome 158: ease-in at half reads
  ~0.315)" (20764-20765; Batch 5c's record names it pin 20760 by its
  then-line; its constant stands as corrected in Batch 5c): still
  solve-verified and probe-verified only.
- The Q2 computed-timing arms (20766 onward): still probe-verified
  only (Batch 5b).
- The CSS-effect family (20857 onward: the synthesised-effect
  identity pin, getComputedTiming, updateTiming, setKeyframes,
  effect assignment): still probe-known only. The 5f-era expected
  stopping point (this family) was NOT reached; the run stops
  earlier, at the startTime pin above.
- The fill-auto default pin: still probe-known only.
- Rephrased pin 6 (lines 20931-20932, "commitStyles writes the
  group's sampled value"): still unexecuted in the harness.
- The sequence-seek pins (lines 20933-20936): still probe-known
  only.
- Batch 5's 13 new pins at the section's end (lines 20947-20999):
  no harness execution in any batch so far.

No newly reached pin's outcome plausibly changed BECAUSE of this
fix, beyond the two the brief named in advance: the play-restart pin
(the fix's subject) and pin 20751 (defect B's single-fire). The
startTime pin neither restarts an animation nor reads an on*
handler, and the startTime setter is untouched code in this diff;
its failure is recorded as an independent product question.

## Gates (on the exact tree committed; coordinator-run, see above)

- Natives: `src/Nct.Browser.Core/JavaScript/native/win-x64/JavaScriptCore.dll`
  SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`
  (52-DLL native set untouched; no DLLs fetched). The Checks build
  output carries the same hash (verified in the coordinator's gate
  summary).
- Checks build: separate step, exit 0 (`C:\dev\wa7-gates\checks-build.txt`).
- Checks full run at defaults (`C:\dev\wa7-gates\checks-raw.txt`):
  3843 `^ok: ` lines counted from the raw file (section 283: 44),
  aborting at the line-20757 CHECK FAILED recorded above (the failure
  text is in `C:\dev\wa7-gates\checks-err.txt`). Counting note: the
  raw file's first line carries a BOM, so a line-anchored grep counts
  3842; the occurrence count and the gate script's regex count agree
  at 3843.
- ParityChecks build and run from
  `external\nct-layout-engine\csharp\ParityChecks`: build exit 0,
  run exit 0, zero FAIL/Exception/CHECK FAILED lines.
- Kevlar from a scratch copy (`C:\dev\wa7-gates\bb-replay-5g`: copied
  `C:\dev\bb-replay`, deleted bin/obj, rewrote both project
  references to `C:\dev\nct-fix-wa`; canonical `C:\dev\bb-replay`
  unmodified, Program.cs SHA-256
  5129A42428F7ACAEC5AB486DBA3D00C647709D92257A3BBA02F35F1842EFFC62
  verified before and after): exit 0, `[replay] pass done, 0
  diagnostics`.

## Named questions

For a follow-on batch under the standing rule (returned named, with
evidence; nothing here was remedied or worked around):

1. NEW NAMED DEFECT -- pin 20757, "startTime shifts currentTime
   (Chrome 158: 200 -> -200)", fails on its first harness execution.
   The pin's sequence: waS is paused (previous pin) with currentTime
   seeked to 250; setting `waS.startTime = 200` should read back
   currentTime -200 per the pin's Chrome 158 expectation. The
   product reads otherwise; the harness actual is not isolated by
   the raw output, so the follow-on batch starts with a probe
   diagnosis of the startTime setter's arithmetic on a paused
   script animation.
2. Everything past line 20757 remains unexecuted, in the order
   listed under "NOT reached" above; the CSS-effect family keeps
   its standing as the expected stopping point once 20757 clears.
3. The recorded `LocalMs`-unclamped-past-end remainder stands
   untouched by this batch, as does the dead-lifecycle observer
   growth observation -- the re-arm's old-state removal bounds the
   growth for the play-restart path specifically (one state is
   removed per restart), which is the extent the brief authorized.

## Push record

- Fix commit: DomBindings.cs and fix-report-5g.md (named files
  only; raw gate files, probe directories and probe outputs
  untracked, never staged). Its hash and the ls-remote verification
  are recorded in the record commit that follows, on the Batch
  5b-5f precedent.

- Fix commit hash: 1d83ba126fc7f60906a0e5d92148089f366bfc46
  (2 files changed, 342 insertions, 15 deletions: DomBindings.cs
  +46/-15 and this report).
- `git push agent HEAD:candidate/web-animations`:
  `511db29..1d83ba1  HEAD -> candidate/web-animations`.
- `git ls-remote agent candidate/web-animations` =
  `1d83ba126fc7f60906a0e5d92148089f366bfc46` -- the remote candidate
  head equals the fix commit.
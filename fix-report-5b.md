# Fix report: Batch 5b (parts 1 and 2) -- section 283 Q1 rephrases and Q2 observer-at-animate

Candidate: `candidate/web-animations` (browser only; engine gitlink untouched at cc44153).
Worktree: `C:\dev\nct-fix-wa`, detached.

## Commits

- HEAD at dispatch (verified `git rev-parse HEAD` at session start):
  `8f25c23fa02425fbd9b14269a13dfab285c0d378`
- Part 1 commit (Program.cs only, 10 insertions / 10 deletions):
  `bf185f1` "Batch 5b part 1 (Q1): rephrase the ten WB(var) pins in section 283"
- Part 2 commit (this session, DomBindings.cs + this report): recorded below.

Pushed with `git push agent HEAD:candidate/web-animations`; ls-remote value recorded below.

Every added line in every file is plain ASCII ("section 283", never the section sign).

## Part 1 (Q1) -- history as it stands

Part 1 rephrased the ten `WB("var ...")` pins in Checks section 283 to the
section's healthy idiom (stage the var inside a `WEv` script, wrap the read in
`String(...)` inside the same script). Kavi read the full diff: exactly the
ten first arms, every expectation and label byte-identical. Part 1's session
died mid-gate-run (the process tree vanished during its first Checks run; no
stop-report, no commit, no push). Kavi's recovery re-ran the gates on the
identical tree: Checks build exit 0 (natives hash verified), Checks 3,811 ok
/ 1 CHECK FAILED, ParityChecks exit 0. The one failure is the first rephrased
pin itself, line 20687, on its EXPECTATION. The suite aborts there, so pins
after 20687 still have no harness execution. Kevlar was not run on the part-1
tree by anyone. This session committed part 1 unchanged as `bf185f1` (step 2
of the order of work) before doing any part-2 work.

## Part 2 (Q2) -- the ruled fix

Ruling (user's, in substance): the animation's timing observer / playback
state is created at animate() -- when Element.animate() creates the
animation -- so getComputedTiming() reads report the real progress/localTime
(including after pause-and-seek) without any prior ready/finished/on-handler
read; the ready/finished promises are meaningful from creation.

Locus (established from the code before editing, as briefed): in
`src\Nct.Browser.Core\JavaScript\DomBindings.cs`, observers
(`AnimationObserverState` in `animationObservers`, built by `EnsureObserver`)
are created only in the `ready`/`finished` getters (`GetAnimationReady`,
`GetAnimationFinished`), the on-handler setters (`SetAnimationOnHandler`),
the persist path, and the cancel path (`CallAnimationCancel` marks
`CancelledFlag` via `EnsureObserver`). `CallAnimate` created the
`JsAnimationState`, the bridge record (`CreateScriptAnimation`),
registered it and settled, but never called `EnsureObserver`.
`CallEffectGetComputedTiming` looks up its owner as the observer whose
`Js.Effect` is the effect and whose `BridgeId` is non-null; with no observer
the lookup misses and it falls back to `LocalComputedTiming`, which reports
null progress/localTime/currentIteration. That is the never-played shape the
Batch 5 probe measured (computed reads null after pause+seek with no prior
observer-creating read). No other creation path changed: the `Animation`
constructor (`ConstructAnimationFromHost`) deliberately creates no host record
until `play()` (idle, null times -- pinned), and CSS animations ride the
record/generation path. Both are reported by name below as out of scope, not
changed.

Fix (only product change in this batch): at the end of `CallAnimate`, by the
same construction the lazy path uses -- build the script-animation wrapper,
`EnsureObserver(new AnimationTarget(bindings, js.BridgeId ?? "", -1, js),
wrapper)`, then `SettleAllScriptAnimations()`, and return the wrapper. So
every later read, including `getComputedTiming()`, observes the live record
from the start, and the ready promise settles from creation. No pin changed.
No expectation changed. No staging changed.

## Gates (on the exact tree committed as part 2)

- Natives: `src/Nct.Browser.Core/JavaScript/native/win-x64/JavaScriptCore.dll`
  SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`
  (52 DLLs); staged pre-existing native set, untouched by this session.
- Checks build: separate step, exit 0, 0 errors (345 warnings, all
  pre-existing nullability/unused-local classes also present without this
  change).
- Checks full run at defaults (`checks-raw6b.txt`): 3,811 `^ok: ` lines,
  one `CHECK FAILED`, at line 20687
  ("283: a fresh CSS animation reports pending until the next frame
  (Chrome 158)"). The run stops there by harness design (throw on failure).
  Pins 1-12 of section 283 are green on the fixed tree, byte-identical
  figures to Kavi's part-1 recovery run (3811/1): the Q2 change alters
  nothing up to the stop. No hazard signature (no section-82 walk race, no
  early stall, no 272 AV, no AbortSignal flake, no external death), so no
  re-run was owed or taken; the stop is the deterministic expected outcome,
  not a hazard.
- ParityChecks build and run from
  `external\nct-layout-engine\csharp\ParityChecks`: build exit 0, run exit 0
  (`parity-raw6b.txt`).
- Kevlar from a scratch copy (`$env:TEMP\bb-replay-wa`: copied
  `C:\dev\bb-replay`, deleted bin/obj, rewrote both project references to
  `C:\dev\nct-fix-wa`; canonical `C:\dev\bb-replay` unmodified): exit 0,
  `[replay] pass done, 0 diagnostics` (`kevlar-out.txt` in the scratch dir).
- Scratch probe (`$env:TEMP\probe-q2b`, TEMP-only, never committed): replicates
  the section-283 pin order with the harness's Relayout/clock/pump steps and
  records measured-vs-expected without aborting. It necessarily differs from
  the harness in two ways: it continues past failures instead of throwing,
  and it wraps crash-prone reads in try/catch (reported as THREW) so later
  pins are still measured. Full outputs kept in the scratch dir:
  `probe-out.txt` (fixed tree) and `probe-out-before.txt` (part-1 tree, Q2
  fix stashed).

## The six Q2 arms (probe-verified on the fixed tree; harness blocked at 20687)

Before-values are from `probe-out-before.txt` (part-1 tree): computed reads
are null/NaN with no prior observer-creating read -- the ruled defect.

- 20760 eased progress: before NaN; after 0.3153568125058931 vs pin constant
  0.31535673426536154, diff 7.8e-8, tolerance 1e-9 -- DOES NOT MATCH (see
  named question 2 below). The mechanism is fixed (real eased value, not
  null); the constant is not reproducible at 1e-9.
- 20762 iterationStart progress 0.75: before NaN; after 0.75 -- MATCH.
- 20763 currentIteration 0: before NaN; after 0 -- MATCH.
- 20764 localTime 250: before NaN; after 250 -- MATCH.
- 20767 delay progress "null": before "null"; after "null" -- MATCH
  (unchanged: the delay region still reports null progress by design).
- 20768 delay localTime 0: before NaN; after 0 -- MATCH.

## The nine remaining rephrased pins (probe-verified on the fixed tree)

- 20689 pause-pends: MATCH (true/paused; frame resolves to false/paused).
- 20698 pause-then-play pends: MATCH (true/running).
- 20704 finish clears pending: MATCH (false).
- 20826 transition finish: MATCH (idle).
- 20833 commitStyles transition: MATCH (true).
- 20841 CSS effect KeyframeEffect: MATCH (true).
- 20863 effect assignment: measured false vs true -- DOES NOT MATCH (see
  named question 3; identical before/after).
- 20904 empty group: MATCH (true).
- 20935 group effect assignment: MATCH (true).

## Batch 5's 13 new pins

The harness executed none of them (it stops at 20687). Per the brief no
probe-verification was owed or taken for them.

## Any other tail pin whose outcome changes: none

Before/after (part-1 tree vs fixed tree) is identical for every measured pin
except the six Q2 arms above, which move null/NaN to the real values. In
particular the probe records these pre-existing tail findings identically on
both trees (all out of Q2 scope; the Q2 diff touches only `CallAnimate` and
none of these paths):

- fill-auto fixture: `getComputedStyle(waFresh).opacity` reads "" (empty
  string, typeof string), not "1" -- the harness pin expects "1".
- 20859/20861 (CSS updateTiming/setKeyframes lines): the read after
  `cssEff.updateTiming({duration: 500})` throws TypeError because
  `cssA.effect` is null. Mechanism: at that point the page clock is at
  1750 ms while the override shrinks the CSS record to end at 500 ms with
  fill none, so `PageAnimations.GetAnimations` skips it (After phase,
  fill none -- the same rule the replace machine cites), `LookupAnimation`
  misses, and `GetAnimationEffect` returns null. In the harness this would
  be an uncaught exception, not a CHECK FAILED.
- 20866 (effect-null line): throws TypeError for the same reason
  (null.getKeyframes).
- Sequence seek: `new Animation(new SequenceEffect(...))` + `pause()` +
  `currentTime = 2500` leaves `getComputedStyle(waGrp).opacity` at 0.75
  (the group's value) instead of 0.25: `pause()` and the `currentTime`
  setter are both no-ops on a never-started constructed animation
  (`BridgeId` null), so the sequence never starts and only the group
  samples. Group parallel sample itself reads 0.75 -- MATCH.
- Stop-level easing pace (0.75 reads ~0.658): reads 0.657678, in range.

## Pin 20687 (the expected blocker)

On the fixed tree the harness still reports CHECK FAILED at line 20687, and
the probe re-measures `String(cssA.pending)` as false at the harness's exact
state -- before/after identity with Kavi's part-1 recovery run, which
confirms the Q2 mechanism does not touch the CSS pending path (as ruled).
Kavi's scratch probe established the mechanism: pending reads true after
`RunScriptsAsync` before the setup Relayout and false after it, because the
section setup (Program.cs 20649-20655) relayouts before pin 1 and that frame
resolves the CSS pending task -- exactly the section header's stated premise
(pending reads true until the next frame update resolves it), consistent with
the later pin expecting `cssA.pending == "false"`. The product behaves per
its premise at every measured point; the pin's expectation is unreachable in
the harness's own sequence. Correcting it is outside this batch's authority
(Batch 4d precedent), so it was left unchanged per the brief.

## Landing condition: NOT MET

The candidate lands only after section 283's tail executes END TO END in the
harness. That condition is NOT MET: the harness stops at pin 20687's
expectation, which needs Kavi's explicit authorization for that pin. Behind
it the probe finds further latent tail blockers that will each need the same
treatment or an out-of-scope product fix before the tail can run end to end:
the 20760 constant precision, the 20859-family CSS-effect-after-unlist
throws (20859, 20861, 20866), the 20863 assignment read, the fill-auto
default, and the sequence seek on a never-started constructed animation.
Q2 itself is implemented as ruled and verified as far as the evidence
reaches: 5 of 6 arms match, the 9 rephrased pins measure 8 of 9
(20863 blocked by the pre-existing unlist), gates are green to the
deterministic stop.

## Named questions produced at the stop boundary

1. Pin 20687's expectation (`String(cssA.pending) == "true"` unreachable
   after the setup frame; Batch 4d precedent: needs Kavi's authorization
   for that pin).
2. Pin 20760's constant (pin 0.31535673426536154 vs bridge
   0.3153568125058931; an independent double-precision solve of
   cubic-bezier(0.42, 0, 1, 1) at x = 0.5 gives 0.31535681257253945,
   agreeing with the bridge to 6.7e-11 -- the constant differs from the
   mathematical value by 7.8e-8, 78x the pin's 1e-9 tolerance).
3. The CSS-effect-after-unlist family (20859, 20861, 20863, 20866):
   shrinking the CSS record below the elapsed clock unlists it and the
   effect getter returns null. Fixing that is a product-design decision
   beyond "create the observer at animate()", so it was not changed.
4. The fill-auto default ("" vs "1") and the never-started sequence seek
   (pause/currentTime no-ops before play): same boundary, not changed.

## Push record

- Part-2 commit: DomBindings.cs and fix-report-5b.md (named files only;
  raw gate files and scratch probes untracked, never staged).
- `git push agent HEAD:candidate/web-animations` -- pushed
  `8f25c23..d2e4f24` (both part-1 and part-2 commits), verified with
  `git ls-remote agent candidate/web-animations` =
  `d2e4f24dba6fdf2976c29760bdcc06e1f6effda7`.


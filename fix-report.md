# Fix report: candidate/web-animations Batch 5 (four executed findings)

HEAD before: aca2edd50928f69abff3136059059df5e3df631b (verified at
session start; tree clean; `git ls-remote agent
candidate/web-animations` matched).
HEAD after: (filled after the fix commit; push verified by ls-remote
-- see Push verification below).
Natives: JavaScriptCore.dll in the Checks build output hashes
SHA-256 EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52,
re-verified after the fix build.

Scope respected: only DomBindings.cs (constructor installation,
instance identity, script linear stops, hasInstance arms, animate
effect wrapper completion), CssAnimationTiming.cs (steps None
evaluation), section 283 pins, and this report. No engine files, no
gitlink move, no rebase. AnimationEffect and AnimationTimeline were
not invented. The checklist's PARTIAL/ABSENT rows stand.

## Finding 1 -- WAAPI constructors are real functions now

Locus as established: InstallWebAnimations in
src/Nct.Browser.Core/JavaScript/DomBindings.cs (was lines
8560-8634). All five globals were JSObjectMakeConstructor class
objects, which report typeof "object" on this JavaScriptCore build
(already documented in-repo at the MakeInterface and Blob sites
and measured in Checks section 83) -- hence the pin-2 abort.
Fix: each global is now an evaluated JS function carrying the Web
Animations IDL name and length (Animation 0, KeyframeEffect 2,
DocumentTimeline 0, GroupEffect 1, SequenceEffect 1; the checklist
census does not record lengths, so the brief's IDL values were
taken). Each forwards to a new __nctConstruct* host builder
(CallHostFunction dispatch cases) that runs a refactored instance
core (ConstructAnimationFromHost,
ConstructKeyframeEffectFromHost, ConstructDocumentTimelineFromHost,
ConstructGroupChildrenFromHost); the static CallAsConstructor
callbacks remain for the class slots and delegate to the cores.
Each ctor has a fresh .prototype object with the constructor link
only. Instance creation is untouched (same JSObjectMake classes),
so the hasInstance identity and pin 20664's premise stand;
interfaceNames now points at the new functions and
InstallHasInstance was re-run after each SetGlobal.
Pin 20664 STANDS AS WRITTEN (no re-base): wa.constructor.name
still reads "Object" (verified green in the harness run and in
the probe below).
On `typeof document.timeline` reading "function": explained, not
changed. The singleton timelineWrapper is a JSObjectMake instance
of documentTimelineClass, whose class defines callAsFunction
(throwWithoutNew); instances of such a class are callable on this
build, hence typeof "function". Pre-existing, no pin asserts on
it, out of scope.
Constructor enumeration, measured on the fixed build via a
scratch probe (same product code; the harness pins sit past the
abort, see Section 283 result):

| constructor | typeof | .name | .length | new yields instanceof |
|---|---|---|---|---|
| Animation | function | Animation | 0 | true |
| KeyframeEffect | function | KeyframeEffect | 2 | true |
| DocumentTimeline | function | DocumentTimeline | 0 | true |
| GroupEffect | function | GroupEffect | 1 | true |
| SequenceEffect | function | SequenceEffect | 1 | true |

Animation.prototype is an object and
Animation.prototype.constructor === Animation reads true. Pin 2
(typeof Animation/KeyFrameEffect/DocumentTimeline == "function")
is green in the harness run.

## Finding 2 -- script-side linear() distribution fixed

Locus as established: TryParseScriptLinearStops in DomBindings.cs
was the defective copy (formula (k-i+1)/(run-i+1)). The
getTiming().easing readback is the normalized string stored at
parse time by TryParseScriptEasing, and the sampler re-parses that
string through Rendering's TryParseEasing (PageAnimations.cs
lines 271, 586, 1112), so the defect reached both the readback
and sampling. Rendering's TryParseLinearStops (4-branch) already
agrees with Chrome and was NOT touched. Fix: the script copy now
mirrors that distribution (first unpositioned stop 0%, last 100%,
interior runs split evenly). Measured on the fixed build via
`new KeyframeEffect(el, [...], {duration:1000, easing})` and
getTiming().easing: linear(0, 1) reads exactly
"linear(0 0%, 1 100%)" and linear(0, 0.25, 1) reads exactly
"linear(0 0%, 0.25 50%, 1 100%)" -- the Chrome strings.

## Finding 3 -- GroupEffect / SequenceEffect instanceof arms added

Locus as established: the InterfaceHasInstance WAAPI arm
(DomBindings.cs, was around line 20411) answered only Animation,
KeyframeEffect and DocumentTimeline, so group/sequence wrappers
(JsEffectHolder-backed) fell through to the KeyframeEffect arm.
Fix: the arm now covers all five names and keys on the holder's
record Kind (keyframe/group/sequence); the KeyframeEffect arm's
answers for real keyframe effects are unchanged. Measured matrix
on the fixed build: group instance GvG true / GvKF false / GvS
false; sequence instance SvS true / SvKF false / SvG false;
keyframe instance KFvKF true / KFvG false / KFvS false.

## Finding 4 -- steps() jump-none evaluates per spec

Locus as established: StepsTiming.Evaluate in
src/Nct.Browser.Rendering/CssAnimationTiming.cs treated None as
End. The evaluation is shared (CSS Parse/ParseSteps, script
TryParseEasing, and the sampler all use it), so fixing it once is
the same defect, in scope; the parse mapping of "jump-none" to
StepJump.None was already correct and untouched. Fix: the None
branch returns 0 at/below 0, 1 at/above 1, and
floor(x*n)/(n-1) inside (0 interior for n == 1); the wrong
"End and None pace identically" comment corrected. Start/End/Both
audited against the Chrome arms while open -- all match, not
changed. Measured on the fixed build through TryParseEasing /
Evaluate (the entry probe 4 used): jump-none 0.25->0, 0.5->1,
0.75->1; jump-end 0->0, 0.5->0.5; jump-both
0.25->0.3333333333333333, 0.5/0.75->0.6666666666666666;
jump-start 0.25->0.5, 0.5->1, 0.75->1. Pins: 3 direct C# pins on
TryParseEasing+Evaluate (the Rendering IVT to Checks covers
this); the section's pause-and-seek progress idiom cannot serve
because getComputedTiming reports null progress until a
ready/finished read creates the observer -- recorded as named
question Q2 below.

## Fifth executed finding (gate-demanded completion, no pin changed)

Execution exposed one further defect past finding 1: Element.animate()
never created the effect wrapper (CallAnimate built the
JsEffectState but left Wrapper zero), so wa.effect read null and
the run aborted at existing pin 7 (`wa.effect instanceof
KeyframeEffect`) even with the old arm. This is the same
file/mechanism locus (WAAPI instance identity in DomBindings.cs),
changes no existing pin, and needs no design judgement: CallAnimate
now allocates the JsEffectHolder wrapper with keyframeEffectClass
(exactly the ConstructKeyframeEffectFromHost pattern); listings
share it through the Js state, preserving identity. Verified by
execution: harness pins 7 through 12 green
(effect instanceof, target identity, getTiming echo,
duration/fill defaults, getKeyframes shape, lone keyframe).

## Section 283 result: NOT end to end (stopped, two named questions)

Checks build exit 0. Full Checks at defaults, raw file
checks-raw3.txt: 3811 lines starting `ok: `, 0 lines containing
`CHECK FAILED`. Arithmetic: baseline 3800 + pins 2 through 12
(11 pins) = 3811 -- the abort sits at existing pin line 20687,
so all 13 new pins (appended at the section end) never executed
in the harness; their product behavior is verified by the scratch
probe with the measured values quoted above. Pin 20664 stands
(all 120 existing pins keep their expectations; none changed).
No documented hazard signature appeared in three runs (no
section-82 walk race, no early-suite stall, no section-272
storage AV, no AbortSignal.timeout flake); the abort is
deterministic -- an uncaught SyntaxError, not a CHECK FAILED and
not a product failure.
The 3811 figure was stable across runs (checks-raw2.txt and
checks-raw3.txt identical counts).

## Gates

- Checks build: exit 0 (0 errors). Native hash verified above.
- Checks run: 3811 ok / 0 CHECK FAILED; deterministic abort at
  existing pin line 20687 (see Q1).
- ParityChecks (engine untouched, regression only): build exit 0,
  run exit 0 (parity-raw.txt, 11 lines, all passed).
- Kevlar from scratch copy
  (C:\Users\jprat\AppData\Local\Temp\bb-fixwa, refs rewritten to
  this worktree; canonical C:\dev\bb-replay untouched): build
  exit 0, run exit 0, 0 diagnostics ("[replay] pass done,
  0 diagnostics").
- Raw files kept untracked in the worktree: checks-raw.txt,
  checks-raw2.txt, checks-raw3.txt, parity-raw.txt. Scratch probe
  (not committed, TEMP only): fbprobe sources and outputs under
  C:\Users\jprat\AppData\Local\Temp\fbprobe*.

## Named questions for Kavi (stop rule produced these)

Q1 -- existing pin form blocks the gate. Ten existing pins use
`WB("var ...")` (lines 20687, 20689, 20698, 20704, 20826, 20833,
20841, 20863, 20904, 20935). WB wraps its argument in String(...),
so each evaluates `String(var ...)` -- a syntax error in every JS
engine; the harness aborts with an uncaught JavaScriptException
at the first (20687). Request: authorize the mechanical rephrase
(stage via WEv, read via WB/WEv-String) with expectations
unchanged, or direct an alternative. My three new instanceof pins
originally copied the idiom and have been corrected to the
WEv-String form within my own added lines.
Q2 -- computed-timing observer gating. getComputedTiming() on a
fresh script animation reports the never-played shape (null
progress/localTime) until a ready/finished/on-handler read
creates the observer (DomBindings.cs: observers are created only
in the ready/finished/on-handler getters and the cancel path;
CallEffectGetComputedTiming falls back to LocalComputedTiming
otherwise). Existing pins 20760, 20762-20764, 20767-20768 read
progress/localTime after pause-and-seek with no prior
ready/finished read and are predicted to fail on this mechanism
(established by code and by probe: computed reads null after
pause+seek). Request: Kavi's mechanism decision (e.g. ensure the
observer on computed-timing read vs. create it at animate()) --
a design judgement, out of scope for this batch.
(Charter answer: none beyond Q1/Q2. Everything on the named side
-- the four fixes, the 13 new pins, the wrapper completion -- is
done. No existing pin's expectation was changed.)

## Push verification

HEAD after: e2a6ec539ae8097d8c71e75505ff8cb7b007db0e ("Batch 5
web-animations fixes: real WAAPI constructors, linear stops,
group/sequence instanceof, steps jump-none"; 4 files, named only).
Push: `git push agent HEAD:candidate/web-animations` fast-forward
aca2edd..e2a6ec5; `git ls-remote agent candidate/web-animations`
reads e2a6ec539ae8097d8c71e75505ff8cb7b007db0e. The post-push
values in this section were recorded in a second commit touching
only this file, pushed the same way and verified again by
ls-remote (final message carries both hashes).

# Fix report: Batch 5c -- pin 20760 constant corrected, pin 20687 stop rule fired

Candidate: `candidate/web-animations` (browser only; engine gitlink untouched at cc44153).
Worktree: `C:\dev\nct-fix-wa`, detached.

## Commits

- HEAD at dispatch (verified `git rev-parse HEAD` at session start):
  `d988b49ab65fc2ca2d11515514bbb0623e65585b`
- This session's commit (Program.cs one-line constant change + this report):
  recorded below.
- Tracked tree at dispatch was clean (only pre-existing untracked raw gate
  files from earlier batches; staging directories untracked, never committed).

Pushed with `git push agent HEAD:candidate/web-animations`; ls-remote value
recorded below.

Every added line in every file is plain ASCII ("section 283", never the
section sign).

## Kavi's authorization and grounds (both corrections, as briefed)

Correction 1 (pin 20687, STAGING): the expectation value "true" is correct
for a genuinely fresh CSS animation; what is wrong is the pin's staging --
it reads #c's load-time animation after the section setup's Relayout(400,
300) at Program.cs line 20655 has already resolved its pending task (Batch
5b probe: pending true after RunScriptsAsync, false after the setup
relayout). Authorized shape: create a FRESH CSS animation inside the pin's
own script -- after setup, before any further frame or relayout -- and read
THAT animation's pending in the same evaluation, on the original
expectation "true" and byte-identical label. Constraints: cssA binding
unchanged (later pins read cssA as #c's load-time animation); fresh
animation on a separate element under a different variable; create, apply,
read and remove all inside the pin's one script; no Relayout, clock
advance, or other frame step between creation and read. Stop rule: if a
fresh CSS animation cannot be created-and-read synchronously (empty
getAnimations(), or pending false in every variant tried), STOP -- do not
flip the expectation, do not restructure the setup, do not move the pin;
record variants and reads as the batch's named question.

Correction 2 (pin 20760, CONSTANT): the product reads 0.3153568125058931
for cubic-bezier(0.42, 0, 1, 1) at x = 0.5; Batch 5b's independent solve
gives 0.31535681257253945 (agrees to 6.7e-11, inside the 1e-9 tolerance);
the pin's recorded constant 0.31535673426536154 disagrees with both by
7.8e-8, outside its own tolerance. The constant is the defect; the product
is right. Authorized change: replace ONLY the constant literal with my own
independently derived value. If my solve instead agreed with the OLD
constant, stop and report.

## Correction 1 as committed: REVERTED per the stop rule (named question below)

The brief's concrete shape was implemented verbatim (one adaptation, noted)
and verified by the harness run itself:

    Check(WEv("var cssA = document.getElementById('c').getAnimations()[0]; var waCssFreshEl = document.createElement('div'); waCssFreshEl.style.animation = 'waCss 2s linear'; document.body.appendChild(waCssFreshEl); var waCssFreshPending = String(waCssFreshEl.getAnimations()[0].pending); document.body.removeChild(waCssFreshEl); waCssFreshPending") == "true",
        "283: a fresh CSS animation reports pending until the next frame (Chrome 158)");

Adaptation: `document.body.removeChild(waCssFreshEl)` in place of the
brief's `el.remove()` -- the engine binds removeChild (DomBindings.cs
CallRemoveChild) and binds no `remove` method; removal verified working
(probe body children return to 3). Label byte-identical, expectation
"true", cssA binding verbatim, separate element/variable, single
evaluation, no frame step.

Harness outcome: the re-staged pin THREW instead of passing --
`Nct.Browser.Core.JavaScript.JavaScriptException: TypeError: undefined is
not an object (evaluating 'waCssFreshEl.getAnimations()[0].pending')` at
Program.cs line 20687; `getAnimations()` on the fresh element comes back
empty synchronously. That is the stop rule's first named case, measured in
the harness (run: 3811 ok, abort at 20687).

Diagnosis probe ($env:TEMP\probe-5c, TEMP-only, replicates the section-283
setup byte-for-byte through the preamble): five synchronous style
application variants ALL list zero animations (style round-trips, computed
animationName empty, length 0):

- V1 shorthand set-then-append: `[waCss 2s linear||0]`
- V1b append-then-set: `[waCss 2s linear||0]`
- V2 longhands animationName/animationDuration: `[waCss||0]`
- V3 cssText: `[animation: waCss 2s linear||0]`
- V6 setAttribute style: `[animation: waCss 2s linear||0]`

A computed-style read inside the same evaluation (V1/V1b/V2/V3 read
getComputedStyle before getAnimations) does not register the animation
either. Mechanism: CSS animation records for script-inserted elements are
created at style recalc (relayout), never synchronously -- matching the
load-time evidence (the #c record exists post-parse because parsing
recalcs). No synchronous variant can work; this is architectural, not a
sample-size question (innerHTML insertion shares the same recalc path and
was not tried separately for that reason).

Relayout-split diagnostics (NOT adopted -- outside the authorized shape,
which mandates one script and no frame step):

- V4/V5 (create+append, one Relayout, read): `[1|true]` -- the discovery
  frame lists the animation with pending true (shorthand and longhand agree).
- V7 (create+append, two Relayouts, read): after 1 relayout `[1|true]`,
  after 2 relayouts `[1|false]` -- the next frame resolves it, exactly
  mirroring the load-time cssA lifecycle (true after RunScriptsAsync,
  false after the setup frame).

Per the stop rule the re-staging was REVERTED: the pin stands exactly as
at d988b49 (original staging, original expectation, original label). No
expectation flipped, no setup restructured, no pin moved. The tree pushed
by this batch therefore contains correction 2 only.

NAMED QUESTION for Kavi: the authorized same-evaluation shape is
impossible in this harness (record creation happens at recalc). The only
staging measured to read true splits creation and read across a Relayout
(create / relayout / read in V4/V5/V7), which the brief forbids and which
inserts a frame step into the section's sequence for every later pin. Is a
relayout-split staging of pin 20687 authorized, or does the pin await a
product change (synchronous CSS-animation registration on script insert)?

## Correction 2 as committed: the constant literal only

My independent double-precision solve of cubic-bezier(0.42, 0, 1, 1) at
x = 0.5 (scratch script $env:TEMP\bezier-solve.py, TEMP-only, Newton
iteration from t = 0.5 to 50 iterations AND a 200-step bisection
cross-check): both methods give t = 0.3742534355352578,
y = 0.31535681257253945, x = 0.5000000000000001 -- agreeing with Batch
5b's solve to all 17 digits. Line 20760's literal changed from
0.31535673426536154 to 0.31535681257253945; tolerance (< 1e-9), script,
label, and every other character unchanged.

Agreement: derived 0.31535681257253945 vs product 0.3153568125058931
differs by 6.664635510134076e-11 -- inside the pin's 1e-9 tolerance. Old
constant vs product differs by 7.824053155358612e-08 -- outside it. My
solve does NOT agree with the old constant, so the evidence picture
stands: the constant was the defect.

Harness outcome: pin 20760 does NOT execute in the harness in this batch
-- the run stops at pin 20687 (see below), before 20760. The corrected
constant is therefore verified by the independent solve plus the Batch 5b
probe product read (diff 6.7e-11 < 1e-9, would pass when reached), not by
harness execution. Pins 1-12 gate figures are byte-identical to the Batch
5b tree (3811/1), confirming the constant change -- which only evaluates
past the stop point -- regresses nothing that executes.

## How far section 283 executed in the harness

Last green pin: "283: a lone keyframe computes offset 1 (Chrome 158)"
(pin 12, line 20685-20686). Stopping point: pin 20687, `System.Exception:
CHECK FAILED: 283: a fresh CSS animation reports pending until the next
frame (Chrome 158)` at Program.cs line 20687 -- the deterministic expected
stop (harness aborts by design on a failed Check), NOT a hazard signature:
no section-82 walk race, no early stall, no section-272 AV, no
AbortSignal flake, no external death. No re-run owed or taken.

Pins 1-12: all green, identical figures to the Batch 5b tree. The Q2 arms
(20762, 20763, 20764, 20767, 20768) and pin 20760: no harness execution
(they sit past the stop); their standing remains Batch 5b probe-verified
(5 of 6 arms match, 20760's mechanism fixed with the constant now
corrected). The 20859/20861/20866 family, pin 20863, the fill-auto
default, and the sequence seek: still probe-known only, never reached in
the harness; reported as found, nothing remedied per the brief.

## Batch 5's 13 new pins

No harness execution in this batch -- the run stops at pin 20687, long
before them. Stated plainly as required.

## No-regression statement

Pins 1-12 green in the harness on the committed tree, figures identical to
the Batch 5b tree (3811 ok / 1 CHECK FAILED, same stop pin, same stop
signature). Correction 2's literal is evaluated only at pin 20760, past
the stop, and alters no executed path. No product code touched; engine
gitlink untouched at cc44153.

## Gates (on the exact tree committed)

- Natives: `src/Nct.Browser.Core/JavaScript/native/win-x64/JavaScriptCore.dll`
  SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`
  (verified by direct hash; 52-DLL native set untouched).
- Checks build: separate step, exit 0, 0 errors (`checks-build-5c.txt`).
- Checks full run at defaults (`checks-raw-5c.txt`): 3811 `^ok: ` lines,
  one `CHECK FAILED` (pin 20687, expected deterministic stop). No hazard
  signature in the raw file, so no re-run.
- Correction-1 attempt run (superseded tree, same session): 3811 ok,
  abort at 20687 with the TypeError quoted above -- the stop-rule evidence.
- ParityChecks build and run from
  `external\nct-layout-engine\csharp\ParityChecks`: build exit 0
  (`parity-build-5c.txt`), run exit 0 (`parity-raw-5c.txt`).
- Kevlar from a scratch copy (`$env:TEMP\bb-replay-5c`: copied
  `C:\dev\bb-replay`, deleted bin/obj, rewrote both project references to
  `C:\dev\nct-fix-wa`; canonical `C:\dev\bb-replay` unmodified): exit 0,
  `[replay] pass done, 0 diagnostics` (`kevlar-out-5c.txt` in the scratch
  dir).

## Push record

- Commit: Program.cs (one-line constant literal) and fix-report-5c.md
  (named files only; raw gate files untracked, never staged).
- `git push agent HEAD:candidate/web-animations` -- pushed
  `d988b49..6827e7b`; verified with
  `git ls-remote agent candidate/web-animations` =
  `6827e7b593a8d877873a6dcf4579ab106bdca843`.
- Record commit (this file only): verified with the same ls-remote value.

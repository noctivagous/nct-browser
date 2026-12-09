# web-animations-checklist.md — Web Animations / CSS Animations+Transitions census

Source of truth: Web Animations IDL extracted from the spec
(`https://drafts.csswg.org/web-animations-1/`), via the WPT
`interfaces/web-animations.idl` snapshot inspected 2026-12-09
(the `Animation`, `AnimationEffect`, `KeyframeEffect`, `Animatable`,
`Document`, `AnimationPlaybackEvent` blocks, `EffectTiming` /
`OptionalEffectTiming` / `ComputedEffectTiming`, and the composite
enums). CSS Animations / Transitions Level 1 appear only as a gap
census against the landed slice — the slice itself is not rebuilt.

Worktree: `nct-browser-web-animations`, branch
`candidate/web-animations`, base `origin/main` (`e96a857`).
Census verified against that base this run (not taken on trust):
§116 holds 87 `"116: "` pins, of which 2 are the Lexbor/JSC
skip-messages, i.e. 85 checks as recorded. Engine: no animation
code; expected to need no changes (holds unless the build says
otherwise).

Status words: BUILT (works, pinned), PARTIAL (present but with a
named gap), ABSENT (not present). Evidence cites the file that
carries or should carry the member.

## Totals (census as found)

| block | built | partial | absent |
|---|---|---|---|
| AnimationTimeline / DocumentTimeline | 0 | 0 | 4 |
| Animation | 3 | 4 | 15 |
| AnimationEffect | 0 | 0 | 3 |
| EffectTiming members | 4 | 2 | 3 |
| ComputedEffectTiming | 0 | 0 | 5 |
| KeyframeEffect + keyframe dicts | 0 | 0 | 12 |
| Animatable / Document | 2 | 0 | 2 |
| AnimationPlaybackEvent | 0 | 0 | 2 |
| Timing model beyond the sampler | 0 | 0 | 4 |

## AnimationTimeline / DocumentTimeline — all ABSENT

- `AnimationTimeline` interface: ABSENT (no timeline object;
  the page clock lives in `BrowserPageView.AnimationNow`).
- `AnimationTimeline.currentTime`: ABSENT.
- `DocumentTimeline` + `DocumentTimelineOptions`: ABSENT.
- `Document.timeline`: ABSENT (no `timeline` member on the
  document; verified by grep over `DomBindings.cs`).

## Animation — 3 BUILT, 4 PARTIAL, rest ABSENT

- `new Animation()` constructor: ABSENT.
- `id`: PARTIAL — getter BUILT (`AnimationSnapshot.Id`,
  `GetAnimationId`); no setter.
- `effect`: ABSENT.
- `timeline`: ABSENT.
- `startTime`: PARTIAL — getter BUILT (`GetAnimationStartTime`);
  no setter.
- `currentTime`: PARTIAL — live getter and setter BUILT
  (`GetAnimationCurrentTime` / `SetAnimationCurrentTime` through
  the bridge); null when the record is gone, matching the
  cancelled/idle shape.
- `playbackRate`: ABSENT.
- `playState`: BUILT (`running` / `paused` / `finished`;
  `idle` when the wrapper's record is gone).
- `replaceState`: ABSENT (no composite ordering to report).
- `pending`: ABSENT.
- `ready`: ABSENT.
- `finished`: ABSENT.
- `onfinish` / `oncancel` / `onremove`: ABSENT (wrappers are
  not `EventTarget`s; the listener registry in `DomBindings.cs`
  is node/window-bucketed and generic).
- `cancel()`: BUILT (CSS animations and transitions;
  `CallAnimationCancel`).
- `finish()`: ABSENT.
- `play()`: BUILT, including restart of a script-cancelled CSS
  animation (`PageAnimationState.Restart`).
- `pause()`: PARTIAL — BUILT for CSS animations; transitions
  expose no pause (`ActiveTransition.Pause` returns false).
- `updatePlaybackRate()`: ABSENT.
- `reverse()`: ABSENT.
- `persist()`: ABSENT.
- `commitStyles()`: ABSENT.

## AnimationEffect — all ABSENT

- `getTiming()`: ABSENT.
- `getComputedTiming()`: ABSENT.
- `updateTiming()`: ABSENT.

## EffectTiming members (CSS path vs script surface)

- `delay`: BUILT on the CSS path (`AnimationSpec.Delay`,
  `AnimationClock.Sample`); no script surface.
- `endDelay`: ABSENT (sampler has no end-delay term).
- `fill`: PARTIAL — `none` / `forwards` / `backwards` / `both`
  BUILT (`AnimationFillMode`, `FillSample`); `auto` ABSENT.
- `iterationStart`: ABSENT (named in
  `CssAnimationTiming.cs`'s own gap list).
- `iterations`: BUILT (finite, zero, `infinite`).
- `duration`: PARTIAL — BUILT on the CSS path; the WAAPI
  `"auto"` form ABSENT (needs a Chrome 158 serialisation pin).
- `direction`: BUILT (`normal` / `reverse` / `alternate` /
  `alternate-reverse`, `IsReversed`).
- `easing`: PARTIAL — `linear`, `ease*`, `cubic-bezier()`,
  `steps()`, `step-start`, `step-end` BUILT
  (`TimingFunction.Parse`); `linear()` and `jump-none` /
  `jump-both` ABSENT (named gap); per-keyframe easing ABSENT.
- `composite` / `iterationComposite`: ABSENT (sampler has no
  composition stage; named gap).

## ComputedEffectTiming — all ABSENT

- `endTime`, `activeDuration`, `localTime`, `progress`,
  `currentIteration`: ABSENT (the sampler computes progress
  internally but exposes none of it).

## KeyframeEffect + keyframe dictionaries — all ABSENT

- `new KeyframeEffect()` (both forms): ABSENT.
- `target`, `iterationComposite`, `composite`: ABSENT.
- `getKeyframes()` / `setKeyframes()`: ABSENT.
- `BaseComputedKeyframe` (`offset`, `computedOffset`,
  `easing`, `composite`): ABSENT.
- `BasePropertyIndexedKeyframe`: ABSENT.
- `BaseKeyframe`: ABSENT.
- `KeyframeEffectOptions` / `KeyframeAnimationOptions`
  (incl. `id`): ABSENT.
- `IterationCompositeOperation`, `CompositeOperation`,
  `CompositeOperationOrAuto`: ABSENT.

## Animatable mixin / Document — 2 BUILT, 2 ABSENT

- `Element.animate()`: ABSENT (the live symptom on record:
  `this.hostElement.animate is not a function`).
- `Element.getAnimations()`: BUILT (element + `subtree`
  option; ShadowRoot joins in S5).
- `Document.getAnimations()`: BUILT (aggregates the page).
- `Document.timeline`: ABSENT (see above).

## AnimationPlaybackEvent — ABSENT (with a neighbour)

- `AnimationPlaybackEvent` + `AnimationPlaybackEventInit`:
  ABSENT.
- Neighbour, not a substitute: the CSS `AnimationEvent`
  constructor (`animationName` / `elapsedTime` /
  `pseudoElement` on the `Event` chain) is BUILT (§133,
  kevlar-referenced). No animation/transition event is ever
  dispatched: no `animationstart` / `animationend` /
  `transitionrun` / `transitionend` strings in `DomBindings.cs`,
  no `TransitionEvent` interface.

## Timing-model definitions (beyond the sampler)

- Delay shift, finite/infinite iteration, per-iteration
  direction, fill modes, zero-duration handling: BUILT
  (`AnimationClock.Sample`, pure over spec + local time).
- `endDelay` phase: ABSENT.
- `iterationStart` offset: ABSENT.
- Non-document timelines (scroll timelines etc.): ABSENT —
  out of scope entirely, checklisted only.
- `playbackRate` scaling of local time: ABSENT.

## CSS Animations / Transitions L1 gap census (slice not rebuilt)

- `@keyframes` parsing incl. from/to/percent, multi-selector
  merge, tolerant drops, empty rules, vendor-prefixed rules
  carried unprefixed, `@media`/`@supports` gating: BUILT.
- `animation` shorthand + longhands, cycling, longhand-wins:
  BUILT. `transition` shorthand + `transition-property: all`:
  BUILT.
- Deterministic page-clock sampling (fill modes, alternate
  direction, delay, zero-duration): BUILT.
- Length/colour/number/transform interpolation, discrete
  fallback: BUILT. Animated `getComputedStyle`: BUILT.
- Transition trigger/retarget/reversal-shortening/cancel
  stickiness: BUILT.
- Gaps (unchanged by this sweep unless the build says
  otherwise): animation/transition event dispatch (see
  above), pseudo-element animations, CSS-variable
  animation, per-keyframe timing functions, `linear()`
  easing, scroll-driven animations, composite modes.

## Chrome 158 pins (measured 2026-12-09, build 158.0.8127.88)

Headless `--dump-dom` probes (`wa-probe*.html`), sync reads plus
virtual-time waits. Pre-tick/virtual-time artefacts are marked.

- `animate()` with keyframes only: `getTiming()` reads
  `{delay 0, endDelay 0, fill "auto", iterationStart 0,
  iterations 1, duration "auto", direction "normal", easing
  "linear"}`; computed timing of a cancelled animation reads
  `{endTime 0, activeDuration 0, delay 0, duration 0, fill
  "none", localTime/progress/currentIteration null}` —
  duration auto computes to 0, fill auto computes to none.
- `getKeyframes()`: unspecified offsets stay `null` with
  `computedOffset` filled (0, 1 for a pair; a single keyframe
  computes to 1); per-keyframe `easing` defaults `"linear"`,
  `composite` defaults `"auto"`; values stringify (`0` →
  `"0"`).
- Invalid members throw `TypeError` on `animate()`: easing
  `"bogus"`, `iterations -1`, `duration -5` / `"bogus"`,
  `delay "bogus"`. `animate(null)` and `animate([])` do NOT
  throw (empty effect). `steps(2, jump-none)` accepted;
  `linear(0, 1)` normalises to `"linear(0 0%, 1 100%)"`.
- `new Animation(effect, document.timeline)` (never played):
  `idle`, `pending false`, `replaceState "active"`,
  `startTime`/`currentTime` null, `playbackRate` 1, `timeline`
  identical to `document.timeline`, `ready`/`finished` genuine
  promises. `new Animation()` (no args): same, with a
  non-null default timeline (the document timeline).
- Fresh `animate()`: `pending true`, `playState "running"`,
  `startTime` null, `currentTime` 0, `replaceState "active"`,
  `effect.target ===` the element, constructor names
  `Animation` / `KeyframeEffect`.
- `finish()`: `finished` / `currentTime` = end; on infinite
  throws `InvalidStateError` ("Cannot finish Animation with
  an infinite target effect end"). `play()` after finish
  restarts (`running`, `currentTime` 0).
- `cancel()`: `idle` / `currentTime` null, `finished`
  rejects with `AbortError`; cancelling an idle animation is
  a no-op. The effect object survives cancel.
- `effect = null` → `finished` / `currentTime` 0.
  `timeline = null` → `running` / held `currentTime` 0.
- `playbackRate`: `-1` allowed (fresh animation then reads
  `finished` — the negative-rate boundary); `0` allowed
  (stays `running`); `NaN` throws `TypeError`. `id` settable.
  `updatePlaybackRate(-2)` pre-start left the rate at 1
  (async-start artefact; not pinned — NCT starts
  synchronously). `reverse()` pre-start read rate 1 with
  `currentTime` at end (same artefact class; the build
  implements the spec-text flip + boundary jump and pins
  its own reading).
- `startTime = 200` on a paused animation: `currentTime`
  `-200` (timeline-relative). `commitStyles()` writes the
  sampled value into the element's inline style.
  `persist()` sets `replaceState "persisted"`.
  `updateTiming()` round-trips; `setKeyframes(null)` empties.
- `endTime = delay + activeDuration + endDelay` (2150 for
  100 + 2x1000 + 50). `iterationStart 0.5`, duration 1000:
  `currentTime` 250 → `localTime` 250, `progress` 0.75,
  `currentIteration` 0; `currentTime` 0 → progress 0.5;
  at end progress/iteration null. Delay/endDelay regions:
  `localTime` = current time, progress/iteration null.
- `progress` is eased (ease-in at half reads ~0.315) and
  direction-adjusted (reverse at quarter reads 0.75).
- Fill `auto` behaves as none (base value shows through
  delay and at zero).
- `finish()`/`cancel()` settle `finished` asynchronously;
  `finish`/`cancel` listener flags set synchronously after
  the calls were empty. No CSS `animationstart`/`animationend`
  fires for WAAPI animations.
- The finish/cancel events never fired under virtual time
  (no animation task pump headless); the build dispatches
  them on the engine task queue where it exists and
  documents the headless gap rather than claiming Chrome
  parity it cannot observe.

## Boundary candidates (named, not built)

- Scroll timelines and any non-document timeline type: OUT.
- Group and sequence effects: absent-by-scope, not built.
- Replace / additive compositing: not built unless the
  sampler gains a composition stage (it has none).
- `pending`: BUILT in the remainders item 1 (honest: the
  frame update is the task source that resolves it; the state
  change itself stays synchronous). `replaceState` /
  `persist()`: item 3 owns `removed`; `persist()` stays as is.

## Build record (this sweep, on the §116 machinery)

One object model: script animations are `ActiveScriptAnimation`
records in `PageAnimationState`, sampled by the shared
`AnimationClock` into the same overlay and listed by the same
`GetAnimations()` after the CSS records (script wins ties).
Checks §283 pins the surface.

Now BUILT: `Element.animate()` (array + property-indexed forms,
`null`/`[]` empty effects), `new KeyframeEffect()`
(target/frames/options/number-options/copy),
`new Animation()` (effect/timeline/empty), `new
DocumentTimeline()` (originTime), `document.timeline`
(singleton, stable identity, `currentTime` on the page clock),
`effect` / `timeline` / `playbackRate` / `startTime` (setter) /
`id` (setter) on script animations, `pending` (true from the
scheduling call until the next frame update; play/pause apply
synchronously -- Chrome 158 `wa-pending.html` / `wa-pending2.html`
probes), `replaceState` (`active` / `persisted`; `removed`
lands with item 3), `pause` / `play`
(incl. start-from-effect and restart-after-finish/cancel) /
`cancel` / `finish` (InvalidStateError on infinite) /
`reverse` / `persist` / `commitStyles` (script + CSS) /
`updatePlaybackRate`, `ready` / `finished` (genuine native
deferred promises, settled on the engine thread at every
animation entry point), `finish` / `cancel` events plus
`onfinish` / `oncancel` / `onremove`, `getKeyframes` /
`setKeyframes` / `getTiming` / `getComputedTiming` /
`updateTiming`, the timing members duration (incl. `"auto"`),
delay, endDelay, fill (incl. `"auto"` = none), iterationStart,
iterations (incl. Infinity), direction, easing (keywords,
cubic-bezier, steps incl. jump-none/jump-both, `linear()`),
composite values accepted (add/accumulate sample as replace --
flagged), per-keyframe easing/composite, `iterationComposite`,
effect `target` (retargets live records), CSS `finish()` and
CSS `commitStyles()`, `Animation` / `KeyframeEffect` /
`DocumentTimeline` `instanceof` via the established
Symbol.hasInstance path. The engine needed no changes.

PARTIAL (works, named gap): composite add/accumulate (accepted,
sampled replace -- no composition stage); `replaceState`
(`removed` never surfaces -- item 3 builds the replace
machine); CSS `effect` (absent -- the CSS parser drops the
easing text the serialisation needs); CSS `id` / `startTime` /
`playbackRate` / effect-assignment setters (no-ops);
`reverse()` on CSS (no-op); `finish()` on transitions
(no seek in transition records); `commitStyles()` on
transitions; `timeline` assignment on CSS (no-op);
`persist()` on CSS (marks `replaceState` only -- the record
still unlists); restart-after-cancel reissues the `finished`
promise pair (JS settle-once would otherwise pin the old
rejection). State changes apply synchronously on the page
clock; the async part is the pending task per call, resolved
by the frame update.

ABSENT (named, not built): scroll timelines and any
non-document timeline type; group/sequence effects;
`replaceState: "removed"`; CSS
animation/transition event dispatch for WAAPI effects (Chrome
158 fires none for script animations -- verified by probe);
per-keyframe `composite` blending; iteration-start on the CSS
path (no CSS syntax exists for it).

## Spec-vs-brief flags (diffs taken knowingly)

- None yet. Every divergence the build takes from the spec
  text will be entered here with its reason before the
  report (standing rule).
- Standing brief-vs-Chrome rule, pre-accepted: where the
  spec text leaves a reading open (keyframe serialisation,
  easing keyword handling, invalid dictionary members), a
  fresh Chrome 158 measurement beats the written contract;
  each such pin names the build, probe, and observed value.

## The §116 wrapper coverage (census question, answered)

- `getAnimations()` wrappers carry `playState`,
  `currentTime` (live, settable), `startTime`,
  `animationName` / `transitionProperty`, `id`, and
  `pause()` / `play()` / `cancel()`. They do NOT carry
  `effect`, `timeline`, timing, promises, events,
  `finish()`, or constructors — that is the authoring
  surface this sweep builds, on the same records and clock.
- Wrapper identity is fresh-per-call (documented gap);
  control flows through bridge record ids. Script-animation
  ids must be unique per instance (never the reused
  `css:{node}:{index}` shape) or promise/event state will
  collide across records.

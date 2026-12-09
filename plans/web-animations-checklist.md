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

## Totals (census as found: 9 built, 6 partial, 50 absent)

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

## Totals now standing (remainders item 3: 59 built, 2 partial, 4 absent)

Member counting rule (reproduces the 65 exactly): one census
member per row, except the Animation constructor (2 forms),
the KeyframeEffect constructor (2 forms), the target trio
(3), get/setKeyframes (2), and the ComputedEffectTiming row
(5 top-level readings); the handler family, dict shapes,
enum families and options families count 1 each. The
sampler-core context row and the CSS L1 gap census are not
census members.

| block | built | partial | absent |
|---|---|---|---|
| AnimationTimeline / DocumentTimeline | 3 | 0 | 1 |
| Animation | 20 | 2 | 0 |
| AnimationEffect | 3 | 0 | 0 |
| EffectTiming members | 9 | 0 | 0 |
| ComputedEffectTiming | 5 | 0 | 0 |
| KeyframeEffect + keyframe dicts | 12 | 0 | 0 |
| Animatable / Document | 4 | 0 | 0 |
| AnimationPlaybackEvent | 0 | 0 | 2 |
| Timing model beyond the sampler | 3 | 0 | 1 |

Still absent: the `AnimationTimeline` base interface, the
`AnimationPlaybackEvent` interface + init dict, non-document
timelines (item 4 named-returns the scroll timeline -- the
scroller contract owns it). Group/sequence effects are
BUILT (item 4, spec text -- Chrome 158 ships neither).
Still partial:
transition `pause()` and CSS `reverse()` (standing named
gaps, outside the remainders).

## AnimationTimeline / DocumentTimeline — 3 BUILT, 1 ABSENT

- `AnimationTimeline` interface: ABSENT (no separate base
  interface; `DocumentTimeline` stands alone).
- `AnimationTimeline.currentTime`: BUILT (the document
  timeline reads the page clock).
- `DocumentTimeline` + `DocumentTimelineOptions`: BUILT
  (constructible with `originTime`).
- `Document.timeline`: BUILT (stable singleton identity).

## Animation — 20 BUILT, 2 PARTIAL, 0 ABSENT

- `new Animation()` constructor (both forms): BUILT.
- `id`: BUILT (getter + setter, round-trips into listings).
- `effect`: BUILT (script: the live object; CSS: synthesised
  per record generation with identity, assignable, null
  returns the record to the stylesheet — remainders item 2).
- `timeline`: BUILT (document-timeline default, null holds).
- `startTime`: BUILT (getter + setter, Chrome 200 → -200).
- `currentTime`: BUILT (live getter and setter; null when the
  record is gone, matching the cancelled/idle shape).
- `playbackRate`: BUILT (setter, scales the clock; NaN
  TypeErrors).
- `playState`: BUILT (`running` / `paused` / `finished`;
  `idle` when the wrapper's record is gone).
- `replaceState`: BUILT — `active` / `persisted`; `removed`
  never surfaces (item 3: the replace machine orders effects
  by generation but never unlists; Chrome 158 never reports
  `removed` either — recorded divergence, see flags).
- `pending`: BUILT (true from schedule to frame — item 1).
- `ready`: BUILT (genuine native deferred promise).
- `finished`: BUILT (genuine native deferred promise).
- `onfinish` / `oncancel` / `onremove`: BUILT as handler
  surface (finish/cancel dispatch; `remove` never fires --
  nothing is ever unlisted, Chrome 158).
- `cancel()`: BUILT (CSS animations and transitions;
  `CallAnimationCancel`).
- `finish()`: BUILT (script + CSS seek; transitions complete
  and drop — remainders item 2).
- `play()`: BUILT, including restart of a script-cancelled CSS
  animation (`PageAnimationState.Restart`).
- `pause()`: PARTIAL — BUILT for CSS animations; transitions
  expose no pause (`ActiveTransition.Pause` returns false;
  standing gap).
- `updatePlaybackRate()`: BUILT.
- `reverse()`: PARTIAL — BUILT for script; CSS no-op (standing
  gap).
- `persist()`: BUILT (script + CSS flag).
- `commitStyles()`: BUILT (script + CSS + transitions —
  remainders item 2).

## AnimationEffect — 3 BUILT, 0 ABSENT

- `getTiming()`: BUILT (script + synthesised CSS, including
  the Chrome linear-effect-easing shape).
- `getComputedTiming()`: BUILT (script live; CSS live via
  the record mirror).
- `updateTiming()`: BUILT (script + CSS write path).

## EffectTiming members — 9 BUILT, 0 PARTIAL

- `delay`: BUILT (`AnimationSpec.Delay`,
  `AnimationClock.Sample`, script surface).
- `endDelay`: BUILT (sampler term + computed timing).
- `fill`: BUILT (`none` / `forwards` / `backwards` / `both`
  + `auto` behaves-as-none per Chrome 158).
- `iterationStart`: BUILT (sampler offset + computed timing).
- `iterations`: BUILT (finite, zero, `infinite`).
- `duration`: BUILT (CSS path + WAAPI `"auto"` serialisation).
- `direction`: BUILT (`normal` / `reverse` / `alternate` /
  `alternate-reverse`).
- `easing`: BUILT (`linear`, `ease*`, `cubic-bezier()`,
  `steps()` incl. jump forms, `linear()`; per-keyframe easing
  on script and CSS stops — remainders item 2 captures the
  stop-level `animation-timing-function`).
- `composite` / `iterationComposite`: BUILT — accepted,
  echoed, and sampled (item 3: each endpoint composites onto
  the underlying value, then endpoints interpolate;
  `iterationComposite: accumulate` shows zero compounding in
  Chrome 158, so iterations do not compound — recorded
  divergence, see flags).

## ComputedEffectTiming — 5 BUILT

- `endTime`, `activeDuration`, `localTime`, `progress`,
  `currentIteration`: BUILT (script live + CSS live; null
  outside the active phase per Chrome 158).

## KeyframeEffect + keyframe dictionaries — 12 BUILT

- `new KeyframeEffect()` (both forms): BUILT.
- `target`, `iterationComposite`, `composite`: BUILT
  (validated; retarget/write push live, incl. CSS records).
- `getKeyframes()` / `setKeyframes()`: BUILT (script +
  synthesised CSS with Chrome offsets/easing/composite).
- `BaseComputedKeyframe` (`offset`, `computedOffset`,
  `easing`, `composite`): BUILT.
- `BasePropertyIndexedKeyframe`: BUILT.
- `BaseKeyframe`: BUILT (offset/easing/composite shape read).
- `KeyframeEffectOptions` / `KeyframeAnimationOptions`
  (incl. `id`): BUILT.
- `IterationCompositeOperation`, `CompositeOperation`,
  `CompositeOperationOrAuto`: BUILT as accepted values
  (sampled by the item-3 composite sampler).

## Animatable mixin / Document — 4 BUILT

- `Element.animate()`: BUILT (array + property-indexed, null
  / empty effects, options incl. `id`).
- `Element.getAnimations()`: BUILT (element + `subtree`
  option; ShadowRoot joins in S5).
- `Document.getAnimations()`: BUILT (aggregates the page).
- `Document.timeline`: BUILT (see above).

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

## Timing-model definitions — 3 BUILT, 1 ABSENT

- Delay shift, finite/infinite iteration, per-iteration
  direction, fill modes, zero-duration handling: BUILT
  (`AnimationClock.Sample`, pure over spec + local time).
- `endDelay` phase: BUILT (sampler term + computed timing).
- `iterationStart` offset: BUILT (sampler offset + computed
  timing).
- Non-document timelines (scroll timelines etc.): ABSENT —
  item 4 named-returns the scroll timeline (scroller
  contract owns the live input; design note above).
- `playbackRate` scaling of local time: BUILT (rate-integrated
  records + the 2x pin).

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
- Gaps: animation/transition event dispatch (see above),
  pseudo-element animations, CSS-variable animation,
  scroll-driven animations, composite modes. Closed by the
  sweep: `linear()` easing, per-keyframe timing functions
  (captured, synthesised, and pacing their segment).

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
- Group and sequence effects: BUILT (item 4 -- bridge
  classes, record trees, recursive sampling, hierarchical
  timing; spec text, Chrome 158 ships neither).
- Replace / additive compositing: BUILT in the remainders
  item 3 (endpoint-composite-then-interpolate; generation
  order; transition-start suppression both kinds).
- `pending`: BUILT in the remainders item 1 (honest: the
  frame update is the task source that resolves it; the state
  change itself stays synchronous). `replaceState`: BUILT
  in item 3 (`active` / `persisted`; `removed` never
  surfaces -- Chrome 158 divergence, see flags).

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
never surfaces -- Chrome 158, item 3), `pause` / `play`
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
composite add/accumulate sampled (endpoint-composite-then-
interpolate; `waprove5` 19/19 executed), per-keyframe
easing/composite, `iterationComposite` (flat -- Chrome 158),
effect `target` (retargets live records), CSS `finish()` and
CSS `commitStyles()`, `Animation` / `KeyframeEffect` /
`DocumentTimeline` `instanceof` via the established
Symbol.hasInstance path. The engine needed no changes.

Remainders item 2 (CSS integration, same records): transitions
`finish()` (completes now, drops like a natural end) and
`commitStyles()`; CSS `effect` synthesis (Chrome 158 shapes:
effect easing `"linear"`, animation easing distributed onto
keyframes that declare none, `composite "auto"`, offsets
always specified, the timing-function declaration stripped)
with per-generation identity; the CSS-side write path
(`effect` assignment, `updateTiming`, `setKeyframes`,
`composite` / `iterationComposite` / `target` setters push
into record overrides — the name and style-driven pause stay
with the stylesheet; `effect = null` returns the record to
the stylesheet; shared effects push to every record using
them); live `getComputedTiming()` on CSS effects; stop-level
`animation-timing-function` capture that also paces its CSS
segment; comma-safe list splitting for function-valued
shorthands/longhands. Checks §283 pins the new surface;
`waprove4` executes the record logic (29 checks).

Remainders item 3 (replace + composite, same records):
`ValueInterpolator.AddValues` (numbers, same-unit lengths,
colors channel-wise; mixed units / transforms / unparsable
pairs return null and the caller falls back to replace);
composite `Sample` overloads on the script and CSS samplers
(each endpoint composites onto the underlying value with
its own composite, `auto` reading the effect's, then the
composited endpoints interpolate); underlying threading
(live running value, else base style, else the CSS initial
for opacity); generation order for scripts (later wins
ties); transition-start suppression while a script or CSS
animation applies to the property (both probe-verified;
started transitions are never removed); `commitStyles()`
composites onto the base style (stacked lower effects
approximated -- named gap); no unlisting on overlap, so
`replaceState` stays `active` / `persisted` and `remove`
never fires. §283 pins the surface (compiled -- no working
realm binary on this machine); `waprove5` executes the
record logic (19 checks).

Remainders item 4 — design note (read before building
either; written 2026-12-09, no code changed for item 4).

Scroll timelines: NAMED RETURN, not built. The sampler
math would carry scroll-derived progress (`AnimationClock.
Sample` is a pure function of spec + local time), but every
layer above it integrates page-clock time only:
`ActiveScriptAnimation.LocalMs` is position plus
(timeline-now minus anchor) times rate; each record carries
one `TimelineOrigin` `TimeSpan` plus a `NullTimeline` bool;
`playState`, `finish()`, and `currentTime` are all
time-keyed; `PageAnimationState.Update` takes base styles
plus page time and nothing carries a scroll offset; the
bridge timeline setter rejects non-`DocumentTimeline` with
`TypeError` and the only timeline holder is
`TimelineHolder(Bindings, OriginMs)`; resampling is
style-pass driven, so a scroll with no style change
re-samples nothing. A scroll timeline needs a new timeline
class, per-record scroll source/axis/offsets, live scroll
offsets pushed in, and scroll-driven resampling -- and the
live input plus invalidation are owned outside this slice's
machinery (scroller/layout), not in `PageAnimationState`.
A class with stub input would be a placeholder, so none is
shipped: the architecture as it stands cannot carry live
scroll timelines. Evidence for this verdict is the note
itself (this paragraph); a future build starts at the
scroller contract, not here.

Group/sequence effects: CARRY-ABLE -- and BUILT this turn
on the plan above. `GroupEffect`/`SequenceEffect` bridge
classes (constructors with children array + timing;
`children`/`firstChild`/`lastChild`; shared getTiming/
getComputedTiming/updateTiming; keyframe-only members stay
on `KeyframeEffect`); record-side `ScriptEffectNode` trees
(`SetScriptEffect` installs them; the record timing is the
group timing); recursive sampling (sequence children offset
by summed sibling ends; each composite node gates its own
subtree; leaves write their own targets); hierarchical
timing (group getTiming echoes specified timing with
`"auto"`; computed endTime resolves max/sum even unplayed;
per-child getKeyframes through `children`); retarget via
leaf targets. Chrome 158 ships neither class
(`wa-group.html` probe: both `undefined`), so the tree math
follows the spec text -- recorded decision, same standing
as `reverse()`/`updatePlaybackRate`. `waprove6` executes
the tree logic (22 checks); §283 pins the surface
(compiled -- no working realm binary on this machine).
Named gaps: no `append`/`prepend`/`clone`; assigning a
group to a CSS animation throws `TypeError` (the CSS model
has no children); a group with an infinite-"auto" duration
samples at `TimeSpan.MaxValue` progress ~0 (no TimeSpan
holds infinity).

PARTIAL (works, named gap): `reverse()` on CSS (no-op);
`timeline` assignment on CSS (no-op); `persist()` on CSS
(marks `replaceState` only -- the record still unlists);
transition `pause()` (records expose no seek; standing gap);
restart-after-cancel reissues the `finished` promise pair (JS
settle-once would otherwise pin the old rejection). State
changes apply synchronously on the page clock; the async
part is the pending task per call, resolved by the frame
update.

ABSENT (named, not built): scroll timelines and any
non-document timeline type; group/sequence effects;
`replaceState: "removed"` (never surfaces -- Chrome 158
divergence, see flags); CSS
animation/transition event dispatch for WAAPI effects (Chrome
158 fires none for script animations -- verified by probe);
the `AnimationPlaybackEvent` interface itself; iteration-start
on the CSS path (no CSS syntax exists for it).

## Spec-vs-brief flags (diffs taken knowingly)

- `replaceState: "removed"` never surfaces and the `remove`
  event never fires: the spec text removes replaced
  animations from the effect stack, but 15+ Chrome 158 probes
  (overlapping script/script, script/CSS, CSS/CSS on one
  property, finished and filling) never show `removed` and
  never fire `remove`. The build follows Chrome: overlapped
  animations all stay listed, `replaceState` stays `active`
  until `persist()`. (Remainders item 3.)
- `iterationComposite: accumulate` does not compound:
  the spec text accumulates each iteration onto the last,
  but seven Chrome 158 configs (real playback, two
  iterations, same-phase sampling) read flat. The build
  follows Chrome: iterations sample identically.
  (Remainders item 3.)
- Group/sequence timing follows the spec text with no Chrome
  measurement: Chrome 158 has neither `GroupEffect` nor
  `SequenceEffect` (`wa-group.html` probe, both `undefined`),
  so max/sum auto durations, sequence offsets, subtree
  gating and raw-local-time fan-out are implemented from
  the spec. Same standing as the `reverse()` /
  `updatePlaybackRate` readings. (Item 4.)
- Every further divergence the build takes from the spec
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

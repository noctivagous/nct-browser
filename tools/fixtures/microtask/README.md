# Microtask / Promise fixtures

Fixtures from the fwcdn module-wait investigation (2026-12-03;
findings recorded in `tasks-lists/web-platform-api-programme.md`,
"fwcdn investigation - findings"). Each page records its
observations in `window.__log` / `window.__errs` /
`window.__ticks` (a 100ms interval counter, the independent
timer signal).

Serve the directory over HTTP (module and fetch paths assume
an origin) and load a page in the browser under test; read the
three globals after a few seconds of pumping.

## reduction.html — fixture A: global Promise replacement

Script 2 replaces the global `Promise` with a minimal
implementation whose reactions schedule through the global
`queueMicrotask`. Reproduces the circular scheduling
dependency only.

- NCT, baseline queueMicrotask: replacement reactions, direct
  queueMicrotask (including after a throwing callback),
  MutationObserver delivery and the caught rejection never
  run; native reactions deliver in all four control positions
  (pre/post replacement, via constructor and via captured
  `then`); the async continuation delivers; timers advance.
- NCT, diagnostic `NCT_QM_NATIVE=1` queueMicrotask: log
  identical to Chrome's, entry for entry.
- Chrome reference order: `sync1-done, native-pre-ctor:a1,
  native-pre-then:a2, native-after-throw, replaced,
  sync3-done, mp-reaction:b1, native-post-ctor:a3,
  native-post-then:a4, qm-ran, qm-after-throw, mo-ran,
  async-ran, mp-caught:mp-boom`.

## fixture-b.html — fixture B: prototype `then` patch only

Script 2 replaces ONLY `Promise.prototype.then` with the
wrapper shape found by the autopsy of the wedged Tom's realm
(`new MP(res => capturedThen.call(this, res, rej)).then(...)`),
where MP's reactions run from a shared engine queue flushed
by one host `queueMicrotask` call per empty-to-nonempty
transition. The global Promise is not replaced.

- NCT, baseline AND diagnostic queueMicrotask (identical):
  `sync1-done, native-pre-ctor, native-pre-then, patched,
  sync3-done, direct-then:c2, async-inside:c6,
  async-result:c6` — and nothing else, ever. A normal `.then`
  on a native promise (c1, c7, c8), direct queueMicrotask
  (c3, c4) and MutationObserver (c5) starve; captured-then
  calls and async continuations are unaffected; timers
  advance; no errors, no spin.
- Chrome delivers every channel, in this order:
  `sync1-done, native-pre-ctor, native-pre-then, patched,
  sync3-done, direct-then:c2, qm:c3, qm-after-throw:c4,
  mo:c5, async-inside:c6, patched-then:c1,
  patched-caught:c7:then-boom, patched-chain:c8:5,
  async-result:c6`.

Fixture B is the regression seed for the permanent scheduling
fix: a correct queueMicrotask (one that never resolves
page-replaceable globals and never routes through
`Promise.prototype.then`) must deliver the full Chrome log.

## fixture-c.html — fixture C: combined control (Workstream A)

Script 2 installs BOTH shapes at once: the global `Promise` is
replaced (fixture A shape, reactions scheduled directly through
`queueMicrotask`) AND the captured native
`Promise.prototype.then` is patched (fixture B shape, reactions
through an engine queue flushed by `queueMicrotask`). A correct
`queueMicrotask` consults neither replacement, so every channel
must deliver.

- NCT under Workstream A (native enqueue), full log:
  `sync1-done, native-pre-ctor, native-pre-then, both-installed,
  sync3-done, direct-then:c2, qm:c3, qm-after-throw:c4, mo:c5,
  replaced:c6, async-inside:c7, patched-then:c1, async-result:c7,
  replaced-chain:c8:9, replaced-caught:c8:rp-boom` — pinned exactly
  in Checks section 94.
- Chrome reference trace (2026-12-03, Chrome for Testing
  158.0.8127.88, CDP probe over the served fixture): the log is
  IDENTICAL to NCT's pinned order above, entry for entry — the
  pin stands as measured Chrome behavior, not just NCT's observed
  order. Fixtures A and B likewise match Chrome entry-for-entry
  under A.

Fixtures A and B under Workstream A deliver their full Chrome
reference logs above, entry for entry (Checks section 94) — the
baseline/diagnostic starvation recorded for the old
Promise-based `queueMicrotask` is gone.

## pred.html — predicate probe page

A scriptless page. Evaluate the core-js forcing predicates in
the realm: `typeof PromiseRejectionEvent`, `typeof process`,
the species expression `(function(){ var e = Promise.resolve(1);
(e.constructor = {})[Symbol.species] = function (x) { x(function(){}, function(){}); };
return e.then(function(){}) instanceof e.constructor[Symbol.species]; })()`,
`typeof Promise.prototype.finally`, `/native code/.test(Promise)`,
`typeof document.createEvent`, the UA string. NCT values
(2026-12-03): PromiseRejectionEvent undefined, process
undefined, species TRUE, finally present, native-test TRUE,
createEvent absent, UA `NctBrowser/0.1` — the missing
rejection-reporting API is the only failing predicate.

Addendum (2026-12-03, four-configuration verification): the
NCT pred values above are the BASELINE (pre-Workstream-B)
readout. Under B-only and A+B the probe's pred mode reports
`PromiseRejectionEvent: function` - the core-js forcing
clause no longer fires and the native Promise is retained -
while baseline and A-only still report `undefined`. Full
matrix in `tasks-lists/web-platform-api-programme.md`,
"Final verification units".

# Fix report: SW-realm Response body readers return real promises (Muse Code Fix Batch 4, section 286 Response.text())

Batch: service-workers section-286 SW-realm Response.text() finding from the
Workers Remainder programme Step 0 runs. This report is part of the fix commit.

## HEADs

- Browser (C:\dev\nct-fix-sw, detached HEAD, this batch's worktree):
  Before: 3bbfce57e886acf354ee02f3646a7c1df1b7d17c (dispatch base, the head of
  candidate/service-workers at dispatch; tree clean at session start).
  After: the fix commit, the child of the before hash; the exact hash is
  recorded in the push verification below and in the session handoff.
- Engine submodule (external\nct-layout-engine): pinned at 52e6b15, unmoved.
  Build/regression input only. No engine file touched, no gitlink move.
- Stacked base untouched: no rebase onto main or anything else. The candidate
  stays stacked on candidate/workers-pilot @ b7977dc (landed on main as
  section 289).
- Natives: the worktree's gitignored native set as staged at dispatch.
  JavaScriptCore.dll SHA-256
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52,
  verified again in the Checks output directory before the gate runs
  (60 DLLs present). No native copied or fetched by this session.

## Baseline at dispatch (Kavi-measured, confirmed by this session's first run)

- Checks build exit 0 with the certified JavaScriptCore.dll in the output.
- Full Checks at defaults: 3,865 ok lines, then the suite stops on CHECK FAILED
  at Program.cs line 20985 (the async respondWith pin), recorded actual
  "rejected:TypeError:fetch failed: TypeError: r.text().then is not a
  function." Section 285 green in full; section 286 green through its 19th pin
  ("the failed version leaves no realm behind").
- The defect was confirmed on the unfixed tree by Kavi's baseline (same stop,
  same recorded actual). This session's first full run already carried the
  fix: the async pin reads "resolved:async:upstream-body".

## Defect (as found in WorkerScope.cs, the realm's Response subset)

Class NctWorkerResponse (registered near line 436) exposes exactly two body
readers: text (CallResponseTextImpl) and json (CallResponseJsonImpl, near
lines 776-800 as found). All three failure shapes below lived in those two
functions:

- text() returned the decoded body STRING (scope.MakeString(...)), not a
  promise. Hence r.text().then is not a function, and respondWith's
  fetch('/async/upstream.txt').then(...) chain rejected with
  "TypeError:fetch failed: TypeError: r.text().then is not a function."
- json() returned the parsed value directly, not a promise; on invalid JSON it
  raised SyntaxError synchronously via the exception out-parameter instead of
  returning a promise rejected with that error.
- Both readers raised the already-consumed TypeError synchronously (exception
  out-parameter). Under the Fetch spec a body reader called on an
  already-consumed body returns a promise REJECTED with TypeError; it does not
  throw.

Neighbours noted as context only, untouched: the SW-realm Headers subset, the
subset Response constructor, the getters, the lifecycle and interception
machinery, the fetch path.

## Fix (WorkerScope.cs only; no other product file touched)

- text() now returns a real promise of the realm, resolved with the decoded
  body string.
- json() now returns a real promise of the realm: resolved with the parsed
  value; on invalid JSON the promise rejects with the genuine SyntaxError
  produced by the realm's own JSON.parse (the call is made inline so the
  engine's exception value is preserved, not a manufactured error).
- A reader called on an already-consumed body returns a promise rejected with
  TypeError, keeping the existing message ("The body has already been
  consumed."). Reading still marks the body used at call time (BodyUsed = true
  before the promise is built), as before.
- Wrong-receiver arm (a reader called on a non-Response this): returns a
  promise rejected with TypeError ("The receiver is not a Response."). This
  follows the Fetch spec shape for body readers rather than the subset's
  established return-undefined brand-check idiom, so that a misbound call
  still yields a thenable instead of breaking the caller's chain. Named here
  as the brief requires.
- Promises are built with the realm's EXISTING promise machinery: a new
  SettledPromise helper uses NewPromise plus the fetchExecutor host function,
  exactly the pattern the worker fetch path uses (StartFetch /
  RejectedFetchPromise / FetchExecutor / CompleteFetch). No second promise
  mechanism was invented; the fetch path itself is unchanged. Settling happens
  synchronously inside the host callback, which is still asynchronous to
  script: reactions run as microtasks.
- arrayBuffer(), blob() and formData() are NOT exposed by this subset (only
  text and json are registered on NctWorkerResponse), so there is nothing to
  correct there. No other body reader is registered on the subset.

## Sanctioned pin addition (Program.cs only)

ONE permanent pin plus its fixture arms, in the section 286 block's existing
idiom, placed immediately after the async pin so it executes:

- Fixture arms in the 286 stub: "/json-sw.js" (worker script: /json/1 fetches
  /json/upstream.json and answers 'json:' + j.a via r.json(); /json/2 fetches
  /json/bad.json and answers 'bad:' + err.name on rejection),
  "/json/upstream.json" (200, application/json, {"a":1}),
  "/json/bad.json" (200, application/json, not-json{{{ ).
- The pin registers scope /json/, fetches /json/1 and /json/2, then
  unregisters the registration so the later "five realms" count pin still sees
  5 realms. Single Check asserting the combined page-side result.
- Expected Checks total rises by exactly one (3,884 + 1 = 3,885 when the suite
  next runs fully green).

## Gates (on the fixed tree)

- Checks build (separate step): exit 0, 0 errors (warnings pre-existing, all
  in files this batch did not touch).
- Full Checks at defaults, fixed tree (checks-run2.txt): 3,867 lines matching
  '^ok: ', 1 CHECK FAILED, sections 285 and 286 EXECUTED (not skipped; no
  "286: skipped (no Lexbor/JSC)" line, no "285: skipped" line).
- Neither this session's run stopped on a documented hazard signature (no
  section-82 "Collection was modified" walk race, no early-suite stall, no
  section-272 storage-interop AV), so no hazard re-run was needed. Two full
  runs were made: checks-run1.txt (fix built, before the json pin: 3,866 ok,
  stopped at the 404 fixture pin below) and checks-run2.txt (with the pin:
  3,867 ok, stopped at the same pin).
- Section 285: all 29 Checks green, full section, no skip.
- Section 286 pin by pin:
  - All 19 pre-existing pins through the defect pin GREEN, including the
    defect pin itself: "286: async respondWith settles through the worker's
    own fetch, which rides the checked transport unintercepted (saw:
    resolved:async:upstream-body)".
  - The sanctioned json() pin GREEN (first execution anywhere): "286: the
    worker json() reader resolves parsed bodies and rejects invalid JSON with
    SyntaxError (saw: json:1|bad:SyntaxError)". This is also the json() probe
    the brief requires, in the fixture's own idiom: the valid-JSON arm shows
    r.json() resolving to the parsed body (j.a = 1, page reads 'json:1'); the
    invalid-JSON arm shows rejection with the genuine SyntaxError
    ('bad:SyntaxError'). Probe output: the ok line quoted above.
  - Next pin FAILED AS FOUND (not this defect, not fixed -- see Stop-rule
    question): "286: a worker fetch the transport refuses (404) propagates
    the refusal to the page (saw: 200:true)". Recorded actual "200:true".
    Cause: the 286 stub has no /missing-404 route arm, so its catch-all
    answers 200 with the sw286 page; the worker's fetch therefore resolves
    200, exactly as the fixture as written dictates. The pin never calls
    text() or json(), and the status/ok getters are untouched by this fix, so
    the body-reader defect cannot produce this result. The section 285 stub
    shows the intended idiom (an explicit "/missing-worker.js" => 404 arm);
    the 286 stub omits its counterpart.
  - The remaining 16 pins plus the flip-control check and the closing pins
    were NOT executed (the suite aborts at the first CHECK FAILED), each
    still green-or-unknown for a later session: navigation-scope registration;
    navigation interception with synthesised response; navigation
    fall-through; cross-origin registration SecurityError; broken-script
    TypeError; plain-script MIME-gate TypeError; wider-scope SecurityError;
    update with identical bytes; identical-bytes no-updatefound; first-version
    interception; the flip control; update with changed bytes; updatefound
    fired; new-version interception; unregister true-then-false; unregister
    fall-through; five-realms count.
- ParityChecks (external\nct-layout-engine\csharp\ParityChecks, engine
  untouched, regression gate only): build exit 0; run exit 0
  (parity-run.txt). Tail: Region checks passed; Host detach checks passed;
  Breakpoint and automation checks passed; Pseudo-class selector checks
  passed; CSS var() checks passed; Google homepage repro checks passed.
- Scope respected: git diff touches only the two sanctioned source files plus
  this report. No Headers/constructor/lifecycle/interception/fetch-path
  change; engine gitlink unmoved (52e6b15); no rebase; no other checkout
  touched; refresh-shortcuts.ps1 not run; nothing published.

## Files changed

- src\Nct.Browser.Core\JavaScript\WorkerScope.cs (CallResponseTextImpl and
  CallResponseJsonImpl rewritten to promise semantics; SettledPromise helper
  added beside NewPromise).
- src\Nct.Browser.Checks\Program.cs (sanctioned json() fixture arms and the
  one json() pin only; no existing pin altered).
- fix-report.md (this file).

## Push

- git push agent HEAD:candidate/service-workers; verified with
  git ls-remote agent candidate/service-workers: <value recorded here after
  the push>.

## Stop-rule question (one, from the as-found 404 pin)

- Needed: a "/missing-404" => (404, "Content-Type: text/plain", ...) arm in the
  section 286 stub's route switch (mirroring the section 285 stub's explicit
  "/missing-worker.js" => 404 arm), so the transport actually refuses and the
  pin's expected "404:False" can pass. Adding a stub arm is fixture work
  outside this batch's sanctioned surface (WorkerScope.cs + the one json()
  pin + this report), so it was left untouched at the scope boundary.
- Decision required: Kavi (or the candidate editor) to amend the 286 fixture
  with the missing 404 arm and re-run; everything else in this batch is
  complete on the in-scope side. No other stop-rule question arose (no
  missing-route ambiguity beyond this one; the fix needed nothing beyond the
  body readers plus SettledPromise).

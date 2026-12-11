# Fix report 4d: pin 22 expectation character ('404:False' -> '404:false')

## HEADs

- HEAD before the fix: d9aeb51054312232a922c194a3ce90a2de2d0c78 (Fix Batch 4c).
- HEAD after the fix: one commit on top of d9aeb51 (post-commit hash
  recorded in the session handoff; embedding it here would stale on amend).
- Worktree C:\dev\nct-fix-sw stayed detached for the whole batch; the
  branch candidate/service-workers was not checked out here and main was
  never touched. No rebase: the tree stays on the stacked base
  (candidate/workers-pilot at b7977dc, engine submodule at 52e6b15).

## The one-character change (the only source change)

File: src\Nct.Browser.Checks\Program.cs, line 20995, the pin 22
expectation string.

Before: == "404:False"
After:  == "404:false"

Nothing else in the pin moved: scope '/nf/', fetched path '/nf/1', and
the recorded-actual expression (r.status + ':' + r.ok) are byte-identical.
No product code changed. No other fixture text changed. The commit is
exactly 1 insertion / 1 deletion in Program.cs plus this report.

## Authorization ground (why this batch was allowed to move a pin)

Batches 4b and 4c expressly forbade touching a pin's expectation, so this
correction is NOT a standing-rule automatic: it was authorized by Kavi's
call, recorded 2026-12-10, on this evidence:

- The expectation text itself is the defect. The pin computes
  r.status + ':' + r.ok; r.ok is a genuine JS boolean (the page-side ok
  getter in DomBindings.cs, GetResponseOk, returns JSValueMakeBoolean),
  and ECMAScript string conversion of a boolean is always lowercase.
  "404:False" is a value correct engine behaviour can never produce.
- Precedent in the same file: section-97 pins stringify r.ok the same way
  and expect lowercase (Program.cs line 5104 expects
  "200|X|true|true|basic|false|true|false|null"; line 5116 likewise),
  and they are green. No product change could yield "False" without
  breaking the spec and those pins.
- The assertion's substance is unchanged: the pin still asserts status
  404 AND ok false, both. Only the impossible capitalization is removed;
  the pin is not weakened.

This is the third fixture defect in pin 22's history: the missing
/missing-404 stub arm (fixed 4b), the '/nf-' handler trigger token
(fixed 4c), and now the expectation capitalization (fixed here). The
interception mechanism itself was already proven end-to-end by 4c: the
handler intercepts /nf/1, the worker fetches /missing-404, and the 404
propagates to the page.

## The session's abnormal ending (stated plainly)

The 4d fix session ended in the 8.2 shape: it backgrounded its full
Checks run, closed its turn with that run still outstanding, and the
orphaned run was cancelled. It produced NO stop-report, NO commit and NO
push; its gate log stops at 40 ok lines and sections 285/286 never
executed in the session's own run. What the session did complete is the
one-character edit itself, present in the working tree, and a clean
Checks build. The work was recovered from the worktree plus the session
logs, and every figure below comes from the coordinator's independent
re-run on the tree exactly as the session left it -- not from the
session's prose. The commit and push that complete this batch are the
completion of the session's unfinished mechanics on that verified
evidence.

## Verification figures (coordinator's independent re-run)

- Checks build: exit 0. Natives: JavaScriptCore.dll SHA-256 verified as
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52
  in the build output. No native was copied or replaced.
- Checks run: 3,869 ok lines ("^ok: "), 1 CHECK FAILED (statement 2 of
  the 17, below). No hazard signatures.
- Section 285: 29/29 green, EXECUTED (not skipped).
- Section 286: pins 1-22 all green (23 ok lines in the section including
  statement 1 below). Pin 22 reads: "a worker fetch the transport
  refuses (404) propagates the refusal to the page (saw: 404:false)" --
  the one-character fix verifies.
- ParityChecks: build exit 0, run exit 0. Engine untouched; regression
  gate only.
- Kevlar: NOT run by the session (it never reached it). Run at the
  completion of these mechanics: scratch copy at %TEMP%\bb-replay-4d of
  the canonical harness with project references rewritten to
  C:\dev\nct-fix-sw; the copy's Program.cs SHA-256 equals the canonical
  C:\dev\bb-replay\Program.cs (5129A424...C62) and the canonical tree is
  unmodified. Build exit 0, run exit 0, 0 diagnostics
  ("[replay] pass done, 0 diagnostics"; settled els 1315, the
  candidate-base count).

## The 17 first-execution statements behind pin 22: 1 green, 1 as-found, 15 not executed

With pin 22 green the suite advanced into the 17 for the first time:

1. "a navigation-scope registration installs" -- GREEN (first execution).
2. "navigation interception with a synthesised response" -- FAILED AS
   FOUND: CHECK FAILED at Program.cs line 21000, recorded actual
   "(title: none)": after NavigateAsync to /nav/synth, document.title
   evaluated to null where "sw-nav" was expected. The suite aborted
   there (the unhandled CHECK FAILED exception, the same mechanism as
   the baseline runs). Whether this is a product defect in navigation
   interception or a further fixture/expectation issue is NOT
   established by this evidence; per the stop rule it is reported as
   found and was NOT fixed by this batch. A separate read-only
   diagnosis is commissioned on it.
3. "navigation fall-through: the unhandled navigation renders the
   network page" -- NOT EXECUTED.
4. "a cross-origin registration rejects with SecurityError before any
   fetch" -- NOT EXECUTED.
5. "a broken worker script rejects registration" -- NOT EXECUTED.
6. "a worker script refused by the MIME gate rejects registration and
   never executes" -- NOT EXECUTED.
7. "a scope wider than the script directory rejects without a
   Service-Worker-Allowed header" -- NOT EXECUTED.
8. "update with identical bytes resolves the same registration" --
   NOT EXECUTED.
9. "identical bytes install no new version (no updatefound)" --
   NOT EXECUTED.
10. "the first version intercepts with its own state" -- NOT EXECUTED.
11. "the stub script changes bytes (flip control)" -- NOT EXECUTED.
12. "update with changed bytes reinstalls and resolves" -- NOT EXECUTED.
13. "the new version fires updatefound on the registration" --
    NOT EXECUTED.
14. "the new version intercepts (old realm disposed)" -- NOT EXECUTED.
15. "unregister answers true once, then false" -- NOT EXECUTED.
16. "unregister stops interception (fall-through equality with the
    no-worker path)" -- NOT EXECUTED.
17. "five realms tracked (/a, /wait, /async, /nf, /nav; failed and
    replaced versions leave none)" -- NOT EXECUTED.

Fully green would be 3,885 ok; this tree stands at 3,869 ok / 1 CHECK
FAILED. Section 286 does NOT yet run green end-to-end, so the Workers
Remainder Step 0 re-run is not yet triggered and the service-workers
integration precondition is not yet cleared.

## Push

- Commit: src\Nct.Browser.Checks\Program.cs and fix-report-4d.md only,
  staged by name.
- Push: git push agent HEAD:candidate/service-workers.
- ls-remote after push: <value recorded in the session handoff after the push, Batch 4b precedent>.

## Stop-rule question produced

One, as found: statement 2 of the 17, "navigation interception with a
synthesised response (title: none)". It needs its own diagnosis
(product vs fixture) before any further batch is scoped. No other
question.

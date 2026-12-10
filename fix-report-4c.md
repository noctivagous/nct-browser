# Fix report 4c: /notfound-sw.js trigger token ('/nf-' -> '/nf/')

## HEADs

- HEAD before the fix: 153d4f3d187066c206df2e2de5c1c9ed44278906 (Fix Batch 4b).
- HEAD after the fix: one commit on top of 153d4f3 (post-commit hash
  recorded in the session handoff; embedding it here would stale on amend).
- Worktree C:\dev\nct-fix-sw stayed detached for the whole session; the
  branch candidate/service-workers was not checked out here and main was
  never touched. No rebase: the tree stays on the stacked base.

## The token change (the only source change)

File: src\Nct.Browser.Checks\Program.cs, line 20915, inside the
/notfound-sw.js script string served by the section-286 stub route.

Before:

                "onfetch = function (e) { if (e.request.url.indexOf('/nf-') >= 0) e.respondWith(fetch('/missing-404')); };"),

After:

                "onfetch = function (e) { if (e.request.url.indexOf('/nf/') >= 0) e.respondWith(fetch('/missing-404')); };"),

The pin (line 20995) is byte-identical: scope '/nf/', fetched path
'/nf/1', expectation "404:False". No product code changed. No other
fixture text changed. Occurrence check after the edit: '/nf-' occurs
nowhere in Program.cs; the only '/nf/' occurrences are the fixed
trigger line and the pin line.

## Pin 22 result: STILL FAILS, with a new recorded actual (AS FOUND stop)

- Expected: "404:False".
- Baseline actual (Batch 4b tree): "200:true" (handler never fired).
- Actual on this fixed tree: "404:false".
- The token fix works: the handler now intercepts '/nf/1' and the
  worker's fetch of /missing-404 propagates the 404 refusal to the
  page (status 404 arrives). What remains is a one-character case
  mismatch: the page script computes r.status + ':' + r.ok, and r.ok
  is a genuine JS boolean, so JS string conversion yields lowercase
  "false". The expectation's capital-F "False" can never be produced
  by correct engine behaviour.

Evidence that this is fixture text, not product code: section-97 pins
in the same file stringify r.ok the same way and expect lowercase
(Program.cs line 5104 expects "200|X|true|true|basic|false|true|false|null";
line 5116 expects "...|true|..."), and they pass. The page-side ok
getter (src\Nct.Browser.Core\JavaScript\DomBindings.cs, GetResponseOk,
line 4769) returns JSValueMakeBoolean, a real JS boolean whose
ECMAScript string conversion is always lowercase. No product-code
change could yield "False" without breaking the spec and the green
section-97 pins.

Per the stop rule this is reported AS FOUND and the session stops at
this boundary: the pin expectation was not touched (THE PIN DOES NOT
MOVE), and nothing beyond the token was fixed. This is the third
fixture defect in pin 22's history: the missing /missing-404 arm
(fixed 4b), the '/nf-' trigger (fixed here), and now the "False"
capitalization in the expectation (open).

## The 17 first-execution statements behind pin 22: none executed

The suite aborts at the first CHECK FAILED (pin 22 throws at line
20995), so none of the 17 statements behind it has executed anywhere,
before or after this fix. Each one is reported individually as
NOT EXECUTED:

1. "a navigation-scope registration installs" -- NOT EXECUTED.
2. "navigation interception with a synthesised response" -- NOT EXECUTED.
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

## Section 285 result

Green in full: 29/29 ok lines, EXECUTED (not skipped).

## Gate figures (counted from the raw output files)

- Checks build (build-4c.txt): exit 0, 0 errors (336 warnings, the
  pre-existing nullable-annotation pattern; no new warning classes).
- Checks run (checks-4c.txt): 3,867 ok lines ("^ok: "), 1 CHECK FAILED
  (pin 22, saw "404:false"). Run exit -532462766, the same unhandled
  CHECK FAILED exception mechanism as the baseline runs. Section 285:
  29 ok. Section 286: 21 ok (pins 1-21, including pin 20
  "resolved:async:upstream-body" and pin 21 "json:1|bad:SyntaxError").
  No "skipped (no Lexbor/JSC)" lines: sections 285/286 EXECUTED.
- Natives: JavaScriptCore.dll SHA-256 verified as
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52
  before the run. No native was copied or replaced.
- Hazard re-runs: none. No hazard signature appeared (no
  "Collection was modified" walk race, no early-suite stall, no
  storage-interop AV). One run, figures above, no second attempt.
- ParityChecks (parity-build-4c.txt / parity-run-4c.txt): build exit 0,
  run exit 0. Engine untouched; regression gate only.
- Kevlar (kevlar-build-4c.txt / kevlar-run-4c.txt): scratch copy at
  %TEMP%\bb-replay-4c with project references rewritten to
  C:\dev\nct-fix-sw; canonical C:\dev\bb-replay unmodified. Build
  exit 0, run exit 0, 0 diagnostics ("[replay] pass done,
  0 diagnostics").
- Gate logs (build-4c.txt, checks-4c.txt, parity-build-4c.txt,
  parity-run-4c.txt, kevlar-build-4c.txt, kevlar-run-4c.txt) stay
  untracked evidence and are not part of the commit.

## Push

- Commit: src\Nct.Browser.Checks\Program.cs and fix-report-4c.md only,
  staged by name.
- Push: git push agent HEAD:candidate/service-workers.
- ls-remote after push: <value recorded in the session handoff after the push, Batch 4b precedent>.

## Stop-rule question produced

One, for Kavi: pin 22's remaining failure is the expectation text
"404:False" vs the only value correct engine behaviour can produce,
"404:false". Is the next batch authorized to correct that single
expectation character (fixture surface, pin line 20995 only), or
should the pin be re-specified another way? No other question.

# Fix report 4f: correct section-286 statement 7's geometry (fixture-only; expectation unchanged)

## HEADs

- HEAD before the fix: 5ab843a5443fd0ed583539635b9992e2a80fe0d9
  (Fix Batch 4e).
- HEAD after the fix: one commit on top of 5ab843a (post-commit
  hash recorded after the push; embedding it here would stale on
  amend).
- Worktree C:\dev\nct-fix-sw stayed detached for the whole
  batch; the branch candidate/service-workers was not checked
  out here and main was never touched. No rebase: the tree stays
  on the stacked base (candidate/workers-pilot at b7977dc,
  engine submodule at 52e6b15, untouched).
- No product file changed. No other pin changed.

## Kavi's authorization and its ground

This batch moves a pin, which earlier batches' briefs forbade.
It runs under KAVI'S CALL on the statement-7 diagnosis
(recorded 2026-12-10, on the Batch 4d ground). The ground, in
full: the read-only diagnosis (probes at C:\dev\swprobe-286s7)
PROVES the pin's premise false -- the script it registers
(/a-sw.js) sits at the server root, so the scope it uses (/)
is the maximum allowed scope, not a wider one, and no
conforming implementation can produce the pin's expected
rejection for the call as written. The correction makes the pin
test what its label says; the pin's EXPECTATION
("SecurityError") stays byte-identical, and the assertion's
substance is unchanged.

Diagnosis evidence (verbatim in substance): the pin's call,
register('/a-sw.js', { scope: '/' }), RESOLVES in the product
and identically in Chrome 158; a genuinely wider call,
register('/a/sw.js', { scope: '/' }) with no header, REJECTS
with SecurityError in both. Spec rule: the max-scope check uses
"./" parsed against the script URL as the max scope; for
/a-sw.js that is "/", so scope "/" passes by equality. The
product's ValidateScopePair implements exactly this (scriptDir
is the origin root for /a-sw.js, scope '/' passes by
equality), and the probe's genuinely-wider cell proves the same
code path rejects when it should.

## The fixture diff as committed (Program.cs only)

Two hunks, three changes, nothing else:

1. New stub route beside "/a-sw.js" (section-286 switch), using
   the same events body the "/a-sw.js" arm serves (the body is
   never the point: the registration this pin makes rejects on
   scope validation):

     "/a/sw.js" => (200, "Content-Type: application/javascript",
         "var events = []; addEventListener('install', function (e) { events.push('install'); }); addEventListener('activate', function (e) { events.push('activate'); }); onfetch = function (e) { if (e.request.url.indexOf('/a/') >= 0) e.respondWith(new Response(events.join(','))); };"),

2. Statement 7's pin line as committed (script URL '/a-sw.js'
   becomes '/a/sw.js'; scope and expectation byte-identical;
   saw-value on the neighbouring MIME pin's local-capture
   pattern):

     var swScope = await SW286("navigator.serviceWorker.register('/a/sw.js', { scope: '/' }).then(function () { window.__sw286 = 'no-throw'; }, function (e) { window.__sw286 = e.name; });");
     Check(swScope == "SecurityError",
         "286: a scope wider than the script directory rejects without a Service-Worker-Allowed header (saw: " + (swScope ?? "none") + ")");

Every added line is plain ASCII. The Service-Worker-Allowed
product gap named in the diagnosis is OUT of scope (no section
statement serves the header; recorded remainder) -- no product
file was touched for it.

## Verification figures

- Checks build: exit 0, 0 errors (347 warnings, pre-existing).
  Native JavaScriptCore.dll SHA-256 verified after the build as
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52.
  No native copied or replaced.
- Checks run 1 (checks-4f.txt): 830 ok lines, then died on the
  documented section-82 walk-race signature --
  "System.InvalidOperationException: Collection was modified;
  enumeration operation may not execute" in
  BrowserDocument.Descendants (Walk, BrowserDocument.cs line
  390) via SnapshotImageTargets inside PumpScriptTasks, reached
  from Program.cs line 4313; process exit -1073741819. Same ok
  count (830) as the two killed Fix Batch 4 baseline attempts.
  Per the hazard protocol this run counts as a hazard, not a
  product failure.
- Checks run 2, the single protocol re-run (checks-4f-r2.txt):
  3,882 ok lines ("^ok: "), 1 CHECK FAILED (statement 15,
  below; suite aborts at the first CHECK FAILED). No hazard
  signatures on the re-run. Sections 285 and 286 EXECUTED (not
  skipped).
- Section 285: 29/29 green in full on the re-run.
- Section 286 pins 1-22 green; statement 7 GREEN with
  (saw: SecurityError); statements 8-14 green (each below).
- ParityChecks: build exit 0 (0 warnings, 0 errors), run
  exit 0. Engine untouched; regression gate only.
- Kevlar: scratch copy at %TEMP%\bb-replay-4f of the canonical
  harness with project references rewritten to
  C:\dev\nct-fix-sw; the copy's Program.cs SHA-256 equals the
  canonical C:\dev\bb-replay\Program.cs
  (5129A42428F7ACAEC5AB486DBA3D00C647709D92257A3BBA02F35F1842EFFC62)
  and the canonical tree is unmodified (read-only copy).
  Build exit 0 (0 errors; only the pre-existing NU1510
  CodePages notice), run exit 0, 0 diagnostics ("[replay] pass
  done, 0 diagnostics"; settled els 1315, the candidate-base
  count).

## Section-286 statements 8-17, each individually

8.  "update with identical bytes resolves the same
    registration" -- GREEN.
9.  "identical bytes install no new version (no updatefound)"
    -- GREEN.
10. "the first version intercepts with its own state" --
    GREEN (saw v:1).
11. "the stub script changes bytes (flip control)" -- GREEN.
12. "update with changed bytes reinstalls and resolves" --
    GREEN.
13. "the new version fires updatefound on the registration" --
    GREEN.
14. "the new version intercepts (old realm disposed)" --
    GREEN (saw v:2).
15. "unregister answers true once, then false" -- FAILED AS
    FOUND, returned under the stop rule (not fixed): CHECK
    FAILED at Program.cs line 21032, expecting "True:False".
    The pin is a bare Check with no saw-value interpolation,
    so the suite recorded no actual. A read-only scratch probe
    (%TEMP%\swprobe-15, project references to this worktree,
    minimal stub serving /v-sw.js, register scope /v/ then the
    pin's exact unregister-twice script; full log in
    swprobe-15.txt, untracked) records the actual as
    "true:false", with an instrumented variant reporting
    "boolean:boolean:true:false": unregister() resolves with
    genuine JS booleans (CallSwRegistrationUnregister resolves
    via JSValueMakeBoolean), so JS string concatenation yields
    lowercase "true:false" while the pin expects C#-cased
    "True:False". The behavior is correct (true once, then
    false); the expectation carries the same casing class as
    the Batch 4d pin-22 defect ("404:False" -> "404:false").
    Correction is a later commission's call, not this batch's.
16. "unregister stops interception (fall-through equality with
    the no-worker path)" -- NOT EXECUTED (suite aborted at
    statement 15).
17. "five realms tracked (/a, /wait, /async, /nf, /nav;
    failed and replaced versions leave none)" -- NOT EXECUTED
    (suite aborted at statement 15).

Fully-green end-to-end (3,885 ok / 0 CHECK FAILED) is therefore
not yet measured; the tree stands at 3,882 ok / 1 CHECK FAILED
(statement 15 as found).

## Commit and push

- Committed: src\Nct.Browser.Checks\Program.cs and
  fix-report-4f.md only (named files; no git add -A).
  fix-report.md, fix-report-4b.md, fix-report-4c.md,
  fix-report-4d.md and fix-report-4e.md stand as they are.
- Gate logs (build-4f.txt, checks-4f.txt, checks-4f-r2.txt,
  parity-build-4f.txt, parity-run-4f.txt, kevlar-build-4f.txt,
  kevlar-run-4f.txt, swprobe-15.txt) and .env\ stay untracked
  evidence; never staged or committed.
- Pushed: git push agent HEAD:candidate/service-workers.
  ls-remote after the push: (value recorded here after the
  push; the push command's output is quoted verbatim below).

## Further failure / open question

Statement 15 as found (above): actual "true:false" vs expected
"True:False" -- an expectation-casing defect of the Batch 4d
class, with correct product behavior. No other named question
from the stop rule. The Service-Worker-Allowed product gap
remains the recorded remainder. Otherwise none.

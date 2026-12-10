# Fix report: section-286 stub gains the /missing-404 arm; pin 22 still stopped by a second fixture defect (Muse Code Fix Batch 4b)

Batch: the section-286 pin-22 fixture finding returned by Fix Batch 4's
verified gate run (Fix Batch 4 HEAD a371f65, whose fix-report.md stays as
it stands). This report is part of the fix commit.

## HEADs

- Browser (C:\dev\nct-fix-sw, detached HEAD, this batch's worktree):
  Before: a371f65b4ffd9b9b87ee87f2a9590f439e2d83ad (the head of
  candidate/service-workers at dispatch, confirmed at session start;
  tree held only the inherited untracked gate logs checks-run1.txt,
  checks-run2.txt, parity-run.txt).
  After: the fix commit, the child of the before hash; the exact hash is
  recorded in the push verification below and in the session handoff
  (the Batch 4 precedent: a hash covering this file cannot be known
  before the commit).
- Engine submodule (external\nct-layout-engine): pinned at 52e6b15,
  unmoved. Build/regression input only. No engine file touched, no
  gitlink move.
- Stacked base untouched: no rebase onto main or anything else. The
  candidate stays stacked on candidate/workers-pilot @ b7977dc (landed
  on main as section 289).
- Natives: the worktree's gitignored native set as staged at the Fix
  Batch 4 dispatch. All four JavaScriptCore.dll copies in the tree hash
  to the certified SHA-256
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52
  (verified by direct file hash after the build: the staged copy under
  src\Nct.Browser.Core\JavaScript\native\win-x64 and the three build
  outputs). No native copied or fetched by this session.

## The fix (fixture surface only, as briefed)

- Added one arm to the section-286 MiniHttpServer route switch in
  src\Nct.Browser.Checks\Program.cs, placed with the other content
  routes directly after the "/async/upstream.txt" arm, now line 20925:
    "/missing-404" => (404, "Content-Type: text/plain", "nope"),
  mirroring section 285's "/missing-worker.js" 404 arm in shape.
- No product code touched. No pin expectation changed. No other stub
  arm added. No neighbouring line reformatted. The added line is plain
  ASCII.
- The arm is proven present in the gate binary: a byte search of the
  rebuilt Nct.Browser.Checks.dll finds "/missing-404".

## Pin 22 result: still CHECK FAILED (as-found second fixture defect)

- Pin (Program.cs line 20996): "286: a worker fetch the transport
  refuses (404) propagates the refusal to the page", expected
  "404:False". Recorded actual on the fixed tree: "200:true" -- the
  same actual as the Batch 4 baseline.
- Root cause, verified from the base text: the /notfound-sw.js worker
  script (line 20915) only answers when
  e.request.url.indexOf('/nf-') >= 0, but the pin fetches '/nf/1'
  (line 20995), which does not contain the substring '/nf-'. The
  worker therefore never calls respondWith, never requests
  /missing-404, and the page fetch falls through to the stub
  catch-all (200). The new /missing-404 arm is correct and reachable
  in principle, but nothing in the run requests it: '/nf-' occurs
  exactly once in the file (the trigger) and '/nf/' exactly once
  (the pin's fetch).
- Per the stop rule this is reported AS FOUND and the session stops
  at this boundary: the trigger mismatch is a second fixture defect
  in a different line (the script string), not the arm's own
  behaviour -- the arm answers 404 when reached and is placed ahead
  of the catch-all. Fixing the trigger string would exceed the
  sanctioned surface (the single added arm plus this report), so it
  was left untouched.

## Section-286 first-execution statements: none executed

- The suite aborts at the first CHECK FAILED, so the 17 Check
  statements behind pin 22 never executed anywhere, exactly as at
  baseline. Each is individually NOT EXECUTED on this tree:
  1. "286: a navigation-scope registration installs" -- NOT EXECUTED.
  2. "286: navigation interception with a synthesised response" --
     NOT EXECUTED.
  3. "286: navigation fall-through: the unhandled navigation renders
     the network page" -- NOT EXECUTED.
  4. "286: a cross-origin registration rejects with SecurityError
     before any fetch" -- NOT EXECUTED.
  5. "286: a broken worker script rejects registration" --
     NOT EXECUTED.
  6. "286: a worker script refused by the MIME gate rejects
     registration and never executes" -- NOT EXECUTED.
  7. "286: a scope wider than the script directory rejects without a
     Service-Worker-Allowed header" -- NOT EXECUTED.
  8. "286: update with identical bytes resolves the same
     registration" -- NOT EXECUTED.
  9. "286: identical bytes install no new version (no updatefound)"
     -- NOT EXECUTED.
  10. "286: the first version intercepts with its own state" --
     NOT EXECUTED.
  11. "286: the stub script changes bytes (flip control)" --
     NOT EXECUTED.
  12. "286: update with changed bytes reinstalls and resolves" --
     NOT EXECUTED.
  13. "286: the new version fires updatefound on the registration"
     -- NOT EXECUTED.
  14. "286: the new version intercepts (old realm disposed)" --
     NOT EXECUTED.
  15. "286: unregister answers true once, then false" -- NOT EXECUTED.
  16. "286: unregister stops interception (fall-through equality with
     the no-worker path)" -- NOT EXECUTED.
  17. "286: five realms tracked (/a, /wait, /async, /nf, /nav; failed
     and replaced versions leave none)" -- NOT EXECUTED.

## Section 285 result

- Green in full on the fixed tree: 29 lines matching "^ok: 285",
  same as the Batch 4 baseline. Executed, not skipped.

## Section 286 result short of pin 22

- Pins 1-21 green (21 lines matching "^ok: 286"), including pin 20
  ("resolved:async:upstream-body") and pin 21
  ("json:1|bad:SyntaxError"). Executed, not skipped. The run stops at
  pin 22 as above.

## Gate figures (all run on the exact tree being committed)

- Checks build (dotnet build
  src\Nct.Browser.Checks\Nct.Browser.Checks.csproj): exit 0,
  0 errors (build-4b.txt, untracked evidence only).
- Full Checks at defaults (the built Nct.Browser.Checks.exe,
  output checks-4b.txt): 3,867 lines matching "^ok: " (case
  sensitive count), then the suite stops on the single CHECK FAILED
  at pin 22 (Program.cs line 20996, recorded actual "200:true");
  run exit -532462766 (unhandled-exception abort). No hazard
  signature appeared anywhere in the run (no "Collection was
  modified" in BrowserDocument.Descendants, no early-suite stall, no
  section-272 storage-interop AV), so no hazard re-run was needed
  and none was made. One full run only.
- ParityChecks build and run from
  external\nct-layout-engine\csharp\ParityChecks (engine untouched,
  regression gate only): build exit 0; run exit 0
  (parity-4b.txt / parity-run-4b.txt, untracked evidence only).
  Tail: Region checks passed; Host detach checks passed.
- Kevlar: run from a scratch copy (TEMP\bb-replay-4b, bin/obj
  omitted, project references rewritten from the copied tree's
  C:\dev\nct-yt1 worktree to C:\dev\nct-fix-sw), build exit 0, run
  exit 0, "pass done, 0 diagnostics"
  (kevlar-build-4b.txt / kevlar-run-4b.txt, untracked evidence
  only). The canonical C:\dev\bb-replay was never modified (its
  csproj and Program.cs were read only).
- This session's own gate logs (build-4b.txt, checks-4b.txt,
  checks-4b-exit.txt, parity-4b.txt, parity-run-4b.txt,
  kevlar-build-4b.txt, kevlar-run-4b.txt) stay untracked: evidence,
  never staged or committed. The inherited checks-run1.txt,
  checks-run2.txt and parity-run.txt likewise stay untracked.

## Files changed

- src\Nct.Browser.Checks\Program.cs (the single /missing-404 stub
  arm only; no existing pin altered).
- fix-report-4b.md (this file).

## Push

- git push agent HEAD:candidate/service-workers; verified with
  git ls-remote agent candidate/service-workers: <value recorded
  here and in the session handoff after the push; the Batch 4
  precedent records the post-push value the same way>.

## Stop-rule question (one, from the as-found trigger mismatch)

- Needed: the /notfound-sw.js trigger condition '/nf-' (line 20915)
  never matches the pin's '/nf/1' fetch (line 20995), so the added
  404 arm is never requested. Either the trigger or the fetched path
  needs a one-token fixture correction before pin 22 can pass and
  the 17 statements behind it can execute for the first time.
- Decision required: Kavi (or the candidate editor) to correct the
  fixture trigger/fetch pair and re-run; everything else in this
  batch is complete on the in-scope side. No product-code question
  arose (the pin touches no body reader). No other stop-rule
  question arose.

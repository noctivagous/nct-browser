# Gate and pipeline record

Standing record of how this repo is gated and published, captured
2026-12-20 (cleanup programme T2). A reader with only this repo
plus the named rig paths can name the live gate runner, the
standing arithmetic, and every live branch's verdict.

## Standing gate record (r4g6g7, 2026-12-20)

- Browser `c3c0a02`, engine `2cd6c3b`, tree clean.
- Checks: defaults 10462 / optout 10458 / indexoff 10462, zero
  failure lines, zero stderr bytes — GREEN.
- Regimes: defaults (no vars); optout
  (`NCT_OWNER_PUMP=0 NCT_SNAPSHOT_PAINT=0 NCT_OWNER_INPUT=0`);
  indexoff (`NCT_FRAG_INDEX=0`). Vars are set in-process before
  spawning the Checks dll, and each phases log carries the
  in-child proof plus the identity line
  (`browser=<sha> engine=<sha> clean=True`).

## Canonical gate runner

`Kavi-Muse-Code-Workflow\nct-census-round4\run-step0-gate.ps1`
(SHA256 `61F7F108…46BA5`, 8111 bytes). Sequential: solution build,
Checks in all three regimes with pre-stated arithmetic
(10462/10458/10462), ParityChecks build+run, kevlar
(`Program.cs` from
`nct-census-round2\census-gate-kevlar-a9d-defaults\`, corpus at
`C:\dev\baseboot-capture\kevlar`, pass line
`pass done, 0 diagnostics`), App build. Any red phase HALTs
(exit 1); logs mirror the round-3 `census-gate-<run>-<phase>`
naming under the same directory. Invoke:
`powershell -File <runner> -RunId <id>`; target repo is pinned
inside (`C:\dev\nct-browser`).

## Native payload staging (Part 1a apparatus, 2026-12-24)

A fresh checkout holds no native DLLs (all 52 git-ignored) and
previously passed only by hand-copying a drop from a donor checkout.
The repo now owns the step instead:

- `tools/javascriptcore/stage-natives.ps1` assembles the full 52-file
  payload from two named sources: the 7-file certified delta
  (`JavaScriptCore.dll` + 6 ICU 77 DLLs) from the local certified
  build (`C:\dev\jsc-build\build\bin`, asserted against the certified
  hash `EB2ABB0F...DB52`; recipe in
  `tools/javascriptcore/README.md`), and the 45-file WebKit
  dependency closure extracted from the pinned Playwright WebKit
  r2403 bundle (`webkit-win64.zip` at
  `https://cdn.playwright.dev/dbazure/download/playwright/builds/webkit/2403/webkit-win64.zip`,
  each file asserted against the committed manifest
  `tools/javascriptcore/bundle-r2403-SHA256SUMS`). All 45 manifest
  hashes were verified byte-identical to the gate-proven staged set;
  the zip's stock `JavaScriptCore.dll` matches the stock hash recorded
  in the README, cross-confirming the bundle identity. The script
  copies NOTHING from a failing class and censuses the destination
  (exactly the 52 expected files). The remaining payload classes
  (`nctlexbor.dll`, the ANGLE pair) are committed in-repo.
- The gate performs the check: `Nct.Browser.Core.csproj` target
  `AssertNativePayload` fails the build loud with the staging remedy
  when any payload class is absent (one sentinel per class), instead
  of the engine sections skipping silently. Managed-only builds pass
  `/p:NctRequireNatives=false`.

## Gate-family supersession (verified 2026-12-20)

- `ctrl-gate-runner.ps1` (1427 B, 2026-12-11 18:38) vs
  `idb-gate-runner.ps1` (1494 B, 2026-12-11 19:27), both in the
  workflow root. Same skeleton (launch Checks, count `^ok:`,
  write `verdict.txt`); they differ only in probes and run dir:
  ctrl checks the 274 rail (`C:\dev\nct-ctrl\gate-run`),
  idb checks 306 + 274 + the IndexedDB smoke line
  (`C:\dev\nct-idb-int\gate-run`). The idb runner is the newer
  sibling, not a replacement — each belongs to its own checkout.
- Workers programme gate chain (gate→gate2→gate3→gatec→gatec2→
  gatec3, ordered by mtime, `verdict.txt` as the marker) is an
  earlier family; file locations carried from the 2026-12-20
  architecture audit, not re-verified here. Recency plus
  `verdict.txt` must never again be the only disambiguator:
  future runners record their supersession in this file.

## Publish pipeline (lives outside this repo, by standing rule)

`daily.ps1` / `publish.ps1` / `capture-only.ps1` live only in the
private `front-info-publish` workshop (never committed). Since
2026-12-20 they serialize through a single-flight lock
(`work\.publish.lock`); the scheduler task stays allow-parallel
so queued instances wait instead of being killed. The snapshot
pointer (`C:\dev\nct-browser-snapshots\current-debug.txt`) and
capture corpus stay machine-local; see T4's recovery notes
(goal-cleanup-programme) when filed.

## Branch ledger (recounted 2026-12-20, `C:\dev\nct-browser`)

7 local branches + main. MERGED into main: `integration/batch2-
sw-trial`, `integration/workers-remainder` (worktrees removed
2026-12-20, branches kept — no branch is deleted in the cleanup
programme), `investigation/fwcdn` (worktree kept: uncommitted
modifications + untracked investigation files). UNMERGED, kept
with live worktrees: `integration/batch-2` (2 commits),
`integration/batch2-sw-prep` (1), `candidate/fetch-api` (3),
`candidate/css-property-tail` (2). Parent checkout
(`...\GitHub\nct-browser`, `feature/phase-1-shell`, dirty):
75 locals, 44 with no upstream — the old "13 / 11" figures are
superseded by this recount; per-branch verdicts there live in
`branch-retirement\results*.txt` (historical, not rewritten).

# Pipeline recovery map (cleanup T4, 2026-12-20)

For each machine-local pipeline step: committed, vendored, or the
exact recovery procedure. Steps 1–3 and 6 are fully recoverable
from this repo + the named paths; steps 4–5 name what cannot come
back from the repo and why.

## 1. Gate script + arithmetic — RECOVERY-DOCUMENTED

Runner: `Kavi-Muse-Code-Workflow\nct-census-round4\run-step0-gate.ps1`
(SHA256 `61F7F108…46BA5`, 8115 bytes). Sequential: solution build,
Checks ×3 regimes (defaults 10462 / optout 10458 / indexoff 10462,
zero failure lines, zero stderr bytes — HALT otherwise), engine
ParityChecks, kevlar (`pass done, 0 diagnostics`), App build.
Invoke `powershell -File <runner> -RunId <id>`; target repo is
pinned inside (`C:\dev\nct-browser`). Regime vars are set
in-process; every phases log carries the identity line plus the
in-child env proof. Full record in `docs/gate-and-pipeline-record.md`.
Not committed (absolute rig paths); rewriting it from the two
docs is exact.

## 2. Kevlar path + corpus — RECOVERY-DOCUMENTED

`Program.cs`: `Kavi-Muse-Code-Workflow\nct-census-round2\census-gate-kevlar-a9d-defaults\Program.cs`.
Corpus: `C:\dev\baseboot-capture\kevlar`. Build recipe (from the
runner): temp dir, copy `Program.cs`, a `bb-replay.csproj`
targeting net10.0 referencing `Nct.Browser.Core` +
`Nct.Browser.Rendering`, run against the corpus, require the pass
line. Both machine-local; neither is derivable from the repo.

## 3. Census rig — RECOVERY-DOCUMENTED, gate-scoped out

Live WPT driver: `NCT-Browser-WPT-Files\run_wpt.py`. The threaded
`serve.py` is explicitly uncommitted; the 58k-file wpt-css tree is
extracted from `NCT-Browser-WPT-Files\wpt-master.zip`. Needed only
to re-derive pins, never to verify them — the gate path (steps
1–2) serves nothing over HTTP. Fresh-machine census needs the
extraction re-run; gating does not.

## 4. Publish/daily/capture — SPLIT: code committed, rig private

`front-info/` (capture.py, capture_nct.py, README, corpus config)
is tracked in this repo (16 files). The schedulable wrappers
(`daily.ps1`, `publish.ps1`, capture-only) live only in the
private workshop by standing rule: they embed the Dreamhost SSH
key path, the WSL key copy, and remote paths, and are never
committed. Task definitions captured 2026-12-20: `NCT Front-Info
Publish` runs `daily.ps1` every 4h; `nct-git-autopull` runs
`C:\dev\git-autopull\pull-latest.ps1` every 3h (fetch-only, skips
dirty trees); both allow parallel instances — the 2026-12-20
single-flight lock in the workshop serializes publishes instead.
NOT recoverable from the repo by design: rebuilding requires the
workshop copy plus its secrets.

## 5. Snapshot pointer + store — RE-DERIVABLE

Procedure is fully in-repo: `tools\refresh-shortcuts.ps1` (with
the JSC-export guard) + `src\Nct.Browser.Core\JavaScript\native\README.md`
(JSC staging, certified hash `EB2ABB…`) + `tools\javascriptcore\stage-natives.ps1`.
Pointer `C:\dev\nct-browser-snapshots\current-debug.txt`, store
beside it. Gap only: the untracked JSC drop folder itself
(`JavaScriptCore.dll` 34.8 MB); without it any machine rebuilds
everything except JS execution.

## 6. Dispatch + naming conventions — DOCUMENTED HERE

Front-info cadence is agent-dispatched (0034/0834/1634 run dirs,
each with `prompt.md` + `session-id.txt`); no cron route exists
on Windows. Worktrees are named per tranche; every tranche ends
in a stop-report; mid-tranche rebases follow the T5 precedent
(rebase, re-gate, state the delta). Landing states (committed /
built / published-to-shortcut) are defined in
`docs/builds-and-shortcuts.md` — reports must name each state
separately.

## Fresh-checkout → green-gate walk

1. Toolchain per README: .NET 10 SDK + MAUI Windows workload.
2. Clone the repo at the pinned browser hash, `git submodule
   update --init` (engine pin recorded in the gate log).
3. Stage the JSC drop per `native\README.md` (else JS pins fail
   loudly, nothing silently falls back).
4. Run the step-1 runner; expect 10462/10458/10462, parity exit 0,
   kevlar pass line, appbuild exe. Anything else is red.
Gaps on a truly fresh machine: the step-1 runner, step-2
`Program.cs`, and the kevlar corpus must be re-created from
this file and the T2 record — everything else the repo covers.

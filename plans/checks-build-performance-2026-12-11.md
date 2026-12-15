# Checks build performance investigation (2026-12-11)

## Outcome

Browser main `e7a664a4415ebc0fecf2dfe9e91c0e743a45a8ff` makes
build-time analyzers opt-in for `Nct.Browser.Checks` only, using
`RunAnalyzersDuringBuild=false` in its project file. Compiler diagnostics,
the product projects' analyzer settings, and live analysis are not disabled by
this setting. For an analyzer-enabled Checks build, explicitly pass
`-p:RunAnalyzersDuringBuild=true`. This is a mitigation: the individual slow
analyzer or rule has not been identified, and analyzer diagnostics for the
Checks host are absent from ordinary builds until it is enabled again.

## Evidence

All measurements below used .NET SDK 10.0.404 on the Windows rig. The
investigation worktree was based on browser `b79b16270538bcf9ef571959e9d900a135fd5660`
and engine `0c24ae9b626dffeba23c0095b9c134428cee7820`. Times are individual
observations, not controlled benchmarks or clean-build guarantees.

- Historical Checks build logs in `C:\dev` show 2 h 8 m to 3 h 31 m, and a
  shadow integration build failed after 1 h 38 m with `csc.exe` exit code 1.
  Those runs experienced contention and memory pressure; the compiler exit
  log does not establish its cause.
- On the unchanged Checks source, `dotnet build
  src/Nct.Browser.Checks/Nct.Browser.Checks.csproj --no-restore --nologo
  -p:RunAnalyzers=false -p:UseSharedCompilation=false -clp:PerformanceSummary`
  succeeded in 40.47 s, of which the Csc task reported 38.03 s. Dependencies
  had already been built. Log: `C:\dev\nct-checks-unsplit-no-analyzers.log`.
- A mechanical prototype wrapped 170 top-level sections in local functions.
  With the same analyzer-disabled settings it built in 31.32 s (Csc 29.68 s).
  Removing the wrappers reproduced the original source text. The prototype was
  discarded: the original source also built quickly without analyzers, so
  the experiment does not justify a large source rewrite. Log:
  `C:\dev\nct-checks-split-experiment.log`.
- The analyzer-enabled prototype was stopped before completion when its
  compiler server reached about 5 GB private memory. An additional bounded
  attempt on the unchanged source with `-p:NoWarn=CA1416` and analyzers
  enabled was stopped at about 5.4 GB private memory; suppressing that warning
  alone did not promptly fix the problem. These aborted attempts cannot
  provide complete per-analyzer timing or a completed baseline. Logs:
  `C:\dev\nct-checks-split-default-build.log` and
  `C:\dev\nct-checks-noca1416.log`.
- With the final project setting, the unchanged Checks source built with
  `dotnet build src/Nct.Browser.Checks/Nct.Browser.Checks.csproj --no-restore
  --nologo -clp:PerformanceSummary` in 25.05 s, Csc 23.57 s, with
  dependencies already built. Log: `C:\dev\nct-checks-final-build.log`.
  MSBuild property queries confirmed the override can be set to `true` and
  that the product Core project still has .NET analyzers enabled.

## Validation

On the final setting and unchanged Checks source, `dotnet run --project
src/Nct.Browser.Checks --no-build --no-restore` exited 0 with 8,344 `ok:`
lines and no `CHECK FAILED` lines. These included 60 section 294 checks and
46 section 295 checks; the renderer-process opt-in was skipped. Log:
`C:\dev\nct-checks-final-run.log`. The output's JavaScriptCore.dll SHA-256
was `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`;
nctlexbor.dll SHA-256 was
`8538FFA3C70C0DD4ED16734D5CD7CE077251459FFCE0D2B06F08C30224B1C595`.

The clean-main Debug snapshot refresh at `e7a664a` succeeded in 18.14 s and
verified browser `e7a664a4415ebc0fecf2dfe9e91c0e743a45a8ff`, engine
`0c24ae9b626dffeba23c0095b9c134428cee7820`, Debug, `dirty=false`. It recorded
`C:\dev\nct-browser-snapshots\20261211-203520-895776e8` as the current
snapshot. Already-running windows retain their old binary.

The files under `C:\dev` are local evidence, not committed artifacts. To
investigate a narrower fix later, capture an uninterrupted analyzer-enabled
build with `-p:RunAnalyzersDuringBuild=true -p:ReportAnalyzer=true`, monitor
memory and contention, and examine the per-analyzer report. That run may be
expensive. Microsoft documents the [build-time and live-analysis controls](https://learn.microsoft.com/en-us/visualstudio/code-quality/disable-code-analysis?view=visualstudio)
and [Roslyn analyzer timing reports](https://github.com/dotnet/roslyn/blob/main/docs/analyzers/Report%20Analyzer%20Format.md).

# Stop report — Cache Storage build (Workers Remainder surface 1, Phase B)

STOPPED at Step 0 (baseline gate). No implementation. No files added or
changed; the tree is clean. This report is the only new file
(`stop-report-cache-build.md`, worktree root).

## HEADs (confirmed at start, unchanged throughout)

- Browser: `C:\Users\jprat\Documents\GitHub\nct-browser-workers-rem`,
  branch `candidate/workers-remainder`,
  `8ce3259` (stacked on `8961dc5` service-workers candidate, itself on
  `b7977dc` workers-pilot). Note: the dispatch named `8961dc5` as the
  base; the worktree additionally carries `8ce3259` (the two Phase A
  design-note commits). No new commits were made in this session.
- Engine: `external/nct-layout-engine` at
  `52e6b15e05e5056d3672ca89d99ac533e1b2f76e`
  (`heads/candidate/workers-remainder` gitlink), as dispatched.
- Tree: `git status --short` empty (apart from the ignored
  workspace-local staging entries) at start and at finish.

## Natives

- `src\Nct.Browser.Core\JavaScript\native\win-x64\JavaScriptCore.dll`
  SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`
  — matches the sanctioned hash. The natives-refresh-artefact exception
  (Step 0.3) does not apply.

## Baseline gate (Step 0, untouched tree, foreground, logged)

- Checks, attempt 1: 3852 `ok:` lines, then died with an unhandled
  exception at the §286 pin below. Exit code uncaptured (the
  `%ERRORLEVEL%` echo in the compound command expanded at parse time;
  recorded here honestly rather than reconstructed).
- Checks, attempt 2 (diagnostic re-run, same tree, `--no-build`):
  byte-identical shape — 4062 log lines, 3852 `ok:` lines, same pin,
  same line. Process exit `-532462766` (`0xE0434352`, unhandled .NET
  exception). The failure is deterministic, not a flake.
- ParityChecks: exit `0`, all sections passed, no failures
  (`Container`, `Dynamic scaffold`, `Shell kit`, `Surface coordinator`,
  `Animation`, `Region`, `Host detach`, `Breakpoint and automation`,
  `Pseudo-class selector`, `CSS var()`, `Google homepage repro`).
- Logs: `%TEMP%\cache-baseline-checks.log`,
  `%TEMP%\cache-baseline2-checks.log`, `%TEMP%\cache-baseline-parity.log`
  (kept out of the tree deliberately).

## §285 / §286 first native execution (stated separately and exactly)

- §285 (dedicated workers): GREEN. All pins passed in both attempts;
  the suite printed `Browser dedicated-worker pilot checks passed`
  (29 `ok: 285` lines, ending `no worker realms leak past the suite`).
- §286 (service workers): RED at first execution. 6 pins passed, then:
  - Section `286`, pin `286: ready resolves the controlling
    registration`, `src/Nct.Browser.Checks/Program.cs:20956`.
  - Expected: `Base() + "/a/"` (i.e.
    `http://127.0.0.1:<port>/a/`; attempt 1 port 62431, attempt 2
    port 62028).
  - Actual: unrecorded by the pin — it asserts bare equality with no
    `saw:` suffix, so the log cannot distinguish a 12 s `SW286`
    timeout (`null`) from a promise rejection (`'rejected'`). Both
    preceding pins (`register` resolving `activated`, `getRegistration`
    / `getRegistrations`) passed, so registration itself succeeded and
    only `navigator.serviceWorker.ready` did not resolve to the scope.
  - Effect: the process died with the unhandled `CHECK FAILED`
    exception; the remaining §286 pins (from `controller` at :20958
    onward: transitional handles, lifecycle order, fallthrough, POST,
    wait-SW, and everything after §286) never executed in either
    attempt.
  - Verdict on the defect (base-stack property, recorded by name, not
    fixed): `286: ready resolves the controlling registration` fails
    deterministically at first native execution of the editor
    candidate. The store/recorded-name form: **service-workers
    candidate `ready` non-resolution**.

## Ruling applied: STOP the surface (Step 0.3)

A §286 pin failed at baseline on the untouched tree with sanctioned
natives, so per the brief there is nothing here to fix inside this
surface. Completed: no implementation, no checklist file
(`plans\cache-storage-checklist.md` NOT created — creating it is
Phase B procedure, not stop-reporting), no §287 pins, no integration-
point edits. The §285/§286 regression fence has no final-gate meaning
because no change was made; the second baseline attempt stands as the
closing gate on the unchanged tree.

## Required tallies

- Checklist totals: rows built `0`; named remainder `all of them` —
  the checklist file was deliberately not started (see above).
- §287 pin count: `0`; no pin class lives anywhere (page-direct,
  worker-mediated, shared-map, end-to-end — none written).
- Final gate counts: identical to baseline (no code changed) —
  Checks dies at the same §286 pin (3852 oks, exit `0xE0434352`),
  ParityChecks exit `0`.
- Files added: `stop-report-cache-build.md` (this file) only.
  Files changed: none.
- Design note open questions (O1 window-gating refresh point; O2
  scope — ruled build-BOTH; O3 SW Headers subset gap — ruled
  pre-existing, pin what the subset supports): unaddressed — the build
  never started, so all three carry forward unchanged, including the
  coordinator rulings, for whoever re-dispatches.
- Gaps remaining, by name: the entire Cache Storage surface —
  realm-side `Cache`/`CacheStorage` (`caches`), host-side
  origin-scoped in-memory store, match semantics
  (ignoreSearch/ignoreMethod/ignoreVary, Vary handling), and
  add/addAll over the checked transport.
- Defects found in the base stack, by name: (1) `286: ready resolves
  the controlling registration` — deterministic baseline failure
  (above). No other defect was found; §285 is green and ParityChecks
  is green.

## Resumption note for Kavi

The surface is unblocked the moment the `ready` defect is dispositioned
in the service-workers candidate (fix, or a ruling that the pin's
expectation — rather than the candidate — is wrong, with the pin
amended on that track, since §285/§286 pins belong to the editor
candidates, not to §287). Re-dispatch of Phase B then starts from a
clean Step 0: re-verify the native hash, re-run the baseline, and only
then proceed to checklist → census → implement → §287.

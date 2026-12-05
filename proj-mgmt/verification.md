# NCT Browser — verification (how to reproduce the evidence)

How the programme's evidence is obtained: environment, native runtime,
gates, comparison harnesses, diagnostics. Results live in the ledger
and status.md; this file explains how to obtain them.

**Maintainer rule:** update when commands, dependencies, harnesses or
supported regimes change — not per test run.

Where an exact command is not in the programme record, the practice is
described and the command is marked **not recorded** rather than
reconstructed.

## Environment

- Verification runs on the user's Windows rig (**desktop-499qg3d**).
- **.NET SDK 10.0.404**, pinned by `C:\dev\global.json`.
- Repositories: `nct-browser` with the `nct-layout-engine` submodule.
- Working checkouts live under `C:\dev` (e.g. the YouTube worktree
  `C:\dev\nct-yt1`); the user's main checkout is not used for
  experimental landings.

## Native runtime (JavaScriptCore)

- Gates are only meaningful with the **certified shimmed
  `JavaScriptCore.dll`** in place — the build from `C:\dev\jsc-build`
  carrying the project's shim (`NCTJSCCreateRealmContext`, Option E).
  The **stock DLL invalidates the evidence**: the landed code requires
  the new export and fails loudly without it, and earlier gate runs
  were only meaningful once the shimmed DLL was staged.
- Certified build identity: SHA-256 `EB2ABB0F…DB52`
  (full: EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52).
  Practice: verify the DLL's hash in the checkout's native folder
  before trusting a gate run; export diff against the previous build
  was exactly one addition.
- The DLL is **git-ignored** (`native/win-x64/*.dll`), never committed;
  each checkout needs the certified DLL staged into its ignored native
  folder. The previous build is preserved at
  `C:\dev\jsc-build\rollback\` with a rollback note.

## Gates

- **Checks** (the browser's own suite) run in **three regimes**:
  1. **Production defaults** — no `NCT_*` variables set.
  2. **Three-opt-out** — `NCT_OWNER_PUMP=0`, `NCT_SNAPSHOT_PAINT=0`,
     `NCT_OWNER_INPUT=0` (each switch has an independent `=0`
     opt-out; the regime restores synchronous behaviour).
  3. **Index-off** — `NCT_FRAG_INDEX=0`.
  A landing is exact only when the counts match the expected totals in
  **every** regime (e.g. DS2: 2225 / 2223 / 2225).
- **ParityChecks** (engine parity suite) must exit 0.
- Counts are taken from **raw output files** (cmd redirection,
  byte-exact counting) — never from PowerShell UTF-16 redirection,
  which corrupts counts.
- Checks must be run **explicitly**: `verify-browser.ps1` does **not**
  run Browser.Checks (its steps are clone/update, engine build, engine
  parity, browser build, CLI demo), so a green verify-browser run is
  not evidence for the Checks suite. Recorded command:
  `dotnet run --project src/Nct.Browser.Checks`. `run-checks-direct.ps1`
  is also named in the record for direct Checks runs.
- `verify-browser.ps1` caveats: it resets the engine submodule to
  `origin/main` before building — it verifies the **pushed** engine,
  wipes synced-but-uncommitted engine files, and files must be
  re-synced after a run. `run-parity.ps1` runs ParityChecks directly
  against the synced engine.
- Clean-clone caution: checkouts lacking the staged native DLLs
  silently **skip** JSC-guarded Checks sections — a green run there
  proves nothing for those sections.

## Headless layout comparison

- The comparison contract (facts.md §10): geometry compared
  **like-for-like** in labelled categories (layout border boxes
  primary; transformed client bounds separate); no element cap;
  effective viewport and device scale factor enforced — a mismatch is
  an **invalid** verdict; three settle modes (load / stable / marker);
  a settle timeout yields **incomplete**, never a parity verdict;
  strict parsing (malformed records counted and listed, never
  zero-filled); NCT capture is one committed generation,
  version-checked.
- Verdict ladder with distinct exit codes: pass, mismatch, partial,
  invalid, incomplete, incomparable.
- Element correspondence is staged (strong / structural / semantic /
  ambiguous / missing); geometry is never the primary matcher; frame
  scope is part of element identity.
- The comparator's adversarial acceptance suite passes 20/20.

## Controlled comparison

- Reference engine: **Chrome for Testing**, headless, on the same
  served page state.
- **Served-build classification is mandatory** on YouTube: kevlar vs
  base are recorded per run, and metrics are kept per build —
  single-run comparisons across builds are invalid (YouTube serves
  both per request under the same pinned user agent; facts.md §11).
- The same pinned user agent, viewport and DSF are used on both sides.

## Replay

- **bb-replay** replays a captured document through the browser with
  recorded patch points, for traced diagnosis of a specific served
  build. It is built and validated against a kevlar capture. Its
  outstanding use — a traced replay of a **base** capture — is blocked
  on served state (see Verification debt).

## Trace flags

All are environment-gated and inert unless set.

| Flag | Purpose |
|---|---|
| `NCT_CE_TRACE` | Custom-element construction and lifecycle outcomes (upgrade success/failure, connectedCallback delivery). Used for kevlar remeasurement runs. |
| `NCT_QS_TRACE` | querySelector receiver-identity and classification diagnostics (brand value, resolved target). Built for the querySelector rejection diagnosis; retained in the landed product (`13f6482`). |
| `NCT_REJECTION_TRACE` | Promise-rejection diagnostics (tracker forwarding / rejectionhandled). Now permanent in `DomBindings.cs`. |
| `NCT_SPIN_TRACE` | Script-execution and responsiveness investigation: script-evaluation start lines (`BrowserPageView.ExecuteSource`) plus timer-promotion and task-start lines (`JsTaskScheduler`, capped). Landed as env-gated diagnostics (`1aeb967`). |

Other diagnostic flags exist in the record (e.g. `NCT_MODULE_TRACE`,
`NCT_MICROTASK_TRACE`); their one-line purposes are as recorded in the
ledger entries that introduced them.

## WPT

- WPT (web-platform-tests) corpora live **outside the repo** at
  `C:\Users\jprat\Documents\NCT-Browser-WPT-Files` on the rig and are
  **never committed** to the nct-browser repo (user decision,
  2026-12-03). Tier corpora are extracted there from `wpt-master.zip`;
  the repo holds code, Checks, and task-list records of results only.

## Verification debt

Verification that cannot currently be performed, kept distinct from
passed evidence:

- **Base-build traced replay outstanding** — no verified base capture
  exists (YouTube served kevlar in all 40 capture rounds, ~200
  consecutive servings), so the WIZ-gate suspects (investigations.md
  (a)) cannot yet be discriminated.
- **§9 Signature B mechanism unverified** — the crash is correlated
  with construction; the owner-disposal hypothesis was tested and not
  supported; no mechanism is established (investigations.md (g)).
- **Layout-compare in the YouTube worktree** — the comparison-suite
  scripts are absent from `C:\dev\nct-yt1`, so layout comparison there
  is **incomparable** and no count is claimed from it; this is the
  standing verification debt recorded during the kevlar
  remeasurements.

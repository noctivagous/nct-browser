# Builds, publishes and the desktop shortcuts

How to tell exactly what a running NCT Browser contains, and how
the two desktop shortcuts on the development rig are kept honest.

## Automatic refresh after a change

Run `powershell -File tools\refresh-shortcuts.ps1` from the checkout containing
the finished change. The standing instruction in `AGENTS.md` tells coding
agents to run it as part of completing browser work. It builds Debug into a
new directory under `C:\dev\nct-browser-snapshots`, checks the assembly's
embedded revisions, configuration and dirty state, then records the verified
snapshot as the current Debug build in
`C:\dev\nct-browser-snapshots\current-debug.txt` (line 1: the exe path;
line 2: its `NCTBUILD` line). Release is built only on request.
The pointer is unchanged if a build or verification fails. Already-open
windows keep running their existing binaries; reopen the desktop icon to
use the new version. Existing snapshots are retained.

## The desktop Debug icon runs the launcher script

The **NCT Browser (Debug)** desktop icon does not point at a built
executable. It runs `tools\launch-debug.ps1` via `powershell.exe`
(`-ExecutionPolicy Bypass -File …`), with the checkout as its working
directory and its icon image taken from the recorded snapshot's exe.
Double-clicking it therefore always gives the same guarantee: pull if
clean, build the Debug version first if the recorded build is stale,
then launch — or just launch when the recorded build is current.

`powershell -File tools\launch-debug.ps1` (from the checkout) is the
same thing from a terminal: if both trees are clean it fast-forward
pulls the checkout and its engine submodule first (a dirty tree is
never pulled or discarded — the pull is skipped and the build carries
`dirty=true`; `-NoPull` skips the pull entirely), rebuilds via
`refresh-shortcuts.ps1` only when the recorded build's embedded
provenance does not name the checkout's browser and engine HEADs with
`dirty=false`, then launches the recorded exe directly — stopping a
running older binary, and leaving an already-running current build
alone. The running process's path is verified against the recorded
target. The script also creates/repairs the desktop icon to point at
itself, and `refresh-shortcuts.ps1` never touches the icon. Failures
are appended to `C:\dev\nct-browser-snapshots\launch-debug.log` and,
for interactive launches, shown in a message box. Release is never
touched.

The script builds the checkout it lives in, including uncommitted changes; it
does not commit or copy changes to `C:\dev\nct-browser`. It checks that the
source revisions and git status did not change during the build. A `dirty=true`
provenance flag indicates uncommitted content but does not fingerprint it.
The legacy scripts and `check-shortcuts.ps1` below assume fixed shortcut
targets and will report snapshot shortcuts as wrong targets. Use the new
script's verification output for snapshots.

## Build provenance is baked in, not looked up

Every build of the App embeds its provenance at build time
(the `NctGenerateBuildInfo` target in
`src/Nct.Browser.App/Nct.Browser.App.csproj` generates the
`BuildInfo` constants into the assembly):

- the browser repo commit the source came from,
- the layout-engine submodule commit,
- the build configuration (Debug or Release),
- the build time (UTC),
- whether the source tree had uncommitted changes ("dirty").

The running app reads these constants from its own executable —
never from a git checkout on disk at launch time, which could
describe completely different source than the binary. The same
block appears in three places, always identical:

- the **About** panel (toolbar button) in the app,
- the debug **State** text (Debug window and the debug server's
  `/state`),
- the header of the Activity drawer's **copied report**.

The constants include a machine-scannable summary line
(`NCTBUILD|browser=…|engine=…|config=…|built=…|dirty=…`) that
publish and check scripts grep out of the built binary to verify
an executable without launching it.

## Legacy fixed shortcut targets

The table and older procedures below describe the prior fixed-target setup.
After a snapshot refresh, the shortcuts point into the snapshot directory.

| Shortcut | Target | What it is |
|---|---|---|
| **NCT Browser (Release)** | `C:\dev\nct-browser-stable\Nct.Browser.App.exe` | A published snapshot (`dotnet publish -c Release`), refreshed only by an explicit publish. It changes when someone publishes, never when source changes. |
| **NCT Browser (Debug)** | `C:\dev\nct-browser\src\Nct.Browser.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe` | **The last Debug build output — not automatically the latest source.** It contains whatever was built most recently; if nobody has built since a commit landed, it is stale by exactly that much. Its About panel says which commit it was built from. |

## Legacy fixed-target refresh

1. Identify the intended browser and engine commits and the source checkout.
   Both scripts below use `C:\dev\nct-browser`, which may be a different
   checkout from the one being edited. Synchronize deliberately and preserve
   any uncommitted changes; a commit hash alone cannot identify dirty changes.
2. Account for any work in running browser windows. Both scripts stop browser
   processes; the publish script also starts a verification instance.
3. Run `C:\dev\app-rebuild.ps1` and require `build exit=0` to refresh Debug.
4. Run `C:\dev\publish-stable.ps1` and require successful verification to
   refresh Release. A build by itself does not update the published snapshot.
5. Run `C:\dev\check-shortcuts.ps1`. Check both shortcut targets and compare
   both embedded browser and engine commits, configurations, and dirty flags
   against the intended source. Its Release CURRENT result checks browser HEAD
   only; a stale Debug build is informational and does not cause a failure.
   Require `dirty=false` when a clean committed build is intended.
6. Launch the requested shortcut and confirm the running app's About panel or
   authenticated debug `/state` shows the expected provenance. Report source,
   Debug build, and Release publish separately.

**Debug server:** NEITHER shortcut enables it. The debug server
is opt-in per launch via the `NCT_BROWSER_DEBUG_SERVER=1`
environment variable, with a random token generated at each
launch (loopback-only — see docs/PRIVILEGE-BOUNDARY.md);
a shortcut sets neither. Launch scripts that need the server
set the variable for that process only and read the launch's
token from the debug log.

## Legacy publishing (Release)

`publish-stable.ps1` (in `C:\dev`, source in the workspace's
`wsl-rig` folder):

1. Reports the source revisions it is about to publish (browser
   HEAD, engine submodule HEAD, dirty state) and the destination.
2. **Stops any running NCT Browser first — republishing requires
   the browser closed**, because the publish overwrites the
   executable the running instance has open. The script says so
   when it does it.
3. Publishes Release into `C:\dev\nct-browser-stable`.
4. Verifies the published executable: its embedded `NCTBUILD`
   summary must name the reported revisions and the Release
   configuration, and a launched instance (started with the
   debug token set for that process only, from the launch
   script's existing configuration — never printed) must show
   the **Activity** button in its toolbar and report the same
   revision in `/state`.

## Legacy staleness check

`check-shortcuts.ps1` (same homes as the publish script) is the
repeatable check, runnable any time:

- both shortcuts exist and point at the executables in the table
  above (a shortcut aimed anywhere else is reported as wrong);
- each target executable exists and carries readable build
  metadata;
- the **Release** publish is compared against the repo HEAD:
  a mismatch is reported as **STALE** (the fix is a publish);
- the **Debug** output's revision is reported with whether it
  matches HEAD — lagging is expected between builds and is
  information, not failure.

## Landing rule — three separate states

Status reports distinguish three states, because they are
refreshed by three different acts and any one can lag the
others (the stale Release publish of 2026-12-01 happened
because only the first two had been refreshed):

1. **Committed and pushed** — the commit is on the remote's
   main, landing-verified by read-back.
2. **Built** — a Debug (or Release) build output exists that
   was compiled from that commit.
3. **Published to the desktop shortcut** — the executable the
   shortcut actually launches carries that commit's embedded
   build metadata, verified in the binary and in the running
   app's displayed revision (About panel or `/state`).

A commit is not "ready to try" until the state the user will
actually open — for the desktop, state 3 — has been refreshed
and verified. A report names which of the three states it has
established and which it has not; "pushed" alone never implies
"ready to try".

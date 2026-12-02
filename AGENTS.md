# Building and launching NCT Browser

After completing a browser or layout-engine change intended for the user to try,
automatically run `powershell -File tools\refresh-shortcuts.ps1` from the checkout
that contains the change. It builds and verifies Debug in a new snapshot and
records it as the current Debug build in
`C:\dev\nct-browser-snapshots\current-debug.txt`, without closing running windows.
Build or publish Release only when explicitly requested.
Report the embedded revisions, dirty state, and any refresh failure. An open
window continues to run its old binary; reopening the desktop icon runs the update.
Do not commit, push, discard changes, or change checkouts merely to refresh.
The script checks that git revisions and status do not change while building;
dirty build metadata does not identify the exact uncommitted source content.

The desktop "NCT Browser (Debug)" icon does not point at a build. It runs
`tools\launch-debug.ps1` (via powershell.exe), which pulls when the trees are
clean, rebuilds via `refresh-shortcuts.ps1` when the recorded build is stale,
and launches the recorded executable. `refresh-shortcuts.ps1` never touches
the icon; `launch-debug.ps1` creates/repairs it to point at itself.

Read `docs/builds-and-shortcuts.md` for provenance and launch details. The older
`C:\dev` scripts and `check-shortcuts.ps1` assume legacy fixed targets; they do
not verify or refresh snapshot builds. Use the snapshot scripts' checks.
Never overwrite or discard changes in another checkout to synchronize it.

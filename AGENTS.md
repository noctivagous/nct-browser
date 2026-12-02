# Building and launching NCT Browser

After completing a browser or layout-engine change intended for the user to try,
automatically run `powershell -File tools\refresh-shortcuts.ps1` from the checkout
that contains the change. It builds and verifies Debug in a new snapshot and
updates the Debug desktop shortcut without closing running windows. Build or
publish Release only when explicitly requested.
Report the embedded revisions, dirty state, and any refresh failure. An open
window continues to run its old binary; reopen the shortcut to see the update.
Do not commit, push, discard changes, or change checkouts merely to refresh.
The script checks that git revisions and status do not change while building;
dirty build metadata does not identify the exact uncommitted source content.

Read `docs/builds-and-shortcuts.md` for provenance and launch details. The older
`C:\dev` scripts and `check-shortcuts.ps1` assume legacy fixed targets; they do
not verify or refresh snapshot shortcuts. Use the snapshot script's checks.
Never overwrite or discard changes in another checkout to synchronize it.

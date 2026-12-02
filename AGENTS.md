# Building and launching NCT Browser

The desktop shortcuts use the separate checkout at `C:\dev\nct-browser`, not
necessarily the checkout you are editing. Before building or launching, read
`docs/builds-and-shortcuts.md` and identify the intended browser commit, engine
submodule commit, source checkout, and whether uncommitted changes must be included.
Never overwrite or discard changes in either checkout to synchronize them.

The Debug shortcut runs the last Debug build in `C:\dev\nct-browser`; the Release
shortcut runs the published snapshot in `C:\dev\nct-browser-stable`. Building
one does not refresh the other. To refresh both, run `C:\dev\app-rebuild.ps1`
and require `build exit=0`, then run `C:\dev\publish-stable.ps1` and require its
verification to succeed. These scripts stop running browser instances; the
publish script also launches a verification instance. Do not stop an active
instance without accounting for the user's work.

Run `C:\dev\check-shortcuts.ps1` and inspect both entries before launching.
Its success exit code and Release CURRENT status alone do not prove Debug is
current, nor do they verify the engine revision or clean state. Compare each
target's embedded browser and engine commits, configuration, and dirty flag
with the intended source. If a clean committed build is required, both must
report `dirty=false`. Resolve any mismatch before launching the requested
shortcut. Confirm the running app's About panel or authenticated debug `/state`
reports the expected provenance, and report the source, built, and published
states separately. Never infer executable freshness from the checkout or timestamps.

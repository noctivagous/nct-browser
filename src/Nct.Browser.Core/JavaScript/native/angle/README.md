# Vendored ANGLE (WebGL backend)

User ruling Q3 (b), 2026-12-10: ANGLE is VENDORED deliberately, not a
pinned passenger of the JavaScriptCore bundle.

## What is vendored

- `win-x64/libEGL.dll` (19,456 B) and `win-x64/libGLESv2.dll`
  (5,350,400 B): the ANGLE pair, committed as the named WebGL backend
  component. Provenance: Playwright WebKit WinCairo bundle (the PDB
  path inside libEGL.dll names the Playwright WebKit WinCairo build).
- `ANGLE-VERSION.txt`: the exact version and rig evidence snapshot.
- `SHA256SUMS`: the committed hashes, matching the Phase 1 inventory
  (checklist B0-2).

## How it rides to the output

`Nct.Browser.Core.csproj` copies `angle/win-x64/*.dll` beside the
consuming app when present, next to the existing
`JavaScript/native/win-x64/*.dll` glob. Absence is supported: without
the DLLs the GL bridge reports unavailable and `getContext('webgl')`
takes the spec failure path (null plus webglcontextcreationerror).

## Authority note

The legacy passenger copies under `JavaScript/native/win-x64/` are
byte-identical (verified by SHA-256 at vendoring time) but ignored by
git and NOT authoritative. Do not copy natives from any other
checkout; if a vendored binary goes stale, stop and report rather than
fetching DLLs around. Until the legacy copies are removed, the
vendored pair wins on identical bytes.

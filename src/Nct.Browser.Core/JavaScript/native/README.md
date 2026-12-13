# JavaScriptCore native libraries

`JavaScriptCoreEngine` needs `JavaScriptCore.dll` and its ICU dependency
DLLs beside the app. They are **not committed** (JavaScriptCore.dll alone
is ~35 MB).

**Stage them with the script (the supported method, run from anywhere):**

    powershell -File tools/javascriptcore/stage-natives.ps1

For another checkout add `-Target <checkout-root>`; if the certified
build output lives elsewhere add `-Source <build-bin-folder>`. What the
script does is copy the build's `bin/JavaScriptCore.dll` and ICU 77 DLLs
into `win-x64/` here -- but only after asserting the source (all 7 delta
files present, and `JavaScriptCore.dll` hashing to the certified value
below), and it re-verifies the staged copy afterwards. On a fresh
checkout the destination starts empty, so after staging also copy the
remaining bundle files from a full staged checkout before the engine
can run (the script warns about this).

**Current source (2026-12-04): NCT's own build.** WebKit main @
`e037ae114683216e720af2f82f08b27a4bd2e516`, JSCOnly port, with the module
shim, Workstreams A and B, and the Option E realm contexts patched in --
see `tools/javascriptcore/README.md` for the pin, the patch, the build
recipe and the verification record. Certified `JavaScriptCore.dll`:
34,819,072 bytes, SHA-256
`EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`.
Current main requires the `NCTJSCCreateRealmContext` export and fails
loudly without it, so a stale DLL (a stock bundle or a pre-certification
build) will not do.
`Nct.Browser.Core.csproj` copies `win-x64/*.dll` to the output directory
when present; without them `JavaScriptCoreEngine.IsAvailable` is false
and the engine throws `NotSupportedException` rather than falling back.

## Vendored ANGLE (WebGL backend, user ruling Q3 (b) 2026-12-10)

ANGLE 2.1.29448 (`win-x64/libEGL.dll` + `win-x64/libGLESv2.dll`) is
committed under `angle/` as the named WebGL backend component: see
`angle/README.md` for version, provenance and hashes. The `.csproj`
copies `angle/win-x64/*.dll` to the output alongside this directory.
The byte-identical passenger copies here are legacy and not
authoritative.

A stock WinCairo-family DLL (e.g. Playwright's WebKit r2403 bundle) runs
classic scripts identically, but has no `NCTJSCSetModuleFetchCallback`
export: the engine then reports native modules unavailable and module
scripts fail with a diagnostic instead of running.

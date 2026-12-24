# JavaScriptCore native libraries

`JavaScriptCoreEngine` needs `JavaScriptCore.dll` and its ICU dependency
DLLs beside the app. They are **not committed** (JavaScriptCore.dll alone
is ~35 MB).

**Stage them with the script (the supported method, run from anywhere):**

    powershell -File tools/javascriptcore/stage-natives.ps1

For another checkout add `-Target <checkout-root>`; if the certified
build output lives elsewhere add `-Source <build-bin-folder>`; if the
Playwright bundle zip is already on disk add `-BundleZip <path>`.
What the script does is assemble all 52 files from the two named
sources -- the 7-file certified delta from the local build output
(asserted present, with `JavaScriptCore.dll` hashing to the certified
value below) and the 45-file WebKit dependency closure extracted from
the pinned Playwright WebKit r2403 bundle (each file asserted against
the committed manifest
`tools/javascriptcore/bundle-r2403-SHA256SUMS`) -- and it censuses the
destination afterwards (exactly the 52 expected files, staged
`JavaScriptCore.dll` re-verified). On any failure it copies NOTHING
from the failing class and exits non-zero. Never copy natives from
another checkout: the script is the only supported source.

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

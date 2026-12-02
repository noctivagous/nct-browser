# JavaScriptCore native libraries

`JavaScriptCoreEngine` needs `JavaScriptCore.dll` and its ICU dependency
DLLs beside the app. They are **not committed** (JavaScriptCore.dll alone
is ~35 MB).

**Current source (2026-12-02): NCT's own build.** WebKit main @
`e037ae114683216e720af2f82f08b27a4bd2e516`, JSCOnly port, with the module
shim patched in — see `tools/javascriptcore/README.md` for the pin, the
patch, the build recipe and the verification record. Copy the build's
`bin/JavaScriptCore.dll` and ICU 77 DLLs into `win-x64/` here.
`Nct.Browser.Core.csproj` copies `win-x64/*.dll` to the output directory
when present; without them `JavaScriptCoreEngine.IsAvailable` is false
and the engine throws `NotSupportedException` rather than falling back.

A stock WinCairo-family DLL (e.g. Playwright's WebKit r2403 bundle) runs
classic scripts identically, but has no `NCTJSCSetModuleFetchCallback`
export: the engine then reports native modules unavailable and module
scripts fail with a diagnostic instead of running.

# JavaScriptCore native libraries

`JavaScriptCoreEngine` needs the WinCairo-family `JavaScriptCore.dll` and its
dependency DLLs beside the app. They are **not committed** (JavaScriptCore.dll
alone is ~35 MB).

Spike-verified source (2026-11-30): Playwright's WebKit build for Windows,
revision 2403 — `webkit-win64.zip` from
https://playwright.azureedge.net/builds/webkit/2403/webkit-win64.zip —
extract the DLLs into `win-x64/` here. `Nct.Browser.Core.csproj` copies them
to the output directory when present; without them
`JavaScriptCoreEngine.IsAvailable` is false and the engine throws
`NotSupportedException` rather than falling back.

For a production pin, take the same DLLs from WebKit's official WinCairo
build archive instead of the Playwright mirror and record the revision here.

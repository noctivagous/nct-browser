# NCT Browser app (MAUI shell)

The Windows shell: a URL bar over one Skia surface, hosting `BrowserPageView`.
Deliberately not part of `Nct.Browser.sln` — building it requires the MAUI
Windows workload, and the engine/browser gate should not depend on that.

Build: `dotnet build src/Nct.Browser.App`
Run the produced `Nct.Browser.App.exe` from its output folder (the Lexbor DLL
is copied there by the Core project; JavaScriptCore DLLs too, when present).

v1 limits, stated plainly: layout in device pixels (no DIP scaling), no
scrolling (long pages clip at the window bottom), no link clicking, no tabs.
The page pipeline underneath (session, layout, paint) is the same one the CLI
verifies.

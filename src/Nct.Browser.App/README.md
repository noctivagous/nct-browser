# NCT Browser app (MAUI shell)

The Windows shell: a URL bar with back/forward over a scrollable Skia
surface, hosting `BrowserPageView`. Deliberately not part of
`Nct.Browser.sln` — building it requires the MAUI Windows workload, and the
engine/browser gate should not depend on that.

Build: `dotnet build src/Nct.Browser.App`
Run the produced `Nct.Browser.App.exe` from its output folder (the Lexbor DLL
is copied there by the Core project; JavaScriptCore DLLs too, when present).
The start page in the URL bar loads automatically on launch. A tap first
dispatches a DOM click through the page's scripts; a link navigates only
when no listener prevents the default.

## Launch arguments

Pass an absolute HTTP or HTTPS URL to open it in a window. `--url` is
optional:

```powershell
.\Nct.Browser.App.exe --url https://slashdot.org/
```

Render a full-page PNG without opening a window:

```powershell
.\Nct.Browser.App.exe --headless --screenshot page.png --width 1280 https://slashdot.org/
```

`--width` defaults to 1024 pixels and accepts 1 through 8192. Headless
mode uses the same page network capability setting as the app. It captures
after navigation and initial script execution; image loading is progressive,
so the capture may precede late images or timers. Output and errors go to
standard output and standard error, and the exit code is zero on success.
Use `--help` to display usage. In PowerShell, use `Start-Process -Wait` or
another process runner that waits for Windows GUI applications when a script
needs to wait for the PNG and check the exit code.

## Debug system

Built into the browser from the start, in three faces over one set of
collectors (`DebugInfo`), so they can never disagree:

- **Debug window** — the Debug button opens a second window with tabs for
  State, DOM, Fragments, Styles, Diagnostics, Log and the pipeline's own
  Render, plus an eval box that runs script in the page. It refreshes once
  a second while open. New subsystems add their state here as they land.
  The State, DOM, Fragments and Styles tabs are split vertically: NCT
  Browser on top, the Chrome for Testing reference below, in the same
  text shapes.
- **Debug server** — `http://127.0.0.1:8797/` inside the app process:
  `/health /state /dom /fragments /styles /diagnostics /log
  /screenshot.png` to query the ACTUAL OPEN APP, and `POST /navigate?url=`,
  `POST /eval` (body = script), `POST /click?x=&y=`, `POST /log/clear` to
  drive it. Everything reads the live page view on the UI thread.
  `/chrome/state /chrome/dom /chrome/fragments /chrome/styles` serve the
  same collectors for Chrome for Testing, read live over CDP
  (127.0.0.1:9223) — an "(unavailable: ...)" text when Chrome is not
  running.
- **Debug log** — `BrowserDebugLog` (Core): timestamped, categorised lines
  to a ring buffer and to `%LOCALAPPDATA%\NctBrowser\debug.log`
  (override with the `NCT_BROWSER_LOG` environment variable). Navigation,
  import, style, image, script, layout, paint and shell events are logged;
  exceptions in the paint handler are captured there instead of vanishing.

v1 limits, stated plainly: layout in device pixels (no DIP scaling beyond
the height conversion), no tabs, no text selection or forms yet.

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

Pass an HTTP or HTTPS URL, a local HTML path, or a `file:` URL to open it
in a window. `--url` and `--file` are optional for positional inputs:

```powershell
.\Nct.Browser.App.exe --url https://slashdot.org/
.\Nct.Browser.App.exe --file 'C:\pages\sample.html'
```

Capture one page in several formats without opening a window:

```powershell
.\Nct.Browser.App.exe --headless --width 1280 --screenshot page.png --skp page.skp --pdf page.pdf --report page.json --dom dom.json --diagnostics diagnostics.txt --log log.txt https://slashdot.org/
```

All output flags are optional individually; headless mode requires at least
one. `--screenshot` accepts PNG, JPEG (`.jpg` or `.jpeg`), or WebP based on
its extension; JPEG and WebP use quality 90. PNG is lossless. `--skp` records
Skia drawing commands; replay can depend on compatible Skia and fonts. `--pdf`
produces a single page sized to the full capture, with one CSS pixel per PDF
point; it is not paginated for printing. Very tall pages may exceed PDF viewer
page-size limits. `--report` writes JSON containing build provenance, viewport,
element paths and computed styles, fragment geometry, and diagnostics. `--dom`
writes a JSON node snapshot including all text and attributes. `--diagnostics`
and `--log` write text; the log is limited to the latest 400 entries and
redacts debug-server tokens. These files can contain page content and URLs.

Local files are loaded as isolated byte documents. Inline styles and scripts
work; relative linked stylesheets, scripts and images currently have no base
URL and cannot load. Local files can be opened only when explicitly specified
at launch; web pages cannot navigate to arbitrary local files.

`--width` defaults to 1024 pixels and accepts 1 through 8192. It sets the
capture layout width; navigation-time resource selection currently starts at
the renderer's default viewport. Headless
mode uses the same page network capability setting as the app. It captures
after navigation and initial script execution; image loading is progressive,
so the capture may precede late images or timers. Output and errors go to
standard output and standard error, and the exit code is zero on success.
JavaScript requires the optional native JavaScriptCore bundle described in
`src/Nct.Browser.Core/JavaScript/native/README.md`; if it is unavailable,
scripts are skipped and the script diagnostics and log report the reason.
Use `--help` to display usage. In PowerShell, use `Start-Process -Wait` or
another process runner that waits for Windows GUI applications when a script
needs to wait for output files and check the exit code. Output paths must be
distinct and cannot overwrite the input file.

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

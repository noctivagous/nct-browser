# Privilege boundary: inventory and design

Status: inventory of what exists today (2026-11-30) plus the boundary
design. The design is not yet implemented. Until it is, **this browser is a
development browser for trusted content and local testing; it must not be
described as safe for arbitrary untrusted pages** — the same position the
architecture discussion (`plans/architecture_discussion.md` §2) takes.

The PageContext is the designed attachment point: it already owns one
navigation's document, origin (its final URI), resources, JS context and
layout snapshot, so origin and permitted capabilities attach there when
they are built. A context is a bookkeeping boundary, not a security
sandbox: today everything below runs in the shell's process.

## Inventory — privileged operations that exist now

### 1. The debug server (highest privilege, weakest control)

`src/Nct.Browser.App/DebugServer.cs` starts an HttpListener on
`http://127.0.0.1:8797/` unconditionally at app start. There is **no
authentication and no Host-header check**. Endpoints:

| Endpoint | Privilege |
| --- | --- |
| `POST /eval` | Arbitrary script execution in the current page's context, with the page's full DOM authority. Whoever reaches the port effectively owns every page the browser opens. |
| `POST /navigate?url=` | Drives the browser to any URL. |
| `POST /click?x=&y=` | Synthesizes trusted clicks (fires page listeners, follows links). |
| `GET /state`, `/dom`, `/styles`, `/fragments`, `/diagnostics` | Reads the current page's full content and computed styles. |
| `GET /screenshot.png` | The rendered page as an image. |
| `GET /log` | The debug log, which contains every URL visited. |
| `POST /log/clear` | Erases the log. |
| `GET /chrome/state|dom|fragments|styles` | Proxies control of the Chrome for Testing reference instance (itself an unauthenticated CDP channel on port 9223). |

Loopback is not an authorization boundary. Any local process can call
these endpoints, and because requests are accepted on the listener prefix
without a Host check, a page open in the user's *other* browser can reach
them cross-origin with simple requests (a form POST with a text body is
enough for `/eval`). This is a drive-by surface, not just a local one.

### 2. The debug window

The shell's Debug window has an eval box with the same power as `/eval`.
It is gated by being the user's own local UI, which is the correct gate
for a user action — the problem is only that the HTTP face duplicates the
power without any gate at all.

### 3. What web content can already do

- **Fetch anything the process can reach.** Page subresources (linked
  stylesheets, images, script src) and navigations go through PageFetcher
  with no origin policy, no mixed-content rule, and no intranet/SSRF
  restriction. A page can probe `http://192.168.1.1/` as easily as a CDN.
- **Run native code paths in-process.** JavaScriptCore executes page
  scripts inside the shell process; lexbor parses page HTML in-process;
  SkiaSharp/HarfBuzz decode page images, fonts and text in-process. A bug
  in any of these native stacks is a shell compromise today. There is no
  process isolation, and interfaces alone do not provide it.
- **Use the whole binding surface.** Scripts get exactly what DomBindings
  installs — document/element mutation, attributes, event listeners,
  timers (setTimeout/setInterval), queueMicrotask, navigator constants —
  and nothing else: no file access, no .NET objects, no shell handle.
  That surface is the capability set, and it is small enough to enumerate
  in the DomBindings doc comment. New APIs widen it deliberately or not
  at all.
- **Burn resources.** There are no limits on DOM size, decoded image
  bytes, pending timers (the view caps tasks per pump, but a page can
  re-arm forever), or script run time (a synchronous infinite loop in a
  page script blocks the engine's lock and, with it, the shell's script
  pumping and click dispatch). Availability attacks against the shell are
  currently unmitigated.
- **Persist nothing.** There is no cookie jar, no web storage, no cache.
  Nothing for a page to steal yet — and when these are added they become
  privileged storage that belongs behind the context's origin.

### 4. Shell and CLI

- The CLI (`parsefile`, `runfile`, `fetch`, …) reads arbitrary local
  files and fetches arbitrary URLs at the user's own invocation — a
  developer tool acting as the user, acceptable as-is.
- The debug log file (`%LOCALAPPDATA%\NctBrowser\debug.log`) records
  visited URLs and page diagnostics on disk. Local, user-owned, but worth
  knowing it exists.
- RigAgent (the test harness on the developer's Windows machine) is not
  part of the browser and not part of this boundary; it is Tailscale-only
  and key-gated, and ships nowhere.

## Design — the boundary to build

1. **Development surfaces are opt-in, never ambient.** The debug server
   (and with it `/eval`, `/navigate`, `/click`, `/chrome/*`) starts only
   under an explicit development configuration — an environment variable
   or a shell toggle the user turns on — and is off in any build meant to
   load untrusted pages. The debug *window* stays available: it is the
   user's own UI.
2. **When the server is on, it authenticates.** A per-launch random token
   (sent as a header) is generated at start and shown only where the user
   already looks: the debug window and the debug log's first line. The
   listener also requires the Host header to be `127.0.0.1` (kills DNS
   rebinding) and keeps its loopback-only prefix. Loopback + token + Host
   check is a development-grade boundary; it is still not a product
   security feature.
3. **Capabilities attach to the PageContext, scoped by origin.** The
   context's origin is its final URI's origin. Every future Web API
   declares the capability it needs in the coverage catalog (per the Web
   IDL plan) before its binding is exposed; the binding layer checks the
   context's grant. Today the grant is uniform ("ordinary web page"), and
   the value of the rule is that the check point exists before APIs
   multiply.
4. **Fetch policy lives at the context, not in the fetcher.** PageFetcher
   stays a dumb byte pipe for trusted callers (CLI, tests). Resource loads
   on behalf of a page carry the requesting context, and the rules that
   will land there — cookies, CORS, mixed content, and a decision about
   private-network access — enforce at that seam.
5. **Resource limits are context policy.** Caps on pending timers,
   decoded image bytes, and document size are enforced per context and
   reported as diagnostics when hit. Script run time needs an engine
   interrupt (JavaScriptCore's watchdog/terminated-execution hooks) —
   noted as the one limit that needs native work, not just bookkeeping.
6. **Isolation later, shaped now.** A future content process would own
   exactly a PageContext's contents — document, resources, JS engine,
   snapshot — and the shell would keep navigation UI, history and the
   debug surfaces. No current API crosses that line except through the
   view's published-context reads, which is deliberate: today's structure
   is the isolation boundary's dress rehearsal, not a substitute for it.

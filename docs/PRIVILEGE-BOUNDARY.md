# Privilege boundary: inventory and design

Status: partially implemented boundary (2026-12-01). **This browser is a
development browser for trusted content and local testing; it must not be
described as safe for arbitrary untrusted pages** — the same position the
architecture discussion (`plans/architecture_discussion.md` §2) takes.

The PageContext is the attachment point: it owns one navigation's document,
final URI, resources, JS context and layout snapshot. `PageCapabilities`
holds immutable host grants and denies absent grants; each new context
defaults to no grants. Page stylesheet, image and external-script requests and
form submissions check the network grant; explicit shell navigation remains
available. The app grants page network access by default (a product
decision recorded in docs/page-network-access.md);
`NCT_ALLOW_PAGE_NETWORK=0` is the explicit opt-out.
Stylesheet, image, external-script and form URLs must be HTTP(S), and HTTPS pages
reject HTTP URLs at every redirect hop. The checked transport disables automatic
redirects and limits the chain to 20; custom transports must implement the
checked contract or fail closed. The grant itself does not restrict
destinations. Script-facing fetch() follows the CORS slice of
docs/cors-design.md (implemented 2026-12-01, replacing that day's
same-origin-only subset): cross-origin reads need the response's
grant, and cross-origin hops carry no credentials. Checked-transport
request types (subresources, forms, script fetch) have a
private-network restriction — a public page may not address
local/private targets (docs/private-network-access-plan.md,
implemented). Top-level navigation: USER-initiated navigation is
exempt by design; SCRIPT-initiated navigation is gated since
2026-12-02 (the location bridge rides the checked transport with
the gate keyed on the navigating page; Checks section 66).
A final URI is not itself a complete web origin (opaque and inherited
origins require explicit rules). Policy must check the context's lifetime,
derive the correct origin, and apply permissions and request-specific web
rules at every operation; a host grant by itself is insufficient. Capabilities
must never be exposed as ambient shell authority to script. A context is a bookkeeping boundary, not a security
sandbox: today everything below runs in the shell's process.

## Inventory — privileged operations that exist now

### 1. The debug server (highest privilege, weakest control)

`src/Nct.Browser.App/DebugServer.cs` starts only under an explicit
opt-in (`NCT_BROWSER_DEBUG_SERVER=1`). At start it generates a fresh
random token for that launch only — never configured, never stored —
and writes it to the debug log and the debug window's state text,
which are the harness read paths; clients send it in the
`X-Nct-Debug-Token` request header. The server binds
`http://127.0.0.1:8797/`, requires the exact Host header and rejects
requests carrying an Origin header. The token is not a sandbox. Endpoints:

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

Loopback alone is not an authorization boundary. A process that obtains the
token can control the server. The listener's complete integration and its
clients still require testing on the Windows rig.

### 2. The debug window

The shell's Debug window has an eval box with the same power as `/eval`.
It is gated by being the user's own local UI, which is the correct gate
for a user action — the problem is only that the HTTP face duplicates the
power without any gate at all.

### 3. What web content can already do

- **With the page network grant, request anything the process can reach
  on the public network.** Page subresources and form submissions have
  no origin policy, but they DO have the private-network restriction
  (a public page may not address local/private targets, per hop,
  pinned) and pass the per-hop scheme, mixed-content and
  redirect-limit checks in the checked transport. Script fetch()
  follows CORS (docs/page-network-access.md). Shell (user-initiated)
  navigations are separate and exempt from the address gate by
  design; script-initiated navigations are gated (section 66).
  Cookies on the checked transport are SameSite-enforced since
  2026-12-02 (Checks section 67).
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
- **Persist almost nothing.** A per-session in-memory CookieJar backs
  both transports and document.cookie (HttpOnly hidden from script);
  nothing is written to disk, and there is no web storage and no
  cache. The jar has no SameSite enforcement and no per-site
  partitioning yet (docs/page-network-access.md).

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
   user's own UI. **Implemented** (2026-12-01): the opt-in is
   `NCT_BROWSER_DEBUG_SERVER=1`; neither desktop shortcut sets it.
2. **When the server is on, it authenticates.** A per-launch random token
   (sent as a header) is generated at start and shown only where the user
   already looks: the debug window and the debug log's first line. The
   listener also requires the Host header to be `127.0.0.1` (kills DNS
   rebinding) and keeps its loopback-only prefix. Loopback + token + Host
   check is a development-grade boundary; it is still not a product
   security feature. **Implemented** (2026-12-01): the token is 32
   random bytes per launch, written to the debug log at server start
   and shown in the debug window's state text; rig harnesses read it
   from the log — there is no configured secret and no bypass.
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
6. **Isolation later, shaped now.** (The full design now lives in
   docs/process-isolation-design.md, 2026-12-02: shell/renderer
   split, IPC authority, lifetime, crash behavior and limits —
   design only, nothing implemented.) A future content process would own
   exactly a PageContext's contents — document, resources, JS engine,
   snapshot — and the shell would keep navigation UI, history and the
   debug surfaces. No current API crosses that line except through the
   view's published-context reads, which is deliberate: today's structure
   is the isolation boundary's dress rehearsal, not a substitute for it.

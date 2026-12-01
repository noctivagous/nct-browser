# Page network access: current state, gaps, and the default

Status: **applied 2026-12-01, on the owner's decision.** Page network
access is now the product default; `NCT_ALLOW_PAGE_NETWORK=0` is the
explicit opt-out. The regression described below passes on both arms,
and the stable publish has been refreshed and verified in the
shortcut's configuration (no grant variable set). The protections and
gaps sections below remain current: the grant is a capability switch,
not a security boundary.

## Finding: the difference is launcher configuration, not code paths

Every page-originated network request (subresource scripts, styles and
images, form submissions, and script `fetch()`) goes through one
checked transport gated on the view's `PageCapabilities`. The App
shell makes exactly one grant decision, in `MainPage.xaml.cs` —
since 2026-12-01 it grants by default, with the environment variable
as the explicit opt-out:

```csharp
var pageCapabilities = Environment.GetEnvironmentVariable("NCT_ALLOW_PAGE_NETWORK") == "0"
    ? PageCapabilities.None : new PageCapabilities([PageCapability.Network]);
```

Top-level navigation is deliberately not gated (it is host-initiated)
and uses the unchecked transport, so a page always *loads*; without
the grant it loads bare — no external scripts, styles or images, no
form submission, no `fetch()`.

How this was found — the pre-change launcher audit (2026-12-01, rig
`C:\dev` plus the workspace copies): the grant used to require
`NCT_ALLOW_PAGE_NETWORK` to be exactly `1`, and only the harness
launchers set it (`launch-flight.ps1`, `launch-stable-debug.ps1`,
`run-wpt-lines.ps1`, and `launch-app.ps1`, the last added while
diagnosing the example.com report). The desktop shortcut →
`C:\dev\nct-browser-stable\Nct.Browser.App.exe` set nothing, so the
normal user launch was the broken configuration: the same browser
behaved as two different products depending on which launcher
started it, and today's example.com — a 577-byte shell whose content
is injected by an external script — rendered as a single paragraph.
The redundant `= '1'` lines were removed from all four launchers
with the change, so no launcher can silently diverge from the
product default again. `Nct.Browser.Cli` still constructs its views
with `PageCapabilities.None` in code; it is a developer tool.

## What the capability machinery does today

`PageCapabilities` is deny-by-default and immutable; a view carries
its grant for its lifetime, and popup/child views inherit the parent
view's grant. `PageNetworkPolicy.Check` runs inside the checked
transport (`PageFetcher.FetchCheckedAsync`) before **every** request,
including each redirect hop, and enforces:

- the `Network` grant is present;
- the scheme is `http` or `https` only;
- an HTTPS page may not request an HTTP target (mixed-content
  downgrade blocked, per hop, before the request is sent — a blocked
  redirect target never receives the request or its body).

The checked transport follows redirects manually (the handler's
automatic redirect is disabled): at most 20 hops, with 301/302
POST→GET and 303 method rewriting per HTTP semantics. Browser.Checks
covers this: redirect-to-insecure blocked before sending, POST
redirect method/body behaviour, the denied view ("ungranted page
cannot fetch a stylesheet"), and the HTTPS→HTTP stylesheet block.
Those checks construct their views with explicit capabilities, so
they do not depend on the App default and survive the proposed change
unchanged.

Cookies ride both transports through one in-memory `CookieJar`
(standard domain/path rules via `CookieContainer`; nothing persists
across runs). TLS uses platform validation and fails hard — there is
no certificate-error bypass. The debug server is unrelated to this
grant: it starts only when `NCT_DEBUG_TOKEN` is set, and stays opt-in
under this proposal.

## What the grant is not: a security boundary

Granting `Network` by default makes pages work. It does not make
them safe. The following protections that users associate with a
browser are **absent**, and the grant must not be described as
providing them:

- **Origin policy / CORS.** Any page may fetch any `http(s)` origin,
  and script `fetch()` can *read* cross-origin response bodies — there
  is no same-origin policy and no `Access-Control-*` enforcement.
  (Cross-origin subresource *loads* are normal browser behaviour;
  cross-origin *reads* are what CORS exists to prevent.)
- **Local and private networks.** Nothing blocks loopback
  (`127.0.0.0/8`, `::1`), RFC-1918 ranges, link-local
  (`169.254.0.0/16`, including cloud metadata endpoints), or the name
  `localhost`; there is no DNS-rebinding defence (names are resolved
  per connection, unpinned). A hostile page can probe and POST to
  services on the user's machine and LAN. Every local test fixture in
  this repo depends on loopback loads being allowed, so any future
  restriction needs a deliberate local-development carve-out design,
  not a blanket block.
- **Process isolation.** JavaScriptCore runs in-process. There is no
  renderer process, no site isolation, and no sandbox: a JS-engine
  compromise is a compromise of the app process and the user account
  it runs as. Page script shares the process with the shell and, when
  enabled, the debug server.
- **Content policy.** `Content-Security-Policy` response headers are
  not enforced; `HSTS` is not tracked; there are no per-site
  permissions, prompts, or settings — the capability is one
  all-or-nothing grant per view.

One documentation drift fixed with the change: the
`PageNetworkPolicy` summary said redirect policy "remains separate
work", but the checked transport has enforced the check per redirect
hop since the foundation commit. The comment now describes the
implemented behaviour.

## The change as applied

1. `MainPage.xaml.cs`: grant `PageCapability.Network` by default.
   The environment variable becomes an explicit opt-out kill switch:
   `NCT_ALLOW_PAGE_NETWORK=0` yields `PageCapabilities.None`; any
   other value, or the variable being absent, grants. The capability
   checks themselves do not change.
2. Launchers: remove the now-redundant `= '1'` lines from
   `launch-app.ps1`, `launch-flight.ps1`, `launch-stable-debug.ps1`
   and `run-wpt-lines.ps1`, so no launcher can silently diverge from
   the product default again. Harnesses that need the denied path set
   `= '0'` explicitly.
3. `Nct.Browser.Cli` is unchanged (it is a developer tool and
   constructs `PageCapabilities.None` deliberately).

## Regression

`tools/compare/run-net-default.ps1` (+ `net-probe.py`, test pages
`net-script.html` / `net-inject.js`) launches the app executable
directly with a controlled environment, twice:

- **normal arm** — variable absent: the external script must load and
  its `insertAdjacentHTML` node must appear in the DOM;
- **denied arm** — variable `0`: the script must be blocked, with the
  "capability is unavailable" diagnostic present.

Measured 2026-12-01, before the change: **normal arm FAIL**
(`injected=False, denied-diagnostic=True` — the bug, reproduced in
the normal configuration), **denied arm PASS**. After the change:
**both arms PASS**, alongside the existing Browser.Checks denied-path
tests (checks exit 0). The stable publish was refreshed the same day
and verified with the shortcut's own configuration — the stable exe
launched with no grant variable set loads the external script
(`verify-stable-default.ps1`).

# Page network access: current state, gaps, and the default

## Current Fetch and subresource CORS status (2026-12-11)
The dated updates below are historical. Sections 297-299 expanded the Fetch
API and CORS implementation: script fetch supports `cors`, `same-origin`
and `no-cors` modes, redirected preflights and a session-scoped preflight
cache; qualifying scripts, stylesheets, images and fonts use CORS checks.
Cross-origin fetches can reach the target, subject to the existing capability,
scheme, mixed-content and private-network checks, and response access then
depends on the CORS rules. See `docs/cors-design.md` and the fetch candidate
checklists for current scope and named gaps; the older claims below that
fetch is GET-only, that cross-origin redirect hops are always denied, and
that preflight is unimplemented describe earlier slices.

Status: **applied 2026-12-01, on the owner's decision.** Page network
access is now the product default; `NCT_ALLOW_PAGE_NETWORK=0` is the
explicit opt-out. The regression described below passes on both arms,
and the stable publish has been refreshed and verified in the
shortcut's configuration (no grant variable set). The protections and
gaps sections below describe that earlier state: the grant is a capability switch,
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
grant: it starts only under `NCT_BROWSER_DEBUG_SERVER=1`, with a
per-launch random token (docs/PRIVILEGE-BOUNDARY.md).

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

## Script fetch: the same-origin subset (applied 2026-12-01)

*This section records the subset as first applied. It was replaced
the same day by the CORS slice — see "Update (2026-12-01): CORS
for script fetch" at the end of this document. The origin-check
and cookie-audit findings below describe the subset's behaviour,
not the current one.*

Script-facing `fetch()` is now restricted to the page's own origin.
`PageOrigin` establishes an explicit origin — scheme, normalized
host, effective port — from the page's final URL, and the fetch
bridge composes it with the existing capability and mixed-content
checks inside the checked transport, so the origin test runs on the
initial request and on every redirect target BEFORE that hop's
request is sent. A page whose origin cannot be established (no URL,
or a non-HTTP(S) one) fails closed: its fetches reject without any
request. Denials reject the promise through the page's task queue;
a disposed or superseded page never receives a late result (the
completion path checks disposal explicitly, in addition to the
engine refusing tasks after teardown).

Compatibility tradeoff, stated plainly: **legitimate cross-origin
fetch() calls now fail** — including to origins that would happily
serve them under CORS — until CORS is implemented
(docs/cors-design.md). This is a deliberate conservative subset,
not Fetch conformance: the binding is GET-only with no request
headers, mode, or credentials surface, and the subset matches what
the binding can actually enforce.

The rule is specific to script-readable fetch responses.
Cross-origin scripts, stylesheets and images (opaque responses a
page cannot read), form submissions, and top-level navigation are
NOT same-origin-restricted; they remain governed by the capability
grant and the per-hop scheme/mixed-content checks alone.

### Cookie behaviour on fetch (audited 2026-12-01)

One in-memory CookieContainer backs both transports for the whole
session. Because the origin check runs before a hop is sent, a
cross-origin redirect target is rejected before the request exists
— the container never attaches that origin's cookies to it and it
receives nothing (Browser.Checks section 31 proves this against a
recording server: the target sees zero requests). Within a
same-origin redirect chain, cookies behave as the container's
RFC 6265 domain/path/secure matching dictates: Set-Cookie from each
hop is stored, and matching cookies ride the next hop (also proven
in section 31).

What remains incomplete about cookies, unchanged by this slice:

- No SameSite enforcement: the container does not implement
  SameSite=Lax/Strict sending rules, so cookies attached to
  subresource and form requests do not follow modern browser
  cross-site defaults.
- One jar for the whole session: no per-site partitioning, no
  expiry or eviction policy beyond the container's defaults, and
  nothing persists across launches (deliberate — a controlled
  session starts cookieless).
- document.cookie hides HttpOnly cookies; the wire path honours
  them. Secure cookies are only sent to HTTPS by the container's
  own matching.

## Remaining gaps (unchanged by this slice)

*The sending gap described in this section was closed for the
checked transport by the private-network gate — see "Update
(2026-12-01): the private-network gate" at the end of this
document. Top-level navigation remains exempt, as recorded there.*

The fetch subset protects response READING across origins. It does
not stop a page from SENDING requests elsewhere: cross-origin
subresources, form posts and navigations still reach whatever they
address, including local and private network services
(docs/private-network-access-plan.md). There is still no process
isolation — page script runs in-process — so this browser is not
safe for arbitrary untrusted content, and nothing in this document
should be read as claiming otherwise.

## Update (2026-12-02): Web Storage (localStorage) — design

Storage is not network access, but it is page-visible persistent
state, so its policy is recorded here in the same terms.

- **Isolation.** The store is keyed by origin, serialized the way
  `location.origin` serializes it (`scheme://authority` for http
  and https). A page sees exactly its own origin's area: no
  cross-origin reads or writes, no subdomain widening, and the
  http and https areas of one host are different areas. The origin
  is resolved from the document's current URL at each access, the
  way `document.cookie` resolves it.
- **Opaque origins.** A document with no http(s) origin
  (about:blank, data:, file:, a byte-loaded page) has no storage
  area. The `localStorage` object exists, but every operation on
  it throws a `SecurityError`-named error. (The HTML standard
  throws at property access instead; the operation-level throw is
  a deliberate deviation, chosen so feature-detection code that
  touches the object and calls inside try/catch behaves the same.)
- **Quota and error surface.** Each origin may hold at most
  5 MiB of text, counted in UTF-16 code units over keys and values
  together. A `setItem` that would exceed the quota stores nothing
  and throws a `QuotaExceededError`-named error. Keys and values
  are strings; both are coerced with the usual JS ToString.
- **Persistence.** The store is written through to
  `%LOCALAPPDATA%\NctBrowser\storage.json` on every mutation
  (atomic replace; a failed write leaves the in-memory store
  working and is logged). A corrupt or unreadable file starts the
  store empty and is logged. Hosts that construct the fetcher
  without a storage path (tests, the CLI) get an in-memory store.
  There is no per-origin clearing UI and no expiry; deleting the
  file clears everything. `sessionStorage` is not implemented.
- **Capability policy.** Storage is not gated by the page network
  capability: it moves no data off the machine, and gating it
  would break the ordinary pages the capability exists to let
  work. It is likewise independent of the cookie jar (which stays
  in-memory; see its own note) — the two share only the fetcher
  that carries them to the bindings.
- **Not implemented.** `storage` events (a write does not notify
  other documents of the origin), named-property enumeration
  order guarantees beyond insertion order, and any partitioning
  (no third-party contexts exist here to partition against).

## Update (2026-12-08): Web Storage -- the interface surface (section 272)

The 2026-12-02 design above stands on isolation, quota and
persistence, but two of its statements were stale and are
superseded here. `sessionStorage` IS implemented: a per-view
(per tab) in-memory store on the same machinery, surviving
same-view navigation and dying with the view. `storage` events
ARE implemented: a mutation raises a storage event in the other
documents sharing the store and origin, never in the mutating
document (Checks section 76). Section 272 adds the interface
surface the census measured against Chrome 158: `window.Storage`
and `window.StorageEvent` constructors (Storage is an illegal
constructor; instances are adopted onto `Storage.prototype` and
read `[object Storage]`), brand-checked operations (an extracted
method throws Illegal invocation), WebIDL arity and conversion
semantics (a Symbol key throws TypeError; `key()` converts as an
unsigned long), `window.onstorage` as a live handler property,
and storage errors as real DOMExceptions (QuotaExceededError
code 22, SecurityError code 18). Two measured residuals are
registered (LED-130: the named-property descriptor shape
JavaScriptCore synthesizes for class-callback objects, and
assignment to a method name; LED-131: dispatched storage events
report the document as target -- the codebase's uniform
window-event convention -- against Chrome's window). Event
dispatch remains synchronous, and the opaque-origin throw
remains at operation level, as recorded in 2026-12-02.

## Update (2026-12-01): the private-network gate

The gap above is now closed for the checked transport. A public
page's subresource loads, form submissions and script fetches to
loopback, RFC 1918, link-local (including 169.254.169.254) or
this-network targets are denied before sending, per redirect hop,
with the vetted address set pinned into the connection so DNS
rebinding has no window (Checks section 33). Private/loopback
pages keep access to their own networks. The development override
is NCT_ALLOW_PRIVATE_NETWORK=1, logged at shell startup when
active. Still open, unchanged: top-level navigation is exempt
(user-typed by design; script-initiated navigation shares that
transport — the recorded follow-up), and there is no process
isolation.

## Update (2026-12-01): CORS for script fetch

The same-origin-only fetch subset is replaced by the CORS slice
of docs/cors-design.md (Checks section 34). Script fetch() may
now read a cross-origin response when the response grants it
(Access-Control-Allow-Origin echoing the page origin, or "*"),
with response headers filtered to the CORS-exposed set.
Cross-origin requests are SENT — CORS protects reading, not
sending — but they go without credentials (no cookies sent, none
stored) and carry the Origin header; the private-network gate
above is what protects local services from being addressed at
all. Unsupported fetch options reject rather than being ignored.
Not claimed: preflight (the binding can only issue simple
requests), credentials modes beyond the conservative default, or
Fetch conformance generally.

## Update (2026-12-02): script-initiated navigation is gated; SameSite enforced; proxy audit

Three P1 closures. (1) SCRIPT-INITIATED NAVIGATION: the location
bridge no longer rides the exempt navigation transport. It runs
the one navigation pipeline over the checked transport, with a
navigation policy check (capability + scheme; deliberately no
mixed-content rule — an https page may navigate to an http
target even though it may not load one) composed with the
private-network gate keyed on the NAVIGATING page. A public
page's script cannot navigate the browser to a non-public
target: the hop is denied before any request is sent and the
page stays (Checks section 66). User-initiated navigation keeps
the plain transport and its exemption by design.

(2) COOKIES / SAMESITE: the checked handlers now run with
handler-managed cookies OFF. The fetch loops compose the Cookie
header and store Set-Cookie values manually through CookieJar,
per hop, with the initiator and request kind known (subresource
vs top-level; form submissions count as top-level). SameSite is
enforced on the schemeful site (scheme + registrable domain;
last-two-labels heuristic, no public-suffix list): Strict never
crosses sites; Lax — and the Lax default for cookies without a
SameSite attribute — crosses only on top-level GET/HEAD;
SameSite=None requires Secure and is rejected at storage
without it (Checks section 67). Residuals: the navigation
client still stores cookies through its handler (not
storage-screened, SameSite attribute unrecorded → such cookies
read as Lax-default when later sent checked); no cookie
persistence; script fetch's cross-origin hops remain
credentials-omitted regardless of SameSite (the CORS
credentials slice is P3).

(3) PROXY / DNS AUDIT: neither handler configures a proxy
explicitly, so the platform default proxy applies when the
environment provides one. For gated traffic the gate classifies
by LOCAL resolution; when a proxy is configured the connection
goes to the proxy (which resolves the origin itself), the
pinned-address connect does not apply (the ConnectCallback's
host guard falls through), and the local classification can
differ from the proxy's resolution. The denial direction fails
closed (a locally-private classification is denied even behind
a proxy); the allowance direction cannot be verified locally
and is recorded here as the proxy residual. Without a proxy,
pinning closes DNS rebinding by construction (section 33).

# CORS: follow-on design

## Current implementation (2026-12-11, sections 297-299)

The design and implementation notes below describe successive historical
slices; their statements about unsupported options and redirect restrictions
are not the current behavior. The Fetch API construction spine now supports
Request/Response/Headers, and the CORS transport supports `cors`, `same-origin`
and `no-cors` modes, sticky response tainting, per-hop redirect and preflight
handling, and a session-scoped preflight cache. The final CORS response is
checked and filtered; an opaque response exposes neither status nor body.

For subresources, a present `crossorigin` attribute drives CORS checks on
classic scripts, stylesheets and images; module-script credentials follow the
entry's setting through its static graph, and fonts use CORS with same-origin
credentials. The candidate checklists `checklist-fetch-cors.md` and
`checklist-fetch-subresource.md` describe the exact boundaries and remaining
gaps. In particular, opaque page origins still fail closed, conflicting
Access-Control-Allow-Origin values are rejected, and CSSOM origin-clean, SRI,
dynamic-import credential inheritance and several absent destinations remain
open. This is not a claim of complete Fetch or HTML conformance.

## Historical design and earlier implementation notes

Status: **implemented as designed** (2026-12-01, Checks section
34) — response headers reach the policy (FetchedPage.Headers),
cross-origin hops are credentials-omitted on a cookieless client
variant and carry the serialized Origin header, the final
response is CORS-evaluated with exposed-header filtering, and
unsupported fetch options (non-GET method, author headers, body,
other modes/credentials, signal) reject instead of being silently
ignored. Two recorded deviations: same-origin requests carry no
Origin header in this slice (the design required it only for
cross-origin), and the §5 intermediate-hop rule is implemented as
"only the final response is evaluated" exactly as written — a
chain that leaves and returns evaluates the same-origin final
response, with the cross-origin hops still sent credential-free.
The design text below stands as written before implementation. This records how Cross-Origin
Resource Sharing would be added, grounded in what the current
binding and transport actually support — and what must change
before any of it can be claimed. Nothing here is Fetch or CORS
conformance; the current binding is a GET-only slice, and CORS for
that slice is correspondingly narrower than the platform's.

## What the binding supports today (the ground truth)

- `fetch(url)` or `fetch({url})`: GET only. No method, headers,
  body, mode, credentials, or signal options are read from an
  options object (AbortSignal exists in the engine but is not wired
  to fetch).
- The Response exposes status, ok, url, a headers object with
  `get(name)` (case-insensitive), `text()` and `json()`. The
  transport result carries status, final URL, content type and
  charset, and the body bytes — **not the response's header set**.
- The checked transport follows redirects manually, running a
  per-hop check before each request is sent; the shared
  CookieContainer attaches and stores cookies inside the handler,
  outside the fetcher's view.

Every CORS requirement below is checked against those facts.

## Design

### 1. Response headers must reach the policy (transport change)

CORS is decided from response headers (`Access-Control-Allow-Origin`
and friends), which the transport currently discards.
`FetchedPage` gains the response's header list (name/value pairs,
duplicates preserved), populated by the checked transport for the
final response — and, for the redirect rules below, each hop's
status and headers must be visible to the loop, which they already
are structurally (the loop sees each response before following).

### 2. Request modes

Introduce the mode concept internally, defaulting from the caller:

- Script fetch: mode `cors` for cross-origin targets (same-origin
  targets need no CORS evaluation, as today). `no-cors` and
  `same-origin` modes are NOT exposed until the binding grows an
  options object; internally, subresource loads remain opaque and
  outside this design.
- A cross-origin request carries `Origin: <page origin>` — which
  requires the transport to set a request header, something the
  fetch path does not do today (only Content-Type for bodies). The
  checked transport's request construction must accept a small,
  explicit header set supplied by the bridge.

### 3. The CORS check (final response)

For a cross-origin fetch in `cors` mode, after the final response:

- `Access-Control-Allow-Origin` must be present and either `*`
  (only valid without credentials — see §4) or exactly the page
  origin (serialized: scheme://host[:port], no trailing slash, the
  PageOrigin components). Otherwise the response is blocked: the
  promise rejects and the body is never exposed to script. The
  request WAS sent (that is how CORS works — it protects reading,
  not sending); this must be documented wherever the subset is
  described, because it differs from today's pre-send denial.
- Response headers exposed to script are filtered to the
  CORS-safelisted response headers plus names listed in
  `Access-Control-Expose-Headers`. Today `headers.get` reads the
  stored content type only; exposing a real header map makes this
  filter mandatory, not optional.

### 4. Credentials

The binding has no credentials option, and the shared container
currently sends cookies on fetch requests whenever they match —
which under CORS terminology is "include" behaviour by accident.
Before cross-origin fetch ships, this must become a decision:

- Default cross-origin mode: **do not send cookies** (fetch's
  default `same-origin` credentials behaviour extended
  conservatively: cross-origin requests go without credentials
  until an explicit credentials surface exists). Implementing this
  requires the checked transport to be able to suppress the
  container per request — the handler owns cookies today, so this
  is a transport change (a credentials-off client variant, or a
  handler that consults a per-request flag), not a bridge tweak.
- With credentials ever enabled for a request:
  `Access-Control-Allow-Origin: *` is invalid (must echo the
  origin) and `Access-Control-Allow-Credentials: true` is
  required. Fail closed when either is absent.

### 5. Redirects

- Each redirect hop re-runs the capability, mixed-content and
  origin logic; a redirect that CHANGES origin mid-chain switches
  the remaining chain to CORS evaluation against the new target,
  and the final response's CORS check compares against the page
  origin as usual.
- A redirect FROM a cross-origin URL back to the page origin is
  same-origin at the end, but the intermediate cross-origin
  response was still received: its headers (including its own
  `Access-Control-*`, if any) do not grant anything; only the
  final response is evaluated. The location header of a blocked
  response is never followed after a CORS failure — a CORS failure
  is terminal, not a hop.
- The per-hop pre-send checks stay: capability and mixed-content
  still deny before sending. CORS adds response-side evaluation; it
  does not remove the existing pre-send policy.

### 6. Preflight

The current binding can only issue "simple" requests (GET, no
custom headers), so **no preflight is needed for what the binding
can express today**, and the design deliberately ships without one.
The moment the binding grows any of — non-GET methods, author
headers beyond the safelist, a Content-Type outside the three
safelisted values — preflight becomes mandatory, and that work is:
an OPTIONS request carrying `Origin` and
`Access-Control-Request-Method`/`-Headers`, evaluation of
`Access-Control-Allow-Methods`/`-Headers` (and credentials rules),
a small per-origin preflight cache, and failure = the actual
request is never sent. Until then, the binding must REJECT
non-simple fetch options rather than silently issuing them
unpreflighted — when an options object appears, unsupported members
fail closed instead of being ignored as they are today.

### 7. Cases that must fail closed

- Page origin cannot be established → no cross-origin fetch (as
  today).
- Response lacks a readable header set (transport error, opaque
  internal response) → blocked.
- `Access-Control-Allow-Origin` present multiple times with
  conflicting values, or a value that is not a valid serialized
  origin or `*` → blocked (no "first wins").
- Redirect chain exceeds the hop limit, or a hop fails the
  capability/mixed-content checks → the whole fetch rejects (as
  today).
- Any credentials-mode request whose response lacks
  `Access-Control-Allow-Credentials: true` → blocked.

## Testing shape (when implemented)

Extend the section-31 two-server fixture: cross-origin success with
a correct ACAO, denial with a missing/mismatched ACAO (asserting
the request WAS sent but the body never reached script — the
inverse of today's pre-send assertion), wildcard-with-credentials
denial, exposed-header filtering, and a cross-origin redirect chain
whose final response carries the grant.

## Implementation update (2026-12-02, priority programme P3)

Sections 1–5 were implemented in the 2026-12-01 CORS slice
(Checks §34). Section 6 (preflight) and the rest of the binding
surface landed with P3 (Checks §71, over the real transport
against two loopback origins):

- The binding accepts any method, author headers (plain object or
  array of pairs; a Headers-like object is rejected), string
  bodies, credentials omit / same-origin / include, mode cors /
  same-origin, and an AbortSignal that settles the promise with
  its reason (the wire request is not cancelled; its late
  completion is discarded). Response.json() was added alongside.
- A cross-origin request that is not CORS-safelisted is preceded
  by a preflight (FetchPreflightAsync: one uncredentialed OPTIONS,
  no redirects) evaluated by CorsPolicy.EvaluatePreflight —
  allow-origin (+ allow-credentials under include), allow-methods,
  allow-headers; a failed preflight names its stage in the
  rejection and the actual request is never sent.
- Credentials are applied per hop by the transport
  (FetchForScriptRequestAsync): include sends and stores cookies
  on every hop (SameSite-filtered against the page initiator
  cross-origin); the final response is CORS-evaluated in the mode
  it was fetched under. Author headers are dropped when a redirect
  crosses a scheme/authority boundary.
- Deliberate subset boundaries, recorded rather than silent: the
  Range header is not given the Fetch Standard's simple-range
  carve-out (it preflights); only string bodies; no no-cors mode;
  preflight results are not cached; a preflight response must be
  2xx.

## Implementation update (Tier-2 fetch/XHR slice, Checks §94)

On top of P3, the binding surface adds the Headers, Request and
Response constructors (guards, cloning, single-use bodies, the
body helpers beyond text()), fetch(Request) with per-member init
overrides, the redirect follow / error / manual modes (the
transport still follows same-origin chains; error and manual are
decided from the final URL), and the XHR surface that rides the
same bridge (events, text/json/arraybuffer/blob responseTypes,
sync refusal, timeout/abort, responseURL, overrideMimeType,
upload events). Body kinds widen from string-only to
Blob/FormData/BufferSource/URLSearchParams; an explicit author
Content-Type wins over the body's implied type, and string bodies
default to text/plain;charset=UTF-8 on both fetch() and XHR
sends. Response.statusText is the final hop's reason phrase
(empty over HTTP/2). Still rejected, fail-closed: mode no-cors
(no opaque responses), non-empty integrity (nothing verifies
it), multipart formData() (no decoder), streaming bodies and
ReadableStream members. Still accepted-but-unimplemented
(recorded, ignored): cache values, referrer/referrerPolicy
(nothing is sent), keepalive/duplex, preflight/redirect caching.
- Two section-34 assertions that pinned the old fail-closed
  rejection of POST and author-header fetches were updated to the
  new supported behavior in the same change.
# Historical redirect restriction (superseded by section 298)

At that stage, script fetches rejected redirects that changed origin and all
redirects after a CORS preflight, before sending the redirected request.
Section 298 removed those restrictions and added per-hop preflight handling;
same-origin mode still rejects cross-origin redirects.


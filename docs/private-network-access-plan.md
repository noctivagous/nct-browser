# Local and private network access: restriction plan

Status: **implemented for the checked transport** (2026-12-01,
Checks section 33) — classifier, rule and ConnectCallback pinning
as designed below, with these deviations from the plan text:
enforcement landed directly rather than report-only-first (the
controlled fixture suite is the false-positive audit: every
fixture page is loopback→loopback, which the rule allows); the
gate covers the checked transport only, so top-level navigation —
including SCRIPT-initiated navigation, which shares the
navigation transport — is exempt, a wider exemption than the
plan's user-typed-only carve-out and the first follow-up; and when
an HTTP(S) proxy is configured, ConnectCallback receives the
proxy endpoint, so pinning is skipped for that connection and the
pre-send resolution check stands alone (the origin is then
reached through the proxy, which does its own resolution — a
recorded residual, not a silent one). The plan text below is the
design as written before implementation. The same-origin fetch subset
protects cross-origin response READING for fetch only; it does not
stop a page from SENDING requests to local services through
cross-origin scripts, stylesheets, images, form submissions or
navigations, and a page served FROM a local address is same-origin
with its neighbours' ports only by port separation — a local page
can still address other local services cross-origin in the
send-only sense. This plan records how a restriction would be
built, in the spirit of the web's Private Network Access work but
scoped to this browser's actual transports.

## Where the restriction must live

Every page-initiated request funnels through two transports: the
checked transport (subresources, fetch, form GETs/POSTs that use
it) and the navigation transport (top-level loads and form
navigation). A restriction applied to only one leaves the other as
the bypass, so the address policy is a per-request check inside
BOTH paths — for the checked transport it composes with the
existing per-hop check (capability, mixed content, origin), which
already runs before each hop is sent, redirects included. That
per-hop placement is what makes redirect-based escapes fail: a
public URL redirecting to 127.0.0.1 is checked at the hop, before
the request is sent.

## Address classification

Classify the ADDRESSES A NAME RESOLVES TO, not the name and not
the URL text:

- Loopback: 127.0.0.0/8, ::1.
- Private: 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, fc00::/7.
- Link-local: 169.254.0.0/16 (includes cloud metadata addresses),
  fe80::/10.
- This-network / unspecified: 0.0.0.0/8, ::.
- Everything else: public.

A target is "local/private" if ANY resolved address falls in the
first four classes (fail closed on mixed answers: a name that
resolves to both a public and a private address is treated as
private). Literal-IP URLs skip resolution and classify directly —
including the non-decimal encodings (0x7f.1, 2130706433, 0177.0.0.1),
which the URL parser must normalize before classification; .NET's
Uri/IPAddress parsing handles some of these and the plan requires
verifying each encoding against the classifier rather than assuming.

## DNS resolution and rebinding

Checking the name's addresses at policy time and letting the HTTP
stack resolve again at connect time leaves a rebinding window
(TTL-0 second answers). Closing it properly means the transport
connects to the addresses that were checked:

- Use SocketsHttpHandler's ConnectCallback: resolve once
  (Dns.GetHostAddressesAsync), classify the answer set, then
  connect the socket to a checked address ourselves. The handler
  then never re-resolves, so the checked set IS the connected set.
- The Host header / TLS SNI still use the original name (the
  callback receives the context's host and port for this).
- Happy Eyeballs across a mixed set: attempt only addresses in the
  permitted class; if classification denied the set, no connection
  is attempted at all.
- This changes the checked transport's handler construction (today
  a plain SocketsHttpHandler) and needs the same treatment, or an
  explicit exemption decision, for the navigation transport.

Residual: a local DNS server can still hand a public page a private
address — that is exactly what the classification denies; and a
private page resolving names is governed by the page-side rule
below, not by resolution results alone.

## The policy rule (proposed)

Keyed on (page address class → target address class), in the
Private Network Access shape:

- Public page → local/private target: DENY for all page-initiated
  request types (subresource, fetch, form, navigation initiated by
  script). This is the case that protects the user's LAN from
  arbitrary web content.
- Private/loopback page → same-or-more-private target: ALLOW (a
  home-lab page talking to its own network is the legitimate use),
  subject to the existing capability and origin rules.
- Private page → public target: ALLOW (unchanged from today).
- Top-level navigation typed by the user (address bar, not
  script-initiated): ALLOW — the restriction governs what PAGES
  request, not where the user goes. Distinguishing user-initiated
  from script-initiated navigation exists in the shell today
  (address-bar loads vs the location bridge) and the plan relies on
  that distinction.

## The loopback test-rig override

The compare rig and the deterministic checks depend on loopback:
fixtures are served from 127.0.0.1 and pages under test fetch and
load from it. Under the rule above, a loopback page → loopback
target is already allowed, which covers most fixtures. The
remaining rig need is the DSF-1 Chrome comparison and gated probes
driving pages whose origin is a test host — those resolve to
loopback too, so they are loopback→loopback as well. The override
is therefore expected to be narrow and rarely used:

- An environment variable in the NCT_* family (working name
  NCT_ALLOW_PRIVATE_NETWORK=1), read once by the shell exactly like
  the network opt-out, defaulting to DENY-side behaviour (absent =
  restriction in force).
- When set, it disables the address policy for the session and the
  debug log records that it did — visible in every rig transcript,
  never silent.
- It is a development override, not a per-site permission: no UI,
  no persistence, no page-visible effect. Shipping builds used by
  anyone else simply never set it.

## What this plan does not do

- It does not add process isolation; a page that can reach a local
  service through ANY non-request channel is out of scope.
- It does not change the same-origin fetch subset or CORS design;
  the three policies compose (capability ∧ scheme/mixed-content ∧
  origin for fetch ∧ address class) and each is checked per hop.
- Rollout order matters: the classifier + ConnectCallback work
  lands first in report-only mode (log what WOULD be denied) so
  the fixture suite and the flight pages can be audited for
  false positives before enforcement is switched on.

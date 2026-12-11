# Checklist — Surface 3: the CORS protocol (Fetch Standard)

Scope: the WHATWG Fetch Standard's CORS protocol — the fetch/CORS-preflight
fetch algorithms and their caches, Access-Control-* parsing, credentials-mode
interaction, origin serialisation as Fetch defines it, and response tainting
(basic / cors / opaque) at the fetch() entry point.

Spec text verified against the live Fetch Standard on 2026-12-09: the served
page (fetch.spec.whatwg.org, HTTP 200, 1,890,793 bytes — byte-identical to the
surfaces 1–2 copy) and its Bikeshed source (fetch.bs, 444,182 bytes, same day;
HEAD 17f00b7 "Put parameter names before their types"). Every row names its
section; a row marked **[unverified]** names what could not be checked. There
are none: all sections below were read in full (SS 3.2, 3.3, 4.1, 4.4–4.10,
2.2.1, 2.2.2, 2.2.5, 2.2.6, 5.4, 5.6 of the live text).

Conventions: **OK** = already implements the cited text (existing code cited);
**GAP** = required change, implemented in this surface unless the row says
otherwise; **MAP** = recorded for surface 4 or out of scope, no code;
**FLAG** = kept deliberately against the letter of the text, with the
programme evidence cited (fail-closed direction only).

Code citations: `CorsPolicy.cs` = `src/Nct.Browser.Rendering/CorsPolicy.cs`
(the SS34 policy); `PageFetcher.cs` = `src/Nct.Browser.Core/PageFetcher.cs`
(the checked redirect loops); `FetchHeaderRules.cs` =
`src/Nct.Browser.Core/JavaScript/FetchHeaderRules.cs` (surface 1's tables);
`DomBindings.cs` = the Tier-2 bridge; `BrowserPageView.cs` = the host fetch()
path; `Checks` = `src/Nct.Browser.Checks/Program.cs`.

Inherited remainders from surfaces 1–2 (none reopened except where a row says
so): S1-R1 (non-array iterable init), S1-R2 (ByteString range open
binding-wide; closed for the method member only, S2-R2), S1-R3
(request-no-cors reachable from script now — CLOSED by rows J1–J4),
S1-R4 (Range form check — conservative, kept, row C4), S1-R5 (XHR
setRequestHeader validation — untouched, adjacent), S1-R6
(getAllResponseHeaders serialisation — kept), S2-R1/R3/R4/R5/R6 (kept).

## A. Origin serialisation (Fetch SS3.2 + "Serializing a request origin" SS2.2.5)

- A1. Tuple-origin serialisation (scheme://host, :port only when non-default,
  no trailing slash, IDN as punycode, IPv4 canonicalised) — **OK**
  (`PageOrigin.Serialize`; SS35 pins the canonicalisation).
- A2. Request-origin byte-serialisation for the CORS layers (ACAO comparison,
  Origin value, cache key) — **OK** (the serialised page origin string is
  threaded through; SS34 pins echo/wildcard matching on it).
- A3. Opaque origins serialise as `null` (SS3.2 origin-or-null; SS4.10 "Null
  is not `null`") — **FLAG**: a page with no establishable origin gets no
  script fetch at all (`BrowserPageView.Fetch` fails closed before sending;
  cors-design.md SS7 row 1). The programme record prescribes fail-closed;
  sending `Origin: null` from an opaque page is left standing.

## B. Origin emission matrix ("To append a request Origin header", SS3.2,
## called per hop from HTTP-network-or-cache fetch, SS4.6)

- B1. Response tainting `cors` → Origin always (the serialised origin, no
  referrer-policy degradation) — **GAP** (fixed: the transport keyed Origin
  on per-hop cross-origin-ness; it now keys on the sticky tainting, so a
  cross-origin-then-back chain keeps sending Origin on the final same-origin
  hop, and a mode-cors same-origin GET under tainting `cors` sends it).
- B2. GET/HEAD with tainting `basic` → no Origin — **OK** (kept; the SS34
  "same-origin requests carry no Origin" pin stays for GET).
- B3. Non-GET/HEAD with tainting `basic` or `opaque` → Origin, degraded
  per referrer policy when the mode is not `cors` (`no-referrer` →
  `null`; the three downgrade policies → `null` on https→http;
  `same-origin` → `null` when cross-origin; anything else, incl. the
  empty default resolved to `strict-origin-when-cross-origin`, sends
  the full origin); mode `cors` sends the full origin undegraded —
  **GAP** (fixed: same-origin POST now sends `Origin` under every mode
  per this rule; previously it rode the cross-or-non-GET/HEAD shortcut
  with no degradation. An opaque POST sends the degraded value too —
  caught during pinning, corrected before the gate).
- B4. GET/HEAD with tainting `basic` or `opaque` → no Origin — **OK**
  by construction.

## C. CORS-safelisted determination (SS2.2.1, SS2.2.2)

- C1. CORS-safelisted method = GET/HEAD/POST (SS2.2.1) — **GAP** (new
  predicate; surface 1 row C12 explicitly mapped it here. Drives the
  no-cors constructor bar J1 and the preflight method rule E4).
- C2. Per-header safelist conditions reuse surface 1's tables verbatim
  (value length, unsafe bytes, language alphabet, MIME essence) —
  **GAP** (the `CorsPolicy` reimplementation is deleted; the one evaluator
  is `FetchHeaderRules.IsCorsSafelistedRequestHeader`).
- C3. "CORS-unsafe request-header names" = non-safelisted names, plus the
  1024-byte safelist-value-size budget that retires the whole potentially
  unsafe set, returned as a sorted-lowercase set (SS2.2.2) — **GAP** (new
  in `FetchHeaderRules`; the old unsorted unbudgeted list is replaced.
  The 1024 budget is new observable behaviour, pinned).
- C4. The single-first-byte-pos Range carve-out (SS2.2.2) applies to the
  preflight trigger — **GAP** (the predicate existed for the guard since
  surface 1; the preflight path now reuses it, so `bytes=0-100` no longer
  preflights. Corrects the cors-design.md carve-out deviation. The form
  check stays conservative per S1-R4).
- C5. CORS non-wildcard request-header name = `authorization` (SS2.2.2) —
  **GAP** (drives the redirect strip H4 and the preflight `*` exception
  E5; previously the bridge had no such concept).

## D. Preflight trigger and the use/unsafe flags (SS4.4, SS2.2.5, SS5.4)

- D1. Construction always sets the unsafe-request flag (SS5.4 unified copy,
  both input kinds) — **OK by equivalence** (the bridge builds one shared
  state for string and Request inputs, so no fetch()-shaped request can
  arrive with the flag unset; the trigger below therefore needs no
  flag plumbing of its own. Recorded, not code).
- D2. The use-CORS-preflight flag is set only for stream bodies (SS5.4) —
  **OK by vacuity** (no ReadableStream exists in either tree — surface-2
  census, unchanged; the flag has no setter. Recorded).
- D3. Preflight gate per hop: method-cache-entry miss AND (method not
  safelisted OR use-preflight set), OR any unsafe header name without a
  header-name cache match (SS4.4) — **GAP** (the old gate ignored the
  cache entirely; the hop now consults the SS4.9 cache first. The
  use-preflight arm is vacuous per D2).
- D4. Same-origin first contact with tainting `basic` never preflights —
  **OK** (main-fetch branch 1: the shared-state same-origin check short-
  circuits before the unsafe test, so same-origin PUT sends directly.
  Pinned, since the old code reached the same outcome by a different
  route).

## E. Preflight construction, cache, validation (SS4.8, SS4.9, SS4.10)

- E1. OPTIONS, uncredentialed, no redirects; carries `Accept: */*`,
  `Access-Control-Request-Method`, and `Access-Control-Request-Headers`
  only when the unsafe set is non-empty, joined with `,` (not `, ` —
  the spec's deliberate non-combine) — **GAP** (Accept added; the join
  fixed from `", "`; the redirect-following transport is unchanged —
  a 3xx preflight response is not ok-status and fails per E6).
- E2. The preflight cache (SS4.9): per (network partition key, serialised
  origin, full current URL, credentials-mode-is-include) with method and
  header-name entries, max-age expiry, `*` method/header matching (header
  `*` never covering `authorization`), credentials rule (an `include`
  entry matches all; a non-`include` entry never matches `include`) —
  **GAP** (new `CorsPreflightCache` in Core; partition key is one slot —
  no partitions exist in this codebase, recorded in L-row).
- E3. Storing: successful preflights store method + header entries with
  max-age = parsed `Access-Control-Max-Age`, 5 on absent/unparseable,
  clamped to the imposed limit of 86400 (implementation-defined choice,
  named here) — **GAP**.
- E4. Preflight method rule: fail only when the method is unlisted AND
  not CORS-safelisted AND (credentials `include` OR no `*`) (SS4.8) —
  **GAP** (fixed: a safelisted method absent from `Access-Control-Allow-
  Methods` no longer fails a header-triggered preflight).
- E5. Preflight header rule: each unsafe name must match (or `*` without
  credentials), AND `authorization` must match explicitly even under `*`
  (SS4.8) — **OK** (the existing evaluator already had both arms; kept,
  re-pinned against the live text).
- E6. The CORS check on the preflight response uses the REQUEST's
  credentials mode, and the response status must be ok (200–299),
  else network error (SS4.8) — **OK** (kept; the evaluator already takes
  the caller's credentials flag and the caller already enforces 2xx).
- E7. Failure clears the (origin, URL) cache entries (SS4.1/SS4.8) —
  **GAP** (evict-on-failed-preflight added; pinned at C# level).

## F. The CORS check and final filtering (SS4.10, SS2.2.6, SS4.1)

- F1. Check steps: missing ACAO → fail; `*` ok iff credentials not
  `include`; otherwise the value must byte-match the serialised origin;
  under credentials, `Access-Control-Allow-Credentials: true` required —
  **OK** (kept verbatim).
- F2. ACAO extraction is the FIRST header's value, not a split-and-
  merge (SS2.2.2 "get"; SS4.10 "getting") — **FLAG** (the code splits on
  commas and requires exactly one distinct value, so conflicting
  duplicates and `a, b` singles fail where the text's first-wins would
  pass. cors-design.md SS7 prescribes "blocked (no first-wins)"; the
  stricter fail-closed shape stands, pinned as before).
- F3. Extract-failure (invalid bytes in Allow-*/Expose-*/Max-Age lists) —
  **OK by fail-closed equivalence** (no decode-failure model; an
  unparseable list degrades to empty/miss and the fetch fails. Recorded).
- F4. Final filtering: tainting `basic` → basic filtered (forbidden
  response-header names excluded); tainting `cors` → CORS filtered
  (safelisted + CORS-exposed list, `*` exposing all only without
  credentials); tainting `opaque` → opaque filtered (status 0, empty
  headers/body/URL list, type `opaque`); `manual` redirect + cors-mode
  fetch → opaqueredirect — **OK** except opaque, which is new (J4).
- F5. The CORS-exposed list from `Access-Control-Expose-Headers`, with
  the without-credentials `*` meaning every response header name (SS4.1)
  — **OK** (kept; the set-cookie pre-filter stays as a conservative
  network-layer filter, recorded in the SS34 testing shape).
- F6. TAO, timing-allow, CORP/COEP gates — **MAP** (surface 4 / out of
  scope; PNA gate untouched).

## G. Credentials × mode × hop (SS4.6 includeCredentials, SS4.1 tainting)

- G1. Per-hop credentials: include iff credentials mode is `include`,
  or mode is `same-origin` while the sticky tainting is still `basic`
  (SS4.6) — **GAP** (the transport re-tested same-origin per hop, so a
  cross-origin-then-back chain re-credentialed the final same-origin
  hop; it now follows the sticky tainting: once cors, no same-origin-
  mode cookies for the rest of the chain).
- G2. Uncredentialed hops neither send nor store cookies; credentialed
  hops compose the jar (SameSite-filtered cross-origin) and store —
  **OK** (kept).
- G3. Tainting sticks: `basic` iff every hop so far was same-origin
  (branch 1); the first cross-origin hop (or first unsafe hop outside
  branch 1) sets `cors` permanently; `no-cors` outside branch 1 sets
  `opaque` (SS4.1) — **GAP** (the transport tracks tainting through the
  loop; the host mirrors it from its per-hop check closure for the
  final evaluation).

## H. Redirect hop rules (SS4.5, SS4.4 placement, SS4.1 recursion)

- H1. Cross-origin redirects are followed (the de635ea denial is
  removed); only the final response is CORS-evaluated (SS4.1/SS4.4) —
  **GAP** (corrects the deviation; the SS34 de635ea pin is updated to
  the new shape. The per-hop pre-send capability/mixed-content checks
  and the private-network gate stay).
- H2. `same-origin` mode + cross-origin hop → network error (SS4.1) —
  **OK** (the existing denial stays, now as the spec's rule rather than
  part of a blanket ban).
- H3. A redirect to a credentials-bearing URL fails when tainting is
  `cors`, or when mode is `cors` and the location origin differs from
  the request origin (SS4.5) — **GAP** (new; surface-2 input-URL rule
  B2 did not cover redirect targets).
- H4. 301/302 POST and 303 non-GET/HEAD rewrite to GET with the body
  dropped and request-body-header names deleted; a hop that changes
  origin deletes `authorization` (SS4.5) — **GAP** (the rewrite existed;
  the strips are new and NARROW the old drop-everything rule to the
  spec's two strips. Non-author headers now cross origins on redirect).
- H5. Redirects re-enter main fetch: an unsafe redirected hop
  re-preflights (cache usually hits), and the final response is
  CORS-checked even when the chain returns same-origin — tainting
  sticks (SS4.1/SS4.4) — **GAP** (the post-preflight denial is removed;
  a B→A chain without a final grant fails at the check, with both hops
  sent — pinned).
- H6. `Authorization` comparison and origin comparisons use the
  canonical origin (SS4.5 "same origin") — **OK with a recorded
  approximation** (the transport compares scheme+authority raw, as
  before; the IDN/IPv4 canonicalisation lives with the caller's
  `PageOrigin`. Behaviour differs only for exotic host spellings;
  recorded, not rebuilt).

## I. Tainting and exposure at the fetch() boundary (SS2.2.6, SS5.6)

- I1. Same-origin chain (tainting `basic`, every mode incl. no-cors) →
  `basic` response, full headers minus set-cookie — **GAP** (no-cors
  same-origin previously rejected outright; it now resolves `basic`
  per main-fetch branch 1. Pinned — the spec's own quirk).
- I2. Cross-origin cors-mode chain → `cors` response with exactly the
  CORS-exposed headers — **OK** (kept).
- I3. Cross-origin no-cors chain → `opaque` response (status 0, empty
  headers/body, empty URL, type `opaque`) — **GAP** (new, J4).
- I4. no-cors + redirect `manual` or `error` → network error, not
  opaqueredirect (SS4.1 no-cors branch) — **GAP** (new).
- I5. `manual` + cors-mode cross-origin → `opaqueredirect`; `error` +
  any redirect → TypeError rejection — **OK** (kept).

## J. mode no-cors (SS5.4 constructor, SS4.1 branch, SS2.2.6 opaque)

- J1. `new Request` / fetch init with `mode: 'no-cors'` and a
  non-CORS-safelisted method → TypeError; the headers guard becomes
  `request-no-cors`; a non-empty init re-fills through it (SS5.4) —
  **GAP** (the wholesale fail-closed rejection is replaced; surface-1
  guard paths become reachable from script — S1-R3 CLOSED).
- J2. A copied no-cors Request keeps the guard (SS5.4 copy + guard
  steps) — **GAP** (CopyRequestState now carries the guard from the
  final mode).
- J3. no-cors never preflights (SS4.1 branch goes straight to
  scheme-fetch with tainting `opaque`) — **OK by construction**
  (valid no-cors states are always simple; the transport additionally
  skips the preflight arm for no-cors mode. Pinned).
- J4. The opaque-filtered fetch() response (I3) — **GAP** (new).

## K. Deviation-correction rows (cors-design.md SS34 + the SS5/SS94 notes)

- K1. "Same-origin requests carry no Origin header" — **CORRECTED in
  scope**: same-origin GET still sends none (B2, spec); same-origin
  POST now sends it under every mode (B3, spec); tainting-`cors`
  same-origin hops keep it (B1, spec). Pinned (SS284 + the kept SS34
  pin).
- K2. "Only the final response is CORS-evaluated (per-hop evaluation
  absent)" — **STANDS, as the spec text**: SS4.1/SS4.4 evaluate the
  final response only. The actual deviation was the de635ea hop
  denial (H1), which is corrected. Pinned both ways (B→A without
  grant fails after both hops are sent; B→A with final grant
  resolves `cors`).
- K3. "Cross-origin hops force credentials mode omitted" — **already
  corrected by P3 for the per-hop rule; completed here for the sticky
  rule** (G1: tainting-based instead of per-hop-origin-based).
- K4. "no-cors fails closed" — **CORRECTED** (J1–J4 replace the
  fail-closed rejection with the spec-shaped opaque behaviour; the
  Tier-2/SS94 record listed it as a boundary, and surface 2 row B14
  assigned the mode to this surface).
- K5. "The de635ea hop restriction" — **CORRECTED** (H1; the SS34 pin
  is updated in place and the stop-report names the edit).
- K6. "The Range simple-range carve-out in preflight" — **CORRECTED**
  (C4; single-range `Range` no longer preflights. The S1-R4 form-check
  conservatism is untouched).

## L. Named remainders and MAP rows (no code)

- L1. Service workers (SS4.4 service-workers mode arms) — MAP, surface
  4 or later. No service-worker code exists on this path.
- L2. Private-network access beyond the existing gate (MAP only);
  COEP/CORP enforcement (SS4.4/SS4.10 arms) — MAP, no code. The gate
  and its pins are untouched.
- L3. Fetch metadata headers, `Sec-Purpose`, `Referer` emission,
  keepalive 64KiB cap, HSTS/SVCB upgrade, early-hints 103 handling —
  MAP (transport detail or another standard; honest-identity posture
  unchanged — no new fingerprintable emission beyond the spec's
  `Origin`/`Accept: */*`-on-preflight, both pinned).
- L4. Imposed `Access-Control-Max-Age` limit = 86400s — implementation
  choice, named here and in the stop-report.
- L5. Per-hop origin comparison approximation (H6); extract-failure
  fail-closed equivalence (F3); the `no-cors` + credentials-bearing
  redirect-target edge follows the letter of H3 (allowed when neither
  arm fires) — all recorded, none silent.
- L6. Data:/file:/non-HTTP(S) fetch paths, blob-URL fetch, opaque-
  origin `null` (A3), XHR upload-listener use-preflight narrowing —
  unchanged/out of scope.
- L7. The CORS-preflight cache is session-scoped (one per PageFetcher)
  rather than user-agent-global — recorded approximation; entries are
  keyed per (origin, full URL, credentials flag), so cross-test
  pollution is pinned away by distinct loopback ports.

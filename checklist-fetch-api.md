# Checklist — Surface 2: the fetch() entry point + Request / Response (Fetch Standard)

Scope: the WHATWG Fetch Standard (fetch.spec.whatwg.org) — the Request and
Response classes, the fetch() method, body extraction/consumption for the
body types in scope, and the fetch-params plumbing they need. CORS protocol
application is surface 3, NOT this surface: mode/credentials values are
carried into the fetch-params layer but no preflight or CORS check is added
here. Subresource loading is surface 4. Service workers and the cache API
are out.

Spec text verified against the live fetch.spec.whatwg.org front page on
2026-12-09 (HTTP 200, 1,890,793 bytes — byte-identical to surface 1's copy;
section text below was read from a downloaded copy that day). Every row
names its section; a row marked **[unverified]** names what could not be
checked against live text. There are none: all sections below were read.
(§2.2.1 Methods, §5.2 BodyInit unions + extract, §5.3 Body mixin,
§5.4 Request class + constructor steps, §5.5 Response class + initialize a
response, §5.6 fetch() method steps, §4.5 HTTP-redirect fetch — the last
only for the redirect-mode spine the transport already honours.)

Conventions: **OK** = already implemented before this surface (existing
code cited); **GAP** = required change implemented in this surface unless
the row says otherwise; **MAP** = recorded for surfaces 3–4 or out of
scope, no code; **BOUNDARY** = named streams-infrastructure boundary (no
ReadableStream anywhere in the repo — verified by case-insensitive search
for `readable` over `src` and `external`: zero matches — so every row
whose spec step touches a body stream is blocked, listed, and fails closed
instead of being silently skipped).

Code citations: `DomBindings.cs` =
`src/Nct.Browser.Core/JavaScript/DomBindings.cs` (the Tier-2
Headers/Request/Response/fetch/XHR bridge, Checks §97); `Checks` =
`src/Nct.Browser.Checks/Program.cs`.

Inherited remainders from surface 1 (its R1–R6): R1 (non-array iterable
init), R2 (ByteString range not enforced — still open, binding-wide; this
surface's method-token row closes it for the method member only), R3
(request-no-cors unreachable, pinned at C#), R4 (Range form check), R5 (XHR
setRequestHeader validation), R6 (getAllResponseHeaders serialisation).
None is reopened here except where a row says so.

## A. Request IDL (§5.4 IDL block; Body mixin §5.3)

- A1. Attributes method/url/headers(SameObject)/mode/credentials/cache/
  redirect/referrer/integrity/keepalive/duplex/signal/body/bodyUsed,
  methods text/arrayBuffer/blob/json/formData/clone — **OK** (existing;
  §97 pins members and SameObject headers).
- A2. `destination`, `isReloadNavigation`, `isHistoryNavigation`,
  `referrerPolicy` getters — **GAP** (added: `""`, `false`, `false`, `""`
  defaults; referrerPolicy set from init; nothing else in the bridge
  produces navigations, so the flags stay false — MAP for surface 4 to
  drive them).
- A3. Body mixin `bytes()` → Promise\<Uint8Array\> — **GAP** (added via
  the existing MakeUint8Array; RangeError path cannot trigger on a
  complete in-memory copy — recorded, not pinned).
- A4. `body` getter: null when the body is null, otherwise the body's
  stream — **BOUNDARY** (bridge returns null unconditionally; correct for
  null bodies, a stream-blocked deviation for present bodies. Named, not
  silent.)
- A5. Body mixin `textStream()` — **BOUNDARY** (needs a ReadableStream
  + TextDecoderStream; neither exists in the repo. Not implemented.)
- A6. `duplex` getter returns `"half"` unconditionally (§5.4 "The duplex
  getter steps are to return `half`") — **GAP** (was the stored init
  value, defaulting to `""`; now the literal. Init still accepts only
  `"half"`.)

## B. Request construction (§5.4 "The new Request(input, init) constructor steps")

- B1. String input parsed against the base URL; failure → TypeError —
  **OK** (ResolveRequestUrl; §97 pins the bad-URL throw).
- B2. Input URL including credentials → TypeError (§5.4 "If parsedURL
  includes credentials, then throw a TypeError") — **GAP** (added:
  UserInfo check on Request/fetch input; Response.redirect parsing is
  untouched — the spec checks credentials only for Request).
- B3. Request input whose body is disturbed (used) → TypeError; locked
  is vacuous without streams — **OK** (Used check in ConstructRequest
  and StartFetch; §297 pins both).
- B4. Request-input copy covers url/method/header-list-copy/body-bytes/
  mode/credentials/redirect/cache/referrer/integrity/keepalive/duplex/
  signal (+referrerPolicy) — **GAP** (CallRequestClone dropped
  Integrity/Keepalive/Duplex; fixed to copy every field including the
  new ReferrerPolicy. ConstructRequest already copied them.)
- B5. Non-empty init resets origin/referrer/referrer-policy/URL-list for
  Request inputs (service-worker redirect sanitising) - **MAP**
  (origin/client/URL-list have no bridge observable; the referrer reset
  to `"client"` + policy reset to `""` IS implemented - see B12 -
  because the referrer getter is observable. The reset is unconditional
  on a non-empty init for Request inputs and runs before the init
  members, so an init referrer alone still clears a copied policy;
  section 297 pins the referrer-only and referrer-plus-policy cells).
- B6. `window` present and non-null → TypeError; absent/null OK —
  **OK** (existing).
- B7. Method must be a method (token production) and not forbidden
  (CONNECT/TRACE/TRACK, case-insensitive) → TypeError — **GAP**
  (forbidden was enforced; the token check is new, reusing the
  FetchHeaderRules token predicate: `""`, `"bad method"`, non-ASCII
  now throw).
- B8. Method normalization uppercases ONLY
  DELETE/GET/HEAD/OPTIONS/POST/PUT — **GAP, OWNED ROW** (the bridge
  also uppercased PATCH; surface 1 recorded this as a disagreement for
  this surface to resolve. Resolution: PATCH removed from
  NormalizeFetchMethod, on the record: §2.2.1 lists six methods and its
  note explains `patch` is left alone deliberately. `patch` now keeps
  its case and still sends. The harness fixture answers only listed
  methods at the transport, so patch has no wire pin here: its wire
  behaviour is transport-captured evidence from integration review
  (the request is sent; .NET canonicalises the casing to PATCH where
  Chrome sends patch verbatim - a recorded transport divergence, not
  pinned to Chrome's casing). The Request-object case-keeping above
  is the pinned arm.)
- B9. `mode: "navigate"` → TypeError — **OK** (ValidModes rejects it;
  message names the value, still a TypeError).
- B10. Unknown credentials/cache/redirect/referrerPolicy values →
  TypeError — **OK** (existing; §97 pins fail-closed members).
- B11. `cache: "only-if-cached"` with mode other than `"same-origin"`
  → TypeError — **GAP** (added in the shared init path, so it applies
  to Request construction AND fetch()).
- B12. Referrer processing: init referrer `""` → `"no-referrer"`;
  `"about:client"` or cross-origin → `"client"`; same-origin URL
  stored; parse failure → TypeError. Getter: `"no-referrer"` → `""`,
  `"client"` → `"about:client"`, else serialized — **GAP** (bridge
  stored the raw string, default `""`; now processed with the page URL
  as the sameness base, default `"client"`). The section 5.4
  non-empty-init reset (B5) runs unconditionally before the init
  members: init referrer alone clears a copied policy, and init
  referrer-plus-policy overrides both - both cells pinned in
  section 297.
- B13. integrity (non-empty fails closed), keepalive/duplex
  (accepted, recorded, ignored on the plain transport), signal (must be
  an AbortSignal), priority (accepted, ignored — no Request attribute
  in the IDL) — **OK** (existing; priority MAP, no observable).
- B14. `no-cors` mode: method must be CORS-safelisted; guard becomes
  `request-no-cors` — **MAP** (no-cors fails closed wholesale at the
  init gate, Tier-2 boundary; surface 3 owns the mode. The guard paths
  exist via surface 1, pinned at C# level.)
- B15. Headers: init present → list emptied then filled (Headers
  instance iterates, otherwise fill); init absent + Request input →
  the copied list is kept — **OK** (existing; §282 pins the fill).
- B16. GET/HEAD with a body (init or copied) → TypeError — **OK**
  (existing; §97 pins).
- B17. Extraction Content-Type appended iff headers lack Content-Type —
  **OK** (existing both paths).
- B18. Stream-body rules (duplex required, same-origin/cors mode,
  preflight flag, proxy/tee) — **BOUNDARY** (extraction never yields a
  null-source body without streams, so the conditions are vacuous;
  use-CORS-preflight flagging is surface 3).
- B19. Signal: Request input propagates its signal; init signal
  replaces — **OK** (existing).

## C. Body extraction (§5.2 "To extract a body with type")

- C1. BodyInit kinds: USVString, Blob (+File), FormData,
  URLSearchParams, BufferSource (typed arrays, ArrayBuffer,
  DataView-shaped) — **OK** (ExtractBody + BytesFromBufferSource;
  §97 pins the matrix over the wire). A ReadableStream value hits the
  "unsupported body type" TypeError — **BOUNDARY** fail-closed (spec
  would accept an undisturbed unlocked stream; we cannot hold one).
- C2. Content-Type defaults: string → `text/plain;charset=UTF-8`;
  URLSearchParams → `application/x-www-form-urlencoded;charset=UTF-8`;
  Blob → its type, or none when empty; BufferSource → none; FormData
  → `multipart/form-data; boundary=…` — **OK** (existing; §297 pins
  each default on the wire, including the empty-Blob none-case).
- C3. Explicit author Content-Type wins over the implied type —
  **OK** (existing; §97 pins).

## D. clone() (§5.4 "The clone() method steps", §5.5 ditto)

- D1. Disturbed (used) body → TypeError — **OK** (existing; §97 pins
  the consumed-clone throw).
- D2. Request clone copies every request field (B4) — **GAP** (see
  B4; §297 pins integrity/keepalive/duplex survival).
- D3. Response clone preserves the headers guard (error/opaqueredirect
  stay immutable) — **GAP** (clone rebuilt a `"response"`-guard list;
  now preserves. §297 pins mutating a cloned error response throws).

## E. Body consumption (§5.3 "To consume body")

- E1. Disturbed → promise rejected with TypeError; single-use —
  **OK** (DisturbBody; §97 pins).
- E2. Null body resolves with empty bytes (text `""`, arrayBuffer
  zero-length, blob empty, bytes empty, json SyntaxError, formData
  TypeError) — **GAP** (bodiless-Request consumption helpers returned
  `undefined` instead of a promise; now consume an empty body.
  Responses always carried a BodyState, so only Request was affected.)
- E3. json() parse failure → SyntaxError rejection — **OK** (§97 pins
  `badjson`).
- E4. blob() type comes from the live headers MIME type at call time
  (§5.3 "get the MIME type") — **GAP** (was the extraction-time
  Content-Type, so an explicit init/named Content-Type was lost on
  blob(); now read from the current header list, essence-lowercased.
  §97's `7|text/plain` case is unaffected.)
- E5. `multipart/form-data` formData() → TypeError (no multipart
  decoder) — **MAP** (pre-existing Tier-2 boundary, kept; urlencoded
  decodes, §97 pins).
- E6. `application/x-www-form-urlencoded` formData() parse — **OK**
  (§97 pins `/form`).

## F. Response construction and factories (§5.5)

- F1. `new Response(body, init)`: status default 200, RangeError
  outside 200–599, headers fill with the `response` guard, body init —
  **OK** (existing; §97 pins).
- F2. statusText must be empty or match the reason-phrase production
  (HTAB/SP/VCHAR/obs-text) → TypeError — **GAP** (was over-strict:
  rejected obs-text 0x80–0xFF and redundantly DEL; now rejects only
  CTLs except HTAB, DEL, and chars above U+00FF).
- F3. Null-body status is 101/103/204/205/304 with a non-null body →
  TypeError (init status is independently constrained to 200–599, so
  the constructor surfaces this as TypeError for 204/205/304 and as
  RangeError for 101/103) — **GAP** (103 was missing from the set;
  the spec text cites 101+103 explicitly).
- F4. `Response.error()` → network-error response, type `"error"`,
  status 0, immutable headers — **OK** (existing; §97/§282 pin).
- F5. `Response.redirect(url, status)`: status ∈
  301/302/303/307/308 else RangeError; URL parse failure → TypeError;
  Location set; guard **immutable** — **GAP** (guard was `"response"`,
  so redirect headers were script-mutable; §5.5 creates it immutable.
  Fixed; the §97 Location pin is unaffected.)
- F6. `Response.json(data, init)`: JSON-stringify (throw propagates
  synchronously), bytes body, `application/json` unless init headers
  carry Content-Type, init status/headers applied — **GAP** (static
  was absent entirely; added through the shared init path. Not to be
  confused with the body-helper `.json()`, which is §97-pinned.)
- F7. type/url/redirected/ok/status/statusText/headers getters —
  **OK** (redirected ≈ transport hop flag for URL-list size > 1; url
  is the transport final URL — fragment stripping lives in the
  transport's URL bookkeeping, MAP as transport detail).
- F8. fetch() network responses carry the **immutable** guard (§5.6
  "creating a Response object, given response, `immutable`") —
  **GAP** (was `"response"`, so fetch responses accepted
  script-side append/set of non-forbidden names; now immutable.
  CORS exposed-header filtering happens construction-upstream in the
  transport/CorsPolicy, so nothing post-construction mutates. §297
  pins the throw.)

## G. fetch() (§5.6 "The fetch(input, init) method steps")

- G1. fetch() invokes Request construction with (input, init);
  construction failure rejects the promise — **GAP** (StartFetch built
  the plan inline, duplicating ApplyRequestInit but NOT the
  input-side rules; both paths now share one
  BuildRequestState/ApplyRequestInit spine, so B2/B7/B11/B12 apply to
  fetch() identically. Rejections stay TypeError-named.)
- G2. Zero-arg fetch() → rejected promise (TypeError), not a
  non-promise return — **GAP** (returned `undefined`; now rejects.
  Nothing pinned the old shape. Explicit `undefined`/`null` inputs
  convert via JS ToString to `"undefined"`/`"null"` and resolve
  against the base URL — the WebIDL USVString conversion — kept.)
- G3. Pre-aborted signal → reject with the signal's reason; abort
  during flight settles with reason, wire completion discarded —
  **OK** (existing).
- G4. Network failure → TypeError rejection — **OK** (existing).
- G5. mode/credentials/redirect recorded in fetch params and passed to
  the transport — **OK** (PageFetchRequest already carries them; §297
  pins Request→fetch preservation plus the per-mode redirect chain
  over the wire).
- G6. CORS protocol evaluation of the response — **MAP** (surface 3;
  the values above are carried FOR it).

## H. Redirect modes (§4.5 spine, as the transport honours it)

- H1. `follow` resolves the chain; response marks redirected, url is
  final — **OK** (§97 pins the /redir2 chain).
- H2. `error` rejects with TypeError — **OK** (§97 pins).
- H3. `manual` answers the opaqueredirect filtered response (status 0,
  empty headers, immutable) — **OK** (§97 pins; guard already
  immutable).
- H4. Same-origin→cross-origin hop restriction (de635ea), method
  rewrite rules, hop limits — **MAP** (transport-internal; the
  de635ea restriction and the cors-design §5 account stand; surface 3
  owns hop CORS).

## I. Named streams-boundary report (do not build)

Infrastructure census (this surface, verified): no `ReadableStream`
or byte-stream type anywhere in `src` or `external` (case-insensitive
search for `readable` over both trees: zero matches); no
body-as-stream type in the binding (`body` getters return null; bodies
are whole `byte[]` in `BodyState`); the Streams Standard is not
referenced by any bridge file. Blocked rows: A4 (body getter for
present bodies), A5 (textStream), B18 (stream-body duplex/proxy/tee),
C1-ReadableStream (accepted undisturbed streams). Fail-closed shapes:
ReadableStream bodies reject as unsupported; `body` reads null;
consumption is whole-buffer with single-use disturb semantics (E1).
If stream infrastructure ever lands, the unblock order is: A4 body
getter → C1 extraction → B18 tee/proxy → A5 textStream.

## J. Security and identity (standing positions)

- J1. No default/author header emission added (UA/Accept-Language
  stay in PageFetcher, untouched) — **MAP**, honest-identity holds.
- J2. Private-network gate, COEP/CORP, no-fingerprint posture —
  **MAP** (transport-level; untouched; disagreements are stop-report
  items, not code — except B8, resolved above).

## Named remainders (this surface)

- S2-R1. Legacy `fetch({url})` object input still accepted (Tier-1
  shape): the spec would stringify it to `"[object Object]"` and
  reject. Kept — no check pins it either way; deviation recorded,
  not silently kept.
- S2-R2. Surface-1 R2 (ByteString range) stays open binding-wide;
  closed ONLY for the method member (B7 token check).
- S2-R3. `new Request(url, {priority})` / fetch priority:
  accepted and ignored (no Request attribute in the IDL). Recorded.
- S2-R4. `consume body` RangeError paths (arrayBuffer/bytes on
  detached-size mismatch) cannot trigger on complete in-memory copies;
  unpinned by construction.
- S2-R5. Redirected-response `url` fragment stripping and URL-list
  bookkeeping live in the transport; the bridge reports the final URL
  as given (F7).
- S2-R6. Null init members read as absent (bridge-wide Tier-2
  convention: every member gate skips null). WebIDL would stringify
  some of them (`method:null` → `"null"` → TypeError). Kept —
  recorded, not silently kept.

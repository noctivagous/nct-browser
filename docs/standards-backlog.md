# Standards-linked backlog (WHATWG first)

How NCT Browser tracks its behaviour against the living
standards, in the priority order the work actually follows:
Fetch and origins, HTML lifecycle, URL, DOM, Encoding — with
Streams and Storage later. The standards are the guide; Web
Platform Tests (WPT) are the reference behaviour where cases are
adapted. The WHATWG repositories are specifications, not
libraries: nothing here is imported from them, and test cases
adapted from WPT are transcribed into the Checks suite with
their origin noted per entry (no WPT revision is vendored; the
adapted cases are the small, stable ones named below).

Each entry records: the spec section, the implementation
boundary in this repo, the test evidence, and the observed
result — including the divergences NOT fixed, which are recorded
rather than asserted away.

Two scope boundaries apply to everything below:

- WHATWG does not define all browser security. Private-network
  protection, CSP, HTTP caching, permissions and process
  isolation live in other specifications and implementation
  work. Passing Fetch checks does not make NCT safe for
  arbitrary pages, and no entry here claims otherwise.
- CSS layout is principally W3C work. The CSS/WPT comparison
  suite (ParityChecks, the Chrome-for-Testing harness) remains
  the authority for tables, flex, fonts and the layout
  residuals; this backlog complements it, it does not replace it.

## 1. Fetch — https://fetch.spec.whatwg.org/

Boundary: PageFetcher (transport), PrivateNetworkGate and
CorsPolicy (policy), the DomBindings fetch() binding.

- **Private-network gate — DONE** (Checks §33).
  Spec neighbours: Fetch's connection model + the Private
  Network Access work (WICG) for the address-space rule; the
  gate itself is NCT policy, recorded in
  docs/private-network-access-plan.md. Rule: a public page may
  not address loopback / RFC 1918 / link-local / this-network
  targets on any checked-transport request type, per redirect
  hop, denied before sending. DNS rebinding is closed by
  construction: one resolution (HostAddressResolver), vetted,
  and pinned into SocketsHttpHandler via ConnectCallback — the
  checked set is the connected set. Override:
  NCT_ALLOW_PRIVATE_NETWORK=1 (denial off, pinning on), logged
  by the shell at startup.
  Residuals: top-level navigation is exempt, including
  script-initiated navigation (shares the navigation transport —
  first follow-up); a proxy-configured connection skips pinning
  (the endpoint is the proxy); 100.64/10 shared address space is
  classified PUBLIC, following the plan's class list exactly —
  candidate for reclassification, undecided.
- **CORS slice — DONE** (Checks §34; design in
  docs/cors-design.md). Spec: Fetch §3.2 (CORS protocol), the
  CORS check and the CORS-safelisted request/response header
  lists. Supported: GET-only simple requests; cross-origin hops
  credentials-omitted with an Origin header; final-response
  evaluation (missing/conflicting/invalid grant blocks; "*"
  invalid under credentials); exposed-header filtering;
  cross→same-origin redirect chains evaluate the final response
  only. Fail-closed binding: unsupported fetch options reject.
  Not supported, by design of this slice: preflight (nothing
  the binding can express needs one), credentials modes beyond
  the conservative default, no-cors/same-origin modes.
- **Next Fetch slices** (not started): request headers/method/
  body in the binding, which makes preflight mandatory
  (design §6 lists its shape); a credentials surface;
  redirect-mode and error-mode options; response body streaming
  (with Streams, entry 6).

## 2. HTML — https://html.spec.whatwg.org/multipage/

Boundary: LexborHtmlParser + BrowserPageView's navigation
pipeline; streaming design in docs/streaming-html-design.md.

- **Current state:** whole-buffer import through lexbor;
  parser/script ordering, document lifecycle and publication
  are NCT's pipeline over that import (Checks §§1–32 cover the
  lifecycle behaviour: generations, cancellation, late results,
  progressive publication).
- **Next slices** (not started): turn the streaming design into
  controlled slices against the parsing and event-loop
  sections — chunk boundaries, script/style ordering under
  incremental input, cancellation, publication points. No
  streaming support is claimed until those land: streaming
  fetch alone would not deliver incremental document
  construction, because the lexbor integration imports a whole
  buffer.

## 3. URL — https://url.spec.whatwg.org/

Boundary: System.Uri for parsing/resolution, PageOrigin for
origin extraction, WebIpv4Parser + HostAddressResolver for the
parts .NET does not implement to the standard.

- **Origin audit — DONE** (Checks §35). Spec: URL §3 (host
  parsing incl. the IPv4 parser and ends-in-a-number rule),
  §4 (origin serialization). Findings and dispositions:
  - IPv4 forms (0x7f.1, 2130706433, 0177.0.0.1, 127.1): .NET
    Uri keeps the spellings as distinct hosts; browsers treat
    them as one address. FIXED in NCT: WebIpv4Parser (a direct
    transcription of the spec parser) canonicalizes IPv4-form
    hosts in PageOrigin and resolves them in
    HostAddressResolver before DNS; an IPv4 form that fails
    the parser establishes no origin and fails resolution
    closed — it never falls back to being treated as a DNS
    name. This mattered beyond tidiness: the private-network
    gate classifies resolved addresses, and an unparsed
    0x7f.1 was a loopback address wearing a name's clothes.
  - IDN: Uri.DnsSafeHost does NOT canonicalize a Unicode host
    to punycode (it returns the Unicode form). FIXED:
    PageOrigin runs non-ASCII hosts through IdnMapping
    (domain-to-ASCII); a Unicode name and its punycode form
    are one origin and serialize as punycode.
  - Percent-encoded hosts (http://%65xample.com/): the URL
    Standard decodes to example.com; .NET Uri REJECTS the URL
    at parse time. Recorded divergence, NOT compensated: the
    failure is fail-closed (no wrong-origin risk), and
    compensating means replacing .NET's parser at every entry
    point. Revisit if a real page needs it.
  - Ports: default-port folding incl. zero-padded forms
    (:080) matches; port 0 is a real port in both; an
    out-of-range port fails parsing in both. No NCT code
    needed beyond the audit.
  - Trailing dot: the spec drops ONE trailing empty label;
    PageOrigin now does exactly that (it previously stripped
    all trailing dots — no observed exploit, corrected to
    spec). A host of "example.com.." keeps one dot and is a
    distinct (DNS-equivalent) host, as in browsers.
  - Userinfo is excluded from origins by Uri's Host in both
    worlds; scheme/host case folding matches.
- **Tier-2 URL surface -- DONE** (Checks sections 64, 94).
  The script URL model still parses on System.Uri but conforms
  the Tier-2 surface around it: ASCII input processing,
  backslash handling for the special schemes, punycode hosts
  and canonical IPv4/IPv6 forms (shared with the section-35
  audit), the canParse/parse statics, construction failure
  modes, the search/hash empty-value edges, and blob: URLs
  whose origin is the inner URL's. Residual divergences, NOT
  compensated: unreserved %XX that Uri unescapes (restored
  only for absolute inputs whose raw section decodes to Uri's
  section); exotic percent-encode sets in opaque paths (the
  fallback encodes C0 controls, spaces and non-ASCII only);
  userinfo percent-encoding; non-special relative inputs Uri
  rejects fail closed instead of parsing.

## 4. DOM — https://dom.spec.whatwg.org/

Boundary: BrowserDocument (the data-tree document) and the
DomBindings façade.

- **Current state:** mutations, events and node relationships
  are NCT's model with DOM-shaped bindings; the Checks suite
  covers mutation, innerHTML, control state and event behaviour
  in §§1–32 terms rather than spec-section terms.
- **Next slices** (not started): re-key the existing checks to
  DOM spec sections (mutation, event dispatch order, lifetime)
  and add the missing cases the mapping exposes. These tests
  also serve the layout-caching question: the browser needs to
  know what changed before it can safely retain layout work.

## 5. Encoding — https://encoding.spec.whatwg.org/

Boundary: TextDecoding (Core) and the parser's charset
selection.

- **Current state:** decoding is centralized in TextDecoding;
  HTML, CSS and script paths each select encodings by their
  own rules today.
- **Labels, fatal/streaming and incremental decode -- DONE**
  (Checks sections 86, 95). One shared boundary
  (TextEncodings in Core, used by the TextDecoder binding and
  the transport's TextDecoding instead of a parallel decoder
  per subsystem): the full WHATWG label table; hand decoders
  for UTF-8/UTF-16 with exact per-byte errors; single-byte
  indexes transcribed from the standard; legacy multi-byte
  through the platform code pages; replacement mapping to one
  U+FFFD; x-user-defined mapping high bytes to U+F780+.
  Streaming holds incomplete tails across chunks and flushes
  on a plain call; fatal maps to TypeError. TextEncoder adds
  encodeInto with read/written counts and an untouched tail.
  Residual divergence, NOT compensated: mapped CJK code
  points follow the platform tables where they differ from
  the WHATWG indexes (label resolution, unmapped-byte
  behaviour, streaming holds and fatal semantics are exact).

## 6. Later: Streams, Storage

- Streams (https://streams.spec.whatwg.org/): response body
  streaming, paired with the Fetch and HTML streaming slices.
- Storage (https://storage.spec.whatwg.org/): origin-scoped
  storage once the origin and security rules above are
  established — the cookie jar is session-only and in-memory
  today, deliberately (docs/page-network-access.md).

## 7. FileAPI (https://w3c.github.io/FileAPI/) -- Blob/File/object URLs DONE (Checks section 96)

Boundary: the host Blob/File classes in DomBindings, the
page-scoped registry in PageContext.

- Blob/File construction from sequences (custom iterables,
  live arrays, throwing getters propagate exactly), string /
  buffer-source / Blob parts, endings transparent / native,
  ASCII-only lowercased types, File names and lastModified;
  slice with clamped negative / overflow bounds; instanceof
  chains and class strings. URL.createObjectURL mints
  page-scoped blob: URLs (blob: + page origin + UUID);
  revokeObjectURL removes them; disposing the context clears
  the store; fetch() and XHR resolve blob: URLs against the
  same store (same-context by construction; revoked or foreign
  URLs fail closed with a TypeError).
- Not in this slice: FileReader; Request pinning of a revoked
  URL (NCT looks the URL up at fetch time, so a revoke before
  the fetch rejects); blob: image sources.

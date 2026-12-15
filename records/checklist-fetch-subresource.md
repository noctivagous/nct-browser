# Checklist — Surface 4: CORS applied to subresource loading (Fetch + HTML)

Scope: WHATWG Fetch Standard fetch parameters (mode/credentials/destination,
Fetch SS2.2.5 request, SS3.2 Origin emission, SS4.1 main fetch,
SS4.3/SS4.4 CORS protocol) as carried by WHATWG HTML subresource provisions
(script, style, image, font) and CSS font fetching; surface 3's shared
evaluator (`CorsPolicy` + `FetchHeaderRules` + `CorsPreflightCache` +
`PageFetcher` script transport) applied to cors-mode subresource responses.
fetch()/XHR/service-worker rows belong to surfaces 2–3/L1; timing-allow (TAO)
is MAP here (surface-3 row F6 names surface 4 as its map target).

Spec texts verified 2026-12-09 (this session, curl): fetch.spec.whatwg.org
HTTP 200, 1,890,793 bytes — byte-identical to the surfaces 1–3 copy; HTML
chapters urls-and-fetching (81,295 B), scripting→webappapis (805,924 B),
semantics (333,470 B), embedded-content (159,939 B), images (274,970 B),
links (328,235 B); CSS Fonts 4 TR (1,441,118 B) §4.8.2; css-values-4 §4.5.4
"fetch a style resource"; css-cascade-5 privacy § (@import/CORS). Every row
names its section.

Conventions: **OK** = already per spec (existing code cited); **GAP** =
required change, implemented this surface unless the row says otherwise;
**MAP** = recorded, out of scope or deferred, no code; **FLAG** = kept
deliberately against the letter, evidence cited, fail-closed only.

Code citations: `PageFetcher.cs` = `src/Nct.Browser.Core/PageFetcher.cs`
(surface-3 script transport); `BrowserPageView.cs` =
`src/Nct.Browser.Rendering/BrowserPageView.cs` (the host: subresource
collectors); `CorsPolicy.cs` = `src/Nct.Browser.Rendering/CorsPolicy.cs`
(surface-3 shared evaluator); `DomBindings.cs` =
`src/Nct.Browser.Core/JavaScript/DomBindings.cs`; `IPageNetworkBridge.cs` =
`src/Nct.Browser.Core/JavaScript/IPageNetworkBridge.cs`; `Checks` =
`src/Nct.Browser.Checks/Program.cs`.

## A. Per-destination fetch parameters (mode / credentials / destination)

| # | Destination (loader) | Spec parameters | Today | Now |
|---|---|---|---|---|
| A1 | `script` — parser-inserted classic (in-order, async, defer): `BrowserPageView.RunScriptsAsync` → `FetchAndExecuteInOrder` / `FetchAsyncScript` + deferred queue | HTML webappapis §fetching-scripts "fetch a classic script" → urls-and-fetching §2.5 "create a potential-CORS request" destination `"script"`: no-crossorigin → mode no-cors + credentials include (§2.5 steps 1–4: No CORS → no-cors; default credentials include); `anonymous` → cors + same-origin; `use-credentials` → cors + include. GET so no preflight. Response: no-cors opaque-but-executed ("muted errors" when CORS-cross-origin); cors → CORS protocol or resource fails (load→error event, HTML links §4.6.8.23 pattern / script error event). | GAP: one plain `FetchCheckedForContextAsync` (subresource cookies, no mode, no CORS eval) for every classic script; `crossorigin` never read on this path; cross-origin scripts execute whatever arrives. | GAP (fixed): no-crossorigin stays on the plain path (no-cors semantics: load+execute regardless, include cookies — today's wire shape already matches); any `crossorigin` value routes through the shared cors-mode subresource fetch (§B/C rows) with the grant test before execution. |
| A2 | `script` — dynamic classic (DS2/DS4: `CrossOriginModeOf` + `FetchClassicScript` → `FetchCorsModeScriptAsync`) | Same row as A1. | OK (surfaces DS2/DS4: None→plain; Anonymous→cors+same-origin; UseCredentials→cors+include; grant test `Allows` cross-origin-final). Verified by §285 pin. | OK, unchanged. |
| A3 | module script — parser-inserted `<script type=module>`: `PrepareModuleElement` → `DiscoverModuleAsync` → `FetchModuleAsync` (always `FetchCorsModeScriptAsync`, same-origin credentials, uncredentialed grant test); dynamic `import()` → `FetchModuleSourceOnDemand` → same transport | HTML webappapis "fetch a single module script": request mode ALWAYS `"cors"`; credentials = CORS-settings-attribute credentials mode (HTML §2.5.4 `module-script-credentials-mode`: No CORS/Anonymous → `"same-origin"`; Use Credentials → `"include"`). Grant required cross-origin. | GAP (narrow): always-cors + grant ✓, but `crossorigin="use-credentials"` on the element is ignored — the fetch stays same-origin-credentialed. | GAP (fixed, parser-inserted only): element `crossorigin` threads into `FetchModuleAsync` (absent/anonymous → same-origin [default]; use-credentials → include + credentialed grant). Dynamic `import()` keeps same-origin credentials — MAP (F5: inherits the referrer's fetch options per HostLoadImportedModule; no element to carry the attribute). |
| A4 | `style` — `link rel=stylesheet`: `CollectSheetsAsync` legacy/scheduled slots + `FetchSheetResourceDirectAsync` (dynamic path) | HTML links §4.6.8.23 (link type stylesheet) → semantics default fetch-and-process → "create a link request" → potential-CORS (same mapping as A1) with link-options `crossorigin`; destination `"style"` (the Fetch `Sec-Fetch-Dest: style` value every engine sends). Response: success ⟺ ok status + bytes (default process: non-ok → `error` event at `el`, load on success). | GAP (narrow): plain checked fetch loads+applies everything; `crossorigin` never read; no grant test — a `crossorigin` stylesheet applies even when the response carries no grant. | GAP (fixed): `crossorigin` state threads from the `link` element into the slot fetch (anonymous → cors+same-origin; use-credentials → cors+include; grant test on cross-origin final, failure → existing error path: diagnostic + `NotifyLinkSettled(...,false)` → error event, sheet not applied). No-crossorigin stays plain (no-cors: load+apply regardless ✓). |
| A5 | `style` — `@import`: `ExpandImportAsync` | css-cascade-5 privacy §: "@import does not apply the CORS protocol to loading cross-origin stylesheets, instead allowing them to be freely imported and applied." (fetch itself: css-values-4 "fetch a style resource" shape; no grant.) | OK: plain `FetchCheckedForContextAsync`, loads+applies regardless. | OK, unchanged (pinned: cross-origin import without ACAO still applies). |
| A6 | `image` — `img` (incl. picture/srcset selection `ImageSelection.SelectImageUrl`), `input type=image`: `SnapshotImageTargets` → `FetchShared` / `FetchSharedAsync` | HTML images §4.8.3 "update the image data" → potential-CORS destination `"image"` with the element's `crossorigin` state (same mapping as A1). Purpose (embedded-content §4.8 `crossorigin`): third-party CORS-granted images usable with canvas. Response: no-cors → usable-but-opaque; cors without grant → broken image. | GAP (narrow): plain checked fetch, `crossorigin` never read (no `crossOrigin` IDL on the element either — adjacent, row F4). | GAP (fixed): per-target `crossorigin` state (new alongside the `(NodeId,Src)` snapshot) routes cors-attr images through the shared cors-mode fetch + grant test (failure → existing path: `AddImageDiagnostic` + broken, no accept); no-crossorigin stays plain. `input type=image`: no CORS attribute exists → always no-cors (row note). |
| A7 | `image` — CSS `background-image` / `mask-image` layers: same pass, `BackgroundKey`/`MaskKey` targets | No element carries a CORS settings attribute for style-image loads; engines fetch them no-cors ("image", include) unconditionally. | OK: plain fetch. | OK, unchanged (pinned: cross-origin background without ACAO still paints). |
| A8 | `font` — `@font-face`: `CollectFontFacesAsync` → `FetchFaceAsync` (source fallback order kept) | css-fonts-4 §4.8.2 "fetch a font": `fetch a style resource` (css-values-4 §4.5.4) with destination `"font"`, CORS mode `"cors"`, credentials mode `"same-origin"` — ALWAYS, even same-origin URLs and with no attribute to set (no `crossorigin` effect on fonts). Grant required cross-origin (fonts §4.8.2 note: cross-origin loads need ACAO). | GAP (two arms): (i) no grant test — any cross-origin font loads+registers; (ii) credentials are include-shaped (subresource cookies composed cross-origin) where the spec says same-origin. | GAP (fixed): every face source fetches cors + same-origin credentials (cross-origin hops uncredentialed, per-hop policy + address gate unchanged) with the grant test on cross-origin finals (failure → existing `MarkError` + style diagnostic path; fallback sources still tried in order). |
| A9 | `font` — `FontFace` constructors / Font Loading API additions (`FontFaceSet`, `Fonts.GetOrAddRule`) | Same as A8 once the face loads (the API only wraps the same fetch). | OK by construction (same `FetchFaceAsync` path). | OK, unchanged (covered by the A8 pin shape). |

## B. The crossorigin mapping (HTML §2.5.4 CORS settings attributes)

| # | Rule | Spec | Today | Now |
|---|---|---|---|---|
| B1 | Missing value default = No CORS; invalid value default = Anonymous; empty value default = Anonymous (§2.5.4 attributes table + "missing/invalid/empty value default"). | **OK** on the dynamic-script path (`CrossOriginModeOf`: null → None; case-insensitive `use-credentials` → UseCredentials; anything else present → Anonymous). | Extended rote: the same sanitizer is the single mapping for the parser-inserted script, module, stylesheet and image paths (one helper, no per-loader re-derivation). |
| B2 | Anonymous → credentials `"same-origin"`; Use Credentials → `"include"`; No CORS → `"include"` (potential-CORS steps: default include; Anonymous → same-origin). | GAP where the attribute is unread (A1/A3-part/A4/A6); OK on dynamic scripts (Anonymous→SameOrigin, UseCredentials→Include grants). | GAP (fixed): the shared cors-mode subresource fetch takes (credentials, credentialedGrant) exactly as `FetchCorsModeScriptAsync` does; the no-cors paths keep include-shaped subresource cookies (verified §2.5 steps 1–4, live text). |
| B3 | Always-cors features (module scripts) ignore the mode arm and use only the credentials arm (§2.5.4 `module-script-credentials-mode`: No CORS/Anonymous → same-origin; Use Credentials → include). | GAP (A3: use-credentials ignored). | GAP (fixed, parser-inserted; MAP for dynamic import — F5). |
| B4 | `crossorigin` is per-element state snapshotted at fetch start (script DS4 precedent: preparation snapshots). | OK (dynamic scripts); GAP elsewhere (attribute unread). | GAP (fixed): sheet slots, module prep and image targets snapshot the attribute with the URL. |
| B5 | Elements without the attribute in their content-attribute list never send cors (`input type=image`, CSS images, `@import`, fonts — none is a CORS-settings-attribute carrier for these loads). | OK. | OK (no code; named so the inventory stays total). |

## C. Response-side rules per mode (Fetch SS4.1 main fetch, SS4.3/SS4.4 CORS protocol; surface-3 evaluator)

| # | Rule | Spec / evaluator | Today | Now |
|---|---|---|---|---|
| C1 | no-cors response: tainting opaque, but the loader CONSUMES it (scripts execute with muted errors; styles apply; images paint; fonts — n/a, fonts are never no-cors). Surface-3 §284 `ncCross` pins the fetch() shape (status 0/empty/url-hidden); subresource consumers see bytes, never the response to script. | Fetch SS4.1 no-cors branch. | OK (nothing to change: the plain paths consume bytes already). | OK (pinned per loader: cross-origin no-crossorigin loads still apply without any grant). |
| C2 | cors-mode response: the CORS protocol (surface-3 `CorsPolicy.Allows` — single distinct ACAO echo or `*`-without-credentials, `Allow-Credentials: true` under credentials; kept deliberate deviations F2/F5 apply unchanged) runs on the cross-origin final; failure = NETWORK ERROR → the loader's existing error path (script: fetch failure diagnostic, no execution; style: diagnostic + error event + sheet skipped; image: diagnostic + broken; font: `MarkError` + diagnostic, next source tried). Same-origin finals skip the grant test (established DS4 shape). | Fetch SS4.3/SS4.4 via surface-3 evaluator — extended, NOT forked: the subresource fetch calls `CorsPolicy.Allows` / `EvaluatePreflight` exactly as the fetch() host path does. | GAP (no evaluation on any subresource path except dynamic scripts + modules). | GAP (fixed): one shared host helper `FetchCorsModeSubresourceAsync` generalising `FetchCorsModeScriptAsync` (message-parameterised resource label); every cors-attr load rides it. |
| C3 | GET-only subresource loads never preflight (safelisted method + no author headers → surface-3 `IsSimpleRequest`). | Fetch SS4.4 via surface-3 preflight gate (transport-internal). | OK. | OK (the helper passes no author headers; a preflight-capable signature is kept for parity but untriggered — pinned by the absence of OPTIONS in §285). |
| C4 | Redirects on cors-mode subresource loads follow Fetch §4.5 through the script transport (credentialed-target fail, rewrite strips, Authorization strip on origin change — surface-3 H1–H5, already in `PageFetcher`). | Surface-3 transport. | OK (transport-shared). | OK (the helper rides `FetchForScriptRequestAsync`; §285 pins one redirect-matrix row per loader kind). |

## D. Correction rows — every place today differs from the table (each fixed or named)

| # | Place | Today → spec | Disposition |
|---|---|---|---|
| D1 | Parser-inserted classic scripts ignore `crossorigin` (A1). | A `crossorigin` classic script whose response lacks the grant EXECUTES today; the spec fails the resource. Conversely nothing is refused that the spec allows (no-cors classic loads already work). | Fixed (grant test before execution; failure diagnostic keeps the pass running — the existing "failing script is diagnosed, rest still run" shape). |
| D2 | Parser-inserted module `crossorigin="use-credentials"` ignored (A3). | Credentialed module graphs send no cookies today; the spec sends them (and demands the credentialed grant). | Fixed. |
| D3 | `link rel=stylesheet crossorigin` ignored (A4). | Cross-origin `crossorigin` stylesheets apply without a grant today; the spec fails the resource (error event). | Fixed. |
| D4 | `img crossorigin` ignored (A6). | A `crossorigin` image from a grant-less origin paints today (and stays canvas-opaque); the spec breaks the image. A granted `crossorigin` image paints but stays canvas-unusable — unchanged (canvas has no image source; C5). | Fixed (breakage arm); the canvas arm is vacuous — named, not built. |
| D5 | `@font-face` cross-origin: no grant test + include-shaped credentials (A8). | Any cross-origin font registers today, cookies riding; the spec requires the grant and same-origin credentials. This is the "allows what the spec refuses" correction; it can only make loads FAIL, so §285 + the corpus spot-check trace each failure to this row. | Fixed (both arms). |
| D6 | Same-origin-only script-fetch shape (§33/§34 lineage) — the record's "same-origin-only" is the fetch() subset, already replaced by the CORS slice (docs say so). No subresource loader refuses spec-allowed cross-origin loads today (classic/style/image/font all load cross-origin). | The expected direction holds: this surface only ADDS refusals (D1–D5 grant tests + D5 credential narrowing), each traced to its spec row; nothing previously refused is newly allowed except the vacuous canvas arm (C5). | Named (no code): the stop-report carries the per-site accounting. |
| D7 | Iframe child-document sheets (`CollectChildSheetsAsync`) ride the parent context's plain fetch. | Child docs in the pilot are same-origin-only (diagnosed + empty otherwise), so grant/no-cors outcomes coincide; threading the child URI as the origin keeps the rule total without changing any outcome. | Fixed (rote: origin = child document URI; same-origin → identical behaviour, pinned). |
| D8 | Font-failure diagnostics are wiped by the post-script style recollection (`CollectAuthorStylesAsync` clears `StyleDiagnostics`; the font pass is not re-run by `FontFacesFetched` dedup), so a CORS-denied font's `MarkError` never survives to observation — the "fail = resource fails" error path is unobservable. | Fixed (rote: `@font-face `-prefixed entries are preserved across the sheet reset while sheet entries are re-derived; §285 font pins observe them; no existing pin asserts font-diagnostic absence). |

## E. Destinations the browser does not load (named absent — no loaders built)

E1 `track` (WebVTT): no track loading. E2 audio/video/source (`<audio>`, `<video>`, `<source>`): elements exist in the tag map; no media fetch/decode. E3 `embed`/`object`: no plugin/document fetch. E4 `link` types icon/preload/modulepreload/prefetch/preconnect/dns-prefetch/ping/manifest: only `rel~stylesheet` is fetched (collector filters on it); `as`/`imagesrcset` never read. E5 workers (classic/module/shared) + service workers: no worker script fetch (surface-3 L1 remainder stands). E6 form `submission` destination: top-level navigation pipeline, explicitly OUT. E7 `fetch()`/XHR destinations (`""`, `document`?): surfaces 2–3. E8 `nested-document` (iframe same-origin pilot): fetched as documents, not CORS-subresources (D7 names the sheet rule). E9 Beacon/ping/image-beacon: absent.

## F. Named remainders (MAP — recorded, not built; each with its unblock order)

- F1 TAO / `Timing-Allow-Origin`: response `Timing-Allow-Origin` is never evaluated; resource timing stays the loader's own stopwatch (surface-3 F6 mapped HERE — still MAP: no Resource Timing surface exists to gate). Unblocks when a timing surface ships.
- F2 CSSOM origin-clean flag (cssom: sheet `origin-clean` set iff CORS-same-origin; links §4.6.8.23): cross-origin no-cors sheets' rules stay readable via CSSOM after this surface. Unblocks with a CSSOM access-check slice.
- F3 Subresource `integrity` (SRI) beyond the dynamic-script snapshot (`state.Integrity` is captured, never verified; link `integrity` is read into options and ignored): orthogonal to CORS; untouched.
- F4 `img`/`link`/`script` `crossOrigin` IDL reflection: only `script.crossOrigin` exists (dynamic path); `img`/`link` IDL stays absent (attributes still drive loads). Unblocks with the IDL census slice that owns it.
- F5 Dynamic `import()` credential inheritance (referrer fetch options): stays same-origin. Unblocks with module-graph option threading.
- F6 Service workers / PNA-beyond-gate / COEP-CORP / fetch-metadata (`Sec-Fetch-Dest/Site/Mode/User`) / `Sec-Purpose` / HSTS / keepalive: surface-3 L2/L3 remainders stand; this surface adds the destination VALUES to the table but emits no Fetch-Metadata headers (no wire change).
- F7 Stale doc rows: docs/cors-design.md §34/§94 + page-network-access.md "same-origin-only"/"no preflight"/"no no-cors" passages describe superseded slices (surface-3's stop-report already lists its table as the update source; this checklist is surface 4's). Kavi integrates doc updates.
- F8 Preflight-cache scope stays session-scoped (surface-3 L7): subresource cors loads share the page fetcher's cache entry set — no new cache.

Checklist totals: A 9 + B 5 + C 4 + D 8 + E 9 + F 8 = 43 rows.
Implemented/resolved this surface: A1-fix, A3-fix(part), A4-fix, A6-fix, A8-fix, B1-extend, B2-fix, B3-fix(part), B4-fix, C2-fix, D1–D5, D7–D8 = 18 rows.
OK already-per-spec: A2, A5, A7, A9, B5, C1, C3, C4 = 8 rows.
Named absent (E): 9 rows. Named remainders (F): 8 rows.

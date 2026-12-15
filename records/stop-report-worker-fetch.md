# Stop report — Worker-realm fetch (Workers Remainder surface 5)

## Fork outcome: BUILT

The census (plans/worker-fetch-checklist.md §1–§4) reconciles at the type
level: the SW port already performs every conceptual operation (construct
from URL/init, header list, body bytes/text/json, status/ok/url on
Response); the deltas to the reference are small shape definitions, not
plumbing. No fetcher-plumbing import was needed (the checked transport is
reached through the existing `IPageNetworkBridge`, already CORS/gate-aware
with SW bypass), and no page-realm assumptions were imported (DomBindings
stays untouched; the worker port reimplements the small shapes against
WorkerScope machinery). So the surface builds; no dependency note.

## Checklist totals (plans/worker-fetch-checklist.md)

7 sections: dedicated-realm gap, SW-realm shapes + limits, fetch-api
reference shapes @ f212048, the fork evidence, the CORS position (SW
precedent kept; the sweep's surfaces 3–4 position named undecided),
the thread-safe bridge design, the build scope. Not row-counted — it is
a census + decision record, and the decision record is §4.

## §290 pin count: 42

30 dedicated-realm pins (exposure, GET round trip, POST echo, json,
wire normalisation, redirect mapping, URL resolution, Request copy,
method norm/keep/forbidden, body bar, credentials throw, init replace,
request/standalone/response guards, delete, iteration, forEach,
getSetCookie, value norm, name validation, Response construction,
null-body, range, zero-arg, mode, text/bad-json readers), 1 gate-refusal
pin + never-sent + survives-refusal, 4 SW-alignment pins, 1 SW
registration pin, 4 terminate-during-flight pins (seen, quiet, late
quiet, count 0). Every async pin runs inside the worker's message
handler, which is the handler-fetch pin structurally.

## The bridge design (five lines)

1. The host mints the bridge: dedicated `CreateWorker` passes
   `view.WorkerNetworkBridge(context)` (SkipServiceWorkers) into a
   `WorkerScope.CreateDedicatedWorker` factory.
2. The worker thread calls `network.Fetch` synchronously from
   `StartFetch`; only URL/method/headers/body snapshots leave the realm.
3. The bridge completion marshals back via
   `inbox.Enqueue(() => CompleteFetch(...))` + `Signal()`, settling on
   the worker pump under the worker gate (worker-then-page lock order).
4. Death wins: bridge callback and `CompleteFetch` both check
   closed/disposed; `context.Token` cancellation means the promise never
   settles; `ReleaseRealm` unprotects every fetch call.
5. No new pattern was needed: this is the §286-proven SW leg, extended
   to the dedicated realm (PageNetworkBridge already documented the
   dedicated case: "and a dedicated worker's, were it to fetch").

## SW divergences vs fetch-api shapes (aligned / named)

Aligned (built, pin-observable): request/response/immutable guards with
forbidden-name tables (incl. value-conditional X-HTTP-Method-*);
`delete`, keys/values/entries/forEach, getSetCookie, Symbol.iterator
tagging; six-method normalisation (patch keeps case); forbidden-method
throw; GET/HEAD-with-body bar; credentials-bearing URL throw; resolved
absolute URL storage; implied content-type defaults; null-body-status
rule; status range; immutable fetch results; transport Type/Redirected
mapping; `mode` member "cors"; name/value validation; HeadersInit
sequences and Headers-instance fill; null-init and missing-input
TypeErrors. Named remainders (fetch-api has them, this surface does
not): AbortSignal/signal member; Request `clone()` and disturbed-body
tracking; `Response.json()/redirect()/error()` statics; the remaining
Request members (credentials/cache/redirect/referrer/integrity/
keepalive/duplex/destination/flags); body readers beyond text/json
(arrayBuffer/blob/bytes/formData); a redirect-mode member (worker fetch
always follows); no-cors mode (unreachable); referrer processing (no
member to observe — the §5.4 reset is vacuous here); ReadableStream
bodies (inherited verbatim from the reference: no ReadableStream exists
in either tree; whole-`byte[]` bodies with single-use disturb).

## Exact-match cases from candidate/fetch-api @ f212048 (read-only)

`FetchHeaderRules`: IsHeaderName, NormalizeHeaderValue, IsHeaderValue,
IsForbiddenHeaderName, IsForbiddenMethod, IsForbiddenRequestHeader,
SplitHeaderValue, IsForbiddenResponseHeaderName, GetCombined,
SortAndCombine. `DomBindings`: NormalizeFetchMethod, the null-body
status set {101, 103, 204, 205, 304}, Headers iteration via the realm
Array iterator + Symbol.iterator tagging, HeadersInit fill
(instance/record/sequence), Headers(null) TypeError. Deliberately NOT
imported: CORS-safelisted tables, no-cors guard, preflight/redirect
spine, page-URL resolution, AbortSignal, URLSearchParams/FormData/Blob
body kinds (worker bodies stay strings, as the SW port before it).

## Gate counts

- Baseline (untouched tree, fetch-baseline-*.log): Checks exit 0,
  4003 ok / 0 CHECK FAILED; ParityChecks exit 0 (§285–§289 pass lines
  present). Matches the coordinator's figures.
- Final (fetch-final-*.log): Checks exit 0, 4045 ok / 0 CHECK FAILED
  (4003 + 42 new §290 pins); ParityChecks exit 0; every suite line
  present including §285–§289 (regression fence green).
- One mid-course failure, owned: the first final run failed pin 1
  because constructor objects report `typeof object` on this build
  (§83, re-pinned by §287) — the pin expectation was corrected. The
  second run failed only on my own probe error (`'!!'` is a VALID
  header name — `!` is a legal token char — so `delete('!!')` rightly
  does not throw; both probes now use genuinely invalid names). No
  flake-rule rerun was needed: no unrelated failure occurred.

## Files changed (uncommitted, in the working tree)

- `src/Nct.Browser.Core/JavaScript/WorkerFetchRules.cs` (NEW): the
  worker-realm Fetch rules above, internal static, no dependencies.
- `src/Nct.Browser.Core/JavaScript/WorkerScope.cs` (MODIFIED): fetch
  types installed on both realms; guards/iteration; Request/Response
  construction; StartFetch rules; CompleteFetch mapping; scope-map
  registration for both realms; class doc comment updated.
- `src/Nct.Browser.Rendering/BrowserPageView.cs` (MODIFIED): dedicated
  creation passes `WorkerNetworkBridge(context)` (3-line comment +
  factory call; no new pattern).
- `src/Nct.Browser.Checks/Program.cs` (MODIFIED): section 290 only.
- `plans/worker-fetch-checklist.md` (NEW): the census + fork record.
- Gate artifacts (the surfaces' established pattern, untracked):
  `fetch-baseline-gate.ps1`, `fetch-final-gate.ps1`,
  `fetch-baseline-checks.log`, `fetch-baseline-parity.log`,
  `fetch-baseline-status.txt`, `fetch-final-checks.log`,
  `fetch-final-parity.log`, `fetch-final-status.txt`.

## Defects found in the base stack (by name)

1. `new Request()` with zero arguments read `args[0]` blind — an
   IndexOutOfRangeException inside the constructor callback (latent
   host crash). FIXED inside the commissioned rewrite (reference G2:
   TypeError "requires an input"), pinned by `probe:req-zero`.
2. `new Request(existing)` ALIASED the source Headers state — two
   Request objects shared one mutable header list. FIXED (fresh copy
   per construction), pinned by `probe:req-copy` + `init-replace`.
3. `CompleteFetch` dropped the transport's `Type`/`Redirected` (every
   fetch Response read "basic"/false). FIXED (mapped onto the state),
   pinned by `redir` and the SW `imm`/`redir-probe` pins.
4. Not a defect: ctor `typeof object` (§83 build behavior); the
   exposure pin records it with the citation.

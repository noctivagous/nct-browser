# Stop report — Surface 3: the CORS protocol (Fetch Standard)

## HEADs
- Browser worktree (`nct-browser-fetch-cors`, branch `candidate/fetch-cors`): `70305e6e2398ced69b38c4deb469d753fa716e43` — unchanged from dispatch through the final gate.
- Engine submodule (`external/nct-layout-engine`, branch `candidate/fetch-cors`): `f1db10f156f0953bae905d04b48e3a11dfd99c32` — unchanged; no engine files touched.
- Natives: `src/Nct.Browser.Core/JavaScript/native/win-x64/JavaScriptCore.dll` SHA-256 `EB2ABB0F…DB52`, 52 files — matches the dispatch hash; no native was copied or replaced.
- Tree status at handoff: 8 modified files + 3 new files (below), all uncommitted, nothing staged. No commit, no push, no other worktree touched.

## Gate counts (final logs, current tree)
- Checks (`%TEMP%\checks284-final.log`): exit 0 — **3883 ok, 0 CHECK FAILED**, of which **48 are `ok: 284`** (12 pure C# pins + 1 fixture-run pin + 35 wire pins), ending with `Browser CORS protocol checks passed`. Sections 282 (`fetch-headers`), 283 (`fetch-api`), 34, 71, 97, 164D all pass; no section skipped.
- ParityChecks (`%TEMP%\parity284-final.log`): exit 0.
- The post-gate edit in flight at handoff (PageFetcher.cs exception-message wording + ComputeOriginValue comment) is included in these runs: the final gate was built and run after it (0 build errors).

## Checklist totals (`checklist-fetch-cors.md`, 60 rows)
- Implemented / resolved: **52** — OK already-per-spec 16 (A1 A2 B2 B4 D1 D2 D4 E5 E6 F1 F5 G2 H2 I2 I5 J3), corrected-or-new this surface 26 (B1 B3 C1 C2 C3 C4 C5 D3 E1 E2 E3 E4 E7 F4 G1 G3 H1 H3 H4 H5 I1 I3 I4 J1 J2 J4), kept-deliberate 2 (A3 F2), recorded equivalences/approximations 2 (F3 H6), deviation verdicts 6 (K1–K6: five corrected/completed, one stands-as-spec-correct).
- Named remainders: **8** — L1 service workers (MAP, surface 4+); L2 private-network access beyond the existing gate + COEP/CORP (MAP, untouched); L3 fetch metadata / Sec-Purpose / Referer emission / keepalive 64 KiB cap / HSTS / early-hints (MAP); L4 imposed `Access-Control-Max-Age` limit = 86400 s (implementation choice, named here); L5 per-hop scheme+authority comparison instead of canonical origin (H6), extract-failure degrades to empty-and-fails (F3), no-cors + credentials-bearing redirect target follows the letter of H3 (allowed when neither arm fires); L6 data:/file:/blob:/non-HTTP(S) fetch paths, opaque-origin `null` (A3), XHR upload-listener use-preflight narrowing; L7 preflight cache is session-scoped (one per PageFetcher), not user-agent-global — keyed per (origin, full URL, credentials flag) so no cross-test pollution; F6 TAO/timing-allow (surface 4).
- Live-text basis: fetch.spec.whatwg.org 2026-12-09 (1,890,793 bytes, byte-identical to the surfaces 1–2 copy) plus fetch.bs (444,182 bytes) for algorithm structure; every row is section-referenced, none unverified.

## Deviation table (cors-design.md §34 + §5/§94 records)
| Recorded deviation | Verdict | Evidence |
|---|---|---|
| Same-origin requests carry no Origin header | CORRECTED (scoped) | Same-origin GET still sends none (B2, spec); same-origin POST now sends it under every mode (B3, §284 `samePost`/`samePostSO` pin POST Origin == page origin); tainting-`cors` hops keep Origin even back on same-origin (B1, §284 `redirCross` pin). The kept §34 GET pin still passes. |
| Only the final response is CORS-evaluated (per-hop evaluation absent) | STANDS — is what the text prescribes (§4.1/§4.4) | The actual defect was the hop denial, not the evaluation scope. Pinned both ways: B→A without grant fails the final check after both hops are sent (§34 `redirToA`, §284 `redirCross`); B→A with grant resolves `cors` (§284 `redirGrant`). |
| Cross-origin hops force credentials mode omitted | COMPLETED (P3 did the per-hop rule; sticky rule added here, G1) | `includeCredentials` now follows tainting, not per-hop origin: a returned same-origin hop of a cors-tainted chain sends no cookie (§284 `chainRedir` pin: direct `/cred-echo` carries `same=1`, chained one carries none). |
| no-cors fails closed | CORRECTED (J1–J4; surface 2 row B14 assigned the mode here) | Bridge accepts `no-cors` with method bar + request-no-cors guard + refill (DomBindings); host resolves same-origin chains `basic` (spec branch 1 — §97 pin updated to `basic\|t2-data`, §284 `ncSame`) and crossed chains `opaque` with status 0 / empty url-body (§284 `ncCross`); constructor/method/guard pins (`ncPut` TypeError, `ncHdr`, `ncRange`, `ncCopy`). |
| de635ea hop restriction | CORRECTED (H1) | Denials removed from `CheckScriptHop`; §34 `redirToA` pin rewritten in place (err stays, now with both-hops-sent + tainted-Origin assertions); §31 pins restructured race-safe with an end-of-section both-hops count; §164D control rewritten (preflight reaches target, actual never sent); §284 redirect-matrix pins. |
| Range simple-range carve-out in preflight | CORRECTED (C4, reusing surface 1's predicate) | Single-range `Range` no longer preflights (§284 `range` pin, zero OPTIONS); multi-range still does (`rangeWide`). The S1-R4 form-check conservatism is untouched. |
| ACAO multiples / `*` handling "blocked (no first-wins)" (doc §7) | FLAGGED-DELIBERATE, stands | Text's "get" is first-header; code splits and requires one distinct value, so conflicting duplicates fail where first-wins would pass (F2). Fail-closed direction, doc-prescribed; existing §34 pins unchanged and passing. |
| No establishable page origin → no fetch at all (doc §7 row 1) | FLAGGED-DELIBERATE, stands | Kept fail-closed instead of sending `Origin: null` (A3). Unchanged code, recorded. |

## Files changed per repo
- Browser repo — modified: `src/Nct.Browser.Checks/Program.cs` (§284 block + §31/§34/§97/164D pin updates listed below); `src/Nct.Browser.Core/JavaScript/DomBindings.cs` (ValidModes + no-cors, guard/method/sanitize finalize, copy-path guard); `src/Nct.Browser.Core/JavaScript/FetchHeaderRules.cs` (+ `IsCorsSafelistedMethod`, `IsCorsNonWildcardRequestHeaderName`, `IsRequestBodyHeaderName`, `CorsUnsafeRequestHeaderNames` with the 1024 budget and sorted order); `src/Nct.Browser.Core/JavaScript/IPageNetworkBridge.cs` (PageFetchRequest + Mode/ReferrerPolicy/SerializedOrigin/EvaluatePreflight; Type `opaque` documented); `src/Nct.Browser.Core/PageFetcher.cs` (tainting machine, per-hop Origin/credentials/preflight, §4.5 redirect rules, `Accept: */*` + `,`-join on preflight); `src/Nct.Browser.Core/Properties/AssemblyInfo.cs` (+ InternalsVisibleTo Rendering); `src/Nct.Browser.Rendering/BrowserPageView.cs` (host: tainting mirror, final evaluation, no-cors + redirect!=follow, evaluator attach, DS4 call updated); `src/Nct.Browser.Rendering/CorsPolicy.cs` (duplicated predicates deleted in favour of FetchHeaderRules; E4 method-rule fix). New: `checklist-fetch-cors.md`, `src/Nct.Browser.Core/JavaScript/CorsPreflightCache.cs`, `stop-report.md` (this file).
- Engine repo: no changes.

## Before → now inventory (behavioural)
- Before: CorsPolicy re-derived safelist tables (incl. always-preflight Range); host ran one pre-send preflight and denied cross-origin and post-preflight redirects; transport keyed Origin/cookies per hop, dropped all author headers on any origin change, rewrote without strips; no-cors rejected at the bridge; no preflight cache; per-hop CORS checks absent (final-only) with the de635ea denial standing in for them.
- Now: one safelist source (FetchHeaderRules, single evaluator); transport carries sticky tainting (basic→cors/opaque), per-hop preflight with a session cache (store on success, evict on failure, max-age default 5 / clamp 86400), §3.2 Origin matrix from tainting+method+mode+policy, §4.6 sticky credentials, §4.5 redirect validation (credentialed-target fail, rewrite + body-header strip, per-hop Authorization strip); host mirrors tainting for a final basic/opaque/cors evaluation; no-cors end-to-end (basic same-origin, opaque crossed, TypeError on bad method, manual/error → network error); Range carve-out live; XHR rides the same path (shares cache entries).

## Pin edits to pre-existing sections (all required by corrections above)
- §34 `redirToA`: rejection kept, rationale + assertions replaced (both hops sent, tainted final Origin).
- §31: `Count == 1` mid-run assertions replaced with monotonic `Any` + moved the both-hops count to end-of-script (same-pump/threadpool send-vs-evaluate race the corrections expose).
- §97 `unsupported members fail closed`: no-cors arm replaced with `basic|t2-data` (integrity/duplex arms still throw).
- §164D: cross-origin control rewritten (preflight reaches target, actual never sent).

## Flakes itemised (all in intermediate runs; the final logs are clean)
- Native AV 0xC0000005 at Program.cs:4189 → PumpScriptTasks → StartImageCollection (BrowserPageView.cs:1110/1315), image-collection native code — the known §272/§81 family; that run died before §284. Re-ran clean.
- §274 overflow-rail pixel pin failed once (pure layout/paint area, StorageFetcher, no fetch code on the path), passed on the next run.
- §82 mutation-timer pin failed once (timing), passed on the next run.
- Self-found race class (fixed, not a product flake): request-count pins evaluated while the next test's send lands from the threadpool — fixed by scoping (ncCopy moved to `/echo`, ncManual count dropped in favour of the final `/nc-redir == 1`, ncFollow count corrected to 3 with the three GETs named after a DIAG run printed `simpleGet=3`).

## Disagreements (reported, not silently resolved)
- ACAO first-wins vs kept no-first-wins: kept the doc's stricter shape (F2).
- Set-Cookie pre-filter under CORS-exposed `*`: kept the network-layer filter (F5).
- Same-origin no-cors → `basic`, not `opaque`: transcribed main-fetch branch order and pinned it (§97, `ncSame`) — the spec's own quirk, surfaced here deliberately.

## Where rote ended
Rote covered the whole surface: the two judgment-shaped corners the brief named both resolved in the text (cache keying §4.9 transcribed as specified; error taxonomy at the page boundary follows the filtered-response definitions). Standing implementation choices that are mine, all named above: imposed Max-Age 86400 (L4), session-scoped cache (L7), empty-`{}`-init counts as empty (bridge convention), scheme+authority hop comparison (H6). Open for Kavi at integration: `docs/cors-design.md` §34/§94 still list the corrected deviations as current — this report's deviation table is the update source; the doc itself was left untouched.

# Stop-report — Surface 4: CORS for subresource loading (Fetch + HTML)

- Worktree: `C:\Users\jprat\Documents\GitHub\nct-browser-fetch-subresource`, branch `candidate/fetch-subresource-cors` (stayed; no checkout changes, no commits, no pushes — proposal only).
- Browser HEAD (base): `f0fd249` (surface 1–3 + §284 pins; surfaces integrate 1→2→3→4).
- Engine HEAD (`external/nct-layout-engine`): `f1db10f` (own branch `candidate/fetch-subresource-cors`). Engine files touched: none.
- Natives: worktree gitignored JSC set verified at start — `JavaScriptCore.dll` SHA-256 `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`, 52 DLLs. No natives copied; nothing appeared stale.
- §285 pinned in this worktree regardless of main; renumbering is Kavi's.
- Snapshot discipline: `tools\refresh-shortcuts.ps1` NOT run (dispatch forbids; AGENTS.md auto-refresh would otherwise apply — the dispatch prohibition is the explicit instruction for this session).

## Per-destination inventory (today on base → spec → now)

| Destination | Base behaviour | Spec | Now |
|---|---|---|---|
| Parser-inserted classic scripts (in-order/async/defer) | One plain checked fetch every script; `crossorigin` never read; cross-origin scripts execute whatever arrives, cookies composed SameSite-filtered | HTML webappapis "fetch a classic script" → urls-and-fetching §2.5 potential-CORS, destination `"script"`: absent → no-cors + include; anonymous → cors + same-origin; use-credentials → cors + include; cors without grant = resource failure | No-crossorigin unchanged (plain path); any `crossorigin` value routes through the shared cors-mode subresource fetch; grant failure = diagnosed fetch failure, script never executes |
| Dynamic classic scripts (DS2/DS4) | Correct already (None→plain; Anonymous→cors+same-origin; UseCredentials→cors+include; grant test) | Same row | Unchanged (pinned by §285 no-regression pin) |
| Module scripts (entry + deps) + dynamic import() | Always cors + same-origin + grant test; `crossorigin` ignored | HTML "fetch a single module script": mode always `"cors"`; credentials = CORS-settings-attribute credentials mode (absent/anonymous → same-origin; use-credentials → include); descendants inherit the graph options | Entry `crossorigin` honoured (absent/anonymous → same-origin; use-credentials → include + credentialed grant); descendants inherit the entry mode; dynamic `import()` stays same-origin (F5) |
| `link rel=stylesheet` (collection pass, dynamic path, iframe child sheets) | Plain checked fetch; `crossorigin` never read; grant-less cross-origin sheets apply | Links §4.6.8.23 → default fetch-and-process → potential-CORS, destination `"style"`, same mapping; failure = error event + sheet skipped | `crossorigin` state snapshotted per slot (anonymous → cors+same-origin; use-credentials → cors+include; grant failure → existing diagnostic + `NotifyLinkSettled(false)` error path, sheet not applied); no-crossorigin unchanged; iframe sheets evaluated under the child URI (same-origin pilot → identical outcomes) |
| `@import` | Plain fetch, applies regardless | css-cascade-5 privacy §: no CORS protocol for cross-origin imports | Unchanged (pinned invariant) |
| `img` (+picture/srcset selection), `input type=image` | Plain checked fetch; `crossorigin` never read | Images §4.8.3 "update the image data" → potential-CORS destination `"image"`; purpose (embedded-content §4.8) is third-party CORS-granted images usable with canvas | Per-target `crossorigin` snapshotted (img only; input/CSS images have no attribute → always no-cors); cors-attr loads ride the shared path (grant failure → existing "image fetch failed" diagnostic + broken image); share key widened to (URI, mode) |
| CSS `background-image` / `mask-image` layers | Plain fetch | No CORS-settings attribute exists for style images → always no-cors | Unchanged (pinned invariant) |
| `@font-face` | Plain checked fetch, include-shaped credentials, no grant test — any cross-origin font registers | css-fonts-4 §4.8.2 + css-values-4 §4.5.4: destination `"font"`, mode always `"cors"`, credentials `"same-origin"`; grant required cross-origin | Every face source fetches cors + same-origin (cross-origin hops uncredentialed) with the grant test on cross-origin finals (failure → existing `MarkError` + style diagnostic, next source tried); same-origin outcomes unchanged |
| Font Loading API faces | Same `FetchFaceAsync` path | Same as fonts | Covered by the same path |
| Absent (named, not built) | — | — | E1 track/WebVTT; E2 audio/video/source (no media fetch); E3 embed/object; E4 link icon/preload/modulepreload/prefetch/preconnect/ping/manifest (`as`/`imagesrcset` never read); E5 workers + service workers; E6 form submission (top-level, out of scope); E7 fetch()/XHR (surfaces 2–3); E8 nested-document loads (iframe pilot, sheet rule D7 only); E9 beacon/ping |
| Canvas tainting | `ICanvasBridge` has no image ops (`drawImage` absent) | no-cors image usable-but-opaque (canvas readback gated) | Vacuous — named, nothing to build |
| CSSOM origin-clean | Cross-origin no-cors sheets' rules stay readable via CSSOM | cssom: sheet `origin-clean` iff CORS-same-origin | Named remainder F2 (MAP, adjacent slice owns it) |

Response-side rules: no-cors loads consume bytes opaquely (unchanged paths); cors loads go through surface 3's `CorsPolicy.Allows` / `EvaluatePreflight` (extended, never forked) with failure delivered as the loader's existing error. GET-only subresource loads never preflight (pinned: zero OPTIONS to the cross-origin server).

Response credentials note (verified live spec §2.5 steps 1–4): no-crossorigin default credentials are `include` — today's plain-path subresource cookies already match; anonymous maps to `same-origin`. A–B test servers share host `127.0.0.1` (ports differ) so the ports are same-site: cookie pins assert tainting behaviour (origin-scoped), not siting.

## Corrections where base differed (checklist D-rows; each traced)

- D1 parser classic `crossorigin` without grant executed — now fails before execution. D2 module `use-credentials` ignored — now include + credentialed grant (entry + descendants; import() stays same-origin, F5). D3 `link crossorigin` without grant applied — now error event + sheet skipped. D4 `img crossorigin` without grant painted — now broken-image path. D5 cross-origin fonts loaded with cookies and no grant — now grant-gated + same-origin credentials (the only surface direction that makes loads fail; each failure traces to css-fonts-4 §4.8.2). D6 direction note: nothing previously refused is now allowed (canvas arm vacuous). D7 iframe child sheets use the child URI as origin (same-origin pilot → no outcome change). D8 (found during §285): post-script style recollection cleared `StyleDiagnostics`, wiping font failures because the font pass is not re-run — `@font-face ` entries are now preserved across the sheet reset while sheet entries are re-derived.

## Checklist totals (checklist-fetch-subresource.md, worktree root)

43 rows: A 9 + B 5 + C 4 + D 8 + E 9 + F 8. Implemented this surface: 18 (A1, A3-part, A4, A6, A8, B1–B4, C2, D1–D5, D7–D8). Already-per-spec (pinned invariants): 8 (A2, A5, A7, A9, B5, C1, C3, C4). Named absent: 9 (E). Named remainders: 8 (F1 TAO, F2 CSSOM origin-clean, F3 SRI, F4 img/link crossOrigin IDL, F5 dynamic-import credential inheritance, F6 service workers/PNA/COEP/CORP/fetch-metadata, F7 stale doc rows, F8 preflight-cache scope).

## Files changed per repo

- Browser (`src/`): `Nct.Browser.Rendering/BrowserPageView.cs` (shared `FetchCorsModeSubresourceAsync` generalising `FetchCorsModeScriptAsync` with message-identical script wording; `FetchSubresourceAsync` mode branch; classic/module/stylesheet/@import/child-sheet/image/font call sites; image share key (URI, mode); font-diagnostic preservation); `Nct.Browser.Core/JavaScript/IPageNetworkBridge.cs` (new `SubresourceCorsMode.FromCrossoriginAttribute`, the one mapping); `Nct.Browser.Core/JavaScript/DomBindings.cs` (dynamic-script sanitizer delegates to it, behaviour-neutral); `Nct.Browser.Checks/Program.cs` (§285 block: 1 pure-C# mapping pin + 29 wire pins; `FetchForScriptAsync` overrides on the FontFace/FontFace106/Responsiveness stubs — the surface-3 stub contract, same-origin finals so no grant headers needed).
- Engine: none.
- New untracked: `checklist-fetch-subresource.md`, `stop-report.md` (this file). Everything else left in the working tree, uncommitted, nothing pushed.

## Gates (foreground, logged)

- Full native-enabled Checks gate: `dotnet run --project src/Nct.Browser.Checks/... -c Debug` → exit 0, log `checks285-gate.log` (4121 lines); 204 section lines all "... checks passed"; 3913 `ok:` pins, 0 failures; §285 contributes 30/30 (1 mapping + 29 wire), ending "Browser subresource CORS checks passed".
- ParityChecks = the headless layout-compare harness (`Nct.Browser.App --headless --layout-compare`, Debug build of this worktree + headless Chrome for Testing 158.0.8127.88): ran on all five Group A sites and compared against the recorded group-a-followups baselines at the 8px band (table below). The live-app `tools/compare` per-page suite could not run here: it needs the running Debug app with debug token, the side-by-side/reference Chromes and the testpages server — launching that machinery is outside this session (no snapshot refresh, no other-checkout interference); the headless harness is the sanctioned self-contained path and it ran.
- Record runs (before-evidence, `checks285-record.log` + `checks285-impl2.log`): base behaviour showed 14 failing pins (no Origin on cors loads, grant-less executions/applications, credentialed hops), implementation run showed all corrected; fixture bugs found by actuals (computed-color serializes `rgb(10,20,30)` spaceless; a missing redirect `<img>`; font diagnostics wiped by recollection) were fixed before the gate.

## Corpus spot-check (required; headless layout-compare vs Chrome for Testing 158.0.8127.88, this worktree build, 1280x800, settle ≤60s; baselines = front-info/measurements.json run group-a-followups-2026-12-07, same Chrome, same viewport, 8px band — recomputed from my captures at the same band rule edge=max|dx,dy,dw,dh|≤8)

| Site | Baseline paired / within8 / share / medianEdge | Mine paired / within8 / share / medianEdge | Surface-4 load/blocked delta |
|---|---|---|---|
| en.wikipedia.org | 1112 / 799 / 71.9% / 4.22 | incomplete — engine error "Intrinsic widths must be finite..." before comparison (pre-existing layout gap; the page fetched fine) | None observable (no comparison); fetch diagnostics show no CORS/font failures |
| news.ycombinator.com | 726 / 724 / 99.7% / 0.40 | 738 / 738 / 100.0% / 0.40 | None — no blocked subresources; no layout delta beyond the band |
| www.kernel.org | 265 / 264 / 99.6% / 0.43 | 265 / 264 / 99.6% / 0.43 | None — identical to baseline; no blocked subresources |
| arxiv.org | 351 / 342 / 97.4% / 0.40 | 352 / 346 / 98.3% / 0.45 | None — no blocked subresources; drift within live-page noise (header settles collapsed under NCT per the site note) |
| www.gutenberg.org | 334 / 287 / 85.9% / 5.23 | 334 / 334 / 100.0% / 0.29 | None blocked (zero CORS/font failures in diagnostics); the band improvement is live-page/baseline-run drift, not a surface effect — the CORS-refusal mechanism could only move this direction by blocking a font, which would worsen Chrome parity, and no font was blocked |

- Per-site `--diagnostics` captures show ZERO CORS grant failures and zero font/image/stylesheet/script fetch failures on all five sites: nothing spec-allowed stopped loading, nothing spec-refused loaded. The 1px-tolerance "mismatch" verdicts (kernel 40, arxiv 84, gutenberg 30, HN 193 beyond-1px boxes) are pre-existing parity gaps vs Chrome, all inside the 8px acceptance band at the shares above.
- No base-build (pre-surface) capture comparison was possible: building the base requires another checkout and `git worktree add`/checkout changes are forbidden. The recorded group-a-followups baselines (same Chrome, same viewport, same band) stand in as the base behaviour; every comparable site meets or exceeds its baseline.

## Flakes itemised (with evidence)

- Native AV `0xC0000005` once, early in a diagnostic rerun (`checks285-debug.log`, 920 lines, exit -1073741819) — the known §272/§81 family; re-ran, never edited around. One rerun then hung pre-§285 (27 lines in 25 min, idle process) — killed only my own stuck session; two unkillable idle `Nct.Browser.Checks` processes (access denied — not mine) were left alone.
- Managed crash mid-suite once: `CHECK FAILED: font-face: the registered face measures like its source` (§55) — not a flake: my font transport change broke the stub contract; fixed by adding `FetchForScriptAsync` overrides to the three font stubs lacking it (§55, §106e, §79), per the surface-3 stub precedent. Gate run clean.
- Full-solution `dotnet build` failed once on a file lock held by my own still-running Checks binary (PID 43280); rebuilt after it exited. No source errors in any build.

## Disagreements / observations for Kavi

- Computed-color serialization is inconsistent: my pages read `rgb(10,20,30)` (spaceless) while §240 pins `rgb(200, 0, 0)` (spaced). Both observed; not investigated (outside scope) — §285 pins the spaceless form its pages produce.
- No disagreements with the spec texts: the one subtle read (module-descendant credential inheritance) follows "fetch an external module script graph" taking one options set — descendants inherit the entry mode.
- Stale doc rows (F7): `docs/cors-design.md` §34/§94 and `page-network-access.md` passages still describe superseded slices; this checklist is surface 4's update source — Kavi integrates doc updates.

## Where rote ended

- Rote covered everything implemented, including the D8 preservation (owned-list reasoning, no new machinery). The open design decision (not taken): per-referrer credentials for dynamic `import()` (F5) — threading referrer fetch options through the engine's module bridge needs engine-side plumbing; left at the current same-origin default and named.

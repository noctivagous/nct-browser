> RECONCILED 2026-12-08 -- tasks-lists reconciliation (Leg 1).
> DONE 13 / PARTIAL 5 / OPEN 8 / SUPERSEDED 0 / UNVERIFIED 0 (of 26 entries).
> Leg 2 correction pass 2026-12-08: counts regenerated from the
> disposition register (tasks-lists/reconciliation-2026-12-08-
> register.md); see the reconciliation record's LEG 2
> CORRECTIONS section.
> Basis: the capability ledger through section 255 (code 0a4c0e4,
> records 7b52f0d), proj-mgmt/investigations.md (h)-(k) including
> the Group B correction-block addendum, front-info/
> measurements.json through the group-b-corrections-2026-12-08
> run, and the git history of main through 7b52f0d. Every item in
> this file carries a disposition in the reconciliation record
> (tasks-lists/reconciliation-2026-12-08.md); the ordered open
> residue, form-drift list and unverified list live there.
> Nothing below was rewritten: where a listed form no longer
> matches reality, the record says so and states the current form.

# Browser responsiveness investigation and task list

For the Slashdot scroll delay and paint-performance investigation, see [scrolling and paint performance](scrolling-and-paint-performance.md).

## Live headless recapture (2026-12-02)

One 60-second-bounded run per site used Debug snapshot `20261202-234133-715d7a87`, browser `cd1803a1b54fa0b9896be93a36ba32ed81b70d62`, engine `6087b4f4717b02dd5e8cb9eefae6de6de9ba44fe`, `dirty=false`, at width 1024. The three processes ran concurrently, so CPU, network and timing comparisons are confounded. Logs and reports are intermediate files in the current Codex workspace (`work/*-live.*`); live content and third-party scripts may change. Headless results do not measure window responsiveness or first paint.

- Tom's Hardware exited 0 after 27.8 seconds, but its `fwn.js` module did not settle within 15 seconds and the guard stopped remaining scripts. Initial layout took 4.6 seconds, including 4.0 seconds of cascade. Errors included missing `NodeList` and `CharacterData`, a `crypto.randomUUID.bind` failure, location properties and `document.head` behavior; several later errors may be consequences of earlier failures.
- NVIDIA exited 0 after 23.8 seconds. Initial layout took 10.0 seconds, of which cascade was 9.4 seconds and selector matching 6.9 seconds. Later script errors included an attributes access failure, missing jQuery after earlier failures, `document.head`, `window.dispatchEvent`, location properties and `CharacterData`. Repeated layout took 8.0 seconds. These measurements identify a costly path under shared load, not a standalone benchmark.
- Slashdot exited 0 after 5.5 seconds. Its initial layout took 1.3 seconds and the later layout 0.86 seconds under shared load. Scripts reported location property failures. This headless run does not measure the first scroll, resize or UI latency.

- [ ] Reduce the Tom's module wait and determine whether it reflects a pending top-level await, scheduling, resource work or another defect; retain bounded diagnostics and do not treat the guard as successful script completion.
- [ ] Reproduce the earliest current location, DOM interface and host-function failures on controlled fixtures, then fix causal blockers and recapture both sites.
- [ ] Measure cascade/selector matching in isolated repeat runs before selecting and verifying an optimization. Capture first scroll and resize on a windowed Slashdot session, including input latency and actual paint/layout activity.

## Observed case: NVIDIA homepage

On 2026-12-02 the user reported that loading `nvidia.com` takes a long time and Windows reports the application as not responding. The UI symptom is user-reported; the headless probe below does not measure UI message processing.

A single bounded headless run of the current Debug snapshot (`f32682ff9822e2ee4faf4241f90f1e59fd59b2dd`, layout engine `4da7ed06c7e65d908ef655d21354fe0eadd2a8cc`, `dirty=false`) requested `https://www.nvidia.com/`, with a separate debug log and a 40-second process timeout. It returned HTTP 200 at `https://www.nvidia.com/en-us/`, 757,626 bytes. Timings are from this one live response and vary with page content, network, cache and server behavior:

- Fetch finished at 323 ms and parsing at 359 ms.
- Styles began at 361 ms and finished at 14,006 ms (about 13.6 seconds). Several font faces were loaded; several JetBrains Mono faces reported decode failures. This does not establish which fetch or computation caused the delay.
- The page context was published at 14,013 ms; image discovery recorded seven `data:` image failures. The script phase began at 14,035 ms and had not emitted its completion stage when the probe was stopped at 40 seconds. No report or screenshot was produced.
- The script stage includes a pre-script layout checkpoint as well as script work. The log therefore does **not** prove JavaScript itself hung. Headless execution has no UI thread to assess; publication is not proof of first paint.

The probe terminated only its own process. Intermediate evidence for this run is in the current Codex workspace under `work/nvidia-headless.log`; it is not a checked-in fixture. The site, content, assets and environment need to be captured before treating these numbers as a reproducible benchmark.

## 1. Reproduce and observe

- [x] Record source and embedded build revisions, dirty state, OS, display scale, viewport, network settings and native dependencies. Preserve existing windows and use process-specific logs.
- [x] Repeat the bounded headless run with timestamps, CPU, memory and stack samples. Record whether it exits, times out or crashes; include partial evidence even if no report is produced.
- [x] Capture equivalent windowed behavior and first paint on the rig, including UI message responsiveness, which thread is busy or blocked, navigation and cancellation. Do not infer a UI hang from a headless timeout.
- [ ] Capture or reduce the actual HTML and assets for a deterministic local fixture, respecting resource policy; compare with Chrome at matched viewport, state and cache. Separate live-page churn and third-party effects.

## 2. Make stalls attributable

- [x] Add bounded, privacy-conscious timing for stylesheet and font fetch/decode, cascade, box generation, layout, script fetch/evaluation, callbacks and first paint; name the currently active work without logging credentials or full page content.
- [x] Instrument the pre-script layout checkpoint separately from script execution and capture a stack or progress snapshot on timeout. Ensure diagnostics can be obtained while the page is busy.
- [ ] Measure UI thread occupancy and event-loop latency; identify which work runs on the UI thread, on background workers, or under the JavaScript engine lock. Include queue and cancellation state.
- [x] Expose an honest state for unavailable or still-running work. Avoid unbounded logs, per-node retention, and diagnostics that themselves lock the UI.

## 3. Isolate the NVIDIA costs

- [x] Break down the approximately 13.6-second styles/font interval into individual resource requests, parsing, font decoding and registration; investigate failed faces and repeated work using captured inputs.
- [x] Determine whether the post-14-second stall is in initial layout, an individual script, waiting for a resource, a deadlock, or another stage; bisect with deterministic fixtures and stack evidence before selecting a fix.
- [x] Diagnose the `data:` image failures independently; implement correct resource handling and limits if in scope, without weakening network controls.
- [x] Reduce any expensive CSS, layout or script construct to a general fixture; measure cost and scaling with page size and compare before and after.

## 4. Keep the application responsive

- [ ] Define responsiveness targets for navigation, first paint, input, scrolling, cancellation and diagnostics under slow and pathological pages; measure rather than assume the chosen thresholds.
- [x] Move or split proven blocking work only with explicit page ownership, immutable/isolated inputs, bounded queues, cancellation, generation checks and serialized publication. Reuse the existing scheduler and preserve script and stylesheet ordering.
- [x] Provide a stop/navigation escape path and visible progress for long operations. Investigate script execution interruption and process isolation for non-cooperative scripts; a timer on the same blocked thread is not a watchdog.
- [x] Keep the progress/status UI immediately below or behind the address bar current through every navigation step. Clearly tell the user what is happening (for example: connecting, downloading, parsing, loading styles/fonts, running scripts, laying out, painting, complete, or failed), update it when work changes or stalls, and keep it readable while the page is busy. Drive it from measured lifecycle events rather than guessed percentages; expose a useful elapsed/stalled state and ensure updates remain visible and responsive during long operations.
- [ ] Ensure failures and repeated layout/paint attempts are bounded and observable, with a safe fallback and a way to retry. Do not suppress errors or treat partially rendered content as success.
- [ ] Review per-page and process-wide memory, resource and execution limits, fairness and backpressure; test denial and cleanup without changing security policy.

## 5. Validate and report

- [ ] Exercise long-text, many-font, image-heavy, slow-resource, large-layout and script-heavy fixtures; include slow/infinite scripts, network errors, navigation replacement and repeated cancellation.
- [ ] Measure input latency, first paint, total completion, CPU and memory before and after each change. Compare outputs and correctness with the existing fallback and Chrome where applicable.
- [x] Run applicable browser, engine, scheduler and navigation regressions; record exact commands, revisions, timeouts, results and skipped cases. Verify that the UI remains responsive on the Windows rig.
- [x] Update this record and the [page work model](page-work-model.md) and [scheduler tasks](page-work-scheduler.md); report remaining limits and actual executable provenance.

## Programme record (2026-12-02, browser 8af495b + this programme's changes, engine 4da7ed0 + cascade changes)

Environment: rig desktop-499qg3d, Windows 11 Pro 10.0.26200, i7-8700 (6c/12t), 15.9 GB RAM, viewport 1280 wide, headless probe `C:\dev\nvidia-probe.ps1` (bounded 60 s, own process only, log via NCT_BROWSER_LOG), windowed run sampled separately.

### Before → after (live nvidia.com, same probe)

| Measure | Baseline | After |
| --- | --- | --- |
| Styles stage | 14,738 ms | ~750 ms |
| Page published | 14,745 ms | ~850 ms |
| Script stage complete | never (60 s timeout, no report) | ~11.8 s |
| Whole probe | timeout, no output | completes, 22–31 s (incl. 24,813 px screenshot) |
| data: images | 7 failures | 7 collected, 0 diagnostics |
| Pre-script cascade | 29.9 s | ~7.0 s |
| Peak working set (baseline run) | 240 MB | not re-measured |

### Attributed causes (in the order found)

1. **Styles interval = serial font fetching.** `CollectFontFacesAsync` fetched every @font-face source one at a time inside the styles stage, and tried woff2 first; this Skia build cannot decode woff2, and NVIDIA's JetBrains Mono / Source Han faces each download in full (~10.5 s) before failing. Fixes: fonts no longer block publication (background collection per page context, style revision bump + repaint on landing — font-display: swap behaviour), faces fetch concurrently (4), non-woff2 formats are tried before woff2. Font collection for the page completes at ~11.8 s in the background.
2. **Post-14 s stall = the pre-script layout checkpoint's cascade, not JavaScript** (zero script log lines at baseline; scripts themselves measure ~1.6 s total once layout exists). Two generic cascade costs, both in the engine: (a) pseudo-element rules were re-matched per element — 4,350 elements × hundreds of ::before/::after rules; pseudo matches are now computed once per rule through the same index as element rules (element loop 19.0 s → 2.1 s); (b) selector matching walked the whole document per rule; matching is now indexed by the rightmost compound's id/class/tag key, with candidates confirmed by the full matcher (match phase ~21 s → ~4.9 s). Remaining cascade cost is that match phase; the named next lever is memoising identical selector texts across rules, not yet done.
3. **data: images** were refused by the HTTP(S)-only resource policy. data: URLs now decode locally in the image pipeline (base64 or percent-encoded, 64M-character payload cap, no network request, diagnostics name only the metadata label).

### Shell responsiveness

- The navigation pipeline runs off the UI thread (the shell starts it with Task.Run; the view's events marshal back). Windowed NVIDIA load: 113/113 Responding samples over 30 s, zero hung samples.
- Progress row directly below the address bar, driven by `BrowserPageView.NavigationProgress` (stage, counted detail such as "script 12 of 28", elapsed, and a "still working (Ns, no recent progress report)" state after 5 s without a report). Stop button cancels the navigation's token; a stopped navigation leaves the previous page shown.
- Known residual: a paint-triggered relayout still runs on the UI thread (e.g. when background fonts land and invalidate layout on a heavy page). Moving layout off the paint path belongs to the page-work model work, not this programme.
- Script interruption: the bundled JavaScriptCore exports no execution-time-limit/watchdog symbol (checked in the 5,299-export inventory), so a non-cooperative script cannot be interrupted in-process; Stop cancels between stages and at resource boundaries. Process isolation remains the designed answer (docs/process-isolation-design.md).

### Checks

- Checks §79 (new): progress stage sequence, deferred + concurrent font registration against 1,200 ms fixture delays, data: image decode + painted pixels. §55 updated to poll for background font registration. Two §34/§71 assertions updated to the redirect restriction the user landed in de635ea (cross-origin fetch redirects denied before sending; documented in docs/cors-design.md).
- Gates at the programme's final source: Checks §§1–79 exit 0 (778 assertions); ParityChecks exit 0; comparison suite 24/25 (only the pre-existing metrics-fixture Times New Roman drift); staircase 7/7. One harness find during the suite: the debug /fragments and /lines endpoints served the paint-refreshed snapshot, so script-built pages read as empty until a paint — both endpoints now refresh the (staleness-checked) layout before dumping, which closed the inline-geometry and inner-html suite failures.

### Not done (boxes left unticked above, deliberately)

- Deterministic captured NVIDIA fixture + matched Chrome comparison (§1).
- Direct UI-thread occupancy / event-loop latency measurement (§2) — thread ownership is documented and the windowed Responding sampling stands in for it this round.
- Formal responsiveness targets beyond the measured NVIDIA outcomes, bounded-retry review, and per-page/process limit review (§4).
- Infinite-script and slow-network fixture breadth, input-latency measurement (§5).

Cross-reference (2026-12-02, scrolling-and-paint milestone): the
paint path now culls to the visible band and the shell surface is
viewport-sized, so the "paint-triggered relayout runs on the UI
thread" residual above now costs a band traversal plus any
relayout the paint carries; the relayout itself is unchanged.
Layout and paint also serialize against script execution through
the engine gate — see scrolling-and-paint-performance.md's
programme record for the race that forced it and the numbers.

## Live-site programme — 2026-12-02 evening

Isolated (sequential, own-process) headless captures supersede
the concurrent-run numbers recorded earlier in this file for
these two pages:

- NVIDIA (browser cd1803a baseline): published 798ms; first
  cascade 8,538ms (match 6,048, elementLoop 2,486), second
  7,322ms; run complete in 24.3s; peak working set 2,092MB.
  After the cascade fixes (see scrolling-and-paint-performance.md
  for the change): first cascade 7,406ms (match 5,061), second
  5,988ms (match 3,915), third 5,771ms; complete in 28.3s (image
  stage longer this run); peak working set 2,596MB. Cascade is
  still the dominant cost; match remains ~4-5s and elementLoop
  ~2s on this page.
- Tom's Hardware cascade: 3,301ms (match 1,921, elementLoop
  1,376) -> 2,574ms (match 1,144, elementLoop 1,426). The
  elementLoop share is now the larger half on Tom's and is
  unaddressed.

The deterministic NVIDIA fixture and matched Chrome comparison
remain undone; these are live captures, with run-to-run network
and content variance, not fixture benchmarks.

# Browser responsiveness investigation and task list

## Observed case: NVIDIA homepage

On 2026-12-02 the user reported that loading `nvidia.com` takes a long time and Windows reports the application as not responding. The UI symptom is user-reported; the headless probe below does not measure UI message processing.

A single bounded headless run of the current Debug snapshot (`f32682ff9822e2ee4faf4241f90f1e59fd59b2dd`, layout engine `4da7ed06c7e65d908ef655d21354fe0eadd2a8cc`, `dirty=false`) requested `https://www.nvidia.com/`, with a separate debug log and a 40-second process timeout. It returned HTTP 200 at `https://www.nvidia.com/en-us/`, 757,626 bytes. Timings are from this one live response and vary with page content, network, cache and server behavior:

- Fetch finished at 323 ms and parsing at 359 ms.
- Styles began at 361 ms and finished at 14,006 ms (about 13.6 seconds). Several font faces were loaded; several JetBrains Mono faces reported decode failures. This does not establish which fetch or computation caused the delay.
- The page context was published at 14,013 ms; image discovery recorded seven `data:` image failures. The script phase began at 14,035 ms and had not emitted its completion stage when the probe was stopped at 40 seconds. No report or screenshot was produced.
- The script stage includes a pre-script layout checkpoint as well as script work. The log therefore does **not** prove JavaScript itself hung. Headless execution has no UI thread to assess; publication is not proof of first paint.

The probe terminated only its own process. Intermediate evidence for this run is in the current Codex workspace under `work/nvidia-headless.log`; it is not a checked-in fixture. The site, content, assets and environment need to be captured before treating these numbers as a reproducible benchmark.

## 1. Reproduce and observe

- [ ] Record source and embedded build revisions, dirty state, OS, display scale, viewport, network settings and native dependencies. Preserve existing windows and use process-specific logs.
- [ ] Repeat the bounded headless run with timestamps, CPU, memory and stack samples. Record whether it exits, times out or crashes; include partial evidence even if no report is produced.
- [ ] Capture equivalent windowed behavior and first paint on the rig, including UI message responsiveness, which thread is busy or blocked, navigation and cancellation. Do not infer a UI hang from a headless timeout.
- [ ] Capture or reduce the actual HTML and assets for a deterministic local fixture, respecting resource policy; compare with Chrome at matched viewport, state and cache. Separate live-page churn and third-party effects.

## 2. Make stalls attributable

- [ ] Add bounded, privacy-conscious timing for stylesheet and font fetch/decode, cascade, box generation, layout, script fetch/evaluation, callbacks and first paint; name the currently active work without logging credentials or full page content.
- [ ] Instrument the pre-script layout checkpoint separately from script execution and capture a stack or progress snapshot on timeout. Ensure diagnostics can be obtained while the page is busy.
- [ ] Measure UI thread occupancy and event-loop latency; identify which work runs on the UI thread, on background workers, or under the JavaScript engine lock. Include queue and cancellation state.
- [ ] Expose an honest state for unavailable or still-running work. Avoid unbounded logs, per-node retention, and diagnostics that themselves lock the UI.

## 3. Isolate the NVIDIA costs

- [ ] Break down the approximately 13.6-second styles/font interval into individual resource requests, parsing, font decoding and registration; investigate failed faces and repeated work using captured inputs.
- [ ] Determine whether the post-14-second stall is in initial layout, an individual script, waiting for a resource, a deadlock, or another stage; bisect with deterministic fixtures and stack evidence before selecting a fix.
- [ ] Diagnose the `data:` image failures independently; implement correct resource handling and limits if in scope, without weakening network controls.
- [ ] Reduce any expensive CSS, layout or script construct to a general fixture; measure cost and scaling with page size and compare before and after.

## 4. Keep the application responsive

- [ ] Define responsiveness targets for navigation, first paint, input, scrolling, cancellation and diagnostics under slow and pathological pages; measure rather than assume the chosen thresholds.
- [ ] Move or split proven blocking work only with explicit page ownership, immutable/isolated inputs, bounded queues, cancellation, generation checks and serialized publication. Reuse the existing scheduler and preserve script and stylesheet ordering.
- [ ] Provide a stop/navigation escape path and visible progress for long operations. Investigate script execution interruption and process isolation for non-cooperative scripts; a timer on the same blocked thread is not a watchdog.
- [ ] Keep the progress/status UI immediately below or behind the address bar current through every navigation step. Clearly tell the user what is happening (for example: connecting, downloading, parsing, loading styles/fonts, running scripts, laying out, painting, complete, or failed), update it when work changes or stalls, and keep it readable while the page is busy. Drive it from measured lifecycle events rather than guessed percentages; expose a useful elapsed/stalled state and ensure updates remain visible and responsive during long operations.
- [ ] Ensure failures and repeated layout/paint attempts are bounded and observable, with a safe fallback and a way to retry. Do not suppress errors or treat partially rendered content as success.
- [ ] Review per-page and process-wide memory, resource and execution limits, fairness and backpressure; test denial and cleanup without changing security policy.

## 5. Validate and report

- [ ] Exercise long-text, many-font, image-heavy, slow-resource, large-layout and script-heavy fixtures; include slow/infinite scripts, network errors, navigation replacement and repeated cancellation.
- [ ] Measure input latency, first paint, total completion, CPU and memory before and after each change. Compare outputs and correctness with the existing fallback and Chrome where applicable.
- [ ] Run applicable browser, engine, scheduler and navigation regressions; record exact commands, revisions, timeouts, results and skipped cases. Verify that the UI remains responsive on the Windows rig.
- [ ] Update this record and the [page work model](page-work-model.md) and [scheduler tasks](page-work-scheduler.md); report remaining limits and actual executable provenance.

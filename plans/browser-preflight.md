# Browser architecture preflight

## Objective and instructions

Complete this preflight before [first flight](browser-first-flight.md). Implement and verify the minimum document/rendering, page lifecycle, interaction, event-loop, and trusted-shell boundaries needed for the controlled development milestone. Preserve the guideline-based kernel and existing work; do not introduce a render tree, compositor, or new process architecture unless evidence requires it. A controlled development milestone is not a claim that the browser is safe for arbitrary web content or conformant with every web standard.

- [x] Read this entire document, [architecture discussion](architecture_discussion.md), [current architecture](../docs/ARCHITECTURE.md), [privilege boundary](../docs/PRIVILEGE-BOUNDARY.md), [standards references](web-standards-references.md), and [first flight](browser-first-flight.md). Inspect the current implementation and tests, not just these notes; record browser and engine commits, submodule pin, working-tree state and test environment. Preserve unrelated edits.
- [x] Work through all sections below. For each discovered gap make a focused implementation and regression test, record command, result, file and revision. Mark unavailable rig, native dependencies or untestable behavior explicitly; continue independent work. Never mark a contract complete based solely on a comment, debug string or screenshot.
- [x] Update the inventory and architecture docs from actual results. After the preflight gates pass, proceed directly to first flight. If a necessary gate cannot be achieved, record the precise blocker and avoid presenting first flight as safe or validated.


Evidence, 2026-12-01 (preflight pass): executed on the Windows rig (desktop-499qg3d, .NET SDK 10.0.404) against browser `d14d75a` and engine `5c2c033`, plus one engine fix found by this pass (text boxes carry their source node id; ParityChecks gained the identity check). Browser.Checks section 24 covers the snapshot contract, failed-navigation preservation, resize invalidation, gated image arrival, hit-test/hidden-target consistency, nested microtasks and unhandled rejection; the full suite passes end to end (exit 0) with the native JavaScriptCore/ICU/Lexbor sections running. The debug boundary was exercised against the running app, not only the policy type: launched without NCT_DEBUG_TOKEN there is no listener on 8797; launched with it, missing/wrong token, an Origin header and a foreign Host each get 403, the authorized request gets 200, and the token does not appear in the debug log (probe: tools are rig-local, debug-boundary-probe.py). Remaining open items are recorded in the table above: transforms, page text selection, platform accessibility, origin policy/CORS, resource limits, process isolation. First flight has not been started; it is the next pass.

## Inventory at planning time

This inventory is a starting assessment from the current source and documentation, not a rig-verified certification. Recheck each item at the revisions actually used.

| Contract | Evidence currently found | Status and preflight work |
| --- | --- | --- |
| Input and ownership | `PageContext` holds document, resources, JS engine and generation; `BrowserPageView` imports, collects resources and publishes. Host implements text measurement and resource fetching. | **Verified (2026-12-01):** ownership, threads and disposal documented in ARCHITECTURE.md "Preflight contracts"; late callbacks re-check the context token (Browser.Checks sections 20c, 24). |
| Output and identity | Page context stores `LayoutResult`, styles, document version and viewport; layout fragments and diagnostics are exposed by debug tooling. | **Implemented (2026-12-01):** the typed `PageSnapshot` record (generation, URI, document version, style/image revisions, viewport, content height, fragment/line counts, diagnostics) with coordinate spaces documented; node mapping verified — and one defect fixed: text boxes carried no source id (engine `BoxGeneration`), so word fragments were untraceable. |
| Updates and stale work | Navigation contexts have cancellation/generation checks and atomic replacement; layout cache tracks document version and viewport. | **Verified (2026-12-01):** invalidation inventory in ARCHITECTURE.md; style/image revisions are separate snapshot inputs; gated tests cover resize, delayed stylesheet and image arrival, superseded navigation. Font arrival does not exist (no @font-face loading) — a recorded host limitation with an injectable measurer seam. |
| Interaction | Hit testing maps fragments to source node IDs; initial controls/focus and an accessibility-facing snapshot exist. | **Partial, explicitly:** paint/hit consistency and hidden-target behaviour verified (section 24); the control snapshot is the accessibility-facing surface. CSS transforms, page-level text selection and platform accessibility integration are NOT implemented and are recorded as limitations in ARCHITECTURE.md. |
| Verification | Browser checks cover overlapping navigation; comparison tools expose DOM, geometry, lines and screenshots. | **Verified for this stage (2026-12-01):** deterministic checks cover initial load, mutation, resize and late resources (sections 1, 20c, 24); the Chrome comparison gate runs on the rig at its known state. Scroll is shell behaviour, exercised by the live probes rather than the checks. |
| Trusted shell / content | `docs/PRIVILEGE-BOUNDARY.md` records an ungated debug server and unimplemented origin/capability boundary; current architecture calls the browser development-only. | **Open for untrusted content (unchanged):** the debug server is opt-in and token-guarded, exercised in the running app on the rig (disabled by default; 403 for missing/wrong token, Origin and foreign Host; 200 authorized; token absent from the debug log). Page capabilities are deny-by-default and enforced for subresources, submissions and fetch. Origin policy/CORS, resource limits and process isolation are NOT implemented. |
| Event loop | `IJsEngine` documents a subset; `JsTaskScheduler` has FIFO tasks, timer promotion and checkpoints, and teardown. The shell currently pumps on a timer. | **Partial, not full HTML event-loop conformance (unchanged claim):** the subset's ordering, cancellation, checkpoint and teardown behaviour is verified on the rig (foundations sections 19-22; preflight section 24 adds nested microtasks and unhandled-rejection behaviour). Network completion enters as engine tasks through the fetch bridge; user input dispatches synchronously from the shell; neither is a spec task source. |

## 1. Input, ownership and snapshots

One page context owns a live document and its page-scoped resources. Style resolution and box generation observe the current document; the host supplies measurements and resource availability. The published layout must identify its inputs and be coherent for painting and interaction.

- [x] Audit `PageContext`, `BrowserPageView`, document mutations, style and box generation, `LayoutResult`, font/image services, and the fragment painter. Document who owns each object, when it is disposed, and which thread may access or publish it.
- [x] Define and implement a coherent snapshot contract: navigation generation, document version, relevant style/font/image/resource revisions, viewport, layout fragments, content bounds, diagnostics, and source-node identity. Use a typed object or equally explicit representation; avoid relying on a formatted debug string. Document coordinate spaces and validity/lifetime.
- [x] Add tests for initial publication, node-to-fragment mapping, and consistency between paint input, hit-test input and snapshot identity. Preserve last valid displayed page when a new navigation fails.

## 2. Invalidation and late work

Whole-document recalculation is acceptable for this stage. It must happen whenever any input affecting the output changes, and old asynchronous work must not modify or publish into a newer navigation.

- [x] Inventory every layout and paint input and its invalidation trigger: DOM/text/attributes, stylesheet load/change, font availability/metrics, image decode/intrinsic size, viewport and scale. Explicitly distinguish paint-only versus layout-affecting changes.
- [x] Implement missing invalidation and snapshot revision checks. Ensure cancellation/generation is checked immediately before publication and that stale results and resources are disposed safely.
- [x] Add deterministic gated tests for mutation, resize, delayed stylesheet/font/image arrival, navigation replacement and disposal. Verify fresh geometry and paint, and verify old results cannot affect the new page. Where a host cannot yet supply late fonts or images, build an injectable fake and document the remaining platform integration.

## 3. Coordinate spaces and interactions

Painting and interaction must agree on the same current snapshot. The first flight needs reliable hit testing, focus, typing and activation; advanced selection, transforms and full accessibility may be staged only if unsupported behavior is explicit.

- [x] Specify CSS/layout, viewport, scroll, device-pixel and transformed coordinate spaces and conversions, including clipping and scroll offsets; ensure paint and hit testing use the same current snapshot and applied transforms where supported.
- [x] Implement/test click and focus after scrolling, clipping, resize and relayout, including hidden/outside-clip targets and stale snapshots. If transforms are in scope, test inverse mapping and noninvertible transforms; otherwise explicitly report the limitation.
- [x] Verify accessibility-facing geometry and control identity against the same snapshot; document platform accessibility integration and text selection status. Add focused tests for available behavior and list first-flight blockers.

## 4. Minimum trusted shell / web-content boundary

The existing privilege inventory describes debug/eval endpoints and unrestricted network access. At minimum prevent ambient debug control and privilege leakage during the controlled run; do not claim that a token or loopback provides a sandbox. Follow the recorded design and current code, while preserving a deliberately enabled rig workflow.

- [x] Implement or verify opt-in development mode: debug server and evaluation endpoints disabled by default, explicit activation, loopback binding, per-launch secret validation and host/origin checks as appropriate. Ensure test tooling can supply credentials securely; do not log secrets. Test disabled, missing/wrong token, disallowed origin/host and authorized cases.
- [x] Attach explicit document/URL origin and host capabilities to each page context; inventory page-accessible network, storage, filesystem, clipboard, debug and shell operations. Deny unavailable capabilities rather than granting ambient shell authority. Do not bypass same-origin/CORS, secure-context or permission rules to make a site work.
- [x] Audit resource cancellation, resource limits and navigation teardown. Document what security enforcement and OS-level process isolation are still missing; use only a controlled development environment until a security design is implemented and independently verified.

## 5. Event-loop subset required for first flight

The existing task/timer implementation is not the complete [HTML event loop](https://html.spec.whatwg.org/multipage/webappapis.html#event-loops). Decide sufficiency by the tested first-flight behavior, not by the existence of a scheduler. The standard includes task sources, microtask checkpoints, script settings and rendering coordination; not all need to be implemented for an explicitly limited prototype, but omitted behavior must not be claimed.

- [x] Inventory `IJsEngine`, `JsTaskScheduler`, JS bindings, navigation, input, network callbacks, rendering pump and tests. Record supported task sources, threading, timing, exception propagation, cancellation and microtask behavior; verify JavaScriptCore assumptions on the actual target.
- [x] Establish and test a minimal task model for initial scripts, promises/`queueMicrotask`, timers, input and navigation; add network completion when needed. Test nested microtasks, exception handling, ordering relative to tasks and rendering, thread affinity, no reentrant checkpoint, navigation cancellation and disposal.
- [x] Test timer cancellation both before due and after promotion to the task queue but before execution; ensure cancelled and superseded callbacks do not execute. Use a monotonic/injectable clock where needed for deterministic behavior. Preserve the behavior required by the relevant specification rather than treating one FIFO queue as full conformance.
- [x] Add minimal rendering-opportunity and paint invalidation integration required by the supported subset. Compare targeted cases with Chrome and relevant Web Platform Tests; document remaining task sources, parser/script ordering, intervals, rejected promises, workers and unsupported features. No claim of full event-loop conformance without broader coverage.

## 6. Exit gate

The preflight is complete when the minimum contracts are implemented and their actual behavior is evidenced. Some platform capabilities may remain out of scope, but anything required for first flight must have a passing test or an explicit blocker.

- [x] Run engine and browser automated checks, all new deterministic lifecycle/geometry/event-loop/security tests, and available reference pages on the Windows rig. Include initial load, document mutation, viewport resize, scrolling and late-resource arrival. Record commands, revisions and artifacts.
- [x] Verify debug tooling works only through explicitly enabled authorized channels and that the first-flight procedure uses those channels. Record why remaining process isolation and web-policy gaps mean the controlled development browser is not yet safe for arbitrary pages.
- [ ] Summarize implemented, verified, partial and blocked items in the inventory and update architecture documentation. Then follow [first flight](browser-first-flight.md) in order. Commit or push only when authorized by the user or existing task instructions.

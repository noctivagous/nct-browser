# Browser architecture preflight

## Objective and instructions

Complete this preflight before [first flight](browser-first-flight.md). Implement and verify the minimum document/rendering, page lifecycle, interaction, event-loop, and trusted-shell boundaries needed for the controlled development milestone. Preserve the guideline-based kernel and existing work; do not introduce a render tree, compositor, or new process architecture unless evidence requires it. A controlled development milestone is not a claim that the browser is safe for arbitrary web content or conformant with every web standard.

- [ ] Read this entire document, [architecture discussion](architecture_discussion.md), [current architecture](../docs/ARCHITECTURE.md), [privilege boundary](../docs/PRIVILEGE-BOUNDARY.md), [standards references](web-standards-references.md), and [first flight](browser-first-flight.md). Inspect the current implementation and tests, not just these notes; record browser and engine commits, submodule pin, working-tree state and test environment. Preserve unrelated edits.
- [ ] Work through all sections below. For each discovered gap make a focused implementation and regression test, record command, result, file and revision. Mark unavailable rig, native dependencies or untestable behavior explicitly; continue independent work. Never mark a contract complete based solely on a comment, debug string or screenshot.
- [ ] Update the inventory and architecture docs from actual results. After the preflight gates pass, proceed directly to first flight. If a necessary gate cannot be achieved, record the precise blocker and avoid presenting first flight as safe or validated.

## Inventory at planning time

This inventory is a starting assessment from the current source and documentation, not a rig-verified certification. Recheck each item at the revisions actually used.

| Contract | Evidence currently found | Status and preflight work |
| --- | --- | --- |
| Input and ownership | `PageContext` holds document, resources, JS engine and generation; `BrowserPageView` imports, collects resources and publishes. Host implements text measurement and resource fetching. | **Partial:** verify current document/style/box inputs and ownership across publication, teardown and late callbacks. |
| Output and identity | Page context stores `LayoutResult`, styles, document version and viewport; layout fragments and diagnostics are exposed by debug tooling. | **Partial:** turn informal fields/debug text into a documented contract identifying generation, document/style/resource versions, viewport, fragments, content bounds, diagnostics, coordinate spaces and node mapping. Verify what is actually supported. |
| Updates and stale work | Navigation contexts have cancellation/generation checks and atomic replacement; layout cache tracks document version and viewport. | **Partial:** audit and implement invalidation for stylesheet, image and font changes independently of document version. Verify resize, late arrival, superseded navigation and old callbacks. |
| Interaction | Hit testing maps fragments to source node IDs; initial controls/focus and an accessibility-facing snapshot exist. | **Partial:** verify coordinate and lifetime consistency across paint, clip, scroll, hit test, transforms, selection and accessibility; implement the subset needed for the first flight and diagnose unsupported cases. |
| Verification | Browser checks cover overlapping navigation; comparison tools expose DOM, geometry, lines and screenshots. | **Partial:** add deterministic reference fixtures covering initial load, mutation, resize, scroll and late resources. A Windows/Chrome rig run remains environment-dependent. |
| Trusted shell / content | `docs/PRIVILEGE-BOUNDARY.md` records an ungated debug server and unimplemented origin/capability boundary; current architecture calls the browser development-only. | **Open for untrusted content:** implement the minimum controls below and explicitly retain the limitation until origin policies and sandbox/isolation are actually implemented and validated. |
| Event loop | `IJsEngine` documents a subset; `JsTaskScheduler` has FIFO tasks, timer promotion and checkpoints, and teardown. The shell currently pumps on a timer. | **Partial, not full HTML event-loop conformance:** network and user-input task sources are documented as absent. Verify ordering, cancellation, JS/native checkpoint behavior, rendering opportunities and thread ownership. |

## 1. Input, ownership and snapshots

One page context owns a live document and its page-scoped resources. Style resolution and box generation observe the current document; the host supplies measurements and resource availability. The published layout must identify its inputs and be coherent for painting and interaction.

- [ ] Audit `PageContext`, `BrowserPageView`, document mutations, style and box generation, `LayoutResult`, font/image services, and the fragment painter. Document who owns each object, when it is disposed, and which thread may access or publish it.
- [ ] Define and implement a coherent snapshot contract: navigation generation, document version, relevant style/font/image/resource revisions, viewport, layout fragments, content bounds, diagnostics, and source-node identity. Use a typed object or equally explicit representation; avoid relying on a formatted debug string. Document coordinate spaces and validity/lifetime.
- [ ] Add tests for initial publication, node-to-fragment mapping, and consistency between paint input, hit-test input and snapshot identity. Preserve last valid displayed page when a new navigation fails.

## 2. Invalidation and late work

Whole-document recalculation is acceptable for this stage. It must happen whenever any input affecting the output changes, and old asynchronous work must not modify or publish into a newer navigation.

- [ ] Inventory every layout and paint input and its invalidation trigger: DOM/text/attributes, stylesheet load/change, font availability/metrics, image decode/intrinsic size, viewport and scale. Explicitly distinguish paint-only versus layout-affecting changes.
- [ ] Implement missing invalidation and snapshot revision checks. Ensure cancellation/generation is checked immediately before publication and that stale results and resources are disposed safely.
- [ ] Add deterministic gated tests for mutation, resize, delayed stylesheet/font/image arrival, navigation replacement and disposal. Verify fresh geometry and paint, and verify old results cannot affect the new page. Where a host cannot yet supply late fonts or images, build an injectable fake and document the remaining platform integration.

## 3. Coordinate spaces and interactions

Painting and interaction must agree on the same current snapshot. The first flight needs reliable hit testing, focus, typing and activation; advanced selection, transforms and full accessibility may be staged only if unsupported behavior is explicit.

- [ ] Specify CSS/layout, viewport, scroll, device-pixel and transformed coordinate spaces and conversions, including clipping and scroll offsets; ensure paint and hit testing use the same current snapshot and applied transforms where supported.
- [ ] Implement/test click and focus after scrolling, clipping, resize and relayout, including hidden/outside-clip targets and stale snapshots. If transforms are in scope, test inverse mapping and noninvertible transforms; otherwise explicitly report the limitation.
- [ ] Verify accessibility-facing geometry and control identity against the same snapshot; document platform accessibility integration and text selection status. Add focused tests for available behavior and list first-flight blockers.

## 4. Minimum trusted shell / web-content boundary

The existing privilege inventory describes debug/eval endpoints and unrestricted network access. At minimum prevent ambient debug control and privilege leakage during the controlled run; do not claim that a token or loopback provides a sandbox. Follow the recorded design and current code, while preserving a deliberately enabled rig workflow.

- [ ] Implement or verify opt-in development mode: debug server and evaluation endpoints disabled by default, explicit activation, loopback binding, per-launch secret validation and host/origin checks as appropriate. Ensure test tooling can supply credentials securely; do not log secrets. Test disabled, missing/wrong token, disallowed origin/host and authorized cases.
- [ ] Attach explicit document/URL origin and host capabilities to each page context; inventory page-accessible network, storage, filesystem, clipboard, debug and shell operations. Deny unavailable capabilities rather than granting ambient shell authority. Do not bypass same-origin/CORS, secure-context or permission rules to make a site work.
- [ ] Audit resource cancellation, resource limits and navigation teardown. Document what security enforcement and OS-level process isolation are still missing; use only a controlled development environment until a security design is implemented and independently verified.

## 5. Event-loop subset required for first flight

The existing task/timer implementation is not the complete [HTML event loop](https://html.spec.whatwg.org/multipage/webappapis.html#event-loops). Decide sufficiency by the tested first-flight behavior, not by the existence of a scheduler. The standard includes task sources, microtask checkpoints, script settings and rendering coordination; not all need to be implemented for an explicitly limited prototype, but omitted behavior must not be claimed.

- [ ] Inventory `IJsEngine`, `JsTaskScheduler`, JS bindings, navigation, input, network callbacks, rendering pump and tests. Record supported task sources, threading, timing, exception propagation, cancellation and microtask behavior; verify JavaScriptCore assumptions on the actual target.
- [ ] Establish and test a minimal task model for initial scripts, promises/`queueMicrotask`, timers, input and navigation; add network completion when needed. Test nested microtasks, exception handling, ordering relative to tasks and rendering, thread affinity, no reentrant checkpoint, navigation cancellation and disposal.
- [ ] Test timer cancellation both before due and after promotion to the task queue but before execution; ensure cancelled and superseded callbacks do not execute. Use a monotonic/injectable clock where needed for deterministic behavior. Preserve the behavior required by the relevant specification rather than treating one FIFO queue as full conformance.
- [ ] Add minimal rendering-opportunity and paint invalidation integration required by the supported subset. Compare targeted cases with Chrome and relevant Web Platform Tests; document remaining task sources, parser/script ordering, intervals, rejected promises, workers and unsupported features. No claim of full event-loop conformance without broader coverage.

## 6. Exit gate

The preflight is complete when the minimum contracts are implemented and their actual behavior is evidenced. Some platform capabilities may remain out of scope, but anything required for first flight must have a passing test or an explicit blocker.

- [ ] Run engine and browser automated checks, all new deterministic lifecycle/geometry/event-loop/security tests, and available reference pages on the Windows rig. Include initial load, document mutation, viewport resize, scrolling and late-resource arrival. Record commands, revisions and artifacts.
- [ ] Verify debug tooling works only through explicitly enabled authorized channels and that the first-flight procedure uses those channels. Record why remaining process isolation and web-policy gaps mean the controlled development browser is not yet safe for arbitrary pages.
- [ ] Summarize implemented, verified, partial and blocked items in the inventory and update architecture documentation. Then follow [first flight](browser-first-flight.md) in order. Commit or push only when authorized by the user or existing task instructions.

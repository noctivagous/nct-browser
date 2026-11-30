# Browser architecture discussion

## Purpose and status

This is a discussion of the essential responsibilities and boundaries for NCT's browser. It is not a proposal to reproduce WebKit, Chromium, or Servo's internal engineering. Their designs illuminate problems that any browser must address; NCT can choose smaller implementations appropriate to its supported sites and platforms. Requirements marked below are proposed, not claims that current code already satisfies them.

The current [browser architecture](../docs/ARCHITECTURE.md) describes a working host/engine split and a fetch → parse → import → style → box generation → layout → fragment tree → paint pipeline. It also describes navigation-generation checks. Verify present implementation and tests before using this discussion as a feature inventory.

## 1. Document to rendering

[WebKit's overview](https://docs.webkit.org/Getting%20Started/Introduction.html) distinguishes the live DOM and its visual representation. The essential lesson is that document identity and rendering geometry have different jobs and lifetimes. A document mutation, style change, resource load, or viewport change may invalidate downstream results without replacing the document itself.

For NCT, the existing managed browser document, style/layout layer, guideline-based geometry, fragment tree, and Skia host are a useful foundation. Define the following contracts explicitly:

- **Input and ownership:** a navigation owns a live document; style resolution and box generation read its current state. Text measurement and resource availability come from host services.
- **Output:** layout returns a versioned or otherwise identifiable fragment/geometry snapshot, paint inputs, content bounds, and diagnostics. Define coordinate spaces and how layout boxes correspond to document nodes.
- **Updates:** document, style, font, image, and viewport changes invalidate the appropriate output. Whole-document invalidation is a valid first policy; it must not publish stale work after navigation.
- **Interaction:** hit testing maps painted coordinates back to document targets; clipping, scrolling, transforms, selection, and accessibility must use compatible geometry and lifetimes.
- **Verification:** small reference pages and geometry/paint tests should cover initial load, mutation, resize, scrolling, and late resource arrival.

A separate render tree, retained display list, or compositor can be introduced when justified. Their exact form is an engineering choice; correct ownership, invalidation, and observable output are the essential requirements.

## 2. Trusted shell to web content

[Chromium's multi-process architecture](https://www.chromium.org/developers/design-documents/multi-process-architecture/) illustrates how a browser separates privileged application services from untrusted page execution. NCT need not reproduce Chromium's process model to define that boundary, but running untrusted native parsing and page scripts in the trusted shell process does not provide equivalent isolation.

The shell owns navigation controls, user-facing permissions, privileged storage, and platform access. Web content receives only explicitly granted capabilities, scoped to its document and origin. Define message and data boundaries even if the prototype starts in one process:

- Document and origin identity accompany resource requests, storage access, and permissions; implement relevant same-origin, CORS, secure-context, and cookie rules at the web boundary.
- Navigation cancels or rejects stale asynchronous results and disposes document-owned JS contexts and resources. Validate all inputs crossing privilege boundaries.
- Define failure reporting, resource limits, and a path to a sandboxed content process with a narrow, versioned IPC protocol. Process isolation, platform sandboxing and crash recovery require actual implementation and platform-specific validation; interfaces alone do not provide them.
- Restrict debug/eval/navigation endpoints to explicit development use, with authentication and/or a narrowly controlled local access policy; loopback alone is not an authorization boundary.

An initial trusted-content or development-only configuration can be useful, but it must not be described as safe general-purpose browsing until its protections are implemented and tested.

## 3. JavaScript to asynchronous browser work

The [HTML event-loop model](https://html.spec.whatwg.org/multipage/webappapis.html#event-loops) specifies observable ordering between tasks, microtasks, scripts, and rendering opportunities. The essential need is a coherent owner for a page's execution context and a documented way for asynchronous work to return to it.

- Give each document or execution context an explicit lifetime, task dispatch path, and JS-engine ownership rule. Native callbacks must not access a disposed or replaced context.
- Represent task queues, microtask checkpoints, timer cancellation, and promise completion; coordinate rendering opportunities and host UI dispatch without blocking or reentering unpredictably.
- Associate queued work with navigation/document generation and cancel or ignore it on teardown where required. Specify error propagation, callback ownership, wrapper identity and thread affinity.
- Begin with a constrained, documented subset, then verify ordering against focused tests and selected [Web Platform Tests](https://web-platform-tests.org/). A generic .NET scheduler is a service, not by itself an implementation of the HTML event loop.

The [Web IDL plan](web-idl-bindings.md) describes generated JS binding infrastructure; the [NCT platform plan](nct-platform.md) separates reusable scheduling and capability services from web-specific semantics.

## Servo as a comparison

[Servo's architecture](https://book.servo.org/design-documentation/architecture.html) provides another way to think about ownership of script, layout and display lists. Compare its boundaries and test strategies with NCT's design; do not assume its task decomposition, threading, or parallel layout is a prerequisite. Start with clear lifecycle and data ownership, then add concurrency when measurements and correctness tests justify it.

## Next decisions

1. Write concrete document/fragment snapshot and invalidation contracts against the existing pipeline; include navigation generation and hit testing.
2. Inventory the current JS bridge, UI dispatch and asynchronous callbacks; specify a minimal event-loop subset and test its ordering and teardown.
3. Map privileged shell operations and web-accessible capabilities; record current single-process limitations and design a testable isolation boundary.
4. Track standards and conformance tests in [web standards references](web-standards-references.md), and distinguish implemented, partial, and planned behavior in each decision.

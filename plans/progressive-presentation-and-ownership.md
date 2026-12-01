# Progressive presentation and page ownership

## Objective

Display useful page content earlier and keep the interface responsive while resources are loading, without sacrificing navigation cancellation, document consistency, or the guideline-based layout kernel. Introduce clear ownership and publication boundaries before moving mutable layout work between threads. This plan complements [layout scaffolding and caching](layout-scaffolding-and-caching.md); neither depends on implementing the other first.

## Starting point

At the time of inspection, `BrowserPageView.NavigateCoreAsync` waits for the document fetch and parse, collects author stylesheets, then collects images before publishing the new page context. The shell normally invalidates its surface after navigation and script processing settle. Layout and paint are called from the shell's paint path. Consequently, a slow image can delay publication of the whole new page; simply adding threads to the existing pipeline would not change that publication point. Recheck current code and rig behavior before implementation.

The fetcher currently buffers the document before parsing. Publishing before images finish therefore enables an earlier paint after document parsing, not incremental rendering while HTML bytes arrive. A failed or superseded navigation currently leaves the previous published page visible until its replacement is ready. Preserve that policy unless a separate change explicitly revises it.

## Design principles

- **Progressive publication first.** Define an initial presentation point and notify the host when a page becomes paintable. Do not wait for every nonessential resource before the first frame.
- **One owner for mutable page state.** Initially serialize DOM mutation, script execution, layout and interaction through a defined page owner. Workers return results rather than directly mutating a published page.
- **Version every asynchronous result.** Associate work with page generation, cancellation and relevant input revisions. Validate immediately before applying or publishing it; dispose stale results safely.
- **Publish coherent snapshots.** Paint, hit testing, controls, and accessibility-facing geometry must observe a consistent current snapshot. A worker must not read a live DOM concurrently with script mutation.
- **Respect web ordering.** Stylesheet order must not depend on fetch completion order. Define script and stylesheet blocking and rendering opportunities for the supported subset; do not claim complete HTML event-loop or parser behavior.
- **Measure before offloading.** Async I/O does not need one dedicated thread per request. Move CPU work only when measurements and host thread-affinity requirements justify it.

## Work in order

### 1. Establish a baseline

- [x] Instrument navigation start, response headers and body completion, parse, stylesheet readiness, initial publication, first layout, first paint, script stages, and resource completion. Distinguish elapsed wall time, CPU work and time waiting for I/O; avoid logging sensitive URLs or content.
- [x] Use a deterministic fixture with gated document, stylesheet and image responses. Record current behavior, time to first paint, UI responsiveness and the number of layouts and paints. Verify actual thread ownership rather than assuming async continuations always run on a particular thread.
- [x] Record browser and engine revisions, host, viewport, device scale and commands. Use the existing debug and comparison tools where applicable.

### 2. Present before delayed images

- [x] Define the initial paintable state: document imported, the styles required by the supported initial-rendering policy available, and a coherent page context ready to publish. Document what happens when stylesheets fail or are delayed, and how scripts interact with this point.
- [x] Publish that state and notify the shell to invalidate the surface promptly; do not depend solely on the final navigation completion callback. Ensure this notification is marshalled to the appropriate UI thread and coalesced where needed.
- [x] Continue image loading and decoding asynchronously. On accepted arrival, increment the appropriate resource revision and request layout when intrinsic dimensions can affect geometry; otherwise request paint. Invalidate layout conservatively until dependencies can prove a paint-only update is safe.
- [x] Preserve the last displayed page if a replacement fails before publication. Define failure and status behavior after partial publication, including failed images and later script errors.
- [x] Test with a gated image: verify a first published and painted page before release, then verify updated image, geometry and paint after release. Exercise missing or changed intrinsic dimensions, image failure, replacement, cancellation and disposal. A late result from an old context must not alter the current page.

### 3. Concurrent resource work

- [x] Fetch independent resources concurrently with bounded concurrency and cancellation. Preserve stylesheet document order when applying results, regardless of response order. Do not change parser/script blocking semantics without an explicit tested policy.
- [x] Test reversed completion order, failures, cancellation, duplicate resources, limits, and navigation replacement. Verify cascade results and that stale resources are released.
- [x] Keep network authorization, redirect checks and response handling intact for all requests. Do not make site-specific exceptions.

### 4. Ownership and CPU work

- [x] Specify which thread or serialized executor owns each page context, DOM, JavaScript realm, style and layout state, image resource, and UI surface. Specify handoff, cancellation, disposal and error propagation; keep UI-affine work on its required thread.
- [x] Move image decoding to a worker if supported safely by the host and measurements justify it. Return an owned result tagged with its generation; accept it only on the page owner after checking cancellation and revision. Test disposal and stale-result races.
- [x] Evaluate parsing, style work, measurement and layout individually. Before moving any of them, provide immutable or otherwise safely isolated inputs and an output publication contract. Avoid parallel access to a live mutable document or JS realm.
- [x] Keep layout, paint, hit test and accessibility geometry tied to coherent snapshot identity. Test mutation, resize, font or image arrival and navigation replacement while work is in flight.

### 5. Later: streaming HTML

- [x] Design incremental fetch and parsing only after the initial presentation and ownership contracts are verified. Define parser-blocking scripts, stylesheet dependencies, document mutation, error handling, cancellation and rendering opportunities for the supported subset.
- [ ] Add controlled streaming fixtures that gate individual chunks and compare observable DOM, script ordering and rendering against a reference browser. Document unsupported behavior; do not equate a partial frame with full web conformance.

## Acceptance and evidence

The first slice is complete when a deterministic slow-image fixture demonstrates a first paint before image completion, a correct update after completion, and safe behavior under replacement and cancellation. Record exact commands, revisions, timing and artifacts. Run browser and engine checks and the relevant rig comparison; record native dependencies or platform checks that were unavailable. Re-run existing rendering and navigation regressions, and compare final geometry, paint and interaction with a full settled layout.

Progressive presentation and concurrency do not establish a security sandbox or full standards compliance. Keep the current privilege-boundary limitations explicit, and add later optimizations only when their correctness and performance can be measured independently.

## Evidence log

### Baseline (2026-12-01, before the change; browser e52f543 + fc68f36, engine 1b7d2fa)

Instrumentation: `PageContext.Clock` starts at context creation; the
debug log records `stage <name> gen=<g> elapsed=<ms>` at fetch, parse,
styles, images, published, scripts and firstpaint boundaries. The
fetch delta is mostly I/O wait; parse and layout are CPU.

Gated fixture (tools/compare/gated-server.py + gated-image.html,
127.0.0.1:8794, gate held ~6.5s): fetch 66ms, parse 66ms, styles
67ms — document and styles ready — then the images stage waited for
the gate: published at 6528ms, first paint 6566ms. One layout, one
paint, both after the slowest image. The probe in "blocked" mode
passed: no publication before release, complete page after.

### Section 2 (present before delayed images)

Publication now happens at document + styles. Image collection runs
as background passes (initial + post-script), serialized per context,
targets snapshotted on the caller's thread. Each accepted image bumps
ImageRevision under the context's ResourceGate and raises
ContentChanged; Publish raises PagePublished; the shell marshals both
to InvalidateSurface. Relayout's cache is keyed on document version +
StyleRevision + ImageRevision + interaction + viewport (the revision
terms are new: without them a pre-arrival layout pinned the page to
no-image geometry — found by the rig probe, covered by a Checks
assertion that lays out before arrival).

Measured after the change (same fixture): published at ~6ms after
styles, first paint ~11ms, the fast image laid out at its intrinsic
size while the gated image was still outstanding (0x0), and the
gated image took its intrinsic size after release. The gated probe
in "early" mode passes; Browser.Checks' gated-image section and the
superseded-navigation section were rewritten to the new contract
(publication no longer waits; a late result from a replaced context
never alters the current page). Failure policy: pre-publication
failure keeps the previous page (unchanged); post-publication image
failures are diagnostics; script errors remain diagnostics. In this
subset the lifecycle events do not wait for images.

### Section 3 (concurrent resource work)

Image fetches within a pass run concurrently, bounded at 4 by a
semaphore, shared per absolute URI (a duplicated URL fetches once;
each element decodes its own copy). Stylesheet fetches also run
concurrently (bound 4) into per-slot results, applied strictly in
document order. All requests still go through FetchCheckedAsync and
PageNetworkPolicy per request and per redirect hop.

Browser.Checks section 29: a stylesheet pair whose first sheet
responds only after the second is requested (sequential collection
would deadlock) applies in document order (#020202 wins); seven
image elements over six unique URLs collect fully, the duplicate
fetches once, and measured peak fetch concurrency is exactly 4.
Rig: the reversed-completion probe (gated-rev) releases the second
image first — it lands and lays out while the first is still gated;
the first lands after its own release. Probe passes.

### Section 4 (ownership) and section 5 (streaming design)

Ownership is specified in docs/ARCHITECTURE.md ("Page ownership and
threading"): one owner per page context, one mutating flow for the
document, resource workers that return results accepted under the
context's gate, immutable snapshots keyed by generation + document
version + resource revisions + interaction + viewport. Image decode
runs on the collection workers — it was the one CPU stage inside the
old publication path, and the baseline timings justified moving it.
Parsing already runs on the navigation's async flow. Style cascade
and layout were evaluated and deliberately not moved: their inputs
(control metrics, intrinsic sizes) still read live context state, so
they are not safely movable until those inputs are snapshotted.
Browser.Checks section 30 proves snapshot coherence: an in-flight
arrival produces a new snapshot and leaves the previously published
one describing the pre-arrival geometry.

Section 5 is design only, as the plan orders: docs/streaming-html-
design.md records the fetch/parser approach (lexbor chunked parsing
exists upstream; our shim exposes only whole-buffer parsing, and a
pointer-keyed incremental import is the gating piece of work), the
subset's script-blocking and rendering-opportunity rules, and the
post-publication failure policy a stream requires. The streaming
fixtures checkbox stays open until the implementation exists.

### Gate (2026-12-01)

Browser.Checks exit 0 (through section 30); ParityChecks exit 0;
compare suite 16 passed / 4 failed of 20 — the four recorded
residuals only (table percentage distribution, flex button cascade,
Times metrics drift, control metrics). Google comparison: 22
mismatched, the same count and the same delta families as the
pre-programme gate; the form-table deltas (dx +2, dw -4) were
verified byte-identical against the pre-change build (fc68f36) in a
controlled A/B run, so they are pre-existing, not a regression of
this programme. Nobody independent has checked these results.

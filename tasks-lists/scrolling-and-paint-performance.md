# Scrolling and paint performance

The user reported a delay while scrolling Slashdot in both directions after the page loaded, with an impression that content appeared only as it entered the viewport. The cause has not been measured. The current shell places a document-height Skia canvas in a native scroll view; layout covers the document, painting walks the fragment list, and the UI thread pumps script tasks. These are investigation leads, not proof of the cause.

This list complements [responsiveness](responsiveness.md) and the [page work scheduler](page-work-scheduler.md). Inspect the current source, build and active work before starting; retain existing changes and distinguish a current observation from historical evidence.

## Measure the delay

- [ ] Reproduce scrolling up and down on Slashdot in a window, including immediately after load and after the page settles. Record source and embedded build revisions, dirty state, viewport, display scale, page state, network, device and operating system.
- [ ] Capture input-to-visible-update latency and UI thread occupancy, including scroll event timestamps, paint duration, layout cache hits and misses, script pump duration, image and font arrivals, CPU and memory. Capture stacks for long pauses without logging sensitive page data.
- [ ] Determine when Windows invalidates or repaints the document-height surface during scrolling, the actual canvas and clip dimensions, and how much content is processed and drawn. Distinguish a blank or delayed region from delayed input or a stale frame.
- [ ] Repeat on controlled long-text, many-fragment, image-heavy and dynamically changing fixtures, in both directions and at matched viewport and state in a reference browser. Record variance and first paint separately from steady-state scrolling.

## Reduce measured costs

- [ ] Investigate full-fragment traversal, transform-map construction and expensive text, SVG, image and effect painting. Reduce work outside the relevant visible region where evidence supports it, preserving paint order, transforms, shadows, clipping, fixed elements and correct bounds.
- [ ] Identify why a paint misses the layout cache, including document, style, image, frame, viewport and interaction revisions. Avoid unnecessary full-document cascade and layout; retain the correct full-recalculation fallback and coherent paint and hit-test snapshots.
- [ ] Measure script callbacks and waits for the JavaScript engine on the UI thread. Bound or move work only under a defined ownership, ordering, cancellation and publication contract; a timer on a blocked thread cannot interrupt a non-cooperative script.
- [ ] Evaluate viewport-sized surfaces, retained painting, tiles or buffered regions only when measurements justify them. Define memory limits, invalidation, scaling, navigation and disposal rules before adopting a design.
- [ ] Coalesce redundant invalidations and resource-triggered work where doing so preserves observable behavior and does not postpone necessary updates indefinitely.

## Validate and report

- [ ] Measure before and after each change using the same fixtures and configuration: input latency, frame and paint duration, layout counts, first paint, CPU and peak memory. Record commands, revisions, timeouts and variance.
- [ ] Verify scrolling in both directions, rapid wheel and scrollbar movement, resize and scale changes, dynamic DOM and style updates, image and font arrival, navigation replacement and teardown.
- [ ] Check visual output, transformed and clipped content, fixed positioning, interaction and hit testing against the existing correct path and a reference browser. Cover long pages and content just outside the viewport.
- [ ] Record the observed cause, changes, regression results, limitations and actual executable provenance in this list and update the responsiveness record. Keep unverified hypotheses open.

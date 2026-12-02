# Page work model

```text
What exists?        Document, resources, scripts, media, controls
What is happening?  Loading, mutations, scrolling, interaction, animation
What is needed?     Visible paint, geometry query, anchor target, accessibility
What is ready?      Styles, fonts, measurements, cached scaffolds
What depends on it? Other boxes, lines, resources, or script-visible results
What can wait?      Work not currently required, subject to web semantics
```

## Purpose

The page work model coordinates what the browser needs to do for the page in front of it. It observes actual work and demand, identifies dependencies, and helps schedule eligible work without changing page behavior. Its design should handle both ordinary and unusual pages, rather than depend on fixed categories or trends in average page weight. Research can inform test workloads and challenge assumptions; it does not define the model.

This is a proposal, not a claim that incremental layout, streaming parsing, fine-grained dependency tracking or persistent scaffolds already exist. It builds on the existing page context, progressive presentation, snapshot and cancellation mechanisms. The guideline-based layout kernel stays responsible for layout; browser components continue to implement parsing, styling, scripts and painting.

## The cycle

```text
Observe page state and demands
             ↓
Identify work and dependencies
             ↓
Prioritize eligible work
             ↓
Execute a bounded piece of work
             ↓
Publish valid results and observe changes
             └───────────────→ repeat
```

The cycle is event-driven, not a requirement that the whole browser run in lockstep. Network, decoding and other independent work may overlap; a user can scroll or interact while resources arrive. When no required work is pending, the model sleeps until an event or demand wakes it. Bounded scheduling must avoid starving work outside the viewport.

1. **Observe:** receive document mutations, resource discovery and arrival, viewport changes, interaction, script queries, task completion, failures and measured costs.
2. **Identify dependencies and validity:** determine which results are affected, which inputs are missing, and what must be recomputed. When dependency information is insufficient, invalidate conservatively.
3. **Understand demand:** represent first paint, visible content, user input, anchors, script geometry queries, accessibility and background progress. A later request can change priorities.
4. **Schedule eligible work:** divide safe work into bounded units and prioritize them while preserving required ordering, event and security behavior. A scheduled operation may be cancelled or superseded.
5. **Publish and feed back:** accept work only while its page generation and relevant inputs are current. Publish coherent results, notify consumers, and feed new observations into the cycle.

## A long-document example

The single-page HTML Standard is a useful candidate for investigating a long document. Measure its actual response and NCT's behavior rather than assigning fixed thresholds. The browser can keep one coherent DOM while dividing measurement, layout preparation and painting into manageable units. If a user jumps to an anchor near the end, that demand can reprioritize work, including earlier measurements needed to position it correctly.

Visual sections are not automatically independent: line wrapping, intrinsic sizes, floats, tables and ancestor geometry may create dependencies across them. Scripts, search, selection, accessibility and scroll geometry can require information outside the viewport. When an API requires current geometry, do the work needed to provide a correct answer; do not silently return a speculative value.

## Ownership, concurrency and snapshots

- Keep mutable page state under an explicit page owner. Background workers operate on immutable or safely isolated inputs and return results to that owner; they do not concurrently mutate a live DOM or JavaScript realm.
- Tag work with navigation generation, cancellation and relevant document, style, font, resource, interaction and viewport revisions. Recheck immediately before applying or publishing it. Dispose stale results safely.
- Paint, hit testing, controls and accessibility-facing geometry must use a coherent current snapshot. The existing whole-document calculation is the correctness fallback where incremental validity cannot be established.
- Concurrent completion order must not change stylesheet cascade order, required script/event ordering or observable web semantics. The model cannot weaken network policy or treat priority as authority to skip required work.

## Relationship to profiles and caching

The model can summarize observations such as long text, many images or repeated additions. These are overlapping, revisable observations, not exclusive page categories. An initial script shell may later become a large dynamic document. Repeated additions near scrolling may suggest an infinite feed, but one mutation does not prove it.

Profiles suggest where an optimization might be valuable; they do not prove a cached result is valid. Reuse requires explicit dependencies and matching inputs. See [page profiling and rendering scheduling](page-profiling-and-scheduling.md), [layout scaffolding and caching](layout-scaffolding-and-caching.md), and [progressive presentation and ownership](progressive-presentation-and-ownership.md). The Activity drawer should eventually show observations, pending and running work, dependencies, durations, failures, invalidations and the reason a strategy was selected, while clearly identifying uninstrumented stages.

## Implementation stages

1. **Inventory and observe.** Inspect the current navigation, scheduler, resource collectors, mutations, layout snapshots and tracing. Define page-scoped, bounded observations and timing without changing scheduling behavior. Avoid retaining page text or sensitive resource details unnecessarily.
2. **Model demand and lifetime.** Record the source, priority, generation and lifecycle of work and requests. Handle cancellation, replacement, disposal and repeated events. Provide a stable default when the model lacks information.
3. **Establish a correctness baseline.** Create local fixtures for long text, image-heavy content, a script-populated shell and a document that grows as the user scrolls. Compare results with the existing full-work path and a reference browser at matched viewport, scale and fonts.
4. **Introduce one bounded strategy.** For example, prioritize eligible near-viewport image requests while preserving existing required order. Compare strategy on/off for first paint, interaction, total work, memory, correctness and starvation. Do not call it an improvement solely because one metric improves.
5. **Add dependency-aware reuse incrementally.** Begin with measured repeated work; test text changes, font and style arrival, viewport changes, scroll, geometry queries and stale background results against fresh full layout. Define cache keys, limits, eviction and privacy boundaries before persistence.
6. **Evaluate incremental document processing.** Streaming HTML and incremental layout are separate projects with parser/script ordering, geometry and lifecycle requirements. Integrate them only after their contracts and fixtures exist; the model must also function with the current whole-document path.

## Evidence and acceptance

For each slice, record browser and engine revisions, environment, exact commands, fixture inputs, trace output, elapsed time, CPU and memory measures where available, and pass/fail or blocked status. Verify identical required DOM, style, layout, paint, interaction and script-observable results against the non-optimized path. Include long-distance anchor jumps, geometry queries, rapid scroll, delayed resources, ongoing mutation, cancellation and navigation replacement. Report unsupported capabilities and test limitations explicitly. The goal is correct handling of varied pages with measurable improvements, not categorization for its own sake.

# Page profiling and rendering scheduling

## Purpose

It is a good time to design for page profiling, especially because NCT Browser has explicit page contexts and a fetch → style → layout → paint pipeline. Wait to make page-wide heuristics control correctness or scheduling until measurements show they help.

A page can have multiple characteristics at once. Rather than assign it one permanent category, the browser could build a **page profile** as it learns about the page:

| Observed characteristic | Possible optimization to investigate |
| --- | --- |
| Mostly text, few images or scripts | Prioritize document and stylesheet processing; defer work for resources below the viewport. |
| Image-heavy | Fetch and decode images concurrently within bounded limits; prioritize images likely to appear early. |
| Many stylesheets | Fetch independent sheets concurrently while preserving their required cascade order. |
| Script-dependent | Discover script dependencies early, while respecting parser-blocking, `async`, `defer`, and module behavior. |
| Long or frequently changing document | Prioritize visible content and investigate incremental style, layout, and paint invalidation. |
| Responsive or frequently resized | Cache measurements where valid and limit unnecessary full-page work. |

These are hints, updated as resources arrive and the document changes. A text-heavy article can become interactive after a script runs; a page initially classified as simple may load a large image gallery later.

## Fetching and concurrency

A heuristic decision tree can help determine which **eligible** request to prioritize. A stylesheet needed for the first render might rank ahead of an image far below the viewport. The browser still has to honor dependencies and web behavior; for example, scripts cannot be freely reordered merely because a page is predicted to be mostly static.

For multithreading, first identify work with safe, independent inputs. Image decoding, parsing a fetched stylesheet, and preparing text measurements are candidates to investigate. Mutating the live document, publishing a layout snapshot, and running JavaScript need explicit ownership and ordering. Page contexts and navigation generation checks provide a starting point for discarding results that belong to an old page.

## Stages

1. **Observe first.** Record resource types, sizes, discovery times, fetch durations, decode time, style/layout/paint time, and when the first visible content appears. Expose the profile in the debug tools.
2. **Add bounded scheduling.** Prioritize eligible work based on resource role and visibility, with a straightforward fallback when the profile is incomplete. Keep page behavior identical.
3. **Experiment with background work.** Move selected stages off the UI thread only after defining immutable inputs, cancellation, and publication rules. Compare results and performance against the nonparallel path.

A generic `Nct.Platform` scheduler could handle priorities, concurrency limits, and cancellation, while browser-specific code decides that a stylesheet or visible image is important. The layout kernel remains unaware of page categories; see [the NCT platform plan](nct-platform.md).

The first useful experiment is a resource timeline for three or four representative pages—text-heavy, image-heavy, and script-dependent—before building the heuristic tree itself. That would show where time is actually going and whether the categories improve decisions.

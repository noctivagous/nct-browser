# Layout scaffolding and caching

## Introduction

The proposed `.nctlayout` document separates layout structures and typed slots from the data placed into them. Its grid, guideline, layer, and slot concepts suggest a way to retain layout scaffolding as content changes. This plan explores a related optimization for the browser: retain reusable intermediate work, identify its dependencies, and update the affected portions when new content arrives. It complements progressive presentation and background resource loading; neither requires a new render tree or changes to the guideline-based kernel.

An authored `.nctlayout` document can explicitly declare slots and data bindings. An arbitrary website does not necessarily expose such declarations: the browser must derive reusable structures from its DOM, styles, and layout dependencies while preserving normal web behavior. This is a proposal, not a claim that cross-navigation scaffold caching or incremental layout already exists.

## A dynamic video-grid example

On a site such as YouTube, an outer page structure, navigation column, and video-card layout rules might remain stable while the displayed videos change. A new thumbnail that fits an already reserved aspect-ratio box may require only repainting. A longer title may wrap differently, changing its card's height and the positions of dependent content. A different viewport, font, stylesheet, or personalized state may change the grid itself.

The engine could retain scaffolds and reusable calculations, then recompute affected slots and their dependents. Reuse is valid only when the inputs and sizing relationships it depends on remain valid. A dynamic site is an example to investigate, not an assumption that its internal structure or resources remain stable.

## Cache layers

| Layer | Potential reusable work | Inputs or events that require reconsideration |
| --- | --- | --- |
| Fetched resources | HTML, CSS, JS, fonts, images | HTTP cache policy, authentication, expiry, revalidation, and response variation |
| Parsed resources | CSS syntax trees and other parsed representations | Resource bytes, parser behavior or version |
| Style resolution | Matched rules and computed styles | Relevant DOM, attributes, state, inheritance, stylesheets, media conditions, and custom properties |
| Layout structure | Box relationships, guidelines, grid/flex/table scaffolds, sizing dependencies | Structure, layout-affecting styles, available size, and dependencies |
| Measurements | Text shaping and intrinsic sizes | Text, font face and metrics, size, language, writing mode, and constraints |
| Geometry and paint | Fragment positions or paint data for unchanged regions | Inputs affecting the region or its placement |

Retaining one final page layout is useful when all relevant inputs match. Intermediate results can remain useful when only part of the content changes. Their reuse must be justified by explicit dependencies, not by presumed page similarity.

## Hashes and web behavior

Hashes can identify unchanged resource bytes and locate previously parsed or compiled results. For example, unchanged CSS bytes can allow reuse of the parsed stylesheet. They do not by themselves validate layout: identical CSS may resolve differently with a different DOM, viewport, font, hover state, inherited value, or user preference. Identical JavaScript can produce different effects because of network responses, time, cookies, or user actions. Cached JS resources or compiled code do not justify skipping execution or restoring its effects based on the script hash alone.

HTTP caching and revalidation rules decide whether a response may be reused. A content hash can identify bytes after the browser has a valid response; it does not override cache directives, response variation, or security boundaries. Partition and protect cached data according to the browser's eventual origin, profile, and privacy policies; do not persist personalized page state indiscriminately.

## Relationship to the current engine

The browser has the beginnings of a snapshot model: page generation, document version, viewport, and resource revisions identify aspects of the inputs to a layout. The current strategy is primarily whole-document recalculation when inputs change, rather than dependency-based reuse; see [the invalidation inventory](../docs/ARCHITECTURE.md#preflight-contracts-2026-12-01). Treat that inventory as a starting point and verify the implementation before changing it.

```text
DOM + styles + fonts + viewport + resources
                    ↓
       computed styles / box structure
                    ↓
       reusable layout scaffolds
                    ↓
      measured slots and fragments
                    ↓
          paint and interaction
```

Each retained result needs to identify its dependencies. A title change might invalidate its text measurement, its card, and ancestors whose size or placement depends on that card, while leaving unrelated navigation and cards reusable. If validity cannot be proved, fall back to recalculation. Paint, hit testing, and accessibility must observe a coherent current snapshot.

This supports concurrency as well as caching. Workers can fetch, parse, or measure against immutable, versioned inputs; the page owner accepts a result only if its generation and input revisions are still current. Background work must not mutate a disposed or superseded page. Keep script, DOM, and page ownership rules explicit before moving layout work across threads.

## First experiment

Start with a deterministic local video-grid fixture rather than relying on a live site:

1. Build a responsive page with navigation and repeated cards containing fixed-aspect thumbnails and variable-length titles.
2. Render once and record time and work counts for style resolution, measurement, layout, and painting by region.
3. Change one thumbnail without changing its dimensions and verify that geometry remains correct and only necessary paint work changes.
4. Change one title and verify that affected measurements, card geometry, and dependent placement update.
5. Resize the viewport, change a font, and change a stylesheet. Verify appropriate invalidation in each case.
6. After every update, compare the cached result against a fresh full layout, including geometry and hit testing. Include replacement and cancellation while background work is pending.

The full-layout comparison is the correctness oracle. Record cache hits, invalidation causes, memory use, and elapsed time before claiming a speedup. The results may show that parsed stylesheets, text measurements, or another narrower cache should precede persistent scaffolds.

## Staging

1. Instrument navigation, first paint, style, measurement, layout, and resource arrival; establish the fixture and full-layout baseline.
2. Enable progressive presentation before slow images finish, with coherent publication and invalidation. Fetch independent resources concurrently while preserving stylesheet order.
3. Add narrowly scoped caches with explicit keys and tests, beginning with measured repeated work. Respect HTTP and privacy policy for any resource cache.
4. Track dependencies and scoped invalidation for the fixture. Compare incremental output with full recalculation across content, style, font, viewport, and lifecycle changes.
5. Evaluate reusable guideline/scaffold representations and, separately, persistence across navigations. Define versioning, memory limits, eviction, isolation, and failure fallback before persisting anything.
6. Investigate streaming HTML parsing and broader browser compatibility separately, including parser-blocking scripts and stylesheet ordering.

The `.nctlayout` format can eventually expose authored slots and bindings directly. Arbitrary web pages need inferred dependencies. Both can share layout-engine machinery without requiring sites to adopt a new file format.

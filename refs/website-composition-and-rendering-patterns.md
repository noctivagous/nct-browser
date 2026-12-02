# Website composition and rendering patterns

These are user-supplied research notes and leads, not verified specifications, measurements, or established properties of NCT. Figures below may use different datasets, dates, populations, and definitions; do not combine them as though they describe one representative page. Verify each claim, its source, methodology, and date before using it in an implementation or benchmark. The linked [HTTP Archive 2025 Page Weight chapter](https://almanac.httparchive.org/en/2025/page-weight) is one source to investigate; not every claim below is attributed to that chapter.

The notes are evidence for possible workloads, not a prescription for page categories or design thresholds. NCT's page work model starts with the actual document, its dependencies and current demands; see [page work model](../plans/page-work-model.md). Preserve the guideline-based layout kernel and assess proposed optimizations against observed behavior and correctness.

## Design goal: resilient to changing proportions

The page work model should remain useful if the proportions of HTML, CSS, JavaScript, images, media, or other resources change over time. It is based on principles: observe what exists and what is happening, identify current demands and dependencies, schedule eligible work, and publish valid results. These questions apply to the actual page regardless of whether it resembles a historical median.

Research figures can help us select varied workloads, expose blind spots and evaluate performance. They must not define permanent categories, assumed resource ratios, or correctness rules. Specific heuristics and thresholds may need to be tuned or replaced as workloads and hardware change; the model's underlying principles and correct fallback should remain applicable. Verify that goal with varied and evolving fixtures rather than assuming it has already been achieved.

## Supplied page-composition figures

The supplied notes describe these as median figures:

| Resource | Desktop | Mobile | Notes in supplied material |
| --- | --- | --- | --- |
| HTML | 22 KB | 22 KB | Initial markup |
| CSS | 82 KB | 77 KB | Approximately eight files |
| JavaScript | 697 KB | 632 KB | Approximately 22 files |
| Images | 1,058 KB | 911 KB | Approximately 19 files |
| Fonts | 139 KB | 122 KB | Approximately four files |
| Total requests | Approximately 78 | Approximately 71 | Check the original table's page type and device dimensions |

The source notes also assert 98.1% of pages load at least one JavaScript file and that JavaScript is the most-requested resource type. Verify these numbers and their population separately. Resource-byte medians should not be assumed to sum to a total for the same page. Compressed transfer bytes are not equivalent to decoded memory or execution cost.

## Supplied DOM and CSS figures

The notes assert a median of 594 elements and depth 18, a 90th percentile of 1,716 elements, and older Lighthouse thresholds of 1,500 nodes, depth 32, and 60 children. They also assert that 1% of sites exceed a depth of 180,899. These claims have not been verified; in particular, do not use the extreme-depth figure as a fact without locating its source and checking units and methodology.

The notes list a median of 448 CSS rules and 5,454 declarations, 87.4% unused CSS in a 218-site sample, and a claim that 72% of sites ship over 200 KB of CSS with 11–37% needed for first paint. These are separate, unverified claims; “unused” depends on the observed page state and measurement window.

## Patterns to investigate

- CSS organization may include utility classes, BEM-style naming, CSS Modules, dynamically injected styles, cascade layers, custom properties, media queries and relational selectors such as `:has()`.
- Selector matching and invalidation can be costly. Right-to-left matching is a common implementation technique, not a standard requirement; actual costs depend on indexing, invalidation, selector structure and implementation. The supplied claims about universal selectors and `:has()` complexity are hypotheses to measure, not universal cost guarantees.
- Script-driven pages may batch DOM changes, interleave geometry reads and style writes, update inherited custom properties, or use animation callbacks. Such work can invalidate style, layout and paint, but the supplied assertion that layout thrashing is the number-one source of jank is not substantiated here.
- Resource scheduling must preserve the semantics of each request and script. An external classic script without `async` or `defer` can block parsing; `defer`, `async`, modules, inline scripts, dynamic scripts and stylesheet dependencies have distinct rules and exceptions. Use the [HTML scripting model](https://html.spec.whatwg.org/multipage/scripting.html), not a blanket rule for all JavaScript.
- The notes additionally assert 55.9% unused JavaScript, approximately 1.6 MB median unused code, 375 KB median third-party JavaScript, and 33 script files per homepage. The linked page-weight chapter reports different figures for its own metrics; verify source, sampling, compression and definitions before comparing them.

## Rendering work and possible strategies

HTML and CSS must be parsed, styles resolved, geometry calculated, and pixels painted. Some browser architectures also use a render tree, retained layers or GPU compositing; those are implementation choices, not a requirement to introduce those structures into NCT. Preserve its guideline-based layout architecture and current ownership boundaries.

Potential areas to measure include scoped style invalidation, reusable text measurement, layout dependencies, dirty-region painting, resource prioritization and safe background work. CSS containment and `content-visibility` have web-observable semantics and require correct implementations; the supplied “10×” speedup is not a general guarantee. Transform or opacity changes can avoid layout or repaint only when the implementation and the change permit it. Complexity and performance depend on the concrete algorithm and workload.

## Suggested experiments

1. Compare a modest static document, a long text document, an image-heavy page, and a script-populated shell. Include real pages and deterministic local fixtures.
2. Measure resource counts and transferred bytes alongside parse, style, layout, paint, decode and script time, memory, first presentation and interaction latency.
3. Exercise dynamic mutations, geometry reads after writes, scrolling, delayed resources and animation where supported; compare optimized output with a fresh full calculation.
4. Investigate containment, offscreen work and caching through controlled experiments, not assumptions about universal speedups.
5. Use [Web Platform Tests](https://github.com/web-platform-tests/wpt) for standards-oriented checks and [HTTP Archive](https://httparchive.org/) for broader workload research. Record exact data sources, revisions, conditions, supported features and observed results.

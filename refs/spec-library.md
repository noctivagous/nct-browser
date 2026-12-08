# Spec reference library - pointer

The W3C/WHATWG spec reference library's CANONICAL COPY lives on the rig,
outside this repository, at:

    C:\Users\jprat\Documents\NCT-Browser-WPT-Files\w3c-reference\

(in the NCT-Browser-WPT-Files reference store, alongside the WPT tier
directories). That copy holds the pinned curated webref snapshot, the
browser-specs canonical list, the Tier A full texts with their
PROVENANCE.md files, PIN-RECORD.md and the library INDEX.md. It is the
one place lane briefs cite for full texts and snapshots.

This repository holds only this pointer and the Tier A section maps
(refs/spec-library-maps/<shortname>.md, byte-identical copies of the
canonical MAP.md files). Spec full texts are NOT stored here: they
contain non-ASCII characters and this repository's landing guard admits
zero non-ASCII bytes in added lines. If a map and the canonical copy
ever disagree, the canonical copy wins.

## Rules (full form in the canonical INDEX.md)

- Snapshot vs living: the living Editor's Draft is normative for our
  work; a /TR/ page is a dated snapshot, cited as such. Worked example:
  CSSOM-1 - the /TR/ text is the Working Draft of 26 August 2021; the
  living draft differs materially in Stage 3 sections (insertRule error
  semantics; replace()/replaceSync() parsing), so Stage 3 follows the
  living draft. Analysis: canonical tier-a/cssom-1/PROVENANCE.md; map:
  refs/spec-library-maps/cssom-1.md.
- Tier B: every spec not in Tier A stays at webref-extract + link level
  (see the canonical webref/browser-specs-index.json). No full text is
  stored until a queue lane touches that spec.
- HTML Standard is not stored anywhere in the library: Canvas 2D, Web
  Workers and the localStorage interface are defined there
  (https://html.spec.whatwg.org/); the storage infrastructure beneath
  localStorage is the WHATWG Storage Standard, stored as Tier A
  "storage". DOM and shadow-tree machinery is the WHATWG DOM Standard,
  stored as Tier A "dom".

## Tier A section maps in this directory (36)

IndexedDB-3, SVG2, compositing-1, css-backgrounds-3, css-backgrounds-4,
css-box-3, css-cascade-5, css-color-4, css-color-5, css-display-3,
css-flexbox-1, css-font-loading-3, css-fonts-4, css-fonts-5,
css-grid-1, css-grid-2, css-masking-1, css-multicol-1, css-overflow-3,
css-overflow-4, css-position-3, css-position-4, css-sizing-3,
css-sizing-4, css-style-attr, css-syntax-3, css-text-3, css-text-4,
css-values-4, css-writing-modes-4, cssom-1, cssom-view-1, dom,
filter-effects-1, geometry-1, storage.

Pins (package versions and source commits, retrieved 2026-12-08) are
recorded in the canonical PIN-RECORD.md; per-spec provenance in each
canonical tier-a/<shortname>/PROVENANCE.md.

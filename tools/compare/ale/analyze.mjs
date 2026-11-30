// Runs ai-live-web-editor's layout relations analysis (buildLayoutAnalysis,
// vendored in ./layoutSnapshot.mjs) over a plain box list and prints the
// analysis as JSON on stdout.
//
// Usage: node analyze.mjs <input.json>
// Input:  { "elements": [ { "id": "/html[0]/body[0]/p[1]",
//                           "x": 0, "y": 0, "w": 100, "h": 20,
//                           "parent": "/html[0]/body[0]" }, ... ] }
// Elements must be in document order; "parent" is another element's id
// or null for the root. Ids are opaque to the analyzer — the harness
// passes DOM paths so Chrome and NCT results join directly.
//
// Output: { "gaps": [...], "overlaps": [...] } in the analyzer's own
// shapes (gaps carry a/b/axis/gap; overlaps carry a/b and areas).
// Clipping analysis is off: it needs computed styles, which the box
// lists do not carry.
import { readFileSync } from 'node:fs';
import { buildLayoutAnalysis } from './layoutSnapshot.mjs';

const input = JSON.parse(readFileSync(process.argv[2], 'utf8'));
const els = input.elements;
const indexById = new Map(els.map((e, i) => [e.id, i]));

const elements = els.map((e) => ({
  stableId: e.id,
  rect: {
    left: e.x, top: e.y, right: e.x + e.w, bottom: e.y + e.h,
    x: e.x, y: e.y, width: e.w, height: e.h,
  },
}));
const elementNodeIndices = els.map((_, i) => i);
const parentIndex = els.map((e) =>
  e.parent && indexById.has(e.parent) ? indexById.get(e.parent) : -1);
const childrenByParent = els.map(() => []);
parentIndex.forEach((p, i) => { if (p >= 0) childrenByParent[p].push(i); });
const elementByNodeIdx = new Map(elements.map((el, i) => [i, el]));

const analysis = buildLayoutAnalysis({
  elements,
  elementNodeIndices,
  parentIndex,
  childrenByParent,
  elementByNodeIdx,
  includeOverlapAnalysis: true,
  includeGapAnalysis: true,
  includeClippingAnalysis: false,
  includeComputedStyles: false,
  maxPairs: 1000000,
  maxFindings: 1000000,
  minOverlapArea: 4,
  minGap: -1e9,
  axis: 'both',
  skipAncestorOverlaps: true,
});

process.stdout.write(JSON.stringify(analysis ?? {}));

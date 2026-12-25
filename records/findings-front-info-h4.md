# Finding — front-info H4 "15px off": no H4 defect; delta is layout width

Item 3 asked for the mechanism behind the standing report that the
front-info page's own H4 headers are 15px off in NCT vs Chrome
(position/size), testing margin / line-height first. Result: there
is no H4 styling defect. No code changed.

## What was measured (live, Dec 2026, both engines)

- All 84 H4s on noctivagous.com are `.site-notes h4` ("Issues /
  Feature Gaps / Description") inside closed `<details>`: zero
  boxes in NCT (correct — hidden) and visually hidden in Chrome
  (verified on full-page captures). Chrome's CDP fragment dump
  reports phantom 1185x18 boxes for this non-rendered content;
  those boxes must not be treated as rendered geometry.
- With details forced open in NCT, H4 boxes are `(32, y, 1216x18)`,
  `margin: 0 / 6px`, `line-height: 1.5` on `12px` type — and at the
  SAME layout width (1249) NCT reports `(32, y, 1185x18)`, exactly
  Chrome's numbers (`x=32, w=1185, h=18`). Intra-article rhythm
  matches to rounding (NCT +133/+60 vs Chrome +132/+60).
- Visible surroundings match: details rows 31px and summaries
  30px in both; hero h1/blockquote positions equal; full-page
  heights within 0.4% (23541 vs 23458).

## Mechanism of the reported 15px

H4 width is a pure function of layout width (`x=32` gutters both
sides): NCT headless-serve lays out at the full viewport with no
scrollbar gutter (1280 -> w1216), while Chrome reserves the
classic ~15px gutter (1265 -> w1201 at a 1280 window). The ~15px
"size" delta is viewport/gutter plumbing, not margin or
line-height — both were measured identical. Changing gutter
behavior in capture plumbing would be a design change, so no fix
was forced.

## Repro (under C:\dev\shot-tmp)

- `h4probe*.js` via serve `/eval`; Chrome boxes via `/chrome/fragments`.
- `fi-nct.png` (NCT full page), `fi-chrome-full.png` (Chrome tall
  capture): details closed and content hidden in both.

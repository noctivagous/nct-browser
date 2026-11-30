# Side-by-side comparison with Chrome for Testing

Chrome for Testing is the reference browser. NCT Browser and Chrome load
the same page at the same layout width; box locations are queried from
both — Chrome over the Chrome DevTools Protocol, NCT through its own
debug server — and joined by DOM path. When the boxes agree, our layout
is accurate; the report lists every element whose box differs, every
element Chrome renders that we have no box for, and vice versa.

## Setup (rig)

- Chrome for Testing **158.0.8127.88** (win64) lives at
  `C:\dev\chrome-for-testing\158.0.8127.88\chrome-win64\chrome.exe`,
  downloaded from the official chrome-for-testing-public bucket
  (see https://developer.chrome.com/docs/automation-and-testing/chrome-for-testing).
  To update: fetch `last-known-good-versions-with-downloads.json` from
  googlechromelabs.github.io, download the new win64 zip, expand beside
  the old version, bump the version in `launch-side-by-side.ps1`.
- Python 3.10 on the rig needs `websocket-client` (pip) for CDP.
- NCT Browser must be built (its debug server is part of the app).

## Run

```powershell
# in the rig's interactive session (or through RigAgent):
powershell -File tools\compare\launch-side-by-side.ps1 https://example.com/
python tools\compare\compare.py https://example.com/ --json report.json
```

`launch-side-by-side.ps1` starts both browsers if needed and tiles
them over the work area using the official calls properly:
`SPI_GETWORKAREA` for the usable area,
`DWMWA_EXTENDED_FRAME_BOUNDS` for each window's VISIBLE rect (the
outer rect includes invisible resize borders and shadow — tiling by
it overlaps), and `SetWindowPos` corrected by those margins, so the
visible bounds touch but never overlap. It then width-adjusts the NCT
window in a loop until the app's own reported layout viewport equals
the target (auto: the largest width that fits both windows as equal
halves). Chrome opens with `--remote-debugging-port=9223` and a
dedicated profile (`C:\dev\cft-profile`).

`compare.py` makes the tested viewports comparable by construction:
it navigates NCT first (`POST /navigate` on its debug server), reads
the app's MEASURED layout viewport from `/state`, pins Chrome to
exactly that width via CDP `Emulation.setDeviceMetricsOverride`, and
verifies Chrome's `window.innerWidth` matches within 1px — if not, it
refuses to compare (exit 2). Only then does it diff the boxes.

## Reading the report

- **within tolerance** — boxes agree (default tolerance 1.5px).
- **mismatched** — same element, different box; deltas are NCT minus
  Chrome, sorted by the largest component.
- **in chrome, no NCT box** — an element Chrome renders that we do not:
  a missing feature (script not run, element not laid out), not a
  mis-measurement.
- **NCT box, not in chrome** — we produced a box Chrome does not have.

## DOM and relations diffs

```powershell
python tools\compare\domdiff.py https://example.com/
python tools\compare\relations.py https://example.com/
```

`domdiff.py` compares the two DOM trees by path: structure, the probed
attributes (id, class, href, src, rel, style, lang, dir), and each
element's own text. It answers "is it the same document".

`relations.py` compares how the boxes RELATE — the gaps between
siblings and the overlaps between elements — running
ai-live-web-editor's layout analysis (`buildLayoutAnalysis`, vendored
under `ale/` with one appended export, driven by `ale/analyze.mjs`
under node) over both browsers' box lists. Chrome's boxes come from
the CDP walker; NCT's come from the debug server's `/fragments` — the
layout engine's own fragment border boxes, so the NCT side needs no
separate probe. Relations are invariant to a uniform offset, so a
systematic shift (window frame, scrollbar reservation) cancels out
and real spacing differences stand out. Exit 0 = relations identical
within tolerance (default 1px).

## Known systematic differences

- **Fonts.** Chrome's default font and our measurer's default typeface
  differ, so text-driven widths/heights can differ by a few px until the
  default fonts are aligned deliberately. Block positions that depend
  only on CSS lengths should match exactly.
- Chrome elements with zero-size boxes or `display:none` are excluded
  from the comparison (head content, scripts).
- The comparison uses the FIRST fragment per element on the NCT side
  (the principal box); elements split across lines are compared by that
  box only.

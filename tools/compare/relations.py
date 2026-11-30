#!/usr/bin/env python3
"""Layout relations diff: how the boxes relate, not just where they are.

compare.py diffs absolute boxes. This tool diffs RELATIONS — the gaps
between siblings and the overlaps between elements — computed by the
same analyzer on both sides: ai-live-web-editor's buildLayoutAnalysis
(vendored under ale/, run via node). Relations are invariant to a
uniform offset, so a systematic shift (a window frame, a scrollbar
reservation) cancels out and real spacing differences stand out.

Chrome's boxes come from compare.py's CDP walker
(getBoundingClientRect); NCT's come from the debug server's /fragments
— the nct-layout-engine's own fragment border boxes, so the NCT side
needs no probe of its own: the engine's output IS the box list.

Exit codes: 0 = relations identical within tolerance, 1 = differences,
2 = a side unreachable.

    python tools/compare/relations.py https://example.com/ [--tol 1.0]
"""
import json
import os
import subprocess
import sys
import tempfile

sys.stdout.reconfigure(encoding="utf-8", errors="replace")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from compare import nct_boxes, chrome_boxes  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
ANALYZE = os.path.join(HERE, "ale", "analyze.mjs")


def parent_of(path):
    parent = path.rsplit("/", 1)[0]
    return parent if parent else None


def elements_from(boxes):
    """boxes: ordered path -> rect dict/tuple. Returns analyzer input."""
    elements = []
    for path, rect in boxes.items():
        if isinstance(rect, dict):
            x, y, w, h = rect["x"], rect["y"], rect["w"], rect["h"]
        else:
            x, y, w, h = rect
        parent = parent_of(path)
        elements.append({
            "id": path, "x": x, "y": y, "w": w, "h": h,
            "parent": parent if parent in boxes else None,
        })
    return elements


def analyze(elements):
    with tempfile.NamedTemporaryFile(
            "w", suffix=".json", delete=False, encoding="utf-8") as f:
        json.dump({"elements": elements}, f)
        path = f.name
    try:
        out = subprocess.run(
            ["node", ANALYZE, path], capture_output=True, text=True,
            encoding="utf-8", timeout=120)
    finally:
        os.unlink(path)
    if out.returncode != 0:
        raise RuntimeError(f"analyzer failed: {out.stderr.strip()[:400]}")
    return json.loads(out.stdout)


def gap_map(analysis):
    return {(g["a"], g["b"], g["axis"]): g["gap"]
            for g in analysis.get("gaps", [])}


def overlap_map(analysis):
    out = {}
    for o in analysis.get("overlaps", []):
        key = tuple(sorted((o["a"], o["b"])))
        area = o.get("area")
        if area is None and "rect" in o:
            area = o["rect"]["width"] * o["rect"]["height"]
        out[key] = area
    return out


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    tol = 1.0
    for a in sys.argv[1:]:
        if a.startswith("--tol="):
            tol = float(a.split("=", 1)[1])
    if not args:
        print("usage: relations.py <url> [--tol=1.0]")
        return 2
    url = args[0]

    try:
        nct_viewport, nct = nct_boxes(url)
        width = int(str(nct_viewport).split("x")[0].strip())
        height = int(str(nct_viewport).split("x")[1].strip()) \
            if "x" in str(nct_viewport) else 900
        chrome_viewport, chrome = chrome_boxes(url, width, height)
    except Exception as e:  # noqa: BLE001 - report and exit 2
        print(f"a side unreachable: {e}")
        return 2

    print(f"url: {url}")
    print(f"nct viewport: {nct_viewport}  "
          f"chrome innerWidth: {chrome_viewport['w']}")

    nct_rel = analyze(elements_from(nct))
    chrome_rel = analyze(elements_from(chrome))

    differences = 0

    cg, ng = gap_map(chrome_rel), gap_map(nct_rel)
    gap_bad = 0
    for key in sorted(set(cg) | set(ng)):
        a, b, axis = key
        if key not in cg:
            print(f"gap nct-only: {a} -> {b} ({axis}) = {ng[key]:.1f}")
            gap_bad += 1
        elif key not in ng:
            print(f"gap chrome-only: {a} -> {b} ({axis}) = {cg[key]:.1f}")
            gap_bad += 1
        elif abs(cg[key] - ng[key]) > tol:
            print(f"gap differs: {a} -> {b} ({axis}): "
                  f"chrome {cg[key]:.1f} nct {ng[key]:.1f} "
                  f"(d {ng[key] - cg[key]:+.1f})")
            gap_bad += 1
    print(f"sibling gaps: {len(cg)} chrome, {len(ng)} nct, "
          f"{gap_bad} different")
    differences += gap_bad

    co, no = overlap_map(chrome_rel), overlap_map(nct_rel)
    ov_bad = 0
    for key in sorted(set(co) | set(no)):
        a, b = key
        if key not in co:
            print(f"overlap nct-only: {a} x {b} area {no[key]:.0f}")
            ov_bad += 1
        elif key not in no:
            print(f"overlap chrome-only: {a} x {b} area {co[key]:.0f}")
            ov_bad += 1
        elif co[key] is not None and no[key] is not None \
                and abs(co[key] - no[key]) > max(8.0, tol * 8):
            print(f"overlap differs: {a} x {b}: "
                  f"chrome {co[key]:.0f} nct {no[key]:.0f}")
            ov_bad += 1
    print(f"overlaps: {len(co)} chrome, {len(no)} nct, {ov_bad} different")
    differences += ov_bad

    if differences == 0:
        print(f"relations identical within {tol}px")
        return 0
    print(f"{differences} relation difference(s)")
    return 1


if __name__ == "__main__":
    sys.exit(main())

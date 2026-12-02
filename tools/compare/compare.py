#!/usr/bin/env python3
"""Side-by-side box comparison: Chrome for Testing (reference, via CDP)
against the live NCT Browser app (via its debug server on 127.0.0.1:8797).

Both browsers load the same URL at the same layout width. Chrome's element
boxes come from getBoundingClientRect (document coordinates); NCT's come
from GET /fragments + GET /dom on the debug server. Elements are joined by
DOM path (/html[0]/body[0]/div[0]/p[1] — same-tag sibling indices), which
both sides compute identically.

Usage:
    python compare.py <url> [--width N] [--tolerance PX] [--json out.json]

Exit code 0 when every compared box is within tolerance, 1 otherwise,
2 when a side cannot be reached. Chrome for Testing must already be
running with --remote-debugging-port=9223 (see launch-side-by-side.ps1).
"""
import argparse
import json
import re
import sys
import time
import urllib.parse
import os
import urllib.request
import urllib.error

CDP_HTTP = "http://127.0.0.1:" + os.environ.get("NCT_CHROME_PORT", "9223")
NCT_HTTP = "http://127.0.0.1:8797"


def _nct_request(url, method="GET"):
    # The debug server is opt-in (NCT_BROWSER_DEBUG_SERVER=1) with a
    # per-launch random token: the wrappers read the token from the
    # app's debug log and put it in NCT_DEBUG_TOKEN for this process.
    # Never hard-code it.
    request = urllib.request.Request(url, method=method)
    token = os.environ.get("NCT_DEBUG_TOKEN")
    if token and url.startswith(NCT_HTTP):
        request.add_header("X-Nct-Debug-Token", token)
    return request


def http_json(url, timeout=15):
    with urllib.request.urlopen(_nct_request(url), timeout=timeout) as response:
        return json.loads(response.read().decode("utf-8"))


def http_text(url, method="GET", timeout=30):
    with urllib.request.urlopen(_nct_request(url, method), timeout=timeout) as response:
        return response.read().decode("utf-8")


# ---------------------------------------------------------------- Chrome side

class Cdp:
    def __init__(self, ws_url):
        import websocket  # websocket-client
        self.ws = websocket.create_connection(ws_url, timeout=30)
        self.next_id = 0
        self.events = []

    def call(self, method, **params):
        self.next_id += 1
        call_id = self.next_id
        self.ws.send(json.dumps({"id": call_id, "method": method, "params": params}))
        while True:
            message = json.loads(self.ws.recv())
            if message.get("id") == call_id:
                if "error" in message:
                    raise RuntimeError(f"CDP {method}: {message['error']}")
                return message.get("result", {})
            self.events.append(message)

    def wait_event(self, method, timeout=30):
        deadline = time.time() + timeout
        for event in self.events:
            if event.get("method") == method:
                return event
        while time.time() < deadline:
            self.ws.settimeout(max(1, deadline - time.time()))
            try:
                message = json.loads(self.ws.recv())
            except Exception:
                break
            if message.get("method") == method:
                return message
            self.events.append(message)
        raise TimeoutError(f"timed out waiting for {method}")


WALK_JS = r"""
(() => {
  function pathOf(el) {
    const parts = [];
    let n = el;
    while (n && n.nodeType === 1) {
      let i = 0, s = n.previousElementSibling;
      while (s) { if (s.tagName === n.tagName) i++; s = s.previousElementSibling; }
      parts.unshift(n.tagName.toLowerCase() + '[' + i + ']');
      n = n.parentElement;
    }
    return '/' + parts.join('/');
  }
  const elements = [];
  for (const el of document.querySelectorAll('*')) {
    const r = el.getBoundingClientRect();
    // Content of a closed <details> beyond its first summary:
    // Chrome retains layout for it (the rect API still reports
    // positions) but does not render it; our engine generates no
    // box at all (GEOMETRY-CONTRACT class 3, expected absent).
    let detailsHidden = false;
    for (let a = el.parentElement; a; a = a.parentElement) {
      if (a.tagName === 'DETAILS' && !a.hasAttribute('open')) {
        const summary = a.querySelector(':scope > summary');
        if (!summary || !summary.contains(el)) { detailsHidden = true; break; }
      }
    }
    elements.push({
      path: pathOf(el), tag: el.tagName.toLowerCase(),
      x: r.x + window.scrollX, y: r.y + window.scrollY, w: r.width, h: r.height,
      display: getComputedStyle(el).display, detailsHidden
    });
  }
  return { url: location.href, title: document.title,
           viewport: { w: window.innerWidth, h: window.innerHeight }, elements };
})()
"""


def chrome_boxes(url, width, height=900):
    targets = http_json(CDP_HTTP + "/json/list")
    page = next((t for t in targets if t.get("type") == "page"), None)
    if page is None:
        raise RuntimeError("no page target in Chrome for Testing")
    cdp = Cdp(page["webSocketDebuggerUrl"])
    cdp.call("Page.enable")
    cdp.call("Runtime.enable")
    cdp.call("Emulation.setDeviceMetricsOverride",
             width=width, height=height, deviceScaleFactor=1, mobile=False)
    cdp.call("Page.navigate", url=url)
    cdp.wait_event("Page.loadEventFired", timeout=30)
    time.sleep(0.8)  # let load-time scripts settle the DOM
    result = cdp.call("Runtime.evaluate", expression=WALK_JS, returnByValue=True)
    value = result["result"]["value"]
    boxes = {}
    for el in value["elements"]:
        boxes[el["path"]] = el
    return value["viewport"], boxes


# ------------------------------------------------------------------- NCT side

ELEMENT_LINE = re.compile(r"^(\s*)<([a-zA-Z0-9]+)([^>]*)> \[([^\]]+)\]")
FRAGMENT_LINE = re.compile(
    r"^box=\S+ node=(\S+) border=\(([\d.]+),([\d.]+),([\d.]+)x([\d.]+)\)")


def nct_boxes(url):
    http_text(f"{NCT_HTTP}/navigate?url={urllib.parse.quote(url, safe='')}", method="POST")
    deadline = time.time() + 30
    while time.time() < deadline:
        state = http_text(NCT_HTTP + "/state")
        if "fragments" in state and url.split("//")[-1].split("/")[0] in state:
            break
        time.sleep(0.4)
    time.sleep(0.5)
    dom = http_text(NCT_HTTP + "/dom")
    fragments = http_text(NCT_HTTP + "/fragments")

    rects = {}
    for line in fragments.splitlines():
        m = FRAGMENT_LINE.match(line)
        if m and m.group(1) != "-":
            node = m.group(1)
            rect = tuple(float(m.group(i)) for i in range(2, 6))
            rects.setdefault(node, rect)  # first (principal) box per element

    # Rebuild DOM paths from the indented dump. Each stack frame counts
    # same-tag element siblings under its parent, like the Chrome walker.
    paths = {}
    stack = []  # (depth, tag, path, {tag: count})
    for line in dom.splitlines():
        m = ELEMENT_LINE.match(line)
        if not m:
            continue
        depth = len(m.group(1)) // 2
        tag = m.group(2).lower()
        node_id = m.group(4)
        while stack and stack[-1][0] >= depth:
            stack.pop()
        if not stack:
            path = f"/{tag}[0]"
            counters = {}
        else:
            parent = stack[-1]
            index = parent[3].get(tag, 0)
            parent[3][tag] = index + 1
            path = f"{parent[2]}/{tag}[{index}]"
            counters = {}
        stack.append((depth, tag, path, counters))
        if node_id in rects:
            x, y, w, h = rects[node_id]
            paths[path] = {"path": path, "tag": tag, "x": x, "y": y, "w": w, "h": h}
    state = http_text(NCT_HTTP + "/state")
    viewport = None
    for line in state.splitlines():
        if line.startswith("last viewport:"):
            viewport = line.split(":", 1)[1].strip()
    return viewport, paths


# -------------------------------------------------------------------- report

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("url")
    parser.add_argument("--width", type=int, default=0,
                        help="ignored; width comes from the NCT app's measured viewport")
    parser.add_argument("--tolerance", type=float, default=1.5)
    parser.add_argument("--json", dest="json_out", default=None)
    args = parser.parse_args()

    # NCT first: its measured layout viewport defines the width Chrome is
    # pinned to, so the two viewports are comparable by construction.
    try:
        nct_viewport, nct = nct_boxes(args.url)
    except Exception as ex:
        print(f"nct side unreachable: {ex}", file=sys.stderr)
        return 2
    nct_width = int(str(nct_viewport).split("x")[0].strip())
    nct_height = int(str(nct_viewport).split("x")[1].strip()) if "x" in str(nct_viewport) else 900
    try:
        chrome_viewport, chrome = chrome_boxes(args.url, nct_width, nct_height)
    except Exception as ex:
        print(f"chrome side unreachable: {ex}", file=sys.stderr)
        return 2

    print(f"url: {args.url}")
    print(f"nct viewport: {nct_viewport}  chrome innerWidth: {chrome_viewport['w']}")
    if abs(chrome_viewport["w"] - nct_width) > 1:
        print("VIEWPORTS NOT COMPARABLE: widths differ by more than 1px; "
              "re-run tools/compare/launch-side-by-side.ps1 to equalize them.")
        return 2

    def is_svg_internal(path):
        # An element inside an <svg> subtree (the svg root itself is
        # not internal). Per docs/GEOMETRY-CONTRACT.md class 2, these
        # have no layout box by design: expected absent, not a failure.
        segments = [s for s in path.split("/") if s]
        for i, seg in enumerate(segments):
            if seg.startswith("svg["):
                return i < len(segments) - 1
        return False

    matched, mismatched, chrome_only, nct_only, expected_absent = [], [], [], [], []
    for path in sorted(set(chrome) | set(nct)):
        c, n = chrome.get(path), nct.get(path)
        if c is not None and (c["w"] == 0 and c["h"] == 0 or c["display"] == "none"):
            continue  # not rendered in Chrome either
        if c is not None and n is not None:
            delta = (n["x"] - c["x"], n["y"] - c["y"], n["w"] - c["w"], n["h"] - c["h"])
            row = {"path": path, "chrome": [c["x"], c["y"], c["w"], c["h"]],
                   "nct": [n["x"], n["y"], n["w"], n["h"]], "delta": list(delta)}
            (matched if max(abs(d) for d in delta) <= args.tolerance else mismatched).append(row)
        elif c is not None:
            row = {"path": path, "chrome": [c["x"], c["y"], c["w"], c["h"]]}
            (expected_absent if is_svg_internal(path) or c.get("detailsHidden") else chrome_only).append(row)
        else:
            nct_only.append({"path": path, "nct": [n["x"], n["y"], n["w"], n["h"]]})

    print(f"\nwithin tolerance ({args.tolerance}px): {len(matched)}")
    print(f"mismatched: {len(mismatched)}")
    for row in sorted(mismatched, key=lambda r: -max(abs(d) for d in r["delta"])):
        d = row["delta"]
        print(f"  {row['path']}\n    chrome {row['chrome']}  nct {row['nct']}  delta dx={d[0]:.1f} dy={d[1]:.1f} dw={d[2]:.1f} dh={d[3]:.1f}")
    print(f"in chrome, no NCT box: {len(chrome_only)}")
    for row in chrome_only:
        print(f"  {row['path']}  chrome {row['chrome']}")
    print(f"expected absent (no box by design: SVG internals class 2, closed-details content class 3): {len(expected_absent)}")
    for row in expected_absent:
        print(f"  {row['path']}  chrome {row['chrome']}")
    print(f"NCT box, not in chrome: {len(nct_only)}")
    for row in nct_only:
        print(f"  {row['path']}  nct {row['nct']}")

    if args.json_out:
        with open(args.json_out, "w", encoding="utf-8") as f:
            json.dump({"url": args.url, "width": args.width, "matched": matched,
                       "mismatched": mismatched, "chrome_only": chrome_only,
                       "expected_absent": expected_absent,
                       "nct_only": nct_only}, f, indent=1)
        print(f"\nwrote {args.json_out}")
    return 0 if not mismatched and not chrome_only else 1


if __name__ == "__main__":
    sys.exit(main())

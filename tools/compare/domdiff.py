#!/usr/bin/env python3
"""DOM diff: NCT Browser's DOM against Chrome for Testing's DOM.

Both browsers are navigated to the same URL (Chrome pinned to NCT's
measured layout viewport, the same discipline as compare.py). Chrome's
DOM is serialized over CDP; NCT's comes from its debug server's /dom
dump. Trees are joined by DOM path (/html[0]/body[0]/p[1]) and compared
on structure, the attribute set the NCT dump probes (id, class, href,
src, rel, style, lang, dir), and each element's own text (direct text
children, whitespace-collapsed; NCT dump text is truncated, so text
compares by prefix).

Exit codes: 0 = DOMs identical at this level, 1 = differences, 2 = a
side unreachable.

    python tools/compare/domdiff.py https://example.com/
"""
import os
import re
import sys
import time

sys.stdout.reconfigure(encoding="utf-8", errors="replace")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from compare import Cdp, http_json, http_text, CDP_HTTP, NCT_HTTP  # noqa: E402

CHROME_DOM_JS = r"""
(() => {
  const ATTRS = ["id","class","href","src","rel","style","lang","dir"];
  const out = [];
  function ownText(el) {
    let t = "";
    for (const n of el.childNodes) if (n.nodeType === 3) t += n.data;
    return t.replace(/\s+/g, " ").trim();
  }
  function walk(el, path) {
    const attrs = {};
    for (const a of ATTRS) {
      const v = el.getAttribute && el.getAttribute(a);
      if (v !== null && v !== undefined) attrs[a] = v;
    }
    out.push({path: path, tag: el.tagName.toLowerCase(), attrs: attrs, text: ownText(el)});
    const counts = {};
    for (const child of el.children) {
      const tag = child.tagName.toLowerCase();
      const i = counts[tag] || 0; counts[tag] = i + 1;
      walk(child, path + "/" + tag + "[" + i + "]");
    }
  }
  walk(document.documentElement, "/html[0]");
  return out;
})()
"""

ELEMENT_LINE = re.compile(r"^(\s*)<([a-zA-Z0-9]+)([^>]*)> \[([^\]]+)\]")
TEXT_LINE = re.compile(r'^\s*"(.*)" \[\d+\]\s*$')
ATTR_PAIR = re.compile(r'([\w-]+)="([^"]*)"')


def norm(text):
    return re.sub(r"\s+", " ", text or "").strip()


def chrome_dom(url, width, height=900):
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
    time.sleep(0.8)
    result = cdp.call("Runtime.evaluate", expression=CHROME_DOM_JS, returnByValue=True)
    return {e["path"]: e for e in result["result"]["value"]}


def nct_dom(url):
    http_text(NCT_HTTP + "/navigate?url=" + urllib_quote(url), method="POST")
    deadline = time.time() + 30
    state = ""
    while time.time() < deadline:
        state = http_text(NCT_HTTP + "/state")
        if "fragments" in state and url.split("//")[-1].split("/")[0] in state:
            break
        time.sleep(0.4)
    time.sleep(0.5)
    viewport = ""
    for line in state.splitlines():
        if line.startswith("last viewport:"):
            viewport = line.split(":", 1)[1].strip()
    dump = http_text(NCT_HTTP + "/dom")
    nodes = {}
    stack = []  # (depth, tag, path, counters)
    for line in dump.splitlines():
        m = ELEMENT_LINE.match(line)
        if m:
            depth = len(m.group(1)) // 2
            tag = m.group(2).lower()
            attrs = dict(ATTR_PAIR.findall(m.group(3)))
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
            nodes[path] = {"path": path, "tag": tag, "attrs": attrs, "text": ""}
            continue
        t = TEXT_LINE.match(line)
        if t and stack:
            parent_path = stack[-1][2]
            if parent_path in nodes:
                raw = t.group(1).replace("\\n", " ").replace("\\t", " ")
                nodes[parent_path]["text"] = norm(nodes[parent_path]["text"] + " " + raw)
    return viewport, nodes


def urllib_quote(text):
    from urllib.parse import quote
    return quote(text, safe="")


def text_differs(chrome_text, nct_text):
    c, n = norm(chrome_text), norm(nct_text)
    if c == n:
        return False
    # NCT dump truncates long text (marked with a trailing '.' or '…')
    # and escapes control characters (a whitespace text node shows as
    # the two characters \n): after unescaping, a prefix counts as
    # the same text.
    shorter, longer = (n, c) if len(n) < len(c) else (c, n)
    return not (shorter and longer.startswith(shorter.rstrip(".…")))


def main():
    if len(sys.argv) < 2:
        print("usage: domdiff.py <url>")
        return 2
    url = sys.argv[1]
    try:
        viewport, nct = nct_dom(url)
    except Exception as ex:  # noqa: BLE001
        print(f"nct side unreachable: {ex}")
        return 2
    width = int(viewport.split("x")[0].strip()) if viewport else 940
    height = int(viewport.split("x")[1].strip()) if viewport and "x" in viewport else 900
    try:
        chrome = chrome_dom(url, width, height)
    except Exception as ex:  # noqa: BLE001
        print(f"chrome side unreachable: {ex}")
        return 2

    print(f"url: {url}")
    print(f"elements: chrome {len(chrome)}  nct {len(nct)}")

    only_chrome = sorted(set(chrome) - set(nct))
    only_nct = sorted(set(nct) - set(chrome))
    attr_diffs, text_diffs = [], []
    for path in sorted(set(chrome) & set(nct)):
        c, n = chrome[path], nct[path]
        for name in sorted(set(c["attrs"]) | set(n["attrs"])):
            if c["attrs"].get(name) != n["attrs"].get(name):
                attr_diffs.append((path, name, c["attrs"].get(name), n["attrs"].get(name)))
        if text_differs(c["text"], n["text"]):
            text_diffs.append((path, c["text"], n["text"]))

    print(f"\nin chrome, not in NCT: {len(only_chrome)}")
    for p in only_chrome:
        print(f"  {p} <{chrome[p]['tag']}> text='{chrome[p]['text'][:50]}'")
    print(f"in NCT, not in chrome: {len(only_nct)}")
    for p in only_nct:
        print(f"  {p} <{nct[p]['tag']}> text='{nct[p]['text'][:50]}'")
    print(f"attribute differences: {len(attr_diffs)}")
    for path, name, cv, nv in attr_diffs:
        print(f"  {path} @{name}: chrome={cv!r} nct={nv!r}")
    print(f"text differences: {len(text_diffs)}")
    for path, ct, nt in text_diffs:
        print(f"  {path}:\n    chrome: {ct[:90]}\n    nct:    {nt[:90]}")

    identical = not (only_chrome or only_nct or attr_diffs or text_diffs)
    print("\nDOMs identical at this level" if identical else "\nDOMs differ (see above)")
    return 0 if identical else 1


if __name__ == "__main__":
    sys.exit(main())

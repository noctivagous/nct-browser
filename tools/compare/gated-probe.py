import sys, re, time, urllib.request
sys.path.insert(0, r"C:\dev\nct-browser\tools\compare")
from compare import http_text, NCT_HTTP, _nct_request

def force_relayout():
    with urllib.request.urlopen(_nct_request(NCT_HTTP + "/screenshot.png"), timeout=30) as response:
        response.read()

# Usage: gated-probe.py <mode: blocked|early>
# Drives the running app (debug server) and the gated server (8794):
# navigates to the gated-image fixture, observes whether the new page
# is published before the slow image's gate is released, then releases
# the gate and observes the image's arrival in the layout.
#   blocked (pre-change baseline): the page must NOT be published
#     before release; it appears complete after release.
#   early (progressive): the page IS published before release (text
#     and the fast image laid out, the slow image still unsized);
#     after release the slow image takes its intrinsic size.
mode = sys.argv[1]
GATE = "http://127.0.0.1:8794"
PAGE = GATE + "/gated-image.html"

def plain(url):
    return urllib.request.urlopen(url, timeout=10).read().decode()

def node_of(element_id):
    txt = http_text(NCT_HTTP + "/dom")
    for line in txt.splitlines():
        if f'id="{element_id}"' in line:
            m = re.search(r"\[(\d+)\]", line)
            if m:
                return int(m.group(1))
    return None

def img_size(node):
    if node is None:
        return None
    # /fragments reads the last layout snapshot; the screenshot
    # endpoint forces a fresh layout (and paint) first.
    force_relayout()
    txt = http_text(NCT_HTTP + "/fragments")
    for line in txt.splitlines():
        if f" node={node} " in line and "text=" not in line:
            m = re.search(r"border=\([\d.]+,[\d.]+,([\d.]+)x([\d.]+)\)", line)
            if m:
                return (float(m.group(1)), float(m.group(2)))
    return None

def published():
    return "gate-heading" in http_text(NCT_HTTP + "/dom")

import urllib.parse
# Start from a neutral page so "published" can only mean the gated
# page replaced it (the previous page might BE the gated page from
# an earlier run, fully loaded, which would fake an early publish).
http_text(f"{NCT_HTTP}/navigate?url={urllib.parse.quote(GATE + '/neutral-fixture.html', safe='')}", method="POST")
for _ in range(40):
    time.sleep(0.25)
    if "neutral-marker" in http_text(NCT_HTTP + "/dom"):
        break
plain(GATE + "/reset")
http_text(f"{NCT_HTTP}/navigate?url={urllib.parse.quote(PAGE, safe='')}", method="POST")

t0 = time.time()
pub_before = False
for _ in range(24):
    time.sleep(0.25)
    if published():
        pub_before = True
        break
pub_ms = int((time.time() - t0) * 1000)
slow_node = node_of("slow-img") if pub_before else None
fast_node = node_of("fast-img") if pub_before else None
# The fast image (first in document order, ungated) should land and
# lay out while the slow one is still gated: poll briefly for it.
fast_pre = None
for _ in range(12):
    fast_pre = img_size(fast_node)
    if fast_pre == (60.0, 40.0):
        break
    time.sleep(0.25)
slow_pre = img_size(slow_node)
print(f"published_before_release={pub_before} at ~{pub_ms}ms slow_pre={slow_pre} fast_pre={fast_pre}")

plain(GATE + "/release/img1")
if slow_node is None:
    for _ in range(24):
        time.sleep(0.25)
        slow_node = node_of("slow-img")
        if slow_node is not None:
            break
arrived = False
for _ in range(40):
    time.sleep(0.25)
    if img_size(slow_node) == (120.0, 80.0):
        arrived = True
        break
arr_ms = int((time.time() - t0) * 1000)
print(f"slow image at intrinsic size after release={arrived} at ~{arr_ms}ms")

if mode == "blocked":
    ok = (not pub_before) and arrived
else:
    ok = pub_before and slow_pre != (120.0, 80.0) and fast_pre == (60.0, 40.0) and arrived
print("PROBE-" + ("PASS" if ok else "FAIL"))
sys.exit(0 if ok else 1)

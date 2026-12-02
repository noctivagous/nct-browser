# Section 5 bench probe: navigates the running app to a bench
# fixture and reports the pipeline's own stage timings for that
# generation (from the debug log), the bench server's observed
# peak image concurrency, and the final geometry summary from
# /fragments (the correctness reference across configurations).
#
#   python bench-probe.py <url> <tag> <expected-images>
# Completion is the page reaching its expected state: every
# expected image laid out at its intrinsic size. images_done_ms
# is the generation's last "stage images" elapsed at that point
# (the post-script pass's completion = total image completion).
# Prints one JSON object.
import json
import os
import re
import sys
import time
import urllib.parse
import urllib.request

sys.path.insert(0, r"C:\dev\nct-browser\tools\compare")
from compare import http_text, NCT_HTTP, _nct_request  # noqa: E402

BENCH = "http://127.0.0.1:8796"
LOG = os.path.join(os.environ["LOCALAPPDATA"], "NctBrowser", "debug.log")
url, tag = sys.argv[1], sys.argv[2]
expected = int(sys.argv[3]) if len(sys.argv) > 3 else 0


def bench(path):
    with urllib.request.urlopen(BENCH + path, timeout=10) as r:
        return r.read().decode()


def log_tail(offset):
    with open(LOG, encoding="utf-8", errors="replace") as f:
        f.seek(offset)
        return f.read()


def geometry():
    with urllib.request.urlopen(_nct_request(NCT_HTTP + "/screenshot.png"), timeout=30) as r:
        r.read()
    fragments = http_text(NCT_HTTP + "/fragments")
    boxes = re.findall(r"border=\(-?[\d.]+,-?[\d.]+,([\d.]+)x([\d.]+)\)", fragments)
    at_intrinsic = sum(1 for b in boxes if abs(float(b[0]) - 40) < 0.6 and abs(float(b[1]) - 20) < 0.6)
    return len(boxes), at_intrinsic


bench("/reset")
offset = os.path.getsize(LOG)
http_text(NCT_HTTP + "/navigate?url=" + urllib.parse.quote(url, safe=""), method="POST")

gen = None
published_ms = None
images_ms = None
fragments = 0
at_intrinsic = 0
deadline = time.time() + 25
while time.time() < deadline:
    text = log_tail(offset)
    pubs = re.findall(r"stage published gen=(\d+) elapsed=(\d+)ms", text)
    if pubs:
        gen, published_ms = int(pubs[-1][0]), int(pubs[-1][1])
        imgs = re.findall(rf"stage images gen={gen} elapsed=(\d+)ms", text)
        if imgs:
            images_ms = int(imgs[-1])
        fragments, at_intrinsic = geometry()
        if at_intrinsic >= expected and imgs:
            break
    time.sleep(0.25)

stats = json.loads(bench("/stats"))
print(json.dumps({
    "tag": tag, "gen": gen, "published_ms": published_ms, "images_done_ms": images_ms,
    "server_peak": stats["peak"], "server_count": stats["count"],
    "fragments": fragments, "images_at_intrinsic": at_intrinsic,
}))

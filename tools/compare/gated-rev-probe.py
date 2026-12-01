import sys, re, time, urllib.request, urllib.parse
sys.path.insert(0, r"C:\dev\nct-browser\tools\compare")
from compare import http_text, NCT_HTTP, _nct_request

# Two gated images: release the SECOND in document order first and
# verify it lands and lays out while the first is still gated
# (fetch completion order does not block or reorder application),
# then release the first and verify it lands too.
GATE = "http://127.0.0.1:8794"
PAGE = GATE + "/gated-rev.html"

def plain(url):
    return urllib.request.urlopen(url, timeout=10).read().decode()

def force_relayout():
    with urllib.request.urlopen(_nct_request(NCT_HTTP + "/screenshot.png"), timeout=30) as response:
        response.read()

def node_of(element_id):
    for line in http_text(NCT_HTTP + "/dom").splitlines():
        if f'id="{element_id}"' in line:
            m = re.search(r"\[(\d+)\]", line)
            if m:
                return int(m.group(1))
    return None

def img_size(node):
    if node is None:
        return None
    force_relayout()
    for line in http_text(NCT_HTTP + "/fragments").splitlines():
        if f" node={node} " in line and "text=" not in line:
            m = re.search(r"border=\([\d.]+,[\d.]+,([\d.]+)x([\d.]+)\)", line)
            if m:
                return (float(m.group(1)), float(m.group(2)))
    return None

def poll_size(node, want, tries=24):
    got = None
    for _ in range(tries):
        got = img_size(node)
        if got == want:
            return got
        time.sleep(0.25)
    return got

http_text(f"{NCT_HTTP}/navigate?url={urllib.parse.quote(GATE + '/neutral-fixture.html', safe='')}", method="POST")
for _ in range(40):
    time.sleep(0.25)
    if "neutral-marker" in http_text(NCT_HTTP + "/dom"):
        break
plain(GATE + "/reset")
http_text(f"{NCT_HTTP}/navigate?url={urllib.parse.quote(PAGE, safe='')}", method="POST")
published = False
for _ in range(24):
    time.sleep(0.25)
    if "rev-heading" in http_text(NCT_HTTP + "/dom"):
        published = True
        break
print(f"published={published}")
a_node, b_node = node_of("rev-a"), node_of("rev-b")

plain(GATE + "/release/gb")
b_first = poll_size(b_node, (60.0, 40.0))
a_still = img_size(a_node)
print(f"after releasing B first: b={b_first} a={a_still}")
plain(GATE + "/release/ga")
a_late = poll_size(a_node, (120.0, 80.0))
print(f"after releasing A: a={a_late}")

ok = published and b_first == (60.0, 40.0) and a_still != (120.0, 80.0) and a_late == (120.0, 80.0)
print("PROBE-" + ("PASS" if ok else "FAIL"))
sys.exit(0 if ok else 1)

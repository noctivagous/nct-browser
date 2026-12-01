import sys
sys.path.insert(0, r"C:\dev\nct-browser\tools\compare")
from compare import http_text, NCT_HTTP
import urllib.parse, time

# Usage: net-probe.py <page-url> <expect: injected|blocked>
url, expect = sys.argv[1], sys.argv[2]
http_text(f"{NCT_HTTP}/navigate?url={urllib.parse.quote(url, safe='')}", method="POST")
ready = False
for _ in range(60):
    time.sleep(0.4)
    if "fragments" in http_text(NCT_HTTP + "/state"):
        ready = True
        break
time.sleep(1.0)
dom = http_text(NCT_HTTP + "/dom")
diag = http_text(NCT_HTTP + "/diagnostics")
injected = "net-injected" in dom
denied = "capability is unavailable" in diag
print(f"ready={ready} injected={injected} denied-diagnostic={denied}")
if expect == "injected":
    ok = ready and injected and not denied
else:
    ok = ready and not injected and denied
print("PROBE-" + ("PASS" if ok else "FAIL"))
sys.exit(0 if ok else 1)

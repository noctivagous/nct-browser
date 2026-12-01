# Deterministic gated file server for progressive-presentation tests.
# Serves a directory like a static file server, except paths under
# /gate/<name>/<rest> block until /release/<name> is requested.
# /reset clears all gates (released gates re-arm for the next run).
# Usage: gated-server.py <root-dir> [port]
import sys, threading
from http.server import ThreadingHTTPServer, SimpleHTTPRequestHandler
from functools import partial

gates = {}
gates_lock = threading.Lock()

def gate_event(name):
    with gates_lock:
        return gates.setdefault(name, threading.Event())

LOG_PATH = None

def logline(text):
    if LOG_PATH:
        with open(LOG_PATH, "a") as f:
            f.write(text + "\n")

class Handler(SimpleHTTPRequestHandler):
    def do_GET(self):
        import time as _time
        logline(f"{_time.strftime('%H:%M:%S')}.{int(_time.time()*1000)%1000:03d} GET {self.path}")
        if self.path.startswith("/release/"):
            gate_event(self.path.split("/")[2]).set()
            self.send_response(200); self.end_headers(); self.wfile.write(b"released")
            return
        if self.path.startswith("/reset"):
            with gates_lock: gates.clear()
            self.send_response(200); self.end_headers(); self.wfile.write(b"reset")
            return
        if self.path.startswith("/gate/"):
            parts = self.path.split("/", 3)
            name, rest = parts[2], parts[3]
            logline(f"  gate {name}: waiting")
            if not gate_event(name).wait(timeout=180):
                self.send_response(504); self.end_headers(); self.wfile.write(b"gate timeout")
                return
            logline(f"  gate {name}: released, serving {rest}")
            self.path = "/" + rest
        super().do_GET()
    def log_message(self, *args):
        pass

class Server(ThreadingHTTPServer):
    # No address reuse: a stale instance must fail loudly here
    # rather than silently share the port (SO_REUSEADDR on Windows
    # otherwise lets two servers split requests between them, and
    # their gate states diverge).
    allow_reuse_address = False

root = sys.argv[1]
port = int(sys.argv[2]) if len(sys.argv) > 2 else 8794
if len(sys.argv) > 3:
    LOG_PATH = sys.argv[3]
Server(("127.0.0.1", port), partial(Handler, directory=root)).serve_forever()

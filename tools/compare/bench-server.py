# Section 5 bench server: deterministic fixtures for comparing
# the legacy image path with the scheduler pilot under identical
# conditions. Serves an image-heavy page, a script-populated
# shell, and a long-text page from memory; image responses carry
# a fixed delay so concurrency is observable server-side.
#
#   python bench-server.py [port]        (default 8796)
#   GET /heavy?n=40&delay=30   page with n images
#   GET /shell?n=12&delay=30   page whose script inserts n images
#   GET /longtext              300-paragraph text page
#   GET /img?i=k&delay=30      the standard 40x20 PNG, delayed
#   GET /stats                 {"peak": int, "count": int}
#   GET /reset                 zero the counters
import base64
import json
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse, parse_qs

PNG = base64.b64decode(
    "iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR4nO3NMQ0AAAwEofdvupVxCwk7uy3RrGKxWCwWi8WJB336HQ594lo5AAAAAElFTkSuQmCC")

lock = threading.Lock()
state = {"running": 0, "peak": 0, "count": 0}


class Handler(BaseHTTPRequestHandler):
    # HTTP/1.1 with explicit Content-Length: the browser's
    # HttpClient pools connections, and an HTTP/1.0 close-per-
    # response server makes the first burst of a fresh process
    # fail a few sends on reused closed connections (observed:
    # "error occurred while sending the request" on both image
    # paths equally — a fixture artifact, not a browser signal).
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def _send(self, body, content_type):
        self.send_response(200)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        parsed = urlparse(self.path)
        q = parse_qs(parsed.query)
        delay = int(q.get("delay", ["30"])[0]) / 1000.0
        if parsed.path == "/img":
            with lock:
                state["running"] += 1
                state["count"] += 1
                state["peak"] = max(state["peak"], state["running"])
            try:
                time.sleep(delay)
                self._send(PNG, "image/png")
            finally:
                with lock:
                    state["running"] -= 1
        elif parsed.path == "/heavy":
            n = int(q.get("n", ["40"])[0])
            imgs = "".join(f'<img src="/img?i={i}&delay={int(delay * 1000)}">' for i in range(n))
            self._send(f"<html><body><p>heavy</p>{imgs}</body></html>".encode(), "text/html")
        elif parsed.path == "/shell":
            n = int(q.get("n", ["12"])[0])
            # A classic script at the end of body: it runs during
            # the pipeline's script stage, so the inserted images
            # are discovered by the post-script collection pass.
            # (A DOMContentLoaded handler would insert them after
            # that pass has already snapshotted its targets.)
            script = (
                "<script>"
                f"for (var i = 0; i < {n}; i++) {{ var im = document.createElement('img');"
                f" im.setAttribute('src', '/img?i=' + i + '&delay={int(delay * 1000)}'); document.body.appendChild(im); }}"
                "</script>")
            self._send(f"<html><body><p>shell</p>{script}</body></html>".encode(), "text/html")
        elif parsed.path == "/longtext":
            paras = "".join(f"<p>Paragraph {i} of the long document, with enough plain text to wrap across the measure of the page and take vertical space.</p>" for i in range(300))
            self._send(f"<html><body>{paras}</body></html>".encode(), "text/html")
        elif parsed.path == "/stats":
            with lock:
                snapshot = dict(state)
            self._send(json.dumps(snapshot).encode(), "application/json")
        elif parsed.path == "/reset":
            with lock:
                state.update(running=0, peak=0, count=0)
            self._send(b"ok", "text/plain")
        else:
            self.send_response(404)
            self.end_headers()


if __name__ == "__main__":
    import sys
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 8796
    ThreadingHTTPServer(("127.0.0.1", port), Handler).serve_forever()

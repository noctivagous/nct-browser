#!/usr/bin/env python3
"""Capture front-info site data: headless screenshot (webp) + load stats.

Usage:
    python capture.py [--chrome PATH] [--port PORT] [--profile-dir DIR]
                      [--limit N] [--redo] [--timeout SEC]
                      [--screenshot-mode viewport|full-document]

Reads sites.json, launches headless Chrome with remote debugging, visits
each site, and writes shot-<slug>.webp plus results.json (incrementally,
so interrupted runs resume). Results + tiers.json feed index.html.

Each site is loaded once by default (capture_config.LOAD_ATTEMPTS):
that single load is the full capture (screenshot + stats) and its
timing is the published load value. The median-of-3 mode is retained:
with --load-attempts 3, loads two and three are timing-only and the
published value is the median. The load metric is navigation start
-> the page's load event, read from the page's own
PerformanceNavigationTiming entry. The attempt values land in the
entry as loadMsAttempts (null for a failed attempt) and loadMsMedian
(the median of the successful attempts; in single-load mode the one
attempt's value, in multi-load mode present only when at least two
attempts succeeded).
"""
import argparse
import base64
import io
import json
import os
import re
import subprocess
import sys
import time
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))

# The rig's capture interpreter is an embedded distribution whose
# sys.path does not include this script's directory; put HERE on
# the path explicitly so the shared config imports wherever the
# scripts are copied to (publish.ps1 run dirs included).
sys.path.insert(0, HERE)
import capture_config


def slug_for(url):
    host = re.sub(r'^www\.', '', urllib.request.urlparse(url).hostname or 'site')
    return re.sub(r'[^a-z0-9]+', '-', host.lower()).strip('-')


def http_json(url, method='GET', timeout=15):
    req = urllib.request.Request(url, method=method)
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return json.loads(r.read().decode('utf-8'))


class CDP:
    def __init__(self, ws_url):
        import websocket
        self.ws = websocket.create_connection(ws_url, timeout=60)
        self.next_id = 0

    def call(self, method, params=None):
        self.ws.settimeout(60)
        self.next_id += 1
        call_id = self.next_id
        self.ws.send(json.dumps(
            {'id': call_id, 'method': method, 'params': params or {}}))
        while True:
            msg = json.loads(self.ws.recv())
            if msg.get('id') == call_id:
                if 'error' in msg:
                    raise RuntimeError(f'CDP {method}: {msg["error"]}')
                return msg.get('result', {})

    def note_failed(self, msg):
        m = msg.get('method')
        p = msg.get('params', {})
        if not hasattr(self, 'failed'):
            self.failed = []
        if m == 'Network.loadingFailed':
            self.failed.append({'requestId': p.get('requestId', ''),
                                'error': p.get('errorText', '')})
        elif m == 'Network.responseReceived':
            resp = p.get('response', {})
            if isinstance(resp.get('status'), int) and resp['status'] >= 400:
                self.failed.append({'url': resp.get('url', ''),
                                    'status': resp['status']})

    def wait_event(self, method, timeout=60):
        deadline = time.time() + timeout
        while time.time() < deadline:
            self.ws.settimeout(max(1, deadline - time.time()))
            try:
                msg = json.loads(self.ws.recv())
            except Exception:
                continue
            self.note_failed(msg)
            if msg.get('method') == method:
                return msg.get('params', {})
        raise TimeoutError(f'timed out waiting for {method}')

    def drain(self, seconds=2.0):
        end = time.time() + seconds
        if not hasattr(self, 'failed'):
            self.failed = []
        failed = self.failed
        while time.time() < end:
            self.ws.settimeout(max(0.5, end - time.time()))
            try:
                msg = json.loads(self.ws.recv())
            except Exception:
                continue
            self.note_failed(msg)
        seen = set()
        out = []
        for f in failed:
            key = f.get('url')
            if key not in seen:
                seen.add(key)
                out.append(f)
        return out

    def close(self):
        try:
            self.ws.close()
        except Exception:
            pass


def read_load_event_ms(cdp):
    """Navigation start -> load event in ms, from the page's own
    PerformanceNavigationTiming entry (its loadEventEnd is already
    relative to the navigation time origin). Falls back to the
    legacy performance.timing pair, which carries the same values.
    Returns None when neither is readable or the load event has
    not completed -- a timing attempt counts only with a real
    navigation-timing value, never a wall-clock substitute."""
    try:
        val = cdp.call('Runtime.evaluate', {
            'expression': ('(function(){var es=performance.'
                           'getEntriesByType("navigation");'
                           'if(es&&es.length&&es[0].loadEventEnd>0)'
                           'return es[0].loadEventEnd;'
                           'var t=performance.timing;'
                           'return (t&&t.loadEventEnd&&t.navigationStart)'
                           '?(t.loadEventEnd-t.navigationStart):0;})()'),
            'returnByValue': True})['result']['value']
    except Exception:
        return None
    if not val:
        return None
    return int(round(val))


def plain_result_line(entry, timeout):
    """One plain-language line per site for the operator watching
    the console: what happened, and on failure the cause as far as
    it is known. Console text only; results.json is unchanged."""
    slug = entry.get('slug', '?')
    if entry.get('ok'):
        line = f'  {slug}: captured OK'
        median = entry.get('loadMsMedian')
        n_attempts = len(entry.get('loadMsAttempts') or [])
        if median is not None:
            if n_attempts > 1:
                line += f' (load median {median} ms over {n_attempts} loads)'
            else:
                line += f' (load {median} ms, single load)'
        elif n_attempts > 1:
            line += (' (load time not measured: fewer than 2 of '
                     f'{n_attempts} loads timed)')
        else:
            line += ' (load time not measured: the load did not time)'
        if entry.get('load_timeout'):
            line += (f'; the page did not finish loading within '
                     f'{timeout}s, screenshot taken anyway')
        n_failed = len(entry.get('failedRequests') or [])
        if n_failed:
            line += f'; {n_failed} subresource request(s) failed'
        return line
    if entry.get('load_timeout'):
        cause = f'the page did not finish loading within {timeout}s'
    elif entry.get('error'):
        cause = f"capture error: {entry['error']}"
    else:
        cause = 'capture failed for an unknown reason'
    return f'  {slug}: FAILED -- {cause}'


def median_ms(values, min_successes=2):
    """Median of the successful (non-None) attempt values; None
    when fewer than min_successes attempts succeeded. Multi-load
    mode keeps the default of two; single-load mode passes 1, so
    the one attempt's value is itself the published figure."""
    vals = sorted(v for v in values if v is not None)
    if len(vals) < min_successes:
        return None
    n = len(vals)
    mid = n // 2
    if n % 2:
        return vals[mid]
    return (vals[mid - 1] + vals[mid]) / 2


def timing_one(cdp_port, site, timeout, width, height):
    """Timing-only load: navigate a fresh target, wait for the load
    event, read the navigation timing, close the target. No
    screenshot, no drain. Returns int ms, or None for a failed
    attempt (transport error, or the load event did not fire within
    the timeout)."""
    target = http_json(
        f'http://127.0.0.1:{cdp_port}/json/new?about:blank',
        method='PUT')['webSocketDebuggerUrl']
    cdp = CDP(target)
    cdp.failed = []
    try:
        cdp.call('Page.enable')
        cdp.call('Network.enable')
        cdp.call('Runtime.enable')
        cdp.call('Emulation.setDeviceMetricsOverride',
                 {'width': width, 'height': height,
                  'deviceScaleFactor': 1, 'mobile': False})
        cdp.call('Network.clearBrowserCache')
        cdp.call('Page.navigate', {'url': site['url']})
        try:
            cdp.wait_event('Page.loadEventFired', timeout=timeout)
        except TimeoutError:
            return None
        # loadEventEnd is stamped as the load event completes; poll
        # briefly in case the timing entry lags the CDP event.
        deadline = time.time() + 5
        while True:
            val = read_load_event_ms(cdp)
            if val is not None or time.time() >= deadline:
                return val
            time.sleep(0.25)
    except Exception:
        return None
    finally:
        cdp.close()
        try:
            http_json(
                f'http://127.0.0.1:{cdp_port}/json/close/{target.split("/")[-1]}',
                method='PUT')
        except Exception:
            pass


def capture_one(cdp_port, site, timeout, width, height, screenshot_mode):
    """Returns (entry_dict, png_bytes_or_None, attempt_ms_or_None).
    The attempt value is the full capture's own load metric
    (PerformanceNavigationTiming), or None when the load event did
    not fire within the timeout or no timing value was readable."""
    from urllib.parse import urlparse
    entry = {'name': site['name'], 'url': site['url'],
             'slug': slug_for(site['url']),
             'screenshotMode': screenshot_mode}
    target = http_json(
        f'http://127.0.0.1:{cdp_port}/json/new?about:blank',
        method='PUT')['webSocketDebuggerUrl']
    cdp = CDP(target)
    cdp.failed = []
    try:
        cdp.call('Page.enable')
        cdp.call('Network.enable')
        cdp.call('Runtime.enable')
        cdp.call('Emulation.setDeviceMetricsOverride',
                 {'width': width, 'height': height,
                  'deviceScaleFactor': 1, 'mobile': False})
        cdp.call('Network.clearBrowserCache')
        t0 = time.time()
        cdp.call('Page.navigate', {'url': site['url']})
        try:
            cdp.wait_event('Page.loadEventFired', timeout=timeout)
        except TimeoutError:
            entry['load_timeout'] = True
        failed = cdp.drain(2.0)
        wall_ms = int((time.time() - t0) * 1000)
        timing = cdp.call('Runtime.evaluate', {
            'expression': ('(function(){var t=performance.timing;'
                           'return {nav:t.navigationStart,'
                           'dom:t.domContentLoadedEventEnd,'
                           'load:t.loadEventEnd,'
                           'url:location.href};})()'),
            'returnByValue': True})['result']['value']
        nav = timing.get('nav') or 0
        entry['finalUrl'] = timing.get('url', site['url'])
        for k in ('dom', 'load'):
            v = timing.get(k)
            val = (v - nav) if v and nav else None
            if k == 'load' and val is None:
                val = wall_ms
            entry[k + 'TimeMs'] = val
        # The metric attempt for this load: the navigation-timing
        # value only. When the load event timed out above, the
        # attempt failed -- the wall-clock fallback recorded in
        # loadTimeMs is a capture statistic, not the metric.
        attempt = None
        if not entry.get('load_timeout'):
            attempt = read_load_event_ms(cdp)
        # captureBeyondViewport stays False in viewport mode: the
        # shot is the 1280x800 device-metrics viewport exactly.
        shot = cdp.call('Page.captureScreenshot',
                        {'format': 'png',
                         'captureBeyondViewport':
                             screenshot_mode == 'full-document'})
        png = base64.b64decode(shot['data'])
        entry['httpStatus'] = 200
        entry['failedRequests'] = failed
        entry['ok'] = True
        return entry, png, attempt
    except Exception as e:  # noqa - per-site errors must not stop the run
        entry['ok'] = False
        entry['error'] = f'{type(e).__name__}: {e}'[:300]
        return entry, None, None
    finally:
        cdp.close()
        try:
            http_json(
                f'http://127.0.0.1:{cdp_port}/json/close/{target.split("/")[-1]}',
                method='PUT')
        except Exception:
            pass


def to_webp(png_bytes, max_width=1280, quality=82):
    from PIL import Image
    img = Image.open(io.BytesIO(png_bytes)).convert('RGB')
    if img.width > max_width:
        img = img.resize((max_width, int(img.height * max_width / img.width)),
                         Image.LANCZOS)
    out = io.BytesIO()
    img.save(out, 'WEBP', quality=quality, method=4)
    return out.getvalue()


def assert_shot_size(path, expected):
    """Fail the run loudly if a written screenshot is not exactly
    the expected size (the viewport-mode dimension contract)."""
    from PIL import Image
    with Image.open(path) as img:
        size = img.size
    if size != expected:
        print(f'ERROR: {path} is {size[0]}x{size[1]}, expected '
              f'{expected[0]}x{expected[1]} (viewport mode)',
              file=sys.stderr)
        raise SystemExit(3)


def load_json(path, default):
    try:
        with open(path, encoding='utf-8') as f:
            return json.load(f)
    except (OSError, ValueError):
        return default


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument('--chrome',
                    default=('C:\\dev\\chrome-for-testing\\158.0.8127.88\\'
                             'chrome-win64\\chrome.exe'))
    ap.add_argument('--port', type=int, default=9334)
    ap.add_argument('--profile-dir', default=None)
    ap.add_argument('--limit', type=int, default=0)
    ap.add_argument('--only', default=None)
    ap.add_argument('--redo', action='store_true')
    ap.add_argument('--timeout', type=int, default=45)
    ap.add_argument('--load-attempts', type=int,
                    default=capture_config.LOAD_ATTEMPTS,
                    help='loads per site for the load metric: 1 (the '
                         'default) publishes the capture load itself; '
                         '3 restores the median-of-3 mode, with loads '
                         'two and three timing-only')
    ap.add_argument('--screenshot-mode',
                    default=capture_config.SCREENSHOT_MODE,
                    choices=('viewport', 'full-document'),
                    help='region to capture (default: the shared '
                         'capture_config value)')
    args = ap.parse_args(argv)
    if args.load_attempts < 1:
        ap.error('--load-attempts must be at least 1')

    all_sites = load_json(os.path.join(HERE, 'sites.json'), [])
    sites = list(all_sites)
    if args.only:
        sites = [s for s in sites if slug_for(s['url']) == args.only]
    if args.limit:
        sites = sites[:args.limit]
    results_path = os.path.join(HERE, 'results.json')
    prev = {r.get('slug'): r for r in load_json(results_path, [])}
    results = []
    run_slugs = set()
    run_started = time.time()
    run_ok = 0
    run_failed = []
    run_skipped = 0
    print('=' * 68, flush=True)
    print('Front-info capture -- Chrome pass', flush=True)
    print(f'Started: {time.strftime("%Y-%m-%d %H:%M:%S")}', flush=True)
    print(f'Capturing {len(sites)} site(s); the list comes from '
          f'{os.path.join(HERE, "sites.json")}', flush=True)
    print(f'Output directory: {HERE}', flush=True)
    print(f'Screenshot mode: {args.screenshot_mode} '
          f'({capture_config.CAPTURE_WIDTH}x'
          f'{capture_config.CAPTURE_HEIGHT})', flush=True)
    print('=' * 68, flush=True)
    profile = args.profile_dir or os.path.join(HERE, '.chrome-profile')
    os.makedirs(profile, exist_ok=True)

    chrome = subprocess.Popen(
        [args.chrome, '--headless=new', '--no-first-run',
         '--no-default-browser-check',
         f'--remote-debugging-port={args.port}',
         f'--user-data-dir={profile}', 'about:blank'])
    try:
        for i in range(60):
            try:
                http_json(f'http://127.0.0.1:{args.port}/json/version')
                break
            except Exception:
                time.sleep(1)
        else:
            print('chrome debugger port never came up', file=sys.stderr)
            return 2
        for site in sites:
            slug = slug_for(site['url'])
            run_slugs.add(slug)
            if slug in prev and not args.redo:
                run_skipped += 1
                print(f'skip {slug} (have results; use --redo to refresh)')
                results.append(prev[slug])
                continue
            print(f'capture {slug} {site["url"]} ...', flush=True)
            entry, png, attempt = capture_one(
                args.port, site, args.timeout,
                capture_config.CAPTURE_WIDTH,
                capture_config.CAPTURE_HEIGHT, args.screenshot_mode)
            # With --load-attempts > 1, the extra loads are
            # timing-only and the metric is the median of the
            # attempts; with the default 1, the capture load above
            # is the only load and its value stands (see module
            # docstring).
            attempts = [attempt]
            for _ in range(args.load_attempts - 1):
                attempts.append(timing_one(
                    args.port, site, args.timeout,
                    capture_config.CAPTURE_WIDTH,
                    capture_config.CAPTURE_HEIGHT))
            entry['loadMsAttempts'] = attempts
            entry['loadMsMedian'] = median_ms(
                attempts,
                min_successes=1 if args.load_attempts == 1 else 2)
            entry['capturedAt'] = time.strftime('%Y-%m-%dT%H:%M:%S%z')
            if png:
                shot_path = os.path.join(HERE, f'shot-{slug}.webp')
                with open(shot_path, 'wb') as f:
                    f.write(to_webp(png))
                if args.screenshot_mode == 'viewport':
                    assert_shot_size(
                        shot_path,
                        (capture_config.CAPTURE_WIDTH,
                         capture_config.CAPTURE_HEIGHT))
                entry['shot'] = f'shot-{slug}.webp'
            results.append(entry)
            with open(results_path, 'w', encoding='utf-8') as f:
                json.dump(results, f, indent=1)
            if entry['ok']:
                run_ok += 1
            else:
                run_failed.append(entry)
            print(plain_result_line(entry, args.timeout), flush=True)
        for s in all_sites:
            if slug_for(s['url']) not in run_slugs and slug_for(
                    s['url']) in prev:
                results.append(prev[slug_for(s['url'])])
        with open(results_path, 'w', encoding='utf-8') as f:
            json.dump(results, f, indent=1)
    finally:
        chrome.terminate()
    elapsed = time.time() - run_started
    print('-' * 68, flush=True)
    print(f'Chrome pass finished in {elapsed:.0f}s: {run_ok} of '
          f'{run_ok + len(run_failed)} site(s) captured cleanly'
          f' ({run_skipped} skipped, already had results).',
          flush=True)
    if run_failed:
        print('Failed: ' + ', '.join(
            e.get('slug', '?') for e in run_failed), flush=True)
    print(f'Screenshots: shot-<site>.webp files in {HERE}', flush=True)
    print(f'Results file: {results_path}', flush=True)
    print(f'wrote {results_path} ({len(results)} sites)')
    return 0


if __name__ == '__main__':
    sys.exit(main())


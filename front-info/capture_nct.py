#!/usr/bin/env python3
"""Capture the top-25 sites with NCT Browser headless mode.

For each site in sites.json runs:
  Nct.Browser.App.exe --headless --url URL --screenshot nct-shot-<slug>.webp
    --diagnostics nct-diagnostics-<slug>.txt --log nct-log-<slug>.txt
    --width 1280 --height 800
and records wall-clock time, exit code and diagnostics into
results-nct.json (same shape as results.json).

The browser's full report (--report: every element's computed
styles, fragments and diagnostics as one JSON) is NOT part of the
default capture. Its elements payload was ~99% of a capture run's
bytes and nothing downstream reads it, so it was separated out on
2026-12-08: the two fields this script used to lift from the
report -- the final URL and the diagnostics -- now come from the
--log output (final_url_from_log) and the --diagnostics text
(diagnostics_from_text), which carry the same data. The full
report remains available on demand from the publish workshop's
capture-report.ps1 (a local pipeline tool, not in this repo),
which invokes --report for a named site when an investigation
needs per-element computed styles.

Each site is loaded once by default (capture_config.LOAD_ATTEMPTS):
that single load is the full capture and its timing is the published
load value. The median-of-3 mode is retained: with --load-attempts 3,
loads two and three are timing-only runs (navigation + the run's
--log output, no screenshot, no report) and the published value is
the median. The load metric is
navigation start -> the page's load event on the engine's own
navigation clock: the engine stamps its PerformanceTiming
loadEventEnd at the end of the navigation pipeline, and the [nav]
stage record in the --log output carries that stamp's offset from
navigation start for the main context (see parse_load_event_ms).
The attempt values land in the entry as loadMsAttempts (null
for a failed attempt) and loadMsMedian (the median of the successful
attempts; in single-load mode the one attempt's value, in multi-load
mode present only when at least two attempts succeeded). The entry's
loadTimeMs stays what it always was -- the wall-clock of the whole
capture subprocess -- and is NOT the metric.

Tranche P appends the phase split as entry['phaseMs']: absolute
context-clock offsets {fetch, parse, styles, images, scripts,
settled, shot} plus layout {passes, totalMs, maxMs} for the main
generation (see parse_phase_split for the pinned shape). The
browser logs settled/shot itself; each attempt also redirects its
incremental debug log (NCT_BROWSER_LOG) to a per-run file so a
killed load still yields a partial split.

A page load is budgeted per site (user ruling, 2026-12-08): all of
a site's load attempts together get LOAD_BUDGET_SEC (120 s) of wall
clock, measured from the first attempt's start. Each attempt's
timeout is capped at the budget, and a later attempt starts only
while budget remains, so a page that never finishes loading can no
longer multiply the per-attempt timeout by the attempt count
(the old shape was 3 x 150 s = 450 s). A first attempt stopped by
the budget records its timeout with the budget named, exactly as
other load timeouts are recorded.

Usage: python capture_nct.py [--exe PATH] [--timeout SEC] [--redo] [--only SLUG|--limit N]
    [--screenshot-mode viewport|full-document]
"""
import argparse
import json
import os
import re
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))

# The rig's capture interpreter is an embedded distribution whose
# sys.path does not include this script's directory; put HERE on
# the path explicitly so the shared config imports wherever the
# scripts are copied to (publish.ps1 run dirs included).
sys.path.insert(0, HERE)
import capture_config


def _snapshot_exe():
    """The current published snapshot's exe: line 1 of the snapshot
    pointer file the publish pipeline itself resolves (publish.ps1
    $Config SnapshotPointer). Returns None when unreadable."""
    pointer = r'C:\dev\nct-browser-snapshots\current-debug.txt'
    try:
        with open(pointer, encoding='utf-8') as f:
            for line in f:
                line = line.strip()
                if line:
                    return line
    except OSError:
        pass
    return None


# Default exe: the published snapshot the pipeline uses. (The old
# default pointed at a retired slice checkout whose build predates
# --screenshot-mode, so a bare manual run failed; the pipeline was
# unaffected because it always passes --exe explicitly.)
DEFAULT_EXE = _snapshot_exe() or (
    r'C:\Users\jprat\Documents\GitHub\nct-browser\src\Nct.Browser.App'
    r'\bin\Debug\net10.0-windows10.0.19041.0\win-x64'
    r'\Nct.Browser.App.exe')

# Per-site load budget in seconds (user ruling, 2026-12-08: a web
# page load in this capture script must not exceed 2 minutes). All
# of a site's load attempts share this one wall-clock budget,
# measured from the first attempt's start: each attempt's timeout
# is capped at it, and a retry starts only while budget remains.
LOAD_BUDGET_SEC = 120


def slug_for(url):
    from urllib.parse import urlparse
    host = urlparse(url).hostname or 'site'
    if host.startswith('www.'):
        host = host[4:]
    out = []
    for ch in host.lower():
        out.append(ch if ch.isalnum() else '-')
    return ''.join(out).strip('-')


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


NAV_PUBLISHED = re.compile(r'published page context gen=(\d+) uri=(\S*)')
NAV_STAGE = re.compile(r'stage (\S+) gen=(\d+) elapsed=(\d+)ms')


def parse_load_event_ms(log_path, final_url):
    """The engine's load-event time for the top-level navigation,
    read from a headless run's --log output. The engine stamps
    PerformanceTiming loadEventEnd immediately after the navigation
    pipeline's final ('scripts') stage, on the context clock that
    starts at navigation start, so the main context's 'scripts'
    stage elapsed IS the load-event offset (the same value the
    page's performance.timing reports, minus navigationStart). The
    main context is the generation whose published URI matches the
    navigation's final URL; failing that, the lowest generation
    with a completed pipeline. Returns None when no completed
    pipeline is recorded (a failed navigation stamps nothing)."""
    try:
        with open(log_path, encoding='utf-8', errors='replace') as f:
            text = f.read()
    except OSError:
        return None
    published = {}
    stages = {}
    for line in text.splitlines():
        m = NAV_PUBLISHED.search(line)
        if m:
            published[int(m.group(1))] = m.group(2)
        m = NAV_STAGE.search(line)
        if m:
            stages.setdefault(int(m.group(2)), {})[m.group(1)] = \
                int(m.group(3))
    candidates = [g for g, st in stages.items() if 'scripts' in st]
    if not candidates:
        return None
    gen = None
    for g in candidates:
        if final_url and published.get(g) == final_url:
            gen = g
            break
    if gen is None:
        gen = min(candidates)
    return stages[gen]['scripts']


def final_url_from_log(log_path):
    """The navigation's final URL, read from the capture's --log
    output: the published URI of the most recent page context whose
    navigation pipeline completed (a context with a 'scripts'
    stage record). This replaces the --report JSON's url field,
    which the default capture no longer requests. On the
    2026-12-08 evidence (the 27 report-bearing sites of the 12:11
    publish run) the two agree exactly -- every capture published
    exactly one completed context. Returns None when no completed
    context is recorded (a failed navigation publishes none)."""
    try:
        with open(log_path, encoding='utf-8', errors='replace') as f:
            text = f.read()
    except OSError:
        return None
    published = {}
    stages = {}
    for line in text.splitlines():
        m = NAV_PUBLISHED.search(line)
        if m:
            published[int(m.group(1))] = m.group(2)
        m = NAV_STAGE.search(line)
        if m:
            stages.setdefault(int(m.group(2)), {})[m.group(1)] = \
                int(m.group(3))
    done = [g for g, st in stages.items()
            if 'scripts' in st and g in published]
    if not done:
        return None
    return published[max(done)]


NAV_LAYOUT = re.compile(r'phase timings gen=(\d+):.*?total=(\d+)ms')


# Pinned export shape for the per-load phase split (Tranche P).
# Absolute context-clock offsets (ms from navigation start), NOT
# deltas: pipeline stages overlap (images re-run after scripts
# start), so differencing misleads. Null when the stage never
# logged. scripts IS the load event (see parse_load_event_ms).
# layout counts every [layout] phase-timings line for the main
# generation and sums their totals -- a very large document
# re-lays-out once per pass, so the pass count carries that
# diagnosis. partial=True marks splits read from the incremental
# live log after the run was killed (settled/shot cannot exist
# there); success-path splits come from the --log file.
# fetch covers the top-level document fetch; subresource fetches
# fold into the styles/images/scripts stages that await them.
def parse_phase_split(log_text, final_url, partial=False):
    published = {}
    stages = {}
    layouts = {}
    for line in log_text.splitlines():
        m = NAV_PUBLISHED.search(line)
        if m:
            published[int(m.group(1))] = m.group(2)
        m = NAV_STAGE.search(line)
        if m:
            stages.setdefault(int(m.group(2)), {})[m.group(1)] = \
                int(m.group(3))
        m = NAV_LAYOUT.search(line)
        if m:
            layouts.setdefault(int(m.group(1)), []).append(int(m.group(2)))
    if not stages:
        return None
    done = [g for g, st in stages.items() if 'scripts' in st]
    gen = None
    if final_url:
        for g in done:
            if published.get(g) == final_url:
                gen = g
                break
    if gen is None:
        gen = min(done) if done else min(stages)
    st = stages[gen]
    lays = layouts.get(gen, [])
    return {
        'gen': gen,
        'partial': partial,
        'fetch': st.get('fetch'),
        'parse': st.get('parse'),
        'styles': st.get('styles'),
        'images': st.get('images'),
        'scripts': st.get('scripts'),
        'settled': st.get('settled'),
        'shot': st.get('shot'),
        'layout': ({'passes': len(lays),
                    'totalMs': sum(lays),
                    'maxMs': max(lays)} if lays else None),
    }


def read_text(path):
    try:
        with open(path, encoding='utf-8', errors='replace') as f:
            return f.read()
    except OSError:
        return None


# The browser's --diagnostics text carries the same five
# diagnostic lists the --report JSON used to embed, under these
# section headers (the dashes are U+2014, written as escapes so
# this file stays ASCII). The file opens with the navigation
# diagnostics verbatim; the trailing log-tail section has no
# counterpart in the report's diagnostics and is excluded.
_DIAG_SECTIONS = {
    '\u2014 stylesheet \u2014': 'styles',
    '\u2014 images \u2014': 'images',
    '\u2014 scripts (last run) \u2014': 'scripts',
    '\u2014 layout \u2014': 'layout',
}
_DIAG_TAIL = '\u2014 import + navigation (from the log) \u2014'
_DIAG_ORDER = ('navigation', 'styles', 'images', 'scripts', 'layout')


def diagnostics_from_text(diag_path):
    """The capture's diagnostics as the flattened '[section] item'
    list results-nct.json carries in failedRequests -- the same
    list the --report JSON's diagnostics object used to produce,
    read from the --diagnostics text instead. Diagnostic entries
    are single-line, non-empty messages, so blank lines are
    separators and are skipped. Returns [] when the file is
    absent (a capture that died before writing it)."""
    try:
        with open(diag_path, encoding='utf-8', errors='replace') as f:
            lines = f.read().splitlines()
    except OSError:
        return []
    buckets = {k: [] for k in _DIAG_ORDER}
    current = 'navigation'
    for line in lines:
        if line == _DIAG_TAIL:
            break
        if line in _DIAG_SECTIONS:
            current = _DIAG_SECTIONS[line]
            continue
        if line:
            buckets[current].append(line)
    out = []
    for k in _DIAG_ORDER:
        out.extend(f'[{k}] {x}' for x in buckets[k])
    return out


def plain_result_line(entry, timeout):
    """One plain-language line per site for the operator watching
    the console: what happened, and on failure the cause as far as
    it is known (the same classification publish.ps1's failure
    lines use). Console text only; results-nct.json is unchanged."""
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
        return line
    err = entry.get('error') or ''
    code = entry.get('exitCode')
    if 'timeout' in err:
        cause = (f'the browser did not finish loading within the '
                 f'allotted time ({timeout}s) and was stopped')
    elif code is not None and (code < 0 or code >= 2147483648):
        cause = f'the browser crashed (exit code {code})'
    elif err:
        cause = f'capture failed: {err}'
    else:
        cause = 'capture failed (no screenshot was produced)'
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


def child_env(live_path):
    """Per-attempt incremental debug log: the browser appends every
    debug line to NCT_BROWSER_LOG as it runs, so a killed load
    still leaves its pipeline stages behind for the phase split.
    A fresh path per attempt keeps attribution exact."""
    try:
        # Truncate, never append: the browser only appends, so a
        # stale file from an earlier attempt would merge two runs.
        if os.path.exists(live_path):
            os.remove(live_path)
    except OSError:
        pass
    env = dict(os.environ)
    env['NCT_BROWSER_LOG'] = live_path
    return env


def timing_attempt(exe, url, timeout, log_path, final_url,
                   live_path=None):
    """Timing-only load: a fresh headless process navigates and
    writes its --log output; the load metric is parsed from the
    log. No screenshot, no report, no layout outputs. Returns int
    ms, or None for a failed attempt (timeout, nonzero exit, or no
    completed navigation pipeline in the log)."""
    cmd = [exe, '--headless', '--url', url,
           '--width', str(capture_config.CAPTURE_WIDTH),
           '--height', str(capture_config.CAPTURE_HEIGHT),
           '--screenshot-mode', capture_config.SCREENSHOT_MODE,
           '--log', log_path]
    try:
        p = subprocess.run(cmd, capture_output=True, text=True,
                           timeout=timeout,
                           env=child_env(live_path) if live_path else None)
    except subprocess.TimeoutExpired:
        return None
    if p.returncode != 0:
        return None
    return parse_load_event_ms(log_path, final_url)


def main(argv=None):
    ap = argparse.ArgumentParser(description='NCT headless capture')
    ap.add_argument('--exe', default=DEFAULT_EXE)
    ap.add_argument('--timeout', type=int, default=150)
    ap.add_argument('--load-attempts', type=int,
                    default=capture_config.LOAD_ATTEMPTS,
                    help='loads per site for the load metric: 1 (the '
                         'default) publishes the capture load itself; '
                         '3 restores the median-of-3 mode, with loads '
                         'two and three timing-only')
    ap.add_argument('--compare-layout', action='store_true',
                    help='also emit --layout/--chrome-layout/--layout-compare')
    ap.add_argument('--chrome-path',
                    default=(r'C:\dev\chrome-for-testing\158.0.8127.88'
                             r'\chrome-win64\chrome.exe'))
    ap.add_argument('--layout-tolerance', type=float, default=1.0)
    ap.add_argument('--redo', action='store_true')
    ap.add_argument('--only', default=None)
    ap.add_argument('--limit', type=int, default=0)
    ap.add_argument('--screenshot-mode',
                    default=capture_config.SCREENSHOT_MODE,
                    choices=('viewport', 'full-document'),
                    help='region the NCT exe captures (default: the '
                         'shared capture_config value)')
    args = ap.parse_args(argv)
    if args.load_attempts < 1:
        ap.error('--load-attempts must be at least 1')

    # Front-info runs capture in the configured mode only: a
    # different effective mode would silently break the comparison
    # contract, so refuse to run rather than capture the wrong
    # region.
    if args.screenshot_mode != capture_config.SCREENSHOT_MODE:
        print(f'ERROR: --screenshot-mode {args.screenshot_mode} does '
              f'not match the front-info configuration '
              f'({capture_config.SCREENSHOT_MODE})', file=sys.stderr)
        return 2

    all_sites = load_json(os.path.join(HERE, 'sites.json'), [])
    sites = list(all_sites)
    if args.only:
        sites = [s for s in sites if slug_for(s['url']) == args.only]
    if args.limit:
        sites = sites[:args.limit]
    out_path = os.path.join(HERE, 'results-nct.json')
    prev = {r.get('slug'): r for r in load_json(out_path, [])}
    results = []
    run_slugs = set()
    run_started = time.time()
    run_ok = 0
    run_failed = []
    run_skipped = 0
    print('=' * 68, flush=True)
    print('Front-info capture -- NCT Browser pass', flush=True)
    print(f'Started: {time.strftime("%Y-%m-%d %H:%M:%S")}', flush=True)
    print(f'Capturing {len(sites)} site(s); the list comes from '
          f'{os.path.join(HERE, "sites.json")}', flush=True)
    print(f'NCT executable: {args.exe}', flush=True)
    print(f'Output directory: {HERE}', flush=True)
    print('=' * 68, flush=True)

    try:
        rev = subprocess.run(
            ['git', '-C', os.path.dirname(args.exe),
             'rev-parse', '--short', 'HEAD'],
            capture_output=True, text=True, timeout=30)
        engine_rev = rev.stdout.strip() if rev.returncode == 0 else 'unknown'
    except Exception:
        engine_rev = 'unknown'

    for site in sites:
        slug = slug_for(site['url'])
        run_slugs.add(slug)
        if slug in prev and not args.redo:
            run_skipped += 1
            print(f'skip {slug} (have results; use --redo to refresh)')
            results.append(prev[slug])
            continue
        print(f'capture {slug} {site["url"]} ...', flush=True)
        entry = {'name': site['name'], 'url': site['url'], 'slug': slug,
                 'engine': f'nct@{engine_rev}',
                 'screenshotMode': args.screenshot_mode}
        shot = os.path.join(HERE, f'nct-shot-{slug}.webp')
        diag_file = os.path.join(HERE, f'nct-diagnostics-{slug}.txt')
        layout = os.path.join(HERE, f'nct-layout-{slug}.json')
        chrome_layout = os.path.join(HERE, f'chrome-layout-{slug}.json')
        compare = os.path.join(HERE, f'layout-compare-{slug}.json')
        log1 = os.path.join(HERE, f'nct-log-{slug}.txt')
        live1 = os.path.join(HERE, f'nct-livelog-{slug}.txt')
        attempt1 = None
        attempt_logs = []
        t0 = time.time()
        try:
            cmd = [args.exe, '--headless', '--url', site['url'],
                   '--screenshot', shot, '--diagnostics', diag_file,
                   '--log', log1,
                   '--width', str(capture_config.CAPTURE_WIDTH),
                   '--height', str(capture_config.CAPTURE_HEIGHT),
                   '--screenshot-mode', args.screenshot_mode]
            if args.compare_layout:
                cmd += ['--layout', layout, '--chrome-layout', chrome_layout,
                        '--layout-compare', compare,
                        '--chrome-path', args.chrome_path,
                        '--layout-tolerance', str(args.layout_tolerance)]
            attempt_timeout = min(args.timeout, LOAD_BUDGET_SEC)
            p = subprocess.run(
                cmd, capture_output=True, text=True,
                timeout=attempt_timeout, env=child_env(live1))
            entry['loadTimeMs'] = int((time.time() - t0) * 1000)
            entry['exitCode'] = p.returncode
            compared = False
            if args.compare_layout:
                cmp_probe = load_json(compare, {})
                summ_probe = (cmp_probe.get('summary', {}) if isinstance(
                    cmp_probe, dict) else {}) or {}
                compared = bool(
                    {k.lower() for k in summ_probe} & {
                        'compared', 'intersecting', 'disjoint',
                        'withintolerance', 'beyondtolerance'})
            # NOTE: --layout-compare exits 1 when boxes differ, which is a
            # successful comparison (not a crash), so a parsed compare file
            # counts as ok even with a nonzero exit code.
            entry['ok'] = bool(os.path.exists(shot)) and (
                p.returncode == 0 or compared)
            if not entry['ok']:
                err = (p.stderr or p.stdout or '').strip().splitlines()
                entry['error'] = '; '.join(err[-3:])[:300]
            try:
                entry['finalUrl'] = final_url_from_log(log1) or site['url']
                entry['failedRequests'] = diagnostics_from_text(diag_file)
                if args.compare_layout:
                    cmp = load_json(compare, {})
                    summ = (cmp.get('summary', {}) if isinstance(
                        cmp, dict) else {}) or {}
                    by_lower = {}
                    for sk, sv in summ.items():
                        by_lower[sk.lower().replace('_', '')] = sv
                    entry['layoutCompare'] = {}
                    for k in ('compared', 'intersecting', 'disjoint',
                              'withintolerance', 'beyondtolerance',
                              'onlyinnct', 'onlyinchrome',
                              'nctelements', 'chromeelements'):
                        if k in by_lower:
                            entry['layoutCompare'][k] = by_lower[k]
            except Exception as e:  # noqa - keep going
                entry['failedRequests'] = [f'diagnostics unreadable: {e}']
            # The full capture's own metric attempt comes from the
            # same instrument as the timing-only runs: the --log
            # stage record. A capture that did not complete its
            # navigation records no stamp, so the attempt fails.
            if entry['ok']:
                attempt1 = parse_load_event_ms(
                    log1, entry.get('finalUrl'))
            attempt_logs.append((log1, live1, attempt1 is not None))
        except subprocess.TimeoutExpired:
            entry['ok'] = False
            entry['loadTimeMs'] = int((time.time() - t0) * 1000)
            entry['error'] = (f'timeout after {attempt_timeout}s (killed); '
                              f'per-site load budget is '
                              f'{LOAD_BUDGET_SEC}s')
            entry['failedRequests'] = []
        # With --load-attempts > 1, the extra loads are timing-only
        # (see module docstring). They share the site's one load
        # budget with the first load:
        # an attempt starts only while budget remains, and its own
        # timeout is whatever budget is left (never more than the
        # per-attempt --timeout). An attempt the budget leaves no
        # room for lands as None, the value a failed attempt records.
        attempts = [attempt1]
        for n in range(2, args.load_attempts + 1):
            remaining = LOAD_BUDGET_SEC - (time.time() - t0)
            if remaining <= 0:
                attempts.append(None)
                continue
            logn = os.path.join(HERE, f'nct-log-{slug}-a{n}.txt')
            liven = os.path.join(HERE, f'nct-livelog-{slug}-a{n}.txt')
            val = timing_attempt(
                args.exe, site['url'], min(args.timeout, remaining),
                logn, entry.get('finalUrl'), liven)
            attempts.append(val)
            attempt_logs.append((logn, liven, val is not None))
        # Phase split (Tranche P): first completed attempt's --log,
        # else the killed first attempt's incremental live log
        # (partial: how far the pipeline got before the budget).
        entry['phaseMs'] = None
        for (lp, _, done) in attempt_logs:
            if done:
                text = read_text(lp)
                if text:
                    entry['phaseMs'] = parse_phase_split(
                        text, entry.get('finalUrl'))
                    break
        if entry['phaseMs'] is None:
            live_text = read_text(live1)
            if live_text:
                entry['phaseMs'] = parse_phase_split(
                    live_text, entry.get('finalUrl'), partial=True)
        entry['loadMsAttempts'] = attempts
        entry['loadMsMedian'] = median_ms(
            attempts, min_successes=1 if args.load_attempts == 1 else 2)
        entry['shot'] = f'nct-shot-{slug}.webp' if os.path.exists(shot) else None
        if entry['shot'] and args.screenshot_mode == 'viewport':
            assert_shot_size(shot, (capture_config.CAPTURE_WIDTH,
                                    capture_config.CAPTURE_HEIGHT))
        entry['capturedAt'] = time.strftime('%Y-%m-%dT%H:%M:%S%z')
        results.append(entry)
        with open(out_path, 'w', encoding='utf-8') as f:
            json.dump(results, f, indent=1)
        if entry['ok']:
            run_ok += 1
        else:
            run_failed.append(entry)
        print(plain_result_line(
            entry, min(args.timeout, LOAD_BUDGET_SEC)), flush=True)
    for s in all_sites:
        sl = slug_for(s['url'])
        if sl not in run_slugs and sl in prev:
            results.append(prev[sl])
    with open(out_path, 'w', encoding='utf-8') as f:
        json.dump(results, f, indent=1)
    elapsed = time.time() - run_started
    print('-' * 68, flush=True)
    print(f'NCT Browser pass finished in {elapsed:.0f}s: {run_ok} of '
          f'{run_ok + len(run_failed)} site(s) captured cleanly'
          f' ({run_skipped} skipped, already had results).',
          flush=True)
    if run_failed:
        print('Failed: ' + ', '.join(
            e.get('slug', '?') for e in run_failed), flush=True)
    print(f'Screenshots: nct-shot-<site>.webp files in {HERE}',
          flush=True)
    print(f'Results file: {out_path}', flush=True)
    print(f'wrote {out_path} ({len(results)} sites)')
    return 0


if __name__ == '__main__':
    sys.exit(main())

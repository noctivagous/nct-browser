#!/usr/bin/env python3
"""Capture the top-25 sites with NCT Browser headless mode.

For each site in sites.json runs:
  Nct.Browser.App.exe --headless --url URL --screenshot nct-shot-<slug>.webp
    --report nct-report-<slug>.json --width 1280 --height 800
and records wall-clock time, exit code and diagnostics into
results-nct.json (same shape as results.json).

Usage: python capture_nct.py [--exe PATH] [--timeout SEC] [--redo] [--only SLUG|--limit N]
    [--screenshot-mode viewport|full-document]
"""
import argparse
import json
import os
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
DEFAULT_EXE = (r'C:\Users\jprat\Documents\GitHub'
               r'\nct-browser-slice-control-metrics\src\Nct.Browser.App'
               r'\bin\Debug\net10.0-windows10.0.19041.0\win-x64'
               r'\Nct.Browser.App.exe')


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


def main(argv=None):
    ap = argparse.ArgumentParser(description='NCT headless capture')
    ap.add_argument('--exe', default=DEFAULT_EXE)
    ap.add_argument('--timeout', type=int, default=150)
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
            print(f'skip {slug} (have results; use --redo to refresh)')
            results.append(prev[slug])
            continue
        print(f'capture {slug} {site["url"]} ...', flush=True)
        entry = {'name': site['name'], 'url': site['url'], 'slug': slug,
                 'engine': f'nct@{engine_rev}',
                 'screenshotMode': args.screenshot_mode}
        shot = os.path.join(HERE, f'nct-shot-{slug}.webp')
        report = os.path.join(HERE, f'nct-report-{slug}.json')
        layout = os.path.join(HERE, f'nct-layout-{slug}.json')
        chrome_layout = os.path.join(HERE, f'chrome-layout-{slug}.json')
        compare = os.path.join(HERE, f'layout-compare-{slug}.json')
        t0 = time.time()
        try:
            cmd = [args.exe, '--headless', '--url', site['url'],
                   '--screenshot', shot, '--report', report,
                   '--width', str(capture_config.CAPTURE_WIDTH),
                   '--height', str(capture_config.CAPTURE_HEIGHT),
                   '--screenshot-mode', args.screenshot_mode]
            if args.compare_layout:
                cmd += ['--layout', layout, '--chrome-layout', chrome_layout,
                        '--layout-compare', compare,
                        '--chrome-path', args.chrome_path,
                        '--layout-tolerance', str(args.layout_tolerance)]
            p = subprocess.run(
                cmd, capture_output=True, text=True, timeout=args.timeout)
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
                rep = load_json(report, {})
                entry['finalUrl'] = rep.get('url', site['url'])
                diag = rep.get('diagnostics', {}) or {}
                errs = []
                for k, v in diag.items():
                    if isinstance(v, list):
                        errs.extend(f'[{k}] {x}' for x in v)
                entry['failedRequests'] = errs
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
                entry['failedRequests'] = [f'report unreadable: {e}']
        except subprocess.TimeoutExpired:
            entry['ok'] = False
            entry['loadTimeMs'] = int((time.time() - t0) * 1000)
            entry['error'] = f'timeout after {args.timeout}s (killed)'
            entry['failedRequests'] = []
        entry['shot'] = f'nct-shot-{slug}.webp' if os.path.exists(shot) else None
        if entry['shot'] and args.screenshot_mode == 'viewport':
            assert_shot_size(shot, (capture_config.CAPTURE_WIDTH,
                                    capture_config.CAPTURE_HEIGHT))
        entry['capturedAt'] = time.strftime('%Y-%m-%dT%H:%M:%S%z')
        results.append(entry)
        with open(out_path, 'w', encoding='utf-8') as f:
            json.dump(results, f, indent=1)
        print(f'  ok={entry["ok"]} load={entry.get("loadTimeMs")}ms '
              f'exit={entry.get("exitCode")}')
    for s in all_sites:
        sl = slug_for(s['url'])
        if sl not in run_slugs and sl in prev:
            results.append(prev[sl])
    with open(out_path, 'w', encoding='utf-8') as f:
        json.dump(results, f, indent=1)
    print(f'wrote {out_path} ({len(results)} sites)')
    return 0


if __name__ == '__main__':
    sys.exit(main())

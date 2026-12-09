# Scanline prototype: step / line-internal analysis over paired layout dumps.
# Read-only over C:\dev\cen1-census data. Writes only to C:\dev\scanline-proto.
import json, os, glob, statistics, sys

CENSUS = r'C:\dev\cen1-census'
OUTDIR = r'C:\dev\scanline-proto'

# ---- named parameters (the instrument as specified; nothing tuned silently) ----
BAND = 8.0          # stage band: successive-top gap that starts a new sweep cluster (given)
STEP_MIN = 4.0      # reporting threshold for a level: half the band
COHERENCE_TOL = 2.0 # a box agrees with its cluster level if within this of the median
COHERENCE_FRAC = 0.6# a cluster level is a STEP only if >= this fraction of boxes agree
RUN_AGREE = 2.0     # consecutive step clusters agreeing within this form one step run

def load_boxes(path):
    d = json.load(open(path, encoding='utf-8'))
    cat = d.get('primaryCategory', 'layout')
    boxes = []
    for e in d.get('elements', []):
        dd = e.get('layoutDelta') if cat == 'layout' else e.get('clientDelta')
        if dd is None:
            dd = e.get('delta') or {}
        crect = e['chrome'].get('layoutRect') if cat == 'layout' else e['chrome'].get('rect')
        if crect is None:
            crect = e['chrome'].get('rect') or e['chrome'].get('layoutRect')
        if crect is None:
            boxes.append({'id': e.get('stableId'), 'tag': e.get('tagName'),
                          'unpositioned': True,
                          'dx': dd.get('dx', 0), 'dy': dd.get('dy', 0),
                          'dw': dd.get('dw', 0), 'dh': dd.get('dh', 0)})
            continue
        boxes.append({
            'id': e.get('stableId'), 'tag': e.get('tagName'),
            'ctop': crect['top'], 'cbot': crect['bottom'],
            'cleft': crect['left'], 'cright': crect['right'],
            'ch': crect['height'], 'cw': crect['width'],
            'dx': dd.get('dx', 0), 'dy': dd.get('dy', 0),
            'dw': dd.get('dw', 0), 'dh': dd.get('dh', 0),
        })
    return boxes, cat

def edge_err(b, dy=None, dx=None):
    return max(abs(b['dx'] if dx is None else dx), abs(b['dy'] if dy is None else dy),
               abs(b['dw']), abs(b['dh']))

def median_run(slug):
    """Replicate cen1-analyze.py: runs sorted by median edge error, take the middle."""
    runs = []
    for r in (1, 2, 3):
        p = os.path.join(CENSUS, '%s-r%d.json' % (slug, r))
        if os.path.exists(p):
            boxes, cat = load_boxes(p)
            errs = [edge_err(b) for b in boxes]
            runs.append((statistics.median(errs) if errs else 0, r, boxes, cat))
    if not runs:
        return None
    runs.sort(key=lambda t: t[0])
    return runs[len(runs) // 2]

def sweep_clusters(boxes, pos, delta):
    boxes = [b for b in boxes if not b.get('unpositioned')]
    """Sort by reference position; new cluster when the gap between successive
    positions exceeds BAND. Returns clusters with median delta + coherence."""
    bs = sorted(boxes, key=lambda b: b[pos])
    clusters = []
    cur = []
    prev = None
    for b in bs:
        if prev is not None and b[pos] - prev > BAND:
            clusters.append(cur); cur = []
        cur.append(b); prev = b[pos]
    if cur:
        clusters.append(cur)
    out = []
    for c in clusters:
        med = statistics.median([b[delta] for b in c])
        agree = sum(1 for b in c if abs(b[delta] - med) <= COHERENCE_TOL)
        out.append({'boxes': c, 'median': med, 'n': len(c),
                    'coherent': (agree / len(c)) >= COHERENCE_FRAC if c else False,
                    'agree': agree,
                    'top0': c[0][pos], 'top1': c[-1][pos]})
    return out

def step_runs(clusters):
    """Group consecutive coherent clusters with |median| >= STEP_MIN whose
    medians agree within RUN_AGREE into step runs."""
    runs = []
    cur = None
    for cl in clusters:
        is_step = cl['coherent'] and abs(cl['median']) >= STEP_MIN
        if is_step and cur is not None and abs(cl['median'] - cur['level']) <= RUN_AGREE:
            cur['clusters'].append(cl)
            cur['level'] = statistics.median([b for c in cur['clusters'] for b in c['boxes']],
                                             key=None) if False else cur['level']
            cur['boxes'].extend(cl['boxes'])
        elif is_step:
            if cur is not None:
                runs.append(cur)
            cur = {'clusters': [cl], 'level': cl['median'], 'boxes': list(cl['boxes']),
                   'top0': cl['top0']}
        else:
            if cur is not None:
                runs.append(cur); cur = None
    if cur is not None:
        runs.append(cur)
    for r in runs:
        r['level'] = statistics.median([b['dy'] if 'dy' else 0 for b in r['boxes']]) if False else r['level']
    return runs

def v_steps(boxes):
    clusters = sweep_clusters(boxes, 'ctop', 'dy')
    runs = []
    cur = None
    for cl in clusters:
        is_step = cl['coherent'] and abs(cl['median']) >= STEP_MIN
        if is_step and cur is not None and abs(cl['median'] - cur['level']) <= RUN_AGREE:
            cur['clusters'].append(cl); cur['boxes'].extend(cl['boxes'])
            cur['level'] = statistics.median([b['dy'] for b in cur['boxes']])
        elif is_step:
            if cur is not None: runs.append(cur)
            cur = {'clusters': [cl], 'level': cl['median'], 'boxes': list(cl['boxes']), 'top0': cl['top0']}
        else:
            if cur is not None: runs.append(cur); cur = None
    if cur is not None: runs.append(cur)
    return clusters, runs

def h_steps(boxes):
    clusters = sweep_clusters(boxes, 'cleft', 'dx')
    runs = []
    cur = None
    for cl in clusters:
        is_step = cl['coherent'] and abs(cl['median']) >= STEP_MIN
        if is_step and cur is not None and abs(cl['median'] - cur['level']) <= RUN_AGREE:
            cur['clusters'].append(cl); cur['boxes'].extend(cl['boxes'])
            cur['level'] = statistics.median([b['dx'] for b in cur['boxes']])
        elif is_step:
            if cur is not None: runs.append(cur)
            cur = {'clusters': [cl], 'level': cl['median'], 'boxes': list(cl['boxes']), 'top0': cl['top0']}
        else:
            if cur is not None: runs.append(cur); cur = None
    if cur is not None: runs.append(cur)
    return clusters, runs

def line_internal_mate(b, boxes):
    """The negative-leading shape: a line box M whose Chrome span is contained
    in b's span, no taller than b, carrying a materially different dy.
    Returns the mate or None."""
    best = None
    for m in boxes:
        if m is b:
            continue
        if m['ctop'] >= b['ctop'] - 1.0 and m['cbot'] <= b['cbot'] + 1.0 and m['ch'] <= b['ch']:
            if abs(m['dy'] - b['dy']) >= STEP_MIN:
                if best is None or m['ch'] < best['ch']:
                    best = m
    return best

def fmt_box(b):
    return '%s (%s) ctop=%.1f dy=%+.2f' % (b['id'], b['tag'], b['ctop'], b['dy'])

# ---------------------------------------------------------------- validation
def validate():
    lines = []
    def P(s=''):
        print(s); lines.append(s)

    P('=== VALIDATION 1: cppreference / LED-129 (expect STEP ~ -14.8 at #bodyContent, pre-fix data) ===')
    for r in (1, 2, 3):
        boxes, cat = load_boxes(os.path.join(CENSUS, 'en-cppreference-com-r%d.json' % r))
        bc = [b for b in boxes if b['id'] == 'id:bodyContent']
        clusters, runs = v_steps(boxes)
        P('run %d: paired=%d  #bodyContent dy=%s ctop=%s' % (
            r, len(boxes), ('%+.2f' % bc[0]['dy']) if bc else 'ABSENT',
            ('%.1f' % bc[0]['ctop']) if bc else '-'))
        for run in runs[:4]:
            first = run['clusters'][0]
            names = [b['id'] for b in first['boxes'][:3]]
            P('   step run: level=%+.2f  first-cluster tops %.1f..%.1f  boxes=%d  first boxes: %s' % (
                run['level'], first['top0'], first['top1'], len(run['boxes']), names))
    P()
    P('=== VALIDATION 2: kernel.org banner h1 (expect LINE-INTERNAL -9.2 on #banner>h1>a, NOT a step) ===')
    for r in (1, 2, 3):
        boxes, cat = load_boxes(os.path.join(CENSUS, 'kernel-org-r%d.json' % r))
        link = [b for b in boxes if b['id'] == 'path:#banner>h1>a']
        h1 = [b for b in boxes if b['id'] == 'path:#banner>h1']
        clusters, runs = v_steps(boxes)
        banner_steps = [run for run in runs if run['top0'] < 160]
        P('run %d: h1 dy=%s  link dy=%s  step runs starting above top=160: %d' % (
            r, ('%+.2f' % h1[0]['dy']) if h1 else 'ABSENT',
            ('%+.2f' % link[0]['dy']) if link else 'ABSENT', len(banner_steps)))
        for run in banner_steps:
            P('   !! step run level=%+.2f at top %.1f' % (run['level'], run['top0']))
        if link:
            mate = line_internal_mate(link[0], boxes)
            P('   link line-internal mate: %s' % (fmt_box(mate) if mate else 'NONE'))
            cl = [c for c in clusters if link[0] in c['boxes']]
            if cl:
                P('   link sweep cluster: median dy=%+.2f n=%d coherent=%s' % (
                    cl[0]['median'], cl[0]['n'], cl[0]['coherent']))
    P()
    P('=== VALIDATION 3: nps.gov USWDS header step (expect ~ +120.3 at the header, found COLD) ===')
    mr = median_run('nps-gov')
    if mr is None:
        P('nps-gov: NO DATA')
    else:
        med_edge, r, boxes, cat = mr
        clusters, runs = v_steps(boxes)
        P('median run = r%d (median edge %.2f), paired=%d, step runs=%d' % (r, med_edge, len(boxes), len(runs)))
        for run in sorted(runs, key=lambda x: -abs(x['level']))[:5]:
            first = run['clusters'][0]
            names = [(b['id'], b['tag']) for b in first['boxes'][:4]]
            P('   step run: level=%+.2f  first-cluster tops %.1f..%.1f  boxes=%d  first boxes: %s' % (
                run['level'], first['top0'], first['top1'], len(run['boxes']), names))
    with open(os.path.join(OUTDIR, 'validation.txt'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(lines))

if __name__ == '__main__':
    if len(sys.argv) > 1 and sys.argv[1] == 'validate':
        validate()

# ---------------------------------------------------------------- corpus
SITES = ['en-wikipedia-org', 'news-ycombinator-com', 'kernel-org', 'arxiv-org',
         'gutenberg-org', 'archives-gov', 'sqlite-org', 'slashdot-org',
         'debian-org', 'en-cppreference-com', 'html-spec-whatwg-org',
         'python-org', 'rust-lang-org', 'gov-uk', 'developer-mozilla-org',
         'mozilla-org', 'commons-wikimedia-org', 'weather-gov', 'nps-gov',
         'nasa-gov', 'apple-com', 'loc-gov', 'usa-gov', 'tomshardware-com',
         'duckduckgo-com', 'github-com', 'openstreetmap-org', 'archive-org']

def corpus():
    detail = {}
    rows = []
    tot_raw = tot_res = 0.0
    tot_boxes = tot_oob_raw = tot_oob_res = 0
    for slug in SITES:
        mr = median_run(slug)
        if mr is None:
            rows.append((slug, None))
            continue
        med_edge, r, boxes, cat = mr
        vcl, vruns = v_steps(boxes)
        hcl, hruns = h_steps(boxes)
        # residual mass: remove each box's vertical-cluster median dy and
        # horizontal-cluster median dx, then recompute the edge error.
        vmed = {}
        for cl in vcl:
            for b in cl['boxes']:
                vmed[id(b)] = cl['median']
        hmed = {}
        for cl in hcl:
            for b in cl['boxes']:
                hmed[id(b)] = cl['median']
        pos_boxes = [b for b in boxes if not b.get('unpositioned')]
        raw = sum(edge_err(b) for b in pos_boxes)
        res = sum(edge_err(b, dy=b['dy'] - vmed[id(b)], dx=b['dx'] - hmed[id(b)]) for b in pos_boxes)
        oob_raw = sum(1 for b in pos_boxes if edge_err(b) > BAND)
        oob_res = sum(1 for b in pos_boxes if edge_err(b, dy=b['dy'] - vmed[id(b)], dx=b['dx'] - hmed[id(b)]) > BAND)
        tot_raw += raw; tot_res += res
        tot_boxes += len(boxes); tot_oob_raw += oob_raw; tot_oob_res += oob_res
        def runrec(run, axis):
            first = run['clusters'][0]
            return {'axis': axis, 'level': round(run['level'], 2),
                    'at': round(first['top0'], 1), 'boxes': len(run['boxes']),
                    'where': [b['id'] for b in first['boxes'][:3]]}
        srec = {'run': r, 'paired': len(pos_boxes),
                'unpositionedExcluded': len(boxes) - len(pos_boxes), 'category': cat,
                'rawMass': round(raw, 1), 'residualMass': round(res, 1),
                'stepSharePct': round(100.0 * (raw - res) / raw, 1) if raw else 0.0,
                'oobRaw': oob_raw, 'oobResidual': oob_res,
                'vSteps': [runrec(x, 'v') for x in vruns],
                'hSteps': [runrec(x, 'h') for x in hruns]}
        detail[slug] = srec
        rows.append((slug, srec))
    # text table, pages ordered by step share of mass removed
    lines = []
    def P(s=''):
        print(s); lines.append(s)
    P('SCANLINE PROTOTYPE - (m) CORPUS STEP TABLE (median run per site, cen1-analyze selection)')
    P('mass = sum over paired boxes of max(|dx|,|dy|,|dw|,|dh|); residual = same after removing')
    P('each box''s vertical-cluster median dy and horizontal-cluster median dx.')
    P('')
    order = sorted([r for r in rows if r[1]], key=lambda t: -t[1]['stepSharePct'])
    for slug, s in order:
        P('%-26s run=r%d paired=%5d  rawMass=%10.1f  residualMass=%10.1f  stepShare=%5.1f%%  oob %d -> %d' % (
            slug, s['run'], s['paired'], s['rawMass'], s['residualMass'], s['stepSharePct'],
            s['oobRaw'], s['oobResidual']))
        for st in sorted(s['vSteps'], key=lambda x: -abs(x['level'])):
            P('    V step %+9.2f at top %8.1f  boxes=%3d  %s' % (st['level'], st['at'], st['boxes'], st['where']))
        for st in sorted(s['hSteps'], key=lambda x: -abs(x['level'])):
            P('    H step %+9.2f at left %7.1f  boxes=%3d  %s' % (st['level'], st['at'], st['boxes'], st['where']))
    for slug, s in rows:
        if s is None:
            P('%-26s NO DATA (no compare JSON - watchdog in the census)' % slug)
    P('')
    P('AGGREGATE: paired=%d  rawMass=%.1f  residualMass=%.1f  stepShare=%.1f%%  boxes beyond 8px: %d -> %d' % (
        tot_boxes, tot_raw, tot_res, 100.0 * (tot_raw - tot_res) / tot_raw if tot_raw else 0,
        tot_oob_raw, tot_oob_res))
    with open(os.path.join(OUTDIR, 'corpus-table.txt'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(lines))
    with open(os.path.join(OUTDIR, 'corpus-steps.json'), 'w', encoding='utf-8') as f:
        json.dump(detail, f, indent=1)

if __name__ == '__main__' and len(sys.argv) > 1 and sys.argv[1] == 'corpus':
    corpus()

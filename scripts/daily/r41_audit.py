"""Check pose receipts and contact on private R41 captures. No raw desktop content."""
import csv
import json
import itertools
import sys
from pathlib import Path

import numpy as np


def read(path):
    with path.open(encoding="utf-8-sig") as stream:
        return [{k: v if k == 'phase' else float(v) for k, v in row.items()} for row in csv.DictReader(stream)]


def vec(r, keys):
    return np.array([r[k] for k in keys])


def audit(root):
    movie = json.loads((root / 'decode.json').read_text(encoding='utf8'))
    assembly = json.loads((root / 'runtime-assembly.json').read_text(encoding='utf-8-sig'))
    assert movie['fully_decoded'] and movie['complete'] and movie['frames'] == 30 * movie['seconds']
    rows = read(root / 'study41.csv')
    table = [vec(r, 'xyz') for r in read(root / 'features41.csv')]
    assert rows[-1]['t'] >= movie['seconds'] - .25
    assert all(b["frame"] > a["frame"] and b['t'] >= a['t'] for a, b in zip(rows, rows[1:]))
    # A shutdown tick may run after the video clock stops. Keep it in
    # the raw CSV, but compare both profiles inside the same observation window.
    rows = [r for r in rows if 0 <= r['t'] < movie['seconds']]
    assert assembly['serviceDrops'] == 0
    components = [a['component'] for a in assembly['components'] if a['component'].endswith(("41", "42", "43", "44"))]
    ink = {"r42pearl": "ink.pearl42", "r42night": "ink.night42", "r42mist": "ink.mist42", "r43fireflies": "ink.fireflies43", "r43dew": "ink.dew43", "r44follow": "ink.dew43", "r44float": "ink.float44", "r44silk": "ink.float44", "r44resume": "ink.float44"}.get(assembly['profile'], "ink.lotus41")
    plan = 'plan.follow44' if assembly['profile'] in ('r44follow','r44float','r44silk','r44resume') else 'plan.study41'
    assert {plan, ink} <= set(components)
    if assembly['profile'] in ('r42focus','r42near','r42pearl','r42night','r42mist','r43fireflies','r43dew','r44follow','r44float','r44silk','r44resume'):
        sight = 'pose.near42' if assembly['profile']!='r42focus' else 'pose.sight42'
        arm = "pose.gather44" if assembly["profile"] in ("r44silk", "r44resume") else "pose.study42"
        notice = "notice.resume44" if assembly["profile"] == "r44resume" else "notice.reach42"
        assert {arm, notice, sight} <= set(components)
        assert set(components) & {"notice.resume44", "notice.reach42"} == {notice}
        assert len(set(components) & {"pose.gather44", "pose.study42", "pose.study41"}) == 1
        assert not set(components).intersection({"pose.study41", "notice.study41"})
        assert any(r['corrected'] for r in rows)
        assert not any(r['corrected'] and (r['blocked'] or r['missing'] or not r['permit']) for r in rows)
    else:
        assert "pose.study41" in components and not any(n.endswith("42") for n in components)
    selected, confirmed, strokes, errors, gaps, offsets = set(), set(), [], [], [], []
    data = [r for r in rows if r['phase'] == 'Show']
    assert data, 'no release'
    previous = None
    for r in data:
        i = int(r['reach'])
        if r['selected'] >= 0:
            selected.add(int(r['selected']))
        if r['witnessed'] >= 0:
            confirmed.add(int(r['witnessed']))
        tip = vec(r, ('tipX', 'tipY', 'tipZ'))
        point = vec(r, ('atX', 'atY', 'atZ'))
        centre = vec(r, ('cx', 'cy', 'cz'))
        force = vec(r, ('stepX', 'stepY', 'stepZ'))
        if i >= 0:
            q = vec(r, ('qx', 'qy', 'qz'))
            p = table[i]
            expected = centre + (p + 2*np.cross(q, np.cross(q,p) + r['qw']*p)) * r['r']
            offsets.append(np.linalg.norm(point - expected))
        if np.linalg.norm(force) > 0:
            radial = point - centre
            dist = np.linalg.norm(radial)
            gap = np.linalg.norm(tip - point)
            gaps.append(gap)
            if (previous is None or not previous['touch'] or previous['reach'] != i
                    or previous['hand'] != r['hand'] or not r['submitted'] or not r['permit']
                    or r['walk'] or r['blocked'] or r['missing'] or gap > .0921):
                errors.append(['invalid_contact', r['t']])
            else:
                old = vec(previous, ('tipX', 'tipY', 'tipZ'))
                predicted = np.cross(radial / dist, tip-old) * (.99 / max(.14, dist))
                if np.linalg.norm(force-predicted) > .00008:
                    errors.append(['impulse',r['t']])
        if (r['blocked'] or r['missing']) and r['submitted']:
            errors.append(['lost_control',r['t']])
        if previous and 'dt' in r:
            old_a = vec(previous, ('ax','ay','az'))
            old_w = vec(previous, ('sx','sy','sz'))
            velocity = old_w + force
            if np.any(force) and np.linalg.norm(velocity)>1.18:
                velocity *= 1.18/np.linalg.norm(velocity)
            dt = r['dt'] if r['permit'] else 0.
            velocity[0] -= dt*(.92*old_a[0] + .63*velocity[0])
            velocity[2] -= dt*(.78*old_a[2] + .58*velocity[2])
            velocity[1] *= np.exp(-dt*.088)
            predicted_a = old_a + velocity*dt
            if (np.linalg.norm(predicted_a-vec(r, ('ax','ay','az')))>2e-5
                    or np.linalg.norm(velocity-vec(r, ('sx','sy','sz')))>2e-5):
                errors.append(['attitude',r['t']])
            if r['touch'] and (not previous['touch'] or previous['reach']!=i) and r['gap']>.04605:
                errors.append(['entered_outside',r['t']])
            if r['touch'] and r['gap']>=.0921:
                errors.append(['expired',r['t']])
        previous = r

    for key, sample in itertools.groupby(data, lambda a: (a['reach'],a['hand'])):
        group = list(sample)
        if key[0] < 0:
            continue
        impulses = sum(any(r[k] for k in ('stepX','stepY','stepZ')) for r in group)
        strokes.append(dict(reason=int(group[0].get('question',-1)),t=group[0]['t'], end=group[-1]['t'], feature=int(key[0]), side=int(key[1]),
                            nearest=round(min(r['gap'] for r in group),4),
                            travel=round(max(r['sweep'] for r in group),4), impulses=impulses))
    looks = []
    for key, sample in itertools.groupby(data, lambda a: int(a['selected'])):
        group = list(sample)
        if key >= 0:
            looks.append(round(group[-1]['t'] - group[0]['t'],3))
    visited = [r for r in data if r['walk']]
    def span(k):
        return [round(min(r[k] for r in data),4), round(max(r[k] for r in data),4)]
    def window(predicate):
        rows = [r for r in data if predicate(r)]
        return dict(samples=len(rows), touching=sum(r['touch'] for r in rows),
                    acquired=sum(r['witnessed'] >= 0 for r in rows))
    out = dict(build=assembly['build'], profile=assembly['profile'], installed=components,
               seconds=movie['seconds'], frames=movie['frames'], samples=movie['samples'],
               largest_gap=round(max(b['t'] - a['t'] for a,b in zip(rows,rows[1:])),4),
               filled=data[0]['n'], total=data[0]['total'], released=data[0]['t'],
               gaze_targets=sorted(selected), aligned=sorted(confirmed),
               confirmations=len({r['ticket'] for r in data if r['witnessed']>=0}),
               selections=len(looks), median_look=round(float(np.median(looks)),3) if looks else 0,
               shift=span('shift'), facing=span('yaw'), walking_samples=len(visited),
               revisited=data[-1].get("revisited"), strokes=strokes, impulses=len(gaps), corrections=data[-1]['done'],
               greatest_gap=round(max(gaps,default=0),5), shape_error=round(max(offsets,default=0),6),
               paused=window(lambda r:r['blocked']), missing=window(lambda r:r['missing']),
               after=window(lambda r:r['t']>90), errors=errors[:8], issues=len(errors))
    (root/'audit41.json').write_text(json.dumps(out,indent=2)+'\n',encoding='utf8')
    print(root.name, {k:out[k] for k in ('released','gaze_targets','aligned','confirmations','selections',
          'median_look','shift','facing','impulses','corrections','shape_error','issues')})
    print('attempts', [(round(s['t'],1),s['feature'],s['side'],s['impulses'],s['travel']) for s in strokes])
    if 'question' in data[0]:
        if assembly['profile'] in ('r41study', 'r42focus', 'r42near', 'r42pearl', 'r42night', 'r42mist', 'r43fireflies', 'r43dew', 'r44follow', 'r44float','r44silk','r44resume'):
            assert strokes and gaps and len(confirmed)>=2 and visited, 'no observed interaction or movement'
            assert out['shift'][1]-out['shift'][0]>.25, 'insufficient actual travel'
            if out['missing']['samples']:
                assert not out['missing']['touching'] and not out['paused']['touching']
                assert out['after']['acquired'] and out['after']['touching'], 'did not resume'
        else:
            assert not gaps and not selected and not strokes and not visited, 'control contaminated'
    return bool(errors or out['shape_error']>.00012 or out['filled'] != out['total'])


if __name__ == '__main__':
    sys.exit(any([audit(Path(name)) for name in sys.argv[1:]]))

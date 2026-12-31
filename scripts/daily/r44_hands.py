"""Post-commit arm measurements. Reports movement, never a beauty score."""
import itertools
import json
from pathlib import Path
import sys

import numpy as np

from r41_audit import read


def vector(a, prefix):
    return np.array([[r[prefix+c] for c in 'xyz'] for r in a])


def peak_motion(poses):
    if len(poses) < 3:
        return {}
    dt = np.diff([r['t'] for r in poses])
    assert np.all(dt > 0)
    def peak(a):
        return round(float(np.max(a)), 3)
    def norm(a):
        return np.linalg.norm(a, axis=1)
    def turns(prefix):
        u = vector(poses, prefix)
        dot = np.sum(u[1:]*u[:-1], axis=1)
        return np.rad2deg(np.arccos(np.clip(dot, -1, 1)))
    wrist = vector(poses, 'w')-vector(poses, 's')
    tip = vector(poses, 't')-vector(poses, 's')
    velocity = np.diff(wrist, axis=0)/dt[:, None]
    acceleration = np.diff(velocity, axis=0)/(.5*(dt[1:]+dt[:-1]))[:, None]
    return dict(wrist=peak(norm(velocity)), accel=peak(norm(acceleration)),
                tip=peak(norm(np.diff(tip, axis=0))/dt),
                bend=peak([r['bend'] for r in poses]),
                turn=peak(turns('n')), angular=peak(turns('n')/dt),
                per_frame=peak(norm(np.diff(tip, axis=0))),
                biggest_gap=peak(dt))


def audit(folder):
    with (folder / 'runtime-assembly.json').open(encoding='utf-8-sig') as stream:
        graph = json.load(stream)
    with (folder / 'decode.json').open(encoding='utf8') as stream:
        movie = json.load(stream)
    assert movie['complete'] and movie['fully_decoded']
    assert graph['profile'] in ('r44resume', 'r44silk', 'r44float', 'r44follow')
    names = {r['component'] for r in graph['components']}
    expected = 'pose.gather44' if graph['profile'] in ('r44silk', 'r44resume') else 'pose.study42'
    assert names & {'pose.gather44', 'pose.study42', 'pose.study41'} == {expected}
    all_rows = read(folder / 'hands44.csv')
    hands = {(r['frame'], r['side']): r for r in all_rows}
    frames = {r['frame']: r for r in read(folder / 'study41.csv')}
    t = [r for r in read(folder / 'track44.csv') if 0 <= r["t"] < movie['seconds']]
    rendered = {r['unity'] for r in read(folder / 'timeline.csv')}
    assert len(hands) == len(all_rows)
    assert len(frames) == len(all_rows)//2
    assert np.isfinite(np.array([list(r.values()) for r in all_rows])).all()
    for r in t:
        for side in (-1, 1):
            arm = hands[r['frame'], side]
            # The arm writer timestamps before both CSV writes. Join the
            # submitted pose by Unity frame and test the actual pad below.
            assert arm['frame'] == r['frame'] and 0 <= r['t']-arm['t'] < .04
        if r['hand']:
            arm = hands[r['frame'], r['hand']]
            assert np.linalg.norm(vector([arm], 't') - vector([r], 't')) <= .0002
    returns = []
    notes = []
    saved = revisited = bids = 0
    anchor = None
    confirmed = None
    for i, r in enumerate(t):
        f = int(r['frame'])
        previous = t[i-1] if i else {}
        s = frames[f]
        if r.get('returning'):
            assert not r['applied'] and not r['landed'] and not r['launch']
        if r.get('rejoined'):
            assert r['hand'] and r['owns'] and r['still'] and not r['applied']
            assert previous.get('returning') and previous['frame']+1 == f
            a = hands[f-1, r['hand']]
            b = hands[f, r['hand']]
            distance = np.linalg.norm(np.diff(vector([a,b], 'w'), axis=0))
            returns.append(dict(t=r['t'], side=int(r['hand']), prior_progress=previous['progress'],
                                step=round(float(distance), 4)))
        if 'saved' not in r:
            continue
        assert 0 <= r['bids'] <= r['reviewed'] <= r['saved']
        if r['saved'] > saved:
            p = frames[f-1]
            assert r['saved']==saved+1 and p['touch'] and not r['applied']
            assert p['question']==r['subject'] and p['reach']==r['handle']
            anchor = (r['subject'], r['handle'])
            confirmed = None
            notes.append(dict(t=r['t'], question=int(anchor[0]), handle=int(anchor[1])))
        if r['reviewed'] > revisited:
            assert anchor and s['permit'] and not s['blocked'] and not s['missing']
            assert s['selected']==anchor[0] and s['witnessed']==anchor[0]
            notes[-1]['review']=r['t']
            confirmed=r['t']
        if r['bids'] > bids:
            assert confirmed is not None and r['t'] >= confirmed
            assert (s['question'],s['reach'])==anchor
            notes[-1]['bid']=r['t']
        if s['touch'] and notes and 'bid' in notes[-1] and 'contact' not in notes[-1]:
            if (s['question'],s['reach'])==anchor:
                notes[-1]['contact']=r['t']
        saved, revisited, bids = r['saved'], r['reviewed'], r['bids']
    groups = []
    def event(r):
        if not r['hand']:
            return None
        fixed = int(frames[r['frame']]['reach'])
        return ('loose' if fixed < 0 else 'fixed', int(r['hand']), int(r['used']) if fixed < 0 else fixed)
    for tag, group in itertools.groupby(t, key=event):
        if tag is None:
            continue
        kind, side, identity = tag
        g = list(group)
        active = [hands[r['frame'], side] for r in g]
        touch = [hands[r['frame'], side] for r in g if r['landed'] or frames[r['frame']]['touch']]
        return_seq = [active[-1]]
        for r in t:
            lag = r['t']-g[-1]['t']
            if lag <= 0:
                continue
            if r['hand'] or r['t'] > g[-1]['t']+1.03 or frames[r['frame']]['walk']:
                break
            return_seq.append(hands[r['frame'], side])
        wake = None
        if touch:
            wake = {key: round(float(np.median([r[key] for r in touch])), 3)
                    for key in ('ny', 'nz', 'bend', 'index', 'middle', 'ring', 'pinky')}
        groups.append(dict(kind=kind, side=side, identity=identity,
                           start=g[0]['t'], end=g[-1]['t'], seen=sum(r['frame'] in rendered for r in g),
                           contact=len(touch), on_film=sum(r['frame'] in rendered for r in touch),
                           shape=wake, reach=peak_motion(active), release=peak_motion(return_seq)))
    report = dict(build=graph['build'], writer=expected, measurements=len(all_rows), events=groups,
                  joined=returns, interrupted=notes)
    if returns or notes:
        print(folder.name, 'joined', returns, 'interrupted', notes)
    (folder / 'gestures44.json').write_text(json.dumps(report, indent=2)+'\n', encoding='utf8')
    for g in groups:
        print(folder.name, g['kind'], g['side'], g['start'], g['end'],
              g['on_film'], g['shape'], g['reach'], g['release'])
    if not groups:
        print(folder.name, 'no requests')


if __name__ == '__main__':
    for arg in sys.argv[1:]:
        audit(Path(arg))

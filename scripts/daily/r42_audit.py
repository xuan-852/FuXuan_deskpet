"""Audit R42 submitted sight and hand release against the same stepped pose.
Run after r41_audit and r42_measure. Accepts both sides of an R41/R42 pair.
"""
import argparse
import json
from pathlib import Path

import numpy as np

from r41_view import read, angle, runs
from r42_measure import vec, quantile


def assess(path):
    def load(name):
        return json.loads((path / name).read_text(encoding='utf-8-sig'))

    film = load('decode.json')
    version = load('runtime-assembly.json')
    receipt = load('audit41.json')
    hand = load('r42_measure.json')['hand']
    assert receipt['build'] == version['build'] and not version['serviceDrops']
    assert film['fully_decoded'] and film['seconds'] == receipt['seconds']
    assert not receipt['issues'] and not hand['invalid_receipt_frames']
    d = read(path / 'study41.csv')
    valid = (d['t'] >= 0) & (d['t'] < film['seconds'])
    t, dt = d['t'], d['dt']
    on = (d['phase'] == 'Show') & valid
    eyes = vec(d, 'ex ey ez')
    ray = vec(d, 'rx rayY rz')
    goal = vec(d, 'fixX fixY fixZ')-eyes
    handle = vec(d, 'atX atY atZ')-eyes
    before, after = d['beforeDeg'], d['afterDeg']
    final = angle(ray, goal)
    handle_deg = angle(ray, handle)
    depression = np.degrees(np.arctan2(-handle[:, 1], np.hypot(handle[:, 0], handle[:, 2])))
    stopped = (d['blocked'] > 0) | (d['missing'] > 0) | (d['permit'] < 1)
    applied = d['corrected'] > 0
    assert not np.any(on & stopped & (applied | (d['submitted'] > 0) | (d['touch'] > 0)))
    observed = on & ~stopped & (d['eyes'] > 0) & (d['aimed'] > 0)
    sample = observed & applied
    if version['profile'] in ('r42focus','r42near','r42pearl','r42night','r42mist','r43fireflies','r43dew'):
        assert sample.any(), 'R42 never owned the eyes'
    else:
        assert version['profile'] == 'r41study' and not applied.any()

    def stats(values, mask):
        w = dt * mask
        return dict(seconds=float(w.sum()), median_deg=quantile(values,w),
                    p90_deg=quantile(values,w,.9), above15_s=float(w[values>15].sum()))

    blocks = []
    contact = d['touch'] > 0
    triggers = on & ((d['blocked'] > 0) | (d['missing'] > 0))
    for i,j in runs(triggers):
        nxt = np.flatnonzero(triggers[j:])
        stop = int(j+nxt[0]) if len(nxt) else len(t)
        def delay(mask):
            loc = np.flatnonzero((mask & on)[j:stop])
            return float(t[j+loc[0]]-t[j]) if len(loc) else None
        blocks.append(dict(start=float(t[i]), end=float(t[j]) if j<len(t) else None,
                           after_touch=bool(i and contact[i-1] and d['frame'][i]-d['frame'][i-1]==1),
                           stale_witness_frames=int(np.sum(d['witnessed'][i:j]>=0)),
                           resume_observation_s=delay(observed & (final<10)),
                           resume_touch_s=delay(contact)))
    stimulus=(path/'study41-control.txt').read_text().strip()
    if stimulus=='interrupt':
        assert any(b['after_touch'] for b in blocks), 'no actual in-contact interruption'
        assert any(b['after_touch'] and b['resume_touch_s'] is not None for b in blocks), 'contact never resumed'
    near = np.linalg.norm(vec(d,'cx cy cz')-eyes,axis=1)<.8
    touched = on & contact & (d['eyes'] > 0)
    return dict(method='Time weighted. Final committed binocular axis to the pre-layer smoothed target. '
                       'Near means eye to centre under 0.8 m. Low means contact point over 45 degrees below '
                       'the eyes. Pre/post within a frame is conditional on actual ownership. Geometry only.',
                stimulus=stimulus, build=receipt['build'], seconds=film['seconds'],
                profile=version['profile'], components=len(version['components']),
                aim=stats(final,observed), near=stats(final,observed & near),
                before=stats(before,sample), after=stats(after,sample), committed=stats(final,sample),
                residual=stats(abs(final-after),sample),
                contact=stats(handle_deg,touched), low=stats(handle_deg,touched & (depression>45)),
                other=stats(handle_deg,touched & (depression<=45)), blocks=blocks)


if __name__ == '__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('paths',nargs='+',type=Path)
    for root in parser.parse_args().paths:
        summary=assess(root)
        (root/'r42_audit.json').write_text(json.dumps(summary,indent=2,allow_nan=False)+'\n',encoding='utf8')
        print(root.name,{k: summary[k]['median_deg'] for k in ('aim','near','before','committed','low','other')},
              summary['blocks'])

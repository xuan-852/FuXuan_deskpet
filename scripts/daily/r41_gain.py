"""Conditional effect of a stroke at a fixed, realized viewpoint, not a policy replay."""
import math
import json
import sys
from pathlib import Path

import numpy as np
from r41_audit import read, vec


def rotated(a, n):
    # Unity Euler x,y,z applies z first, then x, then y.
    x, y, z = a
    sx, sy, sz = np.sin(a)
    cx, cy, cz = np.cos(a)
    u, v, w = n
    u, v = u*cz-v*sz, u*sz+v*cz
    v, w = v*cx-w*sx, v*sx+w*cx
    return np.array([u*cy+w*sy, v, -u*sy+w*cy])


def evaluate(root):
    rows = read(root / 'study41.csv')
    features = [vec(r, 'xyz') for r in read(root/'features41.csv')]
    take = json.loads((root/'audit41.json').read_text(encoding='utf8'))
    turns = []
    checks = []
    for s in take["strokes"]:
        if not s['impulses']:
            continue
        i = next(i for i,r in enumerate(rows) if s['t'] <= r['t'] <= s['end']
                 and any(r[k] for k in ('stepX','stepY','stepZ')))
        feature = int(rows[i]['question'])
        if feature < 0 or i < 1:
            raise ValueError('missing question')
        n = features[feature]
        n = n/np.linalg.norm(n)
        a = vec(rows[i-1], ('ax','ay','az'))
        w = vec(rows[i-1], ('sx','sy','sz'))
        duration = 0
        sample = None
        for r in rows[i:]:
            if not r['permit'] or (r['reach']>=0 and r['t']>s['end']):
                break
            # Remove only this stroke's measured impulses. Keep the initial
            # velocity, damping, display location and actual eye position.
            dt = r['dt']
            w[0] -= dt*(.92*a[0]+.63*w[0])
            w[2] -= dt*(.78*a[2]+.58*w[2])
            w[1] *= math.exp(-dt*.088)
            a += dt*w
            duration += dt
            if duration < 1.5:
                continue
            actual = rotated(vec(r, ('ax','ay','az')), n)
            point = vec(r, ('ex','ey','ez'))-vec(r, ('cx','cy','cz'))
            point /= np.linalg.norm(point)
            ref = rotated(a,n)
            # q was captured before the update. Verify the transform against the
            # preceding frame's angle state at the original contact.
            start = rows[i]
            base = vec(start, ('qx','qy','qz'))
            first = n + 2*np.cross(base,np.cross(base,n)+start['qw']*n)
            checks.append(float(np.linalg.norm(first-rotated(vec(rows[i-1], ('ax','ay','az')),n))))
            sample = dict(start=rows[i]['t'], end=r['t'], goal=feature, handle=s['feature'],
                          actual=round(float(actual@point),5), coasting=round(float(ref@point),5),
                          delta=round(float((actual-ref)@point),5))
            break
        if sample:
            turns.append(sample)
    report = dict(metric="Difference in radial feature alignment with measured observer after 1.5 simulated "
                  "seconds with vs without this stroke. Omit interrupted or incomplete windows. "
                  "No occlusion/recognition claim.",angles_error=max(checks,default=0),
                  improved=sum(t['delta']>.01 for t in turns), worsened=sum(t['delta']<-.01 for t in turns),
                  measured=len(turns), turns=turns)
    assert report['angles_error']<.00005
    (root/'gain41.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf8')
    print(root.name,report['improved'],report['worsened'],len(turns),[t['delta'] for t in turns])


if __name__ == '__main__':
    for label in sys.argv[1:]:
        evaluate(Path(label))

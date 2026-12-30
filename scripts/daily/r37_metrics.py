"""Summarize decision-to-image receipts. No production desktop input or subject labels."""
from pathlib import Path
import json
import sys
import numpy as np

from ceiling_measure import read_gait, signals, clock, measure, MAX_AGE


def report(folder):
    case = json.loads((folder/'case.json').read_text())
    assembly = json.loads((folder/'runtime-assembly.json').read_text(encoding='utf-8-sig'))
    movie = json.loads((folder/'decode.json').read_text())
    assert movie['complete'] and movie['fully_decoded'] and not movie['dropped']
    assert assembly['profile']==case['profile'] and case['mode']=='C'
    gait = read_gait(folder/'r32-gait.csv')
    name, rows = signals(folder)
    zero = clock(folder,gait,name,rows,None)['wall_zero_s']
    when = gait['wall']-zero
    times = np.array([float(r['elapsed']) for r in rows])
    assert np.all(np.diff(times)>=0) and np.all(np.diff(times[times>0])>0)
    grid = np.arange(case['seconds']*30)/30
    ri = np.searchsorted(times,grid,'right')-1
    gi = np.searchsorted(when,grid,'right')-1
    valid = (ri>=0)&(gi>=0)&(grid-times[ri]<=.5)&(grid-when[gi]<=MAX_AGE)
    final = measure({k:v[gi] for k,v in gait.items()},'final')

    def from_row(key):
        return np.array([float(r[key] or 0) for r in rows])[ri]

    def seconds(mask):
        return round(float(np.sum(mask&valid)/30),2)

    settled = (gait['hold'][gi]>0)&(gait['walking'][gi]==0)
    side = (np.abs(from_row('yaw'))>=66)&(np.abs(from_row('yaw'))<=124)
    # Identical target-height criterion in every configuration, one record per run of commands.
    stretched = np.array([r['move_motive']=='stretch' for r in rows])[ri]
    high = stretched & (from_row('goalLift')>=.95) & valid
    peaks = []
    for run in np.split(np.flatnonzero(high),np.flatnonzero(np.diff(np.flatnonzero(high))>1)+1):
        if not len(run):
            continue
        peaks.append(dict(start=round(float(grid[run[0]]),3),n=len(run),
                          elbows=np.median(final['elbow_deg'][run],axis=0).round(1).tolist(),
                          both_above_head_s=round(float(np.sum(np.all(final['vs_head'][run]>0,axis=1))/30),2)))
    def first(part, predicate):
        return next((round(float(r['elapsed']),3) for r in part if predicate(r)),None)
    windows = []
    if case['scenario']=='cross':
        for a,b in [(18,24),(50,68),(88,106)]:
            part = [r for t,r in zip(times,rows) if a<=t<b]
            if not part:
                continue
            windows.append(dict(start=a,caret=any(r['wsCaret']=='1' for r in part),
                     request=first(part,lambda r:int(r['wsRequest'])!=0),
                     clear=first(part,lambda r:r['wsState']=='Cleared' and r['wsCovered']=='0'),
                     endCovered=part[-1]['wsCovered']=='1',
                     blocked_by_hands=sum(r['wsCovered']=='1' and 'vigil' in r['wsBlockers'] for r in part)))
    return dict(case=case,mvid=assembly['build'],units=len(assembly['components']),
                observed_s=seconds(valid),stationary_s=seconds(settled),
                sideways_stationary_s=seconds(settled&side),poise_s=seconds(from_row('priorPoise37')>.5),
                peaks=peaks,workspace=windows,requests=sum(int(r['wsRequest'])!=0 for r in rows),
                flow_glance_samples=sum(r['flow']=='1' and r['priorShared37']=='1' for r in rows),
                signals={k:v for k,v in assembly['signals'].items() if k in
                         ['shared-glance','shared-look','workspace-priority','rest-bearing']})


if __name__=='__main__':
    print(json.dumps({Path(arg).name:report(Path(arg)) for arg in sys.argv[1:]},indent=2))

"""Match a moving light to post-commit gaze, pad and presentation samples."""
import itertools
import json
import math
from pathlib import Path
import sys

import numpy as np

from r41_audit import read, vec


def xyz(row, prefix):
    return vec(row, [prefix + a for a in "xyz"])


def degrees(a, b):
    return math.degrees(math.atan2(np.linalg.norm(np.cross(a, b)), np.dot(a, b)))


def audit(folder):
    def load(filename):
        return json.loads((folder / filename).read_text(encoding='utf-8-sig'))

    movie = load("decode.json")
    graph = load("runtime-assembly.json")
    assert movie["complete"] and movie["fully_decoded"]
    assert graph["profile"] in ("r44follow", "r44float", "r44silk", "r44resume") and graph["signals"]["motor"]["status"] == "m17-presented"
    assert graph["serviceDrops"] == 0 and not any(c['failed'] for c in graph['components'])
    components = {c["component"] for c in graph["components"]}
    material = "ink.float44" if graph["profile"] in ("r44float", "r44silk", "r44resume") else "ink.dew43"
    notice = "notice.resume44" if graph["profile"] == "r44resume" else "notice.reach42"
    assert {"plan.follow44", notice, "pose.near42", material} <= components
    assert components & {"notice.resume44", "notice.reach42"} == {notice}
    assert "plan.study41" not in components
    expected = "pose.gather44" if graph["profile"] in ("r44silk", "r44resume") else "pose.study42"
    assert components & {"pose.gather44", "pose.study42", "pose.study41"} == {expected}
    poses = {int(r["frame"]): r for r in read(folder / "study41.csv")}
    lights = {int(r["frame"]): r for r in read(folder / "fire43.csv")}
    video = {int(r["unity"]) for r in read(folder / "timeline.csv")}
    samples = [r for r in read(folder / 'track44.csv') if 0 <= r['t'] < movie['seconds']]
    assert samples and samples[-1]['t'] > movie['seconds'] - .28
    assert all(b["frame"] > a["frame"] for a, b in zip(samples, samples[1:]))
    blocked = []
    for r in samples:
        f = int(r["frame"])
        s = poses[f]
        assert abs(s['t']-r['t']) < .04
        if s['blocked'] or s['missing'] or not s['permit'] or not r['owns']:
            assert r['selected'] < 0 and not (r['side'] or r['landed'] or r['launch'])
            if s['blocked'] or s['missing']:
                blocked.append(r['t'])
                assert not r['applied'] and not s['touch'] and s['reach'] < 0
        if r['selected'] >= 0:
            assert r['selected'] == r['seenId'] and r['separation'] > .0549
            assert r['owns'] and r['available'] and s['permit'] and s['reach'] < 0
            assert not s['touch'] and not lights[f]['pushed']
            if r['eyes']:
                assert s['eyes'] and s['aimed']
                diff = xyz(r, 'p') - xyz(s, 'e')
                error = degrees(xyz(s, 'r'), diff)
                assert abs(error-r['angle']) < .05, (f, error, r['angle'])
        if r['side'] or r['landed'] or r['launch']:
            assert r['selected'] >= 0 and r['seen'] and not s['walk'] and r['still']
        if r['landed'] or r['launch']:
            assert r['applied'] and r['hand'] and r['used'] == r['selected']
            assert abs(np.linalg.norm(xyz(r, 'p')-xyz(r, 't')) - r['gap']) < .0001
            assert r['gap'] <= .0711 and (r['launch'] or r['hand']==r['side'])
    encounters = []
    for identity, group in itertools.groupby(samples, lambda r:r['selected']):
        if identity < 0:
            continue
        g = list(group)
        aligned = []
        separation = []
        gains = []
        for r in g:
            if not r['eyes'] or r['used'] != identity:
                continue
            s = poses[int(r['frame'])]
            eye = xyz(s, 'e')
            away = xyz(r, 'p') - eye
            angle = degrees(xyz(s,'r'),xyz(s,'c')-eye)
            separation.append(degrees(away,xyz(s,'c')-eye))
            gains.append(angle - r['angle'])
            if r['angle'] <= 11:
                aligned.append(r)
        hand = [r for r in g if r['side']]
        contact = [r for r in g if r['landed']]
        release = [r for r in g if r['launch']]
        assert len(release) <= 1
        if hand:
            assert hand[0]['dwell'] >= .0999 and hand[0]['seen'] and hand[0]['angle'] < 13.01
        if contact:
            hit = contact[0]
            assert hit['gap'] <= .0331 and hit['angle'] <= 13.01 and hand
            assert hand[0]['t'] < hit['t'] and hit['hand']==hand[0]['side']
            assert all(b['frame']==a['frame']+1 for a,b in zip(contact,contact[1:]))
        if release:
            assert contact and release[0]['frame'] == contact[-1]['frame']+1
        def nfilm(seq):
            return sum(int(r['frame']) in video for r in seq)
        def when(seq):
            return seq[0]['t'] if seq else None
        drift = max(np.linalg.norm(xyz(r,'p')-xyz(g[0],'p')) for r in g)
        encounters.append(dict(id=int(identity), start=g[0]['t'], end=g[-1]['t'],
            samples=len(g), shown=nfilm(g), aligned=len(aligned), aligned_shown=nfilm(aligned),
            offset=round(float(np.median(separation)),2) if separation else None,
            advantage=round(float(np.median(gains)),2) if gains else None,
            displacement=round(float(drift),4), reach=when(hand), hand=int(hand[0]['side']) if hand else 0,
            nearest=round(min(r['gap'] for r in hand),4) if hand else None,
            hit=when(contact), initial_gap=round(contact[0]['gap'],4) if contact else None,
            on_pad=len(contact), on_film=nfilm(contact), leave=when(release)))
    report = dict(profile=graph["profile"], build=graph["build"], seconds=movie["seconds"],
                  blocked=len(blocked), encounters=encounters)
    (folder / 'audit44.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf8')
    print(folder.name, report)


if __name__ == "__main__":
    for arg in sys.argv[1:]:
        audit(Path(arg))

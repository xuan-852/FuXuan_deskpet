"""Audit R43 point motion against the actual submitted hand and the air fixture."""
from pathlib import Path
import json
import sys

from r41_audit import read


def audit(folder):
    def load(name):
        return json.loads((folder / name).read_text(encoding='utf-8-sig'))
    film = load("decode.json")
    version = load("runtime-assembly.json")
    receipts = load("audit41.json")
    assert film["fully_decoded"] and film["complete"] and not receipts["issues"]
    ink = {'r43fireflies':'ink.fireflies43', 'r43dew':'ink.dew43', 'r44follow':'ink.dew43', 'r44float':'ink.float44', 'r44silk':'ink.float44', 'r44resume':'ink.float44'}[version["profile"]]
    assert not version["serviceDrops"]
    assert version["build"] == receipts["build"] and ink in receipts["installed"]
    air = (folder / "air43.txt").read_text().strip()
    sign = {"still": 0, "east": 1, "west": -1}[air]
    motion = {int(s["frame"]): s for s in read(folder / "study41.csv")}
    points = [p for p in read(folder / "fire43.csv") if 0 <= p["t"] < film["seconds"]]
    assert points and all(b["frame"] > a["frame"] for a, b in zip(points, points[1:]))
    assert points[-1]["t"] >= film["seconds"] - .25
    assert all(p["anchorError"] < 1e-6 for p in points)
    swept = []
    for p in points:
        f = int(p["frame"])
        s = motion[f]
        assert abs(s["t"]-p["t"]) < .05
        assert not p["windHits"] or p["enabled"] and sign*p["windX"] > 0
        if not p["enabled"] or s["blocked"] or s["missing"] or not s["permit"]:
            assert not (p["pushed"] or p["handSpeed"] or p["windHits"])
        if not p["handSpeed"]:
            assert not p["pushed"]
            continue
        assert s["submitted"] and s["touch"] and s["permit"]
        assert not s["walk"] and not s["blocked"] and not s["missing"]
        assert motion[f-1]["touch"] and any(s[k] for k in ("stepX", "stepY", "stepZ"))
        assert p["peakTouchDistance"] <= .1761
        assert p["pushed"] < .5*p["lights"]
        if p["pushed"]:
            swept.append(p)
    captured = {int(row["unity"]) for row in read(folder / "timeline.csv")}
    in_take = [p for p in swept if int(p["frame"]) in captured]
    if receipts['impulses']:
        assert in_take, 'no recorded motion of lights from an accepted stroke'
    wind = [p for p in points if p["windHits"]]
    hand = [p for p in swept if not wind or p["t"] < wind[0]["t"]]
    flight = [p for p in points if p["far"]]
    assert bool(wind) == bool(sign)
    aftermath = [p for p in flight if wind and wind[-1]["t"] < p["t"] < wind[-1]["t"]+1.8]
    directed = [sign*p["dx"] for p in flight if wind and wind[0]["t"] <= p["t"] < wind[-1]["t"]+1.8]
    if sign:
        assert aftermath and sum(directed) > 0, "no downwind carry"
    hand_only = [p for p in points if hand and hand[0]["t"] <= p["t"]
                 and (not wind or p["t"] < wind[0]["t"])]
    coasting = [p for p in hand_only if not p["pushed"] and p["t"] > hand[-1]["t"]]
    wind_window = [p for p in flight if wind and wind[0]["t"] <= p["t"] < wind[0]["t"] + 2.5]
    drift = max(wind_window, key=lambda p: abs(p["dx"]), default=None)
    drift_sign = (1 if drift["dx"] > 0 else -1) if drift else 0
    assert drift_sign == sign, 'peak horizontal displacement did not follow the wind'
    def span(samples):
        return [samples[0]["t"], samples[-1]["t"]] if samples else []
    def peak(samples,key):
        return round(max((p[key] for p in samples), default=0),4)
    out = dict(build=version["build"], air=air, frames=len(points), lights=int(peak(points,"lights")),
               pushed_frames=len(swept), recorded_pushed_frames=len(in_take),
               peak_touched=int(peak(swept,"pushed")),
               drift_at_peak=dict(time=drift["t"], count=int(drift["far"]),
                                  mean_x_metres=round(drift['dx']/drift['far'],4)) if drift else None,
               max_tip_distance=peak(swept,"peakTouchDistance"), before_wind_contact=span(hand),
               peak_touched_before_wind=int(peak(hand,"pushed")),
               peak_coasting_before_wind=int(peak(coasting,"far")),
               before_wind_peak=peak([p for p in points if not wind or p["t"]<wind[0]["t"]],"maxDistance"),
               wind=span(wind), peak_off_by_12cm=int(peak(points,"far")),
               peak_after_front=int(peak(aftermath,"far")), max_displacement=peak(points,"maxDistance"),
               peak_downwind_sum=round(max(directed,default=0),3))
    (folder / 'audit43.json').write_text(json.dumps(out,indent=2)+'\n',encoding='utf8')
    print(folder.name, out)


if __name__ == '__main__':
    for arg in sys.argv[1:]:
        audit(Path(arg))

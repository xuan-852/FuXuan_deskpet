"""Replay committed fingertip geometry and review one isolated orbit trial."""
import csv
import json
import math
import sys
from pathlib import Path

import numpy as np


def audit(folder):
    def rows(name):
        with (folder / name).open(encoding="utf-8-sig") as stream:
            for row in csv.DictReader(stream):
                yield {k: v if k in ("task", "before") else float(v) for k, v in row.items()}

    def vector(row, keys):
        return np.array([row[k] for k in keys])

    movie = json.loads((folder / "decode.json").read_text(encoding="utf8"))
    assert movie["complete"] and movie["fully_decoded"] and movie["frames"] == movie["seconds"] * 30
    cloud = np.array([vector(p, "xyz") for p in rows("volume40.csv")]) * .15
    assert np.isfinite(cloud).all() and np.max(np.linalg.norm(cloud, axis=1)) <= .15001
    data = list(rows("orbit40.csv"))
    assert len(cloud) == data[0]["n"] and data[-1]["t"] >= movie["seconds"] - .25
    assert all(a["frame"] < b["frame"] for a, b in zip(data, data[1:]))
    lit = np.zeros(len(cloud), bool)
    hits, errors, transitions, turns = [], [], [], []
    prev, selected = None, False
    last = None
    for r in data:
        tip = vector(r, ("tipX", "tipY", "tipZ"))
        lead = vector(r, ("leadX", "leadY", "leadZ"))
        new = 0
        if r["before"] == "Gather":
            held = r["valid"] and -.23 < lead[1] < -.065 and abs(lead[0]) < .125 and abs(lead[2]) < .13
            if selected and held and r["solved"]:
                d = np.linalg.norm(cloud - tip, axis=1)
                now = ~lit & (d <= .064)
                hits.extend(d[now])
                new = int(now.sum())
                lit |= now
            selected = held and (r["solved"] or not selected)
        if r["new"] != new or r["count"] != lit.sum():
            errors.append(("ink", r["t"]))
        impulse = vector(r, ("ix", "iy", "iz"))
        if np.linalg.norm(impulse):
            dist = np.linalg.norm(tip)
            measured = np.cross(tip / dist, tip - prev) * (1.05 / .15)
            delta = np.linalg.norm(measured - impulse)
            turns.append(delta)
            if not (r["valid"] and r["solved"] and r["before"] == "Stroke"
                    and abs(dist - .15) < .058 and delta < .00001):
                errors.append(("spin", r["t"]))
        if r["before"] != r["task"]:
            transitions.append([r[k] for k in ("t", "before", "task", "sz", "tipY", "open")])
        if r["task"] == "Show" and r["before"] != "Show":
            if tip[1] <= -.18 or tip[2] >= .055 or lead[1] <= -.24 or tip[0] >= -.32:
                errors.append(("release", r["t"]))
        if last and r["task"] == "Show" and r["before"] == "Show":
            if abs(r["rot"] - last["rot"]) > .127:
                errors.append(("jump", r["t"]))
        if r["pause"] and (r["new"] or np.linalg.norm(impulse) or
                           (last and r["rot"] != last["rot"])):
            errors.append(("pause", r["t"]))
        prev, last = tip, r

    def interval(predicate):
        subset = [r for r in data if predicate(r)]
        return dict(samples=len(subset), new=int(sum(r["new"] for r in subset)),
                    impulses=sum(int(any(r[k] for k in ("ix", "iy", "iz"))) for r in subset))

    out = dict(seconds=movie["seconds"], frames=movie["frames"], dropped=movie["dropped"],
               points=len(cloud), filled=int(lit.sum()), furthest_mm=round(max(hits, default=0)*1000, 4),
               turns=len(turns), torque_error=max(turns, default=0), errors=errors[:10], issues=len(errors),
               transitions=transitions, blocked=interval(lambda r: r["block"] and 7.5 <= r["t"] < 12.8),
               paused=interval(lambda r: r["pause"]), light=all(bool(r["light"]) for r in data),
               peak_light=max(r["brightness"] for r in data), radius=max(r["radius"] for r in data),
               yaw_range=[min(r["yaw"] for r in data), max(r["yaw"] for r in data)],
               back=interval(lambda r: r["wz"] > .64), front=interval(lambda r: r["wz"] < -.64),
               priority_viewer=interval(lambda r: r["viewer"]),
               points_in_pause=sum(int(r["new"]) for r in data if r["pause"]),
               points_during_travel=sum(int(r["new"]) for r in data if r["block"]),
               first_point=next((r["t"] for r in data if r["new"]), None),
               revolutions=round(data[-1]["rot"] / math.tau, 3),
               max_step=round(max(b["t"]-a["t"] for a, b in zip(data, data[1:])), 4))
    (folder / "audit40.json").write_text(json.dumps(out, indent=2) + "\n", encoding="utf8")
    print(folder.name, json.dumps(out))
    return bool(errors or not turns or out["filled"] != len(cloud) or data[-1]["task"] != "Show")


if __name__ == "__main__":
    sys.exit(any([audit(Path(p)) for p in sys.argv[1:]]))

"""Rebuild every R39 material change from post-commit geometry, with no use of proposed goals."""
import csv
import json
import math
import sys
from pathlib import Path


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        yield from csv.DictReader(stream)


def audit(root):
    def vec(row, prefix=""):
        return tuple(float(row[prefix + k]) for k in ("XYZ" if prefix else "xyz"))

    points = [vec(p) for p in read(root / "samples39.csv")]
    pending = set(range(len(points)))
    max_dist = 0.0
    previous_frame = -1
    intervals = {}
    first = last = complete = None
    hits = []
    observed = set()
    vertex = None
    nrows = 0
    seen = False
    fine = comparable = 0
    radius = None
    flex_min, flex_max = 180., 0.
    for r in read(root / "touch39.csv"):
        frame = int(r["frame"])
        now = float(r["t"])
        if radius is None:
            radius = .012 if "compare" in r else .018
        tip = vec(r, "tip")
        if vertex is None:
            vertex = int(r["vertex"])
        assert frame > previous_frame and int(r["vertex"]) == vertex and vertex >= 0
        assert all(map(math.isfinite, tip))
        previous_frame = frame
        nrows += 1
        valid, supported, solved = [int(r[k]) for k in ("valid", "support", "solved")]
        segment = "clamp" if int(r["clamp"]) else "pause" if int(r["pause"]) else (
            "resumed" if now >= 29 else "released" if now >= 15 else "initial")
        bucket = intervals.setdefault(segment, dict(frames=0, solved=0, added=0, active=0, maxFlex=0, start=now))
        bucket["frames"] += 1
        bucket["end"] = now
        bucket["solved"] += solved
        bucket["maxFlex"] = max(bucket["maxFlex"], float(r["flex"]))
        added = []
        if valid and supported and solved and seen:
            bucket["active"] += 1
            for i in pending:
                distance = math.dist(points[i], tip)
                if distance <= radius:
                    max_dist = max(max_dist, distance)
                    added.append(i)
            pending.difference_update(added)
            if r.get("compare") == "1":
                flex_min = min(flex_min, float(r["flex"]))
                flex_max = max(flex_max, float(r["flex"]))
                pre = vec(r, "coarse")
                comparable += len(added)
                fine += sum(math.dist(pre, points[i]) > radius + .0002 for i in added)
        seen = bool(valid and supported and (solved or int(r["selected"]) < 0))
        if int(r["selected"]) >= 0:
            observed.add(int(r["selected"]))
        if added:
            first = now if first is None else first
            last = now
            hits.append([frame, now, added])
            bucket["added"] += len(added)
            if not pending:
                complete = now
        assert int(r["n"]) == len(points)
        assert len(added) == int(r["new"]) and len(points)-len(pending) == int(r["total"]), (now, len(added), r)
    assert vertex is not None and vertex >= 0 and nrows > 0
    return dict(onlyWithJointCorrection=fine, comparableHits=comparable, flexRange=[flex_min, flex_max],
                radiusMm=radius*1000, samples=len(points), filled=len(points)-len(pending), vertex=vertex, frames=nrows,
                first=first, last=last, complete=complete, selected=len(observed), retries=int(r["retries"]),
                maxDistanceMm=round(1000 * max_dist, 4), intervals=intervals, hitFrames=len(hits),
                pending=sorted(pending), hits=hits)


if __name__ == "__main__":
    for name in sys.argv[1:]:
        folder = Path(name)
        result = audit(folder)
        (folder / "audit39.json").write_text(json.dumps(result, indent=1), encoding="utf-8")
        print(name, {k:v for k,v in result.items() if k not in ("pending","hits")})

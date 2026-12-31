"""Audit R41Bloom eye overlap in each capture directory. No pixel or depth-buffer readback."""
import argparse
import csv
import json
import math
from pathlib import Path

import numpy as np


def rotation(x, y, z, w):
    # Quaternion * vector, for row vectors applied as points @ R.T.
    skew = np.array([[0, -z, y], [z, 0, -x], [-y, x, 0]])
    return np.eye(3) + 2 * (w * skew + skew @ skew)


def lattice():
    """R41Bloom.Sculpt at the exact Sample(row,col) nodes; exclude decorations."""
    sin, cos, pi = math.sin, math.cos, math.pi
    a, b = math.radians(-27 / 2), math.radians(-4 / 2)
    tilt = rotation(0, 0, sin(b), cos(b)) @ rotation(sin(a), 0, 0, cos(a))
    nodes = []
    tips = []
    for layer, count in enumerate((7, 6, 4)):
        def shape(*values):
            return values[layer]

        for i in range(count):
            twist = sin(2.44 * i + 1.4 * layer)
            length = shape(.905, .675, .392) + .024 * twist
            top = shape(.017, .377, .517) + shape(.09, .072, .045) * cos(2.1*i + .8)
            for row in range(11):
                t = row / 10
                belly = sin(pi*t) if row < 10 else 0
                width = belly**.84 * (1.17 - .43*t)
                angle = (2*pi*i/count + shape(.215, .58, .135)
                         + .065*twist*belly + .073*t*t)
                for col in range(1 if row in (0, 10) else 5):
                    v = col/2 - 1
                    radial = (.068 + (length - .068)*(t + shape(.046, .089, .067)*belly)
                              - shape(.022, .064, .071)*width*v*v)
                    y = ((-.345 + .043*layer)*(1-t) + top*t - shape(.117, .115, .051)*belly
                         - shape(.079, .012, 0)*sin(2*pi*t)
                         + width*(shape(.103, .066, .026)*v*v + (.016+.012*twist)*v))
                    lateral = v*width*shape(.235, .204, .15)
                    nodes.append([radial*cos(angle) - lateral*sin(angle), y,
                                  radial*sin(angle) + lateral*cos(angle)])
            if (layer == 0 and i % 2 == 0) or (layer == 1 and i in (1, 4)):
                tips.append(len(nodes)-1)
    return np.asarray(nodes) @ tilt.T, tips


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        yield from csv.DictReader(stream)


def audit(root):
    nodes, tips = lattice()
    refs = {int(row["id"]): [float(row[k]) for k in "xyz"]
            for row in read(root / "features41.csv")}
    error = float(np.max(np.abs(nodes[tips] - [refs[i] for i in range(6)])))
    if len(nodes) != 799 or not error < 1e-5:
        raise ValueError(f"{root}: unexpected R41Bloom geometry, tip error {error}")
    rows = list(read(root / "study41.csv"))
    if not rows:
        raise ValueError(f"{root}: empty study41.csv")

    def values(keys):
        result = np.array([[float(r[k]) for k in keys.split()] for r in rows])
        if not np.isfinite(result).all():
            raise ValueError(f"{root}: nonfinite {keys}")
        return result

    times, visible, scale, shift = values("t visible r shift").T
    if np.any(np.diff(times) < 0):
        raise ValueError(f"{root}: unordered timestamps")
    centre = values("cx cy cz")
    eye = values("ex ey ez")
    q = values("qx qy qz qw")
    hits = np.zeros(len(rows), dtype=int)
    show = (visible > .1) & np.array([r["phase"] == "Show" for r in rows])
    for i in np.flatnonzero(show):
        delta = nodes @ rotation(*q[i]).T * scale[i] + centre[i] - eye[i]
        x, y, z = delta.T
        hits[i] = np.count_nonzero((z < 0) & (x*x + y*y < .08**2))

    positive = np.flatnonzero(hits >= 3)
    intervals = []
    for group in np.split(positive, np.flatnonzero(np.diff(times[positive]) > .36) + 1):
        if not len(group):
            continue
        first, last = group[0], group[-1]
        peak = group[hits[group].argmax()]
        # Attribute onset only. Subsequent evasive steps must not flip the cause.
        before = np.searchsorted(times, times[first] - 1.)
        flower = float(np.linalg.norm(centre[first] - centre[before]))
        body = abs(float(shift[first] - shift[before]))
        source = ("flower_motion" if flower > max(.04, 1.5*body) else
                  "body_motion" if body > max(.04, 1.5*flower) else "mixed_or_uncertain")
        intervals.append(dict(start_s=float(times[first]), end_s=float(times[last]),
                              span_s=round(float(times[last]-times[first]), 5),
                              onset=source, flower_displacement_m=round(flower, 5),
                              body_displacement_m=round(body, 5), frames=len(group),
                              peak_nodes=int(hits[peak]), peak_s=float(times[peak])))
    return dict(
        method="R41Bloom.Sculpt, 17 petals x 47 contact nodes. Show, visible > 0.1. "
               "At least 3 nodes with z < eye.z and XY distance < 0.08 m from eye midpoint. "
               "Join positive samples <= 0.36 s apart. Geometric proxy only, not pixel coverage, "
               "alpha, actual gaze or a claim of complete face occlusion.",
        attribution="Net motion over 1 s before onset. Centre XYZ vs body shift X. "
                    "Dominant displacement must exceed 0.04 m and 1.5x the other.",
        petal_nodes=len(nodes), reference="features41.csv ids 0..5 in order",
        tip_node_indices=tips, max_tip_component_error=error,
        show_frames=int(show.sum()), overlap_frames=len(positive),
        intervals=intervals)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("groups", nargs="+", type=Path)
    for root in parser.parse_args().groups:
        result = audit(root)
        path = root / "r42_visibility.json"
        path.write_text(json.dumps(result, indent=2, allow_nan=False) + "\n", encoding="utf-8")
        print(path, len(result["intervals"]), "intervals")


if __name__ == "__main__":
    main()

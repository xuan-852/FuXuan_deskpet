"""R36 ceiling diagnostics. Read only the isolated take directory. Write JSON to stdout.

python -B scripts/daily/ceiling_measure.py TAKE_A TAKE_B TAKE_C
Each argument is a run directory or its r32-gait.csv. --zero WALL overrides the
movie origin for a single take. Raw and mapped joint positions have different
origins. All comparisons use relative measurements within one stage/frame.
"""
import argparse
import csv
import json
import math
from pathlib import Path

import numpy as np


PHASES = ("raw", "map", "fit", "drape", "final")
SIDES = ("Left", "Right")
BONES = ("UpperArm", "LowerArm", "Hand")
META = ("frame", "wall", "yaw", "heading", "ppm", "requested", "published", "walking")
ONSET = (2., 50., 103.)
STATIC = ((13, 19), (26, 33), (40, 48), (62, 69), (76, 91), (99, 102),
          (116, 124), (133, 149))
HZ = 30
MAX_AGE = .100


def fields():
    yield from META
    for stage in PHASES:
        names = [side + bone for side in SIDES for bone in BONES]
        if stage != "drape":
            names += ["Hips", "Neck", "Head"]
        if stage == "final":
            names += ["LeftFoot", "RightFoot", "LeftLowerLeg", "RightLowerLeg"]
        for bone in names:
            for axis in "XYZ":
                yield stage + bone + axis


def read_gait(path):
    keys = list(fields())
    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = csv.reader(stream)
        header = next(rows)
        index = [header.index(k) for k in keys]
        op = header.index("op")
        def values():
            for i, row in enumerate(rows, start=2):
                if len(row) != len(header):
                    raise ValueError(f"{path}:{i} incomplete row")
                yield [float(row[j]) if row[j] else math.nan for j in index] + [row[op] == "hold"]
        data = np.array(list(values()), dtype=float)
    if data.ndim != 2 or len(data) < 2 or not np.isfinite(data).all():
        raise ValueError(f"{path}: missing frames or bones")
    d = dict(zip(keys + ["hold"], data.T))
    if not (np.diff(d["wall"]) > 0).all() or not (np.diff(d["frame"]) > 0).all():
        raise ValueError(f"{path}: nonmonotone capture")
    return d


def signals(root):
    for name in ("control.csv", "trace.csv"):
        path = root / name
        if path.exists():
            with path.open(encoding="utf-8-sig", newline="") as stream:
                return name, list(csv.DictReader(stream))
    return "", []


def clock(root, data, name, controls, override):
    # LifeCapture sets CeilingProbe.Origin on the first submit. Its absolute
    # timestamp is retained in timeline.csv. The gait 't' uses a different origin.
    timestamps = dict(zip(data["frame"], data["wall"]))
    anchors = [timestamps[int(c["frame"])] - float(c["elapsed"]) for c in controls
               if int(c["frame"]) in timestamps and float(c["elapsed"]) > 0]
    timeline = root / "timeline.csv"
    if override is not None:
        origin, source = override, "explicit"
    elif timeline.exists():
        with timeline.open(encoding="utf-8-sig", newline="") as stream:
            origin = float(next(csv.DictReader(stream))["timestamp"])
        source = "timeline.csv"
    elif anchors:
        origin, source = float(np.median(anchors)), "estimate: same-frame " + name
    else:
        raise ValueError(f"{root}: timeline or same-frame control samples or --zero required")
    result = dict(source=source, wall_zero_s=origin, same_frame_checks=len(anchors))
    if anchors:
        error = np.abs(np.asarray(anchors) - origin) * 1000
        result["same_frame_offset_ms_p50_p95"] = np.percentile(error, [50, 95]).round(3).tolist()
    return result


def length(v):
    return np.linalg.norm(v, axis=-1)


def measure(d, phase):
    def joint(name, stage=phase):
        return np.column_stack([d[stage+name+a] for a in "XYZ"])
    def pair(name):
        return np.stack([joint(side+name) for side in SIDES], axis=1)
    shoulder, elbow, wrist = [pair(b) for b in BONES]
    a, b = shoulder - elbow, wrist - elbow
    u, v = length(a), length(b)
    if min(u.min(), v.min()) < 1e-5:
        raise ValueError(f"{phase}: invalid segment length")
    arm = u + v
    opening = np.degrees(np.arccos(np.clip(np.sum(a*b, axis=-1) / (u*v), -1, 1)))
    lift = (wrist[:, :, 1] - shoulder[:, :, 1]) / arm
    # Drape stores only eight arm joints. The garment projection affects the
    # upper arms and wrists only, so its head reference is the same-frame fit.
    body_stage = "fit" if phase == "drape" else phase
    head = joint("Head", body_stage)
    above = (wrist[:, :, 1] - head[:, None, 1]) / arm
    span = shoulder[:, 0] - shoulder[:, 1]
    heading = np.degrees(np.arctan2(-span[:, 2], span[:, 0]))
    # Anatomical left points along +X in a frontal pose. +Z is away from
    # the observer. Resolve posterior projection along the shoulder-normal.
    trunk = joint("Neck", body_stage) - joint("Hips", body_stage)
    back = (-span[:, 2]*trunk[:, 0] + span[:, 0]*trunk[:, 2]) / np.hypot(span[:, 0], span[:, 2])
    return dict(lift=lift, elbow_deg=opening, vs_head=above, arm_m=arm,
                torso_back_deg=np.degrees(np.arctan2(back, trunk[:, 1])),
                shoulder_yaw_deg=heading)


def summary(a, p=(50,)):
    arr = np.asarray(a)
    if arr.size == 0:
        return None
    value = np.percentile(arr, p, axis=0)
    return np.round(value[0] if len(p) == 1 else value, 4).tolist()


def count_seconds(mask):
    return round(np.count_nonzero(mask) / HZ, 3)


def calculate(path, override):
    csvpath = path / "r32-gait.csv" if path.is_dir() else path
    root = csvpath.parent
    data = read_gait(csvpath)
    case_path = root / "case.json"
    case = json.loads(case_path.read_text(encoding="utf-8-sig")) if case_path.exists() else {}
    name, controls = signals(root)
    alignment = clock(root, data, name, controls, override)
    elapsed = data["wall"] - alignment["wall_zero_s"]
    duration = float(case.get("seconds", elapsed[-1]))
    # Equal wall-time sampling. Do not give high-FPS intervals extra weight
    # or extend old kinematics through a stall.
    t = np.arange(math.ceil(duration * HZ)) / HZ
    ids = np.searchsorted(elapsed, t, side="right") - 1
    present = (ids >= 0) & (t - elapsed[ids] <= MAX_AGE)
    t, ids = t[present], ids[present]
    if not len(t):
        raise ValueError(f"{csvpath}: no overlap with recording interval")
    d = {k: v[ids] for k, v in data.items()}
    stages = {stage: measure(d, stage) for stage in PHASES}
    final = stages["final"]
    hold = (d["hold"] > 0) & (d["walking"] == 0)
    matched = d["requested"] == d["published"]
    def xspan(b):
        return np.abs(d["finalLeft"+b+"X"] - d["finalRight"+b+"X"]) * d["ppm"]
    feet = xspan("Foot")
    knees = xspan("LowerLeg")
    shoulder_width = xspan("UpperArm")

    def bounds(lo, hi):
        return (t >= lo) & (t < hi)

    def context(mask):
        return dict(covered_s=count_seconds(mask), hold_s=count_seconds(mask & hold),
                    generation_match_s=count_seconds(mask & matched),
                    yaw_deg_p10_p50_p90=summary(d["yaw"][mask], (10, 50, 90)),
                    shoulder_yaw_deg=summary(final["shoulder_yaw_deg"][mask]),
                    ankle_x_px=summary(feet[mask]), knee_x_px=summary(knees[mask]),
                    shoulder_x_px=summary(shoulder_width[mask]))

    def sample(mask, ref):
        out = context(mask)
        if not mask.any():
            return out
        by_stage = {}
        for stage, m in stages.items():
            both = m["lift"][mask].min(axis=1)
            above = m["vs_head"][mask].min(axis=1)
            s = {k: summary(m[k][mask]) for k in ("lift", "elbow_deg", "vs_head",
                                                  "torso_back_deg", "shoulder_yaw_deg")}
            s.update(min_lift_p95=summary(both, (95,)),
                     both_above_head_s=count_seconds(above > 0))
            if ref.any():
                s["elbow_change_deg"] = (np.median(m["elbow_deg"][mask], axis=0) -
                                         np.median(m["elbow_deg"][ref], axis=0)).round(3).tolist()
            by_stage[stage] = s
        out["stages"] = by_stage
        out["lift_change"] = {}
        for a, b in zip(PHASES, PHASES[1:]):
            delta = stages[b]["lift"][mask] - stages[a]["lift"][mask]
            out["lift_change"][a+"_to_"+b] = summary(delta)
        return out

    def episode(lo, hi, ref):
        peak = bounds(lo, hi)
        out = dict(window_s=[lo, hi], **sample(peak, ref))
        if peak.any():
            i = np.flatnonzero(peak)[np.argmax(final["lift"][peak].min(axis=1))]
            out["best_bilateral_t"] = round(float(t[i]), 4)
            out["best_bilateral_lift"] = final["lift"][i].round(4).tolist()
        return out

    def pose(mask):
        return dict(**context(mask), lift=summary(final["lift"][mask]),
                    elbow_deg=summary(final["elbow_deg"][mask]),
                    torso_back_deg=summary(final["torso_back_deg"][mask]))

    probes = []
    for onset in ONSET:
        if onset >= duration:
            continue
        prep = bounds(onset + .5, onset + 1.2)
        e = episode(onset+3.6, onset+6.6, prep)
        e.update(onset_s=onset, prep=pose(prep), release=pose(bounds(onset+9, onset+10.6)),
                 recovered=pose(bounds(onset+11, onset+14)))
        probes.append(e)
    still = []
    for start, end in STATIC:
        if start < duration:
            still.append(dict(window_s=[start, end], **pose(bounds(start, end) & hold)))

    # For autonomous mode the matched clock windows above are controls,
    # not declarations of intent. Separately inspect actual stretch proposals.
    active = []
    if name == "trace.csv":
        for c in controls:
            if c.get("move_motive") != "stretch" or float(c.get("goalReach") or 0) <= 0:
                continue
            now = float(c["elapsed"])
            if not active or now-active[-1][1] > .51:
                active.append([now, now])
            active[-1][1] = now
    autonomous = [episode(lo, hi+.25, bounds(lo-1, lo)) for lo, hi in active]
    return dict(name=root.name, case=case, clock=alignment, gait_rows=len(elapsed),
                first_last_gait_s=elapsed[[0,-1]].round(4).tolist(),
                max_gap_s=round(float(np.diff(elapsed).max()), 4),
                arm_m={k: summary(v["arm_m"]) for k,v in stages.items()},
                total=context(np.ones(len(t), dtype=bool)),
                clock_windows=probes, held_windows=still,
                autonomous_stretch_goal_windows=autonomous)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("takes", nargs="+", type=Path)
    parser.add_argument("--zero", type=float)
    args = parser.parse_args()
    if args.zero is not None and len(args.takes) != 1:
        parser.error("--zero requires exactly one take")
    report = dict(
        units=dict(pairs="left, right. Statistics are medians unless marked.",
                   lift="(wrist Y - upper-arm joint Y) / (upper + lower arm length)",
                   vs_head="(wrist Y - head joint Y) / arm length. Joint, not crown. Drape uses fit head.",
                   elbow_deg="elbow opening, 180 means straight; change from preparation, or preceding 1s for C",
                   yaw="motor yaw, separately anatomical upper-arm line yaw after layers",
                   px="abs(final joint delta X) times ppm. First-order screen estimate, not perspective or silhouette.",
                   windows="A/B specified trials. C clock windows are only time matches. C stretch windows use actual move_motive and goalReach, not outcome.",
                   coverage="30 Hz wall grid, last gait row no older than 100ms; held_windows restricted to hold and !walking",
                   stages="raw interpolated worker; map before support; fit before garment incl A override; drape after garment; final committed"),
        runs=[calculate(path, args.zero) for path in args.takes])
    print(json.dumps(report, ensure_ascii=False, allow_nan=False, indent=2))


if __name__ == "__main__":
    main()

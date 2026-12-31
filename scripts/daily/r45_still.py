"""Read-only stillness diagnostics for isolated ceiling_run.py C takes.

Usage: python -B scripts/daily/r45_still.py TAKE [TAKE ...]
Time-weighted committed gait rows. Decision-only history is a coarse fallback.
Wrist centres cannot establish silhouette overlap. Sole drift is a review cue,
not physical slip. Neither a stationary root nor a large wrist gap scores beauty.
"""
import argparse
import csv
import json
import math
from pathlib import Path

SCRATCH = Path(r"E:\FuXuanLab\scratch")
EXTRA = {"poiseWeight45", "poiseRest45", "poiseGlance45",
         "wristLXpx", "wristLYpx", "wristRXpx", "wristRYpx"}


def checked(folder):
    p = Path(folder).absolute()
    if p.parent.parent != SCRATCH or p.resolve(strict=True) != p:
        raise ValueError("Expected isolated scratch task/take")
    for q in (p, p.parent, SCRATCH):
        if getattr(q.lstat(), "st_file_attributes", 0) & 0x400:
            raise ValueError("Reparse point in take path")
    for name in (".test_mode", "MANIFEST.json", "case.json", "runtime-assembly.json",
                 "timeline.csv", "trace.csv", "r32-gait.csv"):
        q = p / name
        if not q.is_file() or getattr(q.lstat(), "st_file_attributes", 0) & 0x400:
            raise ValueError(f"Missing or linked {name}")
    case = json.loads((p / "case.json").read_text(encoding="utf-8-sig"))
    asm = json.loads((p / "runtime-assembly.json").read_text(encoding="utf-8-sig"))
    if case["mode"] != "C" or case["profile"] != asm["profile"] or not 10 <= case["seconds"] <= 165:
        raise ValueError("Expected a matching ceiling C take")
    return p, case, asm["build"]


def num(row, key):
    value = float(row[key])
    if not math.isfinite(value):
        raise ValueError(f"Non-finite {key}")
    return value


def proxy_rest(d):
    return (all(d[k] == "1" for k in ("available", "free", "stable", "move_present"))
            and all(d[k] == "0" for k in ("walking", "away", "revoked", "seated", "call",
                                           "cancel", "driveEngaged", "driveWalking", "move_carry"))
            and all(num(d, k) == 0 for k in ("move_reach", "move_brace", "move_step", "move_turn")))


def wrists(row, exact):
    if exact:
        return math.hypot(*(num(row, "wristL"+a+"px") - num(row, "wristR"+a+"px") for a in "XY"))
    return num(row, "ppm") * math.hypot(*(num(row, "finalLeftHand"+a) -
                                         num(row, "finalRightHand"+a) for a in "XY"))


def soles(row):
    if row["planted"] != "1" or row["suppress"] != "0" or int(row["soleMask45"]) != 15:
        return None
    return tuple(num(row, "stagePx") + .5 * num(row, "ppm") *
                 (num(row, "heel"+side+"X45") + num(row, "fore"+side+"X45")) for side in "LR")


def report(folder, proxy=False):
    p, case, build = checked(folder)
    with (p / "timeline.csv").open(encoding="utf-8-sig", newline="") as f:
        zero = num(next(csv.DictReader(f)), "timestamp")
    seconds = case["seconds"]
    covered = known = hold = rest = poised = side = ankle = glance = gap_sum = 0.0
    anchor = peak = minimum = None
    with (p / "r32-gait.csv").open(encoding="utf-8-sig", newline="") as gf, \
            (p / "trace.csv").open(encoding="utf-8-sig", newline="") as tf:
        gait, trace = csv.DictReader(gf), csv.DictReader(tf)
        columns = EXTRA.intersection(gait.fieldnames)
        if columns and columns != EXTRA:
            raise ValueError("Incomplete R45 pose readback")
        exact = bool(columns) and not proxy
        d, pending = None, next(trace, None)
        row = next(gait)
        for nxt in gait:
            t, end = num(row, "wall") - zero, num(nxt, "wall") - zero
            if end < t or int(nxt["frame"]) <= int(row["frame"]):
                raise ValueError("Gait samples out of order")
            dt = min(seconds, end, t + .1) - max(0, t)
            current, row = row, nxt
            if dt <= 0:
                continue
            covered += dt
            while pending and int(pending["frame"]) <= int(current["frame"]):
                d, pending = pending, next(trace, None)
            stopped = current["op"] == "hold" and current["walking"] == "0"
            hold += dt * stopped
            if not exact and (not d or abs(t - num(d, "elapsed")) > .5):
                anchor = None
                continue
            known += dt
            free = (num(current, "poiseRest45") == 1 or num(current, "poiseGlance45") == 1) if exact else proxy_rest(d)
            if not (stopped and free and current["carry"] == "0"):
                anchor = None
                continue
            rest += dt
            weight = num(current, "poiseWeight45") if exact else num(d, "priorPoise37")
            poised += dt * (weight > .5)
            glance += dt * (exact and num(current, "poiseGlance45") == 1)
            side += dt * (66 <= abs(math.remainder(num(current, "yaw"), 360)) <= 124)
            gap = wrists(current, exact)
            gap_sum += dt * gap
            if minimum is None or gap < minimum[0]:
                minimum = (gap, max(0, t))
            feet = soles(current)
            if feet is not None:
                ankle += dt
                if anchor is None:
                    anchor = feet
                delta = max(abs(a - b) for a, b in zip(feet, anchor))
                if peak is None or delta > peak[0]:
                    peak = (delta, max(0, t))
            if feet is None or end - t > .1 or current["epoch"] != nxt["epoch"]:
                anchor = None
    if not covered:
        raise ValueError("No timed gait coverage")
    def ratio(a, b):
        return round(a / b, 4) if b else None
    def cue(pair):
        return {"px": round(pair[0], 2), "elapsed_s": round(pair[1], 3)} if pair else None
    return dict(take=p.name, profile=case["profile"], scenario=case["scenario"], seed=case["seed"],
                build=build, seconds=seconds, gait_s=round(covered, 3), eligible_evidence_s=round(known, 3),
                source="frame45" if exact else "decision37_proxy",
                hold_s=round(hold, 3), rest_s=round(rest, 3), rest_fraction=ratio(rest, known),
                poise_over_half_fraction_of_rest=ratio(poised, rest), profile_view_s=round(side, 3),
                eligible_glance_s=round(glance, 3) if exact else None,
                wrist_source="screen" if exact else "world_xy_times_ppm",
                wrist_mean_px=round(gap_sum/rest, 2) if rest else None, closest_wrists=cue(minimum),
                planted_s=round(ankle, 3), max_sole_x_drift_proxy=cue(peak))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("takes", type=Path, nargs="+")
    parser.add_argument("--proxy", action="store_true",
                        help="Force the same decision and wrist proxy on older and newer takes.")
    args = parser.parse_args()
    print(json.dumps([report(p, args.proxy) for p in args.takes], ensure_ascii=False, indent=2))

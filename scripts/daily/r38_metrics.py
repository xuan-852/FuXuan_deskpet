"""Compare isolated R38 takes in desktop space. No user data or inference from gesture labels."""
import csv
import json
import math
import statistics
import sys
from collections import Counter
from pathlib import Path


def read(folder):
    def load(name):
        return json.loads((folder / name).read_text(encoding="utf-8-sig"))
    case = load("case.json")
    graph = load("runtime-assembly.json")
    clip = load("decode.json")
    if (case["profile"] != graph["profile"] or case["scenario"] != "quiet" or
            graph["signals"]["motor"]["status"] != "m17-presented" or
            any(node["failed"] for node in graph["components"]) or
            not clip["fully_decoded"] or not clip["complete"] or not clip["silent"] or
            clip["frames"] != 30 * case["seconds"] or case["seconds"] < 150):
        raise ValueError(f"Invalid isolated take {folder.name}")
    with (folder / "trace.csv").open(encoding="utf-8-sig", newline="") as src:
        rows = list(csv.DictReader(src))
    if not rows or float(rows[-1]["elapsed"]) < case["seconds"] - 1:
        raise ValueError("Incomplete decision trace")
    parts = {n["component"]: n["runs"] for n in graph["components"] if "38" in n["component"]}
    if not any(name.startswith("plan.") and n for name, n in parts.items()):
        raise ValueError("No trial producer was applied")
    decision_gap = max(float(b["elapsed"]) - float(a["elapsed"]) for a,b in zip(rows,rows[1:]))
    return rows, dict(max_decision_gap=round(decision_gap, 3), profile=case["profile"], seed=case["seed"], ticks=len(rows), components=parts,
                      video={k: clip[k] for k in ("seconds", "frames", "samples", "missing_slots",
                                                  "max_gap_ms", "dropped", "canvas")})


def point(r, name):
    return tuple(float(r[name + axis]) for axis in "XYZ")


def values(rows, key):
    return [float(r[key]) for r in rows]


def median(samples):
    return round(statistics.median(samples), 4) if samples else None


def span(samples):
    return [round(min(samples), 4), round(max(samples), 4)] if samples else None


def light(rows):
    # The pose recorded on row k was already committed before this decision.
    # Measure the next presented samples, never credit an issued request as contact.
    def target(row):
        ident = int(row["pursuit"])
        if ident < 0:
            return None
        for flag, prefix in (("primary", "a38"), ("secondary", "b38")):
            if int(row[flag]) == ident:
                return point(row, prefix)
        raise ValueError("pursuit without a present target")
    correct = total = empty_reach = absent = 0
    attempts = []
    previous = None
    for i, r in enumerate(rows):
        t = float(r["elapsed"])
        if int(r["lights"]) == 0:
            absent += 1
            empty_reach += int(float(r["goalReach"]) > 0)
        p = target(r)
        if (i >= 3 and p and t - float(rows[i-3]["elapsed"]) <= 1.1 and
                all(a["pursuit"] == r["pursuit"] for a in rows[i-3:i])):
            delta = p[0] - point(r, "head38")[0]
            if abs(delta) >= .10:
                total += 1
                correct += int(delta * float(r["faceFwdX"]) > 0)
        side = int(r["goalSide"])
        key = (r["pursuit"], side) if p and side and r["submitted"] == "1" else None
        if key and previous != key:
            palm = "lead38" if side > 0 else "other38"
            distances = []
            for j in range(i+1, len(rows)):
                nxt = rows[j]
                if nxt["pursuit"] != key[0] or float(nxt["elapsed"]) - t > 3:
                    break
                if rows[j-1]["goalSide"] != r["goalSide"]:
                    break
                distances.append(math.dist(point(nxt, palm), target(nxt)))
            attempts.append(dict(second=round(t, 2), side=side, target=int(key[0]),
                                 start_m=round(math.dist(point(r, palm), p), 3),
                                 min_m=round(min(distances), 3) if distances else None))
        previous = key
    def interval(a, b, field):
        return median([float(row[field]) for row in rows if a <= float(row["elapsed"]) < b])
    distances = [a["min_m"] for a in attempts if a["min_m"] is not None]
    return dict(empty_ticks=absent, empty_goals=empty_reach, face_side=[correct, total],
                median_min_m=median(distances), reach_episodes=len(attempts),
                goal_sides=dict(Counter(values(rows, "goalSide"))), yaw_deg=span(values(rows,"yaw")),
                pitch_4_9=interval(4, 9, "headPitch"), pitch_17_26=interval(17, 26, "headPitch"),
                double_ticks=values(rows, "lights").count(2), attempts=attempts)


def rest(rows):
    held = [r for r in rows if float(r["priorPoise37"]) >= .9]
    def radius(k):
        points = [point(r, k) for r in held]
        if not points:
            return None
        centre = tuple(map(statistics.median, zip(*points)))
        return round(1000 * max(math.dist(p, centre) for p in points), 1)
    return dict(held=len(held), reach=max(values(rows, "goalReach")),
                hands_close=sum(math.dist(point(r,"lead38"),point(r,"other38")) < .18 for r in rows),
                palm_gap_m=median([math.dist(point(r,"lead38"), point(r,"other38")) for r in held]),
                max_foot_radius_mm=[radius("lf38"), radius("rf38")],
                stage_x_px=span(values(rows,"stageX")))


def craft(rows):
    stages = []
    stable = [r for r in rows if float(r["bloom"]) >= .95]
    for r in rows:
        if not stages or stages[-1][0] != r["artState"]:
            stages.append([r["artState"], round(float(r["elapsed"]), 2)])
    return dict(phases=stages, formed=len(stable), edit=max(values(rows, "revise")),
                centre_above_palm_m=span([point(r,"centre38")[1]-point(r,"lead38")[1] for r in stable]),
                centre_beside_head_m=span([point(r,"centre38")[0]-point(r,"head38")[0] for r in stable]),
                raised_offhand_m=span([point(r,"other38")[1]-point(r,"chest38")[1] for r in stable]))


if __name__ == "__main__":
    summary = {}
    for folder in map(Path, sys.argv[1:]):
        rows, result = read(folder)
        fn = {"r38a": light, "r38fork": light, "r38empty": light,
              "r38b": rest, "r38rest": rest, "r38c": craft}[result["profile"]]
        summary[folder.name] = dict(**result, **fn(rows))
    print(json.dumps(summary, indent=2, ensure_ascii=False))

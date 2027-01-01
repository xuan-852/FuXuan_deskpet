"""Read isolated R46/R47/R48/R49/R50 comparisons, e.g. python -B scripts/daily/r48_review.py Old New.

Labels are alphanumeric children of a selected scratch task. No files are written.
Times are seconds on the recording clock, using the interval to the next sample.
"""
import argparse
from bisect import bisect_right
from collections import Counter
import csv
import json
from pathlib import Path
import sys

if __package__:
    from .r47_review import check, gait, num, read, rnd, workspace
else:
    sys.dont_write_bytecode = True
    from r47_review import check, gait, num, read, rnd, workspace


ROOT = Path("E:/FuXuanLab/scratch/20270101-R48")


def load(folder, name):
    with read(folder, name) as stream:
        return json.load(stream)


def movie(folder):
    # Only report a duration for an actual export matching its decoder receipt.
    if not (folder / "decode.json").exists():
        return None
    d = load(folder, "decode.json")
    film = folder / "film.mp4"
    check(film.is_file() and film.resolve(strict=True) == film and film.stat().st_size == d["file_bytes"],
          "film missing, redirected or inconsistent with decode.json")
    check(d["frames"] > 0 and d["fps"] > 0, "invalid video clock")
    return dict(seconds=rnd(d["frames"] / d["fps"]), frames=d["frames"], fps=d["fps"],
                fullyDecoded=d["fully_decoded"], complete=d["complete"], dropped=d["dropped"])


def plan_only(folder):
    # ReviewChoice writes a headerless CSV. A legacy motive is never a grant.
    with read(folder, "plan.csv") as stream:
        rows = [dict(now=p[0], move_motive=p[6], finalLook=p[8], goalReach=p[10],
                     walking=str(int(p[3] == "walk"))) for p in csv.reader(stream)]
    for row in rows:
        row["elapsed"] = num(row, "now") - num(rows[0], "now")
    return rows


def old_light(folder):
    if not (folder / "starlight46.csv").exists():
        return [], []
    with read(folder, "starlight46.csv") as stream:
        data = list(csv.DictReader(stream))
    times = [num(p, "t") for p in data]
    check(times == sorted(times), "unordered R46 studio samples")
    return times, data


def activity(folder, rows, seed):
    with read(folder, "r47-activity.jsonl") as stream:
        packets = [json.loads(line) for line in stream]
    check(len(rows) == len(packets), "activity and trace lengths differ")
    for n, (row, packet) in enumerate(zip(rows, packets), 1):
        choice, app = packet["choice"], packet["applied"]
        check(n == packet["seq"] == int(row["tick"]) and packet.get("seed", seed) == seed and
              abs(num(row, "now") - num(packet["input"], "Now")) < .0001, "activity clock or seed mismatch")
        if app["admitted"]:
            check(choice["Active"] and choice["Authoritative"] and choice["Ticket"] == app["ticket"] > 0
                  and app["committed"] and not app["veto"] and row["submitted"] == "1" and row["declined"] == "0",
                  "inconsistent grant")
    return packets


def gaps(intervals):
    total = longest = run = 0
    start = None
    for t, dt, silent in intervals:
        run = run + dt if silent else 0
        total += dt if silent else 0
        if run > longest:
            longest, start = run, rnd(t + dt - run)
    return dict(total=rnd(total), longest=rnd(longest), start=start)


def studio_event(packet, t, lit, changes, paused):
    # Shape and opacity are sampled BEFORE this grant. The output WorkshopId
    # may already identify a fresh field. Older captures have no object IDs.
    c, app, end = (packet[k] for k in ("choice", "applied", "end"))
    before = packet["input"].get("WorkshopId")
    if before in paused and lit and paused[before].get("resumeAt") is not None:
        paused.pop(before)["relitAt"] = rnd(t)
    if end["Id"] == "starlight" and end["Reason"] == "interrupted":
        event = dict(interruptedAt=rnd(t), workshop=before, shape=app.get("Shape"),
                     resumeAt=None, relitAt=None)
        changes.append(event)
        if before:
            paused[before] = event
    if c["Id"] == "starlight" and c["Started"] and c["Resumed"] and app["admitted"]:
        if before in paused and before == app.get("WorkshopId"):
            paused[before]["resumeAt"] = rnd(t)
        else:
            changes.append(dict(unverifiedResumeAt=rnd(t)))


def review(label):
    check(label.isalnum(), "expected a bare alphanumeric case label")
    folder = ROOT / label
    check(folder.resolve(strict=True) == folder and folder.is_dir(), "redirected or invalid case")
    for marker in ("MANIFEST.json", ".ceiling-opt-in", ".test_mode"):
        with read(folder, marker):
            pass
    case = load(folder, "case.json")
    runtime = load(folder, "runtime-assembly.json")
    profile = case["profile"]
    check(case["mode"] == "C" and profile == runtime["profile"] and
          (profile == "r46" or profile.startswith(("r47", "r48", "r49", "r50", "r51"))), "unexpected mode or profile")
    legacy = profile == "r46"
    trace = (folder / "trace.csv").exists()
    if trace:
        with read(folder, "trace.csv") as stream:
            rows = list(csv.DictReader(stream))
    else:
        check(legacy, "R47 and later require trace.csv")
        rows = plan_only(folder)
    check(len(rows) >= 2, "insufficient samples")
    packets = None if legacy else activity(folder, rows, case["seed"])
    old_times, old_art = old_light(folder) if legacy else ([], [])
    video = movie(folder)
    times = [num(r, "elapsed") for r in rows]
    check(times[0] >= 0 and all(b > a for a, b in zip(times, times[1:])), "invalid sample clock")
    # Do not pad to the requested duration when a capture ended early.
    stop = min(video["seconds"], times[-1] + .5) if video else times[-1]
    check(stop > times[0], "no overlap with capture")
    durations, signals, studio_ends = Counter(), Counter(), Counter()
    if not legacy:
        signals["ungranted"] = 0
    separate = Counter(samples=0, lit=0, walking=0, external=0, left=0, right=0)
    all_gaps, without_rest, shapes, changes, paused = [], [], {}, [], {}
    for i, (row, t) in enumerate(zip(rows, times)):
        if t >= stop:
            break
        until = min(times[i + 1], stop) if i + 1 < len(rows) else stop
        dt = until - t
        check(dt <= .75, "decision gap exceeds 750 ms")
        granted = None
        if packets is not None:
            packet = packets[i]
            app = packet["applied"]
            if app["admitted"]:
                granted = packet["choice"]["Id"]
                durations[granted] += dt
            else:
                signals["ungranted"] += dt
            opacity, points = num(app, "Opacity"), app["Points"]
            lit = app["visible"] and points > 0
            shape = app.get("Shape") or "unknown"
            if packet["end"]["Id"] == "starlight":
                studio_ends[packet["end"]["Reason"]] += 1
            studio_event(packet, t, lit, changes, paused)
        else:
            durations[row["move_motive"] or "(none)"] += dt
            idx = bisect_right(old_times, t) - 1
            art = old_art[idx] if idx >= 0 else {}
            opacity, points = float(art.get("opacity", 0)), int(art.get("points", 0))
            lit = opacity > .001 and points > 0
            shape = "unknown"
        if lit:
            field = shapes.setdefault(shape, dict(first=rnd(t), seconds=0, peakPoints=0, peakOpacity=0))
            field["seconds"] += dt
            field["peakPoints"] = max(field["peakPoints"], points)
            field["peakOpacity"] = max(field["peakOpacity"], rnd(opacity))
        sent = not trace or row["submitted"] == "1" and row["declined"] == "0"
        gaze = sent and row["finalLook"] != "None"
        reach = sent and num(row, "goalReach") > 0
        walking = row["walking"] == "1"
        rest = (granted if not legacy else row["move_motive"]) == "rest"
        if row.get("away") == "1" and packets is not None:
            separate["samples"] += 1
            remote = packet["input"]
            side = app.get("exhibitSide", 0)
            separate["external"] += int(bool(remote["Target"] or remote["CanObserve"] or
                                              app["gaze"] in ("Viewer", "Cue") or row["move_desktop"] == "1"))
            for key, active in (("lit", lit), ("walking", walking),
                                ("left", lit and side == -1), ("right", lit and side == 1)):
                if active:
                    separate[key] += dt
        blank = not (lit or gaze or reach or walking)
        all_gaps.append((t, dt, blank))
        without_rest.append((t, dt, blank and not rest))
        for k, flag in dict(lit=lit, gaze=gaze, reach=reach, walking=walking,
                            restWithoutSignals=rest and blank, workBusy=row.get("wsBusy") == "1",
                            clearing=row.get("wsClearing") == "1").items():
            signals[k] += dt if flag else 0
    for field in shapes.values():
        field["seconds"] = rnd(field["seconds"])
    if not trace:
        signals.pop("clearing")
        signals.pop("workBusy")
    if legacy and not old_art:
        signals["lit"] = None
    clear = workspace(rows, gait(folder)) if trace and (folder / "r32-gait.csv").exists() else None
    return dict(label=label, profile=profile, scenario=case["scenario"], seed=case["seed"],
                build=runtime["build"], planner=runtime["signals"]["decision"]["status"],
                requested=case["seconds"], video=video, sampled=rnd(stop - times[0]),
                source="trace" if trace else "plan-only", lastTraceAt=rnd(times[-1]),
                admitted=None if legacy else {k: rnd(v) for k, v in durations.items()},
                legacyMotives={k: rnd(v) for k, v in durations.items()} if legacy else None,
                signals={k: rnd(v) if v is not None else None for k, v in signals.items()},
                independent={k: v if k in ("samples", "external") else rnd(v) for k, v in separate.items()},
                noSignals=gaps(all_gaps), noSignalsExcludingRest=gaps(without_rest),
                shapes=shapes if not legacy or old_art else None,
                studioEnds=None if legacy else studio_ends,
                interruptions=None if legacy else changes, workspace=clear)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("labels", nargs="+")
    parser.add_argument("--root", type=Path, default=ROOT)
    args = parser.parse_args()
    if (args.root.parent != ROOT.parent or args.root.resolve() != args.root or
            not (args.root / "MANIFEST.json").is_file()):
        parser.error("expected a direct, local scratch task with a manifest")
    ROOT = args.root
    try:
        print(json.dumps(dict(
            scope="Isolated Player, seconds. Human review of original-speed video required.",
            proxy="No sampled lit points, submitted gaze, reach or walking. Not a pose or attention verdict.",
            limits="R46 has no grants. Plan-only uses plan signals. Null lit means unknown and gaps ignore light. "
                   "Null video means no decoder receipt. Compare only matching scenario, seed and coverage.",
            cases=[review(label) for label in args.labels]), allow_nan=False))
    except (ValueError, KeyError, IndexError, TypeError, OSError, csv.Error) as exc:
        parser.error(str(exc))

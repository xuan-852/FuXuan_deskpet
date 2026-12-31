"""Stream isolated C traces. Run python -B scripts/daily/r45_response.py FOLDER [...].
Only aggregate synthetic inputs, final targets and body observations. A plan,
a pose receipt and a workspace exit are separate kinds of evidence.
"""
import argparse
import csv
import json
import math
import re
from collections import Counter
from pathlib import Path

ROOT = Path("E:/FuXuanLab/scratch")
KINDS = {"VisualChange", "WindowOpen", "WindowResize", "WindowMove", "WorkLocus"}
COUNTERS = ("pixSamples", "pixProduced", "pixHits", "pixDrained", "ctxWitnessed")


def isolated(folder):
    folder = Path(folder).absolute()
    if folder.parent.parent != ROOT or folder.resolve(strict=True) != folder:
        raise ValueError("Expected a private scratch account")
    for name in (".test_mode", ".ceiling-opt-in", "MANIFEST.json", "case.json", "trace.csv"):
        path = folder / name
        if not path.is_file() or path.resolve(strict=True) != path:
            raise ValueError("Missing or linked C-probe input")
    case = json.loads((folder / "case.json").read_text(encoding="utf-8-sig"))
    if case.get("mode") != "C" or not all(
            re.fullmatch("[a-z0-9]{1,40}", case.get(key, "")) for key in ("profile", "scenario")):
        raise ValueError("Unsupported C-probe case")
    return folder, case


def point(row):
    return sample(row, "finalX"), sample(row, "finalY")


def sample(row, key):
    val = float(row[key])
    if not math.isfinite(val):
        raise ValueError("Non-finite telemetry")
    return val


def report(folder):
    folder, case = isolated(folder)
    sums, ws, kinds = Counter(), Counter(), Counter()
    previous = None
    episode = pending = None
    glances = []
    has_context = False
    duration = 0.0
    last_time = 0.0
    with (folder / "trace.csv").open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            now = sample(row, "elapsed")
            if row["mode"] != "C" or now < last_time or None in row or None in row.values():
                raise ValueError("Invalid trace row or clock")
            gap = now - last_time
            if previous and gap > .8:
                sums["gaps"] += 1
                episode = None
                if pending is not None:
                    ws["incomplete"] += 1
                    pending = None
            last_time = now
            for key in COUNTERS:
                # ContextAttention37.Reset clears its witness counter.
                old = int(previous[key]) if previous else 0
                new = int(row[key])
                if new < old:
                    sums["resets"] += 1
                sums[key] += new - old if new >= old else new
            # The pose callback follows a decision. Its count first becomes
            # visible in the next sample, which can already close the episode.
            if episode and episode["receipt"] is not None and (
                    int(row["ctxWitnessed"]) > int(previous["ctxWitnessed"])):
                episode["receipt"] = True
            has_context |= row["ctxReason"] != "na"
            active = row["ctxActive"] == "1"
            kind = row["ctxKind"] if active and row["ctxKind"] in KINDS else "other"
            if row["finalDesktop"] != "1" or row["finalLook"] != "Horizon":
                episode = None
            elif episode is None or episode["source"] != kind:
                kinds[kind] += 1
                episode = dict(at_s=round(now, 3), source=kind, target_updates=0,
                               fresh_hits_during=0, aim_toward_fresh_hit=0, eye_yaw_span_deg=0.,
                               head_yaw_span_deg=0., aim_dx=0., aim_dy=0.,
                               nose_shift_px=0., receipt=False if active else None)
                glances.append(episode)
                start = row
                eye_min = eye_max = sample(row, "eyeYaw")
                head_min = head_max = sample(row, "headYaw")
            else:
                # Only movement inside an uninterrupted episode counts. A new
                # aim in another episode never demonstrates continuous pursuit.
                before, after = point(previous), point(row)
                if math.dist(after, before) > .0025:
                    episode["target_updates"] += 1
                episode["aim_dx"] = round(after[0] - point(start)[0], 5)
                episode["aim_dy"] = round(after[1] - point(start)[1], 5)
                if int(row["pixHits"]) > int(previous["pixHits"]) and row["visFresh"] == "1":
                    episode["fresh_hits_during"] += 1
                    # The target moved toward fresh evidence. This says nothing
                    # about visible head travel or successful target recognition.
                    if kind == "VisualChange":
                        hit = sample(row, "pixHitX"), sample(row, "pixHitY")
                        if math.dist(hit, after) + .0025 < math.dist(hit, before):
                            episode["aim_toward_fresh_hit"] += 1
                eye, head = sample(row, "eyeYaw"), sample(row, "headYaw")
                eye_min, eye_max = min(eye_min, eye), max(eye_max, eye)
                head_min, head_max = min(head_min, head), max(head_max, head)
                episode["eye_yaw_span_deg"] = round(eye_max-eye_min, 3)
                episode["head_yaw_span_deg"] = round(head_max-head_min, 3)
                # Signed screen-x shift, not an eye Euler direction or a success score.
                episode["nose_shift_px"] = round(sample(row, "faceFwdX") - sample(start, "faceFwdX"), 3)

            # R32Workspace evaluates geometry before submitting a request.
            # Require a later settled, valid, uncovered exit for the same attempt.
            valid = all(row[k] == "1" for k in ("wsActive", "wsValid", "wsEvaluated", "wsBody"))
            if valid:
                ws["valid_samples"] += 1
                covered = row["wsCovered"] == "1"
                ws["covered_samples"] += int(covered)
                if covered and row["wsFresh"] == "1" and row["wsBusy"] == "1":
                    ws["fresh_blocked_samples"] += 1
                if row["wsRequest"] and int(row["wsRequest"]):
                    ws["requests"] += 1
                    if covered and row["wsState"] == "Moving" and pending is None:
                        ws["accepted_exits"] += 1
                        pending = now
                if pending is not None and now > pending:
                    if (row["wsState"] == "Cleared" and row["wsSettled"] == "1"
                            and row["wsCovered"] == "0" and row["walking"] == "0"):
                        ws["settled_clear"] += 1
                        duration += now - pending
                        pending = None
                    elif row["wsState"] in {"Blocked", "Lost", "Idle"}:
                        ws["not_confirmed"] += 1
                        pending = None
            elif pending is not None:
                ws["incomplete"] += 1
                pending = None
            previous = row
    if not previous:
        raise ValueError("Empty C trace")
    if pending is not None:
        ws["incomplete"] += 1
    counts = {k: ws[k] for k in ("valid_samples", "covered_samples", "fresh_blocked_samples",
                                  "requests", "accepted_exits", "settled_clear", "not_confirmed", "incomplete")}
    counts["mean_clear_s"] = round(duration/ws["settled_clear"], 3) if ws["settled_clear"] else None
    counts["evidence"] = ("no_geometry" if not ws["valid_samples"] else
                          "no_occlusion" if not ws["covered_samples"] else
                          "no_fresh_input" if not ws["fresh_blocked_samples"] and not ws["requests"] else
                          "no_accepted_exit" if not ws["accepted_exits"] else "observed")
    return dict(profile=case["profile"], scenario=case["scenario"], requested_s=case["seconds"],
                last_trace_s=round(last_time, 3), clock_gaps=sums["gaps"], counter_resets=sums["resets"],
                pixels={k: sums[k] for k in COUNTERS[:-1]} if sums["pixSamples"] else None,
                context_receipts=sums["ctxWitnessed"] if has_context else None,
                desktop_episodes=dict(kinds), episodes=glances, workspace=counts)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folders", nargs="+", type=Path)
    for folder in parser.parse_args().folders:
        print(json.dumps(report(folder), allow_nan=False))

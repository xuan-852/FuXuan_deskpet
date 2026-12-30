"""Aggregate isolated R36 C decisions. Print JSON only. No desktop or account reads.

Usage: python -B scripts/daily/ceiling_decisions.py GROUP [GROUP...]
Each GROUP is the directory made by ceiling_run.py or its trace.csv.
"""
import argparse
import csv
import json
import math
import sys
from collections import Counter
from pathlib import Path

STAGES = "bid attention reflect inquiry desktop room resident life gate workspace admit move".split()
COMMON = "motive result look focus head desktop carry side reach lift spread pair offset depth bend incline brace step turn hold".split()
TRAVEL = "travel approach facing acquired personal".split()
MAX_GAP = 0.5


def yes(r, name):
    return r[name] == "1"


def count(rows, name):
    return sum(yes(r, name) for r in rows)


def tags(rows, name):
    return dict(Counter(r[name] or "(blank)" for r in rows))


def seconds(r):
    return float(r["elapsed"])


def contiguous(a, b):
    return int(b["tick"]) == int(a["tick"]) + 1 and 0 < seconds(b) - seconds(a) <= MAX_GAP


def runs(rows, predicate):
    """Span between observed endpoints only. Do not carry the last sample forward."""
    total = longest = span = 0
    first = previous = None
    n = 0
    for r in rows:
        if not predicate(r):
            previous = None
            continue
        if first is None:
            first = round(seconds(r), 3)
        if previous is not None and contiguous(previous, r):
            delta = seconds(r) - seconds(previous)
            span += delta
            total += delta
            longest = max(longest, span)
        else:
            span = 0
        previous = r
        n += 1
    return {"ticks": n, "first_s": first, "span_s": round(total, 3), "longest_s": round(longest, 3)}


def stage_changes(rows):
    result = {}
    for before, after in zip(STAGES, STAGES[1:]):
        fields = COMMON if after == "move" else COMMON + TRAVEL
        edits = Counter()
        pairs = changed = 0
        for r in rows:
            if not yes(r, before + "_present") or not yes(r, after + "_present"):
                continue
            pairs += 1
            diff = [k for k in fields if r[before + "_" + k] != r[after + "_" + k]]
            edits.update(diff)
            changed += bool(diff)
        result[after] = {"compared": pairs, "changed": changed, "fields": dict(edits)}
    return result


def visual(rows):
    pulse = [r for r in rows if float(r["window"]) > 0 and not yes(r, "gone")]
    busy_pulse = [r for r in pulse if yes(r, "flow")]
    return {
        "pulse_ticks": len(pulse),
        "pulse_flow": len(busy_pulse),
        "pulse_flow_with_track": count(busy_pulse, "visual"),
        "pulse_nonflow_with_track": count(pulse, "visual") - count(busy_pulse, "visual"),
        "track_ticks": count(rows, "visual"),
        "desktop_view_ticks": count(rows, "viewing"),
        "desktop_plan_ticks": count(rows, "move_desktop"),
        "look_plans": tags(rows, "move_look"),
        "turn_proposals": sum(float(r["move_turn"]) != 0 for r in rows),
        "look_receipts": tags(rows, "receipt"),
        "secondary_focus_ticks": count(rows, "target"),
        "secondary_confirmed_ticks": count(rows, "confirmed"),
        "yaw_range_deg": [round(fn(float(r["yaw"]) for r in rows), 2) for fn in (min, max)] if rows else None,
    }


def offered(r):
    return bool(r["wsRequest"]) and int(r["wsRequest"]) != 0


def accepted(r):
    # Evaluate() cannot move Idle/Recheck to Moving. Only Accepted() can.
    return offered(r) and r["wsAtEvaluation"] in ("Idle", "Recheck") and r["wsState"] == "Moving"


def workspace(rows):
    eligible = [r for r in rows if yes(r, "wsTyping") and yes(r, "wsCovered") and yes(r, "wsFresh")]
    return {
        "evaluated": count(rows, "wsEvaluated"),
        "caret": count(rows, "wsCaret"),
        "typing": count(rows, "wsTyping"),
        "unknown_geometry": sum(not r["wsCovered"] for r in rows),
        "covered": runs(rows, lambda r: yes(r, "wsCovered")),
        "covered_while_typing_detected": runs(rows, lambda r: yes(r, "wsCovered") and yes(r, "wsTyping")),
        "fresh_typing_covered": len(eligible),
        "fresh_typing_covered_ready": count(eligible, "wsReady"),
        "fresh_typing_covered_blockers": tags(eligible, "wsBlockers"),
        "states": tags(rows, "wsState"),
        "exit_requests": sum(map(offered, rows)),
        "accepted": sum(map(accepted, rows)),
    }


def outcomes(rows):
    """Count each transition only once. An interrupted attempt is not a failure receipt."""
    attempts, events = [], []
    active = previous = None
    for r in rows:
        t = round(seconds(r), 3)
        state = r["wsState"]
        if previous is None or not contiguous(previous, r):
            active = None
            if state:
                events.append([t, state])
        elif state != previous["wsState"]:
            events.append([t, state])
        if offered(r):
            active = {"at_s": t, "from": r["wsAtEvaluation"], "pixels": int(r["wsRequest"]),
                      "accepted": accepted(r), "outcome": "unobserved" if accepted(r) else "not_accepted"}
            attempts.append(active)
            if not accepted(r):
                active = None
        elif active and state not in ("Moving", "Settling"):
            active.update(outcome=state or "unobserved", at_outcome_s=t, latency_s=round(t-active["at_s"], 3))
            active = None
        previous = r
    return {"state_entries": events, "requests": attempts}


def motor(rows):
    return {
        "operation": tags(rows, "operation"),
        "submitted_ticks": count(rows, "submitted"),
        "declined_flag_ticks": count(rows, "declined"),
        "requested_ahead_ticks": sum(int(r["requested"]) > int(r["published"]) for r in rows),
        "reaching_plan_ticks": sum(float(r["move_reach"]) > 0 for r in rows),
        "reach_withheld_ticks": sum(float(r["move_reach"]) > 0 and float(r["goalReach"]) == 0 for r in rows),
        "reaching_goal_ticks": sum(float(r["goalReach"]) > 0 for r in rows),
        "hold": runs(rows, lambda r: r["operation"] == "hold"),
        "hold_no_look_or_reach": runs(rows, lambda r: r["operation"] == "hold" and
                                      r["move_look"] == "None" and float(r["goalReach"]) == 0),
        "side_on_hold_75_105_deg": runs(rows, lambda r: r["operation"] == "hold" and
                                        75 <= abs(float(r["yaw"])) <= 105),
    }


def summary(rows):
    if not rows:
        return {"ticks": 0}
    return {
        "ticks": len(rows), "first_s": round(seconds(rows[0]), 3), "last_s": round(seconds(rows[-1]), 3),
        "flow": count(rows, "flow"), "available": count(rows, "available"),
        "prepared_cancel_added": sum(yes(r, "preparedCancel") and not yes(r, "cancel") for r in rows),
        "vigil": count(rows, "vigil"), "repose": count(rows, "repose"),
        "bid": tags(rows, "bid_motive"), "final": tags(rows, "move_motive"),
        "bid_final_motive_changes": sum(r["bid_motive"] != r["move_motive"] for r in rows),
        "visual": visual(rows), "workspace": workspace(rows), "motor": motor(rows),
    }


def group(folder):
    case = json.loads((folder / "case.json").read_text(encoding="utf-8-sig"))
    if case["mode"] != "C":
        raise ValueError(f"{folder.name}: require C group")
    with (folder / "trace.csv").open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        data = list(reader)
        if not data or len(set(reader.fieldnames)) != len(reader.fieldnames):
            raise ValueError(f"{folder.name}: missing observations or duplicate header")
    for r in data:
        if None in r or None in r.values() or r["mode"] != "C" or not yes(r, "resolved"):
            raise ValueError(f"{folder.name}: incomplete or invalid decision")
        if not math.isfinite(seconds(r)) or not yes(r, "bid_present") or not yes(r, "move_present"):
            raise ValueError(f"{folder.name}: invalid time or missing plan")
    if any(seconds(b) < seconds(a) or int(b["tick"]) <= int(a["tick"]) for a,b in zip(data, data[1:])):
        raise ValueError(f"{folder.name}: non-monotone capture")

    # The renderer may run before capture starts. TimeSec is clamped at zero then.
    end = float(case["seconds"])
    rows = [r for r in data if 0 < seconds(r) < end]
    if not rows:
        raise ValueError(f"{folder.name}: no samples within capture")
    scenario = case["scenario"]
    episodes = []
    for start, stop in ((0, 32), (32, 82), (82, end)):
        if start >= end:
            break
        stop = min(stop, end)
        current = [r for r in rows if start <= seconds(r) < stop]
        record = {"start_s": start, "stop_s": stop, "observed": summary(current)}
        on, off = (18,36) if scenario=="cross" and start==32 else (6,24)
        if scenario=="cross" and start==0:
            record["caret_transfer"] = summary([r for r in current if 18 <= seconds(r) < 24])
        for key, a, b in (("drag_only_slot", 2, min(on,11)), ("drag_slot", 2, 11), ("overlap_slot", on, 11),
                          ("typing_slot", on, off), ("after_slot", off, stop-start)):
            if start+a < stop and a < b:
                record[key] = summary([r for r in current if a <= seconds(r)-start < b])
        episodes.append(record)
    return {
        "case": case, "drag_enabled": scenario != "quiet", "keys_enabled": scenario in ("work", "far", "fallback", "cross"),
        "rows_outside_capture": len(data)-len(rows),
        "gaps": sum(not contiguous(a,b) for a,b in zip(rows, rows[1:])),
        "all": summary(rows), "stage_edits": stage_changes(rows),
        "workspace_history": outcomes(rows), "episodes": episodes,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("groups", nargs="+", type=Path)
    reports = {}
    for path in parser.parse_args().groups:
        folder = (path.parent if path.name == "trace.csv" else path).resolve(strict=True)
        if folder.name in reports:
            parser.error(f"duplicate case name: {folder.name}")
        reports[folder.name] = group(folder)
    json.dump({
        "notes": [
            "C fixture observations only. Slots follow the synthetic schedule and overlap. Check drag_enabled and keys_enabled.",
            "Spans sum adjacent matching sample intervals up to 0.5 s, with no extension across gaps or after the last sample.",
            "wsCovered uses the chosen geometric proxy, including a parked pointer without typing. Cleared is the policy receipt.",
            "Visual track, gaze plan, secondary confirmation and actual gaze differ. Hold is a motor operation, not full-body stillness.",
            "Plan edits compare recorded fields only. Goal submission and requested/published generations do not verify appearance."
        ],
        "groups": reports,
    }, sys.stdout, ensure_ascii=True, allow_nan=False, indent=2)
    print()


if __name__ == "__main__":
    main()

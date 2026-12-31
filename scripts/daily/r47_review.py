"""Review one or more *isolated* R47 captures. No policy replay or video scoring.

python -B scripts/daily/r47_review.py Probe47 Silent47 Natural47 [--report batch.json]
Bare names are direct children of the R47 scratch root. Reports go to audit/.
A zero exit status means records agree, not that every behaviour was expressed.
"""
import argparse
from bisect import bisect_left
from collections import Counter
import csv
from itertools import groupby
import json
import math
from pathlib import Path

ROOT = Path("E:/FuXuanLab/scratch/20270101-R47")
STEPS = ("plan.activity47", "plan.workspace", "plan.goal", "body.submit", "body.receipt")
GAZE_FIELDS = {"gazeEligible", "gazeSource", "gazeRequested", "gazeDeferred", "gazeWitnessed", "gazeWitnessTicket"}


def check(ok, reason):
    if not ok:
        raise ValueError(reason)


def read(folder, name):
    path = folder / name
    check(path.is_file() and path.resolve(strict=True) == path, f"missing or redirected {name}")
    return path.open(encoding="utf-8-sig", newline="")


def num(r, key):
    v = float(r[key])
    check(math.isfinite(v), "invalid " + key)
    return v


def rnd(v):
    return round(v, 3)


def span(values):
    a = list(values)
    return rnd(max(a)-min(a)) if a else None


def gait(folder):
    # Retain observed movement, not all 460+ controller channels.
    keys = "wall stagePx wristLYpx wristRYpx finalLeftHandY finalRightHandY finalLeftUpperArmY finalRightUpperArmY"
    data = {}
    with read(folder, "r32-gait.csv") as stream:
        last = -1
        for r in csv.DictReader(stream):
            f = int(r["frame"])
            check(f > last, "non-monotonic gait frames")
            last = f
            data[f] = dict(plan=int(r["plan"]), walk=r["walking"] == "1",
                           **{k: num(r, k) for k in keys.split()})
    check(data, "empty gait")
    return data


def workspace(trace, frames):
    events, pending, blocked = [], None, 0
    for row in trace:
        t = num(row, "elapsed")
        valid = all(row[k] == "1" for k in ("wsActive", "wsValid", "wsEvaluated", "wsBody"))
        covered = row["wsCovered"] == "1"
        busy = row["wsFresh"] == row["wsBusy"] == "1"
        blocked += int(valid and covered and busy)
        state = row["wsState"]
        x = frames[int(row["frame"])]["stagePx"]
        request = float(row["wsRequest"] or 0)
        if request and valid and covered:
            if pending is None:
                pending = dict(at=rnd(t), start=x, requestPx=request, attempts=0, result="incomplete")
                events.append(pending)
            pending["attempts"] += 1
        if not pending:
            continue
        pending["dxPx"] = rnd(x-pending["start"])
        if valid and not covered and state == "Cleared" and row["wsSettled"] == "1" and row["walking"] == "0":
            pending.update(result="settledClear", seconds=rnd(t-pending["at"]))
        elif not valid or state in {"Blocked", "Lost", "Idle"}:
            pending["result"] = "unconfirmed"
        else:
            continue
        pending = None
    return dict(freshBusyCoveredSamples=blocked, events=events)


def endings(samples):
    # Compare response *changes*, not absolute smile levels inherited from prior work.
    # Head/eye are trace angles, smile is an expression signal, not a rendered morph.
    tails, matches = [], []
    times = [num(r, "elapsed") for r, _ in samples]
    for i, (_, packet) in enumerate(samples):
        end = packet["end"]
        if not end["Ticket"] or end["Id"] == "quiet":
            continue
        lo, hi = bisect_left(times, times[i]-.65), bisect_left(times, times[i]+1.25)
        if lo == i or hi-i < 3:
            continue
        rows = samples[lo:hi]
        smile = [p["applied"]["smile"] for _, p in rows]
        head = [num(r, "headYaw") for r, _ in rows]
        tails.append(dict(at=rnd(times[i]), activity=end["Id"], end=end["Reason"],
                          smileBefore=rnd(smile[0]), smileRise=rnd(max(smile)-smile[0]),
                          headSpanDeg=span(head), nextActivity=packet["choice"]["Id"]))
        # Flag only a similar, non-flat waveform across different activities.
        for j, (name, past, turns) in enumerate(matches):
            if name == end["Id"] or len(smile) != len(past) or max(smile)-smile[0] < .15 or span(head) < 3:
                continue
            if all(max(abs((x-a[0])-(y-b[0])) for x, y in zip(a, b)) < tol
                   for a, b, tol in ((smile, past, .08), (head, turns, 1.5))):
                tails[-1]["similarTailAt"] = tails[j]["at"]
                break
        matches.append((end["Id"], smile, head))
    return tails


def studios(samples):
    # Sampled opacity is only a proxy. It cannot resolve a cut inside one decision tick.
    high, drops = None, []
    for row, rec in samples:
        app = rec["applied"]
        t, opacity = num(row, "elapsed"), app["Opacity"]
        if opacity >= .75:
            high = (t, opacity, rec["end"]["Reason"])
        elif high and opacity <= .05:
            start, peak, reason = high
            drops.append(dict(at=rnd(start), seconds=rnd(t-start), fromOpacity=rnd(peak),
                              toOpacity=rnd(opacity), paused=app["Paused"], nearEnd=reason,
                              rapid=t-start <= .7))
            high = None
    return drops


def studio_metrics(packets, idx, issues):
    """Studio counters in row i+1 are sampled before choosing its activity.

    Join them to row i's admitted ticket, including the closing receipt. Never
    extend the decision interval for motion, gaze, or grant counts. WorkshopId is
    optional on older players and can outlive a ticket across a soft interruption.
    """
    first = packets[idx[0]]
    c = first["choice"]
    before = first["input"].get("WorkshopId")
    workshop = first["applied"].get("WorkshopId")
    # A fresh award may still see the preceding exhibit fading in its input.
    retained = c["Resumed"] or not c.get("Started", True)
    if first["applied"]["admitted"] and (before is not None or workshop is not None):
        # A resume must keep the sampled field. A fresh field takes the new
        # ticket even if an older one was still fading during this decision.
        if not retained:
            workshop = c["Ticket"]
        elif before is not None:
            workshop = before
    baseline = first["applied"] if retained else {}
    last = baseline
    count, closing = 0, False
    points = baseline.get("Points", 0)
    opacity = baseline.get("Opacity", 0)
    progress = baseline.get("Progress", 0)
    for i in idx:
        if i+1 == len(packets):
            break  # The recording stopped without a final sample.
        prior, rec = packets[i], packets[i+1]
        end, receipt, art = rec["end"], rec["receipt"], rec["applied"]
        if (not prior["applied"]["admitted"] or receipt["Ticket"] != c["Ticket"]
                or receipt["Failed"] or lost_owner(rec["input"], prior)):
            continue
        if i == idx[-1] and (end["Id"] != c["Id"] or end["Ticket"] != c["Ticket"]
                or end["Target"] != c["Target"] or end["Reason"] in {"failed", "revoked", "epoch", "invalid"}
                or (end["Reason"] == "finished") != receipt["Finished"]):
            continue
        # rec.applied.WorkshopId is already for the NEXT decision and can be
        # zero or a different exhibit. The counters describe rec.input instead.
        ids = {v for v in (workshop, prior["applied"].get("WorkshopId"), rec["input"].get("WorkshopId"))
               if v is not None}
        if len(ids) > 1 or (ids and min(ids) <= 0):
            issues["studioWorkshopMismatch"] += 1
            break
        if ids:
            workshop = next(iter(ids))
        if last and ((last.get("Shape"), last["Total"]) != (art.get("Shape"), art["Total"])
                     or any(art[k] < last[k] for k in ("Points", "Seen", "Landings"))):
            issues["studioCounterDiscontinuity"] += 1
            break
        last = art
        count += 1
        closing = i == idx[-1]
        points = max(points, art["Points"])
        opacity = max(opacity, art["Opacity"])
        progress = max(progress, art["Progress"])
    return dict(workshopId=workshop, studioSamples=count, closingSample=closing,
                points=points, seenDelta=last.get("Seen", 0)-baseline.get("Seen", 0),
                landingDelta=last.get("Landings", 0)-baseline.get("Landings", 0),
                peakOpacity=rnd(opacity), peakProgress=rnd(progress))


def without_grant(row, rec, protected):
    """Classify a denied activity separately from a submitted neutral body plan."""
    a = rec["applied"]
    intent = (a["move"] or a["reach"] > 0 or row["finalLook"] != "None"
              or num(row, "move_turn") != 0 or num(row, "move_step") != 0)
    if not intent and protected:
        return "workspace"
    if intent or row["operation"] != "hold":
        return "output" if a["committed"] or a["move"] or row["operation"] == "walk" else "withheldPlan"
    if a.get("gazeDeferred"):
        return "deferredGaze"
    if a["committed"]:
        if row["move_motive"] not in ("", "quiet"):
            return "otherHold"
        return "quietFallback" if rec["choice"]["Active"] else "neutralHold"
    return "withheld" if rec["choice"]["Active"] else "inactive"


def brake_transition(samples, i, frames):
    """Verify the previous walk, the actual stop and the next receipt.

    Operation describes an asynchronous worker. A brake request alone is
    insufficient. Preserve residual pixel travel even when no new walk began.
    Missing or reordered evidence stays subject to the ordinary denial checks.
    """
    if not 0 < i < len(samples)-1:
        return None
    prev, prior = samples[i-1]
    row, rec = samples[i]
    nxt = samples[i+1][0]
    a = rec["applied"]
    if not (prior["applied"]["admitted"] and prev["driveWalking"] == "1" and
            not rec["choice"]["Active"] and not a["admitted"] and a["veto"] and
            not a["committed"] and not a["move"] and a["walking"] and
            a["gaze"] == "None" and a["reach"] == 0 and row["operation"] == "walk" and
            row["finalLook"] == "None" and not row["move_motive"] and
            row["wsBrake"] == row["wsBusy"] == row["priorCommand"] == row["submitted"] == "1" and
            row["move_hold"] == "1" and num(row, "move_step") == num(row, "move_turn") == 0 and
            row["declined"] == row["driveWalking"] == row["driveEngaged"] == "0" and
            row["priorRequested"] == row["requested"] == row["priorPublished"] == row["published"] and
            nxt["operation"] == "hold" and nxt["driveWalking"] == nxt["walking"] == "0"):
        return None
    first, end = int(row["frame"]), int(nxt["frame"])
    if not 0 < end - first <= 240 or first-1 not in frames or not frames[first-1]["walk"]:
        return None
    if any(k not in frames or frames[k]["walk"] for k in range(first, end+1)):
        return None
    return dict(tick=int(row["tick"]), frame=first, nextFrame=end,
                residualPx=rnd(frames[end]["stagePx"]-frames[first]["stagePx"]),
                spanPx=span(frames[k]["stagePx"] for k in range(first, end+1)))


def lost_owner(inp, prior):
    return (inp["Revoked"] or inp["Epoch"] != prior["input"]["Epoch"] or
            prior["choice"]["Id"] == "observe" and (
                not inp["CanObserve"] or inp["Target"] != prior["choice"]["Target"]))


def submitted_look(row, a):
    return a["committed"] and row["finalLook"] != "None" and a["gaze"] == row["finalLook"]


def observation(samples, issues):
    """Observe decisions and previous-ticket receipts use different clocks.

    P4 has no ticketed witness flag. A finalLook, a trace receipt or a cumulative
    ctxWitnessed counter alone cannot identify which activity looked at a target.
    """
    extended = any(GAZE_FIELDS.intersection(rec["applied"]) or "receiptSource" in rec for _, rec in samples)
    stages = Counter(dict.fromkeys(("canObserve", "pixelAuthorized", "freshPixel", "requested", "contextActive",
                                    "flowRequests", "revoked", "activityAllowed",
                                    "admitted", "withheld", "finalLook", "submittedLook", "admittedLook",
                                    "receiptAfterLoss", "receiptWithInformation", "immediateRetarget"), 0))
    reasons, candidates, sources, receipts = Counter(), Counter(), Counter(), Counter()
    confirmed, witnessed, ineligible = Counter(), Counter(), Counter()
    for i, (row, rec) in enumerate(samples):
        a, c, inp, r = (rec[k] for k in ("applied", "choice", "input", "receipt"))
        observe = c["Active"] and c["Id"] == "observe"
        if extended:
            check(GAZE_FIELDS.issubset(a) and "receiptSource" in rec, "partial gaze telemetry")
            if (a["gazeEligible"] != inp["CanObserve"] or a["gazeRequested"] != observe
                    or a["gazeDeferred"] != (observe and not a["admitted"])):
                issues["gazeRequestMismatch"] += 1
        stages["canObserve"] += int(inp["CanObserve"])
        stages["activityAllowed"] += int(inp["Allowed"])
        stages["revoked"] += int(inp["Revoked"])
        stages["pixelAuthorized"] += int(row["pixAuth"] == "1")
        stages["freshPixel"] += int(row["pixAuth"] == row["visSample"] == row["visFresh"] == "1")
        if a.get("gazeSource"):
            candidates[a["gazeSource"]] += 1
            if a["gazeSource"] != "none" and not inp["CanObserve"]:
                ineligible[row["ctxReason"]] += 1
            if a["gazeSource"] == "pixel" and inp["CanObserve"] and (
                    row["pixAuth"] != "1" or row["pixPaused"] == "1"):
                issues["pixelEligibleWithoutAuthority"] += 1
        if observe:
            stages["requested"] += 1
            stages["flowRequests"] += int(inp["Flow"])
            sources[a.get("gazeSource") or "unknown"] += 1
            reasons[row["ctxReason"]] += 1
            stages["contextActive"] += int(row["ctxActive"] == "1")
            stages["admitted"] += int(a["admitted"])
            stages["withheld"] += int(not a["admitted"])
            stages["finalLook"] += int(row["finalLook"] != "None")
            planned = submitted_look(row, a)
            stages["submittedLook"] += int(planned)
            stages["admittedLook"] += int(planned and a["admitted"])
            if extended and a["admitted"] and not planned:
                issues["gazeAdmissionWithoutPlan"] += 1
        # A glance may finish just as the target disappears. Report the witness
        # against its prior owner even when the ledger discards its benefit.
        prev = samples[i-1][1] if i else None
        owner = (prev and prev["choice"]["Id"] == "observe" and prev["applied"]["admitted"]
                 and prev["choice"]["Ticket"] == r["Ticket"] > 0)
        success = bool(owner and r["Finished"] and not r["Failed"])
        if extended:
            source = rec["receiptSource"]
            evidence = (success and a["gazeWitnessed"] and a["gazeWitnessTicket"] == r["Ticket"]
                        and source in {"focus", "desktop", "glance"})
            if evidence:
                witnessed[r["Ticket"]] += 1
            elif success or a["gazeWitnessed"] or a["gazeWitnessTicket"] or source != "none":
                issues["gazeWitnessMismatch"] += 1
        if success:
            confirmed[r["Ticket"]] += 1
            receipts[rec.get("receiptSource", "unknown")] += 1
            stages["receiptWithInformation"] += int(r["Information"] > 0)
            if lost_owner(inp, prev):
                stages["receiptAfterLoss"] += 1
                if extended:
                    issues["gazeReceiptAfterLoss"] += 1
        end = rec["end"]
        if end["Id"] == "observe" and end["Reason"] == "invalid" and observe and end["Target"] != c["Target"]:
            stages["immediateRetarget"] += 1
    return (dict(ticks=stages, sourceTicks=candidates or None, ineligibleContextReasons=ineligible if extended else None,
                 requestedSources=sources, requestedContextReasons=reasons,
                 receiptSources=receipts, receiptCount=sum(confirmed.values()),
                 witnessedCount=sum(witnessed.values()) if extended else None),
            confirmed, witnessed if extended else None)


def review(folder):
    folder = (ROOT / folder).absolute()
    check(folder.parent == ROOT and folder.resolve(strict=True) == folder, "isolated R47 case required")
    for marker in (".test_mode", ".ceiling-opt-in"):
        with read(folder, marker):
            pass
    records = []
    for name in ("case.json", "runtime-assembly.json", "decode.json"):
        with read(folder, name) as stream:
            records.append(json.load(stream))
    case, runtime, decode = records
    with read(folder, "trace.csv") as stream:
        trace = list(csv.DictReader(stream))
    with read(folder, "r47-activity.jsonl") as stream:
        packets = [json.loads(line) for line in stream]
    check(trace and len(trace) == len(packets), "trace / activity count differs")
    check(case["mode"] == "C" and case["profile"] == runtime["profile"], "wrong mode or profile")
    frames = gait(folder)
    clock = list(frames)
    windows = [bisect_left(clock, int(t["frame"])) for t in trace] + [len(clock)]
    samples = list(zip(trace, packets))
    issues, signals, ends, nonpolicy_walks = Counter(), Counter(), {}, Counter()
    profile = runtime["profile"]
    parts = {c["component"]: c for c in runtime["components"]}
    candidates = packets[0]["candidates"]
    owners = [k for k in ("planner.soul47", "planner.spaced47", "planner.silent47") if k in parts and parts[k]["runs"]]
    owner = owners[0] if len(owners) == 1 else None
    if not owner or owner == "planner.silent47" and candidates or any(c["failed"] for c in parts.values()):
        issues["assembly"] += 1
    runs = {k: parts.get(k, {}).get("runs", 0) for k in STEPS}
    if any(n != len(trace) or not any(parts[k]["readers"].values()) for k, n in runs.items()):
        issues["assemblyRunCount"] += 1
    checks = decode["checks"]
    if (not all(decode[k] for k in ("complete", "fully_decoded", "silent")) or decode["dropped"]
            or abs(decode["frames"] / decode["fps"] - case["seconds"]) > .05
            or not {0, decode["frames"]-1}.issubset({x["frame"] for x in checks})
            or not any(abs(x["frame"]-decode["frames"]/2) <= 1 for x in checks)
            or not all(x["alpha_pixels"] > 0 and x["unity"] in frames for x in checks)):
        issues["captureCoverage"] += 1

    gaze, observed, witnesses = observation(samples, issues)
    brakes = []
    credited, denied, commits = Counter(), Counter(), Counter()
    for i, (row, rec) in enumerate(samples):
        c, a, inp, receipt, end = (rec[k] for k in ("choice", "applied", "input", "receipt", "end"))
        check(int(row["tick"]) == rec["seq"] == i+1 and abs(num(row, "now")-inp["Now"]) < .0001,
              "Step clock or sequence mismatch")
        f = int(row["frame"])
        check(f in frames and windows[i] < windows[i+1], "missing or reused decision frame")
        if frames[f]["plan"] != int(row["planId"]):
            signals["planIdChangedAtFrame"] += 1  # asynchronous worker, not a ticket join
        if rec.get("candidates", candidates) != candidates or rec.get("seed", case["seed"]) != case["seed"]:
            issues["bankOrSeedChanged"] += 1
        if c["Active"] and (c["Id"] not in candidates or inp["Revoked"] or
                not inp["Allowed"] and not (inp["Flow"] and c["Id"] == "observe")):
            issues["unauthorizedChoice"] += 1
        if c["Active"] and c["Id"] == "observe" and not (
                inp["CanObserve"] and c["Target"] > 0 and c["Target"] == inp["Target"]):
            issues["invalidObservation"] += 1
        if not c["Authoritative"] or a["ticket"] != c["Ticket"] or a["admitted"] and (
                not c["Active"] or not a["committed"] or a["veto"] or row["submitted"] != "1" or row["declined"] == "1"):
            issues["grantMismatch"] += 1
        if (a["consumer"] or "") != row["move_motive"] or abs(a["reach"]-num(row, "goalReach")) > .001:
            issues["appliedTraceMismatch"] += 1
        prior = packets[i-1] if i else None
        if receipt["Ticket"] and not receipt["Failed"]:
            if not prior or not prior["applied"]["admitted"] or receipt["Ticket"] != prior["choice"]["Ticket"]:
                signals["unassignedReceipt"] += 1
            elif lost_owner(inp, prior):
                signals["receiptAfterLoss"] += 1
            else:
                for gain in ("Information", "Recovery", "Relief"):
                    credited[receipt["Ticket"], gain] += receipt[gain]
        if end["Ticket"]:
            ticket = end["Ticket"]
            if any(end[g] > credited[ticket, g]+.0001 for g in ("Information","Recovery","Relief")):
                issues["benefitWithoutReceipt"] += 1
            if (not prior or ticket in ends or ticket != prior["choice"]["Ticket"]
                    or end["Id"] != prior["choice"]["Id"] or end["Target"] != prior["choice"]["Target"]
                    or end["Reason"] == "finished" and (not receipt["Finished"] or receipt["Failed"]
                        or receipt["Ticket"] != ticket or not prior["applied"]["admitted"])):
                issues["unpairedEnd"] += 1
            ends[ticket] = end
        protected = row["wsState"] in {"Moving", "Settling", "Recheck"} or row["wsClearing"] == "1"
        if not a["admitted"]:
            category = without_grant(row, rec, protected)
            if category == "output" and not protected:
                stopped = brake_transition(samples, i, frames)
                if stopped is not None:
                    brakes.append(stopped)
                    category = "brakedPriorWalk"
            denied[category] += 1
            if a["committed"]:
                commits[category] += 1
            if row["operation"] == "walk":
                label = "brakedPriorWalk" if category == "brakedPriorWalk" else (
                    "workspace" if protected else "unattributed")
                nonpolicy_walks[label] += 1
            if category == "output" or (not c["Active"] and not protected and (
                    category == "withheldPlan" or row["move_motive"] not in ("", "quiet"))):
                issues["unownedMotionOrGaze"] += 1
        if row["receipt"] != "None":
            signals["traceFocusReceiptTicks"] += 1
        if a["gaze"] != row["finalLook"]:
            signals["lookChangedAfterProposal"] += 1

    episodes = []
    for ticket, group in groupby(range(len(trace)), key=lambda j: packets[j]["choice"]["Ticket"]):
        if not ticket:
            continue
        idx = list(group)
        body = [frames[k] for k in clock[windows[idx[0]]:windows[idx[-1]+1]]]
        chosen = [trace[j] for j in idx]
        apps = [packets[j]["applied"] for j in idx]
        c = packets[idx[0]]["choice"]
        if any(packets[j]["choice"]["Id"] != c["Id"] or packets[j]["choice"]["Target"] != c["Target"]
               or packets[j]["input"]["Epoch"] != packets[idx[0]]["input"]["Epoch"] for j in idx):
            issues["ticketIdentityChanged"] += 1
        name, outcome = c["Id"], ends.get(ticket, {})
        grants = sum(a["admitted"] for a in apps)
        entry = dict(ticket=ticket, activity=name, start=rnd(num(chosen[0], "elapsed")), ticks=len(idx),
                     grants=grants, resumed=c["Resumed"], end=outcome.get("Reason", "open"),
                     progress=rnd(outcome.get("Progress", packets[idx[-1]]["choice"]["Progress"])),
                     dxPx=rnd(body[-1]["stagePx"]-body[0]["stagePx"]),
                     walkingFrames=sum(r["walk"] for r in body))
        episodes.append(entry)
        if not outcome:
            signals["openAtCaptureEnd" if idx[-1] == len(trace)-1 else "unresolvedTicket"] += 1
        if not grants and outcome:
            signals["selectedNeverAdmitted"] += 1
        if name == "move":
            entry["travelRequests"] = sum(a["move"] for a in apps)
            if grants and (not entry["walkingFrames"] or abs(entry["dxPx"]) < 2):
                signals["grantedMoveWithoutTravel"] += 1
        if name in {"observe", "starlight"}:
            entry.update(lookTicks=sum(r["finalLook"] != "None" for r in chosen),
                         eyeDeg=span(num(r, "eyeYaw") for r in chosen),
                         headDeg=span(num(r, "headYaw") for r in chosen),
                         facePx=span(num(r, "faceFwdX") for r in chosen),
                         info=outcome["Information"] if outcome else None)
        if name == "observe":
            entry.update(epoch=packets[idx[0]]["input"]["Epoch"], target=c["Target"],
                         admittedLookTicks=sum(a["admitted"] and submitted_look(r, a) for r, a in zip(chosen, apps)),
                         receiptCount=observed[ticket],
                         witnessedCount=witnesses[ticket] if witnesses is not None else None)
            if grants and not entry["admittedLookTicks"]:
                signals["grantWithoutLook"] += 1
            if grants and outcome and outcome["Information"] <= 0:
                signals["grantWithoutObservedInformation"] += 1
            if outcome and outcome["Information"] > 0 and not observed[ticket]:
                issues["observationWithoutReceipt"] += 1
        if name == "starlight":
            entry.update(studio_metrics(packets, idx, issues))
            if grants and not entry["studioSamples"]:
                signals["grantWithoutStudioSample"] += 1
            elif grants and not entry["peakOpacity"]:
                signals["grantWithoutStudioOpacity"] += 1
            if grants and entry["end"] == "finished" and not entry["closingSample"]:
                issues["missingStudioCompletion"] += 1
        if name in {"stretch", "support", "cover", "starlight"}:
            entry.update(reachTicks=sum(a["reach"] > 0 for a in apps),
                         wristYSpanPx=[span(r["wrist"+side+"Ypx"] for r in body) for side in "LR"],
                         bothAboveShoulders=any(all(r["final"+side+"HandY"] > r["final"+side+"UpperArmY"]
                                                   for side in ("Left", "Right")) for r in body))
            if grants and not entry["reachTicks"]:
                signals[name+"WithoutReach"] += 1
            if grants and entry["reachTicks"] and max(entry["wristYSpanPx"]) < 3:
                signals["reachWithoutVisibleWristLift"] += 1
        if name in {"rest", "move", "stretch", "cover", "support"}:
            entry.update(recovery=rnd(outcome["Recovery"]) if outcome else None,
                         relief=rnd(outcome["Relief"]) if outcome else None)
        if entry["end"] == "open" and idx[-1] != len(trace)-1:
            issues["missingEnd"] += 1

    gaze["ticketEnds"] = Counter(e["end"] for e in episodes if e["activity"] == "observe")
    fades, tails = studios(samples), endings(samples)
    for e in episodes:
        if e["grants"] and e["end"] in ("failed", "stalled"):
            signals["failedAfterAdmission"] += 1
    for fade in fades:
        if fade["rapid"]:
            signals["fastSampledFade"] += 1
    for end in tails:
        if "similarTailAt" in end:
            signals["similarTail"] += 1
    return dict(folder=folder.name, scenario=case["scenario"], profile=profile, build=runtime["build"],
                owner=owner, runs=runs, steps=len(trace), gaitFrames=len(frames), checks=len(checks),
                capture={k:decode[k] for k in ("seconds","frames","fully_decoded","samples","missing_slots","max_gap_ms")},
                issues=issues, signals=signals, walksWithoutGrant=nonpolicy_walks, brakes=brakes,
                withoutGrant=denied, committedWithoutGrant=commits, observation=gaze,
                workspace=workspace(trace, frames), episodes=episodes, sampledOpacityDrops=fades, endProxies=tails)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folders", nargs="+", type=Path)
    parser.add_argument("--report", type=Path, help="New JSON basename in the existing R47 audit directory")
    args = parser.parse_args()
    report = dict(evidence="Recorded isolated Player. No re-run, no native input or visible-quality verdict.",
                  scope="Frames show sampled pose and stage motion. Smile, opacity and head angles are proxies. "
                        "Submitted looks denote accepted plans. Ticketed witnesses refer to the prior decision. "
                        "Studio counters include the prior owner's closing sample. Landings measure particles on a hand. "
                        "Null means unavailable telemetry or an open outcome. Quiet fallback is a neutral submission. "
                        "Gate failures are in issues. Other flags require inspection against the video.",
                  cases=[review(d) for d in args.folders])
    text = json.dumps(report, indent=2, allow_nan=False)
    if args.report:
        dest = ROOT / "audit" / args.report
        check(args.report.name == str(args.report) and args.report.suffix == ".json" and ":" not in args.report.name
              and dest.parent.resolve(strict=True) == dest.parent, "report must be a new audit JSON file")
        with dest.open("x", encoding="utf-8") as output:
            output.write(text + "\n")
    else:
        print(text)
    raise SystemExit(int(any(c["issues"] for c in report["cases"])))

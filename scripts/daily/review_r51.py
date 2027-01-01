"""Compare two isolated ceiling C recordings. JSON goes to stdout only.

python -B scripts/daily/review_r51.py E:/FuXuanLab/scratch/TASK/Old50 E:/FuXuanLab/scratch/TASK/New51

Run ceiling_film.py on each take first. Use the same Player, scenario, seed,
duration and initial position. Passing the same take twice checks the parser.
"""
import argparse
from bisect import bisect_right
from collections import Counter
import csv
import json
import math
from pathlib import Path

if __package__:
    from .r45_still import soles
    from .r47_review import check, lost_owner, num, read, rnd, workspace
    from .r48_review import activity, load, movie, studio_event
else:
    from r45_still import soles
    from r47_review import check, lost_owner, num, read, rnd, workspace
    from r48_review import activity, load, movie, studio_event


SCRATCH = Path("E:/FuXuanLab/scratch")
PHASES = ("raw", "map", "fit", "drape", "final")
SCREEN_PX = 30


def take(path):
    folder = path.absolute()
    check(folder.parent.parent == SCRATCH and folder.name.isalnum() and ".." not in folder.parts,
          "expected an isolated scratch task and case")
    for p in (SCRATCH.parent, SCRATCH, folder.parent, folder):
        check(not getattr(p.lstat(), "st_file_attributes", 0) & 0x400, "redirected scratch path")
    check(folder.resolve(strict=True) == folder, "redirected case")
    for name in (".test_mode", ".ceiling-opt-in", "MANIFEST.json"):
        with read(folder, name):
            pass
    case, runtime = load(folder, "case.json"), load(folder, "runtime-assembly.json")
    check(case["mode"] == "C" and runtime["profile"] == case["profile"], "mode/profile mismatch")
    check(not any(c["failed"] for c in runtime["components"]), "component failure")
    return folder, case, runtime


def recording(folder, seconds):
    video = movie(folder)
    check(video and video["fullyDecoded"] and video["complete"] and video["fps"] == 30
          and video["frames"] == seconds * 30, "full-length decoded film required")
    receipt = load(folder, "decode.json")
    with read(folder, "timeline.csv") as stream:
        samples = list(csv.DictReader(stream))
    times = [num(s, "timestamp") for s in samples]
    frames = [int(s["unity"]) for s in samples]
    check(len(samples) == receipt["samples"] and len(samples) >= 2 and times[0] == receipt["start"]
          and all(t < u for t, u in zip(times, times[1:]))
          and all(a < b for a, b in zip(frames, frames[1:])), "invalid capture timeline")
    # Use the same presentation rule as ceiling_film. The last captured sample
    # need not be visible at the last encoded 30 Hz presentation.
    encoded = [frames[bisect_right(times, times[0] + i / video["fps"]) - 1]
               for i in range(video["frames"])]
    check(all(encoded[r["frame"]] == r["unity"] for r in receipt["checks"]), "timeline/film mismatch")
    video.update(rawSamples=len(samples), uniqueFrames=len(set(encoded)), missingSlots=receipt["missing_slots"])
    return video, times[0], encoded


def decisions(folder, case):
    with read(folder, "trace.csv") as stream:
        rows = list(csv.DictReader(stream))
    packets = activity(folder, rows, case["seed"])
    times = [num(r, "elapsed") for r in rows] + [case["seconds"]]
    frames = [int(r["frame"]) for r in rows]
    dt = [b-a for a, b in zip(times, times[1:])]
    check(len(rows) > 1 and times[0] >= 0 and all(0 < d <= .75 for d in dt)
          and all(a < b for a, b in zip(frames, frames[1:])), "gapped or unordered decision clock")
    return rows, packets, dt, frames


def prior_success(packets, i, ticket):
    """Completion belongs to the previous admitted ticket, even at a switch."""
    if not i or ticket <= 0:
        return False
    p, prior = packets[i], packets[i-1]
    r = p["receipt"]
    # The new Player also emits presented51=false for the legacy R50 planner.
    # Only a continuous owner needs a generation-matched presentation receipt.
    return (r["Ticket"] == ticket == prior["choice"]["Ticket"] and prior["applied"]["admitted"]
            and r["Finished"] and not r["Failed"] and r.get("Status", 0) in (0, "Measured")
            and (not prior["choice"].get("Continuous") or p["applied"]["presented51"])
            and not lost_owner(p["input"], prior))


def studio(rows, packets, durations):
    episodes, exhibits, changes, paused = {}, {}, [], {}
    granted, ends = Counter(), Counter()
    lit_seconds = reach_seconds = 0
    for i, (row, packet, dt) in enumerate(zip(rows, packets, durations)):
        t = num(row, "elapsed")
        a, c, end = (packet[k] for k in ("applied", "choice", "end"))
        active = c["Id"] if a["admitted"] else "ungranted"
        granted[active] += dt
        if active == "starlight":
            ep = episodes.setdefault(c["Ticket"], dict(at=rnd(t), workshop=a["WorkshopId"],
                                      resumed=c["Resumed"], seconds=0, end="open", success=None))
            ep["seconds"] += dt
            reach_seconds += dt if num(a, "reach") > 0 else 0
        if end["Id"] == "starlight":
            ends[end["Reason"]] += 1
            if end["Ticket"] in episodes:
                ep = episodes[end["Ticket"]]
                success = (end["Reason"] == "finished" and prior_success(packets, i, end["Ticket"])
                           and ep["workshop"] == packet["input"]["WorkshopId"] > 0)
                ep.update(end=end["Reason"], endAt=rnd(t), success=success)
        # Studio counters are sampled BEFORE the new grant. A fading exhibit
        # can outlive its ticket, and a resume can reuse the same workshop.
        lit = a["visible"] and a["Points"] > 0
        studio_event(packet, t, lit, changes, paused)
        if lit:
            key = packet["input"]["WorkshopId"]
            exhibit = exhibits.setdefault(key, dict(shape=a["Shape"], first=rnd(t), seconds=0,
                                                      peakPoints=0, peakProgress=0, landings=0))
            check(key > 0 and exhibit["shape"] == a["Shape"], "visible workshop identity mismatch")
            exhibit["seconds"] += dt
            exhibit["peakPoints"] = max(exhibit["peakPoints"], a["Points"])
            exhibit["peakProgress"] = max(exhibit["peakProgress"], rnd(a["Progress"]))
            exhibit["landings"] = max(exhibit["landings"], a["Landings"])
            lit_seconds += dt
    for event in (*episodes.values(), *exhibits.values()):
        event["seconds"] = rnd(event["seconds"])
    return dict(admittedSeconds={k: rnd(v) for k, v in granted.items()}, litSeconds=rnd(lit_seconds),
                studioReachSeconds=rnd(reach_seconds), tickets=episodes, exhibits=exhibits, ends=ends,
                confirmedFinished=sum(ep["success"] is True for ep in episodes.values()), interruptions=changes)


def gaze(rows, packets, durations):
    groups = {name: dict(seconds=0, candidates=Counter(), eligible=Counter(), requested=0,
                         admitted=0, witnessed=Counter()) for name in ("typing", "nonTyping", "away")}
    receipts, unconfirmed = [], []
    for i, (row, p, dt) in enumerate(zip(rows, packets, durations)):
        a = p["applied"]
        group = groups[context(row)]
        group["seconds"] += dt
        if a["gazeSource"] != "none":
            group["candidates"][a["gazeSource"]] += 1
        if a["gazeEligible"]:
            group["eligible"][a["gazeSource"]] += 1
        if a["gazeRequested"]:
            group["requested"] += 1
            group["admitted"] += int(a["admitted"])
        if not (a["gazeWitnessed"] or a["gazeWitnessTicket"] or p["receiptSource"] != "none"):
            continue
        ticket = a["gazeWitnessTicket"]
        if not (a["gazeWitnessed"] and prior_success(packets, i, ticket)
                and packets[i-1]["applied"]["gazeRequested"]
                and p["receiptSource"] in ("glance", "focus", "desktop")):
            unconfirmed.append(int(row["tick"]))
            continue
        before = rows[i-1]
        owner = context(before)
        groups[owner]["witnessed"][p["receiptSource"]] += 1

        def delta(part):
            return [rnd(num(row, part+axis) - num(before, part+axis)) for axis in ("Yaw", "Pitch")]

        receipts.append(dict(ticket=ticket, at=rnd(num(before, "elapsed")), receiptAt=rnd(num(row, "elapsed")),
                             source=packets[i-1]["applied"]["gazeSource"], witness=p["receiptSource"],
                             owner=owner, receivedDuring=context(row), eyeDeltaDeg=delta("eye"),
                             headDeltaDeg=delta("head")))
    for group in groups.values():
        group["seconds"] = rnd(group["seconds"])
    return dict(byRequestContext=groups, receipts=receipts, unconfirmedTicks=unconfirmed)


def context(row):
    return "away" if row["away"] == "1" else "typing" if row["wsTyping"] == "1" else "nonTyping"


def poses(folder):
    """Keep the two hand positions in each phase's OWN frame of reference."""
    data = {}
    last, wall = -1, -1
    with read(folder, "r32-gait.csv") as stream:
        for r in csv.DictReader(stream):
            frame = int(r["frame"])
            check(frame > last and num(r, "wall") > wall, "gait clock out of order")
            last, wall = frame, num(r, "wall")
            pose = dict(wall=wall, stagePx=num(r, "stagePx"), op=r["op"], walk=r["walking"] == "1",
                        plan=int(r["plan"]), published=r["requested"] == r["published"], feet=soles(r))
            for side in ("Left", "Right"):
                hand = {phase: tuple(num(r, phase+side+"Hand"+axis) for axis in "XYZ") for phase in PHASES}
                for phase in ("raw", "final"):
                    hand[phase+"Relative"] = tuple(x - num(r, phase+side+"UpperArm"+axis)
                                                  for x, axis in zip(hand[phase], "XYZ"))
                hand["screen"] = tuple(num(r, "wrist"+side[0]+axis+"px") for axis in "XY")
                pose[side] = hand
            data[frame] = pose
    return data


def spread(values):
    if not values:
        return None
    s = sorted(values)
    return dict(p99=rnd(s[math.ceil(len(s)*.99)-1]), peak=rnd(s[-1]))


def ticket(p):
    c = p["choice"]
    return c["Ticket"] if p["applied"]["admitted"] else None


def motion(data, rows, packets, frames, encoded, start):
    # Decision ticks and the worker's tick, plan and generation are different
    # clocks. Forward-fill only between decision frames. Never zip CSV rows.
    check(all(f in data for f in frames), "decision without a committed gait frame")
    check(all(f in data for f in encoded), "film sample without a committed gait frame")
    window = [f for f in data if encoded[0] <= f <= encoded[-1]]
    check(len(window) >= 2 and frames[0] <= window[0], "insufficient aligned motion")
    operations, per_workshop = Counter(), Counter()
    dt_ms, pixels, events, walking = [], [], [], []
    mm = {k: [] for k in (*PHASES, "rawRelative", "finalRelative")}
    first_on_film = {}
    for index, f in enumerate(encoded):
        first_on_film.setdefault(f, index)
    walk, planted = None, None
    gaps = walk_seconds = path = wrists = 0
    drift = []
    for prev, frame in zip(window, window[1:]):
        a, b = data[prev], data[frame]
        if frame != prev + 1:
            gaps += frame - prev - 1
            walk = planted = None
            continue
        dt = b["wall"] - a["wall"]
        dt_ms.append(dt*1000)
        operations[a["op"]] += dt
        path += abs(b["stagePx"]-a["stagePx"])
        if a["walk"]:
            walk_seconds += dt
            if not walk:
                walk = dict(start=rnd(a["wall"]-start), startPx=a["stagePx"])
                walking.append(walk)
            walk.update(stop=rnd(b["wall"]-start), dxPx=rnd(b["stagePx"]-walk["startPx"]))
        else:
            walk = None
        if a["op"] == "hold" and not a["walk"] and a["feet"]:
            planted = planted or a["feet"]
            drift.append(max(abs(x-y) for x, y in zip(a["feet"], planted)))
        else:
            planted = None

        hands = {}
        for side in ("Left", "Right"):
            old, new = a[side], b[side]
            px = math.dist(old["screen"], new["screen"])
            pixels.append(px)
            for k in mm:
                mm[k].append(1000*math.dist(old[k], new[k]))
            if px > SCREEN_PX:
                hands[side] = dict(px=rnd(px), mm={k: rnd(v[-1]) for k, v in mm.items()})
        if not hands:
            continue
        wrists += len(hands)
        i = bisect_right(frames, frame)-1
        current, previous = packets[i], packets[bisect_right(frames, prev)-1]
        app, prior = current["applied"], previous["applied"]
        workshop = app["WorkshopId"] or prior["WorkshopId"]
        per_workshop[workshop] += 1
        events.append(dict(frame=frame, at=rnd(b["wall"]-start), dtMs=rnd(dt*1000), hands=hands,
                           filmFrames=[first_on_film.get(prev), first_on_film.get(frame)],
                           tick=int(rows[i]["tick"]), framesAfterDecision=frame-frames[i],
                           tickets=[ticket(previous), ticket(current)], reach=[prior["reach"], app["reach"]],
                           workshop=workshop, op=[a["op"], b["op"]], walk=b["walk"],
                           generationMatched=b["published"], planMatched=b["plan"] == int(rows[i]["planId"])))
    check(dt_ms, "no adjacent gait samples")
    film_px = [max(math.dist(data[a][side]["screen"], data[b][side]["screen"]) for side in ("Left", "Right"))
               for a, b in zip(encoded, encoded[1:])]
    gait = dict(seconds=rnd(sum(dt_ms)/1000), operationsSeconds={k: rnd(v) for k, v in operations.items()},
                walkingSeconds=rnd(walk_seconds), walks=walking, pathPx=rnd(path), plantedHoldDriftPx=spread(drift))
    wrist = dict(framePairs=len(dt_ms), missingFrames=gaps, dtMs=spread(dt_ms), displacementPx=spread(pixels),
                 displacementMm={k: spread(v) for k, v in mm.items()}, jumpPairs=len(events), jumpingWrists=wrists,
                 byWorkshop=per_workshop, jumps=events, filmJumpPairs=sum(x > SCREEN_PX for x in film_px),
                 filmDisplacementPx=spread(film_px))
    return gait, wrist


def review(path):
    folder, case, runtime = take(path)
    video, start, encoded = recording(folder, case["seconds"])
    rows, packets, durations, frames = decisions(folder, case)
    data = poses(folder)
    gait, wrist = motion(data, rows, packets, frames, encoded, start)
    continuous = [p for p in packets if p["choice"].get("Continuous")]
    status = {0: "Measured", 1: "Pending", 2: "Interrupted", 3: "Withheld"}
    receipts = [p["receipt"]["Status"] for p in continuous if p["receipt"]["Ticket"]]
    execution = None
    if continuous:
        execution = dict(ticks=len(continuous), receiptStatus=Counter(status.get(s, s) for s in receipts),
                         pendingTicks=sum(p["applied"]["pending51"] for p in continuous),
                         presentedTicks=sum(p["applied"]["presented51"] for p in continuous))
    return dict(label=folder.name, case=case, build=runtime["build"], planner=runtime["signals"]["decision"]["status"],
                components51=[c["component"] for c in runtime["components"] if "51" in c["component"]],
                video=video, decisions=len(rows), maxDecisionGap=rnd(max(durations)), execution51=execution,
                gait=gait, wrist=wrist,
                studio=studio(rows, packets, durations), gaze=gaze(rows, packets, durations),
                workspace=workspace(rows, data))


def exposure(report):
    """Compare like shapes even if autonomous workshops start at different times."""
    by_shape = {}
    for key, item in report["studio"]["exhibits"].items():
        shape = by_shape.setdefault(item["shape"], dict(first=item["first"], litSeconds=0, jumpPairs=0))
        shape["litSeconds"] = rnd(shape["litSeconds"] + item["seconds"])
        shape["jumpPairs"] += report["wrist"]["byWorkshop"][key]
    return by_shape


def compare(old, new):
    a, b = review(old), review(new)

    def metrics(r):
        art = r["studio"]
        return dict(jumpPairs=r["wrist"]["jumpPairs"], filmJumpPairs=r["wrist"]["filmJumpPairs"],
                    walkingSeconds=r["gait"]["walkingSeconds"], litSeconds=art["litSeconds"],
                    studioReachSeconds=art["studioReachSeconds"], confirmedFinished=art["confirmedFinished"],
                    interruptions=art["ends"].get("interrupted", 0), gazeReceipts=len(r["gaze"]["receipts"]))

    before, after = metrics(a), metrics(b)
    base, candidate = exposure(a), exposure(b)
    by_shape = {k: [base.get(k), candidate.get(k)] for k in sorted(base.keys() | candidate.keys())}
    different = [k for k in ("scenario", "seed", "seconds", "normalizedX")
                 if a["case"].get(k) != b["case"].get(k)]
    return dict(scope="Isolated Player, synthetic input. This report does not score visual quality.",
                sameTake=old.absolute() == new.absolute(), sameBuild=a["build"] == b["build"],
                differentInputs=different, byShape=by_shape,
                delta=None if different else {k: rnd(after[k]-v) for k, v in before.items()},
                notes=[
                    "byShape shows [baseline, candidate]. Jumps include workshop transitions. Less exposure can reduce counts.",
                    "Over 30 px on either wrist flags one adjacent Unity frame pair. Film pairs use 30 Hz resampling.",
                    "Each mm step is within its own coordinate system. Raw includes travel. Relative subtracts upper arm.",
                    "Ticket context is the latest decision, not proof of asynchronous motor ownership. Null film frames were skipped.",
                    "Studio and gaze use decision intervals. Open tickets are censored. Glance is a bounded gesture, not point acquisition.",
                    "Eye and head deltas are yaw/pitch at decision samples. Planted hold drift is a visual proxy only.",
                ], cases=[a, b])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    args = parser.parse_args()
    try:
        print(json.dumps(compare(args.baseline, args.candidate), allow_nan=False))
    except (OSError, ValueError, IndexError, KeyError, TypeError, csv.Error) as exc:
        parser.error(str(exc))

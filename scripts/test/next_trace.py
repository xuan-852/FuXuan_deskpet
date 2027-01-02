"""Read-only FxMachineTrace v1 audit. Use --seq, --frame or --seconds to inspect one decision."""
import argparse
from bisect import bisect_right
import csv
from collections import Counter
import json
import math
from pathlib import Path
import re
import stat
import sys


SCRATCH = Path("E:/FuXuanLab/scratch")
TRACE_NAME = re.compile(r"machine-[0-9a-f]{32}\.jsonl")
TAG = re.compile(r"[A-Za-z0-9_./:+\-]{0,160}")
LIMIT = 48 * 1024 * 1024
MAX_LINE = 128 * 1024
MAX_ROWS = 48001  # 48,000 captured records and a possible limit marker
PLANNERS = {(True, False): "planner.next", (True, True): "planner.compare",
            (False, False): "planner.continuous51"}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique(pairs):
    result = dict(pairs)
    require(len(result) == len(pairs), "Duplicate JSON member")
    return result


def finite(value):
    v = float(value)
    require(math.isfinite(v), "Invalid number")
    return v


def decode(raw):
    try:
        obj = json.loads(raw.decode("utf-8-sig"), object_pairs_hook=unique,
                         parse_float=finite, parse_constant=finite)
    except (ValueError, RecursionError) as error:
        raise ValueError("Invalid JSON") from error
    require(type(obj) is dict, "Expected a JSON object")
    return obj


def regular(path, limit=None):
    info = path.lstat()
    require(not (getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT),
            "Reparse points are not allowed")
    if limit is None:
        require(stat.S_ISDIR(info.st_mode), "Expected a directory")
    else:
        require(stat.S_ISREG(info.st_mode) and info.st_nlink == 1 and info.st_size <= limit,
                "Expected a bounded, unlinked regular file")
    return path


def inputs(folder, trace):
    require(folder.is_absolute() and ".." not in folder.parts and folder.is_relative_to(SCRATCH)
            and folder != SCRATCH, "Expected an absolute isolated scratch directory")
    for parent in (*reversed(folder.parents), folder):
        regular(parent)
    regular(folder / ".test_mode", 65536)
    manifest = decode(regular(folder / "MANIFEST.json", 512 * 1024).read_bytes())
    require(all(type(manifest.get(k)) is str and manifest[k] for k in ("task", "owner", "created", "expires")),
            "Missing isolation manifest fields")
    runtime = decode(regular(folder / "runtime-assembly.json", 4 * 1024 * 1024).read_bytes())
    if trace is None:
        candidates = [p.name for p in folder.glob("machine-*.jsonl")]
        require(len(candidates) == 1, "Select exactly one resident with --trace machine-<guid>.jsonl")
        trace = candidates[0]
    require(TRACE_NAME.fullmatch(trace), "Invalid trace filename")
    return runtime, regular(folder / trace, LIMIT)


def records(stream):
    for index in range(1, MAX_ROWS + 1):
        line = stream.readline(MAX_LINE + 1)
        if not line:
            return
        require(len(line) <= MAX_LINE and line.endswith(b"\n"), f"Oversized or truncated row {index}")
        try:
            yield decode(line)
        except ValueError as error:
            raise ValueError(f"Invalid JSON at row {index}") from error
    require(not stream.read(1), "Capture exceeds row limit")


# FxMachineTrace emits only fixed diagnostic fields. Keep permissive runtime metadata
# separate and never echo arbitrary keys, path contents, exception text or JSON records.
def shape(b="", i="", f="", s="", optional="", **nested):
    return {**{name: kind for kind, names in (("b", b), ("i", i), ("f", f), ("s", s), ("?", optional))
               for name in names.split()}, **nested}


START = shape(i="version seed", f="time", s="kind profile build kernel utc")
LAYER = shape(i="order", f="lx ly lz rx ry rz", s="writer")
POSE = shape(b="current suspended degraded granted", i="seq frame ticket epoch request published",
             f="time lx ly rx ry", s="kind", optional="owner", stages=[LAYER])
TIMED_POSE = dict(POSE, fieldFrame="i", spin="f", angle="f",
                  surface=shape(i="frame width height spans", f="readMs convertMs clipMs windowMs presentMs"))
RELEASE = shape(b="declined", i="seq frame ticket", f="time", s="kind")
DECISION = shape(
    i="seq frame epoch", f="time now", s="kind reason",
    next=shape(b="Enabled Shadow InputDiff ChoiceDiff HasPermit MayTravel", i="Step Instance Ticket",
               optional="State Fault Evidence Activity End"),
    world=shape(b="Free Revoked Cancel Away Stable Walking GoalPending Call sharedFlow Private "
                  "PrivateMove Flow Blocked Hands Move Create Attentive",
                i="Target WorkshopId source", f="Salience"),
    prior=shape(b="Admitted Witnessed", i="Ticket Target Epoch Requested Published", optional="source",
                receipt=shape(i="Ticket Status", b="Finished Failed", f="Progress Recovery Information Relief")),
    input=shape(i="Epoch Target WorkshopId", f="Now WorkshopStep Curiosity RestDrive Absorption Load Salience SpaceNeed",
                b="Allowed Revoked Stable HandsFree CanMove CanCreate CanObserve Flow Walking PostureBlocked QuietClear51"),
    choice=shape(optional="Id Reason", i="Ticket Target", f="Score Progress Engagement",
                 b="Active Started Resumed Authoritative Continuous"),
    state=shape(f="Energy Sleepiness Stiffness Interest Engagement Fatigue"),
    end=shape(optional="Id Reason", i="Ticket Target", f="Progress Recovery Information Relief"),
    workspace=shape(b="Brake Clearing reserved Vetoed DidMove", i="RequestPixels"),
    goal=shape(optional="Motive", s="look", i="Side", f="Step Turn requestedReach Reach Lift"),
    execution=shape(b="submitted committed denied refused admitted declined",
                    i="request published", optional="operation"),
    studio=shape(optional="Shape", i="Points Total", f="Progress Opacity", b="Finished Paused"))
SCHEMA = {"start": START, "pose": POSE, "decision": DECISION, "release": RELEASE, "limit": shape(s="kind")}
CLOCK_DOMAINS = dict(observe="Observe", think="Think", resolve="Resolve", command="Command",
                     present="Present", services="ServiceResult")
INSTALL = {"Startup", "Window", "Services"}
CLOCKED = dict(DECISION, clocks={key: "i" for key in CLOCK_DOMAINS})
METRIC = shape(i="passes completed peakUs failed", b="running", s="domain lastFailed")


def validate(obj, schema):
    require(type(obj) is dict and obj.keys() == schema.keys(), "Missing or unexpected trace fields")
    for key, kind in schema.items():
        x = obj[key]
        if type(kind) is dict:
            validate(x, kind)
        elif type(kind) is list:
            require(type(x) is list and 1 <= len(x) <= 48, "Invalid layer list")
            for layer in x:
                validate(layer, kind[0])
        elif kind == "b":
            require(type(x) is bool, f"Invalid flag {key}")
        elif kind == "i":
            require(type(x) is int and -(2**63) <= x < 2**63, f"Invalid integer {key}")
        elif kind == "f":
            require(type(x) in (float, int) and abs(x) <= 3.403e38, f"Invalid measurement {key}")
        else:
            require((kind == "?" and x is None) or (type(x) is str and TAG.fullmatch(x)), f"Invalid tag {key}")


def phase_metrics(runtime, start):
    fields = {"executor", "kernel", "clocks"}
    mounted = [c["component"] for c in runtime["components"] if c["output"] == "machine/phase-clock"]
    if not fields.intersection(runtime):
        require(not mounted, "Clock provider has no report")
        return {}
    require(fields <= runtime.keys() and runtime["kernel"] == start["kernel"], "Incomplete or mismatched kernel")
    require(mounted == [runtime["executor"]] == ["executor.phased"], "Invalid clock provider")
    domains = INSTALL.union(CLOCK_DOMAINS.values())
    require(type(runtime["clocks"]) is list and len(runtime["clocks"]) == len(domains), "Invalid phase count")
    metrics = {}
    for metric in runtime["clocks"]:
        validate(metric, METRIC)
        name = metric["domain"]
        require(name in domains and name not in metrics, "Duplicate or unknown phase")
        require(min(metric[k] for k in ("passes", "completed", "peakUs", "failed")) >= 0 and
                metric["passes"] == metric["completed"] + metric["failed"] + int(metric["running"]),
                "Invalid phase accounting")
        if name in INSTALL:
            require(metric["passes"] == 1, "Repeated or absent installation phase")
        metrics[name] = metric
    return metrics


def assembly(runtime, start):
    require(start["version"] == 1 and runtime["schema"] == 3, "Unsupported capture or assembly schema")
    require(start["profile"] == runtime["profile"] and start["build"] == runtime["build"],
            "Capture profile/build mismatch")
    for key in ("build", "kernel"):
        require(re.fullmatch("[a-f0-9]{32}", start[key]), "Invalid build identifier")
    components = runtime["components"]
    require(type(components) is list and components and
            all(type(c["failed"]) is bool and TAG.fullmatch(c["component"]) for c in components),
            "Invalid assembly components")
    signals = runtime["signals"]
    planner = signals["decision"]["status"]
    owners = [c["component"] for c in components if c["output"] == "self/strategy"]
    require(owners == [planner] and planner in PLANNERS.values(), "Decision owner mismatch in assembly")
    motor = signals["motor-owner"]["status"]
    status = signals["motor"]["status"]
    require(TAG.fullmatch(motor) and TAG.fullmatch(status), "Invalid motor tags")
    phases = phase_metrics(runtime, start)
    return dict(profile=start["profile"], build=start["build"], kernel=start["kernel"], planner=planner,
                executor=runtime.get("executor"), phases=phases,
                authority="Next" if planner == "planner.next" else "Activity47",
                motor=motor, motorSignal=status, failedComponents=[c["component"] for c in components if c["failed"]])


def point(stage, side):
    return tuple(stage[side + k] for k in "xyz")


def layer_delta(a, b, side):
    # A layer's increment in a frame is its AFTER minus BEFORE world position.
    # Compare that vector with the very same layer in the other frame.
    pa, pb = point(a[0], side), point(b[0], side)
    base = math.dist(pa, pb)
    largest = 0
    candidate = None
    for index in range(1, len(b)):
        ca, cb = point(a[index], side), point(b[index], side)
        magnitude = math.dist(tuple(x - y for x, y in zip(ca, pa)), tuple(x - y for x, y in zip(cb, pb)))
        if magnitude > largest:
            largest = magnitude
            candidate = dict(writer=b[index]["writer"], order=b[index]["order"], index=index,
                             deltaWorld=magnitude)
        pa, pb = ca, cb
    return dict(sourceDeltaWorld=base, largestLayerChange=candidate)


class Wrists:
    def __init__(self):
        self.last = self.peak = self.largest = None
        self.pairs = self.missing = self.gaps = self.changes = self.jumps = self.hands = 0
        self.examples = []

    def add(self, row):
        prev, self.last = self.last, row
        if prev is None:
            return None
        gap = row["frame"] - prev["frame"] - 1
        require(gap >= 0, "Duplicate or reversed pose frame")
        if gap:
            self.missing += gap
            self.gaps += 1
            return dict(missingFrames=gap, comparable=False)
        self.pairs += 1
        a, b = prev["stages"], row["stages"]
        aligned = len(a) == len(b) and all(x["writer"] == y["writer"] and x["order"] == y["order"]
                                            for x, y in zip(a, b))
        self.changes += not aligned
        pair = dict(frame=row["frame"], seq=row["seq"], prevSeq=prev["seq"],
                    sameEpoch=prev["epoch"] == row["epoch"], sameTicket=prev["ticket"] == row["ticket"],
                    dtMs=(row["time"] - prev["time"]) * 1000, layersAligned=aligned)
        peak = 0
        for side, name in (("l", "left"), ("r", "right")):
            px = math.hypot(*(row[side + k] - prev[side + k] for k in "xy"))
            self.hands += px > 30
            peak = max(peak, px)
            hand = pair[name] = dict(px=px)
            if aligned:
                hand.update(layer_delta(a, b, side))
                candidate = hand["largestLayerChange"]
                if candidate and (not self.largest or candidate["deltaWorld"] > self.largest["deltaWorld"]):
                    self.largest = dict(frame=row["frame"], seq=row["seq"], hand=name, px=px, **candidate)
        pair["peakPx"] = peak
        if not self.peak or peak > self.peak["peakPx"]:
            self.peak = pair
        if peak > 30:
            self.jumps += 1
            if len(self.examples) < 12:
                self.examples.append(pair)
        return pair

    def result(self):
        return dict(adjacentPairs=self.pairs, gapCount=self.gaps, missingFrames=self.missing,
                    layerChanges=self.changes, jumpPairs=self.jumps, jumpingWrists=self.hands,
                    peak=self.peak, largestLayerChange=self.largest, firstJumps=self.examples,
                    interpretation=">30 px per adjacent game frame pair. Layer deltas use world units; association only.")


def presentation(row, decision, released):
    if not decision or released:
        return "released" if released else "beforeDecision"
    c, e = decision["choice"], decision["execution"]
    if not e["admitted"] or not c["Active"] or not row["granted"]:
        return "notGranted"
    if row["owner"] != c["Id"] or row["ticket"] <= 0 or row["ticket"] != c["Ticket"]:
        return "wrongOwner"
    if not row["current"] or row["epoch"] != decision["epoch"]:
        return "wrongEpoch"
    if row["suspended"] or row["degraded"]:
        return "unavailable"
    if row["request"] < 0 or row["request"] != e["request"] or row["request"] != row["published"]:
        return "generationMismatch"
    return "matched"


def followup(decision, following):
    if not following:
        return None
    prior = following["prior"]
    ticket = decision["choice"]["Ticket"]
    request = decision["execution"]["request"]
    matches = (decision["execution"]["admitted"] and ticket > 0 and prior["Admitted"] and
               prior["Ticket"] == ticket and prior["Epoch"] == decision["epoch"] == following["epoch"] and
               prior["Requested"] == request == prior["Published"] and request >= 0)
    return dict(seq=following["seq"], matches=matches, witnessed=matches and prior["Witnessed"],
                receiptTicketMatches=ticket > 0 and prior["receipt"]["Ticket"] == ticket,
                prior=prior)


def evidence(d):
    prior, permit = d["prior"], d["next"]
    status = permit["Evidence"] or "unreported"
    # A look can be on screen before the eye controller confirms acquisition.
    # Keep the raw rejection tag, distinguish a missing receipt from a foreign one.
    if status == "TicketMismatch" and prior["Ticket"] > 0 and prior["receipt"]["Ticket"] == 0:
        return "no-receipt"
    return status


def film_frame(receipt, samples, seconds):
    count, fps = receipt["frames"], receipt["fps"]
    require(receipt["fully_decoded"] is True and receipt["complete"] is True and fps == 30
            and type(count) is int and 0 < count <= 4950 and len(samples) == receipt["samples"]
            and samples and samples[0][0] == receipt["start"], "Incomplete film timeline")
    require(math.isfinite(seconds) and 0 <= seconds < count / fps, "Time outside film")
    require(all(t < u and a < b for (t, a), (u, b) in zip(samples, samples[1:])), "Unordered film samples")
    stamps = [t for t, _ in samples]

    def at(n):
        require(type(n) is int and 0 <= n < count, "Invalid film frame")
        return samples[bisect_right(stamps, stamps[0] + n / fps) - 1][1]

    checked = {c["frame"]: c["unity"] for c in receipt["checks"]}
    require({0, count // 2, count-1} <= checked.keys() and all(at(k) == v for k, v in checked.items()),
            "Wrong film or mismatched samples")
    index = min(count - 1, math.floor(seconds * fps))
    return dict(seconds=seconds, index=index, unity=at(index), first=at(0), last=at(count-1))


def locate_frame(folder, seconds):
    receipt = decode(regular(folder / "decode.json", 65536).read_bytes())
    with regular(folder / "timeline.csv", 2*1024*1024).open(encoding="utf-8-sig", newline="") as src:
        rows = [(finite(r["timestamp"]), int(r["unity"])) for r in csv.DictReader(src)]
    return film_frame(receipt, rows, seconds)


def explain(d):
    return dict(seq=d["seq"], frame=d["frame"], epoch=d["epoch"], world=d["world"],
                clocks=d.get("clocks"), evidence=evidence(d),
                activityInput=d["input"], prior=d["prior"], state=d["state"], choice=d["choice"],
                end=d["end"], nextPermit=d["next"], workspace=d["workspace"], goal=d["goal"],
                execution=d["execution"], reason=d["reason"], studio=d["studio"])


def analyze(runtime, stream, *, seq=None, frame=None, seconds=None):
    """Stream one resident. Query by exact sequence/frame or as-of time since start."""
    require(sum(x is not None for x in (seq, frame, seconds)) <= 1, "Use one lookup option")
    query = seq is not None or frame is not None or seconds is not None
    require(seconds is None or (math.isfinite(seconds) and seconds >= 0), "Invalid relative time")
    rows = records(stream)
    start = next(rows, None)
    require(start and start.get("kind") == "start", "No capture start")
    validate(start, START)
    host = assembly(runtime, start)
    totals, reasons, states, failures, presented = (Counter() for _ in range(5))
    receipts = Counter()
    wrists = Wrists()
    current = interval = detail = None
    last_clocks = None
    first, last = {}, {}
    last_time, last_frame, limited = start["time"], -1, False
    released = False

    def close(following):
        if current is None:
            return
        result = followup(current, following)
        if current["execution"]["admitted"]:
            totals["admitted"] += 1
            totals["withMatchingPose"] += int(interval["matched"] > 0)
            totals["witnessedNext"] += int(bool(result and result["witnessed"]))
            totals["withoutFollowingDecision"] += following is None
        if detail and detail["seq"] == current["seq"]:
            detail["nextObservation"] = result

    for row in rows:
        kind = row.get("kind")
        require(not limited and type(kind) is str and kind in SCHEMA and kind != "start", "Invalid trace order")
        validate(row, CLOCKED if kind == "decision" and "clocks" in row else
                 TIMED_POSE if kind == "pose" and "surface" in row else SCHEMA[kind])
        if kind == "limit":
            limited = True
            continue
        require(row["time"] >= last_time and row["frame"] >= last_frame, "Reversed trace clock or frame")
        last_time, last_frame = row["time"], row["frame"]
        elapsed = last_time - start["time"]
        first.setdefault(kind, elapsed)
        last[kind] = elapsed
        totals[kind] += 1
        require(row["seq"] == totals["decision"], "Trace sequence mismatch")

        if kind == "decision":
            close(row)
            clocks = row.get("clocks")
            require(not current or ("clocks" in current) == ("clocks" in row), "Inconsistent clock schema")
            if host["phases"]:
                require(clocks and all(v >= 0 for v in clocks.values()), "Missing or invalid phase counters")
                require(all(clocks[k] > (last_clocks or {}).get(k, 0) for k in ("think", "resolve")),
                        "Decision missing a fresh think or resolve pass")
                require(not last_clocks or all(clocks[k] >= last_clocks[k] for k in clocks), "Phase counter reversed")
            else:
                require(not clocks or not any(clocks.values()), "Trace has clocks without runtime executor")
            last_clocks = clocks
            current = row
            n, e, c = row["next"], row["execution"], row["choice"]
            expected = PLANNERS.get((n["Enabled"], n["Shadow"]))
            require(host["planner"] == expected, "Trace and runtime decision owners differ")
            if expected == "planner.next":
                require(not c["Active"] or n["HasPermit"], "Active Next decision lacks permission")
                if n["HasPermit"]:
                    require((n["Activity"], n["Ticket"]) == (c["Id"], c["Ticket"]), "Next owner mismatch")
            if n["Shadow"]:
                totals["compared"] += 1
                totals["inputDiff"] += n["InputDiff"]
                totals["choiceDiff"] += n["ChoiceDiff"]
            if n["Enabled"]:
                receipts[evidence(row)] += 1
                states[n["State"] or "unspecified"] += 1
                totals["noPermit"] += not n["HasPermit"]
                if n["Fault"]:
                    failures[n["Fault"]] += 1
            if e["admitted"]:
                require(c["Active"] and c["Ticket"] > 0 and e["submitted"] and e["committed"] and
                        not (e["declined"] or e["denied"] or e["refused"] or row["workspace"]["Vetoed"]),
                        "Inconsistent admission and execution flags")
            reasons[row["reason"]] += 1
            totals["rejected"] += c["Active"] and not e["admitted"]
            totals["workspaceVeto"] += row["workspace"]["Vetoed"]
            for key in ("denied", "refused", "declined"):
                totals[key] += e[key]
            interval = dict(poses=0, matched=0, firstMatchedFrame=None, releaseFrame=None,
                            jumpPairs=0, peakPx=None, peakFrame=None)
            released = False

        if not current:
            if kind == "pose":
                wrists.add(row)
                presented["beforeDecision"] += 1
            continue
        selected = seq == row["seq"] or frame == last_frame or seconds is not None and elapsed <= seconds
        if selected and (not detail or detail["seq"] != current["seq"]):
            detail = explain(current)
            detail.update(at=current["time"] - start["time"], interval=interval, pose=None)
        if kind == "release":
            if not released:
                interval["releaseFrame"] = last_frame
                interval["releaseDeclined"] = row["declined"]
            released = True
            totals["releaseDeclined"] += row["declined"]
        elif kind == "pose":
            pair = wrists.add(row)
            status = presentation(row, current, released)
            presented[status] += 1
            interval["poses"] += 1
            if pair and "peakPx" in pair:
                interval["jumpPairs"] += pair["peakPx"] > 30
                if interval["peakPx"] is None or pair["peakPx"] > interval["peakPx"]:
                    interval.update(peakPx=pair["peakPx"], peakFrame=last_frame)
            if status == "matched":
                interval["matched"] += 1
                if interval["firstMatchedFrame"] is None:
                    interval["firstMatchedFrame"] = last_frame
            if selected and (seq is None or detail["pose"] is None or interval["firstMatchedFrame"] == last_frame):
                detail["pose"] = dict(frame=last_frame, at=elapsed, status=status, wristPair=pair,
                                      **{k: row[k] for k in ("owner", "ticket", "epoch", "current", "request",
                                                           "published", "suspended", "degraded", "granted")})
    close(None)
    require(current and totals["pose"], "Trace requires decision and pose evidence")
    # The independently sampled heartbeat may precede or follow this resident's last decision.
    host["lastTraceMinusHeartbeat"] = {
        phase: last_clocks[key] - host["phases"][phase]["passes"] for key, phase in CLOCK_DOMAINS.items()
    } if host["phases"] else None
    duration = last_time - start["time"]
    if query:
        require(detail and (seconds is None or seconds <= duration), "Requested sample not recorded")
    return dict(runtime=host, seconds=duration, limitReached=limited, decisions=totals["decision"],
                firstDecisionAt=first["decision"], decisionSpanSeconds=last["decision"] - first["decision"],
                firstPoseAt=first["pose"], poseSpanSeconds=last["pose"] - first["pose"],
                poses=totals["pose"], releases=totals["release"],
                comparison={k: totals[k] for k in ("compared", "inputDiff", "choiceDiff")},
                evidence=receipts, states=states, faultFlaggedSteps=failures, reasons=reasons,
                refusals={k: totals[k] for k in ("noPermit", "rejected", "workspaceVeto", "denied", "refused",
                                                 "declined", "releaseDeclined")},
                execution={k: totals[k] for k in ("admitted", "withMatchingPose", "witnessedNext",
                                                  "withoutFollowingDecision")},
                poseStatus=presented, wrists=wrists.result(), query=detail)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, help="absolute isolated capture directory under E:/FuXuanLab/scratch")
    parser.add_argument("--trace", help="one machine-<guid>.jsonl basename if multiple residents were recorded")
    when = parser.add_mutually_exclusive_group()
    when.add_argument("--seq", type=int, help="decision sequence, with first matched pose if recorded")
    when.add_argument("--frame", type=int, help="exact Unity frame")
    when.add_argument("--seconds", "--at", type=float, help="as of elapsed seconds since trace start")
    when.add_argument("--film-seconds", type=float, help="time in the decoded 30 Hz film")
    args = parser.parse_args()
    try:
        runtime, trace = inputs(args.directory, args.trace)
        film = None
        if args.film_seconds is not None:
            film = locate_frame(args.directory, args.film_seconds)
            args.frame = film["unity"]
        with trace.open("rb") as stream:
            report = analyze(runtime, stream, seq=args.seq, frame=args.frame, seconds=args.seconds)
        if film is not None:
            report["film"] = film
        print(json.dumps(report, ensure_ascii=True, allow_nan=False, indent=2))
    except (OSError, ValueError, TypeError, KeyError, OverflowError, RecursionError, csv.Error) as error:
        print("next_trace:", str(error) if type(error) is ValueError else "Invalid or unavailable capture",
              file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())

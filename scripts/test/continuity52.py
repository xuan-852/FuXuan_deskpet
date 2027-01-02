"""Summarize one isolated Next/NextFlow run. Pose clock windows, not decoded video frames."""
import argparse
from collections import defaultdict
import json
import math
from pathlib import Path
import sys

if __package__:
    from . import next_trace as trace
else:
    import next_trace as trace

require = trace.require


def load(folder):
    require(folder.is_absolute() and folder.is_relative_to(trace.SCRATCH)
            and folder != trace.SCRATCH and ".." not in folder.parts, "Expected isolated scratch folder")
    for p in (*reversed(folder.parents), folder):
        trace.regular(p)
    trace.regular(folder / ".test_mode", 65536)
    manifest = trace.decode(trace.regular(folder / "MANIFEST.json", 524288).read_bytes())
    require(all(manifest.get(k) for k in ("task", "owner", "created", "expires")), "Missing manifest fields")
    files = list(folder.glob("machine-*.jsonl"))
    require(len(files) == 1 and trace.TRACE_NAME.fullmatch(files[0].name), "Expected one machine trace")
    receipt = trace.decode(trace.regular(folder / "decode.json", 65536).read_bytes())
    with trace.regular(files[0], trace.LIMIT).open("rb") as stream:
        return analyze(receipt, trace.records(stream))


def fields(row, schema):
    # Project only known measurements. No dependency on the planner's new diagnostic fields.
    trace.validate({k: row[k] for k in schema}, schema)


def percentiles(values):
    """Linearly interpolate sorted observations at (n - 1) * p."""
    if not values:
        return None, None
    values.sort()

    def at(p):
        x = (len(values) - 1) * p
        lo = int(x)
        return round(values[lo] + (values[math.ceil(x)] - values[lo]) * (x - lo), 3)

    return at(.5), at(.95)


def stats(pairs):
    ms = [p[1] for p in pairs]
    px = [p[2] for p in pairs]
    t50, t95 = percentiles(ms)
    x50, x95 = percentiles(px)
    return dict(pairs=len(pairs), p50Ms=t50, p95Ms=t95, over50ms=sum(t > 50 for t in ms),
                peakMs=round(ms[-1], 3) if ms else None,
                peakMsFrame=max(pairs, key=lambda p: p[1])[0] if pairs else None,
                p50Px=x50, p95Px=x95, jumpPairs=sum(x > 30 for x in px),
                peakPx=round(px[-1], 3) if px else None,
                peakFrame=max(pairs, key=lambda p: p[2])[0] if pairs else None)


class Presentation:
    """One timing per completed window update. Only match the same Unity frame."""

    def __init__(self):
        self.measures = defaultdict(list)
        self.held = self.resizes = 0
        self.size = None
        self.angle_pairs = self.still = self.pending = self.pending_still = 0

    def observe(self, row, prev, shape, paused):
        if "surface" not in row:
            return
        cost = row["surface"]
        trace.validate(cost, trace.TIMED_POSE["surface"])
        fields(row, trace.shape(i="fieldFrame", f="spin angle"))
        if cost["frame"] == row["frame"] and cost["width"] > 0 and cost["height"] > 0:
            size = cost["width"], cost["height"]
            self.resizes += self.size is not None and size != self.size
            self.size = size
            self.measures[shape].append(cost)
        else:
            self.held += 1
        # The trace hook sees the last completed swivel sample, before Measure41.
        # Do not count a pause, a new ticket or a frame gap as a stalled swivel.
        if (prev is not None and row["fieldFrame"] == prev["frame"]
                and prev.get("fieldFrame", -1) + 1 == row["fieldFrame"]
                and row["frame"] == prev["frame"] + 1 and row["ticket"] == prev["ticket"]
                and abs(row["spin"]) > .01 and abs(prev["spin"]) > .01
                and shape.startswith("lit:") and not paused and not row["suspended"]):
            self.angle_pairs += 1
            same = row["angle"] == prev["angle"]
            self.still += same
            if prev["request"] != prev["published"]:
                self.pending += 1
                self.pending_still += same

    def result(self):
        groups = {}
        for shape, costs in self.measures.items():
            parts = {}
            for key in ("readMs", "convertMs", "clipMs", "windowMs", "presentMs", "spans"):
                mid, tail = percentiles([x[key] for x in costs])
                parts[key] = dict(p50=mid, p95=tail)
            groups[shape] = dict(frames=len(costs), **parts)
        return dict(byShape=groups, unmatched=self.held, resizes=self.resizes,
                    spinningPairs=self.angle_pairs, unchangedAngles=self.still,
                    pendingPairs=self.pending, pendingUnchanged=self.pending_still)


class Window:
    def __init__(self):
        self.frames = self.mismatch = self.paused = self.suspended = 0
        self.pairs = []
        self.activity = defaultdict(list)
        self.art = defaultdict(list)

    def pose(self, row, paused):
        self.frames += 1
        self.mismatch += row["request"] != row["published"]
        self.paused += paused
        self.suspended += row["suspended"]

    def pair(self, pair, activity, shape):
        self.pairs.append(pair)
        self.activity[activity].append(pair)
        self.art[shape].append(pair)

    def result(self):
        return dict(**stats(self.pairs), poses=self.frames, generationMismatchFrames=self.mismatch,
                    studioPausedFrames=self.paused, suspendedFrames=self.suspended,
                    byActivity={k: stats(v) for k, v in self.activity.items()},
                    byShape={k: stats(v) for k, v in self.art.items()})


def analyze(receipt, rows):
    fields(receipt, trace.shape(f="start stop", i="frames fps", b="complete fully_decoded"))
    start, stop = receipt["start"], receipt["stop"]
    require(receipt["complete"] and receipt["fully_decoded"] and receipt["fps"] == 30 and
            0 < receipt["frames"] == round(30 * (stop - start)), "Incomplete or inconsistent film")
    rows = iter(rows)
    header = next(rows, {})
    fields(header, trace.START)
    require(header["kind"] == "start" and header["version"] == 1 and
            header["profile"] in ("next", "nextflow"), "Unsupported capture")
    windows = {name: Window() for name in ("all", "before", "film", "after")}
    display = Presentation()
    last_goal = release = None
    withdrawals = []
    seq = missing = gaps = 0
    edges = []
    prev = prev_zone = None
    shape, paused = "unknown", False
    last_time, last_frame = header["time"], -1
    for row in rows:
        kind = row["kind"]
        require(kind in ("decision", "release", "pose"), "Unexpected or truncated capture")
        fields(row, trace.shape(i="frame seq", f="time"))
        require(row["frame"] >= last_frame and row["time"] >= last_time, "Reversed trace clock")
        last_time, last_frame = row["time"], row["frame"]
        seq += kind == "decision"
        require(row["seq"] == seq, "Trace sequence mismatch")
        if kind == "decision":
            art = row["studio"]
            # Identify a goal withdrawal without hardcoding an activity, a
            # particular exhibit, the request generation or a video timestamp.
            release = None
            if "goal" in row:
                fields(row["goal"], trace.shape(f="Reach"))
                fields(row["choice"], trace.shape(i="Ticket"))
                ticket = row["choice"]["Ticket"]
                reach = row["goal"]["Reach"]
                if ticket > 0 and reach == 0 and last_goal and last_goal[0] == ticket and last_goal[1] > 0:
                    release = ticket, last_frame
                last_goal = ticket, reach
            else:
                last_goal = None
            fields(art, trace.shape(optional="Shape", i="Points", f="Opacity", b="Paused"))
            paused = art["Paused"]
            shape = ("lit:" + (art["Shape"] or "unknown")
                     if art["Points"] > 0 and art["Opacity"] > .001 else "none")
            continue
        if kind == "release":
            last_goal = release = None
            shape, paused = "unknown", False
            continue
        fields(row, trace.shape(i="request published ticket", b="suspended", optional="owner", f="lx ly rx ry"))
        zone = "before" if last_time < start else "film" if last_time < stop else "after"
        if zone == "film":
            display.observe(row, prev if prev_zone == zone else None, shape, paused)
        for bucket in (windows["all"], windows[zone]):
            bucket.pose(row, paused)
        if prev is not None:
            gap = last_frame - prev["frame"] - 1
            require(gap >= 0, "Duplicate pose")
            if gap:
                gaps += 1
                missing += gap
            else:
                px = max(math.hypot(row[s+"x"] - prev[s+"x"], row[s+"y"] - prev[s+"y"]) for s in "lr")
                pair = last_frame, round(1000 * (last_time - prev["time"]), 6), px
                if row["ticket"] != prev["ticket"]:
                    activity = "ticketChanged"
                elif not row["owner"] or not row["ticket"]:
                    activity = "unowned"
                elif row["owner"] == prev["owner"]:
                    activity = "sameActivity"
                else:
                    activity = "ownerChanged"
                if (zone == prev_zone == "film" and activity == "sameActivity"
                        and release == (row["ticket"], last_frame)):
                    withdrawals.append(dict(frame=last_frame, shape=shape,
                                            seconds=round(last_time-start, 3), wristPx=round(px, 3)))
                windows["all"].pair(pair, activity, shape)
                if prev_zone == zone:
                    windows[zone].pair(pair, activity, shape)
                else:
                    edges.append(pair)
        prev, prev_zone = row, zone
    require(windows["film"].frames and windows["all"].pairs, "No usable overlap")
    return dict(profile=header["profile"], build=header["build"], kernel=header["kernel"], seed=header["seed"],
                start=start, stop=stop, gaps=gaps, missingFrames=missing, crossing=stats(edges),
                presentation=display.result(), sameTicketReachWithdrawals=withdrawals,
                scope="Both pose timestamps in [start,stop). Adjacent Unity frames only. Max wrist per pair. "
                      "Shape from ending pose's latest decision (Points>0, Opacity>.001), not pixel evidence.",
                **{name: w.result() for name, w in windows.items()})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    try:
        print(json.dumps(load(parser.parse_args().directory), allow_nan=False, indent=2))
    except (OSError, ValueError, TypeError, KeyError, OverflowError, RecursionError):
        print("continuity52: invalid or incomplete isolated capture", file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())

"""Verify blink events from the frozen per-eye observations. No image interpolation."""
import argparse
import json
from pathlib import Path

SIDES = ("left", "right")
MIN_CLOSED = .055
MAX_CLOSED = .400
MAX_GAP = .060


def observed(sample, side):
    if sample.get("q", 0) < .49:  # anchor threshold of the frozen extractor
        return "unknown"
    return sample.get(side, "unknown")


def verify(samples, edges):
    """Keep evidence and decisions separate. Times delimit frames, including the exclusive end."""
    if len(edges) != len(samples)+1 or any(b <= a for a, b in zip(edges, edges[1:])):
        raise ValueError("Expected one increasing boundary per frame plus the end")
    rows = [tuple(observed(item, side) for side in SIDES) for item in samples]

    def flank(index, step, side):
        if not 0 <= index < len(rows):
            return None
        row = rows[index]
        if row[side] == "open":
            return index
        # One short transition is tolerable only if the other eye is visibly open.
        # A lost anchor, a cut or a fully hidden face must not bridge the gap.
        other = index+step
        if (row[side] == "unknown" and row[1-side] == "open"
                and edges[index+1]-edges[index] <= MAX_GAP
                and 0 <= other < len(rows) and rows[other] == ("open", "open")):
            return other
        return None

    events = []
    start = 0
    while start < len(rows):
        if "shut" not in rows[start]:
            start += 1
            continue
        stop = start+1
        while stop < len(rows) and "shut" in rows[stop]:
            stop += 1
        if MIN_CLOSED <= edges[stop]-edges[start] <= MAX_CLOSED:
            core = rows[start:stop]
            cycles = {}
            for side, name in enumerate(SIDES):
                if not all(row[side] == "shut" for row in core):
                    continue
                pre, post = flank(start-1, -1, side), flank(stop, 1, side)
                if pre is None or post is None or (pre < start-1 and post > stop):
                    continue
                cycles[name] = [pre, post]
            if cycles:
                pre = min(pair[0] for pair in cycles.values())
                post = max(pair[1] for pair in cycles.values())
                double = sum(row == ("shut", "shut") for row in core)
                kind = "single"
                if double:
                    kind = "partial"
                if len(cycles) == 2 and not (pre < start-1 and post > stop):
                    kind = "bilateral"
                events.append(dict(kind=kind, start=start, stop=stop, pre=pre, post=post,
                                   cycles=cycles, pairedFrames=double))
        start = stop
    return events


def analyze(shots, results):
    if len(shots) != len(results):
        raise ValueError("Mismatched shot and observation counts")
    return [verify(r["tracks"]["eyes"], s["pts"] + [s["end"]]) for s, r in zip(shots, results)]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("observations", type=Path, help="sofa_cpu.json from track_sofa.py")
    args = parser.parse_args()
    shots = json.loads((Path(__file__).parent / "data/observation.json").read_text("utf-8"))["shots"]
    results = json.loads(args.observations.read_text("utf-8"))["results"]
    print(json.dumps(analyze(shots, results), separators=(",", ":")))

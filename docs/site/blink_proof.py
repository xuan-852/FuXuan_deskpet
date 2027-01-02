"""Replay the original CPU tracks. Export evidence strips and fixed-mask controls locally."""
import argparse
import json
import time
from pathlib import Path

import cv2 as cv
import numpy as np

if __package__:
    from . import blink_check as check, track_sofa as cpu
else:
    import blink_check as check
    import track_sofa as cpu


def strip(frames, pair, events):
    # Every panel refers to the same manually initialized crop. No event timestamps are inputs.
    mid = np.rint(np.mean(pair, axis=0)).astype(int)
    indices = sorted({i for e in events for i in
                      (e["pre"], e["start"], e["stop"]-1, e["stop"], e["post"])})
    if not indices:
        return [], None
    return indices, np.hstack([cpu.crop(frames[i], mid, 65, 39) for i in indices])


def masks(frames, times, pair, pin):
    """Cover the same region from frame two onwards, keeping initialization intact."""
    results = []
    for name, point, radius in (("left", pair[0], 21), ("right", pair[1], 21),
                                ("both", np.mean(pair, axis=0), 46), ("anchor", pin, 21)):
        x, y = np.rint(point).astype(int)
        masked = frames.copy()
        masked[1:, y-26:y+26, x-radius:x+radius] = 90
        gray = [cv.cvtColor(frame, cv.COLOR_BGR2GRAY) for frame in masked]
        row = cpu.eyes(masked, gray, pair, pin)
        old = cpu.summarize(dict(eyes=row, silver=[], orange=[]), times, 1)
        new = check.verify(row, times)
        results.append(dict(mask=name, legacy=len(old), kinds=[e["kind"] for e in new]))
    return results


def export(source, folder, snapshot):
    shots, prior = snapshot["shots"], snapshot["cpu"]["results"]
    measured = cpu.process(source, snapshot, range(len(shots)))
    for new, old in zip(measured["results"], prior):
        if new["tracks"] != old["tracks"] or new["events"] != old["events"]:
            raise ValueError("Replay differs from frozen measurements")
    start = time.perf_counter()
    events = check.analyze(shots, measured["results"])
    elapsed = round(1000*(time.perf_counter()-start), 3)
    report = dict(events=events, panels=[], checkMs=elapsed,
                  replayMs=sum(r["computeMs"]+r["decodeMs"] for r in measured["results"]))
    for i, (shot, result) in enumerate(zip(shots, prior)):
        frames = cpu.read_frames(source, shot["pts"])
        pair, pin = result["seeds"][-2:]
        indices, sheet = strip(frames, pair, events[i])
        report["panels"].append(indices)
        if sheet is not None:
            target = folder / f"blink-proof-{i}.png"
            with target.open("xb") as f:
                f.write(cv.imencode(".png", sheet)[1].tobytes())
        if i == len(shots)-1:
            report["controls"] = masks(frames, shot["pts"]+[shot["end"]], pair, pin)
    with (folder / "blink-proof.json").open("x", encoding="utf-8") as f:
        json.dump(report, f, indent=2)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("folder", type=Path)
    args = parser.parse_args()
    if not (args.folder / "MANIFEST.json").is_file():
        parser.error("Expected a managed evidence directory")
    snapshot = json.loads((Path(__file__).parent / "data/observation.json").read_text("utf-8"))
    export(args.source, args.folder, snapshot)

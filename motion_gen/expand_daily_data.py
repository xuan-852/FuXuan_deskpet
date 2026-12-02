"""Extend the daily-motion manifest with non-overlapping, measured 100STYLE clips."""
import argparse
from collections import Counter, defaultdict
import csv
import json
from pathlib import Path

import numpy as np

from prepare_training_data import PIPELINE, TARGET_FPS, check_ankles, frame_velocities
from clean import load_source, process_clip, standing_reference
from rig import load_rig


def source_windows(directory):
    metadata = directory / "raw_100style/meta"
    sources = json.loads((metadata / "raw_files_metadata.json").read_text(encoding="utf-8-sig"))
    with (metadata / "Frame_Cuts.csv").open(encoding="utf-8-sig", newline="") as stream:
        cuts = {row["STYLE_NAME"]: row for row in csv.DictReader(stream)}
    for source in sources:
        if not source.get("ok") or source["license"] != "CC BY 4.0":
            continue
        take = Path(source["file"]).stem
        style, kind = take.rsplit("_", 1)
        if kind not in {"ID", "FW", "TR1"} or style not in cuts:
            continue
        start, end = (cuts[style][f"{kind}_{part}"] for part in ("START", "STOP"))
        if not start.isdigit() or not end.isdigit():
            continue
        step = round(source["source_fps"] * (5 if kind == "ID" else 4))
        end = min(int(end), source["source_frames"] - 1)
        for first in range(int(start), end - step + 1, step):
            yield dict(status="accepted", license="CC BY 4.0", source_take_id=take, style_label=style,
                       sha256=source["sha256"], trim_start=str(first), trim_end=str(first + step - 1),
                       clip_id=f"{take}_{first}", source_url=source["source_url"])


def expand(base, candidates, output):
    config = json.loads(base.read_text(encoding="utf-8-sig"))
    entries = config["clips"]
    spans = defaultdict(list)
    splits = {}
    for entry in entries:
        spans[entry["sha256"]].append((entry["trim_start"], entry["trim_end"]))
        splits[entry["group_id"]] = entry["split"]
    neutral = next(e for e in entries if e["name"] == config["standing_references"]["100style"])
    reference = standing_reference(base.parent / neutral["path"], neutral["trim_start"],
                                   neutral["trim_end"], source_layout="100style")
    rig = load_rig(PIPELINE / "config/fuxuan_rig.json")
    added, skipped = Counter(), Counter()
    rows = json.loads(candidates.read_text(encoding="utf-8-sig"))
    rows.extend(source_windows(base.parent))
    for row in rows:
        if row["status"] != "accepted" or row["license"] != "CC BY 4.0":
            continue
        take = row["source_take_id"]
        style = row["style_label"]
        group = f"100style-{style}"
        split = splits.get(group, "validation" if style in {"ArmsFolded", "Monk"} else "train")
        if split == "test":
            continue
        start, end = (int(row[key].split("f")[0]) for key in ("trim_start", "trim_end"))
        digest = row["sha256"]
        if any(start <= b and a <= end for a, b in spans[digest]):
            skipped["overlap"] += 1
            continue
        path = f"raw_100style/bvh/{take}.bvh"
        if end >= load_source(base.parent / path).frame_count:
            skipped["source bounds"] += 1
            continue
        clip = process_clip(row["clip_id"], base.parent / path, rig, start, end, False,
                            "walk", TARGET_FPS, reference=reference, source_layout="100style")
        velocity = frame_velocities(clip)
        if len(velocity) < 24:
            continue
        try:
            check_ankles(row["clip_id"], clip["local_quaternions"], config["max_ankle_step_deg"])
        except ValueError:
            skipped["ankle discontinuity"] += 1
            continue
        speed = np.linalg.norm(velocity[:, :2], axis=1)
        edge = max(6, len(speed) // 5)
        before, after = np.mean(speed[:edge]), np.mean(speed[-edge:])
        turn = float(np.degrees(clip["root_yaw"][-1]))
        steady = velocity[len(velocity)//4:, :].mean(axis=0)
        intent = steady.tolist()
        if np.percentile(speed, 90) < .07 and abs(turn) < 9:
            action, intent = "idle", [0., 0., 0.]
        elif before < .12 and after > .23:
            action = "start"
        elif before > .23 and after < .12:
            action, intent = "stop", [0., 0., 0.]
        elif abs(turn) >= 28:
            action = "turn_right" if turn > 0 else "turn_left"
        elif np.median(speed) > .17 and np.percentile(speed, 95) < 1.8:
            action = "walk"
        else:
            skipped["ambiguous motion"] += 1
            continue
        entries.append(dict(name=f"expanded_{row['clip_id']}", path=path, sha256=digest,
                            layout="100style", group_id=group, split=split, action=action,
                            subtype="measured_candidate", source_take=take, source_style=style,
                            trim_start=start, trim_end=end, intent=intent,
                            source_url=row["source_url"], license="CC-BY-4.0",
                            attribution="The 100STYLE Dataset - Ian Mason"))
        spans[digest].append((start, end))
        added[f"{split}/{action}"] += len(velocity)
    output.write_text(json.dumps(config, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print("Added 30 Hz frames:", dict(added), "Skipped:", dict(skipped))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base", type=Path)
    parser.add_argument("candidates", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    expand(args.base, args.candidates, args.output)

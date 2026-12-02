"""Build the FuXuan-CFM v2 (18-dim local-trajectory-daily-v2) manifest combining
existing reviewed 100STYLE + ACCAD clips with curated CMU daily/expressive BVH takes."""
from __future__ import annotations

import argparse
from collections import Counter
import json
from pathlib import Path
import sys

import numpy as np

from prepare_training_data import PIPELINE, TARGET_FPS, check_ankles, frame_velocities
from schema import CONDITION_SCHEMA_V2, FUT_LEN, HIST_LEN

sys.path.insert(0, str(PIPELINE / "scripts"))
from clean import default_source_scale, load_source, process_clip, standing_reference  # noqa: E402
from rig import load_rig  # noqa: E402

POISE_100STYLE = {"GracefulArms", "FairySteps", "Proud", "Catwalk", "Shy", "Elated"}
CMU_VAL_SUBJECTS = {"141"}
CMU_TEST_SUBJECTS = {"113", "143"}
CMU_CALIBRATION_TAKE = "111_28"
WINDOW_SECONDS = 5.0


def infer_poise_grace(entry: dict) -> float:
    if "poise_grace" in entry:
        return float(entry["poise_grace"])
    style = str(entry.get("source_style", ""))
    group = str(entry.get("group_id", ""))
    if style in POISE_100STYLE or any(s in group for s in POISE_100STYLE):
        return 1.0
    if entry.get("layout") == "accad" and "female" in group.lower():
        return 1.0
    return 0.0


def build_manifest(base_manifest: Path, cmu_meta_path: Path, output_manifest: Path) -> dict:
    config = json.loads(base_manifest.read_text(encoding="utf-8-sig"))
    config["condition_schema"] = CONDITION_SCHEMA_V2
    data_dir = base_manifest.parent
    rig = load_rig(PIPELINE / "config/fuxuan_rig.json")
    ankle_limit = float(config.get("max_ankle_step_deg", 45.0))

    entries = []
    for entry in config["clips"]:
        updated = dict(entry)
        updated["poise_grace"] = infer_poise_grace(updated)
        entries.append(updated)

    cmu_records = json.loads(cmu_meta_path.read_text(encoding="utf-8-sig"))
    cmu_records = [r for r in cmu_records if r.get("ok")]

    # Add standing reference for CMU (111_28 standing still, in train split)
    cal_rec = next((r for r in cmu_records if r["take"] == CMU_CALIBRATION_TAKE), None)
    if cal_rec is None:
        raise ValueError(f"Missing CMU calibration take {CMU_CALIBRATION_TAKE}")

    cal_rel = f"raw_cmu/bvh/{cal_rec['take']}.bvh"
    cal_bvh = load_source(data_dir / cal_rel)
    cal_fps = round(1.0 / cal_bvh.frame_time) if cal_bvh.frame_time > 0 else 120
    # Skip frame 0-30 (cgspeed T-pose & initial settle); take a clean 3-second standing span
    cal_start = min(30, max(1, cal_bvh.frame_count // 10))
    cal_end = min(cal_bvh.frame_count - 2, cal_start + cal_fps * 3)
    cal_ref = standing_reference(
        data_dir / cal_rel, cal_start, cal_end,
        source_layout="cmu", source_scale=default_source_scale("cmu"),
    )
    cal_name = f"cmu_ref_{cal_rec['take']}"
    config["standing_references"]["cmu"] = cal_name
    entries.append(dict(
        name=cal_name,
        path=cal_rel,
        sha256=cal_rec["sha256"],
        layout="cmu",
        group_id=f"cmu-{cal_rec['subject']}",
        split="train",
        action="idle",
        subtype="standing_reference",
        source_take=cal_rec["take"],
        source_style="Standing",
        trim_start=cal_start,
        trim_end=cal_end,
        intent=[0.0, 0.0, 0.0],
        poise_grace=0.0,
        source_url=cal_rec["source_url"],
        license="CMU-Permissive",
        attribution="Carnegie Mellon University Graphics Lab Motion Capture Database (cgspeed BVH)",
    ))

    added, skipped = Counter(), Counter()
    for rec in cmu_records:
        take = rec["take"]
        if take == CMU_CALIBRATION_TAKE:
            continue
        sub = rec["subject"]
        rel_path = f"raw_cmu/bvh/{take}.bvh"
        bvh_path = data_dir / rel_path
        try:
            bvh = load_source(bvh_path)
        except Exception:
            skipped["parse_error"] += 1
            continue
        fps = round(1.0 / bvh.frame_time) if bvh.frame_time > 0 else 120
        step = max(int(round(fps * WINDOW_SECONDS)), int(round(fps * (HIST_LEN + FUT_LEN + 6) / TARGET_FPS)))
        # Skip frame 0-15 (cgspeed T-pose & initial snap) and last 10 frames
        first_valid = min(15, max(1, bvh.frame_count // 20))
        last_valid = bvh.frame_count - 10
        if last_valid - first_valid < int(round(fps * 1.2)):
            skipped["too_short"] += 1
            continue

        if sub in CMU_TEST_SUBJECTS:
            split = "test"
        elif sub in CMU_VAL_SUBJECTS:
            split = "validation"
        else:
            split = "train"
        group_id = f"cmu-{sub}"
        base_cat = rec["category"]
        poise = float(rec.get("poise_grace", 0.0))

        # Slice non-overlapping windows (at least 1 window if shorter than WINDOW_SECONDS)
        if last_valid - first_valid < step:
            windows = [(first_valid, last_valid)]
        else:
            windows = [
                (s, s + step - 1)
                for s in range(first_valid, last_valid - step + 1, step)
            ]

        for win_idx, (w_start, w_end) in enumerate(windows):
            clip_name = f"cmu_{take}_w{win_idx}"
            try:
                clip = process_clip(
                    clip_name, bvh_path, rig, w_start, w_end, False,
                    base_cat, target_fps=TARGET_FPS, reference=cal_ref,
                    source_layout="cmu", source_scale=default_source_scale("cmu"),
                    parsed_source=bvh,
                )
            except Exception:
                skipped["process_error"] += 1
                continue
            if clip["frameCount"] < HIST_LEN + FUT_LEN:
                skipped["short_resampled"] += 1
                continue
            try:
                check_ankles(clip_name, clip["local_quaternions"], ankle_limit)
            except ValueError:
                skipped["ankle_discontinuity"] += 1
                continue

            vel = frame_velocities(clip)
            speed = np.linalg.norm(vel[:, :2], axis=1)
            root_xz = clip["root_translation"][:, [0, 2]]
            excursion = float(np.linalg.norm(root_xz - root_xz[0], axis=1).max())
            yaw_deg = float(np.degrees(clip["root_yaw"][-1]))
            p90_spd = float(np.percentile(speed, 90))
            med_spd = float(np.median(speed))
            p95_spd = float(np.percentile(speed, 95))
            steady = vel[len(vel) // 4:].mean(axis=0).tolist()

            if base_cat == "walk":
                if med_spd > 0.15 and p95_spd < 1.8:
                    action, intent = "walk", steady
                else:
                    skipped["ambiguous_walk"] += 1
                    continue
            elif base_cat == "idle":
                # Strict kinematic gate: never label pacing/turning clips as stationary idle
                if p90_spd < 0.09 and excursion < 0.12 and abs(yaw_deg) < 12.0:
                    action, intent = "idle", [0.0, 0.0, 0.0]
                elif abs(yaw_deg) >= 28.0:
                    action = "turn_right" if yaw_deg > 0 else "turn_left"
                    intent = steady
                elif med_spd > 0.17 and p95_spd < 1.8:
                    action, intent = "walk", steady
                else:
                    skipped["moving_cmu_idle"] += 1
                    continue
            elif base_cat in ("sit", "gesture"):
                action = base_cat
                if p90_spd < 0.12 and excursion < 0.18 and abs(yaw_deg) < 18.0:
                    intent = [0.0, 0.0, 0.0]
                else:
                    intent = steady
            else:
                skipped["unknown_category"] += 1
                continue

            entries.append(dict(
                name=clip_name,
                path=rel_path,
                sha256=rec["sha256"],
                layout="cmu",
                group_id=group_id,
                split=split,
                action=action,
                subtype=rec["description"],
                source_take=take,
                source_style=rec["description"],
                trim_start=w_start,
                trim_end=w_end,
                intent=intent,
                poise_grace=poise,
                source_url=rec["source_url"],
                license="CMU-Permissive",
                attribution="Carnegie Mellon University Graphics Lab Motion Capture Database (cgspeed BVH)",
            ))
            added[f"{split}/{action}"] += clip["frameCount"]

    config["clips"] = entries
    config.setdefault("sources", {})["cmu"] = {
        "license": "CMU-Permissive",
        "attribution": "Carnegie Mellon University Graphics Lab Motion Capture Database (direct cgspeed BVH, non-AMASS)",
        "url": "http://mocap.cs.cmu.edu/",
    }
    output_manifest.write_text(json.dumps(config, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    summary = {"total_clips": len(entries), "cmu_added_frames": dict(added), "cmu_skipped": dict(skipped)}
    print("Built v2 manifest:", json.dumps(summary, ensure_ascii=False))
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", type=Path, default=Path("motion_gen/data/n1_daily_v6.json"))
    parser.add_argument("--cmu-meta", type=Path, default=Path("motion_gen/data/raw_cmu/meta/raw_files_metadata.json"))
    parser.add_argument("--output", type=Path, default=Path("motion_gen/data/n2_daily_v2.json"))
    args = parser.parse_args()
    build_manifest(args.base, args.cmu_meta, args.output)

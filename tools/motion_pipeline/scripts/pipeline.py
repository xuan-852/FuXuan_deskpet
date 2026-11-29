"""M4.1 one-click offline motion pipeline.

    cd tools/motion_pipeline
    python scripts/fetch_samples.py --download          # optional: stage BVH subset
    python scripts/pipeline.py                       # rig -> cleaned npz + .anim json

Outputs:
    processed_npz/<clip>.npz      training features (local rotations, N x 6D, contacts)
    processed_npz/manifest.json   clip metadata and root trajectory summary
    exported_anim/<clip>.json     per-bone local rotation keys for the Unity importer
"""

from __future__ import annotations

import argparse
import hashlib
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

import numpy as np

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parents[2]
PIPELINE_ROOT = REPO_ROOT / "tools/motion_pipeline"

from bvh import parse_bvh  # noqa: E402
from fetch_samples import checked_source, sha256, source_path
from clean import find_loop_window, process_clip, sample_source, standing_reference  # noqa: E402
from rig import load_rig  # noqa: E402


def _sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _auto_window(source: Path, sample: dict) -> tuple[int, int, float]:
    bvh = parse_bvh(source)
    indices = {joint.name: joint.index for joint in bvh.joints}
    poses = [sample_source(bvh, frame) for frame in range(bvh.frame_count)]
    start, end, cost = find_loop_window(
        poses,
        indices,
        min_len=int(sample.get("minLoopFrames", 32)),
        max_len=int(sample.get("maxLoopFrames", 70)),
        min_speed=float(sample.get("minLoopSpeed", 0.5)),
        fps=bvh.fps,
    )
    return start, end, cost


def _save_npz(path: Path, clip: dict) -> None:
    np.savez_compressed(
        path,
        fps=np.float32(clip["fps"]),
        duration=np.float32(clip["duration"]),
        loop=np.bool_(clip["loop"]),
        human_names=np.asarray(clip["human_names"]),
        local_quaternions=clip["local_quaternions"],
        local_rotations_6d=clip["local_rotations_6d"],
        hips_position=clip["hips_position"],
        leg_scale=np.float32(clip["leg_scale"]),
        source_hip_height=clip["source_hip_height"],
        root_translation=clip["root_translation"],
        root_source_translation=clip["root_source_translation"],
        root_velocity=clip["root_velocity"],
        root_yaw=clip["root_yaw"],
        root_yaw_rate=clip["root_yaw_rate"],
        left_foot_contact=clip["left_foot_contact"],
        right_foot_contact=clip["right_foot_contact"],
        left_foot_height=clip["left_foot_height"],
        right_foot_height=clip["right_foot_height"],
        times=clip["times"],
        source_frames=clip["source_frames"],
        source_foot_height=clip["source_foot_height"],
    )


def _save_anim_json(path: Path, clip: dict) -> None:
    bones = []
    for index, human in enumerate(clip["human_names"]):
        rotations = clip["local_quaternions"][:, index, :].reshape(-1)
        bone = {
            "name": human,
            "path": clip["target_paths"][human],
            "rotation": [round(float(value), 7) for value in rotations],
        }
        if human == "Hips":
            bone["position"] = [round(float(value), 7) for value in clip["hips_position"].reshape(-1)]
        bones.append(bone)
    payload = {
        "name": clip["name"],
        "category": clip["category"],
        "fps": clip["fps"],
        "loop": clip["loop"],
        "duration": clip["duration"],
        "frameCount": clip["frameCount"],
        "rootYaw": [round(float(value), 6) for value in clip["root_yaw"]],
        "rootTranslation": [round(float(value), 6) for value in clip["root_translation"].reshape(-1)],
        "bones": bones,
    }
    path.write_text(json.dumps(payload, ensure_ascii=False, indent=1), encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--samples", default=str(PIPELINE_ROOT / "config/samples.json"))
    parser.add_argument("--rig", default=str(PIPELINE_ROOT / "config/fuxuan_rig.json"))
    parser.add_argument("--out", default=str(PIPELINE_ROOT / "processed_npz"))
    parser.add_argument("--clips-out", default=str(PIPELINE_ROOT / "exported_anim"))
    parser.add_argument("--only", default=None, help="process one clip name")
    parser.add_argument("--dataset-root", type=Path)
    parser.add_argument("--download", action="store_true")
    args = parser.parse_args()

    config = json.loads(Path(args.samples).read_text(encoding="utf-8"))
    rig = load_rig(args.rig)
    out_dir = Path(args.out)
    clips_dir = Path(args.clips_out)
    out_dir.mkdir(parents=True, exist_ok=True)
    clips_dir.mkdir(parents=True, exist_ok=True)

    neutral = next((sample for sample in config["clips"] if sample["category"] == "idle"), None)
    if neutral is None:
        parser.error("The sample set needs a fixed neutral standing reference")
    neutral_source = checked_source(config, neutral, args.dataset_root, args.download)
    reference = standing_reference(neutral_source, int(neutral["start"]), int(neutral["end"]))

    manifest = {
        "schemaVersion": 2,
        "coordinateSystem": "Unity left-handed Y-up +Z forward; metres, radians, xyzw",
        "rootTrajectory": "support-adjusted; root_source_translation holds the original path",
        "dataset": config["repository"],
        "sourceRevision": config["revision"],
        "license": config["license"],
        "generatedAt": datetime.now(timezone.utc).isoformat(),
        "rig": Path(args.rig).name,
        "rigSha256": _sha256(Path(args.rig)),
        "clips": [],
    }

    for sample in config["clips"]:
        if args.only and sample["name"] != args.only:
            continue
        source = checked_source(config, sample, args.dataset_root, args.download)
        start, end = sample["start"], sample["end"]
        loop_cost = None
        if start == "auto" or end == "auto":
            auto_start, auto_end, loop_cost = _auto_window(source, sample)
            start, end = auto_start, auto_end
        clip = process_clip(
            name=sample["name"],
            bvh_path=source,
            rig=rig,
            start=int(start),
            end=int(end),
            loop=bool(sample.get("loop", False)),
            category=sample.get("category", "unknown"),
            reference=reference,
            playback_speed=float(sample.get("playbackSpeed", 1.0)),
            loop_blend_seconds=float(sample.get("loopBlend", 0.25)),
        )
        npz_path = out_dir / f"{clip['name']}.npz"
        anim_path = clips_dir / f"{clip['name']}.json"
        _save_npz(npz_path, clip)
        _save_anim_json(anim_path, clip)

        left_ratio = float(np.mean(clip["left_foot_contact"]))
        right_ratio = float(np.mean(clip["right_foot_contact"]))
        yaw_deg = np.degrees(clip["root_yaw"])
        entry = {
            "name": clip["name"],
            "category": clip["category"],
            "source": config["repository"] + "/blob/" + config["revision"] + "/" + source_path(sample),
            "selection": sample.get("selection", sample["category"]),
            "sourceFps": clip["sourceFps"],
            "targetToSourceLegScale": round(clip["leg_scale"], 6),
            "playbackSpeed": sample.get("playbackSpeed", 1.0),
            "sourceSha256": sha256(source),
            "trim": clip["trim"],
            "frameCount": clip["frameCount"],
            "duration": round(clip["duration"], 4),
            "fps": clip["fps"],
            "loop": clip["loop"],
            "loopSearchCost": None if loop_cost is None else round(float(loop_cost), 4),
            "leftContactRatio": round(left_ratio, 4),
            "rightContactRatio": round(right_ratio, 4),
            "yawStartDeg": round(float(yaw_deg[0]), 2),
            "yawEndDeg": round(float(yaw_deg[-1]), 2),
            "yawRangeDeg": round(float(yaw_deg.max() - yaw_deg.min()), 2),
            "npz": npz_path.name,
            "animBridge": anim_path.name,
            "rootDistanceMeters": round(float(np.linalg.norm(clip["root_translation"][-1])), 4),
        }
        manifest["clips"].append(entry)
        print(json.dumps(entry, ensure_ascii=False))

    if not manifest["clips"]:
        parser.error("No matching clips")
    (out_dir / "manifest.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"[m4.1] wrote {len(manifest['clips'])} clips -> {out_dir}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

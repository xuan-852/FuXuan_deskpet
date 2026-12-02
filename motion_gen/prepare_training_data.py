"""Build a provenance-tracked N1 dataset from reviewed local BVH takes."""

from __future__ import annotations

import argparse
from collections import defaultdict
import hashlib
import json
from pathlib import Path
import sys

import numpy as np

from schema import (
    CONDITION_SCHEMA, CONDITION_SCHEMA_V2, CORE_BONES, FUT_LEN, HIST_LEN,
    TARGET_FPS, compute_daily_condition_features, quat_to_rot6d,
)

PIPELINE = Path(__file__).resolve().parents[1] / "tools/motion_pipeline"
sys.path.insert(0, str(PIPELINE / "scripts"))

from clean import default_source_scale, load_source, process_clip, standing_reference  # noqa: E402
from rig import load_rig  # noqa: E402

HORIZON_STEPS = tuple(round(seconds * TARGET_FPS) for seconds in (0.2, 0.4, 0.6))
ACTIONS = {"idle", "walk", "turn_left", "turn_right", "start", "stop", "sit", "gesture"}
SPLITS = {"train", "validation", "test"}


def planned_velocities(observed: np.ndarray, target: np.ndarray,
                       linear_acceleration: float, yaw_acceleration: float, frames: int) -> np.ndarray:
    """Advance the root velocity towards a control target at the dataset frame rate."""
    velocity = np.asarray(observed, dtype=np.float64).copy()
    target = np.asarray(target, dtype=np.float64)
    velocities = []
    for _ in range(frames):
        delta = target - velocity
        speed_change = np.linalg.norm(delta[:, :2], axis=1, keepdims=True)
        velocity[:, :2] += delta[:, :2] * np.minimum(
            1.0, linear_acceleration / TARGET_FPS / np.maximum(speed_change, 1e-9))
        velocity[:, 2] += np.clip(delta[:, 2], -yaw_acceleration / TARGET_FPS,
                                   yaw_acceleration / TARGET_FPS)
        velocities.append(velocity.copy())
    return np.stack(velocities, axis=1)


def plan_trajectory(observed: np.ndarray, target: np.ndarray,
                    linear_acceleration: float, yaw_acceleration: float) -> np.ndarray:
    """Predict from the current root velocity and a declared control target."""
    velocities = planned_velocities(observed, target, linear_acceleration, yaw_acceleration, HORIZON_STEPS[-1])
    position = np.zeros((len(velocities), 2))
    facing = np.zeros(len(velocities))
    samples = []
    for frame, velocity in enumerate(velocities.transpose(1, 0, 2), 1):
        middle = facing + velocity[:, 2] / (2 * TARGET_FPS)
        c, s = np.cos(middle), np.sin(middle)
        vx, vz = velocity[:, 0], velocity[:, 1]
        position += np.column_stack((vx * c + vz * s, -vx * s + vz * c)) / TARGET_FPS
        facing += velocity[:, 2] / TARGET_FPS
        if frame in HORIZON_STEPS:
            samples.append(np.column_stack((position, np.sin(facing), np.cos(facing))))
    return np.concatenate(samples, axis=1).astype(np.float32)


def frame_velocities(clip: dict) -> np.ndarray:
    """Use only root samples already available at each frame."""
    path = clip["root_translation"][:, [0, 2]]
    yaw = np.unwrap(clip["root_yaw"])
    x, z = np.diff(path, axis=0).T * TARGET_FPS
    c, s = np.cos(yaw[1:]), np.sin(yaw[1:])
    velocity = np.zeros((len(path), 3), dtype=np.float32)
    velocity[1:] = np.column_stack((x * c - z * s, x * s + z * c, np.diff(yaw) * TARGET_FPS))
    return velocity


def validate_manifest(entries: list[dict]) -> None:
    group_splits, source_splits, names = {}, {}, set()
    spans = defaultdict(list)
    for entry in entries:
        for key in ("name", "path", "source_url", "license", "attribution", "sha256", "group_id", "layout"):
            if not isinstance(entry.get(key), str) or not entry[key].strip():
                raise ValueError(f"Missing source metadata: {key}")
        name, split = entry["name"], entry["split"]
        if name in names or entry["action"] not in ACTIONS or split not in SPLITS:
            raise ValueError(f"Invalid name, action or split: {name}")
        names.add(name)
        source = entry["sha256"].lower()
        for table, identity in ((group_splits, entry["group_id"]), (source_splits, source)):
            if table.setdefault(identity, split) != split:
                raise ValueError(f"Source take or group crosses splits: {name}")
        first, last = entry.get("trim_start"), entry.get("trim_end")
        if type(first) is not int or type(last) is not int or not 0 <= first < last:
            raise ValueError(f"Invalid inclusive source frame span: {name}")
        spans[source].append((first, last, name))
        intent = np.asarray(entry["intent"], dtype=np.float64)
        if intent.shape != (3,) or not np.isfinite(intent).all():
            raise ValueError(f"Expected finite [vx, vz, yaw_rate] intent: {name}")
        if entry["action"] in {"idle", "stop"} and np.any(intent):
            raise ValueError(f"{entry['action']} must request zero velocity: {name}")
        if entry.get("calibration_only") and entry["action"] != "idle":
            raise ValueError(f"Calibration must be a standing idle: {name}")
    for intervals in spans.values():
        ordered = sorted(intervals)
        for (_, previous_end, previous), (first, _, name) in zip(ordered, ordered[1:]):
            if first <= previous_end:
                raise ValueError(f"Overlapping source frames: {previous}, {name}")
    if not any(e["action"] == "idle" and e["split"] == "train"
               and not e.get("calibration_only") for e in entries):
        raise ValueError("Need at least one reviewed, continuous idle take in the training split")


def checked_paths(entries: list[dict], directory: Path) -> dict[str, Path]:
    paths, fingerprints = {}, {}
    for entry in entries:
        path = (directory / entry["path"]).resolve()
        if path not in fingerprints:
            fingerprints[path] = hashlib.sha256(path.read_bytes()).hexdigest()
        if fingerprints[path] != entry["sha256"].lower():
            raise ValueError(f"Source hash mismatch: {path}")
        paths[entry["name"]] = path
    return paths


def check_ankles(name: str, rotations: np.ndarray, limit_deg: float) -> float:
    ankles = rotations[:, [CORE_BONES.index("LeftFoot"), CORE_BONES.index("RightFoot")]].astype(np.float64)
    norms = np.linalg.norm(ankles, axis=-1, keepdims=True)
    if not np.isfinite(norms).all() or np.any(norms < 1e-9):
        raise ValueError(f"{name}: invalid ankle quaternion")
    ankles /= norms
    dots = np.abs(np.sum(ankles[1:] * ankles[:-1], axis=-1))
    angle = np.degrees(2 * np.arccos(np.clip(dots, 0, 1)))
    frame, side = np.unravel_index(angle.argmax(), angle.shape)
    largest = float(angle[frame, side])
    if largest > limit_deg:
        raise ValueError(f"{name}: {('left', 'right')[side]} ankle jumps {largest:.1f}° "
                         f"at frame {frame + 1}, limit {limit_deg:g}°")
    return largest


def resolve_standing_references(entries: list[dict], references: dict[str, str]) -> dict[str, dict]:
    by_name = {e["name"]: e for e in entries}
    resolved = {}
    for entry in entries:
        if entry.get("calibration_only"):
            continue
        key = entry.get("standing_reference", entry["layout"])
        reference = by_name.get(references.get(key))
        if reference is None or reference["layout"] != entry["layout"] or reference["action"] != "idle":
            raise ValueError(f"Missing compatible standing reference for {entry['name']}: {key}")
        if reference.get("calibration_only"):
            if ((reference["group_id"], reference["split"]) != (entry["group_id"], entry["split"])
                    or reference["sha256"].lower() == entry["sha256"].lower()):
                raise ValueError(f"Calibration-only reference requires the same group and split, "
                                 f"and a separate take: {entry['name']}")
        elif reference["split"] != "train":
            raise ValueError(f"Standing reference must be a training idle or calibration-only: {key}")
        resolved[entry["name"]] = reference
    return resolved


def prepare(manifest_path: Path, rig_path: Path, output: Path) -> dict:
    if output.suffix.lower() != ".npz":
        raise ValueError("Output path must end in .npz")
    manifest_bytes = manifest_path.read_bytes()
    config = json.loads(manifest_bytes.decode("utf-8-sig"))
    declared = config["clips"]
    validate_manifest(declared)
    paths = checked_paths(declared, manifest_path.parent)
    references = resolve_standing_references(declared, config["standing_references"])
    entries = [entry for entry in declared if not entry.get("calibration_only")]
    rig = load_rig(rig_path)
    calibration = {}
    for reference in references.values():
        name = reference["name"]
        if name in calibration:
            continue
        calibration[name] = standing_reference(
            paths[name], reference["trim_start"], reference["trim_end"],
            source_layout=reference["layout"],
            source_scale=default_source_scale(reference["layout"]),
        )

    condition_schema = str(config.get("condition_schema", CONDITION_SCHEMA))
    if condition_schema not in (CONDITION_SCHEMA, CONDITION_SCHEMA_V2):
        raise ValueError(f"Unsupported condition_schema: {condition_schema}")
    standing_hips_y = 0.28  # Fu Xuan scaled standing Hips Y; refined from train idle median below if v2

    poses, conditions, bounds, provenance = [], [], [], []
    offset = 0
    planner = config["planner"]
    linear = float(planner["linear_acceleration_mps2"])
    angular = float(planner["yaw_acceleration_radps2"])
    ankle_limit = float(config["max_ankle_step_deg"])
    if not np.isfinite([linear, angular, ankle_limit]).all() or min(linear, angular) <= 0:
        raise ValueError("Planner accelerations must be positive and finite")
    if not 0 < ankle_limit <= 180:
        raise ValueError("Ankle step limit must be in (0, 180] degrees")
    last_path = None
    parsed_source = None
    for entry in entries:
        name, layout = entry["name"], entry["layout"]
        reference = calibration[references[name]["name"]]
        if paths[name] != last_path:
            last_path = paths[name]
            parsed_source = load_source(last_path)
        clip = process_clip(name, paths[name], rig, entry["trim_start"], entry["trim_end"], False,
                             entry["action"], target_fps=TARGET_FPS, reference=reference,
                             source_layout=layout, source_scale=default_source_scale(layout),
                             parsed_source=parsed_source)
        count = clip["frameCount"]
        if count < HIST_LEN + FUT_LEN:
            raise ValueError(f"{name}: {count} frames at {TARGET_FPS} Hz; "
                             f"need {HIST_LEN + FUT_LEN} continuous frames")
        joints = [clip["human_names"].index(bone) for bone in CORE_BONES]
        rotations = clip["local_quaternions"][:, joints]
        ankle = check_ankles(name, rotations, ankle_limit)
        velocity = frame_velocities(clip)
        pose_arr = np.column_stack((
            quat_to_rot6d(rotations).reshape(count, -1), clip["hips_position"], velocity,
            clip["left_foot_contact"], clip["right_foot_contact"]
        )).astype(np.float32)
        poses.append(pose_arr)
        traj_cond = plan_trajectory(velocity, entry["intent"], linear, angular)
        if condition_schema == CONDITION_SCHEMA_V2:
            poise_grace = float(entry.get("poise_grace", 0.0))
            daily_cond = compute_daily_condition_features(
                pose_arr, standing_hips_y=standing_hips_y, poise_grace=poise_grace,
            )
            conditions.append(np.hstack((traj_cond, daily_cond)).astype(np.float32))
        else:
            conditions.append(traj_cond)
        bounds.append((offset, offset + count))
        provenance.append(dict(entry, first_frame=offset, frame_count=count,
                               max_ankle_step_deg=ankle, source_fps=clip["sourceFps"]))
        offset += count

    data = np.concatenate(poses)
    training = np.concatenate([p for p, entry in zip(poses, entries) if entry["split"] == "train"])
    mean = training.mean(axis=0)
    std = np.maximum(training.std(axis=0), 0.05)
    mean[-2:], std[-2:] = 0.0, 1.0
    output.parent.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(
        output, fps=np.int32(TARGET_FPS), condition_schema=np.str_(condition_schema),
        poses=data, conds=np.concatenate(conditions), pose_mean=mean, pose_std=std,
        clip_bounds=np.array(bounds, dtype=np.int32), bone_names=np.array(CORE_BONES),
        clip_splits=np.array([entry["split"] for entry in entries]),
        clip_groups=np.array([entry["group_id"] for entry in entries]),
        clip_actions=np.array([entry["action"] for entry in entries]),
    )
    report = dict(condition_schema=condition_schema, fps=TARGET_FPS, total_frames=offset,
                  manifest_sha256=hashlib.sha256(manifest_bytes).hexdigest(), sources=config.get("sources", {}),
                  standing_references=config["standing_references"], planner=planner, clips=provenance,
                  calibration_only=[entry for entry in declared if entry.get("calibration_only")])
    output.with_suffix(".json").write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", type=Path, required=True)
    parser.add_argument("--rig", type=Path, default=PIPELINE / "config/fuxuan_rig.json")
    parser.add_argument("--output", type=Path, required=True)
    opts = parser.parse_args()
    dataset = prepare(opts.manifest, opts.rig, opts.output)
    print(f"{opts.output}: {dataset['total_frames']} frames, {len(dataset['clips'])} clips")

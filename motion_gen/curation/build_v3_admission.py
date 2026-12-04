"""Build mirrored V3 sample manifests and report real readiness gates without training.

Inputs: a batch's provenance and strict VLM aggregation, optionally a separate
rendered-character review. Outputs: 134D mirrored NPZs, provisional curricula,
and admission.json. Mirroring never increases the number of independent takes.
"""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import sys

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from schema import CORE_BONES, ROT_DIM, rot6d_to_matrix  # noqa: E402
from build_expansion_batch import validate_pose_rows  # noqa: E402
from rig import TargetRig, load_rig  # noqa: E402
from bvh import quaternion_to_matrix  # noqa: E402


def mirror_poses(poses: np.ndarray, rig: TargetRig | None = None) -> np.ndarray:
    """Reflect sagittally, swap anatomical sides and preserve proper local rotations."""
    poses = np.asarray(poses, dtype=np.float32)
    result = poses.copy()
    swap = []
    for name in CORE_BONES:
        other = "Right" + name[4:] if name.startswith("Left") else (
            "Left" + name[5:] if name.startswith("Right") else name)
        swap.append(CORE_BONES.index(other))
    matrices = rot6d_to_matrix(poses[:, :ROT_DIM].reshape(-1, len(CORE_BONES), 6))[:, swap]
    reflection = np.diag([-1., 1., 1.]).astype(np.float32)
    mirrored = reflection @ matrices @ reflection
    if rig is not None:
        # The official rig's left/right arm bind axes differ. Reflect world-space
        # deformations relative to each authored bind frame, then localize again.
        indices = {name: index for index, name in enumerate(CORE_BONES)}
        human_by_rig = {rig.human[name]: name for name in CORE_BONES}
        original_world, output_world = {}, {}
        source_local = rot6d_to_matrix(poses[:, :ROT_DIM].reshape(-1, len(CORE_BONES), 6))
        identity = np.broadcast_to(np.eye(3), (len(poses), 3, 3))
        for index, bone in enumerate(rig.bones):
            parent = original_world.get(bone.parent, identity)
            name = human_by_rig.get(index)
            local = source_local[:, indices[name]] if name else quaternion_to_matrix(bone.local_rotation)
            original_world[index] = parent @ local
        for index, bone in enumerate(rig.bones):
            parent = output_world.get(bone.parent, identity)
            name = human_by_rig.get(index)
            if name:
                partner = CORE_BONES[swap[indices[name]]]
                other = rig.human[partner]
                delta = original_world[other] @ rig.rest_world_rotation[other].T
                world = reflection @ delta @ reflection @ rig.rest_world_rotation[index]
                local = parent.swapaxes(-1, -2) @ world
                mirrored[:, indices[name]] = local
                output_world[index] = world
            else:
                output_world[index] = parent @ quaternion_to_matrix(bone.local_rotation)
    result[:, :ROT_DIM] = np.concatenate((mirrored[..., :, 0], mirrored[..., :, 1]), axis=-1).reshape(-1, ROT_DIM)
    result[:, 126] *= -1  # Hips local X.
    result[:, 129] *= -1  # Root lateral velocity.
    result[:, 131] *= -1  # Root yaw rate.
    result[:, 132:134] = poses[:, [133, 132]]
    return result


def admit(batch: Path, out: Path, character_review: Path | None = None) -> dict:
    provenance = json.loads((batch / "provenance.json").read_text(encoding="utf-8-sig"))
    metadata = {row["clip_id"]: row for row in provenance["clips"]}
    stats_path = batch / "curation_statistics.json"
    screened = json.loads(stats_path.read_text(encoding="utf-8-sig"))["clips"] if stats_path.exists() else []
    rendered = {}
    if character_review:
        rendered = {row["clip_id"]: row for row in
                    json.loads(character_review.read_text(encoding="utf-8-sig")).get("clips", [])}
    out.mkdir(parents=True, exist_ok=True)
    rig = None
    clips = []
    identities = set()
    group_splits = {}
    rejected = []
    for vote in screened:
        if not vote.get("passed"):
            continue
        row = metadata[vote["clip_id"]]
        key = (row["source_sha256"], int(row["start_frame"]), int(row["end_frame"]))
        if key in identities:
            continue
        identities.add(key)
        if row.get("split") not in ("train", "validation", "test"):
            rejected.append({"clip_id": row["clip_id"], "reason": "unassigned_split"})
            continue
        if group_splits.setdefault(row["group_id"], row["split"]) != row["split"]:
            raise ValueError(f"Performer family crosses splits: {row['group_id']}")
        try:
            path = Path(row["normalized_npz"])
            with np.load(path, allow_pickle=False) as source:
                poses = source["poses"]
                if str(source["source_sha256"]) != row["source_sha256"]:
                    raise ValueError("NPZ source fingerprint mismatch")
                if not np.array_equal(source["source_interval"], [row["start_frame"], row["end_frame"]]):
                    raise ValueError("NPZ source interval mismatch")
            validate_pose_rows(poses)
            if rig is None:
                rig = load_rig(Path(__file__).resolve().parents[2] / "tools/motion_pipeline/config/fuxuan_rig.json")
            reflected = mirror_poses(poses, rig)
            validate_pose_rows(reflected)
        except (ValueError, KeyError, OSError) as exc:
            rejected.append({"clip_id": row["clip_id"], "reason": str(exc)})
            continue
        for mirrored in (False, True):
            target = path
            if mirrored:
                target = out / "mirrored" / f"{row['clip_id']}.npz"
                target.parent.mkdir(exist_ok=True)
                np.savez_compressed(target, poses=reflected, fps=np.int32(30), bone_names=np.array(CORE_BONES),
                                    source_sha256=np.str_(row["source_sha256"]),
                                    source_interval=np.array([row["start_frame"], row["end_frame"]]), mirrored=np.bool_(True))
            sample_id = row["clip_id"] + ("__mirror" if mirrored else "")
            review = rendered.get(sample_id, {})
            reviewed = (review.get("passed") is True and review.get("source_sha256") == row["source_sha256"]
                        and review.get("normalized_npz_sha256") == hashlib.sha256(target.read_bytes()).hexdigest())
            clips.append({"clip_id": sample_id,
                          **{k: row[k] for k in ('dataset', 'attribution', 'source_url', 'license_notice', 'license_sha256') if k in row},
                          "parent_clip": row["clip_id"], "mirrored": mirrored,
                          "source_sha256": row["source_sha256"], "source_name": row["source_name"],
                          "start_frame": row["start_frame"], "end_frame": row["end_frame"],
                          "group_id": row["group_id"], "split": row["split"],
                          "license_tag": row["license_tag"], "action_tag": vote["action_tag"],
                          "support": row.get("support", "unknown"), "poses_npz": str(target.resolve()),
                          "character_reviewed": reviewed, "visual_status": "character_reviewed" if reviewed else "skeleton_screened"})
    original = [row for row in clips if not row["mirrored"]]
    publishable = [row for row in clips if row["license_tag"] == "CC-BY-4.0-publishable"]
    expression_tags = {"pondering", "expressive_gesture", "graceful_idle", "gentle_sway", "seated_relax", "curious_turn"}
    expressions = [row for row in clips if row["action_tag"] in expression_tags]
    final_publishable = [row for row in publishable if not row["mirrored"] and row["character_reviewed"]]
    final_expressions = [row for row in expressions if row["character_reviewed"]]
    reasons = []
    if len(final_publishable) < 40: reasons.append("publishable_character_reviewed_below_40")
    if len(final_expressions) < 160: reasons.append("character_reviewed_expression_samples_below_160")
    splits = Counter(row["split"] for row in original)
    if any(not splits.get(split) for split in ("train", "validation", "test")):
        reasons.append("missing_train_validation_or_unseen_test")
    status = {"schema": "v3-dataset-admission-v1", "ready_for_v3_training": not reasons,
              "blocked_reasons": reasons, "screened_unique_clips": len(original),
              "screened_augmented_samples": len(clips), "screened_publishable_samples": len(publishable),
              "screened_expression_samples": len(expressions),
              "final_publishable_unique": len(final_publishable), "final_expression_augmented": len(final_expressions),
              "independent_source_takes": len({row["source_sha256"] for row in original}),
              "splits": dict(splits), "rejected": rejected,
              "note": "Source hashes and performer families retain splits; mirror copies are not independent takes or extra judge votes."}
    for filename, entries in (("v3_curriculum_research.json", clips), ("v3_curriculum_publishable.json", publishable)):
        (out / filename).write_text(json.dumps({"schema": "v3-screened-physical-curriculum-v1",
            "status": "ready" if not reasons else "provisional", "total": len(entries), "clips": entries}, indent=2) + "\n", encoding="utf-8")
    (out / "admission.json").write_text(json.dumps(status, indent=2) + "\n", encoding="utf-8")
    return status


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("batch", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--character-review", type=Path)
    args = parser.parse_args()
    print(json.dumps(admit(args.batch, args.out, args.character_review)), flush=True)


if __name__ == "__main__":
    main()

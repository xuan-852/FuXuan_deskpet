"""Prepare the MotionPersona Vicon body and fingers on the official Fu Xuan rig."""
from __future__ import annotations

import argparse
from dataclasses import replace
import hashlib
import json
from pathlib import Path
import sys

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from curation.build_expansion_batch import frame_velocities, validate_pose_rows
from bvh import euler_to_matrix, quaternion_to_matrix
from clean import (StandingReference, alignment_matrix, anatomical_leg_length, horizontal_left,
                   load_source, process_clip, sample_source, source_indices, source_legs)
from retarget import FINGER_NAMES, frame
from rig import load_rig
from schema import CORE_BONES, TARGET_FPS, quat_to_rot6d

RIG_PATH = Path(__file__).resolve().parents[2] / "tools/motion_pipeline/config/fuxuan_rig.json"
BONE_NAMES = [*CORE_BONES, *FINGER_NAMES]
# Vicon uses the same named body joints as this existing mapping, in centimeters.
LAYOUT = "accad"
REFLECTION = np.diag([1., 1., -1.])


def clip_at_model_rate(bvh, seconds):
    stride = round(bvh.fps / TARGET_FPS)
    if stride < 1 or abs(bvh.fps / stride - TARGET_FPS) > 0.01:
        raise ValueError(f"Unexpected Vicon capture rate: {bvh.fps:.4f}")
    count = min(int(seconds * TARGET_FPS), bvh.frame_count // stride)
    if count < TARGET_FPS:
        raise ValueError("Clip shorter than one second")
    first = (bvh.frame_count - count * stride) // 2
    return replace(bvh, motion=bvh.motion[first:first + count * stride:stride],
                   frame_count=count, frame_time=1 / TARGET_FPS), first, stride


def neutral_reference(bvh):
    indices = source_indices(bvh, LAYOUT)
    # Estimate stature from extended poses. Remove translation and yaw when
    # transferring the head and ankles from this common performer reference.
    poses = [sample_source(bvh, i) for i in range(0, bvh.frame_count, 3)]
    hips = indices["Hips"]
    toes = [indices["Toes_L"], indices["Toes_R"]]
    height = np.array([p.positions[hips, 1] for p in poses])
    sole = np.percentile([p.positions[toes, 1] for p in poses], 8)
    best = int(np.argmin(np.abs(height - np.percentile(height, 85))))
    neutral = poses[best]
    length = anatomical_leg_length(neutral.positions, source_legs(indices))
    joints = [indices[role] for role in ("Head", "Foot_L", "Foot_R")]
    return StandingReference((height[best] - sole) / length,
                             alignment_matrix(horizontal_left(indices, neutral)),
                             neutral.rotations[joints], LAYOUT)


def rotation_track(bvh, joint):
    order = joint.rotation_channels
    channels = bvh.motion_channels(joint.index)
    if len(order) != 3 or channels.shape[1] != 3:
        raise ValueError(f"Expected three rotation channels on {joint.name}")
    return np.array([euler_to_matrix(order, row) for row in channels])


def finger_tracks(bvh, rig):
    source = {joint.name: joint for joint in bvh.joints if not joint.is_end_site}
    rest = []
    for joint in bvh.joints:
        rest.append(joint.offset if joint.parent is None else rest[joint.parent] + joint.offset)
    result = {}
    for side, sign in (("Left", -1), ("Right", 1)):
        source_wrist = source[side + "Hand"].index
        source_mid = source[side + "HandMiddle1"].index
        source_index = source[side + "HandIndex1"].index
        source_little = source[side + "HandPinky1"].index
        source_palm = sign * np.cross(rest[source_mid] - rest[source_wrist],
                                      rest[source_little] - rest[source_index])
        target = rig.rest_world_position
        wrist, middle, index, little = [rig.human[side + role] for role in
            ("Hand", "MiddleProximal", "IndexProximal", "LittleProximal")]
        target_palm = sign * np.cross(target[middle] - target[wrist], target[little] - target[index])
        for digit in ("Thumb", "Index", "Middle", "Ring", "Little"):
            prefix = side + "Hand" + ("Pinky" if digit == "Little" else digit)
            for number, role in enumerate(("Proximal", "Intermediate", "Distal"), 1):
                sg = source[prefix + str(number)]
                if number < 3:
                    src_axis = source[prefix + str(number + 1)].offset
                else:
                    src_axis = next(b.offset for b in bvh.joints if b.parent == sg.index)
                target_role = side + digit + role
                tg = rig.human[target_role]
                if number < 3:
                    next_role = "Intermediate" if number == 1 else "Distal"
                    target_axis = target[rig.human[side + digit + next_role]] - target[tg]
                else:
                    target_axis = target[tg] - target[rig.human[side + digit + "Intermediate"]]
                target_basis = rig.rest_world_rotation[tg].T @ frame(target_axis, target_palm)
                change = target_basis @ REFLECTION @ frame(src_axis, source_palm).T
                motion = rotation_track(bvh, sg)
                parent = bvh.joints[sg.parent]
                if number == 1 and parent.name == prefix:
                    motion = rotation_track(bvh, parent) @ motion
                rest_q = rig.bones[tg].local_rotation
                local = quaternion_to_matrix(rest_q) @ change @ motion @ change.T
                result[target_role] = local
    return np.stack([result[name] for name in FINGER_NAMES], axis=1)


def prepare(manifest_file, output, seconds):
    source_meta = json.loads(manifest_file.read_text(encoding="utf-8-sig"))
    rows = source_meta["clips"]
    rig = load_rig(RIG_PATH)
    references, splits = {}, {}
    output.mkdir(parents=True, exist_ok=True)
    accepted, rejected = [], []
    for row in sorted(rows, key=lambda r: (r["subject"], r["category"] != "id")):
        split, subject = row["split"], row["subject"]
        if splits.setdefault(subject, split) != split:
            raise ValueError("Performer is shared by multiple splits")
        path = manifest_file.parent / row["path"]
        if hashlib.sha256(path.read_bytes()).hexdigest() != row["source_sha256"]:
            raise ValueError(f"Source mismatch: {path.name}")
        try:
            bvh, first, stride = clip_at_model_rate(load_source(path), seconds)
            if subject not in references:
                references[subject] = neutral_reference(bvh)
            clip = process_clip(path.stem, path, rig, 0, bvh.frame_count - 1, False,
                                row["category"], target_fps=TARGET_FPS, source_layout=LAYOUT,
                                reference=references[subject], parsed_source=bvh,
                                preserve_elbow_flexion=True)
            indices = [clip["human_names"].index(name) for name in CORE_BONES]
            body_rot = quat_to_rot6d(clip["local_quaternions"][:, indices]).reshape(bvh.frame_count, -1)
            body = np.column_stack((body_rot, clip["hips_position"], frame_velocities(clip),
                                    clip["left_foot_contact"], clip["right_foot_contact"])).astype(np.float32)
            validate_pose_rows(body)
            rotations = finger_tracks(bvh, rig)
            previous = np.sum(rotations[1:] * rotations[:-1], axis=(-1, -2))
            max_step = np.degrees(np.arccos(np.clip((previous - 1) / 2, -1, 1))).max()
            if max_step > 45:
                raise ValueError(f"Finger step exceeds 45 degrees: {max_step:.2f}")
            finger = np.concatenate((rotations[..., 0], rotations[..., 1]), axis=-1)
            finger = finger.reshape(len(body), -1).astype(np.float32)
            if not np.isfinite(finger).all():
                raise ValueError("Nonfinite finger rotations")
            relative_trace = np.sum(rotations * rotations[:1], axis=(-1, -2))
            travel = np.degrees(np.arccos(np.clip((relative_trace - 1) / 2, -1, 1)))
            name = path.with_suffix(".npz").name
            np.savez_compressed(output / name, body=body, finger=finger,
                                finger_known=np.ones_like(finger, dtype=bool),
                                palm_contact_known=np.zeros((len(body), 2), dtype=bool),
                                support_load_known=np.zeros((len(body), 2), dtype=bool))
            accepted.append(dict(row, npz=name, samples=len(body), source_first_frame=first,
                                 source_frame_stride=stride, max_finger_step_deg=float(max_step),
                                 moving_finger_joints=int(np.count_nonzero(np.percentile(travel, 90, axis=0) > 2))))
            print(path.stem, split, len(body), "moving fingers", accepted[-1]["moving_finger_joints"], flush=True)
        except (KeyError, ValueError) as error:
            rejected.append(dict(path=row["path"], reason=str(error)))
            print("Rejected", path.stem, str(error), flush=True)
    summary = dict(schema="joint-control-vicon-pilot-v1", fps=TARGET_FPS, bones=BONE_NAMES,
                   foot_contact_source="BVH geometry heuristic", palm_contact_source="unknown",
                   support_load_source="unknown", clips=accepted, rejected=rejected,
                   dataset=source_meta["dataset"], revision=source_meta["revision"])
    (output / "manifest.json").write_text(json.dumps(summary, indent=2, allow_nan=False), encoding="utf-8")
    if {row["split"] for row in accepted} != {"train", "validation", "test"}:
        raise ValueError("No accepted data in at least one performer split")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--seconds", type=float, default=10)
    args = parser.parse_args()
    prepare(args.manifest, args.output, args.seconds)

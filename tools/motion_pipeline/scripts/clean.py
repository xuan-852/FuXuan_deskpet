"""Clean BVH clips: 60 fps resampling, Unity-space alignment, root trajectory,
foot-contact labels and ground-aligned retarget features.

Run ``python scripts/pipeline.py --help`` from ``tools/motion_pipeline`` for the
one-click entry point. The module itself is used by the unit tests.
"""

from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path

import numpy as np

from bvh import (
    Bvh,
    matrix_to_quaternion,
    quat_slerp,
    quaternion_to_matrix,
    forward_kinematics,
    parse_bvh,
)
from retarget import Retargeter, SOURCE_TO_HUMAN, rotation_delta, unit, yaw_basis
from rig import TargetRig

_FEET = ("Foot_L", "Foot_R")
_ANIMATION_ROTATION_JOINTS = ("Head", *_FEET)
_100STYLE_JOINTS = {
    "Hips": "Hips", "Spine": "Chest", "Chest": "Chest4", "Neck": "Neck", "Head": "Head",
    **{source + "_" + side: target + joint
       for side, target in (("L", "Left"), ("R", "Right"))
       for source, joint in (
           ("Shoulder", "Collar"), ("UpperArm", "Shoulder"), ("LowerArm", "Elbow"),
           ("Hand", "Wrist"), ("UpperLeg", "Hip"), ("LowerLeg", "Knee"),
           ("Foot", "Ankle"), ("Toes", "Toe"),
       )},
}
_ACCAD_JOINTS = {
    "Hips": "Hips", "Spine": "Spine", "Chest": "Spine1", "Neck": "Neck", "Head": "Head",
    **{source + "_" + side: prefix + joint
       for side, prefix in (("L", "Left"), ("R", "Right"))
       for source, joint in (
           ("Shoulder", "Shoulder"), ("UpperArm", "Arm"), ("LowerArm", "ForeArm"),
           ("Hand", "Hand"), ("UpperLeg", "UpLeg"), ("LowerLeg", "Leg"),
           ("Foot", "Foot"), ("Toes", "ToeBase"),
       )},
}


_CMU_JOINTS = _ACCAD_JOINTS
_LAYOUT_SCALES = {
    "bandai": 0.01,
    "100style": 0.01,
    "accad": 0.01,
    "cmu": 0.056444,
}


def default_source_scale(layout: str) -> float:
    return _LAYOUT_SCALES.get(layout, 0.01)


@dataclass
class SourcePose:
    positions: np.ndarray  # (joints, 3)
    rotations: np.ndarray  # (joints, 3, 3)


def load_source(path: str | Path) -> Bvh:
    return parse_bvh(path)


def source_indices(bvh: Bvh, layout: str) -> dict[str, int]:
    available = {joint.name: joint.index for joint in bvh.joints if not joint.is_end_site}
    if layout == "bandai":
        mapping = {key: key for key in SOURCE_TO_HUMAN}
    elif layout == "100style":
        mapping = _100STYLE_JOINTS
    elif layout == "accad":
        mapping = _ACCAD_JOINTS
    elif layout == "cmu":
        mapping = _CMU_JOINTS
    elif layout == "staystill_lafan_cm":
        mapping = {**_ACCAD_JOINTS, "Toes_L": "LeftToe", "Toes_R": "RightToe"}
    else:
        raise ValueError(f"Unknown BVH source layout: {layout}")
    missing = sorted(set(mapping.values()) - available.keys())
    if missing:
        raise ValueError(f"{layout} BVH is missing joints: {', '.join(missing)}")
    return {key: available[joint] for key, joint in mapping.items()}


def sample_source(bvh: Bvh, frame: int, scale: float = 0.01) -> SourcePose:
    pose = forward_kinematics(bvh, frame, scale=scale)
    return SourcePose(positions=pose.positions, rotations=pose.rotations)


def horizontal_left(indices: dict[str, int], pose: SourcePose) -> np.ndarray:
    left = pose.positions[indices["UpperLeg_L"]] - pose.positions[indices["UpperLeg_R"]]
    left[1] = 0.0
    if np.linalg.norm(left) < 1e-6:
        raise ValueError("Cannot determine heading from coincident hip joints")
    return unit(left)


def alignment_matrix(source_left: np.ndarray) -> np.ndarray:
    """Raw BVH anatomical left maps to -X, world up stays +Y, forward maps to +Z."""
    up = np.array([0., 1., 0.])
    forward = np.cross(source_left, up)
    return np.diag([-1., 1., 1.]) @ np.column_stack((source_left, up, forward)).T


def resample_to_fps(
    bvh: Bvh, start: int, end: int, target_fps: int = 60, scale: float = 0.01, speed: float = 1.0,
) -> tuple[list[SourcePose], np.ndarray, np.ndarray]:
    """Interpolate local transforms, then run FK to preserve limb lengths."""
    if not 0 <= start < end < bvh.frame_count or target_fps <= 0 or not np.isfinite(speed) or speed <= 0:
        raise ValueError(f"Invalid frame span {start}:{end} at {target_fps} fps")
    duration = (end - start) * bvh.frame_time / speed
    count = int(np.floor(duration * target_fps + 5e-4)) + 1
    times = np.arange(count, dtype=np.float64) / target_fps
    source_indices = np.minimum(start + times * speed / bvh.frame_time, end)
    positions, rotations = [], []
    for index in range(start, end + 1):
        raw = sample_source(bvh, index, scale)
        local_pos, local_rot = raw.positions.copy(), raw.rotations.copy()
        for joint in bvh.joints:
            if joint.parent is None:
                continue
            inverse = raw.rotations[joint.parent].T
            local_pos[joint.index] = inverse @ (raw.positions[joint.index] - raw.positions[joint.parent])
            local_rot[joint.index] = inverse @ raw.rotations[joint.index]
        positions.append(local_pos)
        rotations.append([matrix_to_quaternion(matrix) for matrix in local_rot])

    poses = []
    for value in source_indices:
        low = int(np.floor(value))
        high = min(low + 1, end)
        alpha = float(value - low)
        a, b = low - start, high - start
        place = positions[a] * (1.0 - alpha) + positions[b] * alpha
        rotate = np.array([quaternion_to_matrix(quat_slerp(qa, qb, alpha))
                           for qa, qb in zip(rotations[a], rotations[b])])
        for joint in bvh.joints:
            j, parent = joint.index, joint.parent
            if parent is not None:
                place[j] = place[parent] + rotate[parent] @ place[j]
                rotate[j] = rotate[parent] @ rotate[j]
        poses.append(SourcePose(place, rotate))
    return poses, times, source_indices


def find_loop_window(
    poses: list[SourcePose],
    indices: dict[str, int],
    min_len: int = 32,
    max_len: int = 70,
    min_speed: float = 0.0,
    fps: float = 30.0,
) -> tuple[int, int, float]:
    """Find the most seamless two-stride window in a sampled clip.

    The root translation is deliberately ignored: exported clips are in-place
    and the root trajectory is stored separately. Only pose and pose velocity
    need to match at the seam.
    """

    keys = ["Hips", "Chest", "UpperArm_L", "UpperArm_R", "UpperLeg_L", "UpperLeg_R",
            "LowerLeg_L", "LowerLeg_R", "Foot_L", "Foot_R"]
    count = len(poses)
    if count <= min_len + 2:
        return 0, count - 1, 0.0

    def rotation_distance(a: np.ndarray, b: np.ndarray) -> float:
        trace = float(np.trace(a @ b.T))
        return float(np.arccos(np.clip((trace - 1.0) * 0.5, -1.0, 1.0)))

    hips = np.array([pose.positions[indices["Hips"]] for pose in poses])
    best_cost = 1e18
    best = None
    margin_start = min(10, max(0, count // 8))
    for start in range(margin_start, max(margin_start + 1, count - min_len - 2)):
        for length in range(min_len, min(max_len, count - start - 2) + 1):
            end = start + length
            duration = max(1e-6, length / fps)
            mean_speed = float(np.linalg.norm(hips[end, [0, 2]] - hips[start, [0, 2]]) / duration)
            if mean_speed < min_speed:
                continue
            cost = 0.0
            for key in keys:
                joint = indices[key]
                weight = 2.0 if key in ("Foot_L", "Foot_R", "LowerLeg_L", "LowerLeg_R") else 1.0
                cost += weight * rotation_distance(poses[start].rotations[joint], poses[end].rotations[joint])
                if end + 1 < count:
                    cost += 0.5 * weight * rotation_distance(
                        poses[start + 1].rotations[joint], poses[end + 1].rotations[joint])
            if cost < best_cost:
                best_cost = cost
                best = (start, end, cost)
    if best is None:
        raise ValueError("No walking cycle satisfies the requested duration and speed")
    return best


def foot_contacts(
    poses: list[SourcePose],
    indices: dict[str, int],
    fps: float,
) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """Use a shared floor per marker and the speed of the actual supporting point."""
    names = ("Foot_L", "Toes_L", "Foot_R", "Toes_R")
    points = np.array([pose.positions[[indices[k] for k in names]] for pose in poses])
    heights = points[:, :, 1].reshape(len(points), 2, 2)
    floor = np.percentile(heights, 8, axis=(0, 1))
    heights = heights - floor
    velocity = np.gradient(points, 1.0 / fps, axis=0)
    speed = np.linalg.norm(velocity, axis=2).reshape(len(points), 2, 2)
    near = heights <= 0.055
    low_speeds = speed[near]
    threshold = np.clip(np.percentile(low_speeds, 58), 0.25, 1.1) if low_speeds.size else 0.25
    vertical_speed = np.abs(velocity[:, :, 1]).reshape(len(points), 2, 2)
    slow = (speed <= threshold) & (vertical_speed <= 0.36)
    contacts = np.any(near & slow, axis=2)
    # Suppress one-tick contact chatter without extending a real step.
    if len(contacts) > 2:
        contacts[1:-1] = (contacts[:-2].astype(int) + contacts[1:-1] + contacts[2:]) >= 2
    height = heights.min(axis=2)
    return contacts[:, 0], contacts[:, 1], height[:, 0], height[:, 1]


def _smoothstep(value: float) -> float:
    value = max(0.0, min(1.0, value))
    return value * value * (3.0 - 2.0 * value)


def align_planted_trajectory(source: np.ndarray, yaw: np.ndarray, soles: np.ndarray,
                             contacts: np.ndarray) -> np.ndarray:
    """Integrate planar root displacements consistent with the support sole.

    The mocap trajectory is retained separately. Use its relative increments
    where no contact can constrain motion, and extend adjacent corrections
    across short gaps to keep the output velocity continuous.
    """
    in_place = np.array([points @ yaw_basis(angle).T for points, angle in zip(soles, yaw)])
    supported = contacts[:-1] & contacts[1:]
    delta = np.diff(source, axis=0)
    correction = np.zeros_like(delta)
    for i in range(len(delta)):
        sides = np.flatnonzero(supported[i])
        if not sides.size:
            continue
        marker_height = (soles[i, sides, :, 1] + soles[i + 1, sides, :, 1]) * .5
        markers = marker_height.argmin(axis=1)
        foot_delta = (in_place[i + 1, sides, markers] - in_place[i, sides, markers]).mean(axis=0)
        correction[i, [0, 2]] = -foot_delta[[0, 2]] - delta[i, [0, 2]]

    valid = np.flatnonzero(supported.any(axis=1))
    if not valid.size:
        return source.copy()
    frames = np.arange(len(delta))
    # Far from a measured support, fade the inference towards the source track.
    adjacent = np.searchsorted(valid, frames)
    left = valid[np.maximum(0, adjacent - 1)]
    right = valid[np.minimum(len(valid) - 1, adjacent)]
    distance = np.minimum(np.abs(frames - left), np.abs(frames - right))
    confidence = np.clip(1 - distance / 12, 0, 1)
    for axis in (0, 2):
        track = np.interp(frames, valid, correction[valid, axis]) * confidence
        correction[:, axis] = np.convolve(np.pad(track, (2, 2), mode="edge"), np.ones(5) / 5, mode="valid")
    return np.vstack((source[0], source[0] + np.cumsum(delta + correction, axis=0)))


@dataclass(frozen=True)
class StandingReference:
    normalized_hip_height: float
    source_basis: np.ndarray
    joint_rotations: np.ndarray
    source_layout: str


def anatomical_leg_length(points: np.ndarray, legs: list[tuple[int, int, int]]) -> float:
    return float(np.mean([np.linalg.norm(np.diff(points[list(leg)], axis=0), axis=1).sum() for leg in legs]))


def source_legs(indices: dict[str, int]) -> list[tuple[int, int, int]]:
    return [tuple(indices[joint + "_" + side] for joint in ("UpperLeg", "LowerLeg", "Foot"))
            for side in ("L", "R")]


def source_sole_level(poses: list[SourcePose], indices: dict[str, int]) -> float:
    toes = [indices["Toes_L"], indices["Toes_R"]]
    return float(np.percentile([pose.positions[toes, 1] for pose in poses], 8))


def standing_reference(path: Path, start: int, end: int, *,
                       source_layout: str = "bandai", source_scale: float = 0.01) -> StandingReference:
    bvh = load_source(path)
    indices = source_indices(bvh, source_layout)
    poses, _, _ = resample_to_fps(bvh, start, end, 60, scale=source_scale)
    pose = poses[len(poses) // 2]
    leg_length = anatomical_leg_length(pose.positions, source_legs(indices))
    neutral_hip = np.median([pose.positions[indices["Hips"], 1] for pose in poses])
    return StandingReference((neutral_hip - source_sole_level(poses, indices)) / leg_length,
                             alignment_matrix(horizontal_left(indices, pose)),
                             pose.rotations[[indices[key] for key in _ANIMATION_ROTATION_JOINTS]],
                             source_layout)


def process_clip(
    name: str,
    bvh_path: str | Path,
    rig: TargetRig,
    start: int,
    end: int,
    loop: bool,
    category: str,
    target_fps: int = 60,
    playback_speed: float = 1.0,
    loop_blend_seconds: float = 0.25,
    reference: StandingReference | None = None,
    *,
    source_layout: str = "bandai",
    source_scale: float = 0.01,
    parsed_source: Bvh | None = None,
    preserve_elbow_flexion: bool = False,
) -> dict:
    bvh = parsed_source if parsed_source is not None else load_source(bvh_path)
    indices = source_indices(bvh, source_layout)
    poses, times, source_frames = resample_to_fps(bvh, start, end, target_fps, scale=source_scale,
                                                 speed=playback_speed)
    transform = alignment_matrix(horizontal_left(indices, poses[0]))
    hips_index = indices["Hips"]
    pelvis = np.array([transform @ pose.positions[hips_index] for pose in poses])
    # Use the anatomical hip line for heading. World Y remains the source
    # floor normal; torso pitch and lean are carried by the local pose.
    forward = np.array([transform @ np.cross(horizontal_left(indices, pose), [0., 1., 0.]) for pose in poses])
    yaw = np.unwrap(np.arctan2(forward[:, 0], forward[:, 2]))
    kernel = np.ones(5) / 5
    yaw = np.convolve(np.pad(yaw, (2, 2), mode="edge"), kernel, mode="valid")
    yaw -= yaw[0]

    retargeter = Retargeter(rig, preserve_elbow_flexion=preserve_elbow_flexion)
    reference = reference or standing_reference(Path(bvh_path), start, end, source_layout=source_layout,
                                                 source_scale=source_scale)
    if reference.source_layout != source_layout:
        raise ValueError("Standing reference must use the same BVH source layout")
    source_leg = anatomical_leg_length(poses[0].positions, source_legs(indices))
    target_legs = [tuple(rig.human[side + j] for j in ("UpperLeg", "LowerLeg", "Foot"))
                   for side in ("Left", "Right")]
    target_leg = anatomical_leg_length(rig.rest_world_position, target_legs)
    scale = target_leg / source_leg
    hip_height = pelvis[:, 1] - source_sole_level(poses, indices)
    # Scale hip displacement and height about a calibrated standing pose;
    # the foot solve below cannot feed any correction back into the hips.
    hip_delta = (hip_height - reference.normalized_hip_height * source_leg) * scale

    left, right, left_source_height, right_source_height = foot_contacts(poses, indices, target_fps)
    contacts = np.column_stack((left, right))
    source_heights = np.column_stack((left_source_height, right_source_height))
    clearance = np.maximum(source_heights - .035, 0) * scale
    clearance[contacts] = 0
    local_points, joint_deltas = [], []
    joint_indices = [indices[key] for key in _ANIMATION_ROTATION_JOINTS]
    for pose, heading in zip(poses, yaw):
        basis = yaw_basis(heading).T @ transform
        local_points.append((pose.positions - pose.positions[hips_index]) @ basis.T)
        joint_deltas.append(np.array([
            matrix_to_quaternion(rotation_delta(current, neutral, basis, reference.source_basis))
            for current, neutral in zip(pose.rotations[joint_indices], reference.joint_rotations)
        ]))

    # Blend pose inputs first so loop closure cannot unlock a grounded foot
    # by interpolating independent joint rotations after the foot solve.
    if loop:
        count = min(round(loop_blend_seconds * target_fps), len(poses) - 2)
        for j in range(count):
            i = len(poses) - count + j
            alpha = _smoothstep((j + 1) / count)
            local_points[i] = (1 - alpha) * local_points[i] + alpha * local_points[0]
            joint_deltas[i] = np.array([quat_slerp(last, first, alpha)
                                        for last, first in zip(joint_deltas[i], joint_deltas[0])])
            hip_delta[i] = (1 - alpha) * hip_delta[i] + alpha * hip_delta[0]
            clearance[i] = (1 - alpha) * clearance[i] + alpha * clearance[0]
            clearance[i, contacts[i]] = 0
        contacts[-1], clearance[-1] = contacts[0], clearance[0]
        local_points[-1], joint_deltas[-1], hip_delta[-1] = local_points[0], joint_deltas[0], hip_delta[0]

    tracks, hips_positions = [], []
    for points, deltas, height, feet in zip(local_points, joint_deltas, hip_delta, clearance):
        head, *ankles = [quaternion_to_matrix(delta) for delta in deltas]
        rotations, hips = retargeter.solve(points, indices, head, height, scale, feet, np.array(ankles))
        tracks.append(retargeter.quaternions(rotations))
        hips_positions.append(hips)
    quats = np.asarray(tracks)
    for i in range(1, len(quats)):
        flip = np.sum(quats[i - 1] * quats[i], axis=1) < 0
        quats[i, flip] *= -1.0

    hips_array = np.asarray(hips_positions)
    sole_points = retargeter.measure_soles(quats, hips_array)
    corrected_heights = sole_points[:, :, :, 1].min(axis=2)

    translation = (pelvis - pelvis[0]) * scale
    translation[:, 1] = 0.0
    source_translation = translation
    translation = align_planted_trajectory(source_translation, yaw, sole_points, contacts)
    velocity = np.gradient(translation, 1.0 / target_fps, axis=0)
    yaw_rate = np.gradient(yaw, 1.0 / target_fps)
    matrices = np.array([[quaternion_to_matrix(q) for q in row] for row in quats])
    rotations_6d = np.concatenate([matrices[:, :, :, 0], matrices[:, :, :, 1]], axis=2)

    names = list(retargeter.human_index)
    return {
        "name": name, "category": category, "sourceFps": bvh.fps,
        "fps": target_fps, "frameCount": len(quats), "duration": float(times[-1]), "loop": loop,
        "trim": [start, end], "human_names": names,
        "local_quaternions": quats.astype(np.float32),
        "local_rotations_6d": rotations_6d.astype(np.float32),
        "hips_position": hips_array.astype(np.float32),
        "leg_scale": scale,
        "source_hip_height": hip_height.astype(np.float32),
        "root_translation": translation.astype(np.float32),
        "root_source_translation": source_translation.astype(np.float32),
        "root_velocity": velocity.astype(np.float32),
        "root_yaw": yaw.astype(np.float32),
        "root_yaw_rate": yaw_rate.astype(np.float32),
        "left_foot_contact": contacts[:, 0], "right_foot_contact": contacts[:, 1],
        "left_foot_height": corrected_heights[:, 0].astype(np.float32),
        "right_foot_height": corrected_heights[:, 1].astype(np.float32),
        "source_foot_height": np.column_stack((left_source_height, right_source_height)).astype(np.float32),
        "times": times, "source_frames": source_frames,
        "target_paths": {human: rig.bones[rig.human[human]].path for human in names},
    }

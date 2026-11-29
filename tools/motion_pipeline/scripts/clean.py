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
from retarget import Retargeter, SOURCE_TO_HUMAN, unit, yaw_basis
from rig import TargetRig

@dataclass
class SourcePose:
    positions: np.ndarray  # (joints, 3)
    rotations: np.ndarray  # (joints, 3, 3)


def load_source(path: str | Path) -> Bvh:
    return parse_bvh(path)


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


def blend_loop(
    quats: np.ndarray,
    hips: np.ndarray,
    blend_frames: int,
) -> None:
    """Blend the tail toward frame 0 so ``Loop Time`` does not pop."""

    count = len(quats)
    blend = min(int(blend_frames), max(0, count - 3))
    if blend <= 1:
        return
    for offset in range(blend):
        index = count - blend + offset
        alpha = _smoothstep((offset + 1) / float(blend + 1))
        for joint in range(quats.shape[1]):
            qa = quats[index, joint]
            qb = quats[0, joint]
            if float(np.dot(qa, qb)) < 0.0:
                qb = -qb
            quats[index, joint] = quat_slerp(qa, qb, alpha)
        hips[index] = hips[index] * (1.0 - alpha) + hips[0] * alpha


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
) -> dict:
    bvh = load_source(bvh_path)
    indices = {joint.name: joint.index for joint in bvh.joints}
    required = set(SOURCE_TO_HUMAN)
    if missing := required - indices.keys():
        raise ValueError(f"{bvh_path.name}: required BVH joints missing: {sorted(missing)}")
    poses, times, source_frames = resample_to_fps(bvh, start, end, target_fps, speed=playback_speed)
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

    retargeter = Retargeter(rig)
    tracks, hips_positions = [], []
    for i, pose in enumerate(poses):
        points = (pose.positions - pose.positions[hips_index]) @ transform.T
        points = points @ yaw_basis(yaw[i])
        rotations, hips = retargeter.solve(points, indices)
        tracks.append(retargeter.quaternions(rotations))
        hips_positions.append(hips)
    quats = np.asarray(tracks)
    for i in range(1, len(quats)):
        flip = np.sum(quats[i - 1] * quats[i], axis=1) < 0
        quats[i, flip] *= -1.0

    hips_array = np.asarray(hips_positions)
    left, right, left_source_height, right_source_height = foot_contacts(poses, indices, target_fps)
    contacts = np.column_stack((left, right))
    if loop:
        blend_loop(quats, hips_array, int(round(loop_blend_seconds * target_fps)))
        for j in range(quats.shape[1]):
            quats[-1, j] = quats[0, j] * (1 if np.dot(quats[-2, j], quats[0, j]) >= 0 else -1)
    source_clearance = np.maximum(0.0, np.minimum(left_source_height, right_source_height) - .055)
    hips_array, corrected_heights, sole_points = retargeter.ground(quats, hips_array, contacts, source_clearance * .45)
    if loop:
        # Grounding is evaluated after blending. Duplicate pose endpoints
        # only, keeping the travelled distance at the last time sample.
        hips_array[-1] = hips_array[0]
        corrected_heights[-1] = corrected_heights[0]
        sole_points[-1] = sole_points[0]
        contacts[-1] = contacts[0]

    leg_joints = [indices[name] for name in ("UpperLeg_L", "LowerLeg_L", "Foot_L")]
    source_leg = np.linalg.norm(np.diff(poses[0].positions[leg_joints], axis=0), axis=1).sum()
    target_leg = np.linalg.norm(np.diff(rig.rest_world_position[
        [rig.human[name] for name in ("LeftUpperLeg", "LeftLowerLeg", "LeftFoot")]], axis=0), axis=1).sum()
    scale = float(target_leg / source_leg)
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

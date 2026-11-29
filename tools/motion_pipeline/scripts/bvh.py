"""Minimal dependency-free BVH parser and forward-kinematics helper.

The Bandai Namco Research Motiondataset BVH files use centimetres, 30 fps and a
MotionBuilder-style rest hierarchy whose zero-rotation pose lies flat along +X.
Never assume the rest pose is a standing T-pose: use the animated frames when a
canonical body frame is required (see ``clean.py``).
"""

from __future__ import annotations

from dataclasses import dataclass, field
from pathlib import Path
from typing import Iterable

import numpy as np

# BVH channel order is the multiplication order: R = R_first @ R_second @ R_third.
_ROT_AXES = {
    "Xrotation": np.array([1.0, 0.0, 0.0]),
    "Yrotation": np.array([0.0, 1.0, 0.0]),
    "Zrotation": np.array([0.0, 0.0, 1.0]),
}
_ROT_CHANNELS = tuple(_ROT_AXES)
_POS_CHANNELS = ("Xposition", "Yposition", "Zposition")


@dataclass
class Joint:
    index: int
    name: str
    parent: int | None
    offset: np.ndarray
    channels: tuple[str, ...]
    is_end_site: bool = False
    children: list[int] = field(default_factory=list)

    @property
    def rotation_channels(self) -> tuple[str, ...]:
        return tuple(c for c in self.channels if c in _ROT_AXES)

    @property
    def position_channels(self) -> tuple[str, ...]:
        return tuple(c for c in self.channels if c in _POS_CHANNELS)


@dataclass
class Bvh:
    joints: list[Joint]
    root_index: int
    frame_time: float
    frame_count: int
    motion: np.ndarray  # (frame_count, channel_count)

    def __post_init__(self) -> None:
        self.channel_slices: list[slice] = []
        offset = 0
        for joint in self.joints:
            self.channel_slices.append(slice(offset, offset + len(joint.channels)))
            offset += len(joint.channels)
        if offset != self.motion.shape[1]:
            raise ValueError(f"channel count mismatch: hierarchy={offset} motion={self.motion.shape[1]}")

    @property
    def joint_count(self) -> int:
        return len(self.joints)

    @property
    def fps(self) -> float:
        return 1.0 / self.frame_time if self.frame_time > 0 else 30.0

    def motion_channels(self, joint_index: int) -> np.ndarray:
        return self.motion[:, self.channel_slices[joint_index]]

    def joint_by_name(self, name: str) -> Joint | None:
        lowered = name.casefold()
        for joint in self.joints:
            if joint.name.casefold() == lowered:
                return joint
        return None

    def channel_values(self, frame: int) -> list[np.ndarray]:
        return [self.motion[frame, self.channel_slices[i]] for i in range(self.joint_count)]


def _tokenize(text: str) -> list[str]:
    return text.split()


def _axis_angle(axis: np.ndarray, angle: float) -> np.ndarray:
    c, s = np.cos(angle), np.sin(angle)
    x, y, z = axis
    t = 1.0 - c
    return np.array(
        [
            [t * x * x + c, t * x * y - s * z, t * x * z + s * y],
            [t * x * y + s * z, t * y * y + c, t * y * z - s * x],
            [t * x * z - s * y, t * y * z + s * x, t * z * z + c],
        ],
        dtype=np.float64,
    )


def euler_to_matrix(channel_names: Iterable[str], values: Iterable[float]) -> np.ndarray:
    """Compose a BVH rotation in the declared channel order."""

    matrix = np.eye(3)
    for name, value in zip(channel_names, values):
        matrix = matrix @ _axis_angle(_ROT_AXES[name], np.radians(float(value)))
    return matrix


def parse_bvh(path: str | Path) -> Bvh:
    path = Path(path)
    text = path.read_text(encoding="utf-8", errors="replace")
    tokens = _tokenize(text)
    cursor = 0

    def expect(token: str) -> None:
        nonlocal cursor
        if cursor >= len(tokens) or tokens[cursor].upper() != token.upper():
            got = tokens[cursor] if cursor < len(tokens) else "<eof>"
            raise ValueError(f"{path.name}: expected {token}, got {got}")
        cursor += 1

    def peek() -> str:
        return tokens[cursor] if cursor < len(tokens) else "<eof>"

    joints: list[Joint] = []

    def parse_joint(name: str) -> int:
        nonlocal cursor
        parent_index = len(joints)
        joint = Joint(index=parent_index, name=name, parent=None, offset=np.zeros(3), channels=())
        joints.append(joint)
        expect("{")
        while cursor < len(tokens):
            head = peek().upper()
            if head == "OFFSET":
                cursor += 1
                joint.offset = np.array([float(tokens[cursor + i]) for i in range(3)], dtype=np.float64)
                cursor += 3
            elif head == "CHANNELS":
                cursor += 1
                count = int(tokens[cursor])
                cursor += 1
                joint.channels = tuple(tokens[cursor : cursor + count])
                unknown = [c for c in joint.channels if c not in _ROT_AXES and c not in _POS_CHANNELS]
                if unknown:
                    raise ValueError(f"{path.name}: unknown channels {unknown}")
                cursor += count
            elif head == "JOINT":
                cursor += 1
                child_name = tokens[cursor]
                cursor += 1
                child_index = parse_joint(child_name)
                joints[child_index].parent = parent_index
                joint.children.append(child_index)
            elif head == "END":
                cursor += 2  # END SITE
                offset = np.zeros(3)
                expect("{")
                if peek().upper() == "OFFSET":
                    cursor += 1
                    offset = np.array([float(tokens[cursor + i]) for i in range(3)], dtype=np.float64)
                    cursor += 3
                expect("}")
                end_index = len(joints)
                joints.append(
                    Joint(
                        index=end_index,
                        name=f"{name}_end",
                        parent=parent_index,
                        offset=offset,
                        channels=(),
                        is_end_site=True,
                    )
                )
                joint.children.append(end_index)
            elif head == "}":
                cursor += 1
                return parent_index
            else:
                raise ValueError(f"{path.name}: unexpected token {peek()} in {name}")
        raise ValueError(f"{path.name}: unterminated joint {name}")

    expect("HIERARCHY")
    expect("ROOT")
    root_name = tokens[cursor]
    cursor += 1
    root_index = parse_joint(root_name)

    expect("MOTION")
    expect("Frames:")
    frame_count = int(tokens[cursor])
    cursor += 1
    expect("Frame")
    expect("Time:")
    frame_time = float(tokens[cursor])
    cursor += 1

    remaining = tokens[cursor:]
    channel_count = sum(len(j.channels) for j in joints)
    expected = frame_count * channel_count
    if frame_count <= 0 or not np.isfinite(frame_time) or frame_time <= 0.0:
        raise ValueError(f"{path.name}: invalid frame count or interval")
    if len(remaining) != expected:
        raise ValueError(f"{path.name}: {len(remaining)} motion values, expected {expected}")
    motion = np.asarray(remaining, dtype=np.float64).reshape(frame_count, channel_count)
    if not np.isfinite(motion).all():
        raise ValueError(f"{path.name}: non-finite motion values")
    return Bvh(joints=joints, root_index=root_index, frame_time=frame_time,
               frame_count=frame_count, motion=motion)


@dataclass
class FramePose:
    positions: np.ndarray  # (joints, 3) world positions
    rotations: np.ndarray  # (joints, 3, 3) world rotation matrices


def forward_kinematics(
    bvh: Bvh,
    frame: int,
    *,
    scale: float = 1.0,
    root_translation: np.ndarray | None = None,
    root_rotation: np.ndarray | None = None,
) -> FramePose:
    """Evaluate one frame in the BVH's own world space.

    Translation channels are added to OFFSET as the file declares them; callers
    pass ``scale`` to convert centimetres to metres and an optional world-space
    root transform to align the clip before the rest of the pipeline.
    """

    values = bvh.channel_values(frame)
    count = bvh.joint_count
    world_pos = np.zeros((count, 3))
    world_rot = np.zeros((count, 3, 3))
    local_pos = np.zeros((count, 3))
    local_rot = np.zeros((count, 3, 3))
    for joint in bvh.joints:
        raw = values[joint.index]
        rotation_values = []
        position = joint.offset.copy()
        rot_index = 0
        for channel in joint.channels:
            if channel in _ROT_AXES:
                rotation_values.append(raw[rot_index])
                rot_index += 1
            else:
                position[_POS_CHANNELS.index(channel)] += raw[rot_index]
                rot_index += 1
        local_pos[joint.index] = position * scale
        local_rot[joint.index] = euler_to_matrix(joint.rotation_channels, rotation_values)
        if joint.parent is None:
            base_pos = np.zeros(3) if root_translation is None else root_translation
            base_rot = np.eye(3) if root_rotation is None else root_rotation
            world_pos[joint.index] = base_pos + base_rot @ local_pos[joint.index]
            world_rot[joint.index] = base_rot @ local_rot[joint.index]
        else:
            parent = joint.parent
            world_pos[joint.index] = world_pos[parent] + world_rot[parent] @ local_pos[joint.index]
            world_rot[joint.index] = world_rot[parent] @ local_rot[joint.index]
    return FramePose(positions=world_pos, rotations=world_rot)


def matrix_to_quaternion(matrix: np.ndarray) -> np.ndarray:
    """Return ``(x, y, z, w)``; the matrix must be orthonormal."""

    m = np.asarray(matrix, dtype=np.float64)
    trace = m[0, 0] + m[1, 1] + m[2, 2]
    if trace > 0.0:
        s = np.sqrt(trace + 1.0) * 2.0
        w = 0.25 * s
        x = (m[2, 1] - m[1, 2]) / s
        y = (m[0, 2] - m[2, 0]) / s
        z = (m[1, 0] - m[0, 1]) / s
    elif m[0, 0] > m[1, 1] and m[0, 0] > m[2, 2]:
        s = np.sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2.0
        w = (m[2, 1] - m[1, 2]) / s
        x = 0.25 * s
        y = (m[0, 1] + m[1, 0]) / s
        z = (m[0, 2] + m[2, 0]) / s
    elif m[1, 1] > m[2, 2]:
        s = np.sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2.0
        w = (m[0, 2] - m[2, 0]) / s
        x = (m[0, 1] + m[1, 0]) / s
        y = 0.25 * s
        z = (m[1, 2] + m[2, 1]) / s
    else:
        s = np.sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2.0
        w = (m[1, 0] - m[0, 1]) / s
        x = (m[0, 2] + m[2, 0]) / s
        y = (m[1, 2] + m[2, 1]) / s
        z = 0.25 * s
    quat = np.array([x, y, z, w], dtype=np.float64)
    return quat / np.linalg.norm(quat)


def quaternion_to_matrix(quat: np.ndarray) -> np.ndarray:
    x, y, z, w = np.asarray(quat, dtype=np.float64)
    norm = x * x + y * y + z * z + w * w
    if norm < 1e-12:
        return np.eye(3)
    s = 2.0 / norm
    return np.array(
        [
            [1 - s * (y * y + z * z), s * (x * y - z * w), s * (x * z + y * w)],
            [s * (x * y + z * w), 1 - s * (x * x + z * z), s * (y * z - x * w)],
            [s * (x * z - y * w), s * (y * z + x * w), 1 - s * (x * x + y * y)],
        ],
        dtype=np.float64,
    )


def quat_slerp(a: np.ndarray, b: np.ndarray, t: float) -> np.ndarray:
    a = np.asarray(a, dtype=np.float64)
    b = np.asarray(b, dtype=np.float64)
    dot = float(np.dot(a, b))
    if dot < 0.0:
        b = -b
        dot = -dot
    dot = min(1.0, max(-1.0, dot))
    if dot > 0.9995:
        out = a + t * (b - a)
        return out / np.linalg.norm(out)
    theta = np.arccos(dot)
    sin_theta = np.sin(theta)
    return (np.sin((1.0 - t) * theta) / sin_theta) * a + (np.sin(t * theta) / sin_theta) * b


def quat_from_axis_angle(axis: np.ndarray, angle: float) -> np.ndarray:
    axis = np.asarray(axis, dtype=np.float64)
    norm = np.linalg.norm(axis)
    if norm < 1e-12:
        return np.array([0.0, 0.0, 0.0, 1.0])
    axis = axis / norm
    half = angle * 0.5
    s = np.sin(half)
    return np.array([axis[0] * s, axis[1] * s, axis[2] * s, np.cos(half)])


def quat_between(from_vector: np.ndarray, to_vector: np.ndarray) -> np.ndarray:
    a = np.asarray(from_vector, dtype=np.float64)
    b = np.asarray(to_vector, dtype=np.float64)
    a = a / max(1e-12, np.linalg.norm(a))
    b = b / max(1e-12, np.linalg.norm(b))
    dot = float(np.clip(np.dot(a, b), -1.0, 1.0))
    if dot > 0.999999:
        return np.array([0.0, 0.0, 0.0, 1.0])
    if dot < -0.999999:
        axis = np.cross(a, np.array([1.0, 0.0, 0.0]))
        if np.linalg.norm(axis) < 1e-6:
            axis = np.cross(a, np.array([0.0, 1.0, 0.0]))
        return quat_from_axis_angle(axis, np.pi)
    axis = np.cross(a, b)
    return np.array([axis[0], axis[1], axis[2], 1.0 + dot]) / np.linalg.norm(
        np.array([axis[0], axis[1], axis[2], 1.0 + dot])
    )

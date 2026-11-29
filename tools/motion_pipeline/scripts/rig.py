"""FuXuan target rig reader for the M4.1 offline motion pipeline.

The rig JSON is produced by ``Assets/Editor/MotionPipeline/M41RigExporter.cs``.
It contains the complete transform hierarchy, humanoid mapping, body axes and
sole measurements taken from the official prefab, so this module never guesses
bone orientations.
"""

from __future__ import annotations

import json
from dataclasses import dataclass
from pathlib import Path

import numpy as np

from bvh import quaternion_to_matrix


@dataclass
class RigBone:
    name: str
    path: str
    parent: int
    local_position: np.ndarray
    local_rotation: np.ndarray  # quaternion (x, y, z, w)
    local_scale: np.ndarray


@dataclass
class TargetRig:
    bones: list[RigBone]
    human: dict[str, int]
    character_left: np.ndarray
    character_up: np.ndarray
    character_forward: np.ndarray
    model_height: float
    mesh_min_y: float
    rest_foot_y: float
    rest_toe_y: float
    rest_world_position: np.ndarray
    rest_world_rotation: np.ndarray
    sole_offset_foot: float
    sole_offset_toe: float

    def bone_index(self, name: str) -> int:
        for index, bone in enumerate(self.bones):
            if bone.name == name:
                return index
        raise KeyError(f"target bone missing: {name}")

    def human_bone(self, human_name: str) -> int:
        return self.human[human_name]

    def world_rest(self, bone_index: int) -> tuple[np.ndarray, np.ndarray]:
        return self.rest_world_position[bone_index], self.rest_world_rotation[bone_index]

    def parent_rest_world(self, bone_index: int) -> tuple[np.ndarray, np.ndarray]:
        parent = self.bones[bone_index].parent
        if parent < 0:
            return np.zeros(3), np.eye(3)
        return self.world_rest(parent)


def _vec3(source: dict) -> np.ndarray:
    return np.array([source["x"], source["y"], source["z"]], dtype=np.float64)


def _vec4(source: dict) -> np.ndarray:
    return np.array([source["x"], source["y"], source["z"], source["w"]], dtype=np.float64)


def load_rig(path: str | Path) -> TargetRig:
    data = json.loads(Path(path).read_text(encoding="utf-8"))
    bones: list[RigBone] = []
    for record in data["bones"]:
        bones.append(
            RigBone(
                name=record["name"],
                path=record["path"],
                parent=int(record["parent"]),
                local_position=_vec3(record["localPosition"]),
                local_rotation=_vec4(record["localRotation"]),
                local_scale=_vec3(record["localScale"]),
            )
        )

    count = len(bones)
    rest_pos = np.zeros((count, 3))
    rest_rot = np.zeros((count, 3, 3))
    for index, bone in enumerate(bones):
        local_rot = quaternion_to_matrix(bone.local_rotation)
        if bone.parent < 0:
            rest_rot[index] = local_rot
            rest_pos[index] = bone.local_position
        else:
            parent = bone.parent
            rest_rot[index] = rest_rot[parent] @ local_rot
            rest_pos[index] = rest_pos[parent] + rest_rot[parent] @ bone.local_position

    human = {record["humanName"]: _find_bone_index(bones, record["path"]) for record in data["human"]}
    mesh_min_y = float(data.get("meshMinY", 0.0))
    rest_foot_y = float(data.get("restFootLeftY", 0.0))
    rest_toe_y = float(data.get("restToeLeftY", 0.0))
    return TargetRig(
        bones=bones,
        human=human,
        character_left=_vec3(data["characterLeft"]),
        character_up=_vec3(data["characterUp"]),
        character_forward=_vec3(data["characterForward"]),
        model_height=float(data.get("modelHeightMeters", 0.0)),
        mesh_min_y=mesh_min_y,
        rest_foot_y=rest_foot_y,
        rest_toe_y=rest_toe_y,
        rest_world_position=rest_pos,
        rest_world_rotation=rest_rot,
        sole_offset_foot=mesh_min_y - rest_foot_y,
        sole_offset_toe=mesh_min_y - rest_toe_y,
    )


def _find_bone_index(bones: list[RigBone], path: str) -> int:
    for index, bone in enumerate(bones):
        if bone.path == path:
            return index
    raise KeyError(f"target bone path missing: {path}")

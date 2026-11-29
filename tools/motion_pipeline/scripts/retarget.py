"""Offline anatomical direction transfer to the exported Unity Humanoid rig."""

from __future__ import annotations

import numpy as np

from bvh import matrix_to_quaternion, quat_between, quaternion_to_matrix
from rig import TargetRig


SOURCE_TO_HUMAN = {
    "Hips": "Hips", "Spine": "Spine", "Chest": "Chest", "Neck": "Neck", "Head": "Head",
    **{source + "_" + side: human + target
       for side, human in (("L", "Left"), ("R", "Right"))
       for source, target in (("Shoulder", "Shoulder"), ("UpperArm", "UpperArm"),
                              ("LowerArm", "LowerArm"), ("Hand", "Hand"),
                              ("UpperLeg", "UpperLeg"), ("LowerLeg", "LowerLeg"),
                              ("Foot", "Foot"), ("Toes", "Toes"))},
}

_CHILD = {
    "Hips": "Spine", "Spine": "Chest", "Chest": "Neck", "Neck": "Head",
    **{human + bone: human + next_bone for human in ("Left", "Right")
       for bone, next_bone in (("Shoulder", "UpperArm"), ("UpperArm", "LowerArm"),
                               ("LowerArm", "Hand"), ("UpperLeg", "LowerLeg"),
                               ("LowerLeg", "Foot"), ("Foot", "Toes"))},
}
_UP = np.array([0., 1., 0.])


def unit(vector: np.ndarray) -> np.ndarray:
    return vector / max(1e-9, np.linalg.norm(vector))


def yaw_basis(theta: float) -> np.ndarray:
    sine, cosine = np.sin(theta), np.cos(theta)
    return np.array([[cosine, 0., sine], [0., 1., 0.], [-sine, 0., cosine]])


def frame(axis: np.ndarray, pole: np.ndarray) -> np.ndarray:
    direction = unit(axis)
    projected = pole - direction * np.dot(pole, direction)
    if np.linalg.norm(projected) < 1e-6:
        fallback = np.eye(3)[np.argmin(np.abs(direction))]
        projected = fallback - direction * np.dot(fallback, direction)
    normal = unit(projected)
    return np.column_stack((direction, normal, np.cross(direction, normal)))


class Retargeter:
    def __init__(self, rig: TargetRig):
        self.rig = rig
        self.human_index = {name: rig.human[name] for name in SOURCE_TO_HUMAN.values()}
        self.by_index = {index: name for name, index in self.human_index.items()}
        self.source = {human: source for source, human in SOURCE_TO_HUMAN.items()}
        self.hips_index = self.human_index["Hips"]
        # Only the official Humanoid bones and intervening authored transforms
        # participate in the solve. Accessory transforms never become channels.
        ancestors = set(self.by_index)
        for index in tuple(ancestors):
            while rig.bones[index].parent >= 0:
                index = rig.bones[index].parent
                ancestors.add(index)
        self.order = sorted(ancestors)
        self.rest_local_rotation = [quaternion_to_matrix(bone.local_rotation) for bone in rig.bones]
        self.offsets = {}
        for side in ("Left", "Right"):
            for suffix in ("Foot", "Toes"):
                index = self.human_index[side + suffix]
                joint = rig.rest_world_position[index]
                reach = rig.rest_world_position[self.human_index[side + "Toes"]] - rig.rest_world_position[self.human_index[side + "Foot"]]
                # On the official model the elevated heel and toe have different
                # vertical offsets. Track both points through foot articulation.
                toe_forward = unit(np.array([reach[0], 0., reach[2]]))
                correction = toe_forward * (-.025 if suffix == "Foot" else .025)
                correction[1] = rig.mesh_min_y - joint[1]
                self.offsets[side + suffix] = rig.rest_world_rotation[index].T @ correction

    def world(self, rotations: np.ndarray, hips: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        size = len(self.rig.bones)
        pos = np.zeros((size, 3))
        rot = np.zeros((size, 3, 3))
        for index in self.order:
            bone = self.rig.bones[index]
            parent = bone.parent
            parent_p, parent_r = (pos[parent], rot[parent]) if parent >= 0 else (np.zeros(3), np.eye(3))
            human = self.by_index.get(index)
            local_r = rotations[index] if human else self.rest_local_rotation[index]
            local_p = hips if index == self.hips_index else bone.local_position
            pos[index] = parent_p + parent_r @ local_p
            rot[index] = parent_r @ local_r
        return pos, rot

    def sole_positions(self, pos: np.ndarray, rot: np.ndarray) -> np.ndarray:
        return np.array([pos[self.human_index[name]] + rot[self.human_index[name]] @ offset
                         for name, offset in self.offsets.items()])

    def solve(self, positions: np.ndarray, indices: dict[str, int]) -> tuple[np.ndarray, np.ndarray]:
        src = {name: positions[indices[bone]] for name, bone in self.source.items()}
        rest = self.rig.rest_world_position
        rest_rot = self.rig.rest_world_rotation
        left = src["LeftUpperArm"] - src["RightUpperArm"]
        hips_left = src["LeftUpperLeg"] - src["RightUpperLeg"]
        world = {}
        for human, index in self.human_index.items():
            child = _CHILD.get(human)
            if child:
                source_axis = src[child] - src[human]
                target_axis = rest[self.human_index[child]] - rest[index]
                if human in ("Hips", "Spine", "Chest", "Neck"):
                    pole = hips_left if human == "Hips" else left
                    swing = frame(source_axis, pole) @ frame(target_axis, self.rig.character_left).T
                elif human.endswith("Foot"):
                    swing = frame(source_axis, _UP) @ frame(target_axis, _UP).T
                else:
                    swing = quaternion_to_matrix(quat_between(target_axis, source_axis))
                world[index] = swing @ rest_rot[index]
            elif human == "Head":
                # Track the mocap neck direction without importing a different
                # eye/head rig's bind twist into the face.
                neck = self.human_index["Neck"]
                swing = quaternion_to_matrix(quat_between(rest[index] - rest[neck], src[human] - src["Neck"]))
                world[index] = swing @ rest_rot[index]

        rotations = self._localize(world)
        return rotations, self.rig.bones[self.hips_index].local_position.copy()

    def _localize(self, world: dict[int, np.ndarray]) -> np.ndarray:
        local = np.zeros((len(self.rig.bones), 3, 3))
        accumulated = {}
        for index in self.order:
            parent = self.rig.bones[index].parent
            parent_rotation = accumulated.get(parent, np.eye(3))
            desired = world.get(index)
            local[index] = self.rest_local_rotation[index] if desired is None else parent_rotation.T @ desired
            accumulated[index] = parent_rotation @ local[index]
        return local

    def ground(self, quats: np.ndarray, hips: np.ndarray, contacts: np.ndarray,
               aerial_clearance: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
        channels = tuple(self.human_index.values())
        output, sole_track = [], []
        for frame_index, pose in enumerate(quats):
            rotations = np.zeros((len(self.rig.bones), 3, 3))
            for bone, quaternion in zip(channels, pose):
                rotations[bone] = quaternion_to_matrix(quaternion)
            pos, rot = self.world(rotations, hips[frame_index])
            soles = self.sole_positions(pos, rot)
            per_foot = soles[:, 1].reshape(2, 2).min(axis=1)
            # A flying frame retains clearance measured on the input instead
            # of forcing one leg through its swing phase. The contact plane
            # also prevents the other sole from penetrating the ground.
            target_y = 0.0 if contacts[frame_index].any() else aerial_clearance[frame_index]
            lift = target_y - float(per_foot.min())
            parent = self.rig.bones[self.hips_index].parent
            parent_rotation = rot[parent] if parent >= 0 else np.eye(3)
            hips[frame_index] += parent_rotation.T @ (_UP * lift)
            per_foot += lift
            soles[:, 1] += lift
            output.append(per_foot)
            sole_track.append(soles.reshape(2, 2, 3))
        return hips, np.asarray(output), np.asarray(sole_track)

    def quaternions(self, rotations: np.ndarray) -> np.ndarray:
        return np.array([matrix_to_quaternion(rotations[i]) for i in self.human_index.values()])

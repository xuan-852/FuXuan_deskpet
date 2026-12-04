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

FINGER_NAMES = tuple(
    side + finger + joint
    for side in ("Left", "Right")
    for finger in ("Thumb", "Index", "Middle", "Ring", "Little")
    for joint in ("Proximal", "Intermediate", "Distal")
)
_UP = np.array([0., 1., 0.])
_FORWARD = np.array([0., 0., 1.])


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


def axis_rotation(axis: np.ndarray, angle: float) -> np.ndarray:
    return quaternion_to_matrix(np.r_[unit(axis) * np.sin(angle / 2), np.cos(angle / 2)])


def rotation_delta(current: np.ndarray, reference: np.ndarray,
                   current_basis: np.ndarray, reference_basis: np.ndarray) -> np.ndarray:
    """Transport a rest-relative rotation through the reflected BVH basis."""
    return current_basis @ current @ reference.T @ reference_basis.T


def bend_leg(reach: np.ndarray, thigh: float, shin: float,
             forward: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Fit the ankle without moving the hip. The forward pole fixes knee roll."""
    ankle = reach.copy()
    max_reach = thigh + shin - .0003
    ankle[1] = np.clip(ankle[1], -max_reach, max_reach)
    planar = ankle[[0, 2]]
    max_planar = np.sqrt(max(0., max_reach ** 2 - ankle[1] ** 2))
    ankle[[0, 2]] = planar * min(1., max_planar / max(np.linalg.norm(planar), 1e-9))
    distance = max(float(np.linalg.norm(ankle)), abs(thigh - shin) + .0003)
    basis = frame(ankle, forward)
    along = (thigh ** 2 - shin ** 2 + distance ** 2) / (2 * distance)
    rise = np.sqrt(max(0., thigh ** 2 - along ** 2))
    return basis @ [along, rise, 0.], ankle


class Retargeter:
    def __init__(self, rig: TargetRig, *, preserve_elbow_flexion: bool = False):
        self.rig = rig
        self.preserve_elbow_flexion = preserve_elbow_flexion
        self.human_index = {name: rig.human[name] for name in (*SOURCE_TO_HUMAN.values(), *FINGER_NAMES)}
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
        self.fingers = self._relaxed_fingers()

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

    def solve(self, points: np.ndarray, indices: dict[str, int], head_delta: np.ndarray,
              hip_delta: float, scale: float, clearances: np.ndarray,
              foot_deltas: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        src = {name: points[indices[bone]] for name, bone in self.source.items()}
        rest = self.rig.rest_world_position
        rest_rot = self.rig.rest_world_rotation
        bone = self.human_index
        left = src["LeftUpperArm"] - src["RightUpperArm"]
        pelvis_left = src["LeftUpperLeg"] - src["RightUpperLeg"]
        world = {}

        # Keep the target's lumbar and shoulder bind shape. Transfer the
        # measured torso inclination and twist as offsets to that shape.
        torso = unit(src["Neck"] - src["Hips"])
        for role, weight, pole in (("Hips", .21, pelvis_left), ("Spine", .50, left),
                                   ("Chest", .64, left), ("Neck", .38, left)):
            axis = unit((1 - weight) * _UP + weight * torso)
            world[bone[role]] = frame(axis, pole) @ frame(_UP, self.rig.character_left).T @ rest_rot[bone[role]]
        world[bone["Head"]] = head_delta @ rest_rot[bone["Head"]]

        hips = self.rig.bones[self.hips_index].local_position.copy()
        _, parent_rotation = self.rig.parent_rest_world(self.hips_index)
        hips += parent_rotation.T @ (_UP * (hip_delta - self.rig.mesh_min_y))
        pos, _ = self.world(self._localize(world), hips)
        for side, clearance, foot_delta in zip(("Left", "Right"), clearances, foot_deltas):
            self._arm(side, src, world)
            self._leg(side, src, pos, world, scale, clearance, foot_delta)
        return self._localize(world), hips

    def _arm(self, side: str, src: dict, world: dict[int, np.ndarray]) -> None:
        shoulder, upper, lower, hand, middle, index, little = (
            self.human_index[name] for name in
            (side + "Shoulder", side + "UpperArm", side + "LowerArm", side + "Hand",
             side + "MiddleProximal", side + "IndexProximal", side + "LittleProximal"))
        rest, bind = self.rig.rest_world_position, self.rig.rest_world_rotation
        upper_axis = unit(src[side + "LowerArm"] - src[side + "UpperArm"])
        lower_axis = unit(src[side + "Hand"] - src[side + "LowerArm"])
        outward = self.rig.character_left * (1 if side == "Left" else -1)
        # The sleeve and a curled hand need some room beside the target's
        # skirt. Keep the measured forward swing and a small lateral clearance.
        cleared_upper = unit(upper_axis + outward * max(0., .33 - np.dot(upper_axis, outward)))
        if self.preserve_elbow_flexion:
            # A shoulder correction carries the forearm so a bent gesture retains its original elbow angle.
            lower_axis = quaternion_to_matrix(quat_between(upper_axis, cleared_upper)) @ lower_axis
        else:
            side_clearance = .35 - .16 * abs(lower_axis[2])
            lower_axis = unit(lower_axis + outward * max(0., side_clearance - np.dot(lower_axis, outward)))
        upper_axis = cleared_upper
        across = unit(rest[index] - rest[little])
        palm_axis = unit(rest[middle] - rest[hand])
        # A finger's knuckle line points from little finger to index. Point
        # that line forward in the neutral hold, keeping both palm normals
        # facing the body. The target's rest roll is removed for each segment.
        palm_inward = unit(outward * -1 + lower_axis * np.dot(lower_axis, outward))
        wrist_axis = unit(lower_axis + palm_inward * .055)
        upper_frame = frame(upper_axis, _FORWARD)
        if self.preserve_elbow_flexion:
            # Carry roll down the chain. Reprojecting global forward independently
            # would flip the twist as a reach passes straight ahead.
            lower_frame = quaternion_to_matrix(quat_between(upper_axis, lower_axis)) @ upper_frame
            wrist_frame = quaternion_to_matrix(quat_between(lower_axis, wrist_axis)) @ lower_frame
        else:
            lower_frame = frame(lower_axis, _FORWARD)
            wrist_frame = frame(wrist_axis, _FORWARD)
        world[hand] = wrist_frame @ frame(palm_axis, across).T @ bind[hand]
        world[lower] = lower_frame @ frame(rest[hand] - rest[lower], across).T @ bind[lower]
        world[upper] = upper_frame @ frame(rest[lower] - rest[upper], _FORWARD).T @ bind[upper]
        chest = self.human_index["Chest"]
        world[shoulder] = world[chest] @ bind[chest].T @ bind[shoulder]

    def _leg(self, side: str, src: dict, pos: np.ndarray, world: dict[int, np.ndarray],
             scale: float, clearance: float, foot_delta: np.ndarray) -> None:
        upper, lower, foot, toes = (self.human_index[side + name] for name in ("UpperLeg", "LowerLeg", "Foot", "Toes"))
        rest, bind = self.rig.rest_world_position, self.rig.rest_world_rotation
        target_axis = rest[toes] - rest[foot]
        # Transfer the measured ankle rotation. A toe direction and the
        # world up vector cannot define foot roll when they become parallel.
        foot_rotation = foot_delta @ bind[foot]
        toe_rotation = foot_delta @ bind[toes]
        heel = foot_rotation @ self.offsets[side + "Foot"]
        toe = foot_delta @ target_axis + toe_rotation @ self.offsets[side + "Toes"]

        origin = pos[upper]
        reach = (src[side + "Foot"] - src[side + "UpperLeg"]) * scale
        # Retain native step depth. The target's narrower neutral hip width is
        # already in origin, so the lateral term represents only the leg swing.
        reach[1] = clearance - min(heel[1], toe[1]) - origin[1]
        thigh, shin = np.linalg.norm(np.diff(rest[[upper, lower, foot]], axis=0), axis=1)
        knee, ankle = bend_leg(reach, thigh, shin, _FORWARD)

        world[upper] = frame(knee, _FORWARD) @ frame(rest[lower] - rest[upper], _FORWARD).T @ bind[upper]
        world[lower] = frame(ankle - knee, _FORWARD) @ frame(rest[foot] - rest[lower], _FORWARD).T @ bind[lower]
        world[foot], world[toes] = foot_rotation, toe_rotation

    def _relaxed_fingers(self) -> dict[int, np.ndarray]:
        rest, bind = self.rig.rest_world_position, self.rig.rest_world_rotation
        result = {}
        for side in ("Left", "Right"):
            bone = self.human_index
            hand, index, middle, little = (bone[side + name] for name in
                                            ("Hand", "IndexProximal", "MiddleProximal", "LittleProximal"))
            palm_axis = unit(rest[middle] - rest[hand])
            palm_normal = unit(np.cross(palm_axis, rest[index] - rest[little]))
            towards_body = self.rig.character_left * (-1 if side == "Left" else 1)
            inward = palm_normal * np.sign(np.dot(palm_normal, towards_body))
            for digit, degrees in (("Thumb", (9, 13, 12)), ("Index", (16, 22, 11)),
                                   ("Middle", (20, 26, 13)), ("Ring", (24, 30, 15)),
                                   ("Little", (27, 32, 17))):
                chain = [bone[side + digit + joint] for joint in ("Proximal", "Intermediate", "Distal")]
                rays = np.diff(rest[chain], axis=0)
                for i, (joint, amount) in enumerate(zip(chain, degrees)):
                    direction = unit(rays[min(i, 1)])
                    convergence = palm_axis if i == 0 else direction
                    # Close the proximal spread before applying flexion.
                    # The distal joints inherit this correction.
                    squeezed = unit(.63 * direction + .37 * convergence)
                    flex = axis_rotation(np.cross(squeezed, inward), np.radians(amount))
                    compress = quaternion_to_matrix(quat_between(direction, squeezed))
                    result[joint] = bind[joint].T @ flex @ compress @ bind[joint]
        return result

    def _localize(self, world: dict[int, np.ndarray]) -> np.ndarray:
        local = np.zeros((len(self.rig.bones), 3, 3))
        accumulated = {}
        for index in self.order:
            parent = self.rig.bones[index].parent
            parent_rotation = accumulated.get(parent, np.eye(3))
            desired = world.get(index)
            local[index] = self.rest_local_rotation[index] if desired is None else parent_rotation.T @ desired
            if index in self.fingers:
                local[index] = local[index] @ self.fingers[index]
            accumulated[index] = parent_rotation @ local[index]
        return local

    def measure_soles(self, quats: np.ndarray, hips: np.ndarray) -> np.ndarray:
        output = []
        for pose, hip in zip(quats, hips):
            rotations = np.zeros((len(self.rig.bones), 3, 3))
            for bone, quaternion in zip(self.human_index.values(), pose):
                rotations[bone] = quaternion_to_matrix(quaternion)
            pos, rot = self.world(rotations, hip)
            output.append(self.sole_positions(pos, rot).reshape(2, 2, 3))
        return np.asarray(output)

    def quaternions(self, rotations: np.ndarray) -> np.ndarray:
        return np.array([matrix_to_quaternion(rotations[i]) for i in self.human_index.values()])

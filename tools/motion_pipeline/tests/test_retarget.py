from __future__ import annotations

import unittest
from pathlib import Path
from types import SimpleNamespace

import numpy as np

from clean import alignment_matrix, anatomical_leg_length
from retarget import Retargeter, axis_rotation, bend_leg, rotation_delta, yaw_basis
from rig import load_rig


class RetargetTests(unittest.TestCase):
    def test_expressive_arm_clearance_preserves_source_flexion_on_both_sides(self):
        rig = load_rig(Path(__file__).resolve().parents[1] / "config/fuxuan_rig.json")
        for side, direction in (("Left", rig.character_left), ("Right", -rig.character_left)):
            with self.subTest(side=side):
                upper_direction = np.array([0., -.8, .6])
                lower_direction = -.8 * direction + np.array([0., .48, .36])
                src = {side + "UpperArm": np.zeros(3), side + "LowerArm": upper_direction,
                       side + "Hand": upper_direction + lower_direction}
                expected = np.dot(upper_direction, lower_direction)
                solved = []
                for preserve in (False, True):
                    solver = Retargeter(rig, preserve_elbow_flexion=preserve)
                    world = {rig.human["Chest"]: rig.rest_world_rotation[rig.human["Chest"]]}
                    solver._arm(side, src, world)
                    indices = [rig.human[side + bone] for bone in ("UpperArm", "LowerArm", "Hand")]
                    rest_axes = np.diff(rig.rest_world_position[indices], axis=0)
                    axes = [world[index] @ rig.rest_world_rotation[index].T @ axis
                            for index, axis in zip(indices, rest_axes)]
                    solved.append(np.dot(*axes) / np.prod(np.linalg.norm(axes, axis=1)))
                self.assertGreater(abs(solved[0] - expected), .05)
                self.assertAlmostEqual(solved[1], expected, places=6)

    def test_expressive_forearm_roll_stays_continuous_across_forward(self):
        rig = load_rig(Path(__file__).resolve().parents[1] / "config/fuxuan_rig.json")
        solver = Retargeter(rig, preserve_elbow_flexion=True)
        world_rotations = []
        for height in (-.01, .01):
            upper = .35 * rig.character_left + np.array([0., -.93, 0.])
            source = {"LeftUpperArm": np.zeros(3), "LeftLowerArm": upper,
                      "LeftHand": upper + [0., height, 1.]}
            world = {rig.human["Chest"]: rig.rest_world_rotation[rig.human["Chest"]]}
            solver._arm("Left", source, world)
            world_rotations.append(np.array([world[rig.human[name]] for name in ("LeftLowerArm", "LeftHand")]))
        change = world_rotations[1] @ world_rotations[0].transpose(0, 2, 1)
        angles = np.degrees(np.arccos(np.clip((np.trace(change, axis1=1, axis2=2) - 1) / 2, -1, 1)))
        self.assertLess(float(angles.max()), 4.)

    def test_reflected_head_delta_keeps_pitch_and_changes_yaw_sign(self):
        reflect = alignment_matrix(np.array([1., 0., 0.]))
        left_pitch = axis_rotation(np.array([1., 0., 0.]), np.radians(13))
        left_yaw = yaw_basis(np.radians(10))
        np.testing.assert_allclose(rotation_delta(left_pitch, np.eye(3), reflect, reflect), left_pitch)
        np.testing.assert_allclose(rotation_delta(left_yaw, np.eye(3), reflect, reflect), left_yaw.T)

    def test_neutral_head_does_not_inherit_rest_euler_or_character_turn(self):
        reference_basis = alignment_matrix(np.array([1., 0., 0.]))
        swivel = yaw_basis(np.radians(68))
        neutral = axis_rotation(np.array([.4, .3, 1.]), np.radians(-49))
        actual = swivel @ neutral
        moving_basis = reference_basis @ swivel.T
        np.testing.assert_allclose(rotation_delta(actual, neutral, moving_basis, reference_basis), np.eye(3), atol=1e-7)

    def test_leg_fits_ground_height_without_moving_hip(self):
        requested = np.array([.01, -.61, .52])
        knee, ankle = bend_leg(requested, .33, .365, np.array([0., 0., 1.]))
        self.assertAlmostEqual(ankle[1], requested[1])
        self.assertLess(ankle[2], requested[2])
        self.assertAlmostEqual(np.linalg.norm(knee), .33)
        self.assertAlmostEqual(np.linalg.norm(ankle - knee), .365)
        projected = knee - ankle * np.dot(knee, ankle) / np.dot(ankle, ankle)
        self.assertGreater(projected[2], 0)

    def test_measured_ankle_crosses_vertical_without_a_roll_flip(self):
        solver = Retargeter.__new__(Retargeter)
        solver.human_index = {f"Left{name}": i for i, name in enumerate(("UpperLeg", "LowerLeg", "Foot", "Toes"))}
        positions = np.array([[0., .85, 0.], [0., .50, 0.], [0., .15, 0.], [0., .12, .15]])
        solver.rig = SimpleNamespace(rest_world_position=positions,
                                     rest_world_rotation=np.tile(np.eye(3), (4, 1, 1)))
        solver.offsets = {"LeftFoot": np.zeros(3), "LeftToes": np.zeros(3)}
        ankles = []
        for degrees in (-89, -91):
            measured = axis_rotation(np.array([1., 0., 0.]), np.radians(degrees))
            source = {"LeftUpperLeg": positions[0], "LeftFoot": positions[2],
                      "LeftToes": positions[2] + measured @ [0., 0., .15]}
            world = {}
            solver._leg("Left", source, positions, world, 1., .05, measured)
            ankles.append(world[2])
        angle = np.degrees(np.arccos(np.clip((np.trace(ankles[0].T @ ankles[1])-1)/2, -1, 1)))
        self.assertAlmostEqual(angle, 2., places=5)

    def test_leg_lengths_are_taken_from_both_complete_chains(self):
        points = np.array([[0., .9, 0.], [0., .5, 0.], [0., .12, 0.],
                           [.2, .9, 0.], [.2, .52, 0.], [.2, .18, 0.]])
        self.assertAlmostEqual(anatomical_leg_length(points, [(0, 1, 2), (3, 4, 5)]), .75)


if __name__ == "__main__":
    unittest.main()

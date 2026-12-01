from __future__ import annotations

import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace

import numpy as np

from bvh import parse_bvh
from clean import (
    SourcePose, align_planted_trajectory, alignment_matrix, find_loop_window, foot_contacts,
    resample_to_fps, source_indices,
)
from test_bvh import SIMPLE_BVH


class CleanTests(unittest.TestCase):
    def test_accad_layout_maps_spine_and_limbs_without_using_end_sites(self):
        names = ["Hips", "ToSpine", "Spine", "Spine1", "Neck", "Head"]
        names += [prefix + joint for prefix in ("Left", "Right")
                  for joint in ("Shoulder", "Arm", "ForeArm", "Hand", "UpLeg", "Leg", "Foot", "ToeBase")]
        bones = [SimpleNamespace(name=name, index=index, is_end_site=False) for index, name in enumerate(names)]
        bones.append(SimpleNamespace(name="RightToeBase", index=len(names), is_end_site=True))
        mapped = source_indices(SimpleNamespace(joints=bones), "accad")
        for key, expected in (("Chest", "Spine1"), ("UpperLeg_L", "LeftUpLeg"),
                              ("LowerArm_R", "RightForeArm"), ("Toes_R", "RightToeBase")):
            self.assertEqual(names[mapped[key]], expected)

    def test_coordinate_conversion_preserves_up_and_reflects_anatomical_left(self):
        for left in (np.array([1., 0., 0.]), np.array([0., 0., -1.])):
            up = np.array([0., 1., 0.])
            forward = np.cross(left, up)
            matrix = alignment_matrix(left)
            np.testing.assert_allclose(matrix @ left, [-1., 0., 0.])
            np.testing.assert_allclose(matrix @ up, [0., 1., 0.])
            np.testing.assert_allclose(matrix @ forward, [0., 0., 1.])
            self.assertAlmostEqual(np.linalg.det(matrix), -1.0)

    def test_sixty_fps_slerp_preserves_segment_length(self):
        with tempfile.TemporaryDirectory() as directory:
            file = Path(directory) / "tip.bvh"
            lines = SIMPLE_BVH.strip().splitlines()
            lines[-1] = "0 0 0 90 0 0 0 0 0 0 0 0 0 0 0"
            file.write_text("\n".join(lines), encoding="utf-8")
            motion = parse_bvh(file)
            poses, times, source = resample_to_fps(motion, 0, 1)
        np.testing.assert_allclose(times, [0, 1 / 60, 2 / 60])
        self.assertEqual(source[-1], 1)
        np.testing.assert_allclose(poses[1].positions[1], np.array([-1, 1, 0]) * .9 / np.sqrt(2), atol=2e-6)
        for pose in poses:
            self.assertAlmostEqual(np.linalg.norm(pose.positions[1] - pose.positions[0]), .9)

    def test_still_airborne_foot_does_not_inherit_its_own_floor(self):
        indices = {"Foot_L": 0, "Toes_L": 1, "Foot_R": 2, "Toes_R": 3}
        poses = []
        for index in range(14):
            p = np.array([[0., .36, 0.], [0., .3, .1], [.2, .1, 0.], [.2, .04, .1]])
            if index >= 6:
                p[2:, 0] += .035 * (index - 5)
            poses.append(SourcePose(p, np.empty(0)))
        left, right, _, _ = foot_contacts(poses, indices, 60)
        self.assertFalse(left.any())
        self.assertTrue(right[:5].all())
        self.assertFalse(right[-4:].any())

    def test_contact_can_come_from_a_planted_toe_during_heel_lift(self):
        poses = []
        for i in range(15):
            p = np.array([[0., .18 + .003 * i, 0.], [0., .04, .1],
                          [.2, .14, 0.], [.2, .04, .1]])
            poses.append(SourcePose(p, np.empty(0)))
        indices = {"Foot_L": 0, "Toes_L": 1, "Foot_R": 2, "Toes_R": 3}
        left, right, _, _ = foot_contacts(poses, indices, 60)
        self.assertTrue(left.all())
        self.assertTrue(right.all())

    def test_root_follows_stationary_support_and_keeps_planar_origin(self):
        source = np.zeros((25, 3))
        source[:, 2] = np.arange(25) * .008
        soles = np.zeros((25, 2, 2, 3))
        soles[:, 0, :, 2] = -np.arange(25)[:, None] * .016
        contact = np.tile([True, False], (25, 1))
        path = align_planted_trajectory(source, np.zeros(25), soles, contact)
        np.testing.assert_allclose(path[0], 0)
        np.testing.assert_allclose(path[:, 2], -soles[:, 0, 0, 2])

    def test_loop_selector_fails_when_requested_speed_is_missing(self):
        keys = ["Hips", "Chest", "UpperArm_L", "UpperArm_R", "UpperLeg_L",
                "UpperLeg_R", "LowerLeg_L", "LowerLeg_R", "Foot_L", "Foot_R"]
        poses = [SourcePose(np.zeros((10, 3)), np.tile(np.eye(3), (10, 1, 1))) for _ in range(40)]
        indices = {name: index for index, name in enumerate(keys)}
        start, end, cost = find_loop_window(poses, indices, min_len=10, max_len=20)
        self.assertIn(end - start, range(10, 21))
        self.assertAlmostEqual(cost, 0.0)
        with self.assertRaisesRegex(ValueError, "walking cycle"):
            find_loop_window(poses, indices, min_len=10, max_len=20, min_speed=.45)


if __name__ == "__main__":
    unittest.main()

import unittest

import numpy as np

from fetch_samples import sha256

from bvh import (
    euler_to_matrix,
    forward_kinematics,
    matrix_to_quaternion,
    parse_bvh,
    quat_from_axis_angle,
    quat_slerp,
    quaternion_to_matrix,
)


SIMPLE_BVH = """HIERARCHY
ROOT Root
{
  OFFSET 0 0 0
  CHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation
  JOINT Hips
  {
    OFFSET 0 90 0
    CHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation
    JOINT Spine
    {
      OFFSET 0 20 0
      CHANNELS 3 Zrotation Xrotation Yrotation
      End Site
      {
        OFFSET 0 10 0
      }
    }
  }
}
MOTION
Frames: 2
Frame Time: 0.0333333
0 0 0 0 0 0 0 0 0 0 0 0 0 0 0
0 0 0 0 0 0 0 0 0 0 0 0 0 0 0
"""


class BvhParserTests(unittest.TestCase):
    def setUp(self):
        import tempfile
        from pathlib import Path

        self.temp = tempfile.TemporaryDirectory()
        self.path = Path(self.temp.name) / "simple.bvh"
        self.path.write_text(SIMPLE_BVH, encoding="utf-8")

    def tearDown(self):
        self.temp.cleanup()

    def test_hierarchy_and_motion(self):
        bvh = parse_bvh(self.path)
        self.assertEqual(bvh.frame_count, 2)
        self.assertAlmostEqual(bvh.fps, 30.00003, places=4)
        self.assertEqual([joint.name for joint in bvh.joints],
                         ["Root", "Hips", "Spine", "Spine_end"])
        self.assertEqual(bvh.motion.shape, (2, 15))
        self.assertEqual(bvh.joints[1].parent, 0)
        self.assertEqual(bvh.joints[2].parent, 1)

    def test_forward_kinematics_is_stable(self):
        bvh = parse_bvh(self.path)
        pose = forward_kinematics(bvh, 0, scale=0.01)
        root = pose.positions[bvh.joint_by_name("Root").index]
        hips = pose.positions[bvh.joint_by_name("Hips").index]
        np.testing.assert_allclose(root, [0, 0, 0])
        np.testing.assert_allclose(hips, [0, 0.9, 0])

    def test_rejects_extra_or_nonfinite_motion_data(self):
        for suffix in (" 1", " NaN"):
            if suffix == " NaN":
                rows = SIMPLE_BVH.strip().splitlines()
                rows[-1] = "NaN " + rows[-1].split(" ", 1)[1]
                stock = "\n".join(rows)
            else:
                stock = SIMPLE_BVH.strip() + suffix
            self.path.write_text(stock, encoding="utf-8")
            with self.subTest(suffix=suffix), self.assertRaises(ValueError):
                parse_bvh(self.path)

    def test_pinned_hash_accepts_windows_git_checkout_line_endings(self):
        canonical = self.path.read_bytes().replace(b"\r\n", b"\n")
        self.path.write_bytes(canonical)
        expected = sha256(self.path)
        self.path.write_bytes(canonical.replace(b"\n", b"\r\n"))
        self.assertEqual(sha256(self.path), expected)
        self.path.write_bytes(canonical + b"0")
        self.assertNotEqual(sha256(self.path), expected)

    def test_rotation_channels_are_degrees(self):
        # A 90-degree Z rotation must stand the rest spine up from +X to +Y.
        matrix = euler_to_matrix(("Zrotation",), (90.0,))
        self.assertAlmostEqual(matrix[0, 0], 0.0, places=6)
        self.assertAlmostEqual(matrix[0, 1], -1.0, places=6)
        self.assertAlmostEqual(matrix[1, 0], 1.0, places=6)


class QuaternionTests(unittest.TestCase):
    def test_round_trip(self):
        for axis in (np.array([1.0, 0.0, 0.0]), np.array([0.0, 1.0, 0.0]), np.array([0.0, 0.0, 1.0])):
            for angle in (-1.2, 0.0, 0.7, 2.1):
                matrix = quaternion_to_matrix(quat_from_axis_angle(axis, angle))
                quat = matrix_to_quaternion(matrix)
                matrix2 = quaternion_to_matrix(quat)
                np.testing.assert_allclose(matrix, matrix2, atol=1e-9)

    def test_slerp_midpoint(self):
        a = quat_from_axis_angle(np.array([0.0, 1.0, 0.0]), 0.0)
        b = quat_from_axis_angle(np.array([0.0, 1.0, 0.0]), 1.0)
        mid = quat_slerp(a, b, 0.5)
        expected = quat_from_axis_angle(np.array([0.0, 1.0, 0.0]), 0.5)
        self.assertGreater(abs(float(np.dot(mid, expected))), 0.999999)


if __name__ == "__main__":
    unittest.main()
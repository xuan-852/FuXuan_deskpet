import struct
import unittest

import numpy as np

from build_motion_database import DIMENSIONS, future_features, make_index, native_bytes, rotation_velocity, transition


class MotionDatabaseTests(unittest.TestCase):
    def test_future_is_local_to_frame_heading_and_does_not_cross_clip_end(self):
        track = np.column_stack((np.arange(100) / 60, np.zeros(100)))
        yaw = np.full(100, np.pi / 2)
        fields = future_features(track, yaw)
        np.testing.assert_allclose(fields[0].reshape(-1, 4)[:, 1], [.2, .4, .6])
        np.testing.assert_allclose(fields[0].reshape(-1, 4)[:, 0], 0, atol=1e-8)
        np.testing.assert_allclose(fields[-1].reshape(-1, 4), np.tile([0, 0, 0, 1], (3, 1)))

    def test_motion_index_is_deterministic_and_masks_subsets(self):
        features = np.array([[0, 2], [0, 2], [0, 1], [0, 5], [0, 5]], dtype=float)
        flags = np.array([1, 1, 2, 4, 4])
        index = make_index(features, flags)
        np.testing.assert_array_equal(index, make_index(features, flags))
        self.assertEqual(index[0, 4], 7)
        self.assertEqual(index[0, 3], 1)
        self.assertEqual(set(index[:, 0]), set(range(5)))

    def test_angular_velocity_is_unchanged_by_quaternion_sign_flip(self):
        angle = np.pi / 10
        q = np.array([[[0., 0., 0., 1.]], [[0., 0., np.sin(angle / 2), np.cos(angle / 2)]]])
        actual = rotation_velocity(q)
        q[1] *= -1
        np.testing.assert_allclose(rotation_velocity(q), actual)
        self.assertAlmostEqual(actual[0, 0, 2], angle * 60)

    def test_start_and_stop_share_a_planted_standing_endpoint(self):
        q = np.tile(np.array([0., 0., 0., 1.]), (81, 1, 1))
        hips = np.zeros((81, 3))
        base = dict(local_quaternions=q, hips_position=hips, root_translation=np.column_stack((
            np.zeros(81), np.zeros(81), np.arange(81) * .01)), left_foot_contact=np.zeros(81, dtype=bool),
            right_foot_contact=np.ones(81, dtype=bool))
        start, stop = (transition(base, base, 4, flag) for flag in (True, False))
        self.assertTrue(start["left_foot_contact"][:16].all())
        self.assertTrue(stop["left_foot_contact"][-16:].all())
        self.assertTrue(np.all(start["root_translation"][:16] == 0))
        self.assertTrue(np.all(np.diff(stop["root_translation"][-16:, 2]) == 0))
        np.testing.assert_allclose(start["local_quaternions"][0], stop["local_quaternions"][-1])

    def test_runtime_binary_header_is_little_endian(self):
        flags = np.array([1], dtype=np.int32)
        features = np.zeros((1, DIMENSIONS))
        artifact = native_bytes(["Hips"], features[0], features[0] + 1, [0], flags,
                                np.ones((1, 2), dtype=bool), features, np.ones((1, 1, 4)),
                                np.zeros((1, 3)), np.zeros((1, 3)), make_index(features, flags))
        self.assertEqual(struct.unpack_from("<4s5iH", artifact), (b"M42D", 1, 60, 1, 1, DIMENSIONS, 4))
        self.assertEqual(artifact[26:30], b"Hips")
        self.assertEqual(artifact[30 + DIMENSIONS * 8 + 8], 3)


if __name__ == "__main__":
    unittest.main()

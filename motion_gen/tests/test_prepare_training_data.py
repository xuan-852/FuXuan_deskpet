import unittest

import numpy as np

from prepare_training_data import check_ankles, frame_velocities, plan_trajectory, validate_manifest
from schema import CORE_BONES


class TrainingDataTests(unittest.TestCase):
    def test_velocity_at_anchor_does_not_read_future_frames(self):
        path = np.array([[0., 0., 0.], [0., 0., .01], [0., 0., .02], [0., 0., .03]])
        yaw = np.zeros(4)
        before = frame_velocities(dict(root_translation=path, root_yaw=yaw))
        path[3] = [1., 0., 4.]
        yaw[3] = .4
        after = frame_velocities(dict(root_translation=path, root_yaw=yaw))
        np.testing.assert_array_equal(before[:3], after[:3])
        np.testing.assert_allclose(before[2], [0., .3, 0.])

    def test_future_control_is_derived_from_current_command(self):
        observed = np.zeros((2, 3))
        idle = plan_trajectory(observed, [0., 0., 0.], 1.5, 3.)
        walk = plan_trajectory(observed, [0., .75, 0.], 1.5, 3.)
        np.testing.assert_array_equal(idle[0], np.tile([0., 0., 0., 1.], 3))
        np.testing.assert_array_equal(walk[0], walk[1])
        self.assertGreater(walk[0, 9], walk[0, 5])

    def test_manifest_needs_idle_and_disallows_take_leakage(self):
        take = dict(name="idling", path="sample.bvh", source_url="https://example.com/sample",
                    license="CC-BY-4.0", attribution="creator", sha256="123",
                    group_id="take-one", layout="100style", split="train", action="idle", intent=[0, 0, 0])
        validate_manifest([take])
        with self.assertRaisesRegex(ValueError, "continuous idle"):
            validate_manifest([dict(take, action="walk")])
        with self.assertRaisesRegex(ValueError, "crosses splits"):
            validate_manifest([take, dict(take, name="held-out-crop", split="validation")])
        with self.assertRaisesRegex(ValueError, "crosses splits"):
            validate_manifest([take, dict(take, name="same-source", split="test", group_id="renamed")])

    def test_ankle_guard_handles_quaternion_sign_but_rejects_flip(self):
        rotations = np.tile([0., 0., 0., 1.], (2, len(CORE_BONES), 1))
        rotations[1] *= -1
        self.assertEqual(check_ankles("walk", rotations, 45.), 0.)
        rotations[1, CORE_BONES.index("RightFoot")] = [1., 0., 0., 0.]
        with self.assertRaisesRegex(ValueError, "right ankle jumps"):
            check_ankles("walk", rotations, 45.)


if __name__ == "__main__":
    unittest.main()

import unittest

import numpy as np

from prepare_training_data import (
    check_ankles, frame_velocities, plan_trajectory, resolve_standing_references, validate_manifest,
)
from schema import CORE_BONES


def idle_take(**overrides):
    return dict(dict(name="idling", path="sample.bvh", source_url="https://example.com/sample",
                     license="CC-BY-4.0", attribution="creator", sha256="123",
                     group_id="take-one", layout="100style", split="train", action="idle",
                     trim_start=0, trim_end=59, intent=[0, 0, 0]), **overrides)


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
        take = idle_take()
        validate_manifest([take])
        with self.assertRaisesRegex(ValueError, "continuous idle"):
            validate_manifest([dict(take, action="walk")])
        with self.assertRaisesRegex(ValueError, "crosses splits"):
            validate_manifest([take, dict(take, name="held-out-crop", split="validation")])
        with self.assertRaisesRegex(ValueError, "crosses splits"):
            validate_manifest([take, dict(take, name="same-source", split="test", group_id="renamed")])

    def test_source_span_is_inclusive_and_disallows_reused_frames(self):
        take = idle_take()
        second = idle_take(name="next", trim_start=60, trim_end=90)
        validate_manifest([second, take])
        with self.assertRaisesRegex(ValueError, "Overlapping source frames"):
            validate_manifest([dict(second, trim_start=59), take])

    def test_held_out_calibration_requires_separate_take_and_matching_group(self):
        training = idle_take()
        held_out = idle_take(name="test", layout="accad", standing_reference="actor-two",
                             split="test", group_id="actor-two", sha256="234")
        calibration = dict(held_out, name="calibration", sha256="345", calibration_only=True)
        references = {"100style": "idling", "actor-two": "calibration"}
        resolved = resolve_standing_references([training, held_out, calibration], references)
        self.assertEqual(resolved, {"idling": training, "test": calibration})
        for invalid in (dict(calibration, group_id="actor-three"), dict(calibration, sha256="234"),
                        dict(calibration, split="train")):
            with self.assertRaisesRegex(ValueError, "same group and split, and a separate take"):
                resolve_standing_references([training, held_out, invalid], references)

    def test_ankle_guard_handles_quaternion_sign_but_rejects_flip(self):
        rotations = np.tile([0., 0., 0., 1.], (2, len(CORE_BONES), 1))
        rotations[1] *= -1
        self.assertEqual(check_ankles("walk", rotations, 45.), 0.)
        rotations[1, CORE_BONES.index("RightFoot")] = [1., 0., 0., 0.]
        with self.assertRaisesRegex(ValueError, "right ankle jumps"):
            check_ankles("walk", rotations, 45.)


if __name__ == "__main__":
    unittest.main()

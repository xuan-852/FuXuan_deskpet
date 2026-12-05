import unittest

import numpy as np
import torch

from schema import HIST_LEN, POSE_DIM
from train_joint_control import DIM, STEPS, JointControl, masked_loss, project_rotations, windows


class JointControlTests(unittest.TestCase):
    def test_model_outputs_both_heads_and_fingers_can_train_body_wrist(self):
        torch.manual_seed(9)
        model = JointControl(np.zeros(DIM), np.ones(DIM), width=16)
        torch.nn.init.normal_(model.fingers[-1].weight, std=.1)
        output = model(torch.randn(2, HIST_LEN, DIM))
        self.assertEqual(output.shape, (2, STEPS, DIM))
        output[..., POSE_DIM:].square().mean().backward()
        self.assertGreater(model.body.weight.grad.abs().sum().item(), 0)
        self.assertGreater(model.shared[0].weight.grad.abs().sum().item(), 0)

    def test_unknown_target_has_no_gradient_even_for_missing_numeric_value(self):
        prediction = torch.tensor([1., 5.], requires_grad=True)
        target = torch.tensor([0., float("nan")])
        loss = masked_loss(prediction, target, torch.tensor([True, False]))
        self.assertTrue(torch.isfinite(loss))
        loss.backward()
        self.assertEqual(prediction.grad.tolist(), [1., 0.])

    def test_rotation_feedback_is_a_unit_basis_and_degenerate_axes_hold(self):
        candidate = torch.tensor([[[2., 0., 0., 1., 4., 0., 0., 0., 0., 2., 0., 0.]]])
        neutral = torch.tensor([[[1., 0., 0., 0., 1., 0.]]]).repeat(1, 1, 2)
        torch.testing.assert_close(project_rotations(candidate, neutral), neutral)

    def test_windows_do_not_fabricate_unobserved_finger_history(self):
        count = HIST_LEN + 2 * STEPS
        body = np.zeros((count, POSE_DIM), dtype=np.float32)
        fingers = np.ones((count, DIM - POSE_DIM), dtype=np.float32)
        known = np.ones_like(fingers, dtype=bool)
        known[-STEPS:] = False
        history, _, mask = windows([(body, fingers, known)], 2 * STEPS)
        self.assertEqual(history.shape, (1, HIST_LEN, DIM))
        self.assertFalse(mask[0, -STEPS:, POSE_DIM:].any())
        known[0, 0] = False
        with self.assertRaisesRegex(ValueError, "observed history"):
            windows([(body, fingers, known)], 2 * STEPS)


if __name__ == "__main__":
    unittest.main()

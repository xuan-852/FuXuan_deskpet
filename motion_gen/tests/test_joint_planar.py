import unittest

import torch

from train_joint_control import DIM, STEPS
from train_joint_planar import PLANAR_SCALE, ShoeGeometry, path_of, rollout
from train_joint_turn import YAW_INDEX
from schema import ROT_DIM


class PlanarGoalTests(unittest.TestCase):
    def test_slide_loss_uses_recorded_contacts_and_has_finite_gradient(self):
        shoes = ShoeGeometry()
        recorded = torch.zeros(1, 3, DIM)
        recorded[..., :ROT_DIM] = torch.tensor([1., 0., 0., 0., 1., 0.]).repeat(21)
        feet = shoes.world(recorded)
        recorded[..., ROT_DIM+1] += shoes.floor-feet[..., 1].min()
        recorded[..., YAW_INDEX+1:YAW_INDEX+3] = 1.
        predicted = recorded.clone()
        predicted[..., YAW_INDEX-1] = .3
        predicted[..., YAW_INDEX+1:YAW_INDEX+3] = 0.
        predicted.requires_grad_()
        loss = shoes.support_loss(predicted, recorded)
        loss.backward()
        self.assertGreater(float(loss.detach()), 0.)
        self.assertTrue(torch.isfinite(predicted.grad).all())
        self.assertGreater(float(predicted.grad[..., YAW_INDEX-1].abs().sum()), 0.)

    def test_integration_uses_destination_heading_and_continues_from_origin(self):
        pose = torch.zeros(1, 2, DIM)
        pose[..., YAW_INDEX - 1] = 30
        origin = torch.tensor([[2., 3., torch.pi / 2]])
        expected = torch.tensor([[[3., 3., torch.pi / 2], [4., 3., torch.pi / 2]]])
        torch.testing.assert_close(path_of(pose, origin), expected)

    def test_next_prediction_sees_realized_position_error(self):
        controls = []

        def model(history, control):
            controls.append(control.clone())
            poses = torch.zeros(1, STEPS, DIM)
            poses[..., YAW_INDEX - 1] = 30 / STEPS
            return poses

        pose = rollout(model, torch.zeros(1, 8, DIM), torch.zeros(1, 8, 3), 2)
        torch.testing.assert_close(controls[0], torch.zeros(1, 9))
        torch.testing.assert_close(controls[1][:, -3:], torch.full((1, 3), -1 / PLANAR_SCALE))
        torch.testing.assert_close(path_of(pose)[0, -1, :2], torch.tensor([0., 2.]))

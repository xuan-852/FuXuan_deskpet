import unittest

import torch

from train_joint_control import DIM, STEPS
from train_joint_planar import PLANAR_SCALE, path_of, rollout
from train_joint_turn import YAW_INDEX


class PlanarGoalTests(unittest.TestCase):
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

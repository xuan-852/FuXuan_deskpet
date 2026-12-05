import tempfile
import unittest
from pathlib import Path

import numpy as np
import torch

from schema import HIST_LEN, TARGET_FPS
from train_joint_control import DIM, STEPS, JointControl
from train_joint_turn import (LOOKAHEAD, YAW_INDEX, YAW_SCALE, plan_goal, sampling_weights,
                              turn_rollout, warm_start, yaw_curve)


class JointTurnTests(unittest.TestCase):
    def test_remaining_goal_uses_realized_rotation_without_overwriting_pose(self):
        history = torch.zeros((1, HIST_LEN, DIM))
        initial_goal = torch.tensor([[.5]])
        received = []

        def predict(observed, goal):
            received.append((observed.clone(), goal.clone()))
            step = torch.zeros((1, STEPS, DIM))
            step[..., YAW_INDEX] = 1.5
            return step

        output = turn_rollout(predict, history, initial_goal, 2)
        torch.testing.assert_close(received[0][0], history)
        torch.testing.assert_close(received[0][1], initial_goal / YAW_SCALE)
        actual_chunk_yaw = 1.5 * STEPS / TARGET_FPS
        torch.testing.assert_close(received[1][1], (initial_goal - actual_chunk_yaw) / YAW_SCALE)
        torch.testing.assert_close(received[1][0][:, -STEPS:], output[:, :STEPS])
        torch.testing.assert_close(yaw_curve(output)[:, -1:], torch.tensor([[2 * actual_chunk_yaw]]))

    def test_initializing_turn_condition_preserves_prior_prediction(self):
        torch.manual_seed(22)
        prior = JointControl(np.zeros(DIM), np.ones(DIM))
        torch.nn.init.normal_(prior.body.weight, std=.01)
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "prior.pt"
            torch.save(prior.state_dict(), path)
            model, base = warm_start(path)
        history = torch.randn(3, HIST_LEN, DIM)
        goals = torch.tensor([[-.3], [0.], [.3]])
        torch.testing.assert_close(model(history, goals), base(history), atol=1e-5, rtol=1e-5)

    def test_trajectory_plan_samples_heading_at_each_horizon_and_holds_final_target(self):
        goal = torch.tensor([[.4], [-.4]])
        trajectory = plan_goal(goal, 8)
        torch.testing.assert_close(trajectory[:, LOOKAHEAD[-1] - 1:], goal.expand(-1, 9))
        torch.testing.assert_close(trajectory[0], -trajectory[1])
        seen = []

        def capture(history, relative):
            seen.append(relative)
            return torch.zeros((len(history), STEPS, DIM))

        history = torch.zeros((2, HIST_LEN, DIM))
        turn_rollout(capture, history, trajectory, 8)
        torch.testing.assert_close(seen[0], trajectory[:, [i - 1 for i in LOOKAHEAD]] / YAW_SCALE)
        torch.testing.assert_close(seen[-1], (goal / YAW_SCALE).expand(-1, len(LOOKAHEAD)))

    def test_equal_mass_for_left_quiet_and_right(self):
        traces = torch.deg2rad(torch.tensor([[-16., -20.], [-6., -3.], [0., 0.],
                                            [1., 5.], [12., 20.], [4., 24.]]))
        weights, counts = sampling_weights(traces)
        self.assertEqual(counts, [1, 3, 2])
        torch.testing.assert_close(torch.stack((weights[:1].sum(), weights[1:4].sum(), weights[4:].sum())),
                                   torch.ones(3))


if __name__ == "__main__":
    unittest.main()

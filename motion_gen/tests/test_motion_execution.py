import math
from types import SimpleNamespace
import unittest

import numpy as np
import torch

from audit_export import rollout
from schema import COND_DIM_V2, EXEC_LEN, FUT_LEN, HIST_LEN, NUM_BONES, POSE_DIM, ROT_DIM, rot6d_to_matrix
from stabilize_export import MAX_JOINT_STEP_DEG, MotionExecution, rotation_columns


class MotionExecutionTests(unittest.TestCase):
    def setUp(self):
        identity = torch.tensor([1., 0., 0., 0., 1., 0.]).repeat(NUM_BONES)
        self.history = torch.zeros(1, HIST_LEN, POSE_DIM)
        self.predicted = torch.zeros(1, FUT_LEN, POSE_DIM)
        self.history[..., :ROT_DIM] = identity
        self.predicted[..., :ROT_DIM] = identity
        self.history[..., 127] = .28
        self.predicted[..., 127] = .12
        self.predicted[..., 129:] = torch.tensor([.12, .23, .40, .25, .75])
        self.condition = torch.zeros(1, COND_DIM_V2)
        self.condition[:, 3:12:4] = 1.
        self.condition[:, 12] = 1.
        self.execute = MotionExecution(.28)

    def test_still_cue_preserves_standing_weight_motion_without_root_drift(self):
        self.predicted[..., 126] = torch.linspace(0, .012, FUT_LEN)
        pose = self.execute(self.predicted, self.history, self.condition)
        torch.testing.assert_close(pose[..., 129:132], torch.zeros_like(pose[..., 129:132]))
        torch.testing.assert_close(pose[..., 126], self.predicted[..., 126])
        self.assertGreaterEqual(float(pose[..., 127].min()), .2619)
        torch.testing.assert_close(pose[..., 132:], self.predicted[..., 132:])

    def test_turn_walk_and_sit_keep_the_requested_degrees_of_freedom(self):
        self.condition[:, 10] = math.sin(.18)
        self.condition[:, 11] = math.cos(.18)
        turn = self.execute(self.predicted, self.history, self.condition)
        torch.testing.assert_close(turn[..., 129:131], torch.zeros_like(turn[..., 129:131]))
        torch.testing.assert_close(turn[..., 131], self.predicted[..., 131])
        self.condition[:, 9] = .072
        walk = self.execute(self.predicted, self.history, self.condition)
        torch.testing.assert_close(walk[..., 129:132], self.predicted[..., 129:132])
        self.condition[:, 9:11] = 0.
        self.condition[:, 11] = 1.
        self.condition[:, 12] = .45
        sit = self.execute(self.predicted, self.history, self.condition)
        torch.testing.assert_close(sit[:, -1, 127], self.predicted[:, -1, 127])
        torch.testing.assert_close(sit[..., 129:132], torch.zeros_like(sit[..., 129:132]))

    def test_large_rotation_uses_short_arc_after_a_chunk_boundary(self):
        theta = math.radians(150) / 2
        proposed = rotation_columns(torch.tensor([math.cos(theta), 0., math.sin(theta), 0.]))
        self.predicted[..., :6] = proposed
        result = self.execute(self.predicted, self.history, self.condition)
        all_rows = torch.cat((self.history[0, -1:, :6], result[0, :, :6]))
        matrices = rot6d_to_matrix(all_rows.numpy())
        cosine = (np.sum(matrices[1:] * matrices[:-1], axis=(1, 2)) - 1) / 2
        self.assertLessEqual(float(np.degrees(np.arccos(np.clip(cosine, -1, 1))).max()), MAX_JOINT_STEP_DEG + .01)
        torch.testing.assert_close(result[0, -1, :6], proposed, atol=.001, rtol=.001)

    def test_presented_pose_anchors_the_next_chunk_without_changing_model_feedback(self):
        calls = []

        class Session:
            def get_inputs(self):
                return [SimpleNamespace(name='cond', shape=(1, COND_DIM_V2)),
                        SimpleNamespace(name='previous_display', shape=(1, 1, POSE_DIM))]

            def run(self, names, tensors):
                calls.append(tensors)
                raw = np.zeros((1, FUT_LEN, POSE_DIM), dtype=np.float32)
                raw[..., 130] = .36
                presented = raw.copy()
                presented[..., 130] = 0.
                presented[..., 127] = .31
                return [raw, presented]

        result = rollout(Session(), self.history.numpy(), np.zeros((2 * EXEC_LEN, 3)), 600, 'model', [])
        np.testing.assert_allclose(calls[1]['hist_raw'][..., 130], .36)
        np.testing.assert_allclose(calls[1]['previous_display'][0, 0, 127], .31)
        np.testing.assert_allclose(result[:, 130], 0.)


if __name__ == '__main__':
    unittest.main()

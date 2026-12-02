import unittest

import numpy as np
import torch

from collect_daily_transitions import label
from audit_export import gated_repetition, rollout
from compare_audits import METRICS, compare
from train import SplitMotionDataset, checkpoint_rank, cumulative_root_loss, integrated_root
from schema import EXEC_LEN, FUT_LEN, HIST_LEN, POSE_DIM, TARGET_FPS


def clip(speed, heading=None, arm_degrees=0, hip_shift=0):
    n = len(speed)
    heading = np.zeros(n) if heading is None else np.radians(heading)
    angle = np.radians(np.linspace(0, arm_degrees, n)) / 2
    bones = ['Hips', 'LeftUpperArm', 'RightUpperArm', 'LeftLowerArm', 'RightLowerArm']
    quaternions = np.zeros((n, len(bones), 4))
    quaternions[..., 3] = 1
    quaternions[:, 1, 0] = np.sin(angle)
    quaternions[:, 1, 3] = np.cos(angle)
    velocity = np.column_stack((speed * np.sin(heading), np.zeros(n), speed * np.cos(heading)))
    hips = np.zeros((n, 3))
    hips[:, 0] = np.linspace(0, hip_shift, n)
    return dict(root_translation=np.cumsum(velocity / 30, axis=0), root_yaw=heading,
                human_names=bones, local_quaternions=quaternions, hips_position=hips)


class DailyTransitionTests(unittest.TestCase):
    def test_stop_requires_approach_and_settled_tail(self):
        walk = np.full(72, .36)
        stop = np.r_[walk[:24], np.linspace(.36, 0, 24), np.zeros(24)]
        self.assertEqual(label(clip(stop), 'stop')[:2], ('stop', 'recorded_walk_to_stand'))
        self.assertIsNone(label(clip(walk), 'stop'))
        self.assertIsNone(label(clip(np.zeros(72)), 'stop'))

    def test_turn_requires_steady_final_heading(self):
        speed = np.full(72, .36)
        turning = np.linspace(0, 45, 72)
        settled = np.r_[np.linspace(0, 45, 48), np.full(24, 45.)]
        self.assertEqual(label(clip(speed, settled), 'turn')[:2],
                         ('turn_right', 'slow_turn_to_steady_heading'))
        self.assertIsNone(label(clip(speed, turning), 'turn'))

    def test_standing_motion_requires_measurable_but_bounded_motion(self):
        stationary = np.zeros(72)
        self.assertEqual(label(clip(stationary, arm_degrees=12), 'gesture')[1], 'low_amplitude_gesture')
        self.assertEqual(label(clip(stationary, hip_shift=.015), 'shift')[1], 'standing_weight_shift')
        self.assertIsNone(label(clip(stationary, arm_degrees=45), 'gesture'))
        self.assertIsNone(label(clip(stationary, arm_degrees=2), 'gesture'))
        self.assertIsNone(label(clip(stationary), 'shift'))

    def test_comparison_requires_matching_histories_and_seeds(self):
        before = {scenario: [dict(history_offset=8, seed=600, **dict.fromkeys(metrics, 2.))]
                  for scenario, metrics in METRICS.items()}
        after = {scenario: [dict(history_offset=8, seed=600, **dict.fromkeys(metrics, 1.))]
                 for scenario, metrics in METRICS.items()}
        result = compare(before, after)
        self.assertEqual(result['idle']['peak_displacement_m']['improved_cases'], 1)
        after['idle'][0]['seed'] = 601
        with self.assertRaisesRegex(ValueError, 'identical histories and seeds'):
            compare(before, after)

    def test_checkpoint_selection_rejects_compensating_for_a_failed_gate(self):
        passing = dict(score=8., passed_gates=True, gate_ratios={'drift': .9, 'heading': .8, 'stop': .9})
        drifting = dict(score=.2, passed_gates=False, gate_ratios={'drift': 3., 'heading': .1, 'stop': .1})
        stopping_late = dict(score=.3, passed_gates=False, gate_ratios={'drift': .4, 'heading': .5, 'stop': 1.4})
        self.assertLess(checkpoint_rank(passing, .03), checkpoint_rank(stopping_late, .03))
        self.assertLess(checkpoint_rank(stopping_late, .03), checkpoint_rank(drifting, .03))

    def test_rollout_windows_stay_inside_recording(self):
        poses = np.zeros((64, POSE_DIM), dtype=np.float32)
        source = dict(poses=poses, conds=np.zeros((64, 12), dtype=np.float32),
                      pose_mean=np.zeros(POSE_DIM), pose_std=np.ones(POSE_DIM),
                      clip_splits=['train', 'train'], clip_actions=['idle', 'walk'],
                      clip_bounds=[[0, 30], [30, 64]])
        baseline = SplitMotionDataset(source, 'train')
        rollout = SplitMotionDataset(source, 'train', include_rollout_indices=True)
        self.assertEqual(rollout.windows, baseline.windows)
        self.assertEqual([rollout[i][3] for i in range(len(rollout)) if rollout[i][3] >= 0], [30, 31, 32])

    def test_longer_rollout_preserves_base_windows_and_clip_boundaries(self):
        poses = np.zeros((112, POSE_DIM), dtype=np.float32)
        source = dict(poses=poses, conds=np.zeros((112, 12), dtype=np.float32),
                      pose_mean=np.zeros(POSE_DIM), pose_std=np.ones(POSE_DIM),
                      clip_splits=['train', 'train'], clip_actions=['idle', 'walk'],
                      clip_bounds=[[0, 55], [55, 112]])
        baseline = SplitMotionDataset(source, 'train', include_rollout_indices=True)
        longer = SplitMotionDataset(source, 'train', include_rollout_indices=True, rollout_frames=6 * EXEC_LEN)
        self.assertEqual(baseline.windows, longer.windows)
        self.assertEqual(baseline.window_actions, longer.window_actions)
        self.assertEqual([longer[i][3] for i in range(len(longer)) if longer[i][3] >= 0], [55, 56])

    def test_repetition_excludes_unstable_rollouts(self):
        limits = {'peak_displacement_m': .6}
        unstable = dict(peak_displacement_m=.6, near_repeat_windows=0, measured_windows=60)
        stable = dict(peak_displacement_m=.4, near_repeat_windows=15, measured_windows=60)
        result = gated_repetition([unstable, stable], limits)
        self.assertEqual(result['passing_cases'], 1)
        self.assertEqual(result['cases_with_repeats'], 1)
        self.assertEqual(result['repeat_fraction'], .25)
        self.assertIsNone(gated_repetition([unstable], limits)['repeat_fraction'])

    def test_yaw_feedback_band_only_changes_next_input_yaw(self):
        class Session:
            def run(self, outputs, inputs):
                future = np.zeros((1, FUT_LEN, POSE_DIM), dtype=np.float32)
                future[:, :, 129:132] = [.2, .3, 2.]
                return [future]

        trace = []
        sequence = rollout(Session(), np.zeros((1, HIST_LEN, POSE_DIM), dtype=np.float32),
                           np.zeros((2 * EXEC_LEN, 3)), 600, "model", [], trace, yaw_feedback_band=.15)
        np.testing.assert_allclose(sequence[:, 129:132], np.tile([.2, .3, 2.], (2 * EXEC_LEN, 1)))
        feedback = np.asarray(trace[1]['input_root'])
        np.testing.assert_allclose(feedback[:, :2], np.tile([.2, .3], (HIST_LEN, 1)))
        np.testing.assert_allclose(feedback[:, 2], .15)

    def test_heading_gain_corrects_straight_planning_without_changing_scoring_targets(self):
        class Session:
            def run(self, outputs, inputs):
                future = np.zeros((1, FUT_LEN, POSE_DIM), dtype=np.float32)
                future[:, :, 131] = -.4
                return [future]

        targets = np.repeat([[0., .36, 0.], [0., .36, -.5], [0., 0., 0.]], EXEC_LEN, axis=0)
        targets = np.concatenate((targets[:EXEC_LEN], targets))
        trace = []
        sequence = rollout(Session(), np.zeros((1, HIST_LEN, POSE_DIM), dtype=np.float32),
                           targets, 600, "model", [], trace, yaw_feedback_band=.15, heading_gain=.25)
        self.assertAlmostEqual(trace[1]['planned_yaw_rate'], .25 * .4 * EXEC_LEN / TARGET_FPS)
        self.assertEqual(trace[1]['command'][2], 0.)
        self.assertEqual(trace[2]['planned_yaw_rate'], -.5)
        self.assertEqual(trace[3]['planned_yaw_rate'], 0.)
        np.testing.assert_allclose(sequence[:, 131], -.4)

    def test_cumulative_root_loss_uses_generated_history_and_backpropagates(self):
        velocity = torch.tensor([[[0., 1., TARGET_FPS * np.pi / 2], [0., 1., 0.]]])
        integrated = integrated_root(velocity)
        torch.testing.assert_close(integrated[0, 1, 0] - integrated[0, 0, 0], torch.tensor(1. / TARGET_FPS))
        torch.testing.assert_close(integrated[0, 1, 2], torch.tensor(np.pi / 2, dtype=torch.float32))

        root_bias = torch.nn.Parameter(torch.tensor([0., .3, .2]))
        seen = []

        def sampler(history, condition, noise):
            seen.append(history[:, -1, 129:132])
            root = (seen[-1] + root_bias)[:, None].expand(-1, FUT_LEN, -1)
            return torch.cat((noise[:, :, :129] * 0, root, noise[:, :, 132:] * 0), dim=-1)

        for blocks in (3, 6):
            with self.subTest(blocks=blocks):
                seen.clear()
                root_bias.grad = None
                loss = cumulative_root_loss(sampler, torch.zeros((1, HIST_LEN, POSE_DIM)),
                                            torch.zeros((1, blocks, 12)), torch.zeros((1, blocks * EXEC_LEN, 3)),
                                            torch.Generator().manual_seed(7))
                self.assertEqual(len(seen), blocks)
                for block, history in enumerate(seen):
                    torch.testing.assert_close(history[0], block * root_bias)
                feedback_gradient = torch.autograd.grad(seen[-1].sum(), root_bias, retain_graph=True)[0]
                torch.testing.assert_close(feedback_gradient, torch.full_like(root_bias, blocks - 1))
                loss.backward()
                self.assertGreater(root_bias.grad[1].item(), 0)
                self.assertGreater(root_bias.grad[2].item(), 0)

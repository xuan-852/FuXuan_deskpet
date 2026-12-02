"""Unit tests for FuXuan-CFM v2 (18-dim local-trajectory-daily-v2) & CMU BVH layout."""
from __future__ import annotations

import pathlib
import sys
import unittest

import numpy as np
import torch

ROOT = pathlib.Path(__file__).resolve().parents[1]
PIPELINE_SCRIPTS = ROOT.parent / "tools/motion_pipeline/scripts"
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(PIPELINE_SCRIPTS))

from clean import default_source_scale  # noqa: E402
from model import FuXuanCFM, FuXuanCFMSampler  # noqa: E402
from schema import (  # noqa: E402
    COND_DIM, COND_DIM_V2, CONDITION_SCHEMA_V2, DAILY_COND_DIM,
    FUT_LEN, HIST_LEN, NUM_BONES, POSE_DIM, ROT_DIM,
    compute_daily_condition_features, quat_to_rot6d,
)
from train import make_planned_cond  # noqa: E402


class V2DailySchemaTests(unittest.TestCase):
    def _make_identity_poses(self, frames: int, hips_y: float = 0.85) -> np.ndarray:
        poses = np.zeros((frames, POSE_DIM), dtype=np.float32)
        q_id = np.zeros((frames, NUM_BONES, 4), dtype=np.float32)
        q_id[..., 3] = 1.0
        poses[:, :ROT_DIM] = quat_to_rot6d(q_id).reshape(frames, ROT_DIM)
        poses[:, ROT_DIM + 1] = hips_y
        poses[:, -2:] = 1.0
        return poses

    def test_daily_condition_features_shapes_bounds_and_semantics(self) -> None:
        standing = self._make_identity_poses(40, hips_y=0.28)
        sitting = self._make_identity_poses(40, hips_y=0.01)

        f_stand = compute_daily_condition_features(standing, standing_hips_y=0.28, poise_grace=1.0)
        f_sit = compute_daily_condition_features(sitting, standing_hips_y=0.28, poise_grace=0.0)

        self.assertEqual(f_stand.shape, (40, DAILY_COND_DIM))
        self.assertTrue(np.isfinite(f_stand).all())
        self.assertTrue(np.isfinite(f_sit).all())
        # Pelvis height ratio reflects stand (~1.0) vs sit (~0.46)
        self.assertAlmostEqual(float(f_stand[0, 0]), 1.0, places=3)
        self.assertLess(float(f_sit[0, 0]), 0.55)
        # Quiet standing has near-zero upper-body activity
        self.assertLess(float(f_stand[0, 1]), 1e-3)
        # Identity T-pose arms are raised/open (~1.0)
        self.assertGreater(float(f_stand[0, 2]), 0.9)
        # Poise grace passthrough
        self.assertAlmostEqual(float(f_stand[0, 5]), 1.0, places=5)
        self.assertAlmostEqual(float(f_sit[0, 5]), 0.0, places=5)

    def test_v2_model_and_sampler_18dim_forward(self) -> None:
        self.assertEqual(COND_DIM_V2, 18)
        self.assertEqual(CONDITION_SCHEMA_V2, "local-trajectory-daily-v2")
        cond_np = make_planned_cond(0.0, 0.36, 0.0, cond_dim=COND_DIM_V2)
        self.assertEqual(cond_np.shape, (COND_DIM_V2,))
        self.assertTrue(np.isfinite(cond_np).all())

        model = FuXuanCFM(pose_dim=POSE_DIM, cond_dim=COND_DIM_V2, d_model=64, nhead=4, num_layers=2, ffn_dim=128)
        mean = torch.zeros(POSE_DIM)
        std = torch.ones(POSE_DIM)
        sampler = FuXuanCFMSampler(model, mean, std, steps=2).eval()

        hist = torch.zeros((2, HIST_LEN, POSE_DIM))
        cond = torch.from_numpy(cond_np[None, :]).repeat(2, 1)
        noise = torch.randn((2, FUT_LEN, POSE_DIM))
        with torch.no_grad():
            out = sampler(hist, cond, noise)
        self.assertEqual(tuple(out.shape), (2, FUT_LEN, POSE_DIM))
        self.assertTrue(torch.isfinite(out).all())
        self.assertGreaterEqual(float(out[..., -2:].min()), 0.0)
        self.assertLessEqual(float(out[..., -2:].max()), 1.0)

    def test_cmu_default_scale(self) -> None:
        self.assertAlmostEqual(default_source_scale("cmu"), 0.056444, places=5)
        self.assertAlmostEqual(default_source_scale("100style"), 0.01, places=5)
        self.assertEqual(COND_DIM, 12)


if __name__ == "__main__":
    unittest.main()

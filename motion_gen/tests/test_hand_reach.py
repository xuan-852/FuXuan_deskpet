import sys
from pathlib import Path
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from train_hand_reach import PROGRESS, basis, fit, reach_windows


class HandReachTests(unittest.TestCase):
    def test_curve_basis_has_zero_offset_and_slope_at_both_ends(self):
        curve = basis(np.array([0., .001, .999, 1.]))
        np.testing.assert_allclose(curve[[0, 3]], 0.)
        self.assertLess(np.abs(curve[[1, 2]]).max(), .00002)

    def test_fit_recovers_curve_shape_and_stores_nonzero_variation(self):
        shape = basis(PROGRESS)
        rows = []
        for i in range(12):
            sign = 1 if i % 2 == 0 else -1
            coeff = np.array([[0., .18 + .025 * sign, .06], [0., -.07, .013 * sign]])
            rows.append((str(i), np.array([1., 0., 0.]), shape @ coeff))
        regression, modes = fit(rows)
        mean = (np.array([1., 1., 0., 0.]) @ regression).reshape(2, 3)
        np.testing.assert_allclose(mean, [[0., .18, .06], [0., -.07, 0.]], atol=1e-7)
        self.assertGreater(np.linalg.norm(modes[0]), .01)

    def test_windows_use_relative_travel_and_reject_static_data(self):
        progress = np.linspace(0, 1, 33)
        path = np.column_stack((progress * .25, .04 * np.sin(np.pi * progress), progress * 0))
        windows = reach_windows(path)
        self.assertGreater(len(windows), 0)
        self.assertEqual(reach_windows(path * .02), [])
        for direction, curve in windows:
            np.testing.assert_allclose(curve[[0, -1]], 0.)
            np.testing.assert_allclose(curve @ direction, 0., atol=1e-8)

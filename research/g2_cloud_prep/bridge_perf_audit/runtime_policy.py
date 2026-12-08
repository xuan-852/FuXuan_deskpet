"""Runtime policy loading for legacy 29-axis and versioned Arm41 archives."""
from pathlib import Path

import numpy as np
from cloud_env.train_l2_ppo import NumpyPolicy
from numpy_arm41 import Arm41Policy

LEGACY_POLICY = (Path(__file__).resolve().parents[1] /
                 "l2_run02_pilot/outputs/cloud_200k/best_policy.npz")


def load_policy(path=None):
    path = Path(path) if path is not None else LEGACY_POLICY
    with np.load(path, allow_pickle=False) as data:
        kind = data["format"].item()
        if kind == 1:
            return NumpyPolicy(data), 29
    if kind == "arm41-deterministic-v1":
        return Arm41Policy(path), 41
    if kind == "arm41-motion-r2-numpy-v1":
        from arm41_motion_v1.r2_numpy import MotionR2Policy
        return MotionR2Policy(path), 41
    raise ValueError(f"Unsupported policy format {kind!r}")


def write_action(destination, predicted):
    values = np.asarray(predicted)
    if values.shape == (41,):
        destination[:] = values
    elif values.shape == (29,):
        destination[:29] = values
        destination[29:] = 0.
    else:
        raise ValueError(f"Expected a 29- or 41-axis policy action, got {values.shape}")

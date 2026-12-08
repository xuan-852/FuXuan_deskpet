"""Only this research entry uses the extended action contract."""
from dataclasses import replace

import numpy as np

from cloud_env.env import WindowLedgeEnv

LEGACY_DIM = WindowLedgeEnv.action_shape[0]
ARM_JOINTS = tuple(f"{side}_{part}_{axis}" for side in ("L", "R")
                   for part in ("Shoulder", "Elbow") for axis in "xyz")
# Added authority layers on top of legacy residuals. A zero added action
# preserves the old scales even if the old left shoulder/elbow actions are nonzero.
ARM_SCALE = np.tile([1.20, 1.20, .55, .80, .90, .65], 2)


class ArmEnv(WindowLedgeEnv):
    action_shape = (LEGACY_DIM + len(ARM_JOINTS),)
    action_low = WindowLedgeEnv.action_low + (-1.,) * len(ARM_JOINTS)
    action_high = WindowLedgeEnv.action_high + (1.,) * len(ARM_JOINTS)

    def reset(self, **kwargs):
        options = kwargs.get("options") or {}
        if options.get("task", "support") not in ("support", "disturbance"):
            raise ValueError("This experiment supports steady support and pulse only")
        if float(options.get("velocity_scale", 1.)) != 1.:
            raise ValueError("High initial velocity is outside this experiment")
        kwargs["options"] = {"velocity_scale": 1., **options}
        obs, info = super().reset(**kwargs)
        joints = [self.model.joint(name) for name in ARM_JOINTS]
        self.arm_ids = np.array([joint.qposadr[0] for joint in joints])
        self.arm_limits = np.array([joint.range for joint in joints]).T
        return obs, info

    def _observation(self):
        obs = super()._observation()
        # The 180k actor continues to see the same 199 coordinates. Preserve
        # the original previous-action slice and event flag offsets.
        extra = len(ARM_JOINTS)
        if self.legacy_observation:
            return obs[:-extra]
        return np.concatenate((obs[:-(extra + 1)], obs[-1:]))

    def _targets(self, action):
        config = super()._targets(action[:LEGACY_DIM])
        extra = action[LEGACY_DIM:]
        if not np.any(extra):
            return config
        reference = np.asarray(config.reference).copy()
        reference[self.arm_ids] = np.clip(reference[self.arm_ids] + ARM_SCALE * extra, *self.arm_limits)
        return replace(config, reference=tuple(reference))

    def step(self, action):
        old = self._prev_action.copy()
        obs, reward, terminated, truncated, info = super().step(action)
        delta = self._prev_action - old
        # Undo the base-class mean over the expanded space. Preserve the
        # historical penalty for the old channels, with a separate arm term.
        reward += .05 * (np.mean(delta**2) - np.mean(delta[:LEGACY_DIM]**2)
                         - np.mean(delta[LEGACY_DIM:]**2))
        return obs, float(reward), terminated, truncated, info

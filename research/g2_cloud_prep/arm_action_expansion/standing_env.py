"""Independent standing with a measured-contact preparation phase."""
from dataclasses import replace
import json
from pathlib import Path

import mujoco as mj
import numpy as np

from arm_env import ARM_JOINTS, ARM_SCALE, LEGACY_DIM, ArmEnv
from cloud_env import physics, tasks
from course import pose_bonus

POSE = json.loads(Path(__file__).with_name("arm_pose.json").read_text(encoding="utf-8"))
ARM_TARGET = np.array([POSE["geometric_retarget"]["joint_targets_rad"][name] for name in ARM_JOINTS])
STANDING_QP = dict(qp_w_fn=1., qp_w_ft=2.)
PREPARE_FRAMES = 125


def angles(model, data):
    axes = data.body("Chest").xmat.reshape(3, 3)
    result = []
    for sign, side in ((1., "L"), (-1., "R")):
        pts = [data.body(f"{side}_{joint}").xpos for joint in ("Shoulder", "Elbow", "Wrist")]
        rays = np.diff(pts, axis=0) @ axes
        upper, lower = rays / np.linalg.norm(rays, axis=1, keepdims=True)
        result.extend(np.degrees([np.arctan2(sign * upper[1], -upper[2]),
                                 np.arccos(np.clip(-upper[2], -1., 1.)),
                                 np.arccos(np.clip(upper @ lower, -1., 1.))]))
    return result


class StandingArmEnv(ArmEnv):
    def reset(self, **kwargs):
        options = dict(kwargs.get("options") or {})
        self.independent = bool(options.pop("independent_stand", False))
        kwargs["options"] = options
        obs, info = super().reset(**kwargs)
        if not self.independent:
            return obs, info

        # Resolve physical pose through legal actions before instantiating the
        # independent scene. From the first actuator step onward, use dynamics.
        start_action = np.zeros(self.action_shape)
        start_action[0] = 1.
        unstyled = np.asarray(self._targets(start_action).reference)
        start_action[LEGACY_DIM:] = (ARM_TARGET - unstyled[self.arm_ids]) / ARM_SCALE
        if np.any(np.abs(start_action[LEGACY_DIM:]) > 1.):
            raise RuntimeError("Standing reference no longer fits legal arm actions")
        standing = self._targets(start_action)

        self.rig = tasks.withdrawn_rig(self.source, self.rig)
        self.model = self.rig.model
        self.data = mj.MjData(self.model)
        self.probe = mj.MjData(self.model)
        self.data.qpos[:] = standing.reference
        seed = self.perturbation_seed
        if seed != 101:
            self.data.qvel[6:] = np.random.default_rng(seed).normal(0., .007, self.model.nv - 6)
        pelvis = self.model.body("Pelvis").id
        mj.mj_forward(self.model, self.data)
        com = self.data.subtree_com[pelvis].copy()
        rotation = self.data.xmat[pelvis].reshape(3, 3)
        self.config = replace(standing, com_target=tuple(com),
                              pelvis_rotation_target=tuple(map(tuple, rotation)), **STANDING_QP)
        self._withdrawn = True  # Existing 199-value flag denotes feet-only support.
        self._posture = np.asarray(self.config.reference)
        self._standing_reference = self._posture.copy()
        self._standing_com = com
        self._lean_quat = self._upright_quat = self._posture[3:7]
        self._foot_origins = np.array([self.data.body(side + "_Ankle").xpos.copy()
                                       for side in ("L", "R")])

        warm = []
        for index in range(PREPARE_FRAMES):
            row = self._frame(self.data, self.config, index - PREPARE_FRAMES)
            if row["fallen"]:
                raise RuntimeError("Fell during independent standing preparation")
            warm.append(row)
            mj.mj_step(self.model, self.data)
        if not all(tasks.recovery_ok(row) for row in warm[-20:]):
            raise RuntimeError("Independent stance did not settle on measured dual-foot contact")
        self.data.time = 0.
        info = self._frame(self.probe_after_copy(), self.config, 0)
        info.update(task=self.episode.task, independent_stand=True,
                    preparation_no_contact=sum(row["qp_failure"] == "no_measured_loaded_contacts" for row in warm),
                    preparation_other_qp_failures=sum(not row["qp_success"]
                        and row["qp_failure"] != "no_measured_loaded_contacts" for row in warm),
                    preparation_peak_tau_nm=max(row["peak_tau"] for row in warm))
        return self._observation(), info

    def probe_after_copy(self):
        self._copy_to_probe()
        return self.probe

    def step(self, action):
        obs, reward, terminated, truncated, info = super().step(action)
        if self.independent:
            style = angles(self.model, self.probe)
            bonus = pose_bonus(info, style, POSE["source_metrics_deg"])
            info.update(pose_bonus=bonus, angles_deg=list(map(float, style)), independent_stand=True)
            reward += bonus
        return obs, reward, terminated, truncated, info

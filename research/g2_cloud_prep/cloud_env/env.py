"""Gym-style, headless residual control on the measured G1 terrain set."""

from dataclasses import replace
import math

import mujoco as mj
import numpy as np

from . import frozen_ik, frozen_scene as scene, physics, tasks, terrain

JOINTS = ("Torso_x", "Chest_x", "L_Hip_x", "R_Hip_x", "L_Shoulder_x", "L_Elbow_y",
          "L_Hip_y", "L_Knee_y", "L_Ankle_x", "L_Ankle_y",
          "R_Hip_y", "R_Knee_y", "R_Ankle_x", "R_Ankle_y")
JOINT_SCALE_RAD = np.array([.30, .30, .65, .65, .30, .30, .50, .70, .60, .45, .50, .70, .60, .45])
COM_SCALE_M = np.array([.30, .35, .15])
PELVIS_SCALE_RAD = .65
FOOT_SCALE_M = np.array([.25, .50, .18])
STEPS = 1500


class WindowLedgeEnv:
    """A 2 ms joint-target residual environment with a 3 s default horizon."""

    metadata = {"render_modes": []}
    action_shape = (15 + len(JOINTS),)
    action_low = (0.,) + (-1.,) * (action_shape[0] - 3) + (0., 0.)
    action_high = (1.,) * action_shape[0]
    legacy_observation_shape = (162 + 2 + 1 + 3 + 1 + action_shape[0],)
    observation_shape = (legacy_observation_shape[0] + 1,)

    def __init__(self, mode="A", *, frame_skip=10, diagnostics=False, legacy_observation=False,
                 warning_lead_s=tasks.DEFAULT_WARNING_LEAD_S):
        if mode not in ("A", "B"):
            raise ValueError("mode must be A (HiGHS QP) or B (joint PD)")
        self.mode = mode
        if isinstance(frame_skip, bool) or not isinstance(frame_skip, int) or not 1 <= frame_skip <= STEPS:
            raise ValueError("frame_skip must be an integer in [1, 1500]")
        self.frame_skip = frame_skip
        self.diagnostics = diagnostics
        self.legacy_observation = legacy_observation
        self.warning_lead_s = warning_lead_s
        if legacy_observation:
            self.observation_shape = self.legacy_observation_shape
        self.source, self.calibration = terrain.load_assets()
        self.references = {tuple(point["terrain_mm"]): point for point in self.calibration["safe_points"]}
        self._anchor = None
        self._refs = {}
        self._rng = np.random.default_rng()
        self._done = True

    def _reference(self, point):
        if point in self._refs:
            return self._refs[point]
        calibrated = self.references[point]
        if point == terrain.BASELINE:
            ref = calibrated["reference"]
        else:
            if self._anchor is None:
                self._anchor = physics.anchor(self.source)
            q0, feet, palm_x = self._anchor
            params = calibrated["ik"]
            palm = [palm_x, self.rig.pad_position[1] + params["palm_y_offset_m"]]
            q, info = frozen_ik.solve_same_branch_ik(self.rig, q0, *feet, palm, **params["kwargs"])
            if info["pos_err_mm"] >= .5:
                raise RuntimeError(f"Reset IK failed position gate for terrain {point}")
            data = mj.MjData(self.rig.model)
            data.qpos[:] = q
            mj.mj_forward(self.rig.model, data)
            ref = dict(q_eq=q.tolist(), pelvis_quat_eq=q[3:7].tolist(),
                       com_eq_m=data.subtree_com[self.rig.model.body("Pelvis").id].tolist())
            for key, value in ref.items():
                if not np.allclose(value, calibrated["reference"][key], rtol=0., atol=1e-8):
                    raise RuntimeError(f"Reset IK differs from calibrated {key} for terrain {point}")
        self._refs[point] = ref
        return ref

    def reset(self, *, seed=None, options=None):
        self._done = True
        options = {"warning_lead_s": self.warning_lead_s, **(options or {})}
        if seed is not None:
            self._rng = np.random.default_rng(seed)
        self.episode = tasks.sample_episode(self._rng, options, scene.DT, STEPS)
        point = options.get("terrain_mm")
        if point is None:
            point = terrain.sample(self.calibration, seed=self._rng)[0]
        else:
            point = tuple(point)
        if point not in self.references:
            raise ValueError(f"Terrain {point} is outside the measured safe envelope")
        perturbation = options.get("perturbation_seed")
        if perturbation is None:
            # Keep the default reset distribution inside the two measured
            # velocity-perturbation fixtures. Explicit seeds allow experiments.
            perturbation = int(self._rng.choice(self.calibration["perturbation_seeds"]))
        self.point = point
        self.perturbation_seed = perturbation
        self.rig = terrain.build_rig(self.source, point, perturbation)
        self.model = self.rig.model
        self.context = physics.warm_context(self.rig)
        _, shared, self.bodies, _ = self.context
        self.config = physics.config_for(self.context, self._reference(point))
        if self.episode.task != "support":
            self.config = replace(self.config, qp_iteration_limit=1500)
        self.data = mj.MjData(self.model)
        self.probe = mj.MjData(self.model)
        scene.restore_state(self.data, shared)
        self.data.qvel[1] *= self.episode.velocity_scale
        self._standing_reference = self.rig.reference.copy()
        self._copy_to_probe()
        mj.mj_forward(self.model, self.probe)
        self._foot_origins = np.array([self.probe.body(f"{side}_Ankle").xpos.copy()
                                       for side in ("L", "R")])
        foot_ids = [scene.body_geom(self.model, f"{side}_Ankle") for side in ("L", "R")]
        support_center = self.probe.geom_xpos[foot_ids, :2].mean(axis=0)
        self.probe.qpos[:] = self._standing_reference
        mj.mj_forward(self.model, self.probe)
        translation = support_center - self.probe.geom_xpos[foot_ids, :2].mean(axis=0)
        self._standing_reference[:2] += translation
        self.probe.qpos[:] = self._standing_reference
        mj.mj_forward(self.model, self.probe)
        self._standing_com = self.probe.subtree_com[self.model.body("Pelvis").id].copy()
        self._rotation = np.asarray(self.config.pelvis_rotation_target)
        base_quat = np.empty(4)
        mj.mju_mat2Quat(base_quat, self._rotation.ravel())
        self._lean_quat = base_quat
        self._upright_quat = self._standing_reference[3:7]
        self._posture = np.asarray(self.config.reference)
        self._lowered = (tasks.withdrawn_rig(self.source, self.rig)
                         if self.episode.withdrawal_frame is not None else None)
        self._withdrawn = False
        self._prev_action = np.zeros(self.action_shape)
        joints = [self.model.joint(name) for name in JOINTS]
        self._qids = np.array([joint.qposadr[0] for joint in joints])
        self._limits = np.array([joint.range for joint in joints])
        self._index = 0
        # An initial, disposable zero-action diagnostic leaves frame 0
        # untouched for the caller's first actual action.
        self._copy_to_probe()
        initial = self._frame(self.probe, self.config, 0)
        initial.update(task=self.episode.task, withdrawal_frame=self.episode.withdrawal_frame,
                       warning_lead_s=self.episode.warning_lead_s,
                       withdrawal_warning=self._warning_active(),
                       velocity_scale=self.episode.velocity_scale, pulse_y_n=self.episode.pulse_y_n,
                       pulse_start_frame=self.episode.pulse_start,
                       pulse_duration_frames=self.episode.pulse_steps)
        obs = self._observation()
        self._done = False
        return obs, initial

    def _copy_to_probe(self):
        scene.restore_state(self.probe, scene.state_snapshot(self.data))
        self.probe.xfrc_applied[:] = self.data.xfrc_applied

    def _observation(self):
        self._copy_to_probe()
        mj.mj_forward(self.model, self.probe)
        values = scene.sample(self.model, self.probe, self.rig)
        loads = [values[k] for k in ("left_n", "right_n", "hand_n")]
        slip = [values[k] for k in ("left_slip", "right_slip", "hand_slip")]
        foot_mid = (self.probe.geom_xpos[scene.body_geom(self.model, "L_Ankle"), :2]
                    + self.probe.geom_xpos[scene.body_geom(self.model, "R_Ankle"), :2]) * .5
        com = self.probe.subtree_com[self.model.body("Pelvis").id]
        obs = np.concatenate((
            self.data.qpos, self.data.qvel, loads,
            [value if value is not None else 0. for value in slip],
            [float(value is not None) for value in slip], np.array(self.point) / 1000.,
            com[:2] - foot_mid, [float(self._withdrawn)],
            [float(self.episode.task == name) for name in tasks.TASKS],
            [self._pulse_force() / 500.], self._prev_action,
            [] if self.legacy_observation else [float(self._warning_active())],
        ))
        if not np.isfinite(obs).all() or not np.isfinite(self.data.qacc).all():
            raise FloatingPointError(f"Non-finite physics state at frame {self._index}")
        return obs

    def _frame(self, data, config, index):
        info = physics.frame(self.rig, data, self.bodies, config, index, mode=self.mode,
                             feet_only=self._withdrawn)
        info.update(terrain_mm=self.point, perturbation_seed=self.perturbation_seed, mode=self.mode)
        return info

    def _pulse_force(self):
        episode = self.episode
        return (episode.pulse_y_n
                if episode.pulse_start <= self._index < episode.pulse_start + episode.pulse_steps else 0.)

    def _warning_active(self):
        start = self.episode.warning_frame
        return start is not None and start <= self._index < self.episode.withdrawal_frame

    def _events(self):
        if self._lowered is not None and self._index == self.episode.withdrawal_frame:
            state_kind = mj.mjtState.mjSTATE_INTEGRATION
            state = np.empty(mj.mj_stateSize(self.model, state_kind))
            mj.mj_getState(self.model, self.data, state, state_kind)
            self.rig = self._lowered
            self.model = self.rig.model
            self.data = mj.MjData(self.model)
            self.probe = mj.MjData(self.model)
            mj.mj_setState(self.model, self.data, state, state_kind)
            self._lowered = None
            self._withdrawn = True
        self.data.xfrc_applied[self.model.body("Pelvis").id, 1] = self._pulse_force()

    def _targets(self, action):
        if not np.any(action):
            return self.config
        blend = action[0]
        ref = (1 - blend)*self._posture + blend*self._standing_reference
        ref[self._qids] = np.clip(ref[self._qids] + JOINT_SCALE_RAD*action[7:7+len(JOINTS)],
                                 self._limits[:, 0], self._limits[:, 1])
        if self.mode == "B":
            return replace(self.config, reference=tuple(ref))
        com = ((1 - blend)*np.asarray(self.config.com_target) + blend*self._standing_com
               + COM_SCALE_M*action[1:4])
        quat = (1 - blend)*self._lean_quat + blend*self._upright_quat
        quat /= np.linalg.norm(quat)
        rot = np.empty(9)
        mj.mju_quat2Mat(rot, quat)
        roll, pitch, yaw = PELVIS_SCALE_RAD*action[4:7]
        cr, cp, cy = map(math.cos, (roll, pitch, yaw))
        sr, sp, sy = map(math.sin, (roll, pitch, yaw))
        delta = np.array([
            [cy*cp, cy*sp*sr-sy*cr, cy*sp*cr+sy*sr],
            [sy*cp, sy*sp*sr+cy*cr, sy*sp*cr-cy*sr],
            [-sp, cp*sr, cp*cr],
        ])
        feet = self._foot_origins + action[-8:-2].reshape(2, 3)*FOOT_SCALE_M
        return replace(self.config, reference=tuple(ref), com_target=tuple(com),
                       pelvis_rotation_target=physics.g.matrix(delta @ rot.reshape(3, 3)),
                       left_swing=float(action[-2]), right_swing=float(action[-1]),
                       swing_targets=tuple(map(tuple, feet)) if np.any(action[-2:]) else (),
                       qp_iteration_limit=1500)

    def step(self, action):
        if self._done:
            raise RuntimeError("Call reset before stepping a new episode")
        action = np.asarray(action, dtype=float)
        if action.shape != self.action_shape or not np.isfinite(action).all():
            raise ValueError(f"action must be a finite vector with shape {self.action_shape}")
        if np.any(action < self.action_low) or np.any(action > self.action_high):
            raise ValueError("Action outside its coordinate bounds")
        rows = []
        planned = min(self.frame_skip, STEPS - self._index)
        delta = action - self._prev_action
        for i in range(planned):
            self._events()
            config = self._targets(self._prev_action + ((i+1)/planned)*delta)
            row = self._frame(self.data, config, self._index)
            rows.append(row)
            mj.mj_step(self.model, self.data)
            self._index += 1
            if row["fallen"]:
                break
        self._events()
        self._prev_action = action.copy()
        info = dict(rows[-1], substeps=len(rows), task=self.episode.task,
                    support_withdrawn=self._withdrawn, withdrawal_warning=self._warning_active())
        terminated = bool(info["fallen"])
        truncated = bool(self._index >= STEPS and not terminated)
        obs = self._observation()
        if truncated:
            # G1 qualifies the inclusive 3.000 s endpoint without an extra step.
            info["terminal_frame"] = self._frame(self.probe, config, self._index)
            rows.append(info["terminal_frame"])
            terminated = bool(info["terminal_frame"]["fallen"])
            truncated = not terminated
        self._done = terminated or truncated
        if self.diagnostics:
            info["physics_frames"] = rows
        reward = float(np.mean([tasks.dense_reward(row) for row in rows[:info["substeps"]]])
                       - .05*np.mean(delta**2))
        return obs, reward, terminated, truncated, info

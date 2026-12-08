"""Mathematically equivalent fast 500 Hz runtime path with strict Oracle parity."""
import argparse
from collections import Counter, defaultdict
from contextlib import ExitStack
import cProfile
import json
import math
from time import perf_counter_ns, process_time_ns
from unittest.mock import patch

from benchmark import distribution, mj, np, physics, protections, tasks
from cloud_env.env import COM_SCALE_M, FOOT_SCALE_M, JOINT_SCALE_RAD, PELVIS_SCALE_RAD
from arm_env import ARM_SCALE, LEGACY_DIM
from profile_non_qp import HERE, baseline, policy_input, profile_rows, setup
from qp_assembly import SparseColumns
from runtime_only import RuntimeLoop
from runtime_policy import load_policy, write_action
from standing_env import angles


class FastContactKernel:
    """Vectorized contact extraction and post-control safety checks."""

    def __init__(self, env):
        model, rig = env.model, env.rig
        self.model = model
        self.rig = rig
        self.ngeom = int(model.ngeom)
        self.nv = int(model.nv)
        self.geom_bodies = np.asarray(model.geom_bodyid, dtype=np.int32)
        self.is_robot_body = np.zeros(int(model.nbody), dtype=bool)
        for b in env.bodies:
            self.is_robot_body[int(b)] = True

        hand = int(model.body("L_Hand").geomadr[0])
        assert hand == int(rig.hand)
        self.hand_geom = hand
        self.hand_body = int(self.geom_bodies[hand])

        # pair_map[a * ngeom + b] = (slot, robot_geom, robot_body, surface_body, sign_on_robot)
        # slot: 0 = L_foot, 1 = R_foot, 2 = L_palm
        self.pair_map = {}
        pairs = [(int(g), int(rig.floor), 0 if side == "L" else 1)
                 for g, side in rig.foot_side.items()]
        pairs.append((hand, int(rig.pad), 2))
        ngeom = self.ngeom
        for robot_g, surf_g, slot in pairs:
            rb = int(self.geom_bodies[robot_g])
            sb = int(self.geom_bodies[surf_g])
            self.pair_map[robot_g * ngeom + surf_g] = (slot, robot_g, rb, sb, -1.0)
            self.pair_map[surf_g * ngeom + robot_g] = (slot, robot_g, rb, sb, 1.0)

        self._wrench = np.empty(6, dtype=np.float64)
        self._jac = np.empty((3, self.nv), dtype=np.float64)
        self._sjac = np.empty((3, self.nv), dtype=np.float64)
        self._eye = np.eye(3, dtype=np.float64)
        self._eye_tol = 1.0e-6 + 1.0e-5 * self._eye

        self._cap = 64
        self._alloc_contact_buffers(self._cap)
        self.loads = [0.0, 0.0, 0.0]
        self.slips = [None, None, None]

    def _alloc_contact_buffers(self, cap):
        self._cap = cap
        self._idx = np.empty(cap, dtype=np.int32)
        self._slot = np.empty(cap, dtype=np.int32)
        self._pos = np.empty((cap, 3), dtype=np.float64)
        self._frame = np.empty((cap, 3, 3), dtype=np.float64)
        self._mu = np.empty((cap, 2), dtype=np.float64)
        self._jac_pool = np.empty((cap, 3, self.nv), dtype=np.float64)

    def extract_active(self, data, feet_only):
        ncon = int(data.ncon)
        if ncon > self._cap:
            self._alloc_contact_buffers(max(ncon, self._cap * 2))
        if ncon == 0:
            return 0, self._idx[:0], self._slot[:0], self._pos[:0], self._frame[:0], self._mu[:0], self._jac_pool[:0], 0.0

        contact = data.contact
        efc = contact.efc_address
        geoms = contact.geom
        pos_all = contact.pos
        frame_all = contact.frame
        fric_all = contact.friction
        model = self.model
        pair_map = self.pair_map
        ngeom = self.ngeom
        wrench = self._wrench
        mj_contactForce = mj.mj_contactForce
        mj_jac = mj.mj_jac

        idx_buf = self._idx
        slot_buf = self._slot
        pos_buf = self._pos
        frame_buf = self._frame
        mu_buf = self._mu
        jac_pool = self._jac_pool

        right_normal_n = 0.0
        k = 0
        for i in range(ncon):
            if efc[i] < 0:
                continue
            entry = pair_map.get(int(geoms[i, 0]) * ngeom + int(geoms[i, 1]))
            if entry is None:
                continue
            mj_contactForce(model, data, i, wrench)
            normal = float(wrench[0])
            if normal <= 0.0:
                continue
            slot, _, rb, _, sign = entry
            if slot == 1:
                right_normal_n += normal
            if normal > 1.0 and (not feet_only or slot < 2):
                idx_buf[k] = i
                slot_buf[k] = slot
                pos_buf[k] = pos_all[i]
                f = frame_all[i].reshape(3, 3)
                if sign < 0.0:
                    np.negative(f, out=frame_buf[k])
                else:
                    frame_buf[k] = f
                mu_buf[k] = fric_all[i, :2]
                mj_jac(model, data, jac_pool[k], None, pos_all[i], rb)
                k += 1

        return k, idx_buf[:k], slot_buf[:k], pos_buf[:k], frame_buf[:k], mu_buf[:k], jac_pool[:k], right_normal_n

    def measure(self, data, policy_observation=False):
        loads = self.loads
        slips = self.slips
        loads[0] = loads[1] = loads[2] = 0.0
        slips[0] = slips[1] = slips[2] = None
        other = 0.0

        ncon = int(data.ncon)
        if ncon == 0:
            return loads, slips, other

        contact = data.contact
        efc = contact.efc_address
        geoms = contact.geom
        pos_all = contact.pos
        frame_all = contact.frame
        fric_all = contact.friction
        model = self.model
        pair_map = self.pair_map
        ngeom = self.ngeom
        geom_bodies = self.geom_bodies
        is_robot_body = self.is_robot_body
        wrench = self._wrench
        jac = self._jac
        sjac = self._sjac
        qvel = data.qvel
        mj_contactForce = mj.mj_contactForce
        mj_jac = mj.mj_jac
        hypot = math.hypot

        for i in range(ncon):
            if efc[i] < 0:
                continue
            a = int(geoms[i, 0])
            b = int(geoms[i, 1])
            entry = pair_map.get(a * ngeom + b)
            if entry is None:
                if policy_observation or (is_robot_body[geom_bodies[a]] == is_robot_body[geom_bodies[b]]):
                    continue
                mj_contactForce(model, data, i, wrench)
                normal = float(wrench[0])
                if normal > other:
                    other = normal
                continue

            mj_contactForce(model, data, i, wrench)
            normal = float(wrench[0])
            if normal < 0.0:
                normal = 0.0
            slot, _, rb, sb, _ = entry
            loads[slot] += normal
            axes = frame_all[i].reshape(3, 3)
            if policy_observation:
                if np.any(np.abs(axes @ axes.T - self._eye) > self._eye_tol):
                    raise RuntimeError("Nonorthogonal contact frame")
                if hypot(float(wrench[1]), float(wrench[2])) > float(fric_all[i, 0]) * normal + 1.0e-6:
                    raise RuntimeError("Solved friction bound violated")
            if normal > 1.0:
                mj_jac(model, data, jac, None, pos_all[i], rb)
                if sb:
                    mj_jac(model, data, sjac, None, pos_all[i], sb)
                    jac -= sjac
                if policy_observation:
                    # Preserve exact evaluation order for bit-identical policy observation parity.
                    slip = float(np.linalg.norm(axes[1:] @ jac @ qvel))
                else:
                    vel = jac @ qvel
                    vx, vy, vz = float(vel[0]), float(vel[1]), float(vel[2])
                    t1 = float(axes[1, 0]) * vx + float(axes[1, 1]) * vy + float(axes[1, 2]) * vz
                    t2 = float(axes[2, 0]) * vx + float(axes[2, 1]) * vy + float(axes[2, 2]) * vz
                    slip = hypot(t1, t2)
                prev = slips[slot]
                if prev is None or slip > prev:
                    slips[slot] = slip
        return loads, slips, other

    def policy_sample(self, model, data, rig):
        if model is not self.model or rig is not self.rig:
            raise ValueError("Runtime fixture unexpectedly changed")
        loads, slip, _ = self.measure(data, policy_observation=True)
        return dict(left_n=loads[0], right_n=loads[1], hand_n=loads[2],
                    left_slip=slip[0], right_slip=slip[1], hand_slip=slip[2])


class FastTargets:
    """Zero-tuple, zero-replace action target builder identical to StandingArmEnv._targets."""

    def __init__(self, env):
        self.env = env
        cfg = env.config
        self.mode = env.mode
        self.posture = np.asarray(env._posture, dtype=np.float64)
        self.standing_ref = np.asarray(env._standing_reference, dtype=np.float64)
        self.qids = np.asarray(env._qids, dtype=np.intp)
        self.lim_lo = np.asarray(env._limits[:, 0], dtype=np.float64)
        self.lim_hi = np.asarray(env._limits[:, 1], dtype=np.float64)
        self.n_joints = len(self.qids)

        self.base_ref = np.asarray(cfg.reference, dtype=np.float64)
        self.base_com = np.asarray(cfg.com_target, dtype=np.float64)
        self.standing_com = np.asarray(env._standing_com, dtype=np.float64)
        self.base_rot = np.asarray(cfg.pelvis_rotation_target, dtype=np.float64)
        self.lean_quat = np.asarray(env._lean_quat, dtype=np.float64)
        self.upright_quat = np.asarray(env._upright_quat, dtype=np.float64)
        self.foot_origins = np.asarray(env._foot_origins, dtype=np.float64)

        self.arm_ids = np.asarray(env.arm_ids, dtype=np.intp)
        self.arm_lo = np.asarray(env.arm_limits[0], dtype=np.float64)
        self.arm_hi = np.asarray(env.arm_limits[1], dtype=np.float64)

        self._ref = np.empty_like(self.posture)
        self._rot9 = np.empty(9, dtype=np.float64)
        self._delta = np.empty((3, 3), dtype=np.float64)
        self._com = np.empty(3, dtype=np.float64)

    def build(self, action):
        legacy = action[:LEGACY_DIM]
        extra = action[LEGACY_DIM:]
        has_legacy = bool(np.any(legacy))
        has_extra = bool(np.any(extra))

        if not has_legacy:
            ref = self.base_ref
            com = self.base_com
            rot_target = self.base_rot
            left_swing = 0.0
            right_swing = 0.0
            swing_targets = None
            qp_iter_limit = self.env.config.qp_iteration_limit
        else:
            blend = float(legacy[0])
            one_m = 1.0 - blend
            ref = self._ref
            np.multiply(one_m, self.posture, out=ref)
            ref += blend * self.standing_ref
            qids = self.qids
            ref[qids] = np.clip(ref[qids] + JOINT_SCALE_RAD * legacy[7:7 + self.n_joints],
                                self.lim_lo, self.lim_hi)
            com = self._com
            np.multiply(one_m, self.base_com, out=com)
            com += blend * self.standing_com
            com += COM_SCALE_M * legacy[1:4]

            quat = one_m * self.lean_quat + blend * self.upright_quat
            quat /= math.sqrt(float(quat[0]*quat[0] + quat[1]*quat[1] + quat[2]*quat[2] + quat[3]*quat[3]))
            mj.mju_quat2Mat(self._rot9, quat)
            roll = float(PELVIS_SCALE_RAD * legacy[4])
            pitch = float(PELVIS_SCALE_RAD * legacy[5])
            yaw = float(PELVIS_SCALE_RAD * legacy[6])
            cr, cp, cy = math.cos(roll), math.cos(pitch), math.cos(yaw)
            sr, sp, sy = math.sin(roll), math.sin(pitch), math.sin(yaw)
            d = self._delta
            d[0, 0] = cy * cp; d[0, 1] = cy * sp * sr - sy * cr; d[0, 2] = cy * sp * cr + sy * sr
            d[1, 0] = sy * cp; d[1, 1] = sy * sp * sr + cy * cr; d[1, 2] = sy * sp * cr - cy * sr
            d[2, 0] = -sp;     d[2, 1] = cp * sr;                d[2, 2] = cp * cr
            rot_target = d @ self._rot9.reshape(3, 3)

            left_swing = float(legacy[-2])
            right_swing = float(legacy[-1])
            if left_swing != 0.0 or right_swing != 0.0:
                swing_targets = self.foot_origins + legacy[-8:-2].reshape(2, 3) * FOOT_SCALE_M
            else:
                swing_targets = None
            qp_iter_limit = 1500

        if has_extra:
            if ref is self.base_ref:
                np.copyto(self._ref, self.base_ref)
                ref = self._ref
            aids = self.arm_ids
            ref[aids] = np.clip(ref[aids] + ARM_SCALE * extra, self.arm_lo, self.arm_hi)

        return ref, com, rot_target, left_swing, right_swing, swing_targets, qp_iter_limit


class _QPWorkspace:
    """Reusable contiguous matrices for a fixed (n_c, n_ends, n_extra) QP shape."""

    def __init__(self, n_c, n_ends, n_dof, cone_rays, n_extra, wf_fn, wf_ft, inv_ww2, w_def2, c_def, inf):
        n_f = 3 * n_c
        n_var = n_f + n_ends
        n_cone = n_c * cone_rays
        m = n_cone + n_dof + n_ends + n_extra

        self.n_c = n_c
        self.n_f = n_f
        self.n_ends = n_ends
        self.n_dof = n_dof
        self.n_var = n_var
        self.n_cone = n_cone
        self.m = m

        self.wrench_map_f = np.empty((6, n_f), dtype=np.float64)
        self.aw_s = np.empty((6, n_f), dtype=np.float64, order="F")
        self.hess_mat = np.zeros((n_var, n_var), dtype=np.float64)
        self.hess_mat[n_f:, n_f:] = np.diag(np.full(n_ends, w_def2, dtype=np.float64))
        self.grad_vec = np.empty(n_var, dtype=np.float64)
        self.grad_vec[n_f:] = c_def

        wf_diag = np.tile((wf_fn, wf_ft, wf_ft), n_c).astype(np.float64)
        self.wf2_diag = inv_ww2 * (wf_diag * wf_diag)
        self.h_ff_diag_idx = np.arange(n_f) * (n_f + 1)

        # Full stacked constraint matrix [A_m; I_n] with static blocks pre-populated once.
        self.A_full = np.zeros((m + n_var, n_var), dtype=np.float64)
        end_start = n_cone + n_dof
        self.end_start = end_start
        for i in range(n_ends):
            self.A_full[end_start + i, n_f + i] = 1.0
        for i in range(n_var):
            self.A_full[m + i, i] = 1.0

        self.A_m = self.A_full[:m]
        self.A_cone = self.A_full[:n_cone, :n_f]
        self.A_tq = self.A_full[n_cone:end_start, :n_f]
        self.A_end_f = self.A_full[end_start:end_start + n_ends, :n_f]

        self.low_full = np.full(m + n_var, -inf, dtype=np.float64)
        self.high_full = np.full(m + n_var, inf, dtype=np.float64)
        self.high_full[:n_cone] = 0.0
        for i in range(n_c):
            self.low_full[m + 3 * i] = 0.0
        self.low_full[m + n_f:] = 0.0

        self.low_m = self.low_full[:m]
        self.high_m = self.high_full[:m]
        self.col_lower = self.low_full[m:]
        self.col_upper = self.high_full[m:]

        # Precompute cone row/col index arrays for fast vectorized fill.
        self._cone_rows = np.arange(n_c, dtype=np.intp)[:, None] * cone_rays + np.arange(cone_rays, dtype=np.intp)[None, :]
        self._cone_c0 = (np.arange(n_c, dtype=np.intp) * 3)[:, None]
        self._cone_c1 = self._cone_c0 + 1
        self._cone_c2 = self._cone_c0 + 2

        self.kkt_cache = {}

    def get_kkt_buffers(self, k):
        buf = self.kkt_cache.get(k)
        if buf is None:
            n = self.n_var
            kkt = np.zeros((n + k, n + k), dtype=np.float64)
            rhs = np.empty(n + k, dtype=np.float64)
            buf = (kkt, rhs)
            self.kkt_cache[k] = buf
        return buf


class FastRuntimeLoop:
    """Fast mathematically-equivalent 500 Hz runtime loop."""

    def __init__(self, env):
        self.env = env
        cfg = env.config
        if cfg.enable_palm_null:
            raise ValueError("Runtime fixture requires the sealed no-palm-null controller profile")
        model, rig = env.model, env.rig
        self.model = model
        self.rig = rig
        self.nv = int(model.nv)

        self.contacts = FastContactKernel(env)
        self.targets = FastTargets(env)
        self.pack = SparseColumns()
        self.patterns = {}
        self.workspaces = {}
        self.status = Counter()

        # Precompute constant indices and controller parameters once.
        self.root = int(model.body("Pelvis").id)
        self.head = int(model.body("Head").id)
        self.mass = float(model.body_subtreemass[self.root])
        self.floor_geom = int(rig.floor)
        self.floor_half_z = float(model.geom_size[self.floor_geom, 2])

        self.qid = np.asarray(cfg.qid, dtype=np.intp)
        self.dof = np.asarray(cfg.dof, dtype=np.intp)
        self.n_dof = len(self.dof)
        self.gear = np.asarray(cfg.gear, dtype=np.float64)
        self.inv_gear = 1.0 / self.gear
        self.gravity = np.asarray(cfg.gravity, dtype=np.float64)
        self.inertia = np.asarray(cfg.inertia, dtype=np.float64)
        self.joint_kp = float(cfg.joint_kp)
        self.joint_kd = float(cfg.joint_kd)
        self.com_kp = float(cfg.com_kp)
        self.com_kd = float(cfg.com_kd)
        self.att_kp = float(cfg.attitude_kp)
        self.att_kd = float(cfg.attitude_kd)
        self.torque_limit = float(cfg.torque_limit)
        self.cone_rays = int(cfg.cone_rays)
        self.wf_fn = float(cfg.qp_w_fn)
        self.wf_ft = float(cfg.qp_w_ft)
        self.inv_ww2 = 1.0 / (float(cfg.qp_w_wrench) ** 2)
        self.w_def2 = float(cfg.qp_w_deficit_norm) ** 2
        self.c_def = float(cfg.qp_c_deficit_norm)
        self.scale = np.array([
            1.0, 1.0, 1.0,
            1.0 / float(cfg.moment_length_m),
            1.0 / float(cfg.moment_length_m),
            1.0 / float(cfg.moment_length_m),
        ], dtype=np.float64)
        self.inf = float(physics.g.highs_core.kHighsInf)

        directions = np.pi * (2.0 * np.arange(self.cone_rays, dtype=np.float64) + 1.0) / self.cone_rays
        self.cone_c0 = -math.cos(math.pi / self.cone_rays)
        self.cone_cos = np.cos(directions)[None, :]
        self.cone_sin = np.sin(directions)[None, :]

        # Right-foot box geometries for touchdown height/velocity/sensitivity.
        self.right_foot_boxes = []
        for g, side in rig.foot_side.items():
            gi = int(g)
            if side == "R" and model.geom_type[gi] == mj.mjtGeom.mjGEOM_BOX:
                self.right_foot_boxes.append((
                    gi,
                    int(model.geom_bodyid[gi]),
                    np.asarray(model.geom_size[gi], dtype=np.float64),
                ))

        right_leg_selected = [
            int(model.joint(f"R_{joint}_{axis}").dofadr[0])
            for joint in ("Hip", "Knee", "Ankle", "Toe")
            for axis in "xyz"
        ]
        left_leg_selected = [
            int(model.joint(f"L_{joint}_{axis}").dofadr[0])
            for joint in ("Hip", "Knee", "Ankle", "Toe")
            for axis in "xyz"
        ]
        self.right_leg_mask = np.isin(self.dof, right_leg_selected)
        self.right_leg_dofs = self.dof[self.right_leg_mask]
        self.left_leg_mask = np.isin(self.dof, left_leg_selected)
        self.left_leg_dofs = self.dof[self.left_leg_mask]
        self.left_ankle_id = int(model.body("L_Ankle").id)
        self.right_ankle_id = int(model.body("R_Ankle").id)

        # Reusable kinematic buffers.
        self._jr = np.empty((3, self.nv), dtype=np.float64)
        self._ang_jac = np.empty((3, self.nv), dtype=np.float64)
        self._pt_jac = np.empty((3, self.nv), dtype=np.float64)
        self._swing_jac = np.empty((3, self.nv), dtype=np.float64)
        self._swing_corr = np.empty(self.n_dof, dtype=np.float64)
        self._best_njac = np.empty(self.nv, dtype=np.float64)
        self._solve_rhs = np.empty((1, self.nv), dtype=np.float64)
        self._solve_out = np.empty((1, self.nv), dtype=np.float64)
        self._hand_jac = np.empty((3, self.nv), dtype=np.float64)
        self._desired = np.empty(6, dtype=np.float64)

        self.qp_failures = 0
        self.accepted_tail = 0
        self.minimum = float("inf")
        self.slip_peak = self.torque_peak = 0.0
        self.near_limit_frames = 0
        self.fallen = False

    def _get_workspace(self, n_c, n_ends, n_extra):
        key = (n_c, n_ends, n_extra)
        ws = self.workspaces.get(key)
        if ws is None:
            ws = _QPWorkspace(
                n_c, n_ends, self.n_dof, self.cone_rays, n_extra,
                self.wf_fn, self.wf_ft, self.inv_ww2, self.w_def2, self.c_def, self.inf,
            )
            self.workspaces[key] = ws
        return ws

    def _solve_highs_fallback(self, ws, key, active_iter_limit):
        core = physics.g.highs_core
        m, n = ws.m, ws.n_var
        model = core.HighsModel()
        lp = model.lp_
        lp.num_row_, lp.num_col_ = m, n
        lp.col_cost_ = ws.grad_vec.tolist()
        lp.col_lower_ = ws.col_lower.tolist()
        lp.col_upper_ = ws.col_upper.tolist()
        lp.row_lower_ = ws.low_m.tolist()
        lp.row_upper_ = ws.high_m.tolist()
        lp.a_matrix_.format_ = core.MatrixFormat.kColwise
        lp.a_matrix_.start_, lp.a_matrix_.index_, lp.a_matrix_.value_ = self.pack(ws.A_m)
        hess = model.hessian_
        hess.dim_, hess.format_ = n, core.HessianFormat.kTriangular
        hess.start_, hess.index_, hess.value_ = self.pack(np.tril(ws.hess_mat))

        solver = core._Highs()
        solver.setOptionValue("output_flag", False)
        solver.setOptionValue("threads", 1)
        solver.setOptionValue("qp_regularization_value", 0.0)
        if active_iter_limit is not None:
            solver.setOptionValue("qp_iteration_limit", active_iter_limit)
        for name in (
            "primal_feasibility_tolerance", "dual_feasibility_tolerance",
            "primal_residual_tolerance", "dual_residual_tolerance",
            "kkt_tolerance", "optimality_tolerance",
        ):
            solver.setOptionValue(name, 1.0e-11)
        loaded = solver.passModel(model)
        ran = solver.run()
        status = solver.getModelStatus()
        allowed = (core.HighsStatus.kOk, core.HighsStatus.kWarning)
        reported_ok = loaded in allowed and ran in allowed and status == core.HighsModelStatus.kOptimal
        sol = solver.getSolution()
        x = np.asarray(sol.col_value, dtype=np.float64)
        y = np.asarray(sol.row_dual, dtype=np.float64)
        z = np.asarray(sol.col_dual, dtype=np.float64)

        finite = bool(x.size == n and np.isfinite(x).all() and np.isfinite(y).all() and np.isfinite(z).all())
        if reported_ok and finite:
            signed = np.concatenate((y, z))
            indices = np.flatnonzero(np.abs(signed) > 1.0e-9)
            self.patterns[key] = (indices, np.sign(signed[indices]))
        self.status["fallback:" + str(status)] += 1

        if not finite:
            return None, False, "solver_unsuccessful" if not reported_ok else "nonfinite_solution"
        ax_m = ws.A_m @ x
        p_viol = max(
            float(np.max(ws.low_m - ax_m)),
            float(np.max(ax_m - ws.high_m)),
            float(np.max(ws.col_lower - x)),
            float(np.max(x - ws.col_upper)),
            0.0,
        )
        d_stat = float(np.max(np.abs(ws.hess_mat @ x + ws.grad_vec - ws.A_m.T @ y - z)))
        feasible = bool(p_viol < 1.0e-8 and d_stat < 1.0e-8)
        if reported_ok and feasible:
            return x, True, None
        reason = "solver_unsuccessful" if not reported_ok else "kkt_tolerance_violation"
        return None, False, reason

    def _solve_qp(self, ws, key, qp_iter_limit):
        pat = self.patterns.get(key)
        if pat is not None:
            active, signs = pat
            n = ws.n_var
            k = len(active)
            A_full = ws.A_full
            low_full = ws.low_full
            high_full = ws.high_full
            P = ws.hess_mat
            q = ws.grad_vec

            B = A_full[active]
            target = np.where(signs > 0.0, low_full[active], high_full[active])
            if np.isfinite(target).all():
                kkt, rhs = ws.get_kkt_buffers(k)
                kkt[:n, :n] = P
                kkt[:n, n:] = B.T
                kkt[n:, :n] = B
                kkt[n:, n:] = 0.0
                np.negative(q, out=rhs[:n])
                rhs[n:] = target
                try:
                    val = np.linalg.solve(kkt, rhs)
                except np.linalg.LinAlgError:
                    val = None
                if val is not None and np.isfinite(val).all():
                    x = val[:n]
                    d = -val[n:]
                    if k == 0 or float(np.min(d * signs)) >= 0.0:
                        ax_m = ws.A_m @ x
                        p_viol = max(
                            float(np.max(ws.low_m - ax_m)),
                            float(np.max(ax_m - ws.high_m)),
                            float(np.max(ws.col_lower - x)),
                            float(np.max(x - ws.col_upper)),
                            0.0,
                        )
                        if p_viol < 1.0e-8:
                            d_stat = float(np.max(np.abs(P @ x + q - B.T @ d)))
                            if d_stat < 1.0e-8:
                                if k:
                                    # Evaluate active constraint values from ax_m and x directly.
                                    m = ws.m
                                    ax_act = np.where(active < m, ax_m[np.minimum(active, m - 1)], x[np.maximum(active - m, 0)])
                                    comp = float(np.max(np.abs(d * (ax_act - target))))
                                else:
                                    comp = 0.0
                                if comp < 1.0e-8:
                                    self.status["certified_reuse"] += 1
                                    return x, True, None

        return self._solve_highs_fallback(ws, key, qp_iter_limit)

    def frame(self, data, target_tuple, frame, expected=None):
        model = self.model
        env = self.env
        feet_only = env._withdrawn

        mj.mj_forward(model, data)

        # ---- Pre-control kinematics & contact extraction ----
        mj.mj_subtreeVel(model, data)
        root = self.root
        com = data.subtree_com[root]
        com_vel = (self.mass * data.subtree_linvel[root]) / self.mass
        qpos = data.qpos
        qvel = data.qvel
        mj.mj_jacBody(model, data, None, self._jr, root)
        omega = self._jr @ qvel

        n_c, idx_arr, slot_arr, pos_arr, frame_arr, mu_arr, jac_arr, right_normal_n = (
            self.contacts.extract_active(data, feet_only)
        )

        # Right-foot lowest box corner height / velocity / normal sensitivity.
        best_key = None
        best_h = 0.0
        best_v = 0.0
        best_njac = self._best_njac
        ang_jac = self._ang_jac
        pt_jac = self._pt_jac
        for geom_id, body_id, size in self.right_foot_boxes:
            center = data.geom_xpos[geom_id]
            rot = data.geom_xmat[geom_id].reshape(3, 3)
            vert = rot[2]
            h = float(center[2] - (abs(float(vert[0])) * float(size[0])
                                   + abs(float(vert[1])) * float(size[1])
                                   + abs(float(vert[2])) * float(size[2])))
            mj.mj_jac(model, data, None, ang_jac, center, body_id)
            bo = ang_jac @ qvel
            bo0, bo1 = float(bo[0]), float(bo[1])
            # Exact z-component of np.cross(bo, rot.T)
            vr0 = bo0 * float(rot[1, 0]) - bo1 * float(rot[0, 0])
            vr1 = bo0 * float(rot[1, 1]) - bo1 * float(rot[0, 1])
            vr2 = bo0 * float(rot[1, 2]) - bo1 * float(rot[0, 2])
            v0, v1, v2 = float(vert[0]), float(vert[1]), float(vert[2])
            cd0 = vr0 if (abs(v0) <= 1.0e-12 and vr0 != 0.0) else v0
            cd1 = vr1 if (abs(v1) <= 1.0e-12 and vr1 != 0.0) else v1
            cd2 = vr2 if (abs(v2) <= 1.0e-12 and vr2 != 0.0) else v2
            l0 = float(size[0]) if cd0 < 0.0 else -float(size[0])
            l1 = float(size[1]) if cd1 < 0.0 else -float(size[1])
            l2 = float(size[2]) if cd2 < 0.0 else -float(size[2])
            local_pt = np.array((l0, l1, l2), dtype=np.float64)
            point = center + rot @ local_pt
            mj.mj_jac(model, data, pt_jac, None, point, body_id)
            njac = pt_jac[2]
            nv_val = float(njac @ qvel)
            cand_key = (h, nv_val, geom_id)
            if best_key is None or cand_key < best_key:
                best_key = cand_key
                best_h = h
                best_v = nv_val
                np.copyto(best_njac, njac)

        self._solve_rhs[0] = best_njac
        mj.mj_solveM(model, data, self._solve_out, self._solve_rhs)
        sensitivity = self._solve_out[0]
        floor_z = float(data.geom_xpos[self.floor_geom, 2]) + self.floor_half_z
        right_foot_height = best_h - floor_z

        # ---- Controller (Mode A / branch B) ----
        ref, com_target, rot_target, left_swing, right_swing, swing_targets, qp_iter_limit = target_tuple
        qid = self.qid
        dof = self.dof
        q_err = ref[qid] - qpos[qid]
        posture_p_all = self.joint_kp * q_err
        pd = posture_p_all - self.joint_kd * qvel[dof]

        desired = self._desired
        acc = self.com_kp * (com_target - com) - self.com_kd * com_vel
        desired[:3] = self.mass * (acc - self.gravity)
        pelvis_rot = data.xmat[root].reshape(3, 3)
        r_err = rot_target @ pelvis_rot.T
        err_vec = np.array((
            0.5 * (float(r_err[2, 1]) - float(r_err[1, 2])),
            0.5 * (float(r_err[0, 2]) - float(r_err[2, 0])),
            0.5 * (float(r_err[1, 0]) - float(r_err[0, 1])),
        ), dtype=np.float64)
        desired[3:] = self.inertia @ (self.att_kp * err_vec - self.att_kd * omega)

        base_torque = data.qfrc_bias[dof] + pd
        if swing_targets is not None:
            sjac = self._swing_jac
            tlim = self.torque_limit
            if left_swing != 0.0:
                mj.mj_jacBody(model, data, sjac, None, self.left_ankle_id)
                force = np.clip(1800.0 * (swing_targets[0] - data.xpos[self.left_ankle_id]) - 80.0 * (sjac @ qvel),
                                -250.0, 250.0)
                corr_l = left_swing * (sjac[:, self.left_leg_dofs].T @ force)
                l_idx = self.left_leg_mask
                nz = corr_l != 0.0
                if np.any(nz):
                    cur = base_torque[l_idx]
                    cur[nz] = np.clip(cur[nz] + corr_l[nz], -tlim, tlim)
                    base_torque[l_idx] = cur
            if right_swing != 0.0:
                mj.mj_jacBody(model, data, sjac, None, self.right_ankle_id)
                force = np.clip(1800.0 * (swing_targets[1] - data.xpos[self.right_ankle_id]) - 80.0 * (sjac @ qvel),
                                -250.0, 250.0)
                corr_r = right_swing * (sjac[:, self.right_leg_dofs].T @ force)
                r_idx = self.right_leg_mask
                nz = corr_r != 0.0
                if np.any(nz):
                    cur = base_torque[r_idx]
                    cur[nz] = np.clip(cur[nz] + corr_r[nz], -tlim, tlim)
                    base_torque[r_idx] = cur

        # Right-foot touchdown impedance & posture-P yield.
        load_frac = right_normal_n / 25.0
        if load_frac < 0.0:
            load_frac = 0.0
        elif load_frac > 1.0:
            load_frac = 1.0
        td_weight = (1.0 - load_frac * load_frac * (3.0 - 2.0 * load_frac)) * (1.0 - right_swing)
        h_err = right_foot_height - 0.0005
        if h_err < 0.0:
            h_err = 0.0
        nf_raw = -2500.0 * h_err - 35.0 * best_v
        if nf_raw < -60.0:
            nf_raw = -60.0
        elif nf_raw > 15.0:
            nf_raw = 15.0
        normal_force = td_weight * nf_raw

        rmask = self.right_leg_mask
        rdofs = self.right_leg_dofs
        td_torque = np.clip(best_njac[rdofs] * normal_force, -15.0, 15.0)
        base_torque[rmask] += td_torque

        yield_weight = (1.0 - right_swing) if math.isfinite(right_normal_n) else 0.0
        if yield_weight != 0.0 and np.isfinite(sensitivity).all():
            rsens = sensitivity[rdofs]
            snorm2 = float(rsens @ rsens)
            if math.isfinite(snorm2) and snorm2 > 1.0e-12:
                up_proj = float(posture_p_all[rmask] @ rsens)
                if math.isfinite(up_proj) and up_proj > 0.0:
                    base_torque[rmask] += (-yield_weight * up_proj / snorm2) * rsens

        # ---- QP Assembly & Certified Active-Set Solve ----
        n_ends = 2 if feet_only else 3
        n_extra = int(left_swing != 0.0) + int(right_swing != 0.0)
        success = False
        reason = None
        raw = None

        if n_c > 0:
            ws = self._get_workspace(n_c, n_ends, n_extra)
            n_f = ws.n_f
            frames_t = frame_arr.transpose(0, 2, 1)  # (n_c, 3, 3)

            # Wrench map: [frames_t; (pos - com) x frames_t]
            wmap = ws.wrench_map_f
            wmap[:3] = frames_t.transpose(1, 0, 2).reshape(3, n_f)
            rel = pos_arr - com
            r0 = rel[:, 0:1]; r1 = rel[:, 1:2]; r2 = rel[:, 2:3]
            f0 = frames_t[:, 0, :]; f1 = frames_t[:, 1, :]; f2 = frames_t[:, 2, :]
            wmap[3] = (r1 * f2 - r2 * f1).ravel()
            wmap[4] = (r2 * f0 - r0 * f2).ravel()
            wmap[5] = (r0 * f1 - r1 * f0).ravel()

            # Torque map into A_tq directly.
            jac_dof = jac_arr[:, :, dof]  # (n_c, 3, n_dof)
            ws.A_tq[:] = (jac_dof.transpose(0, 2, 1) @ frames_t).transpose(1, 0, 2).reshape(self.n_dof, n_f)

            # Endpoint normal sum rows.
            A_end_f = ws.A_end_f
            A_end_f.fill(0.0)
            for i in range(n_c):
                s = int(slot_arr[i])
                if s < n_ends:
                    A_end_f[s, 3 * i] = 1.0

            # Friction cone rows (vectorized directly into A_cone).
            A_cone = ws.A_cone
            c_rows = ws._cone_rows
            A_cone[c_rows, ws._cone_c0] = self.cone_c0
            A_cone[c_rows, ws._cone_c1] = self.cone_cos / mu_arr[:, 0:1]
            A_cone[c_rows, ws._cone_c2] = self.cone_sin / mu_arr[:, 1:2]

            # Hessian & gradient.
            np.multiply(self.scale[:, None], wmap, out=ws.aw_s)
            h_ff = ws.aw_s.T @ ws.aw_s
            h_ff.flat[ws.h_ff_diag_idx] += ws.wf2_diag
            ws.hess_mat[:n_f, :n_f] = 0.5 * (h_ff + h_ff.T)
            ws.grad_vec[:n_f] = -(ws.aw_s.T @ (self.scale * desired))

            # Row bounds.
            n_cone = ws.n_cone
            end_start = ws.end_start
            tlim = self.torque_limit
            ws.low_m[n_cone:end_start] = base_torque - tlim
            ws.high_m[n_cone:end_start] = base_torque + tlim
            ws.low_m[end_start] = 25.0 * (1.0 - left_swing)
            ws.low_m[end_start + 1] = 35.0 * (1.0 - right_swing)
            if not feet_only:
                ws.low_m[end_start + 2] = 25.0

            if n_extra:
                row_ptr = end_start + n_ends
                mg = self.mass * (-float(self.gravity[2]))
                for si, swing in enumerate((left_swing, right_swing)):
                    if swing != 0.0:
                        ws.A_m[row_ptr, :n_f] = A_end_f[si]
                        ws.A_m[row_ptr, n_f:] = 0.0
                        ws.low_m[row_ptr] = -self.inf
                        ws.high_m[row_ptr] = mg * (1.0 - swing)
                        row_ptr += 1

            key = (idx_arr.tobytes(), slot_arr.tobytes(), ws.m, ws.n_var)
            x_sol, success, reason = self._solve_qp(ws, key, qp_iter_limit)
            if success:
                raw = base_torque - ws.A_tq @ x_sol[:n_f]
                if not np.isfinite(raw).all():
                    success = False
                    reason = "nonfinite_solution"
                    raw = None
        else:
            reason = "no_measured_loaded_contacts"

        if not success:
            self.qp_failures += 1
            if feet_only:
                raw = base_torque
            else:
                mj.mj_jac(model, data, self._hand_jac, None,
                          data.geom_xpos[self.contacts.hand_geom], self.contacts.hand_body)
                raw = pd - 115.0 * self._hand_jac[2, dof]

        torque = np.clip(raw, -self.torque_limit, self.torque_limit)
        data.ctrl[:] = torque / self.gear

        # ---- Post-control forward + hard actuator & contact safety gates ----
        mj.mj_forward(model, data)
        measured = data.qfrc_actuator[dof]
        peak = float(np.max(np.abs(measured)))
        if not math.isfinite(peak) or peak > 95.0 or np.any(data.qfrc_actuator[:6]):
            raise RuntimeError(f"Actuator hard constraint violated at frame {frame}")
        if not np.all(np.abs(measured - torque) <= 1.0e-7 + 1.0e-5 * np.abs(torque)):
            raise RuntimeError(f"Actuator torque mismatch at frame {frame}")

        loads, slips, extra = self.contacts.measure(data)
        up = float(data.xmat[root, 8])
        v0, v1, v2 = float(qvel[0]), float(qvel[1]), float(qvel[2])
        root_speed = math.sqrt(v0 * v0 + v1 * v1 + v2 * v2)
        self.fallen = bool(up < 0.5 or float(data.xpos[self.head, 2]) < 0.72)
        self.near_limit_frames += int(peak >= 94.)
        if peak > self.torque_peak:
            self.torque_peak = peak
        l0, l1, l2 = loads[0], loads[1], loads[2]
        min_foot = l0 if l0 < l1 else l1
        if min_foot < self.minimum:
            self.minimum = min_foot
        s0, s1, s2 = slips[0], slips[1], slips[2]
        if s0 is not None and s0 > self.slip_peak:
            self.slip_peak = s0
        if s1 is not None and s1 > self.slip_peak:
            self.slip_peak = s1

        qualified = (
            success and up >= 0.93 and root_speed <= 0.23 and extra <= 1.0
            and min_foot >= 25.0
            and s0 is not None and s0 <= 0.05
            and s1 is not None and s1 <= 0.05
        )
        if feet_only:
            qualified = qualified and not self.fallen and l2 < 1.0
        else:
            qualified = qualified and l2 >= 25.0 and s2 is not None and s2 <= 0.05
        if frame >= 1000:
            self.accepted_tail += int(qualified)

        if expected is not None:
            keys = ("L_foot", "R_foot", "L_palm")
            for i, kname in enumerate(keys):
                assert abs(loads[i] - expected["normal_n"][kname]) < 1.0e-8, (frame, kname, loads[i], expected["normal_n"][kname])
                previous_slip = expected["slip_mps"][kname]
                assert (
                    slips[i] is None and previous_slip is None
                    or slips[i] is not None and previous_slip is not None
                    and abs(slips[i] - previous_slip) < 1.0e-10
                ), (frame, kname, slips[i], previous_slip)
            assert bool(qualified) == (tasks.recovery_ok(expected) if feet_only else expected["qualified"]), (frame, qualified)
            assert bool(success) == expected["qp_success"] and self.fallen == expected["fallen"], (frame, success, self.fallen)
            assert reason == expected["qp_failure"] and abs(peak - expected["peak_tau"]) < 1.0e-8, (frame, reason, peak)

    def episode(self, obs, policy, oracle=None):
        env = self.env
        action = np.zeros(41, dtype=np.float64)
        frames = decisions = 0
        build_target = self.targets.build
        frame_fn = self.frame
        mj_step = mj.mj_step
        model = env.model
        data = env.data
        with ExitStack() as stack:
            stack.enter_context(patch.object(physics.ab, "sample", self.contacts.policy_sample))
            start, cpu_start = perf_counter_ns(), process_time_ns()
            for _ in range(150):
                write_action(action, policy(obs))
                previous = env._prev_action
                delta = action - previous
                for substep in range(10):
                    tgt = build_target(previous + ((substep + 1) / 10.0) * delta)
                    frame_fn(data, tgt, frames, oracle[0][frames] if oracle else None)
                    mj_step(model, data)
                    frames += 1
                    env._index += 1
                    if self.fallen:
                        break
                env._prev_action = action.copy()
                obs = env._observation()
                if oracle is not None:
                    np.testing.assert_array_equal(obs, oracle[1][decisions])
                decisions += 1
                if self.fallen:
                    break
            if not self.fallen:
                frame_fn(env.probe, tgt, frames, oracle[0][frames] if oracle else None)
            wall = (perf_counter_ns() - start) / 1.0e9
            cpu = (process_time_ns() - cpu_start) / 1.0e9
        return dict(
            wall_s=wall,
            cpu_s=cpu,
            rtf=wall / 3.0,
            physics_steps=frames,
            policy_steps=decisions,
            qp_failures=self.qp_failures,
            tail_pass=self.accepted_tail,
            peak_tau_nm=self.torque_peak,
            min_foot_n=self.minimum,
            peak_foot_slip_mm_s=1000.0 * self.slip_peak,
            allocator_status=dict(self.status),
            terminal_angles_deg=angles(model, env.probe),
            near_limit_frames=self.near_limit_frames,
            passed=bool(
                frames == 1500 and not self.fallen and self.qp_failures == 0
                and self.accepted_tail == 501 and self.minimum >= 25.0
                and self.slip_peak <= 0.05 and self.torque_peak <= 95.0
            ),
        )


def run_benchmark(profile_fast=False, policy_path=None, output=None, repeats=5):
    before = protections()
    policy, action_dim = load_policy(policy_path)
    if hasattr(policy, "bind"):
        report = {}
        for clip in range(3):
            cases = []
            for _ in range(repeats):
                env, obs = setup(True)
                cases.append(FastRuntimeLoop(env).episode(obs, policy.bind(env, lambda t: (clip,t))))
            report[f"clip{clip}"] = cases
            print(f"Clip {clip} fast RTF {[round(case['rtf'], 3) for case in cases]}", flush=True)
        assert protections() == before
        path = output or HERE / "runtime_fast_motion_r2.json"
        path.write_text(json.dumps(dict(cases=report,protected=before,policy_action_dim=action_dim),indent=2),
                        encoding="utf-8")
        if not all(case["passed"] for runs in report.values() for case in runs):
            raise RuntimeError("R2 fast runtime fixture failed")
        return
    result = {}
    for label, independent in (("palm_support", False), ("feet_only", True)):
        # Oracle baseline once (untimed reference)
        _, old_rows, old_obs = baseline(*setup(independent), policy)

        # Strict Oracle parity check on FastRuntimeLoop
        env_chk, obs_chk = setup(independent)
        parity_res = FastRuntimeLoop(env_chk).episode(obs_chk, policy, oracle=(old_rows, old_obs))
        assert parity_res["passed"], (label, parity_res)

        # 5 interleaved repetitions comparing previous runtime_only vs runtime_fast
        prev_runs, fast_runs = [], []
        for cycle in range(repeats):
            if cycle % 2 == 0:
                env_a, obs_a = setup(independent)
                prev_runs.append(RuntimeLoop(env_a).episode(obs_a, policy))
                env_b, obs_b = setup(independent)
                fast_runs.append(FastRuntimeLoop(env_b).episode(obs_b, policy))
            else:
                env_b, obs_b = setup(independent)
                fast_runs.append(FastRuntimeLoop(env_b).episode(obs_b, policy))
                env_a, obs_a = setup(independent)
                prev_runs.append(RuntimeLoop(env_a).episode(obs_a, policy))

        assert all(r["passed"] for r in prev_runs) and all(r["passed"] for r in fast_runs)

        entry = dict(
            prev_runtime_runs=prev_runs,
            fast_runtime_runs=fast_runs,
            prev_rtf_median=float(np.median([r["rtf"] for r in prev_runs])),
            prev_rtf_min=float(min(r["rtf"] for r in prev_runs)),
            prev_rtf_max=float(max(r["rtf"] for r in prev_runs)),
            fast_rtf_median=float(np.median([r["rtf"] for r in fast_runs])),
            fast_rtf_min=float(min(r["rtf"] for r in fast_runs)),
            fast_rtf_max=float(max(r["rtf"] for r in fast_runs)),
            fast_wall_median_s=float(np.median([r["wall_s"] for r in fast_runs])),
            fast_cpu_median_s=float(np.median([r["cpu_s"] for r in fast_runs])),
            oracle_parity=dict(
                exact_policy_observations=150,
                matched_physics_frames=1501,
                passed=True,
                peak_tau_nm=parity_res["peak_tau_nm"],
                min_foot_n=parity_res["min_foot_n"],
                peak_foot_slip_mm_s=parity_res["peak_foot_slip_mm_s"],
                allocator_status=parity_res["allocator_status"],
            ),
        )

        if profile_fast:
            env_p, obs_p = setup(independent)
            loop_p = FastRuntimeLoop(env_p)
            prof = cProfile.Profile()
            prof.enable()
            prof_res = loop_p.episode(obs_p, policy)
            prof.disable()
            assert prof_res["passed"]
            entry["fast_profile"] = dict(
                wall_s=prof_res["wall_s"],
                cpu_s=prof_res["cpu_s"],
                rtf=prof_res["rtf"],
                top_self_time=profile_rows(prof, limit=25),
            )

        result[label] = entry
        print(
            f"{label}: prev_rtf={entry['prev_rtf_median']:.3f} [{entry['prev_rtf_min']:.3f}, {entry['prev_rtf_max']:.3f}] "
            f"-> fast_rtf={entry['fast_rtf_median']:.3f} [{entry['fast_rtf_min']:.3f}, {entry['fast_rtf_max']:.3f}] "
            f"(wall_med={entry['fast_wall_median_s']:.3f}s, parity=150/150 & 1501/1501)",
            flush=True,
        )

    assert protections() == before
    result["protected"] = before
    result["policy_action_dim"] = action_dim
    (output or HERE / ("runtime_fast.json" if policy_path is None else "runtime_fast_arm41.json")).write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--profile", action="store_true")
    from pathlib import Path

    parser.add_argument("--policy-npz", type=Path)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--repeats", type=int, default=5)
    args = parser.parse_args()
    if args.repeats < 1:
        parser.error("--repeats must be positive")
    run_benchmark(args.profile, args.policy_npz, args.output, args.repeats)


if __name__ == "__main__":
    main()

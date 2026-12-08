"""Runtime definitions copied verbatim from signed-off g1_contact_control.py."""

from dataclasses import asdict, dataclass
import hashlib
import json
import math
from types import SimpleNamespace

import mujoco as mj
import numpy as np
from scipy.optimize._highspy import _core as highs_core

from .frozen_scene import Budget, signed_margin


DT = .002


LIMIT = 3100


ENDS = ('L_foot', 'R_foot', 'L_palm', 'R_palm')


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def vec(a):
    return tuple(float(x) for x in np.asarray(a).ravel())


def matrix(a):
    return tuple(vec(row) for row in np.asarray(a))


def encode(value):
    return json.dumps(value, sort_keys=True, separators=(',', ':'), allow_nan=False)


def fingerprint(value):
    return hashlib.sha256(encode(value).encode('utf-8')).hexdigest()


class StepBudget(Budget):
    def step(self, model, data):
        require(self.n < LIMIT, '3100-step hard limit')
        super().step(model, data)


@dataclass(frozen=True)
class Contact:
    index: int
    end: str
    pair: tuple
    point: tuple
    frame_on_robot: tuple
    mu: tuple
    distance: float
    solved: bool
    normal_n: float
    force_world: tuple
    moment_world: tuple
    slip_mps: object
    jacobian: tuple


@dataclass(frozen=True)
class Endpoint:
    name: str
    status: str
    normal_n: float
    force_world: tuple
    slip_mps: object
    slip_valid: bool


@dataclass(frozen=True)
class L2:
    generation: str
    time: float
    qpos: tuple
    qvel: tuple
    ctrl: tuple
    bias: tuple
    pelvis_rotation: tuple
    pelvis_omega: tuple
    pelvis_up: float
    root_speed: float
    head_z: float
    com: tuple
    com_velocity: tuple
    com_acceleration: tuple
    mass_times_acceleration: tuple
    contacts: tuple
    endpoints: tuple
    seat_relative: tuple
    foot_xy_margin: object
    joint_xy_margin_diagnostic_only: object
    external_force_including_gravity: tuple
    external_moment_about_com: tuple
    force_balance_residual: tuple
    fixture_transmission: tuple
    other_external_contacts: tuple
    legacy_hand_jacobian: tuple
    right_foot_height: float
    right_foot_normal_velocity: float
    right_foot_normal_jacobian: tuple
    right_leg_driven_dofs: tuple
    right_foot_normal_acceleration_per_torque: tuple
    left_arm_driven_dofs: tuple
    left_palm_xy_acceleration_per_torque: tuple


@dataclass(frozen=True)
class Config:
    dof: tuple
    qid: tuple
    gear: tuple
    reference: tuple
    com_target: tuple
    gravity: tuple
    mass: float
    inertia: tuple
    joint_kp: float = 105.
    joint_kd: float = 5.
    com_kp: float = 10.
    com_kd: float = 5.
    attitude_kp: float = 20.
    attitude_kd: float = 8.
    torque_limit: float = 95.
    moment_length_m: float = .5
    cone_rays: int = 8
    enable_palm_null: bool = False
    qp_w_wrench: float = 50.
    qp_w_ft: float = 1.
    qp_w_fn: float = .2
    qp_c_deficit_norm: float = 100.
    qp_w_deficit_norm: float = 1.
    pelvis_rotation_target: tuple = ((1., 0., 0.), (0., 1., 0.), (0., 0., 1.))
    left_swing: float = 0.
    right_swing: float = 0.
    swing_torque: tuple = ()
    swing_targets: tuple = ()
    qp_iteration_limit: int | None = None


def robot_bodies(model, root):
    result = {root}
    for body in range(root + 1, model.nbody):
        if int(model.body_parentid[body]) in result:
            result.add(body)
    return tuple(sorted(result))


def observe(model, data, rig, bodies, generation, *, compact=False, reaction_only=False,
            need_palm_null=False):
    """Fresh mj_forward required; immutable copies only, never retained mjData views."""
    root = model.body('Pelvis').id
    mass = float(model.body_subtreemass[root])
    com = data.subtree_com[root].copy()
    velocity, acceleration = np.zeros(3), np.zeros(3)
    inertia = np.zeros((3, 3))
    for body in (() if reaction_only else bodies):
        jp, jr = (np.zeros((3, model.nv)) for _ in range(2))
        mj.mj_jacBodyCom(model, data, jp, jr, body)
        weight = float(model.body_mass[body])
        velocity += weight * (jp @ data.qvel)
        if not compact:
            dp, dr = (np.zeros((3, model.nv)) for _ in range(2))
            mj.mj_jacDot(model, data, dp, dr, data.xipos[body], body)
            acceleration += weight * (jp @ data.qacc + dp @ data.qvel)
            rotation = data.ximat[body].reshape(3, 3)
            offset = data.xipos[body] - com
            inertia += rotation @ np.diag(model.body_inertia[body]) @ rotation.T
            inertia += weight * (np.dot(offset, offset) * np.eye(3) - np.outer(offset, offset))
    velocity /= mass
    acceleration /= mass
    if not reaction_only:
        jp, jr = np.zeros((3, model.nv)), np.zeros((3, model.nv))
        mj.mj_jacBody(model, data, jp, jr, root)
        omega = jr @ data.qvel
        hand_jac = np.zeros((3, model.nv))
        mj.mj_jac(model, data, hand_jac, None, data.geom_xpos[rig.hand],
                  int(model.geom_bodyid[rig.hand]))
    hand_geoms = {model.body(s + '_Hand').geomadr[0]: s + '_palm' for s in ('L', 'R')}
    named = {int(g): s + '_foot' for g, s in rig.foot_side.items()}
    named.update({int(g): label for g, label in hand_geoms.items()})
    contacts, others, transmissions = [], [], []
    external = mass * model.opt.gravity.copy()
    moment = np.zeros(3)
    for index in range(data.ncon):
        c = data.contact[index]
        a, b = map(int, c.geom)
        ba, bb = int(model.geom_bodyid[a]), int(model.geom_bodyid[b])
        inside_a, inside_b = ba in bodies, bb in bodies
        if inside_a == inside_b:
            continue
        geom, body, surface, sign = (a, ba, b, -1.) if inside_a else (b, bb, a, 1.)
        frame = sign * c.frame.reshape(3, 3)
        wrench = np.zeros(6)
        solved = c.efc_address >= 0
        if solved:
            mj.mj_contactForce(model, data, index, wrench)
        force, spin = frame.T @ wrench[:3], frame.T @ wrench[3:]
        if not compact:
            external += force
            moment += np.cross(c.pos - com, force) + spin
        jac, surface_jac = np.zeros((3, model.nv)), np.zeros((3, model.nv))
        mj.mj_jac(model, data, jac, None, c.pos, body)
        mj.mj_jac(model, data, surface_jac, None, c.pos, int(model.geom_bodyid[surface]))
        slip = float(np.linalg.norm(frame[1:] @ (jac - surface_jac) @ data.qvel)) if solved else None
        end = named.get(geom, 'other')
        # A palm only joins allocation on its real pad contact, a foot on the floor.
        expected_surface = rig.floor if end.endswith('_foot') else rig.pad
        eligible = end != 'other' and surface == expected_surface
        record = Contact(index, end if eligible else 'other', (a, b), vec(c.pos),
                         matrix(frame), vec(c.friction[:2]), float(c.dist), solved,
                         max(0., float(wrench[0])), vec(force), vec(spin), slip,
                         () if reaction_only else matrix(jac))
        (contacts if eligible else others).append(record)
        if not compact and surface in (rig.floor, rig.pad):
            transmissions.append((index, model.geom(surface).name, vec(c.pos),
                                  vec(force), vec(-force), vec(spin), vec(-spin)))
    endpoints = []
    for name in ENDS:
        matches = [c for c in contacts if c.end == name]
        loaded = [c for c in matches if c.solved and c.normal_n > 1.]
        solved = [c for c in matches if c.solved]
        endpoints.append(Endpoint(name, 'loaded' if loaded else 'unloaded' if solved
                                  else 'unsolved' if matches else 'uncontacted',
                                  sum(c.normal_n for c in matches),
                                  vec(np.sum([c.force_world for c in matches], axis=0)) if matches else (0., 0., 0.),
                                  max((c.slip_mps for c in loaded), default=None), bool(loaded)))
    loaded = [c for c in contacts if c.solved and c.normal_n > 1.]
    feet = [c.point[:2] for c in loaded if c.end.endswith('_foot')]
    if reaction_only:
        return SimpleNamespace(
            pelvis_up=float(data.xmat[root, 8]), root_speed=float(np.linalg.norm(data.qvel[:3])),
            head_z=float(data.body('Head').xpos[2]), com=vec(com),
            endpoints=endpoints, other_external_contacts=others,
            foot_xy_margin=signed_margin(feet, com[:2]),
            joint_xy_margin_diagnostic_only=signed_margin([c.point[:2] for c in loaded], com[:2]),
        ), None
    pad_rotation = data.geom_xmat[rig.pad].reshape(3, 3)
    size = model.geom_size[rig.pad]
    # Seat edge means the existing palm_pad top rectangle; no invented seat geometry.
    relative = []
    for name, point in (() if compact else [('pelvis', data.xpos[root]), ('com', com)] + [
            (s + '_palm', data.geom_xpos[int(g)]) for g, s in
            ((model.body(s + '_Hand').geomadr[0], s) for s in ('L', 'R'))]):
        local = pad_rotation.T @ (point - data.geom_xpos[rig.pad])
        relative.append((name, vec(local), float(size[0] - abs(local[0])),
                         float(size[1] - abs(local[1])), float(local[2] - size[2])))
    right_foot_candidates = []
    for geom, side in rig.foot_side.items():
        if side != 'R' or model.geom_type[geom] != mj.mjtGeom.mjGEOM_BOX:
            continue
        center = data.geom_xpos[geom]
        rotation = data.geom_xmat[geom].reshape(3, 3)
        size = model.geom_size[geom]
        vertical = rotation[2]
        height = float(center[2] - np.abs(vertical) @ size)
        body = int(model.geom_bodyid[geom])
        angular_jacobian = np.zeros((3, model.nv))
        mj.mj_jac(model, data, None, angular_jacobian, center, body)
        box_omega = angular_jacobian @ data.qvel
        vertical_rate = np.cross(box_omega, rotation.T)[:, 2]
        corner_direction = np.where(
            (np.abs(vertical) <= 1e-12) & (vertical_rate != 0.0), vertical_rate, vertical)
        local = np.where(corner_direction < 0.0, size, -size)
        point = center + rotation @ local
        point_jacobian = np.zeros((3, model.nv))
        mj.mj_jac(model, data, point_jacobian, None, point, body)
        normal_jacobian = point_jacobian[2]
        normal_velocity = float(normal_jacobian @ data.qvel)
        right_foot_candidates.append((height, normal_velocity, geom, normal_jacobian))
    foot_height, foot_normal_velocity, _, normal_jacobian = min(
        right_foot_candidates, key=lambda candidate: candidate[:3])
    # Local free-mass sensitivity; contact constraints are not included.
    mass_matrix = np.empty((model.nv, model.nv))
    mj.mj_fullM(model, data, mass_matrix)
    try:
        normal_acceleration_per_torque = np.linalg.solve(mass_matrix.T, normal_jacobian)
    except np.linalg.LinAlgError:
        normal_acceleration_per_torque = np.empty(0)
    floor_z = data.geom_xpos[rig.floor, 2] + model.geom_size[rig.floor, 2]
    right_leg_dofs = {
        int(model.joint(f'R_{joint}_{axis}').dofadr[0])
        for joint in ('Hip', 'Knee', 'Ankle', 'Toe')
        for axis in ('x', 'y', 'z')
    } & set(rig.dof)
    left_arm_dofs = {
        int(model.joint(f'L_{joint}_{axis}').dofadr[0])
        for joint in ('Thorax', 'Shoulder', 'Elbow', 'Wrist', 'Hand')
        for axis in ('x', 'y', 'z')
    } & set(rig.dof)
    active_left_palm = [c for c in contacts if c.end == 'L_palm' and c.solved and c.normal_n > 1.]
    if active_left_palm and (not compact or need_palm_null):
        palm_weights = np.array([c.normal_n for c in active_left_palm], dtype=float)
        palm_xy_jac = (sum(w * np.array(c.jacobian)[:2, :] for w, c in zip(palm_weights, active_left_palm))
                       / np.sum(palm_weights))
        try:
            left_palm_xy_accel_per_torque = matrix(np.linalg.solve(mass_matrix.T, palm_xy_jac.T).T)
        except np.linalg.LinAlgError:
            left_palm_xy_accel_per_torque = ()
    else:
        left_palm_xy_accel_per_torque = ()

    result = L2(generation, float(data.time), vec(data.qpos), vec(data.qvel), vec(data.ctrl),
                vec(data.qfrc_bias), matrix(data.xmat[root].reshape(3, 3)), vec(omega),
                float(data.xmat[root, 8]), float(np.linalg.norm(data.qvel[:3])),
                float(data.body('Head').xpos[2]), vec(com), vec(velocity), vec(acceleration),
                vec(mass * acceleration), tuple(contacts), tuple(endpoints), tuple(relative),
                None if compact else signed_margin(feet, com[:2]),
                None if compact else signed_margin([c.point[:2] for c in loaded], com[:2]),
                vec(external), vec(moment), vec(mass * acceleration - external),
                tuple(transmissions), tuple(others), matrix(hand_jac),
                float(foot_height - floor_z), foot_normal_velocity,
                vec(normal_jacobian), tuple(sorted(right_leg_dofs)),
                vec(normal_acceleration_per_torque), tuple(sorted(left_arm_dofs)),
                left_palm_xy_accel_per_torque)
    return result, inertia


def control(snapshot, config, branch, *, compact=False, feet_only=False):
    """Pure controller: this generation's immutable L2 and a fixed Config only."""
    qid, dof = np.array(config.qid), np.array(config.dof)
    q, v = np.array(snapshot.qpos), np.array(snapshot.qvel)
    pd = config.joint_kp * (np.array(config.reference)[qid] - q[qid]) - config.joint_kd * v[dof]
    allocation = []
    desired, achieved = np.zeros(6), np.zeros(6)
    solver_success, fallback_reason = None, None
    solver_diagnostics = None
    touchdown_telemetry = {}
    endpoint_loads = [dict(end=name, predicted_normal_n=None, deficit_n=None) for name in ENDS[:3]]
    if branch == 'A':
        raw = pd - 115. * np.array(snapshot.legacy_hand_jacobian)[2, dof]
        mode = 'historical_PD_and_115N_palm_request'
    else:
        acceleration = (config.com_kp * (np.array(config.com_target) - snapshot.com)
                        - config.com_kd * np.array(snapshot.com_velocity))
        desired[:3] = config.mass * (acceleration - config.gravity)
        rotation = np.array(snapshot.pelvis_rotation)
        target_rotation = np.array(config.pelvis_rotation_target)
        r_err = target_rotation @ rotation.T
        skew = .5 * (r_err - r_err.T)
        error = np.array([skew[2, 1], skew[0, 2], skew[1, 0]])
        desired[3:] = np.array(config.inertia) @ (
            config.attitude_kp * error - config.attitude_kd * np.array(snapshot.pelvis_omega))
        right_normal_n = sum(
            max(0., contact.normal_n)
            for contact in snapshot.contacts
            if contact.end == 'R_foot' and contact.solved)
        base_torque = np.array(snapshot.bias)[dof] + pd
        if config.swing_torque:
            correction = np.asarray(config.swing_torque)
            driven = correction != 0.
            base_torque[driven] = np.clip(base_torque[driven] + correction[driven],
                                          -config.torque_limit, config.torque_limit)
        # Fade the swing-foot impedance as measured right-foot load reaches 25 N.
        load_fraction = np.clip(right_normal_n / 25., 0., 1.)
        touchdown_weight = (1. - load_fraction**2 * (3. - 2. * load_fraction)) * (1. - config.right_swing)
        height_error = max(0., snapshot.right_foot_height - .0005)
        normal_force = touchdown_weight * np.clip(
            -2500. * height_error - 35. * snapshot.right_foot_normal_velocity, -60., 15.)
        right_leg_mask = np.isin(dof, snapshot.right_leg_driven_dofs)
        normal_jacobian = np.asarray(snapshot.right_foot_normal_jacobian)
        right_leg_normal = normal_jacobian[dof[right_leg_mask]]
        touchdown_torque = np.clip(
            right_leg_normal * normal_force, -15., 15.)
        base_torque[right_leg_mask] += touchdown_torque
        posture_p_yield_weight = 0.
        if np.isfinite(right_normal_n):
            posture_p_yield_weight = 1.0 - config.right_swing
        posture_p_yield_delta = np.zeros_like(touchdown_torque)
        sensitivity = np.asarray(snapshot.right_foot_normal_acceleration_per_torque)
        if not np.isfinite(right_normal_n):
            posture_p_yield_status = 'invalid_load_gate'
        elif posture_p_yield_weight == 0.:
            posture_p_yield_status = 'load_gate_closed'
        elif (sensitivity.shape != v.shape
              or not np.all(np.isfinite(sensitivity))):
            posture_p_yield_status = 'invalid_sensitivity'
        else:
            right_leg_sensitivity = sensitivity[dof[right_leg_mask]]
            sensitivity_norm_sq = right_leg_sensitivity @ right_leg_sensitivity
            posture_p_yield_status = 'invalid_sensitivity'
            if np.isfinite(sensitivity_norm_sq) and sensitivity_norm_sq > 1e-12:
                posture_p = (
                    config.joint_kp * (np.array(config.reference)[qid] - q[qid])
                )[right_leg_mask]
                upward_projection = posture_p @ right_leg_sensitivity
                if not np.isfinite(upward_projection):
                    posture_p_yield_status = 'invalid_projection'
                elif upward_projection > 0.:
                    posture_p_yield_delta = (
                        -posture_p_yield_weight * upward_projection / sensitivity_norm_sq
                        * right_leg_sensitivity)
                    base_torque[right_leg_mask] += posture_p_yield_delta
                    posture_p_yield_status = 'yielded'
                else:
                    posture_p_yield_status = 'no_upward_projection'
        left_arm_mask = np.isin(dof, snapshot.left_arm_driven_dofs)
        palm_null_eps = 1e-8
        palm_null_delta = np.zeros(int(np.count_nonzero(left_arm_mask)), dtype=float)
        palm_null_pre = (0., 0.)
        palm_null_post = (0., 0.)
        palm_null_pre_norm = 0.
        palm_null_post_norm = 0.
        if not config.enable_palm_null:
            palm_null_status = 'disabled'
        elif not snapshot.left_palm_xy_acceleration_per_torque:
            palm_null_status = 'palm_inactive'
        else:
            palm_xy_full = np.asarray(snapshot.left_palm_xy_acceleration_per_torque, dtype=float)
            if (palm_xy_full.shape != (2, v.size)
                    or not np.all(np.isfinite(palm_xy_full))
                    or palm_null_delta.size == 0):
                palm_null_status = 'invalid_sensitivity'
            else:
                a_larm = palm_xy_full[:, dof[left_arm_mask]]
                tau_p_larm = (
                    config.joint_kp * (np.array(config.reference)[qid] - q[qid])
                )[left_arm_mask]
                pre_vec = a_larm @ tau_p_larm
                gram = a_larm @ a_larm.T + palm_null_eps * np.eye(2)
                try:
                    candidate_delta = -a_larm.T @ np.linalg.solve(gram, pre_vec)
                except np.linalg.LinAlgError:
                    candidate_delta = np.full_like(palm_null_delta, np.nan)
                if np.all(np.isfinite(candidate_delta)):
                    palm_null_delta = candidate_delta
                    base_torque[left_arm_mask] += palm_null_delta
                    post_vec = a_larm @ (tau_p_larm + palm_null_delta)
                    palm_null_pre = vec(pre_vec)
                    palm_null_post = vec(post_vec)
                    palm_null_pre_norm = float(np.linalg.norm(pre_vec))
                    palm_null_post_norm = float(np.linalg.norm(post_vec))
                    palm_null_status = 'projected'
                else:
                    palm_null_status = 'invalid_projection'
        # Failed allocations always use the auditable historical palm-pressure baseline.
        raw = base_torque.copy() if feet_only else pd - 115. * np.array(snapshot.legacy_hand_jacobian)[2, dof]
        solver_success = False
        mode = 'fallback_bias_PD' if feet_only else 'fallback_historical_PD_and_115N_palm_request'
        ends = ENDS[:2] if feet_only else ENDS[:3]
        target_loads = [25. * (1. - config.left_swing), 35. * (1. - config.right_swing)]
        if not feet_only:
            target_loads.append(25.)
        n_ends = len(ends)
        active = [c for c in snapshot.contacts if c.solved and c.normal_n > 1.
                  and (not feet_only or c.end in ends)]
        if active:
            n_c = len(active)
            n_f = 3 * n_c
            n_var = n_f + n_ends
            scale = np.array([1., 1., 1., 1. / config.moment_length_m,
                              1. / config.moment_length_m, 1. / config.moment_length_m])
            wrench_map_f = np.zeros((6, n_f))
            torque_map_f = np.zeros((base_torque.size, n_f))
            endpoint_map_f = np.zeros((n_ends, n_f))
            force_world_map_f = np.zeros((3 * n_c, n_f))
            wf_diag = np.zeros(n_f)
            cone_rows = []
            c_oct = math.cos(math.pi / config.cone_rays)
            com_arr = np.asarray(snapshot.com, dtype=float)
            for i, contact in enumerate(active):
                frame_t = np.asarray(contact.frame_on_robot, dtype=float).T
                r_vec = np.asarray(contact.point, dtype=float) - com_arr
                r_cross = np.array([[0., -r_vec[2], r_vec[1]],
                                    [r_vec[2], 0., -r_vec[0]],
                                    [-r_vec[1], r_vec[0], 0.]]) @ frame_t
                col = slice(3 * i, 3 * i + 3)
                wrench_map_f[:3, col] = frame_t
                wrench_map_f[3:, col] = r_cross
                force_world_map_f[3 * i:3 * i + 3, col] = frame_t
                torque_map_f[:, col] = np.asarray(contact.jacobian, dtype=float)[:, dof].T @ frame_t
                if contact.end in ends:
                    endpoint_map_f[ends.index(contact.end), 3 * i] = 1.
                wf_diag[3 * i] = config.qp_w_fn
                wf_diag[3 * i + 1] = config.qp_w_ft
                wf_diag[3 * i + 2] = config.qp_w_ft
                mu0, mu1 = float(contact.mu[0]), float(contact.mu[1])
                for m_idx in range(config.cone_rays):
                    phi = (2 * m_idx + 1) * math.pi / config.cone_rays
                    row = np.zeros(n_var)
                    row[3 * i] = -c_oct
                    row[3 * i + 1] = math.cos(phi) / mu0
                    row[3 * i + 2] = math.sin(phi) / mu1
                    cone_rows.append(row)

            # Stateless strictly-convex QP normalized by 1 / w_wrench^2 for O(1) gradients:
            # min 0.5*||scale*(A_w f - w_des)||_2^2 + 0.5*(1/w_wrench^2)*||W_f f||_2^2
            #     + 0.5*w_def^2*||d||_2^2 + c_def^T d
            aw_s = scale[:, None] * wrench_map_f
            w_s = scale * desired
            inv_ww2 = 1. / (config.qp_w_wrench ** 2)
            hess_mat = np.zeros((n_var, n_var))
            grad_vec = np.zeros(n_var)
            hess_mat[:n_f, :n_f] = aw_s.T @ aw_s + inv_ww2 * np.diag(wf_diag ** 2)
            grad_vec[:n_f] = -(aw_s.T @ w_s)
            hess_mat[n_f:, n_f:] = np.diag(np.full(n_ends, config.qp_w_deficit_norm ** 2))
            grad_vec[n_f:] = config.qp_c_deficit_norm
            hess_mat = .5 * (hess_mat + hess_mat.T)
            hess_eigs = None if compact else np.linalg.eigvalsh(hess_mat)

            a_cone = np.vstack(cone_rows)
            a_tq = np.hstack((torque_map_f, np.zeros((base_torque.size, n_ends))))
            a_end = np.hstack((endpoint_map_f, np.eye(n_ends)))
            a_all = np.vstack((a_cone, a_tq, a_end))
            inf = highs_core.kHighsInf
            row_lower = np.r_[np.full(len(cone_rows), -inf),
                              base_torque - config.torque_limit, target_loads]
            row_upper = np.r_[np.zeros(len(cone_rows)),
                              base_torque + config.torque_limit, np.full(n_ends, inf)]
            for i, swing in enumerate((config.left_swing, config.right_swing)):
                if swing:
                    # The endpoint row includes its support deficit. When unloading
                    # a foot, bound predicted force without bounding that slack.
                    row = np.r_[endpoint_map_f[i], np.zeros(n_ends)]
                    a_all = np.vstack((a_all, row))
                    row_lower = np.r_[row_lower, -inf]
                    row_upper = np.r_[row_upper, config.mass*(-config.gravity[2])*(1. - swing)]
            col_lower = np.full(n_var, -inf)
            col_upper = np.full(n_var, inf)
            for i in range(n_c):
                col_lower[3 * i] = 0.
            col_lower[n_f:] = 0.

            feasibility_tolerance = 1e-8
            solver_diagnostics = dict(
                method='highs-qp-active-set',
                objective='stateless_strictly_convex_QP',
                qp_w_wrench=config.qp_w_wrench,
                qp_w_ft=config.qp_w_ft,
                qp_w_fn=config.qp_w_fn,
                qp_c_deficit_norm=config.qp_c_deficit_norm,
                qp_w_deficit_norm=config.qp_w_deficit_norm,
                hessian_min_eig=None if compact else float(hess_eigs[0]),
                hessian_cond=None if compact else float(hess_eigs[-1] / max(hess_eigs[0], 1e-30)),
                endpoint_load_threshold_n=25.,
                planned_endpoint_normal_targets_n=target_loads,
                feasibility_tolerance=feasibility_tolerance,
                primal_violation=None,
                dual_stationarity=None,
                complementary_slackness=None,
                max_raw_constraint_residual=None)
            try:
                qp_model = highs_core.HighsModel()
                lp = qp_model.lp_
                lp.num_col_ = n_var
                lp.num_row_ = a_all.shape[0]
                lp.col_cost_ = grad_vec.tolist()
                lp.col_lower_ = col_lower.tolist()
                lp.col_upper_ = col_upper.tolist()
                lp.row_lower_ = row_lower.tolist()
                lp.row_upper_ = row_upper.tolist()
                lp.a_matrix_.format_ = highs_core.MatrixFormat.kColwise
                a_start, a_index, a_value = sparse_columns(a_all)
                lp.a_matrix_.start_ = a_start
                lp.a_matrix_.index_ = a_index
                lp.a_matrix_.value_ = a_value

                hess = qp_model.hessian_
                hess.dim_ = n_var
                hess.format_ = highs_core.HessianFormat.kTriangular
                h_start, h_index, h_value = sparse_columns(np.tril(hess_mat))
                hess.start_ = h_start
                hess.index_ = h_index
                hess.value_ = h_value

                solver = highs_core._Highs()
                solver.setOptionValue('output_flag', False)
                solver.setOptionValue('threads', 1)
                solver.setOptionValue('qp_regularization_value', 0.)
                if config.qp_iteration_limit is not None:
                    solver.setOptionValue('qp_iteration_limit', config.qp_iteration_limit)
                for opt_name in ('primal_feasibility_tolerance', 'dual_feasibility_tolerance',
                                 'primal_residual_tolerance', 'dual_residual_tolerance',
                                 'kkt_tolerance', 'optimality_tolerance'):
                    solver.setOptionValue(opt_name, 1e-11)
                pass_status = solver.passModel(qp_model)
                run_status = solver.run()
                model_status = solver.getModelStatus()
                reported_ok = (pass_status in (highs_core.HighsStatus.kOk,
                                               highs_core.HighsStatus.kWarning)
                               and run_status in (highs_core.HighsStatus.kOk,
                                                  highs_core.HighsStatus.kWarning)
                               and model_status == highs_core.HighsModelStatus.kOptimal)
                sol = solver.getSolution()
                x_sol = np.asarray(sol.col_value, dtype=float)
                y_dual = np.asarray(sol.row_dual, dtype=float)
                z_dual = np.asarray(sol.col_dual, dtype=float)
                f_sol = x_sol[:n_f]
                deficits = x_sol[n_f:]
                candidate_raw = base_torque - torque_map_f @ f_sol
                finite = bool(x_sol.size == n_var and np.all(np.isfinite(x_sol))
                              and np.all(np.isfinite(y_dual)) and np.all(np.isfinite(z_dual))
                              and np.all(np.isfinite(candidate_raw)))
                if finite:
                    ax = a_all @ x_sol
                    rl_fin = np.isfinite(row_lower)
                    ru_fin = np.isfinite(row_upper)
                    cl_fin = np.isfinite(col_lower)
                    cu_fin = np.isfinite(col_upper)
                    p_viol = max(
                        float(np.max(np.maximum(0., row_lower[rl_fin] - ax[rl_fin]))) if np.any(rl_fin) else 0.,
                        float(np.max(np.maximum(0., ax[ru_fin] - row_upper[ru_fin]))) if np.any(ru_fin) else 0.,
                        float(np.max(np.maximum(0., col_lower[cl_fin] - x_sol[cl_fin]))) if np.any(cl_fin) else 0.,
                        float(np.max(np.maximum(0., x_sol[cu_fin] - col_upper[cu_fin]))) if np.any(cu_fin) else 0.,
                    )
                    d_stat = float(np.max(np.abs(hess_mat @ x_sol + grad_vec - a_all.T @ y_dual - z_dual)))
                    comp_terms = [0.]
                    if np.any(rl_fin):
                        comp_terms.append(float(np.max(np.abs(np.maximum(0., y_dual[rl_fin]) * (ax[rl_fin] - row_lower[rl_fin])))))
                    if np.any(ru_fin):
                        comp_terms.append(float(np.max(np.abs(np.minimum(0., y_dual[ru_fin]) * (row_upper[ru_fin] - ax[ru_fin])))))
                    if np.any(cl_fin):
                        comp_terms.append(float(np.max(np.abs(np.maximum(0., z_dual[cl_fin]) * (x_sol[cl_fin] - col_lower[cl_fin])))))
                    if np.any(cu_fin):
                        comp_terms.append(float(np.max(np.abs(np.minimum(0., z_dual[cu_fin]) * (col_upper[cu_fin] - x_sol[cu_fin])))))
                    comp_slack = max(comp_terms)
                    worst = max(p_viol, d_stat)
                    feasible = bool(p_viol < feasibility_tolerance and d_stat < feasibility_tolerance)
                else:
                    p_viol, d_stat, comp_slack, worst, feasible = None, None, None, None, False

                info = solver.getInfo()
                solver_diagnostics.update(
                    reported_success=bool(reported_ok),
                    pass_status=str(pass_status),
                    run_status=str(run_status),
                    status=str(model_status),
                    iterations=int(info.qp_iteration_count),
                    contact_indices=[c.index for c in active],
                    max_demand=float(np.max(np.abs(candidate_raw))) if finite else None,
                    saturation=int(np.count_nonzero(np.abs(candidate_raw) >= config.torque_limit))
                    if finite else None,
                    constraints_satisfied=feasible,
                    primal_violation=p_viol,
                    dual_stationarity=d_stat,
                    complementary_slackness=comp_slack,
                    max_raw_constraint_residual=worst,
                    max_constraint_violation=p_viol,
                    max_raw_torque_constraint_residual=(
                        float(np.max(np.abs(candidate_raw) - config.torque_limit))
                        if finite else None))
                solver_success = bool(reported_ok and feasible)
                if solver_success:
                    raw = candidate_raw
                    achieved = wrench_map_f @ f_sol
                    forces = (force_world_map_f @ f_sol).reshape(-1, 3)
                    allocation = [dict(contact_index=c.index, end=c.end,
                                       point=c.point, force=vec(force))
                                  for c, force in zip(active, forces)]
                    predicted = endpoint_map_f @ f_sol
                    endpoint_loads = [dict(end=name, predicted_normal_n=float(predicted[i]),
                                            deficit_n=float(deficits[i]))
                                      for i, name in enumerate(ends)]
                    mode = 'bias_PD_minus_JT_HiGHS_stateless_QP_torque_constrained_contact_force'
                else:
                    fallback_reason = ('solver_unsuccessful' if not reported_ok
                                       else 'nonfinite_solution' if not finite
                                       else 'kkt_tolerance_violation')
            except Exception as exc:
                fallback_reason = 'solver_exception'
                solver_diagnostics.update(error_type=type(exc).__name__, message=str(exc))
        else:
            fallback_reason = 'no_measured_loaded_contacts'
        touchdown_telemetry['right_foot_touchdown'] = dict(
            height_m=float(snapshot.right_foot_height),
            normal_velocity_m_s=float(snapshot.right_foot_normal_velocity),
            measured_normal_n=float(right_normal_n), load_weight=float(touchdown_weight),
            requested_normal_force_n=float(normal_force),
            driven_dofs=[int(index) for index in dof[right_leg_mask]],
            requested_delta_torque_nm=vec(touchdown_torque),
            base_posture_p_yield_delta_torque_nm=vec(posture_p_yield_delta),
            posture_p_yield_weight=float(posture_p_yield_weight),
            posture_p_yield_status=posture_p_yield_status,
            included_in_solution=solver_success)
        touchdown_telemetry['left_arm_palm_null'] = dict(
            driven_dofs=[int(index) for index in dof[left_arm_mask]],
            delta_torque_nm=vec(palm_null_delta),
            pre_tangential_accel=palm_null_pre,
            post_tangential_accel=palm_null_post,
            pre_norm=palm_null_pre_norm,
            post_norm=palm_null_post_norm,
            eps=palm_null_eps,
            status=palm_null_status,
            included_in_solution=solver_success)
    applied = np.clip(raw, -config.torque_limit, config.torque_limit)
    return dict(input_generation=snapshot.generation,
                input_sha256=None if compact else fingerprint(asdict(snapshot)),
                mode=mode, raw_joint_torque=vec(raw), joint_torque=vec(applied),
                ctrl=vec(applied / config.gear), desired_wrench=vec(desired),
                allocated_wrench=vec(achieved), wrench_residual=vec(achieved - desired),
                allocation=allocation, saturated=int(np.count_nonzero(np.abs(raw) >= config.torque_limit)),
                solver_success=solver_success, fallback_reason=fallback_reason,
                endpoint_loads=endpoint_loads,
                solver_diagnostics=solver_diagnostics, max_demand=float(np.max(np.abs(raw))),
                **touchdown_telemetry)


def sparse_columns(matrix):
    """HiGHS compressed columns in the original column/row order."""
    cols, rows = np.nonzero(matrix.T)
    starts = np.r_[0, np.cumsum(np.bincount(cols, minlength=matrix.shape[1]))]
    return starts.tolist(), rows.tolist(), matrix[rows, cols].tolist()


def qualified(s):
    ends = {e.name: e for e in s.endpoints}
    required = [ends[name] for name in ('L_foot', 'R_foot', 'L_palm')]
    loaded = [e for e in s.endpoints if e.normal_n > 1.]
    return (s.pelvis_up >= .93 and s.root_speed <= .23
            and all(e.normal_n >= 25. for e in required)
            and all(e.slip_valid and e.slip_mps <= .05 for e in loaded)
            and not any(c.normal_n > 1. for c in s.other_external_contacts))

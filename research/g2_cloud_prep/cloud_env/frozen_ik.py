"""Runtime definitions copied verbatim from signed-off solve_wrist_clear_ik.py."""

import math

import mujoco as mj
import numpy as np

from . import frozen_scene as ab


def rot_error_world(R_cur: np.ndarray, R_des: np.ndarray) -> np.ndarray:
    R_err = R_des @ R_cur.T
    return 0.5 * np.array([R_err[2, 1] - R_err[1, 2],
                           R_err[0, 2] - R_err[2, 0],
                           R_err[1, 0] - R_err[0, 1]])


def rot_z(yaw_rad: float) -> np.ndarray:
    c, s = math.cos(yaw_rad), math.sin(yaw_rad)
    return np.array([[c, -s, 0.0], [s, c, 0.0], [0.0, 0.0, 1.0]])


def solve_same_branch_ik(rig, q0, la_xy, la_yaw, ra_xy, ra_yaw, palm_xy_target,
                         w_q0=1.0, w_spine_share=3.5, w_pelvis_y=8.0, pelvis_y_tgt=-0.16,
                         w_pelvis_rot=1.0, w_larm_q0_mult=2.2, w_wrist_q0_mult=7.0,
                         w_hip_q0_mult=1.3, w_spine_q0_mult=1.0,
                         lw_clear_m=0.005, eps_c=0.00015, max_iters=350):
    """2-level prioritized pure-kinematics IK anchored at q0 (identical to G1-REF-SYNC-17)."""
    model = rig.model
    pelvis = model.body("Pelvis").id
    dof, qid = rig.dof, rig.qid
    q_nom = rig.reference.copy()

    la_g, ra_g = ab.body_geom(model, "L_Ankle"), ab.body_geom(model, "R_Ankle")
    lw_g, lh_g = ab.body_geom(model, "L_Wrist"), ab.body_geom(model, "L_Hand")
    la_b, ra_b = int(model.geom_bodyid[la_g]), int(model.geom_bodyid[ra_g])
    lw_b, lh_b = int(model.geom_bodyid[lw_g]), int(model.geom_bodyid[lh_g])

    floor_z = float(model.geom_pos[rig.floor, 2] + model.geom_size[rig.floor, 2])
    pad_pos = np.array(rig.pad_position, dtype=float)
    pad_top_z = float(pad_pos[2] + model.geom_size[rig.pad, 2])
    lh_sz = model.geom_size[lh_g].copy()

    R_la_des = rot_z(la_yaw)
    R_ra_des = rot_z(ra_yaw)
    la_target = np.array([la_xy[0], la_xy[1], floor_z + model.geom_size[la_g, 2] - eps_c])
    ra_target = np.array([ra_xy[0], ra_xy[1], floor_z + model.geom_size[ra_g, 2] - eps_c])
    palm_xy_target = np.asarray(palm_xy_target, dtype=float)

    jids = model.actuator_trnid[:, 0]
    j_lo, j_hi = model.jnt_range[jids, 0].copy(), model.jnt_range[jids, 1].copy()
    j_lim = model.jnt_limited[jids].astype(bool)
    jnames = [model.joint(int(jid)).name for jid in jids]
    name_to_idx = {n: i for i, n in enumerate(jnames)}
    toe_indices = [i for i, n in enumerate(jnames) if "_Toe_" in n]

    R_pel_q0 = np.zeros(9)
    mj.mju_quat2Mat(R_pel_q0, q0[3:7])
    R_pel_q0 = R_pel_q0.reshape(3, 3)

    w_vec = np.full(len(dof), w_q0, dtype=float)
    for i, n in enumerate(jnames):
        if n.startswith(("L_Wrist_", "L_Hand_")):
            w_vec[i] = w_q0 * w_wrist_q0_mult
        elif n.startswith(("L_Thorax_", "L_Shoulder_", "L_Elbow_")):
            w_vec[i] = w_q0 * w_larm_q0_mult
        elif n.startswith(("L_Hip_", "R_Hip_")):
            w_vec[i] = w_q0 * w_hip_q0_mult
        elif n.startswith(("Torso_", "Spine_", "Chest_")):
            w_vec[i] = w_q0 * w_spine_q0_mult

    d = mj.MjData(model)
    d.qpos[:] = q0.copy()
    d.qvel[:] = 0.0

    for it in range(max_iters):
        mj.mj_kinematics(model, d)
        mj.mj_comPos(model, d)

        J1_rows, e1_rows = [], []
        for gid, bid, tgt, R_des in ((la_g, la_b, la_target, R_la_des),
                                     (ra_g, ra_b, ra_target, R_ra_des)):
            jp, jr = np.zeros((3, model.nv)), np.zeros((3, model.nv))
            mj.mj_jac(model, d, jp, jr, d.geom_xpos[gid], bid)
            J1_rows.append(jp); e1_rows.append(tgt - d.geom_xpos[gid])
            J1_rows.append(jr); e1_rows.append(rot_error_world(d.geom_xmat[gid].reshape(3, 3), R_des))

        R_lh = d.geom_xmat[lh_g].reshape(3, 3)
        c_lh = d.geom_xpos[lh_g]
        s_y = 1.0 if R_lh[2, 1] <= 0.0 else -1.0
        s_z = -1.0 if R_lh[2, 2] >= 0.0 else 1.0
        p_edge = c_lh + R_lh @ np.array([0.0, s_y * lh_sz[1], s_z * lh_sz[2]])
        jp_c, jr_c = np.zeros((3, model.nv)), np.zeros((3, model.nv))
        mj.mj_jac(model, d, jp_c, jr_c, c_lh, lh_b)
        jp_e = np.zeros((3, model.nv))
        mj.mj_jac(model, d, jp_e, None, p_edge, lh_b)
        J1_rows.append(jp_c[:2, :]); e1_rows.append(palm_xy_target - c_lh[:2])
        J1_rows.append(jp_e[2:3, :]); e1_rows.append(np.array([(pad_top_z - eps_c) - p_edge[2]]))
        x_axis = R_lh[:, 0]
        j_level = np.cross(x_axis, np.array([0.0, 0.0, 1.0])) @ jr_c
        J1_rows.append(j_level[None, :]); e1_rows.append(np.array([-x_axis[2]]))

        R_lw = d.geom_xmat[lw_g].reshape(3, 3)
        lw_bot_z = float(d.geom_xpos[lw_g, 2] - model.geom_size[lw_g, 0] - model.geom_size[lw_g, 1] * abs(R_lw[2, 2]))
        if lw_bot_z < pad_top_z + lw_clear_m:
            jp_w = np.zeros((3, model.nv))
            mj.mj_jac(model, d, jp_w, None, d.geom_xpos[lw_g], lw_b)
            J1_rows.append(jp_w[2:3, :]); e1_rows.append(np.array([pad_top_z + lw_clear_m - lw_bot_z]))

        J_toe = np.zeros((len(toe_indices), model.nv))
        e_toe = np.zeros(len(toe_indices))
        for k, idx in enumerate(toe_indices):
            J_toe[k, dof[idx]] = 1.0
            e_toe[k] = q_nom[qid[idx]] - d.qpos[qid[idx]]
        J1_rows.append(J_toe); e1_rows.append(e_toe)

        J1 = np.vstack(J1_rows)
        e1 = np.concatenate(e1_rows)
        J1_pinv = J1.T @ np.linalg.solve(J1 @ J1.T + 1e-6 * np.eye(J1.shape[0]), np.eye(J1.shape[0]))
        dq1 = J1_pinv @ e1
        N1 = np.eye(model.nv) - J1_pinv @ J1

        if it < max_iters - 40:
            J2_rows, e2_rows = [], []
            J_reg = np.zeros((len(dof), model.nv))
            e_reg = np.zeros(len(dof))
            for i in range(len(dof)):
                J_reg[i, dof[i]] = w_vec[i]
                e_reg[i] = w_vec[i] * (q0[qid[i]] - d.qpos[qid[i]])
            J2_rows.append(J_reg); e2_rows.append(e_reg)

            if w_pelvis_rot > 0:
                jp_p, jr_p = np.zeros((3, model.nv)), np.zeros((3, model.nv))
                mj.mj_jacBody(model, d, jp_p, jr_p, pelvis)
                J2_rows.append(w_pelvis_rot * jr_p)
                e2_rows.append(w_pelvis_rot * rot_error_world(d.xmat[pelvis].reshape(3, 3), R_pel_q0))

            if w_pelvis_y > 0:
                jp_p, jr_p = np.zeros((3, model.nv)), np.zeros((3, model.nv))
                mj.mj_jacBody(model, d, jp_p, jr_p, pelvis)
                J2_rows.append(w_pelvis_y * jp_p[1:2, :])
                e2_rows.append(np.array([w_pelvis_y * (pelvis_y_tgt - d.xpos[pelvis, 1])]))

            if w_spine_share > 0:
                i_t, i_s, i_c = name_to_idx["Torso_x"], name_to_idx["Spine_x"], name_to_idx["Chest_x"]
                J_sp = np.zeros((2, model.nv)); e_sp = np.zeros(2)
                J_sp[0, dof[i_t]] = w_spine_share; J_sp[0, dof[i_s]] = -w_spine_share
                e_sp[0] = -w_spine_share * (d.qpos[qid[i_t]] - d.qpos[qid[i_s]])
                J_sp[1, dof[i_s]] = w_spine_share; J_sp[1, dof[i_c]] = -w_spine_share
                e_sp[1] = -w_spine_share * (d.qpos[qid[i_s]] - d.qpos[qid[i_c]])
                J2_rows.append(J_sp); e2_rows.append(e_sp)

            J2 = np.vstack(J2_rows); e2 = np.concatenate(e2_rows)
            A2 = J2 @ N1; b2 = e2 - J2 @ dq1
            z = np.linalg.solve(A2.T @ A2 + 5e-2 * np.eye(model.nv), A2.T @ b2)
            dq2 = N1 @ z
            ms2 = float(np.max(np.abs(dq2)))
            if ms2 > 0.025:
                dq2 *= 0.025 / ms2
        else:
            dq2 = np.zeros(model.nv)

        ms1 = float(np.max(np.abs(dq1)))
        if ms1 > 0.08:
            dq1 *= 0.08 / ms1
        dq = dq1 + dq2
        mj.mj_integratePos(model, d.qpos, dq, 1.0)
        for i in range(len(dof)):
            if j_lim[i]:
                d.qpos[qid[i]] = float(np.clip(d.qpos[qid[i]], j_lo[i] + 0.05, j_hi[i] - 0.05))
        d.qpos[3:7] /= np.linalg.norm(d.qpos[3:7])

        if it >= max_iters - 40 and float(np.linalg.norm(dq1)) < 1e-9 and float(np.linalg.norm(e1)) < 1e-9:
            break

    mj.mj_kinematics(model, d); mj.mj_comPos(model, d)
    pos_err = max(
        float(np.linalg.norm(la_target - d.geom_xpos[la_g])),
        float(np.linalg.norm(ra_target - d.geom_xpos[ra_g])),
        float(np.linalg.norm(palm_xy_target - d.geom_xpos[lh_g, :2])),
        abs((pad_top_z - eps_c) - ab.lower_box(model, d, lh_g)),
    )
    rot_err = max(
        float(np.linalg.norm(rot_error_world(d.geom_xmat[la_g].reshape(3, 3), R_la_des))),
        float(np.linalg.norm(rot_error_world(d.geom_xmat[ra_g].reshape(3, 3), R_ra_des))),
        abs(float(d.geom_xmat[lh_g].reshape(3, 3)[2, 0])),
    )
    return d.qpos.copy(), dict(iters=it + 1, pos_err_mm=pos_err * 1000.0, rot_err_deg=math.degrees(rot_err))

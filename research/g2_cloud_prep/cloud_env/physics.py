"""Shared G2 rollout operations with the frozen G1 controller and diagnostics."""

from dataclasses import replace
import math

import mujoco as mj
import numpy as np

from . import frozen_control as g
from . import frozen_scene as ab
from .terrain import build_rig


JOINT_LIMIT_NM = 95.0


KEYS = ("L_foot", "R_foot", "L_palm")


def swing_torque(model, data, rig, config, observed):
    torque = np.zeros(model.nu)
    for side, target, dofs in zip(("L", "R"), config.swing_targets,
                                  (None, observed.right_leg_driven_dofs)):
        weight = config.left_swing if side == "L" else config.right_swing
        if not weight:
            continue
        if dofs is None:
            dofs = [model.joint(f"L_{joint}_{axis}").dofadr[0]
                    for joint in ("Hip", "Knee", "Ankle", "Toe") for axis in ("x", "y", "z")]
        body = model.body(f"{side}_Ankle").id
        jac = np.zeros((3, model.nv))
        mj.mj_jacBody(model, data, jac, None, body)
        force = np.clip(1800.*(np.asarray(target) - data.xpos[body]) - 80.*(jac @ data.qvel),
                        -250., 250.)
        mask = np.isin(rig.dof, dofs)
        torque[mask] = weight*(jac[:, rig.dof[mask]].T @ force)
    return tuple(torque)


def warm_context(rig):
    ab.warmup(rig, g.StepBudget())
    bodies = g.robot_bodies(rig.model, rig.model.body("Pelvis").id)
    shared = ab.state_snapshot(rig.start)
    mj.mj_forward(rig.model, rig.start)
    _, inertia = g.observe(rig.model, rig.start, rig, bodies, "common:warmup")
    return rig, shared, bodies, inertia


def anchor(source):
    rig = build_rig(source, (0, 0), 101)
    rig.start.qvel[:] = 0
    ab.warmup(rig, g.StepBudget())
    d = mj.MjData(rig.model)
    d.qpos[:] = rig.start.qpos
    mj.mj_kinematics(rig.model, d)
    foot_args = []
    for name in ("L_Ankle", "R_Ankle"):
        geom = ab.body_geom(rig.model, name)
        rot = d.geom_xmat[geom].reshape(3, 3)
        foot_args.extend((d.geom_xpos[geom, :2].copy(), math.atan2(rot[1, 0], rot[0, 0])))
    return d.qpos.copy(), foot_args, float(d.geom_xpos[rig.hand, 0])


def config_for(context, ref):
    rig, _, _, inertia = context
    model = rig.model
    rot = np.zeros(9)
    mj.mju_quat2Mat(rot, np.asarray(ref["pelvis_quat_eq"]))
    return g.Config(
        tuple(map(int, rig.dof)), tuple(map(int, rig.qid)), g.vec(rig.gear),
        g.vec(ref["q_eq"]), g.vec(ref["com_eq_m"]), g.vec(model.opt.gravity),
        float(model.body_subtreemass[model.body("Pelvis").id]), g.matrix(inertia),
        enable_palm_null=False, pelvis_rotation_target=g.matrix(rot.reshape(3, 3)),
    )


def frame(rig, data, bodies, config, index, mode="A", *, optimized=True, feet_only=False):
    model = rig.model
    mj.mj_forward(model, data)
    if mode == "A":
        before, _ = g.observe(model, data, rig, bodies, f"B:{index}:input",
                              compact=optimized, need_palm_null=config.enable_palm_null)
        if config.swing_targets:
            config = replace(config, swing_torque=swing_torque(model, data, rig, config, before))
        cmd = g.control(before, config, "B", compact=optimized, feet_only=feet_only)
        torque = np.asarray(cmd["joint_torque"])
        data.ctrl[:] = cmd["ctrl"]
    else:
        torque = np.clip(config.joint_kp * (np.asarray(config.reference)[rig.qid] - data.qpos[rig.qid])
                         - config.joint_kd * data.qvel[rig.dof], -JOINT_LIMIT_NM, JOINT_LIMIT_NM)
        cmd = None
        data.ctrl[:] = torque / rig.gear
    mj.mj_forward(model, data)
    measured = data.qfrc_actuator[rig.dof]
    peak = float(np.max(np.abs(measured)))
    if peak > JOINT_LIMIT_NM or np.any(data.qfrc_actuator[:6] != 0):
        raise RuntimeError(f"Frame {index}: actuator hard constraint violated ({peak:.17g} N·m)")
    if not np.allclose(measured, torque, atol=1e-7):
        raise RuntimeError(f"Frame {index}: actuator torque mismatch")
    reaction, _ = g.observe(model, data, rig, bodies, f"B:{index}:reaction",
                            compact=optimized, reaction_only=optimized)
    endpoints = {end.name: end for end in reaction.endpoints}
    diag = (cmd["solver_diagnostics"] or {}) if cmd else {}
    return dict(
        frame=index, t_s=index * g.DT, normal_n={k: endpoints[k].normal_n for k in KEYS},
        slip_mps={k: endpoints[k].slip_mps for k in KEYS},
        friction_utilization={
            k: math.hypot(*endpoints[k].force_world[:2]) / endpoints[k].normal_n
            if endpoints[k].normal_n > 1 else None for k in KEYS
        },
        min_wrist_dist_mm=1000 * float(mj.mj_geomDistance(
            model, data, ab.body_geom(model, "L_Wrist"), rig.pad, 1., np.zeros(6))),
        other_contacts=len(reaction.other_external_contacts),
        other_contact_max_n=max((c.normal_n for c in reaction.other_external_contacts), default=0.),
        peak_tau=peak, dof6_tau=float(measured[0]), qp_success=cmd["solver_success"] if cmd else None,
        qp_status=diag.get("status"), qp_failure=cmd["fallback_reason"] if cmd else None,
        primal_violation=diag.get("primal_violation"), dual_stationarity=diag.get("dual_stationarity"),
        complementary_slackness=diag.get("complementary_slackness"),
        qualified=bool(g.qualified(reaction) and (cmd is None or cmd["solver_success"])),
        fallen=bool(reaction.head_z < .72 or reaction.pelvis_up < .5),
        pelvis_up=reaction.pelvis_up, root_speed_mps=reaction.root_speed, head_z_m=reaction.head_z,
        foot_margin_m=reaction.foot_xy_margin, support_margin_m=reaction.joint_xy_margin_diagnostic_only,
        feet_only=feet_only, controller_mode=cmd["mode"] if cmd else "joint_PD",
    )


def summarize(seed, rows):
    tail = rows[1000:]
    count = sum(row["qualified"] for row in tail)
    successes = sum(row["qp_success"] is True for row in rows)
    residuals = {
        key: max((row[key] for row in rows if row[key] is not None), default=None)
        for key in ("primal_violation", "dual_stationarity", "complementary_slackness")
    }
    return dict(
        seed=seed, qualified_frames=count, acceptance_frames=len(tail),
        qualified_rate=count / len(tail), qp_success_frames=successes, qp_frames=len(rows),
        qp_success_rate=successes / len(rows), kkt_components_max=residuals,
        max_kkt_residual=max((r for r in residuals.values() if r is not None), default=None),
        min_normal_n={k: min(row["normal_n"][k] for row in tail) for k in KEYS},
        palm_peak_slip_mm_s=max((row["slip_mps"]["L_palm"] * 1000 for row in tail
                                if row["slip_mps"]["L_palm"] is not None), default=None),
        min_l_wrist_dist_mm=min(row["min_wrist_dist_mm"] for row in tail),
        min_l_wrist_dist_all_mm=min(row["min_wrist_dist_mm"] for row in rows),
        dof6_peak_nm=max(abs(row["dof6_tau"]) for row in tail),
        peak_tau_nm=max(row["peak_tau"] for row in rows),
        other_contacts_tail_frames=sum(row["other_contacts"] > 0 for row in tail),
        first_qp_failure=next((row["qp_failure"] for row in rows if not row["qp_success"]), None),
        first_fall_s=next((row["t_s"] for row in rows if row["fallen"]), None),
    )

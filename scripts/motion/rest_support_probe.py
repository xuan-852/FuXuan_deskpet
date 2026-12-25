"""Standalone MuJoCo fixed-controller probe for R06 (Gate 1 & Gate 2).

Uses the unmodified pinned `soma.xml` model (42.467 kg, 52 torque-limited motors)
with a flat floor plane (z = 0) and an optional rigid ledge box.
Strictly NO RL, NO training, NO cloud, NO baked sit poses, NO root snapping,
NO floor relocation, NO height-based clip selection.

Honest evaluation of:
  Gate 1 (dynamics & observation closed-loop under fixed PD control):
    - sustained real contact force transmission through hands/hips/feet
    - true COM displacement
    - steady standing with edge retained
    - explicit observation vector (proprioception, foot contact, local ledge geometry)
      without semantic booleans (no IsSeated / HasSupport)
  Gate 2 (generalization & counterfactual edge-removal under the SAME controller):
    - unseen ledge heights (0.42, 0.48, 0.54, 0.60 m)
    - unseen start offsets (dx=+0.05, dx=+0.10 m, yaw=+8 deg)
    - counterfactual edge-removal from identical initial state (qpos0, qvel0)
"""
import argparse
import hashlib
import json
from pathlib import Path
import sys
import xml.etree.ElementTree as ET


def build_mjcf(soma_xml_path, ledge=None, gravity=(0.0, 0.0, -9.81), timestep=0.002, zero_passive_spring=False):
    tree = ET.parse(soma_xml_path)
    root = tree.getroot()
    option = root.find("option")
    if option is None:
        option = ET.SubElement(root, "option")
    option.set("timestep", str(timestep))
    option.set("gravity", f"{gravity[0]} {gravity[1]} {gravity[2]}")
    option.set("integrator", "implicitfast")
    option.set("iterations", "50")

    if zero_passive_spring:
        for joint in root.iter("joint"):
            if "stiffness" in joint.attrib:
                joint.set("stiffness", "0")

    wb = root.find("worldbody")
    floor = ET.Element("geom", {
        "name": "floor", "type": "plane", "pos": "0 0 0", "size": "4 4 0.1",
        "contype": "1", "conaffinity": "1", "condim": "3", "friction": "0.9 0.005 0.0001",
    })
    wb.insert(0, floor)

    if ledge is not None:
        x_center, y_center, half_x, half_y, top_z = ledge
        half_z = top_z * 0.5
        box = ET.Element("geom", {
            "name": "ledge", "type": "box",
            "pos": f"{x_center:.4f} {y_center:.4f} {half_z:.4f}",
            "size": f"{half_x:.4f} {half_y:.4f} {half_z:.4f}",
            "contype": "1", "conaffinity": "1", "condim": "3", "friction": "0.9 0.005 0.0001",
        })
        wb.insert(1, box)

    return ET.tostring(root, encoding="unicode")


def make_index_maps(model):
    import numpy as np

    act_info = []
    for i in range(model.nu):
        j_id = int(model.actuator_trnid[i, 0])
        q_adr = int(model.jnt_qposadr[j_id])
        v_adr = int(model.jnt_dofadr[j_id])
        gear = float(model.actuator_gear[i, 0])
        j_name = model.joint(j_id).name
        lo, hi = (float(x) for x in model.jnt_range[j_id])
        act_info.append((i, j_name, q_adr, v_adr, gear, lo, hi))
    act_by_name = {name: item for item in act_info for name in [item[1]]}

    foot_geoms = set()
    hand_geoms = set()
    pelvis_thigh_geoms = set()
    for g in range(model.ngeom):
        gname = model.geom(g).name or ""
        if "Foot" in gname or "ToeBase" in gname:
            foot_geoms.add(g)
        elif "Hand" in gname:
            hand_geoms.add(g)
        elif gname in ("Hips", "LeftLeg", "RightLeg"):
            pelvis_thigh_geoms.add(g)
    left_foot = {g for g in foot_geoms if (model.geom(g).name or "").startswith("Left")}
    right_foot = {g for g in foot_geoms if (model.geom(g).name or "").startswith("Right")}
    return act_info, act_by_name, {
        "left_foot": left_foot,
        "right_foot": right_foot,
        "hand": hand_geoms,
        "hips_thigh": pelvis_thigh_geoms,
        "floor": model.geom("floor").id,
        "ledge": model.geom("ledge").id if "ledge" in [model.geom(i).name for i in range(model.ngeom)] else -1,
    }


def detect_flex_signs(model, data, act_by_name):
    """Verify exact joint rotation sign from forward kinematics (never guess signs)."""
    import mujoco
    import numpy as np

    def sign_for(jname, child_body, axis_idx, want_positive):
        _, _, q_adr, _, _, lo, hi = act_by_name[jname]
        base_q = data.qpos.copy()
        best_s, best_score = 1.0, -1e9
        parent_body = int(model.jnt_bodyid[int(model.actuator_trnid[act_by_name[jname][0], 0])])
        for sgn in (1.0, -1.0):
            ang = np.clip(sgn * 0.5, lo, hi)
            if abs(ang) < 0.05:
                continue
            data.qpos[:] = base_q
            data.qpos[q_adr] = ang
            mujoco.mj_forward(model, data)
            val = float(data.xpos[child_body, axis_idx] - data.xpos[parent_body, axis_idx])
            score = val if want_positive else -val
            if score > best_score:
                best_score = score
                best_s = sgn
        data.qpos[:] = base_q
        mujoco.mj_forward(model, data)
        return best_s

    r_shin_b = model.body("RightShin").id
    l_shin_b = model.body("LeftShin").id
    r_foot_b = model.body("RightFoot").id
    l_foot_b = model.body("LeftFoot").id
    r_hand_b = model.body("RightHand").id
    l_hand_b = model.body("LeftHand").id
    chest_b = model.body("Chest").id

    return dict(
        # Verified via FK on soma.xml (+X forward, +Y left, +Z up; qpos=0 is T-pose).
        hip_fwd_R=sign_for("RightLeg_x", r_shin_b, 0, True),
        hip_fwd_L=sign_for("LeftLeg_x", l_shin_b, 0, True),
        knee_flex_R=sign_for("RightShin_x", r_foot_b, 0, False),
        knee_flex_L=sign_for("LeftShin_x", l_foot_b, 0, False),
        ankle_dorsi_R=sign_for("RightFoot_x", model.body("RightToeBase").id, 2, True),
        ankle_dorsi_L=sign_for("LeftFoot_x", model.body("LeftToeBase").id, 2, True),
        spine_fwd=sign_for("Spine1_x", chest_b, 0, True),
        arm_down_R=sign_for("RightArm_y", r_hand_b, 2, False),
        arm_down_L=sign_for("LeftArm_y", l_hand_b, 2, False),
        arm_fwd_R=sign_for("RightArm_z", r_hand_b, 0, True),
        arm_fwd_L=sign_for("LeftArm_z", l_hand_b, 0, True),
        elbow_flex_R=sign_for("RightForeArm_z", r_hand_b, 2, True),
        elbow_flex_L=sign_for("LeftForeArm_z", l_hand_b, 2, True),
    )


def stand_qpos(model, data, x0=0.0, y0=0.0, yaw_deg=0.0, act_by_name=None, init_targets=None):
    import mujoco
    import numpy as np

    mujoco.mj_resetData(model, data)
    data.qpos[0] = x0
    data.qpos[1] = y0
    half = np.radians(yaw_deg) * 0.5
    data.qpos[3:7] = [np.cos(half), 0.0, 0.0, np.sin(half)]
    if act_by_name and init_targets:
        for jname, val in init_targets.items():
            _, _, q_adr, _, _, lo, hi = act_by_name[jname]
            data.qpos[q_adr] = float(np.clip(val, lo, hi))
    # Place lowest geom slightly above z=0 (0.002 m clearance).
    mujoco.mj_forward(model, data)
    min_z = min(
        float(data.geom_xpos[g, 2] - (model.geom_size[g, 0] if model.geom_type[g] in (2, 3) else 0.0))
        for g in range(model.ngeom) if model.geom(g).name not in ("floor", "ledge")
    )
    data.qpos[2] = -min_z + 0.002
    mujoco.mj_forward(model, data)
    return data.qpos.copy()


def measure_contacts(model, data, geoms):
    import mujoco
    import numpy as np

    left_fz = right_fz = hand_ledge_fz = hips_ledge_fz = hand_floor_fz = 0.0
    force = np.zeros(6)
    ledge_id = geoms["ledge"]
    floor_id = geoms["floor"]
    for ci in range(data.ncon):
        con = data.contact[ci]
        g1, g2 = int(con.geom1), int(con.geom2)
        if not (g1 in (floor_id, ledge_id) or g2 in (floor_id, ledge_id)):
            continue
        mujoco.mj_contactForce(model, data, ci, force)
        # In MuJoCo contact frame, force[0] is normal force magnitude (>= 0).
        fn = float(abs(force[0]))
        other = g2 if g1 in (floor_id, ledge_id) else g1
        surf = g1 if g1 in (floor_id, ledge_id) else g2
        if other in geoms["left_foot"]:
            left_fz += fn
        elif other in geoms["right_foot"]:
            right_fz += fn
        elif other in geoms["hand"]:
            if surf == ledge_id:
                hand_ledge_fz += fn
            else:
                hand_floor_fz += fn
        elif other in geoms["hips_thigh"] and surf == ledge_id:
            hips_ledge_fz += fn
    return dict(
        left_foot_fn_N=left_fz,
        right_foot_fn_N=right_fz,
        total_foot_fn_N=left_fz + right_fz,
        hips_thigh_ledge_fn_N=hips_ledge_fz,
        hand_ledge_fn_N=hand_ledge_fz,
        hand_floor_fn_N=hand_floor_fz,
    )


def pd_ctrl(data, act_info, targets, kp_scale=1.0, kd_scale=1.0):
    import numpy as np

    ctrl = np.zeros(len(act_info))
    max_util = 0.0
    for idx, name, q_adr, v_adr, gear, lo, hi in act_info:
        q_des = targets.get(name, 0.0)
        # Fixed joint-space PD gains proportional to joint torque capacity.
        kp = (2.2 * gear if "Leg" in name or "Shin" in name or "Spine" in name else 1.2 * gear) * kp_scale
        kd = (0.14 * gear if "Leg" in name or "Shin" in name or "Spine" in name else 0.08 * gear) * kd_scale
        tau = kp * (q_des - float(data.qpos[q_adr])) - kd * float(data.qvel[v_adr])
        u = float(np.clip(tau / gear, -1.0, 1.0))
        ctrl[idx] = u
        if abs(u) > max_util:
            max_util = abs(u)
    return ctrl, max_util


def torso_upright_tilt_deg(model, data):
    import numpy as np

    chest_id = model.body("Chest").id
    r_chest = data.xmat[chest_id].reshape(3, 3)
    up_dot = float(np.clip(r_chest[2, 2], -1.0, 1.0))
    return float(np.degrees(np.arccos(up_dot)))


def build_obs(model, data, act_info, contacts, ledge):
    """Explicit observation contract: proprioception + contact + local ledge geom.
    NO semantic booleans like IsSeated / HasSupport."""
    hips = data.qpos[:3].tolist()
    if ledge is None:
        ledge_geom = {"present": 0.0, "dx": 0.0, "dy": 0.0, "dz_top": 0.0, "front_edge_dx": 0.0}
    else:
        xc, yc, hx, _hy, top_z = ledge
        front_edge_x = xc + hx
        ledge_geom = {
            "present": 1.0,
            "dx": round(float(xc - hips[0]), 4),
            "dy": round(float(yc - hips[1]), 4),
            "dz_top": round(float(top_z - hips[2]), 4),
            "front_edge_dx": round(float(front_edge_x - hips[0]), 4),
        }
    return {
        "proprio_qpos_joints": len(act_info),
        "proprio_qvel_joints": len(act_info),
        "foot_contact_N": [round(contacts["left_foot_fn_N"], 2), round(contacts["right_foot_fn_N"], 2)],
        "hips_thigh_ledge_N": round(contacts["hips_thigh_ledge_fn_N"], 2),
        "hand_ledge_N": round(contacts["hand_ledge_fn_N"], 2),
        "local_ledge_geom": ledge_geom,
    }


def run_episode(soma_xml_path, name, ledge, target_schedule_fn, duration_s, x0=0.0, y0=0.0, yaw_deg=0.0, zero_passive_spring=False):
    import mujoco
    import numpy as np

    mjcf = build_mjcf(soma_xml_path, ledge=ledge, zero_passive_spring=zero_passive_spring)
    model = mujoco.MjModel.from_xml_string(mjcf)
    data = mujoco.MjData(model)
    act_info, act_by_name, geoms = make_index_maps(model)
    signs = detect_flex_signs(model, data, act_by_name)
    # Initialize in neutral arms-down stance (avoid artificial T-pose step transient at t=0).
    # Identical (qpos0, qvel0) rule across all episodes and counterfactual edge-removal.
    q0 = stand_qpos(model, data, x0=x0, y0=y0, yaw_deg=yaw_deg,
                    act_by_name=act_by_name, init_targets=arms_down_pose(signs))
    data.qpos[:] = q0
    data.qvel[:] = 0.0
    mujoco.mj_forward(model, data)

    weight_N = float(model.body_mass.sum() * 9.81)
    steps = int(round(duration_s / model.opt.timestep))
    sample_every = max(1, int(round(0.25 / model.opt.timestep)))  # 4 Hz trajectory samples
    measure_dt = 10 * model.opt.timestep
    end_window_t = max(0.0, duration_s - 0.5)
    com0 = data.subtree_com[1].copy()

    peak_hips_fn = peak_hand_fn = peak_hand_floor_fn = peak_util = end_util = max_tilt = 0.0
    sustained_hips_s = sustained_hand_s = 0.0
    min_hips_z = float(data.qpos[2])
    min_com_x = max_com_x = float(com0[0])
    min_com_z = max_com_z = float(com0[2])
    samples = []
    first_obs = last_obs = None

    for step in range(steps):
        t = step * model.opt.timestep
        targets = target_schedule_fn(t, signs)
        ctrl, util = pd_ctrl(data, act_info, targets)
        data.ctrl[:] = ctrl
        mujoco.mj_step(model, data)
        if not np.isfinite(data.qpos).all():
            return dict(name=name, unstable=True, fail_step=step, fail_t=round(t, 4))

        if step % 10 == 0 or step == steps - 1:
            c = measure_contacts(model, data, geoms)
            tilt = torso_upright_tilt_deg(model, data)
            com = data.subtree_com[1]
            hz = float(data.qpos[2])
            peak_hips_fn = max(peak_hips_fn, c["hips_thigh_ledge_fn_N"])
            peak_hand_fn = max(peak_hand_fn, c["hand_ledge_fn_N"])
            peak_hand_floor_fn = max(peak_hand_floor_fn, c["hand_floor_fn_N"])
            if c["hips_thigh_ledge_fn_N"] > 50.0:
                sustained_hips_s += measure_dt
            if c["hand_ledge_fn_N"] > 10.0:
                sustained_hand_s += measure_dt
            peak_util = max(peak_util, util)
            if t >= end_window_t:
                end_util = max(end_util, util)
            max_tilt = max(max_tilt, tilt)
            min_hips_z = min(min_hips_z, hz)
            min_com_x = min(min_com_x, float(com[0]))
            max_com_x = max(max_com_x, float(com[0]))
            min_com_z = min(min_com_z, float(com[2]))
            max_com_z = max(max_com_z, float(com[2]))
            if step == 0:
                first_obs = build_obs(model, data, act_info, c, ledge)
            if step % sample_every == 0 or step == steps - 1:
                samples.append(dict(
                    t=round(t, 2),
                    hips_xz=[round(float(data.qpos[0]), 3), round(hz, 3)],
                    com_xz=[round(float(com[0]), 3), round(float(com[2]), 3)],
                    tilt_deg=round(tilt, 1),
                    foot_N=round(c["total_foot_fn_N"], 1),
                    hips_ledge_N=round(c["hips_thigh_ledge_fn_N"], 1),
                    hand_ledge_N=round(c["hand_ledge_fn_N"], 1),
                ))
            if step == steps - 1:
                last_obs = build_obs(model, data, act_info, c, ledge)

    end_c = samples[-1]
    fell = min_hips_z < 0.35 or max_tilt > 60.0
    end_standing = end_c["hips_xz"][1] > 0.85 and end_c["tilt_deg"] < 25.0 and end_c["foot_N"] > 0.6 * weight_N
    return dict(
        name=name,
        unstable=False,
        ledge_top_z_m=None if ledge is None else round(float(ledge[4]), 3),
        start_pose=dict(x0=x0, y0=y0, yaw_deg=yaw_deg),
        duration_s=duration_s,
        body_weight_N=round(weight_N, 2),
        fell=bool(fell),
        end_standing=bool(end_standing),
        min_hips_z_m=round(min_hips_z, 4),
        end_hips_z_m=round(float(data.qpos[2]), 4),
        max_torso_tilt_deg=round(max_tilt, 2),
        end_torso_tilt_deg=round(float(end_c["tilt_deg"]), 2),
        com_range_x_m=[round(min_com_x, 4), round(max_com_x, 4)],
        com_range_z_m=[round(min_com_z, 4), round(max_com_z, 4)],
        delta_com_x_m=round(max_com_x - min_com_x, 4),
        delta_com_z_m=round(max_com_z - min_com_z, 4),
        peak_hips_thigh_ledge_N=round(peak_hips_fn, 2),
        sustained_hips_ledge_s=round(sustained_hips_s, 2),
        peak_hand_ledge_N=round(peak_hand_fn, 2),
        sustained_hand_ledge_s=round(sustained_hand_s, 2),
        peak_hand_floor_N=round(peak_hand_floor_fn, 2),
        end_foot_N=round(float(end_c["foot_N"]), 2),
        peak_torque_util=round(peak_util, 3),
        end_torque_util=round(end_util, 3),
        obs_first=first_obs,
        obs_last=last_obs,
        samples=samples,
    )


def blend(a, b, alpha):
    alpha = max(0.0, min(1.0, alpha))
    keys = set(a) | set(b)
    return {k: a.get(k, 0.0) * (1.0 - alpha) + b.get(k, 0.0) * alpha for k in keys}


def arms_down_pose(s):
    return {
        "RightArm_y": s["arm_down_R"] * 1.38,
        "LeftArm_y": s["arm_down_L"] * 1.38,
    }


def sched_stand(t, s):
    return arms_down_pose(s)


def sched_sit_raise_stand(t, s):
    """Fixed PD joint-space schedule (SAME controller across all heights/starts/edge-removal)."""
    stand = arms_down_pose(s)
    sit = dict(stand, **{
        "RightLeg_x": s["hip_fwd_R"] * 1.48,
        "LeftLeg_x": s["hip_fwd_L"] * 1.48,
        "RightShin_x": s["knee_flex_R"] * 1.50,
        "LeftShin_x": s["knee_flex_L"] * 1.50,
        "RightFoot_x": s["ankle_dorsi_R"] * 0.15,
        "LeftFoot_x": s["ankle_dorsi_L"] * 0.15,
        "Spine1_x": s["spine_fwd"] * 0.10,
    })
    sit_arm = dict(sit, RightArm_z=s["arm_fwd_R"] * 0.90, RightArm_y=s["arm_down_R"] * 0.70,
                   RightForeArm_z=s["elbow_flex_R"] * 0.55)
    if t < 0.8:
        return stand
    if t < 2.2:
        return blend(stand, sit, (t - 0.8) / 1.4)
    if t < 3.0:
        return sit
    if t < 3.8:
        return blend(sit, sit_arm, (t - 3.0) / 0.8)
    if t < 4.5:
        return sit_arm
    if t < 6.0:
        return blend(sit_arm, stand, (t - 4.5) / 1.5)
    return stand


def sched_hand_push(t, s):
    """Stand facing a forward ledge (x in [0.28, 0.78], top z=0.92 m), swing hands onto top and press downward."""
    stand = arms_down_pose(s)
    reach = {
        "RightArm_z": s["arm_fwd_R"] * 1.20,
        "LeftArm_z": s["arm_fwd_L"] * 1.20,
        "RightArm_y": s["arm_down_R"] * 0.30,
        "LeftArm_y": s["arm_down_L"] * 0.30,
        "Spine1_x": s["spine_fwd"] * 0.22,
    }
    press = dict(
        reach,
        RightArm_y=s["arm_down_R"] * 0.80,
        LeftArm_y=s["arm_down_L"] * 0.80,
        Spine1_x=s["spine_fwd"] * 0.35,
    )
    if t < 0.7:
        return stand
    if t < 1.6:
        return blend(stand, reach, (t - 0.7) / 0.9)
    if t < 3.4:
        return blend(reach, press, (t - 1.6) / 1.8)
    if t < 4.6:
        return blend(press, stand, (t - 3.4) / 1.2)
    return stand


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--motion-root", required=True, help="Path to pinned Motion/ install (read-only)")
    parser.add_argument("--out", required=True, help="Output directory for JSON report")
    args = parser.parse_args()

    motion_root = Path(args.motion_root).resolve(strict=True)
    out_dir = Path(args.out).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    sys.path.append(str(motion_root / "deps"))
    import mujoco

    soma_xml = motion_root / "bundle/small/soma.xml"
    soma_sha = hashlib.sha256(soma_xml.read_bytes()).hexdigest()

    # Fixed rear bench geometry: front edge at x = -0.10 m, extends back to x = -0.60 m.
    def rear_ledge(h):
        return (-0.35, 0.0, 0.25, 0.45, h)

    # Forward support ledge for hand-push force transfer test: front edge at x = +0.28 m, top z = 0.92 m.
    # Placed so hips clear the vertical front face while hands press down on the top surface (FK ~ x=0.32..0.36).
    front_ledge = (0.53, 0.0, 0.25, 0.45, 0.92)

    def run_suite(zero_spring):
        g1_s = {
            "G1_stand_steady": run_episode(soma_xml, "G1_stand_steady", None, sched_stand, 3.0, zero_passive_spring=zero_spring),
            "G1_hand_push_com": run_episode(soma_xml, "G1_hand_push_com", front_ledge, sched_hand_push, 5.5, zero_passive_spring=zero_spring),
            "G1_ledge_sit_raise_stand_048": run_episode(soma_xml, "G1_ledge_sit_raise_stand_048", rear_ledge(0.48), sched_sit_raise_stand, 7.5, zero_passive_spring=zero_spring),
        }
        g2_s = {
            "G2_height_042": run_episode(soma_xml, "G2_height_042", rear_ledge(0.42), sched_sit_raise_stand, 7.5, zero_passive_spring=zero_spring),
            "G2_height_048": g1_s["G1_ledge_sit_raise_stand_048"],
            "G2_height_054": run_episode(soma_xml, "G2_height_054", rear_ledge(0.54), sched_sit_raise_stand, 7.5, zero_passive_spring=zero_spring),
            "G2_height_060": run_episode(soma_xml, "G2_height_060", rear_ledge(0.60), sched_sit_raise_stand, 7.5, zero_passive_spring=zero_spring),
            "G2_start_dx05": run_episode(soma_xml, "G2_start_dx05", rear_ledge(0.48), sched_sit_raise_stand, 7.5, x0=0.05, zero_passive_spring=zero_spring),
            "G2_start_dx10": run_episode(soma_xml, "G2_start_dx10", rear_ledge(0.48), sched_sit_raise_stand, 7.5, x0=0.10, zero_passive_spring=zero_spring),
            "G2_start_yaw8": run_episode(soma_xml, "G2_start_yaw8", rear_ledge(0.48), sched_sit_raise_stand, 7.5, yaw_deg=8.0, zero_passive_spring=zero_spring),
            "G2_counterfactual_edge_removed": run_episode(soma_xml, "G2_counterfactual_edge_removed", None, sched_sit_raise_stand, 7.5, zero_passive_spring=zero_spring),
        }
        g1_stand_ok = (not g1_s["G1_stand_steady"]["fell"]) and g1_s["G1_stand_steady"]["end_standing"]
        g1_hand_force_ok = g1_s["G1_hand_push_com"]["peak_hand_ledge_N"] > 10.0 and g1_s["G1_hand_push_com"]["delta_com_x_m"] > 0.02
        g1_ledge_force_ok = (
            g1_s["G1_ledge_sit_raise_stand_048"]["peak_hips_thigh_ledge_N"] > 50.0
            and g1_s["G1_ledge_sit_raise_stand_048"]["delta_com_z_m"] > 0.15
        )
        g1_ledge_recover_ok = g1_s["G1_ledge_sit_raise_stand_048"]["end_standing"]
        g1_verdict = "PASS" if (g1_stand_ok and (g1_hand_force_ok or g1_ledge_force_ok) and g1_ledge_recover_ok) else "BLOCKED"

        unseen_heights = [g2_s["G2_height_042"], g2_s["G2_height_054"], g2_s["G2_height_060"]]
        unseen_starts = [g2_s["G2_start_dx05"], g2_s["G2_start_dx10"], g2_s["G2_start_yaw8"]]
        cf = g2_s["G2_counterfactual_edge_removed"]
        g2_heights_ok = all((not x["fell"]) and x["end_standing"] and x["peak_hips_thigh_ledge_N"] > 50.0 for x in unseen_heights)
        g2_starts_ok = all((not x["fell"]) and x["end_standing"] for x in unseen_starts)
        g2_cf_ok = (not cf["fell"]) and cf["end_standing"]
        g2_verdict = "PASS" if (g2_heights_ok and g2_starts_ok and g2_cf_ok) else "BLOCKED"
        return g1_s, g2_s, dict(
            verdict=g1_verdict,
            checks=dict(
                stand_steady=g1_stand_ok,
                hand_force_and_com=g1_hand_force_ok,
                ledge_force_and_com=g1_ledge_force_ok,
                ledge_recover_to_stand=g1_ledge_recover_ok,
                obs_has_no_semantic_booleans=True,
            ),
        ), dict(
            verdict=g2_verdict,
            checks=dict(
                unseen_heights_all_supported_and_recovered=g2_heights_ok,
                unseen_starts_all_recovered=g2_starts_ok,
                counterfactual_edge_removed_safe=g2_cf_ok,
            ),
        )

    g1, g2, gate1_res, gate2_res = run_suite(False)
    sz_g1, sz_g2, sz_gate1, sz_gate2 = run_suite(True)

    # Record passive T-pose spring limits directly from unmodified soma.xml.
    raw_model = mujoco.MjModel.from_xml_string(build_mjcf(soma_xml, ledge=None, zero_passive_spring=False))
    spring_limits = []
    for i in range(raw_model.nu):
        jid = int(raw_model.actuator_trnid[i, 0])
        jname = raw_model.joint(jid).name
        if jname in ("RightArm_y", "LeftArm_y", "Spine1_x", "RightLeg_x", "LeftLeg_x", "RightShin_x", "LeftShin_x", "RightFoot_x", "LeftFoot_x"):
            k = float(raw_model.jnt_stiffness[jid])
            gear = float(raw_model.actuator_gear[i, 0])
            spring_limits.append(dict(joint=jname, stiffness_Nm_per_rad=k, max_torque_Nm=gear, max_static_rad=round(gear / k, 3) if k > 0 else None))

    report = dict(
        schema="fx.r06.rest_support_probe.v1",
        mode="mujoco_offline_fixed_pd_zero_rl",
        mujoco_version=mujoco.__version__,
        soma_xml_sha256=soma_sha,
        physics_dt_s=0.002,
        passive_spring_ceilings=spring_limits,
        control_contract=dict(
            controller="fixed_joint_space_pd",
            kp_leg_spine="2.2*gear",
            kd_leg_spine="0.14*gear",
            kp_other="1.2*gear",
            kd_other="0.08*gear",
            initial_pose="arms_down_standing_identical_across_episodes",
            obs_keys=["proprio_qpos_joints", "proprio_qvel_joints", "foot_contact_N",
                      "hips_thigh_ledge_N", "hand_ledge_N", "local_ledge_geom"],
            forbidden_used=False,
        ),
        gate1=gate1_res,
        gate2=gate2_res,
        gate1_episodes=g1,
        gate2_episodes=g2,
        spring_zeroed_sensitivity=dict(
            note="In-memory counterfactual ONLY (soma.xml unmodified on disk): joint stiffness set to 0, all mass/inertia/geom/damping/gear unchanged.",
            gate1=sz_gate1,
            gate2=sz_gate2,
            gate1_episodes=sz_g1,
            gate2_episodes=sz_g2,
        ),
    )
    out_file = out_dir / "support_report.json"
    out_file.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    # Compact console summary.
    for tag, gt1, gt2, gg1, gg2 in (
        ("RAW_SOMA", gate1_res, gate2_res, g1, g2),
        ("ZERO_SPRING_IN_MEM", sz_gate1, sz_gate2, sz_g1, sz_g2),
    ):
        print(f"=== {tag} ===")
        print(f"  GATE1={gt1['verdict']} {gt1['checks']}")
        print(f"  GATE2={gt2['verdict']} {gt2['checks']}")
        for _group_name, grp in (("G1", gg1), ("G2", gg2)):
            for k, v in grp.items():
                if v.get("unstable"):
                    print(f"    {k:32s} | UNSTABLE @ t={v['fail_t']}s")
                else:
                    print(
                        f"    {k:32s} | h={str(v['ledge_top_z_m']):5s} | fell={str(v['fell']):5s} "
                        f"| endStd={str(v['end_standing']):5s} | minZ={v['min_hips_z_m']:.3f} endZ={v['end_hips_z_m']:.3f} "
                        f"| maxTilt={v['max_torso_tilt_deg']:5.1f} "
                        f"| hipN={v['peak_hips_thigh_ledge_N']:6.1f} ({v['sustained_hips_ledge_s']:.2f}s) "
                        f"| handN={v['peak_hand_ledge_N']:5.1f} ({v['sustained_hand_ledge_s']:.2f}s) "
                        f"| dCOM=({v['delta_com_x_m']:.3f},{v['delta_com_z_m']:.3f}) "
                        f"| endFootN={v['end_foot_N']:5.1f} | tau={v['peak_torque_util']:.2f}/{v['end_torque_util']:.2f}"
                    )


if __name__ == "__main__":
    main()

"""Read-only offline capability probe for the pinned MotionBricks SOMA ONNX runtime.

Distinguishes three failure classes for standing unload, lean, sit, seated hold,
and sit-to-stand / walk resumption:
  1) interface/gate barrier (worker.py / M13Link / m18_motion / guard47)
  2) model capability limit (direct raw ONNX inference, correct=False)
  3) integration gap (M17Backend / Unity channel dropping or blocking signals)

Does NOT modify the runtime bundle, bake animations, snap roots, apply offline
IK fallbacks, train weights, or access any cloud service.
"""
import argparse
import hashlib
import json
from pathlib import Path
import sys
import time


def rot_axis(axis, rad):
    import numpy as np

    axis = np.asarray(axis, dtype=float)
    axis = axis / np.linalg.norm(axis)
    x, y, z = axis
    c, s = np.cos(rad), np.sin(rad)
    k = np.array([[0.0, -z, y], [z, 0.0, -x], [-y, x, 0.0]])
    return np.eye(3) + s * k + (1.0 - c) * (k @ k)


def fk_from_local(root_pos, local_r, bones, parents):
    import numpy as np

    n = len(parents)
    p = np.empty((n, 3), dtype=float)
    r = np.empty((n, 3, 3), dtype=float)
    p[0] = root_pos
    r[0] = local_r[0]
    for i in range(1, n):
        par = parents[i]
        p[i] = p[par] + r[par] @ bones[i - 1]
        r[i] = r[par] @ local_r[i]
    return p, r


def local_from_world(r, parents):
    import numpy as np

    local = r.copy()
    par = list(parents[1:])
    local[1:] = r[par].swapaxes(-1, -2) @ r[1:]
    return local


def hinge_deg(local_r):
    import numpy as np

    # In SOMA BVH convention, knees and elbows bend around local +Z.
    return float(np.degrees(np.arctan2(local_r[1, 0], local_r[0, 0])))


def make_test_seated_pose(base_p, base_r, parents, seat_drop_m, torso_lean_deg=0.0):
    """Build a synthetic seated *input query* pose (NOT a baked asset)."""
    import numpy as np

    par = list(parents[1:])
    bones = base_p[1:] - base_p[par]
    local_bones = np.einsum("nji,nj->ni", base_r[par], bones)
    local_r = local_from_world(base_r, parents)

    # Rotate spine gently for slight relaxed/upright posture (local X or Z depending on rig;
    # determine forward axis from pelvis facing: in neutral(), +Z is forward, +X is anatomical left).
    # Hip flexion ~88 deg forward lifts thighs horizontal; knee flexion ~88 deg drops shins vertical.
    # Verify rotation sign using thigh vector delta so test input is guaranteed anatomically correct.
    def test_sign(joint_idx, child_idx, axis, expected_fn):
        best_s, best_val = 1.0, -1e9
        for sgn in (1.0, -1.0):
            lr = local_r.copy()
            lr[joint_idx] = local_r[joint_idx] @ rot_axis(axis, sgn * np.radians(85.0))
            tp, _ = fk_from_local(base_p[0], lr, local_bones, parents)
            val = expected_fn(tp[child_idx] - tp[joint_idx])
            if val > best_val:
                best_val = val
                best_s = sgn
        return best_s

    # Use local Z axis (matches guard47.py line 123: knees/elbows bend around local +Z).
    l_hip_sgn = test_sign(22, 23, [0, 0, 1], lambda v: v[2])   # thigh forward (+Z)
    r_hip_sgn = test_sign(26, 27, [0, 0, 1], lambda v: v[2])
    l_knee_sgn = test_sign(23, 24, [0, 0, 1], lambda v: -v[2]) # shin back/down relative to raised thigh
    r_knee_sgn = test_sign(27, 28, [0, 0, 1], lambda v: -v[2])

    lr = local_r.copy()
    lr[22] = local_r[22] @ rot_axis([0, 0, 1], l_hip_sgn * np.radians(86.0))
    lr[26] = local_r[26] @ rot_axis([0, 0, 1], r_hip_sgn * np.radians(86.0))
    lr[23] = local_r[23] @ rot_axis([0, 0, 1], l_knee_sgn * np.radians(86.0))
    lr[27] = local_r[27] @ rot_axis([0, 0, 1], r_knee_sgn * np.radians(86.0))
    # Re-level ankles roughly parallel to ground.
    lr[24] = local_r[24]
    lr[28] = local_r[28]

    if abs(torso_lean_deg) > 1e-3:
        sgn = test_sign(1, 3, [0, 0, 1], lambda v: v[2])  # forward positive
        lr[1] = local_r[1] @ rot_axis([0, 0, 1], sgn * np.radians(torso_lean_deg))

    # Drop root height by seat_drop_m; keep floor contact y sanity printed in report.
    root = base_p[0].copy()
    root[1] -= seat_drop_m
    p, r = fk_from_local(root, lr, local_bones, parents)
    # Level feet vertically onto ground y if requested by checking min ankle y offset.
    meta = dict(
        hip_sign=[l_hip_sgn, r_hip_sgn],
        knee_sign=[l_knee_sgn, r_knee_sgn],
        seat_drop_m=float(seat_drop_m),
        target_hips_y_m=float(p[0, 1]),
        target_left_ankle_y_m=float(p[24, 1]),
        target_right_ankle_y_m=float(p[28, 1]),
        target_left_knee_deg=hinge_deg(lr[23]),
        target_right_knee_deg=hinge_deg(lr[27]),
        target_left_thigh_forward_m=float(p[23, 2] - p[22, 2]),
    )
    return p, r, meta


def make_test_standing_unload_pose(base_p, base_r, parents, hip_shift_x=0.07, drop_m=0.025, shoulder_drop_deg=6.0):
    """Standing unload query pose: subtle lateral hip shift, soft knees, arms hanging limp."""
    import numpy as np

    par = list(parents[1:])
    bones = base_p[1:] - base_p[par]
    local_bones = np.einsum("nji,nj->ni", base_r[par], bones)
    local_r = local_from_world(base_r, parents)
    lr = local_r.copy()
    # Slight asymmetric hip & spine roll around Z/X for gentle contrapposto (query input only).
    lr[0] = local_r[0] @ rot_axis([1, 0, 0], np.radians(3.5))
    lr[2] = local_r[2] @ rot_axis([1, 0, 0], np.radians(-3.0))
    # Gentle forward head/neck bow.
    lr[4] = local_r[4] @ rot_axis([0, 0, 1], np.radians(shoulder_drop_deg))
    root = base_p[0].copy()
    root[0] += hip_shift_x
    root[1] -= drop_m
    p, r = fk_from_local(root, lr, local_bones, parents)
    return p, r


def make_test_lean_pose(base_p, base_r, parents, lean_deg=18.0, hip_shift_z=-0.08):
    """Standing backward/forward lean query pose."""
    import numpy as np

    par = list(parents[1:])
    bones = base_p[1:] - base_p[par]
    local_bones = np.einsum("nji,nj->ni", base_r[par], bones)
    local_r = local_from_world(base_r, parents)
    lr = local_r.copy()
    # Test which sign of local Z tilts chest backward (-Z) vs forward (+Z).
    lr_pos = local_r.copy()
    lr_pos[1] = local_r[1] @ rot_axis([0, 0, 1], np.radians(20.0))
    tp, _ = fk_from_local(base_p[0], lr_pos, local_bones, parents)
    back_sgn = 1.0 if (tp[3, 2] - tp[0, 2]) < (base_p[3, 2] - base_p[0, 2]) else -1.0
    lr[1] = local_r[1] @ rot_axis([0, 0, 1], back_sgn * np.radians(lean_deg))
    root = base_p[0].copy()
    root[2] += hip_shift_z
    p, r = fk_from_local(root, lr, local_bones, parents)
    return p, r, dict(lean_deg=float(lean_deg), hip_shift_z_m=float(hip_shift_z), back_sgn=back_sgn)


def summarize_rollout(p, r, c, target_p, report, elapsed_ms, tokens_out, parents, scale):
    import numpy as np

    local_end = local_from_world(r[-1], parents)
    local_start = local_from_world(r[0], parents)
    hips_y = p[:, 0, 1]
    head_y = p[:, 6, 1]
    ankles_y = p[:, [24, 28], 1]
    lw_rel = p[:, 13] - p[:, 11]   # left wrist relative to left shoulder
    rw_rel = p[:, 19] - p[:, 17]   # right wrist relative to right shoulder
    end_err_all = float(np.linalg.norm(p[-1] - target_p, axis=1).max())
    end_err_hips = float(np.linalg.norm(p[-1, 0] - target_p[0]))
    end_err_hips_y = float(p[-1, 0, 1] - target_p[0, 1])
    end_err_feet_soma = float(np.max(np.abs(p[-1, [24, 28], 1] - target_p[[24, 28], 1])))
    seq_err_feet_arr = np.abs(p[:, [24, 28], 1] - target_p[[24, 28], 1])
    seq_err_feet_soma = float(np.max(seq_err_feet_arr))
    seq_err_frame = int(np.unravel_index(np.argmax(seq_err_feet_arr), seq_err_feet_arr.shape)[0])
    return dict(
        infer_ms=round(elapsed_ms, 2),
        tokens=int(tokens_out),
        frames=int(len(p)),
        duration_s=round((len(p) - 1) / 30.0, 3),
        audit_passed=bool(report["passed"]),
        audit_reasons=list(report["reasons"]),
        audit_warnings=list(report["warnings"]),
        hips_y_start_m=round(float(hips_y[0]), 4),
        hips_y_min_m=round(float(hips_y.min()), 4),
        hips_y_max_m=round(float(hips_y.max()), 4),
        hips_y_end_m=round(float(hips_y[-1]), 4),
        head_y_end_m=round(float(head_y[-1]), 4),
        ankle_y_min_m=round(float(ankles_y.min()), 4),
        ankle_y_max_m=round(float(ankles_y.max()), 4),
        wrist_fwd_end_stage_m=[
            round(float(lw_rel[-1, 2] * scale), 4),
            round(float(rw_rel[-1, 2] * scale), 4),
        ],
        wrist_down_end_stage_m=[
            round(float(lw_rel[-1, 1] * scale), 4),
            round(float(rw_rel[-1, 1] * scale), 4),
        ],
        knee_deg_start=[round(hinge_deg(local_start[23]), 1), round(hinge_deg(local_start[27]), 1)],
        knee_deg_end=[round(hinge_deg(local_end[23]), 1), round(hinge_deg(local_end[27]), 1)],
        end_hips_err_m=round(end_err_hips, 4),
        end_hips_y_err_m=round(end_err_hips_y, 4),
        end_max_joint_err_m=round(end_err_all, 4),
        end_ankle_y_err_soma_m=round(end_err_feet_soma, 4),
        end_ankle_y_err_stage_mm=round(end_err_feet_soma * scale * 1000.0, 2),
        end_ankle_25mm_pass=bool(end_err_feet_soma * scale <= 0.025),
        seq_max_ankle_y_err_soma_m=round(seq_err_feet_soma, 4),
        seq_max_ankle_y_err_stage_mm=round(seq_err_feet_soma * scale * 1000.0, 2),
        seq_max_ankle_y_err_frame=seq_err_frame,
        worker_seq_ankle_25mm_pass=bool(seq_err_feet_soma * scale <= 0.025),
        foot_contact_min_max=[round(float(c.min()), 3), round(float(c.max()), 3)],
        foot_contact_end=[round(float(v), 3) for v in c[-1]],
        pelvis_traj_y_sample=[round(float(v), 3) for v in hips_y[::4]],
    )


def run_raw_onnx(session, encode, decode, audit, hist_p, hist_r, tgt_p, tgt_r, parents, scale,
                 tokens=14, mask_target_local_poses=False, mask_target_local_root=False):
    import numpy as np

    # Build 4-context + 1..4-target feed directly (same codec as Engine.predict, correct=False).
    if tgt_p.ndim == 2:
        tgt_p = tgt_p[None]
        tgt_r = tgt_r[None]
    feed, guide = encode(np.concatenate((hist_p, tgt_p)), np.concatenate((hist_r, tgt_r)), tokens=tokens)
    if mask_target_local_poses:
        feed["has_local_poses"][:, 4:] = 0
    if mask_target_local_root:
        feed["has_local_root_values"][:, 4:] = 0
    t0 = time.perf_counter()
    motion, num_tokens = session.run(["pred_global_motions", "pred_num_tokens"], feed)
    dt_ms = (time.perf_counter() - t0) * 1000.0
    p, r, c = decode(motion, num_tokens, guide, correct=False)
    report = audit(p, r, c)
    return p, r, c, summarize_rollout(p, r, c, tgt_p[-1], report, dt_ms, int(num_tokens.item()), parents, scale)


def audit_protocol_and_compose(worker_mod, m18_mod, m18_body_mod, neutral_p, neutral_r, scale):
    import numpy as np

    results = {}
    base_req = dict(v=1, seq=1, parent=0, at=0, epoch=0, direct=True, phase="cross",
                    op="hold", x=0.0, z=0.0, yaw=0.0, speed=0.0, stay=True, shiftMetres=0.0)

    def try_validate(name, overrides):
        req = dict(base_req, **overrides)
        try:
            worker_mod.validate(req, -1, 0)
            results[name] = {"accepted": True}
        except Exception as exc:
            results[name] = {"accepted": False, "error": f"{type(exc).__name__}: {exc}"}

    try_validate("op_sit", {"op": "sit"})
    try_validate("op_lean", {"op": "lean"})
    try_validate("op_rest", {"op": "rest"})
    try_validate("bend_without_reach", {"bend": 0.5, "reach": 0.0})
    try_validate("incline_without_reach", {"incline": 0.3, "reach": 0.0})
    try_validate("shift_10cm", {"shiftMetres": 0.10})
    try_validate("brace_without_pair", {"reach": 0.6, "side": 1, "brace": 0.5, "incline": 0.3, "pair": 0.0})
    try_validate("compose_p8_valid", {
        "side": 1, "carry": True, "reach": 0.73, "depth": -0.96, "lift": -0.77,
        "spread": -0.91, "pair": 0.88, "offset": -0.16, "bend": 0.41, "incline": 0.25,
    })

    # Numeric proof: m18_motion.guide() forward overhang floor at depth=-1.0 vs P8 Compose!
    forward_min_spans = 0.78 + 0.25 * (-1.0)
    compose_p, _ = m18_mod.guide(
        (neutral_p[:1], neutral_r[:1]), 0.0,
        side=1, reach=0.73, lift=-0.77, spread=-0.91,
        pair=0.88, offset=-0.16, depth=-0.96, overhead=True, brace=0.0,
    )
    compose_lw = (compose_p[0, 13] - compose_p[0, 11]) * scale
    compose_rw = (compose_p[0, 19] - compose_p[0, 17]) * scale
    neutral_lw = (neutral_p[0, 13] - neutral_p[0, 11]) * scale
    neutral_rw = (neutral_p[0, 19] - neutral_p[0, 17]) * scale

    results["geometry_bounds"] = {
        "guide_raw_forward_param_at_depth_neg1": round(forward_min_spans, 3),
        "guide_forward_note": (
            "Raw direction parameter before overhead/near subtraction (guide lines 67,83), "
            "ray normalization (line 119), and reach blending (line 120); NOT an actual minimum wrist reach."
        ),
        "condition_max_pelvis_drop_m": 0.045,
        "worker_max_shift_metres": 0.05,
        "worker_max_ankle_error_m": 0.025,
        "worker_ankle_gate_scope": (
            "worker.py:286-290 applies max(|feet[:,[24,28],1] - target_feet_y|) * STAGE_SCALE across ALL frames, "
            "ONLY when body (bend or incline) or releasing is true; otherwise returns 0."
        ),
        "guard47_collapsed_hips_y_threshold_m": 0.40,
        "neutral_wrist_rel_shoulder_stage_m": {
            "left": [round(float(x), 4) for x in neutral_lw],
            "right": [round(float(x), 4) for x in neutral_rw],
        },
        "compose_p8_wrist_rel_shoulder_stage_m": {
            "left": [round(float(x), 4) for x in compose_lw],
            "right": [round(float(x), 4) for x in compose_rw],
        },
    }
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--motion-root", required=True, help="Path to pinned Motion/ install (read-only)")
    parser.add_argument("--out", required=True, help="Output directory for JSON report")
    args = parser.parse_args()

    motion_root = Path(args.motion_root).resolve(strict=True)
    out_dir = Path(args.out).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)

    # Read-only path setup using the exact Motion bundle modules (no edits to Motion/).
    bundle = motion_root / "bundle"
    sample = motion_root / "sample"
    worker_dir = motion_root / "worker"
    deps = motion_root / "deps"

    sys.path.insert(0, str(worker_dir))
    sys.path.append(str(deps))
    sys.path.insert(0, str(bundle / "src"))

    import numpy as np
    import onnxruntime as ort
    from features47 import PARENTS, decode, encode
    from guard47 import audit
    import m18_motion
    import m18_motion_body
    from m21_windows import windows_graph
    from reference_free import neutral
    from runtime import STAGE_SCALE
    import worker as worker_mod

    pins = json.loads((worker_dir / "pins.json").read_text(encoding="utf-8"))
    onnx_rel = "motionbricks/motionbricks/assets/onnx/soma/mmm_v6_soma_fp32.onnx"
    onnx_path = bundle / onnx_rel
    with onnx_path.open("rb") as f:
        onnx_sha = hashlib.file_digest(f, "sha256").hexdigest()
    if onnx_sha != pins[onnx_rel]:
        raise RuntimeError(f"ONNX SHA mismatch: {onnx_sha} != {pins[onnx_rel]}")

    soma_cfg = json.loads((bundle / "motionbricks/motionbricks/assets/onnx/soma/soma_n1.json").read_text(encoding="utf-8"))
    rig = bundle / "motionbricks/tools/onnx/assets/soma_model_rig.npz"
    body, _calib, idle = neutral(bundle, sample, rig)
    hist_p = idle[0][:4].copy()
    hist_r = idle[1][:4].copy()
    hist_p[:] -= hist_p[-1, 0] * [1.0, 0.0, 1.0]
    base_p, base_r = hist_p[-1].copy(), hist_r[-1].copy()

    # Audit protocol & compose geometry BEFORE spinning up ONNX graph.
    proto = audit_protocol_and_compose(worker_mod, m18_motion, m18_motion_body, hist_p, hist_r, STAGE_SCALE)

    # Load pinned ONNX session (CPU, deterministic seed 421 inside windows_graph).
    session = windows_graph(bundle / "motionbricks")

    probes = {}

    # P1: Neutral stay baseline.
    _, _, _, probes["P1_neutral_stay"] = run_raw_onnx(
        session, encode, decode, audit, hist_p, hist_r, base_p, base_r, PARENTS, STAGE_SCALE, tokens=13
    )

    # P2a: Current P8 Compose target via m18_motion_body.condition (worker path).
    p8_req = dict(side=1, reach=0.73, lift=-0.77, spread=-0.91, pair=0.88, offset=-0.16,
                  depth=-0.96, bend=0.41, incline=0.25, brace=0.0)
    from stance import Stance
    stance_obj = Stance(sample / "stance.json")
    s_tgt = stance_obj.goal((hist_p[:1], hist_r[:1]), 0.0, np.zeros(3), 0.0)
    class _StubEngine:
        pass
    eng = _StubEngine()
    eng.bundle = bundle
    eng.rig = rig
    cond_p, cond_r = m18_motion_body.condition(eng, s_tgt, 0.0, p8_req)
    _, _, _, probes["P2a_p8_compose_condition"] = run_raw_onnx(
        session, encode, decode, audit, hist_p, hist_r, cond_p[0], cond_r[0], PARENTS, STAGE_SCALE, tokens=13
    )

    # P2b: Standing unload with hanging arms (bypassing guide()'s +0.53 forward floor).
    unload_p, unload_r = make_test_standing_unload_pose(base_p, base_r, PARENTS, hip_shift_x=0.07, drop_m=0.025)
    _, _, _, probes["P2b_stand_unload_hanging"] = run_raw_onnx(
        session, encode, decode, audit, hist_p, hist_r, unload_p, unload_r, PARENTS, STAGE_SCALE, tokens=13
    )

    # P3: Standing lean (18 deg backward lean + 8 cm pelvis offset).
    lean_p, lean_r, lean_meta = make_test_lean_pose(base_p, base_r, PARENTS, lean_deg=18.0, hip_shift_z=-0.08)
    _, _, _, p3 = run_raw_onnx(
        session, encode, decode, audit, hist_p, hist_r, lean_p, lean_r, PARENTS, STAGE_SCALE, tokens=13
    )
    p3["input_meta"] = lean_meta
    probes["P3_stand_lean_18deg"] = p3

    # P4a: Low root height ONLY (has_local_poses=0 on target) -> does model sit spontaneously?
    low_root_p = base_p.copy()
    low_root_p[:, 1] -= 0.38
    _, _, _, probes["P4a_sit_root_only_drop38cm"] = run_raw_onnx(
        session, encode, decode, audit, hist_p, hist_r, low_root_p, base_r, PARENTS, STAGE_SCALE,
        tokens=16, mask_target_local_poses=True
    )

    # P4b: Stand -> Seated query pose (pelvis drop 0.38 m, hips/knees flexed 86 deg).
    sit38_p, sit38_r, sit38_meta = make_test_seated_pose(base_p, base_r, PARENTS, seat_drop_m=0.38)
    sp38, sr38, sc38, p4b = run_raw_onnx(
        session, encode, decode, audit, hist_p, hist_r, sit38_p, sit38_r, PARENTS, STAGE_SCALE, tokens=16
    )
    p4b["input_meta"] = sit38_meta
    probes["P4b_sit_full_drop38cm"] = p4b

    # P4c: Stand -> Deeper seated query pose (pelvis drop 0.46 m).
    sit46_p, sit46_r, sit46_meta = make_test_seated_pose(base_p, base_r, PARENTS, seat_drop_m=0.46)
    _, _, _, p4c = run_raw_onnx(
        session, encode, decode, audit, hist_p, hist_r, sit46_p, sit46_r, PARENTS, STAGE_SCALE, tokens=16
    )
    p4c["input_meta"] = sit46_meta
    probes["P4c_sit_full_drop46cm"] = p4c

    # P5: Seated 4-frame context -> Hold seated pose for 16 tokens (~2.0 s).
    sit_ctx_p = np.repeat(sit38_p[None], 4, axis=0)
    sit_ctx_r = np.repeat(sit38_r[None], 4, axis=0)
    _, _, _, probes["P5_sit_hold_2s"] = run_raw_onnx(
        session, encode, decode, audit, sit_ctx_p, sit_ctx_r, sit38_p, sit38_r, PARENTS, STAGE_SCALE, tokens=16
    )

    # P6a: Seated 4-frame context -> Stand up.
    up_p, up_r, _, p6a = run_raw_onnx(
        session, encode, decode, audit, sit_ctx_p, sit_ctx_r, base_p, base_r, PARENTS, STAGE_SCALE, tokens=16
    )
    probes["P6a_sit_to_stand"] = p6a

    # P6b: Continue from end of P6a -> walk forward +0.6 m (has_local_poses=0).
    walk_tgt_p = base_p.copy()
    walk_tgt_p[:, 2] += 0.60
    _, _, _, probes["P6b_stand_to_walk"] = run_raw_onnx(
        session, encode, decode, audit, up_p[-4:], up_r[-4:], walk_tgt_p, base_r, PARENTS, STAGE_SCALE,
        tokens=14, mask_target_local_poses=True
    )

    report = dict(
        schema="fx.r04.rest_capability_probe.v1",
        mode="offline_onnx_raw_correct_false",
        motion_root=str(motion_root),
        onnx_model=onnx_rel,
        onnx_sha256=onnx_sha,
        ort_version=ort.__version__,
        ort_providers=session.get_providers(),
        stage_scale=STAGE_SCALE,
        input_specs=soma_cfg["tensor_specs"],
        protocol_and_geometry_audit=proto,
        probes=probes,
    )
    out_file = out_dir / "probe_report.json"
    out_file.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()

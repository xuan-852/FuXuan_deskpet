"""
Train FuXuan-CFM v1 on RTX 5070 Ti (BF16) with built-in convergence watchdogs,
EMA weights, 60-second closed-loop roll-out auditing, and self-contained single-file ONNX export.
"""
import argparse
import copy
import hashlib
import json
import math
import os
import time
import numpy as np
import torch
import torch.nn.functional as F
from torch.utils.data import Dataset, DataLoader, WeightedRandomSampler
from schema import (
    CORE_BONES, NUM_BONES, POSE_DIM, COND_DIM, CONDITION_SCHEMA,
    HIST_LEN, FUT_LEN, EXEC_LEN, TARGET_FPS, rot6d_to_matrix,
)
from model import FuXuanCFM, FuXuanCFMSampler


class SplitMotionDataset(Dataset):
    def __init__(self, npz_data, split_name: str):
        self.poses = npz_data["poses"].astype(np.float32)
        self.conds = npz_data["conds"].astype(np.float32)
        self.pose_mean = npz_data["pose_mean"].astype(np.float32)
        self.pose_std = npz_data["pose_std"].astype(np.float32)
        self.norm_poses = (self.poses - self.pose_mean) / self.pose_std

        splits = [str(x) for x in npz_data["clip_splits"]]
        actions = [str(x) for x in npz_data["clip_actions"]]
        bounds = npz_data["clip_bounds"]

        self.windows = []
        self.window_actions = []
        self.clips_by_action = {}
        win_len = HIST_LEN + FUT_LEN
        for idx, (s, e) in enumerate(bounds):
            if splits[idx] != split_name:
                continue
            act = actions[idx]
            s_i, e_i = int(s), int(e)
            if e_i - s_i >= win_len:
                self.clips_by_action.setdefault(act, []).append((s_i, e_i))
                for i in range(s_i, e_i - win_len + 1):
                    self.windows.append(i)
                    self.window_actions.append(act)

    def __len__(self):
        return len(self.windows)

    def __getitem__(self, idx):
        i = self.windows[idx]
        hist = self.norm_poses[i:i + HIST_LEN]
        fut = self.norm_poses[i + HIST_LEN:i + HIST_LEN + FUT_LEN]
        # Runtime-observable planned trajectory at chunk start (index i + HIST_LEN - 1)
        cond = self.conds[i + HIST_LEN - 1]
        return hist, fut, cond

    def make_balanced_sampler(self):
        counts = {}
        for a in self.window_actions:
            counts[a] = counts.get(a, 0) + 1
        # Inverse sqrt frequency weighting: boosts idle/start/stop without extreme oversampling
        weights = [1.0 / math.sqrt(max(1, counts[a])) for a in self.window_actions]
        return WeightedRandomSampler(weights, num_samples=len(weights), replacement=True)


def make_planned_cond(vx: float, vz: float, yaw_rate: float) -> np.ndarray:
    """Build 12-dim local-trajectory-0.2-0.4-0.6-v1 condition matching prepare_training_data.py."""
    out = np.zeros(COND_DIM, dtype=np.float32)
    for k, dt in enumerate((0.2, 0.4, 0.6)):
        yaw = yaw_rate * dt
        if abs(yaw_rate) < 1e-4:
            rx, rz = vx * dt, vz * dt
        else:
            rx = (vx * math.sin(yaw) - vz * (1.0 - math.cos(yaw))) / yaw_rate
            rz = (vz * math.sin(yaw) + vx * (1.0 - math.cos(yaw))) / yaw_rate
        out[k * 4 + 0] = rx
        out[k * 4 + 1] = rz
        out[k * 4 + 2] = math.sin(yaw)
        out[k * 4 + 3] = math.cos(yaw)
    return out


def max_frame_joint_angle_deg(poses_raw: np.ndarray) -> np.ndarray:
    """Compute per-frame max joint rotation delta (degrees) across all 21 bones."""
    rot6 = poses_raw[:, :NUM_BONES * 6].reshape(-1, NUM_BONES, 6)
    mats = rot6d_to_matrix(rot6)  # (N, 21, 3, 3)
    rel = np.einsum("njab,njcb->njac", mats[1:], mats[:-1])  # R_t @ R_{t-1}^T
    tr = np.clip((rel[..., 0, 0] + rel[..., 1, 1] + rel[..., 2, 2] - 1.0) * 0.5, -1.0, 1.0)
    ang = np.rad2deg(np.arccos(tr))  # (N-1, 21)
    return np.max(ang, axis=-1)


@torch.no_grad()
def run_closed_loop_audit(model, pose_mean, pose_std, val_ds, device, ode_steps=4, seeds=(0, 1, 2)):
    """
    Run closed-loop receding-horizon (K_exec=8) roll-out audit:
      1) idle_60s (0 m/s for 60s)
      2) walk_60s (0.70 m/s forward for 60s)
      3) walk_to_stop_15s (0.70 m/s for 4s -> 0 m/s for 11s)
    """
    model.eval()
    mean_t = torch.from_numpy(pose_mean).to(device)
    std_t = torch.from_numpy(pose_std).to(device)
    sampler = FuXuanCFMSampler(model, mean_t, std_t, steps=ode_steps).to(device).eval()

    idle_clips = val_ds.clips_by_action.get("idle") or next(iter(val_ds.clips_by_action.values()))
    walk_clips = val_ds.clips_by_action.get("walk") or next(iter(val_ds.clips_by_action.values()))
    idle_s, _ = idle_clips[0]
    walk_s, _ = walk_clips[0]
    seed_idle = val_ds.poses[idle_s:idle_s + HIST_LEN].copy()
    seed_walk = val_ds.poses[walk_s:walk_s + HIST_LEN].copy()

    cond_idle = make_planned_cond(0.0, 0.0, 0.0)
    cond_walk = make_planned_cond(0.0, 0.70, 0.0)

    def rollout(init_hist, cond_schedule, n_chunks, seed):
        gen = torch.Generator(device=device).manual_seed(seed + 1337)
        hist = torch.from_numpy(init_hist[None, :, :]).to(device)
        traj = []
        for c_idx in range(n_chunks):
            c_np = cond_schedule(c_idx)
            c_t = torch.from_numpy(c_np[None, :]).to(device)
            noise = torch.randn((1, FUT_LEN, POSE_DIM), generator=gen, device=device)
            fut = sampler(hist, c_t, noise)  # (1, 16, 134) raw
            exec_seg = fut[:, :EXEC_LEN, :]
            traj.append(exec_seg[0].cpu().numpy())
            hist = exec_seg
        return np.concatenate(traj, axis=0)  # (n_chunks * 8, 134)

    idle_drifts, idle_hips_drifts, idle_p95s, idle_divs = [], [], [], []
    walk_spd_errs, walk_p95s = [], []
    stop_final_spds, stop_p95s = [], []
    any_nan = False

    n_chunks_60s = int(math.ceil(60.0 * TARGET_FPS / EXEC_LEN))  # 225 chunks = 60.0s
    n_chunks_15s = int(math.ceil(15.0 * TARGET_FPS / EXEC_LEN))  # 57 chunks = 15.2s

    for sd in seeds:
        # 1) Idle 60s
        seq = rollout(seed_idle, lambda _: cond_idle, n_chunks_60s, sd)
        if not np.isfinite(seq).all():
            any_nan = True
            continue
        dt = 1.0 / TARGET_FPS
        vel_xz = seq[:, 129:131]
        pos_xz = np.cumsum(vel_xz * dt, axis=0)
        idle_drifts.append(float(np.linalg.norm(pos_xz[-1])))
        base_y = float(seed_idle[-1, 127])
        idle_hips_drifts.append(float(np.max(np.abs(seq[:, 127] - base_y))))
        idle_p95s.append(float(np.percentile(max_frame_joint_angle_deg(seq), 95)))
        # Measure non-repetition diversity across 10s blocks
        b0, b1, b2 = seq[0:300, :126].mean(0), seq[600:900, :126].mean(0), seq[1200:1500, :126].mean(0)
        idle_divs.append(float(0.5 * (np.linalg.norm(b1 - b0) + np.linalg.norm(b2 - b1))))

        # 2) Walk 60s
        wseq = rollout(seed_walk, lambda _: cond_walk, n_chunks_60s, sd + 100)
        if not np.isfinite(wseq).all():
            any_nan = True
            continue
        w_spd = np.linalg.norm(wseq[:, 129:131], axis=-1)
        walk_spd_errs.append(float(np.abs(w_spd.mean() - 0.70)))
        walk_p95s.append(float(np.percentile(max_frame_joint_angle_deg(wseq), 95)))

        # 3) Walk 4s -> Stop 11s
        stop_at = int(round(4.0 * TARGET_FPS / EXEC_LEN))
        sseq = rollout(seed_walk, lambda ci: cond_walk if ci < stop_at else cond_idle, n_chunks_15s, sd + 200)
        if not np.isfinite(sseq).all():
            any_nan = True
            continue
        tail_spd = np.linalg.norm(sseq[-90:, 129:131], axis=-1)  # last 3 seconds
        stop_final_spds.append(float(tail_spd.mean()))
        stop_p95s.append(float(np.percentile(max_frame_joint_angle_deg(sseq), 95)))

    if any_nan or not idle_drifts:
        return {"ok": False, "nan": True, "score": 1e9}

    res = {
        "ok": True,
        "nan": False,
        "idle_60s_end_drift_m": round(float(np.mean(idle_drifts)), 3),
        "idle_60s_max_drift_m": round(float(np.max(idle_drifts)), 3),
        "idle_60s_hips_y_drift_m": round(float(np.max(idle_hips_drifts)), 4),
        "idle_60s_step_p95_deg": round(float(np.mean(idle_p95s)), 2),
        "idle_60s_diversity_l2": round(float(np.mean(idle_divs)), 4),
        "walk_60s_speed_err_mps": round(float(np.mean(walk_spd_errs)), 3),
        "walk_60s_step_p95_deg": round(float(np.mean(walk_p95s)), 2),
        "stop_15s_final_speed_mps": round(float(np.mean(stop_final_spds)), 3),
        "stop_15s_step_p95_deg": round(float(np.mean(stop_p95s)), 2),
    }
    # Lower is better composite stability score
    res["score"] = round(
        res["idle_60s_end_drift_m"] * 2.0
        + res["stop_15s_final_speed_mps"] * 4.0
        + res["walk_60s_speed_err_mps"] * 2.0
        + res["idle_60s_hips_y_drift_m"] * 20.0
        + max(0.0, res["walk_60s_step_p95_deg"] - 15.0) * 0.15,
        4,
    )
    res["passed_gates"] = (
        res["idle_60s_max_drift_m"] < 0.60
        and res["idle_60s_hips_y_drift_m"] < 0.05
        and res["stop_15s_final_speed_mps"] < 0.10
        and res["walk_60s_speed_err_mps"] < 0.18
        and res["walk_60s_step_p95_deg"] < 25.0
    )
    return res


def update_ema(ema_model, model, decay=0.995):
    with torch.no_grad():
        for p_ema, p in zip(ema_model.parameters(), model.parameters()):
            p_ema.mul_(decay).add_(p, alpha=1.0 - decay)


def train(args):
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    print(f"[train] device={device} ({torch.cuda.get_device_name(0) if device.type == 'cuda' else 'CPU'})")

    npz_data = np.load(args.data, allow_pickle=True)
    cond_schema = str(npz_data["condition_schema"]) if "condition_schema" in npz_data else CONDITION_SCHEMA
    assert int(npz_data["conds"].shape[1]) == COND_DIM, f"Expected cond_dim={COND_DIM}, got {npz_data['conds'].shape[1]}"

    train_ds = SplitMotionDataset(npz_data, "train")
    val_ds = SplitMotionDataset(npz_data, "validation")
    if len(val_ds) == 0:
        val_ds = SplitMotionDataset(npz_data, "val")
    test_ds = SplitMotionDataset(npz_data, "test")
    print(f"[train] data={args.data} schema={cond_schema} train_win={len(train_ds)} val_win={len(val_ds)} test_win={len(test_ds)}")

    train_loader = DataLoader(
        train_ds,
        batch_size=args.batch_size,
        sampler=train_ds.make_balanced_sampler(),
        drop_last=True,
        num_workers=0,
    )
    val_loader = DataLoader(val_ds, batch_size=args.batch_size, shuffle=False, num_workers=0)

    model = FuXuanCFM(
        pose_dim=POSE_DIM,
        cond_dim=COND_DIM,
        d_model=args.d_model,
        nhead=args.nhead,
        num_layers=args.layers,
        ffn_dim=args.d_model * 3,
    ).to(device)
    ema_model = copy.deepcopy(model).eval()
    n_params = sum(p.numel() for p in model.parameters())
    print(f"[train] FuXuanCFM params={n_params / 1e6:.2f}M hist_noise={args.hist_noise} epochs={args.epochs}")

    opt = torch.optim.AdamW(model.parameters(), lr=args.lr, weight_decay=1e-4)
    sched = torch.optim.lr_scheduler.CosineAnnealingLR(opt, T_max=args.epochs, eta_min=args.lr * 0.03)

    best_val_loss = float("inf")
    best_rollout_score = float("inf")
    best_rollout_metrics = None
    audit_history = []
    aborted_reason = ""
    os.makedirs(os.path.dirname(args.ckpt), exist_ok=True)

    t0 = time.perf_counter()
    for epoch in range(1, args.epochs + 1):
        model.train()
        total_loss = 0.0
        for hist, fut, cond in train_loader:
            hist = hist.to(device)
            fut = fut.to(device)
            cond = cond.to(device)

            # History Gaussian noise augmentation (prevents closed-loop exposure bias drift)
            if args.hist_noise > 0.0:
                noise_mask = (torch.rand((hist.shape[0], 1, 1), device=device) < 0.75).float()
                h_noise = torch.randn_like(hist) * args.hist_noise * noise_mask
                h_noise[:, :, -2:] = 0.0  # keep binary contacts clean
                hist_in = hist + h_noise
            else:
                hist_in = hist

            z = torch.randn_like(fut)
            t = torch.rand((fut.shape[0], 1), device=device)
            t_b = t[:, :, None]
            x_t = (1.0 - t_b) * z + t_b * fut
            v_target = fut - z

            opt.zero_grad(set_to_none=True)
            with torch.amp.autocast(device_type=device.type, dtype=torch.bfloat16, enabled=(device.type == "cuda")):
                v_pred = model(x_t, hist_in, cond, t)
                loss_fm = F.smooth_l1_loss(v_pred, v_target)
                x1_est = x_t + (1.0 - t_b) * v_pred
                vel_pred = x1_est[:, 1:, :-2] - x1_est[:, :-1, :-2]
                vel_gt = fut[:, 1:, :-2] - fut[:, :-1, :-2]
                loss_vel = F.smooth_l1_loss(vel_pred, vel_gt)
                # Boundary continuity from clean history to first predicted frame
                loss_cont = F.smooth_l1_loss(x1_est[:, 0, :-2] - hist[:, -1, :-2], fut[:, 0, :-2] - hist[:, -1, :-2])
                # Dedicated foot contact & root velocity/hips grounding losses (prevents 60s idle drift)
                loss_root = F.smooth_l1_loss(x1_est[:, :, 126:132], fut[:, :, 126:132])
                loss_contact = F.mse_loss(torch.clamp(x1_est[:, :, -2:], 0.0, 1.0), fut[:, :, -2:])
                loss = loss_fm + 0.6 * loss_vel + 0.6 * loss_cont + 2.5 * loss_root + 0.5 * loss_contact

            if not torch.isfinite(loss):
                aborted_reason = f"NaN/Inf train loss at epoch {epoch}"
                print(f"[WATCHDOG ABORT] {aborted_reason}")
                break

            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
            opt.step()
            update_ema(ema_model, model, decay=0.995 if epoch > 5 else 0.90)
            total_loss += float(loss.item())

        if aborted_reason:
            break

        sched.step()
        train_loss = total_loss / max(1, len(train_loader))

        # Evaluate validation loss
        if epoch == 1 or epoch % args.val_every == 0 or epoch == args.epochs:
            ema_model.eval()
            v_sum = 0.0
            with torch.no_grad():
                for hist, fut, cond in val_loader:
                    hist, fut, cond = hist.to(device), fut.to(device), cond.to(device)
                    z = torch.randn_like(fut)
                    t = torch.full((fut.shape[0], 1), 0.5, device=device)
                    t_b = t[:, :, None]
                    v_pred = ema_model((1.0 - t_b) * z + t_b * fut, hist, cond, t)
                    v_sum += float(F.smooth_l1_loss(v_pred, fut - z).item())
            val_loss = v_sum / max(1, len(val_loader))
            if not math.isfinite(val_loss) or (epoch > 30 and val_loss > best_val_loss * 4.0):
                aborted_reason = f"Val loss diverged at epoch {epoch}: val={val_loss:.4f} best={best_val_loss:.4f}"
                print(f"[WATCHDOG ABORT] {aborted_reason}")
                break
            best_val_loss = min(best_val_loss, val_loss)
            print(f"  epoch {epoch:3d}/{args.epochs} train={train_loss:.5f} val={val_loss:.5f} elapsed={time.perf_counter() - t0:.1f}s", flush=True)

        # 60-second closed-loop roll-out audit
        if epoch % args.audit_every == 0 or epoch == args.epochs:
            audit = run_closed_loop_audit(ema_model, train_ds.pose_mean, train_ds.pose_std, val_ds, device, args.ode_steps)
            audit["epoch"] = epoch
            audit_history.append(audit)
            print(f"  [AUDIT ep={epoch}] {json.dumps(audit)}", flush=True)
            if audit["ok"] and audit["score"] < best_rollout_score:
                best_rollout_score = audit["score"]
                best_rollout_metrics = audit
                torch.save({
                    "state_dict": ema_model.state_dict(),
                    "pose_mean": train_ds.pose_mean,
                    "pose_std": train_ds.pose_std,
                    "condition_schema": cond_schema,
                    "config": dict(d_model=args.d_model, nhead=args.nhead, layers=args.layers, ode_steps=args.ode_steps),
                    "audit": audit,
                }, args.ckpt)

    # Load best roll-out checkpoint for final test-set audit & single-file ONNX export
    if os.path.exists(args.ckpt):
        best_blob = torch.load(args.ckpt, map_location="cpu", weights_only=False)
        ema_model.load_state_dict(best_blob["state_dict"])
        ema_model.to(device).eval()

    test_audit = run_closed_loop_audit(ema_model, train_ds.pose_mean, train_ds.pose_std, test_ds, device, args.ode_steps) if len(test_ds) > 0 else {}
    print(f"[FINAL TEST AUDIT (ACCAD Female1 Holdout)] {json.dumps(test_audit)}", flush=True)

    # Export self-contained single-file ONNX (baked-in mean/std, external_data=False)
    os.makedirs(os.path.dirname(args.onnx), exist_ok=True)
    ema_model.cpu().eval()
    sampler = FuXuanCFMSampler(
        ema_model,
        torch.from_numpy(train_ds.pose_mean),
        torch.from_numpy(train_ds.pose_std),
        steps=args.ode_steps,
    ).eval()

    dummy_hist = torch.from_numpy(train_ds.poses[:HIST_LEN][None, :, :])
    dummy_cond = torch.from_numpy(make_planned_cond(0.0, 0.5, 0.0)[None, :])
    dummy_noise = torch.randn(1, FUT_LEN, POSE_DIM)
    torch.onnx.export(
        sampler,
        (dummy_hist, dummy_cond, dummy_noise),
        args.onnx,
        input_names=["hist_raw", "cond", "noise"],
        output_names=["future_raw"],
        opset_version=18,
        do_constant_folding=True,
        external_data=False,
    )
    # Remove any leftover sidecar from older exports
    sidecar = args.onnx + ".data"
    if os.path.exists(sidecar):
        os.remove(sidecar)

    size_mb = os.path.getsize(args.onnx) / (1024 * 1024)
    sha = hashlib.sha256(open(args.onnx, "rb").read()).hexdigest()

    # ONNX parity + 4-thread CPU P50/P99 benchmark
    import onnxruntime as ort
    with torch.no_grad():
        ref = sampler(dummy_hist, dummy_cond, dummy_noise).numpy()
    so = ort.SessionOptions()
    so.intra_op_num_threads = 4
    so.inter_op_num_threads = 1
    sess = ort.InferenceSession(args.onnx, sess_options=so, providers=["CPUExecutionProvider"])
    feeds = {
        "hist_raw": dummy_hist.numpy(),
        "cond": dummy_cond.numpy(),
        "noise": dummy_noise.numpy(),
    }
    out = sess.run(None, feeds)[0]
    max_err = float(np.max(np.abs(out - ref)))
    for _ in range(10):
        sess.run(None, feeds)
    times = []
    for _ in range(100):
        ts = time.perf_counter()
        sess.run(None, feeds)
        times.append((time.perf_counter() - ts) * 1000.0)
    cpu_p50 = float(np.percentile(times, 50))
    cpu_p99 = float(np.percentile(times, 99))
    print(f"[export] Single-file ONNX: {args.onnx} ({size_mb:.2f} MB) max_err={max_err:.2e} CPU-4t P50={cpu_p50:.2f}ms P99={cpu_p99:.2f}ms")

    # Write model_manifest.json + audit report
    manifest_path = os.path.join(os.path.dirname(args.onnx), "model_manifest.json")
    manifest = {
        "schema_version": 1,
        "model_file": os.path.basename(args.onnx),
        "sha256": sha,
        "size_mb": round(size_mb, 3),
        "fps": TARGET_FPS,
        "hist_len": HIST_LEN,
        "fut_len": FUT_LEN,
        "exec_len": EXEC_LEN,
        "ode_steps": args.ode_steps,
        "pose_dim": POSE_DIM,
        "cond_dim": COND_DIM,
        "condition_schema": cond_schema,
        "bone_order": CORE_BONES,
        "normalization_baked_in": True,
        "cpu_4t_p50_ms": round(cpu_p50, 2),
        "cpu_4t_p99_ms": round(cpu_p99, 2),
        "onnx_parity_max_err": max_err,
    }
    with open(manifest_path, "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=2)

    report = {
        "aborted_reason": aborted_reason,
        "elapsed_sec": round(time.perf_counter() - t0, 1),
        "best_val_loss": round(best_val_loss, 5),
        "best_val_rollout": best_rollout_metrics,
        "unseen_test_rollout": test_audit,
        "manifest": manifest,
        "audit_history": audit_history,
    }
    report_json = os.path.join(os.path.dirname(args.onnx), "v1_audit_report.json")
    with open(report_json, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2)

    verdict = "PASS" if (not aborted_reason and best_rollout_metrics and best_rollout_metrics.get("passed_gates")) else "NEEDS_REVIEW"
    md_path = os.path.join(os.path.dirname(args.onnx), "v1_audit_report.md")
    with open(md_path, "w", encoding="utf-8") as f:
        f.write(f"# FuXuan-CFM v1 Overnight Audit Report ({verdict})\n\n")
        f.write(f"- **Verdict**: `{verdict}` {('(' + aborted_reason + ')') if aborted_reason else ''}\n")
        f.write(f"- **Elapsed**: `{report['elapsed_sec']}s` | **Best Val Loss**: `{best_val_loss:.5f}`\n")
        f.write(f"- **Single-file ONNX**: `{args.onnx}` (`{size_mb:.2f} MB`, parity `max_err={max_err:.2e}`, CPU-4t `P50={cpu_p50:.2f}ms / P99={cpu_p99:.2f}ms`)\n\n")
        f.write("## Best Validation 60s Closed-Loop Roll-out\n```json\n")
        f.write(json.dumps(best_rollout_metrics, indent=2))
        f.write("\n```\n\n## Unseen ACCAD Female1 Holdout 60s Closed-Loop Roll-out\n```json\n")
        f.write(json.dumps(test_audit, indent=2))
        f.write("\n```\n")
    print(f"[audit] Report written to {md_path} (verdict={verdict})")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", default="motion_gen/data/fuxuan_n1_daily_v2.npz")
    parser.add_argument("--ckpt", default="motion_gen/checkpoints/fuxuan_cfm_v1_best.pt")
    parser.add_argument("--onnx", default="motion_gen/exports/fuxuan_cfm_v1.onnx")
    parser.add_argument("--epochs", type=int, default=400)
    parser.add_argument("--batch-size", type=int, default=128)
    parser.add_argument("--d-model", type=int, default=256)
    parser.add_argument("--nhead", type=int, default=8)
    parser.add_argument("--layers", type=int, default=6)
    parser.add_argument("--lr", type=float, default=3e-4)
    parser.add_argument("--hist-noise", type=float, default=0.03)
    parser.add_argument("--ode-steps", type=int, default=4)
    parser.add_argument("--val-every", type=int, default=10)
    parser.add_argument("--audit-every", type=int, default=50)
    train(parser.parse_args())

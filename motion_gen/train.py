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
    CORE_BONES, NUM_BONES, POSE_DIM, COND_DIM, CONDITION_DIMS, CONDITION_SCHEMA,
    DEFAULT_DAILY_COND, HIST_LEN, FUT_LEN, EXEC_LEN, TARGET_FPS, rot6d_to_matrix,
)
from model import FuXuanCFM, FuXuanCFMSampler
from prepare_training_data import plan_trajectory


ROOT_VELOCITY = slice(129, 132)
ROLLOUT_FRAMES = 3 * EXEC_LEN


class SplitMotionDataset(Dataset):
    def __init__(self, npz_data, split_name: str, include_rollout_indices=False,
                 rollout_frames=ROLLOUT_FRAMES):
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
        self.include_rollout_indices = include_rollout_indices
        self.rollout_starts = np.zeros(len(self.poses), dtype=bool)
        win_len = HIST_LEN + FUT_LEN
        for idx, (s, e) in enumerate(bounds):
            if splits[idx] != split_name:
                continue
            act = actions[idx]
            s_i, e_i = int(s), int(e)
            if e_i - s_i >= win_len:
                self.clips_by_action.setdefault(act, []).append((s_i, e_i))
                if include_rollout_indices and e_i - s_i >= HIST_LEN + rollout_frames:
                    self.rollout_starts[s_i:e_i - HIST_LEN - rollout_frames + 1] = True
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
        if self.include_rollout_indices:
            return hist, fut, cond, i if self.rollout_starts[i] else -1
        return hist, fut, cond

    def make_balanced_sampler(self, exponent=0.5):
        counts = {}
        for a in self.window_actions:
            counts[a] = counts.get(a, 0) + 1
        weights = [counts[a] ** -exponent for a in self.window_actions]
        return WeightedRandomSampler(weights, num_samples=len(weights), replacement=True)


def make_planned_cond(vx: float, vz: float, yaw_rate: float, cond_dim: int = COND_DIM,
                      daily: np.ndarray | None = None) -> np.ndarray:
    """Build 12-dim v1 or 18-dim v2 local-trajectory condition matching prepare_training_data.py."""
    out = np.zeros(cond_dim, dtype=np.float32)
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
    if cond_dim > COND_DIM:
        tail = DEFAULT_DAILY_COND if daily is None else np.asarray(daily, dtype=np.float32)
        out[COND_DIM:cond_dim] = tail[:cond_dim - COND_DIM]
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
def run_closed_loop_audit(model, pose_mean, pose_std, val_ds, device, ode_steps=4, seeds=(0, 1, 2),
                          walk_speed=.36):
    """
    Run closed-loop receding-horizon (K_exec=8) roll-out audit:
      1) idle_60s (0 m/s for 60s)
      2) walk_60s (desktop walking speed for 60s)
      3) walk_to_stop_15s (desktop walking speed for 4s -> zero for 11s)
    """
    model.eval()
    mean_t = torch.from_numpy(pose_mean).to(device)
    std_t = torch.from_numpy(pose_std).to(device)
    sampler = FuXuanCFMSampler(model, mean_t, std_t, steps=ode_steps).to(device).eval()

    idle_clips = val_ds.clips_by_action.get("idle") or next(iter(val_ds.clips_by_action.values()))
    walk_clips = val_ds.clips_by_action.get("walk") or next(iter(val_ds.clips_by_action.values()))
    idle_s, _ = idle_clips[0]
    # Use a history already moving near the desktop target when the split has one.
    walk_s, _ = min(walk_clips, key=lambda bounds: abs(float(np.median(np.linalg.norm(
        val_ds.poses[bounds[0] + 1:bounds[0] + HIST_LEN, 129:131], axis=1))) - walk_speed))
    seed_idle = val_ds.poses[idle_s:idle_s + HIST_LEN].copy()
    seed_walk = val_ds.poses[walk_s:walk_s + HIST_LEN].copy()

    idle_target = np.array([0.0, 0.0, 0.0])
    walk_target = np.array([0.0, walk_speed, 0.0])

    cond_dim = int(val_ds.conds.shape[1])

    def rollout(init_hist, cond_schedule, n_chunks, seed, daily_override=None):
        gen = torch.Generator(device=device).manual_seed(seed + 1337)
        hist = torch.from_numpy(init_hist[None, :, :]).to(device)
        traj = []
        previous = init_hist[-1:, 129:132]
        daily_vec = DEFAULT_DAILY_COND if daily_override is None else np.asarray(daily_override, dtype=np.float32)
        for c_idx in range(n_chunks):
            condition = plan_trajectory(previous, cond_schedule(c_idx), 1.5, 3.0)
            if cond_dim > COND_DIM:
                tail = np.broadcast_to(daily_vec[:cond_dim - COND_DIM], (len(condition), cond_dim - COND_DIM))
                condition = np.hstack((condition, tail)).astype(np.float32)
            c_t = torch.from_numpy(condition).to(device)
            noise = torch.randn((1, FUT_LEN, POSE_DIM), generator=gen, device=device)
            fut = sampler(hist, c_t, noise)  # (1, 16, 134) raw
            exec_seg = fut[:, :EXEC_LEN, :]
            traj.append(exec_seg[0].cpu().numpy())
            previous = traj[-1][-1:, 129:132]
            hist = exec_seg
        return np.concatenate(traj, axis=0)  # (n_chunks * 8, 134)

    idle_drifts, idle_peak_drifts, idle_hips_drifts, idle_p95s, idle_divs = [], [], [], [], []
    walk_spd_errs, walk_p95s = [], []
    straight_heading_errors = []
    stop_final_spds, stop_p95s = [], []
    any_nan = False

    n_chunks_60s = int(math.ceil(60.0 * TARGET_FPS / EXEC_LEN))  # 225 chunks = 60.0s
    n_chunks_15s = int(math.ceil(15.0 * TARGET_FPS / EXEC_LEN))  # 57 chunks = 15.2s

    for sd in seeds:
        # 1) Idle 60s
        seq = rollout(seed_idle, lambda _: idle_target, n_chunks_60s, sd)
        if not np.isfinite(seq).all():
            any_nan = True
            continue
        dt = 1.0 / TARGET_FPS
        vel_xz = seq[:, 129:131]
        delta = seq[:, 131] * dt
        heading = np.cumsum(delta) - delta * .5
        vx, vz = vel_xz.T
        pos_xz = np.cumsum(np.column_stack((vx * np.cos(heading) + vz * np.sin(heading),
                                           vz * np.cos(heading) - vx * np.sin(heading))) * dt, axis=0)
        idle_drifts.append(float(np.linalg.norm(pos_xz[-1])))
        idle_peak_drifts.append(float(np.linalg.norm(pos_xz, axis=1).max()))
        base_y = float(seed_idle[-1, 127])
        idle_hips_drifts.append(float(np.max(np.abs(seq[:, 127] - base_y))))
        idle_p95s.append(float(np.percentile(max_frame_joint_angle_deg(seq), 95)))
        # Measure non-repetition diversity across 10s blocks
        b0, b1, b2 = seq[0:300, :126].mean(0), seq[600:900, :126].mean(0), seq[1200:1500, :126].mean(0)
        idle_divs.append(float(0.5 * (np.linalg.norm(b1 - b0) + np.linalg.norm(b2 - b1))))

        # 2) Walk 60s
        wseq = rollout(seed_walk, lambda _: walk_target, n_chunks_60s, sd + 100)
        if not np.isfinite(wseq).all():
            any_nan = True
            continue
        w_spd = np.linalg.norm(wseq[:, 129:131], axis=-1)
        walk_spd_errs.append(float(np.abs(w_spd - walk_speed).mean()))
        walk_p95s.append(float(np.percentile(max_frame_joint_angle_deg(wseq), 95)))
        straight_heading_errors.append(float(np.degrees(np.abs(np.cumsum(wseq[:, 131] * dt)).max())))

        # 3) Walk 4s -> Stop 11s
        stop_at = int(round(4.0 * TARGET_FPS / EXEC_LEN))
        sseq = rollout(seed_walk, lambda ci: walk_target if ci < stop_at else idle_target, n_chunks_15s, sd + 200)
        if not np.isfinite(sseq).all():
            any_nan = True
            continue
        tail_spd = np.linalg.norm(sseq[-90:, 129:131], axis=-1)  # last 3 seconds
        stop_final_spds.append(float(tail_spd.mean()))
        stop_p95s.append(float(np.percentile(max_frame_joint_angle_deg(sseq), 95)))

    if any_nan or not idle_drifts:
        return {"ok": False, "nan": True, "score": 1e9}

    v2_probes = {}
    if cond_dim > COND_DIM:
        n_probe = int(math.ceil(4.0 * TARGET_FPS / EXEC_LEN))  # 4s probe
        stand_daily = np.array([1.0, 0.10, 0.10, 0.0, 0.0, 0.5], dtype=np.float32)
        sit_daily = np.array([0.45, 0.15, 0.15, 0.0, 0.0, 0.5], dtype=np.float32)
        gest_daily = np.array([1.0, 0.80, 0.70, 0.0, 0.0, 0.5], dtype=np.float32)
        s_stand = rollout(seed_idle, lambda _: idle_target, n_probe, seeds[0] + 300, daily_override=stand_daily)
        s_sit = rollout(seed_idle, lambda _: idle_target, n_probe, seeds[0] + 300, daily_override=sit_daily)
        s_gest = rollout(seed_idle, lambda _: idle_target, n_probe, seeds[0] + 300, daily_override=gest_daily)
        if np.isfinite(s_stand).all() and np.isfinite(s_sit).all() and np.isfinite(s_gest).all():
            # Last 2 seconds mean hips_y drop when requesting sit vs stand
            v2_probes["v2_sit_pelvis_drop_m"] = round(float(s_stand[-60:, 127].mean() - s_sit[-60:, 127].mean()), 4)
            # Mean per-frame joint step delta (deg) when requesting active gesture vs quiet stand
            v2_probes["v2_gesture_step_delta_deg"] = round(
                float(max_frame_joint_angle_deg(s_gest).mean() - max_frame_joint_angle_deg(s_stand).mean()), 2
            )

    res = {
        "ok": True,
        "nan": False,
        "idle_60s_end_drift_m": round(float(np.mean(idle_drifts)), 3),
        "idle_60s_max_drift_m": round(float(np.max(idle_peak_drifts)), 3),
        "idle_60s_hips_y_drift_m": round(float(np.max(idle_hips_drifts)), 4),
        "idle_60s_step_p95_deg": round(float(np.mean(idle_p95s)), 2),
        "idle_60s_diversity_l2": round(float(np.mean(idle_divs)), 4),
        "walk_60s_speed_err_mps": round(float(np.mean(walk_spd_errs)), 3),
        "walk_60s_step_p95_deg": round(float(np.mean(walk_p95s)), 2),
        "walk_60s_peak_heading_error_deg": round(float(np.max(straight_heading_errors)), 2),
        "stop_15s_final_speed_mps": round(float(np.mean(stop_final_spds)), 3),
        "stop_15s_worst_final_speed_mps": round(float(np.max(stop_final_spds)), 3),
        "stop_15s_step_p95_deg": round(float(np.mean(stop_p95s)), 2),
        **v2_probes,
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
    res["gate_ratios"] = {metric: res[metric] / limit for metric, limit in AUDIT_LIMITS.items()}
    res["passed_gates"] = all(value < 1 for value in res["gate_ratios"].values())
    return res


AUDIT_LIMITS = {
    "idle_60s_max_drift_m": .60,
    "idle_60s_hips_y_drift_m": .05,
    "walk_60s_peak_heading_error_deg": 30.,
    "stop_15s_worst_final_speed_mps": .10,
    "walk_60s_speed_err_mps": .18,
    "walk_60s_step_p95_deg": 25.,
}


def checkpoint_rank(audit, heading_weight):
    """Passing checkpoints take priority, then minimize the worst failed gate."""
    score = audit["score"] + heading_weight * audit.get("walk_60s_peak_heading_error_deg", 0.)
    worst_ratio = max(audit["gate_ratios"].values())
    return (not audit["passed_gates"], 0. if audit["passed_gates"] else worst_ratio, score)


def update_ema(ema_model, model, decay=0.995):
    with torch.no_grad():
        for p_ema, p in zip(ema_model.parameters(), model.parameters()):
            p_ema.mul_(decay).add_(p, alpha=1.0 - decay)


def integrated_root(velocities):
    """Integrate local X/Z velocity and unwrapped yaw at the BVH frame rate."""
    vx, vz, yaw_rate = velocities.float().unbind(dim=-1)
    yaw_step = yaw_rate / TARGET_FPS
    yaw = yaw_step.cumsum(dim=1)
    middle = yaw - yaw_step * .5
    c, s = middle.cos(), middle.sin()
    x = (vx * c + vz * s).cumsum(dim=1) / TARGET_FPS
    z = (vz * c - vx * s).cumsum(dim=1) / TARGET_FPS
    return torch.stack((x, z, yaw), dim=-1)


def cumulative_root_loss(sampler, history, conditions, reference, noise_generator):
    """Feed back committed blocks and supervise their integrated root motion."""
    blocks = []
    for condition in conditions.unbind(dim=1):
        noise = torch.randn((len(history), FUT_LEN, POSE_DIM), generator=noise_generator,
                            device=history.device)
        history = sampler(history, condition, noise)[:, :EXEC_LEN]
        blocks.append(history[:, :, ROOT_VELOCITY])
    predicted = integrated_root(torch.cat(blocks, dim=1))
    expected = integrated_root(reference)
    return F.smooth_l1_loss(predicted, expected, beta=.1)


def train(args):
    torch.manual_seed(args.seed)
    np.random.seed(args.seed)
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    print(f"[train] device={device} ({torch.cuda.get_device_name(0) if device.type == 'cuda' else 'CPU'})")

    npz_data = np.load(args.data, allow_pickle=True)
    cond_schema = str(npz_data["condition_schema"]) if "condition_schema" in npz_data else CONDITION_SCHEMA
    cond_dim = int(npz_data["conds"].shape[1])
    expected_cond_dim = CONDITION_DIMS.get(cond_schema, COND_DIM)
    assert cond_dim == expected_cond_dim, f"Expected cond_dim={expected_cond_dim} for {cond_schema}, got {cond_dim}"

    use_rollout = args.cumulative_root_weight > 0 and not args.export_only
    rollout_frames = args.cumulative_root_blocks * EXEC_LEN
    train_ds = SplitMotionDataset(npz_data, "train", include_rollout_indices=use_rollout,
                                  rollout_frames=rollout_frames)
    if use_rollout and not train_ds.rollout_starts.any():
        raise ValueError(f"No training clip supports {args.cumulative_root_blocks} rollout blocks")
    val_ds = SplitMotionDataset(npz_data, "validation")
    if len(val_ds) == 0:
        val_ds = SplitMotionDataset(npz_data, "val")
    test_ds = SplitMotionDataset(npz_data, "test")
    print(f"[train] data={args.data} schema={cond_schema} train_win={len(train_ds)} val_win={len(val_ds)} test_win={len(test_ds)}")

    train_loader = DataLoader(
        train_ds,
        batch_size=args.batch_size,
        sampler=train_ds.make_balanced_sampler(args.action_balance),
        drop_last=True,
        num_workers=0,
    )
    val_loader = DataLoader(val_ds, batch_size=args.batch_size, shuffle=False, num_workers=0)

    model = FuXuanCFM(
        pose_dim=POSE_DIM,
        cond_dim=cond_dim,
        d_model=args.d_model,
        nhead=args.nhead,
        num_layers=args.layers,
        ffn_dim=args.d_model * 3,
    ).to(device)
    ema_model = copy.deepcopy(model).eval()
    if args.export_only:
        checkpoint = torch.load(args.ckpt, map_location="cpu", weights_only=False)
        ema_model.load_state_dict(checkpoint["state_dict"])
        metrics = checkpoint["audit"]
        export_model(args, ema_model, train_ds, test_ds, device, cond_schema, metrics,
                     checkpoint.get("best_val_loss"), checkpoint.get("elapsed_sec"), [metrics], "")
        return
    n_params = sum(p.numel() for p in model.parameters())
    print(f"[train] FuXuanCFM params={n_params / 1e6:.2f}M hist_noise={args.hist_noise} "
          f"root_history_noise_scale={args.root_history_noise_scale} "
          f"cumulative_root_weight={args.cumulative_root_weight} "
          f"cumulative_root_blocks={args.cumulative_root_blocks} seed={args.seed} epochs={args.epochs}")

    if use_rollout:
        rollout_sampler = FuXuanCFMSampler(model, torch.from_numpy(train_ds.pose_mean),
                                          torch.from_numpy(train_ds.pose_std), steps=args.ode_steps).to(device)
        rollout_noise = torch.Generator(device=device).manual_seed(args.seed + 1)
        rollout_devices = [torch.cuda.current_device()] if device.type == "cuda" else []
        history_offsets = np.arange(HIST_LEN)
        root_offsets = np.arange(HIST_LEN, HIST_LEN + rollout_frames)
        condition_offsets = np.arange(HIST_LEN - 1, HIST_LEN + rollout_frames - 1, EXEC_LEN)

    opt = torch.optim.AdamW(model.parameters(), lr=args.lr, weight_decay=1e-4)
    sched = torch.optim.lr_scheduler.CosineAnnealingLR(opt, T_max=args.epochs, eta_min=args.lr * 0.03)

    best_val_loss = float("inf")
    best_rollout_rank = None
    best_rollout_metrics = None
    audit_history = []
    aborted_reason = ""
    os.makedirs(os.path.dirname(args.ckpt), exist_ok=True)

    t0 = time.perf_counter()
    for epoch in range(1, args.epochs + 1):
        model.train()
        total_loss = 0.0
        rollout_total, rollout_batches = 0., 0
        for batch in train_loader:
            hist, fut, cond = batch[:3]
            hist = hist.to(device)
            fut = fut.to(device)
            cond = cond.to(device)
            if args.cond_dropout > 0.0 and cond_dim > COND_DIM:
                drop_mask = (torch.rand((cond.shape[0], 1), device=device) < args.cond_dropout)
                default_tail = torch.from_numpy(DEFAULT_DAILY_COND[:cond_dim - COND_DIM]).to(device)
                cond = cond.clone()
                cond[:, COND_DIM:] = torch.where(drop_mask, default_tail[None, :], cond[:, COND_DIM:])

            # History Gaussian noise augmentation (prevents closed-loop exposure bias drift)
            if args.hist_noise > 0.0:
                noise_mask = (torch.rand((hist.shape[0], 1, 1), device=device) < 0.75).float()
                h_noise = torch.randn_like(hist) * args.hist_noise * noise_mask
                h_noise[:, :, 129:132] *= args.root_history_noise_scale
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
                root_bias = (x1_est[:, :EXEC_LEN, 129:132] - fut[:, :EXEC_LEN, 129:132]).mean(dim=1)
                loss_root_bias = F.smooth_l1_loss(root_bias, torch.zeros_like(root_bias))
                loss = (loss_fm + 0.6 * loss_vel + 0.6 * loss_cont + 2.5 * loss_root +
                        0.5 * loss_contact + args.root_bias_weight * loss_root_bias)

                if use_rollout:
                    starts = batch[3].numpy()
                    starts = starts[starts >= 0][:16]
                    if len(starts):
                        history = torch.from_numpy(train_ds.poses[starts[:, None] + history_offsets]).to(device)
                        conditions = torch.from_numpy(train_ds.conds[starts[:, None] + condition_offsets]).to(device)
                        reference = torch.from_numpy(train_ds.poses[starts[:, None] + root_offsets, ROOT_VELOCITY]).to(device)
                        # Auxiliary dropout must not consume the original training stream.
                        with torch.random.fork_rng(devices=rollout_devices):
                            drift_loss = cumulative_root_loss(rollout_sampler, history, conditions, reference, rollout_noise)
                        loss = loss + args.cumulative_root_weight * drift_loss
                        rollout_total += drift_loss.detach().item()
                        rollout_batches += 1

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
            extra = f" cumulative_root={rollout_total / rollout_batches:.5f}" if rollout_batches else ""
            print(f"  epoch {epoch:3d}/{args.epochs} train={train_loss:.5f} val={val_loss:.5f}{extra} elapsed={time.perf_counter() - t0:.1f}s", flush=True)

        # 60-second closed-loop roll-out audit
        if epoch % args.audit_every == 0 or epoch == args.epochs:
            audit = run_closed_loop_audit(ema_model, train_ds.pose_mean, train_ds.pose_std, val_ds, device, args.ode_steps)
            audit["epoch"] = epoch
            audit_history.append(audit)
            print(f"  [AUDIT ep={epoch}] {json.dumps(audit)}", flush=True)
            rank = checkpoint_rank(audit, args.heading_score_weight) if audit["ok"] else None
            if rank is not None and (best_rollout_rank is None or rank < best_rollout_rank):
                best_rollout_rank = rank
                best_rollout_metrics = audit
                torch.save({
                    "state_dict": ema_model.state_dict(),
                    "pose_mean": train_ds.pose_mean,
                    "pose_std": train_ds.pose_std,
                    "condition_schema": cond_schema,
                    "config": dict(d_model=args.d_model, nhead=args.nhead, layers=args.layers, ode_steps=args.ode_steps),
                    "audit": audit,
                    "best_val_loss": best_val_loss,
                    "elapsed_sec": time.perf_counter() - t0,
                }, args.ckpt)

    # Load best roll-out checkpoint for final test-set audit & single-file ONNX export
    if os.path.exists(args.ckpt):
        best_blob = torch.load(args.ckpt, map_location="cpu", weights_only=False)
        ema_model.load_state_dict(best_blob["state_dict"])
        ema_model.to(device).eval()

    export_model(args, ema_model, train_ds, test_ds, device, cond_schema, best_rollout_metrics,
                 best_val_loss, time.perf_counter() - t0, audit_history, aborted_reason)


def export_model(args, ema_model, train_ds, test_ds, device, cond_schema, best_rollout_metrics,
                 best_val_loss, elapsed_sec, audit_history, aborted_reason):
    test_audit = run_closed_loop_audit(ema_model, train_ds.pose_mean, train_ds.pose_std, test_ds, device, args.ode_steps) if len(test_ds) > 0 else {}
    print(f"[FINAL TEST AUDIT] {json.dumps(test_audit)}", flush=True)

    # Export self-contained single-file ONNX (baked-in mean/std, external_data=False)
    os.makedirs(os.path.dirname(args.onnx), exist_ok=True)
    ema_model.cpu().eval()
    sampler = FuXuanCFMSampler(
        ema_model,
        torch.from_numpy(train_ds.pose_mean),
        torch.from_numpy(train_ds.pose_std),
        steps=args.ode_steps,
    ).eval()

    cond_dim = int(train_ds.conds.shape[1])
    dummy_hist = torch.from_numpy(train_ds.poses[:HIST_LEN][None, :, :])
    dummy_cond = torch.from_numpy(make_planned_cond(0.0, 0.5, 0.0, cond_dim=cond_dim)[None, :])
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
        verbose=False,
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
        "cond_dim": cond_dim,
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
        "elapsed_sec": round(elapsed_sec, 1) if elapsed_sec is not None else None,
        "best_val_loss": round(best_val_loss, 5) if best_val_loss is not None else None,
        "best_val_rollout": best_rollout_metrics,
        "unseen_test_rollout": test_audit,
        "manifest": manifest,
        "audit_history": audit_history,
        "seed": args.seed,
        "root_history_noise_scale": args.root_history_noise_scale,
        "cumulative_root_weight": args.cumulative_root_weight,
        "cumulative_root_blocks": args.cumulative_root_blocks,
    }
    report_json = os.path.join(os.path.dirname(args.onnx), "v1_audit_report.json")
    with open(report_json, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2)

    validation_passed = bool(best_rollout_metrics and best_rollout_metrics.get("passed_gates"))
    verdict = "PASS" if not aborted_reason and validation_passed and test_audit.get("passed_gates") else "NEEDS_REVIEW"
    md_path = os.path.join(os.path.dirname(args.onnx), "v1_audit_report.md")
    with open(md_path, "w", encoding="utf-8") as f:
        f.write(f"# FuXuan-CFM v1 Overnight Audit Report ({verdict})\n\n")
        f.write(f"- **Verdict**: `{verdict}` {('(' + aborted_reason + ')') if aborted_reason else ''}\n")
        f.write(f"- **Elapsed (s)**: `{report['elapsed_sec']}` | **Best Val Loss**: `{report['best_val_loss']}`\n")
        f.write(f"- **Single-file ONNX**: `{args.onnx}` (`{size_mb:.2f} MB`, parity `max_err={max_err:.2e}`, CPU-4t `P50={cpu_p50:.2f}ms / P99={cpu_p99:.2f}ms`)\n\n")
        f.write("## Best Validation 60s Closed-Loop Roll-out\n```json\n")
        f.write(json.dumps(best_rollout_metrics, indent=2))
        f.write("\n```\n\n## Held-Out 60s Closed-Loop Roll-out\n```json\n")
        f.write(json.dumps(test_audit, indent=2))
        f.write("\n```\n")
    print(f"[audit] Report written to {md_path} (verdict={verdict})")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", default="motion_gen/data/fuxuan_n1_daily_v2.npz")
    parser.add_argument("--ckpt", default="motion_gen/checkpoints/fuxuan_cfm_v1_best.pt")
    parser.add_argument("--onnx", default="motion_gen/exports/fuxuan_cfm_v1.onnx")
    parser.add_argument("--epochs", type=int, default=400)
    parser.add_argument("--seed", type=int, default=20261202)
    parser.add_argument("--action-balance", type=float, default=0.5, help="Inverse action-frequency exponent for training windows.")
    parser.add_argument("--export-only", action="store_true", help="Audit and export an existing checkpoint.")
    parser.add_argument("--batch-size", type=int, default=128)
    parser.add_argument("--d-model", type=int, default=256)
    parser.add_argument("--nhead", type=int, default=8)
    parser.add_argument("--layers", type=int, default=6)
    parser.add_argument("--lr", type=float, default=3e-4)
    parser.add_argument("--hist-noise", type=float, default=0.03)
    parser.add_argument("--cond-dropout", type=float, default=0.0,
                        help="Probability of replacing v2 daily condition dims (12..) with neutral defaults.")
    parser.add_argument("--root-history-noise-scale", type=float, default=1.0,
                        help="Scale history noise on root velocity and yaw rate only.")
    parser.add_argument("--root-bias-weight", type=float, default=0.0)
    parser.add_argument("--cumulative-root-weight", type=float, default=0.0,
                        help="Weight of the closed-loop displacement and yaw loss.")
    parser.add_argument("--cumulative-root-blocks", type=int, default=3,
                        help="Number of consecutive committed blocks in the auxiliary rollout.")
    parser.add_argument("--heading-score-weight", type=float, default=0.0)
    parser.add_argument("--ode-steps", type=int, default=4)
    parser.add_argument("--val-every", type=int, default=10)
    parser.add_argument("--audit-every", type=int, default=50)
    args = parser.parse_args()
    if args.cumulative_root_blocks < 1:
        parser.error("--cumulative-root-blocks must be positive")
    train(args)

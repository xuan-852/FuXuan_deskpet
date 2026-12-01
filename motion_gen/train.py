"""Train FuXuan-CFM on RTX 5070 Ti (BF16), export ONNX, and benchmark low-end CPU latency."""
import argparse
import os
import time
import numpy as np
import torch
import torch.nn.functional as F
from torch.utils.data import Dataset, DataLoader
from schema import POSE_DIM, HIST_LEN, FUT_LEN, TARGET_FPS
from model import FuXuanCFM, FuXuanCFMSampler
from prepare_training_data import CONDITION_SCHEMA


class MotionWindowDataset(Dataset):
    def __init__(self, npz_path: str, split: str = "train"):
        with np.load(npz_path, allow_pickle=False) as data:
            if ("condition_schema" not in data or data["condition_schema"].item() != CONDITION_SCHEMA
                    or int(data["fps"]) != TARGET_FPS):
                raise ValueError("Use a dataset built by prepare_training_data.py")
            self.poses = data["poses"].astype(np.float32)
            self.conds = data["conds"].astype(np.float32)
            self.pose_mean = data["pose_mean"].astype(np.float32)
            self.pose_std = data["pose_std"].astype(np.float32)
            bounds = data["clip_bounds"][data["clip_splits"] == split]
        self.norm_poses = (self.poses - self.pose_mean) / self.pose_std

        self.windows = []
        win_len = HIST_LEN + FUT_LEN
        for s, e in bounds:
            for i in range(int(s), int(e) - win_len + 1):
                self.windows.append(i)

    def __len__(self):
        return len(self.windows)

    def __getitem__(self, idx):
        i = self.windows[idx]
        hist = self.norm_poses[i:i + HIST_LEN]
        fut = self.norm_poses[i + HIST_LEN:i + HIST_LEN + FUT_LEN]
        # The last observed frame and the controller intent define the cue.
        cond = self.conds[i + HIST_LEN - 1]
        return hist, fut, cond


def train(args):
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    print(f"[train] device={device} ({torch.cuda.get_device_name(0) if device.type == 'cuda' else 'CPU'})")

    ds = MotionWindowDataset(args.data)
    if not len(ds):
        raise ValueError("The training split contains no continuous motion windows")
    loader = DataLoader(ds, batch_size=args.batch_size, shuffle=True, drop_last=True, num_workers=0)
    if not len(loader):
        raise ValueError("Batch size exceeds the number of training windows")
    print(f"[train] windows={len(ds)} batches/epoch={len(loader)}")

    model = FuXuanCFM(
        cond_dim=ds.conds.shape[1],
        d_model=args.d_model,
        nhead=args.nhead,
        num_layers=args.layers,
        ffn_dim=args.d_model * 3,
    ).to(device)
    n_params = sum(p.numel() for p in model.parameters())
    print(f"[train] FuXuanCFM params={n_params / 1e6:.2f}M")

    opt = torch.optim.AdamW(model.parameters(), lr=args.lr, weight_decay=1e-4)
    sched = torch.optim.lr_scheduler.CosineAnnealingLR(opt, T_max=args.epochs, eta_min=args.lr * 0.05)

    t0 = time.perf_counter()
    for epoch in range(1, args.epochs + 1):
        model.train()
        total_loss = 0.0
        for hist, fut, cond in loader:
            hist = hist.to(device)
            fut = fut.to(device)
            cond = cond.to(device)

            # Conditional Flow-Matching: straight path from noise z -> target fut
            z = torch.randn_like(fut)
            t = torch.rand((fut.shape[0], 1), device=device)
            t_b = t[:, :, None]
            x_t = (1.0 - t_b) * z + t_b * fut
            v_target = fut - z

            opt.zero_grad(set_to_none=True)
            with torch.amp.autocast(device_type=device.type, dtype=torch.bfloat16, enabled=(device.type == "cuda")):
                v_pred = model(x_t, hist, cond, t)
                # Core velocity matching loss + temporal smoothness loss
                loss_fm = F.smooth_l1_loss(v_pred, v_target)
                x1_est = x_t + (1.0 - t_b) * v_pred
                vel_pred = x1_est[:, 1:, :] - x1_est[:, :-1, :]
                vel_gt = fut[:, 1:, :] - fut[:, :-1, :]
                loss_vel = F.smooth_l1_loss(vel_pred, vel_gt)
                # Boundary continuity between last history frame and first future frame
                loss_cont = F.smooth_l1_loss(x1_est[:, 0, :-2] - hist[:, -1, :-2], fut[:, 0, :-2] - hist[:, -1, :-2])
                loss = loss_fm + 0.5 * loss_vel + 0.5 * loss_cont

            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
            opt.step()
            total_loss += float(loss.item())

        sched.step()
        if epoch == 1 or epoch % max(1, args.epochs // 5) == 0 or epoch == args.epochs:
            print(f"  epoch {epoch:3d}/{args.epochs} loss={total_loss / len(loader):.5f} elapsed={time.perf_counter() - t0:.1f}s")

    os.makedirs(os.path.dirname(args.ckpt), exist_ok=True)
    torch.save({
        "state_dict": model.state_dict(),
        "pose_mean": ds.pose_mean,
        "pose_std": ds.pose_std,
        "config": dict(d_model=args.d_model, nhead=args.nhead, layers=args.layers,
                       cond_dim=ds.conds.shape[1], condition_schema=CONDITION_SCHEMA),
    }, args.ckpt)
    print(f"[train] saved checkpoint {args.ckpt}")

    # Export ONNX single-call 4-step ODE sampler
    os.makedirs(os.path.dirname(args.onnx), exist_ok=True)
    model.eval().cpu()
    sampler = FuXuanCFMSampler(model, steps=args.ode_steps).eval()
    dummy_hist = torch.zeros(1, HIST_LEN, POSE_DIM)
    dummy_cond = torch.zeros(1, ds.conds.shape[1])
    dummy_noise = torch.randn(1, FUT_LEN, POSE_DIM)
    torch.onnx.export(
        sampler,
        (dummy_hist, dummy_cond, dummy_noise),
        args.onnx,
        input_names=["hist", "cond", "noise"],
        output_names=["future"],
        opset_version=17,
        do_constant_folding=True,
    )
    size_mb = os.path.getsize(args.onnx) / (1024 * 1024)
    print(f"[export] ONNX saved to {args.onnx} ({size_mb:.2f} MB)")

    # Verify ONNX Runtime parity + low-end CPU latency benchmark
    import onnxruntime as ort
    with torch.no_grad():
        ref = sampler(dummy_hist, dummy_cond, dummy_noise).numpy()

    for threads in (1, 4):
        so = ort.SessionOptions()
        so.intra_op_num_threads = threads
        so.inter_op_num_threads = 1
        sess = ort.InferenceSession(args.onnx, sess_options=so, providers=["CPUExecutionProvider"])
        feeds = {
            "hist": dummy_hist.numpy(),
            "cond": dummy_cond.numpy(),
            "noise": dummy_noise.numpy(),
        }
        out = sess.run(None, feeds)[0]
        max_err = float(np.max(np.abs(out - ref)))
        # Warmup + 30 timed runs
        for _ in range(5):
            sess.run(None, feeds)
        t_bench = time.perf_counter()
        for _ in range(30):
            sess.run(None, feeds)
        ms = (time.perf_counter() - t_bench) / 30.0 * 1000.0
        print(f"[bench] ONNX CPU ({threads} threads): {ms:.2f} ms / 0.53s-chunk (max_err={max_err:.2e})")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", default="motion_gen/data/fuxuan_n1_pilot.npz")
    parser.add_argument("--ckpt", default="motion_gen/checkpoints/fuxuan_cfm_n1_pilot.pt")
    parser.add_argument("--onnx", default="motion_gen/exports/fuxuan_cfm_n1_pilot.onnx")
    parser.add_argument("--epochs", type=int, default=60)
    parser.add_argument("--batch-size", type=int, default=128)
    parser.add_argument("--d-model", type=int, default=256)
    parser.add_argument("--nhead", type=int, default=8)
    parser.add_argument("--layers", type=int, default=6)
    parser.add_argument("--lr", type=float, default=3e-4)
    parser.add_argument("--ode-steps", type=int, default=4)
    train(parser.parse_args())

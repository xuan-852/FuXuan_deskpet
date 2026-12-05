"""Train and export a local, shared body-and-finger prediction probe."""
from __future__ import annotations

import argparse
from collections import defaultdict
import hashlib
import json
from pathlib import Path
import time

import numpy as np
import torch
from torch import nn
from torch.nn import functional as F

from schema import CORE_BONES, HIST_LEN, POSE_DIM, ROT_DIM, TARGET_FPS, rot6d_to_matrix

STEPS = 4
TRAIN_CHUNKS = 6
FINGER_DIM = 30 * 6
DIM = POSE_DIM + FINGER_DIM
WRISTS = tuple(CORE_BONES.index(name) * 6 for name in ("LeftHand", "RightHand"))


def kinematic_prior(history):
    last = history[:, -1:]
    velocity = (last - history[:, -4:-3]) / 3
    horizon = torch.arange(1, STEPS + 1, dtype=history.dtype, device=history.device)
    return last + velocity * horizon[None, :, None] * .8


def project_rotations(rotations, fallback):
    """Keep the two 6D basis columns valid before feeding pose back."""
    first, second = rotations.reshape(*rotations.shape[:-1], -1, 6).split(3, dim=-1)
    unit = F.normalize(first, dim=-1)
    side = second - (unit * second).sum(dim=-1, keepdim=True) * unit
    valid = (torch.linalg.vector_norm(first, dim=-1, keepdim=True) > 1e-4) & (
        torch.linalg.vector_norm(side, dim=-1, keepdim=True) > 1e-4)
    orthogonal = torch.cat((unit, F.normalize(side, dim=-1)), dim=-1)
    return torch.where(valid, orthogonal, fallback.reshape(*fallback.shape[:-1], -1, 6)).flatten(-2)


def project_pose(output, history):
    last = history[:, -1:]
    return torch.cat((project_rotations(output[..., :ROT_DIM], last[..., :ROT_DIM]),
                      output[..., ROT_DIM:POSE_DIM - 2],
                      output[..., POSE_DIM - 2:POSE_DIM].clamp(0, 1),
                      project_rotations(output[..., POSE_DIM:], last[..., POSE_DIM:])), dim=-1)


class JointControl(nn.Module):
    """The shared history drives both heads. Wrist rotation has one owner."""
    def __init__(self, mean, scale, width=128, *, turn_goal_dim=0):
        super().__init__()
        self.register_buffer("mean", torch.as_tensor(mean, dtype=torch.float32))
        self.register_buffer("scale", torch.as_tensor(scale, dtype=torch.float32))
        self.shared = nn.Sequential(nn.Linear(3 * DIM + turn_goal_dim, width), nn.LayerNorm(width), nn.SiLU(),
                                    nn.Linear(width, width), nn.SiLU())
        self.body = nn.Linear(width, STEPS * POSE_DIM)
        self.fingers = nn.Sequential(nn.Linear(width + 12, width), nn.SiLU(), nn.Linear(width, FINGER_DIM))
        nn.init.zeros_(self.body.weight)
        nn.init.zeros_(self.body.bias)
        nn.init.zeros_(self.fingers[-1].weight)
        nn.init.zeros_(self.fingers[-1].bias)
        self.register_buffer("phase", torch.arange(1, STEPS + 1, dtype=torch.float32)[None, :, None] / STEPS)

    def forward(self, history, yaw_remaining=None):
        h = (history - self.mean) / self.scale
        features = torch.cat((h[:, -1], h[:, -1] - h[:, -4], h[:, -4] - h[:, 0]), dim=-1)
        if yaw_remaining is not None:
            features = torch.cat((features, yaw_remaining), dim=-1)
        state = self.shared(features)
        base = kinematic_prior(h)
        body = base[..., :POSE_DIM] + self.phase * self.body(state).reshape(-1, STEPS, POSE_DIM)
        wrist = torch.cat(tuple(body[..., i:i + 6] for i in WRISTS), dim=-1)
        cond = torch.cat((state[:, None, :].expand(-1, STEPS, -1), wrist), dim=-1)
        fingers = base[..., POSE_DIM:] + self.phase * self.fingers(cond)
        raw = torch.cat((body, fingers), dim=-1) * self.scale + self.mean
        return project_pose(raw, history)


def masked_loss(prediction, target, known):
    # A zero mask is unknown supervision. It must contribute neither gradient
    # nor loss, even when the placeholder was delivered as NaN.
    target = torch.where(known, target, prediction.detach())
    diff = F.smooth_l1_loss(prediction, target, reduction="none", beta=.2)
    return (diff * known).sum() / known.sum().clamp_min(1)


def windows(rows, horizon):
    obs, truth, known = [], [], []
    for body, finger, valid in rows:
        sequence = np.column_stack((body, np.where(valid, finger, 0)))
        mask = np.column_stack((np.ones_like(body, dtype=bool), valid))
        for start in range(0, len(body) - HIST_LEN - horizon + 1, STEPS):
            split = start + HIST_LEN
            # This probe uses observed history. Do not seed it with invented
            # finger observations on a body-only capture.
            if not valid[start:split].all():
                continue
            obs.append(sequence[start:split])
            truth.append(sequence[split:split + horizon])
            known.append(mask[split:split + horizon])
    if not obs:
        raise ValueError("No windows with observed history in this split")
    return tuple(torch.from_numpy(np.stack(part)) for part in (obs, truth, known))


def load_splits(manifest_path):
    report = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
    splits = defaultdict(list)
    performer_split = {}
    for row in report["clips"]:
        if performer_split.setdefault(row["subject"], row["split"]) != row["split"]:
            raise ValueError("Performer appears in multiple splits")
        with np.load(manifest_path.parent / row["npz"], allow_pickle=False) as data:
            body, finger, valid = [data[key] for key in ("body", "finger", "finger_known")]
            if body.shape != (len(body), POSE_DIM) or finger.shape != (len(body), FINGER_DIM):
                raise ValueError(f"Layout mismatch: {row['npz']}")
            if (valid.dtype != np.bool_ or valid.shape != finger.shape or
                    not np.isfinite(body).all() or not np.isfinite(finger[valid]).all()):
                raise ValueError(f"Invalid supervision: {row['npz']}")
            splits[row["split"]].append((body, finger, valid))
    if set(splits) != {"train", "validation", "test"}:
        raise ValueError("Expected independent train, validation, and test")
    return report, splits


def loss_fn(model, prediction, target, known):
    delta = (prediction - model.mean) / model.scale
    expected = (target - model.mean) / model.scale
    return sum(masked_loss(delta[..., span], expected[..., span], known[..., span])
               for span in (slice(0, POSE_DIM), slice(POSE_DIM, None)))


def angle_stats(prediction, target, known):
    stats = {}
    for name, span in (("body", slice(0, ROT_DIM)), ("finger", slice(POSE_DIM, None))):
        p, t = [rot6d_to_matrix(a[..., span].reshape(*a.shape[:2], -1, 6))
                for a in (prediction, target)]
        good = known[..., span].reshape(*known.shape[:2], -1, 6).all(axis=-1)
        cosine = (np.sum(p * t, axis=(-1, -2)) - 1.) / 2.
        error = np.degrees(np.arccos(np.clip(cosine, -1, 1)))[good]
        stats[name + "_mae_deg"] = float(error.mean())
        stats[name + "_p95_deg"] = float(np.percentile(error, 95))
    stats["hip_mae_cm"] = float(np.mean(np.abs(prediction[..., ROT_DIM:ROT_DIM + 3]
                                                 - target[..., ROT_DIM:ROT_DIM + 3])) * 100)
    return stats


def rollout(predict, history, chunks):
    output = []
    for _ in range(chunks):
        future = predict(history)
        output.append(future)
        history = torch.cat((history[:, STEPS:], future), dim=1)
    return torch.cat(output, dim=1)


@torch.no_grad()
def score(model, data, chunks=1):
    history, truth, valid = data
    predictors = {"learned": model, "velocity": lambda h: project_pose(kinematic_prior(h), h),
                  "hold": lambda h: h[:, -1:].expand(-1, STEPS, -1)}
    return {name: angle_stats(rollout(predict, history, chunks).numpy(), truth.numpy(), valid.numpy())
            for name, predict in predictors.items()}


def train(manifest, out, epochs, seed):
    torch.set_num_threads(1)
    torch.manual_seed(seed)
    source, splits = load_splits(manifest)
    fit = np.concatenate([np.column_stack((b, np.where(v, f, np.nan))) for b, f, v in splits["train"]])
    mean = np.nanmean(fit, axis=0)
    scale = np.maximum(np.nanstd(fit, axis=0), .04)
    model = JointControl(mean, scale)
    optimizer = torch.optim.AdamW(model.parameters(), lr=.0005)
    train_set, val_set = [windows(splits[key], TRAIN_CHUNKS * STEPS) for key in ("train", "validation")]
    test_set = windows(splits["test"], 2 * STEPS)
    best_loss, best = float("inf"), None
    learning = []
    for epoch in range(epochs):
        model.train()
        for batch in torch.randperm(len(train_set[0])).split(96):
            history, labels, known = (part[batch] for part in train_set)
            forecast = rollout(model, history, TRAIN_CHUNKS)
            loss = loss_fn(model, forecast, labels, known)
            optimizer.zero_grad(set_to_none=True)
            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1.)
            optimizer.step()
        model.eval()
        with torch.no_grad():
            h, t, m = val_set
            forecast = rollout(model, h, TRAIN_CHUNKS)
            validation = float(loss_fn(model, forecast, t, m))
        learning.append(validation)
        if validation < best_loss:
            best, best_loss = {k: v.detach().clone() for k, v in model.state_dict().items()}, validation
    if best is None or not np.isfinite(best_loss):
        raise RuntimeError("No finite validation checkpoint")
    model.load_state_dict(best)
    model.eval()
    out.mkdir(parents=True, exist_ok=True)
    torch.save(best, out / "joint_control.pt")
    graph = out / "joint_control.onnx"
    sample = test_set[0][:1]
    torch.onnx.export(model, (sample,), graph, input_names=["history"], output_names=["next_pose"],
                      opset_version=17, dynamo=False)
    import onnxruntime as ort
    opts = ort.SessionOptions()
    opts.intra_op_num_threads = 1
    opts.inter_op_num_threads = 1
    session = ort.InferenceSession(str(graph), sess_options=opts, providers=["CPUExecutionProvider"])
    inputs = {"history": sample.numpy()}
    with torch.no_grad():
        native = model(sample).numpy()
    np.testing.assert_allclose(session.run(None, inputs)[0], native, rtol=1e-4, atol=2e-5)
    timings = []
    for idx in range(250):
        start = time.perf_counter_ns()
        session.run(None, inputs)
        if idx >= 25:
            timings.append((time.perf_counter_ns() - start) / 1e6)
    trace = windows(splits["test"], TARGET_FPS * 2)
    metrics = dict(schema=source["schema"], captured_bones=source["bones"],
                   windows={"train": len(train_set[0]), "validation": len(val_set[0]), "test": len(test_set[0])},
                   manifest_sha256=hashlib.sha256(manifest.read_bytes()).hexdigest(),
                   weights_sha256=hashlib.sha256(graph.read_bytes()).hexdigest(),
                   epoch=1 + int(np.argmin(learning)), epochs=epochs, seed=seed,
                   training_rollout_frames=TRAIN_CHUNKS * STEPS,
                   test_267ms=score(model, test_set, 2),
                   test_2s=score(model, trace, TARGET_FPS * 2 // STEPS),
                   onnx_mean_ms=float(np.mean(timings)), onnx_p99_ms=float(np.percentile(timings, 99)),
                   palm_contact_source=source["palm_contact_source"],
                   support_load_source=source["support_load_source"], validation_loss=learning)
    (out / "report.json").write_text(json.dumps(metrics, indent=2, allow_nan=False), encoding="utf-8")
    print(json.dumps({k: v for k, v in metrics.items() if k not in {"captured_bones", "validation_loss"}},
                     indent=2), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--epochs", type=int, default=32)
    parser.add_argument("--seed", type=int, default=61)
    args = parser.parse_args()
    if args.epochs < 1:
        parser.error("--epochs must be positive")
    train(args.manifest, args.output, args.epochs, args.seed)

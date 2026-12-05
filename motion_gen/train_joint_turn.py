"""Train a heading-goal conditioned body and finger policy on captured motion."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path

import numpy as np
import torch
from torch.nn import functional as F

from schema import HIST_LEN, POSE_DIM, TARGET_FPS
from train_joint_control import (DIM, STEPS, TRAIN_CHUNKS, JointControl, angle_stats,
                                 load_splits, loss_fn, windows)

YAW_INDEX = POSE_DIM - 3
YAW_SCALE = np.deg2rad(30)
GOALS_DEG = (-20., 0., 20.)
TEST_CHUNKS = 15
LOOKAHEAD = (STEPS, 3 * STEPS, TRAIN_CHUNKS * STEPS)


def yaw_curve(poses):
    return poses[..., YAW_INDEX].cumsum(dim=1) / TARGET_FPS


def plan_goal(goal, chunks):
    """The external command schedules headings; the model still produces all rotations."""
    progress = (torch.arange(1, chunks * STEPS + 1, device=goal.device, dtype=goal.dtype)
                / LOOKAHEAD[-1]).clamp(max=1.)
    return goal * (progress.square() * (3. - 2. * progress))


def turn_rollout(predict, history, goals, chunks):
    """Update relative targets using the realized heading at each chunk."""
    yaw = torch.zeros_like(goals[:, :1])
    output = []
    for chunk in range(chunks):
        desired = goals
        if goals.shape[1] > 1:
            sample = [min(chunk * STEPS + horizon, goals.shape[1]) - 1 for horizon in LOOKAHEAD]
            desired = goals[:, sample]
        future = predict(history, (desired - yaw) / YAW_SCALE)
        output.append(future)
        yaw = yaw + yaw_curve(future)[:, -1:]
        history = torch.cat((history[:, STEPS:], future), dim=1)
    return torch.cat(output, dim=1)


def warm_start(checkpoint, goal_dim=1):
    weights = torch.load(checkpoint, map_location="cpu", weights_only=True)
    base = JointControl(weights["mean"], weights["scale"])
    base.load_state_dict(weights)
    base.eval()
    model = JointControl(weights["mean"], weights["scale"], turn_goal_dim=goal_dim)
    first_layer = weights["shared.0.weight"]
    weights["shared.0.weight"] = F.pad(first_layer, (0, goal_dim))
    model.load_state_dict(weights)
    return model, base


def turn_loss(model, prediction, target, known):
    angle = F.smooth_l1_loss(yaw_curve(prediction) / YAW_SCALE, yaw_curve(target) / YAW_SCALE, beta=.25)
    return loss_fn(model, prediction, target, known) + 2. * angle


def sampling_weights(traces):
    # Keep both turn directions in the batches without downsampling quiet poses.
    cut = np.deg2rad(8)
    goal = traces[:, -1]
    bins = (goal > cut).long() + (goal >= -cut).long()
    counts = torch.bincount(bins, minlength=3)
    if not counts.min():
        raise ValueError("Training needs left, right and quiet segments")
    return counts[bins].float().reciprocal(), counts.tolist()


def stationary_seeds(manifest, excluded):
    data = json.loads(manifest.read_text(encoding="utf-8-sig"))
    selected, histories = [], []
    for row in data["clips"]:
        if row["split"] != "test" or row["subject"] in excluded or row["category"] != "id":
            continue
        with np.load(manifest.parent / row["npz"], allow_pickle=False) as clip:
            body, fingers, valid = (clip[k] for k in ("body", "finger", "finger_known"))
        next_start = HIST_LEN
        for frame_id in range(HIST_LEN, len(body)):
            if frame_id < next_start:
                continue
            last = body[frame_id - 4:frame_id]
            if (np.max(np.linalg.norm(last[:, YAW_INDEX - 2:YAW_INDEX], axis=1)) >= .16 or
                    np.max(np.abs(last[:, YAW_INDEX])) >= np.deg2rad(25) or last[-1, -2:].min() < .5):
                continue
            span = slice(frame_id - HIST_LEN, frame_id)
            if not valid[span].all():
                continue
            history = np.column_stack((body[span], fingers[span]))
            selected.append(dict(subject=row["subject"], clip=row["npz"], prediction_frame=frame_id))
            histories.append(history)
            next_start = frame_id + TARGET_FPS
    if len({row["subject"] for row in selected}) < 2:
        raise ValueError("Counterfactual evaluation needs at least two new stationary performers")
    return selected, torch.from_numpy(np.stack(histories)).float()


@torch.no_grad()
def compare_branches(model, history, trajectory=False):
    goals = torch.tensor(GOALS_DEG, dtype=history.dtype).repeat_interleave(len(history))
    command = torch.deg2rad(goals[:, None])
    if trajectory:
        command = plan_goal(command, TEST_CHUNKS)
    forecast = turn_rollout(model, history.repeat(len(GOALS_DEG), 1, 1), command, TEST_CHUNKS)
    curves = torch.rad2deg(yaw_curve(forecast))
    summary = {}
    for i, goal in enumerate(GOALS_DEG):
        span = slice(i * len(history), (i + 1) * len(history))
        path = curves[span]
        at_800, final = path[:, 23], path[:, -1]
        signed = at_800.sign() == np.sign(goal)
        endpoint_ok = (final - goal).abs() <= 5.
        summary[str(int(goal))] = dict(
            mean_yaw_at_800ms_deg=float(at_800.mean()), mean_yaw_at_2s_deg=float(final.mean()),
            yaw_at_2s_deg=final.tolist(), reached_within_5deg_at_2s=int(endpoint_ok.sum()),
            direction_correct_at_800ms=int(signed.sum()) if goal else None,
            overshoot_within_5deg=int(((path * np.sign(goal)).max(dim=1).values <= abs(goal) + 5).sum())
            if goal else int((path.abs().max(dim=1).values <= 5).sum()))
    # Local rotation differences exclude the root trajectory.
    a, b = forecast[:len(history)].numpy(), forecast[-len(history):].numpy()
    dofs = angle_stats(a, b, np.ones_like(a, dtype=bool))
    return dict(turns=summary, local_pose_difference=dofs)


def train(manifest, original, checkpoint, out, epochs, seed, trajectory=False):
    torch.set_num_threads(1)
    torch.manual_seed(seed)
    source, splits = load_splits(manifest)
    old = json.loads(original.read_text(encoding="utf-8-sig"))
    existing_people = {row["subject"] for row in old["clips"]}
    # Keep the prior train and validation performers as the only learners.
    for row in source["clips"]:
        if row["split"] != "test" and row["subject"] not in existing_people:
            raise ValueError("Unexpected new performer in train or validation")
    goal_dim = len(LOOKAHEAD) if trajectory else 1
    model, base = warm_start(checkpoint, goal_dim)
    train_set, val_set = [windows(splits[s], STEPS * TRAIN_CHUNKS) for s in ("train", "validation")]
    weights, bins = sampling_weights(yaw_curve(train_set[1]))
    optimizer = torch.optim.AdamW(model.parameters(), lr=.0003)
    validation = []
    best_loss, best = float("inf"), None
    for _ in range(epochs):
        model.train()
        batches = torch.multinomial(weights, len(weights), replacement=True).split(96)
        for batch in batches:
            history, truth, valid = (part[batch] for part in train_set)
            turns = yaw_curve(truth)
            forecast = turn_rollout(model, history, turns if trajectory else turns[:, -1:], TRAIN_CHUNKS)
            loss = turn_loss(model, forecast, truth, valid)
            optimizer.zero_grad(set_to_none=True)
            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1.)
            optimizer.step()
        model.eval()
        with torch.no_grad():
            h, t, m = val_set
            turns = yaw_curve(t)
            p = turn_rollout(model, h, turns if trajectory else turns[:, -1:], TRAIN_CHUNKS)
            value = float(turn_loss(model, p, t, m))
        validation.append(value)
        if value < best_loss:
            best, best_loss = {k: v.detach().clone() for k, v in model.state_dict().items()}, value
    if best is None:
        raise RuntimeError("No finite heading model")
    model.load_state_dict(best)
    model.eval()
    metadata, hist = stationary_seeds(manifest, existing_people)
    trial = compare_branches(model, hist, trajectory)
    previous = compare_branches(lambda history, _: base(history), hist)

    out.mkdir(parents=True, exist_ok=True)
    torch.save(best, out / "joint_turn.pt")
    path = out / "joint_turn.onnx"
    example = (hist[:1], torch.ones((1, goal_dim), dtype=hist.dtype))
    torch.onnx.export(model, example, path, input_names=["history", "yaw_remaining_over_30deg"],
                      output_names=["next_pose"], opset_version=17, dynamo=False)
    import onnxruntime as ort
    options = ort.SessionOptions()
    options.intra_op_num_threads = options.inter_op_num_threads = 1
    session = ort.InferenceSession(str(path), sess_options=options, providers=["CPUExecutionProvider"])
    with torch.no_grad():
        native = model(*example).numpy()
    actual = session.run(None, {key.name: value.numpy() for key, value in zip(session.get_inputs(), example)})[0]
    np.testing.assert_allclose(native, actual, atol=2e-5, rtol=1e-4)
    report = dict(schema="joint-turn-goal-pilot-v1", source_sha256=hashlib.sha256(manifest.read_bytes()).hexdigest(),
                  initializer_sha256=hashlib.sha256(checkpoint.read_bytes()).hexdigest(),
                  model_sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                  train_windows=len(weights), train_bins_left_hold_right=bins, validation_loss=validation,
                  best_epoch=1 + int(np.argmin(validation)), seed=seed, input_pose_dim=DIM,
                  lookahead_frames=list(LOOKAHEAD) if trajectory else [],
                  new_performers=sorted({row["subject"] for row in metadata}),
                  independent_seeds=metadata, learned=trial, history_only=previous)
    (out / "report.json").write_text(json.dumps(report, indent=2, allow_nan=False), encoding="utf-8")
    np.savez_compressed(out / "evaluation_histories.npz", history=hist.numpy())
    print(json.dumps({k: v for k, v in report.items() if k not in {"independent_seeds", "validation_loss"}},
                     indent=2), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("prior_manifest", type=Path)
    parser.add_argument("prior_checkpoint", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--epochs", type=int, default=28)
    parser.add_argument("--seed", type=int, default=62)
    parser.add_argument("--trajectory", action="store_true", help="Condition on three planned headings")
    args = parser.parse_args()
    if args.epochs < 1:
        parser.error("--epochs must be positive")
    train(args.manifest, args.prior_manifest, args.prior_checkpoint, args.output, args.epochs, args.seed,
          args.trajectory)

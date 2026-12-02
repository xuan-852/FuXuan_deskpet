"""Audit the deployed ONNX model on unseen motion histories and desktop intents."""
import argparse
import json
from pathlib import Path
import time

import numpy as np
import onnxruntime as ort

from prepare_training_data import plan_trajectory, planned_velocities
from schema import COND_DIM, DEFAULT_DAILY_COND, EXEC_LEN, FUT_LEN, HIST_LEN, POSE_DIM, TARGET_FPS, rot6d_to_matrix


def measure(sequence, targets, initial_hips_y=None):
    speed = np.linalg.norm(sequence[:, 129:131], axis=1)
    yaw_delta = sequence[:, 131] / TARGET_FPS
    heading = np.cumsum(yaw_delta) - yaw_delta / 2
    vx, vz = sequence[:, 129:131].T
    path = np.cumsum(np.column_stack((vx * np.cos(heading) + vz * np.sin(heading),
                                      vz * np.cos(heading) - vx * np.sin(heading))) / TARGET_FPS, axis=0)
    matrices = rot6d_to_matrix(sequence[:, :126].reshape(-1, 21, 6))
    cosine = (np.sum(matrices[:-1] * matrices[1:], axis=(2, 3)) - 1) / 2
    steps = np.degrees(np.arccos(np.clip(cosine, -1, 1))).max(axis=1)
    moving = np.linalg.norm(targets[:, :2], axis=1) > .05
    step_rows = np.arange(len(steps)) % EXEC_LEN == EXEC_LEN - 1
    # Compare the relative upper-body pose over non-overlapping ten-second windows.
    window = 10 * TARGET_FPS
    upper_body = sequence[:, :9 * 6]
    block_means = np.stack([upper_body[i:i + window].mean(axis=0)
                            for i in range(0, len(sequence) - window + 1, window)])
    block_change = np.linalg.norm(np.diff(block_means, axis=0), axis=1)
    # Count repeated one-second sequences, excluding neighbors from the same gesture.
    windows = upper_body[:len(upper_body) // TARGET_FPS * TARGET_FPS].reshape(-1, TARGET_FPS * upper_body.shape[1])
    gaps = np.abs(np.arange(len(windows))[:, None] - np.arange(len(windows)))
    distances = np.sqrt(np.mean((windows[:, None] - windows[None, :]) ** 2, axis=2))
    distances[gaps < 5] = np.inf
    near_repeats = int(np.count_nonzero(distances.min(axis=1) < .01))
    return dict(peak_displacement_m=float(np.linalg.norm(path, axis=1).max()),
                hips_y_drift_m=float(np.abs(sequence[:, 127] - initial_hips_y).max())
                if initial_hips_y is not None else None,
                speed_mae_mps=float(np.abs(speed[moving] - np.linalg.norm(targets[moving, :2], axis=1)).mean())
                if moving.any() else None,
                tail_speed_mps=float(speed[-3 * TARGET_FPS:].mean()),
                joint_step_p95_deg=float(np.percentile(steps, 95)),
                seam_p99_deg=float(np.percentile(steps[step_rows], 99)),
                upper_body_10s_change_l2=float(block_change.mean()) if len(block_change) else None,
                distant_upper_body_neighbor_rms_p50=float(np.median(distances.min(axis=1))),
                distant_upper_body_repeat_fraction=near_repeats / len(windows),
                near_repeat_windows=near_repeats, measured_windows=len(windows),
                yaw_integral_deg=float(np.degrees(yaw_delta.sum())),
                peak_heading_error_deg=float(np.degrees(np.abs(np.cumsum(yaw_delta - targets[:, 2] / TARGET_FPS)).max())))


def gated_repetition(rows, limits):
    passing = [row for row in rows if all(row[metric] < limit for metric, limit in limits.items())]
    repeated = sum(row["near_repeat_windows"] for row in passing)
    measured = sum(row["measured_windows"] for row in passing)
    return dict(limits=limits, passing_cases=len(passing), total_cases=len(rows),
                cases_with_repeats=sum(row["near_repeat_windows"] > 0 for row in passing),
                near_repeat_windows=repeated, measured_windows=measured,
                repeat_fraction=repeated / measured if measured else None)


START_TURN_STOP = [(4, (0, 0, 0)), (8, (0, .36, 0)), (4, (0, .36, .5)),
                   (4, (0, .36, -.5)), (12, (0, 0, 0))]


def open_session(model):
    options = ort.SessionOptions()
    options.intra_op_num_threads = 4
    options.inter_op_num_threads = 1
    return ort.InferenceSession(str(model), options, providers=["CPUExecutionProvider"])


def target_frames(schedule):
    return np.concatenate([np.tile(target, (seconds * TARGET_FPS, 1)) for seconds, target in schedule])


def rollout(session, history, targets, seed, root_feedback, times, trace=None, yaw_feedback_band=None,
            heading_gain=0., recorded_noise=None, daily_cond=None):
    rng = np.random.default_rng(seed)
    chunks = []
    reference_root = history[:, -1, 129:132].copy()
    heading_error = 0.
    inputs = session.get_inputs() if hasattr(session, 'get_inputs') else ()
    cond_input_shape = next((item.shape for item in inputs if item.name == 'cond'), ())
    cond_dim = int(cond_input_shape[1]) if len(cond_input_shape) > 1 and isinstance(cond_input_shape[1], int) else COND_DIM
    stabilized = any(item.name == 'previous_display' for item in inputs)
    previous_display = history[:, -1:].copy()
    daily_vec = DEFAULT_DAILY_COND if daily_cond is None else np.asarray(daily_cond, dtype=np.float32)
    for offset in range(0, len(targets), EXEC_LEN):
        target = targets[offset]
        planned_target = target.copy()
        if heading_gain and target[2] == 0 and np.linalg.norm(target[:2]) > .05:
            planned_target[2] = np.clip(-heading_gain * heading_error, -.5, .5)
        cond = plan_trajectory(history[0, -1:, 129:132], planned_target, 1.5, 3)
        if cond_dim > COND_DIM:
            tail = np.broadcast_to(daily_vec[:cond_dim - COND_DIM], (len(cond), cond_dim - COND_DIM))
            cond = np.hstack((cond, tail)).astype(np.float32)
        noise = (rng.standard_normal((1, FUT_LEN, POSE_DIM), dtype=np.float32)
                 if recorded_noise is None else next(recorded_noise))
        begins = time.perf_counter()
        tensors = {"hist_raw": history, "cond": cond, "noise": noise}
        if stabilized:
            tensors['previous_display'] = previous_display
        outputs = session.run(None, tensors)
        future = outputs[0]
        times.append(1000 * (time.perf_counter() - begins))
        if not np.isfinite(future).all():
            raise ValueError(f"Seed {seed}, frame {offset} returned a non-finite pose")
        committed = future[:, :EXEC_LEN]
        presented = outputs[1][:, :EXEC_LEN] if stabilized else committed
        if not np.isfinite(presented).all():
            raise ValueError(f"Seed {seed}, frame {offset} returned a non-finite presented pose")
        chunks.append(presented[0].copy())
        previous_display = presented[:, -1:].copy()
        chunk_targets = targets[offset:offset + EXEC_LEN]
        heading_error += float(np.sum(committed[0, :len(chunk_targets), 131] - chunk_targets[:, 2]) / TARGET_FPS)
        next_history = committed.copy()
        if root_feedback == "planner":
            next_history[:, :, 129:132] = planned_velocities(history[:, -1, 129:132], target, 1.5, 3, EXEC_LEN)
        if yaw_feedback_band is not None:
            reference = planned_velocities(reference_root, planned_target, 1.5, 3, EXEC_LEN)
            reference_root = reference[:, -1]
            yaw = reference[:, :, 2]
            next_history[:, :, 131] = np.clip(next_history[:, :, 131], yaw - yaw_feedback_band, yaw + yaw_feedback_band)
        if trace is not None:
            trace.append(dict(frame=offset, time_s=offset / TARGET_FPS,
                              command=target.tolist(), planned_yaw_rate=float(planned_target[2]), condition=cond[0].tolist(),
                              input_root=history[0, :, 129:132].tolist(),
                              predicted_root=committed[0, :, 129:132].tolist(),
                              feedback_root=next_history[0, :, 129:132].tolist()))
        history = next_history
    return np.concatenate(chunks)[:len(targets)]


def audit(model, data, seeds_per_history=1, walk_groups=(), root_feedback="model", split="test",
          yaw_feedback_band=None, max_histories=None, heading_gain=0.):
    session = open_session(model)
    scenarios = {
        "idle": ("idle", [(60, (0, 0, 0))]),
        "slow_walk": ("walk", [(60, (0, .36, 0))]),
        "start_turn_stop": ("idle", START_TURN_STOP),
    }
    if walk_groups:
        scenarios.update({
            "left_turn_recovery": ("turn_left", [(4, (0, .36, -.5)), (8, (0, .36, 0)), (8, (0, 0, 0))]),
            "right_turn_recovery": ("turn_right", [(4, (0, .36, .5)), (8, (0, .36, 0)), (8, (0, 0, 0))]),
            "recorded_stop": ("stop", [(20, (0, 0, 0))]),
        })
    poses = data["poses"]
    clips = list(zip(data["clip_bounds"], data["clip_actions"], data["clip_splits"], data["clip_groups"]))
    report, times = {}, []
    for name, (action, schedule) in scenarios.items():
        targets = target_frames(schedule)
        starts = [int(bounds[0]) for bounds, clip_action, clip_split, group in clips
                  if clip_action == action and clip_split == split and
                  (action == "idle" or not walk_groups or group in walk_groups)]
        if not starts:
            raise ValueError(f"Holdout has no {action} histories")
        if max_histories is not None and len(starts) > max_histories:
            starts = [starts[index] for index in np.linspace(0, len(starts) - 1, max_histories, dtype=int)]
        report[name] = []
        cases = [(start, 600 + index + repeat * 1000)
                 for index, start in enumerate(starts) for repeat in range(seeds_per_history)]
        for start, seed in cases:
            history = poses[start:start + HIST_LEN][None].copy()
            sequence = rollout(session, history, targets, seed, root_feedback, times,
                               yaw_feedback_band=yaw_feedback_band, heading_gain=heading_gain)
            result = measure(sequence, targets, history[0, -1, 127])
            report[name].append(dict(history_offset=start, seed=seed, **result))
    report["gated_repetition"] = {
        name: gated_repetition(rows, {
            "idle": {"peak_displacement_m": .60, "hips_y_drift_m": .05},
            "slow_walk": {"peak_heading_error_deg": 30., "speed_mae_mps": .18, "joint_step_p95_deg": 25.},
            "recorded_stop": {"tail_speed_mps": .10},
        }.get(name, {"peak_heading_error_deg": 30., "tail_speed_mps": .10}))
        for name, rows in report.items()
    }
    report["cpu_ms"] = dict(zip(("p50", "p99"), np.percentile(times[30:], [50, 99]).tolist()))
    return report


def trace_transition(model, data, start, seed, yaw_feedback_band=None):
    bounds, actions, splits = data["clip_bounds"], data["clip_actions"], data["clip_splits"]
    if not any(begin == start and end - begin >= HIST_LEN and action == "idle" and split == "test"
               for (begin, end), action, split in zip(bounds, actions, splits)):
        raise ValueError(f"Frame {start} is not the start of an idle test history")
    targets = target_frames(START_TURN_STOP)
    history = data["poses"][start:start + HIST_LEN][None].copy()
    trace = []
    sequence = rollout(open_session(model), history, targets, seed, "model", [], trace, yaw_feedback_band)
    error = np.degrees(np.cumsum((sequence[:, 131] - targets[:, 2]) / TARGET_FPS))
    for row in trace:
        row["heading_error_deg"] = float(error[min(row["frame"] + EXEC_LEN, len(error)) - 1])
    return trace


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("model", type=Path)
    parser.add_argument("data", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--seeds-per-history", type=int, default=1)
    parser.add_argument("--root-feedback", choices=("model", "planner"), default="model")
    parser.add_argument("--split", choices=("test", "validation"), default="test")
    parser.add_argument("--yaw-feedback-band", type=float, help="Allowed yaw-rate deviation from the planner in feedback (rad/s).")
    parser.add_argument("--heading-gain", type=float, default=0., help="Straight-walk heading correction gain (1/s).")
    parser.add_argument("--max-histories", type=int, help="Limit each validation scenario to evenly spaced histories.")
    parser.add_argument("--walk-group", action="append", default=[],
                        help="Audit walking, turning and stopping from the named test groups. May be repeated.")
    parser.add_argument("--trace-transition", nargs=2, type=int, metavar=("HISTORY_OFFSET", "SEED"),
                        help="Write a block-by-block trace of one idle-history start/turn/stop case.")
    args = parser.parse_args()
    if args.seeds_per_history < 1:
        parser.error("--seeds-per-history must be positive")
    if args.max_histories is not None and (args.split != "validation" or args.max_histories < 1):
        parser.error("--max-histories requires validation and must be positive")
    if args.yaw_feedback_band is not None and (not np.isfinite(args.yaw_feedback_band) or
                                               args.yaw_feedback_band < 0 or args.root_feedback != "model"):
        parser.error("--yaw-feedback-band must be finite and nonnegative and requires model feedback")
    if not np.isfinite(args.heading_gain) or args.heading_gain < 0 or (args.heading_gain and args.yaw_feedback_band is None):
        parser.error("--heading-gain must be finite and nonnegative and requires --yaw-feedback-band when enabled")
    with np.load(args.data) as data:
        if args.trace_transition:
            if args.split != "test" or args.root_feedback != "model" or args.walk_group or args.heading_gain:
                parser.error("--trace-transition requires the test split and model feedback without group filters")
            start, seed = args.trace_transition
            trace = trace_transition(args.model, data, start, seed, args.yaw_feedback_band)
            args.output.write_text(json.dumps(trace, indent=2) + "\n", encoding="utf-8")
            print(f"Wrote {len(trace)} blocks to {args.output}")
            raise SystemExit(0)
        results = audit(args.model, data, args.seeds_per_history, args.walk_group,
                        args.root_feedback, args.split, args.yaw_feedback_band, args.max_histories, args.heading_gain)
    args.output.write_text(json.dumps(results, indent=2) + "\n", encoding="utf-8")
    for scenario, values in results.items():
        print(scenario, json.dumps(values), flush=True)

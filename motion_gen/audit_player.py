"""Capture and score the opt-in neural motion audit in an isolated desktop Player."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import time

import numpy as np

from audit_export import START_TURN_STOP, gated_repetition, measure, open_session, rollout, target_frames
from schema import EXEC_LEN, FUT_LEN, HIST_LEN, POSE_DIM, TARGET_FPS


SCENARIOS = {
    "idle": (0, [(60, (0, 0, 0))], {"peak_displacement_m": .60, "hips_y_drift_m": .05}),
    "slow_walk": (60, [(60, (0, .36, 0))],
                  {"peak_heading_error_deg": 30., "speed_mae_mps": .18, "joint_step_p95_deg": 25.}),
    "start_turn_stop": (120, START_TURN_STOP, {"peak_heading_error_deg": 30., "tail_speed_mps": .10}),
}


def capture(exe, model, directory, seed, replay=None):
    directory.mkdir(parents=True)
    (directory / ".test_mode").touch()
    shutil.copytree(model, directory / "MotionModel")
    if replay is not None:
        rows = [json.loads(line) for line in replay.read_text(encoding="utf-8").splitlines()]
        if rows[0]["seed"] != seed or rows[-1]["kind"] != "completed":
            raise ValueError(f"Invalid replay seed or incomplete trace: {replay}")
        for scenario in SCENARIOS:
            blocks = [r for r in rows if r["kind"] == "chunk" and r["scenario"] == scenario]
            expected = len(target_frames(SCENARIOS[scenario][1])) // EXEC_LEN
            if len(blocks) != expected:
                raise ValueError(f"Invalid replay block count for {scenario}: {replay}")
            history = np.asarray(blocks[0]["history"], dtype="<f4").reshape(HIST_LEN, POSE_DIM)
            noise = np.asarray([r["noise"] for r in blocks], dtype="<f4").reshape(expected, FUT_LEN, POSE_DIM)
            with (directory / f"audit-{scenario}.bin").open("wb") as stream:
                history.tofile(stream)
                noise.tofile(stream)
    trace = directory / "neural-audit.jsonl"
    log = directory / "player.log"
    env = dict(os.environ, FU_XUAN_DATA=str(directory), FU_XUAN_NEURAL_MOTION="1",
               FU_XUAN_NEURAL_AUDIT_SEED=str(seed))
    process = subprocess.Popen([str(exe), "-logFile", str(log)], cwd=exe.parent, env=env)
    try:
        deadline = time.monotonic() + 230
        while time.monotonic() < deadline and process.poll() is None:
            if trace.exists():
                with trace.open("rb") as stream:
                    stream.seek(max(0, trace.stat().st_size - 4096))
                    tail = stream.read()
                if b'"kind":"completed"' in tail:
                    return trace
                if b'"kind":"fault"' in tail:
                    raise RuntimeError(f"Neural fallback during seed {seed}: {trace}")
            time.sleep(.5)
        raise RuntimeError(f"Player did not complete seed {seed}: {log}")
    finally:
        if process.poll() is None:
            (directory / "inbox.txt").write_text("@@test:quit", encoding="utf-8")
            try:
                process.wait(timeout=8)
            except subprocess.TimeoutExpired:
                process.terminate()
                process.wait(timeout=5)


def score(trace):
    rows = [json.loads(line) for line in trace.read_text(encoding="utf-8").splitlines()]
    metadata = rows[0]
    if metadata["kind"] != "start" or rows[-1]["kind"] != "completed":
        raise ValueError(f"Incomplete Player trace: {trace}")
    widths = {len(row['condition']) for row in rows if row['kind'] == 'chunk'}
    if widths not in ({12}, {18}):
        raise ValueError(f"Unexpected or inconsistent Player conditions: {trace}")
    condition_width = next(iter(widths))
    dt = metadata["fixedDt"]
    report = {}
    for scenario, (start, schedule, limits) in SCENARIOS.items():
        chunks = [row for row in rows if row.get("scenario") == scenario and row["kind"] == "chunk"]
        poses = [row for row in rows if row.get("scenario") == scenario and row["kind"] == "pose"]
        if not chunks or not poses or any(row["block"] != i for i, row in enumerate(chunks, 1)):
            raise ValueError(f"Missing chunk or pose sequence: {scenario} in {trace}")
        covered_blocks = {row["block"] for row in poses}
        if covered_blocks != set(range(1, len(chunks) + 1)):
            raise ValueError(f"Missing committed pose for a generated block: {scenario} in {trace}")
        sequence = np.asarray([row["samples"] for row in chunks], dtype=np.float32).reshape(-1, POSE_DIM)
        condition = np.asarray([row["condition"] for row in chunks], dtype=np.float32)
        submitted = np.asarray([row["pose"] for row in poses], dtype=np.float32)
        if condition.shape != (len(chunks), condition_width) or not all(np.isfinite(x).all() for x in (sequence, condition, submitted)):
            raise ValueError(f"Invalid Player sample: {scenario} in {trace}")
        targets = target_frames(schedule)
        # Use the Player tick at chunk acceptance to align reference commands, rather than stretching a short run.
        frames = np.rint(((np.asarray([row["tick"] for row in chunks]) - 1) * dt - start) * TARGET_FPS).astype(int)
        indices = np.clip((frames[:, None] + np.arange(EXEC_LEN)).ravel(), 0, len(targets) - 1)
        raw = measure(sequence, targets[indices], sequence[0, 127])
        ticks = np.array([row["tick"] for row in poses])
        seconds = (ticks - ticks[0]) * dt
        if seconds[-1] < len(targets) / TARGET_FPS - .5 or np.any(np.diff(ticks) <= 0):
            raise ValueError(f"Incomplete or out-of-order committed pose samples: {scenario} in {trace}")
        grid = np.arange(int(seconds[-1] * TARGET_FPS) + 1) / TARGET_FPS
        submitted_30 = np.stack([np.interp(grid, seconds, col) for col in submitted.T], axis=1)
        # Compare submitted rotations using the same metric at 30 Hz. Root metrics for this pose series are not used.
        visual = measure(np.pad(submitted_30, ((0, 0), (0, 5))), np.zeros((len(grid), 3)), submitted[0, 127])
        for key in ("peak_displacement_m", "speed_mae_mps", "tail_speed_mps", "yaw_integral_deg", "peak_heading_error_deg"):
            visual.pop(key)
        stage_x = np.asarray([row["stageX"] for row in poses])
        stage_yaw = np.unwrap(np.radians([row["stageYaw"] for row in poses]))
        intent_yaw = np.array([chunks[row["block"] - 1]["targetYaw"] for row in poses])
        if scenario == "idle":
            front_yaw = np.degrees(stage_yaw[-1]) - intent_yaw[-1]
        stage_heading_error = (np.degrees(stage_yaw) - front_yaw - intent_yaw + 180.) % 360. - 180.
        report[scenario] = dict(seed=metadata["seed"], chunks=len(chunks), committed_pose_samples=len(poses),
                                chunks_with_pose=len(covered_blocks), raw_seconds=len(sequence) / TARGET_FPS,
                                pose_seconds=float(seconds[-1]),
                                stage_peak_travel_m=float(np.abs(stage_x - stage_x[0]).max() / metadata["pixelsPerMeter"]),
                                stage_yaw_span_deg=float(np.degrees(np.ptp(stage_yaw))),
                                stage_peak_error_to_intent_deg=float(np.abs(stage_heading_error).max()),
                                stage_at_limit_samples=int(np.count_nonzero(
                                    (stage_x <= metadata["stageLeft"] - metadata["crossDepth"]) |
                                    (stage_x >= metadata["stageRight"] + max(-1, metadata["crossDepth"])))),
                                raw=raw, submitted_pose=visual)
    return report


def summarize(results):
    summary = {}
    for scenario, (_, _, limits) in SCENARIOS.items():
        cases = [r[scenario] for r in results]
        raw = [r["raw"] for r in cases]
        rendered = [{**r["raw"], **r["submitted_pose"]} for r in cases]
        summary[scenario] = dict(raw=gated_repetition(raw, limits),
                                 submitted_pose_with_raw_root_gates=gated_repetition(rendered, limits))
    return summary


def compare_inputs(trace, model, baseline_trace=None):
    session = open_session(model)
    inputs = {value.name: value.shape for value in session.get_inputs()}
    condition_width = inputs['cond'][-1]
    stabilized = 'previous_display' in inputs
    rows = [json.loads(line) for line in trace.read_text(encoding="utf-8").splitlines()]
    baseline = None
    if baseline_trace is not None:
        baseline = [json.loads(line) for line in baseline_trace.read_text(encoding="utf-8").splitlines()]
        previous_pack = baseline_trace.parent / "MotionModel"
        previous_manifest = json.loads((previous_pack / "model_manifest.json").read_text(encoding="utf-8"))
        with model.open("rb") as current, (previous_pack / previous_manifest["model_file"]).open("rb") as previous:
            if hashlib.file_digest(current, "sha256").digest() != hashlib.file_digest(previous, "sha256").digest():
                raise ValueError("Player model differs from the baseline")
        if baseline[0]["seed"] != rows[0]["seed"] or baseline[-1]["kind"] != "completed":
            raise ValueError(f"Invalid baseline trace: {baseline_trace}")
    report = {}
    for scenario, (_, schedule, _) in SCENARIOS.items():
        blocks = [row for row in rows if row.get("scenario") == scenario and row["kind"] == "chunk"]
        targets = target_frames(schedule)
        if len(blocks) * EXEC_LEN != len(targets):
            raise ValueError(f"{scenario}: Player block count differs from the offline schedule")

        def tensor(row, key, shape):
            return np.asarray(row[key], dtype=np.float32).reshape(shape)

        if baseline is not None:
            previous_blocks = [r for r in baseline if r.get("scenario") == scenario and r["kind"] == "chunk"]
            if len(previous_blocks) != len(blocks):
                raise ValueError(f"{scenario}: baseline and Player block counts differ")
            np.testing.assert_array_equal(tensor(blocks[0], "history", (HIST_LEN, POSE_DIM)),
                                          tensor(previous_blocks[0], "history", (HIST_LEN, POSE_DIM)))
            for block, previous in zip(blocks, previous_blocks):
                np.testing.assert_array_equal(tensor(block, "noise", (FUT_LEN, POSE_DIM)),
                                              tensor(previous, "noise", (FUT_LEN, POSE_DIM)),
                                              err_msg=f"{scenario}: noise mismatch at block {block['block']}")

        exact_error = 0.
        for row in blocks:
            tensors = {
                "hist_raw": tensor(row, "history", (1, HIST_LEN, POSE_DIM)),
                "cond": tensor(row, "condition", (1, condition_width)),
                "noise": tensor(row, "noise", (1, FUT_LEN, POSE_DIM)),
            }
            if stabilized:
                tensors['previous_display'] = tensor(row, 'previousDisplay', (1, 1, POSE_DIM))
            output_name = 'stabilized_future' if stabilized else 'future_raw'
            predicted = session.run([output_name], tensors)[0][0, :EXEC_LEN]
            exact_error = max(exact_error, float(np.abs(predicted - tensor(row, "samples", predicted.shape)).max()))
        if exact_error > 1e-5:
            raise ValueError(f"{scenario}: identical-input inference mismatch ({exact_error})")

        initial = tensor(blocks[0], "history", (1, HIST_LEN, POSE_DIM))
        offline = []
        noises = (tensor(row, "noise", (1, FUT_LEN, POSE_DIM)) for row in blocks)
        sequence = rollout(session, initial, targets, rows[0]["seed"], "model", [], offline,
                           yaw_feedback_band=.15, heading_gain=.25, recorded_noise=noises,
                           daily_cond=blocks[0]['condition'][12:] if condition_width > 12 else None)
        deltas = []
        for index, (player, reference) in enumerate(zip(blocks, offline), 1):
            history = tensor(player, "history", (HIST_LEN, POSE_DIM))
            deltas.append(dict(block=index, revision=player["revision"], target_yaw=player["targetYaw"],
                               condition_max_abs=float(np.abs(player["condition"] - np.asarray(reference["condition"])).max()),
                               root_history_max_abs=float(np.abs(history[:, 129:132] - reference["input_root"]).max()),
                               player_condition=player["condition"], offline_condition=reference["condition"],
                               player_root_history=history[:, 129:132].tolist(), offline_root_history=reference["input_root"]))
        report[scenario] = dict(blocks=len(blocks), identical_input_max_abs_error=exact_error,
                                 verified_baseline_inputs=baseline is not None,
                                first_condition_difference=next((x["block"] for x in deltas if x["condition_max_abs"] > 1e-5), None),
                                first_root_history_difference=next((x["block"] for x in deltas if x["root_history_max_abs"] > 1e-5), None),
                                offline_same_noise=measure(sequence, targets, initial[0, -1, 127]), deltas=deltas)
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--exe", type=Path, default=Path("Build/DesktopPet.exe"))
    parser.add_argument("--model", type=Path, default=Path("motion_gen/exports/v6_heading"))
    parser.add_argument("--seeds", type=int, nargs="+", default=[600, 1600, 2600])
    parser.add_argument("--compare-inputs", action="store_true", help="Replay captured tensors and compare offline planning.")
    parser.add_argument("--replay-from", type=Path, help="Use initial history and noise from an earlier Player audit.")
    args = parser.parse_args()
    output = args.output.resolve()
    results = []
    for seed in args.seeds:
        directory = output / str(seed)
        trace = directory / "neural-audit.jsonl"
        replay = args.replay_from / str(seed) / "neural-audit.jsonl" if args.replay_from else None
        if not trace.exists():
            trace = capture(args.exe.resolve(), args.model.resolve(), directory, seed, replay)
        results.append(score(trace))
        if args.compare_inputs:
            model_path = directory / "MotionModel"
            manifest = json.loads((model_path / "model_manifest.json").read_text(encoding="utf-8"))
            comparison = compare_inputs(trace, model_path / manifest["model_file"], replay)
            (directory / "input-comparison.json").write_text(json.dumps(comparison, indent=2) + "\n", encoding="utf-8")
        print(f"Recorded seed {seed}: {trace}", flush=True)
    evidence = dict(runs=results, summary=summarize(results))
    (output / "report.json").write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(evidence["summary"], indent=2), flush=True)

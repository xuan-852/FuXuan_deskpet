"""Time the unchanged contact controller and frozen NumPy policy in-process."""
from collections import defaultdict
from contextlib import ExitStack
import ctypes
from hashlib import sha256
import inspect
import json
import os
from pathlib import Path
import platform
import subprocess
import sys
from time import perf_counter_ns, process_time_ns
from unittest.mock import patch

THREADS = ("OMP_NUM_THREADS", "OPENBLAS_NUM_THREADS", "MKL_NUM_THREADS",
           "BLIS_NUM_THREADS", "NUMEXPR_NUM_THREADS", "VECLIB_MAXIMUM_THREADS")
for name in THREADS:
    os.environ[name] = "1"
if os.name == "nt":
    kernel = ctypes.windll.kernel32
    kernel.GetCurrentProcess.restype = ctypes.c_void_p
    process = ctypes.c_void_p(kernel.GetCurrentProcess())
    if not kernel.SetPriorityClass(process, 0x4000) or kernel.GetPriorityClass(process) != 0x4000:
        raise OSError("Could not confirm Below Normal priority")

HERE = Path(__file__).resolve().parent
PREP = HERE.parent
ROOT = PREP.parents[1]
sys.path[:0] = [str(PREP), str(PREP / "arm_action_expansion")]

import mujoco as mj
import numpy as np
import scipy

from cloud_env import physics, tasks
from cloud_env.train_l2_ppo import NumpyPolicy, check_npz
from standing_env import StandingArmEnv


def protections():
    receipt = PREP / "l2_run02_pilot/outputs/stage_closeout/manifest.json"
    expected = json.loads(receipt.read_text(encoding="utf-8"))["protected_files"]
    hashes = {}
    for key, item in expected.items():
        path = receipt.parent / item["path"]
        digest = sha256(path.read_bytes()).hexdigest()
        if digest != item["sha256"]:
            raise ValueError(f"Protected hash mismatch: {key}")
        hashes[key] = digest
    env = dict(os.environ, GIT_OPTIONAL_LOCKS="0")
    refs = subprocess.check_output(["git", "rev-parse", "main", "g1-signed-off-20261206^{}"],
                                   cwd=ROOT, text=True, env=env).splitlines()
    main_path = ROOT.with_name("Desktop_per_pro")
    main_head = subprocess.check_output(["git", "rev-parse", "HEAD"],
                                        cwd=main_path, text=True, env=env).strip()
    if not refs[1].startswith("3187857") or main_head != refs[0]:
        raise ValueError("Protected ref drift")
    if not refs[0].startswith("7ee3eb0"):
        changed = subprocess.check_output(
            ["git", "diff", "--name-only", "7ee3eb0", refs[0]], cwd=ROOT, text=True, env=env
        ).splitlines()
        if not changed or any(not p.startswith("frontend/") for p in changed):
            raise ValueError(f"Unexpected non-frontend main drift: {changed}")
    return dict(hashes=hashes, main=refs[0], tag_target=refs[1], main_checkout=main_head)


def controller_trace(samples):
    # Instrument a private in-memory copy of this one function. No on-disk
    # source or parameters change. Each anchor must match once.
    code = inspect.getsource(physics.g.control)
    insertions = (
        ("            n_c = len(active)", "            _qp_start = _clock()\n"),
        ("                pass_status = solver.passModel", "                _solve_start = _clock()\n"),
        ("                reported_ok =", "                _elapsed_solve = _clock() - _solve_start\n"),
        ("                if finite:\n                    ax =", "                _kkt_start = _clock()\n"),
        ("                info = solver.getInfo()", "                _elapsed_kkt = _clock() - _kkt_start\n"
         "                _samples['highs_model_load_and_solve'].append(_elapsed_solve)\n"
         "                _samples['kkt_verification'].append(_elapsed_kkt)\n"
         "                _samples['highs_plus_kkt'].append(_elapsed_solve + _elapsed_kkt)\n"),
        ("        else:\n            fallback_reason = 'no_measured_loaded_contacts'",
         "            _samples['qp_allocation_total'].append(_clock() - _qp_start)\n"),
    )
    for anchor, addition in insertions:
        if code.count(anchor) != 1:
            raise RuntimeError(f"Controller trace anchor drift: {anchor}")
        code = code.replace(anchor, addition + anchor)
    ns = dict(vars(physics.g), _clock=perf_counter_ns, _samples=samples)
    exec(compile(code, inspect.getsourcefile(physics.g.control), "exec"), ns)
    return ns["control"]


def timed(function, samples):
    def call(*args, **kwargs):
        start = perf_counter_ns()
        try:
            return function(*args, **kwargs)
        finally:
            samples.append(perf_counter_ns() - start)
    return call


def distribution(data):
    milliseconds = np.asarray(data, dtype=np.float64) / 1.e6
    if not milliseconds.size:
        return dict(count=0)
    return dict(count=len(milliseconds), mean_ms=float(milliseconds.mean()),
                p99_ms=float(np.quantile(milliseconds, .99)), total_s=float(milliseconds.sum()/1000.))


def episode(policy, independent, instrumented):
    environment = StandingArmEnv(diagnostics=True)
    start = perf_counter_ns()
    obs, _ = environment.reset(seed=101, options=dict(task="support", terrain_mm=(0, 0),
                         perturbation_seed=101, independent_stand=independent))
    reset_s = (perf_counter_ns() - start) / 1.e9
    samples = defaultdict(list)
    rows = []
    actual_steps = 0
    signatures = []
    with ExitStack() as stack:
        if instrumented:
            for target, name, name_in_report in (
                (mj, "mj_step", "mj_step"),
                (mj, "mj_forward", "mj_forward"),
                (environment, "_observation", "observation"),
            ):
                stack.enter_context(patch.object(target, name, timed(getattr(target, name), samples[name_in_report])))
            stack.enter_context(patch.object(physics.g, "control",
                                timed(controller_trace(samples), samples["controller_total"])))
        wall_start, cpu_start = perf_counter_ns(), process_time_ns()
        for _ in range(150):
            if instrumented:
                t = perf_counter_ns()
            action = np.r_[policy(obs), np.zeros(12, dtype=np.float32)]
            if instrumented:
                samples["numpy_forward"].append(perf_counter_ns() - t)
            obs, reward, terminated, truncated, info = environment.step(action)
            rows.extend(info["physics_frames"])
            actual_steps += info["substeps"]
            signatures.append((obs.copy(), reward))
            if terminated or truncated:
                break
        cpu_s = (process_time_ns() - cpu_start) / 1.e9
        wall_s = (perf_counter_ns() - wall_start) / 1.e9
    if instrumented:
        samples["observation_plus_numpy"] = [
            a + b for a, b in zip(samples["observation"], samples["numpy_forward"], strict=True)
        ]
    report = dict(reset_s=reset_s, wall_s=wall_s, cpu_s=cpu_s, rtf_wall=wall_s / (actual_steps*.002),
                  cpu_pct_one_core_at_1x=100. * cpu_s / (actual_steps*.002),
                  active_process_core_pct=100. * cpu_s / wall_s,
                  physical_steps=actual_steps, policy_steps=len(signatures), terminal_sample_frames=len(rows),
                  fell=bool(terminated), peak_nm=max(r["peak_tau"] for r in rows),
                  qp_failed_frames=sum(not r["qp_success"] for r in rows),
                  last_second_pass=sum((tasks.recovery_ok(r) if independent else r["qualified"])
                                       for r in rows if r["frame"] >= 1000),
                  stages={key: distribution(vals) for key, vals in samples.items()})
    return report, signatures


def main():
    before = protections()
    path = PREP / "l2_run02_pilot/outputs/cloud_200k/best_policy.npz"
    parity = check_npz(path)
    with np.load(path, allow_pickle=False) as arrays:
        policy = NumpyPolicy(arrays)
    output = {}
    for name, independent in (("palm_support", False), ("feet_only", True)):
        baseline, baseline_trace = episode(policy, independent, False)
        detailed, detailed_trace = episode(policy, independent, True)
        assert baseline["physical_steps"] == detailed["physical_steps"] == 1500, (name, baseline, detailed)
        assert baseline["policy_steps"] == detailed["policy_steps"] == 150
        for (before_obs, before_reward), (after_obs, after_reward) in zip(baseline_trace, detailed_trace, strict=True):
            np.testing.assert_array_equal(before_obs, after_obs)
            assert before_reward == after_reward
        assert detailed["stages"]["mj_step"]["count"] == 1500
        output[name] = dict(end_to_end=baseline, instrumented=detailed, exact_trace_parity=True)
        print(name, json.dumps(output[name], ensure_ascii=False), flush=True)
    assert before == protections()
    result = dict(runtime=dict(python=platform.python_version(), os=platform.platform(),
                               numpy=np.__version__, scipy=scipy.__version__, mujoco=mj.__version__,
                               priority="Below Normal", numerical_threads={k: os.environ[k] for k in THREADS}),
                  policy_probe=parity, cases=output, protected=before)
    (HERE / "benchmark.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()

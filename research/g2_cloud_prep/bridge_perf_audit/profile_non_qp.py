"""Measure the certified 500 Hz controller with exclusive and scoped timers."""
from collections import defaultdict
from contextlib import ExitStack
import cProfile
import json
from pathlib import Path
import pstats
from time import perf_counter_ns, process_time_ns
from unittest.mock import patch

from benchmark import HERE, PREP, StandingArmEnv, distribution, mj, np, physics, protections, tasks
from qp_realtime import HeldControl, adapter_controller
from qp_active_set import CertifiedActiveSet
from qp_observer import compact_observer
from cloud_env.train_l2_ppo import NumpyPolicy
from runtime_policy import write_action


def profile_rows(profiler, limit=40):
    rows = []
    entries = sorted(pstats.Stats(profiler).stats.items(), key=lambda x: -x[1][2])
    for (path, line, name), (_, count, self_s, inclusive_s, _) in entries[:limit]:
        rows.append(dict(file=Path(path).name, line=line, name=name, calls=count,
                         self_s=self_s, inclusive_s=inclusive_s))
    return rows


def policy_input():
    with np.load(PREP / "l2_run02_pilot/outputs/cloud_200k/best_policy.npz", allow_pickle=False) as arrays:
        return NumpyPolicy(arrays)


def setup(independent):
    env = StandingArmEnv(diagnostics=True)
    obs, _ = env.reset(seed=101, options=dict(task="support", terrain_mm=(0, 0),
                                             perturbation_seed=101, independent_stand=independent))
    if env._lowered is not None or env.episode.pulse_y_n or env.frame_skip != 10:
        raise ValueError("Expected an undisturbed standing or palm-support fixture")
    return env, obs


def baseline(env, obs, policy, stages=False, profile=False):
    data = defaultdict(list)
    controller = adapter_controller(CertifiedActiveSet(), data, vector=True)
    observer = compact_observer()
    hold = HeldControl(500)
    action = np.zeros(41)
    rows, trace = [], []
    profiler = cProfile.Profile() if profile else None
    sampling_policy = False

    def timed(fn, key):
        def call(*args, **kwargs):
            start = perf_counter_ns()
            try:
                return fn(*args, **kwargs)
            finally:
                data[key].append(perf_counter_ns() - start)
        return call

    def timed_control_observation(*args, **kwargs):
        key = "post_control_contact_diagnostics" if kwargs.get("reaction_only") else "pre_control_observation"
        start = perf_counter_ns()
        value = observer(*args, **kwargs)
        data[key].append(perf_counter_ns() - start)
        return value

    def timed_observation():
        nonlocal sampling_policy
        sampling_policy = True
        try:
            return observation()
        finally:
            sampling_policy = False

    def timed_forward(model, state):
        start = perf_counter_ns()
        forward(model, state)
        if not sampling_policy:
            data["mj_forward_outside_policy"].append(perf_counter_ns() - start)

    with ExitStack() as patching:
        patching.enter_context(patch.object(physics, "frame", hold.frame()))
        patching.enter_context(patch.object(physics.g, "observe", timed_control_observation if stages else observer))
        patching.enter_context(patch.object(physics.g, "control", timed(controller, "whole_controller") if stages else controller))
        if stages:
            observation = timed(env._observation, "policy_observation")
            forward = mj.mj_forward
            patching.enter_context(patch.object(env, "_observation", timed_observation))
            patching.enter_context(patch.object(env, "_targets", timed(env._targets, "action_target_build")))
            patching.enter_context(patch.object(mj, "mj_step", timed(mj.mj_step, "mj_step")))
            patching.enter_context(patch.object(mj, "mj_forward", timed_forward))
        wall_start, cpu_start = perf_counter_ns(), process_time_ns()
        if profiler:
            profiler.enable()
        for _ in range(150):
            start = perf_counter_ns()
            write_action(action, policy(obs))
            if stages:
                data["numpy_policy"].append(perf_counter_ns() - start)
            obs, _, terminated, truncated, info = env.step(action)
            trace.append(obs.copy())
            rows.extend(info["physics_frames"])
            if terminated or truncated:
                break
        if profiler:
            profiler.disable()
        elapsed = (perf_counter_ns() - wall_start) / 1.e9
        cpu = (process_time_ns() - cpu_start) / 1.e9
    assert len(rows) == 1501 and len(trace) == 150 and not terminated
    metrics = dict(wall_s=elapsed, cpu_s=cpu, rtf=elapsed/3.)
    if stages:
        def subtract(out, minuend, subtrahend):
            data[out] = [a-b for a,b in zip(data[minuend], data[subtrahend], strict=True)]
        subtract("controller_non_allocation", "whole_controller", "qp_allocation_total")
        subtract("assembly_and_solution_bookkeeping", "qp_allocation_total", "solver_plus_kkt")
        disjoint = ("solver_plus_kkt", "assembly_and_solution_bookkeeping", "controller_non_allocation",
                    "post_control_contact_diagnostics", "pre_control_observation", "policy_observation",
                    "numpy_policy", "action_target_build", "mj_forward_outside_policy", "mj_step")
        metrics["stages"] = {name: distribution(values) for name, values in data.items()}
        metrics["wall_remainder_s"] = elapsed - sum(metrics["stages"][name]["total_s"] for name in disjoint)
    if profiler:
        metrics["top_self_time"] = profile_rows(profiler)
    return metrics, rows, np.asarray(trace)


def main():
    before = protections()
    policy = policy_input()
    data = {}
    for label, independent in (("palm_support", False), ("feet_only", True)):
        timed, _, _ = baseline(*setup(independent), policy, stages=True)
        profiled, _, _ = baseline(*setup(independent), policy, profile=True)
        data[label] = dict(fine_timing=timed, profiled=profiled)
        print(label, timed["wall_s"], [(row["name"], round(row["self_s"], 3))
                                      for row in profiled["top_self_time"][:10]], flush=True)
    assert protections() == before
    (HERE / "non_qp_profile.json").write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()

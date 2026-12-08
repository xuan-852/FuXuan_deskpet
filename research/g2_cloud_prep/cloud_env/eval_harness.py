"""Run fixed-seed, headless episodes with zero or small random actions."""

import argparse
import json
from pathlib import Path
import sys

if __package__ in (None, ""):
    sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
    __package__ = "cloud_env"

from .env import WindowLedgeEnv
from . import tasks, terrain

import numpy as np


def run_episode(env, point, *, seed, policy="zero", policy_seed=0, amplitude=.02, options=None):
    if (not callable(policy) and policy not in ("zero", "random")) or not 0 <= amplitude <= 1:
        raise ValueError("Unknown policy or invalid amplitude")
    if not env.diagnostics:
        raise ValueError("The evaluator needs diagnostics=True to score every physical frame")
    rng = np.random.default_rng(policy_seed)
    action = np.zeros(env.action_shape)
    reset_options = {**(options or {}), "terrain_mm": point, "perturbation_seed": seed}
    obs, initial = env.reset(seed=seed, options=reset_options)
    _check_frame(obs, initial)
    rows = []
    steps = 0
    total_reward = 0.
    rewards = []
    first_warning_s = 0. if initial["withdrawal_warning"] else None
    terminated = truncated = False
    while not (terminated or truncated):
        if policy == "random":
            action = rng.uniform(-amplitude, amplitude, size=env.action_shape)
            action[[0, -2, -1]] = np.abs(action[[0, -2, -1]])
        elif callable(policy):
            action = policy(obs, initial if steps == 0 else info)
        obs, reward, terminated, truncated, info = env.step(action)
        steps += 1
        _check_frame(obs, info)
        if first_warning_s is None and info["withdrawal_warning"]:
            first_warning_s = (info["frame"] + 1) * .002
        total_reward += reward
        rewards.append(reward)
        rows.extend(info["physics_frames"])
    tail = [row for row in rows if row["frame"] >= 1000]
    recovery = initial["task"] == "withdrawal"
    qualified = sum(tasks.recovery_ok(row) if recovery else row["qualified"] for row in tail)
    failures = {}
    for row in rows:
        reason = row["qp_failure"]
        if reason:
            failures[reason] = failures.get(reason, 0) + 1
    post = [row for row in rows if row["feet_only"]]
    event = initial["withdrawal_frame"]
    before = next((row["normal_n"] for row in rows if event is not None and row["frame"] == event-1), None)
    return dict(
        mode=env.mode, policy=policy.__name__ if callable(policy) else policy,
        task=initial["task"], seed=seed, policy_seed=policy_seed, terrain_mm=point,
        steps=steps, physics_steps=sum(row["frame"] < 1500 for row in rows),
        diagnostic_frames=len(rows), terminated=terminated, truncated=truncated,
        qualified_frames=qualified, expected_tail_frames=501,
        episode_pass=qualified == 501 and not terminated and truncated,
        qp_success_frames=sum(row["qp_success"] is True for row in rows) if env.mode == "A" else None,
        post_withdrawal_qp_success=sum(row["qp_success"] is True for row in post),
        post_withdrawal_frames=len(post), qp_failures=failures,
        withdrawal_frame=initial["withdrawal_frame"],
        warning_lead_s=initial["warning_lead_s"], first_warning_s=first_warning_s,
        pre_withdrawal_load_n=before,
        first_fall_s=next((row["t_s"] for row in rows if row["fallen"]), None),
        last_t_s=rows[-1]["t_s"],
        max_kkt_residual=max_kkt(rows),
        max_accepted_kkt_residual=max_kkt(row for row in rows if row["qp_success"] is True),
        max_tail_kkt_residual=max_kkt(tail),
        score=qualified / 501, total_reward=total_reward,
        reward_min=min(rewards), reward_max=max(rewards),
        nonbinary_reward_steps=sum(value not in (0., 1.) for value in rewards),
        peak_tau_nm=max(row["peak_tau"] for row in rows),
        min_normal_n={key: min((row["normal_n"][key] for row in tail), default=None)
                      for key in ("L_foot", "R_foot", "L_palm")},
        palm_peak_slip_mm_s=max((row["slip_mps"]["L_palm"] * 1000 for row in tail
                               if row["slip_mps"]["L_palm"] is not None), default=None),
        min_l_wrist_dist_mm=min((row["min_wrist_dist_mm"] for row in tail), default=None),
        dof6_peak_nm=max((abs(row["dof6_tau"]) for row in tail), default=None),
        max_other_contacts=max(row["other_contacts"] for row in rows),
        max_other_contacts_tail=max((row["other_contacts"] for row in tail), default=None),
        min_pelvis_up_tail=min((row["pelvis_up"] for row in tail), default=None),
        peak_foot_slip_tail_mm_s=max((1000*row["slip_mps"][key] for row in tail for key in tasks.FEET
                                     if row["slip_mps"][key] is not None), default=None),
        max_root_speed_tail_mps=max((row["root_speed_mps"] for row in tail), default=None),
        max_palm_normal_tail_n=max((row["normal_n"]["L_palm"] for row in tail), default=None),
    )


def max_kkt(rows):
    keys = ("primal_violation", "dual_stationarity", "complementary_slackness")
    return max((row[key] for row in rows for key in keys if row[key] is not None), default=None)


def _check_frame(observation, info):
    if not np.isfinite(observation).all():
        raise FloatingPointError(f"Non-finite observation at frame {info['frame']}")
    json.dumps(info, allow_nan=False)
    frames = info.get("physics_frames", (info,))
    for row in frames:
        if not 0 <= row["peak_tau"] <= 95:
            raise RuntimeError(f"Torque hard cap violated at frame {row['frame']}")
        if row["qualified"] and min(row["normal_n"].values()) < 25:
            raise RuntimeError(f"Independent 25 N gate drift at frame {row['frame']}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=("A", "B"), default="A")
    parser.add_argument("--policy", choices=("zero", "random"), default="zero")
    parser.add_argument("--terrain", nargs=2, type=int, metavar=("DY_MM", "DZ_MM"))
    parser.add_argument("--sample-count", type=int, default=1)
    parser.add_argument("--seed", type=int, default=101)
    parser.add_argument("--amplitude", type=float, default=.02)
    parser.add_argument("--frame-skip", type=int, default=10)
    parser.add_argument("--task", choices=(*tasks.TASKS, "mixed"), default="support")
    args = parser.parse_args()
    env = WindowLedgeEnv(args.mode, frame_skip=args.frame_skip, diagnostics=True)
    if args.terrain is not None:
        points = [tuple(args.terrain)]
    elif args.policy == "zero" and args.sample_count == 1:
        points = [terrain.BASELINE]
    else:
        points = terrain.sample(env.calibration, seed=args.seed, count=args.sample_count)
    results = [run_episode(env, point, seed=args.seed, policy=args.policy,
                           policy_seed=args.seed + index, amplitude=args.amplitude,
                           options={"task": args.task})
               for index, point in enumerate(points)]
    print(json.dumps(results, indent=2, allow_nan=False))


if __name__ == "__main__":
    main()

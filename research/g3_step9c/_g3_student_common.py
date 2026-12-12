"""Shared config/metrics for the G3 student baseline (pilot-compatible).

Phase observation uses zeros at standstill (the convention student.pt was
distilled with), NOT the production (0,1) freeze.
"""
from __future__ import annotations

import math
from dataclasses import asdict
from pathlib import Path

import torch
import torch.nn.functional as F

import mjlab.tasks  # noqa: F401
from mjlab.envs import ManagerBasedRlEnv
from mjlab.envs.mdp.rewards import is_terminated
from mjlab.managers.reward_manager import RewardTermCfg
from mjlab.rl import MjlabOnPolicyRunner, RslRlVecEnvWrapper
from mjlab.tasks.registry import load_env_cfg, load_rl_cfg
from mjlab.tasks.velocity.config.fuxuan_g3.phase_gait import phase_state, sole_heights

BASE = Path("/mnt/e/codex-formal-l2/FuXuan-MjWarp-Base")
STUDENT = BASE / "baselines/g3_student_v1/student.pt"
TASK = "Mjlab-Velocity-Flat-FuXuan-G3"
DEVICE = "cuda:0"


def phase_obs(env, command_name):
    p, still = phase_state(env, command_name)
    a = p * math.tau
    return torch.stack((a.sin(), a.cos()), 1) * (~still)[:, None]


def yaw_reward(env, command_name, std):
    w = env.scene["robot"].data.root_link_ang_vel_b[:, 2]
    return torch.exp(-((w - env.command_manager.get_command(command_name)[:, 2]) / std).square())


def action_rate_51(env):
    m = env.action_manager
    return (m.action[:, :51] - m.prev_action[:, :51]).square().sum(1)


def standstill_bonus(env):
    d = env.scene["robot"].data
    both = (env.scene["feet_ground_contact"].data.force.norm(dim=-1) >= 15).all(1)
    e = d.root_link_lin_vel_b[:, :2].square().sum(1) + d.root_link_ang_vel_b[:, 2].square()
    return (phase_state(env)[1] & both).float() * torch.exp(
        -e / 0.02 - 0.05 * d.joint_vel.square().mean(1)
    )


def configure(n=64, episode_s=12.0, quiet=-0.5, bonus=0.8, yaw_weight=2.0,
              training=False, rel_standing=0.0):
    cfg = load_env_cfg(TASK, play=not training)
    cfg.seed = 42
    cfg.episode_length_s = episode_s
    cfg.scene.num_envs = n
    if not training:
        cfg.events["reset_base"].params["pose_range"].update(
            {k: (0.0, 0.0) for k in ["x", "y", "yaw"]}
        )
    t = cfg.commands["twist"]
    t.heading_command = False
    t.ranges.heading = None
    t.rel_heading_envs = t.rel_forward_envs = 0.0
    t.rel_standing_envs = rel_standing
    if training:
        t.resampling_time_range = (3.0, 5.0)
        t.ranges.lin_vel_x = (-0.30, 0.65)
        t.ranges.lin_vel_y = (-0.25, 0.25)
        t.ranges.ang_vel_z = (-0.60, 0.60)
    else:
        t.resampling_time_range = (15.0, 15.0)
    for g in ("actor", "critic"):
        cfg.observations[g].terms["phase_clock"].func = phase_obs
    r = cfg.rewards
    r["track_angular_velocity"] = RewardTermCfg(
        func=yaw_reward, weight=yaw_weight, params=dict(command_name="twist", std=0.25)
    )
    r["standstill_quiet"].weight = quiet
    r["standstill_stable_bonus"] = RewardTermCfg(func=standstill_bonus, weight=bonus)
    r["action_rate_l2"].func = action_rate_51
    # Release hip yaw (Hip_z) and waist yaw (Torso/Spine/Chest z); keep hip roll
    # (Hip_x), torso pitch/roll (x,y) and arms.
    r["selective_joint_deviation"].params["joint_names"] = (
        r"^(Torso|Spine|Chest)_[xy]$",
        r"^(L|R)_(Thorax|Shoulder|Elbow|Wrist|Hand)_.*",
        r"^(L|R)_Hip_x$",
    )
    assert cfg.scale_rewards_by_dt
    r["fall_once"] = RewardTermCfg(
        func=is_terminated, weight=-30.0 / (cfg.sim.mujoco.timestep * cfg.decimation)
    )
    return cfg


def make_env(cfg, render=False):
    return ManagerBasedRlEnv(cfg=cfg, device=DEVICE, render_mode="rgb_array" if render else None)


def load_student_actor(path=STUDENT, device=DEVICE):
    state = torch.load(path, map_location=device, weights_only=True)
    return state["actor_state_dict"]


def student_mean(actor_state, obs, device=DEVICE):
    """Mean action of the frozen student for actor observations [B,203]."""
    m = actor_state["obs_normalizer._mean"].to(device)
    s = actor_state["obs_normalizer._std"].to(device)
    h = (obs - m) / (s + 0.01)
    for i in (0, 2, 4, 6):
        h = F.linear(h, actor_state[f"mlp.{i}.weight"], actor_state[f"mlp.{i}.bias"])
        if i < 6:
            h = F.elu(h)
    return h


def build_runner(env, actor_state=None, critic_state=None, train_cfg=None):
    conf = train_cfg or asdict(load_rl_cfg(TASK))
    conf["upload_model"] = False
    runner = MjlabOnPolicyRunner(env, conf, device=DEVICE)
    if actor_state is not None:
        getattr(runner.alg, "_raw_actor", runner.alg.get_policy()).load_state_dict(actor_state, strict=True)
    if critic_state is not None:
        getattr(runner.alg, "_raw_critic", runner.alg.critic).load_state_dict(critic_state, strict=True)
    return runner

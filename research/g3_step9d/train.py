"""Step 9D training: continuous mixed commands with balanced pure-turn coverage.

Hot-starts from a chosen base (NOT student.pt by default), 2048 envs, std 0.35
clamped 0.38, entropy 0.001, 60 critic warmup, per-regime KL, atomic saves.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import signal
import sys
import time
from dataclasses import asdict
from pathlib import Path

import torch

import mjlab.tasks  # noqa: F401
from mjlab.rl import RslRlVecEnvWrapper

from _g3_student_common import BASE, DEVICE, build_runner, configure, load_rl_cfg, make_env

CK = Path("/mnt/e/codex-formal-l2/step9c_astra_90m/checkpoints")
DEFAULT_BASE = CK / "model_400.pt"
BASE_SHA = "b6762b5a128343977819106f162064640b3e98314dd2fd750260c06a5a4fa3e4"
TASK = "Mjlab-Velocity-Flat-FuXuan-G3"
STD, MAX_STD = 0.35, 0.38
BASE_KL, TURN_KL = 0.5, 0.05

_stop = {"flag": False}


def _sig(_signum, _frame):
    _stop["flag"] = True


class MixSched:
    """25% stand, 20% pure turn (+/- 50/50), 25% straight, 30% mixed."""

    def __init__(self, raw, n):
        self.raw = raw
        self.n = n
        self.target = torch.zeros(n, 3, device=DEVICE)
        self.left = torch.zeros(n, dtype=torch.long, device=DEVICE)
        self.regime = torch.zeros(n, dtype=torch.long, device=DEVICE)
        self.counts = {k: 0 for k in ("stand", "turn", "straight", "mixed", "turn_pos", "turn_neg")}
        self.assign(torch.arange(n, device=DEVICE))

    def assign(self, idx):
        if len(idx) == 0:
            return
        k = len(idx)
        u = torch.rand(k, device=DEVICE)
        regime = torch.where(u < 0.25, 0, torch.where(u < 0.45, 1, torch.where(u < 0.70, 2, 3)))
        tt = torch.zeros(k, 3, device=DEVICE)
        # straight
        m = regime == 2
        if m.any():
            vx = torch.rand(int(m.sum()), device=DEVICE) * 0.55 + 0.10
            back = torch.rand(int(m.sum()), device=DEVICE) < 0.10
            vx[back] = -(torch.rand(int(back.sum()), device=DEVICE) * 0.20 + 0.10)
            tt[m, 0] = vx
        # pure turn
        m = regime == 1
        if m.any():
            mag = torch.rand(int(m.sum()), device=DEVICE) * 0.45 + 0.15
            sign = torch.where(torch.rand(int(m.sum()), device=DEVICE) < 0.5, -1.0, 1.0)
            tt[m, 2] = mag * sign
        # mixed
        m = regime == 3
        if m.any():
            tt[m, 0] = torch.rand(int(m.sum()), device=DEVICE) * 0.95 - 0.30
            tt[m, 1] = (torch.rand(int(m.sum()), device=DEVICE) * 0.5 - 0.25)
            tt[m, 2] = (torch.rand(int(m.sum()), device=DEVICE) * 1.2 - 0.60)
        self.target[idx] = tt
        self.regime[idx] = regime
        self.left[idx] = torch.randint(150, 251, (k,), device=DEVICE)
        self.raw._phase0[idx] = torch.rand(k, device=DEVICE)
        for name, code in (("stand", 0), ("turn", 1), ("straight", 2), ("mixed", 3)):
            self.counts[name] += int((regime == code).sum())
        pos = (regime == 1) & (tt[:, 2] > 0)
        neg = (regime == 1) & (tt[:, 2] < 0)
        self.counts["turn_pos"] += int(pos.sum())
        self.counts["turn_neg"] += int(neg.sum())

    def tick(self, done):
        self.left -= 1
        idx = (self.left <= 0).nonzero().flatten()
        if bool(done.any()):
            idx = torch.unique(torch.cat([idx, done.nonzero().flatten()]))
        self.assign(idx)
        return len(idx) > 0


def train(mode: str, dest: Path, base: Path, budget: float):
    warmup = 5 if mode == "smoke" else 60
    torch.manual_seed(42)
    cfg = configure(n=2048, episode_s=20.0, training=True, rel_standing=0.0)
    cfg.commands["twist"].rel_world_envs = 0.0
    cfg.commands["twist"].resampling_time_range = (1e9, 1e9)
    cfg.events["reset_phase"].params["randomize"] = True
    raw = make_env(cfg)
    env = RslRlVecEnvWrapper(raw)
    assert raw.num_envs == 2048
    print("Number of environments |", raw.num_envs, flush=True)
    conf = asdict(load_rl_cfg(TASK))
    conf["algorithm"].update(entropy_coef=0.001, learning_rate=3e-5, schedule="fixed")
    conf["upload_model"] = False
    state = torch.load(base, map_location=DEVICE, weights_only=True)
    runner = build_runner(env, state["actor_state_dict"], state.get("critic_state_dict"), conf)
    alg = runner.alg
    alg.train_mode()
    actor = alg.actor
    std = actor.distribution.std_param
    with torch.no_grad():
        std.fill_(STD)
    actor.eval().requires_grad_(False)
    teacher = torch.load(base, map_location=DEVICE, weights_only=True)["actor_state_dict"]
    s_mean = teacher["obs_normalizer._mean"].to(DEVICE)
    s_std = teacher["obs_normalizer._std"].to(DEVICE)
    s_w = [teacher[f"mlp.{i}.weight"].to(DEVICE) for i in (0, 2, 4, 6)]
    s_b = [teacher[f"mlp.{i}.bias"].to(DEVICE) for i in (0, 2, 4, 6)]

    def student_mean(obs):
        h = (obs - s_mean) / (s_std + 0.01)
        for i in range(4):
            h = torch.nn.functional.linear(h, s_w[i], s_b[i])
            if i < 3:
                h = torch.nn.functional.elu(h)
        return h

    sched = MixSched(raw, 2048)
    cmd = raw.command_manager.get_command("twist")

    def observe():
        cmd.copy_(sched.target)
        raw.observation_manager.compute(update_history=True)
        return env.get_observations()

    def update(joint):
        losses = []
        try:
            for b in alg.storage.mini_batch_generator(alg.num_mini_batches, alg.num_learning_epochs):
                v = alg.critic(b.observations)
                vc = b.values + (v - b.values).clamp(-alg.clip_param, alg.clip_param)
                loss = alg.value_loss_coef * torch.maximum((v - b.returns).square(), (vc - b.returns).square()).mean()
                if joint:
                    actor(b.observations, stochastic_output=True)
                    ratio = (actor.get_output_log_prob(b.actions) - b.old_actions_log_prob.flatten()).exp()
                    adv = b.advantages.flatten()
                    if alg.normalize_advantage_per_mini_batch:
                        adv = (adv - adv.mean()) / (adv.std() + 1e-8)
                    clipped = ratio.clamp(1 - alg.clip_param, 1 + alg.clip_param)
                    loss = loss - torch.minimum(ratio * adv, clipped * adv).mean() - alg.entropy_coef * actor.output_entropy.mean()
                    with torch.no_grad():
                        ref = student_mean(b.observations["actor"])
                    mu = actor.output_distribution_params[0]
                    coef = torch.where(b.observations["actor"][:, -3].abs() < 0.10, BASE_KL, TURN_KL)
                    kl = (mu[:, :51] - ref[:, :51]).square().mean(1) / (2 * STD ** 2)
                    loss = loss + (coef * kl).mean()
                alg.optimizer.zero_grad(set_to_none=True)
                loss.backward()
                for net in (actor, alg.critic):
                    torch.nn.utils.clip_grad_norm_(net.parameters(), alg.max_grad_norm, error_if_nonfinite=True)
                alg.optimizer.step()
                with torch.no_grad():
                    std.clamp_(0.01, MAX_STD)
                losses.append(loss.detach())
            assert torch.isfinite(torch.stack(losses)).all()
        finally:
            alg.storage.clear()

    def save(i, latest=False):
        dest.mkdir(parents=True, exist_ok=True)
        p = dest / f"model_{i}.pt"
        assert not p.exists()
        tmp = p.with_suffix(".part")
        torch.save(dict(alg.save(), iter=i, infos={"source": str(base), "warmup": warmup}), tmp)
        os.replace(tmp, p)
        (dest / "latest").write_text(p.name)
        print("saved", p, flush=True)

    signal.signal(signal.SIGTERM, _sig)
    signal.signal(signal.SIGINT, _sig)
    obs = observe()
    torch.testing.assert_close(obs["actor"][:, -5:-2], cmd)
    print("cmd min", cmd.amin(0).tolist(), "max", cmd.amax(0).tolist(),
          "regimes", sched.counts, flush=True)
    start = time.monotonic()
    peak = 0.0
    i = 0
    before_actor = actor.mlp[0].weight.detach().clone()
    before_critic = next(alg.critic.parameters()).detach().clone()
    while (i < 10) if mode == "smoke" else (time.monotonic() - start < budget and not _stop["flag"]):
        i += 1
        t = time.monotonic()
        joint = i > warmup
        if i == warmup + 1:
            actor.requires_grad_(True).train()
            actor.obs_normalizer.eval()
        assert alg.storage.step == 0
        with torch.inference_mode():
            finite = torch.ones((), device=DEVICE, dtype=torch.bool)
            for _ in range(24):
                a = alg.act(obs)
                obs, r, d, extras = env.step(a)
                for x in (a, r, obs["actor"], obs["critic"]):
                    finite &= torch.isfinite(x).all()
                alg.process_env_step(obs, r, d, extras)
                if sched.tick(d.bool()):
                    obs = observe()
            assert finite and alg.storage.step == 24
            alg.compute_returns(obs)
        update(joint)
        assert alg.storage.step == 0
        assert torch.stack([torch.isfinite(p).all() for net in (actor, alg.critic) for p in net.parameters()]).all()
        hi = std.detach().max().item()
        assert hi <= MAX_STD
        peak = max(peak, hi)
        if i == warmup + 1:
            assert not torch.equal(before_actor,actor.mlp[0].weight)
            print("actor_update_verified", flush=True)
        if i == warmup:
            assert not torch.equal(before_critic, next(alg.critic.parameters()))
            print("critic_update_verified", flush=True)
        print(f"iteration {i} {'PPO' if joint else 'critic'} sps {2048*24/(time.monotonic()-t):.0f} "
              f"std_max {hi:.3f} storage {alg.storage.step}", flush=True)
        if mode != "smoke" and i % 100 == 0:
            save(i)
    if i % 100:
        save(i)
    print("rounds", i, "steps", i * 24 * 2048, "steps/s", round(i * 24 * 2048 / (time.monotonic() - start)),
          "peak_std", peak, "torch_peak_MiB", round(torch.cuda.max_memory_allocated() / 1048576),
          "overflow=0 NaN=0", flush=True)
    env.close()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--mode", choices=("smoke", "formal"), required=True)
    ap.add_argument("--base", type=Path, default=DEFAULT_BASE)
    ap.add_argument("--dest", type=Path, required=True)
    ap.add_argument("--budget", type=float, default=5100.0)
    args = ap.parse_args()
    assert hashlib.sha256(args.base.read_bytes()).hexdigest() == BASE_SHA
    print("BASE", args.base, hashlib.sha256(args.base.read_bytes()).hexdigest(), flush=True)
    train(args.mode, args.dest, args.base, args.budget)


if __name__ == "__main__":
    main()

"""L2-RUN-01 PPO with CPU physics, resumable PyTorch updates and NumPy exports."""

import argparse
from concurrent.futures import ProcessPoolExecutor
import json
import math
import multiprocessing as mp
import os
from pathlib import Path
import sys
import traceback

THREAD_LIMITS = ("OMP_NUM_THREADS", "OPENBLAS_NUM_THREADS", "MKL_NUM_THREADS",
                 "BLIS_NUM_THREADS", "VECLIB_MAXIMUM_THREADS", "NUMEXPR_NUM_THREADS")
for _name in THREAD_LIMITS:
    os.environ[_name] = "1"

if __package__ in (None, ""):
    sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
    __package__ = "cloud_env"

import numpy as np

from .env import WindowLedgeEnv
from .eval_harness import run_episode

RUN = "L2-RUN-01"
OBS_DIM = WindowLedgeEnv.observation_shape[0]
ACT_DIM = WindowLedgeEnv.action_shape[0]
POSITIVE = np.flatnonzero(np.asarray(WindowLedgeEnv.action_low) == 0)
NORM_CLIP = 10.0
FORMAT = 1


def normalize(obs, mean, var):
    obs = np.asarray(obs, dtype=np.float32)
    scale = np.sqrt(np.asarray(var, dtype=np.float32) + np.float32(1e-8))
    return np.clip((obs - np.asarray(mean, dtype=np.float32)) / scale, -NORM_CLIP, NORM_CLIP)


class RunningMeanStd:
    def __init__(self):
        self.mean = np.zeros(OBS_DIM, dtype=np.float64)
        self.var = np.ones(OBS_DIM, dtype=np.float64)
        self.count = 1e-4

    def update(self, observations):
        batch = np.asarray(observations, dtype=np.float64)
        n = len(batch)
        if not n:
            return
        delta = batch.mean(axis=0) - self.mean
        total = self.count + n
        m2 = self.var*self.count + batch.var(axis=0)*n + delta**2*self.count*n/total
        self.mean += delta*n/total
        self.var = np.maximum(m2/total, 0.)
        self.count = total

    def __call__(self, observations):
        return normalize(observations, self.mean, self.var)


def build_model(torch):
    nn = torch.nn

    class ActorCritic(nn.Module):
        def __init__(self):
            super().__init__()
            self.actor = nn.Sequential(nn.Linear(OBS_DIM, 64), nn.Tanh(), nn.Linear(64, 64),
                                       nn.Tanh(), nn.Linear(64, ACT_DIM))
            self.critic = nn.Sequential(nn.Linear(OBS_DIM, 64), nn.Tanh(), nn.Linear(64, 64),
                                        nn.Tanh(), nn.Linear(64, 1))
            self.log_std = nn.Parameter(torch.full((ACT_DIM,), -1.8))
            for network, gain in ((self.actor, .01), (self.critic, 1.)):
                for index in (0, 2, 4):
                    nn.init.orthogonal_(network[index].weight, gain if index == 4 else math.sqrt(2))
                    nn.init.zeros_(network[index].bias)

        def distribution(self, obs):
            std = self.log_std.clamp(-5., 1.).exp()
            return torch.distributions.Normal(self.actor(obs), std)

        def values(self, obs):
            return self.critic(obs).squeeze(-1)

    return ActorCritic()


def bounded_action(latent):
    """Fixed bijections keep the PPO likelihood ratio valid in latent space."""
    latent = np.asarray(latent, dtype=np.float32)
    action = np.tanh(np.float32(.5)*latent)
    z = np.clip(np.float32(2)*latent[..., POSITIVE] - np.float32(5), -80., 80.)
    action[..., POSITIVE] = 1. / (1. + np.exp(-z))
    return action


def torch_action(torch, latent):
    action = (.5*latent).tanh()
    action[..., POSITIVE.tolist()] = torch.sigmoid(
        (2.*latent[..., POSITIVE.tolist()] - 5.).clamp(-80., 80.))
    return action


class NumpyPolicy:
    """Loads the exported actor with NumPy only. The callable accepts an env obs."""

    def __init__(self, arrays):
        if int(arrays["format"]) != FORMAT:
            raise ValueError("Unsupported L2 policy format")
        self.mean = np.asarray(arrays["obs_mean"])
        self.var = np.asarray(arrays["obs_var"])
        self.layers = tuple((np.asarray(arrays[f"w{i}"], dtype=np.float32),
                             np.asarray(arrays[f"b{i}"], dtype=np.float32)) for i in range(3))
        sizes = ((64, OBS_DIM), (64, 64), (ACT_DIM, 64))
        if (self.mean.shape != (OBS_DIM,) or self.var.shape != (OBS_DIM,)
                or not np.isfinite(self.mean).all() or not np.isfinite(self.var).all()
                or np.any(self.var < 0)
                or any(w.shape != shape or b.shape != (shape[0],)
                       or not np.isfinite(w).all() or not np.isfinite(b).all()
                       for (w, b), shape in zip(self.layers, sizes))):
            raise ValueError("Invalid policy or observation normalization arrays")

    def __call__(self, obs, info=None):
        x = normalize(obs, self.mean, self.var)
        for index, (weight, bias) in enumerate(self.layers):
            x = x @ weight.T + bias
            if index < 2:
                x = np.tanh(x)
        return bounded_action(x)

    __name__ = "l2_numpy_policy"


def actor_arrays(actor, rms):
    arrays = dict(format=np.array(FORMAT), obs_mean=rms.mean.copy(), obs_var=rms.var.copy(),
                  obs_count=np.array(rms.count))
    for i, layer in enumerate(actor.actor[::2]):
        arrays[f"w{i}"] = layer.weight.detach().cpu().numpy().copy()
        arrays[f"b{i}"] = layer.bias.detach().cpu().numpy().copy()
    return arrays


def check_npz(path):
    with np.load(path, allow_pickle=False) as arrays:
        policy = NumpyPolicy(arrays)
        actual = policy(arrays["probe_obs"])
        expected = arrays["probe_actions"]
        if actual.shape != expected.shape or actual.ndim != 2 or not len(actual):
            raise RuntimeError("Invalid NumPy parity fixture")
        error = float(np.max(np.abs(actual - expected)))
    if not error < 1e-6:
        raise RuntimeError(f"NumPy/Torch action parity error {error:.3g}")
    return dict(passed=True, probe_observations=len(actual), max_abs_error=error)


def export_actor(torch, actor, rms, observations, path):
    arrays = actor_arrays(actor, rms)
    fixture_rng = np.random.default_rng(382)
    synthetic = rms.mean + np.sqrt(rms.var + 1e-8)*fixture_rng.normal(size=(16, OBS_DIM))
    obs = np.concatenate((observations, synthetic)).astype(np.float32)
    with torch.inference_mode():
        actions = torch_action(torch, actor.actor(torch.from_numpy(rms(obs)))).numpy()
    temporary = path.with_suffix(".npz.tmp")
    with temporary.open("wb") as handle:
        np.savez_compressed(handle, **arrays, probe_obs=obs, probe_actions=actions)
    result = check_npz(temporary)
    os.replace(temporary, path)
    return result


def course(rng, progress):
    support = .75 - .30*progress
    warned = .15 + .20*progress
    draw = rng.random()
    if draw < support:
        return {"task": "support"}
    if draw < support + warned:
        options = {"task": "withdrawal", "warning_lead_s": .7}
        if rng.random() < .25:
            options["withdrawal_time_s"] = 1.5
        return options
    if rng.random() < .5:
        return dict(task="disturbance", velocity_scale=float(rng.uniform(1., 1.25 + .75*progress)),
                    pulse_y_n=0.)
    return dict(task="disturbance", velocity_scale=1.,
                pulse_y_n=float(rng.choice((-1., 1.))*rng.uniform(35., 85.+65.*progress)),
                pulse_time_s=float(rng.uniform(.7, 1.25)), pulse_duration_s=.08)


def rollout_worker(connection, seed, progress):
    for name in THREAD_LIMITS:
        os.environ[name] = "1"
    rng = np.random.default_rng(seed)
    try:
        env = WindowLedgeEnv()
        options = course(rng, progress)
        obs, _ = env.reset(seed=int(rng.integers(2**31)), options=options)
        connection.send(("ok", obs))
        while True:
            request = connection.recv()
            if request is None:
                break
            action, progress = request
            post, reward, terminated, truncated, _ = env.step(action)
            obs = post
            ended = options["task"] if terminated or truncated else None
            if ended:
                options = course(rng, progress)
                obs, _ = env.reset(seed=int(rng.integers(2**31)), options=options)
            connection.send(("ok", (obs, post, reward, terminated, truncated, ended)))
    except EOFError:
        pass
    except Exception:
        connection.send(("error", traceback.format_exc()))
    finally:
        connection.close()


class RolloutPool:
    def __init__(self, count, seed, progress):
        self.count = count
        self.items = []
        self.context = mp.get_context("spawn")
        self.seeds = np.random.SeedSequence(seed).generate_state(count)
        self.progress = progress

    def __enter__(self):
        try:
            for seed in self.seeds:
                parent, child = self.context.Pipe()
                process = self.context.Process(target=rollout_worker,
                                               args=(child, int(seed), self.progress))
                process.start()
                child.close()
                self.items.append((parent, process))
            self.obs = np.stack([self.receive(connection) for connection, _ in self.items])
            return self
        except BaseException:
            self.__exit__(None, None, None)
            raise

    @staticmethod
    def receive(connection):
        if not connection.poll(60):
            raise TimeoutError("Physics worker did not respond within 60 seconds")
        status, value = connection.recv()
        if status == "error":
            raise RuntimeError(value)
        return value

    def step(self, actions, progress):
        active = self.items[:len(actions)]
        for action, (connection, _) in zip(actions, active):
            connection.send((action, progress))
        return [self.receive(connection) for connection, _ in active]

    def __exit__(self, *_):
        for connection, process in self.items:
            if process.is_alive():
                try:
                    connection.send(None)
                except OSError:
                    pass
            connection.close()
        for _, process in self.items:
            process.join(timeout=3)
            if process.is_alive():
                process.terminate()
                process.join(timeout=3)
            process.close()


def collect(torch, actor, rms, pool, steps, progress):
    n = pool.count
    time_steps = math.ceil(steps/n)
    buffers = {name: np.zeros((time_steps, n), dtype=np.float32) for name in
               ("reward", "value", "next_value", "logp", "terminated", "ended")}
    valid = np.zeros((time_steps, n), dtype=bool)
    raw = np.zeros((time_steps, n, OBS_DIM), dtype=np.float32)
    obs = np.empty_like(raw)
    latents = np.zeros((time_steps, n, ACT_DIM), dtype=np.float32)
    episodes = {}
    for t in range(time_steps):
        size = min(n, steps - t*n)
        active = slice(size)
        valid[t, active] = True
        raw[t, active] = pool.obs[active]
        obs[t, active] = rms(pool.obs[active])
        tensor = torch.from_numpy(obs[t, active])
        with torch.inference_mode():
            dist = actor.distribution(tensor)
            latent = dist.sample()
            latents[t, active] = latent.numpy()
            buffers["value"][t, active] = actor.values(tensor).numpy()
            buffers["logp"][t, active] = dist.log_prob(latent).sum(-1).numpy()
        result = pool.step(bounded_action(latent.numpy()), progress)
        next_obs, post, reward, terminated, truncated, ended = zip(*result)
        pool.obs[active] = next_obs
        with torch.inference_mode():
            buffers["next_value"][t, active] = actor.values(torch.from_numpy(rms(post))).numpy()
        buffers["reward"][t, active] = reward
        buffers["terminated"][t, active] = terminated
        buffers["ended"][t, active] = np.logical_or(terminated, truncated)
        for task in ended:
            if task:
                episodes[task] = episodes.get(task, 0) + 1
    advantage = np.zeros_like(buffers["value"])
    carry = np.zeros(n, dtype=np.float32)
    for t in reversed(range(time_steps)):
        delta = (buffers["reward"][t] + .99*buffers["next_value"][t]*(1.-buffers["terminated"][t])
                 - buffers["value"][t])
        carry = np.where(valid[t], delta + .99*.95*(1.-buffers["ended"][t])*carry, 0.)
        advantage[t] = carry
    returns = (advantage + buffers["value"])[valid]
    return (obs[valid], latents[valid], buffers["logp"][valid], advantage[valid], returns,
            raw[valid], float(buffers["reward"][valid].mean()), episodes)


def update(torch, model, optimizer, batch, device, rng, epochs, minibatch):
    obs, latent, old_logp, advantage, returns = batch
    advantage = (advantage - advantage.mean()) / max(float(advantage.std()), 1e-8)
    arrays = [torch.from_numpy(value).to(device) for value in (obs, latent, old_logp, advantage, returns)]
    losses = []
    for _ in range(epochs):
        order = rng.permutation(len(obs))
        for offset in range(0, len(order), minibatch):
            index = torch.as_tensor(order[offset:offset+minibatch], device=device)
            s, a, old, adv, ret = [value[index] for value in arrays]
            dist = model.distribution(s)
            ratio = (dist.log_prob(a).sum(-1) - old).exp()
            policy_loss = -torch.minimum(ratio*adv, ratio.clamp(.8, 1.2)*adv).mean()
            value_loss = (model.values(s) - ret).square().mean()
            entropy = dist.entropy().sum(-1).mean()
            loss = policy_loss + .5*value_loss - .001*entropy
            if not torch.isfinite(loss):
                raise FloatingPointError("Non-finite PPO loss")
            optimizer.zero_grad(set_to_none=True)
            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), .5, error_if_nonfinite=True)
            optimizer.step()
            losses.append(float(loss.detach()))
    return float(np.mean(losses))


def evaluate_one(job):
    arrays, group, point, seed, options = job
    env = WindowLedgeEnv(diagnostics=True)
    result = run_episode(env, point, seed=seed, policy=NumpyPolicy(arrays), options=options)
    result["eval_group"] = group
    return result


def evaluate(arrays, points, workers):
    jobs = [(arrays, "support", point, seed, {"task": "support"})
            for point in points for seed in (101, 211)]
    for group, lead in (("warned_withdrawal", .7), ("surprise_withdrawal", 0.)):
        jobs.extend((arrays, group, (0, 0), seed,
                     dict(task="withdrawal", withdrawal_time_s=1.5, warning_lead_s=lead))
                    for seed in (101, 211))
    jobs.extend((arrays, "disturbance_2x", (0, 0), seed,
                 dict(task="disturbance", velocity_scale=2., pulse_y_n=0.))
                for seed in (101, 211))
    if workers == 1:
        cases = list(map(evaluate_one, jobs))
    else:
        with ProcessPoolExecutor(max_workers=workers, mp_context=mp.get_context("spawn")) as pool:
            cases = list(pool.map(evaluate_one, jobs))
    groups = ("support", "warned_withdrawal", "disturbance_2x", "surprise_withdrawal")
    rates, scores = {}, {}
    for group in groups:
        selected = [case for case in cases if case["eval_group"] == group]
        rates[group] = float(np.mean([case["episode_pass"] for case in selected]))
        scores[group] = float(np.mean([case["score"] for case in selected]))
    rank = [float(np.mean([rates[key] for key in groups[:3]])),
            float(np.mean([scores[key] for key in groups[:3]]))]
    return dict(hard_rates=rates, hard_scores=scores, best_rank=rank, cases=cases,
                reward=float(np.mean([c["total_reward"] / c["steps"] for c in cases])))


def append_metrics(path, record):
    with path.open("a", encoding="utf-8", newline="\n") as handle:
        handle.write(json.dumps(record, separators=(",", ":"), allow_nan=False) + "\n")
    print(json.dumps({key: val for key, val in record.items() if key != "cases"}), flush=True)


def save_checkpoint(torch, path, state):
    temporary = path.with_suffix(".pt.tmp")
    torch.save(state, temporary)
    os.replace(temporary, path)


def train(args):
    # Only the parent trainer imports torch. Spawned physics/evaluation workers
    # stay CPU-only and load NumPy and MuJoCo.
    import torch

    torch.set_num_threads(1)
    torch.set_num_interop_threads(1)
    device = torch.device("cuda" if args.device == "auto" and torch.cuda.is_available()
                          else "cpu" if args.device == "auto" else args.device)
    if device.type == "cuda" and not torch.cuda.is_available():
        raise RuntimeError("CUDA requested but unavailable")
    torch.manual_seed(args.seed)
    generator = np.random.default_rng(args.seed)
    model = build_model(torch).to(device)
    actor = build_model(torch).eval()
    optimizer = torch.optim.Adam(model.parameters(), lr=args.lr, eps=1e-5)
    rms = RunningMeanStd()
    directory = args.checkpoint_dir
    directory.mkdir(parents=True, exist_ok=True)
    latest = directory / "latest.pt"
    metrics = directory / "metrics.jsonl"
    steps = updates = last_eval = 0
    best = [-1., -1.]
    if latest.exists():
        if not args.resume:
            raise FileExistsError(f"Use --resume to continue {latest}")
        saved = torch.load(latest, map_location="cpu", weights_only=True)
        if saved["format"] != FORMAT or saved["run"] != RUN or saved["seed"] != args.seed:
            raise ValueError("Checkpoint is incompatible with this run or seed")
        model.load_state_dict(saved["model"])
        optimizer.load_state_dict(saved["optimizer"])
        rms.mean = saved["obs_mean"].numpy().copy()
        rms.var = saved["obs_var"].numpy().copy()
        rms.count = saved["obs_count"]
        steps, updates, last_eval = saved["steps"], saved["updates"], saved["last_eval"]
        best = saved["best_rank"]
        generator.bit_generator.state = saved["numpy_rng"]
        torch.set_rng_state(saved["torch_rng"])
        if device.type == "cuda" and saved["cuda_rng"] is not None:
            torch.cuda.set_rng_state(saved["cuda_rng"])
        print(f"Resumed {RUN} at {steps} policy steps on {device}", flush=True)
    if steps >= args.total_steps:
        print(f"{RUN} already reached {steps} policy steps", flush=True)
        return

    def state():
        return dict(format=FORMAT, run=RUN, seed=args.seed, model=model.state_dict(),
                    optimizer=optimizer.state_dict(), obs_mean=torch.from_numpy(rms.mean.copy()),
                    obs_var=torch.from_numpy(rms.var.copy()), obs_count=rms.count,
                    steps=steps, updates=updates, last_eval=last_eval, best_rank=best,
                    numpy_rng=generator.bit_generator.state, torch_rng=torch.get_rng_state(),
                    cuda_rng=torch.cuda.get_rng_state() if device.type == "cuda" else None)

    points = tuple(WindowLedgeEnv().references)
    next_eval = (last_eval//args.eval_every + 1)*args.eval_every
    worker_seed = [args.seed, steps]
    with RolloutPool(args.num_envs, worker_seed, min(1., steps/args.curriculum_steps)) as pool:
        if steps == 0:
            rms.update(pool.obs)
        while steps < args.total_steps:
            actor.load_state_dict(model.state_dict())
            progress = min(1., steps/args.curriculum_steps)
            size = min(args.rollout_steps*args.num_envs, args.total_steps-steps,
                       max(1, next_eval-steps))
            batch = collect(torch, actor, rms, pool, size, progress)
            loss = update(torch, model, optimizer, batch[:5], device, generator,
                          args.epochs, args.minibatch)
            rms.update(batch[5])
            steps += size
            updates += 1
            append_metrics(metrics, dict(kind="train", run=RUN, steps=steps, updates=updates,
                                         reward=batch[6], loss=loss, episodes=batch[7], device=str(device)))
            if steps >= next_eval or steps == args.total_steps:
                actor.load_state_dict(model.state_dict())
                score = evaluate(actor_arrays(actor, rms), points, args.eval_workers)
                last_eval = steps
                if tuple(score["best_rank"]) > tuple(best):
                    best = score["best_rank"]
                    score["numpy_parity"] = export_actor(torch, actor, rms, pool.obs,
                                                         directory / "best_policy.npz")
                    save_checkpoint(torch, directory / "best_policy.pt", state())
                append_metrics(metrics, dict(kind="eval", run=RUN, steps=steps, **score))
                next_eval = (steps//args.eval_every + 1)*args.eval_every
            save_checkpoint(torch, latest, state())


def available_cpus():
    if hasattr(os, "sched_getaffinity"):
        return len(os.sched_getaffinity(0))
    return getattr(os, "process_cpu_count", os.cpu_count)() or 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    offline = parser.add_mutually_exclusive_group()
    offline.add_argument("--check-npz", type=Path, help="Check exported parity fixtures without importing torch")
    offline.add_argument("--evaluate-npz", type=Path, help="Run all hard-gate episodes with a NumPy actor")
    parser.add_argument("--checkpoint-dir", type=Path)
    parser.add_argument("--resume", action="store_true")
    parser.add_argument("--total-steps", type=int, default=1_000_000)
    parser.add_argument("--curriculum-steps", type=int, default=1_000_000)
    parser.add_argument("--num-envs", type=int, default=available_cpus())
    parser.add_argument("--eval-workers", type=int, default=4)
    parser.add_argument("--eval-every", type=int, default=25_000)
    parser.add_argument("--rollout-steps", type=int, default=256, help="Policy steps per worker per update")
    parser.add_argument("--epochs", type=int, default=4)
    parser.add_argument("--minibatch", type=int, default=256)
    parser.add_argument("--lr", type=float, default=3e-4)
    parser.add_argument("--seed", type=int, default=101)
    parser.add_argument("--device", choices=("auto", "cpu", "cuda"), default="auto")
    args = parser.parse_args()
    if args.check_npz:
        print(json.dumps(check_npz(args.check_npz)))
        return
    if args.evaluate_npz:
        if args.eval_workers < 1:
            parser.error("--eval-workers must be positive")
        check_npz(args.evaluate_npz)
        with np.load(args.evaluate_npz, allow_pickle=False) as archive:
            arrays = {key: archive[key] for key in
                      ("format", "obs_mean", "obs_var", "w0", "b0", "w1", "b1", "w2", "b2")}
        print(json.dumps(evaluate(arrays, tuple(WindowLedgeEnv().references), args.eval_workers),
                         indent=2, allow_nan=False))
        return
    if args.checkpoint_dir is None:
        parser.error("Training requires --checkpoint-dir")
    if min(args.total_steps, args.curriculum_steps, args.num_envs, args.eval_workers,
           args.eval_every, args.rollout_steps, args.epochs, args.minibatch) < 1:
        parser.error("Step counts, worker counts, epochs and minibatch size must be positive")
    if not math.isfinite(args.lr) or args.lr <= 0 or args.seed < 0:
        parser.error("Learning rate must be positive and seed must be nonnegative")
    train(args)


if __name__ == "__main__":
    main()

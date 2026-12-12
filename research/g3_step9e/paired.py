"""Step 9D multi-seed lateral retest of student + Step9C checkpoints."""
from __future__ import annotations

from natural import cadence
import json
import sys
from pathlib import Path

import torch

import mjlab.tasks  # noqa: F401
from mjlab.rl import RslRlVecEnvWrapper
from mjlab.tasks.velocity.config.fuxuan_g3.phase_gait import phase_state, sole_heights

from _g3_student_common import BASE, DEVICE, build_runner, configure, make_env

OUT = Path(sys.argv[1])
OUT.mkdir(exist_ok=False)
CASES = {
    "standstill": (0, 32, (0.0, 0.0, 0.0)),
    "forward_030": (32, 40, (0.30, 0.0, 0.0)),
    "right_020": (40, 48, (0.0, -0.20, 0.0)),
    "turn_p040": (48, 56, (0.0, 0.0, 0.40)),
    "turn_n040": (56, 64, (0.0, 0.0, -0.40)),
}
CK = Path("/mnt/e/codex-formal-l2/step9c_astra_90m/checkpoints")
MODELS = {Path(a).stem: Path(a) for a in sys.argv[2:]}
assert MODELS and len(MODELS)==len(sys.argv)-2
SEEDS = (42, 43, 44)


def metrics(x, c):
    good = x[:, :, 7].eq(0).int().cumprod(0).bool()
    duration = good.sum(0)
    fell = duration < 500
    survival = (duration + fell.long()) * 0.02
    vel = (x[:, :, :3] * good[:, :, None]).sum(0) / duration.clamp_min(1)[:, None]
    contacts = x[:, :, 3:5] >= 15
    sw = ((~contacts[:-1]) & contacts[1:] & good[1:, :, None]).sum(0).float()
    z = torch.nanquantile(x[:, :, 5:7].masked_fill(~good[:, :, None], torch.nan), 0.95, dim=0).nan_to_num()
    sym = sw.amin(1) / sw.amax(1).clamp_min(1)
    moving = any(c)
    bad = fell | (survival < 9.9)
    if not moving:
        bad |= (vel.abs() >= torch.tensor([0.03, 0.03, 0.05])).any(1)
    flags = {"DRIFT_FAIL": bad, "ASYM_FAIL": moving & (sym < 0.7),
             "SHUFFLE_FAIL": moving & (z.amin(1) < 0.03)}
    axis = max(range(3), key=lambda j: abs(c[j]))
    flags["TRACK_FAIL"] = (vel[:, axis] / c[axis] < 0.60) if moving else torch.zeros_like(fell)
    return dict(cmd=c, n=len(fell), survived=int((~fell).sum()),
                survival_min=float(survival.min()), vx=float(vel[:, 0].mean()),
                vy=float(vel[:, 1].mean()), yaw=float(vel[:, 2].mean()),
                L_sw=round(float(sw[:, 0].mean())), R_sw=round(float(sw[:, 1].mean())),
                L_z95=float(z[:, 0].mean()), R_z95=float(z[:, 1].mean()),
                symmetry=float(sym.mean()),
                gates=[k for k, v in flags.items() if v.any()],
                fail_counts={k: int(v.sum()) for k, v in flags.items()})


def main():
    cfg = configure(n=64, training=False, rel_standing=0.0)
    cfg.commands["twist"].rel_world_envs = 0.0
    raw = make_env(cfg)
    env = RslRlVecEnvWrapper(raw)
    state0 = torch.load(next(iter(MODELS.values())), map_location=DEVICE, weights_only=True)
    runner = build_runner(env, state0["actor_state_dict"])
    policy = runner.get_inference_policy(device=DEVICE)
    target = torch.zeros(64, 3, device=DEVICE)

    def run(seed, stop=False, reverse=False):
        raw.reset(seed=seed)
        buf = raw.command_manager.get_command("twist")
        target.zero_()
        if not stop:
            for a, b, c in CASES.values():
                target[a:b] = torch.tensor(c, device=DEVICE)
        if reverse:
            target[48:64,2].neg_()
        rows = []
        obs = None
        with torch.no_grad():
            for i in range(500):
                if stop:
                    if i == 100:
                        target[32:40, 0] = 0.30
                        target[40:48, 1] = -0.20
                        obs = None
                    if i == 300:
                        target.zero_()
                        obs = None
                if obs is None:
                    buf.copy_(target)
                    raw.observation_manager.compute(update_history=True)
                    obs = env.get_observations()
                    if i in (0, 100, 300):
                        torch.testing.assert_close(obs["actor"][:, -5:-2], target)
                if i == 0:
                    sim = raw.sim.data
                    init = [v.clone() for v in (sim.qpos, sim.qvel, raw._phase0, obs["actor"][:, :-5])]
                cadence(raw,buf)
                obs, _, done, _ = env.step(policy(obs))
                d = raw.scene["robot"].data
                rows.append(torch.cat([
                    d.root_link_lin_vel_b[:, :2], d.root_link_ang_vel_b[:, 2:3],
                    raw.scene["feet_ground_contact"].data.force.norm(dim=-1),
                    sole_heights(raw), done.float().reshape(-1, 1)], 1))
        out = torch.stack(rows).cpu()
        assert torch.isfinite(out).all()
        return out, init

    report = {}
    for name, path in MODELS.items():
        st = torch.load(path, map_location=DEVICE, weights_only=True)
        policy.load_state_dict(st["actor_state_dict"], strict=True)
        per_seed = {}
        for seed in SEEDS:
            x, initial = run(seed)
            rev, other = run(seed, reverse=True)
            for a,b in zip(initial,other):
                torch.testing.assert_close(a,b,rtol=0,atol=1e-6)
            both = torch.cat([x[:,:56],rev[:,56:],x[:,56:],rev[:,48:56]],1)
            x = both
            s = run(seed, stop=True)[0][:, :48]
            alive = ~s[:, :, 7].bool().any(0)
            last = s[-100:, :, :3].abs().mean(0)
            stopped = alive & (last < torch.tensor([0.03, 0.03, 0.05])).all(1)
            moved = s[100:300, :, :2].norm(dim=-1).mean(0) > 0.05
            per_seed[str(seed)] = {
                "cases": {k: metrics(x[:, a:b], c) for k, (a, b, c) in CASES.items()},
                "start_stop_alive": int(alive.sum()),
                "start_stop_stopped": int(stopped.sum()),
                "moved_envs": int(moved[32:].sum()),
                "moved_stopped": int(stopped[32:][moved[32:]].sum()),
                "moved_total": int(moved[32:].sum()),
            }
            for key,a,b in (("turn_p040",48,64),("turn_n040",64,80)):
                per_seed[str(seed)]["cases"][key] = metrics(x[:,a:b], CASES[key][2])
            tp = per_seed[str(seed)]["cases"]["turn_p040"]["yaw"]
            tn = per_seed[str(seed)]["cases"]["turn_n040"]["yaw"]
            per_seed[str(seed)]["bias"] = (tp + tn) / 2
            per_seed[str(seed)]["gain"] = (tp - tn) / 0.8
            print(f"{name} seed {seed} bias {per_seed[str(seed)]['bias']:+.3f} gain {per_seed[str(seed)]['gain']:+.3f}", flush=True)
        report[name] = per_seed
        print(f"[done] {name}", flush=True)
    (OUT / "MULTISEED.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    # compact table
    print("model seed | stand vx vy yaw | fwd vx | right vy | t+ t- | bias gain | stop moved | sym | gates")
    for name, seeds in report.items():
        for seed, r in seeds.items():
            c = r["cases"]
            g = sorted({x for v in c.values() for x in v["gates"]})
            print(f"{name} {seed} | {c['standstill']['vx']:+.3f} {c['standstill']['vy']:+.3f} {c['standstill']['yaw']:+.3f} | "
                  f"{c['forward_030']['vx']:+.3f} | {c['right_020']['vy']:+.3f} | "
                  f"{c['turn_p040']['yaw']:+.3f} {c['turn_n040']['yaw']:+.3f} | "
                  f"{r['bias']:+.3f} {r['gain']:+.3f} | {r['moved_stopped']}/{r['moved_total']} | "
                  f"{min(c['forward_030']['symmetry'], c['right_020']['symmetry']):.2f} | {','.join(g) or 'PASS'}")
    env.close()


if __name__ == "__main__":
    main()

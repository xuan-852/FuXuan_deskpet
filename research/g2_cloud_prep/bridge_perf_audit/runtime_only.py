"""Runtime-only path with per-frame safety and an untimed parity audit."""
import argparse
from collections import defaultdict
from contextlib import ExitStack
import cProfile
from dataclasses import replace
import json
from time import perf_counter_ns, process_time_ns
from unittest.mock import patch

from profile_non_qp import HERE, baseline, policy_input, setup, profile_rows
from benchmark import distribution, mj, np, physics, protections, tasks
from qp_active_set import CertifiedActiveSet
from qp_realtime import adapter_controller
from runtime_policy import write_action
from runtime_inputs import runtime_inputs


def strip_telemetry(code):
    a = code.index("                    achieved = wrench_map_f")
    b = code.index("                    mode = ", a)
    code = code[:a] + code[b:]
    a = code.index("                solver_diagnostics.update(")
    b = code.index("                solver_success =", a)
    code = code[:a] + code[b:]
    a = code.index("        touchdown_telemetry['right_foot_touchdown']")
    b = code.index("    applied = np.clip", a)
    code = code[:a] + code[b:]
    a = code.index("    return dict(input_generation")
    code = code[:a] + """
    return applied / config.gear, applied, solver_success, fallback_reason
"""
    for side, variable in (("right_leg", "_right_mask"), ("left_arm", "_left_mask")):
        code = code.replace(f"np.isin(dof, snapshot.{side}_driven_dofs)", variable)
    return "\n".join(line for line in code.splitlines() if "_samples[" not in line) + "\n"


class ContactKernel:
    """Read measured normals and slip from the same solved contact points."""
    def __init__(self, env):
        self.model, self.rig = env.model, env.rig
        self.geom_bodies = self.model.geom_bodyid
        self.bodies = set(env.bodies)
        self.jacobian = np.empty((3, self.model.nv))
        self.surface_jacobian = np.empty_like(self.jacobian)
        self.wrench = np.empty(6)
        geoms = [(geom, self.rig.floor, 0 if side == "L" else 1)
                 for geom, side in self.rig.foot_side.items()]
        hand = self.model.body("L_Hand").geomadr[0]
        assert hand == self.rig.hand
        geoms.append((hand, self.rig.pad, 2))
        self.pairs = {}
        for robot, surface, channel in geoms:
            self.pairs[robot, surface] = channel, int(self.geom_bodies[robot]), int(self.geom_bodies[surface])
            self.pairs[surface, robot] = self.pairs[robot, surface]
        self.eye = np.eye(3)
        self.loads = [0., 0., 0.]
        self.slips = [None, None, None]

    def measure(self, data, policy_observation=False):
        self.loads[:] = (0., 0., 0.)
        self.slips[:] = (None, None, None)
        other = 0.
        for index in range(data.ncon):
            contact = data.contact[index]
            if contact.efc_address < 0:
                continue
            a, b = map(int, contact.geom)
            match = self.pairs.get((a, b))
            if match is None and (policy_observation or
                                  (int(self.geom_bodies[a]) in self.bodies) ==
                                  (int(self.geom_bodies[b]) in self.bodies)):
                continue
            mj.mj_contactForce(self.model, data, index, self.wrench)
            normal = max(0., float(self.wrench[0]))
            if match is None:
                other = max(other, normal)
                continue
            slot, body, surface = match
            self.loads[slot] += normal
            axes = contact.frame.reshape(3, 3)
            if policy_observation:
                if not np.allclose(axes @ axes.T, self.eye, atol=1.e-6):
                    raise RuntimeError("Nonorthogonal contact frame")
                if np.linalg.norm(self.wrench[1:3]) > float(contact.friction[0])*normal + 1.e-6:
                    raise RuntimeError("Solved friction bound violated")
            if normal > 1.:
                mj.mj_jac(self.model, data, self.jacobian, None, contact.pos, body)
                if surface:
                    mj.mj_jac(self.model, data, self.surface_jacobian, None, contact.pos, surface)
                    self.jacobian[:] -= self.surface_jacobian
                slip = float(np.linalg.norm(axes[1:] @ self.jacobian @ data.qvel))
                self.slips[slot] = slip if self.slips[slot] is None else max(self.slips[slot], slip)
        return self.loads, self.slips, other

    def policy_sample(self, model, data, rig):
        if model is not self.model or rig is not self.rig:
            raise ValueError("Runtime fixture unexpectedly changed")
        loads, slip, _ = self.measure(data, policy_observation=True)
        return dict(left_n=loads[0], right_n=loads[1], hand_n=loads[2],
                    left_slip=slip[0], right_slip=slip[1], hand_slip=slip[2])


class RuntimeLoop:
    def __init__(self, env):
        self.env = env
        self.contacts = ContactKernel(env)
        if env.config.enable_palm_null:
            raise ValueError("Runtime fixture requires the sealed no-palm-null controller profile")
        self.observe = runtime_inputs()
        self.allocator = CertifiedActiveSet()
        self.control = adapter_controller(self.allocator, defaultdict(list), vector=True, transform=strip_telemetry)
        dofs = env.rig.dof
        for label, side, joints in (
            ("_right_mask", "R", ("Hip", "Knee", "Ankle", "Toe")),
            ("_left_mask", "L", ("Thorax", "Shoulder", "Elbow", "Wrist", "Hand")),
        ):
            selected = [int(env.model.joint(f"{side}_{joint}_{axis}").dofadr[0])
                        for joint in joints for axis in "xyz"]
            self.control.__globals__[label] = np.isin(dofs, selected)
        self.pelvis = env.model.body("Pelvis").id
        self.head = env.model.body("Head").id
        self.qp_failures = 0
        self.accepted_tail = 0
        self.minimum = float("inf")
        self.slip_peak = self.torque_peak = 0.
        self.fallen = False

    def frame(self, data, config, frame, expected=None):
        env = self.env
        mj.mj_forward(env.model, data)
        snapshot, _ = self.observe(env.model, data, env.rig, env.bodies, "runtime",
                                   compact=True, need_palm_null=config.enable_palm_null)
        if config.swing_targets:
            config = replace(config, swing_torque=physics.swing_torque(env.model, data, env.rig, config, snapshot))
        ctrl, torque, success, reason = self.control(snapshot, config, "B", compact=True, feet_only=env._withdrawn)
        data.ctrl[:] = ctrl
        mj.mj_forward(env.model, data)
        measured = data.qfrc_actuator[env.rig.dof]
        peak = float(np.max(np.abs(measured)))
        if not np.isfinite(peak) or peak > 95. or np.any(data.qfrc_actuator[:6]):
            raise RuntimeError(f"Actuator hard constraint violated at frame {frame}")
        if not np.all(np.abs(measured - torque) <= 1.e-7 + 1.e-5*np.abs(torque)):
            raise RuntimeError(f"Actuator torque mismatch at frame {frame}")
        if not success:
            self.qp_failures += 1

        loads, slips, extra = self.contacts.measure(data)
        up = float(data.xmat[self.pelvis, 8])
        root_speed = float(np.linalg.norm(data.qvel[:3]))
        self.fallen = bool(up < .5 or data.xpos[self.head, 2] < .72)
        self.torque_peak = max(self.torque_peak, peak)
        self.minimum = min(self.minimum, *loads[:2])
        for slip in slips[:2]:
            if slip is not None:
                self.slip_peak = max(self.slip_peak, slip)
        qualified = (success and up >= .93 and root_speed <= .23 and extra <= 1.
                     and min(loads[:2]) >= 25. and all(s is not None and s <= .05 for s in slips[:2]))
        if env._withdrawn:
            qualified = qualified and not self.fallen and loads[2] < 1.
        else:
            qualified = qualified and loads[2] >= 25. and slips[2] is not None and slips[2] <= .05
        if frame >= 1000:
            self.accepted_tail += bool(qualified)
        if expected is not None:
            keys = ("L_foot", "R_foot", "L_palm")
            for i, key in enumerate(keys):
                assert abs(loads[i] - expected["normal_n"][key]) < 1.e-8, (frame, key, loads[i])
                previous_slip = expected["slip_mps"][key]
                assert (slips[i] is None and previous_slip is None or
                        slips[i] is not None and previous_slip is not None and
                        abs(slips[i] - previous_slip) < 1.e-10)
            assert bool(qualified) == (tasks.recovery_ok(expected) if env._withdrawn else expected["qualified"])
            assert bool(success) == expected["qp_success"] and self.fallen == expected["fallen"]
            assert reason == expected["qp_failure"] and abs(peak - expected["peak_tau"]) < 1.e-8

    def episode(self, obs, policy, oracle=None):
        env = self.env
        action = np.zeros(41)
        frames = decisions = 0
        with ExitStack() as stack:
            stack.enter_context(patch.object(physics.ab, "sample", self.contacts.policy_sample))
            start, cpu_start = perf_counter_ns(), process_time_ns()
            for _ in range(150):
                write_action(action, policy(obs))
                previous = env._prev_action
                delta = action - previous
                for substep in range(10):
                    config = env._targets(previous + ((substep+1)/10)*delta)
                    self.frame(env.data, config, frames, oracle[0][frames] if oracle else None)
                    mj.mj_step(env.model, env.data)
                    frames += 1
                    env._index += 1
                    if self.fallen:
                        break
                env._prev_action = action.copy()
                obs = env._observation()
                if oracle:
                    np.testing.assert_array_equal(obs, oracle[1][decisions])
                decisions += 1
                if self.fallen:
                    break
            if not self.fallen:
                self.frame(env.probe, config, frames, oracle[0][frames] if oracle else None)
            wall = (perf_counter_ns()-start)/1.e9
            cpu = (process_time_ns()-cpu_start)/1.e9
        return dict(wall_s=wall, cpu_s=cpu, rtf=wall/3., physics_steps=frames, policy_steps=decisions,
                    qp_failures=self.qp_failures, tail_pass=self.accepted_tail, peak_tau_nm=self.torque_peak,
                    min_foot_n=self.minimum, peak_foot_slip_mm_s=1000.*self.slip_peak,
                    passed=frames == 1500 and not self.fallen and self.qp_failures == 0 and self.accepted_tail == 501
                    and self.minimum >= 25. and self.slip_peak <= .05 and self.torque_peak <= 95.)


def profile_remaining():
    before = protections()
    policy = policy_input()
    out = {}
    for label, independent in (("palm_support", False), ("feet_only", True)):
        # 1) Fine stage timing (disjoint)
        env, obs = setup(independent)
        loop = RuntimeLoop(env)
        timers = defaultdict(list)

        def timed(fn, key):
            def call(*args, **kwargs):
                t0 = perf_counter_ns()
                try:
                    return fn(*args, **kwargs)
                finally:
                    timers[key].append(perf_counter_ns() - t0)
            return call

        loop.observe = timed(loop.observe, "runtime_observe")
        loop.control = timed(loop.control, "runtime_control")
        orig_measure = loop.contacts.measure
        orig_targets = env._targets
        orig_obs = env._observation
        orig_step = mj.mj_step
        orig_forward = mj.mj_forward
        in_policy_obs = False

        def timed_measure(*args, **kwargs):
            t0 = perf_counter_ns()
            try:
                return orig_measure(*args, **kwargs)
            finally:
                if not in_policy_obs:
                    timers["post_contact_measure"].append(perf_counter_ns() - t0)

        loop.contacts.measure = timed_measure

        def timed_policy_obs():
            nonlocal in_policy_obs
            in_policy_obs = True
            t0 = perf_counter_ns()
            try:
                return orig_obs()
            finally:
                timers["policy_observation"].append(perf_counter_ns() - t0)
                in_policy_obs = False

        def timed_forward(model, data):
            t0 = perf_counter_ns()
            try:
                return orig_forward(model, data)
            finally:
                if not in_policy_obs:
                    timers["mj_forward_runtime"].append(perf_counter_ns() - t0)

        def timed_policy(x):
            t0 = perf_counter_ns()
            try:
                return policy(x)
            finally:
                timers["numpy_policy"].append(perf_counter_ns() - t0)

        with ExitStack() as stack:
            stack.enter_context(patch.object(env, "_targets", timed(orig_targets, "action_targets")))
            stack.enter_context(patch.object(env, "_observation", timed_policy_obs))
            stack.enter_context(patch.object(mj, "mj_step", timed(orig_step, "mj_step")))
            stack.enter_context(patch.object(mj, "mj_forward", timed_forward))
            timed_res = loop.episode(obs, timed_policy)
        assert timed_res["passed"]
        disjoint_keys = (
            "runtime_observe", "runtime_control", "post_contact_measure",
            "action_targets", "policy_observation", "numpy_policy",
            "mj_forward_runtime", "mj_step",
        )
        stages = {k: distribution(v) for k, v in timers.items()}
        stages["wall_remainder_s"] = timed_res["wall_s"] - sum(stages[k]["total_s"] for k in disjoint_keys)

        # 2) cProfile Top 40 self-time on un-instrumented RuntimeLoop
        env2, obs2 = setup(independent)
        loop2 = RuntimeLoop(env2)
        prof = cProfile.Profile()
        prof.enable()
        prof_res = loop2.episode(obs2, policy)
        prof.disable()
        assert prof_res["passed"]

        out[label] = dict(
            timed=timed_res,
            stages=stages,
            profiled=dict(
                wall_s=prof_res["wall_s"],
                cpu_s=prof_res["cpu_s"],
                rtf=prof_res["rtf"],
                allocator_status=dict(loop2.allocator.status),
                top_self_time=profile_rows(prof, limit=40),
            ),
        )
        print(label, f"timed_wall={timed_res['wall_s']:.3f}s rtf={timed_res['rtf']:.3f}",
              [(r["name"], round(r["self_s"], 3)) for r in out[label]["profiled"]["top_self_time"][:10]],
              flush=True)
    assert protections() == before
    out["protected"] = before
    (HERE / "runtime_remaining_profile.json").write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--profile-remaining", action="store_true")
    args = parser.parse_args()
    if args.profile_remaining:
        profile_remaining()
        return

    before = protections()
    policy = policy_input()
    result = {}
    for label, independent in (("palm_support", False), ("feet_only", True)):
        full_runs, runtime_runs = [], []
        for cycle in range(3):
            if cycle % 2:
                env, obs = setup(independent)
                runtime_runs.append(RuntimeLoop(env).episode(obs, policy))
            full, old_rows, old_obs = baseline(*setup(independent), policy)
            full_runs.append(full)
            if not cycle % 2:
                env, obs = setup(independent)
                runtime_runs.append(RuntimeLoop(env).episode(obs, policy))
        env, obs = setup(independent)
        checked = RuntimeLoop(env).episode(obs, policy, oracle=(old_rows, old_obs))
        assert checked["passed"] and all(run["passed"] for run in runtime_runs)
        result[label] = dict(full_runs=full_runs, runtime_runs=runtime_runs,
                             full_rtf_median=float(np.median([run["rtf"] for run in full_runs])),
                             runtime_rtf_median=float(np.median([run["rtf"] for run in runtime_runs])),
                             exact_policy_observations=150, matched_physics_frames=1501)
        print(label, result[label], flush=True)
    assert protections() == before
    result["protected"] = before
    (HERE / "runtime_only.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()

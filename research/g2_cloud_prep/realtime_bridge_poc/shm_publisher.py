"""500 Hz runtime_fast.py -> 60 Hz SharedMemory real-time pose publisher."""
import argparse
import ctypes
import json
import os
from pathlib import Path
import sys
import time
from time import process_time

HERE = Path(__file__).resolve().parent
PREP = HERE.parent
AUDIT_DIR = PREP / "bridge_perf_audit"
sys.path[:0] = [str(AUDIT_DIR), str(PREP), str(PREP / "arm_action_expansion")]

# Import benchmark first so single-thread numerical env & Below Normal priority are enforced.
from benchmark import mj, np, physics, protections
from profile_non_qp import setup
from runtime_fast import FastRuntimeLoop
from runtime_policy import load_policy, write_action

from protocol import (
    CANONICAL_JOINT_COUNT,
    CANONICAL_JOINT_NAMES,
    SLOT_FLAG_EOF,
    SLOT_FLAG_FALLEN,
    SLOT_FLAG_FEET_ONLY,
    SLOT_FLAG_QP_OK,
    SLOT_FLAG_SAFETY_OK,
    SLOT_FLAG_VALID,
    SharedMemoryPoseWriter,
    compute_schema_hash,
    qpc_frequency,
    qpc_now,
)


def _enable_winmm_1ms():
    """Request 1 ms Windows timer granularity during 1x real-time pacing."""
    if os.name == "nt":
        try:
            ctypes.windll.winmm.timeBeginPeriod(1)
            return True
        except Exception:
            return False
    return False


def _disable_winmm_1ms(enabled):
    if enabled and os.name == "nt":
        try:
            ctypes.windll.winmm.timeEndPeriod(1)
        except Exception:
            pass


def _sleep_until_qpc(target_qpc: int, freq: int):
    """Hybrid sleep + short spin to hit exact monotonic QPC target without oversleep."""
    while True:
        rem = target_qpc - qpc_now()
        if rem <= 0:
            return
        rem_s = rem / freq
        if rem_s > 0.002:
            time.sleep(rem_s - 0.0012)
        elif rem_s > 0.00025:
            time.sleep(0)


def verify_joint_schema(model, rig):
    actual_names = []
    for q in rig.qid:
        found = None
        for j in range(model.njnt):
            if int(model.jnt_qposadr[j]) == int(q):
                found = model.joint(j).name
                break
        if found is None:
            raise RuntimeError(f"Unmapped qpos index {q}")
        actual_names.append(found)
    if tuple(actual_names) != CANONICAL_JOINT_NAMES:
        raise RuntimeError(
            f"Joint order mismatch: hash={compute_schema_hash(actual_names):#x}"
        )


def write_render_bind(path, model):
    """Export unit directions from the neutral Plant skeleton for visual retargeting."""
    bind = mj.MjData(model)
    mj.mj_kinematics(model, bind)
    rays = []
    for side, prefix in (("L", "Left"), ("R", "Right")):
        for part, first, second in (
            ("UpperLeg", "Hip", "Knee"), ("LowerLeg", "Knee", "Ankle"),
            ("Foot", "Ankle", "Toe"), ("UpperArm", "Shoulder", "Elbow"),
            ("LowerArm", "Elbow", "Wrist"),
        ):
            delta = bind.body(f"{side}_{second}").xpos - bind.body(f"{side}_{first}").xpos
            x, y, z = delta / np.linalg.norm(delta)
            rays.append(dict(bone=prefix + part, direction=dict(x=-y, y=z, z=x)))
    Path(path).write_text(json.dumps(dict(rays=rays)) + "\n", encoding="utf-8")


def run_publisher(args):
    before = protections() if not args.skip_protections else None
    independent = args.case == "feet_only"
    decision_count = round(args.duration_s * 50)
    if decision_count < 150 or abs(decision_count / 50. - args.duration_s) > 1e-9:
        raise ValueError("Duration must be at least 3.0 s and a multiple of 20 ms")
    env, obs = setup(independent)
    verify_joint_schema(env.model, env.rig)
    if args.render_bind_json:
        write_render_bind(args.render_bind_json, env.model)
    policy, policy_dim = load_policy(args.policy_npz)
    if hasattr(policy, "bind"):
        if not independent:
            raise ValueError("Motion showcase requires independent standing")
        from arm41_motion_v1.r2_numpy import desktop_goal, showcase_clip
        model_policy = policy
        policy = model_policy.bind(
            env, showcase_clip,
            goal_at=(lambda t: desktop_goal(model_policy, t+args.desktop_phase_s))
            if args.desktop_phase_s is not None else None)

    loop = FastRuntimeLoop(env)
    writer = SharedMemoryPoseWriter(
        map_name=args.map_name,
        control_epoch=args.epoch,
        joint_count=CANONICAL_JOINT_COUNT,
        feet_only=independent,
    )

    freq = qpc_frequency()
    pub_interval_s = 1.0 / float(args.pub_hz)
    action = np.zeros(41, dtype=np.float64)
    qid = loop.qid
    root = loop.root

    timer_1ms = _enable_winmm_1ms() if args.realtime else False
    published_count = 0
    published_qpc_deltas_ms = []
    last_pub_qpc = None
    epoch_switched = False
    stall_done = False
    crashed = False

    # Signal ready file if orchestrator waits for SHM creation before launching C# consumer.
    if args.ready_file:
        Path(args.ready_file).write_text(
            json.dumps(dict(pid=os.getpid(), map_name=args.map_name, qpc_freq=freq)) + "\n",
            encoding="utf-8",
        )

    # Wait briefly for consumer attach signal if requested.
    if args.start_file:
        deadline = time.perf_counter() + 15.0
        while not Path(args.start_file).exists():
            if time.perf_counter() > deadline:
                raise TimeoutError("Timed out waiting for consumer start signal")
            time.sleep(0.005)

    from contextlib import ExitStack
    from unittest.mock import patch

    frames = 0
    decisions = 0
    next_pub_sim_s = 0.0
    sim_start_qpc = qpc_now()
    wall_start_qpc = sim_start_qpc
    cpu_start = process_time()
    accepted_at_tail_start = 0

    def publish_current(sim_t: float, frame_idx: int, policy_idx: int, eof: bool = False):
        nonlocal published_count, last_pub_qpc
        loads = loop.contacts.loads
        safety_ok = (
            not loop.fallen
            and loop.qp_failures == 0
            and loop.torque_peak <= 95.0
            and min(loads[:2]) >= 25.0
            and loop.slip_peak <= 0.05
        )
        flags = SLOT_FLAG_VALID
        if loop.qp_failures == 0:
            flags |= SLOT_FLAG_QP_OK
        if loop.fallen:
            flags |= SLOT_FLAG_FALLEN
        if independent:
            flags |= SLOT_FLAG_FEET_ONLY
        if safety_ok:
            flags |= SLOT_FLAG_SAFETY_OK
        if eof:
            flags |= SLOT_FLAG_EOF

        data = env.data
        _, qtick = writer.publish(
            sim_time_s=sim_t,
            physics_step=frame_idx,
            policy_step=policy_idx,
            status_flags=flags,
            root_pos=data.qpos[0:3],
            root_quat=data.qpos[3:7],
            com_pos=data.subtree_com[root],
            contact_loads_n=loads,
            joint_qpos=data.qpos[qid],
        )
        published_count += 1
        if last_pub_qpc is not None:
            published_qpc_deltas_ms.append((qtick - last_pub_qpc) * 1000.0 / freq)
        last_pub_qpc = qtick

    try:
        with ExitStack() as stack:
            stack.enter_context(patch.object(physics.ab, "sample", loop.contacts.policy_sample))
            build_target = loop.targets.build
            frame_fn = loop.frame
            mj_step = mj.mj_step
            model = env.model
            data = env.data

            for step_idx in range(decision_count):
                write_action(action, policy(obs))
                previous = env._prev_action
                delta = action - previous

                for substep in range(10):
                    sim_t = frames * 0.002

                    # Fault injection 1: abrupt publisher crash (no EOF, no clean close)
                    if args.crash_at_s is not None and sim_t >= args.crash_at_s:
                        crashed = True
                        if args.summary_json:
                            Path(args.summary_json).write_text(json.dumps(dict(
                                case=args.case, crashed_at_s=sim_t, frames=frames,
                                published_frames=published_count, action_dim=policy_dim,
                                peak_tau_nm=loop.torque_peak, min_foot_n=loop.minimum,
                                peak_foot_slip_mm_s=1000. * loop.slip_peak,
                                qp_failures=loop.qp_failures,
                            ), indent=2) + "\n", encoding="utf-8")
                        os._exit(137)

                    # Fault injection 2: mid-stream stall (freeze publishing for stall_duration_s)
                    if (args.stall_at_s is not None and not stall_done
                            and sim_t >= args.stall_at_s):
                        stall_done = True
                        time.sleep(args.stall_duration_s)
                        # Re-anchor real-time clock after intentional stall so post-stall resumes smoothly
                        sim_start_qpc = qpc_now() - int(sim_t * freq)

                    # Fault injection 3: mid-stream ControlEpoch preemption
                    if (args.bump_epoch_at_s is not None and not epoch_switched
                            and sim_t >= args.bump_epoch_at_s):
                        epoch_switched = True
                        writer.set_control_epoch(args.epoch + 1)

                    if frames == decision_count * 10 - 500:
                        accepted_at_tail_start = loop.accepted_tail
                    tgt = build_target(previous + ((substep + 1) / 10.0) * delta)
                    frame_fn(data, tgt, frames)

                    if sim_t + 1.0e-9 >= next_pub_sim_s:
                        if args.realtime:
                            # Pace transport at uniform 60 Hz despite alternating 8/9-step physics intervals.
                            _sleep_until_qpc(sim_start_qpc + round(next_pub_sim_s * freq), freq)
                        publish_current(sim_t, frames, decisions, eof=False)
                        next_pub_sim_s += pub_interval_s

                    mj_step(model, data)
                    frames += 1
                    env._index += 1
                    if loop.fallen:
                        break

                env._prev_action = action.copy()
                obs = env._observation()
                decisions += 1
                if loop.fallen:
                    break

            if not loop.fallen:
                frame_fn(env.probe, tgt, frames)
                if args.realtime:
                    _sleep_until_qpc(sim_start_qpc + round(args.duration_s * freq), freq)
                publish_current(args.duration_s, frames, decisions, eof=not args.no_eof)
                if not args.no_eof:
                    writer.mark_clean_stop()
    finally:
        wall_s = (qpc_now() - sim_start_qpc) / freq
        elapsed_s = (qpc_now() - wall_start_qpc) / freq
        cpu_s = process_time() - cpu_start
        _disable_winmm_1ms(timer_1ms)
        if not crashed and args.hold_after_s > 0:
            time.sleep(args.hold_after_s)
        writer.close()

    if before is not None:
        assert protections() == before

    summary = dict(
        case=args.case,
        map_name=args.map_name,
        epoch_initial=args.epoch,
        epoch_final=writer.control_epoch,
        realtime_paced=args.realtime,
        desktop_phase_s=args.desktop_phase_s,
        pub_hz_target=args.pub_hz,
        wall_s=wall_s,
        elapsed_s=elapsed_s,
        cpu_s=cpu_s,
        physics_steps=frames,
        policy_steps=decisions,
        published_frames=published_count,
        action_dim=policy_dim,
        pub_interval_mean_ms=float(np.mean(published_qpc_deltas_ms)) if published_qpc_deltas_ms else None,
        pub_interval_p99_ms=float(np.quantile(published_qpc_deltas_ms, 0.99)) if published_qpc_deltas_ms else None,
        qp_failures=loop.qp_failures,
        tail_pass=loop.accepted_tail - accepted_at_tail_start,
        peak_tau_nm=loop.torque_peak,
        min_foot_n=loop.minimum,
        peak_foot_slip_mm_s=1000.0 * loop.slip_peak,
        passed=bool(
            frames == decision_count * 10 and not loop.fallen and loop.qp_failures == 0
            and loop.accepted_tail - accepted_at_tail_start == 501 and loop.minimum >= 25.0
            and loop.slip_peak <= 0.05 and loop.torque_peak <= 95.0
        ),
    )
    if args.summary_json:
        Path(args.summary_json).write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(summary, ensure_ascii=False), flush=True)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--map-name", required=True)
    p.add_argument("--case", choices=("palm_support", "feet_only"), default="palm_support")
    p.add_argument("--epoch", type=int, default=1)
    p.add_argument("--pub-hz", type=float, default=60.0)
    p.add_argument("--duration-s", type=float, default=3.0)
    p.add_argument("--desktop-phase-s", type=float, help="Use desktop goal crossfade and start at this timeline phase")
    p.add_argument("--realtime", action="store_true")
    p.add_argument("--policy-npz", default=None)
    p.add_argument("--ready-file", default=None)
    p.add_argument("--render-bind-json", default=None)
    p.add_argument("--start-file", default=None)
    p.add_argument("--summary-json", default=None)
    p.add_argument("--crash-at-s", type=float, default=None)
    p.add_argument("--stall-at-s", type=float, default=None)
    p.add_argument("--stall-duration-s", type=float, default=0.45)
    p.add_argument("--bump-epoch-at-s", type=float, default=None)
    p.add_argument("--hold-after-s", type=float, default=0.35)
    p.add_argument("--no-eof", action="store_true")
    p.add_argument("--skip-protections", action="store_true")
    run_publisher(p.parse_args())


if __name__ == "__main__":
    main()

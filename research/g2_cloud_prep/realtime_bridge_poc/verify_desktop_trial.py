"""Run the isolated native overlay and verify its transport, physiology, and compositor."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import subprocess
import sys

HERE = Path(__file__).resolve().parent
PREP = HERE.parent
sys.path[:0] = [str(PREP / "bridge_perf_audit")]

from benchmark import np
from arm41_motion_v1.r2_numpy import MotionR2Policy, desktop_goal, showcase_clip
from profile_non_qp import setup
from runtime_fast import FastRuntimeLoop


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def pid_gone(pid):
    result = subprocess.run(["tasklist","/NH","/FI",f"PID eq {pid}"],capture_output=True,check=True,
                            creationflags=subprocess.CREATE_NO_WINDOW)
    return str(pid).encode() not in result.stdout


def check_live_shutdown(exe, weights, out):
    out.mkdir()
    # The capture time is beyond shutdown, so this test creates no image.
    command=[str(exe),"-force-d3d11","-screen-fullscreen","0","-logFile",str(out/"player.log"),
             "--desktop","--tuned","--backend-python",sys.executable,"--backend-script",
             str(HERE/"shm_publisher.py"),"--backend-policy",str(weights),"--out-json",str(out/"player.json"),
             "--evidence",str(out),"--duration-s","8","--capture-times","60"]
    subprocess.run(command,check=True,timeout=30,creationflags=subprocess.BELOW_NORMAL_PRIORITY_CLASS)
    player=read(out/"player.json")
    return (player["final_state"]=="Live" and len(player["backend_pids"])==1
            and not player["backend_exit_codes"] and pid_gone(player["backend_pids"][0]))


def transition_report(policy):
    report = {}
    for switch in (12., 24.):
        t = switch + np.arange(-15, 15)*.02
        raw = [policy.target(*showcase_clip(x)) for x in t]
        smooth = [desktop_goal(policy,x) for x in t]
        def jumps(r):
            return np.rad2deg(np.arccos(np.clip((np.array(r[1:])*r[:-1]).sum(axis=-1),-1,1))).max(axis=-1)
        before, after = jumps(raw), jumps(smooth)
        report[str(int(switch))] = dict(
            switch_frame_deg_before=float(before[14]), switch_frame_deg_after=float(after[14]),
            crossfade_window_peak_deg=float(max(after[14:27])),
        )
    return report


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    out = args.output.resolve()
    out.mkdir(parents=True,exist_ok=False)
    weights=PREP/"arm41_motion_v1/r2_eval_9000/r2_update15_arm41.npz"
    expected="d35a935f74baeebb6cf37c4b84eb2602d96f97cb8ac08f252094180e5a7544f2"
    assert sha256(weights.read_bytes()).hexdigest()==expected
    plant=PREP/"cloud_env/assets/smpl_humanoid.xml"
    plant_sha="5876184a2a9d3266d50587e5ed2f043d4395e18ef0b81c026edc5c640c6edfc3"
    assert sha256(plant.read_bytes()).hexdigest()==plant_sha
    policy=MotionR2Policy(weights)
    timings=[]
    for clip in range(3):
        env, obs=setup(True)
        run=FastRuntimeLoop(env).episode(obs,policy.bind(env,showcase_clip,
            goal_at=lambda t:desktop_goal(policy,t+12.*clip)))
        timings.append(run)
        if not run["passed"]:
            raise RuntimeError(f"Crossfade fast preflight failed on clip {clip}")
    (out/"fast_preflight.json").write_text(json.dumps(timings,indent=2),encoding="utf-8")
    exe=HERE/"unity_probe/build/FuXuanArm41Render.exe"
    command=["powershell.exe","-NoProfile","-STA","-ExecutionPolicy","Bypass","-File",
             str(HERE/"capture_desktop_trial.ps1"),"-Player",
             str(exe),"-Python",sys.executable,
             "-Publisher",str(HERE/"shm_publisher.py"),"-Policy",str(weights),"-Evidence",str(out)]
    with (out/"capture.log").open("w",encoding="utf-8") as log:
        subprocess.run(command,check=True,creationflags=subprocess.CREATE_NO_WINDOW,timeout=80,
                       stdout=log,stderr=subprocess.STDOUT)
    player=read(out/"player.json")
    children=player["backend_pids"]
    # Check the exact owned PIDs after close, without terminating any unrelated processes.
    gone=all(pid_gone(pid) for pid in children)
    first,second=[read(out/f"publisher_{i}.json") for i in (1,2)]
    data_count=first["published_frames"]+second["published_frames"]-1
    loss=100.*(data_count-player["live_new_frames"])/data_count
    compositor=read(out/"compositor.json")
    native_input=read(out/"native-input.json")
    native_placement=read(out/"native-placement.json")
    taskbar=read(out/"placement.json")
    assert sha256(weights.read_bytes()).hexdigest()==expected
    assert sha256(plant.read_bytes()).hexdigest()==plant_sha
    crossfade=transition_report(policy)
    shutdown=check_live_shutdown(exe,weights,out/"live_shutdown")
    checks=dict(
        compositor=player["transparent_borderless"] and all(x["captured"] for x in compositor) and len(compositor)==8,
        thirty_seconds=player["seconds"]>=30.,
        performance=58<=player["fps"]<=63 and 0<=loss<1. and player["pose_latency_ms"]["p99"]<10.,
        restart=len(children)==2 and player["backend_exit_codes"]==[137,0] and gone
            and player["stale_transitions"]==1 and player["eof_transitions"]==1
            and sum(" Live " in x for x in player["events"])==2,
        safety=second["passed"] and first["qp_failures"]==0 and first["peak_tau_nm"]<=95.
            and first["min_foot_n"]>=25. and first["peak_foot_slip_mm_s"]<=50.,
        crossfade=all(r["switch_frame_deg_after"]<=r["switch_frame_deg_before"]+.15 for r in crossfade.values()),
        live_shutdown=shutdown,
        hand_layer=player["finger_bones"]>=20 and player["wrist_limited_max_deg"]<=42.,
        real_mouse=native_input["transparent_click"] and native_input["down"]==native_input["up"]==2
            and native_input["drag_max_px"]>=90,
        taskbar_edge=taskbar["taskbar_edge"] and taskbar["window"]["bottom"]==taskbar["work"]["bottom"],
        visual_edge=all(0 < shot["visual_bottom_gap_px"] <= 24 for shot in compositor),
        window_edge=native_placement["window_edge_ok"],
        geometry=player["negative_monitor_geometry"],
        shared_memory_intact=player["torn_reads"]==0,
    )
    report=dict(checks=checks,player=player,pose_drop_pct=loss,pose_frames=data_count,
                backend_processes_gone=gone,publishers=[first,second],crossfade=crossfade,
                fast_rtf=[r["rtf"] for r in timings],compositor=compositor,weight_sha256=expected,plant_sha256=plant_sha,
                native_input=native_input,native_placement=native_placement,taskbar_placement=taskbar)
    (out/"desktop_report.json").write_text(json.dumps(report,indent=2),encoding="utf-8")
    print(checks,flush=True)
    if not all(checks.values()):
        raise SystemExit("Isolated desktop checks failed")


if __name__=="__main__":
    main()

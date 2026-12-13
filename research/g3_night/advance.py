"""Continuation run with yaw tracking over a short horizon in world coordinates."""
import argparse
import hashlib
import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"g3_step9e"))
import train
import natural
import torch
from mjlab.managers.reward_manager import RewardTermCfg


def course(env):
    cmd = env.command_manager.get_command("twist")
    w, x, y, z = pelvis(env)
    heading = torch.atan2(2*(w*z+x*y), 1-2*(y*y+z*z))
    if not hasattr(env, "_course_prev"):
        env._course_prev = heading
        env._course_error = torch.zeros_like(heading)
        env._course_target = cmd[:,2].clone()
    diff = heading - env._course_prev
    velocity = torch.atan2(diff.sin(), diff.cos()) / env.step_dt
    valid = (env.episode_length_buf > 1) & ((env._course_target-cmd[:,2]).abs()<1e-5)
    err = torch.where(valid, .925*env._course_error+.075*(velocity-cmd[:,2]), 0.)
    env._course_error, env._course_prev, env._course_target = err, heading, cmd[:,2].clone()
    # Saturating cost retains a gradient for slow starts and wrong-direction motion.
    return (0.35+0.65*natural.turning(cmd))*err.square()/(err.square()+.25**2)


def pelvis(env):
    robot = env.scene["robot"]
    if not hasattr(env, "_course_pelvis"):
        env._course_pelvis = list(robot.body_names).index("Pelvis")
    return robot.data.body_link_quat_w[:,env._course_pelvis].unbind(1)


def settle(env):
    robot=env.scene["robot"].data
    cmd=env.command_manager.get_command("twist")
    quiet=cmd.abs().sum(1)<1e-5
    v2=robot.root_link_lin_vel_b[:,:2].square().sum(1)
    w2=robot.root_link_ang_vel_b[:,2].square()
    return quiet.float() * torch.exp(-v2/.004-w2/.01)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("base",type=Path)
    ap.add_argument("digest")
    ap.add_argument("dest",type=Path)
    ap.add_argument("budget",type=int)
    ap.add_argument("profile",choices=["steer","refine","balance"])
    args=ap.parse_args()
    if hashlib.sha256(args.base.read_bytes()).hexdigest()!=args.digest:
        raise ValueError("base hash mismatch")
    weight, posture, kl = {"steer":(3.2,-.95,.035), "refine":(2.4,-1.45,.07),
                           "balance":(2.8,-1.1,.10)}[args.profile]

    braking=args.profile=="balance" and natural.cadence.__name__=="turn_clock"
    if braking:
        train.BASE_KL=.95
        print("turn clock with braking emphasis",flush=True)

    def shape(cfg):
        natural.shape(cfg)
        if braking:
            cfg.rewards["stop_precision"]=RewardTermCfg(func=settle,weight=1.25)
            cfg.rewards["standstill_stable_bonus"].weight=1.1
            cfg.rewards["foot_slip"].weight=-.5
        cfg.rewards["course_error"]=RewardTermCfg(func=course, weight=-weight)
        cfg.rewards["postural_balance"].weight=posture
        cfg.rewards["track_linear_velocity"].weight=2.5
    train.shape=shape
    train.BASE_SHA=args.digest
    train.TURN_KL=kl
    print("base",args.base,args.digest,args.profile,flush=True)
    train.train("formal" if args.budget else "smoke",args.dest,args.base,args.budget)


if __name__=="__main__":
    main()

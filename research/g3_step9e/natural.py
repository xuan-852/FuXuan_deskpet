"""Step9E training rewards and shared inference clock. No joint trajectories."""
import torch
from mjlab.managers.reward_manager import RewardTermCfg
from mjlab.tasks.velocity.config.fuxuan_g3.phase_gait import (
    gait_phase_contact, feet_swing_clearance, sole_heights, PERIOD,
)

def turning(cmd):
    # Blend out conventional walking cues smoothly near pure yaw commands.
    return torch.exp(-cmd[:, :2].square().sum(1) / .12**2) * (cmd[:, 2].abs() / .2).clamp_max(1.)

def cadence(env, cmd):
    # Integrate, never reset the phase on command switches. Preserve reset randomization.
    scale = turning(cmd) * (.14 - .12 * cmd[:, 2].abs().clamp_max(.6))
    env._phase0.sub_(scale*(env.step_dt/PERIOD)).remainder_(1.)

def contact(env):
    factor = turning(env.command_manager.get_command("twist"))
    return gait_phase_contact(env) * (1 - .70*factor)

def clearance(env):
    factor = turning(env.command_manager.get_command("twist"))
    # Walking retains its old cue. Turning uses only a soft cost on excess lift.
    walk = feet_swing_clearance(env)
    high = (sole_heights(env) - .04).clamp_min(0).square().sum(1)
    return (1-factor)*walk - factor*(1-torch.exp(-high/.035**2))

def posture(env):
    robot = env.scene["robot"]
    if not hasattr(env, "_posture_idx"):
        env._posture_idx = [list(robot.body_names).index(i) for i in ("Pelvis","Head","Chest")]
    p,h,c = env._posture_idx
    d = robot.data
    axis = d.body_link_pos_w[:,h] - d.body_link_pos_w[:,p]
    tilt = axis[:,:2].norm(dim=1) / axis.norm(dim=1).clamp_min(.1)
    chest = 2*d.body_link_quat_w[:,c,1:3].norm(dim=1)
    # Deadband allows natural weight shifts. Keep balance recovery feasible via saturation.
    excess = (tilt-.14).clamp_min(0).square() + .5*(chest-.19).clamp_min(0).square()
    return 1-torch.exp(-excess/.20**2)

def yaw(env):
    cmd = env.command_manager.get_command("twist")
    w = env.scene["robot"].data.root_link_ang_vel_b[:,2]
    e = (w-cmd[:,2]).square()
    return .55*torch.exp(-e/.25**2)+.45*torch.exp(-e/.60**2)

def shape(cfg):
    r=cfg.rewards
    r["gait_phase_contact"]=RewardTermCfg(func=contact,weight=1.)
    r["feet_swing_clearance"]=RewardTermCfg(func=clearance,weight=.8)
    r["postural_balance"]=RewardTermCfg(func=posture,weight=-.85)
    r["track_angular_velocity"]=RewardTermCfg(func=yaw,weight=2.6)

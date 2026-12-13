"""Unseen seed. Continuous 60s rollout incl. abrupt reversals, translating turns and stops."""
import json
import sys
from pathlib import Path
import torch
from natural import cadence
from _g3_student_common import (configure, make_env, build_runner, load_student_actor,
                                DEVICE, RslRlVecEnvWrapper, sole_heights)

@torch.no_grad()
def run(ck,dest):
    cfg=configure(n=64,episode_s=64,training=False)
    cfg.commands["twist"].rel_world_envs=0.
    cfg.commands["twist"].resampling_time_range=(70.,70.)
    raw=make_env(cfg)
    env=RslRlVecEnvWrapper(raw)
    try:
        policy=build_runner(env,load_student_actor(ck)).get_inference_policy(device=DEVICE)
        raw.reset(seed=731)
        target=raw.command_manager.get_command("twist")
        signs=torch.where(torch.arange(64,device=DEVICE)%2==0,1.,-1.)
        robot=raw.scene["robot"]
        pelvis,chest=[list(robot.body_names).index(name) for name in ("Pelvis","Chest")]
        report=[]
        alive=torch.ones(64,device=DEVICE,dtype=torch.bool)
        for vx,vy,yaw in [(0,0,0),(.27,0,0),(0,0,0),(0,0,.32),(0,0,-.48),
                          (0,0,0),(0,.16,0),(.21,0,.28),(0,0,0),(0,0,.4),(0,0,-.4),(0,0,0)]:
            target[:,0]=vx
            target[:,1]=vy*signs
            target[:,2]=yaw*signs
            raw.observation_manager.compute(update_history=True)
            obs=env.get_observations()
            torch.testing.assert_close(obs["actor"][:,-5:-2],target)
            buf=[]
            for _ in range(250):
                cadence(raw,target)
                obs,_,done,_=env.step(policy(obs))
                alive &= ~done.flatten().bool()
                d=robot.data
                w,x,y,z=d.body_link_quat_w[:,pelvis].unbind(1)
                a=torch.atan2(2*(w*z+x*y),1-2*(y*y+z*z))
                q=d.body_link_quat_w[:,chest]
                tilt=torch.rad2deg(torch.acos((1-2*q[:,1:3].square().sum(1)).clamp(-1,1)))
                buf.append(torch.cat([d.root_link_lin_vel_b[:,:2],d.root_link_ang_vel_b[:,2:3],
                                      a[:,None],tilt[:,None],sole_heights(raw)],1))
            v=torch.stack(buf).cpu()
            assert torch.isfinite(v).all()
            da=v[51:,:,3]-v[50:-1,:,3]
            rate=torch.atan2(da.sin(),da.cos()).mean(0)*50*signs.cpu()
            r=dict(cmd=[vx,vy,yaw],survived=int(alive.sum()),vx=float(v[50:,:,0].mean()),
                   vy=float((v[50:,:,1]*signs.cpu()).mean()),yaw=float(rate.mean()),
                   chest=float(v[50:,:,4].mean()))
            if not (vx or vy or yaw):
                r["stopped"]=int(((v[-100:,:,:3].abs().mean(0)<torch.tensor([.03,.03,.05])).all(1)&alive.cpu()).sum())
            if yaw:
                r["tracked"]=int(((rate/yaw>=.6)&alive.cpu()).sum())
            if vy or vx:
                axis=v[50:,:,0].mean(0)/vx if vx else v[50:,:,1].mean(0)*signs.cpu()/vy
                r["translated"]=int(((axis>=.6)&alive.cpu()).sum())
            print(r,flush=True)
            report.append(r)
        dest.write_text(json.dumps(report,indent=2,allow_nan=False))
    finally:
        env.close()


if __name__=="__main__":
    run(*map(Path,sys.argv[1:]))

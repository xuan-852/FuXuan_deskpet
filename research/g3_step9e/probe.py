"""64 independent worlds: stationary, translation, opposite turns, start-stop."""
import json, sys, os
from natural import cadence as adjusted_clock
from pathlib import Path
import torch
from _g3_student_common import configure, make_env, build_runner, load_student_actor, DEVICE, RslRlVecEnvWrapper, sole_heights

CASES = {"stand":(0,8), "forward":(8,16), "right":(16,24), "plus":(24,36), "minus":(36,48)}
def roll(path, seed, raw, env, policy, cadence):
    policy.load_state_dict(load_student_actor(path), strict=True)
    raw.reset(seed=seed)
    robot = raw.scene["robot"]
    idx = [list(robot.body_names).index(i) for i in ("Pelvis","Head","Chest","L_Ankle","R_Ankle")]
    cmd = raw.command_manager.get_command("twist")
    target = torch.zeros_like(cmd)
    target[8:16,0] = .30
    target[16:24,1] = -.20
    target[24:36,2] = .4
    target[36:48,2] = -.4
    rows=[]
    for i in range(500):
        if i in (0,100,300):
            if i==100:
                target[48:56,0]=.30
                target[56:64,1]=-.20
            if i==300: target[48:]=0
            cmd.copy_(target)
            raw.observation_manager.compute(update_history=True)
            obs=env.get_observations()
        if cadence: cadence(raw,cmd)
        obs,_,done,_=env.step(policy(obs))
        d=robot.data
        xyz=d.body_link_pos_w[:,idx]
        axis=xyz[:,1]-xyz[:,0]
        lean=torch.rad2deg(torch.atan2(axis[:,:2].norm(dim=1),axis[:,2]))
        q=d.body_link_quat_w[:,idx[2]]
        chest=torch.rad2deg(torch.acos((1-2*q[:,1:3].square().sum(1)).clamp(-1,1)))
        w,x,y,z=d.body_link_quat_w[:,idx[0]].unbind(1)
        yaw=torch.atan2(2*(w*z+x*y),1-2*(y*y+z*z))
        rows.append(torch.cat([d.root_link_lin_vel_b[:,:2],d.root_link_ang_vel_b[:,2:3],
          raw.scene["feet_ground_contact"].data.force.norm(dim=-1),sole_heights(raw),
          done.float().reshape(-1,1),lean[:,None],chest[:,None],yaw[:,None],xyz[:,3:,:2].flatten(1)],1))
    data=torch.stack(rows).cpu()
    assert torch.isfinite(data).all()
    out={}
    for name,(a,b) in CASES.items():
        x=data[:,a:b]
        contact=x[:,:,3:5]>=15
        lifted=torch.zeros_like(contact[0])
        steps=torch.zeros(b-a)
        for height in x[:,:,5:7]:
            steps+=((height>.015)&~lifted).float().sum(1)
            lifted=(lifted|(height>.015))&(height>.006)
        diff=x[1:,:,10]-x[:-1,:,10]
        heading=torch.atan2(diff.sin(),diff.cos()).sum(0)/9.98
        planted=contact[1:]&contact[:-1]
        displacement=x[:,:,11:].reshape(500,b-a,2,2).diff(dim=0).norm(dim=-1)
        slip=displacement[planted].mean()*50 if planted.any() else torch.tensor(0.)
        out[name]=dict(vx=float(x[:,:,0].mean()),vy=float(x[:,:,1].mean()),
          yaw=float(x[:,:,2].mean()),heading=float(heading.mean()),
          steps=float(steps.mean()),clearance_cm=float(torch.quantile(x[:,:,5:7],.95,dim=0).mean()*100),
          lean=float(x[:,:,8].mean()),chest=float(x[:,:,9].mean()),ankle_speed=float(slip),
          falls=int(x[:,:,7].bool().any(0).sum()))
    stop=data[:,48:]
    moved=stop[100:300,:,:2].norm(dim=2).mean(0)>.05
    ok=(stop[-100:,:,:3].abs().mean(0)<torch.tensor([.03,.03,.05])).all(1)
    out.update(moved=int(moved.sum()),stopped=int((moved&ok&~stop[:,:,7].bool().any(0)).sum()),
               falls=int(data[:,:,7].bool().any(0).sum()))
    print(path,seed,json.dumps(out),flush=True)
    return out

@torch.no_grad()
def main():
    cfg=configure(n=64, training=False,rel_standing=0.)
    cfg.commands["twist"].rel_world_envs=0.
    raw=make_env(cfg)
    env=RslRlVecEnvWrapper(raw)
    output=Path(sys.argv[1])
    paths=[Path(x) for x in sys.argv[2:]]
    policy=build_runner(env,load_student_actor(paths[0])).get_inference_policy(device=DEVICE)
    result={}
    try:
        for path in paths:
            for mode in os.getenv("CLOCKS","adjusted").split(","):
                result[str(path)+":"+mode]=roll(path,42,raw,env,policy,adjusted_clock if mode=="adjusted" else None)
            output.write_text(json.dumps(result,indent=2,allow_nan=False))
    finally: env.close()
if __name__=="__main__": main()

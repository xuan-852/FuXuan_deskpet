from natural import cadence
import sys,json,hashlib
from pathlib import Path
import imageio.v2 as io
import torch
from _g3_student_common import configure,make_env,build_runner,load_student_actor,RslRlVecEnvWrapper,sole_heights,DEVICE
cases={'standstill':(0,32,(0.,0.,0.)),'forward_030':(32,40,(.3,0.,0.)),'right':(40,48,(0.,-.2,0.)),'turn_p040':(48,56,(0.,0.,.4)),'turn_n040':(56,64,(0.,0.,-.4))}
ck,out=map(Path,sys.argv[1:])
out.mkdir(parents=True,exist_ok=False)
cfg=configure(n=64)
cfg.commands['twist'].rel_world_envs=0.
cfg.viewer.width,cfg.viewer.height=640,480
raw=make_env(cfg,True)
env=RslRlVecEnvWrapper(raw)
policy=build_runner(env,load_student_actor(ck)).get_inference_policy(device=DEVICE)
assert abs(raw.step_dt-.02)<1e-7
target=torch.zeros(64,3,device=DEVICE)
@torch.no_grad()
def run(name):
    raw.reset(seed=42)
    buf=raw.command_manager.get_command('twist')
    target.zero_()
    if name=='groups':
        for a,b,c in cases.values():target[a:b]=torch.tensor(c,device=DEVICE)
    elif name!='stop':target[:]=torch.tensor(cases[name][2],device=DEVICE)
    video=name not in ('groups','stop')
    writer=io.get_writer(str(out/(name+'.mp4')),fps=12.5,codec='libx264',pixelformat='yuv420p') if video else None
    rows=[]
    try:
        for i in range(500):
            if name=='stop':
                if i==100:target[32:40,0]=.3;target[40:48,1]=-.2
                if i==300:target.zero_()
            buf.copy_(target)
            raw.observation_manager.compute(update_history=True)
            obs=env.get_observations()
            if i in (0,100,300,499):torch.testing.assert_close(obs['actor'][:,-5:-2],target)
            cadence(raw,buf)
            _,_,done,_=env.step(policy(obs))
            if video:
                if i%4==0:writer.append_data(raw.render().copy())
                continue
            d=raw.scene['robot'].data
            rows.append(torch.cat([d.root_link_lin_vel_b[:,:2],d.root_link_ang_vel_b[:,2:3],
                raw.scene['feet_ground_contact'].data.force.norm(dim=-1),sole_heights(raw),done.float().reshape(-1,1)],1))
    finally:
        if writer:writer.close()
    print('evaluated',name)
    if not video:return torch.stack(rows).cpu()

def metrics(x,c):
    good=x[:,:,7].eq(0).int().cumprod(0).bool()
    duration=good.sum(0)
    fell=duration<500
    survival=(duration+fell.long())*.02
    vel=(x[:,:,:3]*good[:,:,None]).sum(0)/duration.clamp_min(1)[:,None]
    contacts=x[:,:,3:5]>=15
    sw=((~contacts[:-1])&contacts[1:]&good[1:,:,None]).sum(0).float()
    z=torch.nanquantile(x[:,:,5:7].masked_fill(~good[:,:,None],torch.nan),.95,dim=0).nan_to_num()
    sym=sw.amin(1)/sw.amax(1).clamp_min(1)
    moving=any(c)
    bad=fell|(survival<9.9)
    if not moving:bad|=(vel.abs()>=torch.tensor([.03,.03,.05])).any(1)
    flags={'DRIFT_FAIL':bad,'ASYM_FAIL':moving&(sym<.7),'SHUFFLE_FAIL':moving&(z.amin(1)<.03)}
    axis=max(range(3),key=lambda j:abs(c[j]))
    flags['TRACK_FAIL']=vel[:,axis]/c[axis]<.60 if moving else torch.zeros_like(fell)
    return dict(cmd=c,n=len(fell),survived=int((~fell).sum()),survival_min=float(survival.min()),
        vx=float(vel[:,0].mean()),vy=float(vel[:,1].mean()),yaw=float(vel[:,2].mean()),
        L_sw=round(float(sw[:,0].mean())),R_sw=round(float(sw[:,1].mean())),L_z95=float(z[:,0].mean()),R_z95=float(z[:,1].mean()),
        symmetry=float(sym.mean()),gates=[k for k,v in flags.items() if v.any()],fail_counts={k:int(v.sum()) for k,v in flags.items()})
try:
    x=run('groups')
    stop=run('stop')[:,:48]
    assert torch.isfinite(x).all() and torch.isfinite(stop).all()
    alive=~stop[:,:,7].bool().any(0)
    ok=alive&(stop[-100:,:,:3].abs().mean(0)<torch.tensor([.03,.03,.05])).all(1)
    report=dict(checkpoint=str(ck),results={k:metrics(x[:,a:b],c) for k,(a,b,c) in cases.items()},
        start_stop_alive=int(alive.sum()),start_stop_stopped=int(ok.sum()),start_stop_total=48,
        moving_subset_stopped=int(ok[32:].sum()),moving_subset_total=16,videos={})
    for k in cases:
        if k=='right':continue
        run(k)
        h=hashlib.sha256()
        with io.get_reader(str(out/(k+'.mp4'))) as reader:
            for n,frame in enumerate(reader,1):h.update(frame.tobytes())
        assert n==125
        report['videos'][k]=h.hexdigest()
    assert len(set(report['videos'].values()))==4
    (out/'EVAL_G3_REPORT.json').write_text(json.dumps(report,indent=2,allow_nan=False))
finally:env.close()

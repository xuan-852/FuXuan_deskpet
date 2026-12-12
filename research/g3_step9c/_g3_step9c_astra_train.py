import copy,hashlib,sys,time,os
from pathlib import Path
from dataclasses import asdict
import torch
from _g3_student_common import configure,STUDENT,make_env,build_runner,RslRlVecEnvWrapper,load_rl_cfg,TASK,DEVICE
smoke=sys.argv[1]=='smoke'
assert sys.argv[1] in ('smoke','formal')
warmup=5 if smoke else 60
dest=Path(sys.argv[2])
deadline=float(sys.argv[3])
assert hashlib.sha256(STUDENT.read_bytes()).hexdigest()=='cf9a53352300a23c589c7bfacafb5a65cf170ad9f4d84511f3a2d7603629bcda'
cfg=configure(n=2048,episode_s=20.,training=True,rel_standing=.25)
cfg.commands['twist'].rel_world_envs=0.
cfg.events['reset_phase'].params['randomize']=True
raw=make_env(cfg)
env=RslRlVecEnvWrapper(raw)
assert raw.num_envs==2048
print('Number of environments |',raw.num_envs)
conf=asdict(load_rl_cfg(TASK))
conf['algorithm'].update(entropy_coef=.001,learning_rate=3e-5,schedule='fixed')
conf['actor']['distribution_cfg']['init_std']=.35
state=torch.load(STUDENT,map_location=DEVICE,weights_only=True)
runner=build_runner(env,state['actor_state_dict'],state['critic_state_dict'],conf)
alg=runner.alg
alg.train_mode()
actor=alg.actor
std=actor.distribution.std_param
with torch.no_grad():std.fill_(.35)
actor.eval().requires_grad_(False)
teacher=copy.deepcopy(actor)
steps=24
def update(joint):
    losses=[]
    try:
        for b in alg.storage.mini_batch_generator(alg.num_mini_batches,alg.num_learning_epochs):
            v=alg.critic(b.observations)
            vc=b.values+(v-b.values).clamp(-alg.clip_param,alg.clip_param)
            loss=alg.value_loss_coef*torch.maximum((v-b.returns).square(),(vc-b.returns).square()).mean()
            if joint:
                actor(b.observations,stochastic_output=True)
                ratio=(actor.get_output_log_prob(b.actions)-b.old_actions_log_prob.flatten()).exp()
                adv=b.advantages.flatten()
                if alg.normalize_advantage_per_mini_batch:
                    adv=(adv-adv.mean())/(adv.std()+1e-8)
                clipped=ratio.clamp(1-alg.clip_param,1+alg.clip_param)
                loss=loss-torch.minimum(ratio*adv,clipped*adv).mean()-alg.entropy_coef*actor.output_entropy.mean()
                with torch.no_grad():ref=teacher(b.observations)
                mu=actor.output_distribution_params[0]
                coef=torch.where(b.observations['actor'][:,-3].abs()<.1,.5,.05)
                # Mean-only Gaussian KL, common reference std, per actuated coordinate.
                kl=(mu[:,:51]-ref[:,:51]).square().mean(1)/(2*.35**2)
                loss=loss+(coef*kl).mean()
            alg.optimizer.zero_grad(set_to_none=True)
            loss.backward()
            for net in (actor,alg.critic):
                torch.nn.utils.clip_grad_norm_(net.parameters(),alg.max_grad_norm,error_if_nonfinite=True)
            alg.optimizer.step()
            with torch.no_grad():std.clamp_(.01,.38)
            losses.append(loss.detach())
        assert len(losses)==alg.num_learning_epochs*alg.num_mini_batches
        assert torch.isfinite(torch.stack(losses)).all()
    finally:
        alg.storage.clear()

def save(i):
    p=dest/f'model_{i}.pt'
    tmp=p.with_suffix('.part')
    torch.save(dict(alg.save(),iter=i,infos={'source':str(STUDENT),'warmup':warmup}),tmp)
    os.replace(tmp,p)
    print('saved',p)

def main():
    obs=env.get_observations()
    cmd=raw.command_manager.get_command('twist')
    torch.testing.assert_close(obs['actor'][:,-5:-2],cmd)
    print('min',cmd.amin(0).tolist(),'max',cmd.amax(0).tolist(),'standing',cmd.eq(0).all(1).float().mean().item(),
          'phi',raw._phase0.min().item(),raw._phase0.max().item())
    assert cmd.unique(dim=0).size(0)>1000 and raw._phase0.unique().numel()>1900
    assert .18<cmd.eq(0).all(1).float().mean()<.32
    start=time.monotonic()
    peak=0.
    i=0
    before=next(alg.critic.parameters()).detach().clone()
    while i<10 if smoke else time.monotonic()<deadline-18:
        i+=1
        t=time.monotonic()
        joint=i>warmup
        if i==warmup+1:
            actor.requires_grad_(True).train()
            actor.obs_normalizer.eval()
        assert alg.storage.step==0
        with torch.inference_mode():
            finite=torch.ones((),device=DEVICE,dtype=torch.bool)
            for _ in range(steps):
                a=alg.act(obs)
                obs,r,d,extras=env.step(a)
                for x in (a,r,obs['actor'],obs['critic']):finite &= torch.isfinite(x).all()
                alg.process_env_step(obs,r,d,extras)
            assert finite and alg.storage.step==steps
            alg.compute_returns(obs)
        update(joint)
        assert alg.storage.step==0
        assert torch.stack([torch.isfinite(p).all() for net in (actor,alg.critic) for p in net.parameters()]).all()
        hi=std.detach().max().item()
        assert hi<=.38
        peak=max(peak,hi)
        if i==warmup:
            assert all(torch.equal(v,teacher.state_dict()[k]) for k,v in actor.state_dict().items())
            assert not torch.equal(before,next(alg.critic.parameters()))
        print('iteration',i,'PPO' if joint else 'critic','sps',round(2048*steps/(time.monotonic()-t)),'std_max',hi,'storage',alg.storage.step)
        if i%200==0:save(i)
    assert i>warmup and not torch.equal(next(actor.mlp.parameters()),next(teacher.mlp.parameters()))
    print('rounds',i,'steps',i*steps*2048,'steps/s',round(i*steps*2048/(time.monotonic()-start)),
          'peak_std',peak,'torch_peak_MiB',round(torch.cuda.max_memory_allocated()/1048576),'overflow=0 NaN=0')
    if i%200:save(i)
    (dest/'latest').write_text(f'model_{i}.pt')
try:main()
finally:env.close()

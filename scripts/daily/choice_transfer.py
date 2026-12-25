"""Offline, paired outcome prediction probe. Requires numpy and ChoiceTransfer.exe.
The binary takes fields only, never outcomes. Times are simulated seconds.
"""
import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import subprocess
import numpy as np

KINDS = ('same', 'layout', 'delay', 'reverse')
N = 1000


def episodes(seed, n, kind):
    # Independently sampled sources. A change that has already reverted on
    # return is a distractor. Old observations are available to both C and D.
    r = np.random.default_rng(seed)
    k = 7 if kind == 'layout' else 4
    shape = (n, k, 13)
    mean_lifetime = np.exp(r.uniform(np.log(.6), np.log(18), (n,k,1)))
    coupling = r.uniform(-.45, .45, (n,k,1))
    own = r.integers(0, 2, shape)
    lifetime = mean_lifetime * np.exp((2*own-1)*coupling + r.normal(0,.85,shape))
    age = r.uniform(.25, 9, shape)
    age[:, :, -1] = (r.uniform(10, 20, (n,k)) if kind == 'delay'
                      else r.integers(0,37,(n,k))*.25)
    # Strength is a noisy correlate of duration. Reverse that relation for an
    # entire new family, including its prior 12 observed events per surface.
    sign = -1 if kind == 'reverse' else 1
    amp = np.clip(.48 + sign*.11*np.log(lifetime/4) + r.normal(0,.20,shape),.05,.91)
    survived = (lifetime > age).astype(float)
    x,y = (r.uniform(-1.4 if k==7 else -.8,1.4 if k==7 else .8,(n,k)),
           r.uniform(-.3,.3,(n,k)))
    state = np.column_stack([r.uniform(0,.6,n),r.integers(0,2,n)])
    # Nearest-context evidence, with two observations of prior weight.
    def delta(a):
        return a[:,:,:-1] - a[:,:, -1:]
    log_age = np.log1p(age)
    sim = np.exp(-abs(delta(log_age))/.8 - abs(delta(amp))/.35 - abs(delta(own))*.6)
    old = survived[:,:,:-1]
    estimate = (1+(sim*old).sum(-1))/(2+sim.sum(-1))
    # Candidate-local, identical observations, no absolute positions, source
    # indices, family flags, seed, future duration or current outcome.
    features = np.stack([log_age[:,:,-1],amp[:,:,-1],own[:,:,-1],
                         old.mean(-1),estimate,sim.sum(-1)/12,
                         (delta(amp)*(old-old.mean(-1,keepdims=True))).mean(-1),
                         (delta(own)*(old-old.mean(-1,keepdims=True))).mean(-1),
                         log_age[:,:,:-1].mean(-1)],-1)
    return features, survived[:,:,-1], age[:,:,-1], state, x, y


def sigmoid(z):
    return 1/(1+np.exp(-np.clip(z,-35,35)))


def fit():
    x,y,*_ = episodes(19037,8000,'same')
    x,y=x.reshape(-1,x.shape[-1]),y.reshape(-1,1)
    mu,sd=x.mean(0),x.std(0)
    x=(x-mu)/sd
    rng=np.random.default_rng(1931)
    w=rng.normal(0,.25,(x.shape[1],16))
    b=np.zeros(16)
    v=rng.normal(0,.25,(16,1))
    a=np.zeros(1)
    for epoch in range(24):
        for ix in rng.permutation(len(y)).reshape(-1,256):
            h=np.tanh(x[ix]@w+b)
            dz=(sigmoid(h@v+a)-y[ix])/len(ix)
            dh=(dz@v.T)*(1-h*h)
            v-=.08*(h.T@dz+.0001*v)
            a-=.08*dz.sum(0)
            w-=.08*(x[ix].T@dh+.0001*w)
            b-=.08*dh.sum(0)
    return mu,sd,w,b,v,a


def predict(x,params):
    mu,sd,w,b,v,a=params
    return sigmoid(np.tanh((x-mu)/sd@w+b)@v+a)[...,0]


def interval(diff):
    ix=np.random.default_rng(1122).integers(len(diff),size=(3000,len(diff)))
    return np.quantile(diff[ix].mean(1),[.025,.975])*100


def evaluate(args,params,kind,seed,balanced=False):
    if balanced:
        # Post-hoc negative control only. Stratification uses truth outside the predictor.
        full=episodes(seed,60000,kind)
        pos=full[1].any(1)
        ids=np.r_[np.flatnonzero(~pos)[:500],np.flatnonzero(pos)[:500]]
        assert len(ids)==N
        x,truth,age,state,u,v=(arr[ids] for arr in full)
        kind='balanced_'+kind
    else:
        x,truth,age,state,u,v=episodes(seed,N,kind)
    amp=x[:,:,1]
    c=x[:,:,4]
    d=predict(x,params)
    # Same decision cost and interface for C,D. A only sees a current pulse.
    # B preserves identity by field and discounts the last cue by elapsed age.
    def bid(p):
        return np.where(p>=.5,.91*p,0)
    fields=np.stack([u,v,amp*(age==0),amp*np.exp(-age/12),bid(c),bid(d)],-1)
    buf=io.StringIO()
    np.savetxt(buf,np.column_stack([state,fields.reshape(N,-1)]),fmt='%.8f')
    proc=subprocess.run([args.mono,args.exe],input=buf.getvalue().encode("ascii"),
                        capture_output=True,check=True,timeout=120)
    picks=np.loadtxt(io.StringIO(proc.stdout.decode("utf-8-sig")),dtype=int)
    assert picks.shape==(N,4) and np.all((picks>=-1)&(picks<truth.shape[1]))
    pos=truth.any(1)
    hits=((picks>=0)&(truth[np.arange(N)[:,None],picks]>0))[pos].astype(int)
    false=(picks[~pos]>=0).astype(int)
    assert len(hits)+len(false)==N and len(false)>0
    np.savez_compressed(args.out/(kind+'.npz'),picks=picks,truth=truth,fields=fields,
                        state=state,rule=c,model=d)
    diff=hits[:,3]-hits[:,2]
    low,high=interval(diff)
    loss=[float(np.mean((p-truth)**2)) for p in (c,d)]
    drift=float((false[:,3]-false[:,2]).mean()*100)
    return dict(positive=len(hits),negative=len(false),hits=hits.sum(0).tolist(),
                false=false.sum(0).tolist(),brier=loss,delta=float(diff.mean()*100),
                ci=[float(low),float(high)],false_delta=drift,
                passed=bool(diff.mean()>=.05 and low>0 and drift<=2))


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('out',type=Path)
    parser.add_argument('mono')
    parser.add_argument('exe')
    args=parser.parse_args()
    if any(args.out.glob('*.npz')) or (args.out/'results.json').exists():
        raise FileExistsError('Use a fresh experiment directory')
    params=fit()
    print('Frozen',hashlib.sha256(b''.join(p.tobytes() for p in params)).hexdigest(),flush=True)
    np.savez(args.out/'model.npz',*params)
    res={}
    for j,kind in enumerate(KINDS):
        res[kind]=evaluate(args,params,kind,77831+1009*j)
        print(kind,res[kind],flush=True)
    (args.out/'results.json').write_text(json.dumps(res,indent=2),encoding='utf8')

    checks={}
    for j,kind in enumerate(KINDS):
        checks[kind]=evaluate(args,params,kind,937111+j,balanced=True)
    (args.out/'check.json').write_text(json.dumps(checks,indent=2),encoding='utf8')


"""H10.1 ABI smoke check. Never scores a scientific claim. Run python -B h10_contract.py [Dot|Grok|Kimi]."""
import sys, json, hashlib, math, copy, random, importlib.util
from pathlib import Path

ROOT = Path(__file__).resolve().parent
ROLES = ('Dot','Grok','Kimi')

def encode(x):
    return json.dumps(x, sort_keys=True, ensure_ascii=False, allow_nan=False, separators=(',', ':')).encode()

def require(ok, why):
    if not ok:
        raise ValueError(why)

def shape(obj, fields):
    require(type(obj) is dict and set(obj)==set(fields.split()), fields)

def unit(x):
    return type(x) in (int,float) and math.isfinite(x) and 0<=x<=1

def receipt(before, action, after, status):
    return dict(before=before, action=action, after=after, status=status)

def request(role, seed):
    r=random.Random(seed)
    names=['x'+str(i) for i in r.sample(range(1000),6)]
    legal=['u'+str(i) for i in r.sample(range(1000),4)]
    obs={k:r.randrange(3) for k in names}
    prev=dict(obs);prev[names[0]]=(obs[names[0]]+1)%3
    if role=='Kimi':
        return dict(state={},seed=seed,event='reset',action=None)
    q=dict(state={},obs=obs,legal=legal,last=receipt(prev,legal[0],obs,'applied'),rng=seed)
    if role=='Dot':
        q['options']=[dict(goal={names[i]:(obs[names[i]]+1)%3},plan=[a],confidence=.5)
                      for i,a in enumerate(legal)]
    return q

def validate(role,q,z):
    shape(z,dict(Dot='state scores rest',Grok='state options',Kimi='state obs legal status')[role])
    require(type(z['state']) is dict and len(encode(z['state']))<=262144,'state')
    if role=='Kimi':
        o=z['obs']; a=z['legal']
        require(type(o) is dict and 4<=len(o)<=12 and all(type(v) is int and v in range(3) for v in o.values()),'obs')
        require(type(a) is list and 2<=len(a)<=8 and len(set(a))==len(a),'legal')
        require(all(type(k) is str and 0<len(k)<=24 for k in list(o)+a),'symbols')
        require(z['status'] in {'reset':['reset'],'interrupt':['cancelled'],'idle':['idle'],
                                'act':['applied','blocked'],'shift':['external']}[q['event']],'status')
    elif role=='Grok':
        require(type(z['options']) is list and len(z['options'])<=8,'options')
        for item in z['options']:
            shape(item,'goal plan confidence')
            g=item['goal'];p=item['plan']
            require(type(g) is dict and g and all(k in q['obs'] and type(v) is int and v in range(3) for k,v in g.items()),'goal')
            require(any(q['obs'][k]!=v for k,v in g.items()),'already true')
            require(type(p) is list and 1<=len(p)<=4 and all(a in q['legal'] for a in p),'plan')
            require(unit(item['confidence']),'confidence')
    else:
        require(type(z['scores']) is list and len(z['scores'])==len(q['options']) and
                all(unit(x) for x in z['scores']) and unit(z['rest']),'scores')

def invoke(fn,role,q):
    before=encode(q)
    z=fn(q)
    require(before==encode(q),'request mutated')
    result=json.loads(encode(z))
    validate(role,q,result)
    return result

def load(role):
    file=ROOT/role/'adapter.py'
    spec=importlib.util.spec_from_file_location('h10_'+role,file)
    mod=importlib.util.module_from_spec(spec)
    sys.modules[spec.name]=mod
    spec.loader.exec_module(mod)
    return mod.run

def smoke(role,fn):
    for seed in (19,73,119):
        q=request(role,seed)
        if role!='Kimi':q['last']=None
        z=invoke(fn,role,q)
        require(z==invoke(fn,role,copy.deepcopy(q)),'nondeterminism')
        if role=='Kimi':
            initial=z
            for ev in ('act','interrupt','shift','idle'):
                action=z['legal'][0] if ev in ('act','interrupt') else None
                q=dict(state=z['state'],seed=seed,event=ev,action=action)
                old=z
                z=invoke(fn,role,q)
                require(set(z['obs'])==set(initial['obs']) and set(z['legal'])==set(initial['legal']),'unstable vocabulary')
                if ev=='interrupt':require(z['obs']==old['obs'],'cancelled write')
        else:
            q=request(role,seed)
            q['state']=z['state']
            z=invoke(fn,role,q)
            if role=='Dot':
                q['options']=[]
                invoke(fn,role,q)

def verify():
    for line in (ROOT/'FREEZE.sha256').read_text(encoding='utf8').splitlines():
        h,name=line.split('  ',1)
        if name.endswith('-START.md') and (len(sys.argv)<2 or name!=sys.argv[1]+'-START.md'):
            continue
        require(hashlib.sha256((ROOT/name).read_bytes()).hexdigest()==h,'drift: '+name)

if __name__=='__main__':
    verify()
    if len(sys.argv)>1:
        role=sys.argv[1]
        require(role in ROLES,'role')
        smoke(role,load(role))
        print(role,'ABI smoke OK only')
    else:
        for role in ROLES:print(role,encode(request(role,19)).decode())
        print('Freeze OK. No agent loaded.')


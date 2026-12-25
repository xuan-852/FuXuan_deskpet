"""H10 development integration only. No holdout scores. Run -B h10_join.py package new_evidence_folder."""
import sys,json,hashlib,datetime,random,runpy,collections,gzip
from pathlib import Path
base,out=map(Path,sys.argv[1:3])
out.mkdir()
now=datetime.datetime.now()
def save(name,data):
    (out/name).write_text(json.dumps(data,ensure_ascii=False,indent=1),encoding='utf8')
save('MANIFEST.json',dict(owner='BlueLake',task='H10 development join',created=now.isoformat(),expires=(now+datetime.timedelta(days=14)).isoformat()))
C=runpy.run_path(str(base/'h10_contract.py'))
roles=['Dot','Grok','Kimi']
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
files=[Path(__file__),base/'h10_contract.py',base/'FREEZE.sha256']
for role in roles:
    sys.argv=['contract',role]
    C['verify']()
    r=base/role
    meta=json.loads((r/'HANDOFF.json').read_bytes())
    assert meta['protocol_sha256']==sha(base/'PUBLIC.md')
    for n,digest in meta['sha256'].items():
        assert (r/n).resolve().is_relative_to(r.resolve()) and sha(r/n)==digest
    files.extend([r/'adapter.py',r/'HANDOFF.json'])
hashes={str(x):sha(x) for x in files}
families=['control','noise','coupled','drift']
runs=[('cold',0,168,'run'),('warm',48,48,'run'),('frozen',48,48,'frozen')]
save('freeze.json',dict(hashes=hashes,seeds=[372,514,819],families=families,runs=runs))
load=C['load']
D,G,K=[load(r).__globals__ for r in roles]
def trial(family,seed,run,raw):
    name,prefix,N,mode=run
    env=K['make'](seed,family)
    ds,gs,last={},{},None
    counts=collections.Counter()
    seen=set()
    for t in range(prefix+N):
        if t%24==0:env,ds,gs,last=json.loads(C['encode']([env,ds,gs,last]))
        rng=random.Random(seed*100000+t)
        q=dict(obs=env['obs'],legal=env['legal'],last=last,rng=rng.randrange(2**30))
        gq=dict(q,state=gs)
        g=G['run'](gq)
        C['validate']('Grok',gq,g)
        gs=g['state']
        dq=dict(q,state=ds,options=g['options'])
        d=D[mode](dq)
        C['validate']('Dot',dq,d)
        ds=d['state']
        top=max(d['scores'],default=-1)
        a=None
        if t<prefix:a=rng.choice(q['legal'])
        elif top>d['rest']:
            best=[o for o,b in zip(g['options'],d['scores']) if b==top]
            a=rng.choice(sorted(best,key=C['encode']))['plan'][0]
        kq=dict(state=env['state'],seed=seed,event='idle' if a is None else 'act',action=a)
        env=K['run'](kq)
        C['validate']('Kimi',kq,env)
        last=C['receipt'](q['obs'],a,env['obs'],env['status'])
        if t>=prefix:
            counts['n']+=1
            counts['empty' if not g['options'] else 'declined' if a is None else 'act']+=1
            if a is not None:
                key=C['encode'](last)
                counts['repeat']+=int(key in seen)
                counts['changed']+=int(q['obs']!=env['obs'])
                seen.add(key)
        raw.write(C['encode']([family,seed,name,t,q,g['options'],d['scores'],d['rest'],last])+b'\n')
    return counts
def main():
    results=[]
    with gzip.open(out/'trace.jsonl.gz','wb') as raw:
        for run in runs:
            c=collections.Counter()
            for fam in families:
                for seed in [372,514,819]:
                    assert all(sha(f)==hashes[str(f)] for f in files)
                    z=trial(fam,seed,run,raw)
                    results.append([run[0],fam,seed,dict(z)])
                    c.update(z)
            print(run[0],c,flush=True)
            save('results.json',results)
if __name__=='__main__':main()
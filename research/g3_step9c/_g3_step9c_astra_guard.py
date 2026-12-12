import os,sys,json,subprocess as sp,time,signal,fcntl
from pathlib import Path
root=Path(__file__).resolve().parent
lock=open('/tmp/fuxuan_g3_step9c_astra.lock','a')
fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
mode=sys.argv[1]
assert mode in ('formal','smoke')
smoke=mode=='smoke'
base=Path(sys.argv[2]) if smoke else root
run=base/('smoke' if smoke else 'step9c_astra_90m')
out=base/'step9c_astra_eval'
ck=run/'checkpoints'
stamp=time.strftime('%Y%m%d_%H%M%S')
for folder in (run,out):
    if folder.exists():folder.rename(folder.with_name(folder.name+'_'+stamp))
ck.mkdir(parents=True)
start=time.monotonic()
limit=start+(220 if smoke else 5100)
hot=mem=temp=0
def monitor():
    global hot,mem,temp
    data=sp.check_output(['nvidia-smi','-i','0','--query-gpu=temperature.gpu,memory.used','--format=csv,noheader,nounits'],timeout=4)
    t,m=map(int,data.strip().split(b','))
    hot=hot+1 if t>=80 else 0
    mem=max(mem,m)
    temp=max(temp,t)
    if hot>=2:raise RuntimeError('GPU >= 80 C twice')
def stop(*args):raise SystemExit(124)
signal.signal(signal.SIGTERM,stop)
def worker(kind,seconds,*args):
    monitor()
    cmd=['timeout','-s','KILL',str(max(1,int(seconds-time.monotonic()))),sys.executable,'-u',str(root/('_g3_step9c_astra_'+kind+'.py')),*args]
    proc=sp.Popen(cmd,start_new_session=True)
    try:
        while proc.poll() is None:
            monitor()
            remaining=seconds-time.monotonic()
            if remaining<=0:raise TimeoutError(kind)
            try:proc.wait(timeout=min(1 if smoke else 4,remaining))
            except sp.TimeoutExpired:pass
        if proc.returncode:raise RuntimeError((kind,proc.returncode))
    finally:
        if proc.poll() is None:
            try:os.killpg(proc.pid,signal.SIGKILL)
            except ProcessLookupError:pass
            proc.wait()
        print(kind,'sampled_peak_MiB',mem,'peak_C',temp)
worker('train',limit,mode,ck,str(limit))
latest=ck/(ck/'latest').read_text()
assert latest.stat().st_size>0 and latest==max(ck.glob('model_*.pt'),key=lambda p:int(p.stem.split('_')[-1]))
if smoke:
    assert latest.name=='model_10.pt'
    print('SMOKE_OK')
else:
    worker('eval',start+5395,latest,out)
    report=json.loads((out/'EVAL_G3_REPORT.json').read_text())
    names={'standstill','forward_030','turn_p040','turn_n040'}
    assert report['checkpoint']==str(latest) and set(report['results'])==names|{'right'}
    assert set(report['videos'])==names and len(set(report['videos'].values()))==4
    assert all((out/(name+'.mp4')).stat().st_size>0 for name in names)
    print('gates',{k:v['gates'] for k,v in report['results'].items()})
    (run/'STEP9C_DONE').write_text(str(latest))
    print('STEP9C_DONE')

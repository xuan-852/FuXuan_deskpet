"""Run from a fresh scratch directory after sourcing env.sh."""
from pathlib import Path
import sys, time, subprocess as sp, signal, json, re, os

root = Path(__file__).resolve().parent
mode = sys.argv[1]
assert mode in ("smoke","formal")
out = Path("smoke_verified" if mode=="smoke" else mode)
out.mkdir(exist_ok=False)
(out/"pid").write_text(str(os.getpid()))
start = time.monotonic()
hot = 0
def stop(*_):
    raise InterruptedError("stop requested")
signal.signal(signal.SIGTERM,stop)
signal.signal(signal.SIGINT,stop)

def monitor():
    global hot
    temp = int(sp.check_output(["nvidia-smi","-i","0","--query-gpu=temperature.gpu","--format=csv,noheader,nounits"],timeout=5))
    with (out/"thermal.log").open("a") as f:
        print(round(time.monotonic()-start),temp,file=f)
    hot = hot+1 if temp >= 80 else 0
    if hot>=2: raise RuntimeError("GPU >=80 twice")
    if (out/"STOP").exists(): stop()

def run(name,limit,*args):
    monitor()
    print(name, time.strftime("%FT%T"),flush=True)
    with (out/(name+".log")).open("x") as log:
        proc=sp.Popen([sys.executable,"-u",str(root/args[0]),*args[1:]],stdout=log,stderr=sp.STDOUT,start_new_session=True)
        try:
            while proc.poll() is None:
                if time.monotonic()-start >= limit: raise TimeoutError(name)
                monitor()
                try: proc.wait(timeout=5)
                except sp.TimeoutExpired: pass
            if proc.returncode: raise RuntimeError((name,proc.returncode))
        finally:
            if proc.poll() is None:
                proc.terminate()
                try: proc.wait(timeout=25)
                except sp.TimeoutExpired:
                    proc.kill()
                    proc.wait()
    for line in (out/(name+".log")).open(errors="replace"):
        if re.search(r"\boverflow\b(?![= ]0\b)|\bnan\b(?![= ]0\b)|traceback",line,re.I):
            raise RuntimeError(line[:220])

def main():
    formal=mode=="formal"
    if formal:
        assert Path("smoke_verified/VERIFIED").exists()
        assert len(json.loads(Path("before/MULTISEED.json").read_text())["model_400"])==3
    ck=out/"checkpoints"
    run("train",5100 if formal else 300,"train.py","--mode",mode,"--dest",ck,"--budget","4650")
    latest=ck/(ck/"latest").read_text().strip()
    assert latest.stat().st_size>0
    flags=["actor_update_verified","critic_update_verified","overflow=0 NaN=0"]
    for line in (out/"train.log").open():
        flags=[s for s in flags if s not in line]
    assert not flags,flags
    if formal:
        assert int(latest.stem.split("_")[-1])>=100
        run("paired",5170,"paired.py",out/"after",latest)
        run("video",5380,"_g3_step9c_astra_eval.py",latest,out/"video")
        report=json.loads((out/"video/EVAL_G3_REPORT.json").read_text())
        assert len(report["videos"])==4
    else:
        assert latest.name=="model_10.pt"
    (out/"VERIFIED").write_text(str(latest))
    print("verified execution",latest,flush=True)
try:
    main()
except BaseException as e:
    (out/"FAILED").write_text(str(e))
    raise

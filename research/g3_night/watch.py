"""Local sequential handoff. All outputs stay in the current scratch directory."""
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import signal
import subprocess as sp
import sys
import time
import shutil

here=Path(__file__).resolve().parent
old=here.parent/"g3_step9e"
sys.path.insert(0,str(old))
from ranking import assess

out=Path("relay")
first=Path("formal")
deadline=dt.datetime(2026,12,13,14,5,tzinfo=dt.timezone(dt.timedelta(hours=8))).timestamp()
hot=0
peak=0


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def save(path,data):
    tmp=path.with_suffix(".part")
    tmp.write_text(json.dumps(data,indent=2,allow_nan=False))
    tmp.replace(path)


def log(*items):
    print(time.strftime("%FT%T"),*items,flush=True)


def halt(*_):
    raise InterruptedError("interrupted")


def check(stage):
    global hot,peak
    if time.time()>=deadline or (out/"STOP").exists():
        raise InterruptedError("deadline or stop")
    if Path("/sys/class/power_supply/AC1/online").read_text().strip()!="1":
        raise InterruptedError("AC offline")
    if shutil.disk_usage(".").free < 5*1024**3:
        raise OSError("storage")
    for trial in range(3):
        try:
            temp=int(sp.check_output(["nvidia-smi","-i","0","--query-gpu=temperature.gpu",
                                      "--format=csv,noheader,nounits"],timeout=3))
            if temp>0:
                break
            log("invalid temperature",temp)
        except (ValueError,sp.SubprocessError) as exc:
            log("telemetry error",repr(exc))
        time.sleep(.5)
    else:
        raise ValueError("GPU telemetry")
    peak=max(peak,temp)
    hot=hot+1 if temp>=80 else 0
    with (out/"thermal.log").open("a") as f:
        print(time.strftime("%FT%T"),stage,temp,file=f)
    if hot>=2 or temp>=83:
        raise InterruptedError("GPU temperature limit")
    return temp


def run(path,limit,script,*args):
    check(path.stem)
    log(path,script.name,*args[:3])
    start=time.monotonic()
    with path.open("x") as f:
        proc=sp.Popen([sys.executable,"-u",script,*args],stdout=f,stderr=sp.STDOUT,start_new_session=True)
        try:
            while proc.poll() is None:
                check(path.stem)
                age=time.monotonic()-start
                if age>limit or time.time()-path.stat().st_mtime>330:
                    raise TimeoutError(str(path))
                try:
                    proc.wait(timeout=5)
                except sp.TimeoutExpired:
                    pass
            if proc.returncode:
                raise RuntimeError((str(path),proc.returncode))
        finally:
            if proc.poll() is None:
                os.killpg(proc.pid,signal.SIGTERM)
                try:
                    proc.wait(timeout=25)
                except sp.TimeoutExpired:
                    os.killpg(proc.pid,signal.SIGKILL)
                    proc.wait()


def stable(row):
    return (not row["falls"] and row["stopped"]==16 and
            abs(row["stand"]["heading"])<.05 and
            abs(row["forward"]["vx"]-.3)<.10 and abs(row["right"]["vy"]+.2)<.08)


def evaluate(path):
    data=json.loads(path.read_text())
    if len(data)!=1:
        raise ValueError("expected one checkpoint")
    seeds=next(iter(data.values()))
    if len(seeds)!=3:
        raise ValueError("seeds")
    failures={}
    for s in seeds.values():
        for k,c in s["cases"].items():
            for g in c["gates"]:
                key=k+"."+g
                failures[key]=failures.get(key,0)+c["fail_counts"][g]
            if c["survived"]!=c["n"]:
                failures["falls"]=failures.get("falls",0)+c["n"]-c["survived"]
        if s["moved_stopped"]!=16 or s["start_stop_stopped"]!=48:
            failures["stop"]=failures.get("stop",0)+1
    return failures


def choice(path,row,paired,baseline):
    issues=evaluate(paired)
    result=assess(row,baseline)
    cost=result["cost"] + .06*sum(issues.values()) + .4*len(result["issues"])
    safe=stable(row) and not any(k in issues for k in ("stop","falls","standstill.DRIFT_FAIL"))
    return dict(path=str(path),sha256=sha(path),cost=cost,safe=safe,
                screen=result,paired=str(paired),failures=issues,metrics=row)


def order(item):
    return (not item["safe"],bool(item["failures"]),bool(item["screen"]["issues"]),item["cost"])


def profile_for(row):
    slow=min(row["plus"]["heading"],-row["minus"]["heading"])
    return "steer" if slow<.28 else "refine" if max(row[k]["chest"] for k in ("plus","minus"))>13 else "balance"


def train(folder,base,budget,profile):
    dest=folder/"checkpoints"
    run(folder/"train.log",budget+240,here/"advance.py",base["path"],base["sha256"],dest,str(budget),profile)
    tags={"actor_update_verified","critic_update_verified","overflow=0 NaN=0"}
    with (folder/"train.log").open() as f:
        for line in f:
            tags={t for t in tags if t not in line}
    if tags:
        raise RuntimeError(str(tags))
    paths=sorted(dest.glob("model_*.pt"),key=lambda p:int(p.stem.split("_")[-1]))
    if not paths or paths[-1].name!=(dest/"latest").read_text().strip():
        raise RuntimeError("checkpoint incomplete")
    return paths


def continue_run():
    baseline=json.loads(Path("clock.json").read_text())["model_1910.pt:original"]
    if (first/"FAILED").read_text().strip()!="stop requested" or (first/"checkpoints/latest").read_text().strip()!="model_1850.pt":
        raise RuntimeError("unexpected predecessor")
    paths=sorted((first/"checkpoints").glob("model_*.pt"),key=lambda p:int(p.stem.split("_")[-1]))
    assert len(paths)==19
    run(out/"screen.log",1050,old/"probe.py",out/"screen.json",*paths)
    data=json.loads((out/"screen.json").read_text())
    def rank(k):
        r=assess(data[k],baseline)
        return (not stable(data[k]),len(r["issues"]),r["cost"])
    path=Path(min(data,key=rank).rsplit(":",1)[0])
    run(out/"paired.log",460,old/"paired.py",out/"after",path)
    history=[choice(path,data[str(path)+":adjusted"],out/"after/MULTISEED.json",baseline)]
    save(out/"history.json",history)
    # Only resume from a stable candidate. Recheck the source with this inference clock.
    if not history[0]["safe"]:
        source=Path("model_1910.pt")
        run(out/"source.log",420,old/"paired.py",out/"source",source)
        row=json.loads(Path("pilot.json").read_text())["model_1910.pt:adjusted"]
        history.append(choice(source,row,out/"source/MULTISEED.json",baseline))
    best=min(history,key=order)
    if not best["safe"]:
        raise RuntimeError("no stable parent")
    smoke=out/"smoke"
    smoke.mkdir()
    trial=train(smoke,best,0,"steer")[-1]
    run(smoke/"probe.log",180,old/"probe.py",smoke/"probe.json",trial)
    if not stable(next(iter(json.loads((smoke/"probe.json").read_text()).values()))):
        raise RuntimeError("smoke regression")
    for i in range(1,6):
        remaining=int(deadline-time.time())
        if remaining<3100:
            break
        budget=min(5100,remaining-1900)
        folder=out/("stage%02d"%i)
        folder.mkdir()
        profile=profile_for(best["metrics"])
        if i>1 and history[-1]["path"]!=best["path"]:
            profile="balance" if profile!="balance" else "refine"
        save(folder/"parent.json",dict(base=best["path"],sha256=best["sha256"],profile=profile,budget=budget))
        paths=train(folder,best,budget,profile)
        # Full rollouts at evenly spaced checkpoints, always including the end.
        sample=paths[1::2]
        if paths[-1] not in sample:
            sample.append(paths[-1])
        run(folder/"screen.log",700,old/"probe.py",folder/"screen.json",*sample)
        rows=json.loads((folder/"screen.json").read_text())
        valid=[k for k,v in rows.items() if stable(v)]
        if not valid:
            log("no stable checkpoint",folder)
            break
        def key(k):
            a=assess(rows[k],baseline)
            return (len(a["issues"]),a["cost"])
        k=min(valid,key=key)
        candidate=Path(k.rsplit(":",1)[0])
        run(folder/"paired.log",460,old/"paired.py",folder/"after",candidate)
        item=choice(candidate,rows[k],folder/"after/MULTISEED.json",baseline)
        history.append(item)
        save(out/"history.json",history)
        best=min(history,key=order)
        log("selected",best["path"],best["failures"])
        if not item["safe"] or (i>=2 and history[-1]["sha256"]==history[-2]["sha256"]):
            break
        if not best["failures"] and not best["screen"]["issues"] and i>=2:
            break
    package=out/"candidate"
    package.mkdir()
    model=package/"policy.pt"
    shutil.copyfile(best["path"],model)
    if sha(model)!=best["sha256"]:
        raise ValueError("copy verification")
    save(package/"manifest.json",dict(best=best,clock="9e-v1",peak_gpu=peak,
         xml=sha(Path("robot_mjwarp.xml")),status="research_only"))
    run(out/"video.log",510,old/"video.py",model,package/"video")
    if len(json.loads((package/"video/EVAL_G3_REPORT.json").read_text())["videos"])!=4:
        raise ValueError("videos")
    save(out/"DONE.json",dict(finished=time.strftime("%FT%T"),peak=peak,checkpoint=best["path"],
                               failures=best["failures"],screen=best["screen"],promoted=False))


def main():
    out.mkdir(exist_ok=False)
    (out/"pid").write_text(str(os.getpid()))
    signal.signal(signal.SIGTERM,halt)
    signal.signal(signal.SIGINT,halt)
    try:
        log("offline recovery",check("start"))
        continue_run()
    except BaseException as e:
        save(out/"FAILED.json",dict(error=repr(e),time=time.strftime("%FT%T"),peak=peak))
        raise


if __name__=="__main__":
    main()

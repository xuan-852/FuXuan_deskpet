"""Bounded post-baseline comparison. Run only after the first relay exits."""
import json
import os
from pathlib import Path
import signal
import time

import watch as w

root=Path("finish")
script=w.here/"stride.py"
native_run=w.run


def load(path):
    return json.loads(path.read_text())


def versioned(version):
    def invoke(path,limit,src,*args):
        native_run(path,limit,script,version,src.name,*args)
    return invoke


def test(item,folder):
    versioned(item["clock"])(folder/"holdout.log",330,w.here/"holdout.py",
                             item["path"],folder/"holdout.json")
    rows=load(folder/"holdout.json")
    assert len(rows)==12
    item["holdout"]=str(folder/"holdout.json")
    item["lost"]=64-rows[-1]["survived"]
    item["missed_stops"]=sum(64-r.get("stopped",64) for r in rows)
    item["missed_tracks"]=sum(64-r.get(k,64) for r in rows for k in ("tracked","translated"))
    w.save(folder/"result.json",item)


def quality(item):
    return (item["lost"],item["missed_stops"],item["missed_tracks"],item["cost"])


def prepare(item,folder):
    import torch
    folder.mkdir()
    src=Path(item["path"])
    if w.sha(src)!=item["sha256"]:
        raise ValueError("source altered")
    saved=torch.load(src,map_location="cpu",weights_only=True)
    path=folder/"policy.pt"
    state=saved["actor_state_dict"]
    if not all(torch.isfinite(t).all() for t in state.values()):
        raise ValueError("nonfinite actor")
    torch.save(dict(actor_state_dict=state,infos=dict(clock=item["clock"],source_sha256=item["sha256"])),path)
    w.save(folder/"manifest.json",dict(candidate=item,actor_sha256=w.sha(path),status="offline_only",
                                       xml_sha256=w.sha(Path("robot_mjwarp.xml"))))
    versioned(item["clock"])(folder/"video.log",540,w.old/"video.py",path,folder/"video")
    report=load(folder/"video/EVAL_G3_REPORT.json")
    assert len(report["videos"])==4
    return path


def compare():
    base=load(Path("clock.json"))["model_1910.pt:original"]
    best=load(Path("relay/candidate/manifest.json"))["best"]
    assert best["safe"] and not best["failures"]
    best["clock"]="9e-v1"
    test(best,root)
    candidates=[best]
    for i,clock in enumerate(("turn-v2","turn-v3","turn-v3"),1):
        remaining=int(w.deadline-time.time())
        if remaining<3300:
            break
        if i==3 and best["clock"]!="turn-v3":
            clock="turn-v2"
        folder=root/("round%d"%i)
        folder.mkdir()
        w.run=versioned(clock)
        budget=min(4600,remaining-2050)
        w.save(folder/"config.json",dict(base=best["path"],clock=clock,budget=budget))
        paths=w.train(folder,best,budget,"refine" if i!=3 else "balance")
        sample=paths[1::2]
        if paths[-1] not in sample:
            sample.append(paths[-1])
        w.run(folder/"screen.log",660,w.old/"probe.py",folder/"screen.json",*sample)
        rows=load(folder/"screen.json")
        valid=[k for k,r in rows.items() if w.stable(r) and not w.assess(r,base)["issues"]]
        if not valid:
            w.log(folder,"no eligible candidate")
            continue
        for j,key in enumerate(sorted(valid,key=lambda k:w.assess(rows[k],base)["cost"])[:2]):
            if w.deadline-time.time()<1520:
                break
            sub=folder/("pick%d"%j)
            sub.mkdir()
            path=Path(key.rsplit(":",1)[0])
            w.run(sub/"paired.log",420,w.old/"paired.py",sub/"after",path)
            item=w.choice(path,rows[key],sub/"after/MULTISEED.json",base)
            item["clock"]=clock
            if item["failures"] or not item["safe"]:
                w.save(sub/"rejected.json",item)
                continue
            test(item,sub)
            candidates.append(item)
            best=min(candidates,key=quality)
            w.log("current winner",best["path"],quality(best))
            break
        w.save(root/"comparison.json",candidates)
    actor=prepare(best,root/"release")
    w.save(root/"DONE.json",dict(actor=str(actor),source=best["path"],peak=w.peak,promoted=False))


if __name__=="__main__":
    w.out=root
    root.mkdir(exist_ok=False)
    (root/"pid").write_text(str(os.getpid()))
    signal.signal(signal.SIGTERM,w.halt)
    signal.signal(signal.SIGINT,w.halt)
    try:
        while not Path("relay/DONE.json").exists():
            if Path("relay/FAILED.json").exists() or time.time()-Path("relay/thermal.log").stat().st_mtime>100:
                raise RuntimeError("predecessor stopped")
            if time.time()>=w.deadline or (root/"STOP").exists():
                raise InterruptedError("standby cancelled")
            time.sleep(10)
        w.check("handoff")
        compare()
    except BaseException as exc:
        w.save(root/"FAILED.json",dict(error=repr(exc),peak=w.peak))
        raise

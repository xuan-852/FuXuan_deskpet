"""Build neutral and walking guides from the shipped calibration in memory."""
import hashlib
import json
from types import SimpleNamespace
from xml.etree import ElementTree


MARKER = ".m17_sample_free"
LICENSE = "8576bac1dc9f045837d8f2d43286f255a85e85200cbc0841afa642ea31b9998a"


def neutral(bundle, run, rig):
    """Return a calibration and four root-relative guide frames, in SOMA conventions."""
    import numpy as np
    from scipy.spatial.transform import Rotation
    from features47 import JOINTS, PARENTS
    from rig47 import _MODEL
    from stance import swing, unit

    if hashlib.sha256((run/"LICENSE.txt").read_bytes()).hexdigest()!=LICENSE:
        raise ValueError("Original calibration license required")
    data=json.loads((run/MARKER).read_text(encoding="ascii"))
    stats=np.asarray(data["median"],float)
    if (data["version"]!=1 or data["source"]!="5e07aef93361ea61edcfef66abf82006" or not 20<=data["actors"]<=35 or
            stats.shape!=(7,) or not np.isfinite(stats).all() or not .115<stats[0]<.38):
        raise ValueError("Invalid neutral statistics")
    # The pinned anatomical model has identity bind axes in forward-left-up.
    # Accumulate the intermediate hinge offsets before selecting physical joints.
    rest={}
    def visit(elem,parent):
        if set(elem.attrib)!= {"name","pos"}:
            raise ValueError("Unexpected skeleton transform")
        name=elem.attrib["name"]
        rest[name]=parent+np.fromstring(elem.attrib["pos"],sep=" ")@_MODEL
        for child in elem.findall("body"):
            visit(child,rest[name])
    visit(ElementTree.parse(bundle/"small/soma.xml").find("worldbody/body"),np.zeros(3))
    with np.load(rig,allow_pickle=False) as raw:
        offsets=raw["capture_offsets"].astype(float)@raw["standard_offsets"].astype(float).swapaxes(-1,-2)
    # The physical rig lacks the seven facial and digit end markers. Give each
    # the parent's transform, as they are not joint outputs of the desktop rig.
    indices=[j if key in rest else PARENTS[j] for j,key in enumerate(JOINTS)]
    p=np.array([rest[JOINTS[k]] for k in indices])
    basis=np.broadcast_to(np.eye(3),(30,3,3)).copy()
    for arm,leg,side in ((11,22,1.),(17,26,-1.)):
        # Fit each arm in its observed flexion plane without encoding a gesture.
        u,v=unit(stats[1:].reshape(2,3)*[side,1.,1.])
        n=unit(np.cross(u,v))
        if np.linalg.norm(n)<.99 or u[1]>=0 or v[1]>=0:
            raise ValueError("Degenerate limb measurements")
        for j,d in ((arm,u),(arm+1,v)):
            # Opposite prefab arm axes, same +Z elbow hinge. Flip both
            # in-plane axes on the right to keep a proper, untwisted frame.
            basis[j]=np.column_stack((side*d,side*np.cross(n,d),n))@offsets[j]
            key=JOINTS[j]
            p[j+1]=p[j]+basis[j]@(rest[JOINTS[j+1]]-rest[key])
        basis[arm+2]=basis[arm+1]
        # Preserve thigh/shin lengths and the neutral bend. Retain level toes.
        ankle=p[leg+2]-p[leg]
        target=ankle.copy()
        target[0]=side*.5*stats[0]-p[leg,0]
        target[1]=-np.sqrt(ankle@ankle-target[0]**2-target[2]**2)
        tilt=swing(ankle[None],target[None])[0]
        basis[leg:leg+2]=tilt
        p[leg+1]=p[leg]+tilt@(p[leg+1]-p[leg])
        p[leg+2:leg+4]+=target-ankle
    p=p[indices]
    basis=basis[indices]
    p[:,1]+=.017-p[[25,29],1].mean()
    # The direct output adapter consumes only named physical joints (not the
    # intermediate hinge links), with its calibration in forward-left-up.
    names=list(rest)
    pos=np.array([rest[k] for k in names])
    rot=np.broadcast_to(np.eye(3),(len(names),3,3)).copy()
    for i,k in enumerate(names):
        if k in JOINTS:
            pos[i],rot[i]=p[JOINTS.index(k)],basis[JOINTS.index(k)]
    world=_MODEL@rot@_MODEL.T
    calibration=pos@_MODEL.T,Rotation.from_matrix(world).as_quat()
    body=SimpleNamespace(names=names,origin=0.,basis=np.eye(2))
    idle=(np.repeat(p[None],8,0),np.repeat((basis@offsets.swapaxes(-1,-2))[None],8,0))
    return body, calibration, idle


def walking_targets(session, idle):
    """Generate moving phase candidates in memory, with no clip or course cache."""
    import numpy as np
    from features47 import encode, decode
    from guard47 import audit

    # Match the desktop walk's reference cadence in source metres (before
    # retargeting). This conditions the phase search, not playback speed.
    from runtime import STAGE_SCALE
    guide_speed = .36 / STAGE_SCALE
    history=tuple(x[:4].copy() for x in idle)
    pieces=[]
    for _ in range(7):
        # 14 tokens yield 49 new samples. Give position, heading and velocity
        # goals only. Unmasked joint targets would force a stop every 49 ticks.
        target=idle[0][:4].copy()
        target[:,:,2]+=history[0][-1,0,2]+guide_speed*(49+np.arange(4)[:,None])/30.
        feed,guide=encode(np.concatenate((history[0],target)),
                          np.concatenate((history[1],idle[1][:4])),tokens=14)
        feed["has_local_poses"][:,4:]=0
        x,tokens=session.run(["pred_global_motions","pred_num_tokens"],feed)
        p,r,c=decode(x,tokens,guide,correct=False)
        if len(p)!=50 or not audit(p,r,c)["passed"]:
            raise ValueError("Unsafe generated phase candidate")
        pieces.append((p[1:],r[1:],c[1:]))
        history=p[-4:],r[-4:]
    # Discard the launch and first adjustment. Only the settled walk provides
    # phase goals. It is never sent to the renderer as an animation clip.
    p,r,c=(np.concatenate(chunks) for chunks in zip(*pieces[1:]))
    if not audit(p,r,c)["passed"] or np.ptp(p[:,24,2]-p[:,28,2])<.30:
        raise ValueError("Unstable or stationary generated phase targets")
    return p,r

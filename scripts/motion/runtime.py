"""Checked SOMA inference for the Windows companion."""
import hashlib
import json
import os
from pathlib import Path
import struct
import sys
import time
from functools import lru_cache


STAGE_SCALE = .811783433
HOLD_JOIN_TICKS = 16


@lru_cache(maxsize=16)
def _hold_system(n):
    """Minimise deviation plus squared acceleration on a 30 Hz prediction.

    Start at the accepted seam, softly matching the incoming velocity.
    Leave the fit's end free: the exact terminal guide is a calibration
    posture and forcing the whole fit towards it raises both shoes.
    """
    curvature = np.diff(np.eye(n), n=2, axis=0)
    entry = np.zeros(n)
    entry[:2] = -1., 1.
    # At 30 Hz, a 0.34 s time constant attenuates renewal ripples while
    # retaining the slower change of support requested by M15Balance.
    weight = (.34 * 30)**4
    system = np.eye(n) + weight*(curvature.T @ curvature + np.outer(entry, entry))
    return system[1:], weight


def settle_hold(p, r, bones):
    """Suppress repetitive excursions inside an uninterrupted hold.

    Fit the entire unplayed trajectory together. Project the rotation
    matrices back to SO(3) and reconstruct children at their true lengths.
    The contact predictions remain unchanged. The usual audit runs next.
    """
    from features47 import PARENTS
    system, weight = _hold_system(len(p))
    samples = np.column_stack((p[:, 0], r.reshape(len(p), -1)))
    rhs = samples[1:] - system[:, :1]*samples[0]
    rhs[0] += weight*(samples[1]-samples[0])
    fit = np.linalg.solve(system[:, 1:], rhs)[:-1]
    # Rejoin the original tail for late renewals without changing its endpoint.
    t = np.arange(1, HOLD_JOIN_TICKS, dtype=float)[:, None] / HOLD_JOIN_TICKS
    tail = fit[-len(t):]
    tail += t*t*(3-2*t)*(samples[-HOLD_JOIN_TICKS:-1]-tail)
    u, _, vh = np.linalg.svd(fit[:, 3:].reshape(r[1:-1].shape), full_matrices=False)
    u[..., -1] *= np.sign(np.linalg.det(u @ vh))[..., None]
    r[1:-1] = u @ vh
    p[1:-1, 0] = fit[:, :3]
    for i, parent in enumerate(PARENTS[1:], 1):
        p[1:-1, i] = p[1:-1, parent] + r[1:-1, parent] @ bones[i-1]


def bootstrap(bundle):
    if struct.calcsize("P") != 8:
        raise RuntimeError("Motion worker must be 64-bit")
    bundle = Path(bundle).resolve(strict=True)
    pins = json.loads(Path(__file__).with_name("pins.json").read_text(encoding="utf8"))
    for name, expected in pins.items():
        path = (bundle / name).resolve(strict=True)
        if not path.is_relative_to(bundle):
            raise ValueError("Path outside motion bundle")
        if path.suffix == ".onnx":
            # The graph loader verifies the full model when creating the session.
            continue
        if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
            raise ValueError("Bundle revision mismatch " + name)
    os.environ.update(OPENBLAS_NUM_THREADS="1", OMP_NUM_THREADS="1", MKL_NUM_THREADS="1")
    sys.path.insert(0, str(bundle / "src"))
    global np, encode, decode, heading, place, audit
    import numpy as np
    from features47 import encode, decode, heading
    from guard47 import audit
    from library47 import place
    return bundle


class SegmentRejected(ValueError):
    """Only a failed motion check permits one independently screened proposal."""

    def __init__(self, report, count):
        super().__init__("unsafe segment " + str(report["reasons"]))
        self.reasons = report["reasons"]
        self.count = count
        self.jump = report["metrics"].get("local_step_deg")
        self.clearance = report["metrics"].get("leg_clearance_m")


def join_hold(p, r, contacts, bones, overlap):
    """Ease an unchanged idle renewal into the new prediction before audit.

    Both predictions share frame 0. Preserve that sample and the destination.
    Interpolate rotations on SO(3), then rebuild positions so limbs cannot
    shrink. Neither predicted contact track is a measured support signal.
    """
    from features47 import PARENTS, _fractional
    old_p, old_r, old_c = overlap
    n = min(HOLD_JOIN_TICKS, len(p)-1, len(old_p)-1)
    if n < 4:
        return 0
    at = slice(1, n)
    t = np.arange(1, n, dtype=float)/n
    w = t*t*t*(10.+t*(-15.+6.*t))
    for i, alpha in enumerate(w, 1):
        delta = old_r[i].swapaxes(-1, -2) @ r[i]
        r[i] = old_r[i] @ _fractional(delta, np.array([alpha]))[0]
    contacts[at] = old_c[at] + w[:, None]*(contacts[at]-old_c[at])
    p[at, 0] = old_p[at, 0] + w[:, None]*(p[at, 0]-old_p[at, 0])
    for i, parent in enumerate(PARENTS[1:], 1):
        p[at, i] = p[at, parent] + r[at, parent] @ bones[i-1]
    return n


class Engine:
    def __init__(self, bundle, sample):
        started = time.perf_counter()
        self.bundle = bundle = bootstrap(bundle)
        from m21_windows import windows_graph as graph
        from soma import LiveMap

        repo = bundle / "motionbricks"
        self.rig = repo / "tools/onnx/assets/soma_model_rig.npz"
        from rig47 import _offsets
        self.offsets = _offsets(self.rig)
        from reference_free import neutral, walking_targets
        from types import SimpleNamespace
        self.body, calibration, idle = neutral(bundle, sample, self.rig)
        self.library = SimpleNamespace(idle=idle)
        self.start = np.zeros(2)
        self.mapper = LiveMap(self.body.names, *calibration)
        graph_start = time.perf_counter()
        self.session = graph(repo)
        self.graph_ms = (time.perf_counter()-graph_start)*1000
        self.library.walk = walking_targets(self.session, self.library.idle)
        self.ready_ms = (time.perf_counter()-started)*1000
        self.history = place(*(x[:4] for x in self.library.idle), np.zeros(3), self.body.origin)
        self.history[0][:] -= self.history[0][-1, 0] * [1, 0, 1]

    def idle(self, at, point, angle):
        poses = self.library.idle
        first = (at+30) % (len(poses[0])-4)
        return place(*(x[first:first+4] for x in poses), point, angle)

    def predict(self, history, target, compare=False, direct=False, duration=None,
                wrist_condition=False, body_condition=False, idle_overlap=None):
        if not direct:
            raise ValueError("Sample-free mode requires direct SOMA output")
        t = time.perf_counter()
        feeds, guide = encode(*(np.concatenate(pair) for pair in zip(history, target)),tokens=duration)
        t1 = time.perf_counter()
        motion, tokens = self.session.run(["pred_global_motions", "pred_num_tokens"], feeds)
        t2 = time.perf_counter()
        raw = None
        if body_condition:
            # Keep the starting seam, but no terminal correction for the
            # pelvis, torso, arms or legs. A miss remains a real model miss.
            from features47 import _relative
            raw = decode(motion, tokens, guide, correct=False)
            guide.roots[1] = raw[0][-1, 0]
            guide.local_rotations[1] = _relative(raw[1][-1:])[0]
        elif wrist_condition:
            # SOMA normally aligns both endpoints to the guide. For reaching,
            # keep the start seam but let the network miss the requested goal.
            # Zero the *final* local correction from each clavicle to its tips.
            from features47 import _relative
            raw = decode(motion, tokens, guide, correct=False)
            guide.local_rotations[1, 10:22] = _relative(raw[1][-1:])[0, 10:22]
        p, r, c = decode(motion, tokens, guide)
        joined = join_hold(p, r, c, guide.bones, idle_overlap) if idle_overlap is not None else 0
        quiet = joined > 0 and duration == 13 and direct
        if quiet:
            settle_hold(p, r, guide.bones)
        report = audit(p, r, c)
        t3 = time.perf_counter()
        if not report["passed"]:
            raise SegmentRejected(report, int(tokens.item()))
        if np.max(np.abs(p[0] - history[0][-1])) > .001:
            raise ValueError("discontinuous initial pose")
        ref = self.direct(p, r)
        t4 = time.perf_counter()
        metrics = dict(zip(("encode", "infer", "decode_guard", "convert"),
                           np.diff([t,t1,t2,t3,t4])*1000))
        metrics.update(plan=(t4-t)*1000, steps=len(p)-1)
        if joined:
            metrics["holdJoinTicks"] = joined
        if quiet:
            metrics["holdSettled"] = True
        if compare and raw is None:
            raw = decode(motion, tokens, guide, correct=False)
        return p, r, c, ref, metrics, report["warnings"], raw

    def direct(self, p, r):
        """Map the 30-joint SOMA graph directly, preserving LiveMap calibration.

        A kinematic body has no hinge constraints. Projecting it onto the 52
        tracker hinges before retargeting adds IK error and a full solve.
        """
        from features47 import JOINTS
        from soma import SOURCE, rotate, unit, upright, mul, inv
        from rig47 import _quaternion, _MODEL

        idx = [JOINTS.index(k) for k in SOURCE]
        mapper, b = self.mapper, self.body
        points = p[:,idx] @ _MODEL.T
        joints = _MODEL @ r[:,idx] @ self.offsets @ _MODEL.T
        if np.max(abs(joints.swapaxes(-1,-2) @ joints-np.eye(3))) > .002:
            raise ValueError("invalid global rotations")
        joints[:,10] = joints[:,11]
        quats = _quaternion(joints)[:,:,[1,2,3,0]]
        pos = rotate(mapper.world, points-mapper.origin)
        q = unit(mul(mapper.world, quats))
        ref = mapper.r0[12:14]
        delta = mul(q[:,12:14],inv(ref))
        q[:,12:14] = mul(upright(delta,np.array([7.,5.])),ref)
        out = np.zeros((len(p),174),dtype="<f4")
        diff = points[:,0,:2] @ b.basis.T - self.start
        out[:,0], out[:,1] = -diff[:,1], diff[:,0]
        arm = points[:,20,:2] - points[:,15,:2]
        out[:,2] = (np.arctan2(arm[:,0],-arm[:,1])-b.origin+np.pi) % (2*np.pi)-np.pi
        out[:,3] = np.linalg.norm(np.gradient(diff,axis=0)*30,axis=1)
        out[:,6:78] = pos.reshape(len(p),-1)
        out[:,78:] = q[:,:,[3,0,1,2]].reshape(len(p),-1)
        if not np.isfinite(out).all():
            raise ValueError("invalid direct pose")
        return out

    def bind(self):
        return self.packet(0., 0., 0., 0., *self.mapper.bind())

    @staticmethod
    def packet(x, z, yaw, speed, p, r):
        # 10B M9Sample layout. Reference has no measured reaction forces.
        result = np.concatenate(([x,z,yaw,speed,0.,0.], p.ravel(), r.ravel()))
        if result.size != 174 or not np.isfinite(result).all():
            raise ValueError("Bad M9 pose")
        return result.astype("<f4")

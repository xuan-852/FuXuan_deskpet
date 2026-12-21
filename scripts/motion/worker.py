"""Bounded local stdio protocol. Each continuation names its actual parent pose.
Commands use stage metres / seconds, yaw clockwise from +Z in degrees.
"""
import base64
import json
import math
import sys
import time

import runtime as rt
from m21_windows import windows_memory

SCALE = rt.STAGE_SCALE
VERSION = 1
MAX_LINE = 1024

memory = windows_memory()


def packed(a):
    return base64.b64encode(a.astype("<f4", copy=False).tobytes()).decode("ascii")


def validate(req, seq, epoch):
    if type(req) is not dict or req.get("v") != VERSION:
        raise ValueError("protocol")
    if req.get("direct") is not True or req.get("phase") != "cross":
        raise ValueError("Expected direct desktop request")
    for key in ("seq", "epoch", "parent", "at"):
        n = req.get(key)
        if type(n) is not int or not 0 <= n < 2**31:
            raise ValueError(key)
    if req["seq"] <= seq or req["epoch"] < epoch or req["parent"] >= req["seq"]:
        raise ValueError("stale")
    if req.get("op") not in ("walk", "stop", "arrive", "face", "hold"):
        raise ValueError("op")
    for k, hi in [("x", 100.), ("z", 100.), ("yaw", 180.), ("speed", 1.6)]:
        val = req.get(k)
        if type(val) not in (int, float) or not -hi <= val <= hi:
            raise ValueError(k)
    if req["speed"] < 0 or (req["op"] == "walk" and req["speed"] < .1):
        raise ValueError("speed")
    shift = req.get("shiftMetres")
    if type(req.get("stay",False)) is not bool or (req.get("stay") and
            (req["op"]!="hold" or type(shift) not in (float,int) or not -.05<=shift<=.05)):
        raise ValueError("stance")
    for key, low in (("reach", 0.), ("lift", -1.), ("spread", -1.), ("pair", 0.),
                     ("offset", -1.), ("depth", -1.), ("bend", 0.), ("incline", 0.), ("brace", 0.)):
        value = req.get(key, 0.)
        if type(value) not in (int, float) or not low <= value <= 1.:
            raise ValueError(key)
    if type(req.get("carry", False)) is not bool or (req.get("carry") and
            (bool(req.get("stay")) != bool(req.get("reach")) or req.get("brace"))):
        raise ValueError("invalid portable wrist condition")
    if type(req.get("extendedHold", False)) is not bool:
        raise ValueError("extendedHold")
    side = req.get("side", 0)
    if type(side) is not int or side not in (-1, 0, 1):
        raise ValueError("side")
    if req.get("reach", 0.) and (not side or not req.get("stay") or req.get("direct") is not True):
        raise ValueError("wrist goal requires direct stationary hold and anatomical side")
    if req.get("pair", 0.) and not req.get("reach", 0.):
        raise ValueError("paired goal requires reach")
    if req.get("brace") and (not req.get("pair") or not req.get("incline")):
        raise ValueError("arm support requires a paired condition")
    if (req.get("bend") or req.get("incline")) and not req.get("reach"):
        raise ValueError("whole-body condition requires reach")


def rest_signature(req):
    """Only a sustained support or clasp may reuse its unplayed suffix."""
    if (not req.get("pair") or
            not (req.get("incline") or req.get("bend"))):
        return None
    from m18_motion import close_weight
    if not (req.get("brace") or close_weight(req.get("lift", 0.), req.get("spread", 0.), req["pair"])):
        return None
    # Natural ground shifts can continue. A corrected hand target, new
    # posture or change of direction must begin a fresh prediction.
    return ("rest",) + tuple(req.get(k, 0.) for k in
                            ("epoch", "x", "z", "yaw", "side", "reach", "lift", "spread",
                             "pair", "offset", "depth", "bend", "incline", "brace"))


class Worker:
    screen_walk = (("cross",14),)

    def __init__(self, engine, folder=None):
        self.e = engine
        self.folder = folder
        self.stance = None
        self.walk = None
        self.states = {0: (0, engine.history)}
        self.wrist_plans = set()
        self.pair_plans = set()
        self.portable = {}
        self.body_plans = set()
        self.idle_plans = {}
        self.seq = self.epoch = -1

    def history(self, req):
        if req["parent"] == 0 and self.seq >= 0:
            raise ValueError("initial state already consumed")
        state = self.states.get(req["parent"])
        if state is None:
            raise ValueError("parent expired")
        start, poses = state
        offset = req["at"] - start
        if offset < 0 or offset + 4 > len(poses[0]):
            raise ValueError("parent range")
        return tuple(x[offset:offset+4] for x in poses)

    def remember(self, parent, start, poses):
        # A rejected/late candidate is still unacknowledged here. The parent
        # named by the host is the last committed body, even after many retries.
        self.states[self.seq] = (start, poses)
        while len(self.states) > 9:
            victim = next(k for k in self.states if k not in (0, parent, self.seq))
            del self.states[victim]

    def idle_overlap(self, req, goal):
        # Only a host-acknowledged, uninterrupted idle plan owns the suffix.
        # Never mix a pending branch, a retreat, or another control epoch.
        parent = req["parent"]
        if goal is None or parent not in self.idle_plans:
            return None
        signature, contacts = self.idle_plans[parent]
        if signature != goal:
            return None
        start, (p, r) = self.states[parent]
        i = req["at"] - start
        return p[i+3:], r[i+3:], contacts[i:]

    def target(self, req, hp):
        np = rt.np
        e = self.e
        angle = e.body.origin - math.radians(req["yaw"])
        point = np.array([req["z"], -req["x"]]) / SCALE + e.start
        point = point @ e.body.basis
        point = np.array([point[1], 0., point[0]])
        root = hp[-1, 0] * [1., 0., 1.]
        if req["op"] == "walk":
            speed = req["speed"] / SCALE
            if self.walk is None:
                from phase import Walk
                self.walk = Walk(e.library.walk)
            return self.walk.goal(hp, root, angle, speed, 4*req["tokens"]-7, req["phase"])
        if req["op"] in ("face", "stop"):
            # A braking destination from the *current* pose. No future intent or
            # correction of already played root samples.
            velocity = (hp[-1, 0]-hp[-4, 0]) * [10., 0., 10.]
            point = root + velocity * .24
        if req.get("stay"):
            if self.stance is None:
                from stance import Stance
                self.stance = Stance(self.folder/"stance.json")
            neutral = e.idle(req["at"], np.zeros(3), 0.)
            span = neutral[0][0,24,0]-neutral[0][0,28,0]
            lean = 2*req["shiftMetres"]/(SCALE*span)
            if (req.get("reach", 0.) and req.get("pair", 0.) and abs(lean) <= .40):
                from m18_motion import loaded_stance
                lean = loaded_stance(lean,req)
            target = self.stance.goal(neutral,lean,point,angle)
            if req.get("reach", 0.):
                if req.get("bend") or req.get("incline"):
                    from m18_motion_body import condition
                    return condition(e, target, angle, req)
                from m18_motion import guide
                target = guide(target, angle, req["side"], req["reach"],
                               req.get("lift", 0.), req.get("spread", 0.), req.get("pair", 0.),
                               req.get("offset", 0.), req.get("depth", 0.))
            return target
        return e.idle(req["at"], point, angle)

    def continuation(self, req, history, arms):
        target = self.target(req, history[0])
        if not arms:
            return target
        # Preserve the local arm condition at the actual branch, not at a
        # future target or a discarded prediction. Move only the goal input.
        # The network owns every frame including how closely it meets it.
        from features47 import PARENTS
        src, rot = (x[-1] for x in history)
        p, r = (x.copy() for x in target)
        for root in arms:
            chain = slice(root, root + 6)  # clavicle to fingertips
            chest = PARENTS[root]
            delta = r[:, chest] @ rot[chest].T
            p[:, chain] = p[:, chest, None] + (src[chain] - src[chest]) @ delta.swapaxes(-1, -2)
            r[:, chain] = delta[:, None] @ rot[chain]
        return p, r

    def prefer_clear_walk(self, req, history, result, arms=()):
        # An isolated foot crossing can be normal in a pivot. Only test
        # another horizon when the shins are also close in 3-D. A hard
        # failure has its own single retry and never enters this path.
        notes = result[5]
        if (not self.screen_walk or req["op"] != "walk" or
                (req.get("phase"),req.get("tokens")) not in self.screen_walk or
                "leg_intersection" not in notes or "ankle_crossing" not in notes):
            return result
        count = 10
        audit = dict(original=req["tokens"], alternate=count, selected=False,
                     originalWarnings=list(notes))
        target = self.continuation(dict(req, tokens=count), history, arms)
        try:
            alternate = self.e.predict(history, target, compare=True,
                                       direct=req.get("direct") is True, duration=count, wrist_condition=bool(arms))
        except rt.SegmentRejected as rejected:
            audit["veto"] = rejected.reasons
        else:
            audit["alternateWarnings"] = list(alternate[5])
            if not alternate[5]:
                result = alternate
                audit["selected"] = True
        result[4]["clearanceReview"] = audit
        return result

    def run(self, req):
        np = rt.np
        start = time.perf_counter()
        validate(req, self.seq, self.epoch)
        hist = self.history(req)
        self.seq, self.epoch = req["seq"], req["epoch"]
        if "phase" in req and (type(req.get("tokens")) is not int or req["tokens"] not in range(8,15)):
            raise ValueError("duration")
        arms = self.portable.get(req["parent"], ()) if req.get("carry") and not req.get("stay") else ()
        target = self.continuation(req, hist, arms)
        direct = req.get("direct") is True
        duration = req["tokens"] if req["op"] == "walk" else None
        reaching = req.get("reach", 0.) > 0.
        pair = req.get("pair", 0.)
        body = bool(req.get("bend") or req.get("incline"))
        releasing = (not reaching and bool(req.get("stay")) and req["parent"] in self.body_plans)
        idle = None
        if (req.get("stay") and direct and not reaching and req["parent"] not in self.wrist_plans):
            idle = (req["epoch"], req["x"], req["z"], req["yaw"])
        elif reaching and direct and req.get("stay"):
            idle = rest_signature(req)
        overlap = self.idle_overlap(req, idle)
        if not reaching and req.get("stay") and req["parent"] in self.wrist_plans:
            # Only the actual parent counts. A discarded or late wrist plan
            # must not change the timing of an unrelated stationary request.
            duration = 10
            if (releasing and req["parent"] in self.pair_plans and direct):
                # Silk trails a high release. Give the model room to lower
                # both elbows without the sharp acceleration of a short stop.
                # The starting pose is observed, never inferred from a label.
                above = hist[0][-1, [13, 19], 1] - hist[0][-1, [11, 17], 1]
                if min(above)*SCALE > .064:
                    duration = 13
        elif (not reaching and req.get("stay") and req.get("extendedHold")):
            duration = 13

        def propose(count):
            if reaching and overlap is not None and count is None:
                return self.e.predict(hist, target, compare=True, direct=True, duration=13,
                                      body_condition=True, wrist_condition=True, idle_overlap=overlap)
            if reaching:
                from m18_motion import predict
                return predict(self.e, hist, target, req["side"], count, pair, body)
            return self.e.predict(hist, target, compare=True, direct=direct, duration=count,
                                  body_condition=releasing, wrist_condition=bool(arms),
                                  idle_overlap=overlap)

        rejection = None
        try:
            result = propose(duration)
        except rt.SegmentRejected as rejected:
            # Only the proposed horizon changes. Both candidates must satisfy
            # all of the original checks. Never publish an unverified pose.
            if rejected.reasons not in (["joint_jump"], ["leg_intersection"]):
                raise
            backup = 10 if rejected.count > 10 else 12
            rejection = dict(reason=rejected.reasons[0], tokens=rejected.count, peak=rejected.jump,
                             clearance=rejected.clearance, replacement=backup)
            if req["op"] == "walk" and req.get("phase"):
                target = self.continuation(dict(req, tokens=backup), hist, arms)
            result = propose(backup)
        if not rejection:
            result = self.prefer_clear_walk(req,hist,result,arms)
        if pair or req["parent"] in self.pair_plans or body or releasing:
            from m18_motion_pair import clearance
            # Quiet double support cannot rely on the desktop foot anchors
            # after a vertical change beyond their 25 mm reset threshold.
            def ankle_error(proposal):
                if not (body or releasing):
                    return 0.
                feet = proposal[0][:, [24, 28], 1]
                return float(np.max(abs(feet - target[0][0, [24, 28], 1]))*SCALE)

            gap = clearance(self.e, result[0], result[1])
            height = ankle_error(result)
            if gap < 0 and arms and not rejection:
                # Give up the optional arm effort, never relax the audit.
                result = self.e.predict(hist, self.target(req, hist[0]), compare=True,
                                        direct=True, duration=duration)
                result[4]["pairDeclinedM"] = gap
                arms = ()
                gap = clearance(self.e, result[0], result[1])
            if (gap < 0 or height > .025) and (pair or body) and not rejection:
                # Decline this reach. The old suffix has no authority here.
                # One fresh retreat from the named parent must pass both
                # checks, with no further retries or hand repositioning.
                retreat = self.target(dict(req, reach=0., pair=0., bend=0., incline=0., brace=0.), hist[0])
                result = self.e.predict(hist, retreat, compare=True, direct=True, duration=10,
                                        body_condition=body, wrist_condition=False)
                if gap < 0:
                    result[4]["pairDeclinedM"] = gap
                if height > .025:
                    result[4]["bodyDeclinedM"] = height
                reaching, pair, idle = False, 0., None
                gap = clearance(self.e, result[0], result[1])
                height = ankle_error(result)
            if gap < 0:
                raise ValueError("unsafe paired arm clearance")
            if body or releasing:
                if height > .025:
                    raise ValueError("unsafe body ankle height")
                result[4]["ankleErrorM"] = height
            result[4]["pairClearanceM"] = gap
        p, r, c, ref, metrics, warnings, raw = result
        if rejection:
            metrics["rejected"] = rejection
        packets = ref
        delta = np.linalg.norm(raw[0][:,0]-p[:,0], axis=1)
        metrics.update(rawFirstMm=float(delta[0]*1000), rawLastMm=float(delta[-1]*1000),
                       rawMaxMm=float(delta.max()*1000))
        reply = dict(v=VERSION, ok=True, seq=self.seq, epoch=self.epoch, parent=req["parent"],
                     at=req["at"], count=len(p), data=packed(packets), warnings=warnings,
                     metrics=metrics, **memory())
        if ("pairDeclinedM" in metrics or "bodyDeclinedM" in metrics):
            reply["declined"] = True
        metrics["total"] = (time.perf_counter()-start)*1000
        self.remember(req["parent"], req["at"],
                      tuple(np.concatenate((h[:-1], segment)) for h, segment in zip(hist, (p, r))))
        self.wrist_plans.intersection_update(self.states)
        self.pair_plans.intersection_update(self.states)
        self.body_plans.intersection_update(self.states)
        self.idle_plans = {k:v for k,v in self.idle_plans.items() if k in self.states}
        if idle is not None:
            self.idle_plans[self.seq] = idle, c
        self.portable = {k:v for k,v in self.portable.items() if k in self.states}
        if reaching and req.get("carry"):
            arms = (10, 16) if pair else ((10,) if req["side"] > 0 else (16,))
        if arms:
            self.portable[self.seq] = arms
            self.wrist_plans.add(self.seq)
            if len(arms) == 2:
                self.pair_plans.add(self.seq)
        if reaching and body:
            self.body_plans.add(self.seq)
        if reaching:
            self.wrist_plans.add(self.seq)
        if pair:
            self.pair_plans.add(self.seq)
        return reply


def send(reply):
    data = json.dumps(reply, allow_nan=False, separators=(",", ":")).encode("ascii")
    if len(data) > 131072:
        raise ValueError("response overflow")
    sys.stdout.buffer.write(data+b"\n")
    sys.stdout.buffer.flush()


def main(bundle, sample):
    engine = rt.Engine(bundle, sample)
    worker = Worker(engine, sample)
    import onnxruntime
    ready = dict(v=VERSION, ready=True, providers=engine.session.get_providers(),
                 ort=onnxruntime.__version__, python=sys.version.split()[0], readyMs=engine.ready_ms,
                 graphMs=engine.graph_ms, scale=SCALE, bind=packed(engine.bind()), **memory())
    send(ready)
    while True:
        line = sys.stdin.buffer.readline(MAX_LINE+1)
        if not line or len(line) > MAX_LINE or not line.endswith(b"\n"):
            return
        try:
            req = json.loads(line)
            reply = worker.run(req)
        except (ValueError, TypeError, OverflowError) as exc:
            reply = dict(v=VERSION, ok=False, seq=worker.seq, error=str(exc)[:160])
        send(reply)

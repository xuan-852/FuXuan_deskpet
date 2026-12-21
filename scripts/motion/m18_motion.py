"""An optional wrist-space condition for the sample-free SOMA graph.

Only the constraint tensor is constructed here.  The ONNX model still predicts
every joint in the path from the last four accepted poses.  There is no motion
clip, time curve or change to a rendered joint.
"""
import numpy as np

from library47 import turn
from stance import mul, swing, unit
from runtime import STAGE_SCALE, SegmentRejected


def overhead_weight(lift, spread, pair):
    """Continuous expansion of a paired, high and open workspace."""
    def ramp(x, threshold):
        t = min(1., max(0., (x-threshold) / (1.-threshold)))
        return t*t*(3.-2.*t)
    return ramp(lift, .67) * ramp(spread, .64) * ramp(pair, .60)


def close_weight(lift, spread, pair):
    def ramp(x):
        t = min(1., max(0., x))
        return t*t*(3.-2.*t)
    return (ramp((-lift-.36)/.24) * ramp((-spread-.48)/.41)
            * ramp((pair-.54)/.31))


def loaded_stance(lean, req):
    """Bias the existing StayStill regressor only within its training domain."""
    side = req["side"]
    hand = req.get("lift", 0.), req.get("spread", 0.), req.get("pair", 0.)
    high = overhead_weight(*hand)
    low = close_weight(*hand)
    support = req.get("brace", 0.)
    if not (low or high or support):
        return lean
    return min(.40, max(-.40, lean + side * (.34 * high + .33 * low - .29 * support)))


def guide(stance, angle, side, reach, lift, spread, pair=0., offset=0., depth=0., *, overhead=False, brace=0.):
    """One egocentric target, optionally shared by both hands.

    +X is the subject's anatomical left. Smaller spreads approach the midline.
    The two hands aim for opposite edges of an aperture in front of the chest,
    with an independent strength for the other arm. These are unoccupied points
    in space, never claims of hand contact or grasping an object.
    """
    # Normalised forward workspace, from a bent elbow to near extension.
    forward = .78 + (.25 if depth < 0 else .19) * depth
    lateral = side * (.11 + .36 * spread)
    if brace and (not overhead or not pair or not 0. < brace <= 1.):
        raise ValueError("arm support requires two hands")
    if not pair:
        return _arm(stance, angle, side, reach, lift, lateral, forward)

    left = turn(angle)[:, 0]
    shoulders = stance[0][0, [11, 17]]
    width = (shoulders[0] - shoulders[1]) @ left
    # A large bilateral movement above the head needs room for the
    # headdress. Enlarge the hand aperture, rotate the task-space direction
    # towards the ceiling, and preserve the side-to-side difference in effort.
    overhead_mix = overhead_weight(lift, spread, pair) if overhead else 0.
    near = close_weight(lift, spread, pair) if overhead else 0.
    half_gap = .5 * width * (.64 + .15 * spread + .93 * overhead_mix - .27 * near)
    forward *= 1. - .52 * overhead_mix
    centre = shoulders.mean(axis=0) + left * (.16 * offset / STAGE_SCALE)
    # Approach the centre continuously as the second hand joins. At low
    # cooperation the leading hand still aims mostly at its original point.
    share = pair * (2. - pair)
    for sign, strength in ((side, reach), (-side, reach * pair)):
        j = 11 if sign > 0 else 17
        shoulder, elbow, wrist = stance[0][0, j:j+3]
        span = np.linalg.norm(elbow - shoulder) + np.linalg.norm(wrist - elbow)
        x = ((centre - shoulder) @ left + sign * half_gap) / span
        if sign == side:
            x = lateral + share * (x - lateral)
        high = lift + overhead_mix * (.72 if sign == side else .54)
        # Avoid mirror symmetry at the waist. The leading wrist rests
        # slightly higher, while the other can support the sleeve below it.
        high += near * (.15 if sign == side else -.04)
        depth = forward - near * (.09 if sign == side else .15)
        if brace:
            if sign == side:
                x += brace * (lateral - x)
                depth -= .204 * brace
            else:
                # Support the weight of the leading arm. Aim for the inside
                # of its elbow in the body's local frame, allowing space for
                # a palm and a sleeve. Vary the gap with actual arm length.
                elbow = stance[0][0, 12 if side > 0 else 18]
                local = (elbow - shoulder) @ turn(angle) / span
                x += brace * (local[0] - side*.162 - x)
                high += brace * ((local[1] - .098 + .12)/.58 - high)
                depth += brace * (local[2] + .265 - depth)
        stance = _arm(stance, angle, sign, strength, high, x, depth,
                      outside=brace if sign!=side else 0.)
    return stance


def _arm(stance, angle, side, reach, lift, lateral, forward, outside=0.):
    """Project an egocentric wrist target onto the arm's reachable shell.

    SOMA's local pose input packs *whole* poses without a per-joint mask.
    Complete that input using the measured bone lengths and transport the
    existing elbow plane.  Preserving the forearm-to-hand frame keeps the
    wrist neutral.  No finger joints or wrist orientations are commanded.
    """
    src, rot = stance
    arm = 11 if side > 0 else 17
    elbow, wrist = arm + 1, arm + 2
    u = src[:, elbow] - src[:, arm]
    v = src[:, wrist] - src[:, elbow]
    a, b = (np.linalg.norm(x, axis=1, keepdims=True) for x in (u, v))
    # Body-space position, measured in arm spans from the shoulder.  Keep
    # extension short of the elbow singularity even at the extreme corners.
    ray = turn(angle) @ [lateral, -.12 + .58 * lift, forward]
    ray *= min(1., .95 / np.linalg.norm(ray))
    target = (1. - reach) * (u + v) + reach * (a + b) * ray
    d = np.linalg.norm(target, axis=1, keepdims=True)
    along = (d*d + a*a - b*b) / (2*d)
    normal = unit(target)
    original = unit(u + v)
    bend = unit(u - original * np.sum(u * original, axis=1, keepdims=True))
    plane = swing(original, normal)
    carried = mul(plane, bend)
    # The arm initially hangs against a vertical torso. As the wrist moves
    # forward, prefer an elbow below the line of reach rather than an abducted
    # elbow. The tangent component of gravity vanishes for a vertical reach.
    gravity = normal * normal[:, 1:2] - np.array([0., 1., 0.])
    pole = unit(carried + reach * gravity)
    if outside:
        # The forearm crossing the waist needs depth in front of a layered
        # bodice. Choose an outward pole in the plane normal to the reach.
        # The elbow's arc changes, not the wrist target or bone lengths.
        path = turn(angle) @ np.array([side*.40,-.28,.89])
        room = unit(path - normal * (normal @ path)[:,None])
        pole = unit(pole * (1.-.34*outside) + room * (.34*outside))
    plane = swing(carried, pole) @ plane
    upper = normal * along + pole * np.sqrt(np.maximum(0., a*a - along*along))
    lower = target - upper
    positions, rotations = src.copy(), rot.copy()
    positions[:, elbow] = src[:, arm] + upper
    positions[:, wrist] = src[:, arm] + target
    # Both old and new arm planes share the same pole after transport.
    rotations[:, arm] = swing(mul(plane, u), upper) @ plane @ rot[:, arm]
    delta = swing(mul(plane, v), lower) @ plane
    rotations[:, elbow:wrist + 3] = delta[:, None] @ rot[:, elbow:wrist + 3]
    tips = slice(wrist + 1, wrist + 3)
    positions[:, tips] = positions[:, wrist:wrist + 1] + mul(
        delta[:, None], src[:, tips] - src[:, wrist:wrist + 1])
    return positions, rotations


def predict(engine, history, target, side, retry_count=None, pair=0., body=False):
    """Cover the host's lookahead with another *prediction*, never padding.

    M17 can replace the final 10–13 frames of a plan. A single SOMA request
    frequently delays a reach until that very interval. When the target is
    far, ask for a continuation from the first prediction's last four poses,
    keeping the same wrist target. Both windows share one pose. The whole
    proposal still belongs to the incoming epoch and can be cut at any tick.
    """
    wrist = 13 if side > 0 else 19
    distance = np.linalg.norm(target[0][0, wrist] - history[0][-1, wrist]) * STAGE_SCALE
    if pair:
        other = 19 if side > 0 else 13
        distance = max(distance, np.linalg.norm(
            target[0][0, other] - history[0][-1, other]) * STAGE_SCALE)
    extend = distance > .10
    duration = retry_count
    if extend and duration is None:
        duration = 8 if distance > .30 else 7
    result = engine.predict(history, target, direct=True, compare=True, duration=duration,
                            wrist_condition=True, body_condition=body)
    p, r, c, output, metrics, warnings, raw = result
    i = len(p) - 1
    metrics["wrist"] = dict(side=side, distanceM=float(distance), targetIndex=i,
                            rawErrorM=float(STAGE_SCALE * np.linalg.norm(
                                raw[0][-1, wrist] - target[0][0, wrist])))
    if pair:
        metrics["wrist"].update(pair=pair, otherRawErrorM=float(STAGE_SCALE * np.linalg.norm(
            raw[0][-1, other] - target[0][0, other])))
    if not extend:
        return result

    tail = engine.predict((p[-4:], r[-4:]), target, direct=True, compare=True, duration=7,
                          wrist_condition=True, body_condition=body)

    def join(a, b):
        return np.concatenate((a, b[1:]))

    p, r, c, output = (join(a, b) for a, b in zip(result[:4], tail[:4]))
    raw = tuple(join(a, b) for a, b in zip(raw, tail[6]))
    from runtime import audit  # available only after the pinned runtime is bootstrapped
    report = audit(p, r, c)
    if not report["passed"]:
        raise SegmentRejected(report, duration)
    for key in ("encode", "infer", "decode_guard", "convert", "plan"):
        metrics[key] += tail[4][key]
    metrics["steps"] = len(p) - 1
    warnings = list(dict.fromkeys(warnings + tail[5] + report["warnings"]))
    return p, r, c, output, metrics, warnings, raw

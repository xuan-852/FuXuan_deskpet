"""Whole-body spatial conditions for sample-free wrist targets.

All geometry here is on model inputs. No skeletal output is corrected here.
The pinned rig's mass distribution approximates quiet balance. It does not
measure the desktop character's contacts, ground forces or clothing.
"""
import os
from functools import lru_cache
from xml.etree import ElementTree

import numpy as np

from features47 import JOINTS, PARENTS
from library47 import turn
from m18_motion import close_weight, guide, overhead_weight
from rig47 import _MODEL
from runtime import STAGE_SCALE
from stance import mul, swing, unit

_FREE_LEAN = os.environ.get('FX_MOTION_FREE_LEAN') == '1'


@lru_cache(maxsize=1)
def _inertia(bundle, rig):
    xml = ElementTree.parse(bundle/"small/soma.xml")
    indices, masses, centres = [], [], []
    with np.load(rig, allow_pickle=False) as data:
        offsets = data["capture_offsets"].astype(float) @ data["standard_offsets"].astype(float).swapaxes(-1, -2)
    for j, name in enumerate(JOINTS):
        element = xml.find(f".//body[@name='{name}']/inertial")
        if element is None:
            continue
        indices.append(j)
        masses.append(float(element.get("mass")))
        pos = np.fromstring(element.get("pos"), sep=" ") @ _MODEL
        centres.append(offsets[j] @ pos)
    return indices, np.asarray(masses)/sum(masses), np.asarray(centres)


def _balance(engine, pose):
    ids, weights, centres = _inertia(engine.bundle, engine.rig)
    p, r = pose
    return weights @ (p[0, ids] + mul(r[0, ids], centres))


def _norm(v):
    return np.linalg.norm(v, axis=-1)


def _lower(src, rot, down, displacement, forward, shift):
    """Solve the two hip-to-ankle triangles without moving either foot."""
    p, r = src.copy(), rot.copy()
    upper = list(range(23)) + [26]
    p[:, upper] += (displacement*forward + shift - [0., down, 0.]) / STAGE_SCALE
    legs = []
    extra = np.zeros(len(p))
    for j in (22, 26):
        u, v = src[:, j+1] - src[:, j], src[:, j+2] - src[:, j+1]
        reach = _norm(u) + _norm(v)
        d = p[:, j] - p[:, j+2]
        h = np.sqrt(np.maximum(0., reach**2 - _norm(d[:, [0, 2]])**2))
        extra = np.maximum(extra, d[:, 1] - h)
        legs.append((j, u, v))
    p[:, upper, 1] -= extra[:, None]
    for j, u, v in legs:
        vec = p[:, j+2] - p[:, j]
        d = _norm(vec)
        along = (_norm(u)**2 - _norm(v)**2 + d*d) / (2*d)
        height = np.sqrt(np.maximum(0., _norm(u)**2 - along**2))
        n, old = unit(vec), unit(u+v)
        bend = unit(u - old*np.sum(u*old, axis=1, keepdims=True))
        pole = mul(swing(old, n), bend)
        # At full extension the neutral knee plane can vanish. Fall back
        # to the sagittal plane on the flexion side of the knee.
        fallback = unit(forward - n*(n @ forward)[:, None])
        pole = np.where((pole @ forward)[:, None] < .25, fallback, pole)
        thigh = n*along[:, None] + pole*height[:, None]
        p[:, j+1] = p[:, j] + thigh
        r[:, j] = swing(u, thigh) @ rot[:, j]
        r[:, j+1] = swing(v, vec-thigh) @ rot[:, j+1]
    return p, r


def _torso(src, rot, offset, twist):
    """Aim the shoulder midpoint from the spine base with a minimal arc."""
    p, r = src.copy(), rot.copy()
    axis = p[:, [11, 17]].mean(axis=1) - p[:, 1]
    delta = swing(axis, axis + offset / STAGE_SCALE)
    if twist:
        # Rotate the shoulder line about the same axis. The spine-base to
        # shoulder-midpoint vector remains unchanged by this component.
        from scipy.spatial.transform import Rotation
        delta = delta @ Rotation.from_rotvec(unit(axis)*twist).as_matrix()
    # Transport this one spatial frame. Keep neutral head and arm world
    # directions so they are not forced into the same tilt as the chest.
    for j in (1, 2, 3, 10, 16):
        r[:, j] = delta @ rot[:, j]
    for j in range(2, 22):
        k = PARENTS[j]
        p[:, j] = p[:, k] + mul(r[:, k] @ rot[:, k].swapaxes(-1, -2), src[:, j] - src[:, k])
    return p, r


def condition(engine, stance, angle, req):
    """Complete a single planted, mass-aware full-pose constraint in stage metres."""
    bend, incline = req.get("bend", 0.), req.get("incline", 0.)
    side, pair = req["side"], req.get("pair", 0.)
    spread, offset = req.get("spread", 0.), req.get("offset", 0.)
    frame = turn(angle)
    forward = frame[:, 2]
    lateral = (1.-pair)*side*(.5+.5*spread) + pair*offset
    # A free arm allows a deeper look over the supporting foot. Keep
    # loaded reaches unchanged. This shifts the predictor's destination,
    # never a played joint. The normal contact and balance checks remain.
    free = max(0., 1. - 3. * req["reach"]) * (1. - pair)
    look = .19 * free * incline**2 if _FREE_LEAN else 0.
    shoulder = frame @ np.array([.030*lateral, 0., .065 + look]) * incline
    # The shared target may lie across the leading arm. Give the chest
    # a continuous lateral load only outside the central workspace.
    bearing = (1.-pair)*side*max(spread, 0.) + pair*offset
    excess = np.clip((abs(bearing) - .14) / .71, 0., 1.)
    load_side = np.sign(bearing) * excess**2 * (3.-2.*excess)
    drive = load_side * req["reach"] * min(1., 1.85*incline)
    left = frame[:, 0]
    shoulder += left * (.061 * drive)
    twist = -.17 * drive
    opening = overhead_weight(req.get("lift", 0.), spread, pair)
    if opening > 0.:
        # An overhead reach opens the sternum. Stretch the working flank
        # towards the more relaxed side, around the supporting pelvis. This
        # changes only the body target, never an accepted animation frame.
        shoulder -= (.043 * left * side + .039 * forward) * opening
        twist += .09 * opening * side
    folded = close_weight(req.get("lift", 0.), spread, pair)
    if folded > 0.:
        # Keep the sternum over the support polygon while unloading the hip.
        # This is a shoulder target in the stance's frame. MotionBricks
        # chooses how much counter-rotation carries through the body.
        shoulder -= left * side * .046 * folded
        twist += side * .24 * folded
    brace = req.get("brace", 0.)
    if brace:
        # Counterbalance the supporting arm, inviting an asymmetrical
        # torso. Both feet still use the same standing stance, never a seat.
        shoulder += (.049 * side * left + .026 * forward) * brace
        twist += side * .19 * brace
    # Near straight legs, knee flexion grows roughly with sqrt(height loss).
    down = .045 * bend**2

    def goal(travel, lateral_shift=0.):
        base = _lower(*stance, down, travel, forward, left*lateral_shift)
        torso = _torso(*base, shoulder, twist)
        return guide(torso, angle, side, req["reach"], req.get("lift", 0.),
                     spread, pair, offset, req.get("depth", 0.),
                     overhead=True, brace=brace)

    # Estimate a small countershift in the sagittal plane. Reference the
    # current stance goal, never the last predicted pelvis, to avoid drift.
    target = goal(0.)
    load = (_balance(engine, target) - _balance(engine, stance)) @ forward * STAGE_SCALE
    travel = -.45 * min(1., bend + incline) * load
    lateral_shift = 0.
    if drive:
        # Leave a reserve inside the loaded ankle. This is a static input
        # estimate, not a correction of the model's resulting centre of mass.
        mass = _balance(engine, target)
        room = (stance[0][0, [24, 28]] - mass) @ left * STAGE_SCALE
        margin = max(0., max(room * np.sign(drive)) - .034)
        lateral_shift = np.sign(drive) * min(.022*abs(drive), margin)
    return goal(np.clip(travel, -.032, .016), lateral_shift)

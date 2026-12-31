"""Audit R41/R42 committed pose traces without relying on planner success flags.

python -B scripts/daily/r42_measure.py capture_directory [capture_directory ...]
"""
import argparse
from collections import Counter
import json
from pathlib import Path

import numpy as np

import r41_view as view


def quantile(x, weights, q=.5):
    valid = (weights > 0) & np.isfinite(x)
    if not valid.any():
        return None
    idx = np.flatnonzero(valid)[np.argsort(x[valid])]
    cumulative = np.cumsum(weights[idx])
    return float(x[idx[np.searchsorted(cumulative, cumulative[-1]*q)]])


def rms(x, weights):
    if not weights.any():
        return None
    centred = x - np.average(x, axis=0, weights=weights)
    return float(np.sqrt(np.average((centred**2).sum(axis=1), weights=weights)))


def vec(d, keys):
    return np.column_stack([d[k] for k in keys.split()])


def wrap(degrees):
    return (degrees + 180) % 360 - 180


def bearing(v):
    x, y, z = v.T
    return np.degrees(np.arctan2(x, -z)), np.degrees(np.arctan2(y, np.hypot(x, z)))


def alignment(ray, direction, dt, scope, eyes):
    """Report exposure and conditional alignment separately, including signed bias."""
    w = dt * scope * eyes * (np.linalg.norm(direction, axis=1) > 1e-6)
    error = view.angle(ray, direction)
    az, el = bearing(ray)
    desired_az, desired_el = bearing(direction)
    dx, dy = wrap(az-desired_az), el-desired_el
    return dict(window_s=float(dt[scope].sum()), observed_s=float(w.sum()),
                median_deg=quantile(error, w), p90_deg=quantile(error, w, .9),
                az_bias_deg=quantile(dx, w), elevation_bias_deg=quantile(dy, w),
                abs_az_deg=quantile(abs(dx), w), abs_elevation_deg=quantile(abs(dy), w),
                within5_s=float(w[error <= 5].sum()), within10_s=float(w[error <= 10].sum()))


def feature(d, table, key):
    """Reconstruct the pre-advance point from geometry, using ID only for lookup."""
    idx = d[key].astype(int)
    known = (idx >= 0) & (idx < len(table)) & (idx == d[key])
    q = vec(d, 'qx qy qz')
    p = table[np.where(known, idx, 0)]
    off = p + 2*np.cross(q, np.cross(q, p) + d['qw'][:, None]*p)
    return vec(d, 'cx cy cz') + off*d['r'][:, None], known


def motion(d, scope, contiguous, low):
    dt, yaw = d['dt'], d['yaw']
    w = dt*scope
    a = np.radians(yaw)
    # Only adjacent observations in the same window may contribute to speeds.
    pair = scope & np.roll(scope, 1) & contiguous & (dt < .06)
    walk = d['walk'] > 0
    steady = pair & ~walk & ~np.roll(walk, 1)
    turning = np.abs(wrap(yaw - np.roll(yaw, 1))) / np.maximum(dt, 1e-9)

    def unturn(x, y, z):
        return np.column_stack((x*np.cos(a)-z*np.sin(a), y, x*np.sin(a)+z*np.cos(a)))

    def wrist(keys):
        local = unturn(*vec(d, keys).T)
        speed = np.linalg.norm(local - np.roll(local, 1, axis=0), axis=1) / np.maximum(dt, 1e-9)
        return dict(rms_m=rms(local, w), speed_p90_m_s=quantile(speed, dt*pair, .9),
                    standing_speed_p90_m_s=quantile(speed, dt*steady, .9))

    def drift(side, candidate):
        x = d['foot'+side]
        near = d['foot'+side+'Y'] <= low[side]
        support = candidate & near & np.roll(near, 1)
        dx = abs(x-np.roll(x, 1))
        speed = dx / np.maximum(dt, 1e-9)
        return dict(pair_s=float(dt[support].sum()), path_x_m=float(dx[support].sum()),
                    p95_m_s=quantile(speed, dt*support, .95),
                    max_step_x_m=float(dx[support].max()) if support.any() else None,
                    time_above_5cm_per_s=float(dt[support & (speed > .05)].sum()))

    # The common schema has no spine transform. Estimate upper-body variation
    # from the eye midpoint after removing root translation and heading.
    local_eye = unturn(d['ex']-d['shift'], d['ey'], d['ez'])
    return dict(window_s=float(w.sum()), walking_s=float(w[walk].sum()),
                upper_body_eye_rms_m=rms(local_eye, w*(d['eyes'] > 0)),
                yaw_span_deg=float(np.ptp(yaw[scope])) if scope.any() else None,
                yaw_speed_p90_deg_s=quantile(turning, dt*pair, .9),
                left=wrist('wx wy wz'), right=wrist('ux uy uz'),
                foot_x={side: dict(standing=drift(side, steady),
                                   walking=drift(side, pair & walk & np.roll(walk, 1)))
                        for side in 'LR'})


def measure(d, features):
    common = view.measure(d, features)
    required = 'reach hand selected tipX tipY tipZ atX atY atZ px py pz walk touch gap footL footR footLY footRY'
    for key in required.split():
        if not np.isfinite(d[key]).all():
            raise ValueError(f'non-finite {key}')
    table = vec(features, 'x y z')[np.argsort(features['id'])]
    if not np.array_equal(np.sort(features['id']), np.arange(len(table))):
        raise ValueError('expected feature IDs 0..n-1')
    t, dt = d['t'], d['dt']
    show = d['phase'] == 'Show'
    stop = (d['blocked'] > 0) | (d['missing'] > 0)
    allowed = show & ~stop & (d['permit'] > 0)
    study = show & (np.cumsum(dt * allowed * np.r_[False, show[:-1]]) > 3.8)
    window = study & allowed & (d['visible'] >= .5) & (dt > 0)
    if not np.isclose(dt[window].sum(), common['window_s']):
        raise ValueError('different exposure from R41 common view')
    contiguous = np.r_[False, (np.diff(d['frame']) == 1) & (np.diff(t) < .1)] & (dt > 0)
    eye, ray = vec(d, 'ex ey ez'), vec(d, 'rx rayY rz')
    eyes = (d['eyes'] > 0) & (abs(np.linalg.norm(ray, axis=1)-1) < .001)
    focus = vec(d, 'px py pz')
    selected, known = feature(d, table, 'selected')
    handle, found = feature(d, table, 'reach')
    tip, logged = vec(d, 'tipX tipY tipZ'), vec(d, 'atX atY atZ')
    planned = study & (d['reach'] >= 0)
    requested = np.where(planned[:, None], handle, selected)
    named = window & np.where(planned, found, known)

    def gaze(point, scope):
        return alignment(ray, point-eye, dt, scope, eyes)

    def seconds(mask):
        return float(dt[mask].sum())

    gap = np.linalg.norm(tip-handle, axis=1)
    shape_error = np.linalg.norm(logged-handle, axis=1)
    recorded = d['submitted'] > 0
    good = (window & planned & found & (abs(d['hand']) == 1) & (d['walk'] == 0)
            & (shape_error <= .00012) & (abs(gap-d['gap']) <= .00012))
    submit = recorded & good
    impulse = np.linalg.norm(vec(d, 'stepX stepY stepZ'), axis=1) > 0
    same = (d['reach'] == np.roll(d['reach'], 1)) & (d['hand'] == np.roll(d['hand'], 1))
    # Verify the narrow entry gate. A tip only 70 mm away may still be
    # following through, but cannot initiate a contact on its own.
    radial = np.linalg.norm(handle-vec(d, 'cx cy cz'), axis=1)
    contact = np.zeros(len(t), dtype=bool)
    for i in np.flatnonzero(submit & (d['touch'] > 0)):
        held = contiguous[i] and same[i] and contact[i-1]
        contact[i] = gap[i] < .0921 if held else gap[i] < .0461 and radial[i] > .0899
    pushed = contact & impulse & contiguous & same & np.roll(contact, 1)
    missing_touch = submit & (gap < .0459) & (radial > .0901) & (d['touch'] == 0)
    bad = (recorded & ~good) | ((d['touch'] > 0) & ~contact) | (impulse & ~pushed) | missing_touch

    on_tip = view.angle(ray, tip-eye) <= 10
    on_handle = view.angle(ray, handle-eye) <= 10

    def hand_eye(scope):
        return dict(target=gaze(handle, scope), tip=gaze(tip, scope),
                    gap_median_m=quantile(gap, dt*scope),
                    both_within10_s=seconds(scope & eyes & on_handle & on_tip))

    attempts = []
    cuts = np.flatnonzero((planned != np.roll(planned, 1)) | (planned & ~same))
    indices = np.arange(len(t))
    for i, j in zip(np.r_[0, cuts], np.r_[cuts, len(t)]):
        if i == j or not planned[i]:
            continue
        span = (indices >= i) & (indices < j)
        submitted, touched = span & submit, span & contact
        # Keep the whole request together even if the arm was still rising.
        # A release may first appear as a preemption on the following row.
        if stop[i:j+1].any() or (d['permit'][i:j+1] == 0).any():
            status = 'interrupted'
        elif i == 0 or j == len(t) or not study[j] or not study[i-1] or not contiguous[i:j+1].all():
            status = 'censored'
        elif not submitted.any() or bad[span].any():
            status = 'invalid'
        else:
            status = 'contact' if touched.any() else 'empty'
        attempts.append(dict(start_s=float(t[i]), last_s=float(t[j-1]), feature=int(d['reach'][i]),
                             hand=int(d['hand'][i]), status=status, request_s=seconds(span),
                             submitted_s=seconds(submitted), contact_s=seconds(touched),
                             pushed_s=seconds(span & pushed), onset_s=float(t[np.argmax(touched)]) if touched.any() else None,
                             min_gap_m=float(gap[submitted].min()) if submitted.any() else None,
                             target_median_deg=gaze(handle, touched)['median_deg'],
                             tip_median_deg=gaze(tip, touched)['median_deg']))
    counts = Counter(a['status'] for a in attempts)
    completed = counts['contact'] + counts['empty']
    midpoint = t[-1]/2
    low = {side: quantile(d['foot'+side+'Y'], dt*window, .05) + .015 for side in 'LR'}
    return dict(
        method=dict(time='Simulation dt. Window matches r41_view. Midpoint is half capture elapsed time.',
                    gaze='Conditional on open eyes and a unit ray. Positive azimuth bias toward +X from -Z, '
                         'positive elevation bias upward. Focus is a logged smoothed point, not a pose receipt. '
                         'Requested = reach handle when reaching, selected detail otherwise. '
                         'Angles are geometric, without occlusion or recognition tests.',
                    attempts='One reach ID and hand until release. Complete requires a valid submitted frame. '
                             'Exclude lost permit, missing or blocked, invalid, broken or truncated observations '
                             'from empty rate. Submitted contact starts below 46 mm with radius >90 mm, '
                             'held below 92 mm (0.1 mm logging tolerance). No physical force inference.',
                    motion='Chest-relative wrists with yaw removed. Yaw is root heading, not spine rotation. '
                           'Upper-body proxy is open-eye midpoint RMS after root shift and yaw removal. '
                           'Foot proxy uses horizontal ankle travel only. Both frames within 15 mm of '
                           'per-foot window P05 height. Skip clipped dt, gaps and walk transitions.'),
        time=dict(window_s=seconds(window), interrupted_s=seconds(study & stop),
                  unavailable_s=seconds(study & ~window & ~stop), invalid_eyes_s=seconds(window & ~eyes),
                  uncommanded_s=seconds(window & (d['aimed'] == 0)), half_at_s=float(midpoint)),
        common_view=common,
        gaze=dict(focus=gaze(focus, window), aimed_focus=gaze(focus, window & (d['aimed'] > 0)),
                  selected=gaze(selected, window & known), requested=gaze(requested, named),
                  focus_to_requested_deg=quantile(view.angle(focus-eye, requested-eye), dt*named*eyes),
                  outside_reach=gaze(selected, window & known & ~planned)),
        hand=dict(submitted=hand_eye(submit), contact=hand_eye(contact), pushed=hand_eye(pushed),
                  counts={k: counts[k] for k in ('contact', 'empty', 'interrupted', 'invalid', 'censored')},
                  completed=completed, empty_rate=counts['empty']/completed if completed else None,
                  empty_submitted_s=sum(a['submitted_s'] for a in attempts if a['status'] == 'empty'),
                  invalid_receipt_frames=int(bad.sum()), attempts=attempts),
        foot_ceiling_m=low, first_half=motion(d, window & (t < midpoint), contiguous, low),
        second_half=motion(d, window & (t >= midpoint), contiguous, low))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directories', type=Path, nargs='+')
    for root in parser.parse_args().directories:
        try:
            data = view.read(root/'study41.csv')
            # Exclude ticks after recording. A final incomplete reach can have
            # a real touch but must never count as a completed stroke.
            if (root/'decode.json').is_file():
                end = json.loads((root/'decode.json').read_text(encoding="utf-8-sig"))['seconds']
                within = (data['t'] >= 0) & (data['t'] < end)
                data = {k:v[within] for k,v in data.items()}
            report = measure(data, view.read(root/'features41.csv'))
            data = json.dumps(report, indent=2, allow_nan=False)
            (root/'r42_measure.json').write_text(data+'\n', encoding='utf-8')
        except (ValueError, KeyError, OSError) as err:
            parser.error(f'{root}: {err}')
        hand = report['hand']
        print(root.name, 'window_s', round(report['time']['window_s'], 2),
              'requested_deg', report['gaze']['requested']['median_deg'],
              'contact_deg', {k: hand['contact'][k]['median_deg'] for k in ('target', 'tip')},
              'attempts', hand['counts'], 'invalid_receipt_frames', hand['invalid_receipt_frames'])


if __name__ == '__main__':
    main()

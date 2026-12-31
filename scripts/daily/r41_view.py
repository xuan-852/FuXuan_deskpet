"""Compare R41 captures via committed eye/hand geometry, without planner labels.

python -B scripts/daily/r41_view.py path1 [path2 ...]
Each path contains study41.csv and features41.csv. The view41.json report
measures geometric alignment, not recognition, occlusion or intent.
"""
import argparse
import csv
import json
from pathlib import Path

import numpy as np


def read(path):
    with path.open(encoding='utf-8-sig', newline='') as stream:
        reader = csv.reader(stream)
        header = next(reader, [])
        # Some builds logged both right foot height and ray Y as 'ry'.
        if 'rx' in header and 'rz' in header:
            i = header.index('rx')
            if header[i + 1:i + 3] in (['ry', 'rz'], ['rayY', 'rz']):
                header[i + 1] = 'rayY'
        if len(header) != len(set(header)):
            raise ValueError(f'{path}: ambiguous column names')
        rows = list(reader)
        if not rows or any(len(row) != len(header) for row in rows):
            raise ValueError(f'{path}: empty or incomplete capture')
        return {key: np.asarray(col, dtype=str if key == 'phase' else float)
                for key, col in zip(header, zip(*rows))}


def unit(a):
    return a / np.maximum(np.linalg.norm(a, axis=-1, keepdims=True), 1e-10)


def angle(a, b):
    return np.degrees(np.arccos(np.clip((unit(a) * unit(b)).sum(axis=-1), -1, 1)))


def runs(mask):
    edges = np.flatnonzero(np.diff(np.r_[False, mask, False]))
    return list(zip(edges[::2], edges[1::2]))


def dwell(mask, ids, continuous, dt):
    """Flag when the same nearest feature has held alignment for 100 ms."""
    elapsed = 0.
    stable = np.zeros_like(mask)
    for i in range(len(dt)):
        if not continuous[i] or ids[i] != ids[i-1]:
            elapsed = 0.
        elapsed = elapsed + dt[i] if mask[i] else 0.
        stable[i] = elapsed >= .1 - 1e-7
    return stable


def measure(d, table):
    required = ('frame t phase permit blocked missing visible shift yaw cx cy cz r qx qy qz qw '
                'wx wy wz ux uy uz submitted stepX stepY stepZ eyes ex ey ez rx rayY rz aimed dt').split()
    if set(required) - d.keys():
        raise ValueError(f"study41.csv needs {sorted(set(required) - d.keys())}")
    if any(not np.isfinite(d[k]).all() for k in required if k != 'phase'):
        raise ValueError('non-finite observations')
    t, dt = d['t'], d['dt']
    if (np.any(np.diff(t) < 0) or np.any(np.diff(d['frame']) <= 0)
            or np.any(dt < 0) or np.any(dt > .06001)):
        raise ValueError('non-monotone frames or invalid simulation dt')
    continuous = np.r_[False, (np.diff(d['frame']) == 1) & (np.diff(t) < .1)] & (dt > 0)
    show = d['phase'] == 'Show'
    interrupted = (d['blocked'] > 0) | (d['missing'] > 0)
    allowed = show & ~interrupted & (d['permit'] > 0)
    # Measure41 starts advancing ShowTime one frame after the release.
    engaged = show & (np.cumsum(dt * allowed * np.r_[False, show[:-1]]) > 3.8)
    window = engaged & allowed & (d['visible'] >= .5) & (dt > 0)
    if not window.any():
        raise ValueError('no usable study window')

    def vec(keys):
        return np.column_stack([d[k] for k in keys.split()])

    eye, ray = vec('ex ey ez'), vec('rx rayY rz')
    centre, q = vec('cx cy cz'), vec('qx qy qz')[:, None, :]
    if np.any(abs(np.linalg.norm(vec('qx qy qz qw')[window], axis=1)-1) > .001):
        raise ValueError('invalid feature rotation')
    p = np.column_stack([table[k] for k in 'xyz'])[None, :, :]
    labels = table['id'].astype(int)
    if not np.isfinite(p).all() or len(set(labels)) != len(labels):
        raise ValueError('invalid features41.csv')
    # Use the same pre-advance quaternion as the logged contact point.
    radial = (p + 2*np.cross(q, np.cross(q, p) + d['qw'][:, None, None]*p)) * d['r'][:, None, None]
    delta = centre - eye
    toward = radial + delta[:, None, :]
    distance = np.linalg.norm(toward, axis=2)
    facing = (unit(radial) * unit(-delta[:, None, :])).sum(axis=2)
    # Reconstruct R41Notice's loose visibility envelope for both policies.
    candidate = (distance > .13) & (distance < 2.6) & (facing > -.93 + .025*1.33)
    errors = np.where(candidate, angle(ray[:, None, :], toward), np.inf)
    nearest = errors.min(axis=1)
    ids = labels[errors.argmin(axis=1)]
    centre_error = angle(ray, delta)
    observed = window & (d['eyes'] > 0) & (abs(np.linalg.norm(ray, axis=1)-1) < .001)
    valid = observed & np.isfinite(nearest)
    aimed = d['aimed'] > 0
    close = valid & (nearest <= 5)
    stable = dwell(close, ids, continuous, dt)
    stable10 = dwell(valid & (nearest <= 10), ids, continuous, dt)
    aimed_stable = dwell(close & aimed, ids, continuous, dt)
    push = window & (d['submitted'] > 0) & (np.linalg.norm(vec('stepX stepY stepZ'), axis=1) > 0)

    def seconds(mask):
        return float(dt[mask].sum())

    def share(mask, base=window):
        return seconds(mask & base)/seconds(base) if base.any() else None

    def median(values, mask):
        if not mask.any():
            return None
        index = np.flatnonzero(mask)[np.argsort(values[mask])]
        return float(values[index[np.searchsorted(np.cumsum(dt[index]), seconds(mask)/2)]])

    def wrist(keys):
        # Wrists are chest-relative in world axes. Undo whole-body yaw first.
        x, y, z = vec(keys).T
        a = np.radians(d['yaw'])
        local = np.column_stack((x*np.cos(a)-z*np.sin(a), y, x*np.sin(a)+z*np.cos(a)))[window]
        mean = np.average(local, axis=0, weights=dt[window])
        return float(np.sqrt(np.average(((local-mean)**2).sum(axis=1), weights=dt[window])))

    shift = d['shift']
    # Require actual translation in addition to the side change so moving
    # the exhibit past a stationary character cannot count as her crossing.
    crossings = []
    last = prev = None
    for i in np.flatnonzero(window):
        if last is not None and (i != prev+1 or not continuous[i]):
            last = None
        prev = i
        if abs(shift[i]-centre[i, 0]) < .12:
            continue
        if last is not None and (shift[i]-centre[i, 0])*(shift[last]-centre[last, 0]) < 0:
            moved, art = shift[i]-shift[last], centre[i, 0]-centre[last, 0]
            if abs(moved) >= .20 and abs(moved) > abs(art):
                crossings.append(dict(t=float(t[i]), body_m=float(moved), exhibit_m=float(art)))
        last = i

    recovery = []
    stops = runs(show & interrupted)
    for k, (start, end) in enumerate(stops):
        limit = stops[k+1][0] if k+1 < len(stops) else len(dt)

        def latency(mask):
            hits = np.flatnonzero(mask[end:limit])
            return float(t[end+hits[0]]-t[end]) if len(hits) else None

        recovery.append(dict(start_s=float(t[start]), clear_s=float(t[end]) if end < len(dt) else None,
                             blocked=bool(d['blocked'][start:end].any()), missing=bool(d['missing'][start:end].any()),
                             observation_s=latency(observed), stable5_s=latency(stable), stable10_s=latency(stable10),
                             aimed_stable5_s=latency(aimed_stable), push_s=latency(push)))

    return dict(
        method='Post-offer ShowTime > 3.8 s, permit, opacity >= 0.5. Fractions use simulation dt over '
               'that window unless conditional. Nearest eligible detail by eye-ray angle, no occlusion test. '
               'Stable5/10 = same nearest ID within 5/10 deg for >=100 ms. Recovery uses wall seconds since '
               'clear until next interruption or end. Null means unobserved.',
        window_s=seconds(window), open_eye_fraction=share(observed), measured_fraction=share(valid),
        aimed_fraction=share(valid & aimed), nearest_median_deg=median(nearest, valid),
        centre_median_deg=median(centre_error, observed),
        coverage={str(deg): share(valid & (nearest <= deg)) for deg in (5, 10, 23)},
        within5_conditional=share(close, valid), aimed_within5=share(close & aimed),
        centre_within5=share(observed & (centre_error <= 5)),
        front_within5=share(valid & ((errors <= 5) & (facing >= 0)).any(axis=1)),
        stable5_ids=sorted(set(ids[stable].tolist())), stable5_runs=len(runs(stable)),
        stable10_ids=sorted(set(ids[stable10].tolist())), stable10_runs=len(runs(stable10)),
        aimed_stable5_ids=sorted(set(ids[aimed_stable].tolist())),
        shift_span_m=float(np.ptp(shift[window])), yaw_span_deg=float(np.ptp(d['yaw'][window])),
        crossings=crossings, left_wrist_rms_m=wrist('wx wy wz'), right_wrist_rms_m=wrist('ux uy uz'),
        recovery=recovery)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('paths', nargs='+', type=Path)
    for path in parser.parse_args().paths:
        root = path.parent if path.is_file() else path
        try:
            report = measure(read(root/'study41.csv'), read(root/'features41.csv'))
            content = json.dumps(report, indent=2, allow_nan=False)
            (root/'view41.json').write_text(content+'\n', encoding='utf-8')
        except (ValueError, OSError, KeyError) as exc:
            parser.error(f'{root}: {exc}')
        print(root.name, 'coverage', {k: round(v, 3) for k, v in report['coverage'].items()},
              'stable5', report['stable5_ids'], 'shift_m', round(report['shift_span_m'], 3),
              'crossings', len(report['crossings']), 'recovery', report['recovery'])


if __name__ == '__main__':
    main()

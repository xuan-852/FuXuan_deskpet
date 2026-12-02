"""Collect measured daily-motion transitions from recorded BVH takes."""
import argparse
from collections import Counter, defaultdict
import hashlib
import json
from pathlib import Path
import re
import zipfile

import numpy as np

from prepare_training_data import (PIPELINE, TARGET_FPS, check_ankles, frame_velocities,
                                   validate_manifest)
from clean import load_source, process_clip, standing_reference
from rig import load_rig


def label(clip, hint):
    velocity = frame_velocities(clip)
    speed = np.linalg.norm(velocity[:, :2], axis=1)
    heading = np.degrees(np.unwrap(clip['root_yaw']))
    start_speed, end_speed = speed[1:10].mean(), speed[-12:].mean()
    evidence = dict(start_speed=float(start_speed), end_speed=float(end_speed),
                    median_speed=float(np.median(speed)), turn_degrees=float(heading[-1]))
    if hint == 'stop' and start_speed >= .20 and end_speed <= .075:
        moving = np.flatnonzero(speed >= .20)
        if moving.size and moving[-1] <= len(speed) - 10:
            return 'stop', 'recorded_walk_to_stand', [0., 0., 0.], evidence
    if hint == 'turn' and abs(heading[-1]) >= 22 and .12 <= np.median(speed) <= .80:
        if np.abs(velocity[-12:, 2]).mean() < .35 and abs(heading[-1] - heading[-12]) < 6:
            action = 'turn_right' if heading[-1] > 0 else 'turn_left'
            target = np.median(velocity[len(speed)//4:3*len(speed)//4], axis=0)
            target[2] = np.radians(heading[-1]) * TARGET_FPS / len(speed)
            return action, 'slow_turn_to_steady_heading', target.tolist(), evidence
    if hint in {'shift', 'gesture'} and np.percentile(speed, 90) <= .16 and abs(heading[-1]) < 15:
        bones = ('Hips',) if hint == 'shift' else ('LeftUpperArm', 'RightUpperArm', 'LeftLowerArm', 'RightLowerArm')
        indices = [clip['human_names'].index(bone) for bone in bones]
        rotation = clip['local_quaternions'][:, indices]
        dots = np.abs((rotation * rotation[:1]).sum(axis=-1)).clip(0, 1)
        excursion = float(np.percentile(np.degrees(2 * np.arccos(dots)).max(axis=1), 90))
        hips_span = float(np.ptp(clip['hips_position'][:, 0]))
        evidence.update(excursion_degrees=excursion, hips_lateral_span=hips_span)
        if hint == 'shift' and (excursion >= 2 or hips_span >= .008):
            return 'idle', 'standing_weight_shift', [0., 0., 0.], evidence
        if hint == 'gesture' and 4 <= excursion <= 28:
            return 'idle', 'low_amplitude_gesture', [0., 0., 0.], evidence
    return None


def collect(base, archives, output):
    config = json.loads(base.read_text(encoding='utf-8-sig'))
    entries = config['clips']
    sources = json.loads((PIPELINE.parents[1] / 'motion_gen/config/n1_daily_v1.json').read_text(encoding='utf-8'))['sources']
    config.setdefault('sources', {}).update(sources)
    spans = defaultdict(list)
    for entry in entries:
        spans[entry['sha256']].append((entry['trim_start'], entry['trim_end']))
    rig = load_rig(PIPELINE / 'config/fuxuan_rig.json')
    counts, rejected = Counter(), Counter()

    def admit(path, metadata, reference, hint, windows, expected_digest):
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        if digest != expected_digest:
            raise ValueError(f'Source hash mismatch: {path}')
        for first, last in windows:
            if any(first <= end and start <= last for start, end in spans[digest]):
                continue
            clip = process_clip(path.stem, path, rig, first, last, False, 'walk', TARGET_FPS,
                                reference=reference, source_layout=metadata['layout'])
            if clip['frameCount'] < 24:
                continue
            result = label(clip, hint)
            if result is None:
                rejected[hint] += 1
                continue
            try:
                check_ankles(path.stem, clip['local_quaternions'], config['max_ankle_step_deg'])
            except ValueError:
                rejected['ankle'] += 1
                continue
            action, subtype, intent, evidence = result
            entry = dict(metadata, name=f'daily_v5_{path.stem}_{first}', sha256=digest,
                         path=path.relative_to(base.parent).as_posix(), source_take=path.stem,
                         trim_start=first, trim_end=last, action=action, subtype=subtype,
                         intent=intent, measurements=evidence)
            entries.append(entry)
            spans[digest].append((first, last))
            counts[f"{entry['split']}/{subtype}"] += clip['frameCount']

    # Leave Female1 and the original audit histories sealed.
    for performer, split in [('Male1', 'train'), ('Male2', 'validation')]:
        key = f'accad-{performer.lower()}'
        reference_entry = next(e for e in entries if e['name'] == config['standing_references'][key])
        reference = standing_reference(base.parent / reference_entry['path'], reference_entry['trim_start'],
                                       reference_entry['trim_end'], source_layout='accad')
        archive = archives / f'ACCAD-{performer}_bvh.zip'
        provenance = sources['accad']['archives'][performer]
        if hashlib.sha256(archive.read_bytes()).hexdigest() != provenance['sha256']:
            raise ValueError(f'ACCAD archive hash mismatch: {archive}')
        with zipfile.ZipFile(archive) as bundle:
            for member in bundle.namelist():
                name = Path(member).name
                if not name.startswith(performer) or not name.lower().endswith('.bvh'):
                    continue
                if re.search(r'Walk(?:Back\w*)?ToStand', name):
                    hint = 'stop'
                elif re.search(r'Walk(?:To)?Turn(?:Left|Right)(?:45|90)', name):
                    hint = 'turn'
                elif 'Sway' in name:
                    hint = 'shift'
                elif re.search(r'SwingArms|LookAround', name):
                    hint = 'gesture'
                else:
                    continue
                path = base.parent / 'raw_accad' / name
                recorded_bytes = bundle.read(member)
                if not path.exists():
                    path.write_bytes(recorded_bytes)
                take = load_source(path)
                short = round(take.fps * 2.4)
                step = max(1, round(take.fps * .4))
                windows = [(i, i + short - 1) for i in range(0, take.frame_count - short + 1, step)]
                if not windows and take.frame_count / take.fps >= .85:
                    windows = [(0, take.frame_count - 1)]
                admit(path, dict(layout='accad', source_url=provenance['url'], license='CC-BY-3.0',
                                 attribution='Advanced Computing Center for the Arts and Design, The Ohio State University',
                                 group_id=key, split=split, standing_reference=key), reference, hint, windows,
                      hashlib.sha256(recorded_bytes).hexdigest())

    neutral = next(e for e in entries if e['name'] == config['standing_references']['100style'])
    reference = standing_reference(base.parent / neutral['path'], neutral['trim_start'], neutral['trim_end'],
                                   source_layout='100style')
    metadata = base.parent / 'raw_100style/meta/raw_files_metadata.json'
    groups = {e['group_id']: e['split'] for e in entries}
    for source in json.loads(metadata.read_text(encoding='utf-8-sig')):
        if not source.get('ok') or source['license'] != 'CC BY 4.0':
            continue
        path = base.parent / 'raw_100style/bvh' / source['file']
        style, kind = path.stem.rsplit('_', 1)
        if kind not in {'ID', 'FW', 'TR1'}:
            continue
        group = f'100style-{style}'
        split = groups.get(group, 'train')
        if split == 'test':
            continue
        fps, size = source['source_fps'], source['source_frames']
        if kind == 'ID':
            hint = 'gesture' if style in {'PendulumHands', 'GracefulArms', 'OnPhoneLeft', 'OnPhoneRight'} else 'shift'
            begin, end = round(fps * 8), size - round(fps * 5)
        else:
            hint = 'stop'
            begin, end = max(0, size - round(fps * 9)), size
        short, step = round(fps * 2.4), round(fps * .4)
        windows = [(i, i + short - 1) for i in range(begin, end - short + 1, step)]
        admit(path, dict(layout='100style', source_url=source['source_url'], license='CC-BY-4.0',
                         attribution=source['attribution'], group_id=group, split=split), reference, hint, windows,
              source['sha256'])
    validate_manifest(entries)
    output.write_text(json.dumps(config, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print('Added frames by split and subtype:', dict(counts), 'Rejected windows:', dict(rejected), flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('base', type=Path)
    parser.add_argument('archives', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    collect(args.base, args.archives, args.output)

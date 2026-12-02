"""Add observed desktop-speed gait from 100STYLE, with entire styles held out."""
import argparse
from collections import Counter, defaultdict
import csv
import hashlib
import html
import json
from pathlib import Path
import re

import numpy as np

from collect_daily_transitions import label
from prepare_training_data import PIPELINE, TARGET_FPS, check_ankles, frame_velocities, validate_manifest
from clean import load_source, process_clip, standing_reference
from rig import load_rig


def collect(base, output):
    config = json.loads(base.read_text(encoding='utf-8-sig'))
    entries = config['clips']
    spans = defaultdict(list)
    groups = {}
    for entry in entries:
        spans[entry['sha256']].append((entry['trim_start'], entry['trim_end']))
        groups[entry['group_id']] = entry['split']
    source = base.parent / 'raw_100style'
    page = (source / 'meta/100style_index.html').read_text(encoding='utf-8')
    urls = {name: html.unescape(url) for url, name in re.findall(r'<a href="([^"]+)">([^<]+\.bvh)</a>', page)}
    with (source / 'meta/Frame_Cuts.csv').open(encoding='utf-8-sig', newline='') as stream:
        cuts = {row['STYLE_NAME']: row for row in csv.DictReader(stream)}
    neutral = next(entry for entry in entries if entry['name'] == config['standing_references']['100style'])
    reference = standing_reference(base.parent / neutral['path'], neutral['trim_start'], neutral['trim_end'],
                                   source_layout='100style')
    rig = load_rig(PIPELINE / 'config/fuxuan_rig.json')
    added = Counter()
    styles = {'Neutral', 'ArmsBySide', 'StartStop', 'ArmsFolded', 'CrowdAvoidance', 'GracefulArms',
              'Old', 'FairySteps', 'SlideFeet', 'Tiptoe', 'TogetherStep'}
    for path in sorted((source / 'bvh').glob('*.bvh')):
        style, kind = path.stem.rsplit('_', 1)
        if style not in styles or style not in cuts or path.name not in urls or kind not in {'FW', 'TR1', 'SW'}:
            continue
        group = f'100style-{style}'
        split = groups.get(group, 'test' if style in {'Old', 'FairySteps'} else 'train')
        if split == 'test' and style not in {'Old', 'FairySteps'}:
            continue
        take = load_source(path)
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        start_cut, end_cut = (cuts[style][f'{kind}_{key}'] for key in ('START', 'STOP'))
        if not start_cut.isdigit() or not end_cut.isdigit():
            continue
        start_cut, end_cut = int(start_cut), min(int(end_cut), take.frame_count - 1)
        length = round(2.8 * take.fps)
        # Check the recorded deceleration near the end before screening the steady sections.
        starts = list(range(max(0, end_cut - 2 * length), min(end_cut + length, take.frame_count - length),
                            max(1, round(.45 * take.fps))))
        starts += list(range(start_cut, end_cut - length + 1, length))
        for first in dict.fromkeys(starts):
            last = first + length - 1
            if any(first <= end and start <= last for start, end in spans[digest]):
                continue
            clip = process_clip(path.stem, path, rig, first, last, False, 'walk', TARGET_FPS,
                                reference=reference, source_layout='100style', parsed_source=take)
            velocity = frame_velocities(clip)
            speed = np.linalg.norm(velocity[1:, :2], axis=1)
            median = float(np.median(speed))
            turn = float(np.degrees(clip['root_yaw'][-1]))
            measured = dict(median_speed=median, turn_degrees=turn,
                            start_speed=float(speed[:9].mean()), end_speed=float(speed[-12:].mean()))
            target = np.median(velocity[1:], axis=0).tolist()
            stop = label(clip, 'stop')
            settled_turn = label(clip, 'turn') if abs(turn) >= 22 else None
            if stop and .26 <= measured['start_speed'] <= .46:
                action, subtype, target, _ = stop
            elif .26 <= median <= .46 and target[1] >= .22 and abs(target[0]) < .12:
                if abs(turn) < 10 and np.percentile(speed, 10) > .17:
                    action, subtype = 'walk', 'desktop_speed_straight'
                    target[2] = 0.
                elif settled_turn:
                    action, subtype, target, _ = settled_turn
                else:
                    continue
            else:
                continue
            try:
                check_ankles(path.stem, clip['local_quaternions'], config['max_ankle_step_deg'])
            except ValueError:
                continue
            entries.append(dict(name=f'daily_v6_{path.stem}_{first}', path=path.relative_to(base.parent).as_posix(),
                                sha256=digest, source_url=urls[path.name], license='CC-BY-4.0',
                                attribution='The 100STYLE Dataset - Ian Mason', layout='100style',
                                group_id=group, split=split, source_take=path.stem, trim_start=first, trim_end=last,
                                action=action, subtype=subtype, intent=target, measurements=measured))
            spans[digest].append((first, last))
            added[split, subtype] += 1
    validate_manifest(entries)
    output.write_text(json.dumps(config, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    for (split, subtype), count in sorted(added.items()):
        print(split, subtype, count, flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('base', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    collect(args.base, args.output)

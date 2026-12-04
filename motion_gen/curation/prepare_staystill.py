"""Retarget blind StayStill source intervals using same-subject idle calibration."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re
from zipfile import ZipFile

import numpy as np

from build_expansion_batch import (CORE_BONES, REPO_ROOT, load_rig, load_source,
                                   retarget_candidate, standing_reference, validate_pose_rows)
from staystill_rights import verify


ARCHIVE_MD5 = '5e07aef93361ea61edcfef66abf82006'  # Published by Zenodo for this dataset version.


def prepare(batch, root, *, out=None, clip_ids=(), preserve_elbow_flexion=False):
    source_manifest = batch / 'provenance.json'
    manifest_bytes = source_manifest.read_bytes()
    data = json.loads(manifest_bytes.decode('utf-8-sig'))
    records = {row['clip_id']: row for row in data['clips']}
    if len(records) != len(data['clips']) or len(set(clip_ids)) != len(clip_ids):
        raise ValueError('Duplicate clip IDs')
    if not set(clip_ids) <= records.keys():
        raise ValueError('Unknown clip ID')
    data['clips'] = [records[cid] for cid in clip_ids] if clip_ids else data['clips']
    if any(not re.fullmatch(r'[A-Z0-9a-z_-]+', row['clip_id']) for row in data['clips']):
        raise ValueError('Invalid clip ID')
    if out is None and (preserve_elbow_flexion or clip_ids):
        raise ValueError('Filtered or changed retarget batches require a separate --out')
    root = root.resolve()
    archive_path = root / 'staystill.zip'
    with archive_path.open('rb') as file:
        if hashlib.file_digest(file, 'md5').hexdigest() != ARCHIVE_MD5:
            raise ValueError('StayStill archive does not match the published record')
    out = batch if out is None else out.resolve()
    if out != batch.resolve():
        out.mkdir(parents=True, exist_ok=False)
    elif preserve_elbow_flexion or clip_ids:
        raise ValueError('Expected a different output directory')
    data.update(batch_id=out.name, parent_provenance_sha256=hashlib.sha256(manifest_bytes).hexdigest())
    rig = load_rig(REPO_ROOT / 'tools/motion_pipeline/config/fuxuan_rig.json')
    dest = out / 'clips'
    dest.mkdir(exist_ok=True)
    references = out / 'calibration'
    references.mkdir(exist_ok=True)
    refs, errors, counts = {}, {}, Counter()
    with ZipFile(archive_path) as archive:
        for row in data['clips']:
            verify(row)
            actor = row['group_id'].split('-')[1]
            path = Path(row['source_path']).resolve()
            source_member = path.relative_to(root).as_posix()
            if (hashlib.sha256(path.read_bytes()).hexdigest() != row['source_sha256'] or
                    hashlib.sha256(archive.read(source_member)).hexdigest() != row['source_sha256']):
                raise ValueError(f'Source changed: {path.name}')
            if actor not in refs:
                member = f'lafan/idle/idle_{actor}.bvh'
                content = archive.read(member)
                ref = references / Path(member).name
                ref.write_bytes(content)
                refs[actor] = (standing_reference(ref, 0, 30, source_layout=row['layout']),
                               hashlib.sha256(content).hexdigest())
            cid = row['clip_id']
            row.pop('normalized_npz', None)
            row.pop('integrity', None)
            row['review_status'] = 'pending'
            reference, reference_sha = refs[actor]
            try:
                pose = retarget_candidate(dict(row, category_hint='idle'), load_source(path), rig, reference,
                                          preserve_elbow_flexion=preserve_elbow_flexion)
                integrity = validate_pose_rows(pose)
            except ValueError as error:
                errors[cid] = str(error)
                continue
            target = dest / f'{cid}.npz'
            rights = {k: row[k] for k in ('source_sha256', 'source_url', 'attribution', 'license_tag',
                                          'license_notice', 'license_sha256', 'group_id', 'split')}
            np.savez_compressed(target, poses=pose, fps=np.int32(30), bone_names=np.array(CORE_BONES),
                                source_interval=np.array([row['start_frame'], row['end_frame']]),
                                reference_sha256=reference_sha, preserve_elbow_flexion=preserve_elbow_flexion, **rights)
            row.update(normalized_npz=str(target.resolve()), support='floor', integrity=integrity,
                       reference_sha256=reference_sha, preserve_elbow_flexion=preserve_elbow_flexion)
            counts[row['split']] += 1
    manifest = out / 'provenance.json'
    tmp = manifest.with_suffix('.tmp')
    tmp.write_text(json.dumps(data, indent=2), encoding='utf-8')
    tmp.replace(manifest)
    report = dict(passed=dict(counts), failed=errors)
    (out / 'normalization-report.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('batch', type=Path)
    parser.add_argument('--root', type=Path, default=REPO_ROOT / 'motion_gen/data/raw_staystill')
    parser.add_argument('--out', type=Path)
    parser.add_argument('--clip', action='append', default=[])
    parser.add_argument('--preserve-elbow-flexion', action='store_true')
    args = parser.parse_args()
    print(json.dumps(prepare(args.batch, args.root, out=args.out, clip_ids=args.clip,
                             preserve_elbow_flexion=args.preserve_elbow_flexion), indent=2))

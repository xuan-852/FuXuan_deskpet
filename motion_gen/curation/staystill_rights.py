"""Validate the rights and official subject partition of a StayStill clip."""
import hashlib
from pathlib import Path

NOTICE_SHA = '8576bac1dc9f045837d8f2d43286f255a85e85200cbc0841afa642ea31b9998a'
SOURCE = 'https://doi.org/10.5281/zenodo.18741736'
VALIDATION = {8, 19, 21, 38, 40}
TEST = {2, 6, 9, 10, 15, 22, 23, 28, 43, 45}


def verify(row):
    actor = int(Path(row['source_name']).stem.rsplit('_', 1)[1])
    split = 'validation' if actor in VALIDATION else 'test' if actor in TEST else 'train'
    if actor not in range(50) or row['group_id'] != f'staystill-{actor:02}' or row['split'] != split:
        raise ValueError('StayStill performer or partition mismatch')
    if (row['dataset'] != 'StayStill' or row['license_tag'] != 'MIT-publishable' or
            row['source_url'] != SOURCE or not row['attribution'] or row['license_sha256'] != NOTICE_SHA or
            hashlib.sha256(Path(row['license_notice']).read_bytes()).hexdigest() != NOTICE_SHA):
        raise ValueError('StayStill license provenance mismatch')


def publishable(row):
    if row.get('license_tag') == 'MIT-publishable':
        verify(row)
        return True
    return row.get('license_tag') == 'CC-BY-4.0-publishable'

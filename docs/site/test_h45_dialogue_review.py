import copy
import json
from pathlib import Path
import unittest

import h45_dialogue_review as review


class DialogueReview(unittest.TestCase):
    def setUp(self):
        self.tracks = json.loads(review.SCENES.read_bytes())['tracks']
        self.key = {}
        self.report = {
            'meta': dict(synthetic_smoke=False, guard_enabled=True, model_name='qwen3:8b',
                         scenarios_lf_sha256=review.QUESTIONS),
            'runs': [],
        }
        for track in self.tracks:
            for method in review.METHODS:
                code = 'P%02d' % (6 - len(self.key))
                info = dict(track_id=track['track_id'], scheme=method, guard_enabled=True)
                self.key[code] = dict(info)
                turns = [dict(turn_index=i, user=t['user'], role_letter=t['role'],
                              role_display_name=review.ROLES[t['role']],
                              generated_by_model='preset_assistant' not in t,
                              assistant_visible=t.get('preset_assistant', code + str(i)),
                              raw_assistant='NEVER_SHOW', guard={'state': 'SECRET'})
                         for i, t in enumerate(track['turns'], 1)]
                self.report['runs'].append(dict(info, shared_card=track['shared_card'], turns=turns))

    def test_only_visible_fields(self):
        data = review.project(self.report, self.tracks, self.key)
        text = json.dumps(data)
        for private in ['NEVER_SHOW', 'SECRET', *review.METHODS.keys()]:
            self.assertNotIn(private, text)
        self.assertEqual(data['tracks'][0]['samples'][0]['code'], 'P04')
        for track in data['tracks']:
            self.assertEqual(len(track['samples']), 3)
            for sample in track['samples']:
                self.assertEqual(len(sample['turns']), 8)
                self.assertEqual([i for i, t in enumerate(sample['turns']) if t['preset']], [6])
                self.assertEqual(sample['turns'][7]['reply'], sample['code']+'8')

    def test_reject_mismatches(self):
        for change in [lambda d: d['runs'].pop(), lambda d: d['meta'].update(synthetic_smoke=True),
                       lambda d: d['runs'][0]['turns'][6].update(generated_by_model=True),
                       lambda d: d['runs'][0]['turns'][0].update(user='Unseen'),
                       lambda d: d['runs'][1]['turns'][4].update(role_letter='A'),
                       lambda d: d['runs'][3]['turns'][-1].update(assistant_visible='')]:
            report = copy.deepcopy(self.report)
            change(report)
            with self.assertRaises(ValueError):
                review.project(report, self.tracks, self.key)
        with self.assertRaises(ValueError):
            review.read_rounds(review.SCENES, Path('.'))

    def test_public_build_omits_development_material(self):
        d = review.SITE/'dist'
        if not all((d/name).exists() for name in ['manual.html','index.html']):
            self.skipTest('both builds required')
        for needle in ['lt-pm-card', '阳台上的薄荷', '一碗没调好的汤']:
            self.assertIn(needle, (d/'index.html').read_text('utf8'))
            self.assertNotIn(needle, (d/'manual.html').read_text('utf8'))

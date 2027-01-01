"""Windows-only. Run in an isolated scratch task, with TEMP set to that task."""
import contextlib
import importlib.util
import io
import json
import os
from pathlib import Path
import sys
import tempfile
import time
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('cleanup', Path(__file__).with_name('scratch_cleanup.py'))
tool = importlib.util.module_from_spec(spec)
spec.loader.exec_module(tool)


@unittest.skipUnless(os.name == 'nt', 'NTFS integration')
class CleanupTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        patches = patch.multiple(tool, ROOT=root, APP=root / 'app', protect=lambda: set())
        patches.start()
        self.addCleanup(patches.stop)
        tool.APP.mkdir()
        self.task = root / '20240101-Test'
        self.task.mkdir()
        self.manifest = self.task / 'MANIFEST.json'
        self.manifest.write_text(json.dumps(dict(owner='test', task='test', created='2024-01-01',
                                                  expires='2024-01-02T15:20:00+08:00')))
        self.source = self.task / 'camera.raw'
        self.source.write_bytes(b'raw')
        self.age()
        self.movie = self.task / 'rain.mp4'
        for p in ('camera.json', 'samples.csv', 'inputs.json', 'rain.mp4'):
            (self.task / p).write_bytes(b'fixture')
        self.key = self.source.relative_to(root).as_posix()
        self.output = root / tool.REPORT

    def age(self):
        ts = time.time() - 604800
        os.utime(self.source, times=(ts, ts))

    def approve(self, **override):
        rec = dict(approved=True, references_clear=True, full_decode=True, first_middle_last=True,
                   frames=5, movie='rain.mp4', identity=list(tool.identity(self.source.stat())),
                   sha256=tool.sha(self.source), manifest_sha256=tool.sha(self.manifest),
                   evidence={p.name: tool.sha(p) for p in self.task.iterdir() if p.is_file() and p != self.source})
        rec.update(override)
        (tool.APP / 'approved-recordings.json').write_text(json.dumps({self.key: rec}))

    def check_run(self, code=0, scheduled=True):
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(tool.execute(scheduled), code)

    def test_dry_and_unapproved(self):
        self.check_run()
        self.assertTrue(self.source.exists())
        self.approve()
        self.output.unlink()
        self.check_run(scheduled=False)
        self.assertTrue(self.source.exists())
        self.assertFalse(self.output.exists())

    def test_positive_and_second_run(self):
        self.approve()
        self.check_run()
        self.assertFalse(self.source.exists())
        self.assertTrue(self.movie.exists() and self.manifest.exists())
        history = (tool.APP / 'retirements.jsonl').read_text().splitlines()
        self.assertEqual([json.loads(x)['event'] for x in history], ['verified-pending', 'retired'])
        self.assertIn('retired=1', self.output.read_text(encoding='utf8'))
        self.check_run()
        self.assertIn('retired=0', self.output.read_text(encoding='utf8'))

    def test_protected_and_worktree(self):
        self.approve()
        with patch.object(tool, 'protect', return_value={self.task.name.casefold()}):
            self.check_run()
        self.assertTrue(self.source.exists())
        nested = self.task / 'nested'
        nested.mkdir()
        (nested / '.git').touch()
        self.check_run()
        self.assertTrue(self.source.exists())

    def test_new_lease(self):
        self.approve()
        with patch.object(tool, 'protect', side_effect=[set(), {self.task.name.casefold()}]):
            self.check_run(1)
        self.assertTrue(self.source.exists())

    def test_late_withdrawal_and_eviction(self):
        for case in ('approval', 'nested', 'movie', 'lease'):
            self.approve()
            original = tool.confirm
            def intervene(task, source, item, st):
                if case == 'approval':
                    (tool.APP / 'approved-recordings.json').write_text('{}')
                elif case == 'nested':
                    (task / 'stage').mkdir(exist_ok=True)
                    (task / 'stage/.keep').touch()
                elif case == 'movie':
                    self.movie.unlink()
                else:
                    self.manifest.write_text('{}')
                original(task, source, item, st)
            with patch.object(tool, 'confirm', side_effect=intervene):
                self.check_run(1)
            self.assertTrue(self.source.is_file())
            self.assertFalse((tool.APP / 'retirements.jsonl').exists())
            (self.task / 'stage/.keep').unlink(missing_ok=True)
            self.movie.write_bytes(b'fixture')

    def test_hashes_and_proof(self):
        for kwargs in [dict(sha256='stale'), dict(movie='../other.mp4'), dict(full_decode=False),
                       dict(manifest_sha256='bad'), dict(identity=[]), dict(references_clear=False)]:
            self.approve(**kwargs)
            self.check_run(1)
            self.assertTrue(self.source.is_file())
        self.approve()
        self.movie.write_bytes(b'changed')
        self.check_run(1)
        self.assertTrue(self.source.is_file())

    def test_hardlink(self):
        self.approve()
        os.link(self.source, tool.ROOT / 'shared')
        self.check_run(1)
        self.assertTrue(self.source.is_file())

    def test_failed_delete(self):
        self.approve()
        with patch.object(tool, 'retire', side_effect=PermissionError('in use')):
            self.check_run(1)
        report = self.output.read_text(encoding='utf8')
        self.assertNotIn('RETIRED', report)
        self.assertIn('errors=1', report)
        self.assertTrue(self.source.exists())

    def test_invalid_dates_and_pins(self):
        for expires in ['not-a-date', '2999-01-01']:
            self.manifest.write_text(json.dumps(dict(owner='x', task='test', created='2024-01-01',
                                                     expires=expires)))
            self.approve()
            self.check_run()
            self.assertTrue(self.source.exists())
        self.manifest.unlink()
        self.check_run()
        self.assertTrue(self.source.exists())

    def test_no_follow(self):
        outside = tool.ROOT / 'outside'
        outside.mkdir()
        junction = self.task / 'redirect'
        self.approve()
        import _winapi
        _winapi.CreateJunction(str(outside), str(junction))
        try:
            self.check_run()
            self.assertTrue(self.source.exists())
        finally:
            junction.rmdir()

    def test_real_ntfs_compression(self):
        self.source.write_bytes(b'x' * 1048576)
        before = tool.allocation(self.source)
        digest = tool.sha(self.source)
        self.assertEqual(tool.compact_one(self.source, self.source.lstat()), digest)
        self.assertLess(tool.allocation(self.source), before)
        self.assertEqual(tool.sha(self.source), digest)

    def test_no_legacy_apply(self):
        with patch.object(sys, 'argv', ['cleanup', '--apply']), contextlib.redirect_stderr(io.StringIO()):
            with self.assertRaises(SystemExit) as err:
                tool.main()
            self.assertEqual(err.exception.code, 2)


if __name__ == '__main__':
    unittest.main()

"""Boundary and negative-sample tests for scripts/daily/check_night.py.

Run:
    python -X utf8 -B scripts/daily/test_check_night.py

Temporary fixtures are deleted after each test. If FX_NIGHT_TEST_TMP is set,
they are created under that directory; if FX_NIGHT_REPORT_DIR is set, selected
machine-readable reports are also written there for review evidence.
"""
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest

import check_night


def _life_bin(path, seconds=6.0, fps=30, times=None, indices=None, total=None,
              requested=None, complete=True):
    count = round(seconds * fps)
    start = 100.0
    if times is None:
        times = [start + i / fps for i in range(count)]
    if indices is None:
        indices = list(range(count))
    if total is None:
        total = count
    if requested is None:
        requested = int(round(seconds))
    stop = start + seconds
    with path.open("wb") as stream:
        stream.write(b"M17B")
        for timestamp, index in zip(times, indices):
            stream.write(struct.pack(
                "<d10i", timestamp, index, 100 + index,
                0, 0, 2, 2, 0, 2, 4, 4))
            stream.write(b"\x00" * (2 * 2 * 4))
        stream.write(struct.pack("<d", float("nan")))
        stream.write(struct.pack("<dii?", stop, total, requested, complete))


def _sha(text):
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


class CheckNightTests(unittest.TestCase):
    def setUp(self):
        parent = os.environ.get("FX_NIGHT_TEST_TMP")
        if parent:
            Path(parent).mkdir(parents=True, exist_ok=True)
        self._tmp = tempfile.TemporaryDirectory(dir=parent)
        self.root = Path(self._tmp.name)
        self.report_dir = os.environ.get("FX_NIGHT_REPORT_DIR")
        if self.report_dir:
            Path(self.report_dir).mkdir(parents=True, exist_ok=True)

    def tearDown(self):
        self._tmp.cleanup()

    def _dump(self, name, report):
        if self.report_dir:
            (Path(self.report_dir) / f"{name}.json").write_text(
                json.dumps(report, ensure_ascii=False, indent=2) + "\n",
                encoding="utf-8")

    def _base_manifest(self, suffix=""):
        version = "build-20261223-a"
        # Both takes are the same build: same bytes under different filenames.
        artifact_sha = _sha("artifact-shared")
        manifest = {
            "schema": "fx-night-evidence/v1",
            "expected_changed": ["occlusion", "daylight"],
            "takes": [
                {
                    "id": "A",
                    "version": version,
                    "build_info": "A.build.json",
                    "build_artifact": "A.artifact",
                    "build_sha256": artifact_sha,
                    "input_source": "native",
                    "input_trace": "A.inputs.jsonl",
                    "recording": "A.life.bin",
                    "duration_s": 6.0,
                    "requested_s": 6,
                    "fps": 30,
                    "variables": {"occlusion": "none", "daylight": 0.8, "seed": 7},
                },
                {
                    "id": "B",
                    "version": version + suffix,
                    "build_info": "B.build.json",
                    "build_artifact": "B.artifact",
                    "build_sha256": artifact_sha,
                    "input_source": "native",
                    "input_trace": "B.inputs.jsonl",
                    "recording": "B.life.bin",
                    "duration_s": 6.0,
                    "requested_s": 6,
                    "fps": 30,
                    "variables": {"occlusion": "30min", "daylight": 0.1, "seed": 7},
                },
            ],
        }
        for name in ("A", "B"):
            (self.root / f"{name}.artifact").write_text("artifact-shared", encoding="utf-8")
            (self.root / f"{name}.build.json").write_text(json.dumps({
                "version": version + (suffix if name == "B" else ""),
                "sha256": artifact_sha,
            }), encoding="utf-8")
            (self.root / f"{name}.inputs.jsonl").write_text(
                json.dumps({"time": 0.1, "source": "native", "kind": "mouse"}) + "\n" +
                json.dumps({"time": 0.2, "source": "hardware", "kind": "key"}) + "\n",
                encoding="utf-8")
            _life_bin(self.root / f"{name}.life.bin")
        return manifest

    def _write_manifest(self, manifest, name="manifest.json"):
        path = self.root / name
        path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
                        encoding="utf-8")
        return path

    def _check(self, manifest, name):
        report = check_night.check(self._write_manifest(manifest))
        self._dump(name, report)
        return report

    def _codes(self, report):
        return {item["code"] for item in report["failures"]}

    def _unverified_codes(self, report):
        return {item["code"] for item in report["unverifiable"]}

    def test_positive_contrast_is_machine_readable_and_clean(self):
        manifest = self._base_manifest()
        (self.root / "unreferenced-secret.txt").write_text("do not read", encoding="utf-8")
        report = self._check(manifest, "positive")
        self.assertTrue(report["ok"], report["failures"])
        self.assertEqual(report["schema"], "fx-night-evidence-report/v1")
        self.assertEqual(report["failures"], [])
        self.assertEqual(report["unverifiable"], [])
        self.assertEqual(len(report["comparisons"]), 1)
        comparison = report["comparisons"][0]
        self.assertEqual(comparison["changed_keys"], ["daylight", "occlusion"])
        self.assertEqual(comparison["same_version"], True)
        self.assertEqual(comparison["same_build"], True)
        self.assertEqual(comparison["build_anchor_kind"], "build_artifact")
        self.assertEqual(comparison["same_build_basis"], "measured_build_artifact_sha256")
        self.assertEqual(report["takes"][0]["recording"]["samples"], 180)
        self.assertEqual(report["takes"][0]["recording"]["footer_lost"], 0)
        self.assertEqual(report["takes"][0]["recording"]["max_gap_ms"], 33.333)
        self.assertTrue(report["takes"][0]["version_verified"])
        self.assertTrue(report["takes"][0]["input"]["consistent"])
        checked = {Path(item["path"]).name for item in report["checked_files"]}
        self.assertIn("A.life.bin", checked)
        self.assertNotIn("unreferenced-secret.txt", checked)
        self.assertGreaterEqual(len(report["limitations"]), 2)

    def test_expected_changed_warns_but_does_not_hide_difference(self):
        manifest = self._base_manifest()
        manifest["expected_changed"] = ["occlusion"]
        report = self._check(manifest, "unexpected-variable")
        self.assertTrue(report["ok"])
        self.assertEqual(report["comparisons"][0]["changed_keys"], ["daylight", "occlusion"])
        self.assertIn("daylight", report["comparisons"][0]["unexpected_changes"])
        warning_codes = {item["code"] for item in report["warnings"]}
        self.assertIn("unexpected_variable_difference", warning_codes)

    def test_truncated_recording_detected(self):
        manifest = self._base_manifest()
        b = self.root / "B.life.bin"
        raw = b.read_bytes()
        b.write_bytes(raw[:-5])
        report = self._check(manifest, "truncated")
        self.assertFalse(report["ok"])
        self.assertIn("truncated_or_invalid_recording", self._codes(report))

    def test_incomplete_footer_detected(self):
        manifest = self._base_manifest()
        _life_bin(self.root / "B.life.bin", complete=False)
        report = self._check(manifest, "incomplete")
        self.assertFalse(report["ok"])
        self.assertIn("incomplete_recording", self._codes(report))

    def test_duration_mismatch_detected(self):
        manifest = self._base_manifest()
        manifest["takes"][1]["duration_s"] = 6.5
        manifest["takes"][1]["requested_s"] = 6.5
        report = self._check(manifest, "duration-mismatch")
        self.assertFalse(report["ok"])
        self.assertIn("duration_mismatch", self._codes(report))

    def test_dropped_frames_detected(self):
        manifest = self._base_manifest()
        _life_bin(self.root / "B.life.bin", total=181)
        report = self._check(manifest, "dropped-frames")
        self.assertFalse(report["ok"])
        self.assertIn("frames_dropped", self._codes(report))
        self.assertEqual(report["takes"][1]["recording"]["footer_lost"], 1)

    def test_mixed_versions_detected(self):
        manifest = self._base_manifest(suffix="-mismatch")
        report = self._check(manifest, "mixed-versions")
        self.assertFalse(report["ok"])
        self.assertIn("mixed_versions", self._codes(report))
        self.assertFalse(report["comparisons"][0]["same_version"])

    def test_same_declared_version_different_artifact_hash_fails(self):
        manifest = self._base_manifest()
        changed = "artifact-different-binary"
        (self.root / "B.artifact").write_text(changed, encoding="utf-8")
        (self.root / "B.build.json").write_text(json.dumps({
            "version": manifest["takes"][1]["version"],
            "sha256": _sha(changed),
        }), encoding="utf-8")
        manifest["takes"][1]["build_sha256"] = _sha(changed)
        report = self._check(manifest, "same-version-different-binary")
        self.assertFalse(report["ok"])
        self.assertIn("build_identity_mismatch", self._codes(report))
        comparison = report["comparisons"][0]
        self.assertTrue(comparison["declared_version_equal"])
        self.assertEqual(comparison["same_build"], False)
        self.assertEqual(comparison["same_version"], False)
        self.assertEqual(comparison["build_anchor_kind"], "build_artifact")
        left = comparison["build_anchors"]["A"]["sha256"]
        right = comparison["build_anchors"]["B"]["sha256"]
        self.assertNotEqual(left, right)

    def test_same_declared_version_different_build_info_hash_fails(self):
        manifest = self._base_manifest()
        for take in manifest["takes"]:
            take.pop("build_artifact", None)
            take.pop("build_sha256", None)
        changed = "sidecar-different-binary"
        (self.root / "B.build.json").write_text(json.dumps({
            "version": manifest["takes"][1]["version"],
            "sha256": _sha(changed),
        }), encoding="utf-8")
        report = self._check(manifest, "same-version-different-sidecar")
        self.assertFalse(report["ok"])
        self.assertIn("build_identity_mismatch", self._codes(report))
        comparison = report["comparisons"][0]
        self.assertEqual(comparison["same_build"], False)
        self.assertEqual(comparison["build_anchor_kind"], "build_info")
        self.assertEqual(comparison["same_build_basis"], "build_info_recorded_sha256")

    def test_mixed_build_anchor_kinds_detected(self):
        manifest = self._base_manifest()
        manifest["takes"][1].pop("build_artifact", None)
        manifest["takes"][1].pop("build_sha256", None)
        report = self._check(manifest, "mixed-build-anchors")
        self.assertFalse(report["ok"])
        self.assertIn("mixed_build_anchors", self._codes(report))
        comparison = report["comparisons"][0]
        self.assertEqual(comparison["same_build"], False)
        self.assertIsNone(comparison["build_anchor_kind"])

    def test_build_info_version_mismatch_detected(self):
        manifest = self._base_manifest()
        (self.root / "B.build.json").write_text(json.dumps({
            "version": "build-other",
            "sha256": _sha("artifact-b"),
        }), encoding="utf-8")
        report = self._check(manifest, "build-version-mismatch")
        self.assertFalse(report["ok"])
        self.assertIn("version_mismatch", self._codes(report))

    def test_build_hash_mismatch_detected(self):
        manifest = self._base_manifest()
        manifest["takes"][1]["build_sha256"] = "0" * 64
        report = self._check(manifest, "build-hash-mismatch")
        self.assertFalse(report["ok"])
        self.assertIn("build_hash_mismatch", self._codes(report))

    def test_injected_labeled_native_detected(self):
        manifest = self._base_manifest()
        (self.root / "B.inputs.jsonl").write_text(
            json.dumps({"time": 0.1, "source": "injected", "kind": "inbox"}) + "\n",
            encoding="utf-8")
        report = self._check(manifest, "injected-as-native")
        self.assertFalse(report["ok"])
        self.assertIn("source_mislabeled", self._codes(report))
        self.assertFalse(report["takes"][1]["input"]["consistent"])

    def test_injected_labeled_injected_is_consistent(self):
        manifest = self._base_manifest()
        manifest["takes"][1]["input_source"] = "injected"
        (self.root / "B.inputs.jsonl").write_text(
            json.dumps({"time": 0.1, "source": "injected", "kind": "inbox"}) + "\n",
            encoding="utf-8")
        report = self._check(manifest, "injected-labeled-injected")
        self.assertTrue(report["ok"], report["failures"])
        self.assertTrue(report["takes"][1]["input"]["consistent"])

    def test_no_input_untraced_is_explicitly_unverifiable(self):
        manifest = self._base_manifest()
        manifest["takes"][1]["input_source"] = "none"
        del manifest["takes"][1]["input_trace"]
        report = self._check(manifest, "no-input-untraced")
        self.assertTrue(report["ok"], report["failures"])
        self.assertEqual(report["takes"][1]["input_source"], "none")
        self.assertIn("source_unverified", self._unverified_codes(report))
        self.assertIn("source_unverified", report["takes"][1]["unverifiable_codes"])
        self.assertEqual(report["takes"][1]["input"]["basis"], "declared_only")

    def test_no_input_trace_without_events_is_consistent(self):
        manifest = self._base_manifest()
        manifest["takes"][1]["input_source"] = "none"
        (self.root / "B.inputs.jsonl").write_text(
            json.dumps({"time": 0.0, "source": "none", "kind": "none"}) + "\n",
            encoding="utf-8")
        report = self._check(manifest, "no-input-trace-empty")
        self.assertTrue(report["ok"], report["failures"])
        self.assertTrue(report["takes"][1]["input"]["consistent"])
        self.assertEqual(report["unverifiable"], [])

    def test_no_input_trace_with_native_event_conflicts(self):
        manifest = self._base_manifest()
        manifest["takes"][1]["input_source"] = "none"
        (self.root / "B.inputs.jsonl").write_text(
            json.dumps({"time": 0.1, "source": "native", "kind": "mouse"}) + "\n",
            encoding="utf-8")
        report = self._check(manifest, "no-input-native-conflict")
        self.assertFalse(report["ok"])
        self.assertIn("source_conflict", self._codes(report))
        self.assertFalse(report["takes"][1]["input"]["consistent"])

    def test_no_input_trace_with_unlabelled_input_event_conflicts(self):
        manifest = self._base_manifest()
        manifest["takes"][1]["input_source"] = "none"
        (self.root / "B.inputs.jsonl").write_text(
            json.dumps({"time": 0.1, "event": "mouse"}) + "\n",
            encoding="utf-8")
        report = self._check(manifest, "no-input-unlabelled-conflict")
        self.assertFalse(report["ok"])
        self.assertIn("source_conflict", self._codes(report))

    def test_output_refuses_existing_and_input_paths(self):
        manifest = self._base_manifest()
        manifest_path = self._write_manifest(manifest)
        script = Path(__file__).with_name("check_night.py")
        sentinel = self.root / "existing-output.json"
        sentinel.write_text("sentinel-keep\n", encoding="utf-8")
        manifest_bytes = manifest_path.read_bytes()
        recording_bytes = (self.root / "B.life.bin").read_bytes()
        cases = [
            (sentinel, sentinel.read_bytes()),
            (manifest_path, manifest_bytes),
            (self.root / "B.life.bin", recording_bytes),
        ]
        for target, expected in cases:
            before = target.read_bytes()
            proc = subprocess.run(
                [sys.executable, "-X", "utf8", "-B", str(script), str(manifest_path),
                 "--output", str(target)],
                capture_output=True, text=True, encoding="utf-8", check=False)
            self.assertEqual(proc.returncode, 2)
            self.assertIn("refusing to overwrite", proc.stderr)
            self.assertEqual(target.read_bytes(), before)
            self.assertEqual(target.read_bytes(), expected)
        # A freshly created output cannot be overwritten on a second run either.
        fresh = self.root / "fresh-report.json"
        first = subprocess.run(
            [sys.executable, "-X", "utf8", "-B", str(script), str(manifest_path),
             "--output", str(fresh)],
            capture_output=True, text=True, encoding="utf-8", check=False)
        self.assertEqual(first.returncode, 0, first.stderr)
        fresh_bytes = fresh.read_bytes()
        second = subprocess.run(
            [sys.executable, "-X", "utf8", "-B", str(script), str(manifest_path),
             "--output", str(fresh)],
            capture_output=True, text=True, encoding="utf-8", check=False)
        self.assertEqual(second.returncode, 2)
        self.assertIn("refusing to overwrite", second.stderr)
        self.assertEqual(fresh.read_bytes(), fresh_bytes)

    def test_untraced_native_is_explicitly_unverifiable(self):
        manifest = self._base_manifest()
        del manifest["takes"][1]["input_trace"]
        report = self._check(manifest, "untraced-source")
        self.assertTrue(report["ok"], report["failures"])
        self.assertIn("source_unverified", self._unverified_codes(report))
        self.assertIn("source_unverified", report["takes"][1]["unverifiable_codes"])
        self.assertEqual(report["takes"][1]["input"]["basis"], "declared_only")

    def test_version_without_build_info_is_explicitly_unverified(self):
        manifest = self._base_manifest()
        for key in ("build_info", "build_artifact", "build_sha256"):
            del manifest["takes"][1][key]
        report = self._check(manifest, "declared-version-only")
        self.assertTrue(report["ok"], report["failures"])
        self.assertIn("version_declared_only", self._unverified_codes(report))
        self.assertIn("build_anchor_incomplete", self._unverified_codes(report))
        self.assertFalse(report["takes"][1]["version_verified"])

    def test_path_outside_isolated_root_rejected(self):
        manifest = self._base_manifest()
        outside = self.root.parent / "outside-night.life.bin"
        _life_bin(outside)
        try:
            manifest["takes"][1]["recording"] = "../" + outside.name
            report = self._check(manifest, "outside-path")
            self.assertFalse(report["ok"])
            self.assertIn("path_outside_root", self._codes(report))
            names = {Path(item["path"]).name for item in report["checked_files"]}
            self.assertNotIn(outside.name, names)
        finally:
            outside.unlink(missing_ok=True)

    def test_missing_recording_detected(self):
        manifest = self._base_manifest()
        (self.root / "B.life.bin").unlink()
        report = self._check(manifest, "missing-recording")
        self.assertFalse(report["ok"])
        self.assertIn("missing_recording", self._codes(report))

    def test_cli_emits_report_and_exit_codes(self):
        manifest = self._base_manifest()
        manifest_path = self._write_manifest(manifest)
        output = self.root / "cli-report.json"
        script = Path(__file__).with_name("check_night.py")
        proc = subprocess.run(
            [sys.executable, "-X", "utf8", "-B", str(script), str(manifest_path),
             "--output", str(output)],
            capture_output=True, text=True, encoding="utf-8", check=False)
        self.assertEqual(proc.returncode, 0, proc.stderr + proc.stdout)
        self.assertTrue(output.exists())
        report = json.loads(output.read_text(encoding="utf-8"))
        self.assertTrue(report["ok"])
        self._dump("cli-positive", report)
        # Negative sample via CLI still prints a machine-readable report and exits 1.
        manifest["takes"][1]["input_source"] = "native"
        (self.root / "B.inputs.jsonl").write_text(
            json.dumps({"source": "injected"}) + "\n", encoding="utf-8")
        bad_path = self._write_manifest(manifest, "bad.json")
        bad_output = self.root / "bad-report.json"
        proc = subprocess.run(
            [sys.executable, "-X", "utf8", "-B", str(script), str(bad_path),
             "--output", str(bad_output)],
            capture_output=True, text=True, encoding="utf-8", check=False)
        self.assertEqual(proc.returncode, 1)
        bad_report = json.loads(bad_output.read_text(encoding="utf-8"))
        self.assertFalse(bad_report["ok"])
        self.assertIn("source_mislabeled", self._codes(bad_report))
        self._dump("cli-negative", bad_report)
        # Unreadable manifest exits 2.
        missing = self.root / "no-such-manifest.json"
        proc = subprocess.run(
            [sys.executable, "-X", "utf8", "-B", str(script), str(missing)],
            capture_output=True, text=True, encoding="utf-8", check=False)
        self.assertEqual(proc.returncode, 2)


if __name__ == "__main__":
    unittest.main(verbosity=2)

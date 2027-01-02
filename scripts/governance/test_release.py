"""Pure negative controls. No player, real profile path, temporary checkout or account needed."""
from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET

import next as gate
import proof


class Bootstrap(unittest.TestCase):
    def setUp(self):
        self.pin = gate.baseline()
        self.snap = gate.catalog.read(gate.catalog.SNAPSHOT)

    def test_version_hash_owner_and_count(self):
        gate.verify_baseline(self.pin, gate.catalog.PROFILE, self.snap)
        for key, wrong in (("release", "R51-deadbeef"), ("planner", "planner.compare"),
                           ("components", 1), ("profileSha256", "0" * 64), ("executor", "legacy")):
            with self.subTest(key=key), self.assertRaises(ValueError):
                gate.verify_baseline(dict(self.pin, **{key: wrong}), gate.catalog.PROFILE, self.snap)

    def test_wrong_or_obsolete_entry_rejected(self):
        gate.verify_guides(self.pin)
        actual = Path.read_text
        for stale in ("日用仍为 R51", "## R51 整机开发入口"):
            def wrong(path, **kwargs):
                return actual(path, **kwargs) + ("\n" + stale if path == gate.ROOT / "AGENTS.md" else "")
            with patch.object(Path, "read_text", wrong), self.assertRaises(ValueError):
                gate.verify_guides(self.pin)

    def test_fresh_daily_identity_required(self):
        now = datetime.now(timezone.utc)
        signals = {k: dict(status=v) for k, v in (("startup-health", "ready"),
                   ("decision", self.pin["planner"]), ("motor-provider", self.pin["motion"]))}
        report = dict(self.pin, profile="daily", utc=now.isoformat(), signals=signals,
                      clocks=[dict(completed=1, failed=0) for _ in gate.catalog.PHASES])
        gate.verify_live(self.pin, report, now)
        for bad in (dict(kernel="other"), dict(build="other"), dict(profile="nextflow"),
                    dict(utc=(now - timedelta(seconds=30)).isoformat()), dict(clocks=[])):
            with self.assertRaises(ValueError):
                gate.verify_live(self.pin, dict(report, **bad), now)
        report["clocks"][3]["failed"] = 1
        with self.assertRaises(ValueError):
            gate.verify_live(self.pin, report, now)

    def test_daily_or_foreign_report_cannot_prove_candidate(self):
        with patch.object(proof, "verify"), patch.object(proof, "fingerprint"), \
                patch.object(proof, "check_revision"), patch.object(proof, "regular"), \
                patch.object(gate, "check"), patch.object(gate.catalog, "read", return_value={
                    "source": "0" * 40, "engine": "other", "mode": "boot", "scenario": "clean",
                    "profile": "nextflow"
                }):
            for path in ("foreign/Smoke/runtime-assembly.json", "local/Smoke/runtime-assembly.json"):
                with self.assertRaises(ValueError):
                    gate.candidate(Path("local/engine"), Path(path), "deadbeef", "test", "test")


class Evidence(unittest.TestCase):
    def test_editmode_requires_selected_profile_and_success(self):
        xml = ET.Element("test-run", result="Passed", failed="0", total="3", passed="3", inconclusive="0")
        for name in ("NextWorkspaceTests.Check", "R52ContinuityTests.Apply(nextflow)",
                     "NextResidentTests.YamlChangesOnlyDeclaredRolesAndExecutesOneDecisionPerTick(nextflow)"):
            ET.SubElement(xml, "test-case", fullname=name, result="Passed")
        with patch.object(proof, "regular"), patch.object(ET, "parse", return_value=ET.ElementTree(xml)):
            self.assertEqual(proof.check_xml(None), 3)
            xml[-1].set("result", "Failed")
            with self.assertRaises(ValueError):
                proof.check_xml(None)
            xml[-1].set("result", "Passed")
            xml[-1].set("fullname", xml[-1].get("fullname").replace("nextflow", "nextcheck"))
            with self.assertRaises(ValueError):
                proof.check_xml(None)

    def test_missing_or_changed_proof_fails_closed(self):
        record = dict(mode="Tests", source="source", dependency="next-" + "a" * 32, plugin="ab12")
        for changed, stamped, source in ((dict(record, edit="changed"), "Tests AB12", "source"),
                                         (record, "Tests ABCD", "source"), (record, "Tests AB12", "other"),
                                         (dict(record, dependency="../outside"), "Tests AB12", "source")):
            with patch.object(proof, "text", side_effect=[json.dumps(changed), stamped]), \
                 patch.object(proof, "build_record", return_value=record), self.assertRaises(ValueError):
                proof.verify(Path("build"), "Tests", source)

    def test_portable_must_match_verified_plugin(self):
        a = Path("scratch") / ("engine-" + "a" * 32)
        b = Path("scratch") / ("engine-" + "b" * 32)
        with patch.object(proof, "validate_task"), patch.object(proof, "digest", return_value="new"), \
             patch.object(proof, "text", return_value="NEXT_PORTABLE sources=35 families=13"), \
             patch.object(proof, "verify", return_value={"plugin": "old"}):
            with self.assertRaisesRegex(ValueError, "test and Player"):
                proof.build_record(a, "Player", "stamp", b)

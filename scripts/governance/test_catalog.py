"""Offline drift and negative checks. No Unity launch or user data access."""
import copy
import json
import unittest
from unittest.mock import patch

import catalog as c


class CatalogTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.profile = c.parse_yaml(c.PROFILE.read_text(encoding="utf-8-sig"))
        cls.reviewed = c.read(c.SNAPSHOT)

    def setUp(self):
        self.rows = copy.deepcopy(self.reviewed)
        self.by_id = {row["component"]: row for row in self.rows}

    def fixture(self):
        # Only synthetic counters. The actual launch and receipts are separate gates.
        for row in self.rows:
            row.update(output=row["outputs"][0], runs=1, failed=False, applied=7,
                       readers={p: 2 for p in row["outputs"]}, unwanted="never-copy")
        return {"schema": 3, "profile": "daily", "executor": "executor.phased",
                "components": self.rows, "signals": {"private": "never-copy"},
                "clocks": [{"domain": p, "failed": 0} for p in c.PHASES]}

    def test_report_allowlist_and_isolated_alias(self):
        report = self.fixture()
        for report["profile"] in ["daily", "nextflow"]:
            with self.subTest(profile=report["profile"]):
                rows = c.from_report(report, self.profile)
                self.assertEqual(rows, self.reviewed)
                self.assertNotIn("never-copy", c.snapshot_text(rows))

    def test_failure_rejected(self):
        report = self.fixture()
        report["components"][0]["failed"] = True
        with self.assertRaises(ValueError):
            c.from_report(report, self.profile)
        report["components"][0]["failed"] = False
        report["clocks"][0]["failed"] = 1
        with self.assertRaises(ValueError):
            c.from_report(report, self.profile)

    def test_wrong_profile(self):
        report = self.fixture()
        report["profile"] = "nextcheck"
        with self.assertRaises(ValueError):
            c.from_report(report, self.profile)

    def test_missing_or_unexpected_providers(self):
        with self.assertRaises(ValueError):
            c.topology(self.rows[:-1], self.profile)
        for name in ("planner.next", "planner.surprise"):
            self.rows[0]["component"] = name
            with self.assertRaisesRegex(ValueError, "duplicate component"):
                c.topology(self.rows, self.profile)

    def test_duplicate_writer(self):
        self.by_id["body.commit51"]["outputs"] = ["body/dispatch"]
        with self.assertRaisesRegex(ValueError, "duplicate writer"):
            c.topology(self.rows, self.profile)

    def test_orphan_and_phase_crossing(self):
        for p in ("missing/port", "intent/proposal"):
            with self.subTest(port=p), self.assertRaises(ValueError):
                self.by_id["body.commit51"]["inputs"] = [p]
                c.topology(self.rows, self.profile)

    def test_late_optional_input(self):
        self.rows[0].update(inputs=["motion/worker"], optionalInputs=["motion/worker"])
        with self.assertRaisesRegex(ValueError, "late optional"):
            c.topology(self.rows, self.profile)

    def test_role_ownership_drift(self):
        self.by_id["plan.activity47"]["boundary"] = True
        with self.assertRaisesRegex(ValueError, "report drift in boundary"):
            c.same_graph(self.reviewed, self.rows)

    def test_undeclared_inner_swap(self):
        with self.assertRaisesRegex(ValueError, "execution key"):
            c.check_bid("activity/offer/starlight", 'P() : base("/activities/bids", "wrong", Offer)')

    def test_lost_provider_declaration(self):
        with patch.object(c, "sources", return_value=[]):
            with self.assertRaisesRegex(ValueError, "expected one declaration"):
                c.discover(self.rows)

    def test_map_separates_active_offer_from_registration(self):
        paths, inner = c.discover(self.rows)
        self.assertEqual(paths["ability.stars48"][1].name, "Offers.cs")
        self.assertEqual(paths["ability.stars48"][0].name, "FxActivity48.cs")
        self.assertEqual(paths["live.policy51"][1].name, "Selector.cs")
        self.assertIn("planner.continuous51", inner)
        self.assertIn("上拍 `/host/permit`", inner)
        text = c.render(self.rows, c.read(c.ROLES), (paths, inner))
        self.assertEqual(text, c.DOC.read_text(encoding="utf-8"))

    def test_no_duplicate_inner_authority(self):
        with self.assertRaisesRegex(ValueError, "duplicate inner writer"):
            c.check_inner({"one": ("A", 'Out<Value>("key","/x")'),
                           "two": ("B", 'Propose<Value>("key","/x")')})

    def test_previous_receipt_requires_proposal(self):
        with self.assertRaisesRegex(ValueError, "incompatible inner input"):
            c.check_inner({"one": ("A", 'Out<Value>("key","/x")'),
                           "two": ("B", 'Dispatched<Value>("prior","/x"); Out<Value>("new","/y")')})

    def test_ambiguous_json_rejected(self):
        with self.assertRaisesRegex(ValueError, "duplicate JSON"):
            json.loads('{"authority":"a","authority":"b"}', object_pairs_hook=c.unique)


if __name__ == "__main__":
    unittest.main()

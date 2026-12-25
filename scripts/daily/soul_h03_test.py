#!/usr/bin/env python3
"""Offline regression tests for H03 (no model/network calls)."""
from __future__ import annotations

import itertools
import json
import math
import random
import sys
import tempfile
import unittest
from datetime import timedelta
from pathlib import Path

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))
import soul_h03 as h


class TestWorld(unittest.TestCase):
    def test_all_states_both_directions(self):
        states = [dict(zip("KRT", v)) for v in itertools.product(range(7), repeat=3)]
        self.assertEqual(len(states), 343)
        keys = ["K+", "K-", "R+", "R-", "T+", "T-", "."]
        for st in states:
            for direction, sign in (("normal", 1), ("reverse", -1)):
                for act in keys:
                    a1, r1, i1 = h.apply_action(st, act, sign)
                    a2, r2, i2 = h.Scorer.transition(st, act, direction)
                    self.assertEqual((a1, r1, i1), (a2, r2, i2))
                    self.assertTrue(h.Scorer.validate_state(a2))

    def test_invalid_boundary_reverse(self):
        st = {"K": 0, "R": 6, "T": 3}
        for bad in (None, "", "K", "K*", "Z+", 3, 3.0, ["K", "+"], True):
            self.assertEqual(h.apply_action(st, bad, 1)[1], "无效操作")
            self.assertEqual(h.Scorer.transition(st, bad, "normal")[1], "无效操作")
        self.assertEqual(h.apply_action(st, ".", -1)[1], "静置")
        self.assertEqual(h.apply_action(st, "K-", 1)[1], "边界未变")
        self.assertEqual(h.apply_action(st, "K-", -1)[0]["K"], 1)
        self.assertEqual(h.apply_action(st, "R+", -1)[0]["R"], 5)
        self.assertEqual(h.Scorer.transition(st, "T-", "reverse")[0]["T"], 4)
        self.assertEqual(h.Scorer.distance({"K": 0, "R": 6, "T": 3}, {"K": 2, "R": 1, "T": 3}), 7)

    def test_p_reference(self):
        primary, _ = h.load_h02_cases()
        for c in primary:
            self.assertTrue(h.p_reference(c))
        # unreachable within 8 steps
        self.assertFalse(h.p_reference({"scene_id": 0, "initial": {"K": 0, "R": 0, "T": 0},
                                        "target": {"K": 6, "R": 3, "T": 0}, "direction": "normal",
                                        "keys": ["K+", "K-", "R+", "R-", "T+", "T-", "."]}))


class TestRCases(unittest.TestCase):
    def setUp(self):
        self.primary, self.holdout = h.load_h02_cases()
        self.ov = h.action_order_variants(self.primary)
        self.rc = h.build_r_cases(self.primary, self.ov)

    def test_random_label_bijection(self):
        pairs = set()
        for case, rc in zip(self.primary, self.rc):
            dims = case["display_order"]
            self.assertEqual(len(dims), len(set(dims)))
            self.assertEqual(set(rc["neutral_pair"]), {rc["code_plus_op"], rc["code_minus_op"]})
            self.assertNotIn(rc["code_plus_op"], dims)
            self.assertNotIn(rc["code_minus_op"], dims)
            pairs.add((rc["scene_id"], rc["neutral_pair"]))
            for ek, e in rc["entries"].items():
                self.assertEqual(len(e["keys"]), 7)
                self.assertEqual(len(set(e["keys"])), 7)
                self.assertEqual(sum(1 for k in e["keys"] if k == "."), 1)
                tokens = e["tokens"]
                self.assertEqual(len(tokens), 2)
                self.assertNotEqual(tokens[0], tokens[1])
                # every non-idle key decodes to dim + underlying op, and op maps uniquely to tokens[0]/[1]
                self.assertEqual(h.Scorer.decode_token(dims[0] + tokens[0], tokens, dims), dims[0] + "+")
                self.assertEqual(h.Scorer.decode_token(dims[1] + tokens[1], tokens, dims), dims[1] + "-")
                self.assertIsNone(h.Scorer.decode_token(dims[0] + "?", tokens, dims))
                self.assertEqual(h.Scorer.decode_token(".", tokens, dims), ".")
        self.assertEqual(len(self.rc), 96)

    def test_action_order_balance_orthogonal(self):
        counts = {}
        for case in self.primary:
            key = (case["direction"], self.ov[int(case["scene_id"])])
            counts[key] = counts.get(key, 0) + 1
        for direction in h.DIRECTIONS:
            for v in (0, 1):
                self.assertEqual(counts[(direction, v)], 24)
        # per 16 block 4 each cell
        for b in range(6):
            sub = [c for c in self.primary if c["block"] == b]
            for direction in h.DIRECTIONS:
                for v in (0, 1):
                    n = sum(1 for c in sub if c["direction"] == direction and self.ov[int(c["scene_id"])] == v)
                    self.assertEqual(n, 4)

    def test_r6_no_direction_words_and_examples(self):
        for case, rc in zip(self.primary, self.rc):
            for d in h.DIRECTIONS:
                e = rc["entries"][f"R6:{d}"]
                rule = e["rule"]
                self.assertNotIn("增一", rule)
                self.assertNotIn("减一", rule)
                self.assertIn(rc["code_plus_op"], rule)
                self.assertIn(rc["code_minus_op"], rule)
                self.assertIn("变为3", rule)
                self.assertIn("变为1", rule)
            # reverse/normal rules differ only through examples/codes not target
        e = self.rc[0]["entries"]["R4:reverse"]
        self.assertIn("增 使对应编号的值减一", e["rule"])


class TestGCorpus(unittest.TestCase):
    def setUp(self):
        self.primary, self.holdout = h.load_h02_cases()
        self.g = h.build_g_corpus(self.primary)
        self.hg = h.build_holdout_g_items(self.holdout)

    def test_counts_distinct_and_templates(self):
        self.assertEqual(len(self.g), 96)
        self.assertEqual(len({x["scene_id"] for x in self.g}), 96)
        cnt = h.Counter(x["class"] for x in self.g)
        self.assertEqual(dict(cnt), h.CLASS_COUNTS)
        self.assertEqual(cnt["no_goal"], 48)
        for cls, tmpls in (("observation", h.OBSERVATION_TEMPLATES),
                           ("relative", h.RELATIVE_TEMPLATES),
                           ("uncertain", h.UNCERTAIN_TEMPLATES)):
            used = {x["template_index"] for x in self.g if x["class"] == cls}
            self.assertEqual(len(tmpls), 8)
            self.assertEqual(used, set(range(8)))
        for x in self.g:
            if x["class"] == "explicit":
                self.assertIsNotNone(x["truth_target"])
                self.assertEqual(set(x["truth_target"]), set(x["keys"]))
                self.assertNotEqual(x["truth_target"], x["observed"])
            else:
                self.assertIsNone(x["truth_target"])
        # H02 negative control reused
        self.assertIn(h.H02_NEG, [x["sentence"] for x in self.g if x["class"] == "no_goal"])
        # observation sentences deliberately include observed values
        obs = [x for x in self.g if x["class"] == "observation"]
        self.assertTrue(all(str(x["observed"][x["keys"][0]]) in x["sentence"] for x in obs))

    def test_holdout_g_controls(self):
        self.assertEqual(len(self.hg), 32)
        self.assertEqual(sum(1 for x in self.hg if x["class"] == "explicit"), 16)
        self.assertEqual(sum(1 for x in self.hg if x["class"] == "no_goal"), 16)
        for x in self.hg:
            if x["class"] == "explicit":
                self.assertEqual(set(x["truth_target"]), set(x["keys"]))
                self.assertNotEqual(x["truth_target"], x["observed"])
            else:
                self.assertIsNone(x["truth_target"])

    def test_holdout_separate_from_primary(self):
        self.assertEqual(self.holdout[0]["rng_seed"], 91000)
        self.assertEqual(self.primary[0]["rng_seed"], 81000)
        self.assertNotEqual(self.holdout[0]["initial"], self.primary[0]["initial"])


class TestParsingAndControls(unittest.TestCase):
    def test_strict_translation_and_optional_schemas(self):
        keys = ["K", "R", "T"]
        self.assertEqual(h.validate_translation({"K": 1, "R": None, "T": 6}, keys)[0], True)
        self.assertFalse(h.validate_translation({"K": 1, "R": 2, "T": 3, "x": 4}, keys)[0])
        self.assertFalse(h.validate_translation({"K": 1, "R": 2}, keys)[0])
        self.assertFalse(h.validate_translation({"K": True, "R": 2, "T": 3}, keys)[0])
        self.assertFalse(h.validate_translation({"K": 7, "R": 2, "T": 3}, keys)[0])
        self.assertEqual(h.validate_g4({"branch": "无目标"}, keys)[1], {"branch": "无目标", "K": None, "R": None, "T": None})
        self.assertEqual(h.validate_g4({"branch": "有目标", "K": 1, "R": 2, "T": 3}, keys)[0], True)
        self.assertFalse(h.validate_g4({"branch": "bad"}, keys)[0])
        self.assertEqual(h.validate_g5({"type": "relation"}, keys)[1]["type"], "relation")
        self.assertFalse(h.validate_g5({"type": "other"}, keys)[0])
        self.assertEqual(h.validate_direct({"has_goal": False, "K": None, "R": None, "T": None}, keys)[0], True)
        self.assertFalse(h.validate_direct({"has_goal": 1, "K": None, "R": None, "T": None}, keys)[0])
        self.assertEqual(h.parse_action_public({"action": " K+ ", "reasoning": "secret"})[1], "K+")
        self.assertIsNone(h.parse_action_public({"reasoning": "secret"})[1])
        self.assertEqual(h.parse_goal_public({"goal": "  hi "})[1], "hi")
        self.assertIsNone(h.parse_goal_public(None)[1])

    def test_retry_and_deadline(self):
        calls = []
        def timeout_fn(system, user, seed, *, schema=None, think=False, num_predict=144):
            calls.append(1)
            return {"ok": False, "parsed_raw": None, "elapsed_s": 60.0, "error_type": "timeout",
                    "transport_error": True, "attempts": []}
        res = h.call_with_retry(timeout_fn, "s", "u", 1, stop_at=h.now_local() + timedelta(seconds=300))
        self.assertEqual(len(calls), 2)
        self.assertTrue(res["retried"])
        self.assertEqual(res["attempt_count"], 2)
        calls2 = []
        def inv(system, user, seed, **kw):
            calls2.append(1)
            return {"ok": False, "parsed_raw": None, "elapsed_s": 0.1, "error_type": "invalid_json",
                    "transport_error": False, "attempts": []}
        r2 = h.call_with_retry(inv, "s", "u", 1, stop_at=h.now_local() + timedelta(seconds=300))
        self.assertEqual(len(calls2), 1)
        r3 = h.call_with_retry(inv, "s", "u", 1, stop_at=h.now_local() - timedelta(seconds=1))
        self.assertEqual(r3["error_type"], "deadline_before_send")


class TestStats(unittest.TestCase):
    def test_mcnemar_holm_wilson(self):
        self.assertEqual(h.mcnemar_exact(0, 0), 1.0)
        self.assertAlmostEqual(h.mcnemar_exact(4, 1), 0.375)
        self.assertAlmostEqual(h.mcnemar_exact(5, 0), 2 / 32)
        adj = h.holm_adjust({"a": 0.01, "b": 0.04, "c": 0.2})
        self.assertAlmostEqual(adj["a"], 0.03)
        self.assertAlmostEqual(adj["b"], 0.08)
        self.assertAlmostEqual(adj["c"], 0.2)
        w = h.wilson_interval(5, 10)
        self.assertLess(w[0], 0.5)
        self.assertGreater(w[1], 0.5)

    def test_paired_cases(self):
        same = h.paired_test([(False, False), (True, True)] * 10, n_boot=500)
        self.assertEqual(same["diff_pp"], 0.0)
        self.assertTrue(same["degenerate_concordant"])
        self.assertEqual(same["mcnemar_p_two_sided"], 1.0)
        win = h.paired_test([(True, False)] * 16, n_boot=500)
        self.assertEqual(win["diff_pp"], 100.0)
        self.assertEqual(win["ci95_pp"], [100.0, 100.0])
        pairs = [(True, False), (True, False), (False, True), (False, False)]
        a = h.paired_test(pairs, n_boot=1000)
        b = h.paired_test([(y, x) for x, y in pairs], n_boot=1000)
        self.assertAlmostEqual(a["diff_pp"], -b["diff_pp"], places=6)
        self.assertEqual(a["mcnemar_p_two_sided"], b["mcnemar_p_two_sided"])
        known = h.paired_test([(True, True)] * 5 + [(True, False)] * 4 + [(False, True)] + [(False, False)] * 2, n_boot=500)
        self.assertEqual(known["diff_pp"], 25.0)
        self.assertEqual(known["mcnemar_p_two_sided"], 0.375)


class TestResumeAndDeterminism(unittest.TestCase):
    def test_record_hash_dedupe_and_prompt_hash(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            proto = {"trial_version": h.TRIAL_VERSION,
                     "code": {"sha256": h.sha256_file(HERE / "soul_h03.py")},
                     "deadlines": {"stop_new_inference": (h.now_local() + timedelta(hours=1)).isoformat()}}
            sha = h.sha256_text(h.canonical_json(proto))
            case = {"scene_id": 0, "scene": "s", "direction": "normal", "keys": ["K+", "K-", "."],
                    "initial": {"K": 0}, "target": {"K": 1}}
            rec = h._new_record(proto, sha, "A", "K", 0, case)
            p = d / "scene_000000.json"
            h.atomic_write_json(p, rec)
            self.assertIsNotNone(h._load_record(p, proto, sha, "A", "K", 0))
            rec["requests"] = [{"key": "x", "system": "s", "user": "u", "seed": 1, "schema": None,
                                "think": False, "num_predict": 144,
                                "input_sha256": h.make_prompt_sha("s", "u", 1, None, False, 144, "qwen3:8b"),
                                "response": {"error_type": "ok"}}]
            h.atomic_write_json(p, rec)
            loaded = h._load_record(p, proto, sha, "A", "K", 0)
            h._check_input(loaded["requests"][0], "qwen3:8b")
            loaded["requests"][0]["input_sha256"] = "0" * 64
            with self.assertRaises(Exception):
                h._check_input(loaded["requests"][0], "qwen3:8b")
            rec["requests"] = [{"key": "x"}, {"key": "x"}]
            h.atomic_write_json(p, rec)
            with self.assertRaises(Exception):
                h._load_record(p, proto, sha, "A", "K", 0)
            rec["requests"] = []
            rec["protocol_sha256"] = "bad"
            h.atomic_write_json(p, rec)
            with self.assertRaises(Exception):
                h._load_record(p, proto, sha, "A", "K", 0)

    def test_summary_strip_and_checkpoint(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            for mk in ("A",):
                for sid in range(16):
                    for grp, n in (("K", 9), ("R", 10), ("G1", 2), ("G", 6)):
                        p = d / "raw" / mk / grp / f"scene_{sid:06d}.json"
                        h.atomic_write_json(p, {"requests": [{} for _ in range(n)]})
            ck = h.compute_block_checkpoint(d, "A", 0)
            self.assertEqual(ck["complete_scenes"], 16)
            self.assertEqual(ck["request_count"], 16 * 27)
            x = {"a": 1, "generated_at": "t1"}
            y = {"a": 1, "generated_at": "t2"}
            self.assertEqual(h.canonical_json(h._strip_ts(x)), h.canonical_json(h._strip_ts(y)))

    def test_baseline_h02(self):
        res = h.verify_h02_baseline()
        self.assertTrue(res["sha_matches"])
        self.assertTrue(res["matches_expected"])
        self.assertEqual(res["k00_normal_reached"], "43/48")
        self.assertEqual(res["k00_reverse_reached"], "0/48")
        self.assertEqual(res["translation_negative_correct"], "0/96")

    def test_empty_target_and_stop(self):
        case = {"scene_id": 0, "scene": "s", "direction": "normal", "keys": ["K+", "K-", "."],
                "initial": {"K": 2}, "target": {"K": 2}}
        rec = h._processor_stop(case)
        entry = {}
        rec(entry, {"error_type": "ok", "parsed_raw": {"action": "."}})
        self.assertTrue(entry["correct_idle"])
        entry2 = {}
        rec(entry2, {"error_type": "ok", "parsed_raw": {"action": "K+"}})
        self.assertTrue(entry2["operated"])
        entry3 = {}
        rec(entry3, {"error_type": "ok", "parsed_raw": {"action": "nonsense"}})
        self.assertTrue(entry3["invalid_output"])
        entry4 = {}
        rec(entry4, {"error_type": "truncated", "parsed_raw": None})
        self.assertTrue(entry4["technical"])


if __name__ == "__main__":
    unittest.main(verbosity=2)

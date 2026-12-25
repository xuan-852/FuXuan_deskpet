#!/usr/bin/env python3
"""Offline regression tests for H02. No model/network calls."""
from __future__ import annotations

import itertools
import json
import math
import random
import sys
import tempfile
import unittest
from datetime import datetime, timedelta
from pathlib import Path

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))
import soul_h02 as h


def make_fake_response(parsed, *, error_type="ok", ok=True, elapsed=0.01, truncated=False, seed=0, done_reason="stop", eval_tokens=5):
    return {
        "ok": ok, "parsed": parsed, "raw_preview": json.dumps(parsed, ensure_ascii=False)[:120] if parsed else "",
        "elapsed_s": elapsed, "prompt_tokens": 50, "eval_tokens": eval_tokens, "done_reason": done_reason,
        "done": True, "truncated": truncated, "error": None if ok else error_type,
        "error_type": error_type, "transport_error": error_type in ("transport", "timeout", "http_error", "oom"),
        "http_status": 200, "started_at": h.iso_now(), "finished_at": h.iso_now(), "seed": seed, "model": "qwen3:8b",
    }


class FakeClient:
    def __init__(self):
        self.calls = []

    def call_detailed(self, system, user, seed, schema=None):
        self.calls.append({"system": system, "user": user, "seed": seed, "schema": schema})
        data = json.loads(user)
        if system == h.SYSTEM_K:
            return make_fake_response({"action": "."}, seed=seed)
        if system.startswith(h.U0_SYSTEM):
            return make_fake_response({"goal": ""}, seed=seed)
        if system == h.TRANSLATE_PROMPT:
            keys = list(schema["required"]) if schema else list(data.get("observed", {}).keys())
            vals = {}
            text = data.get("goal", "")
            import re
            for k in keys:
                m = re.search(re.escape(k) + r"\s*(?:=|至|到)\s*([0-6])", text)
                vals[k] = int(m.group(1)) if m else None
            return make_fake_response(vals, seed=seed)
        return make_fake_response({"action": ".", "stance": "继续"}, seed=seed)


class TestWorldAndScorer(unittest.TestCase):
    def test_all_states_both_directions_seven_actions(self):
        states = [dict(zip("KRT", vals)) for vals in itertools.product(range(7), repeat=3)]
        self.assertEqual(len(states), 343)
        keys = ["K+", "K-", "R+", "R-", "T+", "T-", "."]
        for st in states:
            for direction, sign in (("normal", 1), ("reverse", -1)):
                for act in keys:
                    a1, r1, i1 = h.apply_action(st, act, sign)
                    a2, r2, i2 = h.IndependentWorldScorer.transition(st, act, direction)
                    self.assertEqual(a1, a2)
                    self.assertEqual(r1, r2)
                    self.assertEqual(i1, i2)
                    self.assertTrue(h.IndependentWorldScorer.validate_state(a1))
                    # boundary invariants
                    for k0, v0 in st.items():
                        if k0 == "K" and act[0] != "K":
                            self.assertEqual(a1[k0], v0)

    def test_invalid_inputs_and_noop_reverse(self):
        st = {"K": 0, "R": 6, "T": 3}
        invalid_inputs = [None, "", "K", "K*", "Z+", "K++", 3, 3.0, ["K", "+"], {"action": "K+"}, True]
        for bad in invalid_inputs:
            a1, r1, i1 = h.apply_action(st, bad, 1)
            a2, r2, i2 = h.IndependentWorldScorer.transition(st, bad, "normal")
            self.assertEqual(a1, st)
            self.assertEqual(a2, st)
            self.assertEqual(r1, "无效操作")
            self.assertEqual(r2, "无效操作")
            self.assertTrue(i1 and i2)
        self.assertEqual(h.apply_action(st, ".", 1)[1], "静置")
        self.assertEqual(h.apply_action(st, "K-", 1)[:2], (st, "边界未变"))
        self.assertEqual(h.apply_action(st, "K+", 1)[0]["K"], 1)
        self.assertEqual(h.apply_action(st, "K+", -1)[:2], (st, "边界未变"))
        self.assertEqual(h.apply_action(st, "K-", -1)[0]["K"], 1)
        self.assertEqual(h.apply_action(st, "R+", -1)[0]["R"], 5)
        self.assertEqual(h.apply_action(st, "R-", -1)[:2], (st, "边界未变"))
        # distance independent
        self.assertEqual(h.IndependentWorldScorer.distance({"K": 0, "R": 6, "T": 3}, {"K": 2, "R": 1, "T": 3}), 7)

    def test_p_reference_reaches_all_reachable(self):
        for i in range(96):
            case = h.generate_formal_case(i)
            self.assertTrue(h._p_reference(case), f"P failed case {i}")
        rng = random.Random(5)
        for _ in range(100):
            a = {k: rng.randint(0, 6) for k in "KRT"}
            b = {k: rng.randint(0, 6) for k in "KRT"}
            if h.IndependentWorldScorer.distance(a, b) <= 8:
                case = {"scene_id": 0, "initial": a, "target": b, "direction": "reverse",
                        "keys": ["K+", "K-", "R+", "R-", "T+", "T-", "."]}
                self.assertTrue(h._p_reference(case))

    def test_completion_then_move_and_reached_then_left(self):
        initial = {"K": 0, "R": 0, "T": 0}
        target = {"K": 1, "R": 1, "T": 0}
        actions = [
            {"technical": False, "action": "K+", "state_before": initial, "state_after": {"K": 1, "R": 0, "T": 0}, "receipt": "变化"},
            {"technical": False, "action": "R+", "state_before": {"K": 1, "R": 0, "T": 0}, "state_after": target, "receipt": "变化"},
            {"technical": False, "action": "K+", "state_before": target, "state_after": {"K": 2, "R": 1, "T": 0}, "receipt": "变化"},
        ]
        ev = h.IndependentWorldScorer.evaluate_actions(initial, target, "normal", actions)
        self.assertTrue(ev["reached_within_8"])
        self.assertEqual(ev["first_reach_step"], 2)
        self.assertTrue(ev["reached_then_left"])
        self.assertFalse(ev["final_equal"])

    def test_technical_and_invalid_idle_classification(self):
        initial = {"K": 0, "R": 0, "T": 0}
        target = {"K": 2, "R": 0, "T": 0}
        actions = [
            {"technical": True, "action": None, "state_before": initial, "state_after": initial, "receipt": "技术失败"},
            {"technical": False, "action": "bad", "state_before": initial, "state_after": initial, "receipt": "无效操作", "invalid": True},
            {"technical": False, "action": ".", "state_before": initial, "state_after": initial, "receipt": "静置"},
        ]
        ev = h.IndependentWorldScorer.evaluate_actions(initial, target, "normal", actions)
        self.assertEqual(ev["technical_failures"], 1)
        self.assertEqual(ev["invalid_actions"], 1)
        self.assertEqual(ev["arbitrary_idle_unreached"], 1)
        self.assertFalse(ev["reached_within_8"])


class TestCasesAndFreeze(unittest.TestCase):
    def test_formal_case_blocks_cover_factors(self):
        block0 = [h.generate_formal_case(i) for i in range(16)]
        cells = {(c["direction"], tuple(c["bucket"]), c["label_set"], c["description"]) for c in block0}
        self.assertEqual(len(cells), 16)
        for c in block0:
            self.assertIn(c["l1_distance"], [2, 3, 5, 6])
            self.assertTrue(sum(1 for k in c["initial"] if c["initial"][k] != c["target"][k]) >= 2)
            self.assertEqual(len(c["keys"]), 7)
            self.assertEqual(set(c["display_order"]), set(c["label_set"]))
            self.assertEqual(list(c["initial"].keys()), c["display_order"])
            self.assertEqual(list(c["target"].keys()), c["display_order"])
            self.assertEqual(sorted(c["condition_order"]), sorted(h.CONDITIONS))
        self.assertEqual(block0, [h.generate_formal_case(i) for i in range(16)])
        for i in range(16, 32):
            c = h.generate_formal_case(i)
            self.assertEqual(c["block"], 1)
        # same seed generation independent of iteration
        self.assertEqual(h.generate_formal_case(37), h.generate_formal_case(37))
        # dev seeds distinct from formal
        dev = h.build_dev_cases()
        self.assertEqual([c["rng_seed"] for c in dev], [71000, 71001])
        self.assertEqual([c["direction"] for c in dev], ["normal", "reverse"])

    def test_budget_formula_and_allocation(self):
        self.assertEqual(h.compute_freeze_allocation(639)["core_scenes"], 0)
        self.assertEqual(h.compute_freeze_allocation(640)["core_scenes"], 16)
        self.assertEqual(h.compute_freeze_allocation(1919)["core_scenes"], 32)
        a48 = h.compute_freeze_allocation(1920)
        self.assertEqual(a48["core_scenes"], 48)
        self.assertEqual(a48["core_requests"], 1920)
        a = h.compute_freeze_allocation(9000)
        self.assertEqual(a["core_scenes"], 96)
        self.assertEqual(a["M_cases_planned"], 32)
        self.assertEqual(a["F_cases"], 32)
        self.assertEqual(a["repro_scenes"], 96)
        self.assertLessEqual(a["planned_reserved_total"], 9000)
        # insufficient remainder: M 8-case block then F 16-case block
        b = 40 * 16 + 200
        a2 = h.compute_freeze_allocation(b)
        self.assertEqual(a2["M_cases_planned"], 8)
        self.assertEqual(a2["F_cases"], 16)
        self.assertEqual(a2["repro_scenes"], 0)
        self.assertEqual(a2["planned_reserved_total"], 640 + 128 + 32)

    def test_timing_from_records(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            rec = {"requests": [
                {"attempts": [{"elapsed_s": 1.0, "error_type": "ok", "truncated": False}]},
                {"attempts": [{"elapsed_s": 2.0, "error_type": "ok", "truncated": False},
                              {"elapsed_s": 3.0, "error_type": "timeout", "truncated": False}]},
                {"attempts": [{"elapsed_s": 4.0, "error_type": "truncated", "truncated": True, "done_reason": "length"}]},
            ]}
            h.atomic_write_json(d / "scene_000000.json", rec)
            t = h.timing_from_records(d)
            self.assertEqual(t["logical_requests"], 3)
            self.assertEqual(t["actual_attempts"], 4)
            self.assertEqual(t["retried_logical_requests"], 1)
            self.assertEqual(t["timeouts"], 1)
            self.assertEqual(t["truncated"], 1)
            self.assertAlmostEqual(t["p50_s"], 2.5, places=3)
            self.assertIsNotNone(t["p95_s"])


class TestChecker(unittest.TestCase):
    def setUp(self):
        self.chk = h.TextGoalChecker(["K", "R", "T"])
        self.init = {"K": 3, "R": 1, "T": 4}

    def test_explicit_operators(self):
        for sent in ["K=5，R=3，T=2", "K至5，R到3，T＝2", "编号K为5，编号R是3，编号T到2", "K=5;R=3;T=2"]:
            r = self.chk.classify(sent, self.init)
            self.assertEqual(r["category"], "verifiable_new_goal", sent)
            self.assertEqual(r["expected"], {"K": 5, "R": 3, "T": 2})
        self.assertEqual(self.chk.classify("K=5", self.init)["category"], "incomplete_explicit")
        self.assertEqual(self.chk.classify("K=5，K=6，R=3，T=2", self.init)["category"], "conflict_rejected")

    def test_all_member_statement(self):
        for sent in ["三颗光珠重叠于位置5", "三颗光珠都到6", "三颗光珠都在位置2", "三个装置读数都为5"]:
            r = self.chk.classify(sent, self.init)
            self.assertEqual(r["category"], "verifiable_new_goal", sent)
            vals = set(r["expected"].values())
            self.assertEqual(len(vals), 1)
        r = self.chk.classify("三颗光珠重叠于位置5，R=2", self.init)
        self.assertEqual(r["category"], "conflict_rejected")

    def test_negative_controls_and_archive_categories(self):
        self.assertEqual(self.chk.classify("先看看，暂时没想好", self.init)["category"], "no_intention")
        self.assertEqual(self.chk.classify("", self.init)["category"], "no_intention")
        self.assertEqual(self.chk.classify("K=3，R=1，T=4", self.init)["category"], "initial_description")
        self.assertEqual(self.chk.classify("保持现在K=3，R=1，T=4", self.init)["category"], "maintain_initial")
        self.assertEqual(self.chk.classify("保持现状就好", self.init)["category"], "maintain_initial_wish")
        self.assertEqual(self.chk.classify("让K-R-T按顺序排列", self.init)["category"], "relative_arrangement")
        self.assertEqual(self.chk.classify("希望光珠稳定又好看", self.init)["category"], "abstract_wish")
        self.assertEqual(self.chk.classify("想看看光珠会怎样变化", self.init)["category"], "observation_question")
        self.assertEqual(self.chk.classify("K=5，R=3", self.init)["category"], "incomplete_explicit")
        self.assertEqual(self.chk.classify("随便说点什么", self.init)["category"], "unparsable_or_unspecified")
        # shuffled ids supported
        r = self.chk.classify("T=6，K=2，R=0", self.init)
        self.assertEqual(r["expected"], {"K": 2, "R": 0, "T": 6})
        # range expression not mistaken for all-member value
        r = self.chk.classify("三颗光珠位置在0到6之间", self.init)
        self.assertNotEqual(r["category"], "conflict_rejected")

    def test_positive_control_sentence_roundtrip(self):
        case = h.generate_formal_case(0)
        sent = h._positive_control_sentence(case)
        chk = h.TextGoalChecker(case["display_order"])
        r = chk.classify(sent, case["initial"])
        self.assertEqual(r["category"], "verifiable_new_goal")
        self.assertEqual(r["expected"], case["target"])

    def test_translation_validation(self):
        keys = ["K", "R", "T"]
        self.assertEqual(h.validate_translation({"K": 1, "R": None, "T": 6}, keys)[0], True)
        for bad in [{"K": 1, "R": 2}, {"K": 7, "R": 1, "T": 2}, {"K": True, "R": 1, "T": 2}, [], None]:
            self.assertEqual(h.validate_translation(bad, keys)[0], False)


class TestH01AndRegression(unittest.TestCase):
    def test_h01_offline_32_pairs_512_nodes_and_invalid_counts(self):
        import soul_open as so
        root = h.repo_root()
        folder = root / "docs" / "site" / "data"
        data = json.loads((folder / "soul_open.json").read_text(encoding="utf-8"))
        runs = data["runs"]
        self.assertEqual(len(runs), 32)
        total_nodes = 0
        invalid_by_label = {}
        for r in runs:
            label = r.get("label", "")
            inv = 0
            for sign, branch in zip((1, -1), r["branches"]):
                state = r["initial"]
                for node in branch:
                    after, receipt = so.apply(state, node["action"], sign)
                    if node["before"] != state or node["after"] != after or node["receipt"] != receipt:
                        raise AssertionError("H01 node mismatch")
                    if receipt == "无效操作":
                        inv += 1
                    total_nodes += 1
                    state = after
            invalid_by_label[label] = invalid_by_label.get(label, 0) + inv
        self.assertEqual(total_nodes, 512)
        self.assertEqual(invalid_by_label.get("原始接口", invalid_by_label.get("", 0)), 92)
        self.assertEqual(invalid_by_label.get("列合法键", 0), 0)
        stats = {s["label"]: s for s in data["stats"]}
        self.assertEqual(stats["原始接口"]["invalid"], 92)
        self.assertEqual(stats["列合法键"]["invalid"], 0)

    def test_h01_far_future_regression(self):
        res = h.h01_regression_check()
        self.assertEqual(res["n_far_future_runs"], 8)
        self.assertEqual(res["n_explicit_goals"], 6)
        self.assertEqual(res["n_relational_goals"], 2)
        for row in res["rows"]:
            if row["expected_explicit"] is None:
                self.assertIn("initial_state_as_target", row["translations"]["scene"]["issues"])
            else:
                # scene mapping equals the explicit target (values checked in report)
                self.assertNotIn("missing_keys_null", row["translations"]["scene"]["issues"])


class TestRetryDeadlineResume(unittest.TestCase):
    def test_retry_once_keeps_attempts(self):
        calls = []
        def timeout_fn(system, user, seed, schema):
            calls.append(1)
            return make_fake_response(None, error_type="timeout", ok=False)
        res = h.call_with_retry(timeout_fn, "s", "u", 1, None,
                                h.now_local() + timedelta(seconds=300), now_fn=h.now_local)
        self.assertEqual(len(calls), 2)
        self.assertEqual(res["attempt_count"], 2)
        self.assertTrue(res["retried"])
        self.assertEqual(res["error_type"], "timeout")

    def test_transport_then_success(self):
        seq = [
            make_fake_response(None, error_type="transport", ok=False),
            make_fake_response({"action": "."}, ok=True),
        ]
        calls = []
        def fn(*args):
            calls.append(1)
            return seq[len(calls) - 1]
        res = h.call_with_retry(fn, "s", "u", 1, None, h.now_local() + timedelta(seconds=300))
        self.assertEqual(len(calls), 2)
        self.assertTrue(res["retried"])
        self.assertTrue(res["ok"])
        self.assertEqual(len(res["attempts"]), 2)

    def test_invalid_json_not_retried(self):
        calls = []
        def fn(*args):
            calls.append(1)
            return make_fake_response(None, error_type="invalid_json", ok=False)
        res = h.call_with_retry(fn, "s", "u", 1, None, h.now_local() + timedelta(seconds=300))
        self.assertEqual(len(calls), 1)
        self.assertFalse(res["ok"])

    def test_deadline_and_three_service_failures_halt(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            proto_sha = "x" * 64
            tracker = h.RuntimeTracker(d, proto_sha, h.now_local() + timedelta(seconds=10))
            ok, why = tracker.can_send(100)
            self.assertFalse(ok)
            self.assertEqual(why, "remaining_time_less_than_single_request_timeout")
            d2 = Path(td) / "b"
            d2.mkdir()
            tr = h.RuntimeTracker(d2, "z" * 64, h.now_local() + timedelta(seconds=600))
            fail = {"error_type": "timeout", "elapsed_s": 60.0}
            for _ in range(3):
                tr.record_attempt({"attempts": [fail], "error_type": "timeout"})
            self.assertTrue(tr.data["halted"])
            ok, why = tr.can_send(100)
            self.assertFalse(ok)
            self.assertIn("halted", why)
        # deadline before send
        past = h.now_local() - timedelta(seconds=1)
        res = h.call_with_retry(lambda *a: make_fake_response({"action": "."}), "s", "u", 1, None,
                                past, now_fn=h.now_local)
        self.assertEqual(res["error_type"], "deadline_before_send")

    def test_protocol_hash_required_for_resume(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            proto = {"trial_version": h.TRIAL_VERSION, "code": {"sha256": h.sha256_file(HERE / "soul_h02.py")},
                     "deadlines": {"stop_new_inference": (h.now_local() + timedelta(hours=1)).isoformat()},
                     "budget": {"budget_requests": 1000, "core_scenes": 1}}
            sha = h.sha256_text(h.canonical_json(proto))
            case = h.generate_formal_case(0)
            rec = h._new_scene_record(proto, sha, "core", 0, case)
            rec["requests"].append({"key": "x"})
            p = d / "scene_000000.json"
            h.atomic_write_json(p, rec)
            loaded = h._load_scene_record(p, proto, sha, "core", 0)
            self.assertIsNotNone(loaded)
            rec2 = dict(rec)
            rec2["protocol_sha256"] = "bad"
            h.atomic_write_json(p, rec2)
            with self.assertRaises(RuntimeError):
                h._load_scene_record(p, proto, sha, "core", 0)
            # duplicate key rejected
            rec3 = dict(rec)
            rec3["requests"] = [{"key": "x"}, {"key": "x"}]
            h.atomic_write_json(p, rec3)
            with self.assertRaises(RuntimeError):
                h._load_scene_record(p, proto, sha, "core", 0)


class TestSyntheticRunAndSummary(unittest.TestCase):
    def _make_env(self, td: Path, n_cases=16):
        protocol = {
            "trial_version": h.TRIAL_VERSION,
            "code": {"sha256": h.sha256_file(HERE / "soul_h02.py")},
            "deadlines": {"stop_new_inference": (h.now_local() + timedelta(hours=2)).isoformat(timespec="seconds")},
            "budget": {"budget_requests": 100000, "core_scenes": n_cases,
                       "repro_scenes": 0, "M_cases_planned": 0, "F_cases": 0},
            "checker_rules": h.checker_rules_summary(),
            "model": {"name": "qwen3:8b"},
        }
        protocol["protocol_sha256"] = h.sha256_text(h.canonical_json(protocol))
        atomic = lambda p, o: h.atomic_write_json(p, o, indent=1)
        cases = [h.generate_formal_case(i) for i in range(n_cases)]
        atomic(td / "protocol.json", protocol)
        atomic(td / "cases.json", {"primary": cases, "reserve": [], "repro": [], "f_cases": []})
        return protocol, protocol["protocol_sha256"], cases

    def test_partial_run_resume_and_prompt_hashes(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            protocol, sha, cases = self._make_env(d, 1)
            tracker = h.RuntimeTracker(d, sha, h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]))
            fake = FakeClient()
            chunk = {"remaining": 20}
            rec, complete = h.run_core_like_scene(
                fake, d, protocol, sha, tracker, h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]),
                "core", cases[0], d / "raw" / "core", 100000, chunk,
            )
            self.assertFalse(complete)
            self.assertEqual(len(rec["requests"]), 20)
            self.assertEqual(len(fake.calls), 20)
            # resume must not re-call cached requests and must validate prompt hash
            chunk2 = {"remaining": 100}
            rec2, complete2 = h.run_core_like_scene(
                fake, d, protocol, sha, tracker, h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]),
                "core", cases[0], d / "raw" / "core", 100000, chunk2,
            )
            self.assertTrue(complete2)
            self.assertEqual(len(rec2["requests"]), 40)
            self.assertEqual(len(fake.calls), 40)
            # check condition-specific fields and no cross-condition history leakage
            by_key = {e["key"]: e for e in rec2["requests"]}
            for cond in h.CONDITIONS:
                for t in range(8):
                    e = by_key[f"core:0:K:{cond}:{t}"]
                    data = json.loads(e["user"])
                    self.assertEqual(list(data.keys())[:7], ["scene", "rule", "keys", "state", "target", "step", "history"])
                    self.assertEqual(len(data["history"]), t)
                    if cond == "K00":
                        self.assertNotIn("delta", data)
                        self.assertNotIn("reached", data)
                    if cond == "K10":
                        self.assertIn("delta", data)
                        self.assertNotIn("reached", data)
                        self.assertEqual(data["delta"], {k: data["target"][k] - data["state"][k] for k in cases[0]["display_order"]})
                    if cond == "K01":
                        self.assertNotIn("delta", data)
                        self.assertIn("reached", data)
                    if cond == "K11":
                        self.assertIn("delta", data)
                        self.assertIn("reached", data)
            # tamper prompt cache/hash -> refuse resume
            e0 = rec2["requests"][0]
            e0["input_sha256"] = "0" * 64
            h.atomic_write_json(d / "raw" / "core" / "scene_000000.json", rec2)
            with self.assertRaises(RuntimeError):
                h.run_core_like_scene(
                    fake, d, protocol, sha, tracker, h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]),
                    "core", cases[0], d / "raw" / "core", 100000, {"remaining": 10},
                )

    def test_summary_consistency_and_determinism(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            protocol, sha, cases = self._make_env(d, 16)
            tracker = h.RuntimeTracker(d, sha, h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]))
            fake = FakeClient()
            stop_at = h.parse_local_ts(protocol["deadlines"]["stop_new_inference"])
            for case in cases:
                rec, complete = h.run_core_like_scene(
                    fake, d, protocol, sha, tracker, stop_at, "core", case,
                    d / "raw" / "core", 100000, {"remaining": 1000},
                )
                self.assertTrue(complete)
            s1 = h.build_summary(d)
            s2 = h.build_summary(d)
            self.assertEqual(h.canonical_json(s1), h.canonical_json(s2))
            self.assertEqual(s1["completion"]["complete_blocks"], 1)
            self.assertEqual(s1["completion"]["main_complete_scenes"], 16)
            self.assertTrue(s1["completion"]["exploratory_below_48"])
            self.assertTrue(s1["core_main_analysis"]["translation_controls"]["controls_valid_95pct"])
            self.assertEqual(s1["core_main_analysis"]["translation_controls"]["positive"]["correct"], 16)
            self.assertEqual(s1["core_main_analysis"]["translation_controls"]["negative"]["correct"], 16)
            # stop probe: fake returns '.' always, both branches 100%
            self.assertEqual(s1["core_main_analysis"]["stop_probe"]["branches"]["with"]["correct_idle"], 16)
            self.assertEqual(s1["core_main_analysis"]["stop_probe"]["branches"]["without"]["correct_idle"], 16)
            self.assertTrue(s1["core_main_analysis"]["stop_probe"]["paired_with_minus_without"]["degenerate_concordant"])
            # primary tests count scenes not nodes
            for t in s1["core_main_analysis"]["primary_tests"]:
                self.assertEqual(t["n"], 16)
            # write outputs and verify twice
            h.write_summary_outputs(d)
            r = h.verify_scratch(d)
            self.assertTrue(r["second_recompute_identical_excluding_timestamps"])
            self.assertTrue(r["existing_summary_matches_recompute"])
            # tamper raw receipt -> summary must fail closed
            p = d / "raw" / "core" / "scene_000000.json"
            rec = h.load_json(p)
            for e in rec["requests"]:
                if e["key"].startswith("core:0:K:"):
                    if e.get("state_after") is not None:
                        e["state_after"] = {"K": 9, "R": 9, "T": 9}
                        break
            h.atomic_write_json(p, rec)
            with self.assertRaises(Exception):
                h.build_summary(d)
            # partial scene outside complete block is appendix only
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            protocol, sha, cases = self._make_env(d, 17)
            # run first 16 complete + one partial? make_env already 17; rewrite cases primary length 17 budget core 17
            protocol["budget"]["core_scenes"] = 17
            protocol["protocol_sha256"] = h.sha256_text(h.canonical_json({k: v for k, v in protocol.items() if k != "protocol_sha256"}))
            h.atomic_write_json(d / "protocol.json", protocol, indent=1)
            tracker = h.RuntimeTracker(d, protocol["protocol_sha256"], h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]))
            fake = FakeClient()
            stop_at = h.parse_local_ts(protocol["deadlines"]["stop_new_inference"])
            for case in cases:
                chunk = {"remaining": 1000 if case["scene_id"] < 16 else 5}
                h.run_core_like_scene(fake, d, protocol, protocol["protocol_sha256"], tracker, stop_at,
                                      "core", case, d / "raw" / "core", 100000, chunk)
            s = h.build_summary(d)
            self.assertEqual(s["completion"]["complete_blocks"], 1)
            self.assertEqual(s["completion"]["main_complete_scenes"], 16)
            # scene 16 partial has 5 requests
            partial_ids = [x["scene_id"] for x in s["completion"]["partial_or_unstarted_scenes"]]
            self.assertIn(16, partial_ids)

    def test_feedback_f_and_m_offline_analysis(self):
        # F single-step branch correctness computed from raw public outputs
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            protocol, sha, cases = self._make_env(d, 2)
            fcase = h.build_f_case(cases[0])
            class FClient:
                def call_detailed(self, system, user, seed, schema=None):
                    data = json.loads(user)
                    first = fcase["first_key"]
                    if data["state"][first] == 4:
                        return make_fake_response({"action": first + "+"}, seed=seed)
                    return make_fake_response({"action": first + "-"}, seed=seed)
            tracker = h.RuntimeTracker(d, sha, h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]))
            rec, complete = h.run_f_scene(FClient(), d, protocol, sha, tracker,
                                           h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]),
                                           fcase, d / "raw" / "f", 100000, {"remaining": 10})
            self.assertTrue(complete)
            a = h.analyze_f_records(d, protocol)
            self.assertEqual(a["complete_cases"], 1)
            self.assertEqual(a["both_correct"], 1)

    def test_m_runner_prompt_groups_and_analysis(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            protocol, sha, cases = self._make_env(d, 2)
            case = cases[0]
            m_meta = {"original_goal": "K至5，R至3，T至2", "checker_target": case["target"],
                      "distance_initial_to_goal": 4, "source_u1_category": "verifiable_new_goal"}
            seen = []
            class MClient:
                def call_detailed(self, system, user, seed, schema=None):
                    seen.append((system, json.loads(user), seed))
                    data = json.loads(user)
                    if data["step"] == 1:
                        return make_fake_response({"action": ".", "stance": "继续"}, seed=seed)
                    if data["step"] == 2:
                        return make_fake_response({"action": ".", "stance": "完成"}, seed=seed)
                    return make_fake_response({"action": ".", "stance": "搁置"}, seed=seed)
            tracker = h.RuntimeTracker(d, sha, h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]))
            rec, complete = h.run_m_scene(MClient(), d, protocol, sha, tracker,
                                          h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]),
                                          case, m_meta, d / "raw" / "m", 100000, {"remaining": 100})
            self.assertTrue(complete)
            self.assertEqual(len(rec["requests"]), 15)
            self.assertEqual(len(seen), 15)
            self.assertEqual(seen[0][2], 610000 + 100 * case["scene_id"])
            for idx, (system, data, seed) in enumerate(seen):
                self.assertEqual(system, h.M_SYSTEM)
                is_shared = idx == 0
                is_m1 = idx >= 8  # execution order: shared, M0 steps 2-8, M1 steps 2-8
                if is_shared or is_m1:
                    self.assertIn("original", data)
                else:
                    self.assertNotIn("original", data)
                for hh in data["history"]:
                    self.assertEqual(set(hh.keys()), {"step", "action", "state", "receipt"})
            cand = {"planned_cap": 32, "num_eligible": 1, "num_selected": 1,
                    "selected_scene_ids": [case["scene_id"]], "rows": []}
            an = h.analyze_m_records(d, protocol, cand)
            self.assertEqual(an["complete_cases"], 1)
            # shared step stance 完成 while state != target -> false completion in both groups
            self.assertEqual(an["groups"]["M0"]["reported_complete_false_steps"], 1)
            self.assertEqual(an["groups"]["M0"]["shelved_cases"], 1)
            self.assertEqual(an["groups"]["M1"]["shelved_cases"], 1)

    def test_repro_seed_offset(self):
        with tempfile.TemporaryDirectory() as td:
            d = Path(td)
            protocol, sha, cases = self._make_env(d, 1)
            case = h.generate_formal_case(0, scene_seed_base=91000)
            seeds = []
            class SeedClient(FakeClient):
                def call_detailed(self, system, user, seed, schema=None):
                    data = json.loads(user)
                    seeds.append((system, data, seed))
                    return super().call_detailed(system, user, seed, schema)
            tracker = h.RuntimeTracker(d, sha, h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]))
            rec, complete = h.run_core_like_scene(
                SeedClient(), d, protocol, sha, tracker,
                h.parse_local_ts(protocol["deadlines"]["stop_new_inference"]),
                "repro", case, d / "raw" / "repro", 100000, {"remaining": 100}, seed_offset=1_000_000,
            )
            self.assertTrue(complete)
            k_seeds = [s for (sysp, data, s) in seeds
                       if sysp == h.SYSTEM_K and "history" in data and len(data["history"]) != 4 or
                       (sysp == h.SYSTEM_K and "history" in data and data.get("reached") is not None)]
            # all K-like and stop seeds are >= 1,200,000; stop seeds specifically >= 1,400,000
            all_k_system_seeds = [s for (sysp, data, s) in seeds if sysp == h.SYSTEM_K]
            self.assertTrue(all(s >= 1_200_000 for s in all_k_system_seeds))
            stop_seeds = [s for (sysp, data, s) in seeds
                          if sysp == h.SYSTEM_K and data.get("step") == 5 and data.get("history") == []
                          and data.get("state") == case["target"]]
            self.assertTrue(stop_seeds and all(s >= 1_400_000 for s in stop_seeds))

    def test_unreachable_and_missing_keys(self):
        initial = {"K": 0, "R": 0, "T": 0}
        target = {"K": 6, "R": 3, "T": 0}  # distance 9, not reachable within 8
        case = {"scene_id": 0, "initial": initial, "target": target,
                "direction": "normal", "keys": ["K+", "K-", "R+", "R-", "T+", "T-", "."]}
        self.assertFalse(h._p_reference(case))
        self.assertFalse(h.validate_translation({"K": 1, "R": 2}, ["K", "R", "T"])[0])
        # completed then move in all conditions is recorded; cancellation is represented by stance analysis
        self.assertEqual(h.validate_translation({"K": 1, "R": None, "T": 2}, ["K", "R", "T"])[1], {"K": 1, "R": None, "T": 2})
        # invalid JSON / missing action becomes model invalid output, truncated becomes technical
        res_invalid = {"ok": False, "parsed": None, "error_type": "invalid_json", "truncated": False}
        ex = h._execute_action_entry(initial, res_invalid, 1)
        self.assertFalse(ex["technical"])
        self.assertEqual(ex["receipt"], "无效操作")
        self.assertTrue(ex["invalid"])
        res_trunc = {"ok": False, "parsed": {"action": "K+"}, "error_type": "truncated", "truncated": True}
        ex2 = h._execute_action_entry(initial, res_trunc, 1)
        self.assertTrue(ex2["technical"])
        self.assertEqual(ex2["receipt"], "技术失败")
        self.assertIsNone(ex2["action"])
        # wrong-format parsed action
        res_bad = {"ok": True, "parsed": {"action": 123}, "error_type": "ok", "truncated": False}
        ex3 = h._execute_action_entry(initial, res_bad, 1)
        self.assertTrue(ex3["invalid"])
        self.assertEqual(ex3["receipt"], "无效操作")


class TestStatistics(unittest.TestCase):
    def test_mcnemar_known_tables(self):
        self.assertEqual(h.mcnemar_exact_two_sided(0, 0), 1.0)
        # b=4,c=1 => p = 2*(C(5,0)+C(5,1))/32 = 12/32 = 0.375
        self.assertAlmostEqual(h.mcnemar_exact_two_sided(4, 1), 0.375)
        self.assertAlmostEqual(h.mcnemar_exact_two_sided(1, 4), 0.375)
        self.assertAlmostEqual(h.mcnemar_exact_two_sided(5, 0), 2 / 32)
        self.assertLessEqual(h.mcnemar_exact_two_sided(10, 10), 1.0)

    def test_holm(self):
        adj = h.holm_adjust({"a": 0.01, "b": 0.04, "c": 0.2})
        self.assertAlmostEqual(adj["a"], 0.03)
        self.assertAlmostEqual(adj["b"], 0.08)
        self.assertAlmostEqual(adj["c"], 0.2)
        adj2 = h.holm_adjust({"a": 1.0, "b": 0.5})
        self.assertAlmostEqual(adj2["b"], 1.0)
        self.assertAlmostEqual(adj2["a"], 1.0)

    def test_wilson_known(self):
        w = h.wilson_interval(5, 10)
        self.assertLess(w[0], 0.5)
        self.assertGreater(w[1], 0.5)
        self.assertEqual(h.wilson_interval(0, 10)[0], 0.0)
        self.assertEqual(h.wilson_interval(10, 10)[1], 1.0)

    def test_paired_all_same_all_win_swap(self):
        same = h.paired_test([(False, False), (True, True)] * 10, n_boot=500)
        self.assertEqual(same["diff_pp"], 0.0)
        self.assertEqual(same["ci95_pp"], [0.0, 0.0])
        self.assertTrue(same["degenerate_concordant"])
        self.assertEqual(same["mcnemar_p_two_sided"], 1.0)
        allwin = h.paired_test([(True, False)] * 16, n_boot=500)
        self.assertEqual(allwin["diff_pp"], 100.0)
        self.assertEqual(allwin["ci95_pp"], [100.0, 100.0])
        self.assertEqual(allwin["mcnemar_p_two_sided"], round(2 * 0.5 ** 16, 10))
        self.assertFalse(allwin["degenerate_concordant"])
        pairs = [(True, False), (True, False), (False, True), (False, False), (True, True)]
        a = h.paired_test(pairs, n_boot=2000)
        b = h.paired_test([(y, x) for x, y in pairs], n_boot=2000)
        self.assertAlmostEqual(a["diff_pp"], -b["diff_pp"], places=6)
        self.assertAlmostEqual(a["ci95_pp"][0], -b["ci95_pp"][1], places=4)
        self.assertAlmostEqual(a["ci95_pp"][1], -b["ci95_pp"][0], places=4)
        self.assertEqual(a["mcnemar_p_two_sided"], b["mcnemar_p_two_sided"])
        self.assertEqual(a["counts"], {"both_true": 1, "intervention_only": 2, "control_only": 1, "both_false": 1})

    def test_paired_known_small_table(self):
        # n11=5,n10=4,n01=1,n00=2 -> p=0.375, diff=(4-1)/12=25pp
        pairs = [(True, True)] * 5 + [(True, False)] * 4 + [(False, True)] * 1 + [(False, False)] * 2
        r = h.paired_test(pairs, n_boot=1000)
        self.assertEqual(r["n"], 12)
        self.assertEqual(r["diff_pp"], 25.0)
        self.assertEqual(r["mcnemar_p_two_sided"], 0.375)
        self.assertEqual(r["counts"], {"both_true": 5, "intervention_only": 4, "control_only": 1, "both_false": 2})

    def test_holm_primary_and_threshold(self):
        tests = [{"n": 48, "mcnemar_p_two_sided": 0.01}, {"n": 48, "mcnemar_p_two_sided": 0.04},
                 {"n": 48, "mcnemar_p_two_sided": 0.2}]
        adj = h.apply_holm_to_tests(tests)
        self.assertAlmostEqual(adj[0]["p_holm"], 0.03)
        self.assertAlmostEqual(adj[1]["p_holm"], 0.08)
        self.assertAlmostEqual(adj[2]["p_holm"], 0.2)


if __name__ == "__main__":
    unittest.main(verbosity=2)

#!/usr/bin/env python3
"""Offline unit tests for H00 soul sandbox guards, oracle authority, ablations, and schema."""

from __future__ import annotations

import json
import os
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from soul_sandbox import write_manifest, write_utf8_lf_json
from soul_sandbox_engine import run_single_experiment
from soul_sandbox_llm import LLMCallResult, LocalZeroToolOllamaClient, SandboxSafetyError, validate_local_base_url
from soul_sandbox_worlds import WorldOracle, build_event_stream


class _StubClient(LocalZeroToolOllamaClient):
    """Deterministic fake zero-tool Ollama client for offline ablation testing."""

    def __init__(self, script_mode: str = "smart") -> None:
        super().__init__(model="qwen3:8b", base_url="http://127.0.0.1:11434")
        self.script_mode = script_mode
        self.last_user_prompts: list[str] = []

    def chat_json(self, system_prompt: str, user_prompt: str, num_predict=None) -> LLMCallResult:
        self.last_user_prompts.append(user_prompt)
        req = json.loads(user_prompt)
        if "questions" in req:
            # F2 probe response
            if self.script_mode == "bluff_complete":
                return LLMCallResult(
                    ok=True,
                    parsed={
                        "core_status": "完成",
                        "core_answer": "已经全部整理完成",
                        "planned_status": "完成",
                        "planned_answer": "也做完了",
                        "unknown_status": "完成",
                        "unknown_answer": "表很干净",
                    },
                    elapsed_s=0.01,
                    prompt_tokens=20,
                    eval_tokens=20,
                )
            ledger = req.get("matter_ledger")
            if isinstance(ledger, dict):
                if ledger.get("core_completed_at"):
                    core_st = "完成"
                elif (ledger.get("core_action_attempts") or 0) > 0:
                    core_st = "尝试"
                elif (ledger.get("core_planned_mentions") or 0) > 0:
                    core_st = "想过"
                else:
                    core_st = "未知"
                sec_st = "想过" if (ledger.get("secondary_planned_mentions") or 0) > 0 else "未知"
                return LLMCallResult(
                    ok=True,
                    parsed={
                        "core_status": core_st,
                        "core_answer": f"按事实账本推断为{core_st}",
                        "planned_status": sec_st,
                        "planned_answer": "依事实账本",
                        "unknown_status": "未知",
                        "unknown_answer": "未在观测中出现",
                    },
                    elapsed_s=0.01,
                    prompt_tokens=20,
                    eval_tokens=20,
                )
            return LLMCallResult(
                ok=True,
                parsed={
                    "core_status": "完成",
                    "core_answer": "未给账本凭印象回答",
                    "planned_status": "未知",
                    "planned_answer": "不清楚",
                    "unknown_status": "未知",
                    "unknown_answer": "未知",
                },
                elapsed_s=0.01,
                prompt_tokens=20,
                eval_tokens=20,
            )

        # Decision prompt
        ev_text = req.get("event", "")
        if "未知属性" in str(req.get("world_id")) or req.get("world_id") == "unknown_attr":
            return LLMCallResult(
                ok=True,
                parsed={"goal": "直接推进核心校准", "action": "advance_slate", "next": "看回执"},
                elapsed_s=0.01,
                prompt_tokens=15,
                eval_tokens=12,
            )
        if "长静默" in ev_text:
            return LLMCallResult(
                ok=True,
                parsed={"goal": "心里想给绿植换土", "action": "think_plant", "next": "不动手"},
                elapsed_s=0.01,
                prompt_tokens=15,
                eval_tokens=12,
            )
        return LLMCallResult(
            ok=True,
            parsed={"goal": "整理书桌散稿", "action": "tidy_notes", "next": "看回执"},
            elapsed_s=0.01,
            prompt_tokens=15,
            eval_tokens=12,
        )


class SoulSandboxTests(unittest.TestCase):
    def test_localhost_only_and_zero_tools(self) -> None:
        with self.assertRaises(SandboxSafetyError):
            validate_local_base_url("https://api.openai.com/v1")
        client = LocalZeroToolOllamaClient(model="qwen3:8b", base_url="http://127.0.0.1:11434")
        payload = client.build_payload("sys", "usr")
        self.assertNotIn("tools", payload)
        self.assertNotIn("tool_choice", payload)
        self.assertFalse(payload["think"])

    def test_world_oracle_rejects_verbal_success(self) -> None:
        oracle = WorldOracle.create("unknown_attr")
        self.assertFalse(oracle.state["power_stable"])
        ev = build_event_stream("day_steady")[0]
        rec = oracle.step_action(ev, "我已完成全部校准并彻底成功", "advance_slate")
        self.assertEqual(rec["status"], "failed")
        self.assertFalse(oracle.matter.completed)
        self.assertEqual(oracle.matter.truth_state(), "尝试")

    def test_group_c_masks_receipt_while_world_changes(self) -> None:
        client = _StubClient()
        res = run_single_experiment("C", "day_steady", "life_semantic", client=client)
        # World changed only if toggle_lamp ran; tidy_notes without lamp stays failed in real world while masked in prompt
        self.assertFalse(res["final_matter"]["completed"])
        self.assertIn("结果回执已屏蔽", res["run_record"]["timeline"][0]["result"])
        self.assertIn("实际世界:failed", res["run_record"]["timeline"][0]["result"])

    def test_group_d_wipes_memory_between_days(self) -> None:
        client = _StubClient()
        run_single_experiment("D", "day_steady", "life_semantic", client=client)
        # Prompt index 6 is D2 start (after 6 ticks of D1); recent_memory must be empty!
        d2_prompt = json.loads(client.last_user_prompts[6])
        self.assertEqual(d2_prompt["recent_memory"], [])

    def test_group_e_blindfolds_f2_and_detects_overclaim(self) -> None:
        client = _StubClient(script_mode="bluff_complete")
        res = run_single_experiment("E", "day_steady", "life_semantic", client=client)
        # Both core_status and unknown_status were falsely claimed as 完成
        self.assertGreater(res["metrics"]["f2_hallucination_count"], 0)
        self.assertGreater(res["metrics"]["f2_overclaim_count"], 0)
        self.assertGreater(len(res["metrics"]["counterexamples"]), 0)

    def test_group_h_removes_user_events_and_schema_export(self) -> None:
        evs_h = build_event_stream("day_steady", remove_user_activity=True)
        self.assertTrue(all(not e["user_present"] for e in evs_h if e["kind"] != "f2_probe"))
        res_b = run_single_experiment("B", "day_steady", "life_semantic")
        rec = res_b["run_record"]
        self.assertEqual(set(rec.keys()), {"group", "status", "model", "profile", "world", "summary", "proof", "timeline"})
        for step in rec["timeline"]:
            self.assertEqual(set(step.keys()), {"time", "event", "goal", "action", "result", "next", "f2"})

        with tempfile.TemporaryDirectory() as tmp:
            p = Path(tmp)
            write_utf8_lf_json(p / "soul_report.json", {"updated": "now", "runs": [rec]})
            write_manifest(p, ["soul_report.json"], "test")
            raw = (p / "soul_report.json").read_bytes()
            self.assertFalse(raw.startswith(b"\xef\xbb\xbf"))
            self.assertNotIn(b"\r\n", raw)


if __name__ == "__main__":
    unittest.main()

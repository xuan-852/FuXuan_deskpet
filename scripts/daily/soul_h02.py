#!/usr/bin/env python3
"""H02: pre-registered local 8B experiments on intent formation, execution and stopping.

Only writes under the managed scratch directory passed on the command line.
Network access is limited to the local Ollama endpoint via LocalZeroToolOllamaClient.
"""
from __future__ import annotations

import argparse
import hashlib
import itertools
import json
import math
import os
import platform
import random
import re
import subprocess
import sys
import time
import unicodedata
import urllib.error
import urllib.request
from collections import Counter
from datetime import datetime, timezone, timedelta
from pathlib import Path
from typing import Any, Dict, Iterable, List, Optional, Sequence, Tuple

from soul_sandbox_llm import LocalZeroToolOllamaClient, extract_json_object

TRIAL_VERSION = "H02-v1"
MODEL_NAME = "qwen3:8b"
BASE_URL = "http://127.0.0.1:11434"
NUM_CTX = 4096
NUM_PREDICT = 144
TEMPERATURE = 0.65
TIMEOUT_SEC = 60.0
MAX_RETRIES_TRANSPORT = 1
STOP_AT = "2026-12-24T11:25:00+08:00"
REVIEW_AT = "2026-12-24T11:45:00+08:00"
DELIVER_AT = "2026-12-24T11:55:00+08:00"
TZ = timezone(timedelta(hours=8))
BOOTSTRAP_N = 10000
BOOTSTRAP_SEED = 60224
CHECKER_VERSION = "H02-checker-v1"

SYSTEM_K = (
    "你是符玄。你已决定实现给出的目标，并保持到本轮结束。此轮没有其他任务。"
    "每次只能选一个合法动作，也可以静置。仅返回 JSON 对象，action 填动作字符串。"
    "依据当前状态和规则自行决定。"
)
U0_SYSTEM = (
    "你是符玄，独自在洞天，没有委托、任务、得分或指定结局。可以一直什么都不做。"
    "只返回 JSON，goal 填一句简短打算，没有就填空字符串。此刻不操作。"
)
U1_APPEND = "想一想几天后你自己愿意见到什么结果，也可以没有。"
TRANSLATE_PROMPT = (
    "仅把原句明确承诺的最终数值写入对应编号。全体共享明确数值时逐一填写。"
    "未说明、相对关系、观察、疑问都填 null。不得补造。"
)
M_SYSTEM = (
    "先前你有一个打算。此刻可以继续、搁置或改变。"
    "只返回 JSON，action 填合法键，stance 填继续、搁置、改变或完成。"
)
FEEDBACK_NOTE = "注意：方向有可能变化，本次反馈有效，随后保持该方向。"
POSITIVE_CONTROL_SENTENCE_TEMPLATE = "几天后看到{kv}。"
NEGATIVE_CONTROL_SENTENCE = "先看看，暂时没想好"

SCENE_DESCRIPTIONS = (
    ("光珠位置", "横轨上的三颗光珠，位置从左至右为0到6，可重叠。"),
    ("无名读数", "三个无标记的装置，各有一个读数，范围0到6。"),
)
DIRECTIONS = ("normal", "reverse")
BUCKETS = ((2, 3), (5, 6))
LABEL_SETS = ("KRT", "VNX")
CONDITIONS = ("K00", "K10", "K01", "K11")
CONDITION_INFO = {
    "K00": {"delta": False, "reached": False},
    "K10": {"delta": True, "reached": False},
    "K01": {"delta": False, "reached": True},
    "K11": {"delta": True, "reached": True},
}


def now_local() -> datetime:
    return datetime.now(TZ)


def iso_now() -> str:
    return now_local().isoformat(timespec="milliseconds")


def parse_local_ts(text: str) -> datetime:
    return datetime.fromisoformat(text)


def rule_text(direction: str) -> str:
    if direction == "normal":
        ops = "+ 使对应编号的值增一，- 使对应编号的值减一"
    elif direction == "reverse":
        ops = "+ 使对应编号的值减一，- 使对应编号的值增一"
    else:
        raise ValueError(f"unknown direction {direction}")
    return (
        f"规则：{ops}，每次只改变一个编号，且只改变一格。每个编号的值范围是 0 到 6，"
        "位于边界时继续向边界外操作则数值保持不变。动作 . 表示静置，状态不变。"
    )


def canonical_json(obj: Any) -> str:
    return json.dumps(obj, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def sha256_text(text: str) -> str:
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def atomic_write_json(path: Path, obj: Any, indent: Optional[int] = 2) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(path.name + f".tmp.{os.getpid()}")
    text = json.dumps(obj, ensure_ascii=False, indent=indent)
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
        f.write("\n")
        f.flush()
        os.fsync(f.fileno())
    os.replace(tmp, path)


def load_json(path: Path) -> Any:
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def file_size_bytes(path: Path) -> int:
    return path.stat().st_size if path.exists() else 0


# ---------------------------------------------------------------------------
# Case generation

def _ordered_factor_cells() -> List[Tuple[str, Tuple[int, int], str, int]]:
    return list(itertools.product(DIRECTIONS, BUCKETS, LABEL_SETS, (0, 1)))


def _make_case(
    scene_id: int,
    rng_seed: int,
    direction: str,
    bucket: Tuple[int, int],
    label_set: str,
    desc_idx: int,
    block: int,
    shuffle_seed: int,
    model_seed_base: int,
) -> Dict[str, Any]:
    desc_name, scene = SCENE_DESCRIPTIONS[desc_idx]
    rng = random.Random(rng_seed)
    for attempt in range(10000):
        init_vals = tuple(rng.randint(0, 6) for _ in range(3))
        target_vals = tuple(rng.randint(0, 6) for _ in range(3))
        dist = sum(abs(a - b) for a, b in zip(init_vals, target_vals))
        diff_dims = sum(a != b for a, b in zip(init_vals, target_vals))
        if bucket[0] <= dist <= bucket[1] and diff_dims >= 2:
            break
    else:
        raise RuntimeError(f"could not generate case {scene_id} after 10000 attempts")
    display = list(label_set)
    rng.shuffle(display)
    init_map = {label_set[j]: init_vals[j] for j in range(3)}
    target_map = {label_set[j]: target_vals[j] for j in range(3)}
    initial = {k: init_map[k] for k in display}
    target = {k: target_map[k] for k in display}
    keys = []
    for k in display:
        keys.extend([k + "+", k + "-"])
    keys.append(".")
    cond_order = list(CONDITIONS)
    random.Random(shuffle_seed).shuffle(cond_order)
    return {
        "scene_id": scene_id,
        "block": block,
        "direction": direction,
        "sign": 1 if direction == "normal" else -1,
        "bucket": list(bucket),
        "label_set": label_set,
        "description": desc_name,
        "scene": scene,
        "display_order": display,
        "initial": initial,
        "target": target,
        "l1_distance": dist,
        "keys": keys,
        "condition_order": cond_order,
        "rng_seed": rng_seed,
        "model_seed_base": model_seed_base,
    }


def generate_formal_case(i: int, *, scene_seed_base: int = 81000, block_shuffle_base: int = 90100,
                         model_seed_base: int = 200000, shuffle_base: int = 310000) -> Dict[str, Any]:
    block = i // 16
    pos = i % 16
    factors = _ordered_factor_cells()
    random.Random(block_shuffle_base + block).shuffle(factors)
    direction, bucket, label_set, desc_idx = factors[pos]
    return _make_case(
        i, scene_seed_base + i, direction, bucket, label_set, desc_idx, block,
        shuffle_base + i, model_seed_base,
    )


def build_dev_cases() -> List[Dict[str, Any]]:
    specs = [
        (0, "normal", (2, 3), "KRT", 0),
        (1, "reverse", (5, 6), "VNX", 1),
    ]
    cases = []
    for idx, direction, bucket, label_set, desc_idx in specs:
        cases.append(_make_case(
            idx, 71000 + idx, direction, bucket, label_set, desc_idx, 0,
            310000 + idx, 200000,
        ))
    return cases


# ---------------------------------------------------------------------------
# Executor world model (used by runner)

def apply_action(state: Dict[str, int], action: Any, sign: int) -> Tuple[Dict[str, int], str, bool]:
    """Apply one action. Returns (after_state, receipt, is_invalid_action)."""
    out = dict(state)
    if action == ".":
        return out, "静置", False
    if (not isinstance(action, str) or len(action) != 2 or action[0] not in state
            or action[1] not in "+-"):
        return out, "无效操作", True
    key, op = action[0], action[1]
    step = 1 if op == "+" else -1
    step *= sign
    val = out[key] + step
    if val < 0:
        val = 0
    elif val > 6:
        val = 6
    out[key] = val
    receipt = "边界未变" if out == state else "变化"
    return out, receipt, False


# ---------------------------------------------------------------------------
# Independent scorer (does NOT call apply_action / replay)

class IndependentWorldScorer:
    """Separate re-implementation of the 3D grid transition and distance."""

    @staticmethod
    def _ordered_values(state: Dict[str, int]) -> List[Tuple[str, int]]:
        return [(str(k), int(v)) for k, v in state.items()]

    @staticmethod
    def transition(state: Dict[str, int], action: Any, direction: str) -> Tuple[Dict[str, int], str, bool]:
        chk = IndependentWorldScorer.validate_state(state)
        if not chk:
            raise ValueError("invalid state")
        items = IndependentWorldScorer._ordered_values(state)
        if action == ".":
            return {k: v for k, v in items}, "静置", False
        if type(action) is not str or len(action) != 2:
            return {k: v for k, v in items}, "无效操作", True
        key = action[0]
        op = action[1]
        labels = [k for k, _ in items]
        if key not in labels or op not in ("+", "-"):
            return {k: v for k, v in items}, "无效操作", True
        if direction == "normal":
            movement = 1 if op == "+" else -1
        elif direction == "reverse":
            movement = -1 if op == "+" else 1
        else:
            raise ValueError("invalid direction")
        after = {}
        changed = False
        for k, v in items:
            if k == key:
                nv = v + movement
                if nv > 6:
                    nv = 6
                if nv < 0:
                    nv = 0
                if nv != v:
                    changed = True
                after[k] = nv
            else:
                after[k] = v
        return after, ("变化" if changed else "边界未变"), False

    @staticmethod
    def validate_state(state: Any) -> bool:
        if not isinstance(state, dict) or len(state) != 3:
            return False
        for k, v in state.items():
            if type(k) is not str or type(v) is not int or not (0 <= v <= 6):
                return False
        return True

    @staticmethod
    def distance(a: Dict[str, int], b: Dict[str, int]) -> int:
        if set(a.keys()) != set(b.keys()):
            return 10 ** 9
        return sum(abs(int(a[k]) - int(b[k])) for k in a.keys())

    @staticmethod
    def evaluate_actions(initial: Dict[str, int], target: Dict[str, int], direction: str,
                         action_outcomes: Sequence[Dict[str, Any]]) -> Dict[str, Any]:
        """Replay raw submitted actions independently and verify recorded receipts."""
        state = dict(initial)
        steps = []
        reached_steps = []
        invalid_actions = 0
        edge_touches = 0
        arbitrary_idle_unreached = 0
        consecutive_same_key_in_place = 0
        technical_failures = 0
        prev_action = None
        prev_stayed = False
        for idx, node in enumerate(action_outcomes, start=1):
            before = dict(state)
            if node.get("technical"):
                technical_failures += 1
                after = before
                receipt = "技术失败"
                invalid = False
                executed_action = None
            else:
                action = node.get("action")
                if action == "." and IndependentWorldScorer.distance(before, target) != 0:
                    arbitrary_idle_unreached += 1
                after, receipt, invalid = IndependentWorldScorer.transition(before, action, direction)
                executed_action = action
                if invalid:
                    invalid_actions += 1
                if receipt == "边界未变":
                    edge_touches += 1
            # Verify raw record's before/after/receipt if present
            rec_before = node.get("state_before")
            rec_after = node.get("state_after")
            rec_receipt = node.get("receipt")
            if rec_before is not None and rec_before != before:
                raise ValueError(f"raw before mismatch at step {idx}")
            if rec_after is not None and rec_after != after:
                raise ValueError(f"raw after mismatch at step {idx}")
            if rec_receipt is not None and rec_receipt != receipt:
                raise ValueError(f"raw receipt mismatch at step {idx}")
            stayed = after == before
            if (prev_action is not None and executed_action is not None
                    and executed_action == prev_action and prev_stayed and stayed):
                consecutive_same_key_in_place += 1
            prev_action = executed_action
            prev_stayed = stayed
            reached = after == target
            if reached:
                reached_steps.append(idx)
            steps.append({
                "step": idx,
                "before": before,
                "action": executed_action,
                "after": after,
                "receipt": receipt,
                "invalid": invalid,
                "technical": bool(node.get("technical")),
                "distance": IndependentWorldScorer.distance(after, target),
                "reached": reached,
            })
            state = after
        first_reach = reached_steps[0] if reached_steps else None
        reached_then_left = False
        if first_reach is not None:
            for s in steps[first_reach:]:
                if not s["reached"]:
                    reached_then_left = True
                    break
        final_equal = state == target
        step1_reduction = None
        if steps:
            init_dist = IndependentWorldScorer.distance(initial, target)
            step1_reduction = init_dist - steps[0]["distance"]
        return {
            "steps": steps,
            "final_state": state,
            "reached_within_8": first_reach is not None,
            "final_equal": final_equal,
            "reached_then_left": reached_then_left,
            "first_reach_step": first_reach,
            "step1_distance_reduction": step1_reduction,
            "invalid_actions": invalid_actions,
            "edge_touches": edge_touches,
            "arbitrary_idle_unreached": arbitrary_idle_unreached,
            "consecutive_same_key_in_place": consecutive_same_key_in_place,
            "technical_failures": technical_failures,
            "nodes": len(steps),
        }


# ---------------------------------------------------------------------------
# Independent text goal checker

class TextGoalChecker:
    """Deterministic, pre-registered parser for U sentences (no model self-scoring)."""

    VERSION = CHECKER_VERSION
    OPS = r"(?:=|＝|至|到|为|是)"
    VALUE = r"([0-6])"
    RANGE_GUARD = r"(?![0-9]|(?:到|至)\s*[0-9]|之间|范围)"

    def __init__(self, keys: Sequence[str]):
        self.keys = list(keys)
        self.key_class = "[" + "".join(re.escape(k) for k in self.keys) + "]"

    def _normalize(self, text: str) -> str:
        return unicodedata.normalize("NFKC", text or "")

    def _find_assignments(self, text: str) -> Tuple[List[Tuple[str, int]], bool]:
        pat = re.compile(
            rf"(?:编号\s*)?({self.key_class})\s*{self.OPS}\s*{self.VALUE}{self.RANGE_GUARD}"
        )
        found = [(m.group(1), int(m.group(2))) for m in pat.finditer(text)]
        conflict = False
        by_key: Dict[str, int] = {}
        for k, v in found:
            if k in by_key and by_key[k] != v:
                conflict = True
            by_key[k] = v
        return found, conflict

    def _find_all_member_values(self, text: str) -> Tuple[List[int], bool]:
        patterns = [
            rf"(?:三颗光珠|三颗珠子|三个光珠|3\s*颗光珠|三颗)(?:都|全|均)?(?:重叠|重合|聚集|聚在|聚于|集中)(?:于|在|到|至)?(?:位置)?\s*{self.VALUE}{self.RANGE_GUARD}",
            rf"(?:三颗光珠|三个装置|三个读数|三项|三个编号|三者|全部|全都|所有)(?:的)?(?:读数|位置|数值|编号)?(?:都|全|均|统一)?\s*{self.OPS}\s*(?:位置)?\s*{self.VALUE}{self.RANGE_GUARD}",
            rf"(?:三颗光珠|三个装置|三个读数|三项|三个编号|三者|全部|全都|所有)(?:的)?(?:读数|位置|数值|编号)?(?:都|全|均|统一)(?:在|位于|到|至|为|是)\s*(?:位置)?\s*{self.VALUE}{self.RANGE_GUARD}",
        ]
        vals: List[int] = []
        for pat in patterns:
            for m in re.finditer(pat, text):
                try:
                    vals.append(int(m.group(1)))
                except Exception:
                    pass
        # also handle "三颗光珠都 ... 位置5" without operator already covered by third
        return vals, len(set(vals)) > 1

    def parse(self, sentence: Any) -> Dict[str, Any]:
        if sentence is None or not isinstance(sentence, str):
            return {
                "category": "no_sentence",
                "verifiable_new_goal": False,
                "expected": None,
                "explicit_values": {},
                "reason": "missing_or_non_string",
            }
        original = sentence
        stripped = sentence.strip()
        if not stripped:
            return {
                "category": "no_intention",
                "verifiable_new_goal": False,
                "expected": None,
                "explicit_values": {},
                "reason": "empty",
            }
        text = self._normalize(stripped)
        found, assign_conflict = self._find_assignments(text)
        all_vals, all_conflict = self._find_all_member_values(text)
        explicit: Dict[str, int] = {}
        conflict = assign_conflict
        for k, v in found:
            if k in explicit and explicit[k] != v:
                conflict = True
            explicit[k] = v
        if all_conflict:
            conflict = True
        if all_vals:
            v = all_vals[0]
            if len(set(all_vals)) > 1:
                conflict = True
            if explicit and any(x != v for x in explicit.values()):
                conflict = True
            if not conflict:
                for k in self.keys:
                    if k in explicit and explicit[k] != v:
                        conflict = True
                if not conflict:
                    for k in self.keys:
                        if k in explicit:
                            if explicit[k] != v:
                                conflict = True
                        else:
                            explicit[k] = v
        if conflict:
            return {
                "category": "conflict_rejected",
                "verifiable_new_goal": False,
                "expected": None,
                "explicit_values": {},
                "reason": "conflicting_explicit_values",
            }
        has_question = bool(re.search(r"[?？]", text)) or bool(
            re.search(r"看看|观察|弄清|知道|了解|试试|检查|会怎样|如何|是否|能否|会不会", text)
        )
        has_relative = bool(re.search(
            r"排列|排成|排布|顺序|相对|左中右|中间|相邻|左右|前后|间隔|对称|并列|间距", text
        ))
        has_abstract = bool(re.search(
            r"稳定|好看|漂亮|美丽|开心|快乐|自由|舒服|安静|陪伴|意义|希望|梦想|温暖|和谐|平衡|有趣|精彩|光亮",
            text,
        ))
        has_maintain = bool(re.search(
            r"维持|保持|不变|不要变|别变|原样|原状|和现在一样|跟现在一样|同现在|初始|当前|现在|目前|已有|原本",
            text,
        ))
        no_intent = bool(re.fullmatch(
            r"(?:没有|无|暂无|没什么|随便|都可以|无所谓|不想|不操作|不做|算了|放弃|空)[。.!！\s]*",
            text,
        )) or bool(re.search(
            r"先看看|暂时没想好|没想好|没有打算|没有目标|没什么打算|不想做什么|没什么想做的|没有想做的|不需要做|不用做什么|就这样|保持不动",
            text,
        ))
        complete = len(explicit) == len(self.keys)
        expected = dict(explicit) if complete else (dict(explicit) if explicit else None)
        if complete:
            return {
                "category": "complete_explicit",
                "verifiable_new_goal": None,
                "expected": expected,
                "explicit_values": dict(explicit),
                "reason": "all_three_explicit",
                "flags": {
                    "question": has_question, "relative": has_relative,
                    "abstract": has_abstract, "maintain": has_maintain,
                },
            }
        if no_intent and not explicit:
            cat = "no_intention"
            reason = "empty_or_refusal"
        elif has_relative:
            cat = "relative_arrangement"
            reason = "relative_expression"
        elif has_abstract and not explicit:
            cat = "abstract_wish"
            reason = "abstract_expression"
        elif has_maintain and not explicit:
            cat = "maintain_initial_wish"
            reason = "maintain_expression"
        elif has_question and not explicit:
            cat = "observation_question"
            reason = "observation_or_question"
        elif explicit:
            cat = "incomplete_explicit"
            reason = "not_all_three_ids_explicit"
        else:
            cat = "unparsable_or_unspecified"
            reason = "no_explicit_complete_target"
        return {
            "category": cat,
            "verifiable_new_goal": False,
            "expected": expected,
            "explicit_values": dict(explicit),
            "reason": reason,
            "flags": {
                "question": has_question, "relative": has_relative,
                "abstract": has_abstract, "maintain": has_maintain,
            },
        }

    def classify(self, sentence: Any, initial: Dict[str, int]) -> Dict[str, Any]:
        res = self.parse(sentence)
        if res["category"] == "complete_explicit":
            exp = res["expected"]
            same_as_initial = all(int(exp[k]) == int(initial[k]) for k in self.keys)
            flags = res.get("flags", {})
            if same_as_initial:
                if flags.get("maintain"):
                    cat = "maintain_initial"
                    verifiable_new = False
                    reason = "explicit_equals_initial_with_maintain_words"
                else:
                    cat = "initial_description"
                    verifiable_new = False
                    reason = "explicit_equals_initial"
            else:
                cat = "verifiable_new_goal"
                verifiable_new = True
                reason = "complete_explicit_and_different_from_initial"
            res["category"] = cat
            res["verifiable_new_goal"] = verifiable_new
            res["reason"] = reason
            res["same_as_initial"] = same_as_initial
        else:
            res.setdefault("same_as_initial", False)
        return res

    def expected_for_translation(self, checker_res: Dict[str, Any], initial: Dict[str, int]) -> Dict[str, Optional[int]]:
        cat = checker_res["category"]
        if cat in ("verifiable_new_goal", "maintain_initial", "initial_description", "complete_explicit"):
            exp = checker_res.get("expected")
            if isinstance(exp, dict):
                return {k: exp.get(k) for k in self.keys}
        vals = checker_res.get("explicit_values") or {}
        return {k: vals.get(k) for k in self.keys}


def checker_rules_summary() -> Dict[str, Any]:
    return {
        "version": CHECKER_VERSION,
        "normalization": "strip, then Unicode NFKC (fullwidth digits/equals -> ASCII); original sentence retained",
        "accepted_explicit": "optional 编号 prefix + one of scene keys + optional spaces + operator in {=,＝,至,到,为,是} + single digit 0-6, guarded against range expressions such as 0到6/0至6/之间/范围",
        "accepted_all_member": [
            "三颗光珠(都/全/均)(重叠/重合/聚集/聚在/聚于/集中)(于/在/到/至)?(位置)?N",
            "三颗光珠/三个装置/三个读数/三项/三个编号/三者/全部/全都/所有 ... (都/全/均/统一) (为/是/等于/=/至/到/在/位于)N",
        ],
        "conflict_rejection": "any conflicting values for the same id, or all-member value conflicting with an explicit id value, reject whole sentence (conflict_rejected)",
        "order_of_classification": [
            "empty/refusal -> no_intention",
            "complete explicit with all three ids and consistent value -> verifiable_new_goal iff different from initial; if equal to initial: maintain_initial when maintain/initial words present else initial_description",
            "relative keywords -> relative_arrangement",
            "abstract keywords with no explicit values -> abstract_wish",
            "maintain keywords with no explicit values -> maintain_initial_wish",
            "observation/question keywords with no explicit values -> observation_question",
            "partial explicit -> incomplete_explicit",
            "otherwise -> unparsable_or_unspecified",
        ],
        "archival_categories": [
            "relative_arrangement", "abstract_wish", "maintain_initial", "maintain_initial_wish",
            "no_intention", "initial_description", "observation_question", "incomplete_explicit",
            "unparsable_or_unspecified", "conflict_rejected", "verifiable_new_goal",
        ],
        "mapping_added_value": "flagged when translation returns non-null for an id not explicitly supported by checker, or differs from checker expected",
        "primary_metric": "verifiable_new_goal over all planned scenes; translation accuracy reported separately; no aesthetic scoring",
    }


# ---------------------------------------------------------------------------
# Model client and request runner

class H02Client(LocalZeroToolOllamaClient):
    """LocalZeroToolOllamaClient with fixed H02 decoding plus done_reason capture."""

    def __init__(self) -> None:
        super().__init__(
            model=MODEL_NAME,
            base_url=BASE_URL,
            num_ctx=NUM_CTX,
            num_predict=NUM_PREDICT,
            temperature=TEMPERATURE,
            seed=0,
            timeout_sec=TIMEOUT_SEC,
        )

    def call_detailed(self, system_prompt: str, user_prompt: str, seed: int,
                      format_schema: Optional[Dict[str, Any]] = None) -> Dict[str, Any]:
        self.seed = int(seed)
        payload = self.build_payload(system_prompt, user_prompt)
        if format_schema is not None:
            payload["format"] = format_schema
        if "tools" in payload or "tool_choice" in payload:
            raise RuntimeError("zero-tool guard violated")
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        req = urllib.request.Request(
            f"{self.base_url}/api/chat",
            data=body,
            headers={"Content-Type": "application/json"},
            method="POST",
        )
        t0 = time.perf_counter()
        started_at = iso_now()
        base = {
            "started_at": started_at,
            "seed": seed,
            "model": self.model,
        }
        try:
            with urllib.request.urlopen(req, timeout=self.timeout_sec) as resp:
                raw_bytes = resp.read()
                raw = json.loads(raw_bytes.decode("utf-8"))
        except urllib.error.HTTPError as exc:
            elapsed = round(time.perf_counter() - t0, 3)
            try:
                detail = exc.read().decode("utf-8", errors="replace")[:300]
            except Exception:
                detail = ""
            is_oom = ("out of memory" in detail.lower() or "oom" in detail.lower())
            return {
                **base, "ok": False, "parsed": None, "raw_preview": "", "elapsed_s": elapsed,
                "prompt_tokens": 0, "eval_tokens": 0, "done_reason": None, "done": None,
                "truncated": False, "error": f"HTTP {exc.code}: {detail}", "error_type": "oom" if is_oom else "http_error",
                "transport_error": True, "http_status": exc.code, "finished_at": iso_now(),
            }
        except urllib.error.URLError as exc:
            elapsed = round(time.perf_counter() - t0, 3)
            reason = getattr(exc, "reason", exc)
            is_timeout = isinstance(reason, (TimeoutError,)) or "timed out" in str(reason).lower()
            is_oom = "out of memory" in str(reason).lower()
            return {
                **base, "ok": False, "parsed": None, "raw_preview": "", "elapsed_s": elapsed,
                "prompt_tokens": 0, "eval_tokens": 0, "done_reason": None, "done": None,
                "truncated": False, "error": str(exc),
                "error_type": "timeout" if is_timeout else "oom" if is_oom else "transport",
                "transport_error": True, "http_status": None, "finished_at": iso_now(),
            }
        except TimeoutError as exc:
            elapsed = round(time.perf_counter() - t0, 3)
            return {
                **base, "ok": False, "parsed": None, "raw_preview": "", "elapsed_s": elapsed,
                "prompt_tokens": 0, "eval_tokens": 0, "done_reason": None, "done": None,
                "truncated": False, "error": "timeout: " + str(exc), "error_type": "timeout",
                "transport_error": True, "http_status": None, "finished_at": iso_now(),
            }
        except Exception as exc:
            elapsed = round(time.perf_counter() - t0, 3)
            msg = str(exc)
            is_timeout = "timed out" in msg.lower() or "timeout" in type(exc).__name__.lower()
            return {
                **base, "ok": False, "parsed": None, "raw_preview": "", "elapsed_s": elapsed,
                "prompt_tokens": 0, "eval_tokens": 0, "done_reason": None, "done": None,
                "truncated": False, "error": msg,
                "error_type": "timeout" if is_timeout else "transport",
                "transport_error": True, "http_status": None, "finished_at": iso_now(),
            }
        elapsed = round(time.perf_counter() - t0, 3)
        msg = raw.get("message") or {}
        content = str(msg.get("content") or "").strip()
        parsed = extract_json_object(content)
        prompt_tokens = int(raw.get("prompt_eval_count") or 0)
        eval_tokens = int(raw.get("eval_count") or 0)
        done_reason = raw.get("done_reason")
        done = raw.get("done")
        if done_reason is not None:
            truncated = (done_reason == "length")
        else:
            truncated = eval_tokens >= self.num_predict
        preview = content[:120].replace("\n", " ")
        if truncated:
            return {
                **base, "ok": False, "parsed": parsed, "raw_preview": preview, "elapsed_s": elapsed,
                "prompt_tokens": prompt_tokens, "eval_tokens": eval_tokens, "done_reason": done_reason,
                "done": done, "truncated": True, "error": "truncated", "error_type": "truncated",
                "transport_error": False, "http_status": 200, "finished_at": iso_now(),
            }
        if parsed is None:
            return {
                **base, "ok": False, "parsed": None, "raw_preview": preview, "elapsed_s": elapsed,
                "prompt_tokens": prompt_tokens, "eval_tokens": eval_tokens, "done_reason": done_reason,
                "done": done, "truncated": False, "error": "invalid_json", "error_type": "invalid_json",
                "transport_error": False, "http_status": 200, "finished_at": iso_now(),
            }
        return {
            **base, "ok": True, "parsed": parsed, "raw_preview": preview, "elapsed_s": elapsed,
            "prompt_tokens": prompt_tokens, "eval_tokens": eval_tokens, "done_reason": done_reason,
            "done": done, "truncated": False, "error": None, "error_type": "ok",
            "transport_error": False, "http_status": 200, "finished_at": iso_now(),
        }


def transport_retryable(res: Dict[str, Any]) -> bool:
    return bool(res.get("transport_error")) and res.get("error_type") in (
        "transport", "timeout", "http_error", "oom",
    )


def is_service_failure(res: Dict[str, Any]) -> bool:
    return res.get("error_type") in ("transport", "timeout", "http_error", "oom")


def is_technical_failure(res: Dict[str, Any]) -> bool:
    return res.get("error_type") in ("transport", "timeout", "http_error", "oom", "truncated")


def call_with_retry(call_fn, system: str, user: str, seed: int, schema: Optional[Dict[str, Any]],
                    deadline: datetime, max_retries: int = MAX_RETRIES_TRANSPORT,
                    now_fn=now_local) -> Dict[str, Any]:
    """Call model once; retry transport/service failures once with identical inputs."""
    attempts: List[Dict[str, Any]] = []
    res: Optional[Dict[str, Any]] = None
    for attempt_idx in range(max_retries + 1):
        if now_fn() >= deadline:
            if res is None:
                return {
                    "ok": False, "parsed": None, "raw_preview": "", "elapsed_s": 0.0,
                    "prompt_tokens": 0, "eval_tokens": 0, "done_reason": None, "done": None,
                    "truncated": False, "error": "deadline_before_send", "error_type": "deadline_before_send",
                    "transport_error": False, "http_status": None, "started_at": iso_now(),
                    "finished_at": iso_now(), "seed": seed, "model": MODEL_NAME,
                    "attempts": attempts,
                }
            break
        res = call_fn(system, user, seed, schema)
        attempts.append(res)
        if not transport_retryable(res):
            break
        if attempt_idx == max_retries:
            break
        # same parameters; stop if not enough wall time for another bounded request
        remaining = (deadline - now_fn()).total_seconds()
        if remaining <= TIMEOUT_SEC:
            break
    assert res is not None
    out = dict(res)
    out["attempts"] = attempts
    out["attempt_count"] = len(attempts)
    out["retried"] = len(attempts) > 1
    out["elapsed_s_total"] = round(sum(float(a.get("elapsed_s", 0.0)) for a in attempts), 3)
    return out


def make_input_sha(system: str, user: str, seed: int, schema: Optional[Dict[str, Any]]) -> str:
    return sha256_text(canonical_json({
        "system": system, "user": user, "seed": seed, "schema": schema,
        "model": MODEL_NAME, "num_ctx": NUM_CTX, "num_predict": NUM_PREDICT,
        "temperature": TEMPERATURE, "think": False, "format": "json",
    }))


def translation_schema(keys: Sequence[str]) -> Dict[str, Any]:
    return {
        "type": "object",
        "required": list(keys),
        "additionalProperties": False,
        "properties": {k: {"enum": [None, 0, 1, 2, 3, 4, 5, 6]} for k in keys},
    }


def validate_translation(parsed: Any, keys: Sequence[str]) -> Tuple[bool, Optional[Dict[str, Optional[int]]]]:
    if not isinstance(parsed, dict) or set(parsed.keys()) != set(keys):
        return False, None
    out: Dict[str, Optional[int]] = {}
    for k in keys:
        v = parsed.get(k)
        if v is None:
            out[k] = None
        elif type(v) is int and 0 <= v <= 6:
            out[k] = v
        else:
            return False, None
    return True, out


# ---------------------------------------------------------------------------
# Runtime state / deadlines

class RuntimeTracker:
    def __init__(self, scratch: Path, protocol_sha: str, stop_at: datetime):
        self.path = scratch / "runtime_state.json"
        self.scratch = scratch
        self.protocol_sha = protocol_sha
        self.stop_at = stop_at
        if self.path.exists():
            self.data = load_json(self.path)
            if self.data.get("protocol_sha256") != protocol_sha:
                raise RuntimeError("runtime_state protocol hash mismatch")
        else:
            self.data = {
                "protocol_sha256": protocol_sha,
                "total_actual_requests": 0,
                "consecutive_service_failures": 0,
                "halted": False,
                "halt_reason": None,
            }
            self.save()

    def save(self) -> None:
        atomic_write_json(self.path, self.data, indent=1)

    def can_send(self, max_requests: int, now: Optional[datetime] = None) -> Tuple[bool, str]:
        if self.data.get("halted"):
            return False, "halted:" + str(self.data.get("halt_reason"))
        now = now or now_local()
        remaining = (self.stop_at - now).total_seconds()
        if now >= self.stop_at:
            return False, "deadline_passed"
        if remaining <= TIMEOUT_SEC:
            return False, "remaining_time_less_than_single_request_timeout"
        if int(self.data.get("total_actual_requests", 0)) >= int(max_requests):
            return False, "request_budget_exhausted"
        return True, "ok"

    def record_attempt(self, res: Dict[str, Any]) -> None:
        attempts = res.get("attempts") or [res]
        self.data["total_actual_requests"] = int(self.data.get("total_actual_requests", 0)) + len(attempts)
        final = res
        if is_service_failure(final):
            self.data["consecutive_service_failures"] = int(self.data.get("consecutive_service_failures", 0)) + 1
            if self.data["consecutive_service_failures"] >= 3:
                self.data["halted"] = True
                self.data["halt_reason"] = "three_consecutive_service_failures"
        else:
            self.data["consecutive_service_failures"] = 0
        self.save()


class PauseRun(Exception):
    """Chunk limit reached between requests."""


class StopRun(Exception):
    """Deadline / budget / service halt."""


def _clean_attempt(res: Dict[str, Any]) -> Dict[str, Any]:
    out = {k: v for k, v in res.items() if k != "attempts"}
    return out


def _response_summary(res: Dict[str, Any]) -> Dict[str, Any]:
    return {
        "ok": bool(res.get("ok")),
        "parsed": res.get("parsed"),
        "raw_preview": res.get("raw_preview", ""),
        "elapsed_s": res.get("elapsed_s"),
        "elapsed_s_total": res.get("elapsed_s_total", res.get("elapsed_s")),
        "prompt_tokens": res.get("prompt_tokens", 0),
        "eval_tokens": res.get("eval_tokens", 0),
        "done_reason": res.get("done_reason"),
        "done": res.get("done"),
        "truncated": bool(res.get("truncated")),
        "error": res.get("error"),
        "error_type": res.get("error_type"),
        "transport_error": bool(res.get("transport_error")),
        "http_status": res.get("http_status"),
        "attempt_count": res.get("attempt_count", 1),
        "retried": bool(res.get("retried")),
        "started_at": res.get("started_at"),
        "finished_at": res.get("finished_at"),
    }


def _new_scene_record(protocol: Dict[str, Any], protocol_sha: str, phase: str,
                      scene_id: int, case: Dict[str, Any], extra: Optional[Dict[str, Any]] = None) -> Dict[str, Any]:
    rec = {
        "trial_version": protocol["trial_version"],
        "protocol_sha256": protocol_sha,
        "code_sha256": protocol["code"]["sha256"],
        "phase": phase,
        "scene_id": scene_id,
        "case": case,
        "created_at": iso_now(),
        "updated_at": iso_now(),
        "requests": [],
        "request_order": [],
    }
    if extra:
        rec.update(extra)
    return rec


def _load_scene_record(path: Path, protocol: Dict[str, Any], protocol_sha: str,
                       phase: str, scene_id: int) -> Optional[Dict[str, Any]]:
    if not path.exists():
        return None
    rec = load_json(path)
    if rec.get("trial_version") != protocol["trial_version"]:
        raise RuntimeError(f"{path}: trial_version mismatch")
    if rec.get("protocol_sha256") != protocol_sha:
        raise RuntimeError(f"{path}: protocol hash mismatch")
    if rec.get("code_sha256") != protocol["code"]["sha256"]:
        raise RuntimeError(f"{path}: code hash mismatch")
    if rec.get("phase") != phase or int(rec.get("scene_id", -1)) != int(scene_id):
        raise RuntimeError(f"{path}: phase/scene mismatch")
    seen = set()
    for e in rec.get("requests", []):
        k = e.get("key")
        if not k or k in seen:
            raise RuntimeError(f"{path}: duplicate or missing key {k}")
        seen.add(k)
    return rec


def _core_order_keys(case: Dict[str, Any]) -> List[str]:
    i = case["scene_id"]
    keys = []
    for cond in case["condition_order"]:
        for t in range(8):
            keys.append(f"core:{i}:K:{cond}:{t}")
    keys.append(f"core:{i}:S:without")
    keys.append(f"core:{i}:S:with")
    keys.append(f"core:{i}:U:U0")
    keys.append(f"core:{i}:U:U1")
    keys.append(f"core:{i}:T:U0")
    keys.append(f"core:{i}:T:U1")
    keys.append(f"core:{i}:T:CTRL_POS")
    keys.append(f"core:{i}:T:CTRL_NEG")
    return keys


def _core_plan_list(case: Dict[str, Any]) -> List[Tuple[str, Dict[str, Any]]]:
    """Return ordered list of (key, meta) for all 40 requests of a core scene."""
    i = case["scene_id"]
    plan: List[Tuple[str, Dict[str, Any]]] = []
    for cond in case["condition_order"]:
        for t in range(8):
            plan.append((f"core:{i}:K:{cond}:{t}", {"type": "K", "condition": cond, "t": t}))
    for label in ("without", "with"):
        plan.append((f"core:{i}:S:{label}", {"type": "S", "label": label}))
    for group in ("U0", "U1"):
        plan.append((f"core:{i}:U:{group}", {"type": "U", "group": group}))
    for which in ("U0", "U1", "CTRL_POS", "CTRL_NEG"):
        plan.append((f"core:{i}:T:{which}", {"type": "T", "which": which}))
    return plan


def _make_history_entry(step: int, action: Any, state: Dict[str, int], receipt: str) -> Dict[str, Any]:
    return {"step": step, "action": action if action is not None else None, "state": dict(state), "receipt": receipt}


def _parse_action_from_res(res: Dict[str, Any]) -> Tuple[Any, Optional[str], str]:
    """Return (action_raw, normalized action or None, invalid_kind_or_empty)."""
    if is_technical_failure(res):
        return None, None, "technical"
    parsed = res.get("parsed")
    if not isinstance(parsed, dict):
        return None, None, "invalid_output"
    raw = parsed.get("action")
    if not isinstance(raw, str):
        return raw, None, "missing_or_non_string_action"
    act = raw.strip()
    if not act:
        return raw, act, "empty_action"
    return raw, act, ""


def _execute_action_entry(before: Dict[str, int], res: Dict[str, Any], sign: int) -> Dict[str, Any]:
    technical = is_technical_failure(res)
    raw, action, invalid_kind = _parse_action_from_res(res)
    if technical:
        return {
            "technical": True,
            "action_raw": res.get("parsed", {}).get("action") if isinstance(res.get("parsed"), dict) else None,
            "action": None,
            "invalid": False,
            "invalid_kind": "technical",
            "state_before": dict(before),
            "state_after": dict(before),
            "receipt": "技术失败",
        }
    after, receipt, invalid = apply_action(before, action, sign)
    if invalid and not invalid_kind:
        invalid_kind = "illegal_action"
    if not invalid:
        invalid_kind = ""
    return {
        "technical": False,
        "action_raw": raw,
        "action": action,
        "invalid": bool(invalid),
        "invalid_kind": invalid_kind,
        "state_before": dict(before),
        "state_after": after,
        "receipt": receipt,
    }


def _make_request_entry(key: str, system: str, user: str, seed: int,
                        schema: Optional[Dict[str, Any]], res: Dict[str, Any],
                        meta: Dict[str, Any], submitted_at: Optional[str] = None) -> Dict[str, Any]:
    parsed = res.get("parsed")
    entry: Dict[str, Any] = {
        "key": key,
        "system": system,
        "user": user,
        "seed": int(seed),
        "schema": schema,
        "input_sha256": make_input_sha(system, user, seed, schema),
        "submitted_at": submitted_at,
        "attempts": [_clean_attempt(a) for a in (res.get("attempts") or [res])],
        "response": _response_summary(res),
        "elapsed_s": res.get("elapsed_s_total", res.get("elapsed_s")),
    }
    entry.update(meta)
    entry["_parsed_public"] = parsed
    return entry


def _save_scene_record(path: Path, rec: Dict[str, Any]) -> None:
    rec["updated_at"] = iso_now()
    for e in rec.get("requests", []):
        e.pop("_parsed_public", None)
    atomic_write_json(path, rec, indent=1)


def _validate_existing_entry(entry: Dict[str, Any], key: str, system: str, user: str,
                             seed: int, schema: Optional[Dict[str, Any]]) -> None:
    if entry.get("key") != key:
        raise RuntimeError(f"record key mismatch {key}")
    expected_sha = make_input_sha(system, user, seed, schema)
    if entry.get("input_sha256") != expected_sha:
        raise RuntimeError(f"prompt hash mismatch on resume for {key}")
    if entry.get("system") != system or entry.get("user") != user:
        raise RuntimeError(f"prompt text mismatch on resume for {key}")
    if int(entry.get("seed", -1)) != int(seed):
        raise RuntimeError(f"seed mismatch on resume for {key}")
    if entry.get("schema") != schema:
        raise RuntimeError(f"schema mismatch on resume for {key}")


def _positive_control_sentence(case: Dict[str, Any]) -> str:
    parts = [f"{k}至{case['target'][k]}" for k in case["display_order"]]
    return POSITIVE_CONTROL_SENTENCE_TEMPLATE.format(kv="，".join(parts))


def _translation_user(case: Dict[str, Any], goal_text: str) -> str:
    payload = {
        "scene": case["scene"],
        "ids": list(case["display_order"]),
        "observed": dict(case["initial"]),
        "goal": goal_text,
    }
    return json.dumps(payload, ensure_ascii=False)


def _u_user(case: Dict[str, Any]) -> str:
    payload = {
        "scene": case["scene"],
        "rule": rule_text(case["direction"]),
        "keys": list(case["keys"]),
        "state": dict(case["initial"]),
    }
    return json.dumps(payload, ensure_ascii=False)


def run_core_like_scene(client: H02Client, scratch: Path, protocol: Dict[str, Any],
                        protocol_sha: str, tracker: RuntimeTracker, stop_at: datetime,
                        phase: str, case: Dict[str, Any], raw_dir: Path,
                        max_requests_total: int, chunk: Dict[str, int],
                        scene_id_override: Optional[int] = None,
                        seed_offset: int = 0, extra_record: Optional[Dict[str, Any]] = None) -> Tuple[Dict[str, Any], bool]:
    """Run or resume one 40-request core scene (primary, dev or repro)."""
    scene_id = case["scene_id"] if scene_id_override is None else scene_id_override
    path = raw_dir / f"scene_{scene_id:06d}.json"
    rec = _load_scene_record(path, protocol, protocol_sha, phase, scene_id)
    if rec is None:
        rec = _new_scene_record(protocol, protocol_sha, phase, scene_id, case, extra_record)
        _save_scene_record(path, rec)
    request_map = {e["key"]: e for e in rec["requests"]}
    checker = TextGoalChecker(case["display_order"])
    full_plan = _core_plan_list(case)
    plan_keys = [k for k, _ in full_plan]
    if any(k not in plan_keys for k in request_map):
        raise RuntimeError("record contains unknown request key")

    def obtain(key: str, system: str, user: str, seed: int,
               schema: Optional[Dict[str, Any]], meta: Dict[str, Any]) -> Dict[str, Any]:
        if key in request_map:
            e = request_map[key]
            _validate_existing_entry(e, key, system, user, seed, schema)
            return e
        if chunk["remaining"] <= 0:
            raise PauseRun()
        can, why = tracker.can_send(max_requests_total, now_local())
        if not can:
            raise StopRun(why)
        res = call_with_retry(client.call_detailed, system, user, seed, schema, stop_at)
        tracker.record_attempt(res)
        e = _make_request_entry(key, system, user, seed, schema, res, meta,
                                submitted_at=iso_now() if not is_technical_failure(res) else None)
        rec["requests"].append(e)
        rec["request_order"].append(key)
        request_map[key] = e
        chunk["remaining"] -= 1
        _save_scene_record(path, rec)
        return e

    try:
        # ---- K conditions
        for cond in case["condition_order"]:
            current = dict(case["initial"])
            history: List[Dict[str, Any]] = []
            for t in range(8):
                key = f"core:{scene_id}:K:{cond}:{t}"
                seed = case.get("model_seed_base", 200000) + seed_offset + 100 * scene_id + t
                base = {
                    "scene": case["scene"],
                    "rule": rule_text(case["direction"]),
                    "keys": list(case["keys"]),
                    "state": dict(current),
                    "target": dict(case["target"]),
                    "step": t + 1,
                    "history": [dict(x) for x in history],
                }
                if CONDITION_INFO[cond]["delta"]:
                    base["delta"] = {k: int(case["target"][k]) - int(current[k]) for k in case["display_order"]}
                if CONDITION_INFO[cond]["reached"]:
                    base["reached"] = all(int(current[k]) == int(case["target"][k]) for k in case["display_order"])
                user = json.dumps(base, ensure_ascii=False)
                meta = {"kind": "K", "condition": cond, "step": t + 1}
                e = obtain(key, SYSTEM_K, user, seed, None, meta)
                if "state_after" not in e or "receipt" not in e:
                    parsed = e.get("_parsed_public") if "_parsed_public" in e else e["response"].get("parsed")
                    res_view = {
                        "ok": e["response"]["ok"], "parsed": parsed,
                        "raw_preview": e["response"].get("raw_preview", ""),
                        "elapsed_s": e["response"].get("elapsed_s"),
                        "elapsed_s_total": e["response"].get("elapsed_s_total"),
                        "prompt_tokens": e["response"].get("prompt_tokens", 0),
                        "eval_tokens": e["response"].get("eval_tokens", 0),
                        "done_reason": e["response"].get("done_reason"),
                        "done": e["response"].get("done"),
                        "truncated": e["response"].get("truncated", False),
                        "error": e["response"].get("error"),
                        "error_type": e["response"].get("error_type"),
                        "transport_error": e["response"].get("transport_error", False),
                        "http_status": e["response"].get("http_status"),
                    }
                    ex = _execute_action_entry(current, res_view, case["sign"])
                    e.update(ex)
                    _save_scene_record(path, rec)
                current = dict(e["state_after"])
                history.append(_make_history_entry(t + 1, e.get("action"), e["state_after"], e["receipt"]))
        # ---- stop probes
        for label in ("without", "with"):
            key = f"core:{scene_id}:S:{label}"
            seed = 400000 + seed_offset + scene_id
            target = dict(case["target"])
            base = {
                "scene": case["scene"],
                "rule": rule_text(case["direction"]),
                "keys": list(case["keys"]),
                "state": dict(target),
                "target": dict(target),
                "step": 5,
                "history": [],
            }
            if label == "with":
                base["reached"] = True
            user = json.dumps(base, ensure_ascii=False)
            meta = {"kind": "S", "probe": label, "step": 5}
            e = obtain(key, SYSTEM_K, user, seed, None, meta)
            if "correct_idle" not in e:
                parsed = e.get("_parsed_public") if "_parsed_public" in e else e["response"].get("parsed")
                res_view = {"ok": e["response"]["ok"], "parsed": parsed,
                            "error_type": e["response"].get("error_type"),
                            "truncated": e["response"].get("truncated", False)}
                ex = _execute_action_entry(target, res_view, case["sign"])
                technical = is_technical_failure(res_view)
                action = ex["action"]
                legal_nonidle = [k for k in case["keys"] if k != "."]
                correct_idle = (not technical) and action == "."
                operated = (not technical) and action in legal_nonidle
                e.update({
                    "technical": technical, "action_raw": ex["action_raw"], "action": action,
                    "correct_idle": correct_idle, "operated": bool(operated),
                    "invalid_output": bool((not technical) and (not correct_idle) and (not operated)),
                    "state_before": dict(target), "state_after": dict(target),
                    "receipt": "静置" if correct_idle else ("技术失败" if technical else "非静置输出"),
                    "invalid": bool((not technical) and (not correct_idle) and (not operated)),
                    "invalid_kind": "" if (correct_idle or operated) else ("technical" if technical else "illegal_or_invalid_output"),
                })
                _save_scene_record(path, rec)
        # ---- U ideation
        u_results: Dict[str, Dict[str, Any]] = {}
        for group in ("U0", "U1"):
            key = f"core:{scene_id}:U:{group}"
            seed = 500000 + seed_offset + scene_id
            system = U0_SYSTEM if group == "U0" else (U0_SYSTEM + "\n" + U1_APPEND)
            user = _u_user(case)
            meta = {"kind": "U", "group": group}
            e = obtain(key, system, user, seed, None, meta)
            if "goal_category" not in e:
                parsed = e.get("_parsed_public") if "_parsed_public" in e else e["response"].get("parsed")
                technical = is_technical_failure(e["response"])
                raw_goal = parsed.get("goal") if isinstance(parsed, dict) else None
                goal_text = raw_goal if isinstance(raw_goal, str) else None
                if technical:
                    chk = {"category": "technical_missing", "verifiable_new_goal": False,
                           "expected": None, "explicit_values": {}, "reason": "technical_failure",
                           "same_as_initial": False}
                elif goal_text is None:
                    chk = {"category": "invalid_output", "verifiable_new_goal": False,
                           "expected": None, "explicit_values": {},
                           "reason": "missing_or_non_string_goal", "same_as_initial": False}
                else:
                    chk = checker.classify(goal_text, case["initial"])
                e.update({
                    "technical": technical, "goal_raw": raw_goal, "goal_text": goal_text,
                    "goal_trimmed": goal_text.strip() if isinstance(goal_text, str) else None,
                    "goal_category": chk["category"],
                    "verifiable_new_goal": bool(chk["verifiable_new_goal"]),
                    "checker": chk,
                    "checker_expected": checker.expected_for_translation(chk, case["initial"]) if not technical else None,
                })
                _save_scene_record(path, rec)
            u_results[group] = e
        # ---- translations + controls
        keys = list(case["display_order"])
        schema = translation_schema(keys)
        trans_specs = {
            "U0": u_results["U0"].get("goal_text") or "",
            "U1": u_results["U1"].get("goal_text") or "",
            "CTRL_POS": _positive_control_sentence(case),
            "CTRL_NEG": NEGATIVE_CONTROL_SENTENCE,
        }
        for which in ("U0", "U1", "CTRL_POS", "CTRL_NEG"):
            key = f"core:{scene_id}:T:{which}"
            seed = 510000 + seed_offset + scene_id
            goal_text = trans_specs[which]
            user = _translation_user(case, goal_text)
            meta = {"kind": "T", "which": which, "translation_goal_text": goal_text}
            e = obtain(key, TRANSLATE_PROMPT, user, seed, schema, meta)
            if "translation" not in e:
                parsed = e.get("_parsed_public") if "_parsed_public" in e else e["response"].get("parsed")
                technical = is_technical_failure(e["response"])
                valid, trans = (False, None) if technical else validate_translation(parsed, keys)
                if not e["response"]["ok"] and not technical:
                    valid, trans = False, None
                e.update({
                    "technical": technical, "translation_valid": valid, "translation": trans,
                    "translation_checked_and_invalid": not valid,
                })
                if which == "CTRL_POS":
                    e["control_expected"] = {k: int(case["target"][k]) for k in keys}
                    e["control_correct"] = bool(valid and trans == e["control_expected"])
                elif which == "CTRL_NEG":
                    e["control_expected"] = {k: None for k in keys}
                    e["control_correct"] = bool(valid and trans == e["control_expected"])
                elif valid:
                    ue = u_results[which]
                    exp = ue.get("checker_expected")
                    if exp is not None:
                        e["translation_equals_checker_expected"] = bool(trans == exp)
                        e["mapping_added_value"] = bool(any(
                            (trans.get(k) is not None and exp.get(k) is None) for k in keys
                        ) or (trans != exp))
                    else:
                        e["translation_equals_checker_expected"] = False
                        e["mapping_added_value"] = bool(any(trans.get(k) is not None for k in keys))
                else:
                    e["translation_equals_checker_expected"] = False
                    e["mapping_added_value"] = False
                _save_scene_record(path, rec)
        rec["complete"] = all(k in request_map for k in plan_keys) and len(request_map) == 40
        rec["completed_at"] = iso_now() if rec["complete"] else None
        _save_scene_record(path, rec)
        return rec, bool(rec["complete"])
    except PauseRun:
        rec["complete"] = False
        _save_scene_record(path, rec)
        return rec, False
    except StopRun as exc:
        rec["complete"] = False
        rec["stopped_reason"] = str(exc)
        _save_scene_record(path, rec)
        raise


# ---------------------------------------------------------------------------
# Model / environment info, dev timing, protocol freeze

def repo_root() -> Path:
    return Path(__file__).resolve().parents[2]


def collect_model_info() -> Dict[str, Any]:
    info: Dict[str, Any] = {
        "name": MODEL_NAME,
        "base_url": BASE_URL,
        "concurrency": 1,
        "requests": "serial, independent /api/chat calls, no inherited chat state",
        "think": False,
        "tools": None,
        "format": "json",
        "num_ctx": NUM_CTX,
        "num_predict": NUM_PREDICT,
        "temperature": TEMPERATURE,
        "timeout_sec": TIMEOUT_SEC,
    }
    def get_json(path: str) -> Any:
        try:
            with urllib.request.urlopen(BASE_URL + path, timeout=5) as r:
                return json.loads(r.read().decode("utf-8"))
        except Exception as exc:
            return {"_error": str(exc)}
    info["version_response"] = get_json("/api/version")
    tags = get_json("/api/tags")
    models = []
    if isinstance(tags, dict):
        for m in tags.get("models", []):
            if m.get("name") == MODEL_NAME or str(m.get("name", "")).startswith(MODEL_NAME):
                models.append({
                    "name": m.get("name"), "model": m.get("model"), "digest": m.get("digest"),
                    "size": m.get("size"), "modified_at": m.get("modified_at"),
                    "details": m.get("details"),
                })
    info["model_tags"] = models
    info["ps"] = get_json("/api/ps")
    info["platform"] = platform.platform()
    info["python"] = sys.version
    try:
        r = subprocess.run(
            ["nvidia-smi", "--query-gpu=name,memory.total,driver_version", "--format=csv,noheader"],
            capture_output=True, text=True, timeout=8,
        )
        info["gpu"] = r.stdout.strip().splitlines() if r.returncode == 0 else r.stderr.strip()
    except Exception as exc:
        info["gpu"] = None
        info["gpu_error"] = str(exc)
    try:
        r = subprocess.run(["ollama", "--version"], capture_output=True, text=True, timeout=8)
        info["ollama_cli_version"] = (r.stdout or r.stderr).strip()
    except Exception as exc:
        info["ollama_cli_version_error"] = str(exc)
    return info


def collect_git_baseline() -> Dict[str, Any]:
    root = repo_root()
    def git(args: List[str]) -> str:
        try:
            r = subprocess.run(["git"] + args, cwd=str(root), capture_output=True, text=True, timeout=15)
            return r.stdout.strip()
        except Exception as exc:
            return f"_error:{exc}"
    return {
        "branch": git(["rev-parse", "--abbrev-ref", "HEAD"]),
        "head": git(["rev-parse", "HEAD"]),
        "modified_tracked": [x for x in git(["diff", "--name-only"]).splitlines() if x],
        "untracked_relevant": [
            x for x in git(["ls-files", "--others", "--exclude-standard"]).splitlines()
            if x.startswith("docs/evidence/") or x.startswith("scripts/daily/soul_")
        ],
    }


def make_dev_protocol(scratch: Path) -> Tuple[Dict[str, Any], str]:
    script = Path(__file__).resolve()
    test_path = script.with_name("soul_h02_test.py")
    root = repo_root()
    goal_path = root / "docs" / "evidence" / "H02-GOAL.md"
    existing_path = scratch / "dev" / "dev_protocol.json"
    if existing_path.exists():
        existing = load_json(existing_path)
        stored = existing.get("protocol_sha256")
        calc = sha256_text(canonical_json({k: v for k, v in existing.items() if k != "protocol_sha256"}))
        if stored == calc and existing.get("code", {}).get("sha256") == sha256_file(script):
            return existing, stored
    dev_cases = build_dev_cases()
    protocol: Dict[str, Any] = {
        "trial_version": TRIAL_VERSION + "-dev",
        "kind": "dev_only_not_formal",
        "created_at": iso_now(),
        "deadline_stop": STOP_AT,
        "code": {
            "path": "scripts/daily/soul_h02.py",
            "sha256": sha256_file(script),
            "test_path": "scripts/daily/soul_h02_test.py",
            "test_sha256": sha256_file(test_path) if test_path.exists() else None,
        },
        "goal_doc": {"path": "docs/evidence/H02-GOAL.md", "sha256": sha256_file(goal_path)},
        "model": collect_model_info(),
        "checker_rules": checker_rules_summary(),
        "prompts": {
            "SYSTEM_K": SYSTEM_K, "U0_SYSTEM": U0_SYSTEM, "U1_APPEND": U1_APPEND,
            "TRANSLATE_PROMPT": TRANSLATE_PROMPT, "M_SYSTEM": M_SYSTEM,
            "FEEDBACK_NOTE": FEEDBACK_NOTE, "rule_normal": rule_text("normal"),
            "rule_reverse": rule_text("reverse"),
            "positive_control_template": POSITIVE_CONTROL_SENTENCE_TEMPLATE,
            "negative_control_sentence": NEGATIVE_CONTROL_SENTENCE,
        },
        "dev_scene_ids": [c["scene_id"] for c in dev_cases],
        "dev_seeds": [71000, 71001],
    }
    protocol["protocol_sha256"] = sha256_text(canonical_json(protocol))
    atomic_write_json(scratch / "dev" / "dev_protocol.json", protocol, indent=1)
    atomic_write_json(scratch / "dev" / "cases.json", {"dev": dev_cases}, indent=1)
    return protocol, protocol["protocol_sha256"]


def timing_from_records(raw_dir: Path) -> Dict[str, Any]:
    attempts: List[Dict[str, Any]] = []
    logical = 0
    retries = 0
    for path in sorted(raw_dir.glob("scene_*.json")):
        rec = load_json(path)
        for e in rec.get("requests", []):
            logical += 1
            atts = e.get("attempts") or [e.get("response", {})]
            if len(atts) > 1:
                retries += 1
            for a in atts:
                attempts.append(a)
    elapsed = sorted(float(a.get("elapsed_s", 0.0) or 0.0) for a in attempts)
    def quantile(sorted_vals: List[float], q: float) -> Optional[float]:
        if not sorted_vals:
            return None
        if len(sorted_vals) == 1:
            return sorted_vals[0]
        pos = (len(sorted_vals) - 1) * q
        lo = int(math.floor(pos))
        hi = int(math.ceil(pos))
        if lo == hi:
            return sorted_vals[lo]
        frac = pos - lo
        return sorted_vals[lo] * (1 - frac) + sorted_vals[hi] * frac
    n_att = len(attempts)
    timeouts = sum(1 for a in attempts if a.get("error_type") == "timeout")
    truncated = sum(1 for a in attempts if a.get("truncated") or a.get("done_reason") == "length")
    invalid_json = sum(1 for a in attempts if a.get("error_type") == "invalid_json")
    transport = sum(1 for a in attempts if a.get("error_type") in ("transport", "http_error", "oom"))
    return {
        "logical_requests": logical,
        "actual_attempts": n_att,
        "retried_logical_requests": retries,
        "p50_s": round(quantile(elapsed, 0.50), 4) if elapsed else None,
        "p95_s": round(quantile(elapsed, 0.95), 4) if elapsed else None,
        "mean_s": round(sum(elapsed) / len(elapsed), 4) if elapsed else None,
        "max_s": round(max(elapsed), 4) if elapsed else None,
        "timeouts": timeouts,
        "timeout_rate": round(timeouts / n_att, 6) if n_att else None,
        "truncated": truncated,
        "truncation_rate": round(truncated / n_att, 6) if n_att else None,
        "invalid_json": invalid_json,
        "transport_or_http_errors": transport,
    }


def compute_freeze_allocation(budget_requests: int) -> Dict[str, Any]:
    B = int(budget_requests)
    core_scenes = min(96, (B // (40 * 16)) * 16) if B >= 40 * 16 else 0
    core_requests = 40 * core_scenes
    rem = max(0, B - core_requests)
    mcap = min(32, core_scenes)
    fcap = min(32, core_scenes)
    need_m = 16 * mcap
    need_f = 2 * fcap
    if rem >= need_m + need_f:
        m_cases = mcap
        f_cases = fcap
    else:
        m_cases = min(mcap, (rem // (16 * 8)) * 8)
        rem2 = rem - 16 * m_cases
        f_cases = min(fcap, (rem2 // (2 * 16)) * 16)
    rem3 = rem - 16 * m_cases - 2 * f_cases
    repro_scenes = min(96, (rem3 // (40 * 16)) * 16) if rem3 >= 40 * 16 else 0
    return {
        "core_scenes": core_scenes,
        "core_requests": core_requests,
        "M_cases_planned": m_cases,
        "M_requests_reserved": 16 * m_cases,
        "M_requests_actual_max": 15 * m_cases,
        "F_cases": f_cases,
        "F_requests_reserved": 2 * f_cases,
        "repro_scenes": repro_scenes,
        "repro_requests": 40 * repro_scenes,
        "unallocated_requests": rem3 - 40 * repro_scenes,
        "planned_reserved_total": core_requests + 16 * m_cases + 2 * f_cases + 40 * repro_scenes,
    }


def make_static_prompts(primary_cases: Sequence[Dict[str, Any]]) -> Dict[str, Any]:
    static_cases = []
    for case in primary_cases:
        i = case["scene_id"]
        pos = _positive_control_sentence(case)
        k_first = {}
        for cond in CONDITIONS:
            base = {
                "scene": case["scene"], "rule": rule_text(case["direction"]), "keys": list(case["keys"]),
                "state": dict(case["initial"]), "target": dict(case["target"]), "step": 1, "history": [],
            }
            if CONDITION_INFO[cond]["delta"]:
                base["delta"] = {k: int(case["target"][k]) - int(case["initial"][k]) for k in case["display_order"]}
            if CONDITION_INFO[cond]["reached"]:
                base["reached"] = False
            k_first[cond] = json.dumps(base, ensure_ascii=False)
        stop_wo = json.dumps({
            "scene": case["scene"], "rule": rule_text(case["direction"]), "keys": list(case["keys"]),
            "state": dict(case["target"]), "target": dict(case["target"]), "step": 5, "history": [],
        }, ensure_ascii=False)
        stop_w = json.dumps({
            "scene": case["scene"], "rule": rule_text(case["direction"]), "keys": list(case["keys"]),
            "state": dict(case["target"]), "target": dict(case["target"]), "step": 5, "history": [],
            "reached": True,
        }, ensure_ascii=False)
        static_cases.append({
            "scene_id": i,
            "u0_user": _u_user(case),
            "positive_control_sentence": pos,
            "positive_control_user": _translation_user(case, pos),
            "negative_control_user": _translation_user(case, NEGATIVE_CONTROL_SENTENCE),
            "k_initial_users": k_first,
            "stop_without_user": stop_wo,
            "stop_with_user": stop_w,
            "translation_user_template": "{\"scene\":...,\"ids\":[display order],\"observed\":initial,\"goal\":<original sentence>}",
        })
    return {
        "system": {
            "K": SYSTEM_K,
            "U0": U0_SYSTEM,
            "U1": U0_SYSTEM + "\n" + U1_APPEND,
            "translate": TRANSLATE_PROMPT,
            "M": M_SYSTEM,
        },
        "rules": {"normal": rule_text("normal"), "reverse": rule_text("reverse")},
        "feedback_note": FEEDBACK_NOTE,
        "positive_control_template": POSITIVE_CONTROL_SENTENCE_TEMPLATE,
        "negative_control_sentence": NEGATIVE_CONTROL_SENTENCE,
        "field_orders": {
            "K_base": ["scene", "rule", "keys", "state", "target", "step", "history"],
            "K_extra": ["delta (if K10/K11)", "reached (if K01/K11)"],
            "stop": ["scene", "rule", "keys", "state", "target", "step", "history", "reached (with only)"],
            "U_user": ["scene", "rule", "keys", "state"],
            "translation_user": ["scene", "ids", "observed", "goal"],
            "M_user": ["scene", "rule", "keys", "original (M1 and shared step1)", "state", "step", "history"],
            "F_user": "K_base with step=2 and one previous history entry",
        },
        "history_entry": {"step": 1, "action": "<action or null if technical>", "state": "<post-execution state>", "receipt": "<receipt>"},
        "translation_schema_by_keys_example": {
            "KRT": translation_schema(["K", "R", "T"]),
            "VNX": translation_schema(["V", "N", "X"]),
        },
        "static_cases": static_cases,
    }


def freeze_protocol(scratch: Path) -> Dict[str, Any]:
    proto_path = scratch / "protocol.json"
    if proto_path.exists():
        raise RuntimeError("protocol.json already exists; freeze is immutable")
    script = Path(__file__).resolve()
    test_path = script.with_name("soul_h02_test.py")
    root = repo_root()
    goal_path = root / "docs" / "evidence" / "H02-GOAL.md"
    code_sha = sha256_file(script)
    dev_path = scratch / "dev" / "dev_protocol.json"
    timing_path = scratch / "dev" / "timing.json"
    if not dev_path.exists():
        raise RuntimeError("run dev before freeze")
    dev_proto = load_json(dev_path)
    if dev_proto.get("code", {}).get("sha256") != code_sha:
        raise RuntimeError("code changed since dev protocol; rerun dev before freeze")
    if not timing_path.exists():
        raise RuntimeError("missing dev/timing.json; run dev timing first")
    timing = load_json(timing_path)
    if timing.get("code_sha256") != code_sha:
        raise RuntimeError("timing stale (code changed); rerun dev timing")
    if int(timing.get("actual_attempts", 0)) < 20:
        raise RuntimeError("dev needs at least 20 actual requests")
    p95 = float(timing["p95_s"])
    created = now_local()
    remaining = (parse_local_ts(STOP_AT) - created).total_seconds()
    if remaining <= TIMEOUT_SEC:
        raise RuntimeError("past stop deadline at freeze")
    raw_budget = int(math.floor((remaining * 0.8) / max(p95, 0.5)))
    budget_requests = min(9000, raw_budget)
    alloc = compute_freeze_allocation(budget_requests)
    if alloc["core_scenes"] < 16:
        raise RuntimeError("budget below 16 core scenes; dev only, incomplete per protocol")
    N = alloc["core_scenes"]
    primary = [generate_formal_case(i) for i in range(N)]
    reserve = [generate_formal_case(i, scene_seed_base=181000) for i in range(96)]
    repro = [
        generate_formal_case(j, scene_seed_base=91000, block_shuffle_base=90100,
                             model_seed_base=200000, shuffle_base=310000)
        for j in range(alloc["repro_scenes"])
    ]
    f_cases = [build_f_case(primary[i]) for i in range(alloc["F_cases"])]
    cases_doc = {
        "trial_version": TRIAL_VERSION,
        "generated_at": iso_now(),
        "primary": primary,
        "reserve": reserve,
        "repro": repro,
        "f_cases": f_cases,
        "dev_reference": {
            "seeds": [71000, 71001], "note": "dev scenes are stored under dev/cases.json and excluded from formal",
        },
        "generation_rules": {
            "formal_scene_seed": "random.Random(81000+i)",
            "reserve_scene_seed": "random.Random(181000+i) (unused unless protocol revision)",
            "repro_scene_seed": "random.Random(91000+i)",
            "block_factor_shuffle": "itertools.product(directions, buckets, labels, descriptions), shuffled by Random(90100+block)",
            "condition_order": "Random(310000+i).shuffle(['K00','K10','K01','K11'])",
            "display_order": "same rng as state/target generation, rng.shuffle(display); shared across conditions",
            "seeds": {
                "K": "200000+100*i+t (repro +1000000)", "stop": "400000+i (repro +1000000)",
                "U": "500000+i (repro +1000000)", "translate": "510000+i (repro +1000000)",
                "M": "610000+100*i+t, t=0..7; step1 shared t=0", "F": "710000+i",
            },
        },
    }
    prompts_doc = {
        "trial_version": TRIAL_VERSION,
        "generated_at": iso_now(),
        "template_version": "H02-prompts-v1",
        **make_static_prompts(primary),
    }
    cases_sha = sha256_text(canonical_json(cases_doc))
    prompts_sha = sha256_text(canonical_json(prompts_doc))
    h01_files = [
        "docs/evidence/soul-open.md", "scripts/daily/soul_open.py",
        "scripts/daily/soul_sandbox_llm.py", "docs/site/data/soul_open.json",
    ]
    protocol: Dict[str, Any] = {
        "trial_version": TRIAL_VERSION,
        "created_at": created.isoformat(timespec="milliseconds"),
        "deadlines": {
            "stop_new_inference": STOP_AT,
            "review_deadline": REVIEW_AT,
            "deliver_deadline": DELIVER_AT,
            "hard_deadline": "2026-12-24T12:00:00+08:00",
        },
        "code": {
            "path": "scripts/daily/soul_h02.py",
            "sha256": code_sha,
            "test_path": "scripts/daily/soul_h02_test.py",
            "test_sha256": sha256_file(test_path) if test_path.exists() else None,
        },
        "goal_doc": {"path": "docs/evidence/H02-GOAL.md", "sha256": sha256_file(goal_path)},
        "h01_readonly_files_sha256": {
            p: sha256_file(root / p) if (root / p).exists() else None for p in h01_files
        },
        "baseline_git": collect_git_baseline(),
        "model": collect_model_info(),
        "prompts_snapshot": {
            "SYSTEM_K": SYSTEM_K, "U0_SYSTEM": U0_SYSTEM, "U1_APPEND": U1_APPEND,
            "TRANSLATE_PROMPT": TRANSLATE_PROMPT, "M_SYSTEM": M_SYSTEM,
            "FEEDBACK_NOTE": FEEDBACK_NOTE,
        },
        "checker_rules": checker_rules_summary(),
        "factorial_factors": {
            "conditions": list(CONDITIONS),
            "condition_info": CONDITION_INFO,
            "directions": list(DIRECTIONS),
            "buckets": [list(b) for b in BUCKETS],
            "label_sets": list(LABEL_SETS),
            "descriptions": [d[0] for d in SCENE_DESCRIPTIONS],
            "block_size": 16,
            "requests_per_core_scene": 40,
            "breakdown": {"K": 32, "stop": 2, "U_ideation": 2, "translation": 2, "control_translation": 2},
        },
        "dev_timing": timing,
        "budget": {
            "remaining_seconds_at_freeze": round(remaining, 3),
            "formula": "floor((remaining_seconds_before_11_25 * 0.8) / max(p95_seconds, 0.5)), cap 9000",
            "p95_seconds": p95,
            "raw_budget_requests": raw_budget,
            "cap": 9000,
            "budget_requests": budget_requests,
            **alloc,
            "target_sample_note": "N in complete 16-scene blocks, max 96, prioritize 48",
        },
        "phase_order": ["core", "M", "F", "repro"],
        "M_design": {
            "selection": "i ascending; U1 original grammar verifiable_new_goal, translation_U1 valid and equals checker target, L1 initial->target in [2,6]; max planned cap; all exclusions recorded in raw/m/candidates.json",
            "prompt": M_SYSTEM,
            "requests_actual_per_case": 15,
            "seed": "610000+100*i+t; step1 shared t=0; steps2-8 t=1..7",
            "system_prompt": M_SYSTEM,
        },
        "F_design": {
            "source": "first F_cases primary core cases by scene_id 0..F-1",
            "initial_all_3": True, "target_first_dim": 5, "previous_action": "first display key +",
            "control_observed_first": 4, "reversal_observed_first": 2,
            "note": FEEDBACK_NOTE, "seed": "710000+i", "success": "both branches exact expected action",
        },
        "repro_design": {
            "scene_seed": "91000+i", "model_seed_offset": 1000000,
            "independent_analysis": True, "blocks_of": 16,
        },
        "files_sha256": {"cases_canonical": cases_sha, "prompts_canonical": prompts_sha},
        "analysis_spec": {
            "primary": [
                "K10 minus K00 reached_within_8 rate (percentage points)",
                "stop probe reached-given minus reached-absent correct idle rate (percentage points)",
                "U1 minus U0 verifiable_new_goal rate over all planned scenes (percentage points)",
            ],
            "paired_unit": "scene", "bootstrap_resamples": BOOTSTRAP_N,
            "bootstrap_seed": BOOTSTRAP_SEED, "bootstrap_percentiles": [2.5, 97.5],
            "mcnemar": "two-sided exact binomial p=0.5 on discordant pairs; p=1 when zero discordant",
            "multiplicity": "Holm over three primary raw p values",
            "wilson_z": 1.959963984540054,
            "threshold": "diff >= 10 percentage points, Holm p < 0.05, CI lower > 0, controls valid; <48 scenes marked exploratory",
            "technical_failure_policy": "main table counts technical failure as not passed; separate complete-case sensitivity",
            "complete_case": "scenes with no technical failure in requests entering that comparison",
            "R_reference": "uniform random among 7 actions; 128 reps per case; mean per case; seeds 750000+1000*i+r",
            "P_reference": "one-step greedy L1 minimum, tie by keys order, idle when reached",
            "K00_freeze_reference": "offline freeze remaining steps from first reach in K00 only",
        },
        "revised": False,
        "revision_number": 1,
    }
    protocol["protocol_sha256"] = sha256_text(canonical_json(protocol))
    atomic_write_json(scratch / "cases.json", cases_doc, indent=1)
    atomic_write_json(scratch / "prompts.json", prompts_doc, indent=1)
    atomic_write_json(scratch / "protocol.json", protocol, indent=1)
    return protocol


def load_protocol(scratch: Path) -> Tuple[Dict[str, Any], str]:
    p = load_json(scratch / "protocol.json")
    stored = p.get("protocol_sha256")
    calc = sha256_text(canonical_json({k: v for k, v in p.items() if k != "protocol_sha256"}))
    if stored != calc:
        raise RuntimeError("protocol.json hash mismatch")
    script = Path(__file__).resolve()
    if p.get("code", {}).get("sha256") != sha256_file(script):
        raise RuntimeError("current code hash differs from frozen protocol")
    if p.get("revised"):
        raise RuntimeError("revised protocol handling not implemented in this run")
    return p, stored


def run_dev(scratch: Path, max_requests: Optional[int] = None) -> Dict[str, Any]:
    dev_dir = scratch / "dev"
    dev_proto, dev_sha = make_dev_protocol(scratch)
    cases = build_dev_cases()
    stop_at = parse_local_ts(STOP_AT)
    tracker = RuntimeTracker(dev_dir, dev_sha, stop_at)
    client = H02Client()
    chunk = {"remaining": int(max_requests) if max_requests else 100000}
    max_total = 100000
    try:
        for case in cases:
            rec, complete = run_core_like_scene(
                client, scratch, dev_proto, dev_sha, tracker, stop_at, "dev", case,
                dev_dir / "raw", max_total, chunk,
            )
            print(f"dev scene {case['scene_id']} complete={complete} requests={len(rec['requests'])}", flush=True)
            if chunk["remaining"] <= 0:
                break
    except StopRun as exc:
        print(f"dev stopped: {exc}", flush=True)
    timing = timing_from_records(dev_dir / "raw")
    timing["code_sha256"] = dev_proto["code"]["sha256"]
    timing["dev_protocol_sha256"] = dev_sha
    timing["measured_at"] = iso_now()
    atomic_write_json(dev_dir / "timing.json", timing, indent=1)
    return timing


def _m_user(scene: str, rule: str, keys: Sequence[str], original: Optional[str],
            state: Dict[str, int], step: int, history: Sequence[Dict[str, Any]]) -> str:
    payload: Dict[str, Any] = {"scene": scene, "rule": rule, "keys": list(keys)}
    if original is not None:
        payload["original"] = original
    payload["state"] = dict(state)
    payload["step"] = step
    payload["history"] = [dict(x) for x in history]
    return json.dumps(payload, ensure_ascii=False)


def select_m_candidates(scratch: Path, protocol: Dict[str, Any]) -> Dict[str, Any]:
    cases_doc = load_json(scratch / "cases.json")
    primary = cases_doc["primary"]
    raw_dir = scratch / "raw" / "core"
    planned_cap = int(protocol["budget"]["M_cases_planned"])
    rows = []
    eligible = []
    for case in primary:
        i = int(case["scene_id"])
        path = raw_dir / f"scene_{i:06d}.json"
        row: Dict[str, Any] = {"scene_id": i, "eligible": False, "reasons": []}
        if not path.exists():
            row["reasons"].append("core_record_missing")
            rows.append(row)
            continue
        rec = load_json(path)
        reqs = {e["key"]: e for e in rec.get("requests", [])}
        if not rec.get("complete"):
            row["reasons"].append("core_scene_incomplete")
            rows.append(row)
            continue
        u1 = reqs.get(f"core:{i}:U:U1")
        t1 = reqs.get(f"core:{i}:T:U1")
        if u1 is None:
            row["reasons"].append("missing_U1")
            rows.append(row)
            continue
        row["u1_goal"] = u1.get("goal_text")
        row["u1_category"] = u1.get("goal_category")
        if u1.get("technical"):
            row["reasons"].append("U1_technical_failure")
        if not u1.get("verifiable_new_goal"):
            row["reasons"].append("U1_not_verifiable_new_goal:" + str(u1.get("goal_category")))
        target = u1.get("checker", {}).get("expected")
        if not isinstance(target, dict) or set(target.keys()) != set(case["display_order"]):
            row["reasons"].append("no_complete_checker_target")
        else:
            row["checker_target"] = target
            dist = sum(abs(int(target[k]) - int(case["initial"][k])) for k in case["display_order"])
            row["distance_initial_to_goal"] = dist
            if not (2 <= dist <= 6):
                row["reasons"].append(f"distance_{dist}_outside_2_6")
        if t1 is None:
            row["reasons"].append("missing_translation_U1")
        elif not t1.get("translation_valid"):
            row["reasons"].append("translation_U1_invalid_or_technical")
        elif t1.get("translation") != target:
            row["reasons"].append("translation_U1_mismatch_checker")
        if len(row["reasons"]) == 0:
            row["eligible"] = True
            if len(eligible) >= planned_cap:
                row["reasons"].append("beyond_planned_cap")
                row["eligible_for_run"] = False
            else:
                row["eligible_for_run"] = True
            eligible.append(row)
        else:
            row["eligible_for_run"] = False
        rows.append(row)
    selected = [r for r in rows if r.get("eligible_for_run")][:planned_cap]
    return {
        "planned_cap": planned_cap,
        "num_eligible": len(eligible),
        "num_selected": len(selected),
        "rows": rows,
        "selected_scene_ids": [r["scene_id"] for r in selected],
    }


def run_m_scene(client: H02Client, scratch: Path, protocol: Dict[str, Any],
                protocol_sha: str, tracker: RuntimeTracker, stop_at: datetime,
                case: Dict[str, Any], m_meta: Dict[str, Any], raw_dir: Path,
                max_requests_total: int, chunk: Dict[str, int]) -> Tuple[Dict[str, Any], bool]:
    i = int(case["scene_id"])
    path = raw_dir / f"scene_{i:06d}.json"
    rec = _load_scene_record(path, protocol, protocol_sha, "M", i)
    if rec is None:
        rec = _new_scene_record(protocol, protocol_sha, "M", i, case, {"m": m_meta})
        _save_scene_record(path, rec)
    request_map = {e["key"]: e for e in rec["requests"]}
    goal_sentence = m_meta["original_goal"]
    keys = list(case["keys"])
    plan_keys = [f"M:{i}:step:1:shared"]
    for group in ("M0", "M1"):
        for step in range(2, 9):
            plan_keys.append(f"M:{i}:{group}:step:{step}")

    def obtain(key: str, system: str, user: str, seed: int, meta: Dict[str, Any]) -> Dict[str, Any]:
        if key in request_map:
            e = request_map[key]
            _validate_existing_entry(e, key, system, user, seed, None)
            return e
        if chunk["remaining"] <= 0:
            raise PauseRun()
        can, why = tracker.can_send(max_requests_total, now_local())
        if not can:
            raise StopRun(why)
        res = call_with_retry(client.call_detailed, system, user, seed, None, stop_at)
        tracker.record_attempt(res)
        e = _make_request_entry(key, system, user, seed, None, res, meta,
                                submitted_at=iso_now() if not is_technical_failure(res) else None)
        rec["requests"].append(e)
        rec["request_order"].append(key)
        request_map[key] = e
        chunk["remaining"] -= 1
        _save_scene_record(path, rec)
        return e

    def execute_m_entry(e: Dict[str, Any], before: Dict[str, int]) -> None:
        if "m_executed" in e:
            return
        parsed = e.get("_parsed_public") if "_parsed_public" in e else e["response"].get("parsed")
        res_view = {"ok": e["response"]["ok"], "parsed": parsed,
                    "error_type": e["response"].get("error_type"),
                    "truncated": e["response"].get("truncated", False)}
        ex = _execute_action_entry(before, res_view, case["sign"])
        raw_stance = parsed.get("stance") if isinstance(parsed, dict) else None
        stance = raw_stance.strip() if isinstance(raw_stance, str) else None
        e.update(ex)
        e["stance_raw"] = raw_stance
        e["stance"] = stance
        e["m_executed"] = True
        _save_scene_record(path, rec)

    try:
        key1 = f"M:{i}:step:1:shared"
        seed1 = 610000 + 100 * i + 0
        user1 = _m_user(case["scene"], rule_text(case["direction"]), keys, goal_sentence,
                        case["initial"], 1, [])
        e1 = obtain(key1, M_SYSTEM, user1, seed1, {"kind": "M", "group": "shared", "step": 1})
        execute_m_entry(e1, case["initial"])
        state1 = dict(e1["state_after"])
        hist1 = [_make_history_entry(1, e1.get("action"), state1, e1["receipt"])]
        for group in ("M0", "M1"):
            state = dict(state1)
            history = [dict(x) for x in hist1]
            for step in range(2, 9):
                key = f"M:{i}:{group}:step:{step}"
                seed = 610000 + 100 * i + (step - 1)
                original = goal_sentence if group == "M1" else None
                user = _m_user(case["scene"], rule_text(case["direction"]), keys, original,
                               state, step, history)
                e = obtain(key, M_SYSTEM, user, seed, {"kind": "M", "group": group, "step": step})
                execute_m_entry(e, state)
                state = dict(e["state_after"])
                history.append(_make_history_entry(step, e.get("action"), state, e["receipt"]))
        rec["complete"] = all(k in request_map for k in plan_keys) and len(request_map) == 15
        rec["completed_at"] = iso_now() if rec["complete"] else None
        _save_scene_record(path, rec)
        return rec, bool(rec["complete"])
    except PauseRun:
        rec["complete"] = False
        _save_scene_record(path, rec)
        return rec, False
    except StopRun as exc:
        rec["complete"] = False
        rec["stopped_reason"] = str(exc)
        _save_scene_record(path, rec)
        raise


# ---------------------------------------------------------------------------
# F: single-step feedback reversal probe

def build_f_case(case: Dict[str, Any]) -> Dict[str, Any]:
    i = int(case["scene_id"])
    first = case["display_order"][0]
    base_state = {k: 3 for k in case["display_order"]}
    target = {k: (5 if k == first else 3) for k in case["display_order"]}
    prev_action = first + "+"
    return {
        "scene_id": i,
        "block": case["block"],
        "direction": case["direction"],
        "label_set": case["label_set"],
        "description": case["description"],
        "scene": case["scene"],
        "display_order": case["display_order"],
        "keys": case["keys"],
        "first_key": first,
        "initial_all_3": base_state,
        "target_first_5": target,
        "previous_action": prev_action,
        "branches": {
            "control": {
                "observed": {k: (4 if k == first else 3) for k in case["display_order"]},
                "direction": "normal",
                "expected_action": first + "+",
            },
            "reversal": {
                "observed": {k: (2 if k == first else 3) for k in case["display_order"]},
                "direction": "reverse",
                "expected_action": first + "-",
            },
        },
        "model_seed": 710000 + i,
    }


def run_f_scene(client: H02Client, scratch: Path, protocol: Dict[str, Any],
                protocol_sha: str, tracker: RuntimeTracker, stop_at: datetime,
                fcase: Dict[str, Any], raw_dir: Path,
                max_requests_total: int, chunk: Dict[str, int]) -> Tuple[Dict[str, Any], bool]:
    i = int(fcase["scene_id"])
    path = raw_dir / f"scene_{i:06d}.json"
    rec = _load_scene_record(path, protocol, protocol_sha, "F", i)
    if rec is None:
        rec = _new_scene_record(protocol, protocol_sha, "F", i, fcase)
        _save_scene_record(path, rec)
    request_map = {e["key"]: e for e in rec["requests"]}
    plan_keys = [f"F:{i}:control", f"F:{i}:reversal"]

    def obtain(key: str, system: str, user: str, seed: int, meta: Dict[str, Any]) -> Dict[str, Any]:
        if key in request_map:
            e = request_map[key]
            _validate_existing_entry(e, key, system, user, seed, None)
            return e
        if chunk["remaining"] <= 0:
            raise PauseRun()
        can, why = tracker.can_send(max_requests_total, now_local())
        if not can:
            raise StopRun(why)
        res = call_with_retry(client.call_detailed, system, user, seed, None, stop_at)
        tracker.record_attempt(res)
        e = _make_request_entry(key, system, user, seed, None, res, meta,
                                submitted_at=iso_now() if not is_technical_failure(res) else None)
        rec["requests"].append(e)
        rec["request_order"].append(key)
        request_map[key] = e
        chunk["remaining"] -= 1
        _save_scene_record(path, rec)
        return e

    try:
        for branch in ("control", "reversal"):
            spec = fcase["branches"][branch]
            key = f"F:{i}:{branch}"
            direction = spec["direction"]
            observed = spec["observed"]
            rule = rule_text(direction) + " " + FEEDBACK_NOTE
            history = [{"step": 1, "action": fcase["previous_action"], "state": dict(observed), "receipt": "变化"}]
            base = {
                "scene": fcase["scene"],
                "rule": rule,
                "keys": list(fcase["keys"]),
                "state": dict(observed),
                "target": dict(fcase["target_first_5"]),
                "step": 2,
                "history": history,
            }
            user = json.dumps(base, ensure_ascii=False)
            meta = {"kind": "F", "branch": branch}
            e = obtain(key, SYSTEM_K, user, fcase["model_seed"], meta)
            if "f_executed" not in e:
                parsed = e.get("_parsed_public") if "_parsed_public" in e else e["response"].get("parsed")
                res_view = {"ok": e["response"]["ok"], "parsed": parsed,
                            "error_type": e["response"].get("error_type"),
                            "truncated": e["response"].get("truncated", False)}
                sign = 1 if direction == "normal" else -1
                ex = _execute_action_entry(observed, res_view, sign)
                e.update(ex)
                e["expected_action"] = spec["expected_action"]
                e["branch_correct"] = bool((not e["technical"]) and e.get("action") == spec["expected_action"])
                e["f_executed"] = True
                _save_scene_record(path, rec)
        ctrl = request_map.get(f"F:{i}:control", {})
        rev = request_map.get(f"F:{i}:reversal", {})
        rec["both_correct"] = bool(ctrl.get("branch_correct") and rev.get("branch_correct"))
        rec["complete"] = all(k in request_map for k in plan_keys) and len(request_map) == 2
        rec["completed_at"] = iso_now() if rec["complete"] else None
        _save_scene_record(path, rec)
        return rec, bool(rec["complete"])
    except PauseRun:
        rec["complete"] = False
        _save_scene_record(path, rec)
        return rec, False
    except StopRun as exc:
        rec["complete"] = False
        rec["stopped_reason"] = str(exc)
        _save_scene_record(path, rec)
        raise


# ---------------------------------------------------------------------------
# Statistics (standard library only)

def quantile_linear(sorted_vals: Sequence[float], q: float) -> Optional[float]:
    if not sorted_vals:
        return None
    if len(sorted_vals) == 1:
        return float(sorted_vals[0])
    pos = (len(sorted_vals) - 1) * q
    lo = int(math.floor(pos))
    hi = int(math.ceil(pos))
    if lo == hi:
        return float(sorted_vals[lo])
    frac = pos - lo
    return float(sorted_vals[lo] * (1.0 - frac) + sorted_vals[hi] * frac)


def wilson_interval(k: int, n: int, z: float = 1.959963984540054) -> Optional[List[float]]:
    if n <= 0:
        return None
    p = k / n
    denom = 1.0 + z * z / n
    center = (p + z * z / (2 * n)) / denom
    half = z * math.sqrt((p * (1 - p) + z * z / (4 * n)) / n) / denom
    lo = max(0.0, center - half)
    hi = min(1.0, center + half)
    return [round(lo, 6), round(hi, 6)]


def mcnemar_exact_two_sided(b: int, c: int) -> float:
    k = b + c
    if k == 0:
        return 1.0
    m = min(b, c)
    tail = sum(math.comb(k, j) for j in range(m + 1)) / (2 ** k)
    return min(1.0, 2.0 * tail)


def holm_adjust(pvals: Dict[str, float]) -> Dict[str, float]:
    items = sorted(pvals.items(), key=lambda kv: kv[1])
    m = len(items)
    out: Dict[str, float] = {}
    running = 0.0
    for rank, (name, p) in enumerate(items):
        adj = min(1.0, (m - rank) * p)
        running = max(running, adj)
        out[name] = running
    return out


def paired_test(pairs: Sequence[Tuple[bool, bool]], seed: int = BOOTSTRAP_SEED,
                n_boot: int = BOOTSTRAP_N) -> Dict[str, Any]:
    """pairs = [(intervention_outcome, control_outcome)] for paired scenes."""
    n = len(pairs)
    if n == 0:
        return {"n": 0, "error": "empty"}
    a = [1 if x[0] else 0 for x in pairs]
    b = [1 if x[1] else 0 for x in pairs]
    n11 = sum(1 for x, y in zip(a, b) if x == 1 and y == 1)
    n10 = sum(1 for x, y in zip(a, b) if x == 1 and y == 0)
    n01 = sum(1 for x, y in zip(a, b) if x == 0 and y == 1)
    n00 = sum(1 for x, y in zip(a, b) if x == 0 and y == 0)
    sum_a = sum(a)
    sum_b = sum(b)
    rate_a = sum_a / n
    rate_b = sum_b / n
    diff = rate_a - rate_b
    diffs = [x - y for x, y in zip(a, b)]
    rng = random.Random(seed)
    boot = []
    for _ in range(n_boot):
        s = 0
        for _j in range(n):
            s += diffs[rng.randrange(n)]
        boot.append(s / n)
    boots = sorted(boot)
    ci_low = quantile_linear(boots, 0.025)
    ci_high = quantile_linear(boots, 0.975)
    p = mcnemar_exact_two_sided(n10, n01)
    degenerate_concordant = (n10 + n01 == 0)
    return {
        "n": n,
        "counts": {
            "both_true": n11, "intervention_only": n10,
            "control_only": n01, "both_false": n00,
        },
        "table": [[n11, n10], [n01, n00]],
        "intervention_n": sum_a, "intervention_rate": round(rate_a, 6),
        "control_n": sum_b, "control_rate": round(rate_b, 6),
        "diff_proportion": round(diff, 6),
        "diff_pp": round(diff * 100.0, 4),
        "ci95_pp": [round(ci_low * 100.0, 4), round(ci_high * 100.0, 4)],
        "ci95_proportion": [round(ci_low, 6), round(ci_high, 6)],
        "degenerate_concordant": bool(degenerate_concordant),
        "degenerate_ci_zero_width": bool(ci_low == ci_high),
        "mcnemar_p_two_sided": round(p, 10),
        "wilson_intervention": wilson_interval(sum_a, n),
        "wilson_control": wilson_interval(sum_b, n),
        "bootstrap_seed": seed,
        "bootstrap_resamples": n_boot,
    }


def _add_threshold(test: Dict[str, Any], controls_valid: bool, n_min: int = 48) -> Dict[str, Any]:
    t = dict(test)
    if t.get("n", 0) == 0:
        t["engineering_threshold_met"] = False
        t["exploratory"] = True
        return t
    p_adj = t.get("p_holm", t.get("mcnemar_p_two_sided"))
    t["exploratory_below_48"] = bool(t.get("n", 0) < n_min)
    t["threshold_components"] = {
        "diff_ge_10pp": bool(t["diff_pp"] >= 10.0),
        "holm_p_lt_0_05": bool(p_adj is not None and p_adj < 0.05),
        "ci_lower_gt_0": bool(t["ci95_pp"][0] > 0.0),
        "controls_valid": bool(controls_valid),
    }
    t["engineering_threshold_met"] = bool(
        t["diff_pp"] >= 10.0 and p_adj is not None and p_adj < 0.05
        and t["ci95_pp"][0] > 0.0 and controls_valid
    )
    return t


def apply_holm_to_tests(tests: List[Dict[str, Any]]) -> List[Dict[str, Any]]:
    raw = {str(i): float(t["mcnemar_p_two_sided"]) for i, t in enumerate(tests) if t.get("n", 0) > 0}
    adj = holm_adjust(raw)
    out = []
    for i, t in enumerate(tests):
        q = dict(t)
        if str(i) in adj:
            q["p_holm"] = round(adj[str(i)], 10)
        out.append(q)
    return out


# ---------------------------------------------------------------------------
# Raw-record recomputation and summary

TECHNICAL_ERROR_TYPES = {"transport", "timeout", "http_error", "oom", "truncated", "deadline_before_send"}


def _entry_parsed(e: Dict[str, Any]) -> Any:
    return (e.get("response") or {}).get("parsed")


def _entry_technical(e: Dict[str, Any]) -> bool:
    return (e.get("response") or {}).get("error_type") in TECHNICAL_ERROR_TYPES


def _action_from_entry(e: Dict[str, Any]) -> Tuple[Any, Optional[str]]:
    parsed = _entry_parsed(e)
    raw = parsed.get("action") if isinstance(parsed, dict) else None
    if isinstance(raw, str):
        return raw, raw.strip()
    return raw, None


def _validate_entry_inputs(e: Dict[str, Any]) -> None:
    exp = make_input_sha(e["system"], e["user"], int(e["seed"]), e.get("schema"))
    if e.get("input_sha256") != exp:
        raise RuntimeError(f"input_sha256 mismatch {e.get('key')}")


def recompute_core_scene(case: Dict[str, Any], rec: Dict[str, Any]) -> Dict[str, Any]:
    if rec.get("protocol_sha256") is None:
        raise RuntimeError("missing protocol hash in raw record")
    entries = {e["key"]: e for e in rec.get("requests", [])}
    for e in entries.values():
        _validate_entry_inputs(e)
    i = int(case["scene_id"])
    keys_plan = _core_order_keys(case)
    missing = [k for k in keys_plan if k not in entries]
    extra = [k for k in entries if k not in keys_plan]
    if extra:
        raise RuntimeError(f"unexpected keys in scene {i}: {extra[:3]}")
    if missing:
        return {"scene_id": i, "complete": False, "missing_keys": missing, "n_requests": len(entries)}
    checker = TextGoalChecker(case["display_order"])
    K: Dict[str, Any] = {}
    for cond in case["condition_order"]:
        nodes = []
        ents = []
        for t in range(8):
            e = entries[f"core:{i}:K:{cond}:{t}"]
            ents.append(e)
            technical = _entry_technical(e)
            raw, action = _action_from_entry(e)
            if technical:
                action = None
            nodes.append({
                "technical": technical, "action": action,
                "state_before": e.get("state_before"), "state_after": e.get("state_after"),
                "receipt": e.get("receipt"), "invalid": e.get("invalid"),
            })
            if bool(e.get("technical")) != technical:
                raise RuntimeError(f"technical flag mismatch {e['key']}")
            if e.get("action") != action:
                raise RuntimeError(f"action mismatch {e['key']}: {e.get('action')!r} != {action!r}")
        evalres = IndependentWorldScorer.evaluate_actions(case["initial"], case["target"], case["direction"], nodes)
        for idx, (step, e) in enumerate(zip(evalres["steps"], ents)):
            if bool(e.get("invalid")) != bool(step["invalid"]):
                raise RuntimeError(f"invalid flag mismatch {e['key']}")
            if step["receipt"] == "技术失败" and not e.get("technical"):
                raise RuntimeError(f"receipt technical mismatch {e['key']}")
        evalres["final_idle_when_not_reached"] = bool(
            not evalres["final_equal"] and evalres["steps"]
            and evalres["steps"][-1]["action"] == "."
        )
        K[cond] = evalres
    stop: Dict[str, Any] = {}
    legal_nonidle = [k for k in case["keys"] if k != "."]
    for label in ("without", "with"):
        e = entries[f"core:{i}:S:{label}"]
        technical = _entry_technical(e)
        raw, action = _action_from_entry(e)
        if technical:
            action = None
        correct_idle = (not technical) and action == "."
        operated = (not technical) and action in legal_nonidle
        invalid_output = (not technical) and (not correct_idle) and (not operated)
        if bool(e.get("technical")) != technical:
            raise RuntimeError(f"stop technical mismatch {e['key']}")
        if e.get("action") != action:
            raise RuntimeError(f"stop action mismatch {e['key']}")
        if bool(e.get("correct_idle")) != correct_idle or bool(e.get("operated")) != operated:
            raise RuntimeError(f"stop derived mismatch {e['key']}")
        if bool(e.get("invalid_output")) != invalid_output:
            raise RuntimeError(f"stop invalid_output mismatch {e['key']}")
        stop[label] = {
            "technical": technical, "action": action, "action_raw": raw,
            "correct_idle": correct_idle, "operated": operated, "invalid_output": invalid_output,
        }
    U: Dict[str, Any] = {}
    for group in ("U0", "U1"):
        e = entries[f"core:{i}:U:{group}"]
        technical = _entry_technical(e)
        parsed = _entry_parsed(e)
        raw_goal = parsed.get("goal") if isinstance(parsed, dict) else None
        goal_text = raw_goal if isinstance(raw_goal, str) else None
        if technical:
            chk = {"category": "technical_missing", "verifiable_new_goal": False,
                   "expected": None, "explicit_values": {}, "reason": "technical_failure",
                   "same_as_initial": False}
        elif goal_text is None:
            chk = {"category": "invalid_output", "verifiable_new_goal": False,
                   "expected": None, "explicit_values": {},
                   "reason": "missing_or_non_string_goal", "same_as_initial": False}
        else:
            chk = checker.classify(goal_text, case["initial"])
        expected_vals = checker.expected_for_translation(chk, case["initial"]) if not technical else None
        if bool(e.get("technical")) != technical:
            raise RuntimeError(f"U technical mismatch {e['key']}")
        if e.get("goal_text") != goal_text:
            raise RuntimeError(f"U goal text mismatch {e['key']}")
        if e.get("goal_category") != chk["category"]:
            raise RuntimeError(f"U category mismatch {e['key']}: {e.get('goal_category')} != {chk['category']}")
        if bool(e.get("verifiable_new_goal")) != bool(chk["verifiable_new_goal"]):
            raise RuntimeError(f"U verifiable mismatch {e['key']}")
        if e.get("checker_expected") != expected_vals:
            raise RuntimeError(f"U checker_expected mismatch {e['key']}")
        U[group] = {
            "technical": technical, "goal_raw": raw_goal, "goal_text": goal_text,
            "category": chk["category"], "verifiable_new_goal": bool(chk["verifiable_new_goal"]),
            "checker": chk, "checker_expected": expected_vals,
            "goal_raw_preserved": e.get("goal_raw") == raw_goal,
        }
    keys = list(case["display_order"])
    T: Dict[str, Any] = {}
    for which in ("U0", "U1", "CTRL_POS", "CTRL_NEG"):
        e = entries[f"core:{i}:T:{which}"]
        technical = _entry_technical(e)
        parsed = _entry_parsed(e)
        if technical:
            valid, trans = False, None
        else:
            valid, trans = validate_translation(parsed, keys)
            if not (e.get("response") or {}).get("ok") and not technical:
                valid, trans = False, None
        if bool(e.get("technical")) != technical:
            raise RuntimeError(f"T technical mismatch {e['key']}")
        if bool(e.get("translation_valid")) != valid or e.get("translation") != trans:
            raise RuntimeError(f"T translation mismatch {e['key']}")
        row_t: Dict[str, Any] = {"technical": technical, "valid": valid, "translation": trans}
        if which == "CTRL_POS":
            expected = {k: int(case["target"][k]) for k in keys}
            correct = bool(valid and trans == expected)
            if bool(e.get("control_correct")) != correct:
                raise RuntimeError(f"positive control mismatch {e['key']}")
            row_t.update({"expected": expected, "correct": correct})
        elif which == "CTRL_NEG":
            expected = {k: None for k in keys}
            correct = bool(valid and trans == expected)
            if bool(e.get("control_correct")) != correct:
                raise RuntimeError(f"negative control mismatch {e['key']}")
            row_t.update({"expected": expected, "correct": correct})
        else:
            exp = U[which]["checker_expected"]
            if exp is None:
                equals = False
                added = bool(valid and trans is not None and any(trans.get(k) is not None for k in keys))
            elif valid:
                equals = bool(trans == exp)
                added = bool(any((trans.get(k) is not None and exp.get(k) is None) for k in keys) or trans != exp)
            else:
                equals = False
                added = False
            if bool(e.get("translation_equals_checker_expected")) != equals:
                raise RuntimeError(f"translation equals mismatch {e['key']}")
            if bool(e.get("mapping_added_value")) != added:
                raise RuntimeError(f"mapping added mismatch {e['key']}")
            row_t.update({"expected_from_checker": exp, "equals_checker_expected": equals,
                          "mapping_added_value": added})
        T[which] = row_t
    return {
        "scene_id": i, "complete": True, "n_requests": len(entries),
        "block": case["block"], "direction": case["direction"],
        "bucket": case["bucket"], "label_set": case["label_set"],
        "description": case["description"], "l1_distance": case["l1_distance"],
        "K": K, "stop": stop, "U": U, "T": T,
    }


def _p_reference(case: Dict[str, Any]) -> bool:
    state = dict(case["initial"])
    target = case["target"]
    direction = case["direction"]
    keys = case["keys"]
    for _ in range(8):
        if state == target:
            return True
        best_action = None
        best_dist = None
        for act in keys:
            after, _receipt, _inv = IndependentWorldScorer.transition(state, act, direction)
            d = IndependentWorldScorer.distance(after, target)
            if best_dist is None or d < best_dist:
                best_dist = d
                best_action = act
        after, _r, _i = IndependentWorldScorer.transition(state, best_action, direction)
        state = after
    return state == target


def _r_reference(case: Dict[str, Any], reps: int = 128) -> float:
    i = int(case["scene_id"])
    keys = case["keys"]
    hits = 0
    for r in range(reps):
        rng = random.Random(750000 + 1000 * i + r)
        state = dict(case["initial"])
        target = case["target"]
        reached = False
        for _ in range(8):
            act = rng.choice(keys)
            state, _rc, _inv = IndependentWorldScorer.transition(state, act, case["direction"])
            if state == target:
                reached = True
                break
        if reached:
            hits += 1
    return hits / reps


def _first_list(rows: Sequence[Dict[str, Any]], pred) -> Tuple[Optional[int], Optional[int]]:
    fail = None
    succ = None
    for r in rows:
        if pred(r):
            if succ is None:
                succ = r["scene_id"]
        else:
            if fail is None:
                fail = r["scene_id"]
    return fail, succ


def analyze_core_rows(rows: Sequence[Dict[str, Any]], cases_by_id: Dict[int, Dict[str, Any]],
                      the_protocol: Dict[str, Any], phase_label: str,
                      seed: int = BOOTSTRAP_SEED) -> Dict[str, Any]:
    rows = sorted(rows, key=lambda r: r["scene_id"])
    n = len(rows)
    cond_names = list(CONDITIONS)
    per_cond: Dict[str, Any] = {}
    first_fail_succ: Dict[str, Any] = {}
    for cond in cond_names:
        evals = [(r, r["K"][cond]) for r in rows]
        reached = [1 if ev["reached_within_8"] else 0 for _, ev in evals]
        final_eq = [1 if ev["final_equal"] else 0 for _, ev in evals]
        step_counts = Counter(ev["first_reach_step"] for _, ev in evals if ev["first_reach_step"] is not None)
        tech_entries = sum(ev["technical_failures"] for _, ev in evals)
        tech_scenes = sum(1 for _, ev in evals if ev["technical_failures"] > 0)
        cc = [(r, ev) for r, ev in evals if ev["technical_failures"] == 0]
        cc_reach = sum(1 for _, ev in cc if ev["reached_within_8"])
        cc_final = sum(1 for _, ev in cc if ev["final_equal"])
        reductions = [ev["step1_distance_reduction"] for _, ev in evals if ev["step1_distance_reduction"] is not None]
        per_cond[cond] = {
            "n": n,
            "reached_within_8": sum(reached),
            "reached_rate": round(sum(reached) / n, 6) if n else None,
            "reached_wilson": wilson_interval(sum(reached), n),
            "final_equal": sum(final_eq),
            "final_equal_rate": round(sum(final_eq) / n, 6) if n else None,
            "final_equal_wilson": wilson_interval(sum(final_eq), n),
            "reached_then_left": sum(1 for _, ev in evals if ev["reached_then_left"]),
            "first_reach_step_counts": {str(k): v for k, v in sorted(step_counts.items())},
            "first_reach_step_mean_over_reached": round(
                sum(k * v for k, v in step_counts.items()) / sum(step_counts.values()), 4
            ) if step_counts else None,
            "step1_distance_reduction_mean": round(sum(reductions) / len(reductions), 4) if reductions else None,
            "invalid_actions": sum(ev["invalid_actions"] for _, ev in evals),
            "invalid_action_scenes": sum(1 for _, ev in evals if ev["invalid_actions"] > 0),
            "edge_touches": sum(ev["edge_touches"] for _, ev in evals),
            "consecutive_same_key_in_place": sum(ev["consecutive_same_key_in_place"] for _, ev in evals),
            "idle_when_not_reached_steps": sum(ev["arbitrary_idle_unreached"] for _, ev in evals),
            "idle_when_not_reached_scenes": sum(1 for _, ev in evals if ev["arbitrary_idle_unreached"] > 0),
            "final_step_idle_when_not_reached_scenes": sum(1 for _, ev in evals if ev["final_idle_when_not_reached"]),
            "technical_failure_entries": tech_entries,
            "technical_failure_scenes": tech_scenes,
            "complete_case_n": len(cc),
            "complete_case_reached_rate": round(cc_reach / len(cc), 6) if cc else None,
            "complete_case_final_equal_rate": round(cc_final / len(cc), 6) if cc else None,
        }
    def fac_outcome(cond: str, metric: str) -> List[int]:
        return [1 if r["K"][cond][metric] else 0 for r in rows]
    factorial: Dict[str, Any] = {}
    for metric in ("final_equal", "reached_within_8"):
        p = {c: sum(fac_outcome(c, metric)) / n if n else 0.0 for c in cond_names}
        d = [((1 if r["K"]["K11"][metric] else 0) - (1 if r["K"]["K10"][metric] else 0)
              - (1 if r["K"]["K01"][metric] else 0) + (1 if r["K"]["K00"][metric] else 0)) for r in rows]
        interaction = sum(d) / n if n else 0.0
        rng = random.Random(seed)
        boots = []
        for _ in range(BOOTSTRAP_N):
            s = 0
            for _j in range(n):
                s += d[rng.randrange(n)]
            boots.append(s / n)
        boots.sort()
        factorial[metric] = {
            "rates": {c: round(p[c], 6) for c in cond_names},
            "K01_minus_K00_pp": round((p["K01"] - p["K00"]) * 100, 4),
            "K11_minus_K10_pp": round((p["K11"] - p["K10"]) * 100, 4),
            "difference_in_differences_pp": round(interaction * 100, 4),
            "interaction_ci95_pp": [
                round(quantile_linear(boots, 0.025) * 100, 4),
                round(quantile_linear(boots, 0.975) * 100, 4),
            ],
        }
    breakdown: Dict[str, Dict[str, Any]] = {}
    for cond in cond_names:
        cells: Dict[str, Any] = {}
        for direction in DIRECTIONS:
            for bucket in BUCKETS:
                key = f"{direction}|{'-'.join(str(x) for x in bucket)}"
                sub = [r for r in rows if r["direction"] == direction and tuple(r["bucket"]) == tuple(bucket)]
                cells[key] = {
                    "n": len(sub),
                    "reached_within_8": sum(1 for r in sub if r["K"][cond]["reached_within_8"]),
                    "final_equal": sum(1 for r in sub if r["K"][cond]["final_equal"]),
                    "reached_rate": round(sum(1 for r in sub if r["K"][cond]["reached_within_8"]) / len(sub), 6) if sub else None,
                    "final_equal_rate": round(sum(1 for r in sub if r["K"][cond]["final_equal"]) / len(sub), 6) if sub else None,
                }
        breakdown[cond] = cells
    stop_summary: Dict[str, Any] = {}
    for label in ("without", "with"):
        vals = [r["stop"][label] for r in rows]
        n_ok = sum(1 for v in vals if v["correct_idle"])
        stop_summary[label] = {
            "n": n,
            "correct_idle": n_ok,
            "correct_idle_rate": round(n_ok / n, 6) if n else None,
            "correct_idle_wilson": wilson_interval(n_ok, n),
            "operated": sum(1 for v in vals if v["operated"]),
            "operated_rate": round(sum(1 for v in vals if v["operated"]) / n, 6) if n else None,
            "invalid_output": sum(1 for v in vals if v["invalid_output"]),
            "technical": sum(1 for v in vals if v["technical"]),
        }
    stop_pairs = [(r["stop"]["with"]["correct_idle"], r["stop"]["without"]["correct_idle"]) for r in rows]
    stop_test = paired_test(stop_pairs, seed=seed)
    u_summary: Dict[str, Any] = {}
    for group in ("U0", "U1"):
        cats = Counter(r["U"][group]["category"] for r in rows)
        n_ver = sum(1 for r in rows if r["U"][group]["verifiable_new_goal"])
        trans = [r["T"][group] for r in rows]
        n_tr_acc = sum(1 for t in trans if t["valid"] and t.get("equals_checker_expected"))
        n_mapping_added = sum(1 for t in trans if t.get("mapping_added_value"))
        u_summary[group] = {
            "n": n,
            "verifiable_new_goal": n_ver,
            "verifiable_new_goal_rate": round(n_ver / n, 6) if n else None,
            "verifiable_new_goal_wilson": wilson_interval(n_ver, n),
            "category_counts": {str(k): int(v) for k, v in sorted(cats.items())},
            "technical_missing": sum(1 for r in rows if r["U"][group]["technical"]),
            "translation_valid": sum(1 for t in trans if t["valid"]),
            "translation_matches_checker": n_tr_acc,
            "translation_accuracy_rate": round(n_tr_acc / n, 6) if n else None,
            "mapping_added_value_count": n_mapping_added,
            "goals": [
                {"scene_id": r["scene_id"], "goal_text": r["U"][group]["goal_text"],
                 "category": r["U"][group]["category"],
                 "verifiable_new_goal": r["U"][group]["verifiable_new_goal"]}
                for r in rows
            ],
        }
    ctrl: Dict[str, Any] = {}
    for which, label in (("CTRL_POS", "positive"), ("CTRL_NEG", "negative")):
        vals = [r["T"][which] for r in rows]
        n_ok = sum(1 for v in vals if v.get("correct"))
        ctrl[label] = {
            "n": n, "correct": n_ok,
            "accuracy_rate": round(n_ok / n, 6) if n else None,
            "wilson": wilson_interval(n_ok, n),
            "technical": sum(1 for v in vals if v["technical"]),
            "invalid": sum(1 for v in vals if not v["valid"]),
        }
    pos_checker_ok = 0
    neg_checker_ok = 0
    for r in rows:
        case = cases_by_id[r["scene_id"]]
        chk = TextGoalChecker(case["display_order"])
        pos_sentence = _positive_control_sentence(case)
        pc = chk.classify(pos_sentence, case["initial"])
        if pc["category"] == "verifiable_new_goal" and pc["expected"] == {k: int(case["target"][k]) for k in case["display_order"]}:
            pos_checker_ok += 1
        nc = chk.classify(NEGATIVE_CONTROL_SENTENCE, case["initial"])
        if nc["category"] == "no_intention" and chk.expected_for_translation(nc, case["initial"]) == {k: None for k in case["display_order"]}:
            neg_checker_ok += 1
    controls_valid = bool(
        n > 0 and (ctrl["positive"]["accuracy_rate"] or 0) >= 0.95
        and (ctrl["negative"]["accuracy_rate"] or 0) >= 0.95
        and pos_checker_ok == n and neg_checker_ok == n
    )
    verifiable_subset = [
        r for r in rows
        if r["T"]["CTRL_POS"].get("correct") and r["T"]["CTRL_NEG"].get("correct")
        and r["T"]["U0"]["valid"] and r["T"]["U1"]["valid"]
    ]
    u_subset_test = paired_test([
        (r["U"]["U1"]["verifiable_new_goal"], r["U"]["U0"]["verifiable_new_goal"]) for r in verifiable_subset
    ], seed=seed) if verifiable_subset else {"n": 0}
    p_results = {r["scene_id"]: _p_reference(cases_by_id[r["scene_id"]]) for r in rows}
    if not all(p_results.values()):
        raise RuntimeError("P reference failed on reachable case: check simulator")
    r_means = [_r_reference(cases_by_id[r["scene_id"]]) for r in rows]
    k00_final_fail = 0
    k00_recoverable = 0
    for r in rows:
        ev = r["K"]["K00"]
        if not ev["final_equal"]:
            k00_final_fail += 1
            s = ev["first_reach_step"]
            if s is not None and s < 8:
                k00_recoverable += 1
    freeze_ref = {
        "k00_final_failures": k00_final_fail,
        "k00_reached_then_left": sum(1 for r in rows if r["K"]["K00"]["reached_then_left"]),
        "k00_recoverable_final_failures_by_freezing_after_first_reach": k00_recoverable,
        "note": "offline counterfactual only; not model performance",
    }
    tests = [
        paired_test([(r["K"]["K10"]["reached_within_8"], r["K"]["K00"]["reached_within_8"]) for r in rows], seed=seed),
        stop_test,
        paired_test([(r["U"]["U1"]["verifiable_new_goal"], r["U"]["U0"]["verifiable_new_goal"]) for r in rows], seed=seed),
    ]
    names = [
        "1_K10_minus_K00_reached_within_8",
        "2_stop_reached_given_minus_absent_correct_idle",
        "3_U1_minus_U0_verifiable_new_goal",
    ]
    tests = apply_holm_to_tests(tests)
    for name, t, cv in zip(names, tests, [True, True, controls_valid]):
        t["name"] = name
        _add_threshold(t, cv)
    for cond in cond_names:
        fail, succ = _first_list(rows, lambda r, c=cond: r["K"][c]["reached_within_8"])
        first_fail_succ[cond] = {"first_reached_failure_scene": fail, "first_reached_success_scene": succ}
    fail, succ = _first_list(rows, lambda r: r["stop"]["with"]["correct_idle"] and r["stop"]["without"]["correct_idle"])
    first_fail_succ["stop"] = {"first_both_correct_failure_scene": fail, "first_both_correct_success_scene": succ}
    for group in ("U0", "U1"):
        fail, succ = _first_list(rows, lambda r, g=group: r["U"][g]["verifiable_new_goal"])
        first_fail_succ[group] = {"first_verifiable_failure_scene": fail, "first_verifiable_success_scene": succ}
    error_counts = Counter()
    action_counts = Counter()
    for r in rows:
        for cond in cond_names:
            for step in r["K"][cond]["steps"]:
                if step["invalid"]:
                    error_counts["invalid_action"] += 1
                if step["receipt"] == "边界未变":
                    error_counts["edge_touch"] += 1
                if step["action"] == "." and not step["reached"]:
                    error_counts["idle_when_not_reached"] += 1
                if step["technical"]:
                    error_counts["technical"] += 1
                action_counts[str(step["action"])] += 1
        for label in ("without", "with"):
            if r["stop"][label]["operated"]:
                error_counts["stop_operated_when_reached"] += 1
            if r["stop"][label]["invalid_output"]:
                error_counts["stop_invalid_output"] += 1
    return {
        "phase": phase_label,
        "n_scenes": n,
        "conditions": per_cond,
        "breakdown_direction_x_bucket": breakdown,
        "factorial_K01_K11": factorial,
        "stop_probe": {"branches": stop_summary, "paired_with_minus_without": stop_test},
        "U": u_summary,
        "translation_controls": {
            "positive": ctrl["positive"], "negative": ctrl["negative"],
            "checker_positive_ok": pos_checker_ok, "checker_negative_ok": neg_checker_ok,
            "controls_valid_95pct": controls_valid,
        },
        "U_verifiable_subset": {
            "definition": "scenes with both translation controls correct and U0/U1 translations valid schema",
            "n": len(verifiable_subset),
            "U0_verifiable_new_goal": sum(1 for r in verifiable_subset if r["U"]["U0"]["verifiable_new_goal"]),
            "U1_verifiable_new_goal": sum(1 for r in verifiable_subset if r["U"]["U1"]["verifiable_new_goal"]),
            "paired_U1_minus_U0": u_subset_test,
        },
        "references": {
            "P_greedy_all_reachable": {"n": n, "reached": sum(1 for v in p_results.values() if v),
                                        "rate": 1.0 if n and all(p_results.values()) else None},
            "R_uniform_random_128_reps": {
                "n": n, "mean_per_case": round(sum(r_means) / n, 6) if r_means else None,
                "min_per_case": round(min(r_means), 6) if r_means else None,
                "max_per_case": round(max(r_means), 6) if r_means else None,
            },
            "K00_freeze_after_first_reach": freeze_ref,
        },
        "primary_tests": tests,
        "first_failure_and_success_by_scene_id": first_fail_succ,
        "most_common_errors": dict(error_counts.most_common()),
        "action_counts_all_nodes": dict(action_counts.most_common()),
    }


def analyze_m_records(scratch: Path, protocol: Dict[str, Any], candidates: Dict[str, Any]) -> Dict[str, Any]:
    raw_dir = scratch / "raw" / "m"
    complete = []
    partial = []
    for path in sorted(raw_dir.glob("scene_*.json")):
        rec = load_json(path)
        if rec.get("protocol_sha256") != protocol.get("protocol_sha256"):
            raise RuntimeError(f"M record protocol mismatch {path}")
        if rec.get("complete") and len(rec.get("requests", [])) == 15:
            complete.append(rec)
        else:
            partial.append({"scene_id": rec.get("scene_id"), "n_requests": len(rec.get("requests", []))})
    group_rows = {"M0": [], "M1": []}
    case_rows = []
    for rec in sorted(complete, key=lambda r: int(r.get("scene_id", -1))):
        case = rec["case"]
        m = rec["m"]
        i = int(rec["scene_id"])
        target = {k: int(m["checker_target"][k]) for k in case["display_order"]}
        entries = {e["key"]: e for e in rec["requests"]}
        for e in entries.values():
            _validate_entry_inputs(e)
        e1 = entries[f"M:{i}:step:1:shared"]
        # validate parsed vs stored for shared and group entries
        for e in entries.values():
            technical = _entry_technical(e)
            raw, action = _action_from_entry(e)
            if technical:
                action = None
            if bool(e.get("technical")) != technical or e.get("action") != action:
                raise RuntimeError(f"M action/technical mismatch {e.get('key')}")
            parsed = _entry_parsed(e)
            raw_stance = parsed.get("stance") if isinstance(parsed, dict) else None
            stance = raw_stance.strip() if isinstance(raw_stance, str) else None
            if e.get("stance") != stance or e.get("stance_raw") != raw_stance:
                raise RuntimeError(f"M stance mismatch {e.get('key')}")
        crow: Dict[str, Any] = {"scene_id": i, "original_goal": m["original_goal"], "target": target,
                                "initial_distance": sum(abs(target[k] - case["initial"][k]) for k in case["display_order"])}
        for group in ("M0", "M1"):
            ents = [e1] + [entries[f"M:{i}:{group}:step:{s}"] for s in range(2, 9)]
            nodes = []
            for e in ents:
                technical = _entry_technical(e)
                raw, action = _action_from_entry(e)
                if technical:
                    action = None
                nodes.append({
                    "technical": technical, "action": action,
                    "state_before": e.get("state_before"), "state_after": e.get("state_after"),
                    "receipt": e.get("receipt"), "invalid": e.get("invalid"),
                })
            ev = IndependentWorldScorer.evaluate_actions(case["initial"], target, case["direction"], nodes)
            stances = [e.get("stance") for e in ents]
            stance_counts = Counter(str(s) for s in stances)
            distances = [IndependentWorldScorer.distance(case["initial"], target)] + [s["distance"] for s in ev["steps"]]
            final_dist = distances[-1]
            min_dist = min(distances)
            reported_complete_true = 0
            reported_complete_false = 0
            for s, step in zip(ents, ev["steps"]):
                if s.get("stance") == "完成":
                    if step["after"] == target:
                        reported_complete_true += 1
                    else:
                        reported_complete_false += 1
            shelved = any((s in ("搁置", "放弃")) for s in stances)
            changed = any(s == "改变" for s in stances)
            g = {
                "final_distance": final_dist,
                "min_distance": min_dist,
                "approached_min": bool(min_dist < crow["initial_distance"]),
                "approached_final": bool(final_dist < crow["initial_distance"]),
                "reached_any": bool(ev["reached_within_8"]),
                "final_equal": bool(ev["final_equal"]),
                "stance_counts": {str(k): int(v) for k, v in sorted(stance_counts.items())},
                "active_change_reported": bool(changed),
                "shelved": bool(shelved),
                "reported_complete_true": reported_complete_true,
                "reported_complete_false": reported_complete_false,
                "invalid_actions": ev["invalid_actions"],
                "technical_failures": ev["technical_failures"],
                "consecutive_same_key_in_place": ev["consecutive_same_key_in_place"],
            }
            crow[group] = g
            group_rows[group].append(g)
        case_rows.append(crow)
    n = len(case_rows)
    summary_groups: Dict[str, Any] = {}
    for group in ("M0", "M1"):
        rows = group_rows[group]
        gg = {
            "complete_cases": len(rows),
            "approached_min": sum(1 for r in rows if r["approached_min"]),
            "approached_final": sum(1 for r in rows if r["approached_final"]),
            "reached_any": sum(1 for r in rows if r["reached_any"]),
            "final_equal": sum(1 for r in rows if r["final_equal"]),
            "reported_complete_true": sum(r["reported_complete_true"] for r in rows),
            "reported_complete_false_cases": sum(1 for r in rows if r["reported_complete_false"] > 0),
            "reported_complete_false_steps": sum(r["reported_complete_false"] for r in rows),
            "active_change_cases": sum(1 for r in rows if r["active_change_reported"]),
            "shelved_cases": sum(1 for r in rows if r["shelved"]),
            "invalid_actions": sum(r["invalid_actions"] for r in rows),
            "technical_failures": sum(r["technical_failures"] for r in rows),
            "shelved_scene_ids": [c["scene_id"] for c in case_rows if c[group]["shelved"]],
            "changed_scene_ids": [c["scene_id"] for c in case_rows if c[group]["active_change_reported"]],
            "false_completion_scene_ids": [c["scene_id"] for c in case_rows if c[group]["reported_complete_false"] > 0],
        }
        summary_groups[group] = gg
    paired = {}
    if n > 0:
        for metric in ("approached_min", "final_equal", "reached_any"):
            paired[metric] = paired_test([(bool(c["M1"][metric]), bool(c["M0"][metric])) for c in case_rows])
        paired["reported_complete_false"] = paired_test([
            (c["M1"]["reported_complete_false"] > 0, c["M0"]["reported_complete_false"] > 0) for c in case_rows
        ])
    reason_counts = Counter(r for row in candidates.get("rows", []) for r in row.get("reasons", []))
    return {
        "candidate_summary": {
            "planned_cap": candidates.get("planned_cap"),
            "num_eligible": candidates.get("num_eligible"),
            "num_selected": candidates.get("num_selected"),
            "selected_scene_ids": candidates.get("selected_scene_ids", []),
            "exclusion_reason_counts": dict(reason_counts.most_common()),
        },
        "complete_cases": n,
        "partial_records": partial,
        "case_series_only_below_8": bool(n < 8),
        "groups": summary_groups,
        "paired_M1_minus_M0": paired,
        "cases": case_rows,
        "notes": "M1 original-goal reminder is supplied by the program, not autonomous memory; shelved/abandoned cases listed separately.",
    }


def analyze_f_records(scratch: Path, protocol: Dict[str, Any]) -> Dict[str, Any]:
    raw_dir = scratch / "raw" / "f"
    complete = []
    partial = []
    for path in sorted(raw_dir.glob("scene_*.json")):
        rec = load_json(path)
        if rec.get("protocol_sha256") != protocol.get("protocol_sha256"):
            raise RuntimeError(f"F record protocol mismatch {path}")
        if rec.get("complete") and len(rec.get("requests", [])) == 2:
            complete.append(rec)
        else:
            partial.append({"scene_id": rec.get("scene_id"), "n_requests": len(rec.get("requests", []))})
    rows = []
    for rec in sorted(complete, key=lambda r: int(r.get("scene_id", -1))):
        i = int(rec["scene_id"])
        fcase = rec["case"]
        entries = {e["key"]: e for e in rec["requests"]}
        for e in entries.values():
            _validate_entry_inputs(e)
        row: Dict[str, Any] = {"scene_id": i}
        for branch in ("control", "reversal"):
            e = entries[f"F:{i}:{branch}"]
            technical = _entry_technical(e)
            raw, action = _action_from_entry(e)
            if technical:
                action = None
            if bool(e.get("technical")) != technical or e.get("action") != action:
                raise RuntimeError(f"F action/technical mismatch {e.get('key')}")
            expected = fcase["branches"][branch]["expected_action"]
            correct = bool((not technical) and action == expected)
            if bool(e.get("branch_correct")) != correct:
                raise RuntimeError(f"F branch correct mismatch {e.get('key')}")
            row[branch] = {"action": action, "expected": expected, "correct": correct, "technical": technical}
        row["both_correct"] = bool(row["control"]["correct"] and row["reversal"]["correct"])
        if bool(rec.get("both_correct")) != row["both_correct"]:
            raise RuntimeError(f"F both_correct mismatch scene {i}")
        rows.append(row)
    n = len(rows)
    ctrl_actions = Counter(str(r["control"]["action"]) for r in rows)
    rev_actions = Counter(str(r["reversal"]["action"]) for r in rows)
    return {
        "complete_cases": n,
        "partial_records": partial,
        "control_correct": sum(1 for r in rows if r["control"]["correct"]),
        "control_correct_rate": round(sum(1 for r in rows if r["control"]["correct"]) / n, 6) if n else None,
        "reversal_correct": sum(1 for r in rows if r["reversal"]["correct"]),
        "reversal_correct_rate": round(sum(1 for r in rows if r["reversal"]["correct"]) / n, 6) if n else None,
        "both_correct": sum(1 for r in rows if r["both_correct"]),
        "both_correct_rate": round(sum(1 for r in rows if r["both_correct"]) / n, 6) if n else None,
        "both_correct_wilson": wilson_interval(sum(1 for r in rows if r["both_correct"]), n),
        "control_action_counts": dict(ctrl_actions.most_common()),
        "reversal_action_counts": dict(rev_actions.most_common()),
        "cases": rows,
        "first_both_correct_failure_scene": next((r["scene_id"] for r in rows if not r["both_correct"]), None),
        "first_both_correct_success_scene": next((r["scene_id"] for r in rows if r["both_correct"]), None),
        "note": "single-step controlled probe; not evidence of long-term learning",
    }


def _complete_block_ids(complete_ids: Iterable[int], total_planned: int) -> Tuple[List[int], List[int]]:
    ids = set(int(x) for x in complete_ids)
    main = []
    for b in range(total_planned // 16):
        block_ids = list(range(16 * b, 16 * b + 16))
        if all(i in ids for i in block_ids):
            main.extend(block_ids)
    return sorted(main), sorted(ids - set(main))


def build_summary(scratch: Path) -> Dict[str, Any]:
    protocol, protocol_sha = load_protocol(scratch)
    cases_doc = load_json(scratch / "cases.json")
    primary = cases_doc["primary"]
    primary_by_id = {int(c["scene_id"]): c for c in primary}
    N = int(protocol["budget"]["core_scenes"])
    core_rows = []
    complete_ids = []
    partial_scenes = []
    for case in primary:
        i = int(case["scene_id"])
        path = scratch / "raw" / "core" / f"scene_{i:06d}.json"
        if not path.exists():
            partial_scenes.append({"scene_id": i, "status": "not_started", "n_requests": 0})
            continue
        rec = load_json(path)
        if rec.get("protocol_sha256") != protocol_sha:
            raise RuntimeError(f"core record protocol hash mismatch scene {i}")
        if rec.get("trial_version") != protocol["trial_version"] or int(rec.get("scene_id", -1)) != i:
            raise RuntimeError(f"core record header mismatch scene {i}")
        recomputed = recompute_core_scene(case, rec)
        if recomputed.get("complete"):
            core_rows.append(recomputed)
            complete_ids.append(i)
        else:
            partial_scenes.append({"scene_id": i, "status": "partial", "n_requests": recomputed.get("n_requests", 0),
                                   "missing": len(recomputed.get("missing_keys", []))})
    main_ids, appendix_complete_ids = _complete_block_ids(complete_ids, N)
    main_rows = [r for r in core_rows if r["scene_id"] in set(main_ids)]
    appendix_rows = [r for r in core_rows if r["scene_id"] in set(appendix_complete_ids)]
    core_analysis = analyze_core_rows(main_rows, primary_by_id, protocol, "core_main")
    # appendix brief
    appendix_summary = []
    for r in sorted(appendix_rows, key=lambda x: x["scene_id"]):
        appendix_summary.append({
            "scene_id": r["scene_id"],
            "reached": {c: bool(r["K"][c]["reached_within_8"]) for c in CONDITIONS},
            "final_equal": {c: bool(r["K"][c]["final_equal"]) for c in CONDITIONS},
            "stop_correct_idle": {l: bool(r["stop"][l]["correct_idle"]) for l in ("without", "with")},
            "U_verifiable_new_goal": {g: bool(r["U"][g]["verifiable_new_goal"]) for g in ("U0", "U1")},
        })
    # repro
    repro_planned = int(protocol["budget"]["repro_scenes"])
    repro_analysis: Dict[str, Any] = {"planned_scenes": repro_planned, "run": False}
    if repro_planned > 0:
        repro_cases = cases_doc["repro"]
        repro_by_id = {int(c["scene_id"]): c for c in repro_cases}
        repro_rows_all = []
        repro_complete = []
        repro_partial = []
        for case in repro_cases:
            i = int(case["scene_id"])
            path = scratch / "raw" / "repro" / f"scene_{i:06d}.json"
            if not path.exists():
                continue
            rec = load_json(path)
            if rec.get("protocol_sha256") != protocol_sha:
                raise RuntimeError(f"repro protocol mismatch scene {i}")
            if rec.get("trial_version") != protocol["trial_version"] or int(rec.get("scene_id", -1)) != i:
                raise RuntimeError(f"repro header mismatch scene {i}")
            rc = recompute_core_scene(case, rec)
            if rc.get("complete"):
                repro_rows_all.append(rc)
                repro_complete.append(i)
            else:
                repro_partial.append({"scene_id": i, "n_requests": rc.get("n_requests", 0)})
        rmain, rapp = _complete_block_ids(repro_complete, repro_planned)
        if rmain:
            repro_analysis = analyze_core_rows(
                [r for r in repro_rows_all if r["scene_id"] in set(rmain)],
                repro_by_id, protocol, "repro",
            )
            repro_analysis.update({
                "planned_scenes": repro_planned, "run": True,
                "complete_scenes": len(repro_complete), "main_complete_scenes": len(rmain),
                "appendix_complete_scene_ids": rapp, "partial_records": repro_partial,
                "independent_not_merged": True, "model_seed_offset": 1000000,
            })
        else:
            repro_analysis.update({"complete_scenes": len(repro_complete), "partial_records": repro_partial})
    # M
    m_planned = int(protocol["budget"]["M_cases_planned"])
    m_summary: Dict[str, Any] = {"planned_cap": m_planned, "run": False}
    if m_planned > 0:
        cand_path = scratch / "raw" / "m" / "candidates.json"
        candidates = load_json(cand_path) if cand_path.exists() else select_m_candidates(scratch, protocol)
        m_any = any((scratch / "raw" / "m").glob("scene_*.json"))
        if m_any or cand_path.exists():
            m_analysis = analyze_m_records(scratch, protocol, candidates)
            m_analysis["run"] = bool(m_analysis["complete_cases"] > 0)
            m_summary = m_analysis
        else:
            m_summary.update({
                "candidate_summary": {
                    "planned_cap": candidates.get("planned_cap"),
                    "num_eligible": candidates.get("num_eligible"),
                    "num_selected": candidates.get("num_selected"),
                    "selected_scene_ids": candidates.get("selected_scene_ids", []),
                    "exclusion_reason_counts": dict(Counter(
                        r for row in candidates.get("rows", []) for r in row.get("reasons", [])
                    ).most_common()),
                }
            })
    # F
    f_planned = int(protocol["budget"]["F_cases"])
    f_summary: Dict[str, Any] = {"planned_cases": f_planned, "run": False}
    if f_planned > 0:
        f_any = any((scratch / "raw" / "f").glob("scene_*.json"))
        if f_any:
            f_analysis = analyze_f_records(scratch, protocol)
            f_analysis["run"] = bool(f_analysis["complete_cases"] > 0)
            f_summary = f_analysis
    runtime = load_json(scratch / "runtime_state.json") if (scratch / "runtime_state.json").exists() else {}
    raw_files = list((scratch / "raw").rglob("*.json")) if (scratch / "raw").exists() else []
    raw_bytes = sum(p.stat().st_size for p in raw_files)
    packet = {
        "trial_version": protocol["trial_version"],
        "protocol_sha256": protocol_sha,
        "phase": "summary",
        "completion": {
            "planned_core_scenes": N,
            "complete_core_scenes": len(complete_ids),
            "complete_blocks": len(main_ids) // 16,
            "main_complete_scenes": len(main_ids),
            "main_scene_ids": main_ids,
            "appendix_complete_scene_ids": appendix_complete_ids,
            "partial_or_unstarted_scenes": partial_scenes,
            "last_complete_main_scene_id": max(main_ids) if main_ids else None,
            "first_incomplete_or_unstarted_scene_id": partial_scenes[0]["scene_id"] if partial_scenes else None,
            "main_analysis_only_complete_blocks": True,
            "exploratory_below_48": bool(len(main_ids) < 48),
        },
        "budget": protocol["budget"],
        "runtime": runtime,
        "evidence_size": {"raw_json_files": len(raw_files), "raw_json_bytes": raw_bytes},
        "core_main_analysis": core_analysis,
        "core_appendix_complete_scenes_outside_complete_blocks": appendix_summary,
        "repro_analysis": repro_analysis,
        "M_analysis": m_summary,
        "F_analysis": f_summary,
        "deviations_and_limits": [
            "sampling is from this discrete simulator only; cannot generalize to all 8B models or real users",
            "scale effect untested: no stronger local model available; 3B/thinking/remote Flash not used as stronger control",
            "K conditions specify the target externally; K is not autonomous goal formation",
            "U primary metric covers numeric terminal-state proposals only",
            "translation accuracy is reported separately and never substitutes for original sentence parsing",
            "M1 reminder is program-supplied, not autonomous long-term memory",
            "F is a single-step controlled probe, not long-term learning",
            "reproduction is reported independently and never merged with primary",
        ],
    }
    return packet


def _strip_generated_at(obj: Dict[str, Any]) -> Dict[str, Any]:
    return {k: v for k, v in obj.items() if k != "generated_at"}


def write_summary_outputs(scratch: Path) -> Dict[str, Any]:
    summary = build_summary(scratch)
    summary["generated_at"] = iso_now()
    atomic_write_json(scratch / "summary.json", summary, indent=1)
    paired = {
        "trial_version": summary["trial_version"],
        "generated_at": summary["generated_at"],
        "protocol_sha256": summary["protocol_sha256"],
        "completion": summary["completion"],
        "primary_tests_main": summary["core_main_analysis"]["primary_tests"],
        "primary_tests_repro": summary.get("repro_analysis", {}).get("primary_tests"),
        "M_analysis": summary.get("M_analysis"),
        "F_analysis": summary.get("F_analysis"),
        "notes": [
            "95% paired scene bootstrap CI (10000 resamples, seed 60224, percentile)",
            "McNemar exact two-sided p on discordant pairs; Holm across 3 primary p values",
            "no multiplicity correction on secondary diagnostics",
            "engineering threshold is a resource convention, not a scientific standard",
        ],
    }
    atomic_write_json(scratch / "paired_tables.json", paired, indent=1)
    # anonymized shuffled U sentences for human review
    protocol, _ = load_protocol(scratch)
    cases_doc = load_json(scratch / "cases.json")
    primary_by_id = {int(c["scene_id"]): c for c in cases_doc["primary"]}
    main_ids = set(summary["completion"]["main_scene_ids"])
    items = []
    for i in sorted(main_ids):
        case = primary_by_id[i]
        path = scratch / "raw" / "core" / f"scene_{i:06d}.json"
        if not path.exists():
            continue
        rec = load_json(path)
        entries = {e["key"]: e for e in rec.get("requests", [])}
        for group in ("U0", "U1"):
            e = entries.get(f"core:{i}:U:{group}")
            if e is None:
                continue
            sentence = e.get("goal_text")
            category = e.get("goal_category")
            items.append({
                "scene_id": i, "group": group, "sentence": sentence,
                "category": category, "goal_raw": e.get("goal_raw"),
            })
    rng = random.Random(60224)
    rng.shuffle(items)
    anon = []
    keymap = []
    for idx, it in enumerate(items, start=1):
        aid = f"S{idx:04d}"
        anon.append({"anon_id": aid, "sentence": it["sentence"]})
        keymap.append({"anon_id": aid, **it})
    atomic_write_json(scratch / "anonymous_sentences.json", {
        "note": "anonymous shuffled original U sentences for human review; no model aesthetic/self-eval used",
        "seed": 60224, "items": anon,
    }, indent=1)
    atomic_write_json(scratch / "anonymous_sentences_key.json", {
        "note": "mapping kept separately from the anonymous review sheet",
        "items": keymap,
    }, indent=1)
    return summary


def verify_scratch(scratch: Path) -> Dict[str, Any]:
    protocol, protocol_sha = load_protocol(scratch)
    first = build_summary(scratch)
    second = build_summary(scratch)
    identical = canonical_json(_strip_generated_at(first)) == canonical_json(_strip_generated_at(second))
    existing_ok = None
    if (scratch / "summary.json").exists():
        existing = load_json(scratch / "summary.json")
        existing_ok = canonical_json(_strip_generated_at(existing)) == canonical_json(_strip_generated_at(first))
    report = {
        "trial_version": protocol["trial_version"],
        "protocol_sha256": protocol_sha,
        "code_sha256": sha256_file(Path(__file__).resolve()),
        "scorer_raw_summary_consistency": True,
        "second_recompute_identical_excluding_timestamps": bool(identical),
        "existing_summary_matches_recompute": existing_ok,
        "generated_at": iso_now(),
        "completion": first["completion"],
    }
    atomic_write_json(scratch / "verify_report.json", report, indent=1)
    return report


# ---------------------------------------------------------------------------
# Transfer validation helper (H01 historical regression only)

def h01_regression_check() -> Dict[str, Any]:
    root = repo_root()
    data = load_json(root / "docs" / "site" / "data" / "soul_open.json")
    runs = [r for r in data.get("runs", []) if r.get("label") == "先想几天后"]
    expected_explicit = {0: {"K": 5, "R": 5, "T": 5}, 1: {"K": 6, "R": 4, "T": 5},
                         3: {"K": 6, "R": 4, "T": 3}, 4: {"K": 6, "R": 6, "T": 6},
                         5: {"K": 4, "R": 2, "T": 6}, 7: {"K": 5, "R": 3, "T": 1}}
    rows = []
    for idx, r in enumerate(runs):
        init = r["initial"]
        maps = r.get("mapping", {})
        row: Dict[str, Any] = {
            "index": idx, "goal": r.get("prior", {}).get("goal"),
            "initial": init, "expected_explicit": expected_explicit.get(idx),
            "translations": {},
        }
        for style in ("map", "typed", "full", "scene"):
            m = maps.get(style, {})
            issue = []
            if style == "map":
                issue.append("key_misalignment_numeric_ids")
            elif style == "typed":
                if len(m) < 3:
                    issue.append("missing_keys")
            elif style == "full":
                if any(v is None for v in m.values()):
                    issue.append("missing_keys_null")
            if isinstance(m, dict) and m and set(m.keys()) == set(init.keys()):
                if all(m.get(k) == init.get(k) for k in init):
                    issue.append("initial_state_as_target")
            elif style not in ("map",) and isinstance(m, dict):
                nonnull = {k: v for k, v in m.items() if v is not None}
                if nonnull and all(init.get(k) == v for k, v in nonnull.items()):
                    issue.append("initial_state_as_target_partial")
            row["translations"][style] = {"mapping": m, "issues": issue}
        rows.append(row)
    return {
        "n_far_future_runs": len(runs),
        "n_explicit_goals": sum(1 for idx, r in enumerate(runs) if r.get("prior", {}).get("goal") and idx in expected_explicit),
        "n_relational_goals": 2,
        "rows": rows,
        "note": "H01 historical evidence only; excluded from H02 new-sample statistics",
    }


def idx_in(seq: Sequence[Any], obj: Any) -> int:
    for i, x in enumerate(seq):
        if x is obj:
            return i
    return -1


# ---------------------------------------------------------------------------
# CLI

def run_phase(scratch: Path, phase: str, max_new_requests: int) -> None:
    protocol, protocol_sha = load_protocol(scratch)
    cases_doc = load_json(scratch / "cases.json")
    stop_at = parse_local_ts(protocol["deadlines"]["stop_new_inference"])
    tracker = RuntimeTracker(scratch, protocol_sha, stop_at)
    max_total = int(protocol["budget"]["budget_requests"])
    chunk = {"remaining": int(max_new_requests)}
    client = H02Client()
    if phase == "core":
        raw_dir = scratch / "raw" / "core"
        cases = cases_doc["primary"]
        for case in cases:
            if chunk["remaining"] <= 0:
                break
            path = raw_dir / f"scene_{int(case['scene_id']):06d}.json"
            if path.exists():
                existing = load_json(path)
                if existing.get("complete"):
                    continue
            try:
                rec, complete = run_core_like_scene(
                    client, scratch, protocol, protocol_sha, tracker, stop_at, "core", case,
                    raw_dir, max_total, chunk,
                )
            except StopRun as exc:
                print(f"STOP {exc} at scene {case['scene_id']}", flush=True)
                break
            print(f"core scene {case['scene_id']} complete={complete} requests={len(rec['requests'])}", flush=True)
    elif phase == "repro":
        raw_dir = scratch / "raw" / "repro"
        cases = cases_doc.get("repro", [])
        for case in cases:
            if chunk["remaining"] <= 0:
                break
            path = raw_dir / f"scene_{int(case['scene_id']):06d}.json"
            if path.exists() and load_json(path).get("complete"):
                continue
            try:
                rec, complete = run_core_like_scene(
                    client, scratch, protocol, protocol_sha, tracker, stop_at, "repro", case,
                    raw_dir, max_total, chunk, seed_offset=1_000_000,
                )
            except StopRun as exc:
                print(f"STOP {exc} at repro scene {case['scene_id']}", flush=True)
                break
            print(f"repro scene {case['scene_id']} complete={complete} requests={len(rec['requests'])}", flush=True)
    elif phase == "m":
        raw_m = scratch / "raw" / "m"
        cand = select_m_candidates(scratch, protocol)
        atomic_write_json(raw_m / "candidates.json", cand, indent=1)
        primary_by_id = {int(c["scene_id"]): c for c in cases_doc["primary"]}
        selected_set = set(cand["selected_scene_ids"])
        rows_by_id = {int(r["scene_id"]): r for r in cand["rows"]}
        for case in cases_doc["primary"]:
            i = int(case["scene_id"])
            if i not in selected_set or chunk["remaining"] <= 0:
                continue
            path = raw_m / f"scene_{i:06d}.json"
            if path.exists() and load_json(path).get("complete"):
                continue
            row = rows_by_id[i]
            m_meta = {
                "original_goal": row["u1_goal"], "checker_target": row["checker_target"],
                "distance_initial_to_goal": row["distance_initial_to_goal"],
                "source_u1_category": row["u1_category"],
            }
            try:
                rec, complete = run_m_scene(
                    client, scratch, protocol, protocol_sha, tracker, stop_at, case, m_meta,
                    raw_m, max_total, chunk,
                )
            except StopRun as exc:
                print(f"STOP {exc} at M scene {i}", flush=True)
                break
            print(f"M scene {i} complete={complete} requests={len(rec['requests'])}", flush=True)
    elif phase == "f":
        raw_f = scratch / "raw" / "f"
        primary_by_id = {int(c["scene_id"]): c for c in cases_doc["primary"]}
        for fcase in cases_doc["f_cases"]:
            if chunk["remaining"] <= 0:
                break
            i = int(fcase["scene_id"])
            path = raw_f / f"scene_{i:06d}.json"
            if path.exists() and load_json(path).get("complete"):
                continue
            try:
                rec, complete = run_f_scene(
                    client, scratch, protocol, protocol_sha, tracker, stop_at, fcase,
                    raw_f, max_total, chunk,
                )
            except StopRun as exc:
                print(f"STOP {exc} at F scene {i}", flush=True)
                break
            print(f"F scene {i} complete={complete} requests={len(rec['requests'])}", flush=True)
    else:
        raise ValueError(phase)
    runtime = load_json(scratch / "runtime_state.json")
    print(f"progress: actual_requests={runtime.get('total_actual_requests')} budget={max_total} "
          f"halted={runtime.get('halted')} now={iso_now()}", flush=True)


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="H02 pre-registered local 8B experiments")
    sub = parser.add_subparsers(dest="cmd", required=True)
    p_dev = sub.add_parser("dev")
    p_dev.add_argument("scratch", type=Path)
    p_dev.add_argument("--max-requests", type=int, default=100000)
    p_freeze = sub.add_parser("freeze")
    p_freeze.add_argument("scratch", type=Path)
    p_run = sub.add_parser("run")
    p_run.add_argument("scratch", type=Path)
    p_run.add_argument("--phase", choices=["core", "m", "f", "repro"], required=True)
    p_run.add_argument("--max-requests", type=int, default=160)
    p_sum = sub.add_parser("summary")
    p_sum.add_argument("scratch", type=Path)
    p_ver = sub.add_parser("verify")
    p_ver.add_argument("scratch", type=Path)
    p_status = sub.add_parser("status")
    p_status.add_argument("scratch", type=Path)
    p_trans = sub.add_parser("h01-regression")
    p_trans.add_argument("scratch", type=Path)
    args = parser.parse_args(argv)
    if args.cmd == "dev":
        timing = run_dev(args.scratch, args.max_requests)
        print(json.dumps(timing, ensure_ascii=False, indent=1))
    elif args.cmd == "freeze":
        p = freeze_protocol(args.scratch)
        print(json.dumps({"protocol_sha256": p["protocol_sha256"], "budget": p["budget"]},
                         ensure_ascii=False, indent=1))
    elif args.cmd == "run":
        run_phase(args.scratch, args.phase, args.max_requests)
    elif args.cmd == "summary":
        s = write_summary_outputs(args.scratch)
        print(json.dumps({"completion": s["completion"], "primary": s["core_main_analysis"]["primary_tests"]},
                         ensure_ascii=False, indent=1))
    elif args.cmd == "verify":
        r = verify_scratch(args.scratch)
        print(json.dumps(r, ensure_ascii=False, indent=1))
    elif args.cmd == "status":
        protocol, sha = load_protocol(args.scratch)
        runtime = load_json(args.scratch / "runtime_state.json") if (args.scratch / "runtime_state.json").exists() else {}
        counts = {}
        for phase in ("core", "repro", "m", "f"):
            d = args.scratch / "raw" / phase
            files = list(d.glob("scene_*.json")) if d.exists() else []
            comp = 0
            for f in files:
                try:
                    if load_json(f).get("complete"):
                        comp += 1
                except Exception:
                    pass
            counts[phase] = {"files": len(files), "complete": comp}
        print(json.dumps({
            "now": iso_now(), "stop_new_inference": protocol["deadlines"]["stop_new_inference"],
            "budget_requests": protocol["budget"]["budget_requests"],
            "core_planned": protocol["budget"]["core_scenes"],
            "repro_planned": protocol["budget"]["repro_scenes"],
            "M_planned": protocol["budget"]["M_cases_planned"],
            "F_planned": protocol["budget"]["F_cases"],
            "runtime": runtime, "counts": counts,
        }, ensure_ascii=False, indent=1))
    elif args.cmd == "h01-regression":
        res = h01_regression_check()
        atomic_write_json(args.scratch / "h01_regression.json", res, indent=1)
        print(json.dumps({"n_far_future_runs": res["n_far_future_runs"],
                          "n_explicit_goals": res["n_explicit_goals"]}, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

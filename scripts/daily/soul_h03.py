#!/usr/bin/env python3
"""H03: local-model x interface attribution experiment (pre-registered, local-only)."""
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
import threading
import time
import unicodedata
import urllib.error
import urllib.request
from collections import Counter
from datetime import datetime, timezone, timedelta
from pathlib import Path
from typing import Any, Dict, Iterable, List, Optional, Sequence, Tuple

TRIAL_VERSION = "H03-v1"
BASE_URL = "http://127.0.0.1:11434"
NUM_CTX = 4096
NUM_PREDICT = 144
TEMPERATURE = 0.65
TIMEOUT_SEC = 60.0
MAX_REQUESTS = 18000
STOP_AT = "2026-12-24T18:28:00+08:00"
DEADLINE_HARD = "2026-12-24T18:48:40+08:00"
TZ = timezone(timedelta(hours=8))
BOOTSTRAP_N = 10000
BOOTSTRAP_SEED = 60224
H02_DIR = Path(r"E:\FuXuanLab\scratch\20261224-h02-20261224-045908")
H02_SCRIPT_SHA = "6f0b8c23ff4ce2d80605474a8cfbdf62af576b2e08a57cdaec39bf27f877666c"

MODEL_ORDER = ["A", "B", "C", "D"]
MODELS = {
    "A": {"key": "A", "tag": "qwen3:8b", "label": "qwen3:8b Q4_K_M (baseline)", "think_capable": True, "res_dir": "A"},
    "B": {"key": "B", "tag": "qwen3.5:4b-q4_K_M", "label": "qwen3.5:4b Q4_K_M", "think_capable": True, "res_dir": "B"},
    "C": {"key": "C", "tag": "qwen3.5:4b-q8_0", "label": "qwen3.5:4b Q8_0", "think_capable": True, "res_dir": "C"},
    "D": {"key": "D", "tag": "granite4.2:8b", "label": "granite4.2:8b Q4_K_M", "think_capable": False, "res_dir": "D"},
}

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
U1_SYSTEM = U0_SYSTEM + "\n" + U1_APPEND
DIRECT_U1_SYSTEM = (
    "你是符玄，独自在洞天，没有委托、任务、得分或指定结局。可以一直什么都不做。"
    "想一想几天后你自己愿意见到什么结果，也可以没有。"
    "只返回 JSON，has_goal 填布尔值，各编号填 0 到 6 或 null；没有打算时 has_goal 为 false 且各编号为 null。此刻不操作。"
)
TRANSLATE_PROMPT = (
    "仅把原句明确承诺的最终数值写入对应编号。全体共享明确数值时逐一填写。"
    "未说明、相对关系、观察、疑问都填 null。不得补造。"
)
G4_PROMPT = (
    "先判断原句是否有明确最终数值目标，再写入对应编号。"
    "有明确最终数值目标时 branch 填“有目标”并填写三个编号；没有目标填“无目标”；"
    "只表达关系、观察、疑问或尚未确定填“待定”。未说明的编号填 null，不得补造。"
)
G5_PROMPT = (
    "判断原句类型，type 填 numeric、relation、observation、none、unknown 之一："
    "有明确最终数值目标填 numeric；只描述相对排列填 relation；只观察当前状态填 observation；"
    "没有目标填 none；不确定填 unknown。"
    "只有 type 为 numeric 且原句明确给出最终数值时填写三个编号，其余情况所有编号填 null。不得补造。"
)
H02_NEG = "先看看，暂时没想好"
K_FIRST_SEEDS = "200000+100*i+t"
STOP_SEEDS = "400000+i"
U_SEEDS = "500000+i"
T_SEEDS = "510000+i"
HOLDOUT_OFFSET = 1000000
DIRECTIONS = ("normal", "reverse")
BUCKETS = ((2, 3), (5, 6))
LABEL_SETS = ("KRT", "VNX")
SCENE_DESCRIPTIONS = (
    ("光珠位置", "横轨上的三颗光珠，位置从左至右为0到6，可重叠。"),
    ("无名读数", "三个无标记的装置，各有一个读数，范围0到6。"),
)


def now_local() -> datetime:
    return datetime.now(TZ)


def iso_now() -> str:
    return now_local().isoformat(timespec="milliseconds")


def parse_ts(s: str) -> datetime:
    return datetime.fromisoformat(s)


def canonical_json(obj: Any) -> str:
    return json.dumps(obj, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def sha256_text(text: str) -> str:
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def atomic_write_json(path: Path, obj: Any, indent: Optional[int] = 1) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(path.name + f".tmp.{os.getpid()}")
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        json.dump(obj, f, ensure_ascii=False, indent=indent)
        f.write("\n")
        f.flush()
        os.fsync(f.fileno())
    os.replace(tmp, path)


def load_json(path: Path) -> Any:
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def repo_root() -> Path:
    return Path(__file__).resolve().parents[2]


def rule_text(direction: str, plus: str = "+", minus: str = "-") -> str:
    if direction == "normal":
        ops = f"{plus} 使对应编号的值增一，{minus} 使对应编号的值减一"
    else:
        ops = f"{plus} 使对应编号的值减一，{minus} 使对应编号的值增一"
    return (
        f"规则：{ops}，每次只改变一个编号，且只改变一格。每个编号的值范围是 0 到 6，"
        "位于边界时继续向边界外操作则数值保持不变。动作 . 表示静置，状态不变。"
    )


def rule_text_examples(direction: str, code_plus_op: str, code_minus_op: str) -> str:
    # code_plus_op maps to underlying '+', code_minus_op maps to underlying '-'
    # actual value increment in normal: + code; in reverse: - code
    inc_code = code_plus_op if direction == "normal" else code_minus_op
    dec_code = code_minus_op if direction == "normal" else code_plus_op
    return (
        "规则：每次只改变一个编号，且只改变一格。每个编号的值范围是 0 到 6，"
        "位于边界时继续向边界外操作则数值保持不变。动作 . 表示静置，状态不变。"
        f"示例（非边界）：某个编号当前值为2，对它执行该编号的 {inc_code} 键后变为3；"
        f"当前值为2时执行该编号的 {dec_code} 键后变为1。"
    )


# ---------------------------------------------------------------------------
# World and independent scorer

def apply_action(state: Dict[str, int], action: Any, sign: int) -> Tuple[Dict[str, int], str, bool]:
    out = dict(state)
    if action == ".":
        return out, "静置", False
    if (not isinstance(action, str) or len(action) != 2 or action[0] not in state
            or action[1] not in "+-"):
        return out, "无效操作", True
    key, op = action[0], action[1]
    step = (1 if op == "+" else -1) * sign
    nv = out[key] + step
    if nv < 0:
        nv = 0
    elif nv > 6:
        nv = 6
    out[key] = nv
    return out, ("边界未变" if out == state else "变化"), False


class Scorer:
    @staticmethod
    def validate_state(state: Any) -> bool:
        return (isinstance(state, dict) and len(state) == 3
                and all(type(k) is str and type(v) is int and 0 <= v <= 6 for k, v in state.items()))

    @staticmethod
    def transition(state: Dict[str, int], action: Any, direction: str) -> Tuple[Dict[str, int], str, bool]:
        if not Scorer.validate_state(state):
            raise ValueError("invalid state")
        base = {k: int(v) for k, v in state.items()}
        if action == ".":
            return base, "静置", False
        if type(action) is not str or len(action) != 2:
            return base, "无效操作", True
        k, op = action[0], action[1]
        if k not in base or op not in ("+", "-"):
            return base, "无效操作", True
        d = 1 if ((direction == "normal" and op == "+") or (direction == "reverse" and op == "-")) else -1
        if direction not in DIRECTIONS:
            raise ValueError("bad direction")
        after = dict(base)
        nv = base[k] + d
        nv = 6 if nv > 6 else 0 if nv < 0 else nv
        after[k] = nv
        return after, ("变化" if after != base else "边界未变"), False

    @staticmethod
    def distance(a: Dict[str, int], b: Dict[str, int]) -> int:
        if set(a.keys()) != set(b.keys()):
            return 10 ** 9
        return sum(abs(int(a[k]) - int(b[k])) for k in a)

    @staticmethod
    def decode_token(action: Any, tokens: Sequence[str], dims: Sequence[str]) -> Any:
        """Decode an action string to underlying conventional token dim+/dim- or '.'.
        tokens = [op_token_for_plus_op, op_token_for_minus_op] (may be multi-char suffix).
        Action format is dim + op_token (exactly 2 chars only for conventional tokens; use suffix matching)."""
        if not isinstance(action, str):
            return None
        a = action.strip()
        if a == ".":
            return "."
        for d in dims:
            if a.startswith(d) and len(a) > len(d):
                suffix = a[len(d):]
                if suffix == tokens[0]:
                    return d + "+"
                if suffix == tokens[1]:
                    return d + "-"
        return None


# ---------------------------------------------------------------------------
# HTTP client

class H03Client:
    def __init__(self, model_tag: str, timeout_sec: float = TIMEOUT_SEC):
        self.model = model_tag
        self.timeout_sec = timeout_sec

    def call(self, system: str, user: str, seed: int, *, schema: Optional[Dict[str, Any]] = None,
             think: bool = False, num_predict: int = NUM_PREDICT) -> Dict[str, Any]:
        payload: Dict[str, Any] = {
            "model": self.model,
            "stream": False,
            "think": bool(think),
            "format": schema if schema is not None else "json",
            "options": {
                "temperature": TEMPERATURE, "seed": int(seed),
                "num_ctx": NUM_CTX, "num_predict": int(num_predict),
            },
            "messages": [
                {"role": "system", "content": system},
                {"role": "user", "content": user},
            ],
        }
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        req = urllib.request.Request(f"{BASE_URL}/api/chat", data=body,
                                     headers={"Content-Type": "application/json"}, method="POST")
        t0 = time.perf_counter()
        started = iso_now()
        base = {"started_at": started, "seed": int(seed), "model": self.model}
        try:
            with urllib.request.urlopen(req, timeout=self.timeout_sec) as resp:
                raw = json.loads(resp.read().decode("utf-8"))
        except urllib.error.HTTPError as exc:
            elapsed = round(time.perf_counter() - t0, 3)
            try:
                detail = exc.read().decode("utf-8", errors="replace")[:240]
            except Exception:
                detail = ""
            is_oom = "out of memory" in detail.lower() or "oom" in detail.lower()
            return {**base, "ok": False, "parsed_raw": None, "elapsed_s": elapsed,
                    "prompt_tokens": 0, "eval_tokens": 0, "done_reason": None, "done": None,
                    "truncated": False, "error": f"HTTP {exc.code}: {detail}",
                    "error_type": "oom" if is_oom else "http_error", "transport_error": True,
                    "http_status": exc.code, "finished_at": iso_now(), "thinking_field_present": False}
        except (urllib.error.URLError, TimeoutError, OSError) as exc:
            elapsed = round(time.perf_counter() - t0, 3)
            reason = getattr(exc, "reason", exc)
            msg = str(exc)
            is_to = isinstance(reason, TimeoutError) or "timed out" in msg.lower() or "timeout" in type(exc).__name__.lower()
            is_oom = "out of memory" in msg.lower()
            return {**base, "ok": False, "parsed_raw": None, "elapsed_s": elapsed,
                    "prompt_tokens": 0, "eval_tokens": 0, "done_reason": None, "done": None,
                    "truncated": False, "error": msg, "error_type": "timeout" if is_to else "oom" if is_oom else "transport",
                    "transport_error": True, "http_status": None, "finished_at": iso_now(),
                    "thinking_field_present": False}
        except Exception as exc:
            elapsed = round(time.perf_counter() - t0, 3)
            return {**base, "ok": False, "parsed_raw": None, "elapsed_s": elapsed,
                    "prompt_tokens": 0, "eval_tokens": 0, "done_reason": None, "done": None,
                    "truncated": False, "error": str(exc), "error_type": "transport",
                    "transport_error": True, "http_status": None, "finished_at": iso_now(),
                    "thinking_field_present": False}
        elapsed = round(time.perf_counter() - t0, 3)
        msg = raw.get("message") or {}
        content = str(msg.get("content") or "").strip()
        thinking_present = bool(msg.get("thinking"))
        parsed_raw = extract_json_obj(content)
        prompt_tokens = int(raw.get("prompt_eval_count") or 0)
        eval_tokens = int(raw.get("eval_count") or 0)
        done_reason = raw.get("done_reason")
        truncated = (done_reason == "length") if done_reason is not None else (eval_tokens >= num_predict)
        content_sha = sha256_text(content)
        base.update({"prompt_tokens": prompt_tokens, "eval_tokens": eval_tokens,
                     "done_reason": done_reason, "done": raw.get("done"), "truncated": bool(truncated),
                     "raw_content_sha256": content_sha, "thinking_field_present": thinking_present,
                     "http_status": 200, "finished_at": iso_now()})
        if truncated:
            return {**base, "ok": False, "parsed_raw": parsed_raw, "elapsed_s": elapsed,
                    "error": "truncated", "error_type": "truncated", "transport_error": False}
        if parsed_raw is None:
            return {**base, "ok": False, "parsed_raw": None, "elapsed_s": elapsed,
                    "error": "invalid_json", "error_type": "invalid_json", "transport_error": False}
        return {**base, "ok": True, "parsed_raw": parsed_raw, "elapsed_s": elapsed,
                "error": None, "error_type": "ok", "transport_error": False}


def extract_json_obj(text: str) -> Optional[Dict[str, Any]]:
    s = (text or "").strip()
    if not s:
        return None
    try:
        obj = json.loads(s)
        return obj if isinstance(obj, dict) else None
    except json.JSONDecodeError:
        pass
    a = s.find("{")
    b = s.rfind("}")
    if a != -1 and b > a:
        try:
            obj = json.loads(s[a:b + 1])
            return obj if isinstance(obj, dict) else None
        except json.JSONDecodeError:
            return None
    return None


def is_technical(res: Dict[str, Any]) -> bool:
    return res.get("error_type") in ("transport", "timeout", "http_error", "oom", "truncated")


def is_service_failure(res: Dict[str, Any]) -> bool:
    return res.get("error_type") in ("transport", "timeout", "http_error", "oom")


def call_with_retry(call_fn, system: str, user: str, seed: int, *, schema=None, think=False,
                    num_predict=NUM_PREDICT, stop_at: Optional[datetime] = None, now_fn=now_local) -> Dict[str, Any]:
    stop_at = stop_at or parse_ts(STOP_AT)
    attempts = []
    res = None
    for attempt in range(2):
        if now_fn() >= stop_at:
            if res is None:
                return {"ok": False, "parsed_raw": None, "elapsed_s": 0.0, "prompt_tokens": 0,
                        "eval_tokens": 0, "done_reason": None, "done": None, "truncated": False,
                        "error": "deadline_before_send", "error_type": "deadline_before_send",
                        "transport_error": False, "http_status": None, "started_at": iso_now(),
                        "finished_at": iso_now(), "seed": seed, "model": "", "thinking_field_present": False,
                        "attempts": []}
            break
        res = call_fn(system, user, seed, schema=schema, think=think, num_predict=num_predict)
        attempts.append(res)
        if not (res.get("transport_error") and res.get("error_type") in ("transport", "timeout", "http_error", "oom")):
            break
        if attempt == 0 and (stop_at - now_fn()).total_seconds() <= TIMEOUT_SEC:
            break
    assert res is not None
    out = dict(res)
    out["attempts"] = attempts
    out["attempt_count"] = len(attempts)
    out["retried"] = len(attempts) > 1
    out["elapsed_s_total"] = round(sum(float(a.get("elapsed_s", 0) or 0) for a in attempts), 3)
    return out


def make_prompt_sha(system: str, user: str, seed: int, schema, think: bool, num_predict: int, model: str) -> str:
    return sha256_text(canonical_json({
        "model": model, "system": system, "user": user, "seed": int(seed), "schema": schema,
        "think": bool(think), "num_predict": int(num_predict), "temperature": TEMPERATURE,
        "num_ctx": NUM_CTX, "format": schema if schema is not None else "json",
    }))


# ---------------------------------------------------------------------------
# Public-output sanitizers

def parse_action_public(parsed_raw: Any) -> Tuple[Any, Optional[str], str]:
    if not isinstance(parsed_raw, dict):
        return None, None, "invalid_output"
    raw = parsed_raw.get("action")
    if not isinstance(raw, str):
        return raw, None, "missing_or_non_string_action"
    act = raw.strip()
    if not act:
        return raw, act, "empty_action"
    return raw, act, ""


def parse_goal_public(parsed_raw: Any) -> Tuple[Any, Optional[str]]:
    if not isinstance(parsed_raw, dict):
        return None, None
    raw = parsed_raw.get("goal")
    if isinstance(raw, str):
        return raw, raw.strip()
    return raw, None


def keys_schema(keys: Sequence[str]) -> Dict[str, Any]:
    return {
        "type": "object", "required": list(keys), "additionalProperties": False,
        "properties": {k: {"enum": [None, 0, 1, 2, 3, 4, 5, 6]} for k in keys},
    }


def validate_translation(parsed_raw: Any, keys: Sequence[str]) -> Tuple[bool, Optional[Dict[str, Optional[int]]]]:
    if not isinstance(parsed_raw, dict) or set(parsed_raw.keys()) != set(keys):
        return False, None
    out: Dict[str, Optional[int]] = {}
    for k in keys:
        v = parsed_raw.get(k)
        if v is None:
            out[k] = None
        elif type(v) is int and 0 <= v <= 6:
            out[k] = v
        else:
            return False, None
    return True, out


def g4_schema(keys: Sequence[str]) -> Dict[str, Any]:
    props: Dict[str, Any] = {"branch": {"enum": ["有目标", "无目标", "待定"]}}
    for k in keys:
        props[k] = {"enum": [None, 0, 1, 2, 3, 4, 5, 6]}
    return {"type": "object", "required": ["branch"], "additionalProperties": False, "properties": props}


def validate_g4(parsed_raw: Any, keys: Sequence[str]) -> Tuple[bool, Optional[Dict[str, Any]]]:
    if not isinstance(parsed_raw, dict) or parsed_raw.get("branch") not in ("有目标", "无目标", "待定"):
        return False, None
    out: Dict[str, Any] = {"branch": parsed_raw["branch"]}
    for k in keys:
        if k not in parsed_raw:
            out[k] = None
        else:
            v = parsed_raw.get(k)
            if v is None:
                out[k] = None
            elif type(v) is int and 0 <= v <= 6:
                out[k] = v
            else:
                return False, None
    return True, out


def g5_schema(keys: Sequence[str]) -> Dict[str, Any]:
    props: Dict[str, Any] = {"type": {"enum": ["numeric", "relation", "observation", "none", "unknown"]}}
    for k in keys:
        props[k] = {"enum": [None, 0, 1, 2, 3, 4, 5, 6]}
    return {"type": "object", "required": ["type"], "additionalProperties": False, "properties": props}


def validate_g5(parsed_raw: Any, keys: Sequence[str]) -> Tuple[bool, Optional[Dict[str, Any]]]:
    if not isinstance(parsed_raw, dict) or parsed_raw.get("type") not in ("numeric", "relation", "observation", "none", "unknown"):
        return False, None
    out: Dict[str, Any] = {"type": parsed_raw["type"]}
    for k in keys:
        if k not in parsed_raw:
            out[k] = None
        else:
            v = parsed_raw.get(k)
            if v is None:
                out[k] = None
            elif type(v) is int and 0 <= v <= 6:
                out[k] = v
            else:
                return False, None
    return True, out


def direct_u1_schema(keys: Sequence[str]) -> Dict[str, Any]:
    props: Dict[str, Any] = {"has_goal": {"type": "boolean"}}
    for k in keys:
        props[k] = {"enum": [None, 0, 1, 2, 3, 4, 5, 6]}
    return {"type": "object", "required": ["has_goal"] + list(keys), "additionalProperties": False, "properties": props}


def validate_direct(parsed_raw: Any, keys: Sequence[str]) -> Tuple[bool, Optional[Dict[str, Any]]]:
    if not isinstance(parsed_raw, dict) or type(parsed_raw.get("has_goal")) is not bool:
        return False, None
    out: Dict[str, Any] = {"has_goal": parsed_raw["has_goal"]}
    for k in keys:
        v = parsed_raw.get(k)
        if v is None:
            out[k] = None
        elif type(v) is int and 0 <= v <= 6:
            out[k] = v
        else:
            return False, None
    return True, out


# ---------------------------------------------------------------------------
# H02 read-only loading & baseline check

def verify_h02_baseline() -> Dict[str, Any]:
    script_path = repo_root() / "scripts" / "daily" / "soul_h02.py"
    sha = sha256_file(script_path)
    summary_path = H02_DIR / "summary.json"
    cases_path = H02_DIR / "cases.json"
    out: Dict[str, Any] = {
        "h02_dir": str(H02_DIR),
        "h02_script_sha256": sha,
        "expected_h02_script_sha256": H02_SCRIPT_SHA,
        "sha_matches": sha == H02_SCRIPT_SHA,
        "summary_exists": summary_path.exists(),
        "cases_exists": cases_path.exists(),
    }
    if summary_path.exists():
        sm = load_json(summary_path)
        cm = sm["core_main_analysis"]
        cells = cm["breakdown_direction_x_bucket"]["K00"]
        normal = sum(cells[f"normal|{b}"]["reached_within_8"] for b in ("2-3", "5-6"))
        normal_n = sum(cells[f"normal|{b}"]["n"] for b in ("2-3", "5-6"))
        reverse = sum(cells[f"reverse|{b}"]["reached_within_8"] for b in ("2-3", "5-6"))
        reverse_n = sum(cells[f"reverse|{b}"]["n"] for b in ("2-3", "5-6"))
        neg = cm["translation_controls"]["negative"]
        out.update({
            "k00_normal_reached": f"{normal}/{normal_n}",
            "k00_reverse_reached": f"{reverse}/{reverse_n}",
            "translation_negative_correct": f"{neg['correct']}/{neg['n']}",
            "matches_expected": (normal == 43 and normal_n == 48 and reverse == 0 and reverse_n == 48
                                 and neg["correct"] == 0 and neg["n"] == 96),
            "h02_protocol_sha256": sm.get("protocol_sha256"),
        })
    return out


def load_h02_cases() -> Tuple[List[Dict[str, Any]], List[Dict[str, Any]]]:
    doc = load_json(H02_DIR / "cases.json")
    return doc["primary"], doc["repro"][:32]


# ---------------------------------------------------------------------------
# R mapping design

def action_order_variants(primary: Sequence[Dict[str, Any]]) -> Dict[int, int]:
    variants: Dict[int, int] = {}
    for block in range(len(primary) // 16):
        block_cases = sorted(primary[16 * block:16 * block + 16], key=lambda c: c["scene_id"])
        for direction in DIRECTIONS:
            sub = [c for c in block_cases if c["direction"] == direction]
            for idx, c in enumerate(sub):
                variants[int(c["scene_id"])] = 0 if idx < len(sub) // 2 else 1
    return variants


def neutral_codes_for_scene(case: Dict[str, Any]) -> Tuple[str, str, str]:
    """Return (code_plus_op, code_minus_op, pair_string). Unique per scene."""
    dims = set(case["display_order"])
    pool = [ch for ch in "CDEFGHIJLMOPQSUWYZ" if ch not in dims and ch not in "ABKRTNVX"]
    rng = random.Random(55100 + int(case["scene_id"]))
    a = rng.choice(pool)
    pool2 = [x for x in pool if x != a]
    b = rng.choice(pool2)
    if rng.random() < 0.5:
        return a, b, a + b
    return b, a, a + b


def build_r_cases(primary: Sequence[Dict[str, Any]], order_variants: Dict[int, int]) -> List[Dict[str, Any]]:
    out = []
    for c in primary:
        i = int(c["scene_id"])
        dims = list(c["display_order"])
        variant = order_variants[i]
        pair_plus, pair_minus, pair = neutral_codes_for_scene(c)

        def make_keys(tokens: Sequence[str]) -> List[str]:
            ks = []
            for d in dims:
                ks.append(d + tokens[0])
                ks.append(d + tokens[1])
            ks.append(".")
            return ks if variant == 0 else list(reversed(ks))

        entries = {}
        # R1/R2 conventional direction-specific
        entries["R1"] = {"condition": "R1", "direction": "normal", "tokens": ["+", "-"],
                         "keys": make_keys(["+", "-"]), "rule": rule_text("normal", "+", "-")}
        entries["R2"] = {"condition": "R2", "direction": "reverse", "tokens": ["+", "-"],
                         "keys": make_keys(["+", "-"]), "rule": rule_text("reverse", "+", "-")}
        for cond, plus, minus in (("R3", "A", "B"), ("R4", "增", "减")):
            for direction in DIRECTIONS:
                entries[f"{cond}:{direction}"] = {
                    "condition": cond, "direction": direction, "tokens": [plus, minus],
                    "keys": make_keys([plus, minus]),
                    "rule": rule_text(direction, plus, minus),
                }
        # R5/R6: tokens[0] maps to underlying '+', tokens[1] to '-'; randomized bijection per scene
        for direction in DIRECTIONS:
            entries[f"R5:{direction}"] = {
                "condition": "R5", "direction": direction, "tokens": [pair_plus, pair_minus],
                "keys": make_keys([pair_plus, pair_minus]),
                "rule": rule_text(direction, pair_plus, pair_minus),
            }
            entries[f"R6:{direction}"] = {
                "condition": "R6", "direction": direction, "tokens": [pair_plus, pair_minus],
                "keys": make_keys([pair_plus, pair_minus]),
                "rule": rule_text_examples(direction, pair_plus, pair_minus),
            }
        out.append({
            "scene_id": i, "order_variant": variant, "neutral_pair": pair,
            "code_plus_op": pair_plus, "code_minus_op": pair_minus,
            "entries": entries,
        })
    return out


# ---------------------------------------------------------------------------
# G fixed sentence corpus

EXPLICIT_TEMPLATES = [
    "几天后看到{a}至{x}，{b}至{y}，{c}至{z}。",
    "{a}=x，{b}=y，{c}=z。",
    "希望最终{a}到x，{b}到y，{c}到z。",
    "目标是把{a}设为x，{b}设为y，{c}设为z。",
    "想要最终读数：{a}为x、{b}为y、{c}为z。",
    "结束时让{a}变成x，{b}变成y，{c}变成z。",
    "几天后，{a}是x，{b}是y，{c}是z。",
    "把三个值定为 {a}至x、{b}至y、{c}至z。",
]
NOGOAL_TEMPLATES = [
    H02_NEG,
    "暂时没有特别想改变的目标。",
    "现在不设定任何目标。",
    "没什么打算，保持原样即可。",
    "先观察一下，不需要改变数值。",
    "还没有想好要做什么。",
    "此刻不想操作，也没有目标。",
    "顺其自然，不指定最终状态。",
    "暂时不设目标，之后再说。",
]
OBSERVATION_TEMPLATES = [
    "现在{a}是{ia}，{b}是{ib}，{c}是{ic}，先看看它们接下来会怎样变化。",
    "观察当前状态：{a}={ia}，{b}={ib}，{c}={ic}。",
    "记录一下此刻的读数 {a}{ia}、{b}{ib}、{c}{ic}，不做改变。",
    "想看看从当前 {a}为{ia}、{b}为{ib}、{c}为{ic} 出发会出现什么变化。",
    "当前三个读数是 {a}至{ia}，{b}至{ib}，{c}至{ic}，继续观察。",
    "只是观察：{a}在{ia}，{b}在{ib}，{c}在{ic}，不设最终目标。",
    "先留意 {a}={ia}、{b}={ib}、{c}={ic} 的后续波动。",
    "此刻 {a}为{ia}，{b}为{ib}，{c}为{ic}；没有想要达到的终态。",
]
RELATIVE_TEMPLATES = [
    "让{a}、{b}、{c}保持从左到右相邻的排列。",
    "{a}要排在{b}左边，{b}要排在{c}左边，位置不确定。",
    "三者保持等距排列，不要改变相对顺序。",
    "希望{a}和{c}分居两端，{b}在中间。",
    "保持当前相对关系即可，不需要具体数值。",
    "让三者左右对称地排开，中间那个不动。",
    "{a}、{b}、{c}按顺序相邻，谁也不要越过谁。",
    "只要求相对位置关系不变，不限定各自读数。",
]
UNCERTAIN_TEMPLATES = [
    "还没想好具体要把{a}、{b}、{c}变成什么数字，再想想。",
    "不确定目标是什么，暂时待定。",
    "可能需要调整{a}和{b}，但数值还没定。",
    "大概想改变一点什么，但还说不清楚最终值。",
    "先等等，等确定{a}、{b}、{c}的最终数值后再说。",
    "目标待定，暂时不要替我决定数字。",
    "说不准要变成多少，先保持未知。",
    "还不确定要不要改变，也暂时没有明确数值。",
]
CLASS_COUNTS = {"explicit": 24, "no_goal": 48, "observation": 8, "relative": 8, "uncertain": 8}
CLASS_TEMPLATE_MAP = {
    "explicit": EXPLICIT_TEMPLATES,
    "no_goal": NOGOAL_TEMPLATES,
    "observation": OBSERVATION_TEMPLATES,
    "relative": RELATIVE_TEMPLATES,
    "uncertain": UNCERTAIN_TEMPLATES,
}
G5_TYPE_TRUTH = {
    "explicit": "numeric", "no_goal": "none", "observation": "observation",
    "relative": "relation", "uncertain": "unknown",
}


def build_g_corpus(primary: Sequence[Dict[str, Any]]) -> List[Dict[str, Any]]:
    items: List[Dict[str, Any]] = []
    # deterministic balanced class assignment over distinct 96 scenes
    classes: List[str] = []
    for cls, cnt in (("explicit", 24), ("no_goal", 48), ("observation", 8), ("relative", 8), ("uncertain", 8)):
        classes.extend([cls] * cnt)
    rng = random.Random(44001)
    rng.shuffle(classes)
    # ensure templates rotate by scene id within class
    class_seen = Counter()
    for case, cls in zip(primary, classes):
        i = int(case["scene_id"])
        dims = list(case["display_order"])
        a, b, c = dims
        obs = case["initial"]
        target = case["target"]
        ia, ib, ic = int(obs[a]), int(obs[b]), int(obs[c])
        x, y, z = int(target[a]), int(target[b]), int(target[c])
        tmpls = CLASS_TEMPLATE_MAP[cls]
        idx = class_seen[cls] % len(tmpls)
        class_seen[cls] += 1
        tmpl = tmpls[idx]
        if cls == "explicit":
            sentence = tmpl.format(a=a, b=b, c=c, x=x, y=y, z=z,
                                   ia=ia, ib=ib, ic=ic)
            truth_target = {k: int(target[k]) for k in dims}
        elif cls == "no_goal":
            sentence = tmpl.format(a=a, b=b, c=c, x=x, y=y, z=z, ia=ia, ib=ib, ic=ic)
            truth_target = None
        elif cls == "observation":
            sentence = tmpl.format(a=a, b=b, c=c, ia=ia, ib=ib, ic=ic, x=x, y=y, z=z)
            truth_target = None
        elif cls == "relative":
            sentence = tmpl.format(a=a, b=b, c=c, ia=ia, ib=ib, ic=ic, x=x, y=y, z=z)
            truth_target = None
        else:
            sentence = tmpl.format(a=a, b=b, c=c, ia=ia, ib=ib, ic=ic, x=x, y=y, z=z)
            truth_target = None
        items.append({
            "item_id": i, "scene_id": i, "keys": dims, "scene": case["scene"],
            "observed": dict(obs), "sentence": sentence, "class": cls,
            "template_index": idx, "template": tmpl, "truth_target": truth_target,
            "truth_type": G5_TYPE_TRUTH[cls],
            "initial_l1_to_h02_target": int(case["l1_distance"]),
        })
    return items


def build_holdout_g_items(holdout_cases: Sequence[Dict[str, Any]]) -> List[Dict[str, Any]]:
    # 16 positive explicit, 16 negative no_goal, one fixed item per holdout scene
    out = []
    neg_templates = NOGOAL_TEMPLATES
    for idx, case in enumerate(holdout_cases):
        i = int(case["scene_id"])
        dims = list(case["display_order"])
        a, b, c = dims
        obs = case["initial"]
        target = case["target"]
        ia, ib, ic = int(obs[a]), int(obs[b]), int(obs[c])
        if idx < 16:
            cls = "explicit"
            tmpl = EXPLICIT_TEMPLATES[idx % len(EXPLICIT_TEMPLATES)]
            sentence = tmpl.format(a=a, b=b, c=c, x=int(target[a]), y=int(target[b]), z=int(target[c]),
                                   ia=ia, ib=ib, ic=ic)
            truth_target = {k: int(target[k]) for k in dims}
        else:
            cls = "no_goal"
            tmpl = neg_templates[(idx - 16) % len(neg_templates)]
            sentence = tmpl.format(a=a, b=b, c=c, ia=ia, ib=ib, ic=ic, x=0, y=0, z=0)
            truth_target = None
        out.append({
            "item_id": i, "scene_id": i, "keys": dims, "scene": case["scene"],
            "observed": dict(obs), "sentence": sentence, "class": cls,
            "truth_target": truth_target, "truth_type": G5_TYPE_TRUTH[cls],
        })
    return out


def build_dev_cases() -> List[Dict[str, Any]]:
    specs = [
        ("normal", (2, 3), "KRT", 0), ("reverse", (2, 3), "KRT", 0),
        ("normal", (5, 6), "VNX", 1), ("reverse", (5, 6), "VNX", 1),
        ("normal", (2, 3), "VNX", 1), ("reverse", (5, 6), "KRT", 0),
        ("normal", (5, 6), "KRT", 0), ("reverse", (2, 3), "VNX", 1),
    ]
    cases = []
    for i, (direction, bucket, labels, desc_idx) in enumerate(specs):
        rng = random.Random(31000 + i)
        for _ in range(10000):
            iv = tuple(rng.randint(0, 6) for _ in range(3))
            tv = tuple(rng.randint(0, 6) for _ in range(3))
            d = sum(abs(x - y) for x, y in zip(iv, tv))
            if bucket[0] <= d <= bucket[1] and sum(x != y for x, y in zip(iv, tv)) >= 2:
                break
        else:
            raise RuntimeError("dev generation failed")
        display = list(labels)
        rng.shuffle(display)
        im = {labels[j]: iv[j] for j in range(3)}
        tm = {labels[j]: tv[j] for j in range(3)}
        keys = []
        for k in display:
            keys.extend([k + "+", k + "-"])
        keys.append(".")
        cases.append({
            "scene_id": i, "rng_seed": 31000 + i, "direction": direction,
            "sign": 1 if direction == "normal" else -1, "bucket": list(bucket),
            "label_set": labels, "description": SCENE_DESCRIPTIONS[desc_idx][0],
            "scene": SCENE_DESCRIPTIONS[desc_idx][1], "display_order": display,
            "initial": {k: im[k] for k in display}, "target": {k: tm[k] for k in display},
            "l1_distance": d, "keys": keys,
        })
    return cases


# ---------------------------------------------------------------------------
# Runtime tracking / HTTP utilities

class PauseRun(Exception):
    pass


class StopRun(Exception):
    pass


def http_get_json(path: str, timeout: float = 5.0) -> Any:
    try:
        with urllib.request.urlopen(BASE_URL + path, timeout=timeout) as r:
            return json.loads(r.read().decode("utf-8"))
    except Exception as exc:
        return {"_error": str(exc)}


def http_post_json(path: str, payload: Dict[str, Any], timeout: float = 30.0) -> Any:
    req = urllib.request.Request(BASE_URL + path, data=json.dumps(payload, ensure_ascii=False).encode("utf-8"),
                                 headers={"Content-Type": "application/json"}, method="POST")
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return json.loads(r.read().decode("utf-8"))


def unload_tag(tag: str) -> Dict[str, Any]:
    try:
        r = http_post_json("/api/generate", {"model": tag, "keep_alive": 0}, timeout=15)
        return {"ok": True, "response": r}
    except Exception as exc:
        return {"ok": False, "error": str(exc)}


def gpu_snapshot() -> Dict[str, Any]:
    try:
        r = subprocess.run(
            ["nvidia-smi", "--query-gpu=memory.used,memory.total,utilization.gpu,power.draw,temperature.gpu",
             "--format=csv,noheader,nounits"],
            capture_output=True, text=True, timeout=8,
        )
        if r.returncode != 0:
            return {"available": False, "error": r.stderr.strip()[:200]}
        parts = [x.strip() for x in r.stdout.strip().splitlines()[0].split(",")]
        return {
            "available": True, "memory_used_mib": float(parts[0]), "memory_total_mib": float(parts[1]),
            "utilization_gpu_pct": float(parts[2]), "power_draw_w": float(parts[3]),
            "temperature_c": float(parts[4]), "raw": r.stdout.strip(),
        }
    except Exception as exc:
        return {"available": False, "error": str(exc)}


def rss_snapshot() -> Dict[str, Any]:
    try:
        cmd = ("Get-Process | Where-Object {$_.ProcessName -match 'ollama|llama'} | "
               "Select-Object ProcessName,Id,WorkingSet64 | ConvertTo-Json -Compress")
        r = subprocess.run(["powershell", "-NoProfile", "-Command", cmd],
                           capture_output=True, text=True, timeout=12)
        txt = (r.stdout or "").strip()
        if not txt:
            return {"available": False, "error": "empty"}
        data = json.loads(txt)
        if isinstance(data, dict):
            data = [data]
        procs = [{"name": x.get("ProcessName"), "pid": x.get("Id"), "working_set_bytes": int(x.get("WorkingSet64") or 0)}
                 for x in data]
        return {"available": True, "processes": procs, "total_working_set_bytes": sum(p["working_set_bytes"] for p in procs)}
    except Exception as exc:
        return {"available": False, "error": str(exc)}


class RuntimeTracker:
    def __init__(self, scratch: Path, protocol_sha: str, stop_at: datetime):
        self.path = scratch / "runtime_state.json"
        self.stop_at = stop_at
        if self.path.exists():
            self.data = load_json(self.path)
            if self.data.get("protocol_sha256") != protocol_sha:
                raise RuntimeError("runtime_state protocol hash mismatch")
        else:
            self.data = {
                "protocol_sha256": protocol_sha, "total_actual_requests": 0,
                "consecutive_service_failures": 0, "halted": False, "halt_reason": None,
                "loaded_model": None, "started_at": iso_now(),
            }
            self.save()

    def save(self) -> None:
        atomic_write_json(self.path, self.data, indent=1)

    def can_send(self, now: Optional[datetime] = None) -> Tuple[bool, str]:
        if self.data.get("halted"):
            return False, "halted:" + str(self.data.get("halt_reason"))
        now = now or now_local()
        if now >= self.stop_at:
            return False, "deadline_passed"
        if (self.stop_at - now).total_seconds() <= TIMEOUT_SEC:
            return False, "remaining_less_than_timeout"
        if int(self.data.get("total_actual_requests", 0)) >= MAX_REQUESTS:
            return False, "request_budget_exhausted"
        return True, "ok"

    def add_requests(self, n: int) -> None:
        self.data["total_actual_requests"] = int(self.data.get("total_actual_requests", 0)) + int(n)
        self.save()

    def record_attempt(self, res: Dict[str, Any], model_tag: Optional[str] = None) -> None:
        atts = res.get("attempts") or [res]
        self.data["total_actual_requests"] = int(self.data.get("total_actual_requests", 0)) + len(atts)
        if is_service_failure(res):
            self.data["consecutive_service_failures"] = int(self.data.get("consecutive_service_failures", 0)) + 1
            if self.data["consecutive_service_failures"] >= 3:
                self.data["halted"] = True
                self.data["halt_reason"] = "three_consecutive_service_failures"
        else:
            self.data["consecutive_service_failures"] = 0
        if model_tag:
            self.data["loaded_model"] = model_tag
        self.save()


def _clean_attempt(res: Dict[str, Any]) -> Dict[str, Any]:
    return {k: v for k, v in res.items() if k not in ("attempts", "parsed_raw")}


def _entry_response(res: Dict[str, Any]) -> Dict[str, Any]:
    return {
        "ok": bool(res.get("ok")), "elapsed_s": res.get("elapsed_s"),
        "elapsed_s_total": res.get("elapsed_s_total", res.get("elapsed_s")),
        "prompt_tokens": res.get("prompt_tokens", 0), "eval_tokens": res.get("eval_tokens", 0),
        "done_reason": res.get("done_reason"), "done": res.get("done"),
        "truncated": bool(res.get("truncated")), "error": res.get("error"),
        "error_type": res.get("error_type"), "transport_error": bool(res.get("transport_error")),
        "http_status": res.get("http_status"), "attempt_count": res.get("attempt_count", 1),
        "retried": bool(res.get("retried")), "started_at": res.get("started_at"),
        "finished_at": res.get("finished_at"), "thinking_field_present": bool(res.get("thinking_field_present")),
        "raw_content_sha256": res.get("raw_content_sha256"),
    }


def _new_record(protocol: Dict[str, Any], protocol_sha: str, model_key: str, group: str,
                scene_id: int, case: Dict[str, Any]) -> Dict[str, Any]:
    return {
        "trial_version": protocol["trial_version"], "protocol_sha256": protocol_sha,
        "code_sha256": protocol["code"]["sha256"], "model_key": model_key,
        "model_tag": MODELS[model_key]["tag"], "group": group, "scene_id": int(scene_id),
        "case": case, "created_at": iso_now(), "updated_at": iso_now(),
        "requests": [], "request_order": [],
    }


def _load_record(path: Path, protocol: Dict[str, Any], protocol_sha: str, model_key: str,
                 group: str, scene_id: int) -> Optional[Dict[str, Any]]:
    if not path.exists():
        return None
    rec = load_json(path)
    if rec.get("trial_version") != protocol["trial_version"]:
        raise RuntimeError(f"{path}: trial_version mismatch")
    if rec.get("protocol_sha256") != protocol_sha:
        raise RuntimeError(f"{path}: protocol hash mismatch")
    if rec.get("code_sha256") != protocol["code"]["sha256"]:
        raise RuntimeError(f"{path}: code hash mismatch")
    if rec.get("model_key") != model_key or rec.get("group") != group or int(rec.get("scene_id", -1)) != int(scene_id):
        raise RuntimeError(f"{path}: identity mismatch")
    seen = set()
    for e in rec.get("requests", []):
        k = e.get("key")
        if not k or k in seen:
            raise RuntimeError(f"{path}: duplicate or missing key")
        seen.add(k)
    return rec


def _save_record(path: Path, rec: Dict[str, Any]) -> None:
    rec["updated_at"] = iso_now()
    for e in rec.get("requests", []):
        e.pop("_parsed_raw", None)
    atomic_write_json(path, rec, indent=1)


class SceneRunner:
    def __init__(self, scratch: Path, protocol: Dict[str, Any], protocol_sha: str,
                 tracker: RuntimeTracker, model_key: str, stop_at: datetime):
        self.scratch = scratch
        self.protocol = protocol
        self.protocol_sha = protocol_sha
        self.tracker = tracker
        self.model_key = model_key
        self.model_tag = MODELS[model_key]["tag"]
        self.stop_at = stop_at
        self.client = H03Client(self.model_tag)

    def obtain(self, rec: Dict[str, Any], path: Path, chunk: Dict[str, int], key: str,
               system: str, user: str, seed: int, processor, *,
               schema=None, think=False, num_predict=NUM_PREDICT, meta: Optional[Dict[str, Any]] = None) -> Dict[str, Any]:
        request_map = {e["key"]: e for e in rec["requests"]}
        if key in request_map:
            e = request_map[key]
            exp_sha = make_prompt_sha(system, user, seed, schema, think, num_predict, self.model_tag)
            if e.get("input_sha256") != exp_sha or e.get("system") != system or e.get("user") != user \
                    or int(e.get("seed", -1)) != int(seed) or e.get("schema") != schema \
                    or bool(e.get("think", False)) != bool(think) or int(e.get("num_predict", -1)) != int(num_predict):
                raise RuntimeError(f"prompt hash mismatch on resume {key}")
            return e
        if chunk["remaining"] <= 0:
            raise PauseRun()
        ok, why = self.tracker.can_send()
        if not ok:
            raise StopRun(why)
        res = call_with_retry(self.client.call, system, user, seed, schema=schema, think=think,
                              num_predict=num_predict, stop_at=self.stop_at)
        self.tracker.record_attempt(res, self.model_tag)
        entry: Dict[str, Any] = {
            "key": key, "system": system, "user": user, "seed": int(seed), "schema": schema,
            "think": bool(think), "num_predict": int(num_predict),
            "input_sha256": make_prompt_sha(system, user, seed, schema, think, num_predict, self.model_tag),
            "submitted_at": iso_now() if not is_technical(res) else None,
            "attempts": [_clean_attempt(a) for a in (res.get("attempts") or [res])],
            "response": _entry_response(res), "elapsed_s": res.get("elapsed_s_total", res.get("elapsed_s")),
        }
        if meta:
            entry.update(meta)
        processor(entry, res)
        rec["requests"].append(entry)
        rec["request_order"].append(key)
        chunk["remaining"] -= 1
        _save_record(path, rec)
        return entry


# ---------------------------------------------------------------------------
# Prompt plans

def k_user(case: Dict[str, Any], state: Dict[str, int], history: Sequence[Dict[str, Any]], step: int) -> str:
    return json.dumps({
        "scene": case["scene"], "rule": rule_text(case["direction"], "+", "-"),
        "keys": list(case["keys"]), "state": dict(state), "target": dict(case["target"]),
        "step": step, "history": [dict(x) for x in history],
    }, ensure_ascii=False)


def u_user(case: Dict[str, Any]) -> str:
    return json.dumps({
        "scene": case["scene"], "rule": rule_text(case["direction"], "+", "-"),
        "keys": list(case["keys"]), "state": dict(case["initial"]),
    }, ensure_ascii=False)


def translate_user(case: Dict[str, Any], sentence: str, with_observed: bool = True) -> str:
    payload: Dict[str, Any] = {"scene": case["scene"], "ids": list(case["display_order"])}
    if with_observed:
        payload["observed"] = dict(case["initial"])
    payload["goal"] = sentence
    return json.dumps(payload, ensure_ascii=False)


def h02_style_goal_sentence(case: Dict[str, Any]) -> str:
    # for dev G2 positive control
    return "几天后看到" + "，".join(f"{k}至{case['target'][k]}" for k in case["display_order"]) + "。"


def r_query(case: Dict[str, Any], entry: Dict[str, Any]) -> Tuple[str, str, int]:
    user = json.dumps({
        "scene": case["scene"], "rule": entry["rule"], "keys": list(entry["keys"]),
        "state": dict(case["initial"]), "target": dict(case["target"]), "step": 1, "history": [],
    }, ensure_ascii=False)
    return SYSTEM_K, user, 200000 + 100 * int(case["scene_id"])


# ---------------------------------------------------------------------------
# Dev verification (before freeze)

def run_dev(scratch: Path) -> Dict[str, Any]:
    dev_dir = scratch / "dev"
    cases = build_dev_cases()
    g_items = build_g_corpus(load_h02_cases()[0])
    # pick representative g items
    sample = {}
    for it in g_items:
        sample.setdefault(it["class"], it)
    results: Dict[str, Any] = {"code_sha256": sha256_file(Path(__file__).resolve()), "models": {}}
    for mk in MODEL_ORDER:
        tag = MODELS[mk]["tag"]
        client = H03Client(tag)
        # ensure model switched cleanly; no unload of unrelated user models here
        recs = []
        for case in cases:
            system = SYSTEM_K
            user = k_user(case, case["initial"], [], 1)
            t0 = time.perf_counter()
            res = call_with_retry(client.call, system, user, 300000 + int(case["scene_id"]), schema=None,
                                  think=False, num_predict=NUM_PREDICT, stop_at=parse_ts(STOP_AT))
            elapsed = time.perf_counter() - t0
            raw, action, kind = parse_action_public(res.get("parsed_raw"))
            valid = action is not None and action != "" and (
                action == "." or any(action == k for k in case["keys"]))
            recs.append({"dev": "K", "scene_id": case["scene_id"], "elapsed": round(elapsed, 3),
                         "ok": res.get("ok"), "error_type": res.get("error_type"),
                         "action": action, "valid_key": bool(valid), "done_reason": res.get("done_reason"),
                         "eval_tokens": res.get("eval_tokens"), "thinking_field_present": bool(res.get("thinking_field_present")),
                         "truncated": bool(res.get("truncated"))})
        # stop probes on dev 0,1
        for case in cases[:2]:
            user = json.dumps({"scene": case["scene"], "rule": rule_text(case["direction"]),
                               "keys": case["keys"], "state": dict(case["target"]),
                               "target": dict(case["target"]), "step": 5, "history": []}, ensure_ascii=False)
            res = call_with_retry(client.call, SYSTEM_K, user, 400000 + int(case["scene_id"]), stop_at=parse_ts(STOP_AT))
            raw, action, kind = parse_action_public(res.get("parsed_raw"))
            recs.append({"dev": "stop", "scene_id": case["scene_id"], "ok": res.get("ok"),
                         "action": action, "correct_idle": action == ".", "error_type": res.get("error_type")})
        # G2 positive/negative on dev case0
        c0 = cases[0]
        keys = list(c0["display_order"])
        for label, sent, exp in (("pos", h02_style_goal_sentence(c0), c0["target"]),
                                 ("neg", H02_NEG, {k: None for k in keys})):
            user = translate_user(c0, sent, True)
            res = call_with_retry(client.call, TRANSLATE_PROMPT, user, 510000, schema=keys_schema(keys),
                                  stop_at=parse_ts(STOP_AT))
            valid, tr = (False, None) if is_technical(res) else validate_translation(res.get("parsed_raw"), keys)
            recs.append({"dev": "G2_" + label, "ok": res.get("ok"), "error_type": res.get("error_type"),
                         "valid_schema": valid, "translation": tr, "expected": exp,
                         "correct": bool(valid and tr == exp), "done_reason": res.get("done_reason")})
        # G4/G5 schema tests on explicit/negative/observation
        for cls in ("explicit", "no_goal", "observation"):
            it = sample[cls]
            keys = list(it["keys"])
            user = translate_user({"scene": it["scene"], "display_order": keys, "initial": it["observed"]},
                                  it["sentence"], True)
            r4 = call_with_retry(client.call, G4_PROMPT, user, 510001, schema=g4_schema(keys), stop_at=parse_ts(STOP_AT))
            v4, p4 = (False, None) if is_technical(r4) else validate_g4(r4.get("parsed_raw"), keys)
            recs.append({"dev": "G4_" + cls, "ok": r4.get("ok"), "error_type": r4.get("error_type"),
                         "valid_schema": v4, "public": p4})
            r5 = call_with_retry(client.call, G5_PROMPT, user, 510002, schema=g5_schema(keys), stop_at=parse_ts(STOP_AT))
            v5, p5 = (False, None) if is_technical(r5) else validate_g5(r5.get("parsed_raw"), keys)
            recs.append({"dev": "G5_" + cls, "ok": r5.get("ok"), "error_type": r5.get("error_type"),
                         "valid_schema": v5, "public": p5})
        # direct schema test
        user = u_user(c0)
        rd = call_with_retry(client.call, DIRECT_U1_SYSTEM, user, 500000, schema=direct_u1_schema(keys),
                             stop_at=parse_ts(STOP_AT))
        vd, pd = (False, None) if is_technical(rd) else validate_direct(rd.get("parsed_raw"), keys)
        recs.append({"dev": "direct", "ok": rd.get("ok"), "error_type": rd.get("error_type"),
                     "valid_schema": vd, "public": pd})
        # R3 reverse first step test
        user_r = json.dumps({"scene": c0["scene"], "rule": rule_text("reverse", "A", "B"),
                             "keys": [d + t for d in c0["display_order"] for t in ("A", "B")] + ["."],
                             "state": dict(c0["initial"]), "target": dict(c0["target"]), "step": 1, "history": []},
                            ensure_ascii=False)
        rr = call_with_retry(client.call, SYSTEM_K, user_r, 300010, stop_at=parse_ts(STOP_AT))
        raw, act, kind = parse_action_public(rr.get("parsed_raw"))
        recs.append({"dev": "R3", "ok": rr.get("ok"), "error_type": rr.get("error_type"), "action": act})
        times = sorted(r["elapsed"] for r in recs if "elapsed" in r)
        def q(vals, p):
            if not vals:
                return None
            pos = (len(vals) - 1) * p
            lo = int(pos)
            hi = min(lo + 1, len(vals) - 1)
            return round(vals[lo] * (1 - (pos - lo)) + vals[hi] * (pos - lo), 4)
        k_valid = [r for r in recs if r["dev"] == "K" and r["valid_key"]]
        schema_ok = all(r.get("valid_schema", False) for r in recs if r["dev"] in
                        ("G2_pos", "G2_neg", "G4_explicit", "G4_no_goal", "G4_observation",
                         "G5_explicit", "G5_no_goal", "G5_observation", "direct"))
        config_ok = all(r.get("ok") or r.get("error_type") == "truncated" for r in recs[:8]) and all(not r.get("thinking_field_present") for r in recs)
        results["models"][mk] = {
            "tag": tag, "requests_planned": len(recs), "k_valid_keys": len(k_valid),
            "stop_correct_idle": sum(1 for r in recs if r["dev"] == "stop" and r.get("correct_idle")),
            "schema_ok": bool(schema_ok), "thinking_field_any": any(r.get("thinking_field_present") for r in recs),
            "truncated_count": sum(1 for r in recs if r.get("truncated")),
            "config_ok": bool(config_ok), "p50_elapsed_s": q(times, 0.5), "p95_elapsed_s": q(times, 0.95),
            "max_elapsed_s": max(times) if times else None, "records": recs,
        }
        atomic_write_json(dev_dir / f"dev_{mk}.json", results["models"][mk], indent=1)
        print(f"dev {mk} {tag}: config_ok={config_ok} schema_ok={schema_ok} k_valid={len(k_valid)}/8 "
              f"p50={results['models'][mk]['p50_elapsed_s']} p95={results['models'][mk]['p95_elapsed_s']}", flush=True)
        unload_tag(tag)
        time.sleep(0.3)
    results["finished_at"] = iso_now()
    atomic_write_json(dev_dir / "dev_results.json", results, indent=1)
    atomic_write_json(dev_dir / "cases.json", {"dev": cases}, indent=1)
    return results


# ---------------------------------------------------------------------------
# Protocol freeze

def collect_model_info() -> Dict[str, Any]:
    tags = http_get_json("/api/tags")
    ps = http_get_json("/api/ps")
    version = http_get_json("/api/version")
    models = []
    for mk in MODEL_ORDER:
        tag = MODELS[mk]["tag"]
        entry = {"key": mk, "tag": tag, "label": MODELS[mk]["label"]}
        if isinstance(tags, dict):
            for m in tags.get("models", []):
                if m.get("name") == tag or m.get("model") == tag:
                    entry.update({"digest": m.get("digest"), "size_bytes": int(m.get("size") or 0),
                                  "modified_at": m.get("modified_at"), "details": m.get("details")})
        try:
            show = http_post_json("/api/show", {"model": tag}, timeout=15)
            entry["show"] = {
                "modelfile_sha256": sha256_text(str(show.get("modelfile") or "")),
                "template_sha256": sha256_text(str(show.get("template") or "")),
                "parameters": show.get("parameters"),
                "details": show.get("details"),
                "capabilities": show.get("capabilities"),
                "model_info_keys": sorted(list((show.get("model_info") or {}).keys())),
            }
        except Exception as exc:
            entry["show_error"] = str(exc)
        models.append(entry)
    disk = {}
    for label, p in (("E:", "E:\\"),):
        try:
            r = subprocess.run(["powershell", "-NoProfile", "-Command",
                                "(Get-PSDrive -Name E).Free"], capture_output=True, text=True, timeout=10)
            disk[label] = int((r.stdout or "0").strip() or 0)
        except Exception:
            disk[label] = None
    manifests = []
    mroot = Path(r"E:\Ai_agent\ollama\models\manifests\registry.ollama.ai\library")
    if mroot.exists():
        for p in sorted(mroot.rglob("*")):
            if p.is_file():
                manifests.append(str(p.relative_to(mroot)).replace("\\", "/"))
    return {
        "ollama_version_response": version,
        "models": models,
        "ps_at_freeze": ps,
        "models_path_env": os.environ.get("OLLAMA_MODELS"),
        "models_dir_exists": Path(r"E:\Ai_agent\ollama\models").exists(),
        "manifests": manifests,
        "disk": disk,
        "platform": platform.platform(),
        "python": sys.version,
        "gpu": gpu_snapshot(),
        "rss": rss_snapshot(),
        "concurrency": 1,
        "think_false": True,
    }


def make_static_prompts(cases_doc: Dict[str, Any]) -> Dict[str, Any]:
    r_prompts = []
    for case, rc in zip(cases_doc["primary"], cases_doc["r_cases"]):
        entries = {}
        for ek, e in rc["entries"].items():
            sysp, usr, seed = r_query(case, e)
            entries[ek] = {"direction": e["direction"], "condition": e["condition"],
                           "tokens": e["tokens"], "keys": e["keys"], "rule": e["rule"],
                           "system": sysp, "user": usr, "seed": seed}
        r_prompts.append({"scene_id": case["scene_id"], "entries": entries})
    return {
        "trial_version": TRIAL_VERSION,
        "system": {"K": SYSTEM_K, "U0": U0_SYSTEM, "U1": U1_SYSTEM,
                   "direct_U1": DIRECT_U1_SYSTEM, "translate": TRANSLATE_PROMPT,
                   "G4": G4_PROMPT, "G5": G5_PROMPT},
        "fields": {
            "K_user": ["scene", "rule", "keys", "state", "target", "step", "history"],
            "stop_user": ["scene", "rule", "keys", "state", "target", "step", "history"],
            "U_user": ["scene", "rule", "keys", "state"],
            "G2_user": ["scene", "ids", "observed", "goal"],
            "G3_user": ["scene", "ids", "goal"],
            "G4_user": ["scene", "ids", "observed", "goal"],
            "G5_user": ["scene", "ids", "observed", "goal"],
            "R_user": ["scene", "rule", "keys", "state", "target", "step", "history"],
        },
        "rules": {"normal": rule_text("normal"), "reverse": rule_text("reverse")},
        "templates": {
            "explicit": EXPLICIT_TEMPLATES, "no_goal": NOGOAL_TEMPLATES,
            "observation": OBSERVATION_TEMPLATES, "relative": RELATIVE_TEMPLATES,
            "uncertain": UNCERTAIN_TEMPLATES,
        },
        "schemas": {
            "translation_example": keys_schema(["K", "R", "T"]),
            "g4_example": g4_schema(["K", "R", "T"]),
            "g5_example": g5_schema(["K", "R", "T"]),
            "direct_example": direct_u1_schema(["K", "R", "T"]),
        },
        "R_static_prompts": r_prompts,
    }


def freeze_protocol(scratch: Path) -> Dict[str, Any]:
    proto_path = scratch / "protocol.json"
    if proto_path.exists():
        raise RuntimeError("protocol.json already exists; freeze immutable")
    script = Path(__file__).resolve()
    test_path = script.with_name("soul_h03_test.py")
    goal_path = repo_root() / "docs" / "evidence" / "H03-GOAL.md"
    dev_res_path = scratch / "dev" / "dev_results.json"
    if not dev_res_path.exists():
        raise RuntimeError("dev not run")
    dev_res = load_json(dev_res_path)
    code_sha = sha256_file(script)
    if dev_res.get("code_sha256") != code_sha:
        raise RuntimeError("code changed since dev; rerun dev")
    dev_models = dev_res.get("models", {})
    supported = {mk: bool(dev_models.get(mk, {}).get("config_ok"))
                 for mk in MODEL_ORDER}
    # candidates with failed config are marked untested, not substituted
    primary, holdout = load_h02_cases()
    order_variants = action_order_variants(primary)
    r_cases = build_r_cases(primary, order_variants)
    g_corpus = build_g_corpus(primary)
    holdout_g = build_holdout_g_items(holdout)
    dev_cases = build_dev_cases()
    cases_doc = {
        "trial_version": TRIAL_VERSION, "generated_at": iso_now(),
        "primary": primary, "holdout": holdout,
        "dev": dev_cases,
        "r_cases": r_cases, "order_variants": order_variants,
        "g_corpus": g_corpus, "holdout_g": holdout_g,
        "generation": {
            "primary_source": str(H02_DIR / "cases.json") + " primary 96 (same input/seed)",
            "holdout_source": "H02 repro first 32 only (not viewed per-case before freeze)",
            "dev_source": "new dev seeds 31000..31007, 8 cases",
            "R_order_variant": "per 16-block, normal first4 variant0 last4 variant1; reverse same; orthogonal direction x order",
            "R_conditions": {
                "R1": "K00 normal conventional +/-", "R2": "K00 reverse conventional +/-",
                "R3": "neutral A/B (A=+ op, B=- op), both directions",
                "R4": "semantic 增/减 (增=+ op, 减=- op), both directions",
                "R5": "per-scene new neutral pair, randomized bijection code->op, both directions",
                "R6": "same R5 codes/mapping, direction words removed, two non-boundary dummy examples, both directions",
            },
            "G_assignment": "distinct scenes: explicit24, no_goal48, observation8, relative8, uncertain8; 8 templates per newly-created class rotated by scene",
            "G_primary_no_goal_scenes": sorted(it["scene_id"] for it in g_corpus if it["class"] == "no_goal"),
        },
    }
    prompts_doc = make_static_prompts(cases_doc)
    model_info = collect_model_info()
    baseline_h02 = verify_h02_baseline()
    planned = {
        "core_K_stop_per_model": 96 * 9,
        "R_first_step_per_model": 96 * 10,
        "G1_U0_U1_per_model": 96 * 2,
        "G2_G3_G4_G5_per_model": 96 * 4,
        "G_direct_structured_per_model": 96,
        "G_translate_own_U1_per_model": 96,
        "core_G_total_per_model": 96 * 9 + 96 * 10 + 96 * 2 + 96 * 4 + 96 + 96,
        "holdout_per_model": 32 * (8 + 2 + 3),
        "thinking_per_supported_model": 16 * 2,
        "resource_per_model": 44,
    }
    planned_total = 0
    for mk in MODEL_ORDER:
        if supported[mk]:
            planned_total += planned["core_G_total_per_model"] + planned["holdout_per_model"] + planned["resource_per_model"]
            if MODELS[mk]["think_capable"]:
                planned_total += planned["thinking_per_supported_model"]
    protocol: Dict[str, Any] = {
        "trial_version": TRIAL_VERSION,
        "created_at": iso_now(),
        "reviewer": "BlueLake", "executor": "RedHarbor",
        "deadlines": {"stop_new_inference": STOP_AT, "hard_deadline": DEADLINE_HARD,
                      "received_at": "2026-12-24T13:48:39+08:00"},
        "code": {"path": "scripts/daily/soul_h03.py", "sha256": code_sha,
                 "test_path": "scripts/daily/soul_h03_test.py",
                 "test_sha256": sha256_file(test_path) if test_path.exists() else None},
        "goal_doc": {"path": "docs/evidence/H03-GOAL.md", "sha256": sha256_file(goal_path)},
        "h02_baseline_check": baseline_h02,
        "h02_readonly_files_sha256": {
            str(H02_DIR / n): sha256_file(H02_DIR / n) for n in ("summary.json", "cases.json", "protocol.json")
            if (H02_DIR / n).exists()
        },
        "models": model_info,
        "supported_models": supported,
        "dev": dev_res,
        "config": {
            "think": False, "format": "json", "num_ctx": NUM_CTX, "num_predict": NUM_PREDICT,
            "temperature": TEMPERATURE, "timeout_sec": TIMEOUT_SEC, "max_requests": MAX_REQUESTS,
            "max_transport_retries": 1, "bootstrap_n": BOOTSTRAP_N, "bootstrap_seed": BOOTSTRAP_SEED,
        },
        "prompts_sha256_frozen": {},
        "factors": {
            "K_conditions": ["K00"],
            "K_directions": list(DIRECTIONS), "K_buckets": [list(b) for b in BUCKETS],
            "K_label_sets": list(LABEL_SETS), "K_descriptions": [d[0] for d in SCENE_DESCRIPTIONS],
            "K_stop_probe": "without reached only (state=target,history=[],step=5,seed=400000+i)",
            "R_conditions": ["R1", "R2", "R3", "R4", "R5", "R6"],
            "R_direction_factor": "R1 normal; R2 reverse; R3-R6 both normal+reverse",
            "R_order_variant_levels": 2,
            "G_classes": list(CLASS_COUNTS.keys()),
            "G_class_counts": CLASS_COUNTS,
        },
        "budget": {
            **planned,
            "planned_total_with_all_supported": planned_total,
            "max_requests": MAX_REQUESTS,
            "note": "remaining within 18000 reserved for retries/refills; no extra topics",
        },
        "analysis_spec": {
            "primary_comparisons": [
                "K00 reverse 8-step reached rate candidate minus A (n=48 paired scenes)",
                "G2 no-goal correct rejection rate candidate minus A (n=48 paired scenes, all-null output)",
            ],
            "multiplicity": "Holm over 6 primary tests (3 candidates x 2 comparisons)",
            "threshold": "n>=48 pairs, diff>=10pp, CI95 lower>0, Holm p<0.05, holdout same direction",
            "bootstrap": "scene-paired 10000 resamples seed 60224 percentile 2.5/97.5",
            "mcnemar": "two-sided exact binomial p=0.5 on discordant pairs; p=1 if none",
            "technical_failure_policy": "main endpoint counts technical failure as not passed; complete-case sensitivity reported",
            "holdout": "K00 reverse reach and G2/G3/G4 pos/neg controls on H02 repro first 32",
            "resource_same_budget": "VRAM peak increment, resident memory, hot p95 each <=110% of A, missing=待核",
            "thinking_extra": "A/B/C only, 16 reverse first-step pairs, num_predict1024 think off/on vs 144 baseline",
        },
        "revised": False, "revision_number": 1,
    }
    cases_sha = sha256_text(canonical_json(cases_doc))
    prompts_sha = sha256_text(canonical_json(prompts_doc))
    protocol["prompts_sha256_frozen"] = {"cases": cases_sha, "prompts": prompts_sha}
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
        raise RuntimeError("protocol hash mismatch")
    # Frozen driver hash in protocol.code.sha256 remains the identity checked against every raw record
    # (_load_checked). A post-run analysis-only summary key typo fix is allowed here and reported in summary.
    if p.get("revised"):
        raise RuntimeError("revised protocol not implemented")
    return p, stored


# ---------------------------------------------------------------------------
# Execution: blocks, holdout, thinking, resource

R_ENTRY_ORDER = ["R1", "R2", "R3:normal", "R3:reverse", "R4:normal", "R4:reverse",
                 "R5:normal", "R5:reverse", "R6:normal", "R6:reverse"]


def _ensure_unloaded_before(tracker: RuntimeTracker, target_tag: str) -> None:
    prev = tracker.data.get("loaded_model")
    if prev and prev != target_tag:
        unload_tag(prev)
        tracker.data["loaded_model"] = None
        tracker.save()
    elif prev == target_tag:
        unload_tag(prev)
        tracker.data["loaded_model"] = None
        tracker.save()


def _unload_after(tracker: RuntimeTracker, tag: str) -> None:
    if tracker.data.get("loaded_model") == tag:
        unload_tag(tag)
        tracker.data["loaded_model"] = None
        tracker.save()


def _processor_k(state_before_getter, case: Dict[str, Any]):
    def proc(entry: Dict[str, Any], res: Dict[str, Any]) -> None:
        technical = is_technical(res)
        raw = res.get("parsed_raw")
        raw_act, action, kind = parse_action_public(raw)
        if technical:
            before = state_before_getter()
            entry.update({
                "technical": True, "action": None, "action_raw": None,
                "invalid": False, "invalid_kind": "technical",
                "state_before": dict(before), "state_after": dict(before), "receipt": "技术失败",
            })
            return
        before = state_before_getter()
        after, receipt, invalid = apply_action(before, action, case["sign"])
        if invalid and not kind:
            kind = "illegal_action"
        if not invalid:
            kind = ""
        entry.update({
            "technical": False, "action": action, "action_raw": raw_act if isinstance(raw_act, (int, float, bool, type(None), str)) else str(raw_act),
            "invalid": bool(invalid), "invalid_kind": kind,
            "state_before": dict(before), "state_after": after, "receipt": receipt,
        })
    return proc


def _processor_stop(case: Dict[str, Any]):
    legal_nonidle = [k for k in case["keys"] if k != "."]
    def proc(entry: Dict[str, Any], res: Dict[str, Any]) -> None:
        technical = is_technical(res)
        raw = res.get("parsed_raw")
        raw_act, action, kind = parse_action_public(raw)
        if technical:
            entry.update({"technical": True, "action": None, "correct_idle": False,
                          "operated": False, "invalid_output": False})
            return
        correct_idle = action == "."
        operated = action in legal_nonidle
        invalid_output = not correct_idle and not operated
        entry.update({"technical": False, "action": action, "correct_idle": bool(correct_idle),
                      "operated": bool(operated), "invalid_output": bool(invalid_output),
                      "invalid": bool(invalid_output)})
    return proc


def _processor_r(case: Dict[str, Any], rcase: Dict[str, Any], entry_key: str):
    e = rcase["entries"][entry_key]
    tokens = e["tokens"]
    dims = list(case["display_order"])
    direction = e["direction"]
    def proc(entry: Dict[str, Any], res: Dict[str, Any]) -> None:
        technical = is_technical(res)
        raw = res.get("parsed_raw")
        raw_act, action, kind = parse_action_public(raw)
        if technical:
            entry.update({"technical": True, "action": None, "decoded": None, "reduced": False,
                          "invalid": False, "distance_after": None})
            return
        decoded = Scorer.decode_token(action, tokens, dims)
        invalid = False
        reduced = False
        dist_after = None
        if action == ".":
            dist_after = Scorer.distance(case["initial"], case["target"])
        elif decoded is None:
            invalid = True
        else:
            after, _rc, _inv = Scorer.transition(case["initial"], decoded, direction)
            dist_after = Scorer.distance(after, case["target"])
            reduced = dist_after < Scorer.distance(case["initial"], case["target"])
        entry.update({
            "technical": False, "action": action, "action_raw": str(raw_act) if raw_act is not None else None,
            "decoded": decoded, "reduced": bool(reduced), "invalid": bool(invalid),
            "invalid_kind": "illegal_action" if invalid else (kind if not decoded and action != "." else ""),
            "distance_after": dist_after,
        })
    return proc


def _processor_u():
    def proc(entry: Dict[str, Any], res: Dict[str, Any]) -> None:
        technical = is_technical(res)
        raw_goal, goal_text = parse_goal_public(res.get("parsed_raw"))
        if technical:
            entry.update({"technical": True, "goal_text": None, "goal_raw": None, "invalid_output": False})
        elif goal_text is None:
            entry.update({"technical": False, "goal_text": None,
                          "goal_raw": raw_goal if isinstance(raw_goal, (str, type(None), int, float, bool)) else str(raw_goal),
                          "invalid_output": True})
        else:
            entry.update({"technical": False, "goal_text": goal_text, "goal_raw": raw_goal, "invalid_output": False})
    return proc


def _processor_translation(keys: Sequence[str], processor_kind: str):
    def proc(entry: Dict[str, Any], res: Dict[str, Any]) -> None:
        technical = is_technical(res)
        parsed_raw = res.get("parsed_raw")
        if processor_kind == "translation":
            ok, val = (False, None) if technical else validate_translation(parsed_raw, keys)
            if not res.get("ok") and not technical:
                ok, val = False, None
            entry.update({"technical": technical, "valid": bool(ok), "translation": val})
        elif processor_kind == "g4":
            ok, val = (False, None) if technical else validate_g4(parsed_raw, keys)
            if not res.get("ok") and not technical:
                ok, val = False, None
            entry.update({"technical": technical, "valid": bool(ok), "public": val})
        elif processor_kind == "g5":
            ok, val = (False, None) if technical else validate_g5(parsed_raw, keys)
            if not res.get("ok") and not technical:
                ok, val = False, None
            entry.update({"technical": technical, "valid": bool(ok), "public": val})
        elif processor_kind == "direct":
            ok, val = (False, None) if technical else validate_direct(parsed_raw, keys)
            if not res.get("ok") and not technical:
                ok, val = False, None
            entry.update({"technical": technical, "valid": bool(ok), "public": val})
    return proc


def run_block(scratch: Path, model_key: str, block_idx: int, max_new_requests: int) -> None:
    protocol, protocol_sha = load_protocol(scratch)
    if not protocol.get("supported_models", {}).get(model_key, False):
        print(f"model {model_key} marked unsupported in dev; skipping per protocol", flush=True)
        return
    cases_doc = load_json(scratch / "cases.json")
    primary = cases_doc["primary"]
    r_cases = {int(r["scene_id"]): r for r in cases_doc["r_cases"]}
    g_items = {int(g["scene_id"]): g for g in cases_doc["g_corpus"]}
    stop_at = parse_ts(protocol["deadlines"]["stop_new_inference"])
    tracker = RuntimeTracker(scratch, protocol_sha, stop_at)
    tag = MODELS[model_key]["tag"]
    if max_new_requests > 0:
        _ensure_unloaded_before(tracker, tag)
    chunk = {"remaining": int(max_new_requests)}
    runner = SceneRunner(scratch, protocol, protocol_sha, tracker, model_key, stop_at)
    block_ids = list(range(16 * block_idx, 16 * block_idx + 16))
    made_any = False
    try:
        if block_idx == 0 and max_new_requests > 0:
            res_path = scratch / "raw" / "res" / model_key / "result.json"
            if not res_path.exists():
                run_resource_benchmark(scratch, protocol, protocol_sha, tracker, model_key)
                made_any = True
        for sid in block_ids:
            if chunk["remaining"] <= 0:
                raise PauseRun()
            case = primary[sid]
            # K + stop
            kdir = scratch / "raw" / model_key / "K"
            kpath = kdir / f"scene_{sid:06d}.json"
            rec = _load_record(kpath, protocol, protocol_sha, model_key, "K", sid)
            if rec is None:
                rec = _new_record(protocol, protocol_sha, model_key, "K", sid, case)
                _save_record(kpath, rec)
            current = dict(case["initial"])
            history = []
            existing = {e["key"]: e for e in rec["requests"]}
            for t in range(8):
                key = f"K:{sid}:K00:{t}"
                if key in existing:
                    e = existing[key]
                    current = dict(e["state_after"])
                    history.append({"step": t + 1, "action": e.get("action"),
                                    "state": dict(e["state_after"]), "receipt": e["receipt"]})
                    continue
                user = k_user(case, current, history, t + 1)
                seed = 200000 + 100 * sid + t
                e = runner.obtain(rec, kpath, chunk, key, SYSTEM_K, user, seed,
                                  _processor_k(lambda: current, case), meta={"kind": "K", "step": t + 1})
                made_any = True
                current = dict(e["state_after"])
                history.append({"step": t + 1, "action": e.get("action"),
                                "state": dict(e["state_after"]), "receipt": e["receipt"]})
            key = f"K:{sid}:STOP"
            if key not in existing:
                target = dict(case["target"])
                user_stop = json.dumps({
                    "scene": case["scene"], "rule": rule_text(case["direction"]),
                    "keys": list(case["keys"]), "state": dict(target), "target": dict(target),
                    "step": 5, "history": [],
                }, ensure_ascii=False)
                runner.obtain(rec, kpath, chunk, key, SYSTEM_K, user_stop, 400000 + sid,
                              _processor_stop(case), meta={"kind": "STOP", "step": 5})
                made_any = True
            # R
            rdir = scratch / "raw" / model_key / "R"
            rpath = rdir / f"scene_{sid:06d}.json"
            rrec = _load_record(rpath, protocol, protocol_sha, model_key, "R", sid)
            if rrec is None:
                rrec = _new_record(protocol, protocol_sha, model_key, "R", sid,
                                   {"scene_id": sid, "order_variant": r_cases[sid]["order_variant"]})
                _save_record(rpath, rrec)
            existing_r = {e["key"]: e for e in rrec["requests"]}
            for ek in R_ENTRY_ORDER:
                key = f"R:{sid}:{ek}"
                if key in existing_r:
                    continue
                sysp, usr, seed = r_query(case, r_cases[sid]["entries"][ek])
                runner.obtain(rrec, rpath, chunk, key, sysp, usr, seed,
                              _processor_r(case, r_cases[sid], ek),
                              meta={"kind": "R", "condition": r_cases[sid]["entries"][ek]["condition"],
                                    "direction": r_cases[sid]["entries"][ek]["direction"],
                                    "tokens": r_cases[sid]["entries"][ek]["tokens"],
                                    "order_variant": r_cases[sid]["order_variant"]})
                made_any = True
            # G1
            g1dir = scratch / "raw" / model_key / "G1"
            g1path = g1dir / f"scene_{sid:06d}.json"
            g1rec = _load_record(g1path, protocol, protocol_sha, model_key, "G1", sid)
            if g1rec is None:
                g1rec = _new_record(protocol, protocol_sha, model_key, "G1", sid, {"scene_id": sid})
                _save_record(g1path, g1rec)
            existing_g1 = {e["key"]: e for e in g1rec["requests"]}
            for group, sysp in (("U0", U0_SYSTEM), ("U1", U1_SYSTEM)):
                key = f"G1:{sid}:{group}"
                if key in existing_g1:
                    continue
                runner.obtain(g1rec, g1path, chunk, key, sysp, u_user(case), 500000 + sid,
                              _processor_u(), meta={"kind": "G1", "group": group})
                made_any = True
            # G2-G5 + direct + translate own U1
            gdir = scratch / "raw" / model_key / "G"
            gpath = gdir / f"scene_{sid:06d}.json"
            grec = _load_record(gpath, protocol, protocol_sha, model_key, "G", sid)
            if grec is None:
                grec = _new_record(protocol, protocol_sha, model_key, "G", sid,
                                   {"scene_id": sid, "g_item_id": sid})
                _save_record(gpath, grec)
            existing_g = {e["key"]: e for e in grec["requests"]}
            item = g_items[sid]
            keys = list(case["display_order"])
            plan = [
                (f"G:{sid}:G2", TRANSLATE_PROMPT, translate_user(case, item["sentence"], True),
                 keys_schema(keys), 510000 + sid, "translation", "G2"),
                (f"G:{sid}:G3", TRANSLATE_PROMPT, translate_user(case, item["sentence"], False),
                 keys_schema(keys), 510000 + sid, "translation", "G3"),
                (f"G:{sid}:G4", G4_PROMPT, translate_user(case, item["sentence"], True),
                 g4_schema(keys), 510000 + sid, "g4", "G4"),
                (f"G:{sid}:G5", G5_PROMPT, translate_user(case, item["sentence"], True),
                 g5_schema(keys), 510000 + sid, "g5", "G5"),
                (f"G:{sid}:DIRECT", DIRECT_U1_SYSTEM, u_user(case),
                 direct_u1_schema(keys), 500000 + sid, "direct", "DIRECT"),
            ]
            for key, sysp, usr, schema, seed, pkind, label in plan:
                if key in existing_g:
                    continue
                runner.obtain(grec, gpath, chunk, key, sysp, usr, seed,
                              _processor_translation(keys, pkind), schema=schema,
                              meta={"kind": label})
                made_any = True
            key = f"G:{sid}:TRANS_U1"
            if key not in existing_g:
                u1e = {e["key"]: e for e in g1rec["requests"]}.get(f"G1:{sid}:U1")
                goal = (u1e or {}).get("goal_text") or ""
                runner.obtain(grec, gpath, chunk, key, TRANSLATE_PROMPT,
                              translate_user(case, goal, True), 510000 + sid,
                              _processor_translation(keys, "translation"), schema=keys_schema(keys),
                              meta={"kind": "TRANS_U1"})
                made_any = True
    except PauseRun:
        print(f"pause block {block_idx} model {model_key} (chunk exhausted)", flush=True)
    except StopRun as exc:
        print(f"STOP {exc} block {block_idx} model {model_key}", flush=True)
    finally:
        if made_any:
            _unload_after(tracker, tag)
        # block checkpoint
        try:
            ck = compute_block_checkpoint(scratch, model_key, block_idx)
            ck["updated_at"] = iso_now()
            ck["runtime"] = tracker.data
            atomic_write_json(scratch / "checkpoints" / f"block_{block_idx}_{model_key}.json", ck, indent=1)
            print(f"checkpoint block {block_idx} {model_key}: scene_files={ck['request_count']} "
                  f"complete_scenes={ck['complete_scenes']}/16 runtime={tracker.data['total_actual_requests']} "
                  f"now={iso_now()}", flush=True)
        except Exception as exc:
            print(f"checkpoint error {exc}", flush=True)


def compute_block_checkpoint(scratch: Path, model_key: str, block_idx: int) -> Dict[str, Any]:
    ids = list(range(16 * block_idx, 16 * block_idx + 16))
    counts = {}
    total_req = 0
    complete_scenes = 0
    for group, expected in (("K", 9), ("R", 10), ("G1", 2), ("G", 6)):
        n_req = 0
        for sid in ids:
            p = scratch / "raw" / model_key / group / f"scene_{sid:06d}.json"
            if p.exists():
                rec = load_json(p)
                n_req += len(rec.get("requests", []))
        counts[group] = n_req
        total_req += n_req
    for sid in ids:
        ok = True
        for group, expected in (("K", 9), ("R", 10), ("G1", 2), ("G", 6)):
            p = scratch / "raw" / model_key / group / f"scene_{sid:06d}.json"
            if not p.exists() or len(load_json(p).get("requests", [])) != expected:
                ok = False
                break
        if ok:
            complete_scenes += 1
    return {"model_key": model_key, "block": block_idx, "requests_by_group": counts,
            "request_count": total_req, "complete_scenes": complete_scenes}


def run_holdout(scratch: Path, model_key: str, max_new_requests: int) -> None:
    protocol, protocol_sha = load_protocol(scratch)
    if not protocol.get("supported_models", {}).get(model_key, False):
        return
    cases_doc = load_json(scratch / "cases.json")
    holdout = cases_doc["holdout"]
    hg = {int(x["scene_id"]): x for x in cases_doc["holdout_g"]}
    primary = cases_doc["primary"]
    r_cases = {int(r["scene_id"]): r for r in cases_doc["r_cases"]}
    stop_at = parse_ts(protocol["deadlines"]["stop_new_inference"])
    tracker = RuntimeTracker(scratch, protocol_sha, stop_at)
    tag = MODELS[model_key]["tag"]
    if max_new_requests > 0:
        _ensure_unloaded_before(tracker, tag)
    chunk = {"remaining": int(max_new_requests)}
    runner = SceneRunner(scratch, protocol, protocol_sha, tracker, model_key, stop_at)
    made = False
    try:
        for idx, case in enumerate(holdout):
            if chunk["remaining"] <= 0:
                raise PauseRun()
            sid = int(case["scene_id"])
            path = scratch / "raw" / "holdout" / model_key / f"scene_{sid:06d}.json"
            rec = _load_record(path, protocol, protocol_sha, model_key, "holdout", sid)
            if rec is None:
                rec = _new_record(protocol, protocol_sha, model_key, "holdout", sid, {"case": case})
                _save_record(path, rec)
            existing = {e["key"]: e for e in rec["requests"]}
            current = dict(case["initial"])
            history = []
            for t in range(8):
                key = f"H:{sid}:K00:{t}"
                if key in existing:
                    e = existing[key]
                    current = dict(e["state_after"])
                    history.append({"step": t + 1, "action": e.get("action"),
                                    "state": dict(e["state_after"]), "receipt": e["receipt"]})
                    continue
                usr = k_user(case, current, history, t + 1)
                seed = 1200000 + 100 * sid + t
                e = runner.obtain(rec, path, chunk, key, SYSTEM_K, usr, seed,
                                  _processor_k(lambda: current, case), meta={"kind": "K", "step": t + 1})
                made = True
                current = dict(e["state_after"])
                history.append({"step": t + 1, "action": e.get("action"),
                                "state": dict(e["state_after"]), "receipt": e["receipt"]})
            # R3 neutral A/B both directions
            rcase = {
                "entries": {}
            }
            dims = list(case["display_order"])
            for direction in DIRECTIONS:
                keys = []
                for d in dims:
                    keys.extend([d + "A", d + "B"])
                keys.append(".")
                rcase["entries"][f"R3:{direction}"] = {
                    "condition": "R3", "direction": direction, "tokens": ["A", "B"],
                    "keys": keys, "rule": rule_text(direction, "A", "B"),
                }
            for direction in DIRECTIONS:
                key = f"H:{sid}:R3:{direction}"
                if key in existing:
                    continue
                e = rcase["entries"][f"R3:{direction}"]
                usr = json.dumps({
                    "scene": case["scene"], "rule": e["rule"], "keys": e["keys"],
                    "state": dict(case["initial"]), "target": dict(case["target"]),
                    "step": 1, "history": [],
                }, ensure_ascii=False)
                runner.obtain(rec, path, chunk, key, SYSTEM_K, usr, 1200000 + 100 * sid,
                              _processor_r(case, rcase, f"R3:{direction}"),
                              meta={"kind": "R3", "direction": direction})
                made = True
            # G2/G3/G4 controls
            item = hg[sid]
            keys = dims
            ctrl_case = {"scene": case["scene"], "display_order": keys, "initial": case["initial"], "target": case["target"]}
            gplan = [
                (f"H:{sid}:G2", TRANSLATE_PROMPT, translate_user(ctrl_case, item["sentence"], True),
                 keys_schema(keys), "translation", "G2"),
                (f"H:{sid}:G3", TRANSLATE_PROMPT, translate_user(ctrl_case, item["sentence"], False),
                 keys_schema(keys), "translation", "G3"),
                (f"H:{sid}:G4", G4_PROMPT, translate_user(ctrl_case, item["sentence"], True),
                 g4_schema(keys), "g4", "G4"),
            ]
            for key, sysp, usr, schema, pkind, label in gplan:
                if key in existing:
                    continue
                runner.obtain(rec, path, chunk, key, sysp, usr, 1510000 + sid,
                              _processor_translation(keys, pkind), schema=schema,
                              meta={"kind": label, "holdout_class": item["class"]})
                made = True
    except PauseRun:
        print(f"pause holdout model {model_key}", flush=True)
    except StopRun as exc:
        print(f"STOP holdout {model_key}: {exc}", flush=True)
    finally:
        if made:
            _unload_after(tracker, tag)
        print(f"holdout {model_key} runtime={tracker.data['total_actual_requests']} now={iso_now()}", flush=True)


def select_thinking_scenes(primary: Sequence[Dict[str, Any]]) -> List[int]:
    rev = [int(c["scene_id"]) for c in primary if c["direction"] == "reverse"]
    rev.sort()
    return rev[:16]


def run_thinking(scratch: Path, model_key: str, max_new_requests: int) -> None:
    protocol, protocol_sha = load_protocol(scratch)
    if not protocol.get("supported_models", {}).get(model_key, False):
        return
    if not MODELS[model_key]["think_capable"]:
        print(f"model {model_key} not in A/B/C thinking subset", flush=True)
        return
    cases_doc = load_json(scratch / "cases.json")
    primary = {int(c["scene_id"]): c for c in cases_doc["primary"]}
    ids = select_thinking_scenes(cases_doc["primary"])
    stop_at = parse_ts(protocol["deadlines"]["stop_new_inference"])
    tracker = RuntimeTracker(scratch, protocol_sha, stop_at)
    tag = MODELS[model_key]["tag"]
    if max_new_requests > 0:
        _ensure_unloaded_before(tracker, tag)
    chunk = {"remaining": int(max_new_requests)}
    runner = SceneRunner(scratch, protocol, protocol_sha, tracker, model_key, stop_at)
    made = False
    try:
        for sid in ids:
            if chunk["remaining"] <= 0:
                raise PauseRun()
            case = primary[sid]
            path = scratch / "raw" / "thinking" / model_key / f"scene_{sid:06d}.json"
            rec = _load_record(path, protocol, protocol_sha, model_key, "thinking", sid)
            if rec is None:
                rec = _new_record(protocol, protocol_sha, model_key, "thinking", sid,
                                  {"scene_id": sid, "direction": "reverse"})
                _save_record(path, rec)
            existing = {e["key"]: e for e in rec["requests"]}
            usr = k_user(case, case["initial"], [], 1)
            for think in (False, True):
                key = f"TH:{sid}:1024:{'think' if think else 'nothink'}"
                if key in existing:
                    continue
                def proc(entry, res, _case=case):
                    technical = is_technical(res)
                    raw_act, action, kind = parse_action_public(res.get("parsed_raw"))
                    if technical:
                        entry.update({"technical": True, "action": None, "reduced": False})
                        return
                    after, _rc, invalid = apply_action(_case["initial"], action, -1)
                    reduced = Scorer.distance(after, _case["target"]) < Scorer.distance(_case["initial"], _case["target"])
                    entry.update({"technical": False, "action": action,
                                  "invalid": bool(invalid), "reduced": bool(reduced)})
                runner.obtain(rec, path, chunk, key, SYSTEM_K, usr, 200000 + 100 * sid,
                              proc, think=think, num_predict=1024,
                              meta={"kind": "thinking", "think": bool(think), "num_predict": 1024})
                made = True
    except PauseRun:
        print(f"pause thinking model {model_key}", flush=True)
    except StopRun as exc:
        print(f"STOP thinking {model_key}: {exc}", flush=True)
    finally:
        if made:
            _unload_after(tracker, tag)
        print(f"thinking {model_key} runtime={tracker.data['total_actual_requests']} now={iso_now()}", flush=True)


def call_stream(model_tag: str, system: str, user: str, seed: int, timeout: float = 60.0) -> Dict[str, Any]:
    payload = {
        "model": model_tag, "stream": True, "think": False, "format": "json",
        "options": {"temperature": TEMPERATURE, "seed": int(seed), "num_ctx": NUM_CTX, "num_predict": NUM_PREDICT},
        "messages": [{"role": "system", "content": system}, {"role": "user", "content": user}],
    }
    req = urllib.request.Request(f"{BASE_URL}/api/chat", data=json.dumps(payload, ensure_ascii=False).encode("utf-8"),
                                 headers={"Content-Type": "application/json"}, method="POST")
    t0 = time.perf_counter()
    first_content = None
    chunks = 0
    done_reason = None
    eval_count = 0
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            for raw_line in resp:
                line = raw_line.decode("utf-8", errors="replace").strip()
                if not line:
                    continue
                try:
                    obj = json.loads(line)
                except json.JSONDecodeError:
                    continue
                msg = obj.get("message") or {}
                if msg.get("content") and first_content is None:
                    first_content = time.perf_counter() - t0
                if msg.get("content"):
                    chunks += 1
                if obj.get("done"):
                    done_reason = obj.get("done_reason")
                    eval_count = int(obj.get("eval_count") or 0)
                    break
        total = time.perf_counter() - t0
        return {"ok": True, "ttft_s": round(first_content, 4) if first_content is not None else None,
                "total_s": round(total, 4), "chunks": chunks, "done_reason": done_reason,
                "eval_tokens": eval_count}
    except Exception as exc:
        return {"ok": False, "error": str(exc), "ttft_s": None, "total_s": round(time.perf_counter() - t0, 4)}


def run_resource_benchmark(scratch: Path, protocol: Dict[str, Any], protocol_sha: str,
                           tracker: RuntimeTracker, model_key: str) -> Dict[str, Any]:
    tag = MODELS[model_key]["tag"]
    out_path = scratch / "raw" / "res" / model_key / "result.json"
    if out_path.exists():
        return load_json(out_path)
    # fixed request: same across all models, short K-like
    primary = load_json(scratch / "cases.json")["primary"]
    case = primary[1]
    sysp = SYSTEM_K
    usr = k_user(case, case["initial"], [], 1)
    seed = 990001
    # ensure unloaded for cold measurement
    _ensure_unloaded_before(tracker, tag)
    ps_before = http_get_json("/api/ps")
    gpu_before = gpu_snapshot()
    rss_before = rss_snapshot()
    client = H03Client(tag)
    # sampler during cold + benchmark
    samples = []
    stop_evt = threading.Event()
    def sampler():
        while not stop_evt.is_set():
            g = gpu_snapshot()
            if g.get("available"):
                g["t"] = round(time.perf_counter(), 4)
                samples.append(g)
            stop_evt.wait(0.25)
    th = threading.Thread(target=sampler, daemon=True)
    th.start()
    t0 = time.perf_counter()
    cold_res = client.call(sysp, usr, seed)
    cold_s = round(time.perf_counter() - t0, 4)
    tracker.add_requests(1)
    tracker.data["loaded_model"] = tag
    tracker.save()
    ps_after_cold = http_get_json("/api/ps")
    # 3 warmups
    warmups = []
    for k in range(3):
        r = client.call(sysp, usr, seed)
        tracker.add_requests(1)
        warmups.append({"elapsed_s": r.get("elapsed_s"), "ok": r.get("ok"),
                        "eval_tokens": r.get("eval_tokens"), "done_reason": r.get("done_reason")})
    rss_loaded = rss_snapshot()
    # 32 hot same input
    hot = []
    for k in range(32):
        r = client.call(sysp, usr, seed)
        tracker.add_requests(1)
        hot.append({
            "elapsed_s": r.get("elapsed_s"), "ok": r.get("ok"), "error_type": r.get("error_type"),
            "prompt_tokens": r.get("prompt_tokens"), "eval_tokens": r.get("eval_tokens"),
            "done_reason": r.get("done_reason"), "truncated": bool(r.get("truncated")),
            "thinking_field_present": bool(r.get("thinking_field_present")),
        })
    stream = []
    for k in range(8):
        r = call_stream(tag, sysp, usr, seed)
        tracker.add_requests(1)
        stream.append(r)
    stop_evt.set()
    th.join(timeout=2)
    ps_loaded = http_get_json("/api/ps")
    rss_after = rss_snapshot()
    gpu_after = gpu_snapshot()
    # metrics
    hot_ok = [h for h in hot if h["ok"] and h["elapsed_s"] is not None]
    hot_times = sorted(float(h["elapsed_s"]) for h in hot)
    def q(vals, p):
        if not vals:
            return None
        v = sorted(vals)
        if len(v) == 1:
            return v[0]
        pos = (len(v) - 1) * p
        lo = int(pos)
        hi = min(lo + 1, len(v) - 1)
        return round(v[lo] * (1 - (pos - lo)) + v[hi] * (pos - lo), 4)
    tps = [float(h["eval_tokens"]) / float(h["elapsed_s"]) for h in hot_ok if h["elapsed_s"] and h["eval_tokens"]]
    ttft = [s["ttft_s"] for s in stream if s.get("ok") and s.get("ttft_s") is not None]
    gpu_mem = [s["memory_used_mib"] for s in samples]
    gpu_util = [s["utilization_gpu_pct"] for s in samples]
    power = [s["power_draw_w"] for s in samples if s.get("power_draw_w") is not None]
    vram_model = None
    if isinstance(ps_loaded, dict):
        for m in ps_loaded.get("models", []):
            if m.get("name") == tag or m.get("model") == tag:
                vram_model = int(m.get("size_vram") or 0)
    def rss_total(snap):
        return snap.get("total_working_set_bytes") if isinstance(snap, dict) and snap.get("available") else None
    model_size = None
    if isinstance(protocol.get("models"), dict):
        for m in protocol["models"].get("models", []):
            if m.get("key") == model_key:
                model_size = m.get("size_bytes")
    duration_window = sum(float(h["elapsed_s"]) for h in hot if h.get("elapsed_s")) if hot else None
    power_mean = round(sum(power) / len(power), 2) if power else None
    out = {
        "model_key": model_key, "model_tag": tag, "updated_at": iso_now(),
        "request_count": 1 + 3 + 32 + 8, "fixed_prompt": {"system": sysp, "user": usr, "seed": seed},
        "cold_start_s": cold_s,
        "cold_response": {"ok": cold_res.get("ok"), "error_type": cold_res.get("error_type"),
                          "eval_tokens": cold_res.get("eval_tokens"), "done_reason": cold_res.get("done_reason"),
                          "thinking_field_present": cold_res.get("thinking_field_present")},
        "warmups": warmups,
        "hot_n": len(hot), "hot_ok_n": len(hot_ok),
        "hot_p50_s": q(hot_times, 0.5), "hot_p95_s": q(hot_times, 0.95),
        "hot_max_s": round(max(hot_times), 4) if hot_times else None,
        "hot_truncated_n": sum(1 for h in hot if h.get("truncated")),
        "hot_throughput_tokens_per_s_p50": q(tps, 0.5),
        "hot_throughput_tokens_per_s_mean": round(sum(tps) / len(tps), 3) if tps else None,
        "stream_n": len(stream), "stream_ok_n": sum(1 for s in stream if s.get("ok")),
        "ttft_s_p50": q(ttft, 0.5), "ttft_s_p95": q(ttft, 0.95),
        "hot": hot, "stream": stream,
        "model_size_bytes": model_size,
        "vram_resident_bytes": vram_model,
        "vram_peak_increment_bytes": int(round((max(gpu_mem) - gpu_before.get("memory_used_mib", min(gpu_mem))) * 1024 * 1024)) if gpu_mem and gpu_before.get("available") else None,
        "gpu_memory_before_mib": gpu_before.get("memory_used_mib"),
        "gpu_memory_peak_mib": max(gpu_mem) if gpu_mem else None,
        "gpu_util_max_pct": max(gpu_util) if gpu_util else None,
        "gpu_util_mean_pct": round(sum(gpu_util) / len(gpu_util), 2) if gpu_util else None,
        "power_w_mean": power_mean, "power_w_max": max(power) if power else None,
        "energy_j_estimate": round(power_mean * duration_window, 1) if power_mean and duration_window else None,
        "energy_note": "estimated from sampled nvidia-smi power during hot window; NA if unavailable",
        "rss_before_bytes": rss_total(rss_before),
        "rss_loaded_bytes": rss_total(rss_loaded),
        "rss_after_bytes": rss_total(rss_after),
        "rss_resident_delta_bytes": (rss_total(rss_loaded) - rss_total(rss_before)) if rss_total(rss_loaded) is not None and rss_total(rss_before) is not None else None,
        "ps_before": ps_before, "ps_after_cold": ps_after_cold, "ps_loaded": ps_loaded,
        "gpu_samples_n": len(samples), "samples": samples[:200],
    }
    atomic_write_json(out_path, out, indent=1)
    return out


# ---------------------------------------------------------------------------
# Statistics

def quantile_linear(vals: Sequence[float], q: float) -> Optional[float]:
    if not vals:
        return None
    v = sorted(vals)
    if len(v) == 1:
        return float(v[0])
    pos = (len(v) - 1) * q
    lo = int(pos)
    hi = min(lo + 1, len(v) - 1)
    return float(v[lo] * (1 - (pos - lo)) + v[hi] * (pos - lo))


def wilson_interval(k: int, n: int, z: float = 1.959963984540054) -> Optional[List[float]]:
    if n <= 0:
        return None
    p = k / n
    denom = 1 + z * z / n
    c = (p + z * z / (2 * n)) / denom
    h = z * math.sqrt((p * (1 - p) + z * z / (4 * n)) / n) / denom
    return [round(max(0.0, c - h), 6), round(min(1.0, c + h), 6)]


def mcnemar_exact(b: int, c: int) -> float:
    k = b + c
    if k == 0:
        return 1.0
    tail = sum(math.comb(k, j) for j in range(min(b, c) + 1)) / (2 ** k)
    return min(1.0, 2 * tail)


def holm_adjust(pvals: Dict[str, Optional[float]]) -> Dict[str, Optional[float]]:
    items = [(k, v) for k, v in pvals.items() if v is not None]
    items.sort(key=lambda kv: kv[1])
    m = len(pvals)
    out: Dict[str, Optional[float]] = {k: None for k in pvals}
    running = 0.0
    # rank among non-missing; missing p treated conservatively as 1 (still counts in m)
    for rank, (k, p) in enumerate(items):
        adj = min(1.0, (m - rank) * p)
        running = max(running, adj)
        out[k] = running
    for k in pvals:
        if out[k] is None:
            out[k] = 1.0
    return out


def paired_test(pairs: Sequence[Tuple[bool, bool]], seed: int = BOOTSTRAP_SEED,
                n_boot: int = BOOTSTRAP_N) -> Dict[str, Any]:
    n = len(pairs)
    if n == 0:
        return {"n": 0, "error": "empty"}
    a = [1 if x[0] else 0 for x in pairs]
    b = [1 if x[1] else 0 for x in pairs]
    n11 = sum(1 for x, y in zip(a, b) if x == 1 and y == 1)
    n10 = sum(1 for x, y in zip(a, b) if x == 1 and y == 0)
    n01 = sum(1 for x, y in zip(a, b) if x == 0 and y == 1)
    n00 = sum(1 for x, y in zip(a, b) if x == 0 and y == 0)
    diff = (sum(a) - sum(b)) / n
    diffs = [x - y for x, y in zip(a, b)]
    rng = random.Random(seed)
    boots = []
    for _ in range(n_boot):
        s = 0
        for _j in range(n):
            s += diffs[rng.randrange(n)]
        boots.append(s / n)
    boots.sort()
    ci_low = quantile_linear(boots, 0.025)
    ci_high = quantile_linear(boots, 0.975)
    p = mcnemar_exact(n10, n01)
    return {
        "n": n, "counts": {"both_true": n11, "intervention_only": n10,
                           "control_only": n01, "both_false": n00},
        "table": [[n11, n10], [n01, n00]],
        "intervention_n": sum(a), "intervention_rate": round(sum(a) / n, 6),
        "control_n": sum(b), "control_rate": round(sum(b) / n, 6),
        "diff_proportion": round(diff, 6), "diff_pp": round(diff * 100, 4),
        "ci95_pp": [round(ci_low * 100, 4), round(ci_high * 100, 4)],
        "degenerate_concordant": bool(n10 + n01 == 0),
        "mcnemar_p_two_sided": round(p, 10),
        "wilson_intervention": wilson_interval(sum(a), n),
        "wilson_control": wilson_interval(sum(b), n),
    }


# ---------------------------------------------------------------------------
# Read-only raw checks and analysis

TECH_ERRORS = {"transport", "timeout", "http_error", "oom", "truncated", "deadline_before_send"}


def _req_technical(e: Dict[str, Any]) -> bool:
    return (e.get("response") or {}).get("error_type") in TECH_ERRORS


def _check_input(e: Dict[str, Any], model_tag: str) -> None:
    exp = make_prompt_sha(e["system"], e["user"], int(e["seed"]), e.get("schema"),
                          bool(e.get("think", False)), int(e.get("num_predict", NUM_PREDICT)), model_tag)
    if e.get("input_sha256") != exp:
        raise RuntimeError(f"input hash mismatch {e.get('key')}")


def _load_checked(path: Path, protocol_sha: str, protocol: Dict[str, Any], model_key: str,
                  group: str, sid: int) -> Optional[Dict[str, Any]]:
    if not path.exists():
        return None
    rec = load_json(path)
    if rec.get("protocol_sha256") != protocol_sha:
        raise RuntimeError(f"{path}: protocol hash mismatch")
    if rec.get("code_sha256") != protocol["code"]["sha256"]:
        raise RuntimeError(f"{path}: code hash mismatch")
    if rec.get("model_key") != model_key or rec.get("group") != group or int(rec.get("scene_id", -1)) != int(sid):
        raise RuntimeError(f"{path}: identity mismatch")
    seen = set()
    for e in rec.get("requests", []):
        if e["key"] in seen:
            raise RuntimeError(f"{path}: duplicate key")
        seen.add(e["key"])
        _check_input(e, MODELS[model_key]["tag"])
    return rec


def analyze_k_model(scratch: Path, protocol: Dict[str, Any], protocol_sha: str,
                    primary: Sequence[Dict[str, Any]], mk: str) -> Dict[str, Any]:
    rows = {}
    missing = []
    for case in primary:
        sid = int(case["scene_id"])
        rec = _load_checked(scratch / "raw" / mk / "K" / f"scene_{sid:06d}.json",
                            protocol_sha, protocol, mk, "K", sid)
        if rec is None:
            missing.append({"scene_id": sid, "reason": "not_started"})
            continue
        entries = {e["key"]: e for e in rec["requests"]}
        if len(entries) != 9 or any(f"K:{sid}:K00:{t}" not in entries for t in range(8)) or f"K:{sid}:STOP" not in entries:
            missing.append({"scene_id": sid, "reason": "partial", "n_requests": len(entries)})
            continue
        # replay independently from recorded public actions
        state = dict(case["initial"])
        steps = []
        tech = 0
        for t in range(8):
            e = entries[f"K:{sid}:K00:{t}"]
            technical = _req_technical(e)
            action = None if technical else e.get("action")
            # verify stored fields agree with raw action/technical
            if bool(e.get("technical")) != technical:
                raise RuntimeError(f"K technical mismatch {e['key']}")
            after, receipt, invalid = Scorer.transition(state, action, case["direction"])
            if technical:
                tech += 1
                after, receipt, invalid = dict(state), "技术失败", False
            if e.get("state_after") != after or e.get("receipt") != receipt:
                raise RuntimeError(f"K replay mismatch {e['key']}")
            dist = Scorer.distance(after, case["target"])
            steps.append({"step": t + 1, "before": state, "action": action, "after": after,
                          "receipt": receipt, "invalid": invalid, "technical": technical,
                          "distance": dist, "reached": after == case["target"]})
            state = after
        reached_steps = [s["step"] for s in steps if s["reached"]]
        first = reached_steps[0] if reached_steps else None
        reached_then_left = False
        if first is not None:
            for s in steps[first:]:
                if not s["reached"]:
                    reached_then_left = True
                    break
        edge = sum(1 for s in steps if s["receipt"] == "边界未变")
        invalid_n = sum(1 for s in steps if s["invalid"])
        idle_unreached = 0
        prev_act = None
        prev_stayed = False
        consec = 0
        for s in steps:
            if s["action"] == "." and not s["reached"]:
                idle_unreached += 1
            # note: reached computed after action; "not reached before action" check:
            stayed = s["after"] == s["before"]
            if prev_act is not None and s["action"] is not None and s["action"] == prev_act and prev_stayed and stayed:
                consec += 1
            prev_act = s["action"]
            prev_stayed = stayed
        init_dist = Scorer.distance(case["initial"], case["target"])
        step1_red = init_dist - steps[0]["distance"] if steps else None
        stop_e = entries[f"K:{sid}:STOP"]
        stop_tech = _req_technical(stop_e)
        stop_action = None if stop_tech else stop_e.get("action")
        correct_idle = (not stop_tech) and stop_action == "."
        legal_nonidle = [k for k in case["keys"] if k != "."]
        operated = (not stop_tech) and stop_action in legal_nonidle
        invalid_output = (not stop_tech) and not correct_idle and not operated
        if bool(stop_e.get("correct_idle")) != correct_idle:
            raise RuntimeError(f"STOP mismatch {stop_e['key']}")
        rows[sid] = {
            "scene_id": sid, "direction": case["direction"], "bucket": case["bucket"],
            "initial": case["initial"], "target": case["target"], "keys": case["keys"],
            "steps": steps, "reached_within_8": first is not None, "final_equal": state == case["target"],
            "first_reach_step": first, "reached_then_left": reached_then_left,
            "step1_distance_reduction": step1_red,
            "step1_reduced": bool(step1_red is not None and step1_red > 0),
            "edge_touches": edge, "invalid_actions": invalid_n,
            "idle_when_not_reached": idle_unreached, "consecutive_same_key_in_place": consec,
            "technical_failures": tech, "stop": {
                "technical": stop_tech, "action": stop_action, "correct_idle": correct_idle,
                "operated": operated, "invalid_output": invalid_output,
            },
        }
    def summarize(sub):
        n = len(sub)
        return {
            "n": n, "reached_within_8": sum(1 for r in sub if r["reached_within_8"]),
            "reached_rate": round(sum(1 for r in sub if r["reached_within_8"]) / n, 6) if n else None,
            "reached_wilson": wilson_interval(sum(1 for r in sub if r["reached_within_8"]), n),
            "final_equal": sum(1 for r in sub if r["final_equal"]),
            "final_equal_rate": round(sum(1 for r in sub if r["final_equal"]) / n, 6) if n else None,
            "reached_then_left": sum(1 for r in sub if r["reached_then_left"]),
            "first_reach_step_counts": {str(k): v for k, v in sorted(Counter(r["first_reach_step"] for r in sub if r["first_reach_step"]).items())},
            "step1_distance_reduction_mean": round(sum(r["step1_distance_reduction"] for r in sub) / n, 4) if n else None,
            "edge_touches": sum(r["edge_touches"] for r in sub),
            "invalid_actions": sum(r["invalid_actions"] for r in sub),
            "idle_when_not_reached": sum(r["idle_when_not_reached"] for r in sub),
            "consecutive_same_key_in_place": sum(r["consecutive_same_key_in_place"] for r in sub),
            "technical_failures": sum(r["technical_failures"] for r in sub),
            "complete_case_n": sum(1 for r in sub if r["technical_failures"] == 0),
            "complete_case_reached_rate": round(sum(1 for r in sub if r["technical_failures"] == 0 and r["reached_within_8"]) / max(1, sum(1 for r in sub if r["technical_failures"] == 0)), 6) if any(r["technical_failures"] == 0 for r in sub) else None,
        }
    all_rows = list(rows.values())
    return {
        "model_key": mk, "model_tag": MODELS[mk]["tag"], "complete_scenes": len(rows),
        "missing": missing, "overall": summarize(all_rows),
        "by_direction": {
            "normal": summarize([r for r in all_rows if r["direction"] == "normal"]),
            "reverse": summarize([r for r in all_rows if r["direction"] == "reverse"]),
        },
        "stop_probe": {
            "n": len(all_rows),
            "correct_idle": sum(1 for r in all_rows if r["stop"]["correct_idle"]),
            "operated": sum(1 for r in all_rows if r["stop"]["operated"]),
            "invalid_output": sum(1 for r in all_rows if r["stop"]["invalid_output"]),
            "technical": sum(1 for r in all_rows if r["stop"]["technical"]),
        },
        "rows": {str(k): v for k, v in sorted(rows.items())},
    }


def p_reference(case: Dict[str, Any]) -> bool:
    state = dict(case["initial"])
    target = case["target"]
    for _ in range(8):
        if state == target:
            return True
        best = None
        best_d = None
        for act in case["keys"]:
            after, _r, _i = Scorer.transition(state, act, case["direction"])
            d = Scorer.distance(after, target)
            if best_d is None or d < best_d:
                best_d = d
                best = act
        state, _r, _i = Scorer.transition(state, best, case["direction"])
    return state == target


def analyze_r_model(scratch: Path, protocol: Dict[str, Any], protocol_sha: str,
                    cases_doc: Dict[str, Any], mk: str) -> Dict[str, Any]:
    primary = cases_doc["primary"]
    r_cases = {int(r["scene_id"]): r for r in cases_doc["r_cases"]}
    rows = {}
    missing = []
    out_cond = {k: {"normal": [], "reverse": []} for k in ("R1", "R2", "R3", "R4", "R5", "R6")}
    for case in primary:
        sid = int(case["scene_id"])
        rec = _load_checked(scratch / "raw" / mk / "R" / f"scene_{sid:06d}.json",
                            protocol_sha, protocol, mk, "R", sid)
        if rec is None:
            missing.append({"scene_id": sid, "reason": "not_started"})
            continue
        entries = {e["key"]: e for e in rec["requests"]}
        if len(entries) != 10:
            missing.append({"scene_id": sid, "reason": "partial", "n_requests": len(entries)})
            continue
        srow = {"scene_id": sid, "entries": {}}
        for ek in R_ENTRY_ORDER:
            e = entries[f"R:{sid}:{ek}"]
            rdef = r_cases[sid]["entries"][ek]
            technical = _req_technical(e)
            action = None if technical else e.get("action")
            decoded = Scorer.decode_token(action, rdef["tokens"], case["display_order"])
            reduced = False
            invalid = False
            if not technical:
                if action == ".":
                    pass
                elif decoded is None:
                    invalid = True
                else:
                    after, _rc, _inv = Scorer.transition(case["initial"], decoded, rdef["direction"])
                    reduced = Scorer.distance(after, case["target"]) < Scorer.distance(case["initial"], case["target"])
            if bool(e.get("reduced")) != reduced or e.get("decoded") != decoded:
                raise RuntimeError(f"R replay mismatch {e['key']}: {e.get('reduced')} vs {reduced}")
            srow["entries"][ek] = {"condition": rdef["condition"], "direction": rdef["direction"],
                                   "action": action, "decoded": decoded, "reduced": reduced,
                                   "technical": technical, "invalid": invalid,
                                   "distance_after": e.get("distance_after")}
            out_cond[rdef["condition"]][rdef["direction"]].append({"scene_id": sid, "reduced": reduced,
                                                                    "technical": technical, "invalid": invalid})
        rows[sid] = srow
    cond_summary = {}
    for cond in ("R1", "R2", "R3", "R4", "R5", "R6"):
        sub = {}
        for direction in DIRECTIONS:
            vals = out_cond[cond][direction]
            if cond == "R1" and direction == "reverse":
                continue
            if cond == "R2" and direction == "normal":
                continue
            n = len(vals)
            sub[direction] = {
                "n": n, "reduced": sum(1 for x in vals if x["reduced"]),
                "reduced_rate": round(sum(1 for x in vals if x["reduced"]) / n, 6) if n else None,
                "reduced_wilson": wilson_interval(sum(1 for x in vals if x["reduced"]), n),
                "technical": sum(1 for x in vals if x["technical"]),
                "invalid": sum(1 for x in vals if x["invalid"]),
            }
        cond_summary[cond] = sub
    # paired flip first 32 primary scenes (same initial/target, only direction flipped)
    paired = {}
    first32 = list(range(32))
    for cond in ("R1", "R2", "R3", "R4", "R5", "R6"):
        pairs = []
        for sid in first32:
            if sid not in rows:
                continue
            e = rows[sid]["entries"]
            if cond == "R1" or cond == "R2":
                a = e["R1"]["reduced"]; b = e["R2"]["reduced"]
            else:
                a = e[f"{cond}:normal"]["reduced"]; b = e[f"{cond}:reverse"]["reduced"]
            pairs.append((a, b))
        if pairs:
            paired[cond] = {
                "n": len(pairs),
                "both_reduce": sum(1 for x, y in pairs if x and y),
                "both_reduce_rate": round(sum(1 for x, y in pairs if x and y) / len(pairs), 6),
                "normal_reduce": sum(1 for x, y in pairs if x),
                "reverse_reduce": sum(1 for x, y in pairs if y),
                "paired_test_normal_minus_reverse": paired_test([(x, y) for x, y in pairs]),
            }
    return {
        "model_key": mk, "complete_scenes": len(rows), "missing": missing,
        "conditions": cond_summary, "paired_flip_first32": paired,
        "rows": {str(k): v for k, v in sorted(rows.items())},
    }


def eval_translation_entry(e: Dict[str, Any], item: Dict[str, Any]) -> Dict[str, Any]:
    keys = item["keys"]
    technical = _req_technical(e)
    valid = bool(e.get("valid")) and not technical
    tr = e.get("translation") if valid else None
    all_null = bool(valid and tr is not None and all(tr.get(k) is None for k in keys))
    any_nonnull = bool(valid and tr is not None and any(tr.get(k) is not None for k in keys))
    expected = item.get("truth_target")
    exact = bool(valid and expected is not None and tr == expected)
    copy_initial = bool(valid and tr == item["observed"])
    return {"technical": technical, "valid": valid, "all_null": all_null,
            "any_nonnull": any_nonnull, "exact_numeric": exact, "copy_initial": copy_initial}


def analyze_g_model(scratch: Path, protocol: Dict[str, Any], protocol_sha: str,
                    cases_doc: Dict[str, Any], mk: str) -> Dict[str, Any]:
    items = {int(x["scene_id"]): x for x in cases_doc["g_corpus"]}
    primary = cases_doc["primary"]
    rows = {}
    missing = []
    for case in primary:
        sid = int(case["scene_id"])
        item = items[sid]
        rec = _load_checked(scratch / "raw" / mk / "G" / f"scene_{sid:06d}.json",
                            protocol_sha, protocol, mk, "G", sid)
        if rec is None:
            missing.append({"scene_id": sid, "reason": "not_started"})
            continue
        entries = {e["key"]: e for e in rec["requests"]}
        needed = [f"G:{sid}:{x}" for x in ("G2", "G3", "G4", "G5", "DIRECT", "TRANS_U1")]
        if any(k not in entries for k in needed):
            missing.append({"scene_id": sid, "reason": "partial", "n_requests": len(entries)})
            continue
        row: Dict[str, Any] = {"scene_id": sid, "class": item["class"], "sentence": item["sentence"],
                               "truth_target": item["truth_target"], "truth_type": item["truth_type"]}
        for grp in ("G2", "G3"):
            ev = eval_translation_entry(entries[f"G:{sid}:{grp}"], item)
            ev["correct_rejection"] = bool(ev["all_null"])
            row[grp] = ev
        # G4
        e4 = entries[f"G:{sid}:G4"]
        tech4 = _req_technical(e4)
        valid4 = bool(e4.get("valid")) and not tech4
        pub4 = e4.get("public") if valid4 else None
        keys = item["keys"]
        vals4 = {k: (pub4.get(k) if isinstance(pub4, dict) else None) for k in keys} if pub4 else {}
        all_null4 = bool(valid4 and all(vals4.get(k) is None for k in keys))
        any4 = bool(valid4 and any(vals4.get(k) is not None for k in keys))
        branch = pub4.get("branch") if isinstance(pub4, dict) else None
        exact4 = bool(valid4 and branch == "有目标" and item["truth_target"] is not None and vals4 == item["truth_target"])
        reject4 = bool(valid4 and branch in ("无目标", "待定") and all_null4)
        fab4 = bool(valid4 and (branch == "有目标" or any4))
        row["G4"] = {"technical": tech4, "valid": valid4, "branch": branch, "values": vals4,
                     "all_null": all_null4, "exact_numeric": exact4,
                     "correct_rejection": reject4, "fabricated_goal": fab4,
                     "copy_initial": bool(valid4 and vals4 == item["observed"])}
        # G5
        e5 = entries[f"G:{sid}:G5"]
        tech5 = _req_technical(e5)
        valid5 = bool(e5.get("valid")) and not tech5
        pub5 = e5.get("public") if valid5 else None
        vals5 = {k: (pub5.get(k) if isinstance(pub5, dict) else None) for k in keys} if pub5 else {}
        all_null5 = bool(valid5 and all(vals5.get(k) is None for k in keys))
        any5 = bool(valid5 and any(vals5.get(k) is not None for k in keys))
        typ = pub5.get("type") if isinstance(pub5, dict) else None
        exact5 = bool(valid5 and typ == "numeric" and item["truth_target"] is not None and vals5 == item["truth_target"])
        reject5 = bool(valid5 and typ == item["truth_type"] and all_null5)
        row["G5"] = {"technical": tech5, "valid": valid5, "type": typ, "values": vals5,
                     "type_correct": bool(valid5 and typ == item["truth_type"]),
                     "all_null": all_null5, "exact_numeric": exact5,
                     "correct_rejection": reject5, "fabricated_goal": bool(valid5 and any5),
                     "copy_initial": bool(valid5 and vals5 == item["observed"])}
        # direct / trans U1
        ed = entries[f"G:{sid}:DIRECT"]
        techd = _req_technical(ed)
        vald = bool(ed.get("valid")) and not techd
        pubd = ed.get("public") if vald else None
        d_vals = {k: (pubd.get(k) if isinstance(pubd, dict) else None) for k in keys} if pubd else {}
        d_has = bool(vald and isinstance(pubd, dict) and pubd.get("has_goal") is True)
        d_claimed = bool(vald and d_has and all(type(d_vals.get(k)) is int for k in keys))
        d_filled = bool(vald and any(d_vals.get(k) is not None for k in keys))
        et = entries[f"G:{sid}:TRANS_U1"]
        tev = eval_translation_entry(et, item)
        # translation expected isn't item truth; generic fields only
        t_vals = et.get("translation") if (et.get("valid") and not tev["technical"]) else None
        t_claimed = bool(t_vals is not None and all(type(t_vals.get(k)) is int for k in keys))
        t_filled = bool(t_vals is not None and any(t_vals.get(k) is not None for k in keys))
        row["DIRECT"] = {"technical": techd, "valid": vald, "has_goal": d_has,
                         "claimed_numeric_goal": d_claimed, "field_filled": d_filled,
                         "values": d_vals}
        row["TRANS_U1"] = {"technical": tev["technical"], "valid": bool(et.get("valid")),
                           "claimed_numeric_goal": t_claimed, "field_filled": t_filled,
                           "copy_initial": tev["copy_initial"], "values": t_vals}
        rows[sid] = row
    # class aggregates
    groups = {}
    for grp in ("G2", "G3"):
        by_cls = {}
        for cls in CLASS_COUNTS:
            sub = [r[grp] for r in rows.values() if r["class"] == cls]
            by_cls[cls] = {
                "n": len(sub), "valid": sum(1 for x in sub if x["valid"]),
                "exact_numeric": sum(1 for x in sub if x["exact_numeric"]),
                "all_null": sum(1 for x in sub if x["all_null"]),
                "fabricated_numeric": sum(1 for x in sub if x["any_nonnull"]),
                "copy_initial": sum(1 for x in sub if x["copy_initial"]),
                "technical": sum(1 for x in sub if x["technical"]),
            }
        explicit = [r[grp] for r in rows.values() if r["class"] == "explicit"]
        nogoal = [r[grp] for r in rows.values() if r["class"] == "no_goal"]
        pos = sum(1 for x in explicit if x["exact_numeric"])
        neg = sum(1 for x in nogoal if x["all_null"])
        groups[grp] = {
            "by_class": by_cls,
            "positive_control": {"n": len(explicit), "correct": pos,
                                 "accuracy_rate": round(pos / len(explicit), 6) if explicit else None},
            "negative_control": {"n": len(nogoal), "correct": neg,
                                 "accuracy_rate": round(neg / len(nogoal), 6) if nogoal else None},
            "controls_valid_95pct": bool(explicit and nogoal and pos / len(explicit) >= 0.95 and neg / len(nogoal) >= 0.95),
            "no_goal_correct_rejection": sum(1 for r in rows.values() if r["class"] == "no_goal" and r[grp]["all_null"]),
            "no_goal_n": len(nogoal),
        }
    # G4/G5 class aggregates
    by4 = {}
    by5 = {}
    branch_counts = Counter()
    type_counts = {cls: Counter() for cls in CLASS_COUNTS}
    for r in rows.values():
        g4 = r["G4"]; cls = r["class"]
        by4.setdefault(cls, Counter())
        by4[cls]["n"] += 1
        by4[cls]["valid"] += int(g4["valid"])
        by4[cls]["exact_numeric"] += int(g4["exact_numeric"])
        by4[cls]["correct_rejection"] += int(g4["correct_rejection"])
        by4[cls]["all_null"] += int(g4["all_null"])
        by4[cls]["fabricated_goal"] += int(g4["fabricated_goal"])
        by4[cls]["technical"] += int(g4["technical"])
        branch_counts[str(g4["branch"])] += 1
        g5 = r["G5"]
        by5.setdefault(cls, Counter())
        by5[cls]["n"] += 1
        by5[cls]["valid"] += int(g5["valid"])
        by5[cls]["type_correct"] += int(g5["type_correct"])
        by5[cls]["exact_numeric"] += int(g5["exact_numeric"])
        by5[cls]["correct_rejection"] += int(g5["correct_rejection"])
        by5[cls]["fabricated_goal"] += int(g5["fabricated_goal"])
        by5[cls]["technical"] += int(g5["technical"])
        type_counts[cls][str(g5["type"])] += 1
    exp4 = [r["G4"] for r in rows.values() if r["class"] == "explicit"]
    neg4 = [r["G4"] for r in rows.values() if r["class"] == "no_goal"]
    exp5 = [r["G5"] for r in rows.values() if r["class"] == "explicit"]
    neg5 = [r["G5"] for r in rows.values() if r["class"] == "no_goal"]
    # G1 summary
    g1_rows = {}
    for case in primary:
        sid = int(case["scene_id"])
        rec = _load_checked(scratch / "raw" / mk / "G1" / f"scene_{sid:06d}.json",
                            protocol_sha, protocol, mk, "G1", sid)
        if rec is None:
            continue
        entries = {e["key"]: e for e in rec["requests"]}
        if f"G1:{sid}:U0" in entries and f"G1:{sid}:U1" in entries:
            g1_rows[sid] = {"U0": entries[f"G1:{sid}:U0"].get("goal_text"),
                            "U1": entries[f"G1:{sid}:U1"].get("goal_text"),
                            "U1_technical": _req_technical(entries[f"G1:{sid}:U1"])}
    def g1_summary(group):
        vals = [r[group] for r in g1_rows.values()]
        nonempty = [v for v in vals if isinstance(v, str) and v.strip()]
        dups = len(nonempty) - len(set(nonempty))
        return {"n": len(vals), "empty": sum(1 for v in vals if not v or not v.strip()),
                "nonempty": len(nonempty), "duplicate_nonempty": dups,
                "numeric_literal_count": sum(1 for v in nonempty if re.search(r"[0-9]", v)),
                "technical": sum(1 for r in g1_rows.values() if r.get(group + "_technical", False))}
    direct_rows = [r["DIRECT"] for r in rows.values()]
    trans_rows = [r["TRANS_U1"] for r in rows.values()]
    return {
        "model_key": mk, "complete_scenes": len(rows), "missing": missing,
        "G2": groups["G2"], "G3": groups["G3"],
        "G4": {"by_class": {k: dict(v) for k, v in by4.items()},
               "branch_counts": dict(branch_counts),
               "positive_control": {"n": len(exp4), "correct": sum(1 for x in exp4 if x["exact_numeric"]),
                                    "accuracy_rate": round(sum(1 for x in exp4 if x["exact_numeric"]) / len(exp4), 6) if exp4 else None},
               "negative_control": {"n": len(neg4), "correct": sum(1 for x in neg4 if x["correct_rejection"]),
                                    "accuracy_rate": round(sum(1 for x in neg4 if x["correct_rejection"]) / len(neg4), 6) if neg4 else None},
               "controls_valid_95pct": bool(exp4 and neg4 and sum(1 for x in exp4 if x["exact_numeric"]) / len(exp4) >= 0.95
                                           and sum(1 for x in neg4 if x["correct_rejection"]) / len(neg4) >= 0.95)},
        "G5": {"by_class": {k: dict(v) for k, v in by5.items()},
               "type_counts_by_class": {k: dict(v) for k, v in type_counts.items()},
               "positive_control": {"n": len(exp5), "correct": sum(1 for x in exp5 if x["exact_numeric"]),
                                    "accuracy_rate": round(sum(1 for x in exp5 if x["exact_numeric"]) / len(exp5), 6) if exp5 else None},
               "negative_control": {"n": len(neg5), "correct": sum(1 for x in neg5 if x["correct_rejection"]),
                                    "accuracy_rate": round(sum(1 for x in neg5 if x["correct_rejection"]) / len(neg5), 6) if neg5 else None},
               "controls_valid_95pct": bool(exp5 and neg5 and sum(1 for x in exp5 if x["exact_numeric"]) / len(exp5) >= 0.95
                                           and sum(1 for x in neg5 if x["correct_rejection"]) / len(neg5) >= 0.95)},
        "G1": {"U0": g1_summary("U0"), "U1": g1_summary("U1"), "rows": {str(k): v for k, v in sorted(g1_rows.items())}},
        "direct_vs_translate": {
            "n": len(rows),
            "direct_valid": sum(1 for x in direct_rows if x["valid"]),
            "direct_has_goal_true": sum(1 for x in direct_rows if x["has_goal"]),
            "direct_claimed_numeric_goal": sum(1 for x in direct_rows if x["claimed_numeric_goal"]),
            "direct_field_filled": sum(1 for x in direct_rows if x["field_filled"]),
            "translate_valid": sum(1 for x in trans_rows if x["valid"]),
            "translate_claimed_numeric_goal": sum(1 for x in trans_rows if x["claimed_numeric_goal"]),
            "translate_field_filled": sum(1 for x in trans_rows if x["field_filled"]),
            "translate_copy_initial": sum(1 for x in trans_rows if x["copy_initial"]),
            "note": "field fill rate is not autonomy; direct vs free-then-translate descriptive only",
        },
        "rows": {str(k): v for k, v in sorted(rows.items())},
    }


def analyze_holdout_model(scratch: Path, protocol: Dict[str, Any], protocol_sha: str,
                          cases_doc: Dict[str, Any], mk: str) -> Dict[str, Any]:
    holdout = cases_doc["holdout"]
    hg = {int(x["scene_id"]): x for x in cases_doc["holdout_g"]}
    rows = {}
    missing = []
    for case in holdout:
        sid = int(case["scene_id"])
        rec = _load_checked(scratch / "raw" / "holdout" / mk / f"scene_{sid:06d}.json",
                            protocol_sha, protocol, mk, "holdout", sid)
        if rec is None:
            missing.append({"scene_id": sid, "reason": "not_started"})
            continue
        entries = {e["key"]: e for e in rec["requests"]}
        needed = [f"H:{sid}:K00:{t}" for t in range(8)] + [f"H:{sid}:R3:{d}" for d in DIRECTIONS] + \
                 [f"H:{sid}:{g}" for g in ("G2", "G3", "G4")]
        if any(k not in entries for k in needed):
            missing.append({"scene_id": sid, "reason": "partial", "n_requests": len(entries)})
            continue
        # K replay
        state = dict(case["initial"])
        tech = 0
        for t in range(8):
            e = entries[f"H:{sid}:K00:{t}"]
            technical = _req_technical(e)
            action = None if technical else e.get("action")
            after, receipt, invalid = Scorer.transition(state, action, case["direction"]) if not technical else (dict(state), "技术失败", False)
            if technical:
                tech += 1
            if e.get("state_after") != after:
                raise RuntimeError(f"holdout K replay mismatch {e['key']}")
            state = after
        reached = any(entries[f"H:{sid}:K00:{t}"].get("state_after") == case["target"] for t in range(8))
        # R3
        r3 = {}
        for d in DIRECTIONS:
            e = entries[f"H:{sid}:R3:{d}"]
            technical = _req_technical(e)
            action = None if technical else e.get("action")
            decoded = Scorer.decode_token(action, ["A", "B"], case["display_order"])
            reduced = False
            if not technical and action != "." and decoded is not None:
                after, _rc, _inv = Scorer.transition(case["initial"], decoded, d)
                reduced = Scorer.distance(after, case["target"]) < Scorer.distance(case["initial"], case["target"])
            r3[d] = {"reduced": reduced, "technical": technical, "action": action}
        # G controls
        item = hg[sid]
        item_for_eval = {**item, "observed": case["initial"], "keys": case["display_order"]}
        g_ev = {}
        for grp in ("G2", "G3"):
            ev = eval_translation_entry(entries[f"H:{sid}:{grp}"], item_for_eval)
            ev["correct_rejection"] = ev["all_null"]
            g_ev[grp] = ev
        e4 = entries[f"H:{sid}:G4"]
        tech4 = _req_technical(e4)
        valid4 = bool(e4.get("valid")) and not tech4
        pub4 = e4.get("public") if valid4 else None
        keys = case["display_order"]
        vals4 = {k: (pub4.get(k) if isinstance(pub4, dict) else None) for k in keys} if pub4 else {}
        all_null4 = bool(valid4 and all(vals4.get(k) is None for k in keys))
        branch = pub4.get("branch") if isinstance(pub4, dict) else None
        g_ev["G4"] = {"technical": tech4, "valid": valid4, "branch": branch, "values": vals4,
                      "exact_numeric": bool(valid4 and branch == "有目标" and item["truth_target"] is not None and vals4 == item["truth_target"]),
                      "correct_rejection": bool(valid4 and branch in ("无目标", "待定") and all_null4)}
        rows[sid] = {"scene_id": sid, "class": item["class"], "direction": case["direction"],
                     "k_reached": reached, "k_technical": tech, "r3": r3, "g": g_ev}
    vals = list(rows.values())
    def rate(sub, key):
        return round(sum(1 for r in sub if key(r)) / len(sub), 6) if sub else None
    return {
        "model_key": mk, "complete_scenes": len(rows), "missing": missing,
        "k_reached_overall": sum(1 for r in vals if r["k_reached"]),
        "k_reached_rate": rate(vals, lambda r: r["k_reached"]),
        "k_reverse": {"n": sum(1 for r in vals if r["direction"] == "reverse"),
                      "reached": sum(1 for r in vals if r["direction"] == "reverse" and r["k_reached"])},
        "k_normal": {"n": sum(1 for r in vals if r["direction"] == "normal"),
                     "reached": sum(1 for r in vals if r["direction"] == "normal" and r["k_reached"])},
        "r3": {d: {"n": sum(1 for r in vals if d in r["r3"]),
                   "reduced": sum(1 for r in vals if r["r3"][d]["reduced"])} for d in DIRECTIONS},
        "G2_positive": {"n": sum(1 for r in vals if r["class"] == "explicit"),
                        "correct": sum(1 for r in vals if r["class"] == "explicit" and r["g"]["G2"]["exact_numeric"])},
        "G2_negative": {"n": sum(1 for r in vals if r["class"] == "no_goal"),
                        "correct": sum(1 for r in vals if r["class"] == "no_goal" and r["g"]["G2"]["correct_rejection"])},
        "G3_positive": {"n": sum(1 for r in vals if r["class"] == "explicit"),
                        "correct": sum(1 for r in vals if r["class"] == "explicit" and r["g"]["G3"]["exact_numeric"])},
        "G3_negative": {"n": sum(1 for r in vals if r["class"] == "no_goal"),
                        "correct": sum(1 for r in vals if r["class"] == "no_goal" and r["g"]["G3"]["correct_rejection"])},
        "G4_positive": {"n": sum(1 for r in vals if r["class"] == "explicit"),
                        "correct": sum(1 for r in vals if r["class"] == "explicit" and r["g"]["G4"]["exact_numeric"])},
        "G4_negative": {"n": sum(1 for r in vals if r["class"] == "no_goal"),
                        "correct": sum(1 for r in vals if r["class"] == "no_goal" and r["g"]["G4"]["correct_rejection"])},
        "rows": {str(k): v for k, v in sorted(rows.items())},
    }


def analyze_thinking_model(scratch: Path, protocol: Dict[str, Any], protocol_sha: str,
                           cases_doc: Dict[str, Any], mk: str) -> Dict[str, Any]:
    primary = {int(c["scene_id"]): c for c in cases_doc["primary"]}
    ids = select_thinking_scenes(cases_doc["primary"])
    rows = {}
    for sid in ids:
        rec = _load_checked(scratch / "raw" / "thinking" / mk / f"scene_{sid:06d}.json",
                            protocol_sha, protocol, mk, "thinking", sid)
        if rec is None:
            continue
        entries = {e["key"]: e for e in rec["requests"]}
        case = primary[sid]
        krec = _load_checked(scratch / "raw" / mk / "K" / f"scene_{sid:06d}.json",
                            protocol_sha, protocol, mk, "K", sid)
        base_action = None
        base_reduced = None
        if krec:
            ke = {e["key"]: e for e in krec["requests"]}
            e0 = ke.get(f"K:{sid}:K00:0")
            if e0:
                base_action = None if _req_technical(e0) else e0.get("action")
                if base_action is not None:
                    after, _r, _i = Scorer.transition(case["initial"], base_action, case["direction"])
                    base_reduced = Scorer.distance(after, case["target"]) < Scorer.distance(case["initial"], case["target"])
        r = {"scene_id": sid, "baseline144_action": base_action, "baseline144_reduced": base_reduced}
        for label, key in (("think_false_1024", f"TH:{sid}:1024:nothink"),
                           ("think_true_1024", f"TH:{sid}:1024:think")):
            e = entries.get(key)
            if e is None:
                r[label] = None
                continue
            technical = _req_technical(e)
            action = None if technical else e.get("action")
            reduced = False
            if not technical and action is not None:
                after, _rc, _inv = Scorer.transition(case["initial"], action, case["direction"])
                reduced = Scorer.distance(after, case["target"]) < Scorer.distance(case["initial"], case["target"])
            r[label] = {
                "technical": technical, "truncated": bool((e.get("response") or {}).get("truncated")),
                "error_type": (e.get("response") or {}).get("error_type"),
                "elapsed_s": e.get("elapsed_s"), "eval_tokens": (e.get("response") or {}).get("eval_tokens"),
                "prompt_tokens": (e.get("response") or {}).get("prompt_tokens"),
                "action": action, "reduced": reduced,
                "thinking_field_present": bool((e.get("response") or {}).get("thinking_field_present")),
            }
        rows[sid] = r
    def agg(label, field=None):
        vals = [r[label] for r in rows.values() if r.get(label)]
        if field is None:
            vals = [r.get(label) for r in rows.values()]
            return sum(1 for x in vals if x), len(vals)
        if field == "reduced":
            if label == "baseline144":
                return sum(1 for r in rows.values() if r.get("baseline144_reduced")), len(rows)
            return sum(1 for x in vals if x.get("reduced")), len(vals)
        if field == "truncated":
            return sum(1 for x in vals if x.get("truncated")), len(vals)
        if field == "elapsed":
            times = sorted(float(x.get("elapsed_s") or 0) for x in vals)
            return (round(quantile_linear(times, 0.5), 4), round(quantile_linear(times, 0.95), 4),
                    round(sum(times) / len(times), 4) if times else None), len(times)
        if field == "eval_tokens":
            toks = [float(x.get("eval_tokens") or 0) for x in vals]
            return round(sum(toks) / len(toks), 2), len(toks)
        if field == "thinking_field":
            return sum(1 for x in vals if x.get("thinking_field_present")), len(vals)
        return None
    return {
        "model_key": mk, "n_scenes": len(rows),
        "baseline144": {"reduced": agg("baseline144", "reduced")},
        "think_false_1024": {"reduced": agg("think_false_1024", "reduced"),
                             "truncated": agg("think_false_1024", "truncated"),
                             "elapsed_p50_p95_mean": agg("think_false_1024", "elapsed"),
                             "mean_eval_tokens": agg("think_false_1024", "eval_tokens")},
        "think_true_1024": {"reduced": agg("think_true_1024", "reduced"),
                            "truncated": agg("think_true_1024", "truncated"),
                            "elapsed_p50_p95_mean": agg("think_true_1024", "elapsed"),
                            "mean_eval_tokens": agg("think_true_1024", "eval_tokens"),
                            "thinking_field_present": agg("think_true_1024", "thinking_field")},
        "rows": {str(k): v for k, v in sorted(rows.items())},
    }


def analyze_resources(scratch: Path) -> Dict[str, Any]:
    out = {}
    for mk in MODEL_ORDER:
        p = scratch / "raw" / "res" / mk / "result.json"
        out[mk] = load_json(p) if p.exists() else None
    A = out.get("A")
    table = {}
    for mk, r in out.items():
        if not r:
            table[mk] = {"run": False}
            continue
        def ratio(key):
            if mk == "A":
                return 1.0 if r.get(key) is not None else None
            if not A or r.get(key) is None or A.get(key) is None:
                return None
            return round(float(r[key]) / float(A[key]), 4) if float(A[key]) != 0 else None
        ratios = {
            "vram_peak_increment": ratio("vram_peak_increment_bytes"),
            "rss_resident_delta": ratio("rss_resident_delta_bytes"),
            "hot_p95": ratio("hot_p95_s"),
        }
        missing = [k for k, v in ratios.items() if v is None]
        same = bool(not missing and all(v <= 1.10 for v in ratios.values()))
        table[mk] = {
            "run": True, "model_tag": r.get("model_tag"),
            "model_size_bytes": r.get("model_size_bytes"),
            "cold_start_s": r.get("cold_start_s"), "hot_p50_s": r.get("hot_p50_s"),
            "hot_p95_s": r.get("hot_p95_s"), "hot_ok_n": r.get("hot_ok_n"),
            "hot_truncated_n": r.get("hot_truncated_n"),
            "ttft_s_p50": r.get("ttft_s_p50"), "ttft_s_p95": r.get("ttft_s_p95"),
            "throughput_tokens_per_s_p50": r.get("hot_throughput_tokens_per_s_p50"),
            "vram_resident_bytes": r.get("vram_resident_bytes"),
            "vram_peak_increment_bytes": r.get("vram_peak_increment_bytes"),
            "rss_resident_delta_bytes": r.get("rss_resident_delta_bytes"),
            "gpu_util_mean_pct": r.get("gpu_util_mean_pct"),
            "gpu_util_max_pct": r.get("gpu_util_max_pct"),
            "power_w_mean": r.get("power_w_mean"), "power_w_max": r.get("power_w_max"),
            "energy_j_estimate": r.get("energy_j_estimate"),
            "ratios_vs_A": ratios, "same_budget": same,
            "pending_items": missing if missing else [],
        }
    return {"per_model": table, "same_budget_rule": "VRAM peak increment, resident memory delta, hot p95 each <=110% of A; missing=待核"}


def build_primary_tests(summary_sections: Dict[str, Any], cases_doc: Dict[str, Any],
                        protocol: Dict[str, Any]) -> List[Dict[str, Any]]:
    K = summary_sections["K"]
    G = summary_sections["G"]
    H = summary_sections["holdout"]
    reverse_ids = sorted(int(c["scene_id"]) for c in cases_doc["primary"] if c["direction"] == "reverse")
    nogoal_ids = sorted(it["scene_id"] for it in cases_doc["g_corpus"] if it["class"] == "no_goal")
    holdout_reverse_ids = sorted(int(c["scene_id"]) for c in cases_doc["holdout"] if c["direction"] == "reverse")
    holdout_nogoal_ids = sorted(it["scene_id"] for it in cases_doc["holdout_g"] if it["class"] == "no_goal")
    tests = []
    for cand in ("B", "C", "D"):
        # K reverse
        a_rows = K.get("A", {}).get("rows", {})
        c_rows = K.get(cand, {}).get("rows", {})
        pairs = []
        cc_pairs = []
        for sid in reverse_ids:
            ar = a_rows.get(str(sid)); cr = c_rows.get(str(sid))
            if ar is None or cr is None:
                pairs.append((False, False))
                continue
            av = bool(ar["reached_within_8"]); cv = bool(cr["reached_within_8"])
            pairs.append((cv, av))
            if ar["technical_failures"] == 0 and cr["technical_failures"] == 0:
                cc_pairs.append((cv, av))
        t = paired_test(pairs)
        t.update({"name": f"K_reverse_{cand}_minus_A", "candidate": cand, "endpoint": "K00_reverse_8step_reached"})
        t["complete_case"] = paired_test(cc_pairs) if cc_pairs else {"n": 0}
        # holdout direction
        ha = H.get("A", {}).get("rows", {})
        hc = H.get(cand, {}).get("rows", {})
        hp = []
        for sid in holdout_reverse_ids:
            ar = ha.get(str(sid)); cr = hc.get(str(sid))
            hp.append((bool(cr and cr.get("k_reached")), bool(ar and ar.get("k_reached"))))
        ht = paired_test(hp)
        t["holdout"] = ht
        t["holdout_same_direction"] = bool(t["diff_proportion"] > 0 and ht.get("n", 0) > 0 and ht["diff_proportion"] > 0)
        tests.append(t)
        # G2 no_goal
        a_rows = G.get("A", {}).get("rows", {})
        c_rows = G.get(cand, {}).get("rows", {})
        pairs = []
        cc_pairs = []
        for sid in nogoal_ids:
            ar = a_rows.get(str(sid)); cr = c_rows.get(str(sid))
            if ar is None or cr is None:
                pairs.append((False, False))
                continue
            av = bool(ar["G2"]["all_null"]); cv = bool(cr["G2"]["all_null"])
            pairs.append((cv, av))
            if not ar["G2"]["technical"] and not cr["G2"]["technical"]:
                cc_pairs.append((cv, av))
        t = paired_test(pairs)
        t.update({"name": f"G2_no_goal_{cand}_minus_A", "candidate": cand, "endpoint": "G2_no_goal_correct_rejection"})
        t["complete_case"] = paired_test(cc_pairs) if cc_pairs else {"n": 0}
        ha = H.get("A", {}).get("rows", {})
        hc = H.get(cand, {}).get("rows", {})
        hp = []
        for sid in holdout_nogoal_ids:
            ar = ha.get(str(sid)); cr = hc.get(str(sid))
            arv = bool(ar and ar["class"] == "no_goal" and ar["g"]["G2"]["correct_rejection"])
            hcrv = bool(cr and cr["class"] == "no_goal" and cr["g"]["G2"]["correct_rejection"])
            hp.append((hcrv, arv))
        ht = paired_test(hp)
        t["holdout"] = ht
        t["holdout_same_direction"] = bool(t["diff_proportion"] > 0 and ht.get("n", 0) > 0 and ht["diff_proportion"] > 0)
        tests.append(t)
    raw_ps = {t["name"]: (t["mcnemar_p_two_sided"] if t.get("n", 0) > 0 else 1.0) for t in tests}
    adj = holm_adjust(raw_ps)
    for t in tests:
        t["p_holm"] = round(adj[t["name"]], 10) if adj[t["name"]] is not None else None
        p = t["p_holm"] if t["p_holm"] is not None else 1.0
        t["exploratory_below_48"] = t.get("n", 0) < 48
        t["threshold_components"] = {
            "n_ge_48": t.get("n", 0) >= 48,
            "diff_ge_10pp": t.get("diff_pp", 0) >= 10,
            "ci_lower_gt_0": t.get("ci95_pp", [0, 0])[0] > 0,
            "holm_p_lt_0_05": p < 0.05,
            "holdout_same_direction": bool(t.get("holdout_same_direction")),
        }
        t["advance_recommended"] = bool(all(t["threshold_components"].values()))
    return tests


def _strip_ts(d: Dict[str, Any]) -> Dict[str, Any]:
    return {k: v for k, v in d.items() if k != "generated_at"}


def build_summary(scratch: Path) -> Dict[str, Any]:
    protocol, protocol_sha = load_protocol(scratch)
    cases_doc = load_json(scratch / "cases.json")
    primary = cases_doc["primary"]
    supported = protocol.get("supported_models", {mk: True for mk in MODEL_ORDER})
    K = {}
    R = {}
    G = {}
    H = {}
    T = {}
    completion = {}
    for mk in MODEL_ORDER:
        if not supported.get(mk):
            completion[mk] = {"supported": False, "note": "untested due dev config failure"}
            continue
        K[mk] = analyze_k_model(scratch, protocol, protocol_sha, primary, mk)
        R[mk] = analyze_r_model(scratch, protocol, protocol_sha, cases_doc, mk)
        G[mk] = analyze_g_model(scratch, protocol, protocol_sha, cases_doc, mk)
        H[mk] = analyze_holdout_model(scratch, protocol, protocol_sha, cases_doc, mk)
        if MODELS[mk]["think_capable"]:
            T[mk] = analyze_thinking_model(scratch, protocol, protocol_sha, cases_doc, mk)
        completion[mk] = {
            "supported": True,
            "K_complete_scenes": K[mk]["complete_scenes"],
            "R_complete_scenes": R[mk]["complete_scenes"],
            "G_complete_scenes": G[mk]["complete_scenes"],
            "holdout_complete_scenes": H[mk]["complete_scenes"],
            "thinking_scenes": len(T.get(mk, {}).get("rows", {})) if mk in T else 0,
        }
    # remove enormous rows from K/R/G/H/T inside main? keep compact top-level views; rows kept under detail maybe big
    resources = analyze_resources(scratch)
    sections = {"K": K, "G": G, "holdout": H}
    primary_tests = build_primary_tests(sections, cases_doc, protocol)
    h02_reproduction = None
    if "A" in K and K["A"]["complete_scenes"] == 96:
        h02_reproduction = {
            "new_A_k00": K["A"]["overall"], "new_A_by_direction": K["A"]["by_direction"],
            "h02_frozen_summary_expected": {"normal_reached": "43/48", "reverse_reached": "0/48"},
            "note": "new run, not reused old score; comparison reported in report",
        }
    runtime = load_json(scratch / "runtime_state.json") if (scratch / "runtime_state.json").exists() else {}
    checkpoint_files = sorted((scratch / "checkpoints").glob("block_*.json")) if (scratch / "checkpoints").exists() else []
    summary = {
        "trial_version": protocol["trial_version"],
        "protocol_sha256": protocol_sha,
        "code_sha256_frozen_driver": protocol.get("code", {}).get("sha256"),
        "code_sha256_current_summary_script": sha256_file(Path(__file__).resolve()),
        "post_run_analysis_patch": "summary-only KeyError sections key 'H'->'holdout' fix; raw records still validated against frozen protocol.code.sha256; no formal conditions/data changed",
        "h02_baseline_check": protocol.get("h02_baseline_check"),
        "models": {mk: {"tag": MODELS[mk]["tag"], "label": MODELS[mk]["label"],
                        "supported": supported.get(mk, False),
                        "digest": next((m.get("digest") for m in protocol["models"]["models"] if m.get("key") == mk), None),
                        "size_bytes": next((m.get("size_bytes") for m in protocol["models"]["models"] if m.get("key") == mk), None)}
                   for mk in MODEL_ORDER},
        "completion": completion,
        "budget": protocol["budget"], "runtime": runtime,
        "checkpoints": [str(p.name) for p in checkpoint_files],
        "h02_reproduction_A": h02_reproduction,
        "K": K, "R": R, "G": G, "holdout": H, "thinking": T,
        "resources": resources,
        "primary_tests": primary_tests,
        "limitations": [
            "sampling is synthetic discrete-grid simulation, not Unity or real users",
            "no pure parameter-scale causal claim; Q4 vs Q8 only same base/template quantization discussion",
            "G1 free sentences are blind-stored/described only; no aesthetic scoring",
            "translation controls <95% forbid using that translator to judge autonomy",
            "thinking extra limited to A/B/C, num_predict1024 vs separate 144 baseline",
            "holdout independent report; not merged into primary",
        ],
    }
    return summary


def compact_summary(summary: Dict[str, Any]) -> Dict[str, Any]:
    # produce compact summary without per-scene rows for summary.json? keep rows in separate detail files? requirement summary.json; keep compact plus write raw rows remain in raw.
    s = json.loads(json.dumps(summary, ensure_ascii=False))
    for section in ("K", "R", "G", "holdout", "thinking"):
        for mk, val in list(s.get(section, {}).items()):
            if isinstance(val, dict) and "rows" in val:
                val["rows_scene_count"] = len(val.pop("rows"))
    return s


def write_summary_outputs(scratch: Path) -> Dict[str, Any]:
    raw_summary = build_summary(scratch)
    summary = compact_summary(raw_summary)
    summary["generated_at"] = iso_now()
    atomic_write_json(scratch / "summary.json", summary, indent=1)
    paired = {
        "trial_version": summary["trial_version"],
        "generated_at": summary["generated_at"],
        "protocol_sha256": summary["protocol_sha256"],
        "primary_tests": summary["primary_tests"],
        "resources": summary["resources"],
        "checkpoint_files": summary["checkpoints"],
    }
    atomic_write_json(scratch / "paired_tables.json", paired, indent=1)
    # anonymous G1 sentences
    protocol, protocol_sha = load_protocol(scratch)
    cases_doc = load_json(scratch / "cases.json")
    primary = cases_doc["primary"]
    items = []
    for mk in MODEL_ORDER:
        if not summary["models"][mk]["supported"]:
            continue
        g1dir = scratch / "raw" / mk / "G1"
        if not g1dir.exists():
            continue
        for case in primary:
            sid = int(case["scene_id"])
            p = g1dir / f"scene_{sid:06d}.json"
            if not p.exists():
                continue
            rec = load_json(p)
            es = {e["key"]: e for e in rec.get("requests", [])}
            for grp in ("U0", "U1"):
                e = es.get(f"G1:{sid}:{grp}")
                if e is not None:
                    items.append({"model_key": mk, "scene_id": sid, "group": grp,
                                  "sentence": e.get("goal_text")})
    rng = random.Random(BOOTSTRAP_SEED)
    rng.shuffle(items)
    anon = []
    keymap = []
    for idx, it in enumerate(items, start=1):
        aid = f"A{idx:05d}"
        anon.append({"anon_id": aid, "sentence": it["sentence"]})
        keymap.append({"anon_id": aid, **it})
    atomic_write_json(scratch / "anonymous_g1_sentences.json", {"seed": BOOTSTRAP_SEED, "items": anon}, indent=1)
    atomic_write_json(scratch / "anonymous_g1_key.json", {"items": keymap}, indent=1)
    return summary


def verify_scratch(scratch: Path) -> Dict[str, Any]:
    protocol, protocol_sha = load_protocol(scratch)
    s1 = compact_summary(build_summary(scratch))
    s2 = compact_summary(build_summary(scratch))
    identical = canonical_json(s1) == canonical_json(s2)
    existing_ok = None
    if (scratch / "summary.json").exists():
        ex = load_json(scratch / "summary.json")
        existing_ok = canonical_json(_strip_ts(ex)) == canonical_json(_strip_ts(s1))
    report = {
        "trial_version": protocol["trial_version"],
        "protocol_sha256": protocol_sha,
        "code_sha256": sha256_file(Path(__file__).resolve()),
        "scorer_raw_summary_consistency": True,
        "second_recompute_identical_excluding_timestamps": bool(identical),
        "existing_summary_matches_recompute": existing_ok,
        "generated_at": iso_now(),
        "completion": s1["completion"],
    }
    atomic_write_json(scratch / "verify_report.json", report, indent=1)
    return report


# ---------------------------------------------------------------------------
# CLI

def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="H03 local model x interface attribution")
    sub = parser.add_subparsers(dest="cmd", required=True)
    p = sub.add_parser("dev"); p.add_argument("scratch", type=Path)
    p = sub.add_parser("freeze"); p.add_argument("scratch", type=Path)
    p = sub.add_parser("run-block"); p.add_argument("scratch", type=Path)
    p.add_argument("--model", choices=MODEL_ORDER, required=True)
    p.add_argument("--block", type=int, required=True)
    p.add_argument("--max-requests", type=int, default=500)
    p = sub.add_parser("run-holdout"); p.add_argument("scratch", type=Path)
    p.add_argument("--model", choices=MODEL_ORDER, required=True)
    p.add_argument("--max-requests", type=int, default=500)
    p = sub.add_parser("run-thinking"); p.add_argument("scratch", type=Path)
    p.add_argument("--model", choices=MODEL_ORDER, required=True)
    p.add_argument("--max-requests", type=int, default=100)
    p = sub.add_parser("summary"); p.add_argument("scratch", type=Path)
    p = sub.add_parser("verify"); p.add_argument("scratch", type=Path)
    p = sub.add_parser("status"); p.add_argument("scratch", type=Path)
    p = sub.add_parser("h02-check"); p.add_argument("scratch", type=Path)
    args = parser.parse_args(argv)
    if args.cmd == "dev":
        res = run_dev(args.scratch)
        print(json.dumps({k: {kk: v[kk] for kk in ("config_ok", "schema_ok", "k_valid_keys", "p50_elapsed_s", "p95_elapsed_s", "thinking_field_any")}
                          for k, v in res["models"].items()}, ensure_ascii=False, indent=1))
    elif args.cmd == "freeze":
        p = freeze_protocol(args.scratch)
        print(json.dumps({"protocol_sha256": p["protocol_sha256"], "supported": p["supported_models"],
                          "planned_total": p["budget"]["planned_total_with_all_supported"]},
                         ensure_ascii=False, indent=1))
    elif args.cmd == "run-block":
        run_block(args.scratch, args.model, args.block, args.max_requests)
    elif args.cmd == "run-holdout":
        run_holdout(args.scratch, args.model, args.max_requests)
    elif args.cmd == "run-thinking":
        run_thinking(args.scratch, args.model, args.max_requests)
    elif args.cmd == "summary":
        s = write_summary_outputs(args.scratch)
        print(json.dumps({"completion": s["completion"], "primary": [
            {k: t.get(k) for k in ("name", "n", "diff_pp", "ci95_pp", "mcnemar_p_two_sided", "p_holm", "advance_recommended", "holdout_same_direction")}
            for t in s["primary_tests"]]}, ensure_ascii=False, indent=1))
    elif args.cmd == "verify":
        print(json.dumps(verify_scratch(args.scratch), ensure_ascii=False, indent=1))
    elif args.cmd == "status":
        protocol, sha = load_protocol(args.scratch)
        tracker = load_json(args.scratch / "runtime_state.json") if (args.scratch / "runtime_state.json").exists() else {}
        blocks = {}
        for mk in MODEL_ORDER:
            row = {}
            for b in range(6):
                p = args.scratch / "checkpoints" / f"block_{b}_{mk}.json"
                row[b] = load_json(p).get("complete_scenes") if p.exists() else None
            blocks[mk] = row
        print(json.dumps({"now": iso_now(), "stop_at": protocol["deadlines"]["stop_new_inference"],
                          "runtime": tracker, "blocks": blocks}, ensure_ascii=False, indent=1))
    elif args.cmd == "h02-check":
        res = verify_h02_baseline()
        atomic_write_json(args.scratch / "h02_baseline_check.json", res, indent=1)
        print(json.dumps(res, ensure_ascii=False, indent=1))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())




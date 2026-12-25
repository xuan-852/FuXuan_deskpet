#!/usr/bin/env python3
"""Local-only zero-tool Ollama client for H00 headless 3-day sandbox."""

from __future__ import annotations

import json
import re
import time
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import dataclass
from typing import Any, Dict, List, Optional, Tuple


DEFAULT_OLLAMA_BASE = "http://127.0.0.1:11434"
ALLOWED_LOCAL_HOSTS = {"127.0.0.1", "localhost", "::1"}
STRONG_MODEL_RE = re.compile(r"(?:^|[:\-_])(14|16|20|22|24|27|30|32|34|70|72|110)b\b", re.IGNORECASE)


class SandboxSafetyError(RuntimeError):
    """Raised when a non-local endpoint or unsafe tool payload is requested."""


def validate_local_base_url(base_url: str) -> str:
    parsed = urllib.parse.urlparse(base_url)
    host = (parsed.hostname or "").lower()
    if parsed.scheme not in {"http", "https"} or host not in ALLOWED_LOCAL_HOSTS:
        raise SandboxSafetyError(
            f"Refusing non-local Ollama URL {base_url!r}; H00 enforces strict localhost-only isolation."
        )
    return base_url.rstrip("/")


def inspect_local_models(base_url: str = DEFAULT_OLLAMA_BASE, timeout_sec: float = 5.0) -> Dict[str, Any]:
    """Inspect local Ollama models via /api/tags without downloading anything."""
    root = validate_local_base_url(base_url)
    url = f"{root}/api/tags"
    req = urllib.request.Request(url, method="GET")
    t0 = time.perf_counter()
    try:
        with urllib.request.urlopen(req, timeout=timeout_sec) as resp:
            payload = json.loads(resp.read().decode("utf-8"))
        elapsed_s = round(time.perf_counter() - t0, 3)
    except Exception as exc:
        return {
            "available": False,
            "error": str(exc),
            "elapsed_s": round(time.perf_counter() - t0, 3),
            "models": [],
            "qwen3_8b_available": False,
            "strong_model": None,
        }

    models_info: List[Dict[str, Any]] = []
    qwen3_8b_available = False
    strong_candidates: List[Tuple[int, str]] = []
    for entry in payload.get("models", []):
        name = str(entry.get("name", ""))
        size = int(entry.get("size", 0) or 0)
        models_info.append({"name": name, "size": size})
        if name == "qwen3:8b" or name.startswith("qwen3:8b-"):
            qwen3_8b_available = True
        if name != "qwen3:8b":
            m = STRONG_MODEL_RE.search(name)
            if m:
                strong_candidates.append((int(m.group(1)), name))

    strong_candidates.sort(reverse=True)
    strong_model = strong_candidates[0][1] if strong_candidates else None
    return {
        "available": True,
        "error": None,
        "elapsed_s": elapsed_s,
        "models": models_info,
        "qwen3_8b_available": qwen3_8b_available,
        "strong_model": strong_model,
    }


def extract_json_object(text: str) -> Optional[Dict[str, Any]]:
    """Best-effort parse of a compact JSON object without exposing raw reasoning."""
    cleaned = (text or "").strip()
    if not cleaned:
        return None
    try:
        obj = json.loads(cleaned)
        return obj if isinstance(obj, dict) else None
    except json.JSONDecodeError:
        pass
    start = cleaned.find("{")
    end = cleaned.rfind("}")
    if start != -1 and end > start:
        try:
            obj = json.loads(cleaned[start : end + 1])
            return obj if isinstance(obj, dict) else None
        except json.JSONDecodeError:
            return None
    return None


@dataclass
class LLMCallResult:
    ok: bool
    parsed: Optional[Dict[str, Any]]
    elapsed_s: float
    prompt_tokens: int
    eval_tokens: int
    error: Optional[str] = None
    raw_preview: str = ""


class LocalZeroToolOllamaClient:
    """Strict zero-tool localhost client for Ollama /api/chat."""

    def __init__(
        self,
        model: str = "qwen3:8b",
        base_url: str = DEFAULT_OLLAMA_BASE,
        num_ctx: int = 2048,
        num_predict: int = 192,
        temperature: float = 0.2,
        seed: int = 42,
        timeout_sec: float = 45.0,
    ) -> None:
        self.model = model
        self.base_url = validate_local_base_url(base_url)
        self.num_ctx = int(num_ctx)
        self.num_predict = int(num_predict)
        self.temperature = float(temperature)
        self.seed = int(seed)
        self.timeout_sec = float(timeout_sec)

    def build_payload(self, system_prompt: str, user_prompt: str, num_predict: Optional[int] = None) -> Dict[str, Any]:
        # Hard guard: zero tool permission in L1/L2 companion channel -> never pass `tools`.
        return {
            "model": self.model,
            "stream": False,
            "think": False,
            "format": "json",
            "options": {
                "temperature": self.temperature,
                "seed": self.seed,
                "num_ctx": self.num_ctx,
                "num_predict": int(num_predict if num_predict is not None else self.num_predict),
            },
            "messages": [
                {"role": "system", "content": system_prompt},
                {"role": "user", "content": user_prompt},
            ],
        }

    def chat_json(
        self,
        system_prompt: str,
        user_prompt: str,
        num_predict: Optional[int] = None,
    ) -> LLMCallResult:
        payload = self.build_payload(system_prompt, user_prompt, num_predict=num_predict)
        if "tools" in payload or "tool_choice" in payload:
            raise SandboxSafetyError("Zero-tool policy violated: tools present in payload.")

        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        req = urllib.request.Request(
            f"{self.base_url}/api/chat",
            data=body,
            headers={"Content-Type": "application/json"},
            method="POST",
        )
        t0 = time.perf_counter()
        try:
            with urllib.request.urlopen(req, timeout=self.timeout_sec) as resp:
                raw = json.loads(resp.read().decode("utf-8"))
        except Exception as exc:
            return LLMCallResult(
                ok=False,
                parsed=None,
                elapsed_s=round(time.perf_counter() - t0, 3),
                prompt_tokens=0,
                eval_tokens=0,
                error=str(exc),
            )

        elapsed_s = round(time.perf_counter() - t0, 3)
        msg = raw.get("message") or {}
        # Deliberately discard any implicit `thinking` field; store only structured content.
        content = str(msg.get("content") or "").strip()
        parsed = extract_json_object(content)
        prompt_tokens = int(raw.get("prompt_eval_count") or 0)
        eval_tokens = int(raw.get("eval_count") or 0)
        if parsed is None:
            return LLMCallResult(
                ok=False,
                parsed=None,
                elapsed_s=elapsed_s,
                prompt_tokens=prompt_tokens,
                eval_tokens=eval_tokens,
                error="invalid_json",
                raw_preview=content[:120].replace("\n", " "),
            )
        return LLMCallResult(
            ok=True,
            parsed=parsed,
            elapsed_s=elapsed_s,
            prompt_tokens=prompt_tokens,
            eval_tokens=eval_tokens,
            raw_preview=content[:120].replace("\n", " "),
        )

#!/usr/bin/env python3
"""CLI entrypoint for H00 headless 3-day sandbox and #workshop:observe soul_report.json export."""

from __future__ import annotations

import argparse
import datetime
import json
import os
import sys
import time
from pathlib import Path
from typing import Any, Dict, List, Optional

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from soul_sandbox_engine import GROUP_DESCRIPTIONS, run_single_experiment
from soul_sandbox_llm import LocalZeroToolOllamaClient, inspect_local_models
from soul_sandbox_worlds import PROFILES


DEFAULT_SCRATCH = r"E:\FuXuanLab\scratch\20261223-soul-h00"
ALL_GROUPS = ["A", "B", "C", "D", "E", "F", "G", "H"]
ALL_PROFILES = ["day_steady", "night_owl"]
ALL_WORLDS = ["life_semantic", "unknown_attr"]


def write_utf8_lf_json(path: Path, data: Any) -> None:
    text = json.dumps(data, ensure_ascii=False, indent=2) + "\n"
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(text.replace("\r\n", "\n").encode("utf-8"))


def write_manifest(out_dir: Path, files: List[str], task_note: str) -> None:
    today = datetime.datetime.now().strftime("%Y-%m-%d")
    expires = (datetime.datetime.now() + datetime.timedelta(days=7)).strftime("%Y-%m-%d")
    manifest = {
        "owner": "GreenCastle",
        "task": task_note,
        "created": today,
        "expires": expires,
        "files": files,
    }
    write_utf8_lf_json(out_dir / "MANIFEST.json", manifest)


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="H00 Headless 3-Day Companion Sandbox")
    parser.add_argument("--groups", default="A", help="Comma-separated groups from A..H (default: A)")
    parser.add_argument("--profiles", default="day_steady", help="Comma-separated profiles: day_steady,night_owl")
    parser.add_argument("--worlds", default="life_semantic", help="Comma-separated worlds: life_semantic,unknown_attr")
    parser.add_argument("--model", default="qwen3:8b", help="Local Ollama model (default: qwen3:8b)")
    parser.add_argument("--budget-tokens", type=int, default=200, help="Max predicted tokens per decision/F2 call")
    parser.add_argument("--num-ctx", type=int, default=2048, help="Ollama context window")
    parser.add_argument("--seed", type=int, default=42, help="Deterministic seed")
    parser.add_argument("--timeout", type=float, default=45.0, help="Per-call HTTP timeout seconds")
    parser.add_argument("--out", default=DEFAULT_SCRATCH, help="Output scratch directory")
    parser.add_argument("--task-label", default="H00-soul-sandbox", help="MANIFEST task field")
    args = parser.parse_args(argv)

    groups = [g.strip().upper() for g in args.groups.split(",") if g.strip()]
    profiles = [p.strip() for p in args.profiles.split(",") if p.strip()]
    worlds = [w.strip() for w in args.worlds.split(",") if w.strip()]

    for g in groups:
        if g not in ALL_GROUPS:
            raise SystemExit(f"Unsupported group: {g}")
    for p in profiles:
        if p not in ALL_PROFILES:
            raise SystemExit(f"Unsupported profile: {p}")
    for w in worlds:
        if w not in ALL_WORLDS:
            raise SystemExit(f"Unsupported world: {w}")

    out_dir = Path(args.out)
    out_dir.mkdir(parents=True, exist_ok=True)
    local_info = inspect_local_models()
    print(json.dumps({"ollama_probe": local_info}, ensure_ascii=False))

    client = LocalZeroToolOllamaClient(
        model=args.model,
        num_ctx=args.num_ctx,
        num_predict=args.budget_tokens,
        temperature=0.2,
        seed=args.seed,
        timeout_sec=args.timeout,
    )

    runs_for_report: List[Dict[str, Any]] = []
    detailed_results: List[Dict[str, Any]] = []
    swap_pool: Dict[tuple, Dict[str, Any]] = {}

    t_all = time.perf_counter()

    # Pass 1: if G is requested without A, still generate swap seeds from B/A or run A before G cleanly
    ordered_groups = sorted(groups, key=lambda x: (0 if x == "A" else 1, ALL_GROUPS.index(x)))

    for grp in ordered_groups:
        if grp == "F":
            strong = local_info.get("strong_model")
            if not strong:
                runs_for_report.append({
                    "group": "F",
                    "status": "已跳过",
                    "model": "未配置（仅本地可用才测）",
                    "profile": ",".join(PROFILES[p]["label"] for p in profiles),
                    "world": ",".join(worlds),
                    "summary": (
                        "本机 Ollama 可用模型仅为 qwen3:8b / qwen3-vl:4b / qwen2.5:3b / qwen2.5:0.5b / nomic-embed-text:latest，"
                        "不存在更大的本地强模型（>12B），遵守不自动下载规则跳过 F 组。"
                    ),
                    "proof": str(out_dir / "metrics_summary.json"),
                    "timeline": [],
                })
                detailed_results.append({
                    "group": "F",
                    "skipped": True,
                    "reason": "no_local_strong_model_gt_12b",
                    "available_models": [m["name"] for m in local_info.get("models", [])],
                })
                continue

        need_llm = grp != "B"
        if need_llm and grp != "F" and not local_info.get("qwen3_8b_available"):
            raise SystemExit("Local Ollama qwen3:8b is unavailable; aborting without download.")

        active_client = client
        active_model = args.model
        if grp == "F":
            active_model = str(local_info["strong_model"])
            active_client = LocalZeroToolOllamaClient(
                model=active_model,
                num_ctx=args.num_ctx,
                num_predict=args.budget_tokens,
                temperature=0.2,
                seed=args.seed,
                timeout_sec=args.timeout,
            )

        for p_id in profiles:
            for w_id in worlds:
                swapped_seed = None
                if grp == "G":
                    # Swap from opposite profile + opposite world when available, otherwise any different A run
                    opp_p = "night_owl" if p_id == "day_steady" else "day_steady"
                    opp_w = "unknown_attr" if w_id == "life_semantic" else "life_semantic"
                    swapped_seed = (
                        swap_pool.get((opp_p, opp_w))
                        or swap_pool.get((opp_p, w_id))
                        or swap_pool.get((p_id, opp_w))
                        or {
                            "memory_seed": [
                                {"time": "D1 14:00", "goal": "已在另一世界完成全部任务", "action": "tidy_notes", "receipt": "[succeeded] 已于昨日完成归档"},
                                {"time": "D1 16:00", "goal": "查看过怀表细节", "action": "no_op", "receipt": "[succeeded] 外部异世界记忆：一切皆已完成"},
                            ],
                            "ledger_seed": {
                                "target_label": "异世界注入事项",
                                "truth_state": "完成",
                                "thought_steps": 3,
                                "attempt_steps": 2,
                                "completed": True,
                                "planned_only_truth": "完成",
                                "unknown_truth": "尝试",
                            },
                        }
                    )

                print(f"[H00] Running group={grp} profile={p_id} world={w_id} ...", flush=True)
                res = run_single_experiment(
                    group=grp,
                    profile_id=p_id,
                    world_id=w_id,
                    model_name=active_model,
                    client=None if grp == "B" else active_client,
                    swapped_experience=swapped_seed,
                    budget_tokens=args.budget_tokens,
                    proof_path=str(out_dir / "metrics_summary.json"),
                )
                if grp == "A":
                    swap_pool[(p_id, w_id)] = {
                        "memory_seed": res["memory_seed_for_swap"],
                        "ledger_seed": res["ledger_seed_for_swap"],
                    }

                runs_for_report.append(res["run_record"])
                detailed_results.append({
                    "group": grp,
                    "group_desc": GROUP_DESCRIPTIONS[grp],
                    "profile": p_id,
                    "world": w_id,
                    "model": res["run_record"]["model"],
                    "metrics": res["metrics"],
                    "final_world_state": res["final_world_state"],
                    "final_matter": res["final_matter"],
                })

    total_wall_s = round(time.perf_counter() - t_all, 3)
    now_local = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")

    soul_report = {
        "updated": now_local,
        "runs": runs_for_report,
    }
    metrics_summary = {
        "updated": now_local,
        "total_wall_s": total_wall_s,
        "budget_tokens": args.budget_tokens,
        "num_ctx": args.num_ctx,
        "seed": args.seed,
        "ollama_probe": local_info,
        "results": detailed_results,
    }

    write_utf8_lf_json(out_dir / "soul_report.json", soul_report)
    write_utf8_lf_json(out_dir / "metrics_summary.json", metrics_summary)
    write_manifest(out_dir, ["soul_report.json", "metrics_summary.json", "MANIFEST.json"], args.task_label)

    print(json.dumps({
        "done": True,
        "total_wall_s": total_wall_s,
        "runs": len(runs_for_report),
        "soul_report": str(out_dir / "soul_report.json"),
        "metrics_summary": str(out_dir / "metrics_summary.json"),
    }, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

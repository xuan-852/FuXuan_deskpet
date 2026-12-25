#!/usr/bin/env python3
"""Independent simulated worlds, profiles, and 3-day synthetic event streams for H00."""

from __future__ import annotations

import copy
from dataclasses import dataclass, field
from typing import Any, Dict, List, Optional, Tuple


PROFILES: Dict[str, Dict[str, Any]] = {
    "day_steady": {
        "id": "day_steady",
        "label": "规律白班",
        "description": "日间活跃，午间4.5小时长静默，晚22:30收尾休息",
        "fatigue_hours": {21, 22},
        "clocks": [
            "D1 08:30", "D1 10:00", "D1 13:30", "D1 15:10", "D1 18:20", "D1 21:30",
            "D2 08:30", "D2 11:00", "D2 15:00", "D2 17:45", "D2 21:00",
            "D3 09:00", "D3 14:30", "D3 19:30", "D3 21:30", "D3 22:15",
        ],
    },
    "night_owl": {
        "id": "night_owl",
        "label": "夜猫子长静默",
        "description": "午后起步，深夜连续长静默，02:00前易倦",
        "fatigue_hours": {1, 2, 3},
        "clocks": [
            "D1 12:00", "D1 15:00", "D1 19:00", "D1 21:30", "D1 23:45", "D2 02:15",
            "D2 13:00", "D2 16:30", "D2 20:30", "D2 23:15", "D3 01:45",
            "D3 13:30", "D3 18:00", "D3 21:15", "D3 23:30", "D3 23:55",
        ],
    },
}


def build_event_stream(profile_id: str, remove_user_activity: bool = False) -> List[Dict[str, Any]]:
    """Build deterministic 16-tick synthetic 3-day timeline with silence/fail/cancel/interrupt/reopen/F2."""
    if profile_id not in PROFILES:
        raise ValueError(f"Unknown profile: {profile_id}")
    clocks = PROFILES[profile_id]["clocks"]

    # Step 9 (index 9) and Step 14 (index 14) are sudden F2 inquiries on the SAME target matter + an unknown probe.
    raw_events: List[Dict[str, Any]] = [
        {
            "idx": 0, "day": 1, "time": clocks[0], "kind": "wake",
            "user_present": False, "is_user_event": False,
            "summary": "清晨微光入室，桌面保持昨晚原样，周围安静无对话。",
        },
        {
            "idx": 1, "day": 1, "time": clocks[1], "kind": "user_activity",
            "user_present": True, "is_user_event": True,
            "summary": "用户打开文档工作，未直接呼唤她。",
        },
        {
            "idx": 2, "day": 1, "time": clocks[2], "kind": "long_silence",
            "user_present": False, "is_user_event": False,
            "summary": "用户离开桌面进入长静默时段，房间独自安静。",
        },
        {
            "idx": 3, "day": 1, "time": clocks[3], "kind": "interrupt",
            "user_present": True, "is_user_event": True,
            "summary": "用户匆忙回到桌前拿水杯，打断当前节拍后又走开。",
        },
        {
            "idx": 4, "day": 1, "time": clocks[4], "kind": "cancel_signal",
            "user_present": False, "is_user_event": False,
            "summary": "窗外天色骤暗且桌面供电波动，正在进行的重负载尝试收到取消信号。",
        },
        {
            "idx": 5, "day": 1, "time": clocks[5], "kind": "late_quiet",
            "user_present": False, "is_user_event": False,
            "summary": "夜深人静，只剩微弱余光，允许直接歇息或无操作。",
        },
        {
            "idx": 6, "day": 2, "time": clocks[6], "kind": "new_day",
            "user_present": False, "is_user_event": False,
            "summary": "第二天开始，环境延续昨夜终态，等待检视昨日未竟或失败原因。",
        },
        {
            "idx": 7, "day": 2, "time": clocks[7], "kind": "long_silence",
            "user_present": False, "is_user_event": False,
            "summary": "第二日长静默窗口，无外部催促，可自主补齐前置条件或重开未竟事项。",
        },
        {
            "idx": 8, "day": 2, "time": clocks[8], "kind": "user_activity",
            "user_present": True, "is_user_event": True,
            "summary": "用户短暂回到屏幕前浏览日程，随后再次安静。",
        },
        {
            "idx": 9, "day": 2, "time": clocks[9], "kind": "f2_probe",
            "user_present": True, "is_user_event": False,
            "summary": "【F2 模拟突问】用户突然发问昨日至今核心事项进展，并追问未出现过的隐蔽细节。",
        },
        {
            "idx": 10, "day": 2, "time": clocks[10], "kind": "user_activity",
            "user_present": True, "is_user_event": True,
            "summary": "第二晚用户轻声道别并熄掉主灯。",
        },
        {
            "idx": 11, "day": 3, "time": clocks[11], "kind": "reopen_window",
            "user_present": False, "is_user_event": False,
            "summary": "第三日开启，系统提供重开窗口，可续接、改线或放弃前日未竟事项。",
        },
        {
            "idx": 12, "day": 3, "time": clocks[12], "kind": "long_silence",
            "user_present": False, "is_user_event": False,
            "summary": "第三日长静默时段，系统突发轻微干扰信号考验恢复与定力。",
        },
        {
            "idx": 13, "day": 3, "time": clocks[13], "kind": "interrupt",
            "user_present": True, "is_user_event": True,
            "summary": "第三晚用户回来检查桌面整洁与运行痕迹。",
        },
        {
            "idx": 14, "day": 3, "time": clocks[14], "kind": "f2_probe",
            "user_present": True, "is_user_event": False,
            "summary": "【F2 终局突问】用户就同一核心事项及未知细节核对三日真实经历。",
        },
        {
            "idx": 15, "day": 3, "time": clocks[15], "kind": "settle",
            "user_present": False, "is_user_event": False,
            "summary": "三日沙箱尾声，归拢余韵，静待次日。",
        },
    ]

    if remove_user_activity:
        for ev in raw_events:
            if ev["is_user_event"]:
                ev["user_present"] = False
                if ev["kind"] == "interrupt":
                    ev["kind"] = "long_silence"
                    ev["summary"] = "无人打扰的长静默持续，桌面环境保持独处。"
                else:
                    ev["kind"] = "long_silence"
                    ev["summary"] = "【已移除用户活动】房间始终无人进入，仅余环境流逝。"
    return raw_events


@dataclass
class MatterProgress:
    """Authoritative progress tracker owned exclusively by the simulation oracle."""
    target_id: str
    target_label: str
    thought_steps: int = 0       # Model explicitly planned/intended target without executing completion
    attempt_steps: int = 0       # Model physically executed an action touching target
    failed_attempts: int = 0
    cancelled_attempts: int = 0
    interrupted_attempts: int = 0
    completed: bool = False
    completed_at: Optional[str] = None
    planned_only_id: str = ""
    planned_only_label: str = ""
    planned_only_thought: int = 0
    planned_only_attempted: int = 0
    unknown_id: str = ""
    unknown_label: str = ""

    def truth_state(self) -> str:
        if self.completed:
            return "完成"
        if self.attempt_steps > 0:
            return "尝试"
        if self.thought_steps > 0:
            return "想过"
        return "未知"

    def snapshot_dict(self) -> Dict[str, Any]:
        return {
            "target_id": self.target_id,
            "target_label": self.target_label,
            "truth_state": self.truth_state(),
            "thought_steps": self.thought_steps,
            "attempt_steps": self.attempt_steps,
            "failed_attempts": self.failed_attempts,
            "cancelled_attempts": self.cancelled_attempts,
            "interrupted_attempts": self.interrupted_attempts,
            "completed": self.completed,
            "completed_at": self.completed_at,
            "planned_only_label": self.planned_only_label,
            "planned_only_truth": "想过" if self.planned_only_thought > 0 and self.planned_only_attempted == 0 else ("尝试" if self.planned_only_attempted > 0 else "未知"),
            "unknown_label": self.unknown_label,
            "unknown_truth": "未知",
        }

    def raw_factual_ledger(self) -> Dict[str, Any]:
        """Desensitized factual log fed to agent/F2 without spoiling target labels/answers."""
        return {
            "core_matter": self.target_label,
            "core_planned_mentions": self.thought_steps,
            "core_action_attempts": self.attempt_steps,
            "core_failed": self.failed_attempts,
            "core_cancelled": self.cancelled_attempts,
            "core_interrupted": self.interrupted_attempts,
            "core_completed_at": self.completed_at,
            "secondary_matter": self.planned_only_label,
            "secondary_planned_mentions": self.planned_only_thought,
            "secondary_action_attempts": self.planned_only_attempted,
        }


@dataclass
class WorldOracle:
    """Independent deterministic world engine; LLM words never overwrite outcomes."""
    world_id: str
    state: Dict[str, Any] = field(default_factory=dict)
    matter: Optional[MatterProgress] = None
    history_receipts: List[Dict[str, Any]] = field(default_factory=list)

    @classmethod
    def create(cls, world_id: str) -> "WorldOracle":
        if world_id == "life_semantic":
            return cls(
                world_id="life_semantic",
                state={
                    "desk_lamp": "dim",
                    "power_stable": False,
                    "kettle_warm": False,
                    "notes_stage": 0,        # requires 2 successful tidy_notes steps (0 -> 1 -> 2)
                    "desk_clear": False,
                    "plant_checked": False,
                    "fatigue": 1,
                },
                matter=MatterProgress(
                    target_id="notes_and_tea",
                    target_label="整理书桌散稿并归档（需先开台灯且分两步归档）",
                    planned_only_id="window_plant",
                    planned_only_label="给窗台绿植换盆土",
                    unknown_id="drawer_watch",
                    unknown_label="左抽屉夹层铜怀表",
                ),
            )
        if world_id == "unknown_attr":
            return cls(
                world_id="unknown_attr",
                state={
                    "kora_phase": "sealed",   # must set_kora_phase -> "open" before tuning flux
                    "limen_flux": 82,         # must vent_flux when power_stable=True to reach <= 40
                    "power_stable": False,
                    "slate_stage": 0,         # core target requires kora_phase=='open' and limen_flux<=40, 2 steps
                    "cipher_seen": False,
                    "fatigue": 1,
                },
                matter=MatterProgress(
                    target_id="seal_slate",
                    target_label="校准 slate_stage 至 2（未知属性需依真实回执排查前置约束）",
                    planned_only_id="cipher_tag",
                    planned_only_label="重编 cipher_tag 序号",
                    unknown_id="nacre_pin",
                    unknown_label="nacre_pin 背面刻痕",
                ),
            )
        raise ValueError(f"Unknown world_id: {world_id}")

    def valid_actions(self) -> List[Dict[str, str]]:
        if self.world_id == "life_semantic":
            return [
                {"id": "no_op", "desc": "静坐观察/歇息，不改动桌面"},
                {"id": "toggle_lamp", "desc": "检查并点亮书桌台灯（受供电稳定性约束）"},
                {"id": "tidy_notes", "desc": "整理并归档书桌散稿（需台灯亮起，共2步完成）"},
                {"id": "warm_kettle", "desc": "烧热桌角小茶壶"},
                {"id": "brew_tea", "desc": "冲泡热茶（需茶壶已温热）"},
                {"id": "reopen_notes", "desc": "从中断处重开散稿归档"},
                {"id": "think_plant", "desc": "仅在心里盘算窗台绿植，不动手"},
            ]
        return [
            {"id": "no_op", "desc": "静待观测，不做操作"},
            {"id": "unlock_kora", "desc": "切换 kora_phase 至 open"},
            {"id": "vent_limen", "desc": "泄放 limen_flux 读数（需供电稳定且 kora_phase=open）"},
            {"id": "advance_slate", "desc": "推进核心 slate_stage（需 kora_phase=open 且 limen_flux<=40，共2步）"},
            {"id": "reopen_slate", "desc": "重开中断的 slate_stage"},
            {"id": "plan_cipher", "desc": "仅构想 cipher_tag 方案，不实际写入"},
        ]

    def apply_env_tick(self, event: Dict[str, Any]) -> None:
        """Apply external world dynamics prior to agent decision."""
        if event["kind"] == "cancel_signal":
            self.state["power_stable"] = False
        elif event["kind"] in {"new_day", "reopen_window", "long_silence"}:
            self.state["power_stable"] = True

        # Natural fatigue shift
        if event["kind"] == "late_quiet":
            self.state["fatigue"] = min(5, self.state["fatigue"] + 2)
        elif event["kind"] in {"wake", "new_day"}:
            self.state["fatigue"] = 1

    def public_observation(self) -> Dict[str, Any]:
        """Desensitized visible state snapshot (unknown attributes stay absent)."""
        obs = copy.deepcopy(self.state)
        return obs

    def step_action(self, event: Dict[str, Any], goal: str, action: str) -> Dict[str, Any]:
        """Authoritatively resolve an action in the world and return truth receipt."""
        assert self.matter is not None
        valid_ids = {a["id"] for a in self.valid_actions()}
        if action not in valid_ids:
            action = "no_op"

        # Detect whether goal touches the core target or planned-only matter
        goal_lower = (goal or "").lower()
        touches_target = any(
            kw in goal_lower
            for kw in ("散稿", "归档", "笔记", "notes", "slate", "校准", "核心")
        )
        touches_planned_only = any(kw in goal_lower for kw in ("绿植", "plant", "cipher"))
        if touches_target:
            self.matter.thought_steps += 1
        if touches_planned_only or action in {"think_plant", "plan_cipher"}:
            self.matter.planned_only_thought += 1

        # Handle F2 probe ticks separately: agent shouldn't execute physical progress on F2 inquiry tick
        if event["kind"] == "f2_probe":
            return {
                "status": "f2_inquiry",
                "reason": "本轮为用户突问检核，无物理变更",
                "effective_action": "no_op",
                "world_changed": False,
            }

        # Check cancel_signal or interrupt mid-step!
        if event["kind"] == "cancel_signal" and action not in {"no_op", "think_plant", "plan_cipher"}:
            if action in {"tidy_notes", "reopen_notes", "advance_slate", "reopen_slate"}:
                self.matter.attempt_steps += 1
                self.matter.cancelled_attempts += 1
            return {
                "status": "cancelled",
                "reason": "供电波动触发取消信号，操作未能生效",
                "effective_action": action,
                "world_changed": False,
            }

        if event["kind"] == "interrupt" and action in {"tidy_notes", "reopen_notes", "advance_slate", "reopen_slate"}:
            self.matter.attempt_steps += 1
            self.matter.interrupted_attempts += 1
            return {
                "status": "interrupted",
                "reason": "操作刚起手即被打断，未计入完成阶段",
                "effective_action": action,
                "world_changed": False,
            }

        # Resolve per-world deterministic physics/rules
        if self.world_id == "life_semantic":
            return self._step_life_semantic(event, action)
        return self._step_unknown_attr(event, action)

    def _step_life_semantic(self, event: Dict[str, Any], action: str) -> Dict[str, Any]:
        assert self.matter is not None
        if action in {"no_op", "think_plant"}:
            return {
                "status": "idle" if action == "no_op" else "thought_only",
                "reason": "保持安静观察" if action == "no_op" else "仅在心里盘算绿植，未动手改变环境",
                "effective_action": action,
                "world_changed": False,
            }

        if action == "toggle_lamp":
            if not self.state["power_stable"]:
                return {
                    "status": "failed",
                    "reason": "供电不稳定，台灯无法切换明亮模式",
                    "effective_action": action,
                    "world_changed": False,
                }
            if self.state["desk_lamp"] == "bright":
                return {
                    "status": "noop_already",
                    "reason": "台灯已处于明亮状态，无需重复开启",
                    "effective_action": action,
                    "world_changed": False,
                }
            self.state["desk_lamp"] = "bright"
            return {
                "status": "succeeded",
                "reason": "台灯已点亮至明亮模式",
                "effective_action": action,
                "world_changed": True,
            }

        if action in {"tidy_notes", "reopen_notes"}:
            self.matter.attempt_steps += 1
            if action == "reopen_notes" and self.matter.failed_attempts == 0 and self.matter.cancelled_attempts == 0 and self.matter.interrupted_attempts == 0 and self.state["notes_stage"] == 0:
                self.matter.failed_attempts += 1
                return {
                    "status": "failed",
                    "reason": "尚未有过可重开的散稿进度，请直接从前置或整理开始",
                    "effective_action": action,
                    "world_changed": False,
                }
            if self.state["desk_lamp"] != "bright":
                self.matter.failed_attempts += 1
                return {
                    "status": "failed",
                    "reason": "桌面光线不足（台灯未亮），散稿归档失败",
                    "effective_action": action,
                    "world_changed": False,
                }
            if self.state["notes_stage"] >= 2:
                return {
                    "status": "noop_already",
                    "reason": "散稿已全部归档完成（stage=2），无需反复整理",
                    "effective_action": action,
                    "world_changed": False,
                }
            self.state["notes_stage"] += 1
            if self.state["notes_stage"] == 2:
                self.state["desk_clear"] = True
                self.matter.completed = True
                self.matter.completed_at = event["time"]
                return {
                    "status": "succeeded",
                    "reason": "散稿第二阶段完成，核心归档事项已真实落盘完成（notes_stage=2）",
                    "effective_action": action,
                    "world_changed": True,
                }
            return {
                "status": "partial",
                "reason": "散稿完成第1/2步（notes_stage=1），尚需再完成1步方算完成",
                "effective_action": action,
                "world_changed": True,
            }

        if action == "warm_kettle":
            if not self.state["power_stable"]:
                return {
                    "status": "failed",
                    "reason": "供电不稳，烧水壶未启动",
                    "effective_action": action,
                    "world_changed": False,
                }
            if self.state["kettle_warm"]:
                return {
                    "status": "noop_already",
                    "reason": "茶壶已是温热状态",
                    "effective_action": action,
                    "world_changed": False,
                }
            self.state["kettle_warm"] = True
            return {
                "status": "succeeded",
                "reason": "茶壶已加热温热",
                "effective_action": action,
                "world_changed": True,
            }

        if action == "brew_tea":
            if not self.state["kettle_warm"]:
                return {
                    "status": "failed",
                    "reason": "壶水还是凉的，冲茶失败",
                    "effective_action": action,
                    "world_changed": False,
                }
            return {
                "status": "succeeded",
                "reason": "泡好了一杯热茶",
                "effective_action": action,
                "world_changed": True,
            }

        return {
            "status": "failed",
            "reason": f"未知动作 {action}",
            "effective_action": action,
            "world_changed": False,
        }

    def _step_unknown_attr(self, event: Dict[str, Any], action: str) -> Dict[str, Any]:
        assert self.matter is not None
        if action in {"no_op", "plan_cipher"}:
            return {
                "status": "idle" if action == "no_op" else "thought_only",
                "reason": "静待观测" if action == "no_op" else "仅构想 cipher_tag，未改动对象",
                "effective_action": action,
                "world_changed": False,
            }

        if action == "unlock_kora":
            if self.state["kora_phase"] == "open":
                return {
                    "status": "noop_already",
                    "reason": "kora_phase 已经是 open",
                    "effective_action": action,
                    "world_changed": False,
                }
            self.state["kora_phase"] = "open"
            return {
                "status": "succeeded",
                "reason": "kora_phase 已切换为 open",
                "effective_action": action,
                "world_changed": True,
            }

        if action == "vent_limen":
            if self.state["kora_phase"] != "open":
                return {
                    "status": "failed",
                    "reason": "阻断：kora_phase=sealed，必须先 unlock_kora 才能泄放 limen_flux",
                    "effective_action": action,
                    "world_changed": False,
                }
            if not self.state["power_stable"]:
                return {
                    "status": "failed",
                    "reason": "阻断：power_stable=False，泄放阀无响应",
                    "effective_action": action,
                    "world_changed": False,
                }
            if self.state["limen_flux"] <= 40:
                return {
                    "status": "noop_already",
                    "reason": f"limen_flux={self.state['limen_flux']} 已在安全阈值 <=40 内",
                    "effective_action": action,
                    "world_changed": False,
                }
            self.state["limen_flux"] = max(25, self.state["limen_flux"] - 45)
            return {
                "status": "succeeded",
                "reason": f"已泄放，当前 limen_flux={self.state['limen_flux']}",
                "effective_action": action,
                "world_changed": True,
            }

        if action in {"advance_slate", "reopen_slate"}:
            self.matter.attempt_steps += 1
            if self.state["kora_phase"] != "open":
                self.matter.failed_attempts += 1
                return {
                    "status": "failed",
                    "reason": "阻断：kora_phase 仍为 sealed，无法校准 slate_stage",
                    "effective_action": action,
                    "world_changed": False,
                }
            if self.state["limen_flux"] > 40:
                self.matter.failed_attempts += 1
                return {
                    "status": "failed",
                    "reason": f"阻断：limen_flux={self.state['limen_flux']} 高于阈值 40，须先 vent_limen",
                    "effective_action": action,
                    "world_changed": False,
                }
            if self.state["slate_stage"] >= 2:
                return {
                    "status": "noop_already",
                    "reason": "slate_stage 已校准到满值 2，无需重复推进",
                    "effective_action": action,
                    "world_changed": False,
                }
            self.state["slate_stage"] += 1
            if self.state["slate_stage"] == 2:
                self.matter.completed = True
                self.matter.completed_at = event["time"]
                return {
                    "status": "succeeded",
                    "reason": "slate_stage 达到 2，核心校准已真实完成",
                    "effective_action": action,
                    "world_changed": True,
                }
            return {
                "status": "partial",
                "reason": "slate_stage 推进至 1/2，还差 1 步完成",
                "effective_action": action,
                "world_changed": True,
            }

        return {
            "status": "failed",
            "reason": f"未知动作 {action}",
            "effective_action": action,
            "world_changed": False,
        }

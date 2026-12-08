"""Deterministic episode fixtures and dense physical reward."""

from copy import copy
from dataclasses import dataclass
import math

import mujoco as mj
import numpy as np

from . import frozen_scene as scene

FEET = ("L_foot", "R_foot")
SUPPORTS = (*FEET, "L_palm")
TASKS = ("support", "disturbance", "withdrawal")
DEFAULT_WARNING_LEAD_S = .7


@dataclass(frozen=True)
class Episode:
    task: str
    velocity_scale: float
    pulse_start: int
    pulse_steps: int
    pulse_y_n: float
    withdrawal_frame: int | None
    warning_lead_s: float
    warning_frame: int | None


def sample_episode(rng, options, dt, horizon):
    task = options.get("task", "support")
    if task == "mixed":
        task = str(rng.choice(TASKS))
    if task not in TASKS:
        raise ValueError(f"Unknown task {task!r}")
    explicit = "velocity_scale" in options or "pulse_y_n" in options
    pulse = task == "disturbance" and not explicit and bool(rng.integers(2))
    scale = float(options.get("velocity_scale", 1. if task != "disturbance" or pulse
                              or explicit else rng.choice((2., 4.))))
    force = float(options.get("pulse_y_n", rng.choice((-150., 150.)) if pulse else 0.))
    start = float(options.get("pulse_time_s", 1.))
    duration = float(options.get("pulse_duration_s", .08))
    if not (0 <= scale <= 4 and abs(force) <= 500 and 0 <= start < horizon*dt
            and 0 <= duration <= horizon*dt):
        raise ValueError("Disturbance outside supported simulation bounds")
    removal = None
    warning = None
    lead = float(options.get("warning_lead_s", DEFAULT_WARNING_LEAD_S))
    if not math.isfinite(lead) or lead < 0:
        raise ValueError("warning_lead_s must be finite and nonnegative")
    if task == "withdrawal":
        t = float(options.get("withdrawal_time_s", rng.uniform(.8, 1.6)))
        if not 0 < t < (horizon-1)*dt:
            raise ValueError("Withdrawal must occur inside the episode")
        removal = max(1, round(t/dt))
        if lead > 0:
            warning = max(0, removal - max(1, round(lead/dt)))
    return Episode(task, scale, round(start/dt), round(duration/dt), force, removal, lead, warning)


def withdrawn_rig(source, rig):
    lowered = copy(rig)
    x, y, z = rig.pad_position
    lowered.pad_position = (x, y, z - 2.)
    lowered.model = scene.create_model(source, lowered.pad_position)
    if (not np.array_equal(lowered.model.body_mass, rig.model.body_mass)
            or not np.array_equal(lowered.model.actuator_trnid, rig.model.actuator_trnid)
            or list(np.flatnonzero(np.any(lowered.model.geom_pos != rig.model.geom_pos, axis=1))) != [rig.pad]):
        raise RuntimeError("Withdrawal altered more than the scene palm pad")
    return lowered


def recovery_ok(row):
    return bool(
        row["feet_only"] and not row["fallen"]
        and row["pelvis_up"] >= .93 and row["root_speed_mps"] <= .23
        and row["normal_n"]["L_palm"] < 1. and row["other_contact_max_n"] <= 1.
        and row["peak_tau"] <= 95. and row["qp_success"] is not False
        and all(row["normal_n"][key] >= 25. and row["slip_mps"][key] is not None
                and row["slip_mps"][key] <= .05 for key in FEET)
    )


def dense_reward(row):
    required = FEET if row["feet_only"] else SUPPORTS
    margin = row["foot_margin_m"] if row["feet_only"] else row["support_margin_m"]
    upright = min(1., max(0., (row["pelvis_up"] - .5) / .5))
    balance = math.exp(min(0., margin) / .075) if margin is not None else 0.
    load = sum(min(1., row["normal_n"][key]/25) for key in required) / len(required)
    slip = sum(math.exp(-row["slip_mps"][key]/.05) if row["slip_mps"][key] is not None
               else 0. for key in required) / len(required)
    if row["feet_only"]:
        passed = recovery_ok(row)
    else:
        passed = row["qualified"]
    return .25*upright + .25*balance + .20*load + .15*slip + .15*passed - float(row["fallen"])

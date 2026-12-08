"""Build a scene or sample one calibrated point from the discrete envelope."""

from hashlib import sha256
import json
import os
from pathlib import Path
from threading import Lock

import numpy as np

from . import frozen_scene as scene

PLANT_SHA = "5876184a2a9d3266d50587e5ed2f043d4395e18ef0b81c026edc5c640c6edfc3"
BASELINE = (0, 0)
ASSETS = Path(os.environ.get("G2_CLOUD_ASSETS", Path(__file__).resolve().parent / "assets"))
_RIG_INIT = Lock()


def load_assets():
    source = (ASSETS / "smpl_humanoid.xml").read_bytes()
    if sha256(source).hexdigest() != PLANT_SHA:
        raise ValueError("Plant XML SHA-256 differs from G1 sign-off")
    calibration = json.loads((ASSETS / "calibration.json").read_text(encoding="utf-8"))
    if calibration["plant_sha256"] != PLANT_SHA:
        raise ValueError("Calibration Plant SHA-256 differs from G1 sign-off")
    return source, calibration


def safe_points(calibration):
    return tuple(tuple(entry["terrain_mm"]) for entry in calibration["safe_points"])


def sample(calibration, *, seed=None, count=1):
    """Return count distinct measured points, sampled without replacement."""
    points = safe_points(calibration)
    if not 1 <= count <= len(points):
        raise ValueError(f"Requested {count} distinct terrains, only {len(points)} measured safe")
    indices = np.random.default_rng(seed).choice(len(points), count, replace=False)
    return tuple(points[int(index)] for index in indices)


def build_rig(source, terrain_mm, seed):
    # The signed-off initializer reads its module seed. Serialize only that
    # initialization and restore it so parallel environments cannot race it.
    with _RIG_INIT:
        original_seed = scene.SEED
        scene.SEED = seed
        try:
            rig = scene.FixedRig(source)
        finally:
            scene.SEED = original_seed
    dy, dz = terrain_mm
    if (dy, dz) != BASELINE:
        initial = scene.state_snapshot(rig.start)
        x, y, z = rig.pad_position
        rig.pad_position = (x, y + dy / 1000, z + dz / 1000)
        rig.model = scene.create_model(source, rig.pad_position)
        rig.start = scene.mj.MjData(rig.model)
        scene.restore_state(rig.start, initial)
    return rig

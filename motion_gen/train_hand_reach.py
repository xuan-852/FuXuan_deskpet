"""Fit a small, endpoint-conditioned wrist path distribution from StayStill motion."""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import sys

import numpy as np

from schema import CORE_BONES, ROT_DIM, TARGET_FPS, rot6d_to_matrix
from curation.staystill_rights import verify

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools/motion_pipeline/scripts"))
from retarget import Retargeter
from rig import load_rig

PROGRESS = np.linspace(0., 1., 21)


def basis(progress: np.ndarray) -> np.ndarray:
    envelope = 16 * progress**2 * (1 - progress)**2
    return np.column_stack((envelope, envelope * (2 * progress - 1)))


def wrist_positions(solver: Retargeter, poses: np.ndarray) -> list[np.ndarray]:
    local = rot6d_to_matrix(poses[:, :ROT_DIM].reshape(-1, len(CORE_BONES), 6))
    driven = {solver.human_index[name]: local[:, i] for i, name in enumerate(CORE_BONES)}
    positions, rotations = {}, {}
    for i in solver.order:
        bone = solver.rig.bones[i]
        offset = poses[:, ROT_DIM:ROT_DIM + 3] if i == solver.hips_index else bone.local_position
        rotation = driven.get(i, solver.rest_local_rotation[i])
        parent_rotation = rotations.get(bone.parent, np.eye(3))
        positions[i] = positions.get(bone.parent, 0) + np.einsum("...ij,...j->...i", parent_rotation, offset)
        rotations[i] = parent_rotation @ rotation
    chest = positions[solver.human_index["Chest"]]
    return [(positions[solver.human_index[side + "Hand"]] - chest) * [sign, 1, 1]
            for side, sign in (("Left", -1), ("Right", 1))]


def reach_windows(wrist: np.ndarray) -> list[tuple[np.ndarray, np.ndarray]]:
    windows = []
    for size in (17, 25, 33):
        for start in range(0, len(wrist) - size + 1, 8):
            window = wrist[start:start + size]
            delta = window[-1] - window[0]
            distance = np.linalg.norm(delta)
            travel = np.linalg.norm(np.diff(window, axis=0), axis=1).sum()
            if distance < .085 or travel > 1.6 * distance:
                continue
            direction = delta / distance
            offset = (window - window[0]) / distance
            progress = offset @ direction
            # Use distance along the reach, so tempo remains a separate runtime input.
            if np.any(np.diff(progress) < -.025):
                continue
            progress = np.maximum.accumulate(np.clip(progress, 0, 1))
            transverse = offset - (offset @ direction)[:, None] * direction
            if np.max(np.linalg.norm(transverse, axis=1)) > .60:
                continue
            curve = np.column_stack([np.interp(PROGRESS, progress, transverse[:, i]) for i in range(3)])
            curve[0] = curve[-1] = 0.
            windows.append((direction, curve))
    return windows


def fit(rows: list[tuple[str, np.ndarray, np.ndarray]]) -> tuple[np.ndarray, np.ndarray]:
    groups = Counter(group for group, _, _ in rows)
    inputs = np.array([np.r_[1., direction] for _, direction, _ in rows])
    curves = np.array([curve for _, _, curve in rows])
    weights = np.array([1. / np.sqrt(groups[group]) for group, _, _ in rows])
    shape = basis(PROGRESS)
    coefficients = np.einsum("kl,nlj->nkj", np.linalg.pinv(shape), curves).reshape(len(rows), 6)
    design = weights[:, None] * inputs
    ridge = .2 * np.eye(inputs.shape[1])
    ridge[0, 0] = 0.
    regression = np.linalg.solve(design.T @ design + ridge,
                                 design.T @ (weights[:, None] * coefficients))
    residual = (coefficients - inputs @ regression) * weights[:, None]
    _, singular, vectors = np.linalg.svd(residual, full_matrices=False)
    modes = vectors[:2] * (singular[:2, None] / np.linalg.norm(weights))
    return regression, modes


def evaluate(rows: list[tuple[str, np.ndarray, np.ndarray]], regression: np.ndarray) -> dict:
    learned, straight = [], []
    for _, direction, curve in rows:
        prior = basis(PROGRESS) @ (np.r_[1., direction] @ regression).reshape(2, 3)
        prior -= (prior @ direction)[:, None] * direction
        learned.append(np.sqrt(np.mean(np.sum((prior - curve)**2, axis=1))))
        straight.append(np.sqrt(np.mean(np.sum(curve**2, axis=1))))
    return dict(windows=len(rows), performer_groups=len({group for group, _, _ in rows}),
                learned_mean_normalized_error=float(np.mean(learned)),
                straight_mean_normalized_error=float(np.mean(straight)))


def train(manifest: Path, output: Path) -> dict:
    raw = manifest.read_bytes()
    records = json.loads(raw.decode("utf-8-sig"))["clips"]
    solver = Retargeter(load_rig(ROOT / "tools/motion_pipeline/config/fuxuan_rig.json"))
    sets = {split: [] for split in ("train", "validation", "test")}
    splits, used = {}, []
    for row in records:
        if not row.get("normalized_npz"):
            continue
        verify(row)
        split, group = row["split"], row["group_id"]
        if splits.setdefault(group, split) != split:
            raise ValueError(f"Repeated performer across dataset splits: {group}")
        path = Path(row["normalized_npz"])
        with np.load(path, allow_pickle=False) as data:
            if (data["bone_names"].tolist() != CORE_BONES or int(data["fps"]) != TARGET_FPS or
                    data["source_sha256"].item() != row["source_sha256"] or
                    data["source_interval"].tolist() != [row["start_frame"], row["end_frame"]]):
                raise ValueError(f"Motion provenance or rotation layout mismatch: {row['clip_id']}")
            for wrist in wrist_positions(solver, data["poses"]):
                sets[split].extend((group, direction, curve) for direction, curve in reach_windows(wrist))
        used.append(row)
    if len({group for group, _, _ in sets["train"]}) < 6 or not all(sets.values()):
        raise ValueError("Fit needs independent train, validation and test reaches")
    regression, modes = fit(sets["train"])
    gain = min((0., .2, .4, .6, .8, 1.), key=lambda scale: evaluate(
        sets["validation"], scale * regression)["learned_mean_normalized_error"])
    regression *= gain
    report = {split: evaluate(rows, regression) for split, rows in sets.items()}
    row = used[0]
    meta = dict(schema=1, sourceUrl=row["source_url"], attribution=row["attribution"],
                licenseNotice=Path(row["license_notice"]).read_text(encoding="utf-8-sig"),
                manifestSha256=hashlib.sha256(raw).hexdigest(), validationMeanGain=gain, validation=report,
                coefficients=regression.reshape(-1, 3).round(7).tolist(), variation=modes.reshape(-1, 3).round(7).tolist())
    # Unity serializes vectors as objects rather than numeric triples.
    for field in ("coefficients", "variation"):
        meta[field] = [dict(zip("xyz", vector)) for vector in meta[field]]
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(meta, ensure_ascii=False, indent=2, allow_nan=False) + "\n", encoding="utf8")
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("provenance", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    print(json.dumps(train(args.provenance, args.output), indent=2))

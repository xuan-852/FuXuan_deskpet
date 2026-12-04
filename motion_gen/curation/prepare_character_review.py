"""Bind official-prefab mesh review inputs to exact normalized and source bytes."""
from __future__ import annotations

import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import sys

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from schema import CORE_BONES, ROT_DIM, TARGET_FPS, rot6d_to_matrix
from curation.build_expansion_batch import validate_pose_rows
from bvh import matrix_to_quaternion


def xyz(point: np.ndarray) -> dict[str, float]:
    return dict(zip("xyz", map(float, point)))


def frames_from_poses(poses: np.ndarray) -> list[dict]:
    validate_pose_rows(poses)
    rotations = rot6d_to_matrix(poses[:, :ROT_DIM].reshape(-1, len(CORE_BONES), 6))
    quats = np.array([matrix_to_quaternion(matrix) for matrix in rotations.reshape(-1, 3, 3)])
    quats = quats.reshape(len(poses), -1)
    hips = poses[:, ROT_DIM:ROT_DIM + 3]
    velocity = poses[:, ROT_DIM + 3:ROT_DIM + 6].astype(np.float64)
    velocity[0] = 0
    yaw = np.cumsum(velocity[:, 2] / TARGET_FPS)
    c, s = np.cos(yaw), np.sin(yaw)
    # Invert frame_velocities using the destination frame heading.
    delta = np.column_stack((c * velocity[:, 0] + s * velocity[:, 1], np.zeros(len(yaw)),
                             -s * velocity[:, 0] + c * velocity[:, 1]))
    root = np.cumsum(delta / TARGET_FPS, axis=0)
    return [dict(q=q.tolist(), hips=xyz(h), root=xyz(p), yaw=float(a))
            for q, h, p, a in zip(quats, hips, root, np.degrees(yaw))]


def prepare(provenance: Path, out: Path, clip_ids: list[str], stride: int) -> None:
    if stride < 1 or not clip_ids or len(set(clip_ids)) != len(clip_ids):
        raise ValueError("Expected unique clip IDs and a positive sample stride")
    raw_manifest = provenance.read_bytes()
    records = json.loads(raw_manifest.decode("utf-8-sig"))["clips"]
    indexed = {row["clip_id"]: row for row in records}
    if len(indexed) != len(records):
        raise ValueError("Duplicate provenance clip ID")
    clips, bindings = [], []
    source_hashes = {}
    for clip_id in clip_ids:
        if not re.fullmatch(r"[a-zA-Z0-9_-]+", clip_id):
            raise ValueError(f"Invalid clip ID: {clip_id}")
        row = indexed[clip_id]
        source = Path(row["source_path"])
        if source not in source_hashes:
            with source.open("rb") as source_file:
                source_hashes[source] = hashlib.file_digest(source_file, "sha256").hexdigest()
        if source_hashes[source] != row["source_sha256"]:
            raise ValueError(f"Source SHA-256 mismatch for {clip_id}")
        npz = Path(row["normalized_npz"])
        raw_npz = npz.read_bytes()
        with np.load(io.BytesIO(raw_npz), allow_pickle=False) as curves:
            if curves["bone_names"].tolist() != CORE_BONES or int(curves["fps"].item()) != TARGET_FPS:
                raise ValueError(f"Unexpected normalized pose schema for {clip_id}")
            interval = int(row["start_frame"]), int(row["end_frame"])
            if "source_interval" in curves and tuple(curves["source_interval"].tolist()) != interval:
                raise ValueError(f"Source interval mismatch for {clip_id}")
            frames = frames_from_poses(curves["poses"])
        clips.append(dict(id=clip_id, frames=frames))
        bindings.append(dict(clip_id=clip_id, source_sha256=row["source_sha256"],
                             normalized_npz_sha256=hashlib.sha256(raw_npz).hexdigest(),
                             source_interval=interval, frame_count=len(frames)))
    out.mkdir(parents=True, exist_ok=False)
    batch = dict(bones=CORE_BONES, clips=clips, fps=TARGET_FPS, views=[0, 75, -75], sampleStride=stride)
    frames_bytes = json.dumps(batch, separators=(",", ":"), allow_nan=False).encode()
    (out / "frames.json").write_bytes(frames_bytes)
    (out / "review-inputs.json").write_text(json.dumps(dict(
        provenance_sha256=hashlib.sha256(raw_manifest).hexdigest(),
        frames_json_sha256=hashlib.sha256(frames_bytes).hexdigest(),
        fps=TARGET_FPS, views=batch["views"], sample_stride=stride, clips=bindings,
    ), indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("provenance", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--clip", action="append", required=True)
    parser.add_argument("--stride", type=int, default=1)
    args = parser.parse_args()
    prepare(args.provenance, args.out, args.clip, args.stride)

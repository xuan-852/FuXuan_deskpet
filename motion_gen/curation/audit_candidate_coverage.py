"""Audit exported candidate integrity and exact source-interval blind-review coverage.

Inputs: curated_v1 candidate_manifest.json and blind-batch directories.
Outputs: JSON with separate mechanical acceptance, rendering and judge coverage;
no VLM label or partial source overlap is promoted into an approved candidate.
"""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re

import numpy as np

REPO_ROOT = Path(__file__).resolve().parents[2]


def frame_number(value: int | str) -> int:
    if type(value) is int:
        return value
    match = re.fullmatch(r"\s*(\d+)f(?:\s+\(.*\))?\s*", str(value))
    if not match:
        raise ValueError(f"Invalid source frame: {value!r}")
    return int(match.group(1))


def interval_key(row: dict, hashes: dict[Path, str]) -> tuple[str, int, int]:
    fingerprint = row.get("source_sha256") or row.get("sha256")
    if not fingerprint and row.get("source_path"):
        source = Path(row["source_path"])
        if source not in hashes:
            hashes[source] = hashlib.sha256(source.read_bytes()).hexdigest()
        fingerprint = hashes[source]
    if not isinstance(fingerprint, str) or not re.fullmatch(r"[0-9a-fA-F]{64}", fingerprint):
        raise ValueError("Missing SHA-256 source identity")
    start = frame_number(row.get("start_frame", row.get("trim_start")))
    end = frame_number(row.get("end_frame", row.get("trim_end")))
    if start < 0 or end <= start:
        raise ValueError(f"Invalid inclusive interval {start}:{end}")
    return fingerprint.casefold(), start, end


def inspect_npz(path: Path, max_step_deg: float = 45.0) -> dict:
    with np.load(path, allow_pickle=False) as data:
        quats = np.array(data["local_quats_xyzw"], dtype=np.float64)
        if quats.ndim != 3 or quats.shape[-1] != 4 or len(quats) < 2:
            raise ValueError(f"Invalid quaternion shape: {quats.shape}")
        count = len(quats)
        invalid_frames = np.zeros(count, dtype=bool)
        for name in ("root_xz", "root_yaw_rad", "hips_y", "local_quats_xyzw"):
            values = data[name]
            if len(values) != count:
                raise ValueError(f"Inconsistent frame count for {name}")
            invalid_frames |= ~np.isfinite(values).reshape(count, -1).all(axis=1)
        norms = np.linalg.norm(quats, axis=-1)
        invalid_quats = (norms < .99) | (norms > 1.01) | ~np.isfinite(norms)
        quats /= np.maximum(norms[..., None], 1e-8)
        dots = np.abs(np.sum(quats[1:] * quats[:-1], axis=-1))
        angles = np.degrees(2 * np.arccos(np.clip(dots, 0, 1)))
        maximum = float(np.max(angles))
        return {
            "frames": count,
            "nonfinite_frames": int(invalid_frames.sum()),
            "invalid_quaternions": int(invalid_quats.sum()),
            "max_joint_step_deg": maximum,
            "passed": not invalid_frames.any() and not invalid_quats.any() and maximum <= max_step_deg,
        }


def audit(candidates: list[dict], batch_dirs: list[Path], repo: Path = REPO_ROOT) -> dict:
    hashes: dict[Path, str] = {}
    reviewed: dict[tuple[str, int, int], dict] = {}
    batch_reports = []
    for batch in batch_dirs:
        provenance = json.loads((batch / "provenance.json").read_text(encoding="utf-8-sig"))
        manifest_path = batch / "batch_manifest.json"
        image_rows = {}
        bound_hashes = {}
        if manifest_path.exists():
            manifest = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
            image_rows = {row["clip_id"]: row for row in manifest.get("clips", [])}
            if manifest.get("bind_votes_to_images"):
                for cid, row in image_rows.items():
                    digest = hashlib.sha256(Path(row["image_path"]).read_bytes())
                    if row.get("views_path"):
                        digest.update(Path(row["views_path"]).read_bytes())
                    bound_hashes[cid] = digest.hexdigest()
        votes: dict[str, set[str]] = {}
        for vote_path in sorted(batch.glob("votes_*.json")):
            result = json.loads(vote_path.read_text(encoding="utf-8-sig"))
            judge = result.get("judge", vote_path.stem)
            for vote in result.get("votes", []):
                if bound_hashes and vote.get("image_sha256") != bound_hashes.get(vote["clip_id"]):
                    continue
                votes.setdefault(vote["clip_id"], set()).add(judge)
        rendered = 0
        for clip in provenance.get("clips", []):
            key = interval_key(clip, hashes)
            entry = reviewed.setdefault(key, {"judges": set(), "rendered": False})
            entry["judges"].update(votes.get(clip["clip_id"], set()))
            image = image_rows.get(clip["clip_id"], {}).get("image_path")
            exists = bool(image) and Path(image).is_file()
            entry["rendered"] |= exists
            rendered += exists
        batch_reports.append({"batch": batch.name, "rows": len(provenance.get("clips", [])),
                              "rendered": rendered,
                              "judge_counts": dict(Counter(len(votes.get(c["clip_id"], set()))
                                                           for c in provenance.get("clips", [])))})

    checks, missing, pending, exact, partial = [], [], [], [], []
    for clip in candidates:
        clip_id = clip["clip_id"]
        key = interval_key(clip, hashes)
        matched = reviewed.get(key)
        if matched:
            exact.append({"clip_id": clip_id, "judges": sorted(matched["judges"]),
                          "rendered": matched["rendered"]})
        elif any(key[0] == other[0] and max(key[1], other[1]) <= min(key[2], other[2]) for other in reviewed):
            partial.append(clip_id)
        path = clip.get("standardized_npz")
        if clip["status"] != "accepted":
            continue
        if not path or not (repo / path).is_file():
            missing.append(clip_id)
            continue
        check = inspect_npz(repo / path)
        checks.append({"clip_id": clip_id, **check})
        if not matched or len(matched["judges"]) < 3:
            pending.append(clip_id)

    result = {
        "schema": "source-interval-curation-audit-v1",
        "candidates": len(candidates),
        "mechanical_status": dict(Counter(c["status"] for c in candidates)),
        "integrity": {
            "exported_clips": len(checks), "frames": sum(c["frames"] for c in checks),
            "nonfinite_frames": sum(c["nonfinite_frames"] for c in checks),
            "invalid_quaternions": sum(c["invalid_quaternions"] for c in checks),
            "max_joint_step_deg": max((c["max_joint_step_deg"] for c in checks), default=0),
            "missing_accepted_npz": missing, "failed_clips": [c for c in checks if not c["passed"]],
        },
        "blind_review": {
            "batches": batch_reports, "source_rows": sum(b["rows"] for b in batch_reports),
            "unique_source_intervals": len(reviewed), "exact_candidates": exact,
            "exact_rendered_candidates": sum(row["rendered"] for row in exact),
            "exact_three_judge_candidates": sum(len(row["judges"]) >= 3 for row in exact),
            "partial_overlap_only": partial, "accepted_pending_three_judges": pending,
            "note": "Mechanical accepted/rejected status is independent of visual review; source overlap is not exact coverage.",
        },
    }
    result["passed_integrity"] = not missing and all(c["passed"] for c in checks)
    return result


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", type=Path, default=REPO_ROOT / "motion_gen/data/curated_v1/candidate_manifest.json")
    parser.add_argument("--batches", type=Path, nargs="+", required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    candidates = json.loads(args.manifest.read_text(encoding="utf-8-sig"))
    result = audit(candidates, args.batches)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"candidates": result["candidates"], **result["integrity"],
                      "exact_previewed": result["blind_review"]["exact_rendered_candidates"],
                      "exact_three_judge_reviewed": result["blind_review"]["exact_three_judge_candidates"],
                      "pending_accepted": len(result["blind_review"]["accepted_pending_three_judges"])}, ensure_ascii=False))
    if not result["passed_integrity"]:
        raise SystemExit(1)


if __name__ == "__main__":
    main()

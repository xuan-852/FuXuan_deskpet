"""Build exact candidate previews and new 4-second expressive cuts from verified V2 poses.

Inputs: curated_v1 and the provenance-paired fuxuan_n2_daily_v2 NPZ/JSON.
Outputs: a separate batch directory with blind temporal + six-view PNGs,
source hashes/splits, normalized per-clip NPZs, and integrity statistics.
No visual approval or invented gesture label is inferred from a source filename.
"""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import sys
import zipfile

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from schema import CORE_BONES, ROT_DIM, TARGET_FPS, quat_to_rot6d, rot6d_to_matrix  # noqa: E402
from curation.audit_candidate_coverage import frame_number, inspect_npz  # noqa: E402
from curation.render_contact_sheet import load_source, render_bvh_contact_sheet  # noqa: E402
from clean import default_source_scale, process_clip, standing_reference  # noqa: E402
from rig import load_rig  # noqa: E402
from prepare_training_data import frame_velocities  # noqa: E402

REPO_ROOT = Path(__file__).resolve().parents[2]
VIEWS = (0., 60., 120., 180., 240., 300.)


def validate_pose_rows(poses: np.ndarray) -> dict:
    poses = np.asarray(poses, dtype=np.float64)
    if poses.ndim != 2 or poses.shape[1] != 134 or len(poses) < 24:
        raise ValueError(f"Expected at least 24 rows of 134D pose, got {poses.shape}")
    if not np.isfinite(poses).all():
        raise ValueError("Nonfinite pose frame")
    rotation = poses[:, :ROT_DIM].reshape(-1, len(CORE_BONES), 6)
    if np.any(np.linalg.norm(rotation[..., :3], axis=-1) < .5) or np.any(
            np.linalg.norm(np.cross(rotation[..., :3], rotation[..., 3:]), axis=-1) < .5):
        raise ValueError("Degenerate rotation basis")
    matrices = rot6d_to_matrix(rotation)
    relative = matrices[1:] @ matrices[:-1].swapaxes(-1, -2)
    angle = np.degrees(np.arccos(np.clip((np.trace(relative, axis1=-2, axis2=-1) - 1) / 2, -1, 1)))
    peak = float(angle.max(initial=0))
    if peak > 45:
        raise ValueError(f"Joint step exceeds 45 degrees: {peak:.2f}")
    if np.any((poses[:, -2:] < 0) | (poses[:, -2:] > 1)):
        raise ValueError("Foot contact outside [0, 1]")
    return {"frames": len(poses), "nonfinite_frames": 0, "max_joint_step_deg": peak}


def standardized_candidate(path: Path) -> np.ndarray:
    with np.load(path, allow_pickle=False) as data:
        names = [str(name) for name in data["joint_names"]]
        if not set(CORE_BONES).issubset(names):
            raise ValueError("Source bone layout requires physical retargeting; aliases are not equivalent skeletons")
        indices = [names.index(name) for name in CORE_BONES]
        quats = data["local_quats_xyzw"][:, indices]
        count = len(quats)
        hips = np.column_stack((np.zeros(count), data["hips_y"], np.zeros(count)))
        root = data["root_xz"].astype(np.float64)
        yaw = np.unwrap(data["root_yaw_rad"].astype(np.float64))
        delta = np.diff(root, axis=0, prepend=root[:1]) * TARGET_FPS
        c, s = np.cos(yaw), np.sin(yaw)
        velocity = np.column_stack((delta[:, 0] * c - delta[:, 1] * s,
                                    delta[:, 0] * s + delta[:, 1] * c,
                                    np.diff(yaw, prepend=yaw[:1]) * TARGET_FPS))
        return np.column_stack((quat_to_rot6d(quats).reshape(count, ROT_DIM), hips,
                                velocity, data["foot_contacts_lr"])).astype(np.float32)


def image_visible(path: Path) -> bool:
    with Image.open(path) as image:
        array = np.asarray(image.convert("RGB"))
    if array.shape != (640, 960, 3):
        return False
    for row in range(2):
        for col in range(3):
            cell = array[row * 320 + 30:(row + 1) * 320 - 10, col * 320 + 10:(col + 1) * 320 - 10]
            if np.count_nonzero(cell.max(axis=-1) > 120) < 150:
                return False
    return True


def retarget_candidate(record: dict, parsed, rig, reference, *, preserve_elbow_flexion: bool = False) -> np.ndarray:
    clip = process_clip(record["clip_id"], record["source_path"], rig,
                        record["start_frame"], record["end_frame"], False, record["category_hint"],
                        target_fps=TARGET_FPS, reference=reference, source_layout=record["layout"],
                        source_scale=default_source_scale(record["layout"]), parsed_source=parsed,
                        preserve_elbow_flexion=preserve_elbow_flexion)
    indices = [clip["human_names"].index(name) for name in CORE_BONES]
    quats = clip["local_quaternions"][:, indices]
    return np.column_stack((quat_to_rot6d(quats).reshape(len(quats), ROT_DIM), clip["hips_position"],
                            frame_velocities(clip), clip["left_foot_contact"], clip["right_foot_contact"])).astype(np.float32)


def build(args: argparse.Namespace) -> dict:
    root = REPO_ROOT / "motion_gen/data"
    candidates = json.loads((root / "curated_v1/candidate_manifest.json").read_text(encoding="utf-8-sig"))
    report = json.loads((root / "fuxuan_n2_daily_v2.json").read_text(encoding="utf-8-sig"))
    declared = json.loads((root / "n2_daily_v2.json").read_text(encoding="utf-8-sig"))
    if hashlib.sha256((root / "n2_daily_v2.json").read_bytes()).hexdigest() != report["manifest_sha256"]:
        raise ValueError("V2 poses and source manifest are not provenance-paired")
    grouped = {}
    for clip in declared["clips"]:
        key = (clip["layout"], Path(clip["path"]).stem.casefold())
        grouped.setdefault(key, (clip["group_id"], clip["split"]))
        if grouped[key] != (clip["group_id"], clip["split"]):
            raise ValueError(f"Source crosses V2 splits: {key}")
    source_files = {p.stem.casefold(): p for p in (root / "raw_100style").rglob("*.bvh")}
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    for folder in ("sheets", "views", "clips", "bindings"):
        (out / folder).mkdir(exist_ok=True)
    records, rejected = [], []

    # These are the exact 264 mechanically accepted source intervals, not 403 minus an unrelated pilot.
    for clip in candidates if args.include_candidates else []:
        if clip["status"] != "accepted":
            continue
        source = source_files[clip["source_take_id"].casefold()]
        group, split = grouped.get(("100style", source.stem.casefold()),
                                   ("100style-" + source.stem.split("_", 1)[0], "unassigned"))
        records.append({"clip_id": f"x330_{len(records) + 1:04d}", "parent_candidate": clip["clip_id"],
                        "dataset": "100STYLE", "layout": "100style", "license_tag": "CC-BY-4.0-publishable",
                        "source_path": str(source.resolve()), "source_name": source.name,
                        "source_sha256": clip["sha256"], "group_id": group, "split": split,
                        "source_url": clip["source_url"], "attribution": clip["attribution"],
                        "start_frame": frame_number(clip["trim_start"]), "end_frame": frame_number(clip["trim_end"]),
                        "candidate_npz": clip["standardized_npz"], "category_hint": clip["action"],
                        "support": "floor"})

    data = np.load(root / "fuxuan_n2_daily_v2.npz", allow_pickle=False)
    source_poses = data["poses"]
    rig = load_rig(REPO_ROOT / "tools/motion_pipeline/config/fuxuan_rig.json")
    references = {}
    if args.include_candidates:
        reference = next(c for c in declared["clips"] if c["name"] == declared["standing_references"]["100style"])
        references["100style"] = standing_reference(root / reference["path"], reference["trim_start"],
            reference["trim_end"], source_layout="100style", source_scale=default_source_scale("100style"))
    if args.raw_accad:
        by_name = {clip["name"]: clip for clip in declared["clips"]}
        for performer in ("Male1", "Male2", "Female1"):
            key = "accad-" + performer.casefold()
            reference = by_name[declared["standing_references"][key]]
            references[key] = standing_reference(root / reference["path"], reference["trim_start"],
                reference["trim_end"], source_layout="accad", source_scale=default_source_scale("accad"))
    additional = 0
    used_intervals = set()
    # Round-robin across independent source takes before adding more windows from one take.
    expressions = [c for c in report["clips"] if c["action"] in ("gesture", "sit") or
                   (c["layout"] == "accad" and any(term in c["path"].casefold() for term in
                                                     ("sway", "swingarms", "lookaround", "wait"))) or
                   (c["layout"] == "100style" and c.get("source_style") in
                    ("GracefulArms", "ArmsFolded", "ArmsBehindBack", "Proud", "FairySteps"))]
    by_source = {}
    for clip in expressions:
        by_source.setdefault(clip["path"], []).append(clip)
    interleaved = [clips[index] for index in range(max(map(len, by_source.values()), default=0))
                   for clips in by_source.values() if index < len(clips)]
    for clip in interleaved if not args.raw_accad else []:
        if additional >= args.max_extra:
            break
        if clip["layout"] not in args.extra_layouts:
            continue
        if clip["frame_count"] < 90:
            continue
        start = int(clip["first_frame"])
        count = min(121, int(clip["frame_count"]))
        first = int(clip["trim_start"])
        last = min(int(clip["trim_end"]), first + round((count - 1) / TARGET_FPS * clip["source_fps"]))
        key = (clip["sha256"], first, last)
        if key in used_intervals:
            continue
        used_intervals.add(key)
        records.append({"clip_id": f"x330_{len(records) + 1:04d}", "parent_v2": clip["name"],
                        "dataset": {"100style": "100STYLE", "cmu": "CMU", "accad": "ACCAD"}[clip["layout"]],
                        "layout": clip["layout"], "license_tag": "CC-BY-4.0-publishable" if clip["layout"] == "100style" else clip["layout"].upper() + "-research",
                        "source_path": str((root / clip["path"]).resolve()), "source_name": Path(clip["path"]).name,
                        "source_sha256": clip["sha256"], "source_url": clip["source_url"], "attribution": clip["attribution"],
                        "group_id": clip["group_id"], "split": clip["split"], "start_frame": first, "end_frame": last,
                        "v2_frame_start": start, "v2_frame_count": count, "category_hint": clip["action"],
                        "support": "seat_transition" if clip["action"] == "sit" else "floor"})
        additional += 1

    if args.raw_accad:
        for performer, split in (("Male1", "train"), ("Male2", "validation"), ("Female1", "test")):
            archive = REPO_ROOT / "logs/build/goal_audit/n1-curation-20261202" / f"ACCAD-{performer}_bvh.zip"
            archive_meta = declared["sources"]["accad"]["archives"][performer]
            if hashlib.sha256(archive.read_bytes()).hexdigest() != archive_meta["sha256"]:
                raise ValueError(f"ACCAD archive hash mismatch: {performer}")
            with zipfile.ZipFile(archive) as bundle:
                members = {Path(member).name: member for member in bundle.namelist()}
                for source in sorted((root / "raw_accad").glob(f"{performer}*.bvh")):
                    if not any(word in source.stem.casefold() for word in ("sway", "swingarms", "lookaround", "wait")):
                        continue
                    if source.name not in members:
                        raise ValueError(f"ACCAD take not present in verified archive: {source.name}")
                    raw = source.read_bytes()
                    if raw != bundle.read(members[source.name]):
                        raise ValueError(f"ACCAD local source differs from verified archive: {source.name}")
                    parsed = load_source(source)
                    width = min(round(4 * parsed.fps), parsed.frame_count - 1)
                    if width / parsed.fps < 2:
                        continue
                    starts = range(0, parsed.frame_count - width, width + 1)
                    for first in list(starts)[:4]:
                        if additional >= args.max_extra:
                            break
                        records.append({"clip_id": f"x330_{len(records) + 1:04d}", "dataset": "ACCAD", "layout": "accad",
                            "license_tag": "ACCAD-research", "source_path": str(source.resolve()), "source_name": source.name,
                            "source_sha256": hashlib.sha256(raw).hexdigest(), "source_url": archive_meta["url"],
                            "attribution": "ACCAD / The Ohio State University, CC-BY-3.0", "archive_sha256": archive_meta["sha256"],
                            "group_id": "accad-" + performer.casefold(), "split": split,
                            "start_frame": first, "end_frame": first + width, "category_hint": "gesture",
                            "support": "floor", "retarget_reference": "accad-" + performer.casefold(),
                            "parent_raw": source.stem})
                        additional += 1

    manifest, provenance = [], []
    current_path, parsed = None, None
    fingerprints = {}
    for record in sorted(records, key=lambda c: (c["source_path"], c["start_frame"])):
        cid = record["clip_id"]
        try:
            source = Path(record["source_path"])
            if source not in fingerprints:
                fingerprints[source] = hashlib.sha256(source.read_bytes()).hexdigest()
            if fingerprints[source] != record["source_sha256"]:
                raise ValueError("Source BVH hash mismatch")
            if current_path != source:
                parsed = load_source(source)
                current_path = source
            if "retarget_reference" in record:
                poses = retarget_candidate(record, parsed, rig, references[record["retarget_reference"]])
            elif "candidate_npz" in record:
                check = inspect_npz(REPO_ROOT / record["candidate_npz"])
                if not check["passed"]:
                    raise ValueError("Existing NPZ failed integrity")
                poses = retarget_candidate(record, parsed, rig, references[record["layout"]])
            else:
                first, count = record["v2_frame_start"], record["v2_frame_count"]
                poses = source_poses[first:first + count]
            integrity = validate_pose_rows(poses)
            npz_path = out / "clips" / f"{cid}.npz"
            np.savez_compressed(npz_path, poses=poses, fps=np.int32(TARGET_FPS), bone_names=np.array(CORE_BONES),
                                source_sha256=np.str_(record["source_sha256"]), source_interval=np.array([record["start_frame"], record["end_frame"]]))
            temporal, views = out / "sheets" / f"{cid}.png", out / "views" / f"{cid}.png"
            binding_path = out / "bindings" / f"{cid}.json"
            binding = {"schema": "physical-source-preview-v1", "source_sha256": record["source_sha256"],
                       "start_frame": record["start_frame"], "end_frame": record["end_frame"]}
            prior_binding = json.loads(binding_path.read_text(encoding="utf-8-sig")) if binding_path.exists() else None
            for path, angles in ((temporal, None), (views, VIEWS)):
                if binding != prior_binding or not path.exists() or not image_visible(path):
                    render_bvh_contact_sheet(source, path, record["layout"], start_frame=record["start_frame"],
                                             end_frame=record["end_frame"], parsed_source=parsed, view_angles=angles)
                if not image_visible(path):
                    raise ValueError("An empty or incomplete contact-sheet cell")
            binding_path.write_text(json.dumps(binding), encoding="utf-8")
            manifest.append({"clip_id": cid, "image_path": str(temporal), "views_path": str(views)})
            provenance.append({**record, "normalized_npz": str(npz_path), "fps": parsed.fps,
                               "duration_sec": (record["end_frame"] - record["start_frame"]) / parsed.fps,
                               "integrity": integrity, "review_status": "pending"})
            print(f"[OK] {cid} {record['dataset']} {len(poses)} frames", flush=True)
        except (ValueError, OSError, KeyError) as exc:
            rejected.append({"clip_id": cid, "reason": str(exc)})
            print(f"[DROP] {cid}: {exc}", flush=True)
    data.close()
    (out / "batch_manifest.json").write_text(json.dumps({"batch_id": out.name, "bind_votes_to_images": True,
        "format": "temporal-six-frames-plus-six-camera-views-v1", "clips": manifest}, indent=2), encoding="utf-8")
    (out / "provenance.json").write_text(json.dumps({"batch_id": out.name, "clips": provenance}, indent=2), encoding="utf-8")
    summary = {"proposed": len(records), "rendered": len(manifest), "png_files": 2 * len(manifest),
               "frames": sum(c["integrity"]["frames"] for c in provenance), "corrupted_frames_exported": 0,
               "new_expressive_cuts": sum("parent_v2" in c or "parent_raw" in c for c in provenance),
               "categories": dict(Counter(c["category_hint"] for c in provenance)),
               "license_counts": dict(Counter(c["license_tag"] for c in provenance)),
               "independent_sources": len({c["source_sha256"] for c in provenance}), "rejected": rejected,
               "reject_reason_counts": dict(Counter(c["reason"] for c in rejected)),
               "limitation": "Cuts reuse source recordings or verified local ACCAD archives; they are not new performers or visual approvals. Bone lengths inherit the fixed retarget rig."}
    (out / "integrity_report.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    return summary


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, default=REPO_ROOT / "logs/motion_curation/expansion_330")
    parser.add_argument("--include-candidates", action="store_true")
    parser.add_argument("--max-extra", type=int, default=100)
    parser.add_argument("--extra-layouts", nargs="+", choices=("100style", "cmu", "accad"),
                        default=["100style", "cmu"])
    parser.add_argument("--raw-accad", action="store_true", help="Retarget expression takes from hash-verified local ACCAD archives")
    args = parser.parse_args()
    report = build(args)
    print(json.dumps({k: v for k, v in report.items() if k != "rejected"}), flush=True)


if __name__ == "__main__":
    main()

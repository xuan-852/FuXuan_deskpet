"""Build V3 Freezing-to-Releasing Upper-Limb Synergy Curriculum Manifest from curated batches.

Merges multi-VLM curated manifests, flags any overlap with V2 train/val takes,
assigns Bernstein Freezing->Releasing curriculum stages and Laban Effort metadata,
and exports license-separated V3 manifests ready for RTX 5070 Ti training.
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
CURATION_ROOT = REPO_ROOT / "logs" / "motion_curation"
V2_MANIFEST = REPO_ROOT / "motion_gen" / "data" / "n2_daily_v2.json"

STAGE_MAP = {
    "graceful_idle": "stage1_proximal_poise",
    "gentle_sway": "stage1_proximal_poise",
    "seated_relax": "stage1_proximal_poise",
    "pondering": "stage2_upper_limb_synergy",
    "expressive_gesture": "stage2_upper_limb_synergy",
    "curious_turn": "stage2_upper_limb_synergy",
    "locomotion_clean": "stage3_locomotion_turn",
}

EFFORT_PRESETS = {
    "graceful_idle": {"weight": 0.25, "sustain": 0.80, "directness": 0.65, "boundness": 0.78},
    "gentle_sway": {"weight": 0.20, "sustain": 0.82, "directness": 0.55, "boundness": 0.65},
    "seated_relax": {"weight": 0.22, "sustain": 0.85, "directness": 0.60, "boundness": 0.62},
    "pondering": {"weight": 0.26, "sustain": 0.86, "directness": 0.78, "boundness": 0.84},
    "expressive_gesture": {"weight": 0.28, "sustain": 0.72, "directness": 0.75, "boundness": 0.74},
    "curious_turn": {"weight": 0.24, "sustain": 0.68, "directness": 0.82, "boundness": 0.72},
    "locomotion_clean": {"weight": 0.30, "sustain": 0.60, "directness": 0.80, "boundness": 0.70},
}


def load_v2_source_stems() -> dict[str, str]:
    """Return {source_stem_lower: v2_split} so V3 keeps unseen test sets leak-free."""
    if not V2_MANIFEST.exists():
        return {}
    data = json.loads(V2_MANIFEST.read_text(encoding="utf-8"))
    entries = data if isinstance(data, list) else data.get("clips", data.get("entries", []))
    stems: dict[str, str] = {}
    for e in entries:
        p = e.get("path") or e.get("source_path") or e.get("name") or ""
        split = e.get("split", "unknown")
        if p:
            stems[Path(p).stem.lower()] = split
    return stems


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--batches", nargs="+", default=["pilot_batch_01", "expressive_batch_02"])
    parser.add_argument("--out-dir", type=Path, default=REPO_ROOT / "motion_gen" / "data" / "v3_synergy")
    args = parser.parse_args()

    v2_stems = load_v2_source_stems()
    seen_takes: set[tuple[str, int, int]] = set()
    all_clips: list[dict] = []

    for batch in args.batches:
        mpath = CURATION_ROOT / batch / "v3_curated_research.json"
        if not mpath.exists():
            print(f"[SKIP] Missing {mpath}")
            continue
        data = json.loads(mpath.read_text(encoding="utf-8"))
        for c in data.get("clips", []):
            key = (c["source_name"], int(c["start_frame"]), int(c["end_frame"]))
            if key in seen_takes:
                continue
            seen_takes.add(key)

            stem = Path(c["source_name"]).stem.lower()
            v2_split = v2_stems.get(stem)
            tag = c["action_tag"]
            all_clips.append({
                "clip_id": f"{batch}__{c['clip_id']}",
                "coarse_action": tag,
                "curriculum_stage": STAGE_MAP.get(tag, "stage2_upper_limb_synergy"),
                "laban_effort": EFFORT_PRESETS.get(tag, EFFORT_PRESETS["graceful_idle"]),
                "dataset": c["dataset"],
                "license_tag": c["license_tag"],
                "source_name": c["source_name"],
                "source_path": c["source_path"],
                "start_frame": c["start_frame"],
                "end_frame": c["end_frame"],
                "v2_overlap_split": v2_split,
                "split": v2_split if v2_split in ("train", "validation") else "train_candidate",
                "mean_naturalness": c["mean_naturalness"],
                "mean_fuxuan_fit": c["mean_fuxuan_fit"],
            })

    publishable = [c for c in all_clips if c["license_tag"] == "CC-BY-4.0-publishable"]
    args.out_dir.mkdir(parents=True, exist_ok=True)
    (args.out_dir / "v3_curriculum_research.json").write_text(
        json.dumps({"schema": "v3-synergy-curriculum-v1", "total": len(all_clips), "clips": all_clips}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    (args.out_dir / "v3_curriculum_publishable.json").write_text(
        json.dumps({"schema": "v3-synergy-curriculum-v1", "total": len(publishable), "clips": publishable}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    print(f"V3 curriculum manifest built: research={len(all_clips)}, publishable={len(publishable)} -> {args.out_dir}")


if __name__ == "__main__":
    main()

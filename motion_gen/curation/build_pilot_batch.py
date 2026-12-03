"""Build a diverse 30-clip expressive pilot batch with strict license isolation."""
from __future__ import annotations

import json
from datetime import datetime, timezone
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from render_contact_sheet import render_bvh_contact_sheet  # noqa: E402

REPO_ROOT = Path(__file__).resolve().parents[2]
BANDAI_ROOT = Path(r"E:\FuXuanLab\research\Bandai-Namco-Research-Motiondataset")
STYLE100_ROOT = REPO_ROOT / "motion_gen" / "data" / "raw_100style"


def pick_pilot_sources() -> list[dict]:
    """Select 30 expressive, non-monotonous clips across 100STYLE (CC-BY-4.0) & Bandai (CC-BY-NC-4.0)."""
    candidates: list[dict] = []

    # 1. Publishable pool: 100STYLE (CC-BY-4.0) — pick 10 varied expressive/idle/style clips
    style_patterns = [
        "*ArmsFolded*ID*.bvh",
        "*ArmsBehindBack*ID*.bvh",
        "*Proud*ID*.bvh",
        "*Graceful*ID*.bvh",
        "*Elated*ID*.bvh",
        "*Neutral*ID*.bvh",
        "*ArmsFolded*FW*.bvh",
        "*ArmsBehindBack*FW*.bvh",
        "*Proud*FW*.bvh",
        "*Tiptoe*ID*.bvh",
    ]
    seen = set()
    for pat in style_patterns:
        matches = sorted(STYLE100_ROOT.rglob(pat))
        for m in matches:
            if m not in seen:
                seen.add(m)
                candidates.append({
                    "path": m,
                    "dataset": "100STYLE",
                    "layout": "100style",
                    "license_tag": "CC-BY-4.0-publishable",
                })
                break

    # Fill up to 10 from remaining 100STYLE ID/style files if any pattern missed
    if len(candidates) < 10:
        for m in sorted(STYLE100_ROOT.rglob("*.bvh")):
            if m in seen:
                continue
            seen.add(m)
            candidates.append({
                "path": m,
                "dataset": "100STYLE",
                "layout": "100style",
                "license_tag": "CC-BY-4.0-publishable",
            })
            if len(candidates) >= 10:
                break

    # 2. Local research pool: Bandai-Namco (CC-BY-NC-4.0) — 20 expressive anime/game motions
    bandai_patterns = [
        "*_dance-short_*.bvh",
        "*_dance-long_*.bvh",
        "*_bow_feminine_*.bvh",
        "*_bow_proud_*.bvh",
        "*_bow_musical_*.bvh",
        "*_guide_feminine_*.bvh",
        "*_guide_proud_*.bvh",
        "*_byebye_feminine_*.bvh",
        "*_byebye_proud_*.bvh",
        "*_bye_feminine_*.bvh",
        "*_call_*.bvh",
        "*_respond_*.bvh",
        "*_wave-right-hand_feminine_*.bvh",
        "*_wave-left-hand_feminine_*.bvh",
        "*_raise-up-right-hand_feminine_*.bvh",
        "*_raise-up-left-hand_feminine_*.bvh",
        "*_raise-up-both-hands_feminine_*.bvh",
        "*_walk-turn-left_feminine_*.bvh",
        "*_walk-turn-right_feminine_*.bvh",
        "*_wave-right-hand_normal_*.bvh",
    ]
    for pat in bandai_patterns:
        matches = sorted(BANDAI_ROOT.rglob(pat))
        for m in matches:
            if m not in seen:
                seen.add(m)
                candidates.append({
                    "path": m,
                    "dataset": "Bandai-Namco",
                    "layout": "bandai",
                    "license_tag": "CC-BY-NC-4.0-research-only",
                })
                break
        if len(candidates) >= 30:
            break

    return candidates[:30]


def main() -> None:
    batch_id = "pilot_batch_01"
    out_dir = REPO_ROOT / "logs" / "motion_curation" / batch_id
    sheets_dir = out_dir / "sheets"
    sheets_dir.mkdir(parents=True, exist_ok=True)

    sources = pick_pilot_sources()
    manifest_clips = []
    provenance_clips = []

    for idx, src in enumerate(sources, start=1):
        clip_id = f"pilot_{idx:03d}"
        img_path = sheets_dir / f"{clip_id}.png"
        try:
            meta = render_bvh_contact_sheet(src["path"], img_path, layout=src["layout"])
        except Exception as exc:
            print(f"[SKIP] {src['path'].name}: {exc}")
            continue
        manifest_clips.append({
            "clip_id": clip_id,
            "image_path": str(img_path),
        })
        provenance_clips.append({
            "clip_id": clip_id,
            "dataset": src["dataset"],
            "layout": src["layout"],
            "license_tag": src["license_tag"],
            "source_path": str(src["path"]),
            "source_name": src["path"].name,
            **meta,
        })
        print(f"[OK] {clip_id} <- {src['dataset']} ({src['license_tag']}, {meta['duration_sec']}s)")

    now_utc = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    manifest = {
        "batch_id": batch_id,
        "created_utc": now_utc,
        "format": "2x3_6frame_blind_contact_sheet",
        "clips": manifest_clips,
    }
    provenance = {
        "batch_id": batch_id,
        "created_utc": now_utc,
        "clips": provenance_clips,
    }
    (out_dir / "batch_manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
    (out_dir / "provenance.json").write_text(json.dumps(provenance, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"\nDone: rendered {len(manifest_clips)} blind 2x3 contact sheets -> {out_dir}")


if __name__ == "__main__":
    main()

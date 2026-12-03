"""Build expressive_batch_02 (80 clips across 100STYLE, ACCAD, CMU, Bandai-Namco)."""
from __future__ import annotations

from datetime import datetime, timezone
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from render_contact_sheet import render_bvh_contact_sheet  # noqa: E402

REPO_ROOT = Path(__file__).resolve().parents[2]
DATA_ROOT = REPO_ROOT / "motion_gen" / "data"
BANDAI_ROOT = Path(r"E:\FuXuanLab\research\Bandai-Namco-Research-Motiondataset")


def _pick_matches(root: Path, patterns: list[str], dataset: str, layout: str, license_tag: str, limit: int, seen: set[Path]) -> list[dict]:
    out: list[dict] = []
    for pat in patterns:
        for m in sorted(root.rglob(pat)):
            if m in seen:
                continue
            seen.add(m)
            out.append({"path": m, "dataset": dataset, "layout": layout, "license_tag": license_tag})
            if len(out) >= limit:
                return out
            break
    if len(out) < limit:
        for m in sorted(root.rglob("*.bvh")):
            if m in seen:
                continue
            seen.add(m)
            out.append({"path": m, "dataset": dataset, "layout": layout, "license_tag": license_tag})
            if len(out) >= limit:
                break
    return out


def pick_batch_02_sources() -> list[dict]:
    seen: set[Path] = set()
    sources: list[dict] = []

    # 1. 100STYLE (CC-BY-4.0 publishable) — 20 expressive/graceful/style clips
    sources += _pick_matches(
        DATA_ROOT / "raw_100style",
        [
            "*GracefulArms*ID*.bvh", "*GracefulArms*FW*.bvh", "*GracefulArms*SW*.bvh", "*GracefulArms*TR1*.bvh",
            "*FairySteps*FW*.bvh", "*FairySteps*SW*.bvh", "*FairySteps*TR1*.bvh",
            "*Akimbo*ID*.bvh", "*Balance*ID*.bvh", "*Followed*ID*.bvh",
            "*HandsInPockets*ID*.bvh", "*HandsInPockets*FW*.bvh", "*HandsInPockets*TR1*.bvh",
            "*ArmsFolded*SW*.bvh", "*ArmsFolded*TR1*.bvh", "*ArmsBehindBack*TR1*.bvh",
            "*CrowdAvoidance*ID*.bvh", "*CrowdAvoidance*TR1*.bvh", "*ArmsBySide*SW*.bvh", "*ArmsBySide*TR1*.bvh",
        ],
        "100STYLE", "100style", "CC-BY-4.0-publishable", 20, seen,
    )

    # 2. ACCAD (open academic mocap) — 15 female/sway/wait/lookaround/turn clips
    sources += _pick_matches(
        DATA_ROOT / "raw_accad",
        [
            "Female1_A01_Stand.bvh", "Female1_A02_Sway.bvh", "Female1_A02_SwayT2.bvh", "Female1_D2_Wait.bvh",
            "Female1_B01_StandToWalk.bvh", "Female1_B02_WalkToStand.bvh", "Female1_B09_WalkTurnLeft90.bvh",
            "Female1_B10_WalkTurnLeft45.bvh", "Female1_B12_WalkTurnRight90.bvh", "Female1_B13_WalkTurnRight45.bvh",
            "Male1_A2_Sway.bvh", "Male1_A4_LookAround.bvh", "Male2_A2_Sway.bvh", "Male2_A4_LookAround.bvh",
            "Female1_B03_Walk1.bvh",
        ],
        "ACCAD", "accad", "ACCAD-research", 15, seen,
    )

    # 3. CMU (open academic mocap — includes Subject 13 sit/stand/wave + daily clips) — 15 clips
    sources += _pick_matches(
        DATA_ROOT / "raw_cmu",
        [
            "13_04.bvh", "13_05.bvh", "13_14.bvh", "13_26.bvh", "13_27.bvh",
            "111_28.bvh", "111_32.bvh", "111_37.bvh", "113_15.bvh", "113_21.bvh",
            "137_01.bvh", "137_21.bvh", "137_23.bvh", "140_06.bvh", "141_13.bvh",
        ],
        "CMU", "cmu", "CMU-research", 15, seen,
    )

    # 4. Bandai-Namco (CC-BY-NC-4.0 research pool) — 30 feminine/proud/musical grounded clips
    bandai_patterns = [
        "*_bow_feminine_*.bvh", "*_bow_proud_*.bvh", "*_bow_musical_*.bvh", "*_bow_happy_*.bvh", "*_bow_normal_*.bvh",
        "*_guide_feminine_*.bvh", "*_guide_proud_*.bvh", "*_guide_musical_*.bvh", "*_guide_normal_*.bvh", "*_guide_happy_*.bvh",
        "*_byebye_feminine_*.bvh", "*_byebye_proud_*.bvh", "*_byebye_normal_*.bvh", "*_bye_feminine_*.bvh", "*_bye_proud_*.bvh",
        "*_wave-right-hand_feminine_001.bvh", "*_wave-right-hand_feminine_002.bvh", "*_wave-right-hand_feminine_003.bvh",
        "*_wave-left-hand_feminine_001.bvh", "*_wave-left-hand_feminine_002.bvh",
        "*_raise-up-right-hand_feminine_001.bvh", "*_raise-up-right-hand_feminine_002.bvh", "*_raise-up-right-hand_feminine_003.bvh",
        "*_raise-up-left-hand_feminine_001.bvh", "*_raise-up-left-hand_feminine_002.bvh",
        "*_walk-turn-left_feminine_001.bvh", "*_walk-turn-left_feminine_002.bvh",
        "*_walk-turn-right_feminine_001.bvh", "*_walk-turn-right_feminine_002.bvh",
        "*_walk_feminine_001.bvh",
    ]
    sources += _pick_matches(BANDAI_ROOT, bandai_patterns, "Bandai-Namco", "bandai", "CC-BY-NC-4.0-research-only", 30, seen)
    return sources[:80]


def main() -> None:
    batch_id = "expressive_batch_02"
    out_dir = REPO_ROOT / "logs" / "motion_curation" / batch_id
    sheets_dir = out_dir / "sheets"
    sheets_dir.mkdir(parents=True, exist_ok=True)

    sources = pick_batch_02_sources()
    manifest_clips = []
    provenance_clips = []

    for idx, src in enumerate(sources, start=1):
        clip_id = f"b02_{idx:03d}"
        img_path = sheets_dir / f"{clip_id}.png"
        try:
            meta = render_bvh_contact_sheet(src["path"], img_path, layout=src["layout"])
        except Exception as exc:
            print(f"[SKIP] {src['path'].name}: {exc}")
            continue
        manifest_clips.append({"clip_id": clip_id, "image_path": str(img_path)})
        provenance_clips.append({
            "clip_id": clip_id,
            "dataset": src["dataset"],
            "layout": src["layout"],
            "license_tag": src["license_tag"],
            "source_path": str(src["path"]),
            "source_name": src["path"].name,
            **meta,
        })

    now_utc = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    (out_dir / "batch_manifest.json").write_text(
        json.dumps({"batch_id": batch_id, "created_utc": now_utc, "format": "2x3_6frame_blind_contact_sheet", "clips": manifest_clips}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    (out_dir / "provenance.json").write_text(
        json.dumps({"batch_id": batch_id, "created_utc": now_utc, "clips": provenance_clips}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    print(f"Done: rendered {len(manifest_clips)} blind 2x3 contact sheets -> {out_dir}")


if __name__ == "__main__":
    main()

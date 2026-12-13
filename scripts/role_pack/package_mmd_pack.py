"""Inspect and package a local MMD (.pmx / .zip) character into an external System 6 CharacterPack.

Pure Python standard library only. Third-party assets stay strictly outside git (USER-SUPPLIED-LOCAL-ONLY).
Supports both suffix-style (`肩.L`, `足D.L`) and classic prefix-style (`左肩`, `左足D`) MMD bone names,
extracts heightMeters, expressions.slots blendshape mapping, and writes SHA-256 verified manifests.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import struct
import sys
import tempfile
import zipfile
from pathlib import Path
from typing import Any

SCRIPT_DIR = Path(__file__).resolve().parent
REPO_ROOT = SCRIPT_DIR.parent.parent
sys.path.insert(0, str(SCRIPT_DIR))

import validate_character_pack as vcp  # noqa: E402

CORE21_MMD_CANDIDATES: dict[str, tuple[str, ...]] = {
    "Hips": ("腰", "腰親", "下半身"),
    "Spine": ("上半身",),
    "Chest": ("上半身2", "上半身"),
    "Neck": ("首",),
    "Head": ("頭",),
    "LeftShoulder": ("左肩", "肩.L"),
    "LeftUpperArm": ("左腕", "腕.L"),
    "LeftLowerArm": ("左ひじ", "ひじ.L"),
    "LeftHand": ("左手首", "手首.L"),
    "LeftUpperLeg": ("左足D", "足D.L", "左足", "足.L"),
    "LeftLowerLeg": ("左ひざD", "ひざD.L", "左ひざ", "ひざ.L"),
    "LeftFoot": ("左足首D", "足首D.L", "左足首", "足首.L"),
    "LeftToes": ("左足先EX", "足先EX.L", "左つま先", "つま先.L"),
    "RightShoulder": ("右肩", "肩.R"),
    "RightUpperArm": ("右腕", "腕.R"),
    "RightLowerArm": ("右ひじ", "ひじ.R"),
    "RightHand": ("右手首", "手首.R"),
    "RightUpperLeg": ("右足D", "足D.R", "右足", "足.R"),
    "RightLowerLeg": ("右ひざD", "ひざD.R", "右ひざ", "ひざ.R"),
    "RightFoot": ("右足首D", "足首D.R", "右足首", "足首.R"),
    "RightToes": ("右足先EX", "足先EX.R", "右つま先", "つま先.R"),
}

EXPR_SLOT_CANDIDATES: dict[str, tuple[str, ...]] = {
    "neutral": ("真面目",),
    "happy": ("笑い", "笑い1", "にこり"),
    "smile": ("にこり", "笑い", "なごみ"),
    "blush": ("照れ", "赤面"),
    "think": ("困る", "真面目", "じと目"),
    "surprise": ("びっくり", "びっくり1", "恐ろしい子！"),
    "sad": ("困る", "じと目"),
    "sleepy": ("なごみ", "まばたき"),
    "blink": ("まばたき", "ウィンク"),
}


def inspect_pmx_bytes(buf: bytes) -> dict[str, Any]:
    if len(buf) < 9 or buf[:4] != b"PMX ":
        raise ValueError("Invalid PMX binary header (expected 'PMX ')")
    version = struct.unpack_from("<f", buf, 4)[0]
    gcount = buf[8]
    if gcount < 8:
        raise ValueError("Unexpected PMX globals count")
    enc_idx, add_uv, vtx_i, tex_i, mat_i, bone_i, _morph_i, _rb_i = buf[9 : 9 + 8]
    enc = "utf-16-le" if enc_idx == 0 else "utf-8"
    pos = 9 + gcount

    def rt() -> str:
        nonlocal pos
        ln = struct.unpack_from("<i", buf, pos)[0]
        pos += 4
        s = buf[pos : pos + ln].decode(enc, "replace")
        pos += ln
        return s

    name_jp = rt()
    name_en = rt()
    _comment_jp = rt()
    _comment_en = rt()

    vcount = struct.unpack_from("<i", buf, pos)[0]
    pos += 4
    min_y = float("inf")
    max_y = float("-inf")
    for _ in range(vcount):
        _x, y, _z = struct.unpack_from("<3f", buf, pos)
        if y < min_y:
            min_y = y
        if y > max_y:
            max_y = y
        pos += 32 + 16 * add_uv
        wt = buf[pos]
        pos += 1
        if wt == 0:
            pos += bone_i
        elif wt == 1:
            pos += bone_i * 2 + 4
        elif wt == 2:
            pos += bone_i * 4 + 16
        elif wt == 3:
            pos += bone_i * 2 + 4 + 36
        elif wt == 4:
            pos += bone_i * 4 + 16
        pos += 4

    fcount = struct.unpack_from("<i", buf, pos)[0]
    pos += 4 + fcount * vtx_i

    tcount = struct.unpack_from("<i", buf, pos)[0]
    pos += 4
    textures = [rt() for _ in range(tcount)]

    mcount = struct.unpack_from("<i", buf, pos)[0]
    pos += 4
    for _ in range(mcount):
        rt()
        rt()
        pos += 16 + 12 + 4 + 12 + 1 + 16 + 4 + tex_i + tex_i + 1
        share = buf[pos]
        pos += 1
        pos += 1 if share == 1 else tex_i
        rt()
        pos += 4

    bcount = struct.unpack_from("<i", buf, pos)[0]
    pos += 4
    bones: list[str] = []
    for _ in range(bcount):
        bjp = rt()
        _ben = rt()
        bones.append(bjp)
        pos += 12 + bone_i + 4
        fl = struct.unpack_from("<H", buf, pos)[0]
        pos += 2
        pos += bone_i if (fl & 0x0001) else 12
        if (fl & 0x0100) or (fl & 0x0200):
            pos += bone_i + 4
        if fl & 0x0400:
            pos += 12
        if fl & 0x0800:
            pos += 24
        if fl & 0x2000:
            pos += 4
        if fl & 0x0020:
            pos += bone_i + 4 + 4
            ikn = struct.unpack_from("<i", buf, pos)[0]
            pos += 4
            for _ in range(ikn):
                pos += bone_i
                pos += 25 if buf[pos] else 1

    morph_count = struct.unpack_from("<i", buf, pos)[0]
    pos += 4
    morphs: list[str] = []
    for _ in range(morph_count):
        mjp = rt()
        _men = rt()
        morphs.append(mjp)
        pos += 1
        mt = buf[pos]
        pos += 1
        oc = struct.unpack_from("<i", buf, pos)[0]
        pos += 4
        sz = {
            0: _morph_i + 4,
            1: vtx_i + 12,
            2: bone_i + 28,
            3: vtx_i + 16,
            4: vtx_i + 16,
            5: vtx_i + 16,
            6: vtx_i + 16,
            7: vtx_i + 16,
            8: mat_i + 1 + 112,
        }.get(mt, 0)
        pos += oc * sz

    bone_set = set(bones)
    morph_set = set(morphs)
    bone_aliases: dict[str, str] = {}
    missing_core: list[str] = []
    for core, candidates in CORE21_MMD_CANDIDATES.items():
        hit = next((c for c in candidates if c in bone_set), None)
        if hit:
            bone_aliases[core] = hit
        else:
            missing_core.append(core)

    expr_slots: dict[str, str | None] = {}
    for slot, candidates in EXPR_SLOT_CANDIDATES.items():
        hit = next((c for c in candidates if c in morph_set), None)
        expr_slots[slot] = hit

    height_units = max(0.0, max_y - min_y) if vcount > 0 else 19.0
    height_m = round(min(2.1, max(0.9, height_units * 0.08)), 3)
    return {
        "version": round(version, 2),
        "name": name_jp or name_en,
        "vertices": vcount,
        "triangles": fcount // 3,
        "materials": mcount,
        "bones": bcount,
        "morphs": morph_count,
        "heightUnits": round(height_units, 4),
        "heightMeters": height_m,
        "textures": textures,
        "boneAliases": bone_aliases,
        "missingCoreBones": missing_core,
        "expressionSlots": expr_slots,
    }


def _decode_zip_name(info: zipfile.ZipInfo) -> str:
    if info.flag_bits & 0x800:
        return info.filename
    try:
        return info.filename.encode("cp437").decode("gbk")
    except Exception:
        return info.filename


def _extract_source(source: Path, temp_extract: Path) -> Path:
    if source.is_dir():
        return source
    if source.is_file() and source.suffix.lower() == ".zip":
        with zipfile.ZipFile(source) as zf:
            for info in zf.infolist():
                if info.is_dir():
                    continue
                rel = Path(_decode_zip_name(info))
                dest = (temp_extract / rel).resolve()
                dest.relative_to(temp_extract.resolve())
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_bytes(zf.read(info.filename))
        return temp_extract
    raise FileNotFoundError(f"Unsupported MMD source path: {source}")


def package_mmd_pack(
    source_path: Path,
    output_dir: Path,
    pack_id: str,
    template_path: Path,
    pmx_name_hint: str | None = None,
) -> dict[str, Any]:
    template = json.loads(template_path.read_text(encoding="utf-8-sig"))
    with tempfile.TemporaryDirectory(prefix="fuxuan-mmd-stage-") as tmp:
        src_root = _extract_source(source_path, Path(tmp))
        pmx_files = sorted(src_root.rglob("*.pmx"), key=lambda p: p.stat().st_size, reverse=True)
        if pmx_name_hint:
            hinted = [p for p in pmx_files if pmx_name_hint in p.name]
            if hinted:
                pmx_files = hinted
        if not pmx_files:
            raise FileNotFoundError(f"No .pmx file found under {source_path}")
        primary_pmx = pmx_files[0]
        pmx_bytes = primary_pmx.read_bytes()
        info = inspect_pmx_bytes(pmx_bytes)

        output_dir.mkdir(parents=True, exist_ok=True)
        model_dir = output_dir / "model"
        model_dir.mkdir(parents=True, exist_ok=True)
        rel_pmx = f"model/{pack_id}.pmx"
        out_pmx = output_dir / rel_pmx
        out_pmx.write_bytes(pmx_bytes)
        sha = hashlib.sha256(pmx_bytes).hexdigest()

        copied_textures: list[str] = []
        pmx_parent = primary_pmx.parent
        for tex in info["textures"]:
            tex_src = (pmx_parent / tex).resolve()
            try:
                tex_src.relative_to(pmx_parent.resolve())
            except ValueError:
                continue
            if tex_src.is_file():
                tex_dst = model_dir / Path(tex).name
                shutil.copy2(tex_src, tex_dst)
                copied_textures.append(tex_dst.name)

        avatar_rel = None
        for preferred in ("脸.png", "表情.png", "衣服.png", "头发.png"):
            cand = model_dir / preferred
            if cand.is_file():
                assets_dir = output_dir / "assets"
                assets_dir.mkdir(parents=True, exist_ok=True)
                shutil.copy2(cand, assets_dir / "avatar.png")
                avatar_rel = "assets/avatar.png"
                break

        template["packId"] = pack_id
        template["model"]["format"] = "pmx_imported"
        template["model"]["assetlessTemplate"] = False
        template["model"]["relativePath"] = rel_pmx
        template["model"]["sha256"] = sha
        template["model"]["heightMeters"] = info["heightMeters"]
        template["model"]["skeleton"]["boneAliases"] = info["boneAliases"]
        template["expressions"]["backend"] = "blendshape_map"
        template["expressions"]["slots"] = info["expressionSlots"]
        template["visual"]["theme"]["avatarPath"] = avatar_rel
        template["memory"]["namespace"] = pack_id
        template["memory"]["rootRelativeDir"] = f"characters/{pack_id}"
        template["license"]["noEmbeddedThirdPartyModel"] = True
        template["license"]["redistributionAllowed"] = False
        template["license"]["modelProvenance"] = "user_supplied_local_vrm_or_fbx"

        manifest_path = output_dir / "character.json"
        manifest_path.write_text(json.dumps(template, ensure_ascii=False, indent=2), encoding="utf-8")
        validation = vcp.validate_file(manifest_path, strict_assets=True)
        return {
            "ok": validation["ok"],
            "manifestPath": str(manifest_path),
            "pmxSource": primary_pmx.name,
            "sha256": sha,
            "copiedTextures": copied_textures,
            "avatarPath": avatar_rel,
            "pmxInfo": info,
            "validation": validation,
        }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Package a local MMD PMX/ZIP into a System 6 external CharacterPack.")
    parser.add_argument("--source", required=True, type=Path, help="Local .zip or directory containing .pmx + textures")
    parser.add_argument("--out", required=True, type=Path, help="External output directory (outside git repo)")
    parser.add_argument("--pack-id", default="firefly", help="Target packId (default: firefly)")
    parser.add_argument(
        "--template",
        type=Path,
        default=REPO_ROOT / "characters" / "templates" / "firefly" / "character.json",
        help="Persona & visual template character.json",
    )
    parser.add_argument("--pmx-hint", default="流萤", help="Substring preference when archive contains multiple PMX props")
    args = parser.parse_args(argv)

    result = package_mmd_pack(args.source, args.out, args.pack_id, args.template, args.pmx_hint)
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result["ok"] else 1


if __name__ == "__main__":
    raise SystemExit(main())

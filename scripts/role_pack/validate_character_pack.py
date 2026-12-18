"""Offline validator for FuXuan external character packs (Spring North Star System 6).

Pure Python standard library only (zero Unity, zero GPU, zero third-party deps).
Validates `character.json` manifests against `schemas/character-pack.v1.json` contract rules:
  - Schema structure, types, enum values, regex patterns, and FuXuanVisualProfile safe bounds
  - Exact 21-core Humanoid bone contract (aligned with motion_gen/schema.py)
  - Path traversal / absolute path / symlink escape rejection
  - Per-role memory isolation (`memory.namespace == packId`, `rootRelativeDir == characters/<packId>`)
  - Secret / API token leak guard in persona & lorebook text
  - Asset presence, size budget, and SHA-256 verification when `assetlessTemplate` is false
    (or when `--strict-assets` is passed).
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
from pathlib import Path
from typing import Any

CORE_BONES_21 = (
    "Hips", "Spine", "Chest", "Neck", "Head",
    "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand",
    "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes",
    "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand",
    "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes",
)
CORE_BONES_SET = set(CORE_BONES_21)

PACK_ID_RE = re.compile(r"^[a-z0-9][a-z0-9_-]{1,31}$")
SEMVER_RE = re.compile(r"^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$")
CLIENT_VER_RE = re.compile(r"^[0-9]+\.[0-9]+\.[0-9]+$")
HEX_COLOR_RE = re.compile(r"^#[0-9a-fA-F]{6}$")
SHA256_RE = re.compile(r"^[a-f0-9]{64}$")
SAFE_REL_RE = re.compile(r"^(?!/)(?!\\)(?![A-Za-z]:)(?!.*\.\.)[A-Za-z0-9._/-]+$")

SECRET_PATTERNS = (
    re.compile(r"sk-[A-Za-z0-9]{20,}"),
    re.compile(r"ghp_[A-Za-z0-9]{20,}"),
    re.compile(r"AIza[0-9A-Za-z_-]{20,}"),
    re.compile(r"Bearer\s+[A-Za-z0-9._-]{20,}", re.IGNORECASE),
    re.compile(r"x-bridge-token\s*[:=]\s*\S+", re.IGNORECASE),
)

REQUIRED_EXPRESSION_SLOTS = (
    "neutral", "happy", "smile", "blush", "think",
    "surprise", "sad", "sleepy", "blink",
)

ALLOWED_FORMATS = {"vrm1", "vrm0", "fbx_humanoid", "pmx_imported"}
ALLOWED_PROVENANCE = {
    "user_supplied_local_vrm_or_fbx",
    "first_party_original",
    "cleared_cc_by_4_0",
    "template_placeholder",
}
ALLOWED_EXPR_BACKENDS = {"vrm_expression", "blendshape_map", "hybrid"}
ALLOWED_INTENTS = {"plan", "comfort", "general", "task"}
ALLOWED_MIGRATION_POLICIES = {"isolate_by_role_id", "migrate_legacy_root_for_fuxuan_only"}
ALLOWED_CEREBELLUMS = {"l2_arm41_v1", "m4_matching", "cfm_v1", "g3_flat_v1"}
EXPECTED_MEMORY_FILES = {
    "petMemory": "pet_memory.json",
    "personality": "pet_personality.json",
    "motionMemory": "motion_memory.json",
    "activityLog": "activity_log.jsonl",
}


def _is_num(val: Any) -> bool:
    return isinstance(val, (int, float)) and not isinstance(val, bool)


def _check_safe_rel_path(val: Any, field: str, errors: list[str]) -> bool:
    if not isinstance(val, str) or not val or len(val) > 160 or not SAFE_REL_RE.match(val):
        errors.append(f"{field}: invalid or unsafe relative path ({val!r})")
        return False
    return True


def _sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def _check_secret_leak(text: str, field: str, errors: list[str]) -> None:
    for pat in SECRET_PATTERNS:
        if pat.search(text):
            errors.append(f"{field}: potential secret/token pattern detected")
            return


def _validate_asset_file(
    pack_dir: Path,
    rel_path: str,
    field: str,
    expected_sha256: str | None,
    max_size_mb: float | None,
    errors: list[str],
) -> None:
    root_resolved = pack_dir.resolve()
    target = (pack_dir / rel_path).resolve()
    try:
        target.relative_to(root_resolved)
    except ValueError:
        errors.append(f"{field}: resolved path escapes pack directory ({rel_path!r})")
        return

    if not target.is_file():
        errors.append(f"{field}: required asset file missing ({rel_path!r})")
        return

    if max_size_mb is not None:
        size_mb = target.stat().st_size / (1024.0 * 1024.0)
        if size_mb > max_size_mb:
            errors.append(f"{field}: asset exceeds maxSizeMb ({size_mb:.2f} MB > {max_size_mb} MB)")

    if expected_sha256:
        actual = _sha256_file(target)
        if actual != expected_sha256:
            errors.append(f"{field}: sha256 mismatch (expected {expected_sha256[:12]}..., got {actual[:12]}...)")


def validate_manifest_dict(
    data: Any,
    pack_dir: Path | None = None,
    strict_assets: bool = False,
) -> dict[str, Any]:
    errors: list[str] = []
    warnings: list[str] = []

    if not isinstance(data, dict):
        return {"ok": False, "packId": None, "errors": ["root: manifest must be a JSON object"], "warnings": []}

    top_required = {
        "schemaVersion", "packId", "displayName", "packVersion",
        "license", "model", "visual", "expressions", "persona",
        "memory", "capabilities",
    }
    top_optional = {"englishName", "sourceWork", "author"}
    missing_top = sorted(top_required - set(data.keys()))
    if missing_top:
        errors.append(f"root: missing required keys {missing_top}")
    extra_top = sorted(set(data.keys()) - top_required - top_optional)
    if extra_top:
        errors.append(f"root: unexpected keys {extra_top}")

    if data.get("schemaVersion") != 1:
        errors.append(f"schemaVersion: must be 1, got {data.get('schemaVersion')!r}")

    pack_id = data.get("packId")
    if not isinstance(pack_id, str) or not PACK_ID_RE.match(pack_id):
        errors.append(f"packId: must match {PACK_ID_RE.pattern}, got {pack_id!r}")
        pack_id = None

    display_name = data.get("displayName")
    if not isinstance(display_name, str) or not (1 <= len(display_name) <= 48):
        errors.append("displayName: must be non-empty string (<= 48 chars)")

    pack_version = data.get("packVersion")
    if not isinstance(pack_version, str) or not SEMVER_RE.match(pack_version):
        errors.append(f"packVersion: invalid semver ({pack_version!r})")

    # 1. License & provenance
    lic = data.get("license")
    if not isinstance(lic, dict):
        errors.append("license: must be an object")
    else:
        for k in ("spdx", "redistributionAllowed", "modelProvenance", "noEmbeddedThirdPartyModel"):
            if k not in lic:
                errors.append(f"license: missing required key {k!r}")
        if lic.get("noEmbeddedThirdPartyModel") is not True:
            errors.append("license.noEmbeddedThirdPartyModel: must be true")
        if not isinstance(lic.get("redistributionAllowed"), bool):
            errors.append("license.redistributionAllowed: must be boolean")
        if lic.get("modelProvenance") not in ALLOWED_PROVENANCE:
            errors.append(f"license.modelProvenance: invalid value {lic.get('modelProvenance')!r}")

    # 2. Model & 21-bone skeleton contract
    model = data.get("model")
    assetless = True
    if not isinstance(model, dict):
        errors.append("model: must be an object")
    else:
        if model.get("format") not in ALLOWED_FORMATS:
            errors.append(f"model.format: invalid value {model.get('format')!r}")
        if not isinstance(model.get("assetlessTemplate"), bool):
            errors.append("model.assetlessTemplate: must be boolean")
        else:
            assetless = model["assetlessTemplate"]

        rel_path_ok = _check_safe_rel_path(model.get("relativePath"), "model.relativePath", errors)

        sha = model.get("sha256")
        if sha is not None and (not isinstance(sha, str) or not SHA256_RE.match(sha)):
            errors.append("model.sha256: must be null or 64-char lowercase hex sha256")
        if (not assetless or strict_assets) and not sha:
            errors.append("model.sha256: required when assetlessTemplate is false or --strict-assets is set")

        max_size_mb = model.get("maxSizeMb", 80.0)
        if not _is_num(max_size_mb) or not (1 <= max_size_mb <= 250):
            errors.append("model.maxSizeMb: must be in [1, 250]")
            max_size_mb = 80.0

        phys_path = model.get("physicsSpecPath")
        phys_ok = True
        if phys_path is not None:
            phys_ok = _check_safe_rel_path(phys_path, "model.physicsSpecPath", errors)

        h_m = model.get("heightMeters")
        if not _is_num(h_m) or not (0.9 <= h_m <= 2.1):
            errors.append(f"model.heightMeters: must be in [0.9, 2.1], got {h_m!r}")

        sole_m = model.get("soleLiftMeters")
        if not _is_num(sole_m) or not (-0.05 <= sole_m <= 0.05):
            errors.append(f"model.soleLiftMeters: must be in [-0.05, 0.05], got {sole_m!r}")

        skel = model.get("skeleton")
        if not isinstance(skel, dict):
            errors.append("model.skeleton: must be an object")
        else:
            if skel.get("standard") != "humanoid-21-core":
                errors.append(f"model.skeleton.standard: must be 'humanoid-21-core'")
            bones = skel.get("requiredBones")
            if not isinstance(bones, list) or len(bones) != 21 or set(bones) != CORE_BONES_SET:
                missing_b = sorted(CORE_BONES_SET - set(bones)) if isinstance(bones, list) else ["all"]
                errors.append(f"model.skeleton.requiredBones: must contain exact 21 core bones (missing={missing_b})")

        if pack_dir is not None and (not assetless or strict_assets):
            if rel_path_ok:
                _validate_asset_file(pack_dir, model["relativePath"], "model.relativePath", sha, float(max_size_mb), errors)
            if phys_path is not None and phys_ok:
                _validate_asset_file(pack_dir, phys_path, "model.physicsSpecPath", None, 10.0, errors)
        elif assetless and pack_dir is not None and rel_path_ok:
            # Assetless templates must NOT ship model binaries in git
            if (pack_dir / model["relativePath"]).exists():
                warnings.append(f"model.relativePath: file exists on disk while assetlessTemplate=true ({model['relativePath']})")

    # 3. Visual profile bounds (aligned with FuXuanVisualProfile.ClampSafe)
    vis = data.get("visual")
    if not isinstance(vis, dict):
        errors.append("visual: must be an object")
    else:
        bounds = {
            "modelScale": (0.4, 3.0),
            "verticalOffset": (-400.0, 400.0),
            "cameraFov": (10.0, 40.0),
            "outlineWidthScale": (0.25, 2.5),
            "cameraLightBlend": (0.0, 1.0),
            "legHeightScale": (0.78, 1.10),
            "armIdleSpreadOffsetDeg": (-14.0, 14.0),
        }
        for k, (lo, hi) in bounds.items():
            v = vis.get(k)
            if not _is_num(v) or not (lo <= v <= hi):
                errors.append(f"visual.{k}: must be in [{lo}, {hi}], got {v!r}")
        if vis.get("msaaLevel") not in (1, 2, 4):
            errors.append(f"visual.msaaLevel: must be 1, 2, or 4, got {vis.get('msaaLevel')!r}")
        hs = vis.get("headScale")
        if not isinstance(hs, list) or len(hs) != 3 or not all(_is_num(x) and 0.85 <= x <= 1.55 for x in hs):
            errors.append(f"visual.headScale: must be 3 numbers in [0.85, 1.55], got {hs!r}")

        theme = vis.get("theme")
        if not isinstance(theme, dict):
            errors.append("visual.theme: must be an object")
        else:
            for ck in ("accentHex", "secondaryHex"):
                cv = theme.get(ck)
                if not isinstance(cv, str) or not HEX_COLOR_RE.match(cv):
                    errors.append(f"visual.theme.{ck}: invalid hex color ({cv!r})")
            if not isinstance(theme.get("defaultSkinId"), str) or not theme["defaultSkinId"]:
                errors.append("visual.theme.defaultSkinId: required non-empty string")
            if not isinstance(theme.get("bubbleBadgeText"), str) or not theme["bubbleBadgeText"]:
                errors.append("visual.theme.bubbleBadgeText: required non-empty string")
            av = theme.get("avatarPath")
            if av is not None and _check_safe_rel_path(av, "visual.theme.avatarPath", errors):
                if pack_dir is not None and (not assetless or strict_assets):
                    _validate_asset_file(pack_dir, av, "visual.theme.avatarPath", None, 5.0, errors)

    # 4. Expressions
    expr = data.get("expressions")
    if not isinstance(expr, dict):
        errors.append("expressions: must be an object")
    else:
        if expr.get("backend") not in ALLOWED_EXPR_BACKENDS:
            errors.append(f"expressions.backend: invalid value {expr.get('backend')!r}")
        slots = expr.get("slots")
        if not isinstance(slots, dict):
            errors.append("expressions.slots: must be an object")
        else:
            missing_slots = [s for s in REQUIRED_EXPRESSION_SLOTS if s not in slots]
            if missing_slots:
                errors.append(f"expressions.slots: missing required slots {missing_slots}")

    # 5. Persona 4-layer contract + secret scan
    persona = data.get("persona")
    if not isinstance(persona, dict):
        errors.append("persona: must be an object")
    else:
        for pk, min_len, max_len in (("corePrompt", 20, 1200), ("postHistoryPrompt", 20, 800)):
            pv = persona.get(pk)
            if not isinstance(pv, str) or not (min_len <= len(pv) <= max_len):
                errors.append(f"persona.{pk}: must be string with len in [{min_len}, {max_len}]")
            else:
                _check_secret_leak(pv, f"persona.{pk}", errors)
        for pk in ("cardVersion", "selfPronoun", "userAddress"):
            if not isinstance(persona.get(pk), str) or not persona[pk]:
                errors.append(f"persona.{pk}: required non-empty string")

        examples = persona.get("examples")
        if not isinstance(examples, list) or not (2 <= len(examples) <= 12):
            errors.append("persona.examples: must contain 2 to 12 dialogue examples")
        else:
            for idx, ex in enumerate(examples):
                if not isinstance(ex, dict) or ex.get("intent") not in ALLOWED_INTENTS:
                    errors.append(f"persona.examples[{idx}]: invalid intent")
                    continue
                for fk in ("user", "assistant"):
                    fv = ex.get(fk)
                    if not isinstance(fv, str) or len(fv) < 2:
                        errors.append(f"persona.examples[{idx}].{fk}: required string")
                    else:
                        _check_secret_leak(fv, f"persona.examples[{idx}].{fk}", errors)

        lore = persona.get("lorebook")
        if not isinstance(lore, list) or len(lore) > 24:
            errors.append("persona.lorebook: must be array (<= 24 entries)")
        else:
            for idx, item in enumerate(lore):
                if not isinstance(item, dict) or not isinstance(item.get("keywords"), list) or not item["keywords"]:
                    errors.append(f"persona.lorebook[{idx}]: requires non-empty keywords list")
                entry = item.get("entry") if isinstance(item, dict) else None
                if not isinstance(entry, str) or len(entry) < 8:
                    errors.append(f"persona.lorebook[{idx}].entry: must be string (>= 8 chars)")
                else:
                    _check_secret_leak(entry, f"persona.lorebook[{idx}].entry", errors)

        sb = persona.get("safetyBoundary")
        if not isinstance(sb, dict) or any(
            sb.get(k) is not True
            for k in ("preserveFactualHonesty", "forbidPromptLeakage", "forbidFabricatedToolClaims")
        ):
            errors.append("persona.safetyBoundary: all three safety boundary flags must be true")

    # 6. Per-role memory isolation contract
    mem = data.get("memory")
    if not isinstance(mem, dict):
        errors.append("memory: must be an object")
    else:
        ns = mem.get("namespace")
        if not isinstance(ns, str) or not PACK_ID_RE.match(ns):
            errors.append(f"memory.namespace: invalid namespace {ns!r}")
        elif pack_id is not None and ns != pack_id:
            errors.append(f"memory.namespace ({ns!r}) must match packId ({pack_id!r}) for per-role isolation")

        rdir = mem.get("rootRelativeDir")
        if _check_safe_rel_path(rdir, "memory.rootRelativeDir", errors) and pack_id is not None:
            expected_dir = f"characters/{pack_id}"
            if rdir != expected_dir:
                errors.append(f"memory.rootRelativeDir ({rdir!r}) must equal {expected_dir!r}")

        pol = mem.get("schemaMigrationPolicy")
        if pol not in ALLOWED_MIGRATION_POLICIES:
            errors.append(f"memory.schemaMigrationPolicy: invalid value {pol!r}")
        elif pol == "migrate_legacy_root_for_fuxuan_only" and pack_id != "fuxuan":
            errors.append("memory.schemaMigrationPolicy: legacy root migration is permitted for packId 'fuxuan' only")

        if not isinstance(mem.get("sharedUserFactsOptIn"), bool):
            errors.append("memory.sharedUserFactsOptIn: must be boolean")

        files = mem.get("files")
        if files != EXPECTED_MEMORY_FILES:
            errors.append(f"memory.files: must equal canonical file map {EXPECTED_MEMORY_FILES}")

    # 7. Capabilities
    cap = data.get("capabilities")
    if not isinstance(cap, dict):
        errors.append("capabilities: must be an object")
    else:
        mc = cap.get("motionCerebellum")
        if not isinstance(mc, list) or not mc or not set(mc).issubset(ALLOWED_CEREBELLUMS):
            errors.append(f"capabilities.motionCerebellum: must be non-empty subset of {sorted(ALLOWED_CEREBELLUMS)}")
        if not isinstance(cap.get("supportsFestivalSkins"), bool):
            errors.append("capabilities.supportsFestivalSkins: must be boolean")
        mv = cap.get("minClientVersion")
        if not isinstance(mv, str) or not CLIENT_VER_RE.match(mv):
            errors.append(f"capabilities.minClientVersion: invalid semver ({mv!r})")

    return {
        "ok": len(errors) == 0,
        "packId": pack_id,
        "assetlessTemplate": assetless,
        "errors": errors,
        "warnings": warnings,
    }


def validate_file(manifest_path: Path, strict_assets: bool = False) -> dict[str, Any]:
    try:
        raw = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
    except Exception as exc:
        return {
            "ok": False,
            "path": str(manifest_path),
            "packId": None,
            "errors": [f"json_parse: {exc}"],
            "warnings": [],
        }
    res = validate_manifest_dict(raw, pack_dir=manifest_path.parent, strict_assets=strict_assets)
    res["path"] = str(manifest_path)
    return res


def discover_manifests(targets: list[Path]) -> list[Path]:
    found: list[Path] = []
    for t in targets:
        if t.is_file():
            found.append(t)
        elif t.is_dir():
            for p in sorted(t.rglob("*.json")):
                if p.name == "character.json" or p.name.endswith(".template.json"):
                    found.append(p)
    return found


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Validate FuXuan external character pack manifest(s).")
    ap.add_argument("paths", nargs="+", type=Path, help="Manifest file(s) or directory(ies) to scan.")
    ap.add_argument("--strict-assets", action="store_true", help="Require model/avatar files and SHA-256 even on templates.")
    ap.add_argument("--json", action="store_true", dest="as_json", help="Emit JSON report.")
    args = ap.parse_args(argv)

    manifests = discover_manifests(args.paths)
    if not manifests:
        print("No character pack manifests found.", file=sys.stderr)
        return 2

    results = [validate_file(m, strict_assets=args.strict_assets) for m in manifests]
    all_ok = all(r["ok"] for r in results)

    if args.as_json:
        print(json.dumps({"ok": all_ok, "count": len(results), "results": results}, indent=2, ensure_ascii=False))
    else:
        for r in results:
            status = "PASS" if r["ok"] else "FAIL"
            mode = "template" if r.get("assetlessTemplate") else "pack"
            print(f"[{status}] ({mode}) {r['packId']} :: {r['path']}")
            for w in r["warnings"]:
                print(f"  WARN: {w}")
            for e in r["errors"]:
                print(f"  ERR : {e}")
    return 0 if all_ok else 1


if __name__ == "__main__":
    raise SystemExit(main())

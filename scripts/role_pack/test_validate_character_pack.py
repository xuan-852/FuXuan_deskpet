"""Offline unit tests for System 6 external character pack contract & validator."""

from __future__ import annotations

import copy
import hashlib
import json
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT_DIR = Path(__file__).resolve().parent
REPO_ROOT = SCRIPT_DIR.parent.parent
sys.path.insert(0, str(SCRIPT_DIR))

import validate_character_pack as vcp  # noqa: E402
import package_mmd_pack as pmp  # noqa: E402


class CharacterPackValidatorTests(unittest.TestCase):
    def _load_firefly(self) -> dict:
        p = REPO_ROOT / "characters/templates/firefly/character.json"
        return json.loads(p.read_text(encoding="utf-8-sig"))

    def test_repo_templates_and_schema_are_valid(self) -> None:
        schema_path = REPO_ROOT / "schemas/character-pack.v1.json"
        schema = json.loads(schema_path.read_text(encoding="utf-8-sig"))
        self.assertEqual(schema["properties"]["schemaVersion"]["const"], 1)

        templates_dir = REPO_ROOT / "characters/templates"
        manifests = vcp.discover_manifests([templates_dir])
        self.assertGreaterEqual(len(manifests), 3)
        for m in manifests:
            res = vcp.validate_file(m, strict_assets=False)
            self.assertTrue(res["ok"], f"{m} failed: {res['errors']}")
            self.assertTrue(res["assetlessTemplate"])

    def test_populated_firefly_pack_passes_with_matching_sha256(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            pack_dir = Path(tmp) / "firefly"
            (pack_dir / "model").mkdir(parents=True)
            dummy_vrm = pack_dir / "model/firefly.vrm"
            dummy_vrm.write_bytes(b"glTF-dummy-firefly-vrm-bytes")
            digest = hashlib.sha256(dummy_vrm.read_bytes()).hexdigest()

            data = self._load_firefly()
            data["model"]["assetlessTemplate"] = False
            data["model"]["sha256"] = digest
            manifest = pack_dir / "character.json"
            manifest.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")

            res = vcp.validate_file(manifest, strict_assets=True)
            self.assertTrue(res["ok"], f"Expected PASS, got: {res['errors']}")

    def test_populated_pack_rejects_sha256_mismatch_and_missing_file(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            pack_dir = Path(tmp) / "firefly"
            (pack_dir / "model").mkdir(parents=True)
            dummy_vrm = pack_dir / "model/firefly.vrm"
            dummy_vrm.write_bytes(b"real-bytes")

            data = self._load_firefly()
            data["model"]["assetlessTemplate"] = False
            data["model"]["sha256"] = "0" * 64
            manifest = pack_dir / "character.json"
            manifest.write_text(json.dumps(data), encoding="utf-8")

            res = vcp.validate_file(manifest, strict_assets=True)
            self.assertFalse(res["ok"])
            self.assertTrue(any("sha256 mismatch" in e for e in res["errors"]))

            dummy_vrm.unlink()
            res2 = vcp.validate_file(manifest, strict_assets=True)
            self.assertFalse(res2["ok"])
            self.assertTrue(any("missing" in e for e in res2["errors"]))

    def test_rejects_path_traversal_and_absolute_paths(self) -> None:
        for bad_path in ("../escape.vrm", "C:\\Windows\\evil.vrm", "/etc/passwd"):
            data = copy.deepcopy(self._load_firefly())
            data["model"]["relativePath"] = bad_path
            res = vcp.validate_manifest_dict(data)
            self.assertFalse(res["ok"], f"Path {bad_path} should be rejected")
            self.assertTrue(any("relativePath" in e for e in res["errors"]))

    def test_rejects_cross_role_memory_contamination(self) -> None:
        data = copy.deepcopy(self._load_firefly())
        data["memory"]["namespace"] = "fuxuan"
        data["memory"]["rootRelativeDir"] = "characters/fuxuan"
        data["memory"]["schemaMigrationPolicy"] = "migrate_legacy_root_for_fuxuan_only"
        res = vcp.validate_manifest_dict(data)
        self.assertFalse(res["ok"])
        self.assertGreaterEqual(len(res["errors"]), 3)

    def test_rejects_missing_core_bone_and_out_of_range_visuals(self) -> None:
        data = copy.deepcopy(self._load_firefly())
        data["model"]["skeleton"]["requiredBones"] = data["model"]["skeleton"]["requiredBones"][:-1]
        data["visual"]["cameraFov"] = 95.0
        data["visual"]["msaaLevel"] = 8
        res = vcp.validate_manifest_dict(data)
        self.assertFalse(res["ok"])
        self.assertTrue(any("requiredBones" in e for e in res["errors"]))
        self.assertTrue(any("cameraFov" in e for e in res["errors"]))
        self.assertTrue(any("msaaLevel" in e for e in res["errors"]))

    def test_rejects_secret_leak_in_persona(self) -> None:
        data = copy.deepcopy(self._load_firefly())
        data["persona"]["corePrompt"] += " token=sk-1234567890abcdefghijklmnop"
        res = vcp.validate_manifest_dict(data)
        self.assertFalse(res["ok"])
        self.assertTrue(any("secret/token" in e for e in res["errors"]))

    def test_cli_exit_code_on_templates(self) -> None:
        rc = vcp.main([str(REPO_ROOT / "characters/templates")])
        self.assertEqual(rc, 0)

    def test_inspect_rejects_non_pmx_header(self) -> None:
        with self.assertRaises(ValueError):
            pmp.inspect_pmx_bytes(b"NOT_A_PMX_BINARY")


if __name__ == "__main__":
    unittest.main()

"""Prove physical mirror symmetry and the distinction between previews and final admission."""
from pathlib import Path
import hashlib
import json
import sys
import tempfile
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "curation"))
from build_v3_admission import CORE_BONES, mirror_poses, admit  # noqa: E402
from rig import load_rig  # noqa: E402
from bvh import quaternion_to_matrix  # noqa: E402


class V3AdmissionTests(unittest.TestCase):
    def test_mirroring_twice_preserves_motion_and_swaps_support_once(self) -> None:
        pose = np.zeros((60, 134), dtype=np.float32)
        pose[:, :126] = np.tile([1, 0, 0, 0, 1, 0], 21)
        pose[:, 126:132] = [.1, .9, .2, .3, .4, .5]
        pose[:, 132:134] = [1, 0]
        result = mirror_poses(pose)
        np.testing.assert_allclose(result[:, 126:132], np.tile([-.1, .9, .2, -.3, .4, -.5], (60, 1)))
        np.testing.assert_equal(result[:, 132:134], np.tile([0, 1], (60, 1)))
        np.testing.assert_allclose(mirror_poses(result), pose, atol=1e-6)

    def test_skeleton_approval_alone_does_not_meet_the_training_gate(self) -> None:
        with tempfile.TemporaryDirectory(prefix="fuxuan_admission_") as directory:
            root = Path(directory)
            pose = np.zeros((60, 134), dtype=np.float32)
            pose[:, :126] = np.tile([1, 0, 0, 0, 1, 0], 21)
            source = root / "source.npz"
            np.savez(source, poses=pose, source_sha256=np.str_("a" * 64), source_interval=[0, 118])
            row = {"clip_id": "one", "source_sha256": "a" * 64, "source_name": "take.bvh",
                   "start_frame": 0, "end_frame": 118, "group_id": "performer", "split": "train",
                   "license_tag": "CC-BY-4.0-publishable", "normalized_npz": str(source)}
            (root / "provenance.json").write_text(json.dumps({"clips": [row, {**row, "clip_id": "duplicate"}]}))
            (root / "curation_statistics.json").write_text(json.dumps({"clips": [
                {"clip_id": "one", "passed": True, "action_tag": "pondering"},
                {"clip_id": "duplicate", "passed": True, "action_tag": "pondering"}]}))
            result = admit(root, root / "admission")
            self.assertFalse(result["ready_for_v3_training"])
            self.assertEqual(result["screened_unique_clips"], 1)
            self.assertEqual(result["screened_augmented_samples"], 2)
            self.assertEqual(result["final_publishable_unique"], 0)
            self.assertEqual(result["final_expression_augmented"], 0)
            review_path = root / "rendered_review.json"
            review_path.write_text(json.dumps({"clips": [{"clip_id": "one", "passed": True,
                "source_sha256": "a" * 64, "normalized_npz_sha256": hashlib.sha256(source.read_bytes()).hexdigest()}]}))
            reviewed = admit(root, root / "admission", review_path)
            self.assertEqual(reviewed["final_publishable_unique"], 1)
            self.assertEqual(reviewed["final_expression_augmented"], 1,
                             "A mirror requires its own rendered-character evidence.")

    def test_official_asymmetric_bind_axes_are_preserved_and_mirror_is_invertible(self) -> None:
        path = Path(__file__).resolve().parents[2] / "tools/motion_pipeline/config/fuxuan_rig.json"
        if not path.exists():
            self.skipTest("Local official rig export is required")
        rig = load_rig(path)
        poses = np.zeros((30, 134), dtype=np.float32)
        matrices = np.array([quaternion_to_matrix(rig.bones[rig.human[name]].local_rotation) for name in CORE_BONES])
        poses[:, :126] = np.concatenate((matrices[:, :, 0], matrices[:, :, 1]), axis=-1).reshape(1, -1)
        poses[:, 127] = .9
        np.testing.assert_allclose(mirror_poses(poses, rig)[:, :126], poses[:, :126], atol=1e-5)
        angle = .25
        turn = np.array([[np.cos(angle), -np.sin(angle), 0], [np.sin(angle), np.cos(angle), 0], [0, 0, 1]])
        matrices[CORE_BONES.index("LeftUpperArm")] = turn @ matrices[CORE_BONES.index("LeftUpperArm")]
        poses[:, :126] = np.concatenate((matrices[:, :, 0], matrices[:, :, 1]), axis=-1).reshape(1, -1)
        np.testing.assert_allclose(mirror_poses(mirror_poses(poses, rig), rig), poses, atol=1e-5)


if __name__ == "__main__":
    unittest.main()

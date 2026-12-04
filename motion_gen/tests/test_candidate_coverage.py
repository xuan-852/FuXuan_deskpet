"""Regression tests for provenance matching and corrupted motion detection."""
from pathlib import Path
import hashlib
import json
import sys
import tempfile
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "curation"))
from audit_candidate_coverage import frame_number, inspect_npz, interval_key, audit  # noqa: E402


class CandidateCoverageTests(unittest.TestCase):
    def test_stale_image_votes_do_not_count_as_review_coverage(self) -> None:
        with tempfile.TemporaryDirectory(prefix="fuxuan_stale_votes_") as directory:
            root = Path(directory)
            image = root / "image.png"
            image.write_bytes(b"image version two")
            row = {"clip_id": "one", "source_sha256": "a" * 64, "start_frame": 0, "end_frame": 100}
            (root / "provenance.json").write_text(json.dumps({"clips": [row]}))
            (root / "batch_manifest.json").write_text(json.dumps({"bind_votes_to_images": True,
                "clips": [{"clip_id": "one", "image_path": str(image)}]}))
            for judge in ("a", "b", "c"):
                (root / f"votes_{judge}.json").write_text(json.dumps({"judge": judge,
                    "votes": [{"clip_id": "one", "image_sha256": hashlib.sha256(b"old image").hexdigest()}]}))
            candidate = {**row, "status": "rejected", "standardized_npz": ""}
            result = audit([candidate], [root], root)
            self.assertEqual(result["blind_review"]["exact_rendered_candidates"], 1)
            self.assertEqual(result["blind_review"]["exact_three_judge_candidates"], 0)

    def test_frame_units_are_not_silently_reinterpreted(self) -> None:
        self.assertEqual(frame_number("670f (11.17s)"), 670)
        self.assertEqual(frame_number(42), 42)
        for invalid in ("11.17s", "-1f", "5", None):
            with self.assertRaises(ValueError):
                frame_number(invalid)

    def test_source_hash_and_exact_interval_define_identity(self) -> None:
        candidate = {"sha256": "a" * 64, "trim_start": "12f (0.2s)", "trim_end": "192f (3.2s)"}
        reviewed = {"source_sha256": "A" * 64, "start_frame": 12, "end_frame": 192}
        self.assertEqual(interval_key(candidate, {}), interval_key(reviewed, {}))
        reviewed["end_frame"] = 191
        self.assertNotEqual(interval_key(candidate, {}), interval_key(reviewed, {}))
        reviewed["source_sha256"] = "b" * 64
        self.assertNotEqual(interval_key(candidate, {})[0], interval_key(reviewed, {})[0])

    def test_nonfinite_pose_and_unphysical_step_fail_integrity(self) -> None:
        with tempfile.TemporaryDirectory(prefix="fuxuan_coverage_") as directory:
            target = Path(directory) / "clip.npz"
            quat = np.zeros((30, 21, 4), dtype=np.float32)
            quat[..., 3] = 1

            def write() -> None:
                np.savez(target, local_quats_xyzw=quat, root_xz=np.zeros((30, 2)),
                         root_yaw_rad=np.zeros(30), hips_y=np.ones(30))

            write()
            self.assertTrue(inspect_npz(target)["passed"])
            quat[15:, 0] = [1, 0, 0, 0]
            write()
            self.assertFalse(inspect_npz(target)["passed"])
            quat[0, 0, 0] = np.nan
            write()
            self.assertEqual(inspect_npz(target)["nonfinite_frames"], 1)
            self.assertFalse(inspect_npz(target)["passed"])


if __name__ == "__main__":
    unittest.main()

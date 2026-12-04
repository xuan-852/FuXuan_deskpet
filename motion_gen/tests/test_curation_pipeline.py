"""Test quota fallback, independent votes and physical preview validation without network calls."""
from pathlib import Path
import json
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import urllib.error

import numpy as np
from PIL import Image

CURATION = Path(__file__).resolve().parents[1] / "curation"
sys.path.insert(0, str(CURATION))
from build_expansion_batch import validate_pose_rows, standardized_candidate, CORE_BONES  # noqa: E402
from run_vlm_judges import JudgeUnavailable, _call_vlm, _extract_json, run_judge_for_model  # noqa: E402
from render_contact_sheet import Bvh, render_bvh_contact_sheet  # noqa: E402
from bvh import Joint  # noqa: E402


class CurationPipelineTests(unittest.TestCase):
    def test_invalid_score_scale_is_not_clamped_into_a_valid_vote(self) -> None:
        with self.assertRaisesRegex(ValueError, "1-to-5"):
            _extract_json('{"action_tag":"pondering","naturalness":0.82,"fuxuan_fit":0.58,"artifacts":[]}')

    def test_rate_limit_is_not_retried_or_scheduled_for_the_remaining_clips(self) -> None:
        with tempfile.TemporaryDirectory(prefix="fuxuan_judge_") as directory:
            root = Path(directory)
            image = root / "preview.png"
            Image.new("RGB", (96, 64), "white").save(image)
            error = urllib.error.HTTPError("https://invalid.local/", 429, "quota", {}, None)
            with patch("run_vlm_judges.urllib.request.urlopen", side_effect=error) as request:
                with self.assertRaises(JudgeUnavailable):
                    _call_vlm("https://invalid.local/v1", "test-placeholder", "judge", image)
                self.assertEqual(request.call_count, 1)
            manifest = {"batch_id": "test", "bind_votes_to_images": True,
                        "clips": [{"clip_id": str(i), "image_path": str(image)} for i in range(10)]}
            with patch("run_vlm_judges._call_vlm", side_effect=JudgeUnavailable("HTTP 429")) as call:
                output = run_judge_for_model(root, manifest, "https://invalid.local", "test-placeholder", "judge", 1)
                self.assertEqual(call.call_count, 1)
                self.assertEqual(json.loads(output.read_text())["channel_status"], "unavailable")
            vote = {"action_tag": "pondering", "naturalness": 4., "fuxuan_fit": 4., "artifacts": [], "blind_desc": ""}
            with patch("run_vlm_judges._call_vlm", return_value=vote) as call:
                run_judge_for_model(root, manifest, "https://invalid.local", "test-placeholder", "other-judge", 1)
                self.assertEqual(call.call_count, 10, "An unavailable channel must not stop another channel.")
                run_judge_for_model(root, manifest, "https://invalid.local", "test-placeholder", "other-judge", 1)
                self.assertEqual(call.call_count, 10, "Image-bound cached votes must not be billed again.")

    def test_missing_judges_and_artifact_votes_never_become_approved_samples(self) -> None:
        with tempfile.TemporaryDirectory(prefix="fuxuan_votes_") as directory:
            root = Path(directory)
            rows = [{"clip_id": name, "dataset": "100STYLE", "license_tag": "CC-BY-4.0-publishable",
                     "source_name": "motion.bvh", "source_path": "motion.bvh", "start_frame": 0, "end_frame": 120}
                    for name in ("good", "artifact", "missing")]
            (root / "provenance.json").write_text(json.dumps({"batch_id": "test", "clips": rows}))
            for judge in ("a", "b", "c"):
                votes = [{"clip_id": name, "action_tag": "pondering", "naturalness": 4.5, "fuxuan_fit": 4.5,
                          "artifacts": ["foot_slide"] if name == "artifact" and judge == "b" else []}
                         for name in ("good", "artifact")]
                if judge == "a": votes.append({**votes[0], "clip_id": "missing"})
                (root / f"votes_{judge}.json").write_text(json.dumps({"judge": judge, "votes": votes}))
            # A missing row remains an unreviewed clip; it cannot vanish from the report denominator.
            result = subprocess.run([sys.executable, str(CURATION / "aggregate_votes.py"), str(root)],
                                    capture_output=True, text=True)
            self.assertEqual(result.returncode, 0, result.stderr)
            stats = json.loads((root / "curation_statistics.json").read_text())
            self.assertEqual(stats["total"], 3)
            self.assertEqual(stats["passed"], 1)
            self.assertEqual(stats["reject_reasons"]["visual_artifacts"], 1)
            self.assertEqual(stats["reject_reasons"]["insufficient_judges"], 1)

    def test_normalized_motion_rejects_nan_and_degenerate_rotations(self) -> None:
        poses = np.zeros((60, 134), dtype=np.float32)
        poses[:, :126] = np.tile([1, 0, 0, 0, 1, 0], 21)
        poses[:, -2:] = 1
        self.assertEqual(validate_pose_rows(poses)["nonfinite_frames"], 0)
        poses[0, :6] = 0
        with self.assertRaises(ValueError): validate_pose_rows(poses)
        poses[0, 0] = np.nan
        with self.assertRaises(ValueError): validate_pose_rows(poses)

    def test_candidate_conversion_preserves_core_bone_order_and_contact_semantics(self) -> None:
        with tempfile.TemporaryDirectory(prefix="fuxuan_convert_") as directory:
            path = Path(directory) / "clip.npz"
            names = list(reversed(CORE_BONES))
            quats = np.zeros((30, 21, 4), dtype=np.float32)
            quats[..., 3] = 1
            np.savez(path, joint_names=np.array(names), local_quats_xyzw=quats, hips_y=np.ones(30),
                     root_xz=np.zeros((30, 2)), root_yaw_rad=np.zeros(30), foot_contacts_lr=np.ones((30, 2)))
            poses = standardized_candidate(path)
            self.assertEqual(poses.shape, (30, 134))
            self.assertTrue(np.all(poses[:, -2:] == 1))
            self.assertEqual(validate_pose_rows(poses)["frames"], 30)
            np.savez(path, joint_names=np.array(["Hips", "Chest"]),
                     local_quats_xyzw=np.zeros((30, 2, 4)))
            with self.assertRaisesRegex(ValueError, "physical retargeting"):
                standardized_candidate(path)

    def test_temporal_interval_and_six_views_are_distinct_preview_artifacts(self) -> None:
        joints = [Joint(0, "Hips", None, np.array([0., 1., 0.]), (), children=[1, 2]),
                  Joint(1, "Head", 0, np.array([0., .7, 0.]), ()),
                  Joint(2, "LeftHand", 0, np.array([.4, .2, .1]), ())]
        bvh = Bvh(joints, 0, 1 / 30, 120, np.zeros((120, 0)))
        with tempfile.TemporaryDirectory(prefix="fuxuan_render_") as directory:
            root = Path(directory)
            meta = render_bvh_contact_sheet("unused", root / "time.png", "cmu", start_frame=10,
                                            end_frame=100, parsed_source=bvh)
            render_bvh_contact_sheet("unused", root / "views.png", "cmu", start_frame=10,
                                     end_frame=100, parsed_source=bvh, view_angles=(0, 60, 120, 180, 240, 300))
            self.assertEqual(meta["start_frame"], 10)
            self.assertEqual(meta["end_frame"], 100)
            self.assertEqual(meta["duration_sec"], 3.)
            with Image.open(root / "time.png") as image:
                self.assertEqual(image.size, (960, 640))
            self.assertNotEqual((root / "time.png").read_bytes(), (root / "views.png").read_bytes())


if __name__ == "__main__":
    unittest.main()

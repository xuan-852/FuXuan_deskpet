import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from curation.prepare_character_review import frames_from_poses, prepare
from schema import CORE_BONES, POSE_DIM, ROT_DIM, TARGET_FPS


def identity_poses():
    poses = np.zeros((30, POSE_DIM), dtype=np.float32)
    poses[:, :ROT_DIM] = np.tile([1, 0, 0, 0, 1, 0], len(CORE_BONES))
    return poses


class CharacterReviewTests(unittest.TestCase):
    def test_root_path_inverts_velocity_with_destination_heading(self):
        poses = identity_poses()
        poses[0, ROT_DIM + 3:ROT_DIM + 6] = [99, 99, 99]
        poses[1, ROT_DIM + 3:ROT_DIM + 6] = [0, TARGET_FPS, np.pi * TARGET_FPS / 2]
        frames = frames_from_poses(poses)
        self.assertEqual(frames[0]["root"], dict(x=0., y=0., z=0.))
        self.assertAlmostEqual(frames[1]["root"]["x"], 1)
        self.assertAlmostEqual(frames[1]["root"]["z"], 0)
        self.assertAlmostEqual(frames[1]["yaw"], 90, places=5)
        self.assertEqual(frames[1]["q"][:4], [0., 0., 0., 1.])

    def test_prepared_frames_are_bound_to_exact_source_and_pose(self):
        with TemporaryDirectory() as temp:
            directory = Path(temp)
            src, npz, manifest = (directory / p for p in ("input.bvh", "clip.npz", "provenance.json"))
            src.write_bytes(b"test source bytes")
            np.savez(npz, poses=identity_poses(), fps=TARGET_FPS, bone_names=CORE_BONES, source_interval=[0, 29])
            sha = hashlib.sha256(src.read_bytes()).hexdigest()
            manifest.write_text(json.dumps(dict(clips=[dict(clip_id="a", source_path=str(src),
                normalized_npz=str(npz), source_sha256=sha, start_frame=0, end_frame=29)])), encoding="utf-8")
            out = directory / "out"
            prepare(manifest, out, ["a"], 2)
            metadata = json.loads((out / "review-inputs.json").read_text(encoding="utf-8"))
            self.assertEqual(metadata["clips"][0]["normalized_npz_sha256"], hashlib.sha256(npz.read_bytes()).hexdigest())
            self.assertEqual(metadata["frames_json_sha256"], hashlib.sha256((out / "frames.json").read_bytes()).hexdigest())
            self.assertEqual(metadata["clips"][0]["frame_count"], 30)
            src.write_bytes(b"replaced")
            with self.assertRaisesRegex(ValueError, "Source SHA-256 mismatch"):
                prepare(manifest, directory / "other", ["a"], 2)

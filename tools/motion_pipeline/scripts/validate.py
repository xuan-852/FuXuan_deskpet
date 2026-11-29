"""Independently check 60 fps training features and retargeted sole placement."""

from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np

from bvh import quaternion_to_matrix
from retarget import Retargeter, yaw_basis
from rig import load_rig

ROOT = Path(__file__).resolve().parents[1]


def validate_clip(path: Path, retargeter: Retargeter, entry: dict) -> dict:
    with np.load(path, allow_pickle=False) as data:
        timeline = data["times"]
        quats = data["local_quaternions"]
        heights = [data[k] for k in ("left_foot_height", "right_foot_height")]
        labels = np.stack([data["left_foot_contact"], data["right_foot_contact"]], axis=1)
        names = [str(name) for name in data["human_names"]]
        assert names == list(retargeter.human_index), names
        assert len(timeline) == entry["frameCount"]
        assert float(data["fps"]) == 60 and np.allclose(np.diff(timeline), 1 / 60, atol=1e-8)
        for key in ("local_quaternions", "local_rotations_6d", "hips_position", "root_yaw",
                    "root_yaw_rate", "root_translation", "root_velocity"):
            assert np.isfinite(data[key]).all(), key
        assert np.allclose(np.linalg.norm(quats, axis=2), 1, atol=1e-6)
        trajectory = data["root_translation"]
        assert np.all(trajectory[:, 1] == 0) and np.allclose(trajectory[0], 0)
        assert np.max(np.linalg.norm(np.diff(trajectory, axis=0), axis=1)) < .12
        assert labels.dtype == np.bool_ and labels.any(axis=0).all()
        if entry["loop"]:
            assert np.allclose(np.abs(np.sum(quats[0] * quats[-1], axis=1)), 1, atol=1e-6)
            assert np.allclose(data["hips_position"][0], data["hips_position"][-1])
            if entry["category"] == "walk":
                assert np.linalg.norm(trajectory[-1]) > .15
        yaw = float(np.degrees(data["root_yaw"][-1]))
        if entry["category"] == "turn_left":
            assert yaw < -45, yaw
        if entry["category"] == "turn_right":
            assert yaw > 45, yaw

        measured, planar_soles, knee_overextended = [], [], 0
        hips = data["hips_position"]
        rotations = np.zeros((len(retargeter.rig.bones), 3, 3))
        for row, hip, heading in zip(quats, hips, data["root_yaw"]):
            for name, quaternion in zip(names, row):
                rotations[retargeter.human_index[name]] = quaternion_to_matrix(quaternion)
            pos, rotation = retargeter.world(rotations, hip)
            soles = retargeter.sole_positions(pos, rotation)
            markers = soles.reshape(2, 2, 3)
            measured.append(markers[:, :, 1].min(axis=1))
            planar_soles.append(markers @ yaw_basis(heading).T)
            for side in ("Left", "Right"):
                a, b, c = [pos[retargeter.human_index[side + joint]] for joint in ("UpperLeg", "LowerLeg", "Foot")]
                line = c - a
                excess = b - a - line * np.dot(b - a, line) / np.dot(line, line)
                knee_overextended += int(excess[2] < -.027)
        measured = np.asarray(measured)
        assert np.max(np.abs(measured - np.column_stack(heights))) < .001
        lowest = measured.min(axis=1)
        assert lowest.min() > -.001
        assert np.max(np.abs(lowest[labels.any(axis=1)])) < .001
        consecutive = labels[1:] & labels[:-1]
        planar_soles = np.asarray(planar_soles)
        i, side = np.where(consecutive)
        marker = (planar_soles[i, side, :, 1] + planar_soles[i + 1, side, :, 1]).argmin(axis=1)
        local_delta = (planar_soles[i + 1, side, marker] - planar_soles[i, side, marker])[:, [0, 2]]
        raw_translation = data["root_source_translation"]
        for_track = lambda track: 60 * np.linalg.norm(local_delta + np.diff(track, axis=0)[i][:, [0, 2]], axis=1)
        drift, raw_drift = np.median(for_track(trajectory)), np.median(for_track(raw_translation))
        assert drift <= raw_drift + .012, (path.stem, drift, raw_drift)
        assert knee_overextended == 0, (path.stem, knee_overextended)
        return {
            "clip": path.stem,
            "supportDriftMedianMps": round(float(drift), 3),
            "sourcePathDriftMedianMps": round(float(raw_drift), 3), "frames": len(timeline), "yawDeg": round(yaw, 2),
            "supportFloorErrorMm": round(1000 * float(np.abs(lowest[labels.any(axis=1)]).max()), 3),
            "bothFeetClearanceMaxMm": round(1000 * float(lowest.max()), 2),
            "kneeBackwardBendChecks": knee_overextended,
        }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rig", type=Path, default=ROOT / "config/fuxuan_rig.json")
    parser.add_argument("--dir", type=Path, default=ROOT / "processed_npz")
    args = parser.parse_args()
    manifest = json.loads((args.dir / "manifest.json").read_text(encoding="utf-8"))
    retargeter = Retargeter(load_rig(args.rig))
    for entry in manifest["clips"]:
        print(json.dumps(validate_clip(args.dir / entry["npz"], retargeter, entry)))


if __name__ == "__main__":
    main()

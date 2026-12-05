"""Apply a shared neutral head pitch calibration to offline Unity review clips."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
import sys

import numpy as np

PIPELINE = Path(__file__).resolve().parents[2] / "tools" / "motion_pipeline"
sys.path.insert(0, str(PIPELINE / "scripts"))

from bvh import matrix_to_quaternion, quaternion_to_matrix
from retarget import axis_rotation
from rig import TargetRig, load_rig


def calibrate(
    review: dict, rig: TargetRig, reference: str, start: float, end: float, neutral_pitch: float
) -> dict:
    """Change only the Head channel. Angles are degrees, positive looking up."""
    slots = {rig.human[name]: i * 4 for i, name in enumerate(review["bones"])}
    head = rig.human["Head"]
    head_slot = slots[head]
    up = rig.character_up
    rest_forward = rig.rest_world_rotation[head].T @ rig.character_forward
    parents = []
    parent = rig.bones[head].parent
    while parent >= 0:
        parents.append(parent)
        parent = rig.bones[parent].parent
    chain = [
        (slots.get(index), quaternion_to_matrix(rig.bones[index].local_rotation))
        for index in reversed(parents)
    ]

    def head_axes(frame: dict) -> tuple[np.ndarray, np.ndarray, np.ndarray, float]:
        q = frame["q"]
        parent_world = np.eye(3)
        for slot, rest in chain:
            local = rest if slot is None else quaternion_to_matrix(np.asarray(q[slot:slot + 4]))
            parent_world = parent_world @ local
        head_world = parent_world @ quaternion_to_matrix(np.asarray(q[head_slot:head_slot + 4]))
        forward = head_world @ rest_forward
        vertical = float(forward @ up)
        right = np.cross(up, forward)
        horizontal = float(np.linalg.norm(right))
        if horizontal < 1e-6:
            raise ValueError("Cannot determine heading from a vertical head direction")
        return parent_world, head_world, right / horizontal, float(np.degrees(np.arctan2(vertical, horizontal)))

    source = next((clip for clip in review["clips"] if clip["id"] == reference), None)
    if source is None:
        raise ValueError(f"Unknown reference clip: {reference}")
    fps = review["fps"]
    pitch = [
        head_axes(frame)[-1] for i, frame in enumerate(source["frames"])
        if start <= i / fps <= end
    ]
    if not pitch:
        raise ValueError("No frames in the neutral reference interval")
    before = float(np.median(pitch))
    correction = before - neutral_pitch
    for clip in review["clips"]:
        previous = None
        for frame in clip["frames"]:
            parent_world, head_world, right, angle = head_axes(frame)
            if abs(angle - correction) >= 90:
                raise ValueError(f"Calibration would reverse the heading of {clip['id']}")
            calibrated = axis_rotation(right, np.radians(correction)) @ head_world
            q = matrix_to_quaternion(parent_world.T @ calibrated)
            if previous is not None and q @ previous < 0:
                q = -q
            previous = q
            frame["q"][head_slot:head_slot + 4] = q.tolist()

    return {
        "reference": reference,
        "reference_seconds": [start, end],
        "reference_samples": len(pitch),
        "before_pitch_deg": before,
        "target_pitch_deg": neutral_pitch,
        "pitch_delta_deg": -correction,
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--reference", required=True)
    parser.add_argument("--start", type=float, required=True)
    parser.add_argument("--end", type=float, required=True)
    parser.add_argument("--neutral-pitch", type=float, required=True)
    parser.add_argument("--rig", type=Path, default=PIPELINE / "config" / "fuxuan_rig.json")
    args = parser.parse_args()
    if args.input.resolve() == args.output.resolve():
        parser.error("Output must differ from input")
    if not (np.isfinite([args.start, args.end, args.neutral_pitch]).all()
            and 0 <= args.start <= args.end and abs(args.neutral_pitch) < 90):
        parser.error("Expected a valid interval in seconds and a neutral pitch within (-90, 90)")
    review = json.loads(args.input.read_text(encoding="utf-8-sig"))
    report = calibrate(review, load_rig(args.rig), args.reference, args.start, args.end, args.neutral_pitch)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(review, allow_nan=False), encoding="utf-8")
    print(json.dumps(report, indent=2, allow_nan=False))


if __name__ == "__main__":
    main()

"""Build the M4.2 60 Hz native search database from the pinned M4.1 sources."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import struct

import numpy as np

from bvh import quaternion_to_matrix
from clean import process_clip, standing_reference
from fetch_samples import checked_source, source_path
from retarget import Retargeter
from rig import load_rig

ROOT = Path(__file__).resolve().parents[1]
FPS = 60
HORIZONS = (12, 24, 36)
TRAJECTORY_DIM = 12
DIMENSIONS = 28
KINDS = {"idle": 1, "walk": 2, "left": 4, "right": 8, "start": 16, "stop": 32}


def local_xz(points: np.ndarray, headings: np.ndarray) -> np.ndarray:
    c, s = np.cos(headings), np.sin(headings)
    return np.stack((points[..., 0] * c - points[..., 1] * s,
                     points[..., 0] * s + points[..., 1] * c), axis=-1)


def future_features(root: np.ndarray, yaw: np.ndarray) -> np.ndarray:
    """Future local X/Z and facing relative to this frame, within this take."""
    row = np.arange(len(root))
    fields = []
    for horizon in HORIZONS:
        future = np.minimum(row + horizon, len(row) - 1)
        facing = yaw[future] - yaw
        fields.append(np.column_stack((local_xz(root[future] - root, yaw),
                                       np.sin(facing), np.cos(facing))))
    return np.concatenate(fields, axis=1)


def rotation_velocity(q: np.ndarray) -> np.ndarray:
    a, b = q[:-1], q[1:]
    # q_next * conjugate(q_current), shortest arc, expressed in parent space.
    v = a[..., 3:] * b[..., :3] - b[..., 3:] * a[..., :3] - np.cross(b[..., :3], a[..., :3])
    w = np.sum(a * b, axis=2, keepdims=True)
    sign = np.where(w < 0, -1., 1.)
    length = np.linalg.norm(v, axis=2, keepdims=True)
    velocity = v * sign * (2 * np.arctan2(length, np.abs(w)) / np.maximum(length, 1e-8)) * FPS
    return np.concatenate((velocity, np.zeros_like(velocity[:1])))


def transition(walk: dict, idle: dict, phase: int, start: bool, turn_degrees: float = 0.) -> dict:
    """Derive slow starts/stops from captured steps with a planted idle endpoint."""
    q = walk["local_quaternions"]
    hips = walk["hips_position"]
    roots = walk["root_translation"][:, [0, 2]]
    contacts = np.column_stack((walk["left_foot_contact"], walk["right_foot_contact"]))
    reference = idle["local_quaternions"][0]
    idle_hips = idle["hips_position"][0]
    count, lead = 47, 16
    t = np.linspace(0, 1, count)
    time = t * t if start else 1 - (1 - t) ** 2
    # Use a single lead step at each endpoint, preserving the incoming phase.
    offset = time * (count - 1) * .5
    index = phase + np.floor(offset).astype(int)
    alpha = offset - np.floor(offset)
    u = alpha[:, None, None]
    qa, qb = q[index], q[index + 1]
    qb = np.where(np.sum(qa * qb, axis=2, keepdims=True) < 0, -qb, qb)
    moving = qa * (1 - u) + qb * u
    reference = np.where(np.sum(moving * reference, axis=2, keepdims=True) < 0, -reference, reference)
    shape = np.minimum(1, (t if start else 1 - t) * 2.2)
    mix = (shape * shape * (3 - 2 * shape))[:, None, None]
    rotations = moving * mix + (1 - mix) * reference
    rotations /= np.linalg.norm(rotations, axis=2, keepdims=True)
    hip = hips[index] * (1 - alpha[:, None]) + hips[index + 1] * alpha[:, None]
    hip = hip * mix[:, 0, :] + idle_hips * (1 - mix[:, 0, :])
    planted = contacts[index].copy()
    planted[shape < .28] = True
    path = roots[index] * (1 - alpha[:, None]) + roots[index + 1] * alpha[:, None]
    path -= path[0]
    if start:
        edge = (np.repeat(rotations[:1], lead, axis=0), np.repeat(hip[:1], lead, axis=0),
                np.zeros((lead, 2)), np.ones((lead, 2), dtype=bool))
        rotations, hip, path, planted = (np.concatenate((pad, x)) for pad, x in zip(edge, (rotations, hip, path, planted)))
    else:
        edge = (np.repeat(rotations[-1:], lead, axis=0), np.repeat(hip[-1:], lead, axis=0),
                np.repeat(path[-1:], lead, axis=0), np.ones((lead, 2), dtype=bool))
        rotations, hip, path, planted = (np.concatenate((x, pad)) for pad, x in zip(edge, (rotations, hip, path, planted)))
    yaw = np.zeros(len(path))
    if start and turn_degrees:
        turn = t * t * (3 - 2 * t)
        yaw[lead:] = np.radians(turn_degrees) * turn
        rotated_steps = local_xz(np.diff(path, axis=0), -yaw[1:])
        path[1:] = np.cumsum(rotated_steps, axis=0)
    root = np.column_stack((path[:, 0], np.zeros(len(path)), path[:, 1]))
    return dict(local_quaternions=rotations, hips_position=hip, root_translation=root,
                root_yaw=yaw, left_foot_contact=planted[:, 0], right_foot_contact=planted[:, 1])


def quantities(solver: Retargeter, clip: dict) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    quats, hips = clip["local_quaternions"], clip["hips_position"]
    path, yaw = clip["root_translation"][:, [0, 2]], clip["root_yaw"]
    local_feet = []
    slots = tuple(solver.human_index.values())
    feet = [solver.human_index[side + "Foot"] for side in ("Left", "Right")]
    buffer = np.zeros((len(solver.rig.bones), 3, 3))
    for q, h in zip(quats, hips):
        for slot, rotation in zip(slots, q):
            buffer[slot] = quaternion_to_matrix(rotation)
        positions, _ = solver.world(buffer, h)
        local_feet.append(positions[feet].reshape(-1))
    foot = np.asarray(local_feet)
    foot_velocity = np.gradient(foot, axis=0) * FPS
    contacts = np.column_stack((clip["left_foot_contact"], clip["right_foot_contact"]))
    features = np.column_stack((future_features(path, yaw), foot, foot_velocity, hips[:, 1],
                                np.gradient(hips[:, 1]) * FPS, contacts))
    if features.shape[1] != DIMENSIONS:
        raise ValueError("Feature layout changed")
    forward_speed = local_xz(np.diff(path, axis=0) * FPS, yaw[:-1])
    motion = np.column_stack((forward_speed, np.diff(yaw) * FPS))
    motion = np.vstack((motion, np.zeros((1, 3))))
    return features, motion, contacts


def make_index(features: np.ndarray, kinds: np.ndarray) -> np.ndarray:
    nodes: list[tuple[int, int, int, int, int]] = []

    def split(indices: np.ndarray) -> tuple[int, int]:
        if not len(indices):
            return -1, 0
        axis = int(np.argmax(np.ptp(features[indices], axis=0)))
        ordered = indices[np.argsort(features[indices, axis], kind="stable")]
        middle = len(ordered) // 2
        here, frame = len(nodes), int(ordered[middle])
        nodes.append((-1, -1, -1, -1, -1))
        left, lm = split(ordered[:middle])
        right, rm = split(ordered[middle + 1:])
        mask = int(kinds[frame]) | lm | rm
        nodes[here] = frame, left, right, axis, mask
        return here, mask

    split(np.arange(len(features)))
    return np.asarray(nodes, dtype="<i4")


def native_bytes(names, mean, inv, successors, kinds, contacts, features, quats, hips, motion, nodes) -> bytes:
    output = bytearray(struct.pack("<4s5i", b"M42D", 1, FPS, len(quats), len(names), DIMENSIONS))
    for name in names:
        encoded = name.encode("ascii")
        output.extend(struct.pack("<H", len(encoded)))
        output.extend(encoded)
    for array, dtype in ((mean, "<f4"), (inv, "<f4"), (successors, "<i4"), (kinds, "<i4"),
                         (contacts[:, 0] + 2 * contacts[:, 1], "u1"), (features, "<f4"),
                         (quats, "<f4"), (hips, "<f4"), (motion, "<f4"), (nodes, "<i4")):
        output.extend(np.asarray(array, dtype=dtype).tobytes())
    return bytes(output)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dataset-root", type=Path)
    parser.add_argument("--download", action="store_true")
    parser.add_argument("--rig", type=Path, default=ROOT / "config/fuxuan_rig.json")
    parser.add_argument("--out", type=Path, default=ROOT / "processed_npz/m42")
    parser.add_argument("--runtime", type=Path, default=ROOT.parents[1] /
                        "code/desktop_unity/Assets/Resources/M4/MotionMatching.bytes")
    parser.add_argument("--check-runtime", action="store_true",
                        help="Compare the installed runtime artifact with a fresh rebuild without writing files.")
    args = parser.parse_args()
    config = json.loads((ROOT / "config/m42_samples.json").read_text(encoding="utf-8"))
    rig = load_rig(args.rig)
    solver = Retargeter(rig)
    neutral = config["clips"][0]
    stand = checked_source(config, neutral, args.dataset_root, args.download)
    reference = standing_reference(stand, neutral["start"], neutral["end"])
    clips, entries = [], []
    for item in config["clips"]:
        source = checked_source(config, item, args.dataset_root, args.download)
        result = process_clip(item["name"], source, rig, item["start"], item["end"], False,
                              item["kind"], playback_speed=item["speed"], reference=reference)
        if item["kind"] == "idle":
            result["root_translation"][:] = 0
            result["root_yaw"][:] = 0
        entries.append(dict(item, source=source_path(item), derived=False))
        clips.append(result)
        print(item["name"], result["frameCount"], flush=True)

    idle = clips[0]
    for i, (item, clip) in enumerate(zip(config["clips"], clips.copy())):
        if item["kind"] != "walk" or not item.get("transitions"):
            continue
        contact_both = clip["left_foot_contact"] & clip["right_foot_contact"]
        valid = np.flatnonzero(contact_both[:len(contact_both) - 28])
        phases = (int(valid[0]), int(valid[len(valid) // 2])) if len(valid) > 2 else (8, 30)
        directions = (0., float(item.get("startTurn", 0)))
        for j, phase in enumerate(phases):
            for kind in ("start", "stop"):
                offset_yaw = directions[j] if kind == "start" else 0.
                clips.append(transition(clip, idle, phase, kind == "start", offset_yaw))
                entries.append(dict(name=f"{kind}_{i}_{j}", kind=kind, source=item["name"],
                                    derived=True, sourceFrame=phase, startTurn=offset_yaw))
    chunks, starts, flags, next_frames = [], [], [], []
    offset = 0
    for entry, clip in zip(entries, clips):
        features, motion, contacts = quantities(solver, clip)
        count = len(features)
        entry.update(firstFrame=offset, frameCount=count, turnDegrees=round(float(np.degrees(clip["root_yaw"][-1])), 2))
        successors = np.r_[np.arange(offset + 1, offset + count), offset + count - 1]
        if entry["kind"] == "idle":
            successors[-1] = offset
        next_frames.append(successors)
        starts.append(offset)
        flags.append(np.full(count, KINDS[entry["kind"]], dtype=np.int32))
        chunks.append((features, motion, contacts, clip["local_quaternions"], clip["hips_position"]))
        offset += count

    features, motion, contacts, quats, hips = (np.concatenate(group) for group in zip(*chunks))
    successors, kinds = np.concatenate(next_frames), np.concatenate(flags)
    mean = features.mean(axis=0)
    # Protect small idle movements and contact labels against tiny variance.
    minimum = np.array([.04, .04, .15, .15] * 3 + [.06] * 6 + [.12] * 6 + [.04, .12, .40, .40])
    inv = 1 / np.maximum(features.std(axis=0), minimum)
    normalized = ((features - mean) * inv).astype(np.float32)
    nodes = make_index(normalized, kinds)
    names = list(solver.human_index)
    binary = native_bytes(names, mean, inv, successors, kinds, contacts, normalized,
                          quats, hips, motion, nodes)
    runtime_sha = hashlib.sha256(binary).hexdigest()
    if args.check_runtime:
        if not args.runtime.is_file():
            parser.exit(1, f"Missing M4.2 runtime database: {args.runtime}\n")
        installed_sha = hashlib.sha256(args.runtime.read_bytes()).hexdigest()
        if installed_sha != runtime_sha:
            parser.exit(1, f"Stale M4.2 runtime database: {args.runtime}\n"
                        f"Installed SHA-256: {installed_sha}\nRebuilt SHA-256:   {runtime_sha}\n")
        print(f"M4.2 runtime database matches the current rebuild: {runtime_sha}")
        return
    args.runtime.parent.mkdir(parents=True, exist_ok=True)
    args.out.mkdir(parents=True, exist_ok=True)
    args.runtime.write_bytes(binary)
    np.savez_compressed(args.out / "motion_database.npz", fps=FPS, human_names=names, local_quaternions=quats,
                        hips_position=hips, pose_velocity=np.concatenate(
                            [rotation_velocity(clip["local_quaternions"]) for clip in clips]),
                        future_trajectory=features[:, :TRAJECTORY_DIM].reshape(-1, 3, 4),
                        pose_features=features[:, TRAJECTORY_DIM:], foot_contact=contacts,
                        root_motion=motion, clip_starts=starts, feature_mean=mean, feature_inv_std=inv)
    manifest = dict(schema=1, fps=FPS, trajectorySeconds=[.2, .4, .6], dimensions=DIMENSIONS,
                    method="normalized weighted k-d tree", sourceRevision=config["revision"],
                    license=config["license"], repository=config["repository"], captured=len(config["clips"]),
                    derived=len(entries) - len(config["clips"]), totalFrames=offset, bytes=len(binary),
                    runtimeSha256=runtime_sha, clips=entries)
    (args.out / "database_manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"M4.2: {len(clips)} clips, {offset} frames, {len(binary):,} bytes")


if __name__ == "__main__":
    main()

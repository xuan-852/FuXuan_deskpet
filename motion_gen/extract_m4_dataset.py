"""Extract 30 FPS FuXuan-CFM training tensors from M4 MotionMatching.bytes."""
import argparse
import os
import struct
import numpy as np
from schema import CORE_BONES, NUM_BONES, POSE_DIM, COND_DIM, quat_to_rot6d


def load_m4_bytes(path: str):
    with open(path, "rb") as f:
        data = f.read()
    pos = 0
    magic, ver, fps, count, channels, dims = struct.unpack_from("<Iiiiii", data, pos)
    pos += 24
    assert magic == 0x4432344D and ver == 1, f"Unexpected M4 header: {hex(magic)} v{ver}"
    bones = []
    for _ in range(channels):
        sz = struct.unpack_from("<H", data, pos)[0]
        pos += 2
        bones.append(data[pos:pos + sz].decode("ascii"))
        pos += sz
    pos += dims * 4 * 2  # mean, scale
    nxt = np.frombuffer(data, dtype=np.int32, count=count, offset=pos).copy()
    pos += count * 4
    kind = np.frombuffer(data, dtype=np.int32, count=count, offset=pos).copy()
    pos += count * 4
    contacts = np.frombuffer(data, dtype=np.uint8, count=count, offset=pos).copy()
    pos += count
    pos += count * dims * 4  # features
    rots = np.frombuffer(data, dtype=np.float32, count=count * channels * 4, offset=pos).reshape(count, channels, 4).copy()
    pos += count * channels * 16
    hips = np.frombuffer(data, dtype=np.float32, count=count * 3, offset=pos).reshape(count, 3).copy()
    pos += count * 12
    rootm = np.frombuffer(data, dtype=np.float32, count=count * 3, offset=pos).reshape(count, 3).copy()
    return fps, bones, nxt, kind, contacts, rots, hips, rootm


def kind_to_style(kind_val: int) -> np.ndarray:
    style = np.zeros(8, dtype=np.float32)
    # MotionKind bits: Idle=1, Walk=2, Left=4, Right=8, Start=16, Stop=32
    mapping = [(1, 0), (2, 1), (4, 2), (8, 3), (16, 4), (32, 5)]
    for bit, idx in mapping:
        if kind_val & bit:
            style[idx] = 1.0
    if style.sum() > 0:
        style /= style.sum()
    return style


def extract(m4_path: str, out_path: str):
    fps, bones, nxt, kind, contacts, rots, hips, rootm = load_m4_bytes(m4_path)
    bone_indices = [bones.index(b) for b in CORE_BONES]
    core_rots = rots[:, bone_indices, :]  # (N, 21, 4)

    # Stabilize Idle Head/Neck oscillation so the generative model learns a calm natural idle
    idle_mask = (kind == 1)
    for bname in ("Head", "Neck"):
        bi = CORE_BONES.index(bname)
        idle_q = core_rots[idle_mask, bi, :]
        anchor = idle_q[0]
        dots = np.sum(idle_q * anchor, axis=-1, keepdims=True)
        aligned = np.where(dots < 0, -idle_q, idle_q)
        mean_q = aligned.mean(axis=0)
        mean_q /= np.linalg.norm(mean_q) + 1e-8
        # Blend 88% toward calm neutral idle head pose
        blended = 0.12 * aligned + 0.88 * mean_q
        blended /= np.linalg.norm(blended, axis=-1, keepdims=True) + 1e-8
        core_rots[idle_mask, bi, :] = blended

    # Find contiguous 60fps clips and downsample 2x -> 30fps
    stride = max(1, fps // 30)
    poses_list = []
    conds_list = []
    clip_bounds = []

    start = 0
    count = len(nxt)
    while start < count:
        end = start
        while end + 1 < count and nxt[end] == end + 1:
            end += 1
        # Inclusive range [start..end]
        indices = np.arange(start, end + 1, stride)
        if len(indices) >= 24:  # at least HIST_LEN + FUT_LEN
            c_rot6d = quat_to_rot6d(core_rots[indices]).reshape(len(indices), NUM_BONES * 6)
            c_hips = hips[indices]
            c_rootm = rootm[indices]  # (vx, vz, yaw_rate)
            c_l = ((contacts[indices] & 1) != 0).astype(np.float32)[:, None]
            c_r = ((contacts[indices] & 2) != 0).astype(np.float32)[:, None]
            c_pose = np.concatenate([c_rot6d, c_hips, c_rootm, c_l, c_r], axis=-1).astype(np.float32)
            assert c_pose.shape[1] == POSE_DIM

            c_cond = np.zeros((len(indices), COND_DIM), dtype=np.float32)
            c_cond[:, 0] = c_rootm[:, 0]
            c_cond[:, 1] = c_rootm[:, 1]
            c_cond[:, 2] = c_rootm[:, 2]
            c_cond[:, 3] = np.hypot(c_rootm[:, 0], c_rootm[:, 1])
            for i_row, src_idx in enumerate(indices):
                c_cond[i_row, 4:12] = kind_to_style(int(kind[src_idx]))
                c_cond[i_row, 12] = np.clip(c_cond[i_row, 3] / 0.65, 0.15, 1.0)

            clip_start = sum(len(p) for p in poses_list)
            poses_list.append(c_pose)
            conds_list.append(c_cond)
            clip_bounds.append([clip_start, clip_start + len(indices)])
        start = end + 1

    poses = np.concatenate(poses_list, axis=0)
    conds = np.concatenate(conds_list, axis=0)
    clip_bounds = np.asarray(clip_bounds, dtype=np.int32)

    pose_mean = poses.mean(axis=0).astype(np.float32)
    pose_std = np.maximum(poses.std(axis=0), 0.05).astype(np.float32)
    # Keep foot contact channels in raw [0, 1] scale
    pose_mean[-2:] = 0.0
    pose_std[-2:] = 1.0

    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    np.savez_compressed(
        out_path,
        poses=poses,
        conds=conds,
        clip_bounds=clip_bounds,
        pose_mean=pose_mean,
        pose_std=pose_std,
        fps=np.int32(30),
    )
    print(f"[extract] Saved {out_path}: frames={len(poses)} clips={len(clip_bounds)} pose_dim={POSE_DIM} cond_dim={COND_DIM}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", default="code/desktop_unity/Assets/Resources/M4/MotionMatching.bytes")
    parser.add_argument("--output", default="motion_gen/data/fuxuan_m4.npz")
    args = parser.parse_args()
    extract(args.input, args.output)

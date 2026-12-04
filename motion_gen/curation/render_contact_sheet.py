"""Render blind 2x3 6-frame 3D articulated figure contact sheets from BVH clips.

Zero filename or style text is drawn on the output image so all VLM judges
remain strictly blind to source labels.
"""
from __future__ import annotations

import math
from pathlib import Path
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

REPO_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO_ROOT / "tools" / "motion_pipeline" / "scripts"))

from bvh import Bvh, forward_kinematics  # noqa: E402
from clean import default_source_scale, load_source  # noqa: E402


def _infer_bone_color(name: str) -> tuple[int, int, int]:
    low = name.lower()
    if any(k in low for k in ("left", "_l", ".l", "l_", "lhand", "lfoot", "lleg", "larm")):
        return (92, 214, 255)   # Cyan = Left side
    if any(k in low for k in ("right", "_r", ".r", "r_", "rhand", "rfoot", "rleg", "rarm")):
        return (255, 178, 92)   # Amber = Right side
    return (236, 224, 255)      # Lavender-white = Spine / Head


def _find_joint_idx(bvh: Bvh, keywords: tuple[str, ...]) -> int | None:
    for j in bvh.joints:
        low = j.name.lower()
        if any(k in low for k in keywords) and not j.is_end_site:
            return j.index
    return None


def _compute_initial_yaw(bvh: Bvh, frame_idx: int, scale: float) -> float:
    """Estimate horizontal facing yaw so frame 0 faces camera at a readable 3/4 angle."""
    pose = forward_kinematics(bvh, frame_idx, scale=scale)
    pos = pose.positions
    l_idx = _find_joint_idx(bvh, ("leftupleg", "leftthigh", "lefthip", "leftshoulder", "lhip", "lshoulder"))
    r_idx = _find_joint_idx(bvh, ("rightupleg", "rightthigh", "righthip", "rightshoulder", "rhip", "rshoulder"))
    if l_idx is not None and r_idx is not None:
        lr = pos[r_idx] - pos[l_idx]
        # Horizontal right-to-left vector gives forward via cross(up, right)
        fwd_x = -lr[2]
        fwd_z = lr[0]
        if fwd_x * fwd_x + fwd_z * fwd_z > 1e-6:
            return math.atan2(fwd_x, fwd_z)
    return 0.0


def _rot_y(angle: float) -> np.ndarray:
    c, s = math.cos(angle), math.sin(angle)
    return np.array([[c, 0.0, s], [0.0, 1.0, 0.0], [-s, 0.0, c]], dtype=np.float64)


def _rot_x(angle: float) -> np.ndarray:
    c, s = math.cos(angle), math.sin(angle)
    return np.array([[1.0, 0.0, 0.0], [0.0, c, -s], [0.0, s, c]], dtype=np.float64)


def render_bvh_contact_sheet(
    bvh_path: str | Path,
    out_path: str | Path,
    layout: str,
    start_frame: int | None = None,
    duration_sec: float = 2.5,
    cell_w: int = 320,
    cell_h: int = 320,
    end_frame: int | None = None,
    parsed_source: Bvh | None = None,
    view_angles: tuple[float, ...] | None = None,
) -> dict:
    """Render a 2x3 (6-frame) blind contact sheet PNG and return clip metadata."""
    bvh = parsed_source if parsed_source is not None else load_source(bvh_path)
    scale = default_source_scale(layout)
    fps = max(1.0, bvh.fps)
    total_frames = bvh.frame_count
    win_frames = max(6, min(total_frames - 1, int(round(duration_sec * fps))))

    if start_frame is None:
        # Pick middle window where expressive action is most active
        start_frame = max(0, (total_frames - win_frames) // 2)
    end_frame = min(total_frames - 1, start_frame + win_frames) if end_frame is None else end_frame
    if not 0 <= start_frame < end_frame < total_frames:
        raise ValueError(f"Invalid inclusive source interval: {start_frame}:{end_frame}")
    if view_angles is not None and len(view_angles) != 6:
        raise ValueError("A multi-view sheet requires exactly six view angles")
    sample_indices = np.linspace(start_frame, end_frame, 6).round().astype(int)
    if view_angles is not None:
        sample_indices[:] = (start_frame + end_frame) // 2

    # Align clip so frame 0 faces ~22 deg 3/4 view toward camera (+Z)
    init_yaw = _compute_initial_yaw(bvh, int(sample_indices[0]), scale)
    view_rot = _rot_x(math.radians(-8.0)) @ _rot_y(-init_yaw + math.radians(22.0))

    poses = []
    for fidx in sample_indices:
        fp = forward_kinematics(bvh, int(fidx), scale=scale)
        poses.append(fp.positions)
    all_pts = np.stack(poses, axis=0)  # (6, J, 3)

    # Center horizontally on mean hips/body position, keep floor at min Y of real body joints (skip dummy root/reference at origin)
    def _is_dummy_root(j) -> bool:
        low = j.name.lower()
        return j.parent is None and ("root" in low or "reference" in low or "world" in low) and any(
            bvh.joints[c].name.lower() in ("hips", "pelvis") for c in j.children
        )

    dummy_roots = {j.index for j in bvh.joints if _is_dummy_root(j)}
    body_indices = [j.index for j in bvh.joints if j.index not in dummy_roots] or list(range(bvh.joint_count))
    hips_idx = _find_joint_idx(bvh, ("hips", "pelvis"))
    center_idx = hips_idx if hips_idx is not None else bvh.root_index
    root_xz = np.mean(all_pts[:, center_idx, [0, 2]], axis=0)
    min_y = float(np.min(all_pts[:, body_indices, 1]))
    centered = all_pts.copy()
    centered[:, :, 0] -= root_xz[0]
    centered[:, :, 2] -= root_xz[1]
    centered[:, :, 1] -= min_y

    # Apply camera 3/4 rotation
    if view_angles is None:
        cam_pts = np.einsum("ij,tkj->tki", view_rot, centered)
    else:
        cam_pts = np.stack([points @ (_rot_x(math.radians(-8.0)) @
                                     _rot_y(-init_yaw + math.radians(angle))).T
                            for points, angle in zip(centered, view_angles)])

    # Normalize scale to fit cell cleanly (using only real body joints)
    body_cam = cam_pts[:, body_indices, :]
    span_x = float(np.max(body_cam[:, :, 0]) - np.min(body_cam[:, :, 0]))
    span_y = float(np.max(body_cam[:, :, 1]) - np.min(body_cam[:, :, 1]))
    extent = max(span_x, span_y, 1.2)
    px_per_m = (min(cell_w, cell_h) * 0.74) / extent
    mid_x = 0.5 * (float(np.max(body_cam[:, :, 0])) + float(np.min(body_cam[:, :, 0])))
    mid_y = 0.5 * (float(np.max(body_cam[:, :, 1])) + float(np.min(body_cam[:, :, 1])))

    # Identify head joint for circle marker
    head_idx = _find_joint_idx(bvh, ("head",))

    # Build 2x3 canvas
    img = Image.new("RGB", (cell_w * 3, cell_h * 2), (20, 22, 32))
    draw = ImageDraw.Draw(img)
    font = ImageFont.load_default()

    # Draw subtle cell grid borders
    for c in range(1, 3):
        draw.line([(c * cell_w, 0), (c * cell_w, cell_h * 2)], fill=(42, 46, 64), width=1)
    draw.line([(0, cell_h), (cell_w * 3, cell_h)], fill=(42, 46, 64), width=1)

    for slot, (fidx, pts) in enumerate(zip(sample_indices, cam_pts)):
        row, col = divmod(slot, 3)
        ox = col * cell_w
        oy = row * cell_h
        cx = ox + cell_w * 0.5
        cy = oy + cell_h * 0.54

        def to_px(p: np.ndarray) -> tuple[float, float]:
            return (cx + (p[0] - mid_x) * px_per_m, cy - (p[1] - mid_y) * px_per_m)

        # Draw subtle floor reference ellipse at y=0
        floor_y = cy - (0.0 - mid_y) * px_per_m
        floor_y = min(oy + cell_h - 14, max(oy + 20, floor_y))
        draw.ellipse(
            [cx - 58, floor_y - 9, cx + 58, floor_y + 9],
            outline=(52, 58, 80),
            width=1,
        )

        # Sort segments back-to-front by average Z depth for clean occlusion
        segments = []
        for j in bvh.joints:
            if j.parent is None or j.parent in dummy_roots:
                continue
            p0 = pts[j.parent]
            p1 = pts[j.index]
            if float(np.linalg.norm(p1 - p0)) < 1e-4:
                continue
            depth = 0.5 * (p0[2] + p1[2])
            segments.append((depth, j.name, p0, p1))
        segments.sort(key=lambda s: s[0])

        for _, jname, p0, p1 in segments:
            color = _infer_bone_color(jname)
            width = 5 if any(k in jname.lower() for k in ("spine", "chest", "thigh", "upleg", "upperleg")) else 4
            draw.line([to_px(p0), to_px(p1)], fill=color, width=width)

        # Draw joint dots
        for j in bvh.joints:
            if j.is_end_site or j.index in dummy_roots:
                continue
            x, y = to_px(pts[j.index])
            r = 3
            draw.ellipse([x - r, y - r, x + r, y + r], fill=(245, 245, 255))

        # Draw head sphere for instant silhouette readability
        if head_idx is not None:
            hx, hy = to_px(pts[head_idx])
            hr = max(8, int(0.085 * px_per_m))
            draw.ellipse([hx - hr, hy - hr, hx + hr, hy + hr], fill=(238, 226, 255), outline=(140, 118, 200), width=2)

        # Clean blind timestamp label ONLY (zero filename/style leak)
        t_sec = (int(fidx) - int(start_frame)) / fps
        label = f"t={t_sec:.2f}s" if view_angles is None else f"view={view_angles[slot]:g} deg"
        draw.text((ox + 10, oy + 8), label, fill=(180, 188, 212), font=font)

    out_path = Path(out_path)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    img.save(out_path, format="PNG", optimize=True)
    return {
        "fps": round(fps, 2),
        "total_frames": int(total_frames),
        "start_frame": int(start_frame),
        "end_frame": int(end_frame),
        "duration_sec": round((int(end_frame) - int(start_frame)) / fps, 2),
    }

"""FuXuan-CFM shared skeleton schema, 6D rotation math, and tensor layout."""
import numpy as np

CORE_BONES = [
    "Hips", "Spine", "Chest", "Neck", "Head",
    "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand",
    "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes",
    "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand",
    "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes",
]

NUM_BONES = len(CORE_BONES)  # 21
ROT_DIM = NUM_BONES * 6      # 126
HIPS_DIM = 3                 # Hips local position (x, y, z)
ROOT_VEL_DIM = 3             # Root local vel (vx, vz, yaw_rate_rad_s)
CONTACT_DIM = 2              # Foot contacts (left, right) in [0, 1]
POSE_DIM = ROT_DIM + HIPS_DIM + ROOT_VEL_DIM + CONTACT_DIM  # 134

# Condition schemas:
# - v1: local-trajectory-0.2-0.4-0.6-v1 (12-dim: 3 horizons x [rel_x, rel_z, sin(yaw), cos(yaw)])
# - v2: local-trajectory-daily-v2 (18-dim: v1 + [pelvis_height_ratio, upper_body_activity,
#       arm_openness, head_pitch_bias, head_yaw_bias, poise_grace])
CONDITION_SCHEMA = "local-trajectory-0.2-0.4-0.6-v1"
COND_DIM = 12
CONDITION_SCHEMA_V2 = "local-trajectory-daily-v2"
DAILY_COND_DIM = 6
COND_DIM_V2 = COND_DIM + DAILY_COND_DIM  # 18
CONDITION_DIMS = {
    CONDITION_SCHEMA: COND_DIM,
    CONDITION_SCHEMA_V2: COND_DIM_V2,
}
DEFAULT_DAILY_COND = np.array([1.0, 0.15, 0.35, 0.0, 0.0, 0.5], dtype=np.float32)

_UPPER_ACTIVITY_BONES = [
    CORE_BONES.index(b) for b in (
        "Chest", "Neck", "Head",
        "LeftUpperArm", "LeftLowerArm", "RightUpperArm", "RightLowerArm",
    )
]
_ARM_OPEN_BONES = [
    CORE_BONES.index(b) for b in (
        "LeftUpperArm", "LeftLowerArm", "RightUpperArm", "RightLowerArm",
    )
]
_HEAD_BONE = CORE_BONES.index("Head")

TARGET_FPS = 30
HIST_LEN = 8   # ~0.267s history window
FUT_LEN = 16   # ~0.533s generated ActionChunk
EXEC_LEN = 8   # ~0.267s committed receding horizon


def quat_to_rot6d(q: np.ndarray) -> np.ndarray:
    """Convert Unity quaternions (..., 4) [x, y, z, w] to continuous 6D rotation (..., 6)."""
    q = np.asarray(q, dtype=np.float32)
    norm = np.linalg.norm(q, axis=-1, keepdims=True)
    q = q / np.maximum(norm, 1e-8)
    x, y, z, w = q[..., 0], q[..., 1], q[..., 2], q[..., 3]
    r00 = 1.0 - 2.0 * (y * y + z * z)
    r10 = 2.0 * (x * y + z * w)
    r20 = 2.0 * (x * z - y * w)
    r01 = 2.0 * (x * y - z * w)
    r11 = 1.0 - 2.0 * (x * x + z * z)
    r21 = 2.0 * (y * z + x * w)
    return np.stack([r00, r10, r20, r01, r11, r21], axis=-1).astype(np.float32)


def rot6d_to_matrix(r6: np.ndarray) -> np.ndarray:
    """Gram-Schmidt orthogonalization from (..., 6) to (..., 3, 3) rotation matrix."""
    a1 = r6[..., 0:3]
    a2 = r6[..., 3:6]
    b1 = a1 / np.maximum(np.linalg.norm(a1, axis=-1, keepdims=True), 1e-8)
    dot = np.sum(b1 * a2, axis=-1, keepdims=True)
    b2 = a2 - dot * b1
    b2 = b2 / np.maximum(np.linalg.norm(b2, axis=-1, keepdims=True), 1e-8)
    b3 = np.cross(b1, b2)
    return np.stack([b1, b2, b3], axis=-1)


def compute_daily_condition_features(
    poses_raw: np.ndarray,
    standing_hips_y: float,
    poise_grace: float = 0.0,
    horizon: int = FUT_LEN,
) -> np.ndarray:
    """
    Compute 6 physically observable daily-motion condition features per frame:
      [pelvis_height_ratio, upper_body_activity, arm_openness,
       head_pitch_bias, head_yaw_bias, poise_grace]
    All quantities are derived deterministically from 134-dim raw poses over
    the future window [i, min(N, i + horizon)).
    """
    n = len(poses_raw)
    if n == 0:
        return np.zeros((0, DAILY_COND_DIM), dtype=np.float32)

    rot6 = poses_raw[:, :ROT_DIM].reshape(n, NUM_BONES, 6)
    mats = rot6d_to_matrix(rot6)  # (N, 21, 3, 3)

    # 1) Pelvis height ratio relative to standing hip height (1.0 standing, ~0.25-0.55 seated)
    hips_ratio = np.clip(1.0 + (poses_raw[:, ROT_DIM + 1] - float(standing_hips_y)) / 0.50, 0.0, 1.2)

    # 2) Upper-body angular velocity (rad/s) across chest/neck/head/arms
    upper_mats = mats[:, _UPPER_ACTIVITY_BONES]  # (N, 7, 3, 3)
    ang_speed = np.zeros(n, dtype=np.float32)
    if n > 1:
        rel = np.einsum("njab,njcb->njac", upper_mats[1:], upper_mats[:-1])
        tr = np.clip((rel[..., 0, 0] + rel[..., 1, 1] + rel[..., 2, 2] - 1.0) * 0.5, -1.0, 1.0)
        ang = np.arccos(tr) * float(TARGET_FPS)  # rad/s
        rms = np.sqrt(np.mean(ang * ang, axis=-1))
        ang_speed[1:] = np.clip(rms / 2.5, 0.0, 1.0)
        ang_speed[0] = ang_speed[1]

    # 3) Arm openness: upper-arm lift away from down-at-sides (~2.95 rad) + forearm expressiveness
    u_mats = mats[:, [_ARM_OPEN_BONES[0], _ARM_OPEN_BONES[2]]]  # (N, 2, 3, 3)
    u_tr = np.clip((u_mats[..., 0, 0] + u_mats[..., 1, 1] + u_mats[..., 2, 2] - 1.0) * 0.5, -1.0, 1.0)
    upper_ang = np.mean(np.arccos(u_tr), axis=-1)
    arm_open = np.clip((3.0 - upper_ang) / 1.2, 0.0, 1.0)

    # 4) Head local pitch & yaw bias (normalized to [-1, 1] over realistic ±1.0 / ±1.2 rad range)
    head_m = mats[:, _HEAD_BONE]
    head_pitch = np.clip(np.arctan2(head_m[:, 2, 1], head_m[:, 1, 1]) / 1.0, -1.0, 1.0)
    head_yaw = np.clip(np.arctan2(head_m[:, 0, 2], head_m[:, 2, 2]) / 1.2, -1.0, 1.0)

    # Future-window box averages using prefix sums (O(N))
    stacked = np.column_stack((hips_ratio, ang_speed, arm_open, head_pitch, head_yaw)).astype(np.float64)
    csum = np.vstack((np.zeros((1, 5), dtype=np.float64), np.cumsum(stacked, axis=0)))
    idx = np.arange(n)
    end = np.minimum(idx + max(1, int(horizon)), n)
    counts = (end - idx)[:, None].astype(np.float64)
    avg5 = ((csum[end] - csum[idx]) / counts).astype(np.float32)

    poise_col = np.full((n, 1), float(np.clip(poise_grace, 0.0, 1.0)), dtype=np.float32)
    return np.hstack((avg5, poise_col)).astype(np.float32)

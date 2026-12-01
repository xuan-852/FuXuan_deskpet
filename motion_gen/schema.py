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

# Condition vector: [vx, vz, yaw_rate, speed] + 8-dim style/mood + 1-dim energy = 13
STYLE_NAMES = [
    "idle", "walk", "turn_left", "turn_right",
    "start", "stop", "expressive", "calm",
]
COND_DIM = 4 + len(STYLE_NAMES) + 1  # 13

TARGET_FPS = 30
HIST_LEN = 8   # ~0.267s history window
FUT_LEN = 16   # ~0.533s generated ActionChunk


def quat_to_rot6d(q: np.ndarray) -> np.ndarray:
    """Convert Unity quaternions (..., 4) [x, y, z, w] to continuous 6D rotation (..., 6)."""
    q = np.asarray(q, dtype=np.float32)
    norm = np.linalg.norm(q, axis=-1, keepdims=True)
    q = q / np.maximum(norm, 1e-8)
    x, y, z, w = q[..., 0], q[..., 1], q[..., 2], q[..., 3]
    # First two columns of 3x3 rotation matrix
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

"""FXP1 v1 fixed-size double-buffered SharedMemory pose protocol (Windows QPC)."""
import ctypes
from hashlib import sha256
import mmap
import os
import struct
from typing import Sequence

MAGIC = 0x31505846  # ASCII "FXP1" in little-endian
PROTOCOL_VERSION = 1
HEADER_BYTES = 64
SLOT_BYTES = 416
SLOT_COUNT = 2
TOTAL_BYTES = HEADER_BYTES + SLOT_COUNT * SLOT_BYTES  # 896 bytes (< 1 OS page)
MAX_JOINTS = 72
CANONICAL_JOINT_COUNT = 69

# Header flags
HDR_FLAG_READY = 1 << 0
HDR_FLAG_STOPPED_CLEANLY = 1 << 1
HDR_FLAG_FEET_ONLY = 1 << 2

# Slot status flags
SLOT_FLAG_VALID = 1 << 0
SLOT_FLAG_QP_OK = 1 << 1
SLOT_FLAG_FALLEN = 1 << 2
SLOT_FLAG_FEET_ONLY = 1 << 3
SLOT_FLAG_SAFETY_OK = 1 << 4
SLOT_FLAG_EOF = 1 << 5

# Canonical 69 MuJoCo hinge joint names (23 x 3-DOF humanoid joints, exact rig.qid order)
CANONICAL_JOINT_NAMES = tuple(
    f"{joint}_{axis}"
    for joint in (
        "L_Hip", "L_Knee", "L_Ankle", "L_Toe",
        "R_Hip", "R_Knee", "R_Ankle", "R_Toe",
        "Torso", "Spine", "Chest", "Neck", "Head",
        "L_Thorax", "L_Shoulder", "L_Elbow", "L_Wrist", "L_Hand",
        "R_Thorax", "R_Shoulder", "R_Elbow", "R_Wrist", "R_Hand",
    )
    for axis in ("x", "y", "z")
)
assert len(CANONICAL_JOINT_NAMES) == CANONICAL_JOINT_COUNT


def compute_schema_hash(joint_names: Sequence[str] = CANONICAL_JOINT_NAMES) -> int:
    digest = sha256(",".join(joint_names).encode("utf-8")).digest()
    return int.from_bytes(digest[:8], "little", signed=False)


SCHEMA_HASH = compute_schema_hash(CANONICAL_JOINT_NAMES)

# Header layout (64 bytes):
# <IHHIIiIQQqQII
#  0: magic (u32)
#  4: version (u16)
#  6: header_bytes (u16)
#  8: slot_bytes (u32)
# 12: joint_count (u32)
# 16: active_slot (i32)
# 20: publisher_pid (u32)
# 24: publish_seq (u64)
# 32: control_epoch (u64)
# 40: qpc_freq_hz (i64)
# 48: schema_hash (u64)
# 56: header_flags (u32)
# 60: reserved (u32)
HEADER_STRUCT = struct.Struct("<IHHIIiIQQqQII")
assert HEADER_STRUCT.size == HEADER_BYTES

# Slot payload layout between seq_begin (offset 0..8) and seq_end (offset 400..408):
# 8..400 = 392 bytes:
#   frame_seq (Q, 8)
#   control_epoch (Q, 8)
#   sim_time_s (d, 8)
#   publish_qpc (q, 8)
#   physics_step (I, 4)
#   policy_step (I, 4)
#   status_flags (I, 4)
#   joint_count (I, 4)
#   root_pos (3f, 12)
#   root_quat (4f, 16)
#   com_pos (3f, 12)
#   contact_loads_n (3f, 12)
#   joint_qpos (72f, 288)
#   pad0 (I, 4)
SLOT_PAYLOAD_STRUCT = struct.Struct("<QQdqIIII3f4f3f3f72fI")
assert SLOT_PAYLOAD_STRUCT.size == 392
U64_STRUCT = struct.Struct("<Q")
I32_STRUCT = struct.Struct("<i")
U32_STRUCT = struct.Struct("<I")
assert 8 + SLOT_PAYLOAD_STRUCT.size + 8 + 8 == SLOT_BYTES


# Windows QueryPerformanceCounter (identical clock domain to C# Stopwatch.GetTimestamp)
if os.name == "nt":
    _kernel32 = ctypes.windll.kernel32
    _qpc_fn = _kernel32.QueryPerformanceCounter
    _qpf_fn = _kernel32.QueryPerformanceFrequency
    _qpc_fn.argtypes = [ctypes.POINTER(ctypes.c_int64)]
    _qpf_fn.argtypes = [ctypes.POINTER(ctypes.c_int64)]

    def qpc_frequency() -> int:
        val = ctypes.c_int64()
        if not _qpf_fn(ctypes.byref(val)):
            raise OSError("QueryPerformanceFrequency failed")
        return int(val.value)

    def qpc_now() -> int:
        val = ctypes.c_int64()
        if not _qpc_fn(ctypes.byref(val)):
            raise OSError("QueryPerformanceCounter failed")
        return int(val.value)
else:
    import time

    def qpc_frequency() -> int:
        return 1_000_000_000

    def qpc_now() -> int:
        return time.perf_counter_ns()


def slot_offset(slot_index: int) -> int:
    return HEADER_BYTES + slot_index * SLOT_BYTES


class SharedMemoryPoseWriter:
    """Single-producer lock-free two-slot SharedMemory pose publisher."""

    def __init__(self, map_name: str, control_epoch: int = 1, joint_count: int = CANONICAL_JOINT_COUNT,
                 feet_only: bool = False):
        if joint_count > MAX_JOINTS:
            raise ValueError(f"joint_count {joint_count} exceeds MAX_JOINTS {MAX_JOINTS}")
        self.map_name = map_name
        self.control_epoch = int(control_epoch)
        self.joint_count = int(joint_count)
        self.qpc_freq = qpc_frequency()
        self.active_slot = -1
        self.seq = 0
        self.header_flags = HDR_FLAG_READY | (HDR_FLAG_FEET_ONLY if feet_only else 0)
        self._buf = mmap.mmap(-1, TOTAL_BYTES, tagname=map_name, access=mmap.ACCESS_WRITE)
        self._buf.seek(0)
        self._buf.write(b"\x00" * TOTAL_BYTES)
        self._write_header()
        self._joints_pad = [0.0] * MAX_JOINTS

    def _write_header(self):
        HEADER_STRUCT.pack_into(
            self._buf, 0,
            MAGIC, PROTOCOL_VERSION, HEADER_BYTES, SLOT_BYTES,
            self.joint_count, self.active_slot, os.getpid(),
            self.seq, self.control_epoch, self.qpc_freq,
            SCHEMA_HASH, self.header_flags, 0,
        )

    def set_control_epoch(self, new_epoch: int):
        self.control_epoch = int(new_epoch)
        U64_STRUCT.pack_into(self._buf, 32, self.control_epoch)

    def publish(
        self,
        sim_time_s: float,
        physics_step: int,
        policy_step: int,
        status_flags: int,
        root_pos: Sequence[float],
        root_quat: Sequence[float],
        com_pos: Sequence[float],
        contact_loads_n: Sequence[float],
        joint_qpos: Sequence[float],
        publish_qpc: int | None = None,
    ) -> tuple[int, int]:
        """Publish one pose frame into the back slot and atomically flip active_slot."""
        next_slot = 0 if self.active_slot != 0 else 1
        next_seq = self.seq + 1
        off = slot_offset(next_slot)
        qpc_tick = qpc_now() if publish_qpc is None else int(publish_qpc)

        joints = self._joints_pad
        n = self.joint_count
        for i in range(n):
            joints[i] = float(joint_qpos[i])
        for i in range(n, MAX_JOINTS):
            joints[i] = 0.0

        # 1) Mark back slot in-progress (seq_begin = 0)
        U64_STRUCT.pack_into(self._buf, off, 0)

        # 2) Write fixed payload
        SLOT_PAYLOAD_STRUCT.pack_into(
            self._buf, off + 8,
            next_seq,
            self.control_epoch,
            float(sim_time_s),
            qpc_tick,
            int(physics_step),
            int(policy_step),
            int(status_flags),
            n,
            float(root_pos[0]), float(root_pos[1]), float(root_pos[2]),
            float(root_quat[0]), float(root_quat[1]), float(root_quat[2]), float(root_quat[3]),
            float(com_pos[0]), float(com_pos[1]), float(com_pos[2]),
            float(contact_loads_n[0]), float(contact_loads_n[1]), float(contact_loads_n[2]),
            *joints,
            0,
        )

        # 3) Seal trailing guard then leading guard
        U64_STRUCT.pack_into(self._buf, off + 400, next_seq)
        U64_STRUCT.pack_into(self._buf, off, next_seq)

        # 4) Update header publish_seq & epoch, then flip active_slot last
        U64_STRUCT.pack_into(self._buf, 24, next_seq)
        U64_STRUCT.pack_into(self._buf, 32, self.control_epoch)
        I32_STRUCT.pack_into(self._buf, 16, next_slot)

        self.active_slot = next_slot
        self.seq = next_seq
        return next_seq, qpc_tick

    def mark_clean_stop(self):
        self.header_flags |= HDR_FLAG_STOPPED_CLEANLY
        U32_STRUCT.pack_into(self._buf, 56, self.header_flags)

    def close(self):
        if self._buf is not None:
            self._buf.close()
            self._buf = None

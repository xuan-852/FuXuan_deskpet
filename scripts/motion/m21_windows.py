"""Windows x64 stdio runtime. Run with the sibling bundled python.exe -ISBu.

The install defines all input paths. No request, environment value or
command-line argument can select a different model, program or import root.
"""
import ctypes
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import sys


HERE = Path(__file__).absolute().parent


def reject_link(path, entry):
    if getattr(entry, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT or stat.S_ISLNK(entry.st_mode):
        raise ValueError(f"Reparse point in worker paths: {path.name}")


def check_entry(path, directory):
    entry = path.lstat()
    reject_link(path, entry)
    if not (stat.S_ISDIR if directory else stat.S_ISREG)(entry.st_mode):
        raise ValueError(f"Wrong worker path type: {path.name}")


def paths():
    root = HERE.parent
    if (HERE.name != "worker" or root.name != "Motion"
            or not re.fullmatch(r"[a-zA-Z]:", root.drive)
            or Path(sys.executable) != root / "python/python.exe"):
        raise ValueError("Expected the installed local motion runtime")
    for part in (*reversed(HERE.parents), HERE, root / "python"):
        check_entry(part, True)
    check_entry(Path(sys.executable), False)
    bundle, sample, deps = root / "bundle", root / "sample", root / "deps"
    for directory in (bundle, sample, deps):
        check_entry(directory, True)
    for marker in (".m17_sample_free", "stance.json", "LICENSE.txt"):
        check_entry(sample / marker, False)
    return bundle, sample, deps


def check_bundle(bundle):
    # Reject even dangling junctions and restrict src to pinned modules.
    for name in ("linux", "lib"):
        if os.path.lexists(bundle / name):
            raise ValueError(f"Windows worker cannot load a bundle containing {name}")
    check_entry(bundle / "MANIFEST.json", False)
    pins = json.loads((HERE / "pins.json").read_text(encoding="utf-8"))
    for key in pins:
        file = Path(key)
        if file.drive or file.root or ".." in file.parts:
            raise ValueError("Invalid pinned filename")
        for directory in reversed(file.parents):
            check_entry(bundle / directory, True)
        check_entry(bundle / file, False)
    if any("src/" + file.name not in pins for file in (bundle / "src").iterdir()):
        raise ValueError("Unpinned Python source in bundle")


def check_deps(deps):
    # Wheel integrity is checked at install time using --require-hashes.
    # Refuse mixed targets, stale versions or redirected import paths.
    pending = [deps]
    while pending:
        with os.scandir(pending.pop()) as entries:
            for entry in entries:
                info = entry.stat(follow_symlinks=False)
                reject_link(entry, info)
                if stat.S_ISDIR(info.st_mode):
                    pending.append(entry.path)
    lock = (HERE / "m21_windows_requirements.txt").read_text(encoding="ascii")
    expected = set()
    for name, version in re.findall(r"^([\w.-]+)==([\w.]+) ", lock, re.M):
        dist = re.sub("[-_.]+", "_", name).lower()
        expected.add(f"{dist}-{version}.dist-info")
    actual = {item.name.lower() for item in deps.glob("*.dist-info")}
    if not expected or actual != expected:
        raise ValueError(f"Windows dependency mismatch: {sorted(actual ^ expected)}")
    for mod in ("numpy", "scipy", "mujoco", "onnxruntime"):
        check_entry(deps / mod / "__init__.py", False)


class Counters(ctypes.Structure):
    _fields_ = [
        ("size", ctypes.c_uint32), ("faults", ctypes.c_uint32),
        ("peak", ctypes.c_size_t), ("working_set", ctypes.c_size_t),
        ("other", ctypes.c_size_t * 6),
    ]


def windows_graph(repo):
    """Use the pinned SOMA graph and quiesce CPU workers between requests.

    Mirrors generate47.graph's input checks and inference settings. Keep
    its immutable source and model digest in the bundle unchanged.
    """
    from generate47 import JOINTS, SHA256
    import onnxruntime as ort

    model = repo / "motionbricks/assets/onnx/soma/mmm_v6_soma_fp32.onnx"
    with model.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != SHA256:
            raise ValueError("Missing or unverified SOMA FP32 ONNX")
    config = json.loads(model.with_name("soma_n1.json").read_text(encoding="utf-8"))
    if tuple(config["joint_names"]) != JOINTS:
        raise ValueError("Wrong joint order")
    options = ort.SessionOptions()
    options.intra_op_num_threads = 4
    options.inter_op_num_threads = 1
    options.enable_mem_pattern = False
    # Allow parallelism inside Run, then sleep while the Player consumes
    # the predicted trajectory. Do not change machine-wide power settings.
    options.add_session_config_entry("session.force_spinning_stop", "1")
    ort.set_seed(421)
    return ort.InferenceSession(str(model), options, providers=["CPUExecutionProvider"])


def windows_memory():
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    current = ctypes.c_void_p(-1)  # GetCurrentProcess pseudo-handle
    # A hidden child can be throttled as a background application. Request
    # normal execution speed for this process only. No priority/affinity change.
    set_info = kernel.SetProcessInformation
    set_info.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p, ctypes.c_uint32]
    set_info.restype = ctypes.c_int
    power = (ctypes.c_uint32 * 3)(1, 1, 0)  # version, control mask, state mask
    if not set_info(current, 4, ctypes.byref(power), ctypes.sizeof(power)):
        raise ctypes.WinError(ctypes.get_last_error())

    query = kernel.K32GetProcessMemoryInfo
    query.argtypes = [ctypes.c_void_p, ctypes.POINTER(Counters), ctypes.c_uint32]
    query.restype = ctypes.c_int

    def memory():
        result = Counters()
        result.size = ctypes.sizeof(result)
        if not query(current, ctypes.byref(result), result.size):
            raise ctypes.WinError(ctypes.get_last_error())
        return dict(peakKiB=result.peak // 1024, rssKiB=result.working_set // 1024)

    return memory


def main():
    if len(sys.argv) != 1:
        raise ValueError("No command-line settings accepted")
    if (sys.platform != "win32" or ctypes.sizeof(ctypes.c_void_p) != 8
            or sys.version_info[:2] != (3, 13) or not sys.flags.isolated
            or not sys.flags.no_site or not sys.dont_write_bytecode):
        raise RuntimeError("Expected Windows x64 Python 3.13 -ISBu")
    bundle, sample, deps = paths()
    check_bundle(bundle)
    check_deps(deps)
    sys.modules["m21_windows"] = sys.modules[__name__]
    sys.path.insert(0, str(HERE))
    sys.path.append(str(deps))
    import worker

    worker.main(bundle, sample)


if __name__ == "__main__":
    main()

"""Poll an isolated daily launch on a private, never-switched Windows desktop.

Usage: python -B scripts/daily/check_startup.py BUILD_DIR EMPTY_TEST_ACCOUNT
Both paths must be absolute. Supply only an empty .test_mode in the account.
Reports sampled HWND metadata. The Player's timed review writes its own layer.
"""

import ctypes as C
from ctypes import wintypes as W
import json
import os
from pathlib import Path
import stat
import struct
import subprocess
import sys
import time
import uuid


ROOT = Path(r"E:\FuXuanLab\scratch\20261221-r30")
COURTYARD_ROOT = Path(r"E:\FuXuanLab\scratch\20261222-courtyard")
LOOKS_ROOT = Path(r"E:\FuXuanLab\scratch\20261222-looks-r32")
THRESHOLD_ROOT = Path(r"E:\FuXuanLab\scratch\20261222-threshold-r35")
REVERIE_ROOT = Path(r"E:\FuXuanLab\scratch\20261222-reverie-r37")
BALANCE_ROOT = Path(r"E:\FuXuanLab\scratch\20261222-balance-r38")
NIGHT_ROOT = Path(r"E:\FuXuanLab\scratch\20261223-workshop-night")
H = W.HANDLE


class Startup(C.Structure):
    # Python's subprocess.STARTUPINFO does not forward lpDesktop.
    _fields_ = [("cb", W.DWORD), ("reserved", H), ("desktop", W.LPWSTR), ("title", H),
                ("geometry", W.DWORD * 7), ("flags", W.DWORD), ("show", W.WORD),
                ("extra", W.WORD), ("handles", H * 4)]


class Process(C.Structure):
    _fields_ = [("process", H), ("thread", H), ("pid", W.DWORD), ("tid", W.DWORD)]


def check(build, account, *, courtyard=False, seconds=10, seed=6149, quad=False, study=False, poll=None,
          threshold=None, quiet_wings=False, experiment=None):
    exe = build / "FuXuan.exe"
    player = build / "DesktopPet.exe"
    marker = account / ".test_mode"
    if quad and not courtyard:
        raise ValueError("The comparison requires a private courtyard")
    if study and (not courtyard or quad):
        raise ValueError("Study requires an isolated, single room")
    root = LOOKS_ROOT if quad else COURTYARD_ROOT if courtyard else ROOT
    if study:
        root = Path(r"E:\FuXuanLab\scratch\20261222-purpose-r34")
    if threshold is not None:
        if not study or poll is not None:
            raise ValueError("A threshold take requires a single room and no input driver")
        root = THRESHOLD_ROOT
    if quiet_wings:
        if not study or threshold is not None or poll is not None:
            raise ValueError("Quiet wings require a single room without probes or input")
        root = REVERIE_ROOT
    if experiment is not None:
        if not study or threshold is not None or quiet_wings or experiment not in ("legacy", "balance", "forget"):
            raise ValueError("R38 requires a single isolated room")
        root = NIGHT_ROOT if account.parent == NIGHT_ROOT else BALANCE_ROOT
    if account.parent != root or not (root / "MANIFEST.json").is_file():
        raise ValueError(f"Expected a direct isolated account under {root}")
    if not (10 <= seconds <= (130 if experiment == "balance" and root == NIGHT_ROOT and courtyard else 60) and 0 < seed <= 2147483647) or (not courtyard and seconds != 10):
        raise ValueError("Invalid review duration or seed")
    for file in (exe, player, root / "MANIFEST.json"):
        if (not file.is_absolute() or file.resolve(strict=True) != file or not file.is_file()
                or any(p.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT
                       for p in (file, *file.parents))):
            raise ValueError("Expected regular local files without redirects")
    if experiment is not None:
        manifest = json.loads((root / "MANIFEST.json").read_text(encoding="utf-8-sig"))
        task = "workshop night" if root == NIGHT_ROOT else "R38 balance"
        if manifest.get("owner") != "BlueLake" or manifest.get("task") != task:
            raise ValueError("Unexpected R38 scratch manifest")
        os.environ.update(FX_R26_BASELINE="0", FX_R27_CONTROL="0", FX_COURTYARD_VACANT="0")
    os.environ["FX_R38_MODE"] = experiment or ""
    if quiet_wings:
        manifest = json.loads((root / "MANIFEST.json").read_text(encoding="utf-8-sig"))
        if manifest.get("owner") != "BlueLake" or manifest.get("task") != "R37 reverie":
            raise ValueError("Unexpected R37 scratch manifest")
    if courtyard:
        # Refuse existing accounts and paths normalized by Win32 before writing anything.
        if (account.name in (".", "..") or account.name.rstrip(" .") != account.name
                or ":" in account.name or account.resolve() != account):
            raise ValueError("Expected a new local account name")
        account.mkdir()
        marker.touch(exist_ok=False)
    if (marker.resolve(strict=True) != marker or not marker.is_file()
            or any(p.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT
                   for p in (account, marker))
            or list(account.iterdir()) != [marker] or marker.stat().st_size or marker.stat().st_nlink != 1):
        raise ValueError("Use a fresh account containing only a zero-byte .test_mode")
    with (account / "life-focus.json").open("x", encoding="ascii") as f:
        json.dump(dict(muteWindows=threshold is None, hideLight=True, stayNearby=False), f)
    os.environ.update(FU_XUAN_DATA=str(account), FU_XUAN_NO_CLOUD="1", TEMP=str(account),
                      TMP=str(account), FX_R26_REVIEW="1", FX_R26_EMPTY="1", FX_R26_SECONDS=str(seconds),
                      FX_R26_SEED=str(seed), FX_R27_GEOMETRY="1" if threshold is not None else "0",
                      FX_COURTYARD_THRESHOLD="1" if threshold is not None or quiet_wings else "0",
                      FX_COURTYARD="1" if courtyard else "0",
                      FX_COURTYARD_QUAD="1" if quad else "0", FX_COURTYARD_STUDY="1" if study else "0")
    if threshold is not None:
        os.environ.update(FX_R27_CONTROL="0", FX_R26_BASELINE="0", FX_COURTYARD_VACANT="0",
                          FX_STUDY_LAYOUT="closed")
    if quiet_wings:
        # Room presentation only. No external geometry, fixture, or input driver.
        os.environ.pop("FX_R35_PRIVATE_DESKTOP", None)
        os.environ.update(FX_R36_WINGS="1", FX_R27_CONTROL="0", FX_R26_BASELINE="0",
                          FX_COURTYARD_VACANT="0")

    u = C.WinDLL("user32", use_last_error=True)
    k = C.WinDLL("kernel32", use_last_error=True)
    u.GetThreadDesktop.restype = u.CreateDesktopW.restype = k.OpenProcess.restype = H
    original = u.GetThreadDesktop(k.GetCurrentThreadId())
    name = "FXQuiet" + uuid.uuid4().hex
    desktop = u.CreateDesktopW(name, None, None, 0, 0xC3, None)  # no switch permission
    if not desktop or not u.SetThreadDesktop(H(desktop)):
        raise C.WinError(C.get_last_error())
    launch = Process()
    child = None
    try:
        if threshold is not None:
            threshold.open(u, name, account)
            # Identity of the private desktop, never geometry, decisions or a schedule.
            os.environ["FX_R35_PRIVATE_DESKTOP"] = name
        info = Startup(cb=C.sizeof(Startup), desktop=name)
        args = [exe, "--no-cloud", "--ollama", "-logFile", account / "player.log"]
        cmd = C.create_unicode_buffer(subprocess.list2cmdline(args))
        start = time.monotonic()
        if not k.CreateProcessW(str(exe), cmd, None, None, False, 0, None, str(build),
                                C.byref(info), C.byref(launch)):
            raise C.WinError(C.get_last_error())
        k.CloseHandle(H(launch.thread))
        samples = []

        @C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
        def observe(hwnd, _):
            pid = W.DWORD()
            u.GetWindowThreadProcessId(H(hwnd), C.byref(pid))
            if pid.value == launch.pid:
                u.EnumChildWindows(H(hwnd), observe, 0)
                return True
            cls = C.create_unicode_buffer(64)
            u.GetClassNameW(H(hwnd), cls, len(cls))
            if cls.value in ("UnityWndClass", "FuXuanNativeLive2DOverlay"):
                visible = bool(u.IsWindowVisible(H(hwnd)))
                samples.append((pid.value, hwnd, cls.value, visible, u.GetWindowLongW(H(hwnd), -20)))
            return True

        def exited(handle):
            result = k.WaitForSingleObject(H(handle), 0)
            if result == 258:  # WAIT_TIMEOUT
                return False
            code = W.DWORD()
            if result or not k.GetExitCodeProcess(H(handle), C.byref(code)) or code.value:
                raise RuntimeError("Process did not exit normally")
            return True

        hidden = set()
        pid = surface = visible = overlay = flags = None
        while (elapsed := time.monotonic() - start) < seconds + 55:
            samples.clear()
            # A new desktop can have no windows on the first poll.
            C.set_last_error(0)
            if not u.EnumDesktopWindows(H(desktop), observe, 0) and C.get_last_error():
                raise C.WinError(C.get_last_error())
            for owner, hwnd, cls, shown, style in samples:
                if not child and cls == "UnityWndClass":
                    child = k.OpenProcess(0x101000, False, owner)  # wait + limited query
                    size = W.DWORD(32768)
                    path = C.create_unicode_buffer(size.value)
                    if not child or not k.QueryFullProcessImageNameW(H(child), 0, path, C.byref(size)):
                        raise C.WinError(C.get_last_error())
                    if Path(path.value) != player:
                        raise RuntimeError("Unexpected Player on private desktop")
                    pid = owner
                if owner != pid:
                    continue
                if cls == "UnityWndClass" and visible is None:
                    if not shown:
                        hidden.add(hwnd)
                    else:
                        surface, visible, flags = hwnd, round(elapsed, 4), style
                if cls == "FuXuanNativeLive2DOverlay" and shown and overlay is None:
                    overlay = round(elapsed, 4)
                if study and poll and shown and cls == "FuXuanNativeLive2DOverlay":
                    poll(u, H(hwnd), account)
            if exited(launch.process) and child and exited(child):
                break
            if threshold is not None:
                threshold.tick()
            time.sleep(.001 if visible is None else .025)
        else:
            raise TimeoutError("Missing Player or timed review has not exited")
        required = 0x80000 | 0x20  # WS_EX_LAYERED | WS_EX_TRANSPARENT
        # Other overlays use the same class. Confirm the actor via the capture footer only.
        with (account / "life.bin").open("rb") as capture:
            capture.seek(-9, os.SEEK_END)
            seen, requested, complete = struct.unpack("<ii?", capture.read(9))
        ok = (surface in hidden and flags & required == required and overlay is not None
              and seen > 0 and requested == seconds and complete)
        print(json.dumps(dict(ok=ok, pid=pid, first_visible_s=visible, first_overlay_s=overlay,
                              first_exstyle=hex(flags) if flags is not None else None)))
        return 0 if ok else 1
    finally:
        for handle in (child, launch.process):
            if handle:
                k.CloseHandle(H(handle))
        try:
            if poll is not None and hasattr(poll, "close"):
                poll.close()
            if threshold is not None:
                os.environ.pop("FX_R35_PRIVATE_DESKTOP", None)
                threshold.close()
        finally:
            u.SetThreadDesktop(H(original))
            u.CloseDesktop(H(desktop))


if __name__ == "__main__":
    if sys.platform != "win32" or len(sys.argv) != 3:
        raise SystemExit(__doc__)
    sys.exit(check(Path(sys.argv[1]), Path(sys.argv[2])))

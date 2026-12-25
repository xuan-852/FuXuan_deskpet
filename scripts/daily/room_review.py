"""Record single-room study inputs on the private Windows desktop only.

--event seconds,recall   isolated recall through the existing terminal path
--event seconds,x,y      WM_LBUTTONUP on the verified private Player layer
Coordinates are normalized. No cursor or system input, no desktop pixel access.
"""
import argparse
import ctypes as C
import hashlib
import json
import os
import re
import uuid
from ctypes import wintypes as W
from pathlib import Path
import time

import check_startup
import courtyard_review


class Cover:
    """One real opaque window above the private Player, without input or focus."""
    def __init__(self):
        self.name = "FXCover" + uuid.uuid4().hex
        self.window = None
        self.start = None
        self.phase = 0
        os.environ["FX_ROOM_COVER"] = self.name

    def __call__(self, user, hwnd, account):
        if self.start is None:
            raw = account / "life.bin"
            if not raw.exists() or raw.stat().st_size < 4096:
                return
            self.start = time.monotonic()
        t = time.monotonic() - self.start
        phase = 0 if t < 4.8 else 1 if t < 6.8 else 2 if t < 10.8 else 3
        if phase == self.phase:
            return
        if phase == 3:
            self.close()
        else:
            r = W.RECT()
            if not user.GetWindowRect(hwnd, C.byref(r)):
                raise C.WinError()
            if not self.window:
                user.CreateWindowExW.restype = W.HWND
                handle = user.CreateWindowExW(0x08000088, "STATIC", self.name, 0x80000000,
                                               0, 0, 1, 1, None, None, None, None)
                if not handle:
                    raise C.WinError()
                self.window = W.HWND(handle)
                self.user = user
            w = (r.right-r.left) // (2 if phase == 1 else 1)
            if not user.SetWindowPos(self.window, W.HWND(-1), r.left, r.top, w,
                                     r.bottom-r.top, 0x0050):
                raise C.WinError()
        self.phase = phase
        print(f"cover phase={phase} at={t:.3f}")

    def close(self):
        if self.window:
            self.user.DestroyWindow(self.window)
            self.window = None


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def prior_load(name, build_id):
    # The only transferred variable is a measured scalar, never a target or plan.
    if not re.fullmatch("[a-zA-Z0-9_-]{1,50}",name):
        raise ValueError("Expected a sibling review account name")
    root = check_startup.NIGHT_ROOT / name
    for candidate in (root / ".test_mode", root / "load.json", root / "room.mp4"):
        if candidate.resolve(strict=True) != candidate or not candidate.is_file() or candidate.stat().st_nlink!=1:
            raise ValueError("Expected ordinary files from a completed isolated review")
    d=json.loads((root/"load.json").read_text(encoding="utf8"))
    if d["build"]!=build_id or d["movie"]!=digest(root/"room.mp4") or not 0 <= d["load"] <= 1:
        raise ValueError("Unmatched history")
    return d["load"]


class Events:
    def __init__(self, events):
        self.events = []
        self.start = None
        for event in events:
            t, *args = event.split(",")
            if args != ["recall"] and (len(args) != 2 or not all(0 <= float(a) < 1 for a in args)):
                raise ValueError(event)
            self.events.append((float(t), args))
        self.events.sort()

    def __call__(self, user, hwnd, account):
        if not self.events:
            return
        rect = W.RECT()
        if not user.GetClientRect(hwnd, C.byref(rect)) or rect.right*9 != rect.bottom*16 or rect.right < 320:
            return
        if self.start is None:
            raw = account / "life.bin"
            if not raw.exists() or raw.stat().st_size < 4096:
                return
            self.start = time.monotonic()
        elapsed = time.monotonic() - self.start
        if elapsed < self.events[0][0]:
            return
        _, args = self.events.pop(0)
        if args == ["recall"]:
            with (account / "inbox.txt").open("x", encoding="utf-8") as f:
                f.write("@@sim:perch:recall")
        else:
            x, y = int(rect.right*float(args[0])), int(rect.bottom*float(args[1]))
            if not user.PostMessageW(hwnd, 0x202, 0, x | (y << 16)):
                raise C.WinError(C.get_last_error())
        print(f"on layer {elapsed:.3f} {args}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("account", type=Path)
    parser.add_argument("--seconds", type=int, default=20)
    parser.add_argument("--seed", type=int, default=2831)
    parser.add_argument("--experiment", choices=("legacy", "balance", "forget"))
    parser.add_argument("--layout", choices=("closed","open","exchange","exchange-open"), default="closed")
    parser.add_argument("--event", action="append", default=[])
    parser.add_argument("--choices",action="store_true",help="Enable the isolated second workshop round")
    parser.add_argument("--still-air", action="store_true")
    parser.add_argument("--carry-from",metavar="ACCOUNT",help="Only the last measured load of a prior take")
    parser.add_argument("--cover-test",action="store_true",help="Partial, full, then uncovered private window")
    sky = parser.add_mutually_exclusive_group()
    sky.add_argument("--day-start", type=float, help="Workshop only. Local hour to sample (0..24).")
    sky.add_argument("--local-day", action="store_true", help="Use local wall time without acceleration.")
    parser.add_argument("--hours-per-second", type=float, default=0,
                        help="Accelerate only sky time. Activity and motion keep real elapsed time.")
    parser.add_argument("--review-width", type=int, choices=(1024,1536),
                        help="Optional isolation control for the cost of room rendering and readback.")
    parser.add_argument("--auto-seat", action="store_true", help="Enable a ledge in autonomous room choices")
    parser.add_argument("--seat-mode",
                        choices=("compare_back", "compare_lap", "compare_chin", "cycle", "interrupt"),
                        help="R06 isolated animation-line ledge seat skill verification.")
    parser.add_argument("--seat-height", type=float, default=1.08,
                        help="Ledge top height in CourtyardSet units (0.72..1.55, default 1.08).")
    parser.add_argument("--seat-start", type=float, default=0.0,
                        help="Additional horizontal start offset in pixels for alternate-start captures.")
    args = parser.parse_args()
    if args.auto_seat and (not args.choices or args.seat_mode or args.experiment != "balance"):
        parser.error("--auto-seat requires --choices --experiment balance without --seat-mode")
    if args.seat_mode:
        run_seat_review(args)
        return
    for key in ("FX_NIGHT_START", "FX_NIGHT_RATE", "FX_NIGHT_WIDTH", "FX_ROOM_COVER", "FX_ROOM_LOAD", "FX_ROOM_STILL",
                "FX_COURTYARD_SEAT", "FX_SEAT_MODE", "FX_SEAT_HEIGHT", "FX_SEAT_START"):
        os.environ.pop(key, None)
    if args.local_day:
        if args.account.parent != check_startup.NIGHT_ROOT or args.experiment != "balance" or args.hours_per_second:
            parser.error("Local time requires the workshop balance take without acceleration")
        os.environ["FX_NIGHT_START"] = "local"
    elif args.day_start is not None:
        if (args.account.parent != check_startup.NIGHT_ROOT or args.experiment != "balance"
                or not 0 <= args.day_start < 24 or not 0 <= args.hours_per_second <= 2):
            parser.error("Sky fixtures require a workshop balance take and valid start/rate")
        os.environ.update(FX_NIGHT_START=str(args.day_start), FX_NIGHT_RATE=str(args.hours_per_second))
    elif args.hours_per_second != 0:
        parser.error("--hours-per-second requires --day-start")
    if args.review_width:
        if "FX_NIGHT_START" not in os.environ:
            parser.error("--review-width requires an isolated workshop take")
        os.environ["FX_NIGHT_WIDTH"] = str(args.review_width)
    os.environ["FX_STUDY_LAYOUT"] = args.layout
    if args.choices:
        if "FX_NIGHT_START" not in os.environ or (args.cover_test and (args.event or args.seconds<12)):
            parser.error("Use workshop time and a separate cover test of at least 12 s")
        # Keep the private review thread in physical client pixels. With DPI
        # virtualization 1024x576 can be reported as 683x384, which fails the
        # strict 16:9 surface check and silently leaves every tap in the queue.
        user=C.WinDLL("user32",use_last_error=True)
        if not user.SetThreadDpiAwarenessContext(W.HANDLE(-4)):
            raise C.WinError(C.get_last_error())
        build_id=digest(args.build/"DesktopPet_Data"/"Managed"/"Assembly-CSharp.dll")
        load=prior_load(args.carry_from,build_id) if args.carry_from else 0
        os.environ["FX_ROOM_LOAD"]=str(load)
        if args.still_air:
            os.environ["FX_ROOM_STILL"]="1"
    elif args.carry_from or args.cover_test or args.still_air:
        parser.error("History and cover require --choices")
    if args.auto_seat:
        if not 0.72 <= args.seat_height <= 1.55:
            parser.error("Invalid ledge height")
        os.environ.update(FX_COURTYARD_SEAT="1", FX_SEAT_MODE="auto", FX_SEAT_HEIGHT=str(args.seat_height))
    poll = Cover() if args.cover_test else Events(args.event)
    if check_startup.check(args.build, args.account, courtyard=True, study=True,
                           poll=poll, seconds=args.seconds, seed=args.seed,
                           experiment=args.experiment) or (poll.phase!=3 if args.cover_test else poll.events):
        raise RuntimeError("Incomplete study")
    courtyard_review.encode(args.account, args.seconds)
    if args.choices:
        last=None
        with (args.account/"player.log").open(encoding="utf8",errors="replace") as stream:
            for line in stream:
                if line.startswith(("[Choice] ", "[SeatChoice] ")) and "load=" in line:
                    last=float(re.search(r"load=([0-9.]+)",line)[1])
        if last is None or not 0 <= last <= 1:
            raise RuntimeError("Missing measured load")
        with (args.account/"load.json").open("x",encoding="utf8") as f:
            json.dump(dict(build=build_id,origin=args.carry_from,initial=load,
                           load=last,movie=digest(args.account/"room.mp4")),f)
        print(f"measured load {load} -> {last}")


def run_seat_review(args):
    """Launch an isolated FX_DAILY Player under R06's own scratch root (no edits to check_startup.py)."""
    import struct
    import subprocess

    seat_root = Path(r"E:\FuXuanLab\scratch\20261223-workshop-r06-anim")
    account = args.account
    build = args.build
    if account.parent != seat_root or not (seat_root / "MANIFEST.json").is_file():
        raise ValueError(f"Expected a direct isolated account under {seat_root} with MANIFEST.json")
    if not (0.72 <= args.seat_height <= 1.55) or not (-600 <= args.seat_start <= 600):
        raise ValueError("Invalid seat height or start offset")
    exe = build / "FuXuan.exe"
    player = build / "DesktopPet.exe"
    if not exe.is_file() or not player.is_file():
        raise FileNotFoundError(f"Missing Player binaries under {build}")
    if account.exists():
        raise FileExistsError(f"Account must be fresh: {account}")
    account.mkdir(parents=True, exist_ok=False)
    (account / ".test_mode").touch(exist_ok=False)
    with (account / "life-focus.json").open("x", encoding="ascii") as f:
        json.dump(dict(muteWindows=True, hideLight=True, stayNearby=False), f)

    os.environ.update(
        FU_XUAN_DATA=str(account), FU_XUAN_NO_CLOUD="1", TEMP=str(account), TMP=str(account),
        FX_R26_REVIEW="1", FX_R26_EMPTY="1", FX_R26_SECONDS=str(args.seconds),
        FX_R26_SEED=str(args.seed), FX_R27_GEOMETRY="0", FX_COURTYARD_THRESHOLD="0",
        FX_COURTYARD="1", FX_COURTYARD_QUAD="0", FX_COURTYARD_STUDY="1",
        FX_STUDY_LAYOUT="closed", FX_R38_MODE="", FX_R26_BASELINE="0", FX_R27_CONTROL="0",
        FX_COURTYARD_VACANT="0", FX_COURTYARD_SEAT="1", FX_SEAT_MODE=args.seat_mode,
        FX_SEAT_HEIGHT=str(args.seat_height), FX_SEAT_START=str(args.seat_start),
    )

    u = C.WinDLL("user32", use_last_error=True)
    k = C.WinDLL("kernel32", use_last_error=True)
    u.GetThreadDesktop.restype = u.CreateDesktopW.restype = k.OpenProcess.restype = W.HANDLE
    original = u.GetThreadDesktop(k.GetCurrentThreadId())
    dname = "FXSeat" + uuid.uuid4().hex
    desktop = u.CreateDesktopW(dname, None, None, 0, 0xC3, None)
    if not desktop or not u.SetThreadDesktop(W.HANDLE(desktop)):
        raise C.WinError(C.get_last_error())
    launch = check_startup.Process()
    child = None
    try:
        info = check_startup.Startup(cb=C.sizeof(check_startup.Startup), desktop=dname)
        cmd = C.create_unicode_buffer(subprocess.list2cmdline(
            [str(exe), "--no-cloud", "--ollama", "-logFile", str(account / "player.log")]))
        start = time.monotonic()
        if not k.CreateProcessW(str(exe), cmd, None, None, False, 0, None, str(build),
                                C.byref(info), C.byref(launch)):
            raise C.WinError(C.get_last_error())
        k.CloseHandle(W.HANDLE(launch.thread))
        samples = []

        @C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
        def observe(hwnd, _):
            pid = W.DWORD()
            u.GetWindowThreadProcessId(W.HANDLE(hwnd), C.byref(pid))
            if pid.value == launch.pid:
                u.EnumChildWindows(W.HANDLE(hwnd), observe, 0)
                return True
            cls = C.create_unicode_buffer(64)
            u.GetClassNameW(W.HANDLE(hwnd), cls, len(cls))
            if cls.value in ("UnityWndClass", "FuXuanNativeLive2DOverlay"):
                samples.append((pid.value, hwnd, cls.value, bool(u.IsWindowVisible(W.HANDLE(hwnd)))))
            return True

        def exited(handle):
            res = k.WaitForSingleObject(W.HANDLE(handle), 0)
            if res == 258:
                return False
            code = W.DWORD()
            if res or not k.GetExitCodeProcess(W.HANDLE(handle), C.byref(code)) or code.value:
                raise RuntimeError("Seat review Player exited abnormally")
            return True

        pid = None
        while time.monotonic() - start < args.seconds + 60:
            samples.clear()
            u.EnumDesktopWindows(W.HANDLE(desktop), observe, 0)
            for owner, _hwnd, cls, _shown in samples:
                if not child and cls == "UnityWndClass":
                    child = k.OpenProcess(0x101000, False, owner)
                    pid = owner
            if exited(launch.process) and child and exited(child):
                break
            time.sleep(0.05)
        else:
            raise TimeoutError("Seat review Player timed out")
        with (account / "life.bin").open("rb") as cap:
            cap.seek(-9, os.SEEK_END)
            seen, requested, complete = struct.unpack("<ii?", cap.read(9))
        if not (seen > 0 and requested == args.seconds and complete):
            raise RuntimeError(f"Incomplete seat capture: seen={seen} req={requested} complete={complete}")
        print(json.dumps(dict(ok=True, pid=pid, mode=args.seat_mode, height=args.seat_height,
                              start=args.seat_start, seen=seen, seconds=args.seconds)), flush=True)
    finally:
        for handle in (child, launch.process):
            if handle:
                k.CloseHandle(W.HANDLE(handle))
        u.SetThreadDesktop(W.HANDLE(original))
        u.CloseDesktop(W.HANDLE(desktop))
    courtyard_review.encode(account, args.seconds)


if __name__ == "__main__":
    main()

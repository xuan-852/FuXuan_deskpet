"""R36 interactive desktop comparison. Launch via QuietStart only.

An isolated Player runs on the current desktop, observing real geometry through
its ordinary privacy gates. This recorder reads only the Player submission and
our own non-activating sample window. The exported backdrop is synthetic.
The launcher, isolated account and build are local to this round's scratch.
"""
import argparse
import csv
import ctypes as C
from ctypes import wintypes as W
import json
import os
from pathlib import Path
import stat
import subprocess
import time

if __package__:
    from . import film, window_probe, threshold_review
else:
    import film
    import window_probe
    import threshold_review


ROOT = Path(r"E:\FuXuanLab\scratch\20261222-wings-r36")
checked = threshold_review.checked
FPS = threshold_review.FPS


def safe_path(path):
    if not path.is_absolute() or path.resolve(strict=True) != path or any(
        p.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT for p in (path, *path.parents)
    ):
        raise ValueError("Expected an absolute local path without redirects")


def prepare(build, account, seconds, seed, reverie=False):
    root = Path(r"E:\FuXuanLab\scratch\20261222-reverie-r37") if reverie else ROOT
    task = "R37 reverie" if reverie else "R36 live wings"
    manifest = root / "MANIFEST.json"
    safe_path(manifest)
    data = json.loads(manifest.read_text(encoding="utf-8-sig"))
    if data["task"] != task or data["owner"] != "BlueLake":
        raise ValueError("Unrecognized scratch root")
    if (root not in build.parents or account.parent != root or not account.name
            or account.name.rstrip(". ") != account.name or ":" in account.name or account.resolve() != account):
        raise ValueError("Expected a local wing build and a new account directly under the trial root")
    for name in ("FuXuan.exe", "DesktopPet.exe", "Motion"):
        entry = build / name
        safe_path(entry)
        if not (entry.is_dir() if name == "Motion" else entry.is_file()):
            raise ValueError(f"Missing build component {name}")
    if not (10 <= seconds <= 60 and 0 < seed <= 2147483647):
        raise ValueError("Invalid duration or seed")
    account.mkdir()
    safe_path(account)
    (account / ".test_mode").touch(exist_ok=False)
    with (account / "life-focus.json").open("x", encoding="ascii") as output:
        json.dump(dict(muteWindows=False, hideLight=True, stayNearby=False), output)
    env = os.environ.copy()
    env.pop("FX_R35_PRIVATE_DESKTOP", None)
    env.update(FU_XUAN_DATA=str(account), FU_XUAN_NO_CLOUD="1", TEMP=str(account), TMP=str(account),
               FX_R26_REVIEW="1", FX_R26_EMPTY="1", FX_R26_SECONDS=str(seconds), FX_R26_SEED=str(seed),
               FX_R26_BASELINE="0", FX_R27_GEOMETRY="1", FX_R27_CONTROL="0", FX_COURTYARD="1",
               FX_COURTYARD_QUAD="0", FX_COURTYARD_VACANT="0", FX_COURTYARD_STUDY="1",
               FX_STUDY_LAYOUT="closed", FX_COURTYARD_THRESHOLD="1", FX_R36_WINGS="1",
               FX_R37_REVERIE="1" if reverie else "0", FX_R37_PLAIN="0")
    return env


class ProcessEntry(C.Structure):
    _fields_ = [("size", W.DWORD), ("usage", W.DWORD), ("pid", W.DWORD), ("heap", C.c_size_t),
                ("module", W.DWORD), ("threads", W.DWORD), ("parent", W.DWORD),
                ("priority", W.LONG), ("flags", W.DWORD), ("exe", W.WCHAR * 260)]


def player_child(k, parent, expected):
    """QuietStart can detach. Only observe the child launched by this exact host."""
    k.CreateToolhelp32Snapshot.restype = k.OpenProcess.restype = W.HANDLE
    snapshot = W.HANDLE(k.CreateToolhelp32Snapshot(2, 0))
    if snapshot.value == W.HANDLE(-1).value:
        raise C.WinError(C.get_last_error())
    try:
        row = ProcessEntry(size=C.sizeof(ProcessEntry))
        ok = checked(k.Process32FirstW(snapshot, C.byref(row)))
        while ok:
            if row.parent == parent and row.exe.casefold() == expected.name.casefold():
                handle = W.HANDLE(checked(k.OpenProcess(0x101000, False, row.pid)))
                path, length = C.create_unicode_buffer(32768), W.DWORD(32768)
                if not k.QueryFullProcessImageNameW(handle, 0, path, C.byref(length)) or Path(path.value) != expected:
                    k.CloseHandle(handle)
                    raise RuntimeError("Unverified Player child")
                return handle
            ok = k.Process32NextW(snapshot, C.byref(row))
    finally:
        k.CloseHandle(snapshot)
    return None


def box(t, mode, sw, sh, y, east, after=None):
    if mode == "gone" and t >= 11:
        return None
    time0 = after if after is not None else (17 if mode == "late" else 7)
    u = min(1, max(0, (t - time0) / 2))
    u = 1 if mode == "still-end" else u*u*(3-2*u)
    start, end = (.5, .25) if mode == "near" else (.25, .56)
    w = round(min(288, sw * .107, sh * .23))
    h = round(w * .65)
    center_y = sh*y if y is not None else max(sh*.25, sh - sw*.14)
    x = round(sw*(start + (end-start)*u) - w/2)
    return (sw-x-w if east else x), round(center_y - h/2), w, h


class WingsProbe(threshold_review.Probe):
    """An ordinary titled popup, never topmost. Layered for pointer pass-through."""
    def open(self, account, y):
        self.y = y
        self.user = user = C.WinDLL("user32", use_last_error=True)
        kernel = C.WinDLL("kernel32", use_last_error=True)
        gdi = C.WinDLL("gdi32", use_last_error=True)
        user.SetThreadDpiAwarenessContext.restype = W.HANDLE
        self.dpi = checked(user.SetThreadDpiAwarenessContext(W.HANDLE(-4)))
        self.screen = user.GetSystemMetrics(0), user.GetSystemMetrics(1)
        self.source = account / "life.bin"
        self.trace = (account / "probe.csv").open("x", newline="", encoding="ascii")
        self.csv = csv.writer(self.trace)
        self.csv.writerow(("time", "visible", "x", "y", "w", "h", "sw", "sh"))
        x, y0, w, h = self.previous = box(0, self.mode, *self.screen, y, self.east, self.after)
        pixels = window_probe._card(w, h).tobytes("raw", "BGRX")
        proc = C.WINFUNCTYPE(C.c_ssize_t, W.HWND, W.UINT, W.WPARAM, W.LPARAM)

        class WindowClass(C.Structure):
            _fields_ = [("style", W.UINT), ("proc", proc), ("extra", C.c_int*2),
                        ("instance", W.HINSTANCE), ("icon", W.HICON), ("cursor", W.HANDLE),
                        ("brush", W.HBRUSH), ("menu", W.LPCWSTR), ("name", W.LPCWSTR)]

        class Paint(C.Structure):
            _fields_ = [("dc", W.HDC), ("erase", W.BOOL), ("rect", W.RECT),
                        ("restore", W.BOOL), ("update", W.BOOL), ("reserved", W.BYTE*32)]

        class Bitmap(C.Structure):
            _fields_ = [("size", W.DWORD), ("width", W.LONG), ("height", W.LONG),
                        ("planes", W.WORD), ("bits", W.WORD), ("fields", W.DWORD*6)]

        bitmap = Bitmap(C.sizeof(Bitmap), w, -h, 1, 32)
        kernel.GetModuleHandleW.restype = W.HMODULE
        self.instance = W.HMODULE(checked(kernel.GetModuleHandleW(None)))
        user.DefWindowProcW.restype = C.c_ssize_t
        user.DefWindowProcW.argtypes = W.HWND, W.UINT, W.WPARAM, W.LPARAM
        user.BeginPaint.restype = W.HDC
        user.CreateWindowExW.restype = W.HWND

        @proc
        def paint(hwnd, message, wp, lp):
            if message != 0x000F:
                return user.DefWindowProcW(hwnd, message, wp, lp)
            ps = Paint()
            dc = user.BeginPaint(W.HWND(hwnd), C.byref(ps))
            try:
                if not dc or gdi.SetDIBitsToDevice(W.HDC(dc), 0, 0, w, h, 0, 0, 0, h,
                                                  pixels, C.byref(bitmap), 0) != h:
                    self.paint_error = True
                else:
                    self.paints += 1
            finally:
                user.EndPaint(W.HWND(hwnd), C.byref(ps))
            return 0

        self.callback = paint
        wc = WindowClass(proc=paint, instance=self.instance, name="FuXuanWingsSample")
        checked(user.RegisterClassW(C.byref(wc)))
        self.class_name = wc.name
        self.window = W.HWND(checked(user.CreateWindowExW(
            0x080800A0, wc.name, "FuXuan Lab - Wings landscape", W.DWORD(0x80000000), x, y0, w, h, None, None, self.instance, None)))
        checked(user.SetLayeredWindowAttributes(self.window, 0, 255, 2))
        user.ShowWindow(self.window, 4)
        checked(user.UpdateWindow(self.window))
        own = []

        @C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
        def match(hwnd, _):
            if hwnd == self.window.value:
                own.append(True)
            return True

        checked(user.EnumWindows(match, 0))
        if not own or not user.IsWindowVisible(self.window) or not user.GetWindowTextLengthW(self.window):
            raise RuntimeError("Own sample window not visible")

    def tick(self):
        u = self.user
        msg = W.MSG()
        while u.PeekMessageW(C.byref(msg), self.window, 0, 0, 1):
            u.DispatchMessageW(C.byref(msg))
        if self.paint_error or not u.IsWindow(self.window) or not (self.source.parent / ".test_mode").is_file():
            raise RuntimeError("Probe lost")
        if self.start is None:
            if not self.source.is_file() or self.source.stat().st_size < 4096:
                return
            self.start = time.monotonic()
        dest = box(time.monotonic() - self.start, self.mode, *self.screen, self.y, self.east, self.after)
        if dest != self.previous:
            if dest is None:
                u.ShowWindow(self.window, 0)
            else:
                checked(u.SetWindowPos(self.window, None, *dest, 0x14))  # no Z-order or focus change
            self.previous = dest
        rect = W.RECT()
        checked(u.GetWindowRect(self.window, C.byref(rect)))
        seen = int(u.IsWindowVisible(self.window) and not u.IsIconic(self.window))
        if seen != int(dest is not None):
            raise RuntimeError("Unexpected sample visibility")
        t = time.monotonic() - self.start
        self.csv.writerow((f"{t:.6f}", seen, rect.left, rect.top, rect.right-rect.left,
                           rect.bottom-rect.top, *self.screen))


def record(args):
    # Query only the shell's coarse presentation status. Leave all actual
    # desktop privacy and host gates to the normal Player implementation.
    state = C.c_int()
    if C.WinDLL("shell32").SHQueryUserNotificationState(C.byref(state)) < 0:
        raise RuntimeError("Shell notification status unavailable")
    print(json.dumps(dict(notification_state=state.value)), flush=True)
    if state.value in (1, 2, 3, 4):
        raise RuntimeError("Desktop busy, locked or presenting. No launch.")
    account, build = args.account, args.build
    env = prepare(build, account, args.seconds, args.seed, args.reverie)
    k = C.WinDLL("kernel32", use_last_error=True)
    env.update(FX_R36_EAST="1" if args.east else "0", FX_STUDY_LAYOUT="open" if args.east else "closed")
    probe = WingsProbe(args.scenario)
    probe.east = args.east
    probe.after = args.after
    host = child = None
    finished = False
    try:
        probe.open(account, args.y)
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        host = subprocess.Popen([build / "FuXuan.exe", "--no-cloud", "--ollama",
                                 "-logFile", account / "player.log"],
                                cwd=build, env=env, startupinfo=startup)
        launch = time.monotonic()
        while time.monotonic() - launch < args.seconds + 70:
            probe.tick()
            if child is None:
                child = player_child(k, host.pid, build / "DesktopPet.exe")
                if not child and (host.poll() is not None or time.monotonic() - launch > 15):
                    raise RuntimeError("Could not verify the quiet launcher's Player")
            if child:
                wait = k.WaitForSingleObject(child, 0)
                if wait == 0:
                    finished = True
                    code = W.DWORD()
                    checked(k.GetExitCodeProcess(child, C.byref(code)))
                    if code.value or not probe.paints or probe.start is None:
                        raise RuntimeError(f"Player exited {code.value} or probe incomplete")
                    break
                if wait != 258:
                    raise C.WinError(C.get_last_error())
            time.sleep(.015)
        else:
            raise TimeoutError("Timed Player did not stop")
    finally:
        try:
            if host and not finished and (account / ".test_mode").is_file():
                safe_path(account)
                try:
                    with (account / "inbox.txt").open("x", encoding="ascii") as out:
                        out.write("@@test:quit")
                    if child:
                        print(json.dumps(dict(quit_confirmed=k.WaitForSingleObject(child, 8000) == 0)))
                except FileExistsError:
                    print("Inbox occupied. Left existing request untouched.")
        finally:
            if child:
                k.CloseHandle(child)
            probe.close()


def encode(account, seconds):
    import imageio_ffmpeg as ffmpeg
    out = account / "room.mp4"
    if out.exists():
        raise FileExistsError(out)
    changes = film.read_probe(account / "probe.csv", seconds)
    if len(changes) < 2 or changes[1][0] > .1:
        raise ValueError("Missing probe origin")
    changes = [(0., changes[1][1]), *changes[2:]]
    positions = [b for _, b in changes if b is not None]
    with (account / "life.bin").open("rb") as source:
        frames, stop, seen, complete = film.scan(source)
        first = frames[0]
        if not complete or abs(stop-first.timestamp-seconds) > .001:
            raise ValueError("Incomplete timed take")
        sw, sh = first.sw, first.sh
        if any((f.sw, f.sh) != (sw, sh) for f in frames):
            raise ValueError("Display changed during recording")
        # A common bottom band in physical coordinates. Expand upward for an
        # explicitly high probe or a taller overlay; never follow the actor.
        top = max(0, min(sh-round(sw*.34), min(f.y for f in frames),
                         min(y for x, y, w, h in positions) - 16))
        size = sw + sw%2, sh - top + (sh-top)%2
        if max(size) > 8192:
            raise ValueError("Unexpected screen dimensions")
        stamps = [f.timestamp for f in frames] + [stop]
        gap = max(b-a for a, b in zip(stamps, stamps[1:]))
        print(json.dumps(dict(size=size, top=top, samples=len(frames), dropped=seen-len(frames),
                              max_gap_ms=round(gap*1000, 2), probe_positions=len(changes),
                              first=changes[0], last=changes[-1])), flush=True)
        sky = threshold_review.backdrop(size)
        writer = ffmpeg.write_frames(
            str(out), size, pix_fmt_in="rgb24", fps=FPS, macro_block_size=1,
            codec="libx264", quality=None, output_params=["-preset", "veryfast", "-crf", "15",
                                                        "-threads", "4", "-movflags", "+faststart"])
        writer.send(None)
        i = j = 0
        alpha = []
        try:
            for tick in range(seconds*FPS):
                t = tick/FPS
                while i+1 < len(frames) and frames[i+1].timestamp <= first.timestamp + t:
                    i += 1
                while j+1 < len(changes) and changes[j+1][0] <= t:
                    j += 1
                f = frames[i]
                source.seek(f.offset)
                layer = film.Image.frombytes("RGBA", (f.w, f.h), source.read(f.w*f.h*4), "raw", "BGRa")
                if tick % FPS == 0:
                    layer.save(account / f"layer-{tick//FPS:02d}.png", compress_level=1)
                    alpha.append(round(layer.getchannel("A").histogram()[0]/(f.w*f.h), 3))
                view = sky.copy()
                pos = changes[j][1]
                if pos:
                    x, y, w, h = pos
                    window_probe.paint(view, (x, y-top, w, h))
                x0, x1 = max(f.left, -f.x), min(f.right, sw-f.x)
                y0, y1 = max(0, top-f.y), min(f.h, sh-f.y)
                if x1 > x0 and y1 > y0:
                    if (x0, y0, x1, y1) != (0, 0, f.w, f.h):
                        layer = layer.crop((x0, y0, x1, y1))
                    view.paste(layer, (f.x+x0, f.y+y0-top), layer)
                writer.send(view.tobytes())
        finally:
            writer.close()
    count, duration = ffmpeg.count_frames_and_secs(str(out))
    if count != seconds*FPS or abs(duration-seconds) > 1/FPS:
        raise RuntimeError("Incorrect movie length")
    print(json.dumps(dict(movie=str(out), duration=duration, transparent_fraction=[min(alpha), max(alpha)])))
    if max(alpha) == 0:
        raise RuntimeError("No transparent pixels detected")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("account", type=Path)
    parser.add_argument("--seconds", type=int, default=35)
    parser.add_argument("--seed", type=int, default=7951)
    parser.add_argument("--scenario", choices=("near", "move", "still-end", "gone", "late"), default="move")
    parser.add_argument("--reverie", action="store_true", help="Use R37 build and scratch account")
    parser.add_argument("--after", type=float, help="Start moving the owned window at this offset (move or near only)")
    parser.add_argument("--east", action="store_true", help="Start in the east wing, open case and mirror the probe")
    parser.add_argument("--y", type=float, help="Probe center as a top-down desktop height fraction")
    args = parser.parse_args()
    if os.name != "nt" or (args.y is not None and not .1 <= args.y <= .9):
        parser.error("Expected Windows and y within .10 through .90")
    if args.after is not None and (args.scenario not in ("near", "move") or not 1 <= args.after <= args.seconds-3):
        parser.error("Expected a valid offset and a moving probe")
    if args.seconds < {"late": 20, "gone": 12}.get(args.scenario, 10):
        parser.error("Too short for selected trace")
    record(args)
    encode(args.account, args.seconds)


if __name__ == "__main__":
    main()

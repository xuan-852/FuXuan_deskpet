"""Film an R35 isolated Player and one self-owned window on a private desktop.

Only the Player's submitted layer is recorded. room.mp4 uses a neutral backdrop
and the probe's original raster at measured Win32 positions. Never reads the
desktop, sends input, or tells the Player anything about the probe schedule.

Use static and still-end for stationary controls at either endpoint. move
travels once at seconds 7–9, late at 17–19. gone follows move, then hides
at 11 seconds. Times are relative to first nonempty capture, not startup.
"""
import argparse
import csv
import ctypes as C
from ctypes import wintypes as W
import json
from pathlib import Path
import sys
import time

if __package__:
    from . import check_startup, window_probe
else:
    import check_startup
    import window_probe


FPS = 30


def box(t, mode, sw, sh):
    width = 32 * max(1, min(48, int(min(sw * .82 / 32, sh * .82 / 18))))
    height = width * 9 // 16
    w, h = round(width * .17), round(height * .20)
    if mode == "gone" and t >= 11:
        return None
    start = 17 if mode == "late" else 7
    progress = min(1, max(0, (t - start) / 2))
    u = {"static": 0, "still-end": 1}.get(mode, progress * progress * (3 - 2*progress))
    if mode == "near":
        u = 1 - u
    x = (sw - width)//2 + width * (.42 + u*.20)
    y = (sh - height)//2 + height * (.43 - u*.03)
    return round(x - w/2), round(y - h/2), w, h


def checked(value):
    if not value:
        raise C.WinError(C.get_last_error())
    return value


class Probe:
    """A non-activating, unowned Win32 app window. Same thread as SetThreadDesktop."""
    def __init__(self, mode):
        self.mode = mode
        self.dpi = self.window = self.trace = self.class_name = self.start = None
        self.paints = 0
        self.hits = []
        self.paint_error = False

    def open(self, user, name, account):
        self.user = user
        kernel = C.WinDLL("kernel32", use_last_error=True)
        gdi = C.WinDLL("gdi32", use_last_error=True)
        if account.parent != check_startup.THRESHOLD_ROOT or not (account / ".test_mode").is_file():
            raise ValueError("Expected private threshold account")
        # Only create on the NEW desktop named by the caller. Never fall back.
        desktop = checked(user.GetThreadDesktop(kernel.GetCurrentThreadId()))
        buf, needed = C.create_unicode_buffer(128), W.DWORD()
        checked(user.GetUserObjectInformationW(W.HANDLE(desktop), 2, buf, C.sizeof(buf), C.byref(needed)))
        if not name.startswith("FXQuiet") or name != buf.value:
            raise RuntimeError("Private desktop not selected")

        user.SetThreadDpiAwarenessContext.restype = W.HANDLE
        user.WindowFromPoint.argtypes = (W.POINT,)
        user.WindowFromPoint.restype = W.HWND
        self.dpi = checked(user.SetThreadDpiAwarenessContext(W.HANDLE(-4)))
        self.screen = user.GetSystemMetrics(0), user.GetSystemMetrics(1)
        self.source = account / "life.bin"
        self.trace = (account / "probe.csv").open("x", newline="", encoding="ascii")
        self.csv = csv.writer(self.trace)
        self.csv.writerow(("time", "visible", "x", "y", "w", "h", "sw", "sh"))
        x, y, w, h = self.previous = box(0, self.mode, *self.screen)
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
        wc = WindowClass(proc=paint, instance=self.instance, name="Landscape" + name)
        checked(user.RegisterClassW(C.byref(wc)))
        self.class_name = wc.name
        self.window = W.HWND(checked(user.CreateWindowExW(
            0x40000, wc.name, "Landscape", W.DWORD(0x80000000), x, y, w, h, None, None, self.instance, None)))
        user.ShowWindow(self.window, 4)  # SW_SHOWNOACTIVATE
        checked(user.UpdateWindow(self.window))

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
        dest = box(time.monotonic() - self.start, self.mode, *self.screen)
        if dest != self.previous:
            if dest is None:
                u.ShowWindow(self.window, 0)
            else:
                checked(u.SetWindowPos(self.window, None, *dest, 0x14))  # preserve Z order and focus
            self.previous = dest
        rect = W.RECT()
        checked(u.GetWindowRect(self.window, C.byref(rect)))
        seen = int(u.IsWindowVisible(self.window) and not u.IsIconic(self.window))
        if seen != int(dest is not None):
            raise RuntimeError("Probe visibility differed from the experiment")
        elapsed = time.monotonic()-self.start
        self.csv.writerow((f"{elapsed:.6f}", seen, rect.left, rect.top,
                           rect.right-rect.left, rect.bottom-rect.top, *self.screen))
        if seen and (not self.hits or elapsed - self.hits[-1][0] >= 1):
            center = W.POINT((rect.right+rect.left)//2, (rect.bottom+rect.top)//2)
            self.hits.append((round(elapsed, 3), u.WindowFromPoint(center) == self.window.value))

    def close(self):
        if self.trace:
            self.trace.close()
        if self.window and self.user.IsWindow(self.window):
            checked(self.user.DestroyWindow(self.window))
        if self.class_name:
            checked(self.user.UnregisterClassW(self.class_name, self.instance))
        if self.dpi:
            checked(self.user.SetThreadDpiAwarenessContext(W.HANDLE(self.dpi)))
        print(json.dumps(dict(probe_center_hits=self.hits)), flush=True)


def backdrop(size):
    """A fixed lavender gradient so the portal remains legible even without the probe."""
    from PIL import Image
    ramp = Image.new("RGB", (1, 4))
    ramp.putdata([(117, 137, 188), (159, 167, 210), (188, 177, 207), (143, 142, 182)])
    return ramp.resize(size, Image.Resampling.BICUBIC)


def encode(account, seconds):
    import imageio_ffmpeg as ffmpeg
    from PIL import Image
    if __package__:
        from . import film
    else:
        import film
    out = account / "room.mp4"
    if out.exists():
        raise FileExistsError(out)
    changes = film.read_probe(account / "probe.csv", seconds)
    # The first position predates the Player. Align to the first observed
    # nonempty buffer, leaving any actual scheduling jitter in subsequent rows.
    if len(changes) < 2 or changes[1][0] > .1:
        raise ValueError("Missing starting window")
    changes = [(0., changes[1][1]), *changes[2:]]
    with (account / "life.bin").open("rb") as source:
        frames, stop, seen, complete = film.scan(source)
        first = frames[0]
        start = first.timestamp
        if not complete or abs(stop-start-seconds) > .001:
            raise ValueError("Incomplete threshold recording")
        size = first.w, first.h
        if first.w * 9 != first.h * 16 or first.h % 2:
            raise ValueError("Invalid room size")
        if any((f.x, f.y, f.w, f.h, f.left, f.right) !=
               (first.x, first.y, first.w, first.h, 0, first.w) for f in frames):
            raise ValueError("Threshold window moved, resized or clipped")
        stamps = [f.timestamp for f in frames] + [stop]
        gap = max(b-a for a, b in zip(stamps, stamps[1:]))
        print(json.dumps(dict(size=size, samples=len(frames), dropped=seen-len(frames),
                              max_gap_ms=round(gap*1000, 2), probe_positions=len(changes),
                              first=changes[0], last=changes[-1])), flush=True)
        sky = backdrop(size)
        writer = ffmpeg.write_frames(
            str(out), size, pix_fmt_in="rgb24", fps=FPS, macro_block_size=1,
            codec="libx264", quality=None, output_params=["-preset", "veryfast", "-crf", "15",
                                                        "-threads", "4", "-movflags", "+faststart"])
        writer.send(None)
        index = event = 0
        alpha = []
        try:
            for tick in range(seconds * FPS):
                elapsed = tick / FPS
                while index+1 < len(frames) and frames[index+1].timestamp <= start + elapsed:
                    index += 1
                while event+1 < len(changes) and changes[event+1][0] <= elapsed:
                    event += 1
                f = frames[index]
                source.seek(f.offset)
                layer = Image.frombytes("RGBA", size, source.read(f.w*f.h*4), "raw", "BGRa")
                if tick % FPS == 0:
                    layer.save(account / f"layer-{tick//FPS:02d}.png", compress_level=1)
                    alpha.append(round(layer.getchannel("A").histogram()[0]/(f.w*f.h), 3))
                view = sky.copy()
                pos = changes[event][1]
                if pos:
                    x, y, w, h = pos
                    window_probe.paint(view, (x-f.x, y-f.y, w, h))
                view.paste(layer, (0, 0), layer)
                writer.send(view.tobytes())
        finally:
            writer.close()
    count, duration = ffmpeg.count_frames_and_secs(str(out))
    if count != seconds*FPS or abs(duration-seconds) > 1/FPS:
        raise RuntimeError("Incorrect movie length")
    print(json.dumps(dict(movie=str(out), duration=duration, transparent_fraction=[min(alpha), max(alpha)])))
    if max(alpha) == 0:
        raise RuntimeError("No transparent pixels found in the submitted layer")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("account", type=Path)
    parser.add_argument("--seconds", type=int, default=35)
    parser.add_argument("--seed", type=int, default=7951)
    parser.add_argument("--scenario", choices=("static", "still-end", "move", "late", "gone", "near"), default="move")
    args = parser.parse_args()
    if sys.platform != "win32":
        parser.error("Private Win32 desktop required")
    if args.seconds < {"late": 20, "gone": 12}.get(args.scenario, 10):
        parser.error("Too short for the probe schedule")
    probe = Probe(args.scenario)
    if check_startup.check(args.build, args.account, courtyard=True, study=True, threshold=probe,
                           seconds=args.seconds, seed=args.seed) or not probe.paints or probe.start is None:
        raise RuntimeError("Private threshold take did not complete")
    encode(args.account, args.seconds)


if __name__ == "__main__":
    main()

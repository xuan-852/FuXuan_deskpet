"""R27 isolated Win32 stimulus and self-only geometry trace.

Launch before the review Player. Time zero is the first nonempty life.bin.
The image used by the real HWND is also available to the offline film writer.
No screen readback, input synthesis, foreground changes or actor commands.
"""

import argparse
import csv
import ctypes as C
from ctypes import wintypes as W
from functools import lru_cache
from pathlib import Path
import stat
import time


ROOT = Path(r"E:\FuXuanLab\scratch\20261221-r27")


@lru_cache(maxsize=4)
def _card(w, h):
    from PIL import Image, ImageDraw

    im = Image.new("RGB", (w * 2, h * 2), "#dceae7")
    d = ImageDraw.Draw(im)
    u, v = im.size
    d.rectangle((0, 0, u, .145*v), fill="#a9c8c9")
    for i in range(3):
        x, y, r = (.065 + i*.055)*u, .074*v, v*.023
        d.ellipse((x-r, y-r, x+r, y+r), fill="#456678")
    x, y, r = u*.60, v*.50, .22*v
    d.ellipse((x-r, y-r, x+r, y+r), fill="#e89e72")
    d.polygon([(0, .51*v), (.32*u, .74*v), (.74*u, .56*v),
               (u, .65*v), (u, v), (0, v)], fill="#6ba1a9")
    d.polygon([(0, .83*v), (.38*u, .68*v), (.71*u, .82*v),
               (u, .63*v), (u, v), (0, v)], fill="#42657b")
    return im.resize((w, h), Image.Resampling.LANCZOS)


def paint(image, box):
    """Paste the exact probe raster in place. Box uses (x, y, width, height)."""
    x, y, w, h = map(int, box)
    if w > 0 and h > 0:
        image.paste(_card(w, h), (x, y))
    return image


def placement(t, mode, sw, sh):
    if mode == "late":
        if t >= 32:
            return None
        t -= 16
    if 5 <= t < 16 or 21 <= t < 32:
        p = min(1, max(0, (t - (7 if t < 16 else 23)) / 5))
    elif 35 <= t < 42:
        p = -min(1, (t-35) / 5)
    else:
        return None
    if mode == "still":
        p = 0
    cx = .29 + .145*p
    if mode == "behind":
        cx = .46 + .055*p
    if mode == "right":
        cx = 1-cx
    w, h = round(sw*.13), round(sh*.14)
    return round(cx*sw-w/2), round((.64+.07*p)*sh-h/2), w, h


def require_account(path):
    approved = [ROOT.with_name(f"20261221-r{version}") for version in (27, 28, 29, 30)]
    if path.absolute().parent not in approved or path.resolve(strict=True) != path.absolute():
        raise ValueError("Only a direct R27–R30 scratch account is permitted")
    marker = path / ".test_mode"
    if not marker.is_file() or any(p.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT
                                   for p in (marker, path, *path.parents)):
        raise ValueError("Expected an isolated test profile without redirects")


def run(path, mode):
    require_account(path)
    user = C.WinDLL("user32", use_last_error=True)
    gdi = C.WinDLL("gdi32", use_last_error=True)
    kernel = C.WinDLL("kernel32", use_last_error=True)
    proc_type = C.WINFUNCTYPE(C.c_ssize_t, W.HWND, W.UINT, W.WPARAM, W.LPARAM)

    class WindowClass(C.Structure):
        _fields_ = [("style", W.UINT), ("proc", proc_type), ("classExtra", C.c_int),
                    ("windowExtra", C.c_int), ("instance", W.HINSTANCE), ("icon", W.HICON),
                    ("cursor", W.HANDLE), ("background", W.HBRUSH), ("menu", W.LPCWSTR),
                    ("name", W.LPCWSTR)]

    class PaintStruct(C.Structure):
        _fields_ = [("dc", W.HDC), ("erase", W.BOOL), ("rect", W.RECT),
                    ("restore", W.BOOL), ("update", W.BOOL), ("reserved", W.BYTE * 32)]

    class BitmapInfo(C.Structure):
        _fields_ = [("size", W.DWORD), ("width", W.LONG), ("height", W.LONG),
                    ("planes", W.WORD), ("bits", W.WORD), ("fields", W.DWORD * 6)]

    def bind(dll, name, result, *args):
        fn = getattr(dll, name)
        fn.restype, fn.argtypes = result, args
        return fn

    def check(value):
        if not value:
            raise C.WinError(C.get_last_error())
        return value

    check(bind(user, "SetThreadDpiAwarenessContext", W.HANDLE, W.HANDLE)(-4))
    module = check(bind(kernel, "GetModuleHandleW", W.HMODULE, W.LPCWSTR)(None))
    default = bind(user, "DefWindowProcW", C.c_ssize_t, W.HWND, W.UINT, W.WPARAM, W.LPARAM)
    begin = bind(user, "BeginPaint", W.HDC, W.HWND, C.POINTER(PaintStruct))
    end = bind(user, "EndPaint", W.BOOL, W.HWND, C.POINTER(PaintStruct))
    blit = bind(gdi, "SetDIBitsToDevice", C.c_int, W.HDC, C.c_int, C.c_int,
                W.DWORD, W.DWORD, C.c_int, C.c_int, W.UINT, W.UINT,
                W.LPVOID, C.POINTER(BitmapInfo), W.UINT)
    create = bind(user, "CreateWindowExW", W.HWND, W.DWORD, W.LPCWSTR, W.LPCWSTR, W.DWORD,
                  C.c_int, C.c_int, C.c_int, C.c_int, W.HWND, W.HMENU, W.HINSTANCE, W.LPVOID)
    move = bind(user, "SetWindowPos", W.BOOL, W.HWND, W.HWND, C.c_int, C.c_int,
                C.c_int, C.c_int, W.UINT)
    show = bind(user, "ShowWindow", W.BOOL, W.HWND, C.c_int)
    visible = bind(user, "IsWindowVisible", W.BOOL, W.HWND)
    iconic = bind(user, "IsIconic", W.BOOL, W.HWND)
    get_rect = bind(user, "GetWindowRect", W.BOOL, W.HWND, C.POINTER(W.RECT))
    destroy = bind(user, "DestroyWindow", W.BOOL, W.HWND)
    peek = bind(user, "PeekMessageW", W.BOOL, C.POINTER(W.MSG), W.HWND, W.UINT, W.UINT, W.UINT)
    dispatch = bind(user, "DispatchMessageW", C.c_ssize_t, C.POINTER(W.MSG))
    sw, sh = user.GetSystemMetrics(0), user.GetSystemMetrics(1)
    x, y, w, h = placement(21 if mode == "late" else 5, mode, sw, sh)
    bitmap = BitmapInfo(C.sizeof(BitmapInfo), w, -h, 1, 32)
    pixels = _card(w, h).tobytes("raw", "BGRX")
    closed = False
    paint_error = False

    @proc_type
    def callback(hwnd, message, wp, lp):
        nonlocal closed, paint_error
        if message == 0x000F:  # WM_PAINT
            ps = PaintStruct()
            dc = begin(hwnd, C.byref(ps))
            try:
                if blit(dc, 0, 0, w, h, 0, 0, 0, h, pixels, C.byref(bitmap), 0) != h:
                    paint_error = True
            finally:
                end(hwnd, C.byref(ps))
            return 0
        if message == 0x0021:  # WM_MOUSEACTIVATE
            return 3  # MA_NOACTIVATE
        if message == 0x0002:
            closed = True
        return default(hwnd, message, wp, lp)

    wc = WindowClass(proc=callback, instance=module, name="R27TestCard")
    check(bind(user, "RegisterClassW", W.ATOM, C.POINTER(WindowClass))(C.byref(wc)))
    trace = path / "probe.csv"
    film = path / "life.bin"
    deadline = time.monotonic() + 75
    while not film.is_file() or not film.stat().st_size:
        if time.monotonic() > deadline:
            raise TimeoutError("No first presentation within 75 seconds")
        time.sleep(.01)
    start = time.monotonic()
    with trace.open("x", newline="", encoding="ascii") as fp:
        writer = csv.writer(fp)
        writer.writerow(("time", "visible", "x", "y", "w", "h", "sw", "sh"))
        # Ordinary unowned app popup. No topmost or tool-window style.
        hwnd = check(create(0x40000, wc.name, "Landscape", 0x80000000,
                            x, y, w, h, None, None, module, None))
        previous = None
        msg = W.MSG()
        rect = W.RECT()
        try:
            while not closed:
                while not closed and peek(C.byref(msg), hwnd, 0, 0, 1):
                    dispatch(C.byref(msg))
                t = time.monotonic()-start
                if closed or paint_error or t >= 42 or not (path / ".test_mode").is_file():
                    break
                target = placement(t, mode, sw, sh)
                if target != previous:
                    if target:
                        if previous is None:
                            show(hwnd, 4)  # SW_SHOWNOACTIVATE
                        # SWP_NOACTIVATE | SWP_SHOWWINDOW. Keep z order during travel.
                        check(move(hwnd, None, *target, 0x50 | (4 if previous else 0)))
                    else:
                        show(hwnd, 0)
                    previous = target
                check(get_rect(hwnd, C.byref(rect)))
                seen = int(visible(hwnd) and not iconic(hwnd))
                writer.writerow((f"{time.monotonic()-start:.5f}", seen, rect.left, rect.top,
                                 rect.right-rect.left, rect.bottom-rect.top, sw, sh))
                fp.flush()
                time.sleep(1/60)
        finally:
            if not closed:
                check(destroy(hwnd))
            writer.writerow((f"{time.monotonic()-start:.5f}", 0, 0, 0, 0, 0, sw, sh))
        if paint_error:
            raise RuntimeError("Probe paint failed")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("account", type=Path)
    parser.add_argument("--mode", choices=("left", "right", "still", "behind", "late"), required=True)
    args = parser.parse_args()
    run(args.account.absolute(), args.mode)

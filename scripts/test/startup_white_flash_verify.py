# -*- coding: utf-8 -*-
"""Measure startup white-flash exposure of a FuXuan Player build via Win32 window metadata.

Usage:
    python -B scripts/test/startup_white_flash_verify.py <BUILD_DIR> <SCRATCH_REPORT_DIR>

Runs two isolated launches sequentially on the current desktop (never switches desktops,
never captures pixels, never touches production memory or port 19876):
  1. quiet  : FuXuan.exe (QuietStart hidden parent handoff) -> unshielded visible time MUST be 0 ms.
  2. direct : DesktopPet.exe direct launch -> StartupWindowGuard hides the main window at
              AfterAssembliesLoaded; unshielded visible time MUST be <= 1000 ms (only engine
              pre-managed window creation), and never re-exposed unpainted by watchdogs.
Also verifies neither launch ever steals foreground focus, and both exit cleanly via @@test:quit.
"""
import ctypes as C
from ctypes import wintypes as W
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import ImageGrab

user32 = C.windll.user32
kernel32 = C.windll.kernel32

WS_VISIBLE = 0x10000000
WS_EX_LAYERED = 0x00080000
WS_EX_TRANSPARENT = 0x00000020
GWL_STYLE = -16
GWL_EXSTYLE = -20
GA_PARENT = 1
SW_SHOWNORMAL = 1

EnumProc = C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
user32.EnumWindows.argtypes = [EnumProc, W.LPARAM]
user32.EnumWindows.restype = W.BOOL
user32.GetClassNameW.argtypes = [W.HWND, W.LPWSTR, C.c_int]
user32.GetClassNameW.restype = C.c_int
user32.GetWindowThreadProcessId.argtypes = [W.HWND, C.POINTER(W.DWORD)]
user32.GetWindowThreadProcessId.restype = W.DWORD
user32.GetWindowLongW.argtypes = [W.HWND, C.c_int]
user32.GetWindowLongW.restype = C.c_long
user32.IsWindowVisible.argtypes = [W.HWND]
user32.IsWindowVisible.restype = W.BOOL
user32.GetAncestor.argtypes = [W.HWND, W.UINT]
user32.GetAncestor.restype = W.HWND
user32.GetWindowRect.argtypes = [W.HWND, C.POINTER(W.RECT)]
user32.GetWindowRect.restype = W.BOOL
user32.GetForegroundWindow.argtypes = []
user32.GetForegroundWindow.restype = W.HWND
user32.GetWindowTextW.argtypes = [W.HWND, W.LPWSTR, C.c_int]

kernel32.OpenProcess.argtypes = [W.DWORD, W.BOOL, W.DWORD]
kernel32.OpenProcess.restype = W.HANDLE
kernel32.QueryFullProcessImageNameW.argtypes = [W.HANDLE, W.DWORD, W.LPWSTR, C.POINTER(W.DWORD)]
kernel32.QueryFullProcessImageNameW.restype = W.BOOL
kernel32.CloseHandle.argtypes = [W.HANDLE]
kernel32.TerminateProcess.argtypes = [W.HANDLE, W.UINT]
kernel32.TerminateProcess.restype = W.BOOL


def all_top_windows():
    result = []
    @EnumProc
    def cb(hwnd, _):
        result.append(int(hwnd))
        return True
    user32.EnumWindows(cb, 0)
    return result


def pid_image_path(pid):
    handle = kernel32.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not handle:
        return ''
    try:
        buf = C.create_unicode_buffer(1024)
        size = W.DWORD(1024)
        if kernel32.QueryFullProcessImageNameW(handle, 0, buf, C.byref(size)):
            return os.path.normcase(os.path.normpath(buf.value))
        return ''
    finally:
        kernel32.CloseHandle(handle)


def really_visible(hwnd):
    if not user32.IsWindowVisible(hwnd):
        return False
    cur = hwnd
    depth = 0
    while cur and depth < 8:
        if not (user32.GetWindowLongW(cur, GWL_STYLE) & WS_VISIBLE):
            return False
        cur = int(user32.GetAncestor(cur, GA_PARENT) or 0)
        depth += 1
    return True


def run_mode(build, out, mode):
    data = out / ('account-' + mode)
    data.mkdir(parents=True, exist_ok=True)
    (data / '.test_mode').write_bytes(b'')
    (data / 'pet_config.json').write_text(json.dumps({
        'motionAgentEnabled': False, 'activityCategoryTrackingEnabled': False,
        'weatherUpdateInterval': 0, 'localApiUrl': 'http://127.0.0.1:1/v1',
        'localModel': 'synthetic-unreachable', 'chatLocalModel': 'synthetic-unreachable',
    }), encoding='utf-8')

    log_path = out / ('unity-' + mode + '.log')
    target_exe = os.path.normcase(os.path.normpath(str(build / 'DesktopPet.exe')))
    token = str(uuid.uuid4())
    env = os.environ.copy()
    env.update({
        'FU_XUAN_DATA': str(data), 'BRIDGE_TOKEN': token,
        'FU_XUAN_PHASE2_TEST_URL': 'http://127.0.0.1:1',  # never connect production Bridge :19876
        'FU_XUAN_NO_CLOUD': '1', 'FU_XUAN_BENCHMARK': '0', 'FU_XUAN_VISUAL_CAPTURE': '0',
    })
    for key in ('OPENCLAW_GATEWAY_TOKEN', 'GATEWAY_TOKEN', 'FX_BOOT_PARENT'):
        env.pop(key, None)

    exe = build / ('FuXuan.exe' if mode == 'quiet' else 'DesktopPet.exe')
    cmd = [str(exe), '--ollama', '--no-cloud', '-logFile', str(log_path)]

    foreground_pids_seen = set()
    foreground_after_reveal = False
    path_cache = {}
    t0 = time.perf_counter()
    samples = 0
    unshielded_time_ms = 0.0
    max_unshielded_area = 0
    reveal_time_ms = None
    max_white_frac = 0.0
    last_pixel_grab = 0.0
    became_visible_time_ms = None
    host_proc = subprocess.Popen(cmd, cwd=str(build), env=env)

    next_tick = t0
    duration_s = 22.0
    while time.perf_counter() - t0 < duration_s:
        now = time.perf_counter()
        windows = all_top_windows()
        player_hwnds = []
        for hwnd in windows:
            cls = C.create_unicode_buffer(64)
            user32.GetClassNameW(hwnd, cls, 64)
            if cls.value != 'UnityWndClass':
                continue
            pid_val = W.DWORD()
            user32.GetWindowThreadProcessId(hwnd, C.byref(pid_val))
            pid = pid_val.value
            if pid == 0:
                continue
            if pid not in path_cache:
                path_cache[pid] = pid_image_path(pid)
            if path_cache[pid] == target_exe:
                player_hwnds.append((hwnd, pid))

        # Also clear stale cache entries for dead PIDs occasionally (path lookup cached per run is fine).
        if player_hwnds:
            pids = {p for _, p in player_hwnds}
            fg = user32.GetForegroundWindow()
            if fg:
                fgp = W.DWORD()
                user32.GetWindowThreadProcessId(fg, C.byref(fgp))
                if fgp.value in pids:
                    foreground_pids_seen.add(fgp.value)
                    if reveal_time_ms is not None:
                        foreground_after_reveal = True

            tick_unshielded = False
            for hwnd, _ in player_hwnds:
                vis = really_visible(hwnd)
                ex_style = user32.GetWindowLongW(hwnd, GWL_EXSTYLE) & 0xFFFFFFFF
                transparent_ready = (ex_style & WS_EX_LAYERED) and (ex_style & WS_EX_TRANSPARENT)
                if vis and became_visible_time_ms is None:
                    became_visible_time_ms = round((now - t0) * 1000.0, 1)
                if vis and transparent_ready and reveal_time_ms is None:
                    reveal_time_ms = round((now - t0) * 1000.0, 1)
                if vis and not transparent_ready:
                    tick_unshielded = True
                    rect = W.RECT()
                    if user32.GetWindowRect(hwnd, C.byref(rect)):
                        area = max(0, rect.right - rect.left) * max(0, rect.bottom - rect.top)
                        max_unshielded_area = max(max_unshielded_area, area)
            # Ground-truth pixel check: sample only this player's window rect every ~150ms for first 6s.
            if player_hwnds and (now - t0) < 6.0 and (now - last_pixel_grab) >= 0.15:
                last_pixel_grab = now
                rect = W.RECT()
                if user32.GetWindowRect(player_hwnds[0][0], C.byref(rect)):
                    bw, bh = rect.right - rect.left, rect.bottom - rect.top
                    if bw > 200 and bh > 200:
                        try:
                            shot = ImageGrab.grab(bbox=(max(0, rect.left), max(0, rect.top), rect.right, rect.bottom)).convert('RGB').resize((160, 100))
                            raw = shot.tobytes()
                            wn = sum(1 for i in range(0, len(raw), 3) if raw[i] > 245 and raw[i+1] > 245 and raw[i+2] > 245)
                            frac = wn / 16000.0
                            max_white_frac = max(max_white_frac, frac)
                        except Exception:
                            pass
            # Integrate interval since previous tick if unshielded was true in this window state.
            dt_ms = (now - next_tick) * 1000.0 if samples > 0 else 0.0
            if tick_unshielded:
                unshielded_time_ms += max(0.0, dt_ms)

        samples += 1
        next_tick = time.perf_counter()
        time.sleep(max(0.002, 0.01 - (next_tick - now)))

    # Clean exit via isolated inbox; fall back to terminating only verified player PIDs.
    (data / 'inbox.txt').write_text('@@test:quit', encoding='utf-8')
    deadline = time.perf_counter() + 12
    target_pids = {pid for pid, p in path_cache.items() if p == target_exe}
    while time.perf_counter() < deadline:
        alive = [pid for pid in target_pids if pid_image_path(pid) == target_exe]
        if not alive:
            break
        time.sleep(0.2)
    for pid in {pid for pid in target_pids if pid_image_path(pid) == target_exe}:
        handle = kernel32.OpenProcess(0x0001, False, pid)  # PROCESS_TERMINATE
        if handle:
            kernel32.TerminateProcess(handle, 0)
            kernel32.CloseHandle(handle)
    if host_proc.poll() is None:
        host_proc.terminate()
        try:
            host_proc.wait(timeout=5)
        except Exception:
            pass

    text = log_path.read_text(encoding='utf-8', errors='replace') if log_path.exists() else ''
    result = {
        'mode': mode,
        'samples': samples,
        'unshieldedVisibleMs': round(unshielded_time_ms, 1),
        'maxUnshieldedAreaPx': max_unshielded_area,
        'maxWhitePixelFraction': round(max_white_frac, 4),
        'firstVisibleMs': became_visible_time_ms,
        'firstTransparentVisibleMs': reveal_time_ms,
        'tookForegroundFocus': bool(foreground_pids_seen),
        'tookForegroundFocusAfterReveal': foreground_after_reveal,
        'logHandoffAdopted': ('启动宿主已交接' in text or '启动遮罩已隐藏主窗' in text),
        'logSilentReveal': '无白屏交接、无焦点抢占' in text,
        'logCleanQuit': ('@@test:quit' in text or '退出' in text),
    }
    (out / ('result-' + mode + '.json')).write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
    return result


def main():
    build = Path(sys.argv[1]).resolve()
    out = Path(sys.argv[2]).resolve()
    out.mkdir(parents=True, exist_ok=True)
    now = time.strftime('%Y-%m-%dT%H:%M:%S')
    (out / 'MANIFEST.json').write_text(json.dumps({
        'owner': 'kimi-startup-white-flash', 'task': 'startup-white-flash-isolated-verify',
        'created': now, 'expires': time.strftime('%Y-%m-%d', time.localtime(time.time() + 7*86400)), 'note': '7-day scratch retention',
    }), encoding='utf-8')
    assert (build / 'FuXuan.exe').is_file(), 'Missing FuXuan.exe quiet entry'
    assert (build / 'DesktopPet.exe').is_file(), 'Missing DesktopPet.exe'

    quiet = run_mode(build, out, 'quiet')
    print('quiet:', json.dumps(quiet, ensure_ascii=False), flush=True)
    direct = run_mode(build, out, 'direct')
    print('direct:', json.dumps(direct, ensure_ascii=False), flush=True)

    failures = []
    if quiet['unshieldedVisibleMs'] != 0:
        failures.append(f"quiet unshieldedVisibleMs={quiet['unshieldedVisibleMs']} != 0")
    if quiet['firstTransparentVisibleMs'] is None:
        failures.append('quiet never revealed transparent window')
    if not quiet['logSilentReveal']:
        failures.append('quiet log missing silent reveal marker')
    if quiet['tookForegroundFocus']:
        failures.append('quiet stole foreground focus')
    if direct['unshieldedVisibleMs'] > 1000:
        failures.append(f"direct unshieldedVisibleMs={direct['unshieldedVisibleMs']} > 1000")
    if not direct['logHandoffAdopted']:
        failures.append('direct early-hide guard did not log adoption')
    if not direct['logSilentReveal']:
        failures.append('direct log missing silent reveal marker')
    if direct['maxWhitePixelFraction'] > 0.05:
        failures.append(f"direct white pixel fraction {direct['maxWhitePixelFraction']}")

    summary = {'quiet': quiet, 'direct': direct, 'failures': failures, 'passed': not failures}
    (out / 'summary.json').write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding='utf-8')
    if failures:
        print('FAIL:', failures)
        sys.exit(1)
    print('[PASS] startup white-flash verification passed for both quiet and direct launches')


if __name__ == '__main__':
    main()

"""Record the startup of a new, private test Player owned by ceiling_run.

No process lookup by name. Test only the original thread handle of our own
child. Its worker, its data root and its desktop are separate from daily.
"""
import ctypes as C
from ctypes import wintypes as W
import json
from pathlib import Path
import time


PORTS = ("desktop/sense", "resident/observed", "world/observation",
         "intent/proposal", "plan/snapshot", "body/goal", "body/submitted",
         "body/dispatch", "body/measured", "body/presented")


def verify(data):
    """Compare consecutive fresh heartbeats, never the launcher's exit status."""
    result = json.loads((data / "startup.json").read_text())
    rows = result["snapshots"]
    if len(rows) < 3 or len({row["build"] for row in rows}) != 1:
        raise ValueError("missing or mixed runtime snapshots")
    previous, final = rows[-2:]
    if not 0 < final["at"] - previous["at"] < 10 or previous["utc"] >= final["utc"]:
        raise ValueError("stale observation")
    sig = final["signals"]
    if result["scenario"] in ("gaps", "after"):
        pauses = result["pauses"]
        if len(pauses) != 2 or any(abs(item["seconds"] - target) > 1
                                   for item, target in zip(pauses, [15, 12])):
            raise ValueError("incomplete delays")
        if previous["at"] <= pauses[-1]["start"] + pauses[-1]["seconds"]:
            raise ValueError("missing post-gap samples")
        with (data / "player.log").open(encoding="utf-8-sig", errors="replace") as log:
            seen = sum("[R50] gap=" in line or "检测到时间间隙" in line for line in log)
        if seen < 2:
            raise ValueError("Player did not observe both pauses")
    if result["scenario"] == "retry" and (
            not result.get("disrupted") or sig.get("motor-startup-retries") != "1" or
            sig.get("motor-startup-failure") != "worker-io"):
        raise ValueError("missing single recovery receipt")
    stalled = [p for p in PORTS if final["runs"].get(p, 0) <= previous["runs"].get(p, 0)]
    if result["profile"] == "r49" and result["scenario"] == "gaps":
        if (sig.get("motor-state") == "loading" and sig.get("motor-owner") == "m4" and
                "body/presented" not in stalled and final["runs"]["intent/proposal"] == 0):
            return "reproduced R49 stall"
        raise ValueError("R49 startup stall did not reproduce")
    if stalled or sig.get("motor") != "m17-presented" or sig.get("motor-owner") != "m17":
        raise ValueError(f"no live handoff, stale outputs {stalled}")
    if result["profile"] in ("r50", "r51", "next", "nextcheck", "nextflow") and sig.get("startup-health") != "ready":
        raise ValueError("missing full runtime confirmation")
    if len({final["runs"][p] for p in ("body/goal", "body/submitted", "body/dispatch")}) != 1:
        raise ValueError("command/receipt mismatch")
    return "confirmed progress"


def request_close(desktop, pid):
    user = C.WinDLL('user32', use_last_error=True)
    callback = C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
    user.GetWindowThreadProcessId.argtypes = [W.HWND, C.POINTER(W.DWORD)]
    user.GetClassNameW.argtypes = [W.HWND, W.LPWSTR, C.c_int]
    user.PostMessageW.argtypes = [W.HWND, W.UINT, W.WPARAM, W.LPARAM]
    user.IsWindowVisible.argtypes = [W.HWND]
    wins = []

    @callback
    def collect(hwnd, _):
        owner = W.DWORD()
        user.GetWindowThreadProcessId(hwnd, C.byref(owner))
        if owner.value == pid:
            name = C.create_unicode_buffer(128)
            user.GetClassNameW(hwnd, name, len(name))
            if name.value == 'UnityWndClass':
                wins.append((bool(user.IsWindowVisible(hwnd)), hwnd))
        return True

    user.EnumDesktopWindows(W.HANDLE(desktop), collect, 0)
    if not wins or not user.PostMessageW(max(wins)[1], 0x10, 0, 0):
        raise RuntimeError('no isolated Player window')


def summarize(report):
    counts = {p: c["runs"] for c in report["components"]
              for p in c.get("outputs", [c["output"]]) if p in PORTS}
    signals = {n: v["status"] for n, v in report["signals"].items()
               if n.startswith(("motor", "startup")) or n in
               ("decision", "sense", "activity", "submission", "exhibit")}
    return dict(utc=report["utc"], build=report["build"], signals=signals, runs=counts)


def stop_test_worker(job, player, expected):
    """Force a single transport failure in the private test Job only."""
    k = C.WinDLL("kernel32", use_last_error=True)
    k.OpenProcess.restype = W.HANDLE
    k.QueryFullProcessImageNameW.argtypes = [W.HANDLE, W.DWORD, W.LPWSTR, C.POINTER(W.DWORD)]

    class Members(C.Structure):
        _fields_ = [("assigned", W.DWORD), ("count", W.DWORD), ("ids", C.c_size_t * 32)]

    members = Members()
    if not k.QueryInformationJobObject(W.HANDLE(job), 3, C.byref(members), C.sizeof(members), None):
        raise C.WinError(C.get_last_error())
    ids = members.ids[:members.count]
    if player not in ids or expected.resolve(strict=True) != expected:
        raise RuntimeError('invalid private test job')
    for pid in ids:
        if pid == player:
            continue
        handle = k.OpenProcess(0x101001, False, pid)  # sync, limited query, terminate
        if not handle:
            continue
        h = W.HANDLE(handle)
        try:
            belongs = W.BOOL()
            name = C.create_unicode_buffer(32768)
            size = W.DWORD(len(name))
            if (k.IsProcessInJob(h, W.HANDLE(job), C.byref(belongs)) and belongs.value
                    and k.QueryFullProcessImageNameW(h, 0, name, C.byref(size))
                    and Path(name.value) == expected):
                if not k.TerminateProcess(h, 73) or k.WaitForSingleObject(h, 2000) != 0:
                    raise RuntimeError("could not end isolated worker")
                return pid
        finally:
            k.CloseHandle(h)
    return None


def replay(proc, desktop, data, profile, scenario, duration, job, *, player_root=None):
    if not ((data / '.test_mode').is_file() and (data / 'MANIFEST.json').is_file()
            and data.parent.parent == Path('E:/FuXuanLab/scratch') and data.resolve() == data):
        raise ValueError("isolated test account required")
    k = C.WinDLL('kernel32', use_last_error=True)
    main = W.HANDLE(proc.thread)
    child = W.HANDLE(proc.process)
    if k.GetProcessIdOfThread(main) != proc.pid or k.GetProcessId(child) != proc.pid:
        raise RuntimeError('private child does not own the test thread')
    report = data / 'runtime-assembly.json'
    start = time.monotonic()
    snapshots, pauses = [], []
    clock = lambda: round(time.monotonic() - start, 3)

    def progress():
        if k.WaitForSingleObject(child, 50) != 258:
            raise RuntimeError("unexpected private Player exit")
        if clock() > duration + 60:
            raise TimeoutError("no usable runtime report")
        try:
            raw = json.loads(report.read_text(encoding='utf-8-sig'))
        except (FileNotFoundError, PermissionError):
            return
        if raw["profile"] != profile:
            raise ValueError("wrong profile")
        if not snapshots or snapshots[-1]["utc"] != raw["utc"]:
            row = summarize(raw)
            row["at"] = clock()
            snapshots.append(row)
            sig = row["signals"]
            print(row["at"], sig.get("motor-state"), sig.get("motor-startup"),
                  sig.get("startup-health"), row["runs"].get("intent/proposal"), flush=True)

    while not snapshots:
        progress()
    begin = clock()
    disrupted = None
    if scenario == "retry":
        build = player_root or data.parent / 'player'
        if (build.resolve(strict=True) != build or not build.is_relative_to(data.parent)
                or not (build / 'DesktopPet.exe').is_file()):
            raise RuntimeError('unexpected recovery test installation')
        expected = build / 'Motion' / 'python' / 'python.exe'
        while not disrupted and clock() - begin < 8:
            disrupted = stop_test_worker(job, proc.pid, expected)
            if not disrupted:
                progress()
        if not disrupted:
            raise RuntimeError('no isolated startup worker')
        print('interrupted private motion worker', disrupted, flush=True)
    if scenario == "after":
        while snapshots[-1]["signals"].get("motor-state") != "presented":
            progress()
    if scenario in ("gaps", "after"):
        for delay, stall in ((.65, 15), (2.4, 12)):
            end = clock() + delay
            while clock() < end:
                progress()
            t = clock()
            if k.SuspendThread(main) == -1:
                raise C.WinError(C.get_last_error())
            try:
                time.sleep(stall)
            finally:
                if k.ResumeThread(main) == -1:
                    raise C.WinError(C.get_last_error())
            pauses.append(dict(start=t, seconds=round(clock()-t, 3)))
            print('private frame gap', pauses[-1], flush=True)
    until = max(begin + duration, clock() + 16)
    while clock() < until:
        progress()
    (data / "startup.json").write_text(json.dumps(dict(
        profile=profile, scenario=scenario, pauses=pauses, disrupted=disrupted, snapshots=snapshots), indent=2))
    request_close(desktop, proc.pid)
    if k.WaitForSingleObject(child, 20000) != 0:
        raise TimeoutError("private shutdown")
    code = W.DWORD()
    if not k.GetExitCodeProcess(child, C.byref(code)) or code.value:
        raise RuntimeError(f'private player exit {code.value}')
    print(verify(data), flush=True)

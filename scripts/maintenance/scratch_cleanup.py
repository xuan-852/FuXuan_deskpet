#!/usr/bin/env python3
"""Daily, file-level maintenance of FuXuan scratch. Default is read-only."""
import argparse
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import time
from urllib.parse import unquote

ROOT = Path(r'E:\FuXuanLab\scratch')
REPO = Path(r'D:\Unity\projects\Desktop_per_pro')
APP = Path(os.environ['LOCALAPPDATA']) / 'FuXuan/StorageMaintenance'
GIB = 1 << 30
NAMES = {'camera.raw', 'm17.bgra', 'frames.bgra', 'bubble.bgra'}
RISK = 0x400 | 0x200 | 0x1000 | 0x4000   # reparse, sparse, offline, encrypted
TASK = re.compile(r'20\d{6}-[\w.-]+\Z')
REPORT = '_cleanup_report.md'


def regular(path):
    st = path.lstat()
    if not stat.S_ISREG(st.st_mode) or st.st_file_attributes & RISK or st.st_nlink != 1:
        raise ValueError('not a private regular file')
    return st


def check_dir(path):
    for folder in (path, *path.parents):
        st = folder.lstat()
        if not stat.S_ISDIR(st.st_mode) or st.st_file_attributes & 1024:
            raise ValueError('unsafe directory')


def load_json(path):
    if regular(path).st_size > 2**20:
        raise ValueError('oversized metadata')
    return json.loads(path.read_text(encoding='utf-8-sig'))


def sha(path):
    regular(path)
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def protect():
    # Never print process command lines or persist them in the report.
    ps = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
    cmd = r"""$ErrorActionPreference='Stop';[Console]::OutputEncoding=[Text.Encoding]::UTF8
Get-CimInstance Win32_Process | ForEach-Object {
  [regex]::Matches(($_.ExecutablePath+' '+$_.CommandLine),'(?i)E:[/\\]FuXuanLab[/\\]scratch[/\\](20\d{6}-[\w.-]+)') |
  ForEach-Object { $_.Groups[1].Value }
};'CHECKED'"""
    out = subprocess.check_output([str(ps), '-NoProfile', '-NonInteractive', '-Command', cmd],
                                  encoding='utf-8', timeout=40, creationflags=0x08000000)
    if 'CHECKED' not in out.splitlines():
        raise RuntimeError('process check incomplete')
    blocked = set(out.casefold().splitlines())
    names = [f.name.casefold() for f in ROOT.iterdir() if TASK.fullmatch(f.name)]
    for name in ('index.html', 'manual.html'):
        page = REPO / 'docs/site/dist' / name
        check_dir(page.parent)
        if not regular(page).st_size:
            raise ValueError('empty site')
        text = unquote(page.read_text(encoding='utf-8-sig')).casefold()
        blocked.update(k for k in names if k in text)
    return blocked


def state(task, blocked, now):
    if not TASK.fullmatch(task.name) or task.name.casefold() in blocked:
        return 'protected'
    if task.lstat().st_file_attributes & 1024:
        return 'link'
    check_dir(task)
    if any(os.path.lexists(task / n) for n in ('.git', '.keep', 'KEEP', '.active')):
        return 'pinned'
    mf = task / 'MANIFEST.json'
    if not os.path.lexists(mf) or mf.lstat().st_file_attributes & 1024:
        return 'missing manifest'
    try:
        m = load_json(mf)
    except (ValueError, UnicodeError):
        return 'invalid manifest'
    if not isinstance(m, dict) or not all(isinstance(m.get(k), str) and m[k].strip()
                                          for k in ('task', 'owner', 'created', 'expires')):
        return 'invalid manifest'
    if any(m.get(k) for k in ('retain', 'pinned', 'keep', 'active', 'milestone', 'protected')):
        return 'pinned'
    try:
        start, end = (dt.datetime.fromisoformat(m[k]).timestamp() for k in ('created', 'expires'))
    except ValueError:
        return 'invalid dates'
    if start >= end:
        return 'invalid dates'
    return 'expired' if end < now else 'unexpired'


def inventory(task):
    """Collect only private file sizes and source candidates. Never follow a junction."""
    stack, files, total, held = [task], [], 0, False
    while stack:
        directory = stack.pop()
        if directory.lstat().st_file_attributes & 1024:
            raise ValueError('changed directory')
        if os.path.lexists(directory / '.git'):
            held = True
            continue
        with os.scandir(directory) as contents:
            for e in contents:
                if e.name.casefold() in ('.git', '.keep', '.active', 'keep'):
                    held = True
                    continue
                st = e.stat(follow_symlinks=False)
                if st.st_file_attributes & 1024:
                    held = True
                    continue
                if e.is_dir(follow_symlinks=False):
                    stack.append(Path(e.path))
                    continue
                if st.st_file_attributes & RISK:
                    continue
                total += st.st_size
                if e.name in NAMES and st.st_size > 0 and not st.st_file_attributes & 1:
                    files.append(Path(e.path))
    return total, files, held


def compact_one(path, expected):
    """Keep the same file and bytes. Refuse any other open reader/writer."""
    import ctypes as ct
    import msvcrt
    from ctypes import wintypes as wt
    kernel = ct.WinDLL('kernel32', use_last_error=True)
    open_file = kernel.CreateFileW
    open_file.argtypes = [wt.LPCWSTR, wt.DWORD, wt.DWORD, wt.LPVOID, wt.DWORD, wt.DWORD, wt.HANDLE]
    open_file.restype = wt.HANDLE
    h = open_file(str(path), 0xC0000000, 0, None, 3, 0x00200000, None)
    if h == ct.c_void_p(-1).value:
        raise ct.WinError(ct.get_last_error())
    with os.fdopen(msvcrt.open_osfhandle(h, os.O_RDWR | os.O_BINARY), 'r+b') as stream:
        current = os.fstat(stream.fileno())
        if identity(current) != identity(expected) or current.st_nlink != 1:
            raise ValueError('file changed')
        digest = hashlib.file_digest(stream, 'sha256').hexdigest()
        # FSCTL_SET_COMPRESSION, COMPRESSION_FORMAT_DEFAULT on a single NTFS file
        ioctl = kernel.DeviceIoControl
        ioctl.argtypes = [wt.HANDLE, wt.DWORD, wt.LPVOID, wt.DWORD,
                          wt.LPVOID, wt.DWORD, ct.POINTER(wt.DWORD), wt.LPVOID]
        mode, written = wt.USHORT(1), wt.DWORD()
        if not ioctl(h, 0x9C040, ct.byref(mode), 2, None, 0, ct.byref(written), None):
            raise ct.WinError(ct.get_last_error())
        stream.seek(0)
        if hashlib.file_digest(stream, 'sha256').hexdigest() != digest:
            raise RuntimeError('logical hash changed')
    after = path.lstat()
    if not after.st_file_attributes & 2048 or after.st_ino != expected.st_ino:
        raise RuntimeError('compression was not confirmed')
    return digest


def identity(st):
    return st.st_ino, st.st_size, st.st_mtime_ns


def allocation(path):
    import ctypes as ct
    from ctypes import wintypes as wt
    size = ct.WinDLL('kernel32', use_last_error=True).GetCompressedFileSizeW
    size.argtypes = [wt.LPCWSTR, ct.POINTER(wt.DWORD)]
    size.restype = wt.DWORD
    high = wt.DWORD()
    ct.set_last_error(0)
    low = size(str(path), ct.byref(high))
    if low == 0xFFFFFFFF and ct.get_last_error():
        raise ct.WinError(ct.get_last_error())
    return (high.value << 32) + low


def verify_release(path, item, held=None):
    """An approved export must still be exactly the one reviewed, including its inputs."""
    if path.name not in ('m17.bgra', 'camera.raw'):
        raise ValueError('unsupported recording')
    st = held if held is not None else regular(path)
    if (item.get('approved') is not True or item.get('references_clear') is not True or
            item.get('full_decode') is not True or item.get('first_middle_last') is not True or
            type(item.get('frames')) is not int or item['frames'] <= 0 or
            list(identity(st)) != item.get('identity')):
        raise ValueError('incomplete approval or changed source')
    required = (('camera.json', 'samples.csv', 'inputs.json') if path.name == 'camera.raw'
                else ('m17-present.csv', 'M17.csv', 'senses.csv'))
    movie = item.get('movie')
    if not isinstance(movie, str) or not re.fullmatch(r'[\w -]+\.mp4', movie):
        raise ValueError('invalid movie')
    for name in (*required, movie):
        sibling = path.with_name(name)
        if not regular(sibling).st_size or sha(sibling) != item['evidence'][name]:
            raise ValueError('changed or missing evidence')
    return st


def journal(key, digest, event):
    check_dir(APP)
    audit = APP / 'retirements.jsonl'
    if os.path.lexists(audit):
        regular(audit)
    with audit.open('a', encoding='utf-8') as log:
        log.write(json.dumps(dict(time=dt.datetime.now().isoformat(), event=event,
                                  source=key, sha256=digest)) + '\n')
        log.flush()
        os.fsync(log.fileno())


def confirm(task, path, item, current):
    """Recheck after hashing; approvals and task leases may have changed in the queue."""
    if state(task, protect(), time.time()) != 'expired' or inventory(task)[2]:
        raise ValueError('new hold')
    check_dir(path.parent)
    check_dir(APP)
    verify_release(path, item, current)
    if sha(task / 'MANIFEST.json') != item['manifest_sha256']:
        raise ValueError('new lease')
    key = path.relative_to(ROOT).as_posix()
    ledger = load_json(APP / 'approved-recordings.json')
    if not isinstance(ledger, dict) or ledger.get(key) != item:
        raise ValueError('approval withdrawn')
    journal(key, item['sha256'], 'verified-pending')


def retire(path, expected, digest, authorize):
    """Mark only the already-open, exclusive Windows handle for deletion."""
    import ctypes as ct
    import msvcrt
    from ctypes import wintypes as wt
    kernel = ct.WinDLL('kernel32', use_last_error=True)
    create = kernel.CreateFileW
    create.argtypes = [wt.LPCWSTR, wt.DWORD, wt.DWORD, wt.LPVOID, wt.DWORD, wt.DWORD, wt.HANDLE]
    create.restype = wt.HANDLE
    h = create(str(path), 0x80010000, 0, None, 3, 0x00200000, None)
    if h == ct.c_void_p(-1).value:
        raise ct.WinError(ct.get_last_error())
    with os.fdopen(msvcrt.open_osfhandle(h, os.O_RDONLY | os.O_BINARY), 'rb') as stream:
        actual = os.fstat(stream.fileno())
        if (identity(actual) != identity(expected) or actual.st_nlink != 1 or
                hashlib.file_digest(stream, 'sha256').hexdigest() != digest):
            raise ValueError('source no longer matches')
        authorize(actual)
        disposition = kernel.SetFileInformationByHandle
        disposition.argtypes = [wt.HANDLE, ct.c_int, wt.LPVOID, wt.DWORD]
        delete = wt.BOOL(1)
        if not disposition(h, 4, ct.byref(delete), ct.sizeof(delete)):
            raise ct.WinError(ct.get_last_error())
    if os.path.lexists(path):
        raise RuntimeError('removal not confirmed')


def actions(task, files, approved, now):
    for path in files:
        check_dir(path.parent)
        st = regular(path)
        if now - st.st_mtime < 48 * 3600:
            continue
        key = path.relative_to(ROOT).as_posix()
        if key in approved:
            item = approved[key]
            if not isinstance(item, dict) or not isinstance(item.get('evidence'), dict):
                raise ValueError('invalid recording entry')
            if sha(task / 'MANIFEST.json') != item['manifest_sha256']:
                raise ValueError('manifest changed')
            verify_release(path, item)
            yield path, st, item
        elif (st.st_size >= 64 * 2**20 and not st.st_file_attributes & 2048 and
              any(path.with_name(n).is_file() for n in ('camera.json', 'M17.csv', 'm17-present.csv'))):
            yield path, st, None


def execute(scheduled):
    check_dir(ROOT)
    # Never mutate a task unless the report destination is safe too.
    if scheduled and os.path.lexists(ROOT / REPORT):
        regular(ROOT / REPORT)
    now = time.time()
    start_free = shutil.disk_usage(ROOT).free
    blocked = protect()
    queue = APP / 'approved-recordings.json'
    approved = {}
    if os.path.lexists(queue):
        check_dir(APP)
        approved = load_json(queue)
        if not isinstance(approved, dict):
            raise ValueError('invalid approval ledger')
    rows, failures, candidates, sizes = [], [], [], []
    # Track volume growth even when new tasks have not expired yet.
    previous = None
    if scheduled and (ROOT / REPORT).is_file():
        with (ROOT / REPORT).open(encoding='utf-8-sig') as old:
            match = re.search(r'free_after=(\d+)', old.read(2048))
            if match:
                previous = int(match[1])
    for task in sorted(ROOT.iterdir()):
        if not TASK.fullmatch(task.name) or not stat.S_ISDIR(task.lstat().st_mode):
            continue
        try:
            status = state(task, blocked, now)
            if status != 'expired':
                rows.append(f'- {task.name} · {status}')
                continue
            total, files, held = inventory(task)
            sizes.append((total, task.name))
            if held:
                rows.append(f'- {task.name} · worktree, link or pin')
                continue
            batch = list(actions(task, files, approved, now))
            rows.append(f'- {task.name} · expired · {len(batch)} candidates')
            candidates.extend((task, *row) for row in batch)
        except (ValueError, KeyError, TypeError, OSError, OverflowError) as exc:
            failures.append(f'- {task.name} · {type(exc).__name__} · held')
    budget, saved, deleted, compressed = 16 * GIB, 0, 0, 0
    deadline = time.monotonic() + 900
    results = []
    candidates.sort(key=lambda x: (x[3] is None, x[2].st_mtime_ns))
    for task, path, st, release in candidates:
        name = path.relative_to(ROOT).as_posix()
        if not scheduled:
            rows.append(f"- {name} · would {'retire' if release else 'compress'}")
            continue
        if time.monotonic() >= deadline or st.st_size > budget:
            rows.append(f'- {name} · deferred')
            continue
        try:
            if state(task, protect(), time.time()) != 'expired':
                raise ValueError('new hold')
            check_dir(path.parent)
            if identity(regular(path)) != identity(st):
                raise ValueError('changed')
            before = allocation(path)
            budget -= st.st_size
            if release:
                if sha(task / 'MANIFEST.json') != release['manifest_sha256']:
                    raise ValueError('manifest changed')
                verify_release(path, release)
                retire(path, st, release['sha256'], lambda current: confirm(task, path, release, current))
                journal(name, release['sha256'], 'retired')
                deleted += 1
                saved += before
                results.append(f'- RETIRED {name} · {before} bytes')
            else:
                compact_one(path, st)
                delta = before - allocation(path)
                saved += delta
                compressed += 1
                results.append(f'- COMPRESSED {name} · {delta} bytes')
        except (ValueError, KeyError, OSError, RuntimeError, subprocess.SubprocessError) as exc:
            failures.append(f'- {name} · {type(exc).__name__} · check required')
    end_free = shutil.disk_usage(ROOT).free
    run = dt.datetime.now().isoformat(timespec='seconds')
    summary = [f"# Scratch maintenance {run} · {'scheduled' if scheduled else 'dry run'}",
               f"script_sha256={sha(Path(__file__))}",
               f"retired={deleted} compressed={compressed} errors={len(failures)}",
               f"saved_bytes={saved} free_before={start_free} free_after={end_free}"]
    if end_free < 100 * GIB:
        summary.append('WARNING · under 100 GiB free on E')
    if previous and previous - end_free > 5 * GIB:
        summary.append(f'WARNING · E free space fell {(previous-end_free)/GIB:.2f} GiB since last run')
    report = summary + ['## Results', *results, '## Errors', *failures,
                        '## Largest expired tasks (logical GiB, includes shared copies)']
    report.extend(f'- {name} · {size/GIB:.2f}' for size, name in sorted(sizes, reverse=True)[:12])
    report += ['## Inventory', *rows]
    print('\n'.join(summary if scheduled else report))
    if scheduled:
        destination = ROOT / REPORT
        if os.path.lexists(destination):
            regular(destination)
        temp = ROOT / f'.cleanup-{os.getpid()}.tmp'
        with temp.open('x', encoding='utf-8') as stream:
            stream.write('\n'.join(report) + '\n')
        temp.replace(destination)
    return int(bool(failures))


def main():
    parser = argparse.ArgumentParser(allow_abbrev=False)
    parser.add_argument('--scheduled', action='store_true', help='bounded maintenance, never a directory purge')
    args = parser.parse_args()
    return execute(args.scheduled)


if __name__ == '__main__':
    raise SystemExit(main())

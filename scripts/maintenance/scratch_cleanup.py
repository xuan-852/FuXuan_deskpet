#!/usr/bin/env python3
"""Scratch cleanup + worktree/growth report.

Usage:
  python scratch_cleanup.py            # dry-run: list only
  python scratch_cleanup.py --apply    # delete expired scratch dirs (with MANIFEST.json)

Rules:
- Only touches direct children of SCRATCH_ROOT that contain MANIFEST.json with an
  expired "expires" (ISO date). Dirs without a manifest are only REPORTED, never deleted.
- Never touches PROTECTED paths.
- Report goes to SCRATCH_ROOT/_cleanup_report.md (compact).
"""
import argparse, datetime, json, os, shutil, subprocess, sys

SCRATCH_ROOT = r"E:\FuXuanLab\scratch"
MAIN_REPO = r"D:\Unity\projects\Desktop_per_pro"
PROTECTED = [r"E:\codex-formal-l2\FuXuan-MjWarp-Base", r"D:\DesktopPetData",
             r"E:\FuXuanLab\agent-collab", r"E:\_FuXuan_Archive"]
STALE_WORKTREE_DAYS = 3
GROWTH_ROOTS = [r"E:\FuXuanLab", r"E:\codex-formal-l2", r"D:\Unity\projects"]
GROWTH_WARN_GB = 5


def is_protected(p):
    p = os.path.normcase(os.path.abspath(p))
    return any(p.startswith(os.path.normcase(x)) for x in PROTECTED)


def dir_size(p):
    t = 0
    for r, _, fs in os.walk(p):
        for f in fs:
            try:
                t += os.path.getsize(os.path.join(r, f))
            except OSError:
                pass
    return t


def gb(b):
    return f"{b / 2**30:.2f}G"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--apply", action="store_true")
    a = ap.parse_args()
    now = datetime.datetime.now()
    out = [f"# Cleanup report {now:%Y-%m-%d %H:%M} ({'APPLY' if a.apply else 'DRY-RUN'})", ""]
    os.makedirs(SCRATCH_ROOT, exist_ok=True)

    out.append("## scratch")
    for e in sorted(os.scandir(SCRATCH_ROOT), key=lambda x: x.name):
        if not e.is_dir() or e.name.startswith("_"):
            continue
        mf = os.path.join(e.path, "MANIFEST.json")
        if is_protected(e.path):
            out.append(f"- SKIP protected {e.name}")
            continue
        if not os.path.exists(mf):
            out.append(f"- VIOLATION no manifest: {e.name} ({gb(dir_size(e.path))})")
            continue
        try:
            exp = datetime.datetime.fromisoformat(json.load(open(mf, encoding="utf-8-sig"))["expires"])
        except Exception as ex:
            out.append(f"- BAD manifest {e.name}: {ex}")
            continue
        if exp < now:
            sz = dir_size(e.path)
            if a.apply:
                shutil.rmtree(e.path, ignore_errors=True)
                out.append(f"- DELETED {e.name} ({gb(sz)}, expired {exp:%Y-%m-%d})")
            else:
                out.append(f"- WOULD DELETE {e.name} ({gb(sz)}, expired {exp:%Y-%m-%d})")
        else:
            out.append(f"- keep {e.name} (expires {exp:%Y-%m-%d})")

    out += ["", "## worktrees (report only)"]
    try:
        r = subprocess.run(["git", "-C", MAIN_REPO, "worktree", "list", "--porcelain"],
                           capture_output=True, text=True, timeout=60).stdout
        for blk in r.strip().split("\n\n")[1:]:
            path = next((l[9:] for l in blk.splitlines() if l.startswith("worktree ")), "")
            ts = subprocess.run(["git", "-C", path, "log", "-1", "--format=%ct"],
                                capture_output=True, text=True, timeout=30).stdout.strip()
            age = (now.timestamp() - int(ts)) / 86400 if ts.isdigit() else -1
            flag = "STALE" if age > STALE_WORKTREE_DAYS else "ok"
            out.append(f"- {flag} {path} (last commit {age:.1f}d ago)")
    except Exception as ex:
        out.append(f"- error: {ex}")

    out += ["", "## growth (>%dG vs last run)" % GROWTH_WARN_GB]
    sp = os.path.join(SCRATCH_ROOT, "_sizes.json")
    prev = json.load(open(sp)) if os.path.exists(sp) else {}
    cur = {}
    for root in GROWTH_ROOTS:
        if not os.path.isdir(root):
            continue
        for e in os.scandir(root):
            if e.is_dir(follow_symlinks=False) and not is_protected(e.path):
                cur[e.path] = dir_size(e.path)
    for k, v in cur.items():
        if k in prev and v - prev[k] > GROWTH_WARN_GB * 2**30:
            out.append(f"- WARN {k} +{gb(v - prev[k])} -> {gb(v)}")
    json.dump(cur, open(sp, "w"))

    rp = os.path.join(SCRATCH_ROOT, "_cleanup_report.md")
    open(rp, "w", encoding="utf-8").write("\n".join(out) + "\n")
    print("\n".join(out[:40]))


if __name__ == "__main__":
    sys.exit(main())

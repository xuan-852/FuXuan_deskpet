"""Local release evidence, not a signature. Never export or commit a build's proof files."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from datetime import datetime

ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT / "code/desktop_unity/Assets"
ENGINE = r"engine-[a-f0-9]{32}"
NEXT = r"next-[a-f0-9]{32}"
PLUGIN = "FuXuan.Next.dll"


def require(ok, why):
    if not ok:
        raise ValueError(why)


def regular(path):
    require(path.is_file(), f"missing evidence {path.name}")
    for item in (path, *path.parents):
        require(not getattr(item.lstat(), "st_file_attributes", 0) & 1024 and not item.is_symlink(),
                "redirected release evidence")
    return path


def digest(path):
    return hashlib.sha256(regular(path).read_bytes()).hexdigest()


def sources():
    # Include editor-only tests and local compilation inputs. No source bytes, secrets or
    # per-file hashes are written to receipts. Artifacts never live in these directories.
    for folder in [ROOT / "FuXuanNext", ASSETS / "Scripts", ASSETS / "Editor",
                   ASSETS / "StreamingAssets/Profiles"]:
        for p in folder.rglob("*"):
            if p.suffix.lower() in {".cs", ".asmdef", ".asmref", ".yaml", ".ps1", ".py"} and p.is_file():
                yield p
    yield ROOT / "build.ps1"
    yield ROOT / "scripts/daily/InstallMotion.ps1"
    yield Path(__file__).resolve()


def fingerprint():
    accumulator = hashlib.sha256()
    for p in sorted(sources(), key=lambda x: x.as_posix()):
        accumulator.update(p.relative_to(ROOT).as_posix().encode() + b"\0")
        accumulator.update(hashlib.sha256(p.read_bytes()).digest())
    return accumulator.hexdigest()


def text(path):
    return regular(path).read_text(encoding="utf-8-sig").strip()


def validate_task(folder):
    manifest = json.loads(text(folder.parent / "MANIFEST.json"))
    require(manifest.get("owner") and manifest.get("task") and
            datetime.fromisoformat(manifest["expires"]) > datetime.now(), "expired or incomplete task")
    require(re.fullmatch(ENGINE, folder.name), "unexpected build directory")


def check_xml(path):
    root = ET.parse(regular(path)).getroot()
    tests = list(root.iter("test-case"))
    require(root.tag == "test-run" and root.get("result") in {"Passed", "Skipped:Ignored"} and
            root.get("failed") == "0" and root.get("inconclusive") == "0" and
            int(root.get("total", "0")) == len(tests) and
            int(root.get("passed", "0")) == sum(t.get("result") == "Passed" for t in tests) and
            all(t.get("result") in {"Passed", "Skipped"} for t in tests), "incomplete or failing EditMode suite")
    passed = [t.get("fullname", "") for t in tests if t.get("result") == "Passed"]
    for suite, case in [("NextWorkspaceTests.", ""), ("R52ContinuityTests.", "nextflow"),
                        ("NextResidentTests.YamlChangesOnlyDeclaredRolesAndExecutesOneDecisionPerTick", "nextflow")]:
        require(any(suite in name and case in name for name in passed), f"missing passing {suite}{case}")
    return len(passed)


def build_record(folder, mode, source, dependency):
    validate_task(folder)
    require(dependency.parent == folder.parent, "evidence must be a sibling from the same task")
    portable = text(folder / "portable-check/COMPLETE")
    require(re.fullmatch(r"NEXT_PORTABLE sources=[1-9]\d* families=[1-9]\d*", portable),
            "missing portable family check")
    record = dict(version=1, mode=mode, source=source, plugin=digest(folder / PLUGIN),
                  portable=portable, dependency=dependency.name)
    if mode == "Tests":
        require(re.fullmatch(NEXT, dependency.name) and text(dependency / "COMPLETE") == "tests=True",
                "missing independent .NET -Verify run")
        report = folder / "tests.xml"
        require(report.stat().st_mtime >= (folder / "portable-check/COMPLETE").stat().st_mtime,
                "stale tests.xml")
        record.update(passed=check_xml(report), edit=digest(report),
                      independent=digest(dependency / "results.txt"), replay=digest(dependency / "replay.json"))
    elif mode == "Player":
        tests = verify(dependency, "Tests", source)
        require(tests["plugin"] == record["plugin"] and tests["portable"] == portable,
                "test and Player components differ")
        data = folder / "Player/DesktopPet_Data"
        require(digest(data / "Managed" / PLUGIN) == record["plugin"], "Player plugin changed")
        profile = "StreamingAssets/Profiles/nextflow.yaml"
        require(digest(data / profile) == digest(ASSETS / profile), "Player profile changed")
        record.update(tests=digest(dependency / "evidence.json"),
                      unity=digest(data / "Managed/Assembly-CSharp.dll"), profile=digest(data / profile))
    else:
        raise ValueError("unsupported evidence mode")
    return record


def verify(folder, mode, source):
    saved = json.loads(text(folder / "evidence.json"))
    require(saved["source"] == source and saved["mode"] == mode, "build inputs changed or wrong evidence mode")
    expected = NEXT if mode == "Tests" else ENGINE
    require(re.fullmatch(expected, saved["dependency"]), "invalid evidence reference")
    record = build_record(folder, mode, source, folder.parent / saved["dependency"])
    require(saved == record, "evidence / payload mismatch")
    require(text(folder / "COMPLETE") == f"{mode} {record['plugin'].upper()}", "missing completion stamp")
    return saved


def check_revision(revision):
    require(re.fullmatch("[0-9a-fA-F]{7,40}", revision), "invalid revision")
    def git(*args):
        return subprocess.check_output(["git", "-C", str(ROOT), *args], text=True).strip()
    commit = git("rev-parse", "--verify", revision + "^{commit}")
    require(git("rev-parse", "HEAD") == commit, "release must be built at the named commit")
    require(not git("status", "--porcelain", "--untracked-files=normal", "--",
                    "FuXuanNext", "code/desktop_unity/Assets/Scripts", "code/desktop_unity/Assets/Editor",
                    "code/desktop_unity/Assets/StreamingAssets/Profiles", "build.ps1",
                    "scripts/governance", "scripts/daily/InstallMotion.ps1", "scripts/daily/publish_daily.ps1"),
            "commit changed assembly or gate sources before publishing")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="action", required=True)
    sub.add_parser("fingerprint")
    for action in ("tests", "player", "seal"):
        p = sub.add_parser(action)
        p.add_argument("folder", type=Path)
        if action == "seal":
            p.add_argument("mode", choices=["Tests", "Player"])
            p.add_argument("before")
            p.add_argument("dependency", type=Path)
        if action == "player":
            p.add_argument("--revision")
    args = parser.parse_args()
    source = fingerprint()
    if args.action == "fingerprint":
        print(source)
        return
    folder = args.folder.absolute()
    if args.action == "seal":
        require(source == args.before, "build inputs changed during verification")
        record = build_record(folder, args.mode, source, args.dependency.absolute())
        with (folder / "evidence.json").open("x", encoding="utf-8") as out:
            json.dump(record, out, sort_keys=True)
    else:
        verify(folder, args.action.title(), source)
        if getattr(args, "revision", None):
            check_revision(args.revision)
    print("Verified", args.action, "evidence", folder.name)


if __name__ == "__main__":
    try:
        main()
    except (ValueError, TypeError, KeyError, OSError, ET.ParseError, subprocess.CalledProcessError) as exc:
        sys.exit(f"Invalid architecture evidence: {exc}")

"""Developer entry point. 'check' is offline. Only 'status' reads the local installation."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys

import catalog
from component_runtime_report import activity_errors

HERE, ROOT = catalog.HERE, catalog.ROOT
PORTS = dict(executor="machine/phase-clock", planner="self/strategy", workspace="desktop/clearance",
             coordinator="body/coordination", motion="motion/worker", commit="body/presented")
GUIDES = ("README.md", "AGENTS.md", "docs/code-truth-architecture.md", "FuXuanNext/README.md")
POINTERS = ("CLAUDE.md", "GEMINI.md", ".github/copilot-instructions.md")
require = catalog.require


def git(*args, cwd=ROOT):
    return subprocess.check_output(["git", *args], cwd=cwd, encoding="utf-8").strip()


def baseline():
    return catalog.read(HERE / "release.json")


def verify_baseline(pin, profile, rows):
    label = re.fullmatch(r"R(\d+)-([0-9a-f]{7,40})", pin["release"])
    require(label and re.fullmatch("[a-f0-9]{40}", pin["source"]) and pin["source"].startswith(label[2]),
            "daily release identifier differs from source")
    for key in ("kernel", "build"):
        require(re.fullmatch("[0-9a-f]{32}", pin[key]), f"invalid {key} identifier")
    require(pin["profile"] == profile.stem and pin["installedProfile"] == "daily",
            "unexpected daily profile mapping")
    require(hashlib.sha256(profile.read_bytes()).hexdigest() == pin["profileSha256"],
            "release YAML changed; create a separate trial profile for experiments")
    require(len(rows) == pin["components"], "release component count has drifted")
    owners = {p: node["component"] for node in rows for p in node["outputs"]}
    for key, port in PORTS.items():
        require(pin[key] == owners[port], f"release owner mismatch for {port}")


def verify_guides(pin, root=ROOT):
    for name in GUIDES:
        doc = (root / name).read_text(encoding="utf-8-sig")
        require("next-development.md" in doc and "scripts/governance/next.py status" in doc and
                "release.json" in doc and "next-components.md" in doc, f"{name}: missing shared entry")
        require(not re.search(r"日用仍为\s*R\d+|^## R\d+ 整机开发入口", doc, re.M),
                f"{name}: remove competing daily version instructions")
    readme = (root / "README.md").read_text(encoding="utf-8").split("##", 1)[0]
    require(f"**{pin['release'].split('-')[0]} · NextFlow**" in readme and
            f"{pin['components']} 个组件" in readme and f"/{pin['profile']}.yaml)" in readme,
            "README release header differs from the verified baseline")
    for name in POINTERS:
        pointer = root / name
        links = re.findall(r"\]\(([^)]+)\)", pointer.read_text(encoding="utf-8-sig"))
        require(any((pointer.parent / link).resolve() == root / "AGENTS.md" for link in links),
                f"{name}: must link to the shared AGENTS.md")
    require((root / "docs/governance/next-development.md").is_file(), "missing developer guide")


def check(base):
    # Diff covers committed changes, index and working copy. A missing base is an error.
    resolved = git("rev-parse", "--verify", "--end-of-options", base + "^{commit}")
    require(subprocess.run(["git", "merge-base", "--is-ancestor", resolved, "HEAD"], cwd=ROOT).returncode == 0,
            "base is not an ancestor; choose a current checkout or the correct review base")
    pin = baseline()
    verify_baseline(pin, catalog.PROFILE, catalog.read(catalog.SNAPSHOT))
    verify_guides(pin)
    if catalog.main(["--check"]):
        raise ValueError("component map validation failed")
    for args in ([str(HERE / "changes.py"), "--base", resolved],
                 ["scripts/test/test_component_runtime_report.py"],
                 ["-m", "unittest", "discover", "-s", "scripts/governance", "-p", "test_*.py"]):
        subprocess.run([sys.executable, "-B", *args], cwd=ROOT, check=True)
    print(f"Offline gates passed against {base}. No Player or visual claim.")


def verify_live(pin, report, now):
    require(report["profile"] == pin["installedProfile"] and report["executor"] == pin["executor"] and
            all(report[key] == pin[key] for key in ("build", "kernel")), "live build / kernel mismatch")
    age = (now - datetime.fromisoformat(report["utc"].replace("Z", "+00:00"))).total_seconds()
    require(-1 <= age <= 15, "stale runtime heartbeat")
    signals = report["signals"]
    require(signals["decision"]["status"] == pin["planner"] and
            signals["motor-provider"]["status"] == pin["motion"] and
            signals["startup-health"]["status"] == "ready", "decision, motor or startup not ready")
    require(len(report["clocks"]) == len(catalog.PHASES) and all(
        c["completed"] > 0 and c["failed"] == 0 for c in report["clocks"]), "incomplete phase execution")


def live(pin):
    require(os.name == "nt", "live inspection requires local Windows; use check for offline validation")
    cmd = ("[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false);"
           "ConvertTo-Json -Compress -InputObject @(Get-Process DesktopPet -ErrorAction SilentlyContinue | "
           "Select-Object Id,Path,@{Name='Start';Expression={$_.StartTime.ToUniversalTime().ToString('o')}})")
    procs = json.loads(subprocess.check_output(["powershell.exe", "-NoProfile", "-NonInteractive",
                                                "-Command", cmd], encoding="utf-8-sig"))
    require(len(procs) == 1, "expected exactly one daily Player; close other test sessions before live audit")
    proc = procs[0]
    exe = Path(proc["Path"])
    print(f"Process {proc['Id']}  {exe}")
    require(exe == Path("E:/FuXuanDaily") / pin["release"] / "DesktopPet.exe", "unexpected daily process")
    installed = exe.parent / "DesktopPet_Data/StreamingAssets/Profiles/daily.yaml"
    require(hashlib.sha256(installed.read_bytes()).hexdigest() == pin["profileSha256"], "installed YAML drift")
    report = catalog.read(Path(os.environ["LOCALAPPDATA"]) / "FuXuan/DailyData/runtime-assembly.json")
    require(datetime.fromisoformat(report["utc"].replace("Z", "+00:00")) >= datetime.fromisoformat(proc["Start"]),
            "runtime report predates the process")
    verify_live(pin, report, datetime.now(timezone.utc))
    profile = catalog.parse_yaml(installed.read_text(encoding="utf-8-sig"))
    catalog.same_graph(catalog.read(catalog.SNAPSHOT), catalog.from_report(report, profile))
    require(not activity_errors(report, profile), "live pose / motor chain incomplete")
    print(f"Live {report['utc']}  {report['build']}  {report['kernel']}  "
          f"{len(report['components'])} components / {len(report['clocks'])} phases. Activity observed.")


def status():
    pin = baseline()
    print(f"Baseline {pin['release']}  {pin['profile']}.yaml -> daily.yaml  {pin['components']} components")
    print(" / ".join(pin[k] for k in PORTS))
    print(f"Source {ROOT}  {git('branch','--show-current')}  {git('rev-parse','--short','HEAD')}")
    worktrees = git("worktree", "list", "--porcelain").split("\n\n")
    primary = Path(worktrees[0].splitlines()[0].removeprefix("worktree "))
    if primary.resolve() != ROOT:
        print(f"Separate primary checkout {primary}  {git('branch','--show-current',cwd=primary)}  "
              f"{git('rev-parse','--short','HEAD',cwd=primary)}. Do not edit across worktrees.")
    require(Path(git("rev-parse", "--show-toplevel", cwd=Path.cwd())).resolve() == ROOT,
            "command run from a different checkout; change to the displayed source root")
    main = git("rev-parse", "--verify", "origin/main")
    counts = git("rev-list", "--left-right", "--count", f"{main}...HEAD").split()
    print(f"Cached origin/main {main[:8]}  behind {counts[0]}  ahead {counts[1]}  "
          f"changed paths {len(git('status','--porcelain').splitlines())}")
    require(counts[0] == "0", "checkout behind origin/main; choose a current branch without disturbing other work")
    verify_baseline(pin, catalog.PROFILE, catalog.read(catalog.SNAPSHOT))
    live(pin)



def candidate(folder, report_path, revision, build, kernel):
    """Require the isolated clean startup from this exact Player, not the current daily heartbeat."""
    import proof
    folder, report_path = folder.absolute(), report_path.absolute()
    proof.verify(folder, "Player", proof.fingerprint())
    proof.check_revision(revision)
    check(baseline()["source"])
    data = report_path.parent
    require(data.parent == folder.parent and report_path.name == "runtime-assembly.json",
            "expected a report from the same scratch task")
    proof.regular(data / ".test_mode")
    case = catalog.read(proof.regular(data / "case.json"))
    require(case.get("engine") == folder.name and case.get("mode") == "boot" and
            case.get("scenario") == "clean" and case.get("profile") == catalog.PROFILE.stem,
            "run the clean NextFlow startup against this candidate")
    report = catalog.read(proof.regular(report_path))
    require(report_path.stat().st_mtime >= (folder / "COMPLETE").stat().st_mtime and
            report["profile"] == case["profile"] and report["build"] == build and report["kernel"] == kernel,
            "isolated assembly does not match the Player")
    profile = catalog.parse_yaml(catalog.PROFILE.read_text(encoding="utf-8-sig"))
    catalog.same_graph(catalog.read(catalog.SNAPSHOT), catalog.from_report(report, profile))
    require(not activity_errors(report, profile), "incomplete isolated activity")
    snapshots = catalog.read(proof.regular(data / "startup.json"))
    require(snapshots["scenario"] == "clean" and snapshots["profile"] == case["profile"] and
            len(snapshots["snapshots"]) >= 3 and all(row["build"] == build for row in snapshots["snapshots"]),
            "missing isolated progress for this build")
    sys.path.insert(0, str(ROOT / "scripts/daily"))
    import boot_replay
    boot_replay.verify(data)
    print("Matched Player, independent, portable, Editor and isolated runtime evidence.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    sub.add_parser("status")
    gate = sub.add_parser("check")
    gate.add_argument("--base", default="origin/main")
    release = sub.add_parser("candidate", help="internal gate called by publish_daily.ps1")
    for field in ("folder", "report"):
        release.add_argument(field, type=Path)
    for field in ("revision", "build", "kernel"):
        release.add_argument(field)
    args = parser.parse_args()
    if args.command == "check":
        require(Path(git("rev-parse", "--show-toplevel", cwd=Path.cwd())).resolve() == ROOT,
                "command run from a different checkout")
    if args.command == "status":
        status()
    elif args.command == "candidate":
        candidate(args.folder, args.report, args.revision, args.build, args.kernel)
    else:
        check(args.base)


if __name__ == "__main__":
    try:
        main()
    except (KeyError, ValueError, TypeError, OSError, subprocess.CalledProcessError) as exc:
        sys.exit(f"Next governance: {exc}")

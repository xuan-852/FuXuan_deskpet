"""Read an R33 assembly snapshot. No access to the user's conversations or desktop."""
import argparse
from collections import Counter
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import sys


def validate(report, manifest):
    nodes = report["components"]
    observed = Counter(node["component"] for node in nodes)
    planned = Counter(manifest["components"])
    # R33 players ran schema 1 directly. New players report the three
    # compatibility providers explicitly, without changing archived profiles.
    bindings = ("sensor.m15", "continuity.r33", "hands.r33")
    if manifest.get("schema") == 1 and "sense.desktop" in planned and any(n in observed for n in bindings):
        planned.update(bindings)
    errors = []
    if observed != planned or any(n != 1 for n in observed.values()):
        errors.append(f"profile mismatch: missing {list(planned-observed)}, extra {list(observed-planned)}")
    ports = set()
    for node in nodes:
        name = node["component"]
        for source in node["inputs"]:
            if source not in ports:
                errors.append(f"{name} needs {source} before it runs")
        if node["output"] in ports:
            errors.append(f"duplicate port {node['output']}")
        ports.add(node["output"])
        if node["failed"]:
            errors.append(f"{name} failed")
        if node["domain"] in ("Startup", "Window", "Services") and node["runs"] != 1:
            errors.append(f"{name} did not mount exactly once")
    return errors


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", nargs="?", type=Path, default=Path(os.getenv("LOCALAPPDATA", ".")) /
                        "FuXuan/DailyData/runtime-assembly.json")
    parser.add_argument("--profiles", type=Path, default=Path(__file__).resolve().parents[2] /
                        "code/desktop_unity/Assets/StreamingAssets/Profiles")
    parser.add_argument("--live", action="store_true", help="also require a recent heartbeat")
    parser.add_argument("--require-activity", action="store_true",
                        help="check the 3D sensing, thinking and pose path after warm-up")
    args = parser.parse_args()
    report = json.loads(args.report.read_text(encoding="utf-8-sig"))
    name = report["profile"]
    if not re.fullmatch("[a-z][a-z0-9_-]{0,47}", name):
        raise ValueError("invalid profile name")
    manifest = json.loads((args.profiles / f"{name}.json").read_text(encoding="utf-8-sig"))
    errors = validate(report, manifest)
    age = (datetime.now(timezone.utc) - datetime.fromisoformat(report["utc"].replace("Z", "+00:00"))).total_seconds()
    print(f"{name}   {report['build']}   {report['utc']}   age={age:.1f}s")
    if args.live and not -1 <= age <= 15:
        errors.append("stale heartbeat")
    for n in report["components"]:
        print(f"{n['domain']:14} {n['component']:32} {n['runs']:8}  -> {n['output']}")
    for key, item in sorted(report["signals"].items()):
        print(f"{key:20} {item['status']:34} {item['count']:8}")
    if args.require_activity:
        for port in ("desktop/sense", "intent/proposal", "body/presented"):
            if not any(n["output"] == port and n["runs"] > 0 for n in report["components"]):
                errors.append(f"no observed activity on {port}")
        if "motion.m17" in manifest["components"] and report["signals"].get("motor", {}).get("status") != "m17-presented":
            errors.append("M17 was selected but is not presenting")
    for msg in errors:
        print(msg, file=sys.stderr)
    return int(bool(errors))


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, KeyError, TypeError, ValueError) as err:
        sys.exit(f"Invalid snapshot: {err}")
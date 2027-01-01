"""Check component wiring and execution counters without reading desktop or chat content."""
import argparse
from collections import Counter
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import sys


def parse_yaml(text):
    """The schema 3 subset accepted by FxProfile.cs; no general YAML loader."""
    ids = []
    header = iter(("schema: 3", "components:"))
    reserved = {"null", "yes", "no", "true", "false", "on", "off"}
    for number, line in enumerate(re.split(r"\r\n?|\n", text), 1):
        if re.search(r"[\x00-\x1f\x7f-\x9f\u2028\u2029\ufeff]", line):
            raise ValueError(f"invalid YAML character on line {number}")
        line = re.split(r"(?:^| )#", line, maxsplit=1)[0].rstrip(" ")
        if not line:
            continue
        expected = next(header, None)
        if expected:
            if line != expected:
                raise ValueError(f"expected {expected!r} on YAML line {number}")
            continue
        match = re.fullmatch(r"  - ([A-Za-z_][A-Za-z0-9._-]{0,63})", line)
        if not match or match[1].lower() in reserved or match[1] in ids:
            raise ValueError(f"invalid or duplicate component on YAML line {number}")
        ids.append(match[1])
        if len(ids) > 256:
            raise ValueError("too many components")
    if not ids:
        raise ValueError("missing YAML components")
    return {"schema": 3, "components": ids}


def read_manifest(directory, name, schema):
    if not re.fullmatch("[a-z][a-z0-9_-]{0,47}", name):
        raise ValueError("invalid profile name")
    # Historical players have no schema in their reports and only consumed
    # JSON. Never silently compare a deployed YAML graph to its old JSON twin.
    if schema is not None and (type(schema) is not int or schema not in (1, 2, 3)):
        raise ValueError("unsupported profile schema")
    path = directory / (name + (".yaml" if schema == 3 else ".json"))
    with path.open("rb") as file:
        raw = file.read(65537)
    if len(raw) > 65536:
        raise ValueError("profile too large")
    text = raw.decode("utf-8-sig")
    if schema == 3:
        return parse_yaml(text)
    manifest = json.loads(text)
    if (type(manifest["schema"]) is not int or manifest["schema"] not in (1, 2)
            or (schema is not None and schema != manifest["schema"])):
        raise ValueError("JSON profile schema mismatch")
    return manifest


def outputs(node):
    return node.get("outputs", [node["output"]])


# R36 stamps a boundary according to the contract, independent of its ID.
BOUNDARIES = frozenset({
    "body/coordination",
    "desktop/sense", "resident/observed", "plan/snapshot", "plan/workspace",
    "plan/locomotion", "plan/goal", "body/goal", "body/submitted", "body/dispatch",
})


def valid_count(value):
    return type(value) is int and value >= 0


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
    declared = {p for node in nodes for p in outputs(node)}
    ports = set()
    for node in nodes:
        name = node["component"]
        optional = set(node.get("optionalInputs", []))
        for source in set(node["inputs"]) | optional:
            if source in optional and source not in declared:
                continue
            if source not in ports:
                errors.append(f"{name} needs {source} before it runs")
        provided = outputs(node)
        if not provided or provided[0] != node["output"]:
            errors.append(f"{name} has inconsistent outputs")
        for port in provided:
            if port in ports:
                errors.append(f"duplicate port {port}")
            ports.add(port)
        if "readers" in node:
            counts = node["readers"]
            if (not isinstance(counts, dict) or set(counts) != set(provided)
                    or any(not valid_count(v) for v in counts.values())):
                errors.append(f"invalid port counters on {name}")
        for counter in ("runs", "applied"):
            if counter in node and not valid_count(node[counter]):
                errors.append(f"invalid {counter} counter on {name}")
        if "boundary" in node:
            if type(node["boundary"]) is not bool:
                errors.append(f"invalid boundary on {name}")
            elif not node["boundary"] and any(
                    p in BOUNDARIES or p.startswith("unity/") for p in provided):
                errors.append(f"missing trusted boundary on {name}")
        implementation = node.get("implementation")
        if implementation is not None and (not isinstance(implementation, str) or not implementation.strip()):
            errors.append(f"invalid implementation on {name}")
        if node["failed"]:
            errors.append(f"{name} failed")
        if node["domain"] in ("Startup", "Window", "Services") and node["runs"] != 1:
            errors.append(f"{name} did not mount exactly once")
    return errors


def activity_errors(report, manifest):
    """Check observed contracts, including renamed providers and multi-output nodes."""
    errors = []
    writers = {port: node for node in report["components"] for port in outputs(node)}
    signals = report.get("signals", {})

    def status(key):
        return signals.get(key, {}).get("status")

    def check(port):
        node = writers.get(port)
        if (not node or not valid_count(node["runs"]) or not node["runs"]
                or node.get("ready") is False or node["failed"]):
            errors.append(f"no observed activity on {port}")

    for port in ("desktop/sense", "intent/proposal", "body/presented"):
        check(port)
    if manifest.get("schema") != 3:
        # Archived JSON players predate Resolve, capability and receipt ports.
        if "motion.m17" in manifest["components"] and status("motor") != "m17-presented":
            errors.append("M17 was selected but is not presenting")
        return errors

    if "health/startup" in writers or "health.startup50" in manifest["components"]:
        check("health/startup")
        if status("startup-health") != "ready":
            errors.append("live startup check has not confirmed progress across the whole body")
    for port in ("motion/worker", "resident/observed", "body/measured", "world/observation"):
        check(port)
    worker = writers.get("motion/worker")
    routed = worker is not None and "applied" in worker  # R36 has per-component usage counts.
    if worker and (routed or "motor-provider" in signals) and status("motor-provider") != worker["component"]:
        errors.append("motor-provider does not match the configured motion/worker")
    source = writers.get("pose/source")
    if source and "applied" in source and not source["applied"]:
        errors.append("pose/source was installed but never applied")

    # R35 reports the explicit M4 selection, but has no motor-request signal.
    # Falling back from an execution provider must never pass as this mode.
    motor = status("motor")
    requested = status("motor-request")
    if not routed and "motor-request" not in signals:
        requested = "observe-only" if motor == "m4-selected" else "execute"
    capability = status("motor-capability")
    state = status("motor-state")
    owner = status("motor-owner")
    commands = ("body/goal", "body/submitted", "body/dispatch")
    if requested == "observe-only":
        if (motor, owner, state, capability) != ("m4-selected", "m4", "matching", "observe-only"):
            errors.append("selected observation backend is not active")
        if any(writers.get(p, {}).get("runs", 0) for p in commands):
            errors.append("observation-only backend issued motor commands")
        return errors

    presenting = (owner, motor) in {("m17", "m17-presented"), ("provider", "provider-presented")}
    if requested != "execute" or capability != "execute" or state != "presented" or not presenting:
        errors.append("selected execution backend is not presenting")
    for port in ("plan/snapshot", "plan/life", "plan/workspace", "plan/locomotion", "plan/goal", *commands):
        check(port)
    if "body/coordination" in writers:
        for port in ("body/coordination", "pose/extra/poise", "pose/extra/brush39", "pose/extra/fixation"):
            check(port)
            if not writers.get(port, {}).get("applied"):
                errors.append(f"{port} was not applied")
        if status("body-transition") not in ("following", "settled"):
            errors.append("no committed arm handoff observation")
    # Commands can include out-of-cycle cancellations. Compare only the
    # three synchronous command ports, never their count to the plan clock.
    if all(p in writers for p in commands) and len({writers[p]["runs"] for p in commands}) != 1:
        errors.append("motor command and receipt counts differ")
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
    manifest = read_manifest(args.profiles, name, report.get("schema"))
    errors = validate(report, manifest)
    age = (datetime.now(timezone.utc) - datetime.fromisoformat(report["utc"].replace("Z", "+00:00"))).total_seconds()
    print(f"{name}   schema={manifest['schema']}   {report['build']}   {report['utc']}   age={age:.1f}s")
    if args.live and not -1 <= age <= 15:
        errors.append("stale heartbeat")
    if report.get("serviceDrops", 0):
        print(f"service receipts dropped: {report['serviceDrops']}", file=sys.stderr)
    for n in report["components"]:
        reads = n.get("readers", {})
        labels = [f"{p} (reads={reads[p]})" if p in reads else p for p in outputs(n)]
        status = "failed" if n["failed"] else "pending" if n.get("ready") is False else ""
        details = []
        if "applied" in n:
            details.append(f"applied={n['applied']}")
        if n.get("boundary"):
            details.append("boundary")
        if n.get("implementation"):
            details.append(n["implementation"])
        extra = f" [{', '.join(details)}]" if details else ""
        print(f"{n['domain']:14} {n['component']:32} {n['runs']:8} {status:7} -> {', '.join(labels)}{extra}")
    for key, item in sorted(report["signals"].items()):
        print(f"{key:20} {item['status']:34} {item['count']:8}")
    if args.require_activity:
        errors.extend(activity_errors(report, manifest))
    for msg in errors:
        print(msg, file=sys.stderr)
    return int(bool(errors))


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, KeyError, TypeError, ValueError) as err:
        sys.exit(f"Invalid snapshot: {err}")

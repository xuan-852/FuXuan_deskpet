"""Offline host assembly audit: counters and component codes only, no private content.

Usage: python audit_host.py <isolated_data_dir> <expected_unity_profile.yaml> [--require-activity]

Only two files are read:
  1. <isolated_data_dir>/runtime-assembly.json, after verifying a regular .test_mode marker
  2. the expected Unity profile file passed explicitly on the command line

Semantics follow scripts/test/component_runtime_report.py and FxGraph.cs / FxRuntime.cs:
  - runs: successful unit invocations. For Startup pose.* factories it only proves mounting.
  - readers: downstream Slot.Read() calls. Factory attachment increments it; it is not application.
  - applied: explicit host usage callback (pose writer/layer/candidate applied, factory consumed).
  - failed / ready: per-binding last fault and current published readiness.

Missing evidence is reported as "unknown" (never as failure or success). Hard failures are
explicit failed=True nodes, present-but-invalid counters/readers, duplicate IDs/ports,
missing required wiring, untrusted boundary claims, mount-domain runs != 1, or clock failures.
"""
import argparse
from collections import Counter, defaultdict
import json
import os
from pathlib import Path
import re
import sys

SCHEMA_VERSION = 1
MAX_PROFILE_BYTES = 65536
MAX_COMPONENTS = 256
MAX_REPORT_BYTES = 16 * 1024 * 1024
MAX_LIST = 256

RE_YAML_ID = re.compile(r"^[A-Za-z_][A-Za-z0-9._-]{0,63}$")
RE_PORT = re.compile(r"^[A-Za-z][A-Za-z0-9./_-]{0,95}$")
RESERVED = {"null", "yes", "no", "true", "false", "on", "off"}

# FxDomain order in FxGraph.cs (Startup..Services are mounted once per machine).
KNOWN_DOMAINS = (
    "Startup", "Window", "Services", "Observe", "Think", "Resolve",
    "Command", "Present", "ServiceResult",
)
MOUNT_DOMAINS = frozenset(KNOWN_DOMAINS[:3])

# Same boundary contracts as scripts/test/component_runtime_report.py.
BOUNDARIES = frozenset({
    "body/coordination",
    "desktop/sense", "resident/observed", "plan/snapshot", "plan/workspace",
    "plan/locomotion", "plan/goal", "body/goal", "body/submitted", "body/dispatch",
})

# Signal names declared by FxRuntime / FxRuntime.Daily / StartupHealth50. Unknown signal
# names are counted only and never echoed; raw signal status strings are never emitted.
KNOWN_SIGNAL_KEYS = frozenset({
    "workspace", "motor-provider", "motor-request", "motor", "decision", "observer",
    "bridge-transport", "tools", "exhibit", "motor-owner", "motor-state", "motor-reason",
    "motor-attempts", "motor-capability", "motor-startup", "motor-startup-block",
    "motor-startup-last", "motor-startup-failure", "motor-startup-retries", "surface",
    "runtime-readiness", "body", "bridge", "hands", "hand-context", "sense",
    "observer-provider", "attention", "life", "dispatch", "submission", "activity",
    "body-transition", "motor-flow51", "rest-bearing", "context-look", "shared-glance",
    "startup-health", "startup-missing", "rig47",
})

SERVICE_ID_PREFIXES = ("services.", "chat.", "memory.", "tools.", "tasks.", "bridge.", "runtime.")


class AuditInputError(Exception):
    """Input precondition failure with a fixed, non-sensitive error code."""

    def __init__(self, code):
        super().__init__(code)
        self.code = code


def valid_count(value):
    return type(value) is int and value >= 0


def safe_component_id(value):
    return isinstance(value, str) and bool(RE_YAML_ID.fullmatch(value)) and value.lower() not in RESERVED


def safe_port(value):
    return isinstance(value, str) and bool(RE_PORT.fullmatch(value))


def _is_link_or_reparse(path):
    try:
        st = os.lstat(path)
    except OSError:
        return False
    return path.is_symlink() or bool(getattr(st, "st_file_attributes", 0) & 0x400)


def _read_bytes(path, limit, too_large_code, missing_code):
    if _is_link_or_reparse(path) or not path.is_file():
        raise AuditInputError(missing_code)
    try:
        with path.open("rb") as handle:
            raw = handle.read(limit + 1)
    except OSError:
        raise AuditInputError(missing_code)
    if not raw or len(raw) > limit:
        raise AuditInputError(too_large_code)
    return raw


def parse_profile_text(text):
    """Parse the strict schema 3 YAML subset (same rules as FxProfile.ParseYaml)."""
    if not isinstance(text, str) or len(text.encode("utf-8")) > MAX_PROFILE_BYTES:
        raise AuditInputError("profile_size")
    ids = []
    header = 0
    expected_header = ("schema: 3", "components:")
    for number, line in enumerate(re.split(r"\r\n?|\n", text), 1):
        if re.search(r"[\x00-\x1f\x7f-\x9f\u2028\u2029\ufeff]", line):
            raise AuditInputError("profile_invalid_yaml")
        if "#" in line:
            idx = line.index("#")
            if idx == 0 or line[idx - 1] == " ":
                line = line[:idx]
        line = line.rstrip(" ")
        if not line:
            continue
        if header < 2:
            if line != expected_header[header]:
                raise AuditInputError("profile_invalid_yaml")
            header += 1
            continue
        if not line.startswith("  - "):
            raise AuditInputError("profile_invalid_yaml")
        cid = line[4:]
        if not safe_component_id(cid):
            raise AuditInputError("profile_invalid_component_id")
        if cid in ids:
            raise AuditInputError("profile_duplicate_component")
        ids.append(cid)
        if len(ids) > MAX_COMPONENTS:
            raise AuditInputError("profile_too_many_components")
    if header != 2 or not ids:
        raise AuditInputError("profile_invalid_yaml")
    return {"schema": 3, "components": ids}


def load_inputs(data_dir, profile_path):
    """Read only .test_mode-gated runtime-assembly.json and the given profile file."""
    data_dir = Path(data_dir)
    if _is_link_or_reparse(data_dir) or not data_dir.is_dir():
        raise AuditInputError("invalid_data_dir")
    marker = data_dir / ".test_mode"
    if _is_link_or_reparse(marker) or not marker.is_file():
        raise AuditInputError("missing_test_mode")

    raw_report = _read_bytes(
        data_dir / "runtime-assembly.json", MAX_REPORT_BYTES,
        "report_size", "missing_report",
    )
    try:
        report = json.loads(raw_report.decode("utf-8-sig"))
    except (UnicodeDecodeError, ValueError):
        raise AuditInputError("report_invalid_json")
    if not isinstance(report, dict) or not isinstance(report.get("components"), list):
        raise AuditInputError("report_invalid_structure")

    raw_profile = _read_bytes(
        Path(profile_path), MAX_PROFILE_BYTES, "profile_size", "missing_profile",
    )
    try:
        text = raw_profile.decode("utf-8-sig")
    except UnicodeDecodeError:
        raise AuditInputError("profile_invalid_utf8")
    manifest = parse_profile_text(text)
    return report, manifest


def _node_outputs(node):
    provided = node.get("outputs", None)
    if "outputs" not in node:
        return [node["output"]] if "output" in node else []
    return provided if isinstance(provided, list) else []


def _readers_info(node, provided):
    """Return (sum_or_none, status) where status is ok / missing / invalid."""
    if "readers" not in node:
        return None, "missing"
    counts = node["readers"]
    if not isinstance(counts, dict) or not all(isinstance(p, str) for p in provided):
        return None, "invalid"
    if set(counts) != set(provided) or not all(
            valid_count(v) for v in counts.values()):
        return None, "invalid"
    return sum(counts.values()), "ok"


def _node_state(node):
    failed = node.get("failed")
    runs = node.get("runs")
    ready = node.get("ready")
    if failed is True:
        return "failed"
    if type(failed) is not bool or not valid_count(runs):
        return "unknown"
    if runs == 0:
        return "never_ran"
    if ready is False:
        return "not_ready"
    if ready is not True:
        return "unknown"
    return "active"


def _chain_of(node, component_id):
    provided = [p for p in _node_outputs(node) if isinstance(p, str)]
    if component_id.startswith("pose.") or any(p.startswith("pose/") for p in provided):
        return "pose"
    domain = node.get("domain")
    if (domain in MOUNT_DOMAINS or component_id.startswith(SERVICE_ID_PREFIXES)
            or any(p.startswith("services/") for p in provided)):
        return "services"
    return "runtime"


def _capped(ids):
    return sorted(ids)[:MAX_LIST]


def _empty_group():
    return {
        "count": 0, "active": 0, "failed": 0, "not_ready": 0, "never_ran": 0, "unknown": 0,
        "applied_positive": 0, "applied_zero": 0, "applied_unknown": 0,
        "readers_positive": 0, "readers_zero": 0, "readers_unknown": 0,
        "assembly_only": 0, "consumption_unknown": 0,
        "assembly_only_ids": [], "applied_unknown_ids": [], "never_ran_ids": [], "failed_ids": [],
    }


def _group_node(group, node, cid):
    state = _node_state(node)
    group["count"] += 1
    group[state] += 1

    applied = node.get("applied")
    if valid_count(applied):
        group["applied_positive" if applied > 0 else "applied_zero"] += 1
    else:
        group["applied_unknown"] += 1

    provided = _node_outputs(node)
    read_sum, read_status = _readers_info(node, provided)
    if read_status != "ok":
        group["readers_unknown"] += 1
    else:
        group["readers_positive" if read_sum > 0 else "readers_zero"] += 1

    runs = node.get("runs")
    failed = node.get("failed")
    if failed is True and safe_component_id(cid):
        group["failed_ids"].append(cid)
    elif state == "never_ran" and safe_component_id(cid):
        group["never_ran_ids"].append(cid)
    elif valid_count(runs) and runs > 0 and failed is False:
        if not valid_count(applied) and safe_component_id(cid):
            group["applied_unknown_ids"].append(cid)
        if read_status != "ok":
            group["consumption_unknown"] += 1
        # A dynamic terminal like services.results can be called every
        # heartbeat with no downstream port and no explicit usage hook.
        elif (node.get("domain") in MOUNT_DOMAINS and applied == 0 and read_sum == 0
              and safe_component_id(cid)):
            group["assembly_only"] += 1
            group["assembly_only_ids"].append(cid)

    for key in ("assembly_only_ids", "applied_unknown_ids", "never_ran_ids", "failed_ids"):
        group[key] = _capped(group[key])


def _signal_status(signals, key):
    entry = signals.get(key) if isinstance(signals, dict) else None
    if not isinstance(entry, dict) or not valid_count(entry.get("count")):
        return None
    status = entry.get("status")
    return status if isinstance(status, str) and len(status) <= 64 else None


def _motor_signal_state(signals):
    if not isinstance(signals, dict):
        return "unknown"
    required = ("motor", "motor-capability", "motor-state", "motor-owner")
    values = {key: _signal_status(signals, key) for key in required}
    if any(v is None for v in values.values()):
        return "unknown"
    requested = _signal_status(signals, "motor-request")
    if requested is None:
        requested = "observe-only" if values["motor"] == "m4-selected" else "execute"
    owner, motor = values["motor-owner"], values["motor"]
    if requested == "observe-only":
        ok = (motor, owner, values["motor-state"], values["motor-capability"]) == (
            "m4-selected", "m4", "matching", "observe-only")
        return "ok" if ok else "mismatch"
    presenting = (owner, motor) in {("m17", "m17-presented"), ("provider", "provider-presented")}
    ok = (requested == "execute" and values["motor-capability"] == "execute"
          and values["motor-state"] == "presented" and presenting)
    return "ok" if ok else "mismatch"


def _startup_health_state(signals):
    status = _signal_status(signals, "startup-health")
    if status is None:
        return "unknown"
    if status == "ready":
        return "ok"
    if status == "starting":
        return "pending"
    return "attention"


def _summarize_clocks(report, integrity):
    raw = report.get("clocks")
    summary = {
        "reported": "clocks" in report, "status": "unknown", "phase_count": 0,
        "passes_total": 0, "completed_total": 0, "failed_passes_total": 0, "peak_us_max": 0,
        "running_count": 0, "invalid_entry_count": 0, "unknown_domain_count": 0,
        "failed_clock_domains": [],
    }
    if raw is None:
        if summary["reported"]:
            summary["invalid_entry_count"] = 1
            integrity.add("invalid_clocks_structure")
        return summary
    if not isinstance(raw, list):
        summary["invalid_entry_count"] = 1
        integrity.add("invalid_clocks_structure")
        return summary

    failed_domains = set()
    reported_domains = set()
    inconsistent = False
    for item in raw:
        if not isinstance(item, dict):
            summary["invalid_entry_count"] += 1
            continue
        passes, completed, failed = item.get("passes"), item.get("completed"), item.get("failed")
        peak, running = item.get("peakUs"), item.get("running")
        domain = item.get("domain")
        valid_nums = all(valid_count(v) for v in (passes, completed, failed))
        if not valid_nums or type(running) is not bool or not valid_count(peak):
            summary["invalid_entry_count"] += 1
            continue
        summary["phase_count"] += 1
        summary["passes_total"] += passes
        summary["completed_total"] += completed
        summary["failed_passes_total"] += failed
        summary["peak_us_max"] = max(summary["peak_us_max"], peak)
        if running:
            summary["running_count"] += 1
        if passes - completed != failed + int(running):
            inconsistent = True
        if domain in KNOWN_DOMAINS:
            if domain in reported_domains:
                summary["invalid_entry_count"] += 1
            reported_domains.add(domain)
            if failed > 0:
                failed_domains.add(domain)
        else:
            summary["unknown_domain_count"] += 1

    summary["failed_clock_domains"] = sorted(failed_domains)
    if summary["failed_passes_total"] > 0:
        summary["status"] = "failed"
        integrity.add("clock_passes_failed")
    elif inconsistent:
        summary["status"] = "failed"
        integrity.add("clock_passes_inconsistent")
    elif summary["invalid_entry_count"] > 0 or summary["phase_count"] == 0:
        summary["status"] = "unknown"
        if summary["invalid_entry_count"] > 0:
            integrity.add("invalid_clocks_entries")
    else:
        summary["status"] = "ok"
    return summary


class _Integrity:
    """Fixed failure codes mapped to counts and safe component IDs only."""

    def __init__(self):
        self.counts = Counter()
        self.components = defaultdict(set)

    def add(self, code, cid=None):
        self.counts[code] += 1
        if safe_component_id(cid):
            self.components[code].add(cid)

    def as_dict(self):
        return {
            "ok": sum(self.counts.values()) == 0,
            "total_findings": sum(self.counts.values()),
            "codes": {k: self.counts[k] for k in sorted(self.counts)},
            "component_ids": {
                k: _capped(v) for k, v in sorted(self.components.items()) if v
            },
        }


def _summarize_activity(report, manifest, canonical):
    """Tri-state counterpart of component_runtime_report.activity_errors.

    Missing counter fields produce unknown checks rather than hard failures.
    Writers with failed=True, runs==0, or ready=False fail; absent writers fail.
    """
    result = {
        "status": "unknown", "failure_count": 0, "unknown_count": 0,
        "failure_reasons": {}, "unknown_reasons": {}, "failed_writer_ids": [],
        "unknown_writer_ids": [],
    }
    if manifest.get("schema") != 3:
        result["unknown_reasons"]["non_schema3_profile"] = 1
        result["unknown_count"] = 1
        return result

    writers = {}
    for cid, node in canonical.items():
        for port in _node_outputs(node):
            if isinstance(port, str):
                writers[port] = (cid, node)

    signals = report.get("signals")
    reasons_fail = Counter()
    reasons_unknown = Counter()
    failed_ids, unknown_ids = set(), set()

    def fail(reason, cid=None):
        reasons_fail[reason] += 1
        result["failure_count"] += 1
        if safe_component_id(cid):
            failed_ids.add(cid)

    def unknown(reason, cid=None):
        reasons_unknown[reason] += 1
        result["unknown_count"] += 1
        if safe_component_id(cid):
            unknown_ids.add(cid)

    def status(key):
        return _signal_status(signals, key)

    def check_port(port, reason="no_observed_activity"):
        if port not in writers:
            fail("missing_writer_port")
            return
        cid, node = writers[port]
        if node.get("failed") is True or node.get("ready") is False:
            fail(reason, cid)
            return
        if not valid_count(node.get("runs")) or type(node.get("failed")) is not bool:
            unknown("writer_counters_unknown", cid)
            return
        if node["runs"] == 0:
            fail(reason, cid)

    for port in ("desktop/sense", "intent/proposal", "body/presented"):
        check_port(port)

    if "health/startup" in writers or "health.startup50" in manifest["components"]:
        check_port("health/startup")
        health = _signal_status(signals, "startup-health")
        if health is None:
            unknown("startup_health_signal_unknown")
        elif health != "ready":
            fail("startup_health_not_ready")
    for port in ("motion/worker", "resident/observed", "body/measured", "world/observation"):
        check_port(port)

    worker = writers.get("motion/worker", (None, None))[1]
    routed = worker is not None and "applied" in worker
    if worker is not None and (routed or (isinstance(signals, dict) and "motor-provider" in signals)):
        provider = status("motor-provider")
        if provider is None:
            unknown("motor_provider_signal_unknown")
        elif provider != writers["motion/worker"][0]:
            fail("motor_provider_mismatch")

    source = writers.get("pose/source", (None, None))[1]
    if source is not None and "applied" in source:
        if not valid_count(source.get("applied")):
            unknown("pose_source_applied_unknown", writers.get("pose/source")[0])
        elif source["applied"] == 0:
            fail("pose_source_never_applied", writers.get("pose/source")[0])

    motor = status("motor")
    requested = status("motor-request")
    capability = status("motor-capability")
    state = status("motor-state")
    owner = status("motor-owner")
    commands = ("body/goal", "body/submitted", "body/dispatch")
    if requested is None and motor == "m4-selected":
        requested = "observe-only"

    if requested is None or state is None or capability is None or owner is None or motor is None:
        unknown("motor_signals_unknown")
    elif requested == "observe-only":
        if (motor, owner, state, capability) != ("m4-selected", "m4", "matching", "observe-only"):
            fail("observe_only_backend_inactive")
        runs_values = []
        for p in commands:
            if p in writers:
                r = writers[p][1].get("runs")
                if not valid_count(r):
                    unknown("command_runs_unknown", writers[p][0])
                else:
                    runs_values.append(r)
        if any(v != 0 for v in runs_values):
            fail("observe_only_issued_commands")
    else:
        presenting = (owner, motor) in {("m17", "m17-presented"), ("provider", "provider-presented")}
        if requested != "execute" or capability != "execute" or state != "presented" or not presenting:
            fail("execution_backend_not_presenting")
        for port in ("plan/snapshot", "plan/life", "plan/workspace", "plan/locomotion", "plan/goal", *commands):
            check_port(port)
        if "body/coordination" in writers:
            for port in ("body/coordination", "pose/extra/poise", "pose/extra/brush39", "pose/extra/fixation"):
                check_port(port)
                if port in writers:
                    applied = writers[port][1].get("applied")
                    if not valid_count(applied):
                        unknown("pose_applied_unknown", writers[port][0])
                    elif applied == 0:
                        fail("pose_never_applied", writers[port][0])
            transition = _signal_status(signals, "body-transition")
            if transition is None:
                unknown("body_transition_signal_unknown")
            elif transition not in ("following", "settled"):
                fail("no_committed_arm_handoff")
        if all(p in writers for p in commands):
            vals = [writers[p][1].get("runs") for p in commands]
            if all(valid_count(v) for v in vals) and len(set(vals)) != 1:
                fail("motor_command_receipt_mismatch")
            elif not all(valid_count(v) for v in vals):
                unknown("command_runs_unknown")

    result["failure_reasons"] = dict(sorted(reasons_fail.items()))
    result["unknown_reasons"] = dict(sorted(reasons_unknown.items()))
    result["failed_writer_ids"] = _capped(failed_ids)
    result["unknown_writer_ids"] = _capped(unknown_ids)
    result["status"] = "failed" if result["failure_count"] else ("unknown" if result["unknown_count"] else "ok")
    return result


def audit_report(report, manifest, require_activity=False, profile_stem=None):
    """Pure audit of parsed report/profile dictionaries; performs no file I/O."""
    if not isinstance(report, dict) or not isinstance(report.get("components"), list):
        raise AuditInputError("report_invalid_structure")

    integrity = _Integrity()
    planned_ids = list(manifest["components"])
    planned = set(planned_ids)
    raw_nodes = report["components"]

    canonical = {}
    id_counts = Counter()
    invalid_entry_count = 0
    for entry in raw_nodes:
        if not isinstance(entry, dict) or not safe_component_id(entry.get("component")):
            invalid_entry_count += 1
            continue
        cid = entry["component"]
        id_counts[cid] += 1
        if cid not in canonical:
            canonical[cid] = entry

    report_ids = set(canonical)
    missing = sorted(planned - report_ids)
    unexpected = sorted(report_ids - planned)
    duplicate_ids = sorted(cid for cid, n in id_counts.items() if n > 1)
    for cid in duplicate_ids:
        integrity.add("duplicate_component_id", cid)
    for cid in missing:
        integrity.add("missing_planned_component", cid)
    for cid in unexpected:
        integrity.add("unexpected_component", cid)

    port_owners = Counter()
    invalid_port_declarations = 0
    invalid_output_lists = 0
    unknown_fields = Counter({
        "runs_missing": 0, "applied_missing": 0, "readers_missing": 0,
        "ready_missing_or_invalid": 0, "failed_missing_or_invalid": 0, "boundary_missing": 0,
    })
    groups = {"services": _empty_group(), "pose": _empty_group(), "runtime": _empty_group()}
    implementation_recorded = 0
    unknown_domain_count = 0

    for cid, node in canonical.items():
        domain = node.get("domain")
        if domain not in KNOWN_DOMAINS:
            unknown_domain_count += 1

        if "runs" not in node:
            unknown_fields["runs_missing"] += 1
        if "applied" not in node:
            unknown_fields["applied_missing"] += 1
        if "readers" not in node:
            unknown_fields["readers_missing"] += 1
        if type(node.get("ready")) is not bool:
            unknown_fields["ready_missing_or_invalid"] += 1
        if type(node.get("failed")) is not bool:
            unknown_fields["failed_missing_or_invalid"] += 1
        if "boundary" not in node:
            unknown_fields["boundary_missing"] += 1

        impl = node.get("implementation")
        if isinstance(impl, str) and impl.strip():
            implementation_recorded += 1

        for counter in ("runs", "applied"):
            if counter in node and not valid_count(node[counter]):
                integrity.add("invalid_counter", cid)

        raw_out_items = node.get("outputs") if "outputs" in node else (
            [node["output"]] if "output" in node else None)
        if not isinstance(raw_out_items, list) or not raw_out_items or any(
                not isinstance(p, str) for p in raw_out_items):
            invalid_output_lists += 1
            integrity.add("invalid_outputs", cid)
        provided = [p for p in _node_outputs(node) if safe_port(p)]
        items_for_ports = raw_out_items if isinstance(raw_out_items, list) else []
        invalid_port_declarations += sum(1 for p in items_for_ports if not safe_port(p))
        for port in provided:
            port_owners[port] += 1

        if "output" in node and (not provided or provided[0] != node["output"]):
            integrity.add("output_inconsistent", cid)

        if "readers" in node and _readers_info(node, provided)[1] != "ok":
            integrity.add("invalid_readers", cid)

        if "boundary" in node:
            if type(node["boundary"]) is not bool:
                integrity.add("invalid_boundary_flag", cid)
            elif not node["boundary"] and any(
                    p in BOUNDARIES or p.startswith("unity/") for p in provided):
                integrity.add("missing_trusted_boundary", cid)

        if domain in MOUNT_DOMAINS and valid_count(node.get("runs")) and node["runs"] != 1:
            integrity.add("mount_domain_runs_not_once", cid)

        if node.get("failed") is True:
            integrity.add("component_failed", cid)

        _group_node(groups[_chain_of(node, cid)], node, cid)

    # Validate port inputs in report (topological) order, mirroring component_runtime_report.validate.
    declared = {p for node in canonical.values() for p in _node_outputs(node) if isinstance(p, str)}
    progressive = set()
    missing_input_sources = 0
    invalid_input_declarations = 0
    for cid, node in canonical.items():
        inputs = node.get("inputs", [])
        optional_raw = node.get("optionalInputs", [])
        if not isinstance(inputs, list):
            invalid_input_declarations += 1
            inputs = []
        if not isinstance(optional_raw, list):
            invalid_input_declarations += 1
            optional_raw = []
        inputs_clean = [s for s in inputs if isinstance(s, str)]
        optional = {s for s in optional_raw if isinstance(s, str)}
        invalid_input_declarations += (len(inputs) - len(inputs_clean)) + (len(optional_raw) - len(optional))
        for source in sorted(set(inputs_clean) | optional):
            if source in optional and source not in declared:
                continue
            if not safe_port(source):
                invalid_input_declarations += 1
            elif source not in progressive:
                missing_input_sources += 1
                integrity.add("input_not_available_in_order", cid)
        provided_clean = [p for p in _node_outputs(node) if safe_port(p)]
        progressive.update(provided_clean)

    duplicate_ports = sorted(p for p, n in port_owners.items() if n > 1)
    for port in duplicate_ports:
        integrity.add("duplicate_output_port")

    clocks = _summarize_clocks(report, integrity)

    signals = report.get("signals")
    signals_valid = isinstance(signals, dict)
    known_signal_count = 0
    other_signal_key_count = 0
    if signals_valid:
        for key in signals:
            if key in KNOWN_SIGNAL_KEYS:
                known_signal_count += 1
            else:
                other_signal_key_count += 1

    service_drops = report.get("serviceDrops")
    activity = _summarize_activity(report, manifest, canonical)
    integrity_result = integrity.as_dict()

    ok = integrity_result["ok"]
    if require_activity and activity["status"] != "ok":
        ok = False

    profile_match = None
    if profile_stem is not None:
        profile_match = report.get("profile") == profile_stem if isinstance(report.get("profile"), str) else None
    return {
        "schema_version": SCHEMA_VERSION,
        "audit_valid": True,
        "ok": ok,
        "require_activity": bool(require_activity),
        "profile": {
            "schema": manifest.get("schema") if valid_count(manifest.get("schema")) else 0,
            "planned_count": len(planned_ids),
            "report_profile_name_matches_yaml_stem": profile_match,
        },
        "coverage": {
            "report_entries": len(raw_nodes),
            "report_unique_valid_components": len(canonical),
            "matched_count": len(planned & report_ids),
            "missing_count": len(missing),
            "unexpected_count": len(unexpected),
            "duplicate_report_id_count": len(duplicate_ids),
            "duplicate_report_extra_entries": sum(max(0, n - 1) for n in id_counts.values()),
            "invalid_component_entry_count": invalid_entry_count,
            "missing_ids": _capped(missing),
            "unexpected_ids": _capped(unexpected),
            "duplicate_report_ids": _capped(duplicate_ids),
            "duplicate_port_count": len(duplicate_ports),
            "duplicate_ports": _capped(duplicate_ports),
            "implementation_recorded_count": implementation_recorded,
            "unknown_domain_count": unknown_domain_count,
        },
        "activation": {
            "by_state": {
                state: sum(g[state] for g in groups.values())
                for state in ("active", "failed", "not_ready", "never_ran", "unknown")
            },
            "unknown_fields": dict(unknown_fields),
        },
        "chains": groups,
        "clocks": {
            **clocks,
            "executor_component": report.get("executor") if safe_component_id(report.get("executor")) else None,
        },
        "signals": {
            "present": signals_valid,
            "total_keys": len(signals) if signals_valid else 0,
            "known_keys": known_signal_count,
            "other_keys": other_signal_key_count,
            "service_drops": service_drops if valid_count(service_drops) else None,
            "startup_health": _startup_health_state(signals) if signals_valid else "unknown",
            "motor": _motor_signal_state(signals) if signals_valid else "unknown",
        },
        "wiring": {
            "invalid_input_declarations": invalid_input_declarations,
            "invalid_port_declarations": invalid_port_declarations,
            "missing_input_sources": missing_input_sources,
            "invalid_output_lists": invalid_output_lists,
            "duplicate_ports": len(duplicate_ports),
        },
        "activity": activity,
        "integrity": integrity_result,
    }


def exit_code(result):
    if not result.get("audit_valid"):
        return 2
    return 0 if result.get("ok") else 1


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Offline host assembly audit. Emits numbers, fixed codes and component codes only.")
    parser.add_argument("data_dir", type=Path, help="Isolated data directory containing .test_mode")
    parser.add_argument("profile", type=Path, help="Expected Unity schema 3 YAML profile path")
    parser.add_argument("--require-activity", action="store_true",
                        help="Include tri-state activity checks in ok/exit code")
    args = parser.parse_args(argv)

    try:
        report, manifest = load_inputs(args.data_dir, args.profile)
        result = audit_report(report, manifest, require_activity=args.require_activity,
                              profile_stem=args.profile.stem)
    except AuditInputError as err:
        result = {
            "schema_version": SCHEMA_VERSION, "audit_valid": False, "ok": False,
            "error_code": err.code,
        }

    sys.stdout.write(json.dumps(result, ensure_ascii=True, sort_keys=True, separators=(",", ":")) + "\n")
    return exit_code(result)


if __name__ == "__main__":
    sys.exit(main())

"""Pure synthetic unit tests for audit_host.py. No desktop, chat or memory files read."""
import importlib.util
import os
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

TOOL_PATH = Path(__file__).resolve().with_name("audit_host.py")
SPEC = importlib.util.spec_from_file_location("audit_host", TOOL_PATH)
audit_host = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(audit_host)

REPO_ROOT = Path(__file__).resolve().parents[2]
REF_PATH = REPO_ROOT / "scripts" / "test" / "component_runtime_report.py"
REF_SPEC = importlib.util.spec_from_file_location("component_runtime_report", REF_PATH)
ref_report = importlib.util.module_from_spec(REF_SPEC)
if REF_PATH.is_file():
    REF_SPEC.loader.exec_module(ref_report)
else:
    ref_report = None

TEMP_PARENT = Path(os.environ.get("FX_AUDIT_TEST_TMP", "."))

# Fixed non-component string literals that audit_host.py is allowed to emit.
ALLOWED_LITERALS = {
    "active", "failed", "not_ready", "never_ran", "unknown", "ok", "pending", "attention", "mismatch",
    "missing_test_mode", "invalid_data_dir", "missing_report", "report_size", "report_invalid_json",
    "report_invalid_structure", "missing_profile", "profile_size", "profile_invalid_utf8",
    "profile_invalid_yaml", "profile_invalid_component_id", "profile_duplicate_component",
    "profile_too_many_components",
}


def make_yaml(ids, comment=False):
    lines = ["schema: 3", "components:"]
    for cid in ids:
        lines.append(f"  - {cid}" + (" # note" if comment else ""))
    return "\r\n".join(lines) + "\r\n"


def make_node(cid, output=None, domain="Think", runs=10, applied=2, read_count=1,
              failed=False, ready=True, boundary=False, inputs=()):
    out = output if output is not None else f"port/{cid}"
    return {
        "component": cid, "domain": domain, "implementation": f"Ns.{cid}",
        "boundary": boundary, "output": out, "type": "T",
        "inputs": list(inputs), "optionalInputs": [],
        "outputs": [out], "readers": {out: read_count},
        "applied": applied, "runs": runs, "failed": failed, "ready": ready,
    }


def make_clocks(failed_domain=None):
    rows = []
    for dom in audit_host.KNOWN_DOMAINS:
        bad = 1 if dom == failed_domain else 0
        rows.append({
            "domain": dom, "passes": 10, "completed": 10 - bad, "peakUs": 100,
            "failed": bad, "lastFailed": "secret-last-failed" if bad else "", "running": False,
        })
    return rows


def make_healthy_report_and_manifest():
    # Build a compact schema 3 graph that satisfies both validate() and activity checks.
    specs = [
        ("svc.host", "unity/TestSvc", "Startup", 1, 0, 0, True),
        ("pose.source", "pose/source", "Startup", 1, 20, 1, False),
        ("pose.gaze", "pose/layer/Gaze", "Startup", 1, 18, 1, False),
        ("pose.extra1", "pose/extra/poise", "Startup", 1, 15, 1, False),
        ("pose.extra2", "pose/extra/brush39", "Startup", 1, 14, 1, False),
        ("pose.extra3", "pose/extra/fixation", "Startup", 1, 13, 1, False),
        ("body.coord", "body/coordination", "Startup", 1, 30, 2, True),
        ("sense.node", "desktop/sense", "Observe", 10, 0, 3, True),
        ("world.node", "world/observation", "Think", 10, 0, 2, False),
        ("plan.src", "plan/snapshot", "Think", 10, 0, 2, True),
        ("plan.life.node", "plan/life", "Think", 10, 0, 2, False),
        ("plan.ws", "plan/workspace", "Resolve", 10, 0, 2, True),
        ("plan.loc", "plan/locomotion", "Resolve", 10, 0, 2, True),
        ("plan.goal.node", "plan/goal", "Resolve", 10, 0, 2, True),
        ("worker.node", "motion/worker", "Command", 10, 5, 2, False),
        ("cmd.goal", "body/goal", "Command", 10, 0, 1, True),
        ("cmd.sub", "body/submitted", "Command", 10, 0, 1, True),
        ("cmd.disp", "body/dispatch", "Command", 10, 0, 1, True),
        ("present.node", "body/presented", "Present", 20, 0, 1, False),
        ("observed.node", "resident/observed", "Think", 10, 0, 1, True),
        ("measured.node", "body/measured", "Think", 10, 0, 1, False),
        ("intent.node", "intent/proposal", "Think", 10, 0, 1, False),
    ]
    nodes = []
    for cid, out, dom, runs, applied, reads, bnd in specs:
        nodes.append(make_node(cid, out, dom, runs, applied, reads, boundary=bnd))
    # Chain required non-optional inputs in report order so progressive wiring passes.
    nodes[0]["outputs"] = ["unity/TestSvc"]
    nodes[1]["inputs"] = ["unity/TestSvc"]
    nodes[8]["inputs"] = ["desktop/sense"]
    nodes[9]["inputs"] = ["world/observation"]
    nodes[10]["inputs"] = ["plan/snapshot"]
    nodes[11]["inputs"] = ["plan/life"]
    nodes[12]["inputs"] = ["plan/workspace"]
    nodes[13]["inputs"] = ["plan/locomotion"]
    nodes[14]["inputs"] = ["plan/goal"]
    nodes[15]["inputs"] = ["motion/worker"]
    nodes[16]["inputs"] = ["body/goal"]
    nodes[17]["inputs"] = ["body/submitted"]
    nodes[18]["inputs"] = ["body/dispatch"]
    ids = [n["component"] for n in nodes]
    manifest = {"schema": 3, "components": ids}
    report = {
        "profile": "next", "utc": "2027-01-02T00:00:00Z", "schema": 3, "serviceDrops": 0,
        "build": "0" * 32, "components": nodes,
        "signals": {
            "motor-provider": {"status": "worker.node", "count": 1},
            "motor": {"status": "m17-presented", "count": 20},
            "motor-request": {"status": "execute", "count": 1},
            "motor-capability": {"status": "execute", "count": 1},
            "motor-state": {"status": "presented", "count": 20},
            "motor-owner": {"status": "m17", "count": 10},
            "body-transition": {"status": "following", "count": 20},
            "startup-health": {"status": "ready", "count": 5},
        },
        "clocks": make_clocks(),
    }
    return report, manifest


REMOVE = object()


def apply_changes(node, **changes):
    for k, v in changes.items():
        if v is REMOVE:
            node.pop(k, None)
        else:
            node[k] = v


class PureAuditTests(unittest.TestCase):
    def test_healthy_report_passes_and_reference_agrees(self):
        report, manifest = make_healthy_report_and_manifest()
        if ref_report is not None:
            self.assertEqual(ref_report.validate(report, manifest), [])
            self.assertEqual(ref_report.activity_errors(report, manifest), [])
        result = audit_host.audit_report(report, manifest, require_activity=True, profile_stem="next")
        self.assertTrue(result["audit_valid"])
        self.assertTrue(result["ok"])
        self.assertEqual(audit_host.exit_code(result), 0)
        self.assertEqual(result["coverage"]["missing_count"], 0)
        self.assertEqual(result["coverage"]["unexpected_count"], 0)
        self.assertTrue(result["profile"]["report_profile_name_matches_yaml_stem"])
        total_state = sum(result["activation"]["by_state"].values())
        self.assertEqual(total_state, manifest["components"].__len__())
        chain_sum = sum(g["count"] for g in result["chains"].values())
        self.assertEqual(chain_sum, len(manifest["components"]))
        self.assertEqual(result["clocks"]["status"], "ok")
        self.assertEqual(result["activity"]["status"], "ok")

    def test_profile_parser_strict_rules(self):
        m = audit_host.parse_profile_text(make_yaml(["pose.gaze", "a_b-1"], comment=True))
        self.assertEqual(m["components"], ["pose.gaze", "a_b-1"])
        for bad in (
            "components:\n  - a\n",
            "schema: 2\ncomponents:\n  - a\n",
            "schema: 3\ncomponents:\n  - true\n",
            "schema: 3\ncomponents:\n  - a\n  - a\n",
            "schema: 3\ncomponents:\n  - ../secret\n",
            "schema: 3\ncomponents:\n  - a\t\n",
            "schema: 3\ncomponents:\n",
            "schema: 3\ncomponents:\n" + "".join(f"  - c{i}\n" for i in range(257)),
        ):
            with self.assertRaises(audit_host.AuditInputError):
                audit_host.parse_profile_text(bad)

    def test_profile_oversize_rejected(self):
        with self.assertRaises(audit_host.AuditInputError) as ctx:
            audit_host.parse_profile_text("schema: 3\ncomponents:\n" + " " * 70000)
        self.assertEqual(ctx.exception.code, "profile_size")

    def test_coverage_missing_unexpected_and_duplicates(self):
        report, manifest = make_healthy_report_and_manifest()
        manifest["components"].append("expected.missing")
        # Duplicate an existing component entry (same id) and give another node the same port.
        dup = dict(report["components"][1])
        report["components"].append(dup)
        extra = make_node("extra.node", output="port/extra", domain="Think")
        report["components"].append(extra)
        collision = make_node("collision.node", output="port/extra", domain="Think")
        report["components"].append(collision)
        # Unsafe component ID must be counted but never echoed.
        bad = make_node("../../private secret", output="port/bad", domain="Think")
        report["components"].append(bad)
        manifest["components"].append("collision.node")
        manifest["components"].append("extra.node")

        result = audit_host.audit_report(report, manifest)
        cov = result["coverage"]
        self.assertEqual(cov["missing_count"], 1)
        self.assertIn("expected.missing", cov["missing_ids"])
        self.assertEqual(cov["unexpected_count"], 0)
        self.assertEqual(cov["duplicate_report_id_count"], 1)
        self.assertEqual(cov["duplicate_report_extra_entries"], 1)
        self.assertEqual(cov["duplicate_port_count"], 1)
        self.assertEqual(cov["duplicate_ports"], ["port/extra"])
        self.assertEqual(cov["invalid_component_entry_count"], 1)
        self.assertFalse(result["ok"])
        self.assertEqual(audit_host.exit_code(result), 1)
        blob = json.dumps(result, ensure_ascii=True)
        self.assertNotIn("private secret", blob)
        self.assertNotIn("../", blob)

    def test_unexpected_safe_ids_listed(self):
        report, manifest = make_healthy_report_and_manifest()
        report["components"].append(make_node("extra.known", "port/extra.known"))
        result = audit_host.audit_report(report, manifest)
        self.assertEqual(result["coverage"]["unexpected_count"], 1)
        self.assertEqual(result["coverage"]["unexpected_ids"], ["extra.known"])
        self.assertFalse(result["ok"])

    def test_unknown_vs_failure_and_invalid_counters(self):
        report, manifest = make_healthy_report_and_manifest()
        apply_changes(report["components"][1], failed=True)
        apply_changes(report["components"][2], failed=REMOVE)       # missing failed -> unknown
        apply_changes(report["components"][3], applied=REMOVE)       # missing applied -> unknown application
        apply_changes(report["components"][4], runs=-1)              # present invalid runs -> integrity failure
        apply_changes(report["components"][5], runs=0, ready=False)  # dynamic zero runs -> never_ran

        result = audit_host.audit_report(report, manifest)
        states = result["activation"]["by_state"]
        self.assertEqual(states["failed"], 1)
        self.assertEqual(states["unknown"], 2)  # missing failed + invalid runs
        self.assertEqual(states["never_ran"], 1)
        self.assertIn("component_failed", result["integrity"]["codes"])
        self.assertIn("invalid_counter", result["integrity"]["codes"])
        self.assertEqual(result["activation"]["unknown_fields"]["applied_missing"], 1)
        self.assertFalse(result["ok"])

    def test_unknown_fields_alone_do_not_fail_integrity(self):
        report, manifest = make_healthy_report_and_manifest()
        # Remove non-required counters on a non-mount non-activity node (world.node).
        node = next(n for n in report["components"] if n["component"] == "world.node")
        apply_changes(node, applied=REMOVE, readers=REMOVE, boundary=REMOVE)
        result = audit_host.audit_report(report, manifest)
        self.assertEqual(result["activation"]["by_state"]["unknown"], 0)  # runs/failed/ready known -> active
        self.assertEqual(result["chains"]["runtime"]["applied_unknown"], 1)
        self.assertEqual(result["activation"]["unknown_fields"]["readers_missing"], 1)
        self.assertTrue(result["ok"])

    def test_missing_runs_or_failed_produce_state_unknown_without_mount_failure_on_dynamic(self):
        report, manifest = make_healthy_report_and_manifest()
        node = next(n for n in report["components"] if n["component"] == "world.node")
        apply_changes(node, runs=REMOVE)
        result = audit_host.audit_report(report, manifest)
        self.assertEqual(result["activation"]["by_state"]["unknown"], 1)
        self.assertEqual(result["activation"]["by_state"]["failed"], 0)
        self.assertTrue(result["ok"])

    def test_mount_domain_runs_must_be_once(self):
        report, manifest = make_healthy_report_and_manifest()
        apply_changes(report["components"][0], runs=0, ready=False)  # svc.host Startup
        result = audit_host.audit_report(report, manifest)
        self.assertIn("mount_domain_runs_not_once", result["integrity"]["codes"])
        self.assertFalse(result["ok"])

    def test_boundary_trust_rule(self):
        report, manifest = make_healthy_report_and_manifest()
        apply_changes(report["components"][0], boundary=False)  # unity/TestSvc without boundary
        apply_changes(report["components"][1], boundary=REMOVE)  # missing boundary is unknown
        result = audit_host.audit_report(report, manifest)
        self.assertEqual(result["integrity"]["codes"].get("missing_trusted_boundary"), 1)
        self.assertEqual(result["integrity"]["codes"].get("invalid_boundary_flag"), None)
        self.assertEqual(result["activation"]["unknown_fields"]["boundary_missing"], 1)
        self.assertFalse(result["ok"])

    def test_pose_chain_evidence_levels(self):
        nodes = [
            make_node("pose.onlyasm", "pose/layer/Seat", "Startup", 1, 0, 0),
            make_node("pose.attached", "pose/layer/Reply", "Startup", 1, 0, 1),
            make_node("pose.applied", "pose/layer/Gaze", "Startup", 1, 12, 1),
            make_node("pose.noapp", "pose/layer/Rest", "Startup", 1, 1, 1),
            make_node("pose.noread", "pose/layer/Read", "Startup", 1, 0, 1),
        ]
        apply_changes(nodes[3], applied=REMOVE)
        apply_changes(nodes[4], readers=REMOVE)
        result = audit_host.audit_report({"components": nodes}, {"schema": 3, "components": [n["component"] for n in nodes]})
        pose = result["chains"]["pose"]
        self.assertEqual(pose["count"], 5)
        self.assertEqual(pose["assembly_only"], 1)
        self.assertEqual(pose["assembly_only_ids"], ["pose.onlyasm"])
        self.assertEqual(pose["applied_unknown_ids"], ["pose.noapp"])
        self.assertEqual(pose["consumption_unknown"], 1)
        self.assertEqual(pose["applied_positive"], 1)
        self.assertEqual(pose["applied_zero"], 3)
        self.assertEqual(pose["applied_unknown"], 1)

    def test_terminal_service_result_is_not_a_startup_factory(self):
        node = make_node("services.results", "services/results", "ServiceResult", 73, 0, 0)
        result = audit_host.audit_report({"components": [node]},
                                         {"schema": 3, "components": ["services.results"]})
        self.assertEqual(result["chains"]["services"]["assembly_only"], 0)

    def test_service_chain_consumed_policy_not_assembly_only(self):
        nodes = [
            make_node("chat.context", "chat/context", "Startup", 1, 0, 3),
            make_node("unused.svc", "services/unused", "Services", 1, 0, 0),
        ]
        manifest = {"schema": 3, "components": [n["component"] for n in nodes]}
        result = audit_host.audit_report({"components": nodes}, manifest)
        svc = result["chains"]["services"]
        self.assertEqual(svc["count"], 2)
        self.assertEqual(svc["assembly_only_ids"], ["unused.svc"])

    def test_clocks_absent_empty_failed_and_invalid(self):
        report, manifest = make_healthy_report_and_manifest()
        r1 = dict(report)
        r1.pop("clocks")
        a = audit_host.audit_report(r1, manifest)
        self.assertEqual(a["clocks"]["status"], "unknown")
        self.assertTrue(a["ok"])

        r2 = dict(report, clocks=[])
        self.assertEqual(audit_host.audit_report(r2, manifest)["clocks"]["status"], "unknown")

        r3 = dict(report, clocks=make_clocks(failed_domain="Think"))
        c = audit_host.audit_report(r3, manifest)
        self.assertEqual(c["clocks"]["status"], "failed")
        self.assertEqual(c["clocks"]["failed_passes_total"], 1)
        self.assertEqual(c["clocks"]["failed_clock_domains"], ["Think"])
        self.assertFalse(c["ok"])

        bad_clocks = make_clocks()
        bad_clocks[0]["failed"] = "oops"
        r4 = dict(report, clocks=bad_clocks)
        d = audit_host.audit_report(r4, manifest)
        self.assertEqual(d["clocks"]["status"], "unknown")
        self.assertEqual(d["clocks"]["invalid_entry_count"], 1)
        self.assertFalse(d["ok"])

        running = make_clocks()
        running[-1].update(completed=9, running=True)
        self.assertEqual(audit_host.audit_report(dict(report, clocks=running), manifest)["clocks"]["status"], "ok")
        doubled = running + running[:1]
        self.assertFalse(audit_host.audit_report(dict(report, clocks=doubled), manifest)["ok"])
        inconsistent = make_clocks()
        inconsistent[0]["completed"] = 9  # passes=10, completed=9, failed=0
        e = audit_host.audit_report(dict(report, clocks=inconsistent), manifest)
        self.assertEqual(e["clocks"]["status"], "failed")
        self.assertIn("clock_passes_inconsistent", e["integrity"]["codes"])

    def test_signals_summary_never_echoes_raw_status(self):
        report, manifest = make_healthy_report_and_manifest()
        report["signals"]["motor"] = {"status": "SECRET_TOKEN_STATUS", "count": 3}
        report["signals"]["my.private.channel"] = {"status": "ANOTHER_SECRET", "count": 9}
        report["signals"]["startup-health"] = {"status": "custom-status-secret", "count": 1}
        result = audit_host.audit_report(report, manifest)
        self.assertEqual(result["signals"]["motor"], "mismatch")
        self.assertEqual(result["signals"]["startup_health"], "attention")
        self.assertEqual(result["signals"]["other_keys"], 1)
        self.assertEqual(result["signals"]["known_keys"], len(report["signals"]) - 1)
        blob = json.dumps(result)
        for secret in ("SECRET_TOKEN_STATUS", "ANOTHER_SECRET", "my.private.channel", "custom-status-secret"):
            self.assertNotIn(secret, blob)

    def test_activity_require_activity_flag_and_unknown(self):
        # Break only an activity port writer that has no other integrity impact.
        report, manifest = make_healthy_report_and_manifest()
        apply_changes(next(n for n in report["components"] if n["component"] == "cmd.disp"), runs=9)
        base = audit_host.audit_report(report, manifest)
        self.assertTrue(base["ok"])  # default does not gate on activity_errors
        self.assertEqual(base["activity"]["status"], "failed")
        strict = audit_host.audit_report(report, manifest, require_activity=True)
        self.assertFalse(strict["ok"])
        self.assertEqual(audit_host.exit_code(strict), 1)

        # Missing runs on that writer -> activity unknown rather than activity failure.
        report2, manifest2 = make_healthy_report_and_manifest()
        apply_changes(next(n for n in report2["components"] if n["component"] == "cmd.disp"), runs=REMOVE)
        r = audit_host.audit_report(report2, manifest2)
        self.assertTrue(r["ok"])
        # command runs count mismatch check skips non-int; cmd.disp itself is not a check_port target
        # except in commands comparison. Verify either ok or unknown, never fabricated failure for missing runs.
        self.assertIn(r["activity"]["status"], ("ok", "unknown"))

    def test_activity_missing_runs_on_checked_port_is_unknown(self):
        report, manifest = make_healthy_report_and_manifest()
        apply_changes(next(n for n in report["components"] if n["component"] == "world.node"), runs=REMOVE)
        r = audit_host.audit_report(report, manifest)
        self.assertEqual(r["activity"]["status"], "unknown")
        self.assertGreaterEqual(r["activity"]["unknown_count"], 1)
        self.assertTrue(r["ok"])
        self.assertFalse(audit_host.audit_report(report, manifest, require_activity=True)["ok"])

    def test_observe_only_motor_activity_ok(self):
        report, manifest = make_healthy_report_and_manifest()
        report["signals"].update({
            "motor": {"status": "m4-selected", "count": 1},
            "motor-request": {"status": "observe-only", "count": 1},
            "motor-capability": {"status": "observe-only", "count": 1},
            "motor-state": {"status": "matching", "count": 1},
            "motor-owner": {"status": "m4", "count": 1},
        })
        for n in report["components"]:
            if n["component"].startswith("cmd."):
                n["runs"] = 0
                n["applied"] = 0
        r = audit_host.audit_report(report, manifest)
        self.assertEqual(r["activity"]["status"], "ok")

    def test_progressive_input_order_and_optional_unwired(self):
        # consumer appears before producer in report -> input_not_available_in_order
        nodes = [
            make_node("b.consumer", "out/b", "Think", 10, 1, 1, inputs=["out/a"]),
            make_node("a.producer", "out/a", "Think", 10, 1, 1),
        ]
        m = {"schema": 3, "components": ["a.producer", "b.consumer"]}
        r = audit_host.audit_report({"components": nodes}, m)
        self.assertIn("input_not_available_in_order", r["integrity"]["codes"])
        # Reverse order resolves it.
        r2 = audit_host.audit_report({"components": list(reversed(nodes))}, m)
        self.assertNotIn("input_not_available_in_order", r2["integrity"]["codes"])
        # Optional input with no producer in graph is allowed absent.
        nodes[0]["inputs"] = []
        nodes[0]["optionalInputs"] = ["out/absent"]
        r3 = audit_host.audit_report({"components": nodes}, m)
        self.assertNotIn("input_not_available_in_order", r3["integrity"]["codes"])

    def test_output_only_safe_types_and_literals(self):
        report, manifest = make_healthy_report_and_manifest()
        report["implementation_secret"] = "LEAK_ME_TOP"
        report["profile"] = "LEAK_ME_PROFILE"
        report["clocks"][0]["lastFailed"] = "LEAK_ME_LAST"
        apply_changes(report["components"][0], implementation="LEAK_ME_IMPL",
                      domain="LEAK_ME_DOMAIN", output="bad port with spaces LEAK")
        apply_changes(report["components"][0], readers={"bad port with spaces LEAK": 1})
        result = audit_host.audit_report(report, manifest)
        blob = json.dumps(result, ensure_ascii=True)
        self.assertNotIn("LEAK", blob)
        self.assertNotIn("bad port with spaces", blob)
        self._walk_types(result)

    def _walk_types(self, obj):
        if obj is None or type(obj) in (int, bool):
            return
        if isinstance(obj, str):
            self.assertTrue(
                obj in ALLOWED_LITERALS or audit_host.safe_component_id(obj) or audit_host.safe_port(obj)
                or obj in audit_host.KNOWN_SIGNAL_KEYS or obj in (
                    # integrity / activity reason codes emitted by module
                    "duplicate_component_id", "missing_planned_component", "unexpected_component",
                    "invalid_counter", "invalid_outputs", "output_inconsistent", "invalid_readers",
                    "invalid_boundary_flag", "missing_trusted_boundary", "mount_domain_runs_not_once",
                    "component_failed", "input_not_available_in_order", "duplicate_output_port",
                    "invalid_clocks_structure", "clock_passes_failed", "clock_passes_inconsistent",
                    "invalid_clocks_entries", "no_observed_activity", "missing_writer_port",
                    "writer_counters_unknown", "startup_health_signal_unknown", "startup_health_not_ready",
                    "motor_provider_signal_unknown", "motor_provider_mismatch", "pose_source_applied_unknown",
                    "pose_source_never_applied", "motor_signals_unknown", "observe_only_backend_inactive",
                    "observe_only_issued_commands", "execution_backend_not_presenting",
                    "pose_applied_unknown", "pose_never_applied", "body_transition_signal_unknown",
                    "no_committed_arm_handoff", "motor_command_receipt_mismatch", "command_runs_unknown",
                    "non_schema3_profile",
                ),
                f"unexpected raw string emitted: {obj!r}")
            return
        if isinstance(obj, list):
            for item in obj:
                self._walk_types(item)
            return
        if isinstance(obj, dict):
            for k, v in obj.items():
                self.assertIsInstance(k, str)
                self.assertTrue(k in ALLOWED_KEYS or audit_host.safe_component_id(k) or audit_host.safe_port(k),
                                f"unexpected raw key emitted: {k!r}")
                self._walk_types(v)
            return
        self.fail(f"unexpected JSON value type {type(obj)}")


# Every fixed key used in the audit result schema (plus component/port maps tested separately).
ALLOWED_KEYS = {
    "schema_version", "audit_valid", "ok", "error_code", "require_activity", "profile", "coverage",
    "activation", "chains", "clocks", "signals", "wiring", "activity", "integrity",
    "schema", "planned_count", "report_profile_name_matches_yaml_stem", "report_entries",
    "report_unique_valid_components", "matched_count", "missing_count", "unexpected_count",
    "duplicate_report_id_count", "duplicate_report_extra_entries", "invalid_component_entry_count",
    "missing_ids", "unexpected_ids", "duplicate_report_ids", "duplicate_port_count",
    "duplicate_ports", "implementation_recorded_count", "unknown_domain_count", "by_state",
    "unknown_fields", "runs_missing", "applied_missing", "readers_missing",
    "ready_missing_or_invalid", "failed_missing_or_invalid", "boundary_missing",
    "count", "applied_positive", "applied_zero", "applied_unknown", "readers_positive",
    "readers_zero", "readers_unknown", "assembly_only", "consumption_unknown",
    "assembly_only_ids", "applied_unknown_ids", "never_ran_ids", "failed_ids",
    "reported", "status", "phase_count", "passes_total", "completed_total",
    "failed_passes_total", "peak_us_max", "running_count", "invalid_entry_count",
    "failed_clock_domains", "executor_component", "present", "total_keys", "known_keys",
    "other_keys", "service_drops", "startup_health", "motor", "invalid_input_declarations",
    "invalid_port_declarations", "missing_input_sources", "invalid_output_lists",
    "failure_count", "unknown_count", "failure_reasons", "unknown_reasons",
    "failed_writer_ids", "unknown_writer_ids", "total_findings", "codes", "component_ids",
    "unknown_clock_domain_count",
} | set(audit_host.KNOWN_DOMAINS) | set(audit_host.MOUNT_DOMAINS) | ALLOWED_LITERALS


class FileAndCliTests(unittest.TestCase):
    def setUp(self):
        if (not TEMP_PARENT.is_absolute() or TEMP_PARENT.resolve().parent != Path("E:/FuXuanLab/scratch")
                or not (TEMP_PARENT / "MANIFEST.json").is_file()):
            raise RuntimeError("Set FX_AUDIT_TEST_TMP to a registered scratch task")
        self.tmp_ctx = tempfile.TemporaryDirectory(dir=TEMP_PARENT)
        self.addCleanup(self.tmp_ctx.cleanup)
        self.root = Path(self.tmp_ctx.name)
        self.data = self.root / "data"
        self.data.mkdir()
        (self.data / ".test_mode").write_bytes(b"")
        self.profile = self.root / "expected.yaml"

    def write_pair(self, report=None, yaml_text=None):
        if report is None:
            report, manifest = make_healthy_report_and_manifest()
            yaml_text = make_yaml(manifest["components"])
        self.profile.write_bytes(yaml_text.encode("utf-8-sig"))
        (self.data / "runtime-assembly.json").write_bytes(
            json.dumps(report).encode("utf-8-sig"))

    def test_bom_files_and_cli_exit_codes(self):
        self.write_pair()
        proc = subprocess.run(
            [sys.executable, "-B", str(TOOL_PATH), str(self.data), str(self.profile)],
            capture_output=True, text=True, encoding="utf-8", cwd=str(self.root), timeout=30)
        self.assertEqual(proc.returncode, 0, proc.stdout + proc.stderr)
        obj = json.loads(proc.stdout)
        self.assertTrue(obj["ok"])
        self.assertEqual(proc.stderr, "")

        # Add a missing component to YAML -> exit 1 coverage failure.
        text = self.profile.read_text(encoding="utf-8-sig")
        self.profile.write_text(text + "  - planner.not.installed\n", encoding="utf-8")
        proc2 = subprocess.run(
            [sys.executable, "-B", str(TOOL_PATH), str(self.data), str(self.profile)],
            capture_output=True, text=True, encoding="utf-8", cwd=str(self.root), timeout=30)
        self.assertEqual(proc2.returncode, 1)
        obj2 = json.loads(proc2.stdout)
        self.assertEqual(obj2["coverage"]["missing_ids"], ["planner.not.installed"])

        # Remove .test_mode -> exit 2 fixed code, never reads report.
        (self.data / ".test_mode").unlink()
        (self.data / "runtime-assembly.json").write_text("SECRET BROKEN {", encoding="utf-8")
        proc3 = subprocess.run(
            [sys.executable, "-B", str(TOOL_PATH), str(self.data), str(self.profile)],
            capture_output=True, text=True, encoding="utf-8", cwd=str(self.root), timeout=30)
        self.assertEqual(proc3.returncode, 2)
        obj3 = json.loads(proc3.stdout)
        self.assertFalse(obj3["audit_valid"])
        self.assertEqual(obj3["error_code"], "missing_test_mode")
        self.assertNotIn("SECRET", proc3.stdout + proc3.stderr)
        self.assertNotIn(str(self.data), proc3.stdout)

    def test_missing_test_mode_marker_is_a_directory_rejected(self):
        self.write_pair()
        (self.data / ".test_mode").unlink()
        (self.data / ".test_mode").mkdir()
        with self.assertRaises(audit_host.AuditInputError) as ctx:
            audit_host.load_inputs(self.data, self.profile)
        self.assertEqual(ctx.exception.code, "missing_test_mode")

    def test_corrupt_and_missing_report_codes(self):
        self.write_pair()
        rp = self.data / "runtime-assembly.json"
        rp.write_bytes(b"\xff\xfe broken SECRET_BYTES")
        with self.assertRaises(audit_host.AuditInputError) as ctx:
            audit_host.load_inputs(self.data, self.profile)
        self.assertEqual(ctx.exception.code, "report_invalid_json")

        rp.unlink()
        with self.assertRaises(audit_host.AuditInputError) as ctx2:
            audit_host.load_inputs(self.data, self.profile)
        self.assertEqual(ctx2.exception.code, "missing_report")

        with mock.patch.object(audit_host, "MAX_REPORT_BYTES", 32):
            self.write_pair()
            with self.assertRaises(audit_host.AuditInputError) as ctx3:
                audit_host.load_inputs(self.data, self.profile)
            self.assertEqual(ctx3.exception.code, "report_size")

    def test_does_not_read_or_write_other_files_in_data_dir(self):
        self.write_pair()
        secret = self.data / "pet_memory_private.json"
        secret.write_bytes(b"PRIVATE_CONTENT_SHOULD_NEVER_BE_READ")
        before = sorted(p.name for p in self.data.iterdir())
        mtimes = {p.name: p.stat().st_mtime_ns for p in self.data.iterdir()}
        report, manifest = audit_host.load_inputs(self.data, self.profile)
        result = audit_host.audit_report(report, manifest)
        after = sorted(p.name for p in self.data.iterdir())
        mtimes_after = {p.name: p.stat().st_mtime_ns for p in self.data.iterdir()}
        self.assertEqual(before, after)
        self.assertEqual(mtimes, mtimes_after)
        self.assertNotIn("PRIVATE_CONTENT", json.dumps(result))

    def test_symlink_report_rejected_when_symlinks_supported(self):
        self.write_pair()
        outside = self.root / "outside.json"
        outside.write_bytes(b'{"components": [], "secret": "OUTSIDE_SECRET"}')
        link = self.data / "runtime-assembly.json"
        link.unlink()
        link.write_bytes(b'{"components": [], "secret": "OUTSIDE_SECRET"}')
        with mock.patch.object(audit_host, "_is_link_or_reparse",
                               side_effect=lambda p: Path(p).name == "runtime-assembly.json"):
            with self.assertRaises(audit_host.AuditInputError) as ctx_mock:
                audit_host.load_inputs(self.data, self.profile)
            self.assertEqual(ctx_mock.exception.code, "missing_report")
        link.unlink()
        try:
            link.symlink_to(outside)
        except OSError as exc:
            self.skipTest(f"symlink privilege unavailable: {exc.errno}")
        with self.assertRaises(audit_host.AuditInputError) as ctx:
            audit_host.load_inputs(self.data, self.profile)
        self.assertEqual(ctx.exception.code, "missing_report")

    def test_malformed_report_nodes_never_crash_or_leak(self):
        self.write_pair()
        report = {
            "profile": "x", "components": [
                None, 42, "string-entry", {"component": "has space secret"},
                {"component": "ok.node", "outputs": "not-a-list", "inputs": "bad", "optionalInputs": 7,
                 "readers": "bad", "runs": "ten", "failed": "no", "boundary": "yes", "output": 123},
            ],
            "signals": "not-a-dict", "clocks": {"bad": 1},
        }
        (self.data / "runtime-assembly.json").write_text(json.dumps(report), encoding="utf-8")
        proc = subprocess.run(
            [sys.executable, "-B", str(TOOL_PATH), str(self.data), str(self.profile)],
            capture_output=True, text=True, encoding="utf-8", cwd=str(self.root), timeout=30)
        self.assertEqual(proc.returncode, 1)
        self.assertNotIn("has space secret", proc.stdout)
        self.assertNotIn("Traceback", proc.stderr)
        json.loads(proc.stdout)


if __name__ == "__main__":
    unittest.main(verbosity=2)

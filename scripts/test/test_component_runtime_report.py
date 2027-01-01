"""Offline checks for the component graph CLI. No resident or bridge is started."""
from pathlib import Path
import unittest

if __package__:
    from . import component_runtime_report as runtime
else:
    import component_runtime_report as runtime


PROFILES = Path(__file__).resolve().parents[2] / "code/desktop_unity/Assets/StreamingAssets/Profiles"


def node(name, outputs, inputs=(), optional=()):
    return dict(component=name, domain="Think", inputs=list(inputs), optionalInputs=list(optional),
                outputs=outputs, output=outputs[0], readers={k: 0 for k in outputs}, failed=False, runs=1)


class ManifestChecks(unittest.TestCase):
    def test_shipped_profiles_match_report_generation(self):
        for name in ("daily", "hybrid", "independent", "soul", "matching", "palm", "standard"):
            with self.subTest(name=name):
                old = runtime.read_manifest(PROFILES, name, None)
                new = runtime.read_manifest(PROFILES, name, 3)
                self.assertIn(old["schema"], (1, 2))
                self.assertNotIn("services.feed", old["components"])
                self.assertIn("services.feed", new["components"])
                self.assertEqual("plan.goal" in new["components"], name not in ("palm", "standard"))

    def test_bad_names_and_versions_are_not_treated_as_paths(self):
        for name, version in (("../daily", 3), ("daily.yaml", 3), ("daily", 4), ("daily", 1)):
            with self.assertRaises(ValueError):
                runtime.read_manifest(PROFILES, name, version)

    def test_yaml_subset(self):
        prefix = "schema: 3 # comment\r\ncomponents:\r\n"
        self.assertEqual(runtime.parse_yaml(prefix + "  # processors\r\n  - B\r\n  - A # id"),
                         {"schema": 3, "components": ["B", "A"]})
        for tail in ("", "  - true", "  - A\n  - A", "  - *item", "  - A#value", "  - A\n---",
                     "  - A\ncomponents:\n  - B", "  - ../A", "  - x\t# note", "  - " + "x" * 65):
            with self.subTest(tail=tail), self.assertRaises(ValueError):
                runtime.parse_yaml(prefix + tail)


class ExecutionChecks(unittest.TestCase):
    def setUp(self):
        self.manifest = {"schema": 3, "components": ["source", "consumer"]}
        self.first = node("source", ["a", "b"])
        self.last = node("consumer", ["c"], inputs=["b"], optional=["a", "missing"])
        self.report = {"components": [self.first, self.last]}

    def test_secondary_output_and_absent_optional_input(self):
        self.first["readers"]["b"] = 1
        self.assertEqual(runtime.validate(self.report, self.manifest), [])

    def test_connected_optional_input_must_precede_consumer(self):
        self.report["components"].reverse()
        errors = runtime.validate(self.report, self.manifest)
        self.assertIn("consumer needs a before it runs", errors)
        self.assertIn("consumer needs b before it runs", errors)

    def test_duplicate_secondary_port_and_bad_read_count(self):
        self.last.update(output="b", outputs=["b"], readers={"b": -1})
        errors = runtime.validate(self.report, self.manifest)
        self.assertIn("duplicate port b", errors)
        self.assertIn("invalid port counters on consumer", errors)

    def test_old_report_uses_single_output(self):
        item = {"component": "status", "domain": "Startup", "inputs": [], "output": "status",
                "runs": 1, "failed": False}
        self.assertEqual(runtime.validate({"components": [item]}, {"schema": 1, "components": ["status"]}), [])

    def test_invalid_usage_and_forged_boundaries_are_rejected(self):
        self.first.update(applied=-1, boundary="yes", implementation=10)
        errors = runtime.validate(self.report, self.manifest)
        self.assertIn("invalid applied counter on source", errors)
        self.assertIn("invalid boundary on source", errors)
        self.assertIn("invalid implementation on source", errors)
        self.last.update(output="plan/goal", outputs=["plan/goal"], readers={"plan/goal": 1},
                         boundary=False)
        self.assertIn("missing trusted boundary on consumer", runtime.validate(self.report, self.manifest))


class ActivityChecks(unittest.TestCase):
    def setUp(self):
        # No implementation ID matches a stock profile. The motion provider
        # publishes a second output so the checker must follow port names.
        motion = node("my.motor", ["settings", "motion/worker"])
        motion["domain"] = "Startup"
        body = node("new.pose", ["pose/source"])
        body.update(domain="Startup", applied=140)
        nodes = [motion, body]
        for phase, ports, runs in (
            ("Observe", ("desktop/sense",), 12),
            ("Think", ("resident/observed", "body/measured", "world/observation", "intent/proposal"), 12),
            ("Resolve", ("plan/snapshot", "plan/life", "plan/workspace", "plan/locomotion", "plan/goal"), 12),
            ("Command", ("body/goal", "body/submitted", "body/dispatch"), 14),
            ("Present", ("body/presented",), 140),
        ):
            for port in ports:
                item = node("new." + port.replace("/", "."), [port])
                item.update(domain=phase, runs=runs, ready=True, boundary=port in runtime.BOUNDARIES)
                nodes.append(item)
        self.nodes = {p: n for n in nodes for p in runtime.outputs(n)}
        self.manifest = {"schema": 3, "components": [n["component"] for n in nodes]}
        self.report = {"components": nodes, "signals": {}}
        self.status(motor="provider-presented", owner="provider", state="presented",
                    capability="execute", request="execute", provider="my.motor")

    def status(self, **values):
        for label, value in values.items():
            key = "motor" if label == "motor" else "motor-" + label
            self.report["signals"][key] = {"status": value, "count": 1}

    def errors(self):
        return runtime.activity_errors(self.report, self.manifest)

    def test_coordinator_needs_actual_pose_and_handoff_evidence(self):
        for port in ("body/coordination","pose/extra/poise","pose/extra/brush39","pose/extra/fixation"):
            entry = node("CUSTOM." + port.replace("/", "."), [port])
            entry.update(applied=41, domain="Startup")
            self.report["components"].append(entry)
        self.assertIn("no committed arm handoff observation", self.errors())
        self.report["signals"]["body-transition"] = {"status":"settled","count":1}
        self.assertEqual([], self.errors())
        entry["applied"] = 0
        self.assertIn("pose/extra/fixation was not applied", self.errors())

    def test_startup_check_requires_progress_even_if_counters_are_nonzero(self):
        self.report["components"].append(node("freshness", ["health/startup"]))
        error = "live startup check has not confirmed progress across the whole body"
        self.assertIn(error, self.errors())
        for state in ("stalled", "starting", "waiting-control", "degraded"):
            self.report["signals"]["startup-health"] = {"status": state, "count": 7}
            self.assertIn(error, self.errors())
        self.report["signals"]["startup-health"] = {"status": "ready", "count": 8}
        self.assertEqual([], self.errors())

    def test_custom_backend_and_renamed_terminals(self):
        self.assertEqual(runtime.validate(self.report, self.manifest), [])
        self.assertEqual(self.errors(), [])
        self.status(motor="m17-presented", owner="m17")  # e.g. another M17 entry strategy
        self.assertEqual(self.errors(), [])
        self.status(provider="other")
        self.assertIn("motor-provider does not match the configured motion/worker", self.errors())

    def test_new_report_cannot_hide_its_requested_provider(self):
        self.nodes["motion/worker"]["applied"] = 0
        self.report["signals"].pop("motor-provider")
        self.report["signals"].pop("motor-request")
        errors = self.errors()
        self.assertIn("motor-provider does not match the configured motion/worker", errors)
        self.assertIn("selected execution backend is not presenting", errors)

    def test_fallback_or_stale_presentation_cannot_pass_as_an_execution_backend(self):
        self.status(motor="m4-fallback", owner="m4", state="unavailable", capability="observe-only")
        self.assertIn("selected execution backend is not presenting", self.errors())
        self.status(motor="provider-presented", owner="provider", state="suspended", capability="execute")
        self.assertIn("selected execution backend is not presenting", self.errors())

    def test_every_required_port_must_run_and_remain_valid(self):
        for port in ("plan/workspace", "plan/goal", "body/submitted", "body/dispatch"):
            with self.subTest(port=port):
                item = self.nodes[port]
                item["ready"] = False
                self.assertIn(f"no observed activity on {port}", self.errors())
                item["ready"] = True
                runs = item["runs"]
                item["runs"] = 0
                self.assertIn(f"no observed activity on {port}", self.errors())
                item["runs"] = runs
        self.nodes["body/dispatch"]["runs"] -= 1
        self.assertIn("motor command and receipt counts differ", self.errors())

    def test_a_missing_goal_node_is_not_treated_as_optional(self):
        self.report["components"].remove(self.nodes["plan/goal"])
        self.assertIn("no observed activity on plan/goal", self.errors())

    def test_mounting_the_pose_source_does_not_prove_it_ran(self):
        self.nodes["pose/source"]["applied"] = 0
        self.assertIn("pose/source was installed but never applied", self.errors())

    def test_only_explicit_observation_mode_may_skip_commands(self):
        self.status(motor="m4-selected", owner="m4", state="matching", capability="observe-only")
        for item in self.report["components"]:
            if item["domain"] in ("Resolve", "Command"):
                item.update(runs=0, ready=False)
        self.assertIn("selected execution backend is not presenting", self.errors())
        self.status(request="observe-only")
        self.assertEqual(self.errors(), [])
        self.report["signals"].pop("motor-request")  # R35 compatibility
        self.report["signals"].pop("motor-provider")
        self.assertEqual(self.errors(), [])
        self.nodes["body/submitted"]["runs"] = 1
        self.assertIn("observation-only backend issued motor commands", self.errors())

    def test_r35_execution_precedes_boundary_metadata_and_application_counters(self):
        self.status(motor="m17-presented", owner="m17")
        for key in ("motor-request", "motor-provider"):
            self.report["signals"].pop(key)
        for item in self.report["components"]:
            item.pop("boundary", None)
            item.pop("applied", None)
        self.assertEqual(runtime.validate(self.report, self.manifest), [])
        self.assertEqual(self.errors(), [])

    def test_archived_json_keeps_legacy_m17_delivery_check(self):
        manifest = {"schema": 2, "components": ["motion.m17"]}
        report = {"signals": {"motor": {"status": "m4-fallback"}},
                  "components": [node("old", ["desktop/sense", "intent/proposal", "body/presented"])]}
        self.assertEqual(runtime.activity_errors(report, manifest), ["M17 was selected but is not presenting"])
        report["signals"]["motor"]["status"] = "m17-presented"
        self.assertEqual(runtime.activity_errors(report, manifest), [])


if __name__ == "__main__":
    unittest.main()

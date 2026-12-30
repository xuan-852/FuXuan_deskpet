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

    def test_counter_activity_without_delivery_is_not_healthy_m17(self):
        manifest = {"schema": 3, "components": ["motion.m17", "body.submit"]}
        dispatch = node("body.submit", ["body/submitted"])
        dispatch["runs"] = 0
        report = {"signals": {"motor": {"status": "m4-fallback"}},
                  "components": [node("fake", ["desktop/sense", "intent/proposal", "body/presented"]), dispatch]}
        self.assertEqual(runtime.activity_errors(report, manifest),
                         ["M17 was selected but is not presenting", "no observed activity on body.submit"])
        dispatch["runs"] = 5
        report["signals"]["motor"]["status"] = "m17-presented"
        self.assertEqual(runtime.activity_errors(report, manifest), [])


if __name__ == "__main__":
    unittest.main()

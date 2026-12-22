"""Run with python -B scripts/docs/test_reading_board.py. No live site writes."""
import unittest
from unittest.mock import patch
from pathlib import Path

import reading_board as board


def sample(key, deps=None):
    gate = key.startswith("IN")
    return dict(id=key, stage=1, title="示例", role="Codex" if gate else "开发",
                depends=deps or [], scope=f"reading/{key}/", job="示例", api="示例",
                criteria="示例", proof="示例")


def events(key, gate=False):
    base = dict(id=key, at="2026-12-22 18:00", owner="Codex" if gate else "A", note="校验")
    return [
        dict(base, status="assigned"),
        dict(base, status="submitted", ref="build-A", evidence="test"),
        dict(base, status="accepted", ref="build-A", evidence="check", reviewer="Codex",
             **({"recording": "clip"} if gate else {})),
    ]


class AcceptanceTests(unittest.TestCase):
    def setUp(self):
        self.data = dict(base="a" * 40, updated="2026-12-22", version="test", mission="test",
                         contract=[{"forTasks": [], "text": "contract"}], rules=["rules"], stages=["phase"],
                         tasks=[sample("RD01"), sample("IN01", ["RD01"])], events=[])

    def states(self):
        return [t["status"] for t in board.snapshot(self.data)["tasks"]]

    def test_delivery_does_not_unlock(self):
        self.data["events"] = events("RD01")[:2]
        self.assertEqual(self.states(), ["submitted", "blocked"])
        self.data["events"].append(events("IN01", True)[0])
        with self.assertRaisesRegex(ValueError, "dependencies pending"):
            self.states()

    def test_return_and_review(self):
        attempt = events("RD01")
        reject = dict(attempt[-1], status="returned", note="错行")
        self.data["events"] = attempt[:2] + [reject]
        self.assertEqual(self.states(), ["returned", "blocked"])
        self.data["events"].extend(attempt[1:])
        self.assertEqual(self.states(), ["accepted", "ready"])

    def test_evidence_and_reviewer_are_required(self):
        for field in ("ref", "evidence", "reviewer", "note"):
            with self.subTest(field=field):
                self.data["events"] = events("RD01")
                del self.data["events"][-1][field]
                with self.assertRaises(ValueError):
                    self.states()
        self.data["events"] = events("RD01")
        self.data["events"][-1]["ref"] = "other-version"
        with self.assertRaisesRegex(ValueError, "revision changed"):
            self.states()

    def test_gates(self):
        self.data["events"] = events("RD01") + events("IN01", True)
        self.assertEqual(self.states(), ["accepted", "accepted"])
        del self.data["events"][-1]["recording"]
        with self.assertRaisesRegex(ValueError, "recording"):
            self.states()
        self.data["tasks"][-1] = sample("IN03", ["RD01"])
        self.data["events"] = events("RD01") + events("IN03", True)
        with self.assertRaisesRegex(ValueError, "trial"):
            self.states()
        self.data["events"][-1].update(trial="zip", fallback="previous")
        self.assertEqual(self.states(), ["accepted", "accepted"])

    def test_invalid_plan(self):
        first = sample("RD01")
        for bad in [sample("RD01"), sample("RD02", ["RD02"]), sample("RD02", ["RD03"]),
                    dict(sample("RD02"), scope="reading/RD01/child/"),
                    dict(sample("RD02"), scope="reading/../")]:
            self.data["tasks"] = [first, bad]
            with self.assertRaises(ValueError):
                self.states()

    def test_review_link_is_local(self):
        for present in (False, True):
            with patch.object(Path, "is_file", return_value=present):
                html = board.render(self.data)
                self.assertEqual(html.count('href="reading-01-review.html"'), int(present))
                self.assertEqual(html.count('href="reading-02-review.html"'), int(present))
                self.assertEqual(html.count('href="reading-03-review.html"'), int(present))
                self.assertEqual(html.count('href="reading-04-review.html"'), int(present))
                self.assertEqual(html.count('href="reading-speed.html"'), int(present))

    def test_untrusted_text(self):
        self.data["mission"] = "</script><script>bad()"
        html = board.render(self.data)
        self.assertNotIn(self.data["mission"], html)
        self.assertIn(r"\u003c/script>", html)

    def test_site_install_and_rebuild(self):
        for journal in [True, False]:
            name, base, template = (("build_journal.py", "HERE", "fx_journal.html") if journal
                                    else ("build.py", "SRC", "template.html"))
            tag = '<a href="#watch" data-group="review">' if journal else '<a href="#metrics" data-route="metrics"'
            page = tag + "if(a.dataset.group==='review'||a.dataset.group==='notes')"
            source = f'def build(mode):\n    template = ({base} / "{template}").read_text(encoding="utf-8")\n    return template\n'
            b, f = Path(name), Path(template)
            index = Path("index.html" if journal else "dist/index.html")
            files = {b: source, f: page, index: page}
            with patch.object(Path, "read_text", lambda p, **kw: files[p]):
                args = (b, f, "board", tag, "验收", "data-reading-desk")
                changes = board.link_changes(*args)
                files.update(changes)
                self.assertEqual(board.link_changes(*args), changes)
                ns = {base: Path(".")}
                exec(changes[b], ns)
                self.assertEqual(ns["build"]("release"), page)
                self.assertEqual(ns["build"]("dev"), changes[index])

    @unittest.skipUnless(board.LEDGER.exists(), "Standalone test without project ledger")
    def test_official_ledger(self):
        ledger = board.read_ledger()
        tasks = board.snapshot(ledger)["tasks"]
        apis = {task["id"]: task["api"] for task in tasks}
        for key, signature in {
            "RD06": "explain(ask,{complete,signal})",
            "RD07": "createSession({request,stop,render,clear})",
            "RD08": "mountPanel(root,{onStop,onResume,onClose})",
            "RD09": "createReadingHandler({explain,authorize,currentEpoch})",
        }.items():
            with self.subTest(key=key):
                self.assertIn(signature, apis[key])
        self.assertEqual(sum(t["gate"] for t in tasks), 3)
        self.assertEqual(len(tasks), 15)
        if not ledger["events"]:
            self.assertEqual([t["id"] for t in tasks if t["status"] == "ready"],
                             ["RD01", "RD02", "RD03", "RD04"])
        self.assertNotIn(board.SLOT, board.render(ledger))


if __name__ == "__main__":
    unittest.main()

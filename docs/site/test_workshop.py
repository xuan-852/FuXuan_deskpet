"""Run with python -B docs/site/test_workshop.py. No live claims or site rewrites."""
from copy import deepcopy
import json
from pathlib import Path
import re
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import build, workshop as w
else:
    import build
    import workshop as w


def event(action, actor="RedHarbor", key="W01", proof="fixture / rev0"):
    return dict(action=action, actor=actor, id=key, note="fixture", proof=proof,
                at="2026-12-23T00:00:00+08:00")


def passed(key):
    return [event("claim", key=key), event("submit", key=key), event("approve", "BlueLake", key)]


class Workshop(unittest.TestCase):
    def setUp(self):
        self.plan = w.load(w.DATA / "workshop.json")

    def board(self, *events):
        return w.snapshot(self.plan, events)

    def task(self, key, *events):
        return w.brief(self.board(*events), key)["task"]

    def test_shared(self):
        b = self.board()
        self.assertEqual({t["id"] for t in b["tasks"] if t["status"] == "ready"},
                         {"S01", "W01", "W02", "P04", "L01", "L02"})
        self.assertEqual(len(self.task("W01")["routes"]), 4)
        self.assertEqual(len({t["id"] for t in b["tasks"]}), 37)
        self.assertEqual(len(b["routes"]), 4)
        self.assertTrue(all(len(r["steps"]) == 3 for r in b["routes"]))
        self.assertEqual(self.task("W05", *passed("W01"))["status"], "ready")
        self.assertEqual(len(w.brief(self.board(*passed("W01")), "W05")["upstream"]), 1)

    def test_episode_gate(self):
        b = self.board()
        self.assertEqual(b["tasks"][0]["id"], "S01")
        self.assertEqual(len(w.brief(b, "S07")["focus"]["gates"]), 5)
        events = passed("S01")
        for key in ("S02", "S03", "S04", "S05"):
            self.assertEqual(self.task(key, *events)["status"], "ready")
            events.append(event("claim", key=key))
        for key in ("S02", "S03", "S04", "S05"):
            self.assertEqual(self.task("S06", *events)["status"], "blocked")
            events.extend(passed(key)[1:])
        self.assertEqual(self.task("S06", *events)["status"], "ready")
        self.assertEqual(self.task("S07", *events)["missing"], ["S06"])
        self.assertEqual(self.task("S07", *events, *passed("S06"))["status"], "ready")

    def test_rest_parallel_and_review(self):
        events = []
        for key in ("W01", "W05", "L01", "L02", "L03", "L04"):
            events.extend(passed(key))
        for key in ("R01", "R02", "R03", "R04"):
            events.append(event("claim", key=key))
        self.assertEqual(self.task("R05", *events)["status"], "blocked")
        for key in ("R01", "R02", "R03"):
            events.extend(passed(key)[1:])
        self.assertEqual(self.task("R05", *events)["status"], "ready")
        events.extend(passed("R05"))
        self.assertEqual(self.task("R07", *events)["missing"], ["R06"])
        events.extend(passed("R04")[1:])
        events.extend(passed("R06"))
        events.extend(passed("R07"))
        self.assertEqual(self.task("R08", *events)["status"], "ready")

    def test_seat_revision_releases_old_claim_and_keeps_evidence(self):
        events = w.load(w.LEDGER)
        boundary = next(i for i,e in enumerate(events)
                        if e["id"] == "R06" and e["action"] == "supersede")
        events = events[:boundary+1]
        task = self.task("R06", *events)
        self.assertEqual((task["status"], task["owner"], task["history"]), ("ready", "", []))
        self.assertEqual([e["action"] for e in task["archive"]["history"]],
                         ["claim", "submit", "return"])
        self.assertNotIn("scripts/motion/rest_support_probe.py", task["scope"])
        with self.assertRaises(ValueError):
            self.board(*events, event("submit", "GreenCastle", "R06"))
        events.append(event("claim", "RedHarbor", "R05"))
        self.assertEqual(self.task("R06", *events)["status"], "ready")
        events.append(event("claim", "GreenCastle", "R06"))
        self.assertEqual(self.task("R06", *events)["owner"], "GreenCastle")
        self.assertEqual(self.task("R07", *events)["status"], "blocked")

    def test_ready_until_all_done(self):
        events = []
        for _ in self.plan["tasks"]:
            choices = [t for t in self.board(*events)["tasks"] if t["status"] == "ready"]
            self.assertTrue(choices)
            events.extend(passed(choices[0]["id"]))
        self.assertTrue(all(t["status"] == "accepted" for t in self.board(*events)["tasks"]))

    def test_blocked_and_draft(self):
        for key in ("W05", "IN03", "ai_1", "unknown"):
            with self.assertRaises(ValueError):
                self.board(event("claim", key=key))
        with self.assertRaises(ValueError):
            self.board(*passed("W01")[:2], event("claim", key="W05"))

    def test_invalid_plan(self):
        for change in ("cycle", "path", "id", "route"):
            plan=deepcopy(self.plan)
            if change=="cycle":
                plan["tasks"][0]["needs"]=["W05"]
            elif change=="path":
                plan["tasks"][0]["scope"]=["../../escape"]
            elif change=="id":
                plan["tasks"].append(plan["tasks"][0])
            else:
                plan["routes"][0]["steps"][0]["needs"]=["unknown"]
            with self.assertRaises(ValueError):
                w.snapshot(plan, [])

    def test_file_overlap(self):
        self.plan["tasks"][1]["scope"]=[self.plan["tasks"][0]["scope"][0].lower()]
        self.assertEqual(self.task("W02", event("claim"))["busy"], ["W01"])
        with self.assertRaises(ValueError):
            self.board(event("claim"),event("claim","GreenCastle","W02"))

    def test_proof_and_ownership(self):
        for evt in (event("submit", proof=""),event("submit","GreenCastle"),
                    event("claim","GreenCastle"),event("approve","BlueLake"),
                    event("release","GreenCastle")):
            with self.assertRaises(ValueError):
                self.board(event("claim"),evt)
        with self.assertRaises(ValueError):
            self.board(event("claim"),event("submit"),event("approve","BlueLake",proof=""))
        with self.assertRaises(ValueError):
            self.board(event("claim","BlueLake"),event("submit","BlueLake"),event("approve","BlueLake"))

    def test_review_and_takeover(self):
        prefix = [event("claim"),event("submit"),event("return","BlueLake")]
        self.assertEqual(self.task("W01",*prefix)["status"], "returned")
        self.assertEqual(self.task("W01",*prefix,event("submit"),event("approve","BlueLake"))["status"],"accepted")
        prefix.extend([event("takeover","BlueLake"),event("submit","BlueLake")])
        with self.assertRaises(ValueError):
            self.board(*prefix,event("approve","BlueLake"))
        result = self.task("W01",*prefix,event("approve","GreenCastle"))
        self.assertEqual((result["owner"],result["status"]), ("BlueLake","accepted"))

    def test_release(self):
        t=self.task("W01",event("claim"),event("release"),event("claim","GreenCastle"))
        self.assertEqual(t["owner"],"GreenCastle")

    def test_ledger_and_lock(self):
        with tempfile.TemporaryDirectory() as tmp:
            ledger=Path(tmp)/"events.json"
            ledger.write_text("[]",encoding="utf-8")
            with w.writer(ledger):
                with self.assertRaises(ValueError):
                    with w.writer(ledger):
                        self.fail()
                w.record(self.plan,ledger,event("claim"))
            old=ledger.read_bytes()
            with w.writer(ledger), self.assertRaises(ValueError):
                w.record(self.plan,ledger,event("claim","GreenCastle"))
            self.assertEqual(old,ledger.read_bytes())
            self.assertEqual(list(Path(tmp).iterdir()),[ledger])

    def test_full_vision_and_release(self):
        with tempfile.TemporaryDirectory() as tmp, patch.object(build,"DIST",Path(tmp)):
            dev=build.build("dev",board=self.board(),quiet=True).read_text(encoding="utf-8")
            data=json.loads(re.search(r'<script id="site-data" type="application/json">(.*?)</script>',dev,re.S)[1])
            self.assertIn("项目的野心和现在的位置", data["visions"][1]["body"])
            self.assertEqual(len(data["workshop"]["tasks"]),len(self.plan["tasks"]))
            for field, version in (("h04Brief", "H04"), ("h041Brief", "H04.1")):
                source = build.HERE.parent / "evidence" / (version + "-GOAL.md")
                self.assertEqual(data[field], source.read_text(encoding="utf-8"))
            self.assertIn("256 主批 + 16 弱提示 + 80 复述控制", data["h041Brief"])
            self.assertNotIn("Analyzed AGENT_CONSTRAINTS",data["visions"][1]["body"])
            manual=build.build("release",quiet=True).read_text(encoding="utf-8")
            self.assertNotIn("h041Brief", manual)
            self.assertNotIn("H04.1-GOAL.md", manual)
            for word in ("workshop.py","workshop_events","GreenCastle","书阁的两只钟","id=\"nav-workshop\"","RedHarbor"):
                self.assertNotIn(word,manual)


if __name__=="__main__":
    unittest.main(verbosity=2)

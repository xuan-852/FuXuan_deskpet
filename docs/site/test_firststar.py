"""Offline checks for the spring roadmap. No edits to the real task ledger or dist."""
import json
from pathlib import Path
import re
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import build, workshop
else:
    import build
    import workshop


class FirstStar(unittest.TestCase):
    def setUp(self):
        self.plan = json.loads((build.DATA / "first_star.json").read_text(encoding="utf-8"))
        self.tree = {"nodes": [{"id": "goal-spring", "pct": 78}]}

    def test_versions_share_progress(self):
        for scene in self.plan["scenes"]:
            scene["proof"] = {}
        self.plan["scenes"][0]["proof"] = {"native": "isolated player", "commit": "rev"}
        self.plan["scenes"][1]["proof"] = {"commit": "rev", "native": "desktop", "recording": "take 1"}
        data = build.first_star_plan(self.plan, self.tree)
        self.assertEqual(data["scenes"][0]["proof"], ["rev", "isolated player"])
        goal = self.tree["nodes"][0]
        self.assertNotIn("pct", goal)
        self.assertIn("1 / 6 可录制", goal["metrics"])

    def test_no_missing_or_blank_evidence(self):
        for proof in ({"native": "native only"}, {"commit": "  "}, {"recording": "cut"},
                      {"commit": "rev", "recording": "clip"}, "abc", [], {"extra": "?"}):
            with self.subTest(proof=proof), self.assertRaises(ValueError):
                self.plan["scenes"][0]["proof"] = proof
                build.first_star_plan(self.plan, self.tree)

    def test_current_phase_must_exist(self):
        self.plan["current"] = "missing"
        with self.assertRaises(ValueError):
            build.first_star_plan(self.plan, self.tree)

    def screening(self):
        part = dict(name="初遇", scene="name", title="名字与星", kind="宿主录像",
                    result="显示称呼", limit="隔离", evidence=["版本一"], clips=[
                        dict(slug="feature-test", label="初遇", src="20261227-a/front.mp4",
                             poster="20261227-a/front.png", note="未剪辑", marks=[[1.25, "留名"]])])
        self.plan["review"]["program"] = [part]
        return part

    def test_screening_has_its_own_review_scope(self):
        part = self.screening()
        for scene in self.plan["scenes"]:
            scene["proof"] = {}
        build.first_star_plan(self.plan, self.tree)
        self.assertIn("0 / 6 可录制", self.tree["nodes"][0]["metrics"])
        self.assertEqual(part["clips"][0]["poster"], build.review_media("20261227-a/front.png"))
        self.assertEqual(part["clips"][0]["src"], build.review_media("20261227-a/front.mp4"))

    def test_screening_rejects_invalid_sources_and_collisions(self):
        slug = self.plan["review"]["tracks"][0]["clips"][0]["slug"]
        for key, bad in [("slug",slug), ("slug","x:y"), ("poster","../foo.png"),
                         ("poster","20261227-a/front.mp4"), ("src","D:/foo.mp4"),
                         ("marks",[[2,"1"],[1,"2"]]), ("marks",[[-1,"片头"]])]:
            with self.subTest(key=key,bad=bad), self.assertRaises(ValueError):
                part = self.screening()
                part["clips"][0][key] = bad
                build.first_star_plan(self.plan, self.tree)

    def test_current_program(self):
        program = self.plan["review"].get("program", [])
        build.first_star_plan(self.plan, self.tree)
        for part in program:
            for item in part["clips"]:
                self.assertTrue(item["src"].startswith("file:///E:/FuXuanLab/scratch/"))

    def test_response_comparison_preserves_prior_clips(self):
        groups = self.plan["review"]["program"]
        group = next(p for p in groups if p["clips"][0]["slug"] == "response-turn")
        previous = next(p for p in groups if p["clips"][0]["slug"] == "garden-turn")
        self.assertEqual(group["scene"], "dusk")
        self.assertTrue(previous["supplement"])
        self.assertEqual([c["slug"] for c in group["clips"] if not c.get("archive")],
                         ["response-turn", "response-previous"])
        self.assertEqual(group["clips"][1]["src"], previous["clips"][0]["src"])
        self.assertTrue({"response-tap", "response-repeat", "response-lost"}.issubset(
            {c["slug"] for c in group["clips"] if c.get("archive")}))
        for clip in group["clips"]:
            if clip["slug"] != "response-previous":
                self.assertTrue(clip["src"].startswith("20261228-H26/"))
            self.assertTrue(all(0 <= t < 20 for t, _ in clip["marks"]))
            self.assertEqual(clip["poster"], clip["src"].replace("/rain.mp4", "/poster.png"))
        build.first_star_plan(self.plan, self.tree)

    def test_garden_takes(self):
        program = self.plan["review"]["program"]
        group = next(p for p in program if p["clips"][0]["slug"] == "garden-turn")
        self.assertEqual(group["scene"], "dusk")
        clips = group["clips"]
        self.assertEqual([c["slug"] for c in clips if not c.get("archive")],
                         ["garden-turn", "garden-old", "garden-plain", "garden-match", "garden-calm"])
        self.assertEqual({c["slug"] for c in clips if c.get("archive")},
                         {"garden-early", "garden-bank", "garden-leaf", "garden-rain",
                          "garden-idle", "garden-backup"})
        self.assertEqual(len(set(c["src"] for c in clips)), len(clips))
        for c in clips:
            self.assertTrue(c["src"].startswith("20261227-H25/"))
            self.assertTrue(c["src"].endswith("/rain.mp4"))
            self.assertEqual(c["poster"], c["src"].replace("/rain.mp4", "/poster.png"))
            duration = 60 if c["slug"] == "garden-idle" else 20
            self.assertTrue(all(0 <= t < duration for t, _ in c["marks"]))
        build.first_star_plan(self.plan, self.tree)

    def test_terrace_takes(self):
        program = self.plan["review"]["program"]
        group = next(p for p in program if p["clips"][0]["slug"] == "terrace-leaf")
        self.assertEqual(group["scene"], "dusk")
        clips = group["clips"]
        self.assertEqual([c["slug"] for c in clips], ["terrace-leaf", "terrace-match", "terrace-rain"])
        self.assertEqual(len({c["src"] for c in clips}), 3)
        for clip in clips:
            self.assertTrue(clip["src"].startswith("20261227-H24/"))
            self.assertTrue(clip["poster"].endswith("/poster.png"))
            self.assertTrue(all(0 <= t < 20 for t, _ in clip["marks"]))
        build.first_star_plan(self.plan, self.tree)

    def test_cloud_screening(self):
        program = self.plan["review"]["program"]
        cloud = next(p for p in program if any(c["slug"] == "sky-dusk" for c in p["clips"]))
        self.assertEqual(cloud["scene"], "dusk")
        main = {c["slug"]: c for c in cloud["clips"] if not c.get("archive")}
        for slug in ("sky-noon", "sky-rain", "sky-dusk", "day-noon", "day-rain", "day-stop", "day-body"):
            self.assertTrue(main[slug]["src"].endswith(".mp4"))
            self.assertIn("poster", main[slug])
        self.assertIn("匿名", cloud["limit"])

    def test_handoff_clocks(self):
        group = next(p for p in self.plan["review"]["program"] if p["clips"][0]["slug"] == "join4")
        newer, chat, body, window = group["clips"]
        self.assertEqual([c["slug"] for c in group["clips"]], ["join4", "join4-chat", "handoff", "handoff-chat"])
        self.assertEqual((newer["frames"], chat["startFrame"], chat["frames"]), (1260, 32, 472))
        for (a, _), (b, _) in zip(newer["marks"][:2], chat["marks"][:2]):
            self.assertLess(abs((a-b) * 30 - chat["startFrame"]), 1)
        self.assertEqual((body["startFrame"], body["frames"]), (0, 1260))
        self.assertEqual((window["startFrame"], window["frames"]), (35, 469))
        for clip in (newer, chat, body, window):
            self.assertTrue(all(0 <= t * 30 < clip["frames"] for t, _ in clip["marks"]))
        for (left, _), (right, _) in zip(body["marks"][:2], window["marks"][:2]):
            self.assertLess(abs((left - right) * 30 - window["startFrame"]), 1)

    def test_review_paths(self):
        url = build.review_media("20261227-a/run 1/实录.mp4")
        self.assertTrue(url.startswith("file:///E:/FuXuanLab/scratch/20261227-a/run%201/"))
        for bad in ("../a.mp4", "https://example.com/x.mp4", "20261227-a/../file.mp4",
                    "20261227-a/template.html", "20261227-a/video:stream.mp4", "D:/local/file.mp4"):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                build.review_media(bad)

    def test_integration_does_not_clear_scene_gates(self):
        for scene in self.plan["scenes"]:
            scene["proof"] = {}
        row = ["星阵", "候选", "已提交", "待实机验证"]
        self.plan["integration"] = {"caption": "build 1", "rows": [row]}
        build.first_star_plan(self.plan, self.tree)
        self.assertIn("0 / 6 可录制", self.tree["nodes"][0]["metrics"])
        for bad in (None, {}, {"caption": "", "rows": [row]}, {"caption": "build 1", "rows": [row[:3]]}):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                self.plan["integration"] = bad
                build.first_star_plan(self.plan, self.tree)

    def test_recording_is_not_release_evidence(self):
        for scene in self.plan["scenes"]:
            scene["proof"] = {}
        tracks = [dict(id=name, scene="recall", clips=[dict(src=f"20261227-a/{name}.mp4")])
                  for name in ("A", "B")]
        self.plan["review"] = {"tracks": tracks}
        product = build.first_star_plan(self.plan, self.tree)
        self.assertTrue(product["review"]["tracks"][0]["clips"][0]["src"].startswith("file:"))
        self.assertIn("0 / 6 可录制", self.tree["nodes"][0]["metrics"])

    def test_no_incomplete_review(self):
        self.plan["review"] = {"tracks": []}
        with self.assertRaises(ValueError):
            build.first_star_plan(self.plan, self.tree)
        self.plan["review"]["tracks"] = [dict(id=k, scene="recall", clips=[]) for k in ("A", "B")]
        with self.assertRaises(ValueError):
            build.first_star_plan(self.plan, self.tree)

    def test_review_scene_links(self):
        tracks = self.plan.get("review", {}).get("tracks", [])
        tracks = tracks + self.plan.get("review", {}).get("program", [])
        targets = [clip["slug"] for track in tracks for clip in track["clips"] if "slug" in clip]
        self.assertEqual(len(targets), len(set(targets)))
        for slug in targets:
            self.assertRegex(slug, r"^[a-z][a-z0-9-]*$")
        for scene in self.plan["scenes"]:
            for _, url in scene.get("links", []):
                if url.startswith("#first-star:review:"):
                    self.assertIn(url.split(":", 2)[2], targets)

    def test_review_image_pairs(self):
        review = self.plan.get("review", {})
        tracks = review.get("tracks", [])
        if "feature" in review:
            self.assertIn(review["feature"], [t["id"] for t in tracks])
        for track in tracks:
            by_label = {clip["label"]: clip["src"] for clip in track["clips"]}
            self.assertEqual(len(by_label), len(track["clips"]))
            self.assertFalse(track["clips"][0].get("archive", False))
            for clip in track["clips"]:
                marks = clip.get("marks", [])
                self.assertEqual(marks, sorted(marks))
                for second, name in marks:
                    self.assertGreaterEqual(second, 0)
                    self.assertTrue(name.strip())
                if "compareWith" not in clip:
                    continue
                other = by_label[clip["compareWith"]]
                self.assertNotEqual(clip["src"], other)
                for path in (clip["src"], other):
                    self.assertIn(Path(path).suffix.lower(), (".png", ".jpg", ".webp"))

    def test_release_isolation(self):
        board = workshop.snapshot(workshop.load(workshop.DATA / "workshop.json"), [])
        with tempfile.TemporaryDirectory() as tmp, patch.object(build, "DIST", Path(tmp)):
            dev = build.build("dev", board=board, quiet=True).read_text(encoding="utf-8")
            manual = build.build("release", quiet=True).read_text(encoding="utf-8")
        def payload(page):
            return json.loads(re.search(r'<script id="site-data" type="application/json">(.*?)</script>', page, re.S)[1])
        data = payload(dev)
        self.assertEqual(len(data["firstStar"]["scenes"]), 6)
        self.assertEqual(len(data["firstStar"]["roles"]), 4)
        self.assertEqual(data["workshop"]["tasks"], board["tasks"])
        goal = next(n for n in data["site"]["tree"]["nodes"] if n["id"] == "goal-spring")
        self.assertEqual(goal["label"], data["firstStar"]["title"])
        self.assertNotIn("firstStar", payload(manual))
        self.assertNotIn("fs-films", manual)
        self.assertNotIn("FuXuanLab/scratch", manual)
        for word in ("function createMainline", "integration/first-star", "fs-hero", "PeachRiver", "BlueLake"):
            self.assertIn(word, dev)
            self.assertNotIn(word, manual)


if __name__ == "__main__":
    unittest.main(verbosity=2)

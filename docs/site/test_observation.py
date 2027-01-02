"""Offline snapshot checks. No video, Ollama or production data required."""
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import build, workshop
else:
    import build
    import workshop


class Observation(unittest.TestCase):
    def setUp(self):
        self.data = build.observation_data()
        frames = self.data["frames"]
        self.index = {ms: i for i, ms in enumerate(frames)}

    def test_sampling_and_counts(self):
        self.assertEqual(len(self.index), 5228)
        self.assertEqual(sorted(self.index), self.data["frames"])
        self.assertEqual(len(self.data["scan"]), 36)
        packets = list(self.data["scan"])
        for i, packet in enumerate(packets):
            self.assertEqual(len(packet["times"]), 6)
            self.assertTrue(all(i*6 <= t < i*6+6 for t in packet["times"]))
        times = {t for p in packets for t in p["times"]}
        self.assertEqual(len(times), 216)
        for shot in self.data["shots"]:
            self.assertEqual([len(shot[k]) for k in ("blind", "detail", "pairs")], [2, 3, 4])
            for p in shot["blind"] + shot["detail"]:
                self.assertEqual(len(p["times"]), 8)
                self.assertEqual(p["times"], shot["blind"][0]["times"])
            packets.extend(shot["blind"] + shot["detail"] + shot["pairs"])
        self.assertEqual(len(packets), 63)
        for p in packets:
            self.assertTrue(p["text"].strip())
            self.assertTrue(p["src"].startswith("file:///E:/FuXuanLab/scratch/"))
            self.assertEqual(sorted(p["times"]), p["times"])
            for t in p["times"]:
                self.assertIn(round(t*1000), self.index)
                times.add(t)
        self.assertEqual(len(times), 289)

    def test_tracks_and_peak_pairs(self):
        self.assertEqual([len(s["pts"]) for s in self.data["shots"]], [153, 85, 82])
        for s in self.data["shots"]:
            pts = s["pts"]
            start, stop = [self.index[round(t*1000)] for t in (pts[0], s["end"])]
            self.assertEqual(self.data["frames"][start:stop], [round(t*1000) for t in pts])
            self.assertEqual(len(s["regions"]), 4)
            for box in s["regions"] + s["boxes"]:
                x, y, r, b = box
                self.assertTrue(0 <= x < r <= 640 and 0 <= y < b <= 320)
            self.assertEqual(len(s["changes"]), 4)
            for row, packet in zip(s["changes"], s["pairs"]):
                self.assertEqual(len(row), len(pts)-1)
                self.assertTrue(all(0 <= v <= 50 for v in row))
                selected = []
                for n in sorted(range(1, len(pts)), key=lambda k: -row[k-1]):
                    if all(abs(pts[n]-pts[k]) >= .60 for k in selected):
                        selected.append(n)
                    if len(selected) == 3:
                        break
                self.assertEqual(packet["times"], [pts[j] for n in sorted(selected) for j in (n-1, n)])

    def test_release_and_inert_text(self):
        board = workshop.snapshot(workshop.load(workshop.DATA / "workshop.json"), [])
        trap = "</script><script>window.observationTest=1</script>"
        snapshot = json.loads((build.DATA / "observation.json").read_text(encoding="utf-8"))
        self.assertNotIn("Users", str(snapshot))
        self.data["scan"][0]["text"] = trap
        with tempfile.TemporaryDirectory() as tmp, patch.object(build, "DIST", Path(tmp)):
            with patch.object(build, "observation_data", return_value=self.data):
                dev = build.build("dev", board=board, quiet=True).read_text(encoding="utf-8")
            with patch.object(build, "observation_data", side_effect=AssertionError):
                manual = build.build("release", quiet=True).read_text(encoding="utf-8")
        self.assertNotIn(trap, dev)
        self.assertIn(r"\u003c/script>\u003cscript>window.observationTest", dev)
        for marker in ("renderObservation", "20261227-video-observe", "动作对照", "ov-compare"):
            self.assertIn(marker, dev)
            self.assertNotIn(marker, manual)


if __name__ == "__main__":
    unittest.main()

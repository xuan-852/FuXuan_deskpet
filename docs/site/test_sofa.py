"""Checks for the frozen sofa measurement, without running a model or opening user data."""
import hashlib
import json
from pathlib import Path
import unittest

try:
    if __package__:
        from . import track_sofa as cpu
    else:
        import track_sofa as cpu
except ModuleNotFoundError as exc:
    if exc.name not in ("cv2", "numpy", "imageio_ffmpeg"):
        raise
    cpu = None

ROOT = Path(__file__).parent


class Sofa(unittest.TestCase):
    def setUp(self):
        self.data = json.loads((ROOT / "data/observation.json").read_text(encoding="utf8"))
        self.results = self.data["cpu"]["results"]

    def test_frozen_algorithm_and_timeline(self):
        code = (ROOT / "track_sofa.py").read_text(encoding="utf8").encode("utf8")
        self.assertEqual(hashlib.sha256(code).hexdigest(), self.data["cpu"]["algorithm"])
        self.assertEqual(len(self.results), 3)
        for result, shot in zip(self.results, self.data["shots"]):
            self.assertGreater(result["computeMs"], 0)
            self.assertGreater(result["decodeMs"], 0)
            for track in result["tracks"].values():
                self.assertEqual(len(track), len(shot["pts"]))
                for item in track:
                    self.assertTrue(0 <= item["q"] <= 1)
                    if item["state"] != "unknown":
                        x, y = item["p"]
                        self.assertTrue(0 <= x < 960 and 0 <= y < 540)
            edges = shot["pts"] + [shot["end"]]
            for event in result["events"]:
                a, b = edges.index(event["start"]), edges.index(event["end"])
                self.assertEqual(event["frames"], b-a)
                self.assertTrue(all(r["state"] == event["state"]
                                    for r in result["tracks"][event["key"]][a:b]))

    def test_main_and_holdouts(self):
        a, b, c = self.results
        hold, = [e for e in a["events"] if e["state"] == "hold"]
        self.assertLessEqual(abs(hold["start"]-90.289), .1)
        self.assertGreater(hold["end"], 94.977)
        self.assertTrue(any(e["state"] == "shut" and e["start"] <= 91.647 < e["end"]
                            for e in a["events"]))
        self.assertFalse(any(e["state"] == "hold" for r in (b,c) for e in r["events"]))
        self.assertFalse(any(e["state"] == "reach" for r in self.results for e in r["events"]))
        self.assertEqual(sum(r["state"] == "unknown" for r in b["tracks"]["orange"]), 5)
        self.assertEqual(b["tracks"]["silver"][-1]["state"], "origin")
        # Do not silently turn the missed blink into a positive, or infer a hidden eye.
        self.assertEqual(sum(r["state"] == "shut" for r in b["tracks"]["eyes"]), 5)
        self.assertFalse(any(e["state"] == "shut" for e in b["events"]))
        event, = [e for e in c["events"] if e["state"] == "shut"]
        self.assertFalse(event["both"])

    @unittest.skipIf(cpu is None, "Install the optional offline CPU toolchain")
    def test_events_follow_shifted_timestamps(self):
        for shot, result in zip(self.data["shots"], self.results):
            times = [t+30 for t in shot["pts"]+[shot["end"]]]
            tracks = result["tracks"]
            for item in tracks["silver"]:
                if item["state"] == "hold":
                    item["state"] = "near"
            events = cpu.summarize(tracks, times, result["width"])
            self.assertEqual(len(events), len(result["events"]))
            for hit, original in zip(events, result["events"]):
                self.assertEqual(hit["state"], original["state"])
                self.assertAlmostEqual(hit["start"], original["start"]+30)
                self.assertAlmostEqual(hit["end"], original["end"]+30)

    @unittest.skipIf(cpu is None, "Install the optional offline CPU toolchain")
    def test_moving_near_edge_is_not_stable(self):
        tr = [dict(p=[i*5, 100], state="near") for i in range(26)]
        tracks = dict(silver=tr, orange=[], eyes=[])
        self.assertEqual(cpu.summarize(tracks, [i/25 for i in range(27)], 80), [])


if __name__ == "__main__":
    unittest.main()

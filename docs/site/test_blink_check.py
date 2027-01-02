"""Synthetic negatives, symmetry and snapshot checks for eye evidence."""
import json
from pathlib import Path
import unittest

if __package__:
    from . import blink_check
else:
    import blink_check


def assess(text, lengths=None, mirror=False):
    # O/C both open/closed, A one opening eye, R a single visible closure,
    # U both unreadable, X unreliable anchor, W contradicting eye states.
    pairs = {"O":"oo", "C":"ss", "A":"ou", "B":"uo", "R":"us", "L":"su",
             "U":"uu", "X":"ss", "W":"os"}
    state = {"o":"open", "s":"shut", "u":"unknown"}
    samples, edges = [], [0.0]
    for token, dt in zip(text, lengths or [.04]*len(text)):
        a, b = pairs[token][::-1] if mirror else pairs[token]
        samples.append(dict(left=state[a], right=state[b], q=.20 if token=="X" else .8))
        edges.append(edges[-1]+dt)
    before = json.dumps(samples)
    events = blink_check.verify(samples, edges)
    assert json.dumps(samples) == before
    return events


class BlinkCheck(unittest.TestCase):
    def test_single_brief_transition(self):
        for text in ("OCCO", "OCCAO", "OACCO"):
            for mirror in (False, True):
                event, = assess(text, mirror=mirror)
                self.assertEqual(event["kind"], "bilateral")
                self.assertEqual(event["stop"]-event["start"], 2)
                self.assertEqual(event["pairedFrames"], 2)
                self.assertEqual(event["pre"], 0)
                self.assertEqual(event["post"], len(text)-1)

    def test_insufficient_evidence(self):
        for text in ("OCO", "OCUCO", "OCCUO", "OUCCO", "CCO", "OCC", "OXXO",
                     "ORLO", "OUUO", "OCCCCCCCCCCCO", "OCCXOO"):
            with self.subTest(text=text):
                self.assertFalse(assess(text))
        for text in ("OCCA", "OCCAAO", "OACCAO", "OCRRO", "OWWO", "ORRO"):
            self.assertFalse(any(e["kind"]=="bilateral" for e in assess(text)))
        long = assess("OCCAO", [.04,.04,.04,.300,.04])
        self.assertFalse(any(e["kind"]=="bilateral" for e in long))

    def test_occlusion_not_filled(self):
        for mirror, side in ((False, "right"), (True, "left")):
            event, = assess("ORRO", mirror=mirror)
            self.assertEqual(event["kind"], "single")
            self.assertEqual(list(event["cycles"]), [side])
            self.assertEqual(event["pairedFrames"], 0)
            event, = assess("BCCRB", mirror=mirror)
            self.assertEqual(event["kind"], "partial")
            self.assertEqual(list(event["cycles"]), [side])

    def test_bad_time_axis(self):
        for times in ([1], [3, 2], [4, 4]):
            with self.assertRaises(ValueError):
                blink_check.verify([{}], times)

    def test_frozen_evidence_and_no_timestamps_as_labels(self):
        snapshot = json.loads((Path(__file__).parent / "data/observation.json").read_text("utf8"))
        shots, results = snapshot["shots"], snapshot["cpu"]["results"]
        report = snapshot["blink"]
        events = blink_check.analyze(shots, results)
        self.assertEqual(events, report["events"])
        self.assertEqual([s[0]["kind"] for s in events], ["partial", "bilateral", "single"])
        self.assertEqual([m["kinds"] for m in report["controls"]], [["single"], [], [], []])
        self.assertEqual([m["legacy"] for m in report["controls"]], [1, 0, 0, 0])
        for i, (shot, run) in enumerate(zip(shots, results)):
            row = run["tracks"]["eyes"]
            shifted = [v+17 for v in shot["pts"]+[shot["end"]]]
            self.assertEqual(blink_check.verify(row, shifted), events[i])
            event, = events[i]
            self.assertEqual(report["panels"][i], sorted({event[k] for k in
                             ("start", "stop", "pre", "post")} | {event["stop"]-1}))
        second = events[1][0]
        self.assertEqual(second["post"], second["stop"]+1)
        self.assertEqual(results[1]["tracks"]["eyes"][second["stop"]]["right"], "unknown")
        self.assertEqual(events[2][0]["pairedFrames"], 0)
        self.assertEqual(list(events[2][0]["cycles"]), ["right"])


if __name__ == "__main__":
    unittest.main()

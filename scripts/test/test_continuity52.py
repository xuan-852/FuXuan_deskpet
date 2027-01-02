"""Synthetic, in-memory tests. Run python -B scripts/test/test_continuity52.py."""
import io
import json
import unittest
from pathlib import Path

if __package__:
    from . import continuity52 as audit
else:
    import continuity52 as audit


HEADER = dict(kind="start", version=1, seed=17, time=0, build="abc", kernel="bcd",
              profile="nextflow", utc="test")
FILM = dict(start=1, stop=2, frames=30, fps=30, complete=True, fully_decoded=True)


def decision(seq=1, frame=1, time=.9, shape="koi", opacity=.8, paused=False):
    return dict(kind="decision", frame=frame, time=time, seq=seq,
                studio=dict(Shape=shape, Points=8, Opacity=opacity, Paused=paused))


def pose(frame, time, **overrides):
    return dict(kind="pose", seq=1, time=time, frame=frame, owner="rest", ticket=5, lx=0, ly=0,
                rx=0, ry=0, request=1, published=1, suspended=False) | overrides


def run(*events, film=FILM, header=HEADER):
    raw = "".join(json.dumps(obj) + "\n" for obj in (header, *events))
    return audit.analyze(film, audit.trace.records(io.BytesIO(raw.encode())))


class ContinuityTests(unittest.TestCase):
    def test_same_frame_timing_and_prior_swivel_sample_only(self):
        def timed(i, w, presented, spin=.1):
            surface = dict(frame=presented, width=w, height=10, spans=1, readMs=1,
                           convertMs=.2, clipMs=2, windowMs=.1, presentMs=3.4)
            return pose(i, 1 + i * .02, surface=surface, angle=1, spin=spin, fieldFrame=i-1, request=2)

        d = run(decision(), timed(2, 10, 2), timed(3, 10, 2), timed(4, 20, 4, 0), timed(6, 20, 6))
        p = d["presentation"]
        self.assertEqual((p["unmatched"], p["resizes"], p["byShape"]["lit:koi"]["frames"]), (1, 1, 3))
        self.assertEqual((p["pendingPairs"], p["pendingUnchanged"]), (1, 1))

    def test_withdrawal_requires_the_same_ticket_and_frame(self):
        def goal(i, amount, ticket=5):
            return decision(i, i, i * .1 + .95) | dict(goal=dict(Reach=amount), choice=dict(Ticket=ticket))

        report = run(goal(1, .8), pose(1, 1.06), goal(2, 0), pose(2, 1.16, seq=2, ry=14),
                     goal(3, 1), pose(3, 1.26, seq=3), goal(4, 0, 6), pose(4, 1.36, seq=4, ticket=6))
        self.assertEqual([dict(frame=2, shape="lit:koi", seconds=.16, wristPx=14)],
                         report["sameTicketReachWithdrawals"])

    def test_half_open_clock_and_crossing_pairs(self):
        r = run(decision(), pose(1, .99), pose(2, 1, lx=40), pose(3, 1.99, lx=47),
                pose(4, 2, lx=0), pose(5, 2.025, lx=34))
        self.assertEqual([r[k]["poses"] for k in ("before", "film", "after")], [1, 2, 2])
        self.assertEqual([r[k]["jumpPairs"] for k in ("film", "crossing", "after", "all")], [0, 2, 1, 3])
        self.assertEqual(r["after"]["peakFrame"], 5)
        self.assertEqual(r["film"]["peakPx"], 7)

    def test_frame_gaps_are_not_slow_or_jumping_pairs(self):
        r = run(decision(), pose(1, 1), pose(5, 1.8, lx=80, request=2), pose(6, 1.82, lx=80))
        self.assertEqual((r["gaps"], r["missingFrames"]), (1, 3))
        self.assertEqual((r["film"]["jumpPairs"], r["film"]["over50ms"]), (0, 0))
        self.assertEqual(r["film"]["generationMismatchFrames"], 1)

    def test_thresholds_interpolated_percentiles_and_max_of_both_hands(self):
        r = run(decision(), pose(1, 1), pose(2, 1.05, lx=30, rx=18, ry=24),
                pose(3, 1.11, lx=61, rx=18, ry=56, ticket=6), header=HEADER | {"profile": "next"})
        f = r["film"]
        self.assertEqual((f["over50ms"], f["jumpPairs"], f["peakPx"]), (1, 1, 32))
        self.assertEqual((f["p50Ms"], f["p95Ms"], f["p50Px"]), (55, 59.5, 31))
        self.assertEqual(f["byActivity"]["sameActivity"]["jumpPairs"], 0)
        self.assertEqual(f["byActivity"]["ticketChanged"]["jumpPairs"], 1)

    def test_shape_uses_latest_decision_and_release_clears_it(self):
        r = run(decision(paused=True), pose(1, 1), pose(2, 1.02),
                decision(2, 3, 1.03, opacity=0), pose(3, 1.04, seq=2),
                decision(3, 4, 1.05, "orrery"), pose(4, 1.06, seq=3),
                dict(kind="release", frame=5, seq=3, time=1.07),
                pose(5, 1.08, seq=3, owner="", ticket=0, suspended=True))
        f = r["film"]
        self.assertEqual((f["studioPausedFrames"], f["suspendedFrames"]), (2, 1))
        self.assertEqual({k: v["pairs"] for k, v in f["byShape"].items()},
                         {"lit:koi": 1, "none": 1, "lit:orrery": 1, "unknown": 1})

    def test_bad_clocks_and_truncated_data_rejected(self):
        for event in (pose(1, 1.01), pose(2, .99), pose(2, 1.01, seq=2), dict(kind="limit")):
            with self.subTest(event=event), self.assertRaises(ValueError):
                run(decision(), pose(1, 1), event)
        with self.assertRaises(ValueError):
            run(decision(), pose(1, 1), pose(2, 1.01), film=FILM | {"complete": False})
        with self.assertRaises(ValueError):
            audit.load(Path("relative"))


if __name__ == "__main__":
    unittest.main()

"""In-memory checks. Run python -B scripts/test/next_trace_test.py."""
import io
import json
from pathlib import Path
import stat
import unittest
from unittest.mock import patch

import next_trace as trace


def blank(schema):
    return {name: blank(kind) if isinstance(kind, dict) else [] if isinstance(kind, list)
            else {"b": False, "s": "", "?": None, "f": 0.0, "i": 0}[kind]
            for name, kind in schema.items()}


def decision(seq=1, frame=10, time=10.1):
    d = blank(trace.DECISION)
    d.update(kind="decision", seq=seq, frame=frame, time=time, epoch=2, reason="admitted")
    d["choice"].update(Id="observe", Ticket=8, Active=True)
    d["next"].update(Enabled=True, HasPermit=True, Ticket=8, State="issued", Activity="observe")
    d["execution"].update(submitted=True, committed=True, admitted=True, request=9, published=9)
    return d


def pose(frame, seq=1, x=0, base=0, change=0, time=None):
    p = blank(trace.POSE)
    p.update(kind="pose", seq=seq, frame=frame, time=time if time is not None else 10.11 + .01 * (frame - 10),
             ticket=8, owner="observe", epoch=2, current=True, granted=True, request=9, published=9, lx=x)
    p["stages"] = [dict(blank(trace.LAYER), writer="base", order=-1, lx=base),
                   dict(blank(trace.LAYER), writer="hand", order=0, lx=base + change)]
    return p


class ReplayTests(unittest.TestCase):
    def test_movie_samples_use_last_presented_game_frame(self):
        samples = [(8., 22), (8.055, 24), (8.07, 25)]
        receipt = dict(complete=True, fully_decoded=True, fps=30, frames=4, samples=3, start=8.,
                       checks=[dict(frame=i, unity=j) for i,j in [(0,22),(2,24),(3,25)]])
        self.assertEqual(22, trace.film_frame(receipt, samples, .046)["unity"])
        self.assertEqual(24, trace.film_frame(receipt, samples, .067)["unity"])
        with self.assertRaises(ValueError):
            trace.film_frame(receipt, samples, 4 / 30)
        receipt["checks"][1]["unity"] = 23
        with self.assertRaises(ValueError):
            trace.film_frame(receipt, samples, .1)

    def test_missing_gaze_receipt_is_distinct_from_a_foreign_ticket(self):
        row = decision()
        row["prior"]["Ticket"] = 8
        row["next"]["Evidence"] = "TicketMismatch"
        self.assertEqual("no-receipt", trace.evidence(row))
        row["prior"]["receipt"]["Ticket"] = 9
        self.assertEqual("TicketMismatch", trace.evidence(row))


    def setUp(self):
        self.start = dict(kind="start", version=1, seed=23, profile="test", build="a"*32, kernel="b"*32,
                          time=10, utc="2027-01-02")
        self.runtime = dict(profile="test", schema=3, build="a"*32,
                            components=[dict(component="planner.next", output="self/strategy", failed=False)],
                            signals={"decision": {"status": "planner.next"}, "motor-owner": {"status": "m17"},
                                     "motor": {"status": "m17-presented"}})

    def run_rows(self, *rows, **lookup):
        data = "".join(json.dumps(x) + "\n" for x in (self.start, *rows))
        return trace.analyze(self.runtime, io.BytesIO(data.encode()), **lookup)

    def test_optional_timing_schema_stays_strict(self):
        row = dict(blank(trace.TIMED_POSE), **pose(10))
        self.assertEqual(10, self.run_rows(decision(), row, seq=1)["query"]["pose"]["frame"])
        row["surface"]["unknown"] = 0
        with self.assertRaises(ValueError):
            self.run_rows(decision(), row, seq=1)

    def test_matching_requires_ticket_epoch_and_generation(self):
        second = decision(2, 14, 10.2)
        second["prior"].update(Admitted=True, Witnessed=True, Ticket=8, Epoch=2, Requested=9, Published=9)
        second["prior"]["receipt"]["Ticket"] = 8
        records = [decision(), dict(pose(10), published=8), dict(pose(11), ticket=7),
                   dict(pose(12), epoch=1), pose(13), second, pose(14, 2, time=10.22)]
        report = self.run_rows(*records, seq=1)
        self.assertEqual(report["query"]["pose"]["frame"], 13)
        self.assertTrue(report["query"]["nextObservation"]["witnessed"])
        self.assertEqual(report["execution"]["witnessedNext"], 1)
        self.assertEqual(report["execution"]["withoutFollowingDecision"], 1)
        self.assertEqual(self.run_rows(*records, frame=11)["query"]["pose"]["status"], "wrongOwner")
        self.assertEqual(self.run_rows(*records, seconds=.125)["query"]["pose"]["frame"], 11)
        self.assertEqual(report["poseStatus"]["generationMismatch"], 1)
        self.assertEqual(report["poseStatus"]["wrongEpoch"], 1)
        second["prior"]["Ticket"] = 7
        self.assertFalse(self.run_rows(*records, seq=1)["query"]["nextObservation"]["witnessed"])

    def test_layer_increment_cancels_translation_and_counts_both_wrists_once(self):
        a = pose(10, base=1, change=2)
        b = pose(11, x=30, base=15, change=2)
        c = dict(pose(12, x=61, base=20, change=-1), rx=32)
        result = self.run_rows(decision(), a, b, c, frame=11)
        w = result["wrists"]
        self.assertEqual((w["jumpPairs"], w["jumpingWrists"]), (1, 2))
        self.assertEqual(w["peak"]["frame"], 12)
        self.assertEqual(w["largestLayerChange"]["deltaWorld"], 3)
        self.assertEqual(result["query"]["interval"]["peakFrame"], 12)
        self.assertEqual(result["query"]["interval"]["jumpPairs"], 1)
        self.assertIsNone(result["query"]["pose"]["wristPair"]["left"]["largestLayerChange"])

    def test_changed_stack_and_gap_are_distinct(self):
        c = pose(13, x=140)
        c["stages"][1]["order"] = 12
        w = self.run_rows(decision(), pose(10), pose(12, x=100), c)["wrists"]
        self.assertEqual((w["missingFrames"], w["adjacentPairs"], w["layerChanges"]), (1, 1, 1))
        self.assertEqual(w["peak"]["peakPx"], 40)
        self.assertFalse(w["peak"]["layersAligned"])
        self.assertIsNone(w["largestLayerChange"])

    def test_release_cannot_reuse_the_preceding_ticket(self):
        release = dict(kind="release", seq=1, frame=11, time=10.115, ticket=8, declined=True)
        report = self.run_rows(decision(), pose(10), release, pose(11), {"kind": "limit"}, frame=11)
        self.assertEqual(report["query"]["pose"]["status"], "released")
        self.assertTrue(report["limitReached"])

    def test_shadow_has_no_authority_over_legacy_choice(self):
        self.runtime["components"][0]["component"] = self.runtime["signals"]["decision"]["status"] = "planner.compare"
        d = decision()
        d["next"].update(Shadow=True, ChoiceDiff=True, Activity="quiet", Ticket=99, InputDiff=True)
        report = self.run_rows(d, pose(10))
        self.assertEqual(report["comparison"], dict(compared=1, inputDiff=1, choiceDiff=1))
        self.assertEqual(report["runtime"]["authority"], "Activity47")
        self.assertEqual(report["poseStatus"]["matched"], 1)

    def test_wrong_owner_and_build_are_errors(self):
        d = decision()
        d["next"]["Shadow"] = True
        with self.assertRaises(ValueError):
            self.run_rows(d, pose(10))
        self.runtime["build"] = "f"*32
        with self.assertRaises(ValueError):
            self.run_rows(decision(), pose(10))

    def phased(self):
        self.runtime["components"].append(dict(component="executor.phased", output="machine/phase-clock", failed=False))
        self.runtime.update(kernel=self.start["kernel"], executor="executor.phased",
                            clocks=[dict(domain=k, passes=1, completed=1, failed=0, peakUs=3,
                                         lastFailed="", running=False)
                                    for k in sorted(trace.INSTALL.union(trace.CLOCK_DOMAINS.values()))])
        return dict(decision(), clocks=dict.fromkeys(trace.CLOCK_DOMAINS, 3))

    def test_phase_accounting_does_not_require_heartbeat_to_match_tail(self):
        d = self.phased()
        result = self.run_rows(d, pose(10), seq=1)
        self.assertEqual(result["runtime"]["lastTraceMinusHeartbeat"]["Think"], 2)
        self.assertEqual(result["query"]["clocks"]["services"], 3)
        with self.assertRaises(ValueError):
            self.run_rows(d, pose(10), dict(decision(2, 11, 10.2), clocks=d["clocks"]))
        self.runtime["clocks"][0]["completed"] = 2
        with self.assertRaises(ValueError):
            self.run_rows(d, pose(10))

    def test_kernel_clock_schema_and_identity(self):
        d = self.phased()
        with self.assertRaises(ValueError):
            self.run_rows(decision(), pose(10))
        self.runtime["kernel"] = "f" * 32
        with self.assertRaises(ValueError):
            self.run_rows(d, pose(10))

    def test_r51_baseline_records_zero_phase_counters(self):
        self.runtime["components"][0]["component"] = self.runtime["signals"]["decision"]["status"] = "planner.continuous51"
        d = dict(decision(), clocks=dict.fromkeys(trace.CLOCK_DOMAINS, 0))
        d["next"] = blank(trace.DECISION["next"])
        self.assertIsNone(self.run_rows(d, pose(10))["runtime"]["executor"])
        d["clocks"]["observe"] = 1
        with self.assertRaises(ValueError):
            self.run_rows(d, pose(10))

    def test_rejected_and_faulted_are_not_admitted(self):
        d = decision()
        d.update(reason="workspace")
        d["workspace"]["Vetoed"] = True
        with self.assertRaises(ValueError):
            self.run_rows(d, pose(10))
        d["execution"].update(admitted=False, committed=False)
        result = self.run_rows(d, pose(10))
        self.assertEqual(result["refusals"]["workspaceVeto"], 1)
        self.assertEqual(result["execution"]["withMatchingPose"], 0)
        d["choice"].update(Active=False)
        d["next"].update(HasPermit=False, Fault="InputException", State="fault")
        self.assertEqual(self.run_rows(d, pose(10))["faultFlaggedSteps"]["InputException"], 1)

    def test_rejects_invalid_records_and_gaps_in_order(self):
        bad = [dict(pose(10), seq=3), dict(pose(10), extra="no"), dict(pose(10), current=1),
               dict(pose(10), rx=float("nan")), dict(pose(10), stages=[]), dict(pose(10), owner="x\nx")]
        for row in bad:
            with self.assertRaises(ValueError):
                self.run_rows(decision(), row)
        with self.assertRaises(ValueError):
            self.run_rows(decision(), pose(10), pose(10))
        with self.assertRaises(ValueError):
            self.run_rows(decision(), pose(10), frame=12)
        for payload in (b'{"a":1,"a":2}', b'{"a":1e999}', b'[]'):
            with self.assertRaises(ValueError):
                trace.decode(payload)
        with self.assertRaises(ValueError):
            list(trace.records(io.BytesIO(b'{"kind":"limit"}')))

    def test_isolation_rejects_outside_directory_links_and_bad_names(self):
        with self.assertRaises(ValueError):
            trace.inputs(Path("not-absolute"), None)
        with patch.object(Path, "lstat") as attrs:
            attrs.return_value.st_file_attributes = stat.FILE_ATTRIBUTE_REPARSE_POINT
            with self.assertRaises(ValueError):
                trace.regular(Path("unused"), 100)
        self.assertIsNone(trace.TRACE_NAME.fullmatch("../machine-" + "a"*32 + ".jsonl"))


if __name__ == "__main__":
    unittest.main()

"""Run with python -B scripts/daily/r47_review_test.py. No capture files required."""
from collections import Counter
import unittest

import r47_review as review


def studio_run(ticket, *, resumed_from=None, legacy=False):
    """Two decisions and the closing sample, with an unrelated next choice."""
    workshop = ticket if resumed_from is None else resumed_from
    retained = resumed_from is not None
    packets = []
    for i in range(3):
        ending = i == 2
        existing = retained or i > 0
        packet = dict(
            choice=dict(Id="rest" if ending else "starlight", Ticket=ticket+int(ending), Target=0,
                        Started=i != 1, Resumed=retained and i == 0),
            input=dict(Epoch=1, Revoked=False),
            applied=dict(admitted=not ending, Points=i*10 + 30*retained, Total=50 if existing else 0,
                         Shape="koi" if existing else "", Seen=i + 4*retained, Landings=int(ending)+int(retained),
                         Opacity=.5*i, Progress=.5*i),
            receipt=dict(Ticket=ticket if i else 0, Finished=ending, Failed=False),
            end=dict(Ticket=ticket if ending else 0, Id="starlight" if ending else None,
                     Target=0, Reason="finished" if ending else None))
        if not legacy:
            packet["input"]["WorkshopId"] = workshop if existing else 0
            packet["applied"]["WorkshopId"] = 0 if ending else workshop
        packets.append(packet)
    return packets


class BrakeTests(unittest.TestCase):
    def setUp(self):
        self.a = dict(admitted=False, veto=True, committed=False, move=False, walking=True, gaze="None", reach=0)
        self.row = dict(tick="5", frame="11", operation="walk", finalLook="None", move_motive="",
                        wsBrake="1", wsBusy="1", priorCommand="1", submitted="1", move_hold="1",
                        move_step="0", move_turn="0", declined="0", driveWalking="0", driveEngaged="0",
                        priorRequested="7", requested="7", priorPublished="7", published="7")
        self.past = dict(admitted=True)
        self.after = dict(frame="14", operation="hold", driveWalking="0", walking="0")
        self.samples = [(dict(driveWalking="1"), dict(applied=self.past)),
                        (self.row, dict(choice=dict(Active=False), applied=self.a)), (self.after, {})]
        self.frames = {j:dict(walk=j==10, stagePx=368+j) for j in range(10,15)}

    def test_only_proven_stop_keeps_residual_travel(self):
        self.assertEqual(review.without_grant(self.row, self.samples[1][1], False), "output")
        self.assertEqual(review.brake_transition(self.samples, 1, self.frames)["residualPx"], 3)
        self.assertIsNone(review.brake_transition(self.samples[:-1], 1, self.frames))

    def test_braking_must_not_hide_unauthorized_gaze_or_new_motion(self):
        for source, key, bad in ((self.a, "gaze", "Horizon"), (self.a, "reach", .3),
                                 (self.a, "move", True), (self.a, "committed", True),
                                 (self.past, "admitted", False), (self.row, "requested", "8"),
                                 (self.row, "wsBrake", "0"), (self.row, "move_step", "1"),
                                 (self.after, "walking", "1"), (self.frames[13], "walk", True),
                                 (self.frames[10], "walk", False)):
            with self.subTest(key=key):
                saved = source[key]
                source[key] = bad
                self.assertIsNone(review.brake_transition(self.samples, 1, self.frames))
                source[key] = saved
        del self.frames[13]
        self.assertIsNone(review.brake_transition(self.samples, 1, self.frames))


class StudioTests(unittest.TestCase):
    def test_closing_sample_belongs_to_prior_admitted_decision(self):
        for ticket, legacy in ((1, True), (135, False)):
            with self.subTest(ticket=ticket):
                packets = studio_run(ticket, legacy=legacy)
                issues = Counter()
                result = review.studio_metrics(packets, [0, 1], issues)
                self.assertFalse(issues)
                self.assertTrue(result["closingSample"])
                self.assertEqual(result["studioSamples"], 2)
                self.assertEqual((result["seenDelta"], result["landingDelta"]), (2, 1))
                self.assertEqual((result["points"], result["peakOpacity"], result["peakProgress"]), (20, 1, 1))

    def test_soft_resume_excludes_old_counts_and_next_workshop(self):
        packets = studio_run(121, resumed_from=52)
        packets[-1]["applied"]["WorkshopId"] = packets[-1]["choice"]["Ticket"]
        issues = Counter()
        result = review.studio_metrics(packets, [0, 1], issues)
        self.assertFalse(issues)
        self.assertEqual((result["workshopId"], result["seenDelta"], result["landingDelta"]), (52, 2, 1))

    def test_input_only_identity_excludes_fading_exhibit(self):
        packets = studio_run(219)
        for packet in packets:
            del packet["applied"]["WorkshopId"]
        packets[0]["input"]["WorkshopId"] = 155
        packets[0]["applied"].update(Shape="koi", Total=50, Points=50, Seen=5, Landings=3)
        issues = Counter()
        result = review.studio_metrics(packets, [0, 1], issues)
        self.assertFalse(issues)
        self.assertEqual((result["workshopId"], result["seenDelta"], result["landingDelta"]), (219, 2, 1))
        packets[1]["input"]["WorkshopId"] = packets[0]["input"]["WorkshopId"]
        result = review.studio_metrics(packets, [0, 1], issues)
        self.assertEqual(issues, {"studioWorkshopMismatch": 1})
        self.assertFalse(result["closingSample"])

    def test_single_award_gets_only_the_immediate_receipt(self):
        packets = studio_run(83)
        del packets[1]
        packets.append(dict(packets[1], applied=dict(packets[1]["applied"], Seen=8, Landings=7)))
        issues = Counter()
        result = review.studio_metrics(packets, [0], issues)
        self.assertFalse(issues)
        self.assertTrue(result["closingSample"])
        self.assertEqual((result["seenDelta"], result["landingDelta"]), (2, 1))

    def test_unpaired_or_revoked_end_cannot_claim_another_sample(self):
        for section, key, value in (("receipt", "Ticket", 0), ("receipt", "Failed", True),
                                    ("end", "Ticket", 0), ("end", "Id", "rest"),
                                    ("input", "Epoch", 2), ("input", "Revoked", True)):
            with self.subTest(section=section, key=key):
                packets = studio_run(37)
                packets[-1][section][key] = value
                result = review.studio_metrics(packets, [0, 1], Counter())
                self.assertFalse(result["closingSample"])
                self.assertEqual((result["seenDelta"], result["landingDelta"]), (1, 0))

    def test_wrong_workshop_even_with_the_same_shape(self):
        packets = studio_run(475)
        packets[-1]["input"]["WorkshopId"] = packets[0]["choice"]["Ticket"]+1
        issues = Counter()
        result = review.studio_metrics(packets, [0, 1], issues)
        self.assertEqual(issues, {"studioWorkshopMismatch": 1})
        self.assertEqual(result["seenDelta"], 1)
        self.assertFalse(result["closingSample"])

    def test_swapping_a_resumed_workshop_or_reusing_a_retired_one_is_not_continuity(self):
        for resumed in (True, False):
            with self.subTest(resumed=resumed):
                packets = studio_run(103, resumed_from=61 if resumed else None)
                packets[0]["input"]["WorkshopId"] = 61
                wrong = 103 if resumed else 61
                packets[0]["applied"]["WorkshopId"] = packets[1]["input"]["WorkshopId"] = wrong
                issues = Counter()
                result = review.studio_metrics(packets, [0, 1], issues)
                self.assertEqual(issues, {"studioWorkshopMismatch": 1})
                self.assertEqual(result["studioSamples"], 0)

    def test_legacy_shape_change_or_counter_reset_is_not_continuity(self):
        for key, value in (("Shape", "lotus"), ("Seen", 0), ("Points", 0)):
            with self.subTest(key=key):
                packets = studio_run(71, legacy=True)
                packets[-1]["applied"][key] = value
                issues = Counter()
                result = review.studio_metrics(packets, [0, 1], issues)
                self.assertEqual(issues, {"studioCounterDiscontinuity": 1})
                self.assertEqual((result["seenDelta"], result["landingDelta"]), (1, 0))

    def test_open_or_unadmitted_last_tick_stays_unverified(self):
        packets = studio_run(22)
        packets[1]["applied"]["admitted"] = False
        for records in (packets[:-1], packets):
            result = review.studio_metrics(records, [0, 1], Counter())
            self.assertFalse(result["closingSample"])
            self.assertEqual(result["studioSamples"], 1)


def sample(*, requested=True, admitted=True, look="Horizon", source="pixel", ack=0):
    row = dict(finalLook=look, move_motive="watch", operation="hold", move_turn="0", move_step="0",
               ctxReason="ready", ctxActive="1", pixAuth="1", pixPaused="0", visSample="1", visFresh="1")
    return row, dict(
        choice=dict(Id="observe" if requested else "rest", Ticket=9 if requested else 10, Active=True, Target=8),
        input=dict(CanObserve=True, Target=8, Epoch=1, Revoked=False, Allowed=True, Flow=False),
        applied=dict(gaze=look, committed=True, admitted=admitted, move=False, reach=0,
                     gazeRequested=requested, gazeEligible=True, gazeSource=source,
                     gazeDeferred=requested and not admitted, gazeWitnessed=bool(ack), gazeWitnessTicket=ack),
        receipt=dict(Ticket=ack, Finished=bool(ack), Failed=False, Information=.1 if ack else 0),
        receiptSource="glance" if ack else "none", end=dict(Id=None))


class ReviewTests(unittest.TestCase):
    def test_legacy_no_plan_has_unknown_witness(self):
        row, packet = sample(look="None")
        for field in review.GAZE_FIELDS:
            del packet["applied"][field]
        del packet["receiptSource"]
        issues = Counter()
        result, _, witnesses = review.observation([(row, packet)], issues)
        self.assertFalse(issues)
        self.assertIsNone(witnesses)
        self.assertIsNone(result["witnessedCount"])
        self.assertEqual((result["ticks"]["admitted"], result["ticks"]["admittedLook"]), (1, 0))

    def test_witness_is_for_previous_ticket_and_can_yield_no_information(self):
        ack = sample(requested=False, look="None", ack=9)
        ack[1]["receipt"]["Information"] = 0
        issues = Counter()
        result, confirmed, witnessed = review.observation([sample(), ack], issues)
        self.assertFalse(issues)
        self.assertEqual((confirmed[9], witnessed[9], witnessed[10]), (1, 1, 0))
        self.assertEqual(result["ticks"]["receiptWithInformation"], 0)

    def test_mismatched_witness_and_stale_receipt(self):
        row, packet = sample(requested=False, look="None", ack=9)
        packet["applied"]["gazeWitnessTicket"] = 10
        packet["input"]["Epoch"] = 2
        issues = Counter()
        result, _, _ = review.observation([sample(), (row, packet)], issues)
        self.assertEqual(result["witnessedCount"], 0)
        self.assertEqual(issues, {"gazeWitnessMismatch": 1, "gazeReceiptAfterLoss": 1})

    def test_deferred_gaze_is_not_admission(self):
        row, packet = sample(admitted=False, look="None")
        issues = Counter()
        result, _, _ = review.observation([(row, packet)], issues)
        self.assertFalse(issues)
        self.assertEqual((result["ticks"]["requested"], result["ticks"]["withheld"]), (1, 1))
        self.assertEqual(review.without_grant(row, packet, False), "deferredGaze")

    def test_pixel_authority_is_separate_from_activity(self):
        row, packet = sample(look="None")
        row["pixAuth"] = "0"
        issues = Counter()
        review.observation([(row, packet)], issues)
        self.assertEqual(issues, {"pixelEligibleWithoutAuthority": 1, "gazeAdmissionWithoutPlan": 1})

    def test_quiet_fallback_and_workspace_do_not_mask_active_output(self):
        row, packet = sample(requested=False, admitted=False, look="None")
        row["move_motive"] = "quiet"
        self.assertEqual(review.without_grant(row, packet, False), "quietFallback")
        row["operation"] = "walk"
        self.assertEqual(review.without_grant(row, packet, True), "workspace")
        self.assertEqual(review.without_grant(row, packet, False), "output")
        packet["applied"]["reach"] = .1
        self.assertEqual(review.without_grant(row, packet, True), "output")


if __name__ == "__main__":
    unittest.main()

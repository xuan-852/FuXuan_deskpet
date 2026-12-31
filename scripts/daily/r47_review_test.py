"""Run with python -B scripts/daily/r47_review_test.py. No capture files required."""
from collections import Counter
import unittest

import r47_review as review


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

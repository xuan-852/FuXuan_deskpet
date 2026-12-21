#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using Evidence = FuXuanPet.Core.M4.LifeExpression.Evidence;

public sealed class LifeExpressionTests
{
    private static void Advance(ref LifeExpression face, Evidence evidence, int frames, int fps = 60)
    {
        for (int i = 0; i < frames; ++i) face.Step(1f / fps, evidence);
    }

    [Test]
    public void SameVisitGetsAReservedLookWhileWorkIsUnfinished()
    {
        LifeExpression busy = default, free = default;
        Advance(ref busy, new Evidence { Focus = 1 }, 120);
        // Identical inputs. The hands may already be down on both sides.
        var visit = new Evidence { Social = 1 };
        Advance(ref busy, visit, 36);
        Advance(ref free, visit, 36);
        Assert.Greater(busy.Concentration, .28f);
        Assert.Greater(free.Attention, busy.Attention + .18f);
        Assert.Greater(free.Smile, busy.Smile + .15f);
        Assert.AreEqual(0f, free.Delight + free.PartLips + busy.PartLips);
    }

    [Test]
    public void CoherentProgressSoftensTheEyesBeforeTheMouth()
    {
        LifeExpression face = default;
        Advance(ref face, new Evidence { Load = 1 }, 60);
        Assert.Greater(face.Concentration, .95f);
        var earned = new Evidence { Load = 1, Progress = 1 };
        Advance(ref face, earned, 6);
        Assert.Greater(face.Delight, face.Smile + .2f);
        Advance(ref face, earned, 60);
        Assert.Greater(face.Smile, .9f);
        Assert.Less(face.Concentration, .2f);
        Advance(ref face, new Evidence { Setback = 1, Ease = 1 }, 30);
        Assert.Greater(face.Concern, .95f);
        Assert.Less(face.Smile + face.Delight, .05f);
    }

    [Test]
    public void RepeatedCueLosesSurpriseAndQuietRestoresIt()
    {
        LifeExpression face = default;
        var cue = new Evidence { Surprise = 1 };
        Advance(ref face, cue, 7);
        Assert.Greater(face.PartLips, .8f);
        Advance(ref face, cue, 150);
        Assert.Less(face.Startle, .01f);
        Advance(ref face, default, 18);
        Advance(ref face, cue, 7);
        Assert.Less(face.Startle, .12f);
        Advance(ref face, default, 720);
        Advance(ref face, cue, 7);
        Assert.Greater(face.Startle, .8f);
    }

    [Test]
    public void AReminderStaysReadableThroughFatigueAndFamiliarity()
    {
        LifeExpression face = default;
        Advance(ref face, new Evidence { Weariness = 1 }, 120);
        Assert.Greater(face.Tired, .95f);
        var due = new Evidence { Weariness = 1, Urgency = 1, Social = 1, Ease = 1 };
        Advance(ref face, due, 300);
        Assert.Greater(face.Resolve, .95f);
        Assert.Greater(face.Attention, .95f);
        Assert.Less(face.Startle + face.Tired + face.Smile + face.Delight, .01f);
    }

    [Test]
    public void ANoticeRelaxesIntoAnOfferOnlyAfterTheHandIsVisible()
    {
        LifeExpression face = default;
        var waiting = new Evidence { Urgency = 1 };
        Advance(ref face, waiting, 10);
        Assert.Greater(face.Notice, .9f);
        Assert.Greater(face.PartLips, .9f);
        Assert.AreEqual(0f, face.Offer);
        Advance(ref face, waiting, 120);
        Assert.Less(face.PartLips, .08f);
        Assert.AreEqual(0f, face.Offer);
        Advance(ref face, new Evidence { Urgency = .65f, Presented = 1 }, 42);
        Assert.Greater(face.Offer, .7f);
        Assert.Less(face.Notice, .01f);
        Advance(ref face, new Evidence { Presented = 1 }, 180);
        Assert.Less(face.Offer, .01f);
    }

    private static AstralHand Palm(M18Plan plan, bool raised, bool life = true)
    {
        var hand = new AstralHand();
        Vector3 shoulder = Vector3.up;
        Vector3 arm = raised ? Vector3.back : Vector3.down;
        Vector3 elbow = shoulder + .19f * arm + (raised ? .18f * Vector3.down : Vector3.zero);
        for (int i = 0; i < 90; i++)
            hand.Observe(true, plan, shoulder + arm * .38f, shoulder, elbow,
                .062f * arm, Vector3.left, Vector3.zero, false, 1f / 60, life);
        return hand;
    }

    [Test]
    public void AnOfferOpensTheLeadingPalmInsteadOfClosingOnAPoint()
    {
        var plan = new M18Plan { Side = 1, Reach = .94f, Motive = "remind" };
        AstralHand display = Palm(plan, true);
        AstralHand waiting = Palm(plan, false);
        AstralHand old = Palm(plan, true, false);
        plan.Motive = "study";
        AstralHand study = Palm(plan, true);
        Assert.Less(display.ThumbOpposition, study.ThumbOpposition - 10);
        Assert.Greater(display.Fan(0), waiting.Fan(0) + 5);
        Assert.Greater(Mathf.Abs(display.Roll), Mathf.Abs(study.Roll) + 5);
        Assert.Less(display.FreeCurl(3, 34, 14), study.FreeCurl(3, 34, 14) - 12);
        Assert.AreEqual(study.Curl(3, 14), old.Curl(3, 14), .01f);
    }

    [Test]
    public void FreeFingersRelaxTheExistingArcWithoutChangingContactOrHyperextending()
    {
        var hand = Palm(default, false);
        Assert.That(hand.FreeCurl(3, 34, 14), Is.InRange(4f, 10f));
        Assert.Less(hand.FreeCurl(0, 18, 7), hand.FreeCurl(3, 34, 14));
        float bent = Mathf.Sin(30f * Mathf.Deg2Rad);
        float change = AstralHand.FreeJoint(3f, bent, 1);
        Assert.That(30 + change, Is.InRange(3f, 15f));
        Assert.AreEqual(3f, AstralHand.FreeJoint(3f, bent, 0));
        Assert.AreEqual(3f, AstralHand.FreeJoint(3f, -.3f, 1));
    }

    [Test]
    public void HistoryIsLocalAndInvalidSamplesCannotPoisonIt()
    {
        LifeExpression face = default;
        Advance(ref face, new Evidence { Focus = 1, Social = 1, Ease = 1 }, 120);
        float smile = face.Smile;
        face.Step(float.NaN, default);
        face.Step(float.PositiveInfinity, default);
        face.Step(-1, default);
        Assert.AreEqual(smile, face.Smile);
        face = default;
        Advance(ref face, new Evidence
        {
            Focus = float.NaN, Surprise = float.PositiveInfinity, Load = -1, Urgency = float.NaN
        }, 60);
        Assert.AreEqual(0f, face.Concentration + face.Smile + face.Resolve + face.Startle);
        Advance(ref face, new Evidence { Ease = 4 }, 60);
        Assert.That(face.Smile, Is.InRange(.9f, 1f));
    }

    [Test]
    public void RenewedEffortAcrossAShortGapDoesNotRestartTheWideEyedLook()
    {
        LifeExpression face = default;
        Advance(ref face, new Evidence { Focus = 1 }, 15);
        Assert.Greater(face.Searching, .8f);
        Advance(ref face, new Evidence { Load = 1 }, 180);
        Assert.Less(face.Searching, .1f);
        Advance(ref face, default, 12);
        Advance(ref face, new Evidence { Focus = 1 }, 15);
        Assert.Less(face.Searching, .25f);
        Assert.AreEqual(0f, face.Smile + face.Delight);
    }

    [Test]
    public void TheSameBriefResultMattersLongerAfterSustainedWork()
    {
        LifeExpression invested = default, passing = default;
        Advance(ref invested, new Evidence { Load = 1 }, 180);
        var result = new Evidence { Progress = 1 };
        Advance(ref invested, result, 24);
        Advance(ref passing, result, 24);
        Advance(ref invested, default, 90);
        Advance(ref passing, default, 90);
        Assert.Greater(invested.Smile, passing.Smile + .18f);
        Advance(ref invested, new Evidence { Setback = 1 }, 36);
        Advance(ref invested, default, 60);
        Assert.Less(invested.Smile, .02f);
        Assert.Less(invested.Delight, .02f);
    }

    [Test]
    public void ASetbackAfterAnAttemptLeavesMoreDoubtThanAnUnrelatedCue()
    {
        LifeExpression invested = default, passing = default;
        Advance(ref invested, new Evidence { Focus = 1 }, 180);
        var result = new Evidence { Setback = 1 };
        Advance(ref invested, result, 18);
        Advance(ref passing, result, 18);
        Advance(ref invested, default, 42);
        Advance(ref passing, default, 42);
        Assert.Greater(invested.Concern, passing.Concern + .12f);
        invested = default;
        Assert.AreEqual(0f, invested.Searching + invested.Concern);
    }

    [Test]
    public void PresentationRateDoesNotChangeTheReaction()
    {
        LifeExpression a = default, b = default;
        var visit = new Evidence { Social = .8f, Focus = .35f, Inquiry = .8f, Ease = .4f };
        Advance(ref a, visit, 12, 30);
        Advance(ref b, visit, 48, 120);
        Assert.AreEqual(a.Startle, b.Startle, .001f);
        Assert.AreEqual(a.Concentration, b.Concentration, .001f);
        Assert.AreEqual(a.Smile, b.Smile, .03f);
        Assert.AreEqual(a.Curiosity, b.Curiosity, .001f);
        Assert.AreEqual(a.Searching, b.Searching, .001f);
    }
}
#endif

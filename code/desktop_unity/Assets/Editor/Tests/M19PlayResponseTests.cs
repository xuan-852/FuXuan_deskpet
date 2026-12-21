#if UNITY_EDITOR
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class M19PlayResponseTests
{
    // Chest-relative observations only. No seeded commands or assumed hits.
    static M18Input Visible(float x) => new M18Input
    {
        Free = true, Stable = true, Away = true, Height = .18f, Aspect = 1.6f,
        ActorX = .32f, ActorY = .8f, LeftProgress = .06f, RightProgress = .06f,
        Activity = CompanionActivity.SoloDivine,
        Drives = new CompanionDrives(.28f, .54f, .38f, .24f),
        Item = new M18ObjectSense
        {
            Visible = true, Position = new Vector3(x, -.07f, .24f),
            LeftWrist = new Vector3(.17f, -.35f, .05f), RightWrist = new Vector3(-.17f, -.35f, .05f),
            LeftGap = .27f, RightGap = .27f
        }
    };

    static M18Plan Attempt(M18Mind mind, M18Input s)
    {
        for (int i = 0; i < 40; i++)
        {
            var p = mind.Tick(s);
            if (p.Reach <= 0) continue;
            Assert.AreEqual(M18Focus.Object, p.Focus);
            Assert.Zero(p.Revisions);
            return p;
        }
        Assert.Fail("No approach to an available target");
        return default;
    }

    static void Lift(ref M18Input s, int side, float position, float gap)
    {
        var wrist = new Vector3(.18f * side, -.35f + .44f * position, .05f + .25f * position);
        if (side > 0)
        {
            s.LeftProgress = position;
            s.Item.LeftWrist = wrist;
            s.Item.LeftGap = gap;
        }
        else
        {
            s.RightProgress = position;
            s.Item.RightWrist = wrist;
            s.Item.RightGap = gap;
        }
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void ARealLiftCanRecruitASecondArmAndLaterChangeAim(int side)
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.24f * side);
        var p = Attempt(mind, s);
        Assert.AreEqual(side, p.Side);
        Assert.Zero(p.Pair);
        s.Item.Position.x = .17f * side;
        s.Item.Velocity.x = -.28f * side;
        Assert.Zero(mind.Tick(s).Revisions);

        s.Item.Position.x = .11f * side;
        s.Item.Velocity.x = -.24f * side;
        Lift(ref s, side, .29f, .15f);
        var joined = mind.Tick(s);
        Assert.AreEqual("assist", joined.Revision);
        Assert.AreEqual(1, joined.Revisions);
        Assert.Greater(joined.Pair, .5f);
        Assert.Greater(joined.RevisionProgress, .12f);
        Assert.AreEqual(side, joined.Side);

        s.Item.Position.y = .02f;
        s.Item.Velocity = new Vector3(0, .36f, 0);
        Lift(ref s, side, .48f, .11f);
        var higher = mind.Tick(s);
        Assert.AreEqual("redirect", higher.Revision);
        Assert.AreEqual(2, higher.Revisions);
        Assert.Greater(higher.RevisionProgress, .32f);
        Assert.Greater(higher.Lift, joined.Lift);
        Assert.IsTrue(new M18Goal(higher).Differs(new M18Goal(joined)));
        Assert.AreEqual(side, higher.Side);

        // Another identical sample cannot repeat the event or claim a hit.
        var held = mind.Tick(s);
        Assert.AreEqual(null, held.Revision);
        Assert.AreEqual("none", held.Result);
        s.Item.HitSide = -side;
        s.Item.Impulse = .2f;
        var contact = mind.Tick(s);
        Assert.AreEqual("deflected", contact.Result);
        Assert.AreEqual(-side, contact.ContactSide);
        Assert.Zero(contact.Reach);
    }

    [Test]
    public void FrozenWristCannotResetPatienceAsTheObjectMoves()
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.23f);
        var goal = new M18Goal(Attempt(mind, s));
        for (int i = 0; i < 10; i++)
        {
            s.Item.Position.x -= .028f;
            s.Item.Velocity.x = -.112f;
            var p = mind.Tick(s);
            Assert.Zero(p.Revisions);
            if (p.Result == "blocked") return;
            Assert.IsFalse(goal.Differs(new M18Goal(p)));
        }
        Assert.Fail("A lateral drift kept the stalled arm engaged");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AClosingGapCanKeepTheOriginalReach(bool near)
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.24f);
        var original = Attempt(mind, s);
        Lift(ref s, 1, .45f, near ? .011f : .145f);
        s.Item.Position.y -= .05f;
        s.Item.Velocity.y = -.20f;
        var p = mind.Tick(s);
        Assert.AreEqual(!near, new M18Goal(original).Differs(new M18Goal(p)));
        Assert.AreEqual("none", p.Result);
        Assert.Zero(p.ContactSide);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AMeasuredImpactPrecedesWithdrawalFromAnUnreachableTarget(bool contacted)
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.27f);
        Attempt(mind, s);
        Lift(ref s, 1, .31f, .34f);
        s.Item.Position.x = .46f;
        s.Item.Velocity.x = .55f;
        if (contacted) { s.Item.HitSide = 1; s.Item.Impulse = .19f; }
        var p = mind.Tick(s);
        Assert.AreEqual(contacted ? "deflected" : "abandoned", p.Result);
        Assert.AreEqual(contacted ? null : "withdraw", p.Revision);
        Assert.Zero(p.Reach);
        Assert.AreEqual(null, mind.Tick(s).Revision);
    }

    [TestCase("cancel")]
    [TestCase("call")]
    [TestCase("flow")]
    [TestCase("unstable")]
    [TestCase("revoked")]
    public void ACorrectedReachCannotSurviveLossOfAuthority(string reason)
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.24f);
        Attempt(mind, s);
        Lift(ref s, 1, .33f, .17f);
        s.Item.Position.x = .12f;
        s.Item.Velocity.x = -.22f;
        Assert.AreEqual("assist", mind.Tick(s).Revision);
        s.Cancel = reason == "cancel";
        s.Revoked = reason == "revoked";
        s.Stable = reason != "unstable";
        s.Sense = new M14Sense(reason == "flow", 0, 0, reason == "call");
        s.Item.HitSide = -1;
        s.Item.Impulse = .28f;
        var release = mind.Tick(s);
        Assert.Zero(release.Reach);
        Assert.Zero(release.ContactSide);
        Assert.AreEqual(M18Focus.None, release.Look);
        Assert.AreEqual(null, release.Revision);
        for (int i = 0; i < 7; i++)
        {
            var p = mind.Tick(Visible(.10f));
            Assert.Zero(p.Reach);
            Assert.Zero(p.Revisions);
        }
    }

    [Test]
    public void AnOccupiedWristCannotJoinAnIntercept()
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.24f);
        Attempt(mind, s);
        Lift(ref s, 1, .32f, .17f);
        Lift(ref s, -1, .63f, .21f);
        s.Item.Position.x = .105f;
        s.Item.Velocity.x = -.18f;
        var p = mind.Tick(s);
        Assert.Zero(p.Pair);
        Assert.AreEqual("redirect", p.Revision);
        Assert.AreEqual(1, p.Side);
    }

    [Test]
    public void NearAndRecedingApproachesDifferWithoutChangingTheSeed()
    {
        var incoming = Visible(.21f);
        var receding = incoming;
        incoming.Item.Velocity.z = -.10f;
        receding.Item.Velocity.z = .10f;
        var shortReach = Attempt(new M18Mind(197, true), incoming);
        var longer = Attempt(new M18Mind(197, true), receding);
        Assert.Greater(longer.Reach, shortReach.Reach);
        Assert.Greater(longer.Incline, shortReach.Incline);
        Assert.Greater(longer.Depth, shortReach.Depth);
    }

    [Test]
    public void TheEstimatedPublicationDelayAdvancesTheSpatialPrediction()
    {
        M18Plan Compare(float latency)
        {
            var mind = new M18Mind(197, true);
            var s = Visible(.24f);
            Attempt(mind, s);
            Lift(ref s, 1, .26f, .19f);
            s.GoalLeadSeconds = latency;
            s.Item.Position.y = -.04f;
            s.Item.Velocity.y = .15f;
            var p = mind.Tick(s);
            Assert.AreEqual("redirect", p.Revision);
            Assert.Zero(p.ContactSide);
            return p;
        }
        Assert.Greater(Compare(.38f).Lift, Compare(.20f).Lift);
    }

    [Test]
    public void AForecastOutsideTheWorkspaceCannotByItselfEndTheReach()
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.24f);
        var original = Attempt(mind, s);
        Lift(ref s, 1, .45f, .145f);
        s.Item.Position.y -= .07f;
        s.Item.Velocity.y = -.28f;
        var p = mind.Tick(s);
        Assert.AreEqual("none", p.Result);
        Assert.IsFalse(new M18Goal(original).Differs(new M18Goal(p)));
    }

    [Test]
    public void ASecondCorrectionCannotInvalidateAnUnpublishedFirstOne()
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.24f);
        Attempt(mind, s);
        s.Item.Position.x = .11f;
        s.Item.Velocity.x = -.24f;
        Lift(ref s, 1, .29f, .15f);
        var first = mind.Tick(s);
        Assert.AreEqual("assist", first.Revision);
        s.Item.Position.y = .02f;
        s.Item.Velocity = new Vector3(0, .36f, 0);
        Lift(ref s, 1, .48f, .11f);
        s.GoalPending = true;
        var waiting = mind.Tick(s);
        Assert.AreEqual(null, waiting.Revision);
        Assert.AreEqual(1, waiting.Revisions);
        Assert.IsFalse(new M18Goal(first).Differs(new M18Goal(waiting)));
        s.GoalPending = false;
        s.Item.Position.y = .075f;
        s.Item.Velocity.y = .22f;
        s.GoalLeadSeconds = .22f;
        var next = mind.Tick(s);
        Assert.AreEqual("redirect", next.Revision);
        Assert.AreEqual(2, next.Revisions);
    }

    [TestCase("cancel")]
    [TestCase("lost")]
    [TestCase("hit")]
    [TestCase("withdraw")]
    public void AnUnpublishedRevisionCannotDelayTheEndOfAnAttempt(string reason)
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.24f);
        Attempt(mind, s);
        s.Item.Position.y = .03f;
        s.Item.Velocity.y = .17f;
        Lift(ref s, 1, .32f, .15f);
        Assert.AreEqual("redirect", mind.Tick(s).Revision);
        s.GoalPending = true;
        s.Cancel = reason == "cancel";
        s.Item.Visible = reason != "lost";
        if (reason == "hit") { s.Item.HitSide = 1; s.Item.Impulse = .15f; }
        if (reason == "withdraw")
        {
            s.Item.Position.x = .47f;
            s.Item.LeftGap = .32f;
            s.Item.Velocity = new Vector3(.44f, 0, 0);
        }
        var p = mind.Tick(s);
        Assert.Zero(p.Reach);
        Assert.AreEqual(reason == "hit" ? "deflected" : reason == "cancel" ? "cancelled" :
            reason == "lost" ? "lost" : "abandoned", p.Result);
    }

    [Test]
    public void AProjectedIntersectionIsNotAPhysicalImpact()
    {
        var mind = new M18Mind(197, true);
        var s = Visible(.24f);
        var first = Attempt(mind, s);
        // The existing wrist path passes close to the item before a
        // new branch could start. There is still a positive gap now.
        s.Item.Position = new Vector3(.17f, -.13f, .23f);
        s.Item.Velocity = new Vector3(0, .08f, 0);
        Lift(ref s, 1, .36f, .06f);
        s.Item.LeftWrist = new Vector3(.17f, -.20f, .14f);
        var approach = mind.Tick(s);
        Assert.AreEqual(null, approach.Revision);
        Assert.IsFalse(new M18Goal(first).Differs(new M18Goal(approach)));
        Assert.Zero(approach.ContactSide);
        Assert.AreEqual("none", approach.Result);
        s.Item.HitSide = 1;
        s.Item.Impulse = .13f;
        Assert.AreEqual("deflected", mind.Tick(s).Result);
    }

    [Test]
    public void ARevisionNeedsTimeForPublicationAndFeedback()
    {
        M18Plan Compare(float latency)
        {
            var mind = new M18Mind(197, true);
            var s = Visible(.24f);
            Attempt(mind, s);
            Lift(ref s, 1, .58f, .15f);
            Assert.Zero(mind.Tick(s).Revisions);
            s.GoalLeadSeconds = latency;
            s.Item.Position.y = .03f;
            s.Item.Velocity.y = .20f;
            return mind.Tick(s);
        }
        Assert.AreEqual("redirect", Compare(.20f).Revision);
        Assert.AreEqual(null, Compare(.38f).Revision);
    }

    [Test]
    public void TheBaselineRemainsAvailableForTheSameObservations()
    {
        var legacy = new M18Mind(197);
        var current = new M18Mind(197, true);
        var s = Visible(.24f);
        Attempt(legacy, s);
        Attempt(current, s);
        s.Item.Position.x = .17f;
        s.Item.Velocity.x = -.28f;
        Assert.IsTrue(legacy.Tick(s).Adjusted);
        Assert.IsFalse(current.Tick(s).Adjusted);
    }
}
#endif

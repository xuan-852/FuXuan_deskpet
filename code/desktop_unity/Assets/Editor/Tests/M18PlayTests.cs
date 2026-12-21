using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class M18PlayTests
{
    static M18Input Sample(float x)
    {
        return new M18Input
        {
            Free = true, Stable = true, Away = true, Height = .18f, Aspect = 1.6f,
            ActorX = .32f, ActorY = .8f, LeftProgress = .065f, RightProgress = .06f,
            Activity = CompanionActivity.SoloDivine,
            Drives = new CompanionDrives(.28f, .54f, .38f, .24f),
            Item = new M18ObjectSense
            {
                Visible = true, Position = new Vector3(x, -.02f, .27f),
                Velocity = new Vector3(0, -.045f, .02f),
                LeftWrist = new Vector3(.17f, -.35f, .05f), RightWrist = new Vector3(-.17f, -.35f, .05f),
                LeftGap = .24f, RightGap = .29f
            }
        };
    }

    static M18Plan FirstAttempt(M18Mind mind, M18Input s)
    {
        for (int i = 0; i < 80; i++)
        {
            var p = mind.Tick(s);
            if (p.Reach <= 0) continue;
            Assert.AreEqual(M18Focus.Object, p.Focus);
            Assert.AreEqual(p.Side, new M18Goal(p).Side);
            return p;
        }
        Assert.Fail("An accessible moving object was ignored");
        return default;
    }

    [Test]
    public void APeripheralGlimpseCanMoveTheEyesWithoutBobbingTheHead()
    {
        var mind = new M18Mind(197);
        var s = Sample(.16f);
        var glimpse = mind.Tick(s);
        Assert.AreEqual(M18Focus.Object, glimpse.Look);
        Assert.IsFalse(glimpse.FollowWithHead);
        Assert.IsTrue(mind.Tick(s).FollowWithHead);
        s.Revoked = true;
        Assert.IsFalse(mind.Tick(s).FollowWithHead);
        s.Revoked = false;
        Assert.IsFalse(mind.Tick(s).FollowWithHead);
    }

    [Test]
    public void VisibleInTheWindowIsInsufficientForTrackingThroughTheBackOfTheHead()
    {
        var mind = new M18Mind(197);
        var s = Sample(-.23f);
        s.Facing = 1;
        s.Item.Position.z = -.14f;
        for (int i = 0; i < 50; i++)
        {
            var plan = mind.Tick(s);
            Assert.AreNotEqual(M18Focus.Object, plan.Look);
            Assert.Zero(plan.Turn);
        }
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void AStandingHeadingOffsetIsNotCountedTwice(int direction)
    {
        var drive = new M14Initiative(197);
        drive.SetContext(0, default, 0);
        Assert.IsTrue(drive.Orient(-120 * direction, 30 * direction));
        Assert.AreEqual(-90 * direction, drive.Facing);
        drive.Tick(new M14Sense(false, 0, 0), 0, 0, true, true, true);
        Assert.IsTrue(drive.Orient(-100 * direction, 55 * direction));
        Assert.AreEqual(-35 * direction, drive.Facing);
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void SustainedPeripheralEvidenceCanInviteButNotCommandATurn(int direction)
    {
        var mind = new M18Mind(197);
        var s = Sample(-.25f * direction);
        s.Item.Position.z = .14f;
        s.Facing = direction;
        var drive = new M14Initiative(197);
        Assert.Zero(mind.Tick(s).Turn);
        var p = mind.Tick(s);
        for (int i = 0; i < 4 && p.Turn == 0; i++) p = mind.Tick(s);
        Assert.Greater(direction * p.Turn, 25);
        Assert.Zero(p.Reach);
        Assert.IsFalse(drive.Orient(-90 * direction, p.Turn));
        drive.SetContext(0, default, 0);
        Assert.IsFalse(drive.Orient(90 * direction, p.Turn));
        Assert.IsTrue(drive.Orient(-90 * direction, p.Turn));
        Assert.AreEqual("face", drive.Command);
        Assert.Less(Mathf.Abs(drive.Facing), 62);
        Assert.IsFalse(drive.Orient(-90 * direction, p.Turn));
        s.Sense = new M14Sense(true, 0, 0);
        Assert.Zero(mind.Tick(s).Turn);
    }

    [Test]
    public void WidthAndSideOfAnOpportunityChangeHandRecruitment()
    {
        var narrow = FirstAttempt(new M18Mind(197), Sample(0));
        var left = FirstAttempt(new M18Mind(197), Sample(.29f));
        var right = FirstAttempt(new M18Mind(197), Sample(-.29f));
        Assert.Greater(narrow.Pair, .5f);
        Assert.AreEqual(0, left.Pair);
        Assert.AreEqual(1, left.Side);
        Assert.AreEqual(-1, right.Side);
    }

    [Test]
    public void ASeedAndAnAbsentObjectCannotManufactureInteraction()
    {
        var s = Sample(.13f);
        var mind = new M18Mind(197);
        s.Item.Visible = false;
        for (int i = 0; i < 250; i++)
            Assert.AreNotEqual(M18Focus.Object, mind.Tick(s).Focus);
    }

    [Test]
    public void EffortDoesNotProveContact()
    {
        var s = Sample(.19f);
        var mind = new M18Mind(197);
        FirstAttempt(mind, s);
        s.LeftProgress = .74f;
        string result = null;
        for (int i = 0; i < 10; i++)
        {
            var p = mind.Tick(s);
            if (p.Result != "none") { result = p.Result; break; }
        }
        Assert.AreEqual("miss", result);
    }

    [Test]
    public void ContactByTheSecondArmMayArriveOneObservationAfterGoalRelease()
    {
        var mind = new M18Mind(197);
        var sample = Sample(.01f);
        var plan = FirstAttempt(mind, sample);
        Assert.Greater(plan.Pair, .5f);
        sample.LeftProgress = sample.RightProgress = .64f;
        var p = mind.Tick(sample);
        for (int i = 0; i < 7 && p.Reach > 0; i++) p = mind.Tick(sample);
        Assert.AreEqual("settling", p.Motive);
        Assert.Zero(p.Reach);
        sample.Item.HitSide = -plan.Side;
        sample.Item.Impulse = .12f;
        var after = mind.Tick(sample);
        Assert.AreEqual("late-contact", after.Result);
        Assert.AreEqual(-plan.Side, after.ContactSide);
        Assert.AreEqual(plan.Side, after.Side);
        Assert.Zero(after.Reach);
        Assert.Zero(mind.Tick(sample).ContactSide);
    }

    [Test]
    public void SwitchingTheContactArmChangesFamiliarityEvenWhenTheLeaderDidNotChange()
    {
        bool WouldRetry(int touched, float curiosity)
        {
            var mind = new M18Mind(197);
            var s = Sample(.08f);
            var plan = FirstAttempt(mind, s);
            Assert.AreEqual(1, plan.Side);
            Assert.Greater(plan.Pair, .5f);
            s.LeftProgress = s.RightProgress = .57f;
            s.Item.HitSide = touched;
            s.Item.Impulse = .17f;
            Assert.AreEqual("deflected", mind.Tick(s).Result);
            s = Sample(.08f);
            s.Drives = new CompanionDrives(.28f, curiosity, .38f, .24f);
            for (int i = 0; i < 20; i++)
            {
                var p = mind.Tick(s);
                if (p.Reach > 0) return p.Focus == M18Focus.Object && p.Side == 1;
            }
            return false;
        }
        // A familiar opportunity has less value. Vary the interest rather
        // than requiring a switch of hands or a retry at any particular tick.
        int difference = 0;
        for (int i = 1; i <= 12; i++)
        {
            if (WouldRetry(-1, i * .05f)) difference++;
            if (WouldRetry(1, i * .05f)) difference--;
        }
        Assert.Greater(difference, 0);
    }

    [Test]
    public void AnUninvolvedArmCannotClaimASingleArmIntercept()
    {
        var mind = new M18Mind(197);
        var sample = Sample(.26f);
        var p = FirstAttempt(mind, sample);
        Assert.Zero(p.Pair);
        sample.Item.HitSide = -p.Side;
        sample.Item.Impulse = .2f;
        Assert.AreNotEqual("deflected", mind.Tick(sample).Result);
        sample.Cancel = true;
        Assert.Zero(mind.Tick(sample).ContactSide);
    }

    [Test]
    public void AFinalLiftAtTheMomentOfImpactConsumesEffort()
    {
        float Remaining(float position)
        {
            var mind = new M18Mind(197);
            var sample = Sample(.225f);
            int side = FirstAttempt(mind, sample).Side;
            sample.Item.HitSide = side;
            sample.Item.Impulse = .20f;
            if (side > 0) sample.LeftProgress = position;
            else sample.RightProgress = position;
            Assert.AreEqual("deflected", mind.Tick(sample).Result);
            return mind.AvailableEffort;
        }
        Assert.AreEqual(.15f, Remaining(.17f) - Remaining(.67f), .00001f);
    }

    [Test]
    public void AMeasuredImpulseAndALostTargetBothInterruptWithoutPlayingOutAPlan()
    {
        var mind = new M18Mind(197);
        var s = Sample(.22f);
        var proposal = FirstAttempt(mind, s);
        s.Item.HitSide = proposal.Side;
        s.Item.Impulse = .2f;
        var response = mind.Tick(s);
        Assert.AreEqual("deflected", response.Result);
        Assert.AreEqual(0, response.Reach);
        mind = new M18Mind(197);
        s = Sample(.22f);
        FirstAttempt(mind, s);
        s.Item.Visible = false;
        Assert.AreEqual("lost", mind.Tick(s).Result);
    }

    [Test]
    public void ObstructedArmsCannotBeRecruitedByTheSameOrbitForever()
    {
        var sample = Sample(.08f);
        var mind = new M18Mind(197);
        int attempts = 0;
        bool extended = false;
        // A stationary observation and frozen wrists provide no evidence
        // that the failed action has become viable. Five simulated minutes.
        for (int i = 0; i < 1200; ++i)
        {
            var p = mind.Tick(sample);
            if (!extended && p.Reach > 0) attempts++;
            extended = p.Reach > 0;
        }
        Assert.That(attempts, Is.InRange(1, 2));
    }

    [Test]
    public void OppositeMeasuredVelocitiesAtTheSamePointChangeTheLead()
    {
        var inbound = Sample(.04f);
        var outbound = inbound;
        inbound.Item.Velocity = new Vector3(-.12f, 0, 0);
        outbound.Item.Velocity = new Vector3(.12f, 0, 0);
        var left = FirstAttempt(new M18Mind(197), inbound);
        var right = FirstAttempt(new M18Mind(197), outbound);
        Assert.AreEqual(-1, left.Side);
        Assert.AreEqual(1, right.Side);
        Assert.Greater(right.Offset, left.Offset);
    }

    [Test]
    public void AMeasuredTurnCanRecruitAFollowingHandButCannotRestartTheTrial()
    {
        var mind = new M18Mind(197);
        var s = Sample(.23f);
        M18Plan first = FirstAttempt(mind, s);
        Assert.AreEqual(0, first.Pair);
        s.Item.Position.x = .176f;
        s.Item.Velocity.x = -.19f;
        var revised = mind.Tick(s);
        Assert.IsTrue(revised.Adjusted);
        Assert.AreEqual(first.Side, revised.Side);
        Assert.Greater(revised.Pair, .5f);
        Assert.IsTrue(new M18Goal(first).Differs(new M18Goal(revised)));
        var goal = new M18Goal(revised);
        s.Item.Position.x = .28f;
        s.Item.Velocity.x = .22f;
        for (int i = 0; i < 10; ++i)
        {
            var p = mind.Tick(s);
            if (p.Result == "blocked") return;
            Assert.IsFalse(goal.Differs(new M18Goal(p)));
        }
        Assert.Fail("An arm that did not move should not keep extending its trial");
    }

    [Test]
    public void NoiseOrAnOccupiedOtherHandCannotManufactureABimanualFollowup()
    {
        var mind = new M18Mind(197);
        var s = Sample(.24f);
        var first = FirstAttempt(mind, s);
        s.Item.Position.x -= .002f;
        Assert.IsFalse(mind.Tick(s).Adjusted);
        s.RightProgress = .77f;
        s.Item.Position.x = .17f;
        s.Item.Velocity.x = -.19f;
        var next = mind.Tick(s);
        Assert.AreEqual(0, next.Pair);
        Assert.AreEqual(first.Side, next.Side);
        s.Cancel = true;
        Assert.AreEqual(0, mind.Tick(s).Reach);
    }

    [Test]
    public void DesktopBusyPreemptsBothHandsAndPreventsRearming()
    {
        var mind = new M18Mind(197);
        var s = Sample(.08f);
        FirstAttempt(mind, s);
        s.Sense = new M14Sense(true, 0, 0);
        for (int i = 0; i < 80; i++)
        {
            var p = mind.Tick(s);
            Assert.AreEqual(M18Focus.None, p.Focus);
            Assert.AreEqual(0, p.Reach);
            Assert.AreEqual(0, p.Pair);
            Assert.AreEqual(0, p.Step);
        }
    }
}

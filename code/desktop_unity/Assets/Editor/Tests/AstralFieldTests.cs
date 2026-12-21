using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class AstralFieldTests
{
    static M18Input Light(float x) => new M18Input
    {
        Stable = true, Free = true, LeftProgress = .12f, RightProgress = .11f,
        Item = new M18ObjectSense { Visible = true, Position = new Vector3(x, .015f, .2f) }
    };

    static M18Plan Start(AstralField field, M18Input s)
    {
        for (int i = 0; i < 6; i++)
        {
            var offer = field.Consider(s, .8f, 0, 0, 0);
            if (offer.HasValue) return offer.Value;
        }
        Assert.Fail("No interest in reachable light");
        return default;
    }

    [TestCase(-.24f, -1, false)]
    [TestCase(.23f, 1, false)]
    [TestCase(.06f, 1, true)]
    public void AReachIsSpatialAndLegal(float x, int side, bool both)
    {
        var goal = new M18Goal(Start(new AstralField(), Light(x)));
        Assert.AreEqual(side, goal.Side);
        Assert.AreEqual(both, goal.Pair > 0);
    }

    [Test]
    public void PendingCanBeInterruptedButCannotBeRetargeted()
    {
        var field = new AstralField();
        var s = Light(.2f);
        var first = Start(field, s);
        s.GoalPending = true;
        s.Item.Position.y -= .10f;
        Assert.AreEqual(first.Lift, field.Consider(s, .7f, 0, 0, 0).Value.Lift);
        s.Cancel = true;
        Assert.IsNull(field.Consider(s, .7f, 0, 0, 0));
        Assert.False(field.Engaged);
    }

    [Test]
    public void DoesNotSweepAcrossChestOrSwitchHandsInFlight()
    {
        var field = new AstralField();
        Start(field, Light(.23f));
        var release = field.Consider(Light(-.23f), .74f, 0, 0, 0);
        Assert.AreEqual(0, release.Value.Reach);
        Assert.False(field.Engaged);
        Assert.IsNull(field.Consider(Light(-.23f), .74f, 0, 0, 0));
    }

    [Test]
    public void NoProgressCannotHoldAttentionOrClaimACatch()
    {
        var field = new AstralField();
        var s = Light(.25f);
        Start(field, s);
        s.GoalPending = true;
        for (int i = 0; i < 30 && field.Engaged; i++)
            Assert.AreEqual("none", field.Consider(s, .68f, 0, 0, 0).Value.Result);
        Assert.False(field.Engaged);
    }

    [Test]
    public void GuidingRequiresAnActualRaisedNearbyPalmAndTheForceIsBounded()
    {
        var hand = new M21Hand(Vector3.down*.06f, Vector3.zero,
            Vector3.right*.05f, Vector3.right*.06f, Vector3.right*.04f);
        Vector3 Guide(Vector3 pos, float lift) => AstralField.Guide(pos, Vector3.zero,
            Vector3.up, hand, default, lift, 0, out _);
        Assert.AreEqual(Vector3.zero, Guide(Vector3.zero, .1f));
        Assert.AreEqual(Vector3.zero, Guide(Vector3.right, .9f));
        var pull = Guide(Vector3.zero, .9f);
        Assert.Greater(pull.y, 0);
        Assert.LessOrEqual(pull.magnitude, 4.50001f);
        Assert.AreEqual(Vector3.zero, AstralField.Guide(Vector3.zero, Vector3.zero,
            Vector3.up, default, hand, 1, 1, out _));
    }

    [Test]
    public void CannotRecruitAHandThroughAHighRiskSleeve()
    {
        var field = new AstralField();
        for (int i=0; i<12; ++i)
            Assert.IsNull(field.Consider(Light(.22f), .8f, .1f, .7f, 0));
        Assert.False(field.Engaged);
    }

    [Test]
    public void SameOpeningLosesPriorityButAChangedBearingCanStillEngage()
    {
        var field = new AstralField();
        Start(field, Light(.25f));
        field.Interrupt();
        for (int i=0; i<16; ++i)
            Assert.IsNull(field.Consider(Light(.25f), .8f, 0, 0, 0));
        Assert.AreEqual(-1, Start(field, Light(-.25f)).Side);
    }

    [Test]
    public void LowOpeningCanUseBothHandsAndReleasesIfSupportingSleeveBecomesUnsafe()
    {
        var field = new AstralField();
        var low = Light(.216f);
        low.Item.Position.y = -.165f;
        Assert.Greater(Start(field, low).Pair, 0);
        var release = field.Consider(low, .9f, .1f, 0, .53f);
        Assert.AreEqual(0f, release.Value.Reach);
        Assert.False(field.Engaged);
        Assert.AreEqual(0f, Start(new AstralField(), Light(.216f)).Pair);
    }

    [Test]
    public void TwoHandReadDoesNotMatureFromOneWristOrAPlan()
    {
        var f = new AstralField();
        var s = Light(.04f);
        Assert.Greater(Start(f,s).Pair,0f);
        s.LeftProgress = .9f;
        s.Item.LeftWrist = s.Item.Position - .08f * Vector3.up;
        for (int i=0; i<3; ++i) f.Consider(s,.8f,0,0,0);
        Assert.Zero(f.Confidence);
        s.RightProgress = .8f;
        s.Item.RightWrist = s.Item.Position + new Vector3(-.082f,-.08f,.02f);
        f.Consider(s,.8f,0,0,0);
        Assert.Greater(f.Confidence,.1f);
        f.Interrupt();
        Assert.Zero(f.Confidence);
        Assert.Zero(f.Load);
    }

    [Test]
    public void APassingTouchFinishesBeforeTwoHandBalanceOrAMissedReach()
    {
        int ReadUntilRelease(float x, bool close)
        {
            var f = new AstralField();
            var s = Light(x);
            Start(f,s);
            s.LeftProgress = s.RightProgress = .8f;
            s.Item.LeftWrist = s.Item.RightWrist = s.Item.Position +
                (close ? .075f * Vector3.down : Vector3.down * .5f);
            int n = 0;
            while(f.Engaged && n < 36)
            {
                ++n;
                f.Consider(s,.8f,0,0,0);
            }
            Assert.False(f.Engaged);
            return n;
        }
        int quick = ReadUntilRelease(.225f,true);
        Assert.Less(quick,ReadUntilRelease(.055f,true));
        Assert.Less(quick,ReadUntilRelease(.225f,false));
    }

    [Test]
    public void LowDisplacedStarRequestsMoreKneeAndShoulderMotion()
    {
        var low = Light(-.16f);
        low.Item.Position.y = -.18f;
        var high = Light(-.24f);
        high.Item.Position.y = .08f;
        var down = Start(new AstralField(),low);
        var up = Start(new AstralField(),high);
        Assert.Greater(down.Bend, up.Bend + .45f);
        Assert.Greater(down.Incline, up.Incline + .26f);
        Assert.Greater(up.Lift, down.Lift + .5f);
        Assert.Less(down.Offset, -.3f);
    }

    [Test]
    public void SupportedDeflectionKeepsBothHandsUntilAnActualCrossing()
    {
        var f = new AstralField();
        var s = Light(-.06f);
        Assert.Greater(Start(f,s).Pair,0);
        s.Item.Position.x = .105f;
        s.Item.Velocity.x = .37f;
        Assert.Greater(f.Consider(s,.8f,0,0,0).Value.Pair,0);
        s.Item.Position.x = .206f;
        Assert.Zero(f.Consider(s,.8f,0,0,0).Value.Reach);
        Assert.False(f.Engaged);
    }
}

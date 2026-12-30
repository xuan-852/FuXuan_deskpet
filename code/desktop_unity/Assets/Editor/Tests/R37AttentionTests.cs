#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Perception;
using NUnit.Framework;
using UnityEngine;

public sealed class R37AttentionTests
{
    DesktopAttention tracker;
    R37Attention attention;

    [SetUp]
    public void SetUp()
    {
        tracker = new DesktopAttention();
        attention = new R37Attention();
    }

    M18Input Frame(double now, bool fresh = true, bool continuing = true, bool visible = true,
        float change = .85f)
    {
        var sample = new DesktopAttention.Sample {
            Position = new Vector2(.7f, .4f), Size = new Vector2(.3f, .3f),
            Visible = visible, Fresh = fresh, Continuation = continuing, Change = change
        };
        var view = tracker.Track(ref sample, 1, now);
        return new M18Input {
            Sense = new M14Sense(true, 0, 0), Free = true, Stable = true,
            Desktop = new DesktopDecisionSample(now, 1, view) { OnGround = true, Valid = true }
        };
    }

    [Test]
    public void MovingWindowRemainsDistinctFromPointerDuringRealSensorFlow()
    {
        using var sensor = new M15DesktopSense { ObserveWindows = true };
        var geometry = new DesktopGeometry(new DesktopRect(0,0,640,360), 64, 36);
        VisibleDesktopWindow[] Box(int x) => new[] {
            new VisibleDesktopWindow(new DesktopRect(x,100,x+180,210), geometry)
        };
        for (uint i = 0; i < 4; i++)
            sensor.TestSample(.25*i, i, 20, 20, false, geometry, Box(100), true);
        var sense = sensor.TestSample(1, 4, 20, 20, false, geometry, Box(140), true);
        Assert.IsTrue(sense.Flow);
        Assert.Zero(sense.Strength);
        var pulse = sensor.Window;
        Assert.Greater(pulse.DX, 0);
        var sample = new DesktopAttention.Sample {
            Position = new Vector2(pulse.X, pulse.Y), Size = new Vector2(pulse.Width, pulse.Height),
            Change = pulse.Strength, Visible = true, Fresh = true
        };
        var view = tracker.Track(ref sample, 1, 1);
        var s = new M18Input {
            Sense = sense, Stable = true, Free = true,
            Desktop = new DesktopDecisionSample(1, 1, view) { Valid = true, OnGround = true }
        };
        M18Plan plan = default;
        Assert.IsTrue(attention.Offer(ref plan, s, sensor.ObserveWindows, true));
        Assert.AreEqual(pulse.X, plan.X);
        sensor.ObserveWindows = false;
        plan = default;
        Assert.IsFalse(attention.Offer(ref plan, s, sensor.ObserveWindows, true));
        Assert.IsFalse(attention.Live(1, 1.05));
    }

    [Test]
    public void MotionCanBorrowOnlyGazeDuringInput()
    {
        M18Plan plan = default;
        Assert.IsTrue(attention.Offer(ref plan, Frame(1), true, true));
        Assert.AreEqual(M18Focus.Horizon, plan.Look);
        Assert.IsTrue(plan.Desktop);
        Assert.AreEqual(.7f, plan.X);
        Assert.AreEqual(.4f, plan.Y);
        Assert.AreEqual(M18Focus.None, plan.Focus);
        Assert.AreEqual(0, plan.Reach);
        Assert.AreEqual(0, plan.Turn);
        Assert.AreEqual(0, plan.Step);
        Assert.IsFalse(plan.HoldTravel);
        Assert.IsTrue(attention.Live(1, 1.2));
        Assert.IsFalse(attention.Live(2, 1.2));
        Assert.IsFalse(attention.Live(1, 1.5));
    }

    [Test]
    public void ExistingArmSupportSurvivesAndPurposefulLookWins()
    {
        var plan = new M18Plan { Motive = "ponder", Brace = .5f, Reach = .7f,
            Look = M18Focus.Horizon, Focus = M18Focus.Hand, Side = 1 };
        Assert.IsTrue(attention.Offer(ref plan, Frame(1), true, true));
        Assert.AreEqual(.5f, plan.Brace);
        Assert.AreEqual(.7f, plan.Reach);
        Assert.AreEqual(1, plan.Side);
        Assert.AreEqual("ponder", plan.Motive);
        Assert.IsFalse(plan.FollowWithHead);
        plan = new M18Plan { Look = M18Focus.Viewer };
        Assert.IsFalse(attention.Offer(ref plan, Frame(1.25), true, true));
        Assert.AreEqual(M18Focus.Viewer, plan.Look);
    }

    [Test]
    public void PointerAloneAndTinyChangesCannotTrigger()
    {
        M18Plan plan = default;
        var input = Frame(1, visible: false);
        input.Sense = new M14Sense(true, -.9f, 1f);
        Assert.IsFalse(attention.Offer(ref plan, input, true, true));
        for (int i = 1; i < 20; i++)
            Assert.IsFalse(attention.Offer(ref plan, Frame(1 + i*.25, change: .05f), true, true));
        Assert.AreEqual(M18Focus.None, plan.Look);
    }

    [TestCase("revoke")]
    [TestCase("away")]
    [TestCase("cancel")]
    [TestCase("call")]
    [TestCase("walk")]
    [TestCase("permission")]
    [TestCase("occupied")]
    [TestCase("gone")]
    public void LossOrInterruptionEndsPresentation(string reason)
    {
        M18Plan plan = default;
        Assert.IsTrue(attention.Offer(ref plan, Frame(1), true, true));
        var s = Frame(1.25, visible: reason != "gone");
        s.Revoked = reason == "revoke";
        s.Away = reason == "away";
        s.Cancel = reason == "cancel";
        s.Walking = reason == "walk";
        if (reason == "call") s.Sense = new M14Sense(true, 0, 0, true);
        plan = default;
        Assert.IsFalse(attention.Offer(ref plan, s, reason != "permission", reason != "occupied"));
        Assert.IsFalse(attention.Live(1, 1.25));
        Assert.AreEqual(M18Focus.None, plan.Look);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void LongDragHasOneBudgetAcrossGeometryChanges(bool continuing)
    {
        int count = 0;
        for (int i = 0; i < 32; i++)
        {
            M18Plan plan = default;
            if (attention.Offer(ref plan, Frame(i*.25, continuing: continuing), true, true)) count++;
        }
        Assert.That(count, Is.InRange(1, 7));
        for (int i = 32; i < 48; i++)
        {
            M18Plan plan = default;
            Assert.IsFalse(attention.Offer(ref plan, Frame(i*.25, fresh: false), true, true));
        }
        M18Plan next = default;
        Assert.IsTrue(attention.Offer(ref next, Frame(12), true, true));
    }

    [Test]
    public void OnlyCommittedAnglesOnSameEpochWitnessGlance()
    {
        M18Plan plan = default;
        Assert.IsTrue(attention.Offer(ref plan, Frame(1), true, true));
        var aim = new Vector2(.5f, .5f);
        var eyes = new Vector2(5.5f, 3.75f);
        var head = new Vector2(6.75f, 4.25f);
        Assert.IsFalse(attention.Witness(1, 1, aim, Vector2.zero, head, true));
        Assert.IsFalse(attention.Witness(2, 1.02, aim, eyes, head, true));
        Assert.IsFalse(attention.Witness(1, 1.04, aim, eyes, head, true));
        Assert.IsFalse(attention.Witness(1, 1.10, aim, eyes, head, true));
        Assert.IsTrue(attention.Witness(1, 1.16, aim, eyes, head, true));
        Assert.IsFalse(attention.Witness(1, 1.22, aim, eyes, head, true));
    }
}
#endif

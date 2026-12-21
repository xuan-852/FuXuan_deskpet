#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using FuXuanPet.Core.M4;

public class M19AttentionTests
{
    M19Attention attention;
    [SetUp] public void Setup() { attention = new M19Attention(); }

    M18Plan Step(float left = 0, float right = 0, float wrist = .15f, bool allow = true,
        bool walking = false, bool visible = false, float depth = .21f, string motive = "quiet",
        M18Focus look = M18Focus.None)
    {
        var p = new M18Plan { Look = look, Motive = walking ? "moving" : motive, Result = "none" };
        var item = new M18ObjectSense { Visible = visible, Position = new Vector3(.12f, .05f, depth),
            Velocity = Vector3.left * .52f };
        attention.Offer(ref p, allow, left, right, wrist, .15f, item, walking);
        return p;
    }

    [Test] public void AGlanceDoesNotIssueAnArmOrTravelCommand()
    {
        Step();
        var p = Step(.73f, .06f);
        Assert.AreEqual(M18Focus.Hand, p.Look);
        Assert.AreEqual("notice-sleeve", p.Motive);
        Assert.AreEqual(1, p.Side);
        Assert.IsFalse(p.FollowWithHead);
        Assert.IsTrue(Step().FollowWithHead);
        Assert.AreEqual(M18Focus.None, p.Focus);
        Assert.AreEqual(0, p.Reach);
        Assert.IsFalse(p.HoldTravel);
        Assert.AreEqual(0, p.Turn);
        Assert.AreEqual(0, p.Step);
    }

    [Test] public void FamiliarSwayAndVoluntaryMovementDoNotSeizeGaze()
    {
        Assert.AreEqual(M18Focus.None, Step(0, .9f).Look);
        Assert.AreEqual(M18Focus.None, Step(.9f, .9f).Look);
        Assert.AreEqual(M18Focus.None, Step(.9f, 0, .86f).Look);
        Step();
        for (int i=0; i<20; i++) Step(.74f, 0);
        Assert.AreEqual(M18Focus.None, Step(.74f, 0).Look);
    }

    [Test] public void LookIsInterruptibleAndHasNoStoredResumption()
    {
        Step();
        Assert.AreEqual(-1, Step(.02f, .65f).Side);
        Assert.AreEqual(M18Focus.Cue, Step(look:M18Focus.Cue).Look);
        Assert.AreEqual(M18Focus.None, Step().Look);
        Step(.93f, 0);
        Assert.AreEqual(M18Focus.None, Step(allow:false).Look);
        Assert.AreEqual(M18Focus.None, Step(.93f).Look);
        Assert.AreEqual(M18Focus.None, Step(0, .96f, motive:"cancelled").Look);
    }

    [Test] public void ShortObservedSweepCanOutlastTrackingButNotAnInterruption()
    {
        Step();
        attention.Sense(.03f, .05f, .7f);
        Assert.AreEqual(M18Focus.Object, Step(look:M18Focus.Object).Look);
        for (int i=0; i<25; ++i) attention.Sense(.03f, 0, 0);
        var p = Step();
        Assert.AreEqual("notice-sleeve", p.Motive);
        Assert.AreEqual(-1, p.Side);
        attention.Sense(.03f, .9f, 0);
        Step(allow:false);
        Assert.AreEqual(M18Focus.None, Step().Look);
        Step();
        attention.Sense(.03f, .9f, .9f);
        Assert.AreEqual(M18Focus.None, Step().Look);
    }

    [Test] public void PassingLookRequiresARealVisibleObjectWithEveryRead()
    {
        var glance = Step(walking:true, visible:true);
        Assert.AreEqual(M18Focus.Object, glance.Look);
        Assert.AreEqual("notice-passing", glance.Motive);
        Assert.IsFalse(glance.FollowWithHead);
        Assert.IsTrue(Step(walking:true, visible:true).FollowWithHead);
        Assert.AreEqual(M18Focus.None, Step(walking:true).Look);
        Assert.AreEqual(M18Focus.None, Step(walking:true, visible:true, depth:-.25f).Look);
        Assert.AreEqual(M18Focus.None, Step(walking:true, visible:true, allow:false).Look);
        Assert.AreEqual(M18Focus.None, Step(walking:true, visible:true, depth:.7f).Look);
    }
}
#endif

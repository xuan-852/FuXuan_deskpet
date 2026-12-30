#if UNITY_EDITOR
using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class CompanionRuntimeTests
{
    static M18Input Sample(bool cue = false) => new M18Input
    {
        Sense = new M14Sense(false, 1 - 2f * 35 / 63, cue ? 1 : 0),
        ActorX = .5f, ActorY = .6f, Height = .43f, Aspect = 16f/9, CueY = .6f,
        LeftProgress = .75f, RightProgress = .12f, Free = true, Stable = true,
        Activity = CompanionActivity.QuietWatch, Drives = new CompanionDrives(.46f,.66f,.27f,.36f)
    };

    static M18Plan Read(CompanionRuntime runtime, double now, long space, bool cue = false) =>
        runtime.Tick(Sample(cue), now, space, 1.5f, 1.5f, 0, 0, 0);

    static void Commit(CompanionRuntime runtime, long space, double now)
    {
        for (int i=0;i<4;i++)
            runtime.Attention.Commit(M18Focus.Cue,1,space,now+.04*i,Vector2.right,
                Vector2.right*11,Vector2.right*13.5f,true,new Vector2(35f/63,.60f));
    }

    [Test]
    public void ShadowCannotReplaceTheDecisionOrAccumulateBodyCostTwice()
    {
        var observed = new CompanionRuntime(371);
        var plain = new CompanionRuntime(371,false);
        var control = new LifeContinuity();
        observed.EnterSpace(3);
        plain.EnterSpace(3);
        for (int i=0; i<100; i++)
        {
            bool cue = i>=20 && i<40;
            var a = Read(observed, i*.25, 3, cue);
            var b = Read(plain, i*.25, 3, cue);
            Assert.AreEqual(b,a);
            control.Observe(Sample(cue),1.5f,0,!cue && a.Look==M18Focus.None,1.5f);
            Assert.AreEqual(control.PreferredSide,observed.Continuity.PreferredSide,1e-5f);
        }
        Assert.AreEqual(100,observed.ShadowTicks);
        Assert.AreEqual(observed.Ticks, observed.ShadowTicks);
        Assert.AreEqual(0,plain.ShadowTicks);
        Assert.AreEqual("off",plain.ShadowIntent);
        Assert.That(observed.Energy, Is.InRange(0f,1f));
        Assert.That(observed.Curiosity, Is.InRange(0f,1f));
    }

    [Test]
    public void NewSpaceKeepsOneBodyAndRetiresOldReceipts()
    {
        var r = new CompanionRuntime(77);
        r.EnterSpace(3);
        var mind = r.Mind;
        var continuity = r.Continuity;
        Commit(r,3,0);
        Read(r,.13,3,true);
        Assert.AreEqual(M18Focus.Cue,r.Receipt);
        Read(r,.38,3,true);
        Assert.AreEqual(M18Focus.None,r.Receipt);
        Commit(r,3,.5);
        float side = r.Continuity.PreferredSide;
        Assert.AreNotEqual(0f,side);
        float energy = r.Energy;
        r.EnterSpace(4);
        Assert.AreSame(mind,r.Mind);
        Assert.AreSame(continuity,r.Continuity);
        Assert.AreEqual(energy,r.Energy);
        Assert.AreEqual(side,r.Continuity.PreferredSide);
        Assert.AreEqual("none",r.ShadowIntent);
        Assert.AreEqual(1,r.SpaceChanges);
        Assert.AreEqual(-1,r.Focus.TargetId);
        Assert.Throws<InvalidOperationException>(() => Read(r,.63,3,true));
        Read(r,.63,4,true);
        Assert.AreEqual(M18Focus.None,r.Receipt);
        Assert.AreEqual(3,r.Ticks);
        Assert.AreEqual(3,r.ShadowTicks);
    }

    [Test]
    public void DesktopAttentionWaitsForMeasuredGazeAndPreservesOccupiedPlans()
    {
        var runtime = new CompanionRuntime(77,false);
        runtime.EnterSpace(3);
        M18Plan plan = default;
        Read(runtime,0,3,true);
        runtime.AttendDesktop(ref plan,Sample(true),0,3,false);
        Assert.AreEqual(M18Focus.Cue,plan.Look);
        int first = runtime.Focus.TargetId;
        Assert.That(first,Is.GreaterThanOrEqualTo(0));
        Assert.AreEqual(-1,runtime.Focus.ConfirmedId);
        Commit(runtime,3,.1);
        Read(runtime,.23,3,true);
        runtime.AttendDesktop(ref plan,Sample(true),.23,3,false);
        Assert.AreEqual(first,runtime.Focus.ConfirmedId);
        Assert.AreEqual(2,runtime.AttentionTicks);
        var occupied = new M18Plan { Look=M18Focus.Hand, Focus=M18Focus.Hand, Side=1, Reach=.8f };
        var before = occupied;
        Read(runtime,.48,3,true);
        runtime.AttendDesktop(ref occupied,Sample(true),.48,3,false);
        Assert.AreEqual(before,occupied);
        Assert.AreEqual(-1,runtime.Focus.ConfirmedId);
    }

    [Test]
    public void DesktopAttentionYieldsToUserAndDoesNotCarryAnOldLookAcrossSpaces()
    {
        var runtime = new CompanionRuntime(77,false);
        runtime.EnterSpace(3);
        M18Plan plan = default;
        Read(runtime,0,3,true);
        runtime.AttendDesktop(ref plan,Sample(true),0,3,true);
        Assert.AreEqual(M18Focus.None,plan.Look);
        Assert.AreEqual(-1,runtime.Focus.TargetId);
        Read(runtime,.25,3,true);
        runtime.AttendDesktop(ref plan,Sample(true),.25,3,false);
        Assert.AreEqual(M18Focus.Cue,plan.Look);
        Commit(runtime,3,.3);
        runtime.EnterSpace(4);
        plan = default;
        Read(runtime,.5,4);
        runtime.AttendDesktop(ref plan,Sample(),.5,4,false);
        Assert.AreEqual(-1,runtime.Focus.TargetId);
        Assert.AreEqual(-1,runtime.Focus.ConfirmedId);
        Assert.AreEqual(M18Focus.None,plan.Look);
        Assert.AreEqual(0,runtime.ShadowTicks);
    }

    [Test]
    public void InvalidSpaceOrTimeIsRejectedBeforeAnotherObservation()
    {
        var runtime = new CompanionRuntime(6);
        Assert.Throws<InvalidOperationException>(() => Read(runtime,0,0));
        runtime.EnterSpace(0);
        Read(runtime,0,0);
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.EnterSpace(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Read(runtime,0,0));
        Assert.Throws<ArgumentException>(() => runtime.Tick(Sample(),.25,0,1,1,0,float.NaN,0));
        Assert.AreEqual(1,runtime.Ticks);
        Assert.AreEqual(1,runtime.ShadowTicks);
    }
}
#endif

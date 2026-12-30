#if UNITY_EDITOR
using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class R33ResidentTests
{
    static M18Input Input(float pointer = 0) => new M18Input {
        Sense = new M14Sense(false,0,pointer),
        ActorX = .5f, ActorY = .6f, Height = .43f, Aspect = 16f/9, CueY = .6f,
        LeftProgress = .14f, RightProgress = .12f, Free = true, Stable = true,
        Activity = CompanionActivity.QuietWatch,
        Drives = new CompanionDrives(.46f,.66f,.27f,.36f)
    };

    static DesktopDecisionSample Frame(double now, ResidentView view, long control = 3) =>
        new DesktopDecisionSample(now,control,view) {
            LeftRoom = 1.5f, RightRoom = 1.5f, Stature = 1.47f,
            Valid = true, OnGround = true, Operation = "hold"
        };

    static M18Input Capture(M18Input input, DesktopDecisionSample frame)
    {
        input.Desktop = frame;
        return input;
    }

    static DesktopAttention.Sample Window() => new DesktopAttention.Sample {
        Position = new Vector2(.3f,.6f), Size = new Vector2(.27f,.3f),
        Change = .8f, Visible = true, Fresh = true
    };

    [Test]
    public void TracksRequireFreshEvidenceAndNeverReuseAReplacedOrRevokedToken()
    {
        var eye = new DesktopAttention();
        var w = Window();
        var first = eye.Track(ref w,3,0);
        Assert.That(first.VisualId,Is.Positive);
        Assert.Zero(first.Dwell);
        w.Position.x += .04f;
        w.Continuation = true;
        Assert.AreEqual(first.VisualId,eye.Track(ref w,3,.25).VisualId);
        w.Fresh = false;
        var held = eye.Track(ref w,3,.5);
        Assert.AreEqual(first.VisualId,held.VisualId);
        Assert.Zero(held.Gain);
        Assert.Zero(held.Dwell);
        Assert.Zero(eye.Track(ref w,4,.75).VisualId);
        w = Window();
        var second = eye.Track(ref w,4,1);
        Assert.Greater(second.VisualId,first.VisualId);
        eye.Clear();
        w.Fresh = false;
        w.Continuation = true;
        Assert.Zero(eye.Track(ref w,4,1.25).VisualId);
        w = Window();
        var third = eye.Track(ref w,4,1.5);
        Assert.Greater(third.VisualId,second.VisualId);
        w.Visible = false;
        Assert.Zero(eye.Track(ref w,4,1.75).VisualId);
    }

    [TestCase(ResidentPolicy.A)]
    [TestCase(ResidentPolicy.B)]
    [TestCase(ResidentPolicy.C)]
    public void SameWindowReachesSelectedPolicyAndExpiresEvenWithZeroPointer(ResidentPolicy policy)
    {
        var resident = new CompanionRuntime(371,policy,10,shadow:true);
        resident.EnterSpace(0);
        var eye = new DesktopAttention();
        var window = Window();
        var view = eye.Track(ref window,3,0);
        var plan = resident.DecideDesktop(Capture(Input(),Frame(0,view)));
        Assert.AreEqual(view.VisualId,resident.ObservedVisualId);
        if (policy != ResidentPolicy.A)
        {
            Assert.Zero(plan.Reach);
            if (plan.Desktop) Assert.AreEqual(M18Focus.Horizon,plan.Look);
        }
        for (int i=1; i<=100; ++i)
        {
            resident.DecideDesktop(Capture(Input(),Frame(.25*i,ResidentView.DesktopEmpty)));
            Assert.Zero(resident.ObservedVisualId);
            Assert.IsFalse(resident.CueGoal,"expired or phantom target at " + i);
        }
        Assert.AreEqual(101,resident.Ticks);
        Assert.AreEqual(101,resident.SoulTicks);
        Assert.AreEqual(policy == ResidentPolicy.B ? 0 : 101,resident.M18Ticks);
        Assert.AreEqual(policy == ResidentPolicy.A ? 101 : 0,resident.ShadowTicks);
        if (policy == ResidentPolicy.A) Assert.Zero(resident.SoulReceipts);
    }

    [Test]
    public void SwitchingProviderRequiresOnlyTheTypedObservationAndCannotChangeIt()
    {
        var eye = new DesktopAttention();
        var w = Window();
        var frame = Frame(0,eye.Track(ref w,3,0));
        var shared = Capture(Input(.6f),frame);
        foreach (ResidentPolicy policy in Enum.GetValues(typeof(ResidentPolicy)))
        {
            var host = new CompanionRuntime(47,policy,9,shadow:false);
            host.EnterSpace(0);
            Func<M18Input,M18Plan> decide = host.DecideDesktop;
            decide(shared);
            Assert.AreEqual(frame.View.VisualId,host.ObservedVisualId);
            Assert.AreEqual(policy == ResidentPolicy.A ? 0 : 1,host.SoulTicks);
            Assert.AreEqual(policy == ResidentPolicy.B ? 0 : 1,host.M18Ticks);
            Assert.AreEqual(.6f,shared.Sense.Strength);
            Assert.AreEqual(w.Position.x,shared.Desktop.View.X);
            Assert.AreEqual(w.Position.y,shared.Desktop.View.Y);
            Assert.AreEqual(w.Change,shared.Desktop.View.Strength);
        }
    }

    [Test]
    public void ShadowDoesNotChangeSelectionAndUnidentifiedCueCannotBeResumed()
    {
        var plain = new CompanionRuntime(11,ResidentPolicy.A,10,shadow:false);
        var watched = new CompanionRuntime(11,ResidentPolicy.A,10,shadow:true);
        plain.EnterSpace(0);
        watched.EnterSpace(0);
        for (int i=0; i<120; ++i)
        {
            var input=Input(i<4 ? 1 : 0);
            var frame=Frame(.25*i,ResidentView.DesktopEmpty);
            input.Desktop = frame;
            Assert.AreEqual(plain.DecideDesktop(input),watched.DecideDesktop(input));
            if (i >= 4) Assert.IsFalse(watched.CueGoal);
        }
        Assert.Zero(plain.SoulTicks);
        Assert.AreEqual(120,watched.ShadowTicks);
    }

    [Test]
    public void AnonymousCueCannotParkEvenOnTheOriginalSceneFreeTick()
    {
        var resident = new CompanionRuntime(13);
        resident.EnterSpace(0);
        for (int i=0; i<100; ++i)
        {
            resident.Tick(Input(i<4 ? 1 : 0),.25*i,0,1,1,0,0,0);
            if (i >= 4) Assert.IsFalse(resident.CueGoal);
        }
    }

    [TestCase(ResidentPolicy.B)]
    [TestCase(ResidentPolicy.C)]
    public void NoControlOrRevokedAndStaleSamplesCannotIssueASecondProposal(ResidentPolicy policy)
    {
        var resident = new CompanionRuntime(93,policy,10,shadow:false);
        resident.EnterSpace(0);
        var w = Window();
        var view = new DesktopAttention().Track(ref w,3,0);
        var interrupted = Input();
        interrupted.Revoked = true;
        interrupted.Free = false;
        var plan=resident.DecideDesktop(Capture(interrupted,Frame(1,view)));
        Assert.Zero(plan.Step);
        Assert.Zero(plan.Reach);
        Assert.Zero(resident.ObservedVisualId);
        Assert.Throws<InvalidOperationException>(() => resident.DecideDesktop(Capture(Input(),Frame(1,view))));
        Assert.Throws<InvalidOperationException>(() => resident.DecideDesktop(Capture(Input(),Frame(2,view,2))));
        Assert.AreEqual(1,resident.Ticks);
        Assert.AreEqual(1,resident.SoulTicks);
    }
}
#endif

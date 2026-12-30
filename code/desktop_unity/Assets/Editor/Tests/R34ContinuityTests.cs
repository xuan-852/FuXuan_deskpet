#if UNITY_EDITOR
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class R34ContinuityTests
{
    static M18Input Remote(bool busy = true) => new M18Input {
        Away = true, Free = true, Stable = true, Height = .43f, Aspect = 16f/9,
        ActorX = .5f, ActorY = .6f, LeftProgress = .12f, RightProgress = .13f,
        Sense = new M14Sense(busy,0,0), Activity = CompanionActivity.PerchRest,
        Drives = new CompanionDrives(.3f,.80f,.28f,.15f)
    };

    [TestCase(false)]
    [TestCase(true)]
    public void OffStageCanAccumulatePersonalInterestWithoutGeneratingAnExternalCue(bool busy)
    {
        var original = ContinuityProviders.Original();
        var independent = ContinuityProviders.Independent();
        var other = ContinuityProviders.Independent();
        var s = Remote(busy);
        for (int i=0; i<120; ++i)
        {
            original.Observe(s,1,0,true,1);
            independent.Observe(s,1,0,true,1);
        }
        Assert.AreEqual(s,original.LocalInput(s));
        Assert.Zero(original.StillSeconds);
        Assert.Zero(original.Exploration);
        Assert.Zero(other.StillSeconds);
        Assert.AreEqual(30f,independent.StillSeconds);
        Assert.Greater(independent.Exploration,0);
        var p = default(M18Plan);
        Assert.IsFalse(original.Explore(ref p,s,1,1,0));
        Assert.IsTrue(independent.Explore(ref p,s,1,1,0));
        Assert.AreEqual(M18Focus.Hand,p.Look);
        Assert.AreEqual(M18Focus.Hand,p.Focus);
        Assert.IsFalse(p.Desktop);
        Assert.IsFalse(other.Occupied);
    }

    [Test]
    public void LocalObservationCannotLeakAnExpiredWindowOrPointerIntoPersonalExploration()
    {
        var independent = ContinuityProviders.Independent();
        var eye = new DesktopAttention();
        var window = new DesktopAttention.Sample {
            Position = new Vector2(.3f,.6f), Size = new Vector2(.27f,.3f),
            Change = .8f, Visible = true, Fresh = true
        };
        var view = eye.Track(ref window,3,0);
        var raw = Remote();
        raw.Sense = new M14Sense(true,.45f,.8f);
        raw.CueY = .27f;
        raw.Inquiry = Vector3.forward;
        raw.Desktop = new DesktopDecisionSample(0,3,view) { Valid = true };
        var local = independent.LocalInput(raw);
        Assert.IsFalse(local.Away);
        Assert.IsFalse(local.Sense.Flow);
        Assert.Zero(local.Sense.Cue);
        Assert.Zero(local.Sense.Strength);
        Assert.Zero(local.CueY);
        Assert.IsFalse(local.Desktop.Valid);
        Assert.Zero(local.Desktop.View.VisualId);
        Assert.AreEqual(Vector3.zero,local.Inquiry);
        Assert.AreEqual(raw.LeftProgress,local.LeftProgress);
        Assert.AreEqual(local,independent.LocalInput(local));
        Assert.IsTrue(raw.Away);
        Assert.IsTrue(raw.Sense.Flow);
        Assert.Positive(raw.Desktop.View.VisualId);
        raw.Away = false;
        Assert.AreEqual(raw,independent.LocalInput(raw));
        independent.Observe(raw,1,0,true,1);
        Assert.Zero(independent.StillSeconds,"local typing is still a veto");
    }

    [TestCase("call")]
    [TestCase("cancel")]
    [TestCase("revoke")]
    [TestCase("control")]
    [TestCase("engaged")]
    public void OffStageCannotOverrideInterrupts(string cause)
    {
        var c = ContinuityProviders.Independent();
        var s = Remote();
        for (int i=0; i<120; ++i) c.Observe(s,1,0,true,1);
        Assert.IsTrue(c.NeedAttention);
        switch (cause)
        {
            case "call": s.Sense = new M14Sense(false,0,0,true); break;
            case "cancel": s.Cancel = true; break;
            case "revoke": s.Revoked = true; break;
            case "control": s.Free = false; break;
            case "engaged": s.Activity = CompanionActivity.EngageUser; break;
        }
        var local = c.LocalInput(s);
        Assert.IsTrue(local.Away);
        Assert.AreEqual(s.Sense.Call,local.Sense.Call);
        Assert.AreEqual(s.Revoked,local.Revoked);
        c.Observe(s,1,0,true,1);
        Assert.Zero(c.StillSeconds);
        Assert.Zero(c.Exploration);
        var p = default(M18Plan);
        Assert.IsFalse(c.Explore(ref p,s,1,1,0));
    }

    [Test]
    public void RuntimeUsesInjectedContinuityOnlyForLocalAccounting()
    {
        var account = ContinuityProviders.Independent();
        var independent = new CompanionRuntime(77,ResidentPolicy.A,10,true,continuity:account);
        var original = new CompanionRuntime(77,ResidentPolicy.A,10);
        Assert.AreSame(account,independent.Continuity);
        Assert.AreNotSame(original.Continuity,independent.Continuity);
        original.EnterSpace(1);
        independent.EnterSpace(1);
        var input = Remote();
        for (int i=0; i<24; ++i)
        {
            var a = original.Tick(input,.25*i,1,1,1,0,0,0);
            var b = independent.Tick(input,.25*i,1,1,1,0,0,0);
            Assert.AreEqual(a,b);
            Assert.AreEqual(original.ShadowIntent,independent.ShadowIntent);
        }
        Assert.Zero(original.Continuity.Exploration);
        Assert.Positive(account.Exploration);
        Assert.AreEqual(24,independent.ShadowTicks);
        independent.EnterSpace(2);
        Assert.AreSame(account,independent.Continuity);
        Assert.Zero(account.StillSeconds);
    }
}
#endif

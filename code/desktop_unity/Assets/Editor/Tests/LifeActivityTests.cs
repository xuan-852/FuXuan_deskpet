#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class LifeActivityTests
{
    static M18Input Quiet => new M18Input
    {
        Height = .23f, ActorX = .38f, ActorY = .83f, Aspect = 1.6f,
        Free = true, LeftProgress = .1f, RightProgress = .11f, Stable = true
    };

    static M18Input Invite(LifeStudy life, bool visible = true)
    {
        var s = Quiet;
        for (int i=0; i<40 && !life.Pending; i++)
            life.Prepare(ref s, visible, false, -1, false, .6f, .9f, .82f);
        Assert.That(life.Pending);
        return s;
    }

    [Test]
    public void IntentionDoesNotReportAHitOrGiveConfidence()
    {
        var l = new LifeStudy(821);
        var s = Invite(l);
        Assert.That(s.Item.InSight || s.Item.Valid, Is.False);
        var field = new AstralField();
        for (int i=0; i<8 && !field.Engaged; ++i)
        {
            var proposal = field.Consider(s,.83f,0,0,0);
            if (proposal.HasValue)
            {
                Assert.AreEqual(M18Focus.Hand,proposal.Value.Focus);
                Assert.Greater(new M18Goal(proposal.Value).Reach,0);
            }
        }
        Assert.IsTrue(field.Engaged);
        s.LeftProgress = s.RightProgress = .76f;
        field.Consider(s,.72f,0,0,0);
        Assert.Zero(field.Confidence);
        Assert.False(l.AllowDisplay && l.Active);
    }

    [Test]
    public void SwitchingTheLightOffEndsWorkInsteadOfReachingForAnInvisibleChart()
    {
        var l = new LifeStudy(821);
        var s = Invite(l);
        l.Observe(default,true,.71f,.32f,0);
        for (int i=0;i<420;i++)
        {
            l.Prepare(ref s,false,false,-1,false,.8f,.8f,1,false);
            Assert.False(l.Pending || l.Active || l.AllowDisplay || l.HasMemory || l.WantsRoom);
        }
        l.Call(false,.1f,.1f,1);
        Assert.IsTrue(l.Responding);
    }

    [Test]
    public void NoPoseNoRewardEvenIfModelSaysRelease()
    {
        var l = new LifeStudy(123);
        Invite(l);
        l.Observe(default,true,.12f,0,0);
        l.Observe(new M18Plan { Motive="release" },false,.11f,0,0);
        Assert.Zero(l.Completed);
        Assert.IsFalse(l.AllowDisplay);
        Assert.Zero(l.Ease);
    }

    [Test]
    public void OneInterruptionCanLeaveAQuestionButNeverLoopsOrKeepsACursor()
    {
        var l = new LifeStudy(11);
        var goal = Invite(l).Inquiry;
        l.Observe(default,true,.3f,0,0);
        var close = Quiet;
        close.Sense = new M14Sense(false,1-2*close.ActorX,.98f);
        close.CueY = close.ActorY;
        l.Prepare(ref close,true,false,-1,false,1,1,1);
        Assert.IsTrue(l.HasMemory);
        Assert.IsFalse(l.Active || l.AllowDisplay);
        var back = Invite(l);
        Assert.IsTrue(l.IsReturning);
        Assert.AreEqual(goal,back.Inquiry);
        l.Observe(default,true,.42f,.17f,0);
        l.Pause(false);
        Assert.IsFalse(l.HasMemory);
    }

    [Test]
    public void PrivacyVetoClearsWorkAndBodyCannotKeepLitItem()
    {
        var l = new LifeStudy(12);
        Invite(l);
        l.Observe(default,true,.6f,.52f,.5f);
        var blocked = Quiet;
        blocked.Revoked = true;
        l.Prepare(ref blocked,true,false,-1,false,1,1,1);
        Assert.False(l.Active || l.Pending || l.AllowDisplay || l.HasMemory);
        Assert.Zero(l.Completed);
    }

    [Test]
    public void ProgressEarnsStillnessAndAWeakPointerCannotTakeOver()
    {
        var l = new LifeStudy(123);
        Invite(l);
        l.Observe(default,true,.67f,.96f,.45f);
        var far = Quiet;
        far.Sense = new M14Sense(false,-.8f,.8f);
        l.Prepare(ref far,true,false,-1,false,1,1,1);
        Assert.IsTrue(l.Active);
        Assert.Zero(far.Sense.Strength);
        l.Observe(new M18Plan { Motive="release" },false,.5f,0,0);
        Assert.AreEqual(1,l.Completed);
        Assert.Greater(l.Ease,.5f);
        for (int i=0; i<22; ++i)
        {
            var s=Quiet;
            l.Prepare(ref s,true,false,-1,false,1,1,1);
            Assert.False(l.Pending);
        }
    }

    [Test]
    public void LightFreeCharacterStillHasAnActivityAndTimerTakesPriority()
    {
        var l = new LifeStudy(718);
        Invite(l,false);
        for (int i=0; i<3; ++i) l.Observe(default,true,.72f,0,0);
        Assert.IsTrue(l.Active);
        Assert.IsFalse(l.AllowDisplay);
        l.Observe(new M18Plan { Motive="release" },false,.3f,0,0);
        Assert.AreEqual(1,l.Completed);
        var s = Quiet;
        for (int i=0; i<120; ++i)
            l.Prepare(ref s,false,false,.35f,false,1,1,1);
        Assert.False(l.Pending);
        l.Prepare(ref s,false,true,1,false,1,1,1);
        Assert.Greater(l.Urgency,.98f);
        for (int i=0;i<24;++i) l.Prepare(ref s,false,true,1,false,1,1,1);
        Assert.Zero(l.Urgency);
        Assert.IsTrue(l.WaitForUser);
    }

    [Test]
    public void IdenticalCallIsReceivedAccordingToTheWorkAlreadyOnHerHands()
    {
        var free = new LifeStudy(79);
        var busy = new LifeStudy(79);
        Invite(busy);
        busy.Observe(default,true,.34f,.2f,.1f);
        var s = Quiet;
        var proposal = default(M18Plan);
        foreach (var l in new[] { free, busy })
        {
            l.Call(false,.11f,.14f,1);
            Assert.IsFalse(l.Active);
            Assert.IsTrue(l.Answer(ref proposal,s));
            Assert.AreEqual(M18Focus.Viewer,proposal.Look);
            if (l==free)
            {
                Assert.Greater(new M18Goal(proposal).Reach,.6f);
                Assert.False(l.HasMemory);
            }
            else
            {
                Assert.Zero(new M18Goal(proposal).Reach);
                Assert.True(l.HasMemory);
            }
        }
        free.Call(false,.11f,.14f,1);
        Assert.True(free.Answer(ref proposal,s));
        Assert.Zero(proposal.Reach);
        s.Revoked=true;
        free.Prepare(ref s,true,false,-1,false,1,1,1);
        Assert.IsFalse(free.Responding);
    }

    [Test]
    public void RecognitionRequiresTheHandAndAFlowReplyOnlyLooks()
    {
        var l=new LifeStudy(79);
        var p=default(M18Plan);
        var s=Quiet;
        l.Call(false,.1f,.11f,1);
        Assert.True(l.Answer(ref p,s));
        Assert.Zero(l.Greeting);
        s.LeftProgress=s.RightProgress=.83f;
        Assert.True(l.Answer(ref p,s));
        Assert.Greater(l.Greeting,.7f);
        var b=new LifeStudy(12);
        Invite(b);
        b.Observe(default,true,.85f,.9f,.85f);
        b.Call(false,.71f,.68f,1);
        Assert.Greater(b.Interrupted,.56f);
        s.Sense=new M14Sense(true,0,0);
        b.Prepare(ref s,true,false,-1,false,1,1,1);
        Assert.True(b.Answer(ref p,s));
        Assert.Zero(p.Reach);
        Assert.AreEqual("listen",p.Motive);
        Assert.AreEqual(M18Focus.Viewer,p.Look);
        Assert.Zero(b.Greeting);
        s.Revoked=true;
        b.Prepare(ref s,true,false,-1,false,1,1,1);
        Assert.False(b.Answer(ref p,s));
        Assert.Zero(b.Interrupted);
        Assert.Zero(b.Greeting);
    }

    [Test]
    public void RepeatingTheStudyDoesNotRepeatTheReward()
    {
        var l = new LifeStudy(13);
        for (int n=1; n<=3; ++n)
        {
            var s=Quiet;
            for(int i=0; i<480 && !l.Pending; ++i) l.Prepare(ref s,true,false,-1,false,1,1,1);
            Assert.True(l.Pending);
            l.Observe(default,true,.74f,1,.66f);
            l.Observe(new M18Plan{ Motive="release" },false,.24f,0,0);
            Assert.AreEqual(n,l.Completed);
            Assert.AreEqual(n==1,l.FoldReady);
        }
    }

    [Test]
    public void LightCanOnlyBeBornOnceBetweenResets()
    {
        var b=new M18Star();
        Assert.False(b.Ignite(Vector3.zero));
        b.Step(0,1,Vector3.zero,Vector3.up*.3f,Vector3.left,Vector3.left,Vector3.right,Vector3.right);
        Assert.False(b.Ignite(Vector3.up*10));
        var tip=new Vector3(.13f,-.11f,-.22f);
        Assert.True(b.Ignite(tip));
        Assert.False(b.Ignite(Vector3.zero));
        Assert.AreEqual(tip,b.Position);
    }
}
#endif

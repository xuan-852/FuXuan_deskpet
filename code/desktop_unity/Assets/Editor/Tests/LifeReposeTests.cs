#if UNITY_EDITOR
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class LifeReposeTests
{
    static M18Input Still => new M18Input {
        LeftProgress=.12f, RightProgress=.13f, Height=.2f, ActorX=.2f, ActorY=.8f,
        Aspect=1.6f, Free=true, Stable=true, Activity=CompanionActivity.PerchRest
    };

    static void Tick(LifeRepose mind, M18Input sample, bool busy = false)
        => mind.Sense(sample,.7f,busy,true,1.3f,.31f);

    [Test]
    public void OnlyLoadedHandsYieldSoonerToCompetingAttention()
    {
        bool Holds(float height, bool occupied)
        {
            var rest = new LifeRepose(21);
            var s = Still;
            for (int i=0;i<86 && !rest.Composed;i++)
            {
                M18Plan p = default;
                rest.Compose(ref p,s,true,false);
            }
            Assert.True(rest.Composed);
            s.LeftProgress = s.RightProgress = height;
            for (int i=0;i<52;i++)
            {
                M18Plan p = default;
                rest.Compose(ref p,s,true,false,attentionElsewhere:occupied);
            }
            return rest.Composed;
        }
        Assert.True(Holds(.12f,true));
        Assert.True(Holds(.42f,false));
        Assert.False(Holds(.42f,true));
    }

    static LifeRepose Wait(out M18Plan plan)
    {
        var rest = new LifeRepose(79);
        var s=Still;
        for(int i=0; i<360 && !rest.Active; i++) Tick(rest,s);
        Assert.True(rest.Active);
        plan = default;
        Assert.True(rest.Propose(ref plan,s));
        Assert.Greater(new M18Goal(plan).Reach,.8f);
        Assert.AreEqual(1,plan.Side,"Use the side with space");
        return rest;
    }

    [Test]
    public void NoBreathOrSuccessForUnmovedArm()
    {
        var rest=Wait(out _);
        for(int i=0;i<44;i++)
        {
            Tick(rest,Still);
            Assert.AreEqual(0,rest.Breath);
            Assert.Zero(rest.Recovered);
        }
        Assert.False(rest.Active);
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void ThePreviouslyLoadedSideGetsMoreRoomToStretch(int side)
    {
        var rest = new LifeRepose(19);
        var s=Still;
        s.Activity=CompanionActivity.QuietWatch;
        s.Drives=new CompanionDrives(.82f,.2f,.16f,.08f);
        s.LeftProgress=side>0 ? .46f : .12f;
        s.RightProgress=side<0 ? .46f : .12f;
        for(int i=0;i<60;i++) rest.Sense(s,0,false,false,1,1);
        s.LeftProgress=s.RightProgress=.11f;
        for(int i=0;i<240 && !rest.Active;i++) rest.Sense(s,0,false,true,1,1);
        var plan=default(M18Plan);
        Assert.True(rest.Propose(ref plan,s));
        Assert.AreEqual("stretch",plan.Motive);
        Assert.AreEqual(side,plan.Side);
        Assert.Greater(Mathf.Abs(plan.Offset),.25f);
    }

    [Test]
    public void UnsettledPredictionCannotEndAStretch()
    {
        var rest=Wait(out var proposal);
        var sample=Still;
        sample.LeftProgress=.98f;
        if(proposal.Pair>0) sample.RightProgress=.96f;
        sample.GoalPending=true;
        for(int i=0;i<6;i++) Tick(rest,sample);
        Assert.Zero(rest.Recovered);
        if (proposal.Motive == "stifle") Assert.Greater(rest.Breath,.5f);
        sample.GoalPending=false;
        for(int i=0;i<9;i++) Tick(rest,sample);
        Assert.AreEqual(1,rest.Recovered);
        Assert.Greater(rest.Relief,.2f);
        for(int i=0;i<40;i++) { Tick(rest,Still); Assert.False(rest.Active); }
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void DoNotSpendTheCorrectionWhileTheWristIsStillRising(int side)
    {
        var rest=new LifeRepose(377);
        var s=Still;
        void Sense() => rest.Sense(s,.6f,false,true,side>0?1.3f:.31f,side<0?1.3f:.31f,true);
        for(int i=0;i<650 && !rest.Active;i++) Sense();
        Assert.AreEqual(side,rest.CoverSide);
        var p=default(M18Plan);
        rest.Propose(ref p,s);
        float before=p.Lift;
        Sense();
        Sense();
        if (side>0) s.LeftProgress=.80f; else s.RightProgress=.80f;
        Sense();
        rest.SeenHand(new Vector2(0,.075f),false);
        rest.Propose(ref p,s);
        Assert.AreEqual(before,p.Lift);
        Sense();
        rest.SeenHand(new Vector2(0,-.064f),false);
        rest.Propose(ref p,s);
        Assert.Less(p.Lift,before);
    }

    [Test]
    public void FocusAllowsOnlyCompactActivityAndSightCanReviseItOnce()
    {
        var rest = new LifeRepose(377);
        var s=Still;
        for(int i=0; i<650 && !rest.Active; ++i) rest.Sense(s,.6f,false,true,1.3f,.31f,true);
        Assert.AreEqual(1,rest.CoverSide);
        var plan=default(M18Plan);
        Assert.True(rest.Propose(ref plan,s));
        float prior=plan.Lift;
        s.LeftProgress=.96f;
        for(int i=0;i<3;++i) rest.Sense(s,.6f,false,true,1.3f,.31f,true);
        rest.SeenHand(new Vector2(0,-.062f),true);
        rest.Propose(ref plan,s);
        Assert.AreEqual(prior,plan.Lift);
        rest.SeenHand(new Vector2(0,-.062f),false);
        rest.Propose(ref plan,s);
        Assert.Less(plan.Lift,prior);
        prior=plan.Lift;
        rest.SeenHand(new Vector2(0,.10f),false);
        rest.Propose(ref plan,s);
        Assert.AreEqual(prior,plan.Lift);
    }

    [Test]
    public void CallsExpiryAndRevocationAlwaysWin()
    {
        foreach(string condition in new[]{"busy","lost","moving","revoked","cue"})
        {
            var rest = Wait(out _);
            var s=Still;
            s.LeftProgress=.92f;
            s.Revoked=condition=="revoked";
            s.Free=condition!="lost";
            s.Walking=condition=="moving";
            if(condition=="cue") s.Sense=new M14Sense(false,.7f,.71f);
            Tick(rest,s,condition=="busy");
            Assert.False(rest.Active,condition);
            Assert.Zero(rest.Recovered);
            Assert.Zero(rest.Breath);
        }
    }

    [Test]
    public void AVisibleAttemptDoesNotKeepRestartingDuringDesktopActivity()
    {
        var rest=Wait(out var first);
        var s=Still;
        s.LeftProgress=s.RightProgress=.8f;
        Tick(rest,s);
        s.Free=false;
        Tick(rest,s);
        for(int i=0; i<144; i++)
        {
            Tick(rest,Still);
            var next=default(M18Plan);
            if(rest.Propose(ref next,Still)) Assert.AreNotEqual(first.Motive,next.Motive);
        }
    }

    [Test]
    public void SettlingDoesNotForceAMarchOrOverrideANewGoal()
    {
        var rest=new LifeRepose(7);
        var p = default(M18Plan);
        for(int i=0; i<88 && !rest.Composed; i++)
            rest.Compose(ref p,Still,true,true);
        Assert.IsTrue(rest.Composed);
        Assert.Greater(new M18Goal(p).Pair,.65f);
        Assert.IsFalse(p.HoldTravel);
        Assert.AreEqual(M18Focus.None,p.Look);
        var support = new M18Goal(p);
        p=new M18Plan{Motive="notice-hand",Look=M18Focus.Hand,FollowWithHead=true};
        rest.Compose(ref p,Still,true,true);
        Assert.True(rest.Composed);
        Assert.False(support.Differs(new M18Goal(p)));
        Assert.AreEqual(M18Focus.Hand,p.Look);
        p=new M18Plan{Motive="notice",Look=M18Focus.Cue};
        rest.Compose(ref p,Still,true,true);
        Assert.IsFalse(rest.Composed);
        Assert.AreEqual("notice",p.Motive);
    }

    [TestCase(.03f,-1)]
    [TestCase(-.024f,1)]
    public void UnloadTheMeasuredSideWithoutRockingBetweenLegs(float offset,int direction)
    {
        var rest = new LifeRepose(7);
        var p = default(M18Plan);
        for(int i=0; i<88 && !rest.Composed; i++)
            rest.Compose(ref p,Still,true,true,offset);
        Assert.AreEqual(direction,p.Side);
        Assert.Greater(p.Bend,.35f);
        for (int i=0;i<20;i++)
        {
            p=default;
            rest.Compose(ref p,Still,true,true,-offset);
            Assert.AreEqual(direction,p.Side);
        }
    }

    [Test]
    public void HandsAlreadyUsedForDailyLifeDoNotInduceAnotherInspection()
    {
        var s = Still;
        s.FamiliarHands = true;
        var decision = new M18Mind(77);
        for(int i=0;i<1800;i++)
            Assert.AreNotEqual("inspect",decision.Tick(s).Motive);
    }
}
#endif

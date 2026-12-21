#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class LifeInquiryTests
{
    LifeInquiry q;
    M18Input input;
    double now;

    [SetUp]
    public void Quiet()
    {
        now=1;
        q=new LifeInquiry();
        input=new M18Input { Free=true, Stable=true, ActorX=.12f, ActorY=.8f, Height=.2f, Aspect=1.6f,
            LeftProgress=.12f, RightProgress=.13f };
    }

    M18Plan Tick(LifeWindowPulse w=default, bool seen=true, bool windows=true, bool compose=false)
    {
        var p=new M18Plan { Motive="quiet", Result="none" };
        if (compose) p=new M18Plan { Motive="compose", Reach=.66f, Focus=M18Focus.Hand, Side=1 };
        q.Propose(ref p,input,now,true,windows,w,1);
        if (seen && p.Look!=M18Focus.None)
            for (int i=0;i<4;i++)
                q.Witness(now+i*.045,1,Vector2.right,Vector2.right*11,Vector2.right*13,true);
        now+=.25;
        return p;
    }

    static LifeWindowPulse At(float x, float y=.72f, float dx=0, float dy=0, bool gone=false) =>
        new LifeWindowPulse { X=x,Y=y,DX=dx,DY=dy,Appeared=dx==0 && dy==0 && !gone,Gone=gone,Strength=.65f };

    [Test]
    public void UnrelatedWindowCannotBorrowAnEarlierGlance()
    {
        Assert.IsTrue(Tick(At(.34f)).Desktop);
        Assert.IsTrue(q.TrackedThisSample(now-.25));
        Assert.IsTrue(Tick(At(.97f,.04f)).Desktop);
        Assert.IsFalse(q.TrackedThisSample(now-.25));
    }

    void Pass(bool seen=true)
    {
        Tick(At(.35f),seen);
        Tick(At(.31f,dx:-.04f),seen);
        Tick(At(.27f,dx:-.04f),seen);
        Tick(At(.25f,gone:true),seen);
        for (int i=0;i<8;i++) Tick(seen:seen);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AnticipationNeedsTwoWitnessedPathsAndExpiresAfterAMiss(bool seen)
    {
        Pass(seen);
        Assert.AreEqual("quiet",Tick().Motive);
        Pass(seen);
        var p=Tick();
        Assert.AreEqual(seen ? "anticipate" : "quiet",p.Motive);
        Assert.Zero(p.Reach);
        for(int i=0;i<4;i++) Tick();
        Assert.AreEqual("quiet",Tick().Motive);
        for(int i=0;i<30;i++) Assert.AreEqual("quiet",Tick().Motive);
    }

    [Test]
    public void NewDirectionReopensAttentionButKeepsArmSupport()
    {
        Pass();
        Pass();
        Tick(At(.35f));
        var familiar=Tick(At(.31f,dx:-.04f));
        Assert.AreEqual("recognize",familiar.Motive);
        var turn=Tick(At(.31f,.66f,dy:-.06f),compose:true);
        Assert.AreEqual("reconsider",turn.Motive);
        Assert.AreEqual(.66f,turn.Reach);
        Assert.IsTrue(turn.FollowWithHead);
        Assert.AreEqual(M18Focus.Horizon,turn.Look);
        Assert.Less(turn.Y,.66f);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void LostPermissionForgetsEvenACompletePrediction(bool privacy)
    {
        Pass(); Pass();
        input.Revoked=privacy;
        Assert.AreEqual("quiet",Tick(At(.35f),windows:privacy).Motive);
        input.Revoked=false;
        Assert.AreEqual("quiet",Tick().Motive);
        Assert.AreEqual("follow-window",Tick(At(.35f)).Motive);
    }

    [Test]
    public void ApproachingFaceAndRecedingRequireDifferentEffort()
    {
        Tick(At(.31f));
        Tick(At(.27f,dx:-.04f));
        var near=Tick(At(.22f,dx:-.05f));
        Assert.AreEqual(M18Focus.Horizon,near.Look);
        Assert.Greater(new M18Goal(near).Reach,0);
        Assert.AreEqual(1,near.Side);
        Assert.Zero(Tick(At(.27f,dx:.05f)).Reach);
    }

    [Test]
    public void TrayPreferenceSurvivesClockChanges()
    {
        var timer=new LifeReminder.Timer();
        Assert.IsTrue(timer.Apply("windows",10,0));
        Assert.IsTrue(timer.muteWindows);
        Assert.IsTrue(timer.Apply("start",20,60));
        Assert.IsTrue(timer.muteWindows);
        Assert.IsTrue(timer.Apply("windows",30,0));
        Assert.IsFalse(timer.muteWindows);
    }

    [Test]
    public void MovingPointerDoesNotEraseMotionOrInviteAnArm()
    {
        input.Sense=new M14Sense(false,.3f,.2f);
        Tick(At(.31f));
        Tick(At(.27f,dx:-.04f));
        var near=Tick(At(.22f,dx:-.05f));
        Assert.AreEqual("follow-window",near.Motive);
        Assert.Zero(near.Reach);
        input.Sense=new M14Sense(true,0,0);
        Assert.AreEqual("quiet",Tick(At(.22f)).Motive);
    }

    [Test]
    public void AdjacentNewBoxAndEarlyReturnAreNotConfirmation()
    {
        Pass();
        Pass();
        Tick(At(.35f));
        Assert.Zero(q.Relief);
        Assert.AreNotEqual("reconsider",Tick(At(.34f)).Motive);
        Assert.Zero(q.Relief);
    }

    [Test]
    public void RepeatingTheSamePassDoesNotCreateAPeriodicHeadTurn()
    {
        Pass();
        Pass();
        Pass();
        for (int i=0;i<10;i++) Assert.AreNotEqual("anticipate",Tick().Motive);
    }

    void Fall(bool seen=true, float other=.03f)
    {
        input.LeftProgress=.82f;
        Tick();
        q.Cloth(.35f,other);
        input.LeftProgress=.13f;
        Tick(seen:seen);
    }

    [Test]
    public void NoArmFromAPlanOrCommonSway()
    {
        Fall(false);
        for(int i=0;i<10;i++) Assert.Zero(Tick(seen:false).Reach);
        Quiet();
        Fall(other:.35f);
        Assert.AreEqual("quiet",Tick().Motive);
    }

    [Test]
    public void DelayedWorkerCannotPassAndWeakResponseCanReviseOnlyOnce()
    {
        Fall();
        var p=Tick();
        Assert.AreEqual("try-cuff",p.Motive);
        input.GoalPending=true;
        input.LeftProgress=.56f;
        for(int i=0;i<3;i++) Assert.Zero(Tick().Revisions);
        input.GoalPending=false;
        for(int i=0;i<4;i++) p=Tick();
        Assert.AreEqual(1,p.Revisions);
        Assert.IsTrue(new M18Goal(p).Reach>0);
        input.Free=false;
        Assert.Zero(Tick().Reach);
        input.Free=true;
        Assert.Zero(Tick().Reach);
    }

    [Test]
    public void WorkInterruptsObservationWithoutRenewingFamiliarClothing()
    {
        Fall();
        Assert.Greater(Tick().Reach,0);
        input.LeftProgress=.57f;
        q.Cloth(.42f,0);
        Tick(); Tick();
        Assert.AreEqual("cuff-followed",Tick().Result);
        Pass(); Pass();
        input.Sense=new M14Sense(true,0,0);
        Assert.AreEqual("quiet",Tick().Motive);
        input.Sense=default;
        Assert.AreEqual("quiet",Tick().Motive);
        for(int i=0;i<99;i++) Tick();
        Fall();
        Assert.AreEqual("quiet",Tick().Motive);
        Assert.AreEqual("follow-window",Tick(At(.35f)).Motive);
    }

    [Test]
    public void VerifiedResponseTransfersToOtherSleeveButUnusualMotionStillWins()
    {
        Fall();
        Assert.Greater(Tick().Reach,0);
        input.LeftProgress=.59f;
        q.Cloth(.31f,0);
        Tick(); Tick();
        Assert.AreEqual("cuff-followed",Tick().Result);
        input.LeftProgress=.12f;
        for(int i=0;i<168;i++) Tick();
        input.RightProgress=.84f;
        Tick();
        input.RightProgress=.12f;
        q.Cloth(0,.34f);
        Assert.AreEqual("quiet",Tick().Motive);
        Assert.Zero(Tick().Reach);
        for(int i=0;i<6;i++) Tick();
        input.RightProgress=.86f;
        Tick();
        input.RightProgress=.12f;
        q.Cloth(0,.72f);
        Assert.AreEqual("inspect-cuff",Tick().Motive);
        Assert.Greater(Tick().Reach,0);
    }

    [Test]
    public void ActualMovementAndClothEarnReliefAndHabituation()
    {
        Fall();
        Assert.Greater(Tick().Reach,0);
        input.LeftProgress=.59f;
        q.Cloth(.45f,0);
        Tick(); Tick();
        Assert.AreEqual("cuff-followed",Tick().Result);
        Assert.Greater(q.Relief,0);
        Fall();
        Assert.AreEqual("quiet",Tick().Motive);
    }
}
#endif

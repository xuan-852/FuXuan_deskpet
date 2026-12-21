#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class DesktopAttentionTests
{
    static M18Input Body => new M18Input { ActorX=.5f, ActorY=.8f, Height=.24f, Aspect=1.6f, Free=true };
    static DesktopAttention.Sample Window(float x=.32f) => new DesktopAttention.Sample {
        Position=new Vector2(x,.74f), Size=new Vector2(.13f,.14f), Visible=true, Fresh=true, Change=.6f
    };

    static void Feed(DesktopAttention a, double t, DesktopAttention.Sample w, float yaw=0,
        bool free=true, bool stable=true) => a.Tick(w,Body,yaw,1.48f,.33f,true,free,stable,t);

    static float Face(DesktopAttention a, float x=.32f)
    {
        for (int i=0;i<11;i++) Feed(a,10+i*.25,Window(x));
        Assert.IsTrue(a.RequestedFacing.HasValue);
        float angle=a.RequestedFacing.Value;
        a.Committed(angle,12.5);
        return angle;
    }

    [TestCase(.29f,1)]
    [TestCase(.71f,-1)]
    public void TurnIsEarnedAndFollowsScreenSide(float x,int side)
    {
        var a=new DesktopAttention();
        Feed(a,9.75,Window(x));
        Assert.IsNull(a.RequestedFacing);
        Assert.That(Face(a,x)*side,Is.InRange(75f,125f));
        Assert.IsFalse(a.Seen);
    }

    [Test]
    public void BusyOrUnstableBodyCannotBeForcedToTurn()
    {
        var a=new DesktopAttention();
        for (int i=0;i<30;i++)
        {
            Feed(a,10+i*.25,Window(),free:i>=15,stable:i<15);
            Assert.IsNull(a.RequestedFacing);
        }
    }

    [Test]
    public void StaticBoxAndDisappearanceHaveDifferentConsequences()
    {
        var a=new DesktopAttention();
        Feed(a,10,Window());
        Feed(a,10.25,new DesktopAttention.Sample { Visible=true });
        Assert.IsTrue(a.HasPoint && a.Engaged);
        Feed(a,10.50,default);
        Assert.IsFalse(a.HasPoint || a.Engaged);
        Assert.Greater(a.Doubt,0);
        Assert.IsNull(a.RequestedFacing);
    }

    static void Fixate(DesktopAttention a,double now,float residual)
    {
        for (int i=0;i<6;i++)
            a.Witness(now+i*.03,residual,Vector2.right,new Vector2(11,0),new Vector2(13.5f,0),true);
    }

    [Test]
    public void TurningCommandAndEyeSaturationDoNotProveSheSawTheTarget()
    {
        var a=new DesktopAttention();
        var yaw=Face(a);
        Feed(a,12.75,Window(),yaw,stable:false);
        Fixate(a,12.76,96);
        Assert.IsFalse(a.Seen);
        Assert.IsFalse(a.ConsumeAcquisition(12.92));
        Fixate(a,13,13);
        Assert.IsTrue(a.Seen);
        Assert.IsTrue(a.ConsumeAcquisition(13.17));
        Fixate(a,13.18,13);
        Assert.IsFalse(a.ConsumeAcquisition(13.34));
        Assert.Greater(a.Relief,0);
        for (int i=0;i<8;i++)
        {
            Feed(a,13.5+i*.25,default,yaw);
            Assert.IsNull(a.RequestedFacing);
        }
        Assert.IsFalse(a.OwnsTurn || a.NeedsNeutral);
        Assert.AreEqual(0f,a.Doubt);
    }

    [Test]
    public void FamiliarLocationNeedsMoreEvidenceThanANewOne()
    {
        var a=new DesktopAttention();
        var yaw=Face(a);
        Fixate(a,12.51,12);
        Assert.IsTrue(a.Seen);
        for (int i=0;i<10;i++)
        {
            Feed(a,12.75+.25*i,default,yaw);
            Assert.IsNull(a.RequestedFacing);
        }
        Assert.IsFalse(a.OwnsTurn);
        var fresh=new DesktopAttention();
        for (int i=0;i<6;i++)
        {
            Feed(a,15.25+.25*i,Window());
            Feed(fresh,15.25+.25*i,Window());
        }
        Assert.IsNull(a.RequestedFacing);
        Assert.IsNotNull(fresh.RequestedFacing);
    }

    [TestCase(.46f, .512f, 1)]
    [TestCase(.54f, .488f, -1)]
    public void AcrossTheBackKeepAnInteriorPointOnTheOriginalSide(float start,float end,int side)
    {
        var a=new DesktopAttention();
        float heading=Face(a,start);
        Fixate(a,12.51,9);
        Feed(a,12.75,Window(end),heading);
        Assert.That(a.AimPoint.x,Is.InRange(end-.065f,end+.065f));
        Assert.Greater((.5f-a.AimPoint.x)*side,0);
        Assert.AreEqual(a.Point.x,end);
        Assert.IsTrue(a.Seen);
        Fixate(a,12.76,56);
        Assert.IsFalse(a.Aligned(12.93));
        Assert.IsTrue(a.Seen);
        Fixate(a,13.01,16);
        Assert.IsTrue(a.Aligned(13.18));
        Feed(a,13.25,default,heading);
        Assert.IsFalse(a.Aligned(13.25));
        Assert.AreEqual(Vector2.zero,a.AimPoint);
    }

    [Test]
    public void UnfinishedLookReleasesStanceOnlyAfterSettlingWithoutCallingTheFeetBack()
    {
        var a=new DesktopAttention();
        for (int i=0;i<9;i++) Feed(a,10+i*.25,Window(),-9);
        var heading=a.RequestedFacing.Value;
        a.Committed(heading,12);
        for (int i=1;i<9;i++) Feed(a,12+.25*i,default,heading,stable:false);
        Assert.IsTrue(a.OwnsTurn);
        Assert.Greater(a.Doubt,0);
        Feed(a,14.25,default,heading);
        Assert.IsNull(a.RequestedFacing);
        Assert.IsFalse(a.CanSupport(heading));
        Assert.IsFalse(a.OwnsTurn);
    }

    [TestCase(.406f,true)]
    [TestCase(.32f,false)]
    [TestCase(.26f,false)]
    public void OnlyATrackedApproachCanRecruitAnIdleHand(float destination,bool expected)
    {
        var a=new DesktopAttention();
        float yaw=Face(a);
        var body=Body;
        body.Stable=true;
        var rest=new LifeRepose(21);
        var p=new M18Plan { Look=M18Focus.Horizon, Desktop=true };
        Feed(a,12.75,Window(destination),yaw);
        rest.Gather(ref p,body,a,yaw,true,12.76);
        Assert.AreEqual(0,p.Reach,"An unverified gaze must not start a gesture");
        Fixate(a,12.77,13);
        rest.Gather(ref p,body,a,yaw,false,12.95);
        Assert.AreEqual(0,p.Reach,"A turning body cannot accept a hold");
        rest.Gather(ref p,body,a,yaw,true,13);
        Assert.AreEqual(expected,new M18Goal(p).Reach>0);
        Assert.AreEqual(M18Focus.Horizon,p.Look);
        if (!expected) return;
        var next=new M18Plan { Look=M18Focus.Horizon, Desktop=true };
        body.GoalPending=true;
        rest.Gather(ref next,body,a,yaw,true,13.1);
        Assert.IsFalse(new M18Goal(p).Differs(new M18Goal(next)));
        body.Revoked=true;
        next=new M18Plan { Look=M18Focus.Horizon, Desktop=true };
        rest.Gather(ref next,body,a,yaw,true,13.2);
        Assert.AreEqual(0,next.Reach);
    }

    [Test]
    public void AvailableSpaceChangesHowTheWholeBodyAssistsAReach()
    {
        M18Goal Observe(float width)
        {
            var a=new DesktopAttention();
            var yaw=Face(a,.28f);
            var w=Window(.361f);
            w.Size.x=width;
            Feed(a,12.75,w,yaw);
            Fixate(a,12.76,12);
            var body=Body;
            body.Stable=true;
            var p=new M18Plan { Look=M18Focus.Horizon, Desktop=true };
            new LifeRepose(21).Gather(ref p,body,a,yaw,true,13);
            return new M18Goal(p);
        }
        var clear=Observe(.045f);
        var close=Observe(.26f);
        Assert.Greater(clear.Reach,0);
        Assert.Greater(clear.Incline,close.Incline);
        Assert.Greater(close.Lift,clear.Lift);
        Assert.Greater(close.Reach,clear.Reach);
    }

    [Test]
    public void ExistingSupportSurvivesThePivotButNotAUserInterruption()
    {
        var rest=new LifeRepose(21);
        var body=Body;
        body.Stable=true;
        var p=default(M18Plan);
        for (int i=0;i<80 && !rest.Composed;i++)
        {
            p=default;
            rest.Compose(ref p,body,true,false);
        }
        Assert.IsTrue(rest.Composed);
        var before=new M18Goal(p);
        p=default;
        body.Stable=false;
        body.Walking=true;
        rest.Compose(ref p,body,true,false);
        Assert.IsFalse(before.Differs(new M18Goal(p)));
        p=default;
        body.Stable=true;
        body.Walking=false;
        body.Facing=.98f;
        rest.Compose(ref p,body,true,false);
        Assert.IsFalse(before.Differs(new M18Goal(p)));
        p=default;
        body.Free=false;
        rest.Compose(ref p,body,false,false);
        Assert.IsFalse(rest.Composed);
        Assert.Zero(p.Reach);
    }

    [Test]
    public void VetoForgetsPointAndReleasesAuthority()
    {
        var a=new DesktopAttention();
        Face(a);
        Fixate(a,12.76,8);
        var s=Body;
        s.Revoked=true;
        a.Tick(Window(),s,45,1.48f,.33f,true,true,true,13);
        Assert.IsFalse(a.HasPoint || a.OwnsTurn || a.Engaged || a.Seen);
        Assert.IsFalse(a.ConsumeAcquisition(13));
        Assert.IsTrue(a.NeedsNeutral);
        a.YieldFacing();
        Assert.IsFalse(a.NeedsNeutral);
        Assert.AreEqual(Vector2.zero,a.Point);
        Assert.IsNull(a.RequestedFacing);
    }
}
#endif

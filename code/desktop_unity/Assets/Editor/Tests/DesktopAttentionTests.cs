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
        a.Committed(0,angle,12.5);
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
        Fixate(a,13,13);
        Assert.IsTrue(a.Seen);
        Assert.Greater(a.Relief,0);
        for (int i=0;i<8 && !a.RequestedFacing.HasValue;i++)
            Feed(a,13.25+i*.25,default,yaw);
        Assert.IsTrue(a.Returning);
        Assert.AreEqual(0f,a.RequestedFacing);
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
            if (a.Returning) { a.Committed(yaw,0,12.75+.25*i); yaw=0; }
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

    [Test]
    public void VetoForgetsPointAndReleasesAuthority()
    {
        var a=new DesktopAttention();
        Face(a);
        var s=Body;
        s.Revoked=true;
        a.Tick(Window(),s,45,1.48f,.33f,true,true,true,13);
        Assert.IsFalse(a.HasPoint || a.OwnsTurn || a.Engaged || a.Seen);
        Assert.IsTrue(a.NeedsNeutral);
        a.YieldFacing();
        Assert.IsFalse(a.NeedsNeutral);
        Assert.AreEqual(Vector2.zero,a.Point);
        Assert.IsNull(a.RequestedFacing);
    }
}
#endif

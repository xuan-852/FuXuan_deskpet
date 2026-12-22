#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class PassingInterestTests
{
    static readonly Vector2 a=new Vector2(.4f,.6f);
    static readonly Vector2 b=new Vector2(.64f,.6f);

    [Test]
    public void ChangeWaitsForStillnessAndExpires()
    {
        var p=new PassingInterest();
        Assert.Zero(p.Value(1,0));
        p.Notice(a,.7f);
        for (int i=0;i<16;i++)
        {
            p.Tick(.25f,true);
            p.Notice(Vector2.Lerp(a,b,(i+1)/16f),.7f);
            Assert.Zero(p.Value(1,0));
        }
        p.Tick(.25f,true);
        Assert.False(p.Settled);
        p.Tick(.25f,true);
        Assert.True(p.Settled);
        Assert.AreEqual(b,p.Point);
        Assert.Greater(p.Value(.5f,0),.5f);
        for (int i=0;i<90;i++) p.Tick(.25f,true);
        Assert.Zero(p.Value(1,0));
        Assert.False(p.Pending);
    }

    [Test]
    public void RevocationAndLossDoNotLeaveGhostTargets()
    {
        var p=new PassingInterest();
        p.Notice(a,.9f);
        p.Tick(.5f,false);
        Assert.False(p.Pending);
        Assert.AreEqual(Vector2.zero,p.Point);
        p.Notice(b,.8f);
        p.Clear();
        Assert.False(p.Pending);
        p.Notice(new Vector2(float.NaN,.1f),1);
        p.Notice(b,float.PositiveInfinity);
        Assert.False(p.Pending);
    }

    [Test]
    public void RepeatedChangeLosesPriority()
    {
        var p=new PassingInterest();
        p.Notice(b,.84f);
        p.Tick(.5f,true);
        float first=p.Value(.5f,0);
        p.Leave();
        p.Notice(b,.84f);
        p.Tick(.5f,true);
        Assert.Less(p.Value(.5f,0),first*.4f);
    }

    [Test]
    public void OnlyALearnedClearPlaceCanCompeteWithStandingInTheWay()
    {
        var spot=new FamiliarPlace();
        Assert.Zero(spot.Prefer(.44f,1,.5f));
        for (int i=0;i<20;i++) spot.Visit(.29f,true,true,.25f);
        Assert.Zero(spot.Prefer(.41f,0,.5f));
        Assert.Less(spot.Prefer(.44f,1,.5f),0);
        spot.Depart();
        Assert.Zero(spot.Prefer(.44f,1,.5f));
        for (int i=0;i<20;i++) spot.Visit(.79f,true,true,.25f);
        Assert.Greater(spot.Prefer(.63f,1,.5f),0);
    }

    [Test]
    public void AWinningNonportableLookDoesNotInheritThePreviousReach()
    {
        var m=new RoomAttention(2);
        m.EnableStudy();
        m.Begin(.25f,true,.6f);
        m.Consider(0,a,.2f,1,true,.6f,.8f,.1f);
        Assert.True(m.Choose() && m.Investigating);
        m.Retire(0);
        m.Begin(.25f,true,.6f);
        m.Bid(1,b,.3f,1);
        Assert.True(m.Choose());
        Assert.AreEqual(1,m.Target);
        Assert.False(m.Investigating);
        m.Retire(1);
        m.Begin(.25f,true,.6f);
        m.Consider(1,b,.3f,1,false,.6f,.8f,.1f);
        Assert.True(m.Choose());
        Assert.False(m.Investigating);
    }

    [Test]
    public void TargetDoesNotInterruptAnOccupiedActor()
    {
        var m=new RoomAttention(3);
        m.EnableStudy();
        m.Begin(.25f,true,.6f);
        m.Consider(0,a,.2f,1,true,.6f,.8f,.1f);
        Assert.True(m.Choose());
        m.Begin(.25f,true,.6f);
        m.Consider(2,b,.9f,1,false,.6f,.8f,.1f);
        m.Retire(2);
        Assert.AreEqual(0,m.Target);
        Assert.True(m.Investigating);
    }

    [Test]
    public void TransientSlotNeverCarriesProgressBetweenChanges()
    {
        var m=new RoomAttention(2);
        m.EnableStudy();
        for(int id=0;id<2;id++)
        {
            m.Memory.Discover(id,1);
            for(int i=0;i<16;i++) m.Memory.Study(id,.25f,1,1);
            Assert.True(m.Memory.Complete(id));
        }
        m.Retire(1);
        Assert.True(m.Memory.Complete(0));
        Assert.False(m.Memory.Complete(1));
        Assert.Zero(m.Memory.Progress(1));
    }

    [Test]
    public void OnlyPointsInsideTheVisibleOpeningCanBeProposed()
    {
        Rect r=new Rect(512,368,1536,864);
        var screen=new Vector2(2560,1600);
        var raw=new Vector2((512+.62f*1536)/2560,(368+.40f*864)/1600);
        Assert.True(PassingInterest.TryProject(r,screen,raw,out var uv));
        Assert.AreEqual(.62f,uv.x,.0001f);
        Assert.AreEqual(.60f,uv.y,.0001f);
        foreach(var pt in new[]{Vector2.zero,new Vector2(.3f,.5f),new Vector2(.5f,.70f),new Vector2(.5f,.25f)})
            Assert.False(PassingInterest.TryProject(r,screen,pt,out _));
        Assert.False(PassingInterest.TryProject(default,screen,raw,out _));
    }
}
#endif

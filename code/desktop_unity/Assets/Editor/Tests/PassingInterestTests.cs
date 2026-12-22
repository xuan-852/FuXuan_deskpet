#if UNITY_EDITOR
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public class PassingInterestTests
{
    static readonly Vector2 a=new Vector2(.4f,.6f);
    static readonly Vector2 b=new Vector2(.64f,.6f);

    sealed class Page : IStudySurface
    {
        public Vector2 Anchor(int id) => a;
        public float Sample(int id) => 1;
    }

    [Test]
    public void BookmarkKeepsEvidenceAndRequiresAFreshChoice()
    {
        var m=new RoomAttention(4);
        m.EnableStudy();
        m.Begin(.25f,true,.7f);
        m.Consider(1,a,.25f,1,true,.7f,.4f,0);
        Assert.True(m.Choose());
        Assert.False(m.ReconsiderWork(1,1,0));
        for (int i=0;i<5;i++)
            m.Witness(i*.035,1,Vector2.right,Vector2.right*11,Vector2.right*13.5f,12);
        Assert.True(m.Observe(.15,1,new Page()));
        m.Examine(.25f,1,true,.8f);
        var before=m.Memory.Progress(1);
        Assert.Greater(before,0);
        Assert.False(m.ReconsiderWork(.1f,0,1));
        Assert.True(m.ReconsiderWork(1,1,0));
        Assert.AreEqual(1,m.Unfinished);
        Assert.AreEqual(-1,m.Target);
        Assert.AreEqual(before,m.Memory.Progress(1));
        m.Begin(.25f,true,.7f);
        m.Begin(.25f,true,.7f);
        m.Consider(1,a,.25f,0,true,.7f,.4f,0,1);
        m.Consider(2,b,1,1,false,.7f,.4f,0);
        Assert.True(m.Choose());
        m.Retire(2);
        for (int i=0;i<8;i++) m.Begin(.25f,true,.7f);
        Assert.False(m.Choose());
        m.Consider(1,a,.25f,0,true,.7f,.4f,0,.7f);
        Assert.True(m.Choose());
        Assert.AreEqual(1,m.Target);
        Assert.Greater(m.Memory.Progress(1),0);
        m.Clear();
        Assert.AreEqual(-1,m.Unfinished);
        Assert.Zero(m.Memory.Progress(1));
    }

    [TestCase(2560,1528)]
    [TestCase(1920,1032)]
    [TestCase(1366,728)]
    public void WingsLeaveTheWorkAreaOpenAndKeepBothSocketsAligned(int w,int floor)
    {
        var rect=WingSpace.Frame(w,floor);
        float height=WingSpace.Fit(w,294);
        var stage=WingSpace.Stage(w,height);
        int clear=Mathf.CeilToInt(.57f*height);
        float span=height*16/(9*CourtyardProjection.Body);
        float west=1+(stage.Left+clear-w*.5f)/span;
        float east=1+(stage.Right-clear-w*.5f)/span;
        Assert.Less(Mathf.Abs(west-WingSpace.Opening),.022f);
        Assert.Less(Mathf.Abs(east-(2-WingSpace.Opening)),.022f);
        var screen=new Vector2(w,floor+36);
        Assert.AreEqual(floor,rect.yMax);
        Assert.AreEqual(0,(int)rect.height%2);
        Assert.True(WingSpace.Visible(rect,screen,new Vector2(.5f,.71f)));
        Assert.False(WingSpace.Visible(rect,screen,new Vector2(.04f,.82f)));
        Assert.False(WingSpace.Visible(rect,screen,new Vector2(.93f,.82f)));
        Assert.True(WingSpace.Visible(rect,screen,new Vector2(.04f,.21f)));
        foreach(var uv in new[]{new Vector2(.12f,.4f),new Vector2(.88f,.41f)})
        {
            var wing=WingSpace.ToWing(uv);
            var xy=new Vector2(wing.x*.5f,(wing.y-WingSpace.Bottom)/WingSpace.Span);
            var point=new Vector2(xy.x,(rect.yMax-xy.y*rect.height)/screen.y);
            Assert.Less((WingSpace.Local(WingSpace.Landmark(rect,screen,point))-uv).magnitude,.001f);
        }
    }

    [Test]
    public void NearLookKeepsTheEyesFreeAndWillNotClaimLoadedHands()
    {
        var p=new M18Plan { Look=M18Focus.Horizon, X=.5f,Y=.32f };
        Assert.True(WingSpace.Lean(ref p,1,.8f,.2f,.12f));
        Assert.AreEqual(M18Focus.Horizon,p.Look);
        Assert.AreEqual(.5f,p.X);
        Assert.Greater(new M18Goal(p).Incline,.8f);
        Assert.Less(p.Reach,.1f);
        Assert.False(WingSpace.Lean(ref p,-1,1,0,.25f));
        Assert.AreEqual(1,p.Side);
        Assert.Less(WingSpace.InspectRange(1,0,0),WingSpace.InspectRange(.4f,.7f,0));
    }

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

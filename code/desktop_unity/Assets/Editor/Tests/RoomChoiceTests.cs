#if UNITY_EDITOR
using System;
using NUnit.Framework;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Autonomy;
using UnityEngine;

public sealed class RoomChoiceTests
{
    // Identical visible scene. Never supply a requested mode or target.
    sealed class Room
    {
        public readonly RoomBalance mind=new RoomBalance(1);
        public readonly StudyLift lift=new StudyLift();
        public double now;
        readonly RoomClock clock;
        readonly RoomElapsed elapsed=new RoomElapsed();
        public Room(float initial)
        {
            clock=new RoomClock(()=>new DateTime(2026,12,23,21,0,0).AddSeconds(now),()=>now);
            mind.EnableChoice(initial);
            mind.Field[0]=new RoomBalance.Surface { Visible=true,Movable=true,Offset=new Vector2(-.5f,0) };
        }
        public M18Plan Tick(float coverage=0,float effort=0)
        {
            now+=.25;
            var sample=clock.Sample();
            mind.SampleQuestions(sample.ElapsedSeconds);
            mind.Advance(elapsed.Step(sample,coverage));
            return mind.Decide(new M18Input {Stable=true,Free=true,LeftProgress=effort,
                Drives=new CompanionDrives(.5f,.5f,.2f,.25f)},0,0,lift,0,-.8f,2,-.66f,1);
        }
        public void Read()
        {
            for(int i=0;i<5;i++)
                mind.Witness(now-.16+.04*i,5,Vector2.right,Vector2.right*11,Vector2.right*13.5f,0);
            Assert.IsTrue(mind.Receipt(now+.01,5));
            mind.Observe(.5f,.72f,true,false);
        }
    }

    [Test]
    public void ChangingOnlyMeasuredArmWorkChangesTheNextBid()
    {
        var free=new Room(0);
        var loaded=new Room(0);
        for(int i=0;i<36;i++)
        {
            free.Tick();
            loaded.Tick(effort:.86f);
        }
        for(int i=0;i<4;i++){free.Tick();loaded.Tick();}
        Assert.IsTrue(loaded.mind.Resting);
        Assert.Greater(loaded.mind.RestValue,loaded.mind.WorkValue);
        Assert.IsFalse(free.mind.Resting);
        Assert.Greater(free.mind.WorkValue,loaded.mind.WorkValue);
        Assert.Zero(loaded.mind.QuestionSamples+free.mind.QuestionSamples);
    }

    [Test]
    public void ANewClueCanInterruptRestAndRecoveryNeedsNoAlarm()
    {
        var changed=new Room(.48f);
        var quiet=new Room(.48f);
        for(int i=0;i<15;i++){changed.Tick();quiet.Tick();}
        Assert.IsTrue(changed.mind.Resting && quiet.mind.Resting);
        changed.mind.Field[0].Change=1;
        changed.Tick();quiet.Tick();
        Assert.AreEqual(0,changed.mind.Target);
        Assert.IsTrue(quiet.mind.Resting);
        for(int i=0;i<240 && quiet.mind.Target<0;i++) quiet.Tick();
        Assert.AreEqual(0,quiet.mind.Target);
        Assert.Less(quiet.mind.Fatigue,.48f);
        Assert.Zero(quiet.mind.QuestionSamples+changed.mind.QuestionSamples);
    }

    [Test]
    public void ObservationsNeedASeparateGazeReceiptEachTime()
    {
        var r=new Room(0);
        for(int i=0;i<24 && r.mind.Target<0;i++) r.Tick();
        Assert.AreEqual(0,r.mind.Target);
        r.mind.Observe(.5f,.72f,true,false);
        Assert.Zero(r.mind.Knowledge(0));
        r.Read();
        float known=r.mind.Knowledge(0);
        Assert.Greater(known,0);
        r.mind.Observe(.5f,.72f,true,false);
        Assert.AreEqual(known,r.mind.Knowledge(0));
        Assert.AreEqual(1,r.mind.QuestionSamples);
    }

    [Test]
    public void CoverParksTheThreadAndARealViewCanResumeIt()
    {
        var r=new Room(0);
        for(int i=0;i<24 && r.mind.Target<0;i++) r.Tick();
        r.Read();
        Assert.AreEqual(1,r.mind.Questions.UnresolvedCount);
        float known=r.mind.Knowledge(0);
        for(int i=0;i<120;i++)r.Tick(1);
        Assert.IsFalse(r.mind.Receipt(r.now,5));
        Assert.AreEqual(known,r.mind.Knowledge(0));
        Assert.AreEqual(1,r.mind.QuestionSamples);
        Assert.AreEqual(1,r.mind.Questions.UnresolvedCount);
        for(int i=0;i<24 && r.mind.Target<0;i++)r.Tick();
        Assert.Greater(r.mind.ThreadValue,0);
        r.Read();
        Assert.Greater(r.mind.Knowledge(0),known);
    }

    [TestCase(1)]
    [TestCase(10)]
    public void SameCoverTimeNeverCreatesExtraWork(int repeats)
    {
        double t=0;
        var clock=new RoomClock(()=>new DateTime(2026,12,23).AddSeconds(t),()=>t);
        var e=new RoomElapsed();
        for(int n=0;n<7200;n++)
        {
            t+=.25;
            bool hidden=n%(7200/repeats)<3600/repeats;
            var sample=clock.Sample();
            var state=e.Step(sample,hidden ? 1 : 0);
            Assert.AreEqual(!hidden,state.Drawable);
            if(hidden) Assert.IsFalse(state.Observable);
            var repeat=e.Step(sample,hidden ? 1 : 0);
            Assert.Zero(repeat.ActivitySeconds+repeat.QuietRecoverySeconds);
        }
        Assert.AreEqual(900,e.TotalActivitySeconds,1e-6);
        Assert.AreEqual(900,e.TotalOccludedRestSeconds,1e-6);
        e.Step(clock.Suspend(),1);
        t+=1800;
        var wake=e.Step(clock.Resume(),0);
        Assert.IsFalse(wake.Observable);
        Assert.Zero(wake.ActivitySeconds+wake.QuietRecoverySeconds);
    }

    [Test]
    public void PartialAndShortOcclusionsBlockObservation()
    {
        double t=0;
        var clock=new RoomClock(()=>new DateTime(2026,12,23).AddSeconds(t),()=>t);
        var e=new RoomElapsed();
        t+=.25;
        var partial=e.Step(clock.Sample(),.48);
        Assert.IsTrue(partial.Drawable && !partial.Observable);
        clock.SetOccluded(true);
        t+=.2;
        clock.SetOccluded(false);
        t+=.05;
        var blink=e.Step(clock.Sample(),0);
        Assert.IsFalse(blink.Observable);
        Assert.Zero(blink.ActivitySeconds);
    }

    [Test]
    public void PlaceIsARelationshipAndCanDisappear()
    {
        var c=RoomPlaceContext.Default;
        c.SwitchPenalty=0;
        var a=new RoomPlaceCandidate { Id=21, Visible=true, Reachable=true, Clearance=1, Illumination=.55f };
        var b=a;
        b.Id=5;
        b.PastCost=.7f;
        int Win(params RoomPlaceCandidate[] items)=>RoomPlaces.Evaluate(items,c).SelectedId;
        Assert.AreEqual(21,Win(b,a));
        a.Id=5;b.Id=21;
        Assert.AreEqual(5,Win(a,b));
        a.Visible=false;
        Assert.AreEqual(21,Win(a,b));
        b.Reachable=false;
        Assert.AreEqual(-1,Win(a,b));
        a.Visible=true;b.Reachable=true;b.PastCost=0;b.IsCurrentPlace=true;
        Assert.AreEqual(21,Win(a,b));
        Assert.AreEqual(21,Win(b,a));
        b.Id=-1;
        Assert.AreEqual(5,Win(b,a));
    }
}
#endif

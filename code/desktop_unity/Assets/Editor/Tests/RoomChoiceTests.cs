#if UNITY_EDITOR
using System;
using NUnit.Framework;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Autonomy;
using UnityEngine;

public sealed class RoomChoiceTests
{
    [Test]
    public void PracticeIsEarnedByFinishingAndFollowsShapeWithoutASeatOrSlot()
    {
        var history=new RoomBalance(2);
        var trace=new WakingRest();
        var line=CourtyardSet.DecodeInk("0,1000,0,1000,0");
        trace.Learn(7,new Vector2(.4f,.5f),line,1,.5f,.9f,false,true,.1f);
        history.Reinforce(trace,.1f);
        Assert.AreEqual(Vector4.zero,history.Practice);
        for(int i=0;i<36 && trace.Progress<1;i++)
        {
            trace.Step(.25f,true,0,1,0,.5f,1);
            double t=1+i*.25;
            for(int j=0;j<5;j++)
                trace.Witness(t-.16+j*.04,5,Vector2.zero,Vector2.zero,Vector2.zero);
            trace.Attend(t,5,.25f,1,1,true);
        }
        Assert.AreEqual(1f,trace.Progress);
        history.Reinforce(trace,.1f);
        var similar=RoomBalance.Silhouette(CourtyardSet.DecodeInk("80,920,0,990,20"));
        var opposite=RoomBalance.Silhouette(CourtyardSet.DecodeInk("980,10,850,30,1000"));
        Assert.Greater(Vector4.Dot(history.Practice,similar),.6f);
        Assert.Less(Vector4.Dot(history.Practice,opposite),0);
        Assert.Zero(history.Familiarity(0));
        Assert.AreEqual(Vector4.zero,RoomBalance.Silhouette(null));
    }

    [Test]
    public void SharedInkIsOnlyGeometryAndCanBeRecalled()
    {
        foreach (var invalid in new[]{null,"","1,2","1,2,3,4,5,6,7,8,9","3,-1,5","NaN,2,3","0,1,1001","0,1,walk"})
            Assert.IsNull(CourtyardSet.DecodeInk(invalid));
        var ink=CourtyardSet.DecodeInk("0,1000,0");
        var memory=new WakingRest();
        memory.Learn(4,new Vector2(.3f,.4f),ink,1,.5f,.9f,false,true,.1f);
        Assert.AreEqual(3,memory.Count);
        Assert.Greater(memory.At(.5f).y,memory.At(0).y);
        Assert.Less(memory.At(0).x,memory.At(1).x);
    }

    [Test]
    public void SeatedRecallNeedsEarnedDetailAndFollowsFacingInsteadOfOldDeskSide()
    {
        var head=new Vector2(.55f,.45f);
        foreach (int side in new[]{-1,1})
        {
            var memory=new WakingRest();
            for(int i=0;i<40;i++) memory.Step(.25f,true,0,.5f,.4f,.5f,1);
            Assert.False(memory.Active);
            memory.Learn(2,new Vector2(.5f,.4f),new[]{Vector2.zero,Vector2.right},
                side,.43f,.95f,false,true,.1f);
            memory.FrameAt(head,.427f);
            for(int i=0;i<20;i++) memory.Step(.25f,true,.9f,.5f,.4f,.5f,1);
            Assert.False(memory.Active);
            for(int i=0;i<20;i++) memory.Step(.25f,true,0,.5f,.4f,.5f,1);
            Assert.True(memory.Active);
            memory.FrameSeated(head,.427f,70);
            Assert.Less(memory.Project(1).x,head.x);
            memory.FrameSeated(head,.427f,-70);
            Assert.Greater(memory.Project(0).x,head.x);
            Assert.Less(memory.Project(.5f).y,head.y);
            memory.Attend(10,1,.25f,1,.5f,true);
            Assert.AreEqual(0,memory.Progress);
            memory.Yield(true);
            Assert.IsFalse(memory.Active);
            Assert.AreEqual(-1,memory.Source);
        }
    }

    [Test]
    public void QuietHandsKeepTheViewAndYieldToAnotherOwner()
    {
        var rest=new LifeRepose(42);
        var body=new M18Input {Stable=true,Free=true,Height=.41f,Aspect=1.77f,
            Facing=.85f,LeftProgress=.11f,RightProgress=.14f,
            Drives=new CompanionDrives(.15f,.4f,.1f,.35f)};
        M18Plan view=new M18Plan {Look=M18Focus.Horizon,X=.74f,Y=.65f,HoldTravel=true,FollowWithHead=true};
        M18Plan p=view;
        for(int i=0;i<40 && !rest.Composed;i++)
        {
            p=view;
            rest.OfferQuiet(ref p,body,true,.2f,1,.2f,1,1);
        }
        Assert.IsTrue(rest.Composed);
        Assert.Greater(p.Reach,0);
        Assert.AreEqual(-1,p.Side);
        Assert.AreEqual(view.X,p.X);
        Assert.AreEqual(view.Y,p.Y);
        Assert.IsTrue(p.HoldTravel && p.FollowWithHead);
        p=new M18Plan {Focus=M18Focus.Object,Carrying=true,Side=1,Reach=.68f};
        rest.OfferQuiet(ref p,body,true,.3f,1,0,1,1);
        Assert.IsFalse(rest.Composed || rest.Active);
        Assert.AreEqual(.68f,p.Reach);
        Assert.AreEqual(M18Focus.Object,p.Focus);
        body.Revoked=true;
        p=view;
        for(int i=0;i<160;i++)rest.OfferQuiet(ref p,body,true,1,1,0,1,1);
        Assert.Zero(p.Reach);
    }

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
        public M18Plan Tick(float coverage=0,float effort=0,float other=0,bool restingHands=false)
        {
            now+=.25;
            var sample=clock.Sample();
            mind.SampleQuestions(sample.ElapsedSeconds);
            mind.Advance(elapsed.Step(sample,coverage));
            return mind.Decide(new M18Input {Stable=true,Free=true,LeftProgress=effort,RightProgress=other,
                Drives=new CompanionDrives(.5f,.5f,.2f,.25f)},0,0,lift,0,-.8f,2,-.66f,1,restingHands);
        }
        public void Read()
        {
            for(int i=0;i<5;i++)
                mind.Witness(now-.16+.04*i,5,Vector2.right,Vector2.right*11,Vector2.right*13.5f,0);
            Assert.IsTrue(mind.Receipt(now+.01,5));
            mind.Observe(.5f,.72f,true,false);
        }
    }

    [TestCase(false,false)]
    [TestCase(true,false)]
    [TestCase(false,true)]
    [TestCase(true,true)]
    public void FramingDoesNotAuthoriseManipulation(bool motivation,bool body)
    {
        var room=new Room(0);
        var b=room.mind;
        b.Probe=b.FollowResults=true;
        b.ExploreControl=motivation;
        b.FrameDetail=body;
        b.Field[0].Offset=new Vector2(-.21f,0);
        b.Field[0].Visible=false;
        for(int i=0;i<5;i++) room.Tick();
        b.TrackChanges(room.now,true);
        b.Field[0].Visible=true;
        b.TrackChanges(room.now+.1,true);
        b.TrackChanges(room.now+.2,false);
        room.Tick();
        Assert.AreEqual(0,b.Target);
        Assert.False(b.Asking || b.Framing);
        room.Read();
        var plan=room.Tick();
        Assert.AreEqual(motivation,b.Asking);
        Assert.AreEqual(!motivation && body,b.Framing);
        Assert.AreEqual(motivation || body,plan.Reach>0);
        Assert.False(b.Applied(5,1,1,.1f));
        Assert.AreEqual(motivation,b.Applied(5,2,2,.5f));
        Assert.AreEqual(-1,room.lift.Payload);
    }

    [Test]
    public void ANewSurfaceNeedsAnUnbrokenViewToCountAsAChange()
    {
        var room=new Room(.9f);
        for(int i=0;i<6;i++) room.Tick();
        var b=room.mind;
        b.FollowResults=true;
        b.TrackChanges(1,true);
        Assert.Zero(b.Pending(0));
        b.Field[0].Visible=false;
        b.TrackChanges(1.25,true);
        b.Field[0].Visible=true;
        b.TrackChanges(3,true);
        Assert.Zero(b.Pending(0));
        b.Field[0].Visible=false;
        b.TrackChanges(3.25,true);
        b.Field[0].Visible=true;
        b.TrackChanges(3.5,true);
        Assert.Positive(b.Pending(0));
        b.Interrupt(true);
        Assert.Zero(b.Pending(0));
    }

    [TestCase(.34f,true)]
    [TestCase(.93f,false)]
    public void InterruptedObservationWaitsForFreeHandsThenCompetesWithSupport(float load,bool leave)
    {
        var room=new Room(load);
        var b=room.mind;
        b.SeatOccupied=b.FollowResults=true;
        b.SeatSupport=1;
        for(int i=0;i<12;i++) room.Tick();
        b.TrackChanges(room.now,true);
        b.CompareResult(0,1);
        Assert.Zero(b.Pending(0));
        b.Field[0].Change=1;
        b.TrackChanges(room.now,true);
        room.Tick();
        Assert.Zero(b.Notice(0));
        Assert.AreEqual(-1,b.Target);
        b.Field[0].Change=0;
        b.TrackChanges(room.now,false);
        Assert.Greater(b.Notice(0),.9f);
        b.Offered(0);
        Assert.Zero(b.Notice(0));
        Assert.Greater(b.Pending(0),.9f);
        room.Tick();
        Assert.AreEqual(leave,b.Target==0);
        b.TrackChanges(room.now+31,false);
        Assert.Zero(b.Pending(0));
    }

    [Test]
    public void OnlyAStableReadingCanSettleAVisibleDiscrepancy()
    {
        var r=new Room(0);
        var b=r.mind;
        b.FollowResults=true;
        for(int i=0;i<24 && b.Target<0;i++) r.Tick();
        r.Read();
        b.Field[0].Change=1;
        b.TrackChanges(r.now,true);
        Assert.Zero(b.Pending(0));
        b.CompareResult(0,.8f);
        Assert.Greater(b.Pending(0),0);
        b.Observe(.5f,1,true,false);
        Assert.Greater(b.Pending(0),0);
        r.Tick();
        r.Read();
        Assert.Zero(b.Pending(0));
        b.CompareResult(0,.5f);
        b.Field[0].Visible=false;
        b.TrackChanges(r.now,false);
        b.Field[0].Visible=true;
        Assert.Zero(b.Pending(0));
    }

    [Test]
    public void RestingHandsOnlyRecoverWhenTheOtherWristArrives()
    {
        var paired=new Room(.48f);
        var alone=new Room(.48f);
        for(int i=0;i<4;i++){ paired.Tick(); alone.Tick(); }
        for(int i=0;i<28;i++)
        {
            paired.Tick(effort:.44f,other:.34f,restingHands:true);
            alone.Tick(effort:.44f,other:.12f,restingHands:true);
        }
        Assert.Less(paired.mind.Fatigue,.48f);
        Assert.Greater(alone.mind.Fatigue,.48f);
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
    public void SeatedInspectionSurvivesTheFadeButNotWithdrawal()
    {
        var rested = new Room(.34f);
        var tired = new Room(.93f);
        foreach (var room in new[] { rested, tired })
        {
            room.mind.RestAttentionOwnsChanges = true;
            room.mind.SeatOccupied = true;
            room.mind.SeatSupport = 1f;
            for (int i=0; i<12; i++) room.Tick();
            Assert.IsTrue(room.mind.Resting);
            room.mind.Field[0].Change = .92f;
            room.Tick();
            room.mind.Field[0].Change = 0;
        }
        Assert.AreEqual(0, rested.mind.Target);
        Assert.AreEqual(-1, tired.mind.Target);
        for (int i=0; i<12; i++) rested.Tick();
        Assert.AreEqual(0, rested.mind.Target);
        Assert.Zero(rested.mind.QuestionSamples);
        rested.mind.Field[0].Visible = false;
        rested.Tick();
        Assert.AreEqual(-1, rested.mind.Target);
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

    [Test]
    public void RestAttentionOwnsChangesKeepsBodyResting()
    {
        var room=new Room(.48f);
        for(int i=0;i<15;i++) room.Tick();
        Assert.IsTrue(room.mind.Resting);
        room.mind.RestAttentionOwnsChanges=true;
        room.mind.Field[0].Change=1f;
        for(int i=0;i<3;i++) room.Tick();
        Assert.IsTrue(room.mind.Resting);
        Assert.Less(room.mind.Target,0);

        var baseline=new Room(.48f);
        for(int i=0;i<15;i++) baseline.Tick();
        Assert.IsTrue(baseline.mind.Resting);
        baseline.mind.Field[0].Change=1f;
        baseline.Tick();
        Assert.AreEqual(0,baseline.mind.Target);
    }

    [Test]
    public void AttentionUnfinishedTracksRealThreadEvidence()
    {
        var room=new RoomBalance(1);
        Assert.Zero(room.AttentionUnfinished(0));
        room.SampleQuestions(0);
        Assert.IsTrue(room.Questions.Open("surface-0","unfinished",0,"clue-a"));
        float opened=room.AttentionUnfinished(0);
        Assert.Greater(opened,0f);
        Assert.IsTrue(room.Questions.RecordClue("surface-0","clue-b",1d));
        float newClue=room.AttentionUnfinished(0);
        Assert.Greater(newClue,opened+.08f);
        Assert.IsTrue(room.Questions.RecordAttempt("surface-0","look",
            RoomAttemptOutcome.Progressed,2d,.2f));
        float progressed=room.AttentionUnfinished(0);
        Assert.Greater(progressed,newClue+.08f);
        Assert.IsTrue(room.Questions.Cancel("surface-0","done",3d));
        Assert.Zero(room.AttentionUnfinished(0));
    }

    [Test]
    public void P8WristRangeMapsToSupportReadiness()
    {
        Assert.Zero(RoomBalance.RestWristReadiness(-1f));
        Assert.Zero(RoomBalance.RestWristReadiness(.10f));
        Assert.Zero(RoomBalance.RestWristReadiness(.20f));
        Assert.Greater(RoomBalance.RestWristReadiness(.30f),0f);
        Assert.Greater(RoomBalance.RestWristReadiness(.38f),RoomBalance.RestWristReadiness(.30f));
        Assert.AreEqual(1f,RoomBalance.RestWristReadiness(.45f),1e-5f);
        var down=new RestSupportInput { LeftRequest=.75f,RightRequest=.75f,
            LeftWrist=RoomBalance.NormalizeRestWrist(.10f),
            RightWrist=RoomBalance.NormalizeRestWrist(.12f),BodyBurden=.25f };
        Assert.AreEqual(RestSupportChoice.BothDown,RestSupport.EvaluateOnce(down,RestSupportChoice.Both).Choice);
    }
}
#endif

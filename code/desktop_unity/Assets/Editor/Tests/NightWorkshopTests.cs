#if UNITY_EDITOR
using System;
using FuXuanPet.Core.M4;
using NUnit.Framework;

public sealed class NightWorkshopTests
{
    [Test]
    public void ShortCoverBetweenFramesIsNotAnObservation()
    {
        double mono=11;
        var clock=new RoomClock(()=>DateTime.Today.AddSeconds(mono),()=>mono);
        clock.SetOccluded(true);
        mono+=.25;
        clock.SetOccluded(false);
        var reveal=clock.Sample();
        Assert.IsTrue(reveal.OcclusionStarted && reveal.OcclusionEnded);
        Assert.AreEqual(.25, clock.TotalOccludedSeconds,1e-6);
        Assert.Zero(reveal.ActivitySeconds);
        mono+=.25;
        Assert.AreEqual(.25,clock.Sample().ActivitySeconds,1e-6);
    }

    [Test]
    public void RegressedClockCannotSpendTheSameSecondTwice()
    {
        double mono=11.25;
        var wall=new DateTime(2026,12,23,23,59,59);
        var clock=new RoomClock(()=>wall,()=>mono);
        mono--;
        Assert.IsTrue(clock.Sample().MonotonicRegressed);
        mono++;
        Assert.Zero(clock.Sample().ActivitySeconds);
        Assert.Zero(clock.ElapsedSeconds);
        mono++;wall=wall.AddSeconds(1);
        Assert.AreEqual(1,clock.Sample().ActivitySeconds,1e-6);
        mono+=.25;wall=wall.AddHours(-1);
        Assert.Zero(clock.Sample().ActivitySeconds);
        clock.Suspend();mono+=1800;wall=wall.AddSeconds(1800);
        var resume=clock.Resume();
        Assert.AreEqual(1800,resume.SleepSeconds,1e-6);
        Assert.Zero(resume.ActivitySeconds);
    }

    [Test]
    public void SameNightDifferentLoadAndAttention()
    {
        var clock=new DateTime(2026,12,23);
        float dark=(float)RoomClock.DaylightAt(clock);
        float light=(float)RoomClock.DaylightAt(clock.AddHours(12));
        Assert.Less(dark,light);
        float Rest(float load, float focus, float sky) =>
            RoomEnergy.Evaluate(.5f,load,0,focus,sky).RestTendency;
        Assert.Less(Rest(.1f,0,dark),Rest(.8f,0,light));
        Assert.Less(Rest(.8f,1,dark),Rest(.8f,0,dark));
        Assert.Less(Rest(.8f,0,light),Rest(.8f,0,dark));
        Assert.Less(RoomEnergy.Evaluate(.5f,.4f,.8f,.5f,dark).RestTendency, Rest(.4f,.5f,dark));
    }

    [Test]
    public void HalfHourHiddenCannotResolveAnUnfinishedQuestion()
    {
        double seconds=0;
        var start=new DateTime(2026,12,23,17,50,0);
        var clock=new RoomClock(()=>start.AddSeconds(seconds),()=>seconds);
        var threads=new RoomThread();
        Assert.IsTrue(threads.Open("A","obscured",0,"edge",activate:true));
        Assert.IsTrue(threads.Interrupt("distracted",0,"B"));
        Assert.IsTrue(threads.TryResume("A",0,true,out _));
        Assert.IsTrue(threads.RecordAttempt("A","look",RoomAttemptOutcome.NoProgress,0));
        clock.SetOccluded(true);
        threads.SetOccluded(true,0);
        for (int i=0;i<7200;i++)
        {
            seconds+=.25;
            var sample=clock.Sample();
            threads.AdvanceTo(sample.ElapsedSeconds);
            Assert.IsTrue(sample.ActivitySeconds==0);
        }
        threads.SetOccluded(false,clock.ElapsedSeconds);
        Assert.IsTrue(threads.TotalOccludedSeconds==1800);
        Assert.IsTrue(threads.TryGetThread("A",out var state));
        Assert.IsTrue(state.IsUnresolved && state.Progress==0 && state.Reason=="obscured");
        Assert.IsFalse(threads.TryResume("A",seconds,true,out _));
        Assert.IsFalse(threads.RecordClue("A","edge",seconds));
        Assert.IsTrue(threads.RecordClue("A","other angle",seconds));
        Assert.IsTrue(threads.TryResume("A",seconds,true,out _));
        Assert.IsTrue(threads.Cancel("A","withdrawn",seconds));
        Assert.IsFalse(threads.RecordAttempt("A","late",RoomAttemptOutcome.Resolved,seconds));
        Assert.IsFalse(threads.Open("A","stale",seconds,"past",activate:true));
        Assert.IsFalse(threads.TrySelectNextCandidate(seconds,_=>true,out _,out _));
    }

    [Test]
    public void HistoryEvictionAndLateSignalsCannotReviveAQuestion()
    {
        var t=new RoomThread();
        t.Open("A","why",0,activate:true);
        t.RecordAttempt("A","inspect",RoomAttemptOutcome.NoProgress,4);
        Assert.IsFalse(t.RecordClue("A","stale",1));
        Assert.IsFalse(t.TryResume("A",4,true,out _));
        t.Cancel("A","withdrawn",5);
        for (int i=0;i<=RoomThread.DefaultMaxClosedHistory;i++)
        {
            var key="other"+i;
            t.Open(key,"inspect",6+i);
            t.Cancel(key,"withdrawn",6+i);
        }
        Assert.IsFalse(t.Open("A","stale",t.Now,activate:true));
        Assert.IsTrue(t.Reopen("A","explicit",t.Now,activate:true));
    }
}
#endif

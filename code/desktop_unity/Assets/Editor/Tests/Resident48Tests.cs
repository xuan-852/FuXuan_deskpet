using System;
using System.IO;
using System.Linq;
using FuXuanPet.Soul;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class Resident48Tests
{
    static Activity47Input Ready => new Activity47Input { Allowed=true, Stable=true, CanMove=true,
        HandsFree=true, CanCreate=true, Curiosity=.4f, Absorption=.45f };

    [Test]
    public void OtherDisplayCanOnlyGrantAnEmptyLocalStage()
    {
        var input=new M18Input { Free=true, Away=true, CellX=.75f,CueY=.66f,
            Desktop=new DesktopDecisionSample(7,3,ResidentView.DesktopEmpty) { Valid=true,OnGround=true,RightRoom=2 } };
        FxRuntime.PlanFrame Frame(ILifeContinuity c) => new FxRuntime.PlanFrame(default,default,
            input,input,M18Focus.Cue,PersonalActivity.Resolve(input,c),default,default,
            true,true,true,false,0,100,130,0,7);
        Assert.IsFalse(FxActivity48.PrivateFrame(Frame(ContinuityProviders.Original()),out _));
        var independent=ContinuityProviders.Independent();
        var original=Frame(independent);
        Assert.IsTrue(FxActivity48.PrivateFrame(original,out var local));
        Assert.IsTrue(original.Observation.Away);
        Assert.IsFalse(local.Observation.Away || local.Room || local.Workspace.Valid);
        Assert.AreEqual(0,local.Observation.CellX);
        Assert.AreEqual(0,local.Observation.CueY);
        Assert.AreEqual(2,local.Observation.Desktop.RightRoom);
        Assert.AreEqual(M18Focus.None,local.Receipt);
        input.Sense=new M14Sense(true,0,0);
        Assert.IsTrue(FxActivity48.PrivateFrame(Frame(independent),out local));
        Assert.IsFalse(local.Observation.Sense.Flow);
        input.Away=false;
        Assert.IsFalse(FxActivity48.PrivateFrame(Frame(independent),out _));
        input.Away=true;
        input.Sense=default;
        input.Revoked=true;
        Assert.IsFalse(FxActivity48.PrivateFrame(Frame(independent),out _));
    }

    [Test]
    public void PrivateStudioCannotTravelOrAcquireTheUser()
    {
        var d=new FxRuntime.PlanDraft { Travel=2,RoomFacing=70,Approach=1, Acquired=true,
            Plan=new M18Plan { Look=M18Focus.Horizon,Focus=M18Focus.Horizon,Turn=1 } };
        var result=FxActivity48.Stationary(d);
        Assert.IsTrue(result.PersonalDrive && result.Plan.HoldTravel);
        Assert.AreEqual(0,result.Travel);
        Assert.AreEqual(0,result.Approach);
        Assert.IsNull(result.RoomFacing);
        Assert.IsFalse(result.Acquired);
        Assert.AreEqual(M18Focus.None,result.Plan.Focus);
        Assert.AreEqual(0,result.Plan.Turn);
        d.Plan.Look=M18Focus.Viewer;
        Assert.IsFalse(FxActivity48.Stationary(d).PersonalDrive);
        d.Plan.Look=M18Focus.Cue;
        Assert.IsFalse(FxActivity48.Stationary(d).PersonalDrive);
        d.Plan.Look=M18Focus.Hand;
        d.Plan.Focus=M18Focus.Hand;
        d.Plan.Reach=.5f;
        Assert.AreEqual(.5f,FxActivity48.Stationary(d).Plan.Reach);
        d.Plan.Desktop=true;
        Assert.IsFalse(FxActivity48.Stationary(d).PersonalDrive);
    }

    [Test]
    public void BrakeMayOnlySpareVerifiedPrivateHands()
    {
        var d=FxActivity48.Stationary(new FxRuntime.PlanDraft { Plan=new M18Plan {
            Look=M18Focus.Horizon,Focus=M18Focus.Hand,Reach=.7f } });
        Assert.IsTrue(FxActivity48.KeepsHands(d,true,true,true,false));
        Assert.IsFalse(FxActivity48.KeepsHands(d,true,true,true,true));
        Assert.IsFalse(FxActivity48.KeepsHands(d,false,true,true,false));
        Assert.IsFalse(FxActivity48.KeepsHands(d,true,false,true,false));
        Assert.IsFalse(FxActivity48.KeepsHands(d,true,true,false,false));
        d.Travel=.1f;
        Assert.IsFalse(FxActivity48.KeepsHands(d,true,true,true,false));
        d.Travel=0;
        d.Plan.Look=M18Focus.Cue;
        Assert.IsFalse(FxActivity48.KeepsHands(d,true,true,true,false));
    }

    [Test]
    public void RealGraphOwnsOneIdleAndOldConfigurationRemainsAvailable()
    {
        string directory=Path.Combine(Application.streamingAssetsPath,"Profiles");
        foreach (string profile in new[]{"r47pace","r48"})
        {
            var compiled=FxRuntime.Compile(FxProfile.Read(directory,profile),true);
            using var graph=new FxGraph(compiled.Units.Where(u =>
                !u.Output.Name.StartsWith("unity/",StringComparison.Ordinal)),3);
            graph.Run(FxDomain.Startup,null);
            Assert.AreEqual("planner.spaced47",graph.Provider(FxRuntime.Brain));
            Assert.AreEqual(profile=="r48" ? "ink.stars48" : "ink.stars47",
                compiled.Units.Single(u=>u.Id.StartsWith("ink.",StringComparison.Ordinal)).Id);
            Assert.AreEqual(profile=="r48" ? "motion.recovery48" : "motion.recovery",graph.Provider(FxRuntime.MotorRecovery));
        }
    }

    [Test]
    public void ARealInterruptionMayRecoverOnlyTheSameField()
    {
        foreach (bool same in new[]{true,false})
        {
            var self=new Activity47(247,new IActivity47[]{new FxActivity48.Craft(),Activity47Offers.Quiet},true);
            var i=Ready;
            var first=self.Step(i);
            Assert.AreEqual(Activity47Ids.Starlight,first.Id);
            i.Now=.25; i.WorkshopId=first.Ticket;
            self.Step(i,new Activity47Receipt{ Ticket=first.Ticket,Progress=.3f });
            i.Now=.50; i.Allowed=false; i.Flow=true;
            Assert.IsFalse(self.Step(i).Active);
            i.Now=1; i.Flow=false; i.Allowed=true;
            if (!same) i.WorkshopId=0;
            var next=self.Step(i);
            Assert.AreEqual(same,next.Resumed);
            Assert.AreNotEqual(first.Ticket,next.Ticket);
            i.Now=1.25; i.Revoked=true;
            Assert.IsFalse(self.Step(i).Active);
        }
    }

    [Test]
    public void ExistingWorkAndAnOccupiedArmVetoNewExhibits()
    {
        var i=Ready;
        var craft=new FxActivity48.Craft();
        i.Flow=true;
        Assert.IsFalse(craft.Offer(i,default,true).Available);
        i.Flow=false; i.HandsFree=false;
        Assert.IsFalse(craft.Offer(i,default,false).Available);
        Assert.IsFalse(new FxActivity48.Reflecting().Offer(i,default,false).Available);
        i.HandsFree=true; i.CanCreate=false;
        Assert.IsFalse(craft.Offer(i,default,false).Available);
        Assert.IsTrue(new FxActivity48.Reflecting().Offer(i,default,false).Available);
    }

    [Test]
    public void NoTripForAnImpossibleCorridorAnAlreadyFreeStageOrAUserVeto()
    {
        var move=new FxActivity48.MakeSpace();
        Assert.Zero(move.LeftwardMetres(.8f,.65f));
        Assert.Zero(move.LeftwardMetres(4,2));
        Assert.Zero(move.LeftwardMetres(4,float.NaN));
        var i=Ready; i.CanCreate=false; i.WorkshopStep=move.LeftwardMetres(4,1.45f);
        Assert.That(i.WorkshopStep,Is.InRange(.45f,1.47f));
        Assert.IsTrue(move.Offer(i,default,false).Available);
        i.CanMove=false;
        Assert.IsFalse(move.Offer(i,default,false).Available);
        i.CanMove=true; i.Flow=true;
        Assert.IsFalse(move.Offer(i,default,false).Available);
    }
}

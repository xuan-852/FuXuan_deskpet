using System;
using System.IO;
using System.Linq;
using FuXuanPet.Soul;
using NUnit.Framework;
using UnityEngine;

public sealed class Resident48Tests
{
    static Activity47Input Ready => new Activity47Input { Allowed=true, Stable=true, CanMove=true,
        HandsFree=true, CanCreate=true, Curiosity=.4f, Absorption=.45f };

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

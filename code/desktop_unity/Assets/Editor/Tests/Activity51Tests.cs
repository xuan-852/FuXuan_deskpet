using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using NUnit.Framework;
using UnityEngine;
using O = FuXuanPet.Soul.Activity47Offers;

[TestFixture]
public sealed class Activity51Tests
{
    static Activity47Input Open(double now = 0) => new Activity47Input {
        Now = now, Epoch = 3, Stable = true, Allowed = true,
        HandsFree = true, CanCreate = true, CanMove = true
    };

    static Activity47 Mind(params IActivity47[] offers) =>
        new Activity47(22, offers, new Activity47State { Energy = .45f, Interest = .75f },
            spaced: true, continuous: true);

    [TestCase(0)]
    [TestCase(98)]
    public void LostOrReplacedArtworkDiscardsEvenACompletion(long replacement)
    {
        var mind = Mind(O.Starlight);
        var a = mind.Step(Open());
        var i = Open(.25);
        i.WorkshopId = replacement;
        var c = mind.Step(i, new Activity47Receipt {
            Ticket = a.Ticket, Finished = true, Progress = 1, Information = 1
        });
        Assert.IsFalse(c.Active);
        Assert.AreEqual("invalid", mind.LastEnd.Reason);
        Assert.AreEqual(0, mind.LastEnd.Information);
        i.WorkshopId = a.Ticket;
        i.Now = .5;
        Assert.IsFalse(mind.Step(i).Resumed);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void InterruptionRequiresPriorEvidenceAndIssuesANewTicket(bool measured)
    {
        var mind = Mind(O.Rest);
        var a = mind.Step(Open());
        if (measured) mind.Step(Open(.25), new Activity47Receipt { Ticket = a.Ticket, Progress = .4f });
        var off = Open(.5);
        off.Allowed = false;
        var r = ActivityExecution51.Stop(a,true,false);
        r.Finished = r.Failed = true;
        r.Recovery = 1;
        Assert.IsFalse(mind.Step(off,r).Active);
        Assert.AreEqual("interrupted", mind.LastEnd.Reason);
        Assert.AreEqual(0, mind.LastEnd.Recovery);
        var next = mind.Step(Open(.75), new Activity47Receipt { Ticket=a.Ticket, Finished=true, Recovery=1 });
        Assert.IsTrue(next.Started && next.Ticket > a.Ticket);
        Assert.AreEqual(measured, next.Resumed);
        Assert.AreEqual(0, next.Progress);
        Assert.Less(mind.State.Energy, .5f);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RevokeOrChangeOfControlRetiresTheAttempt(bool revoke)
    {
        var mind = Mind(O.Rest);
        var a = mind.Step(Open());
        mind.Step(Open(.25), new Activity47Receipt { Ticket=a.Ticket, Progress=.25f });
        var off = Open(.5);
        if (revoke) off.Revoked = true;
        else off.Epoch++;
        Assert.IsFalse(mind.Step(off,ActivityExecution51.Stop(a,true,false)).Active);
        Assert.AreEqual(revoke ? "revoked" : "epoch", mind.LastEnd.Reason);
        off.Now = 1;
        off.Revoked = false;
        Assert.IsFalse(mind.Step(off).Resumed);
    }

    [Test]
    public void PendingAndWithheldCannotEarnResultsOrTeachFailure()
    {
        var mind = Mind(O.Rest);
        var a = mind.Step(Open());
        var r = new Activity47Receipt { Ticket=a.Ticket, Status=Activity47Status.Pending,
            Recovery=1, Progress=1, Finished=true };
        var c = mind.Step(Open(.25),r);
        Assert.AreEqual(a.Ticket,c.Ticket);
        Assert.AreEqual(0,c.Progress);
        r.Status = Activity47Status.Withheld;
        Assert.IsFalse(mind.Step(Open(.5),r).Active);
        Assert.AreEqual("withheld",mind.LastEnd.Reason);
        Assert.AreEqual(0,mind.LastEnd.Recovery);
        Assert.Less(mind.State.Energy,.5f);
        var fresh = mind.Step(Open(.75));
        Assert.IsTrue(fresh.Started && !fresh.Resumed);
        Assert.IsFalse(mind.Step(Open(1),ActivityExecution51.Stop(fresh,false,true)).Active);
        Assert.AreEqual("failed",mind.LastEnd.Reason);
    }

    [Test]
    public void QuietFlowRequiresClearanceAndYieldsImmediatelyToObservation()
    {
        var mind = Mind(O.Quiet,O.Observe,O.Move,O.Rest,O.Starlight);
        var i = Open();
        i.Flow = true;
        i.Allowed = false;
        Assert.IsFalse(mind.Step(i).Active);
        i.QuietClear51 = true;
        i.Now = .25;
        Assert.AreEqual(O.Quiet.Id,mind.Step(i).Id);
        i.Now = .5;
        i.Target = 12;
        i.Salience = .2f;
        i.CanObserve = true;
        Assert.AreEqual(O.Observe.Id,mind.Step(i).Id);
        i.Now = .75;
        i.Target = 0;
        i.CanObserve = false;
        i.Walking = true;
        Assert.IsFalse(mind.Step(i).Active);
        i.Walking = false;
        var old = new Activity47(22,new[] { O.Quiet },spaced:true);
        Assert.IsFalse(old.Step(i).Active);
    }

    [Test]
    public void StationaryFlowCannotBorrowAHandStepReservationOrClearance()
    {
        var i = Open();
        i.Flow = i.QuietClear51 = true;
        i.Allowed = false;
        var c = Mind(O.Quiet).Step(i);
        var d = new FxRuntime.PlanDraft { Plan = new M18Plan { Motive="quiet", HoldTravel=true } };
        bool Allowed(bool reserve=false, bool clearing=false, int request=0) =>
            ActivityExecution51.QuietInFlow(c,i,d,new R32Workspace.Decision(true,clearing,request),reserve);
        Assert.IsTrue(Allowed());
        Assert.IsFalse(Allowed(reserve:true));
        Assert.IsFalse(Allowed(clearing:true));
        Assert.IsFalse(Allowed(request:64));
        i.QuietClear51 = false;
        Assert.IsFalse(Allowed());
        i.QuietClear51 = true;
        i.Walking = true;
        Assert.IsFalse(Allowed());
        i.Walking = false;
        i.Target = 11;
        Assert.IsFalse(Allowed());
        i.Target = 0;
        Assert.IsTrue(Allowed());
        d.Travel = .5f;
        Assert.IsFalse(Allowed());
        d.Travel = 0;
        d.Plan.Reach = .2f;
        Assert.IsFalse(Allowed());
    }

    [Test]
    public void HandAndAffectRequireThePublishedPoseForThisTicketAndEpoch()
    {
        var p = new M18Plan { Side=1, Focus=M18Focus.Hand, Look=M18Focus.Hand,
            Reach=.8f, Surprise=.5f, Motive="study41" };
        var motion = new FxRuntime.LocomotionPlan(p,false,true);
        p.Reach = .2f;
        var body = new FxRuntime.BodyPlan(motion,new M18Goal(p));
        var execution = new ActivityExecution51(8,3,4,body);
        Assert.IsFalse(execution.Witness(7,3,4,4));
        Assert.IsFalse(execution.Witness(8,2,4,4));
        Assert.IsFalse(execution.Witness(8,3,4,3));
        Assert.AreEqual(0,execution.Presented.Reach);
        Assert.AreEqual(0,execution.Presented.Surprise);
        Assert.AreEqual(M18Focus.None,execution.Presented.Look);
        Assert.IsTrue(execution.Witness(8,3,4,4));
        Assert.AreEqual(.2f,execution.Presented.Reach);
        Assert.IsTrue(execution.CanMeasure(8,3,4,4));
        Assert.IsFalse(execution.Witness(8,3,5,5));
        Assert.IsFalse(execution.CanMeasure(8,3,4,4));
        Assert.AreEqual(0,execution.Presented.Reach);
    }

    [TestCase("planner.spaced47",false)]
    [TestCase("planner.continuous51",true)]
    public void PlannerCanBeReplacedWithoutRequiringAnyOtherNewProvider(string planner,bool continuous)
    {
        string yaml = FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),"r50");
        using var all = FxRuntime.Compile(yaml.Replace("planner.spaced47",planner),true);
        using var graph = new FxGraph(all.Units.Where(u =>
            !u.Output.Name.StartsWith("unity/",StringComparison.Ordinal)),3);
        graph.Run(FxDomain.Startup,null);
        using var resident = new CompanionRuntime(42,graph.Read(FxRuntime.Brain),16,
            graph.Read(FxRuntime.Observer),graph.Read(FxRuntime.ContinuityFactory)());
        resident.EnterSpace(0);
        var sample = new M18Input { Free=true, Stable=true,
            Desktop=new DesktopDecisionSample(1,42,ResidentView.DesktopEmpty) {
                Valid=true, OnGround=true, Stature=1.4f
            }
        };
        var choice = FxRuntime.DecideMachine(graph,sample,resident).ActivityChoice;
        Assert.IsTrue(choice.Authoritative && choice.Active);
        Assert.AreEqual(continuous,choice.Continuous);
        Assert.AreEqual(0,resident.ShadowTicks);
    }
}

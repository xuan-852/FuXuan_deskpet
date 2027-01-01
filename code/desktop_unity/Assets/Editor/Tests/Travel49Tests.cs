#if UNITY_EDITOR
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using NUnit.Framework;
using Frame = FxRuntime.PlanFrame;
using Draft = FxRuntime.PlanDraft;
using Id = FuXuanPet.Soul.Activity47Ids;

public sealed class Travel49Tests
{
    static Frame Sample(double now=1,bool walking=false,bool away=true,bool free=true,
        bool revoked=false,bool cancel=false,bool call=false,bool localWork=false,long epoch=3,bool room=true)
    {
        var input=new M18Input {
            Free=free, Away=away, Revoked=revoked, Cancel=cancel, Walking=walking, Stable=!walking,
            Height=.20f, Aspect=1.6f, ActorX=.9f, ActorY=.8f, CueY=.7f, CellX=.4f,
            Sense=new M14Sense(true,0,0,call),
            Desktop=new DesktopDecisionSample(now,epoch,ResidentView.DesktopEmpty) {
                Valid=true, OnGround=true, LeftRoom=5.5f, RightRoom=.45f, Operation=walking?"walk":"hold"
            }
        };
        var work=localWork ? new R32Workspace.Sample(.9f,.8f,0,2,0,true,.9f,.8f) : default;
        return new Frame(default,default,input,input,M18Focus.Cue,
            PersonalActivity.Resolve(input,new FxActivity49()),work,new DesktopStageSpace(1600,0,1,80,true),
            false,room,!walking,false,0,190,260,0,now);
    }

    static Activity47Choice Grant(string id=Id.Move) => new Activity47Choice {
        Id=id,Active=true,Authoritative=true,Ticket=9,Started=true
    };

    [Test]
    public void SpaceContinuityIsPerResidentAndKeepsTheIndependentFilter()
    {
        using var graph=new FxGraph(new[]{FxActivity49.Install()});
        graph.Run(FxDomain.Startup,null);
        var create=graph.Read(FxRuntime.ContinuityFactory);
        Assert.AreEqual("continuity.space49",graph.Provider(FxRuntime.ContinuityFactory));
        Assert.IsInstanceOf<FxActivity49>(create());
        Assert.AreNotSame(create(),create());
        Assert.IsFalse(ContinuityProviders.Independent() is FxActivity49);
        var f=Sample();
        Assert.IsTrue(FxActivity49.PrivateFrame(f,default,default,out var clean));
        Assert.IsTrue(f.Observation.Away && f.Observation.Sense.Flow);
        Assert.IsFalse(clean.Observation.Away || clean.Observation.Sense.Flow || clean.Workspace.Valid);
        Assert.Zero(clean.Observation.CellX);
        Assert.Zero(clean.Observation.CueY);
        Assert.AreEqual(M18Focus.None,clean.Receipt);
    }

    [Test]
    public void FreeExhibitionSideBeatsRelocationAndTheSameMoveCanStillWinWhenCramped()
    {
        var offers=new IActivity47[]{new FxActivity48.Craft(),new FxActivity48.MakeSpace(),Activity47Offers.Quiet};
        var i=new Activity47Input { Now=1,Stable=true,Allowed=true,HandsFree=true,CanMove=true,
            CanCreate=true, SpaceNeed=FxActivity49.SpaceNeed(1,true),Curiosity=.4f };
        Assert.AreEqual(Id.Starlight,new Activity47(247,offers,true).Step(i).Id);
        i.CanCreate=false;
        i.SpaceNeed=FxActivity49.SpaceNeed(1,false);
        Assert.AreEqual(Id.Move,new Activity47(247,offers,true).Step(i).Id);
    }

    [Test]
    public void OwnedTripKeepsOnlyTheSanitizedStageAndBrakesOnReturn()
    {
        var f=Sample();
        var g=Grant();
        Assert.IsTrue(FxActivity49.PrivateFrame(f,default,g,out var local));
        var skill=new Skill47();
        var start=skill.Step(g,local.Observation,5.5f,.45f,true);
        var d=FxActivity49.PrivateDraft(new Draft { Plan=start.Plan, Travel=start.Travel },g,true);
        Assert.Less(d.Travel,0);
        Assert.IsTrue(FxActivity49.CanTravel(f,d,g,false));
        var drive=new M14Initiative(37);
        Assert.IsTrue(drive.Approach(d.Travel*f.Height/f.Ppm,0,true));
        var trip=new FxActivity49.Trip(g,3,1);
        g.Started=false;
        var moving=Sample(1.25,true);
        Assert.IsFalse(FxActivity48.PrivateFrame(moving,out _));
        Assert.IsFalse(FxActivity49.PrivateFrame(moving,default,g,out _));
        Assert.IsTrue(FxActivity49.PrivateFrame(moving,trip,g,out local));
        Assert.IsTrue(local.Observation.Walking);
        var step=skill.Step(g,local.Observation,5.4f,.55f,false);
        Assert.Zero(step.Travel);
        Assert.Greater(step.Receipt.Progress,0);
        d=FxActivity49.PrivateDraft(new Draft { Plan=step.Plan },g,true);
        Assert.IsTrue(FxActivity49.CanTravel(moving,d,g,trip.Owns(g,moving)));
        drive.Tick(local.Observation.Sense,0,0,false,false,true);
        Assert.IsTrue(drive.Walking && drive.ForPurpose);
        var back=Sample(1.5,true,away:false);
        drive.Tick(default,0,0,false,false,true,brakeTravel:!trip.Owns(g,back));
        Assert.IsFalse(drive.Walking);
        Assert.AreEqual("stop",drive.Command);
    }

    [Test]
    public void PermissionCannotFollowATicketEpochWorkspaceOrControlChange()
    {
        var g=Grant();
        var trip=new FxActivity49.Trip(g,3,1);
        foreach (var f in new[] { Sample(1.25,true,away:false), Sample(1.25,true,free:false),
            Sample(1.25,true,revoked:true),Sample(1.25,true,cancel:true),Sample(1.25,true,call:true),
            Sample(1.25,true,localWork:true),Sample(1.25,true,epoch:4),Sample(1.25,true,room:false),
            Sample(2,true) })
            Assert.IsFalse(trip.Owns(g,f));
        g.Ticket++;
        Assert.IsFalse(trip.Owns(g,Sample(1.25,true)));
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void OnlyTheExistingArtworkCanOfferAnObservationStep(int side)
    {
        var g=Grant(Id.Starlight);
        g.Started=false;
        var draft=new Draft { Approach=side*.4f,RoomFacing=side*65f,Travel=1,Acquired=true,
            Plan=new M18Plan { Motive="study41", Look=M18Focus.Horizon, Focus=M18Focus.Horizon } };
        var settling=FxActivity49.PrivateDraft(draft,g,false);
        Assert.IsTrue(FxActivity48.KeepsHands(settling,true,true,true,false));
        Assert.AreEqual(M18Focus.Horizon,settling.Plan.Look);
        Assert.IsFalse(settling.RoomFacing.HasValue);
        Assert.IsFalse(FxActivity49.CanTravel(Sample(),settling,g,false));
        var d=FxActivity49.PrivateDraft(draft,g,true);
        Assert.AreEqual(draft.Approach,d.Approach);
        Assert.AreEqual(draft.RoomFacing,d.RoomFacing);
        Assert.Zero(d.Travel);
        Assert.IsFalse(d.Acquired);
        Assert.IsTrue(FxActivity49.CanTravel(Sample(),d,g,false));
        Assert.IsFalse(FxActivity49.CanTravel(Sample(localWork:true),d,g,false));
        draft.Plan.Look=M18Focus.Viewer;
        Assert.IsFalse(FxActivity49.PrivateDraft(draft,g,true).PersonalDrive);
        draft.Plan.Look=M18Focus.Horizon;
        draft.Plan.Desktop=true;
        Assert.IsFalse(FxActivity49.PrivateDraft(draft,g,true).PersonalDrive);
        draft.Plan.Desktop=false;
        draft.Plan.Focus=M18Focus.Hand;
        draft.Plan.Reach=.4f;
        Assert.Zero(FxActivity49.PrivateDraft(draft,g,true).Approach);
    }
}
#endif

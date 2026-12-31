using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using NUnit.Framework;
using UnityEngine;

public sealed class ActivityGraph47Tests
{
    [Test]
    public void WalkingCanKeepAnOpenExhibitOnlyWithTheExistingLeaseAndFreeWorkspace()
    {
        Assert.IsTrue(Studio47Light.KeepsField(true,true,false,true));
        Assert.IsFalse(Studio47Light.KeepsField(false,true,false,true));
        Assert.IsFalse(Studio47Light.KeepsField(true,true,false,false));
        Assert.IsFalse(Studio47Light.KeepsField(true,false,false,true));
        Assert.IsFalse(Studio47Light.KeepsField(true,true,true,true));
    }

    [Test]
    public void AnExhibitCanConcludeFromDistinctObservationsWithoutChasingEveryPoint()
    {
        Assert.IsFalse(Studio47Light.Surveyed(0,10,0,1));
        Assert.IsFalse(Studio47Light.Surveyed(5,10,1,0));
        Assert.IsTrue(Studio47Light.Surveyed(8,10,.4f,.1f));
        Assert.IsFalse(Studio47Light.Surveyed(8,10,1,0));
    }

    [Test]
    public void BusyHandsCannotStartRest()
    {
        var offer=Activity47Offers.Rest.Offer(new Activity47Input { Stable=true },default,false);
        Assert.IsFalse(offer.Available);
    }

    [Test]
    public void AProfileStanceBlocksCloseFaceGesturesButDoesNotFreezeTheRestOfTheResident()
    {
        var i = new Activity47Input { Stable=true, HandsFree=true, CanCreate=true, PostureBlocked=true };
        var s = new Activity47State { Stiffness=.8f, Sleepiness=.8f };
        Assert.IsFalse(Activity47Offers.Stretch.Offer(i,s,false).Available);
        Assert.IsFalse(Activity47Offers.Cover.Offer(i,s,false).Available);
        Assert.IsFalse(Activity47Offers.Support.Offer(i,s,false).Available);
        Assert.IsTrue(Activity47Offers.Rest.Offer(i,s,false).Available);
        Assert.IsTrue(Activity47Offers.Starlight.Offer(i,s,false).Available);
    }

    static string Read(string name) => FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),name);

    static FxGraph Build(string yaml, params FxUnit[] extra)
    {
        void Register(FxCatalog c) { foreach (var unit in extra) c.Register(unit); }
        FxRuntime.RegisterComponents += Register;
        try
        {
            var compiled = FxRuntime.Compile(yaml,true);
            var graph = new FxGraph(compiled.Units.Where(u =>
                !u.Output.Name.StartsWith("unity/",StringComparison.Ordinal)),3);
            graph.Run(FxDomain.Startup,null);
            return graph;
        }
        finally { FxRuntime.RegisterComponents -= Register; }
    }

    static CompanionRuntime Bind(FxGraph graph)
    {
        var resident = new CompanionRuntime(171,graph.Read(FxRuntime.Brain),16,
            graph.Read(FxRuntime.Observer),graph.Read(FxRuntime.ContinuityFactory)());
        resident.EnterSpace(0);
        return resident;
    }

    static M18Input Sample(int at, bool revoked = false) => new M18Input {
        Free=true, Stable=true, Revoked=revoked,
        Desktop=new DesktopDecisionSample(at,42,ResidentView.DesktopEmpty) {
            Valid=true, OnGround=true, GazeX=.2f, Stature=1.4f
        }
    };

    [TestCase("r47",true)]
    [TestCase("r47pace",true)]
    [TestCase("r47silent",false)]
    [TestCase("r47nostars",true)]
    public void OneRealOwnerAcrossTheEntireConfiguration(string name,bool active)
    {
        using var graph = Build(Read(name));
        using var resident = Bind(graph);
        for (int t=1;t<=12;t++)
        {
            var choice=FxRuntime.DecideMachine(graph,Sample(t),resident).ActivityChoice;
            Assert.IsTrue(choice.Authoritative);
            Assert.AreEqual(active,choice.Active);
        }
        Assert.AreEqual(0,resident.M18Ticks);
        Assert.AreEqual(0,resident.ShadowTicks);
        Assert.IsFalse(FxRuntime.DecideMachine(graph,Sample(13,true),resident).ActivityChoice.Active);
    }

    sealed class Example : IActivity47
    {
        public string Id => "example";
        public Activity47Offer Offer(Activity47Input input,Activity47State state,bool continuing)
            => new Activity47Offer { Available=true, Appeal=1 };
    }

    [Test]
    public void AddOneComponentAndSelectItInYaml()
    {
        var extra=FxActivity47.Ability("example.new47",new Example(),() => throw new Exception("No body in Think"));
        using var graph=Build(Read("r47").Replace("ability.quiet47","example.new47"),extra);
        using var resident=Bind(graph);
        Assert.AreEqual("example",FxRuntime.DecideMachine(graph,Sample(1),resident).ActivityChoice.Id);
    }

    [TestCase("planner.soul47","planner.soul47\n  - planner.m18")]
    [TestCase("observer.none","observer.soul")]
    [TestCase("ink.stars47","")]
    [TestCase("plan.activity47","plan.activity47\n  - plan.attention")]
    public void InvalidOwnershipOrMissingDependenciesFailBeforeBoot(string before,string after)
    {
        string next=Read("r47").Replace(before,after);
        Assert.Catch(() => FxRuntime.Compile(next,true));
    }

    [Test]
    public void FanInBindsOnlyTheSelectedOutputsInStableOrder()
    {
        var p = new FxPort<int[]>("out");
        var collect=FxUnit.Collect<int>("test.collect",FxDomain.Startup,"pick/",p);
        FxUnit Source(string name,int n) => FxUnit.Provide("test."+name,FxDomain.Startup,
            new FxPort<int>("pick/"+name),_=>n);
        var a=Source("a",7);
        var z=Source("z",5);
        int[] Sample(params FxUnit[] units)
        {
            using var graph=new FxGraph(units,3);
            graph.Run(FxDomain.Startup,null);
            return graph.Read(p);
        }
        CollectionAssert.AreEqual(new[]{7,5},Sample(collect,z,a));
        CollectionAssert.AreEqual(new[]{5},Sample(z,collect));
        CollectionAssert.AreEqual(Array.Empty<int>(),Sample(collect));
    }
}

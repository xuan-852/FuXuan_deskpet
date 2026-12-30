using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class R35ExecutorTests
{
    static string Daily() => FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),"daily");
    static readonly FxPort<int> position = new FxPort<int>("position");
    static readonly FxPort<int> speed = new FxPort<int>("speed");
    static readonly FxPort<int> limit = new FxPort<int>("limit",true);
    static readonly FxPort<int> destination = new FxPort<int>("destination");

    [TestCase(false,8)]
    [TestCase(true,4)]
    public void OneUpdatePublishesTwoValuesToAConsumerWithAnOptionalInput(bool capped,int expected)
    {
        int sample = 0;
        var nodes = new List<FxUnit> {
            FxUnit.Provide("trajectory",FxDomain.Think,destination,x =>
                Math.Min(x.Read(position)+x.Read(speed), x.TryRead(limit,out int n) ? n : int.MaxValue),
                new FxPort<int>("position"),speed,limit),
            FxUnit.Define("sensor",FxDomain.Think,Array.Empty<FxPort>(),new FxPort[]{position,speed},
                (x,o) => { ++sample; o.Write(position,5); o.Write(speed,3); })
        };
        if (capped) nodes.Add(FxUnit.Provide("cap",FxDomain.Think,new FxPort<int>("limit"),x => 4));
        using var g = new FxGraph(nodes,3);
        g.Run(FxDomain.Think,null);
        Assert.AreEqual(expected,g.Read(destination));
        Assert.AreEqual(1,sample);
        Assert.AreEqual(1,g.Reads(speed));
        Assert.AreEqual(1,g.Reads(position));
        Assert.AreEqual("sensor",g.Provider(speed));
    }

    [Test]
    public void APartialUpdateCannotPublishAnyOfItsOutputs()
    {
        int count = 0;
        using var g = new FxGraph(new[]{FxUnit.Define("sensor",FxDomain.Think,Array.Empty<FxPort>(),
            new FxPort[]{position,speed}, (x,o) =>
            {
                o.Write(position,++count);
                if (count != 2) o.Write(speed,3);
            })},3);
        g.Run(FxDomain.Think,null);
        Assert.Throws<InvalidOperationException>(()=>g.Run(FxDomain.Think,null));
        Assert.Throws<InvalidOperationException>(()=>g.Read(position));
        Assert.Throws<InvalidOperationException>(()=>g.Read(speed));
        g.Run(FxDomain.Think,null);
        Assert.AreEqual(3,g.Read(position));
        Assert.AreEqual(2,g.Count("sensor"));
    }

    [Test]
    public void OptionalDoesNotRelaxTypeOrCycleChecks()
    {
        var a = FxUnit.Provide("consumer",FxDomain.Think,position,x=>0,limit);
        var b = FxUnit.Provide("mismatch",FxDomain.Think,new FxPort<string>("limit"),x=>"bad");
        var c = FxUnit.Provide("loop",FxDomain.Think,new FxPort<int>("limit"),x=>0,position);
        Assert.Throws<InvalidOperationException>(()=>new FxGraph(new[]{a,b},3));
        Assert.Throws<InvalidOperationException>(()=>new FxGraph(new[]{a,c},3));
    }

    [Test]
    public void ExportsCannotReadAnUndeclaredHostSample()
    {
        var hidden = FxUnit.Provide("bypass",FxDomain.Think,position,x=>x.Source<int>());
        using var g = new FxGraph(new[]{hidden},3);
        Assert.Throws<InvalidOperationException>(()=>g.Run(FxDomain.Think,42));
    }

    [Test]
    public void RetiredWritersCannotChangeACompletedTickAndShutdownIsReversed()
    {
        FxOutputs writer = null;
        var result = new List<int>();
        var a = FxUnit.Define("a",FxDomain.Think,Array.Empty<FxPort>(),new FxPort[]{speed},
            (i,o)=>{writer=o; o.Write(speed,7);},()=>result.Add(1));
        var b = FxUnit.Define("b",FxDomain.Think,new FxPort[]{speed},new FxPort[]{destination},
            (i,o)=>o.Write(destination,i.Read(speed)),()=>result.Add(2));
        var g = new FxGraph(new[]{b,a},3);
        g.Run(FxDomain.Think,null);
        Assert.Throws<InvalidOperationException>(()=>writer.Write(speed,9));
        g.Dispose();
        g.Dispose();
        CollectionAssert.AreEqual(new[]{2,1},result);
        Assert.Throws<ObjectDisposedException>(()=>g.Run(FxDomain.Think,null));
    }

    [Test]
    public void AStartupBooleanCannotMasqueradeAsMotorSubmission()
    {
        Action<FxCatalog> add = cat => cat.Register(FxUnit.Provide("stale.sent",FxDomain.Startup,
            new FxPort<bool>("body/submitted"),x=>true));
        FxRuntime.RegisterComponents += add;
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                FxRuntime.Compile(Daily().Replace("body.submit","stale.sent"),true));
        }
        finally { FxRuntime.RegisterComponents -= add; }
    }

    [Test]
    public void ADiscoveredServiceReceivesTwoDifferentOutcomesWithoutCoalescing()
    {
        using var g = FxRuntime.Compile(Daily(),true);
        g.Run(FxDomain.ServiceResult,new FxRuntime.ServiceReceipt("chat","first",1));
        Assert.AreEqual("first",g.Read(FxRuntime.ServiceEvent));
        g.Run(FxDomain.ServiceResult,new FxRuntime.ServiceReceipt("chat","second",2));
        Assert.AreEqual("second",g.Read(FxRuntime.ServiceEvent));
        Assert.AreEqual(2,g.Read(FxRuntime.ServiceFeed).Sequence);
    }

    [TestCase("daily")]
    [TestCase("hybrid")]
    [TestCase("soul")]
    [TestCase("matching")]
    public void SuppliedStrategiesReadTheActualMeasurementsOfThisResident(string profile)
    {
        string src=FxProfile.Read(Path.Combine(Application.streamingAssetsPath,"Profiles"),profile);
        using var full=FxRuntime.Compile(src,true);
        using var g = new FxGraph(full.Units.Where(u => !u.Output.Name.StartsWith("unity/",StringComparison.Ordinal)),3);
        g.Run(FxDomain.Startup,null);
        var resident = new CompanionRuntime(100,g.Read(FxRuntime.Brain),-1,g.Read(FxRuntime.Observer),g.Read(FxRuntime.ContinuityFactory)());
        resident.EnterSpace(0);
        var sample = new M18Input { ActorX=.4f,Stable=true, LeftProgress=.53f, Speed=.12f,
            Desktop=new DesktopDecisionSample(.25,3,ResidentView.DesktopEmpty) { GazeX=.63f, Declined=true } };
        FxRuntime.DecideMachine(g,sample,resident);
        var body=g.Read(FxRuntime.MeasuredBody);
        Assert.IsTrue(body.Stable && body.Declined);
        Assert.AreEqual(.53f,body.Left);
        Assert.AreEqual(.63f,g.Read(FxRuntime.World).Desktop.GazeX);
        Assert.AreEqual(1,g.Count("resident.decide"));
        Assert.Throws<InvalidOperationException>(() => FxRuntime.DecideMachine(g,sample,resident));
    }

    [Test]
    public void CannotReadHostPortsOrRunAnotherClockFromAnUpdate()
    {
        FxGraph g = null;
        bool attemptRead = true;
        var first = FxUnit.Provide("producer",FxDomain.Think,speed,x=>3);
        var next = FxUnit.Provide("violator",FxDomain.Think,destination,x =>
        {
            if (attemptRead) return g.Read(speed);
            g.Run(FxDomain.Present,null);
            return 0;
        });
        using (g=new FxGraph(new[]{first,next},3))
        {
            Assert.Throws<InvalidOperationException>(()=>g.Run(FxDomain.Think,null));
            attemptRead=false;
            Assert.Throws<InvalidOperationException>(()=>g.Run(FxDomain.Think,null));
            Assert.IsFalse(g.Ready("violator"));
        }
    }

    [Test]
    public void AReplacementSubgraphCanAddItsOwnStateWithoutEditingTheCatalog()
    {
        var extra = new FxPort<float>("study/output");
        Action<FxCatalog> register = c =>
        {
            c.Register("study.counter",() =>
            {
                int calls=0;
                return FxUnit.Provide("study.counter",FxDomain.Think,extra,
                    i=>i.Read(FxRuntime.World).ActorX + ++calls,FxRuntime.World);
            });
            c.Register("study.planner",() => FxUnit.Provide("study.planner",FxDomain.Think,FxRuntime.PlanOutput,
                i=>new M18Plan {X=i.Read(extra)},extra));
        };
        FxRuntime.RegisterComponents += register;
        try
        {
            var profile = Daily().Replace("resident.decide","study.planner\n  - study.counter");
            for(int pass=0;pass<2;pass++)
            {
                using var g=FxRuntime.Compile(profile,true);
                var r = new CompanionRuntime(0);
                r.EnterSpace(0);
                var input = new M18Input { ActorX=.25f,Desktop=new DesktopDecisionSample(1,1,ResidentView.DesktopEmpty) };
                Assert.AreEqual(1.25f,FxRuntime.DecideMachine(g,input,r).X);
                input.Desktop=new DesktopDecisionSample(2,1,ResidentView.DesktopEmpty);
                Assert.AreEqual(2.25f,FxRuntime.DecideMachine(g,input,r).X);
                Assert.AreEqual("study.planner",g.Provider(FxRuntime.PlanOutput));
                Assert.AreEqual(0,r.ShadowTicks);
            }
        }
        finally { FxRuntime.RegisterComponents -= register; }
    }
}

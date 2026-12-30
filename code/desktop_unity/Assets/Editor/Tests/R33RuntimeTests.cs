using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

public sealed class R33RuntimeTests
{
    static string Load(string name) => File.ReadAllText(Path.Combine(
        Application.streamingAssetsPath,"Profiles",name+".json"));
    readonly FxPort<int> x = new FxPort<int>("x");
    readonly FxPort<int> y = new FxPort<int>("y");
    readonly FxPort<int> z = new FxPort<int>("z");

    [Test]
    public void OneSourceMultipleReadersAndDependencyOrder()
    {
        int calls = 0;
        var graph = new FxGraph(new [] {
            FxUnit.Provide("sum",FxDomain.Think,z,c => c.Read(x)+c.Read(y),x,y),
            FxUnit.Provide("double",FxDomain.Think,y,c => 2*c.Read(x),x),
            FxUnit.Provide("source",FxDomain.Think,x,c => { calls++; return c.Source<int>(); })
        });
        CollectionAssert.AreEqual(new[]{"source","double","sum"},graph.Units.Select(u => u.Id));
        graph.Run(FxDomain.Think,2);
        Assert.AreEqual(6,graph.Read(z));
        graph.Run(FxDomain.Think,3);
        Assert.AreEqual(9,graph.Read(z));
        Assert.AreEqual(2,calls);
    }

    [Test]
    public void BadWiringFailsBeforeAnySideEffects()
    {
        int calls = 0;
        var a = FxUnit.Provide("a",FxDomain.Think,x,c => ++calls);
        var b = FxUnit.Provide("b",FxDomain.Think,y,c => c.Read(x),x);
        var dup = FxUnit.Provide("dup",FxDomain.Think,x,c => 1);
        var loop = FxUnit.Provide("loop",FxDomain.Think,x,c => c.Read(y),y);
        var bad = FxUnit.Provide("bad",FxDomain.Think,y,c => 2,new FxPort<float>("x"));
        var late = FxUnit.Provide("late",FxDomain.Present,y,c => c.Read(x),x);
        foreach (var invalid in new [] { new[]{a,a},new[]{b},new[]{a,dup},new[]{b,loop},new[]{a,bad},new[]{a,late} })
            Assert.Throws<InvalidOperationException>(() => new FxGraph(invalid));
        Assert.Zero(calls);
    }

    [Test]
    public void NoStaleOutputAfterFailureAndNextTickRecovers()
    {
        var g = new FxGraph(new[] {
            FxUnit.Provide("a",FxDomain.Think,x,c => c.Source<int>()),
            FxUnit.Provide("b",FxDomain.Think,y,c => c.Read(x),x)
        });
        g.Run(FxDomain.Think,3);
        Assert.Throws<InvalidOperationException>(() => g.Run(FxDomain.Think,"bad"));
        Assert.IsTrue(g.Failed("a"));
        Assert.Throws<InvalidOperationException>(() => g.Read(y));
        g.Run(FxDomain.Think,4);
        Assert.AreEqual(4,g.Read(y));
        Assert.IsFalse(g.Failed("a"));
    }

    [Test]
    public void MountOnceAcrossTicksAndRejectUndeclaredReads()
    {
        var g = new FxGraph(new[] {
            FxUnit.Provide("config",FxDomain.Startup,x,c => c.Source<int>()),
            FxUnit.Provide("bound",FxDomain.Think,y,c => c.Read(x),x),
            FxUnit.Provide("hidden",FxDomain.Command,z,c => c.Read(x))
        });
        g.Run(FxDomain.Startup,4);
        g.Run(FxDomain.Startup,6);
        g.Run(FxDomain.Think,null);
        Assert.AreEqual(4,g.Read(y));
        Assert.AreEqual(1,g.Count("config"));
        Assert.Throws<InvalidOperationException>(() => g.Run(FxDomain.Command,null));
    }

    [TestCase("daily","planner.m18","motion.m17")]
    [TestCase("soul","planner.soul","motion.m17")]
    [TestCase("hybrid","planner.soul-m18","motion.m17")]
    [TestCase("matching","planner.m18","motion.m4")]
    public void ProfilesSelectProvidersAndKeepSharedServices(string file,string expected,string motor)
    {
        var g = FxRuntime.Compile(Load(file),true);
        Assert.AreEqual(expected,g.Provider(FxRuntime.Brain));
        Assert.AreEqual(motor,g.Provider(FxRuntime.Worker));
        CollectionAssert.IsSubsetOf(new[]{"sense.desktop","world.local","workspace.verify",
            "control.goal","body.commit","TaskTrajectoryManager","ChatManager","ToolCallInvoker"},
            g.Units.Select(u=>u.Id).ToArray());
        Assert.IsFalse(g.Units.Any(u=>g.Count(u.Id)!=0));
    }

    [Test]
    public void OnlyRegisteredCodeAndRequiredCapabilitiesCanLoad()
    {
        var o = JObject.Parse(Load("daily"));
        var ids = (JArray)o["components"];
        ids.Add("arbitrary.unknown");
        Assert.Throws<InvalidDataException>(() => FxRuntime.Compile(o.ToString(),true));
        ids.Last.Remove();
        ids.Add("planner.soul");
        Assert.Throws<InvalidOperationException>(() => FxRuntime.Compile(o.ToString(),true));
        ids.Last.Remove();
        ids.Single(t => (string)t == "TaskTrajectoryManager").Remove();
        Assert.Throws<InvalidOperationException>(() => FxRuntime.Compile(o.ToString(),true));
        Assert.Throws<InvalidDataException>(() => FxRuntime.Compile(Load("daily"),false));
        Assert.Throws<InvalidOperationException>(() => FxRuntime.Compile(Load("standard"),true));
    }

    [Test]
    public void PluginReplacementLeavesRestOfGraphUntouched()
    {
        Action<FxCatalog> register = catalog => catalog.Register(FxUnit.Provide("test.planner",
            FxDomain.Think,FxRuntime.PlanOutput,ctx => new M18Plan { X=ctx.Read(FxRuntime.World).ActorX },
            FxRuntime.World));
        FxRuntime.RegisterComponents += register;
        try
        {
            var g = FxRuntime.Compile(Load("daily").Replace("resident.decide","test.planner"),true);
            Assert.AreEqual("test.planner",g.Provider(FxRuntime.PlanOutput));
            var input = new M18Input { ActorX=.25f };
            var result = FxRuntime.Evaluate(g,input,unused => throw new Exception("unexpected legacy decision"));
            Assert.AreEqual(.25f,result.X);
            Assert.AreEqual(1,g.Count("test.planner"));
            Assert.AreEqual("sense.desktop",g.Provider(FxRuntime.Sense));
        }
        finally { FxRuntime.RegisterComponents -= register; }
    }

    [Test]
    public void ReviewDoesNotMountToolsOrChat()
    {
        var g = FxRuntime.Compile(Load("palm"),false,true);
        Assert.Throws<InvalidOperationException>(() => FxRuntime.Compile(Load("standard"),false,true));
        Assert.IsTrue(g.Contains("PetMemory"));
        Assert.IsFalse(g.Contains("ToolCallInvoker") || g.Contains("ChatManager"));
    }

    [Test]
    public void RejectTraversalAndDuplicateSwitches()
    {
        Assert.IsTrue(R32Daily.Requested(true,new[]{"-fx-profile","daily"}));
        Assert.IsFalse(R32Daily.Requested(false,new[]{"-fx-profile","daily"}));
        Assert.IsFalse(R32Daily.Requested(true,new[]{"-fx-profile","soul","-r32legacy"}));
        Assert.AreEqual("daily",FxRuntime.Resolve(Array.Empty<string>(),true));
        Assert.AreEqual("soul",FxRuntime.Resolve(new[]{"-fx-profile","soul"},true));
        foreach (var bad in new[]{new[]{"-fx-profile"},new[]{"-fx-profile","../daily"},
                 new[]{"-fx-profile","a","-fx-profile","b"}})
            Assert.Throws<InvalidDataException>(()=>FxRuntime.Resolve(bad,true));
    }
}

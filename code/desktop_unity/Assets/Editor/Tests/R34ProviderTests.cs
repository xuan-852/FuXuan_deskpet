using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

public sealed class R34ProviderTests
{
    static string Profile(string id = "daily") => File.ReadAllText(Path.Combine(
        Application.streamingAssetsPath,"Profiles",id+".json"));

    // Use the exact compiled providers. Do not start Unity's tray, tools or
    // user services to test the pure resident contracts.
    static FxGraph Mount(string json)
    {
        var full = FxRuntime.Compile(json,true);
        var g = new FxGraph(full.Units.Where(u => !u.Output.Name.StartsWith("unity/",StringComparison.Ordinal)));
        g.Run(FxDomain.Startup,null);
        return g;
    }

    [Test]
    public void TemplatesSelectRealInstancesAndIsolateResidentState()
    {
        var old = Mount(Profile());
        var next = Mount(Profile("independent"));
        Assert.AreEqual(typeof(LifeContinuity),old.Read(FxRuntime.ContinuityFactory)().GetType());
        Assert.AreEqual(typeof(IndependentContinuity),next.Read(FxRuntime.ContinuityFactory)().GetType());
        var create = next.Read(FxRuntime.SensorFactory);
        using var a = create();
        using var b = create();
        Assert.AreNotSame(a,b);
        a.RevokeObservation();
        Assert.AreEqual("revoked",a.Status);
        Assert.AreEqual("ready",b.Status);
        Assert.AreNotSame(next.Read(FxRuntime.ContinuityFactory)(),next.Read(FxRuntime.ContinuityFactory)());
        Assert.AreNotSame(next.Read(FxRuntime.Clearance).Create(),next.Read(FxRuntime.Clearance).Create());
        Assert.IsTrue(next.Read(FxRuntime.Worker).Enabled);
        Assert.IsFalse(Mount(Profile("matching")).Read(FxRuntime.Worker).Enabled);
        HandDecision Idle(FxGraph g) => g.Read(FxRuntime.Hands)(true,false,false,default,false,FingerSynergyId.ChinPoise);
        Assert.IsTrue(Idle(old).Guided);
        Assert.IsFalse(Idle(next).Guided);
    }

    [Test]
    public void NoDesktopProviderRemainsDisconnectedOnAuthorization()
    {
        var g = Mount(Profile().Replace("sensor.m15","sensor.off"));
        using var s = g.Read(FxRuntime.SensorFactory)();
        s.RevokeObservation();
        s.ResumeAfterAuthorization();
        s.ObserveWindows = true;
        s.WorkspaceEnabled = true;
        g.Run(FxDomain.Observe,s);
        Assert.IsTrue(g.Read(FxRuntime.Sense).Flow);
        Assert.IsTrue(s.IsSuppressed);
        Assert.IsFalse(s.IsAway || s.ObserveWindows || s.TakeWorkspace().Valid);
        Assert.AreEqual(0,s.Window.Strength);
        Assert.IsFalse(s.ContainsWindow(.5f,.5f,.2f,.2f));
    }

    [Test]
    public void AWorkspaceSelectionReplacesTheEvaluatorNotJustItsEnabledFlag()
    {
        var start = Profile();
        var a = Mount(start).Read(FxRuntime.Clearance);
        var b = Mount(start.Replace("workspace.verify","workspace.r32")).Read(FxRuntime.Clearance);
        var off = Mount(start.Replace("workspace.verify","workspace.off")).Read(FxRuntime.Clearance);
        Assert.IsTrue(a.Enabled && b.Enabled);
        Assert.AreNotEqual(a.Create().GetType(),b.Create().GetType());
        Assert.IsFalse(off.Enabled);
        Assert.IsNull(off.Create());
    }

    [Test]
    public void LegacyProfileKeepsItsBehaviorButNewProfilesCannotOmitAProvider()
    {
        var json = JObject.Parse(Profile());
        var ids = (JArray)json["components"];
        var additions = new[] { "sensor.m15","continuity.r33","hands.r33" };
        foreach (var id in additions)
        {
            ids.Single(t => t.Value<string>() == id).Remove();
            Assert.Throws<InvalidOperationException>(() => FxRuntime.Compile(json.ToString(),true));
        }
        json["schema"] = 1;
        var legacy = Mount(json.ToString());
        foreach (var name in additions) Assert.AreEqual(1,legacy.Count(name));
    }

    [Test]
    public void StrategySubstitutionRunsInsideControlAndFreshnessChecks()
    {
        int called = 0;
        var strategy = new ResidentStrategy(ResidentPolicy.A,r => input =>
        {
            ++called;
            return new M18Plan { X = input.ActorX, Motive = "custom" };
        });
        Action<FxCatalog> register = catalog => catalog.Register(FxUnit.Provide(
            "planner.test",FxDomain.Startup,FxRuntime.Brain,x => strategy));
        FxRuntime.RegisterComponents += register;
        try
        {
            var g = Mount(Profile().Replace("planner.m18","planner.test"));
            var r = new CompanionRuntime(104,g.Read(FxRuntime.Brain),-1,false,g.Read(FxRuntime.ContinuityFactory)());
            r.EnterSpace(0);
            var s = new M18Input { ActorX=.34f, Desktop=new DesktopDecisionSample(1,3,ResidentView.DesktopEmpty) };
            var p = FxRuntime.Evaluate(g,s,r.DecideDesktop);
            Assert.AreEqual("custom",p.Motive);
            Assert.AreEqual(s.ActorX,p.X);
            Assert.Throws<InvalidOperationException>(() => FxRuntime.Evaluate(g,s,r.DecideDesktop));
            Assert.AreEqual(1,called);
        }
        finally { FxRuntime.RegisterComponents -= register; }
    }

    [Test]
    public void RemoteFixtureIsUnavailableOutsideIsolatedReview()
    {
        Assert.Throws<InvalidDataException>(() => Mount(Profile().Replace("sensor.m15","review.remote")));
    }

    [Test]
    public void PersonalGazeDoesNotResumeAnExternalTarget()
    {
        Assert.IsTrue(PersonalActivity.CanLook(new M18Plan { Look=M18Focus.Hand }));
        Assert.IsTrue(PersonalActivity.CanLook(new M18Plan { Look=M18Focus.Horizon }));
        Assert.IsFalse(PersonalActivity.CanLook(new M18Plan { Look=M18Focus.Horizon, Desktop=true }));
        Assert.IsFalse(PersonalActivity.CanLook(new M18Plan { Look=M18Focus.Cue }));
        Assert.IsFalse(PersonalActivity.CanLook(new M18Plan { Look=M18Focus.Object }));
    }

    [Test]
    public void OnlyThePrivateViewMayForgetRemoteActivity()
    {
        var remote = new M18Input { Free=true, Away=true, Sense=new M14Sense(true,.4f,.9f),
            Desktop=new DesktopDecisionSample(1,2,ResidentView.DesktopEmpty) { Valid=true } };
        var legacy = ContinuityProviders.Original();
        var next = ContinuityProviders.Independent();
        Assert.IsFalse(PersonalActivity.Resolve(remote,legacy).Independent);
        var life = PersonalActivity.Resolve(remote,next);
        Assert.IsTrue(life.Independent);
        Assert.IsFalse(life.Input.Desktop.Valid || life.Input.Sense.Flow || life.Input.Away);
        Assert.Zero(life.Input.Sense.Strength);
        Assert.IsTrue(remote.Desktop.Valid && remote.Away && remote.Sense.Flow);
        foreach (var blocked in new[] {
            new M18Input { Away=true, Free=true, Revoked=true },
            new M18Input { Away=true, Free=true, Cancel=true },
            new M18Input { Away=true, Free=false },
            new M18Input { Away=true, Free=true, Sense=new M14Sense(false,0,0,true) },
            new M18Input { Away=false, Free=true, Sense=new M14Sense(true,0,0) } })
            Assert.IsFalse(PersonalActivity.Resolve(blocked,next).Independent);
    }
}

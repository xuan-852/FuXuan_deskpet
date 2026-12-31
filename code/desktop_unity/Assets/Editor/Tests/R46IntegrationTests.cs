#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

// Compile the actual profiles without starting Unity services or the isolated R44 stage.
public sealed class R46IntegrationTests
{
    static string Profile(string name) =>
        FxProfile.Read(Path.Combine(Application.streamingAssetsPath, "Profiles"), name);

    static FxPort<Func<IPoseLayer>> Pose(string channel) =>
        new FxPort<Func<IPoseLayer>>("pose/extra/" + channel);

    static void Writer(FxGraph graph, FxPort port, string id)
    {
        Assert.AreEqual(id, graph.Provider(port), port.Name);
        Assert.AreEqual(1, graph.Units.SelectMany(u => u.Outputs).Count(p => p.Name == port.Name),
            "Expected one writer for " + port.Name);
    }

    static void Starlight(FxGraph graph, string ink)
    {
        // The stage ports carry private renderer types. Look up their public graph descriptors.
        var outputs = graph.Units.SelectMany(u => u.Outputs).ToArray();
        Writer(graph, outputs.Single(p => p.Name == "trial/ink41"), ink);
        Writer(graph, outputs.Single(p => p.Name == "trial/attention41"), "notice.resume44");
        Writer(graph, Pose("brush39"), "pose.gather44");
        Writer(graph, Pose("fixation"), "pose.near42");
    }

    [TestCase("r45", "pose.poise45", "plan.life", false)]
    [TestCase("r46", "pose.poise46", "plan.starlight46", true)]
    public void DesktopKeepsOneMotionAndAttentionPath(string profile, string poise, string life, bool projects)
    {
        using var graph = FxRuntime.Compile(Profile(profile), true);
        Writer(graph, FxRuntime.SensorFactory, "sensor.m15dyn");
        Writer(graph, FxRuntime.R37AttentionPort, "attention.context45");
        Writer(graph, Pose("poise"), poise);
        Writer(graph, FxRuntime.BearingPort, "body.bearing37");
        Writer(graph, FxRuntime.Brain, "planner.m18");
        Writer(graph, FxRuntime.Observer, "observer.soul");
        Writer(graph, FxRuntime.Worker, "motion.m17");
        Writer(graph, FxRuntime.Clearance, "workspace.priority37");
        Writer(graph, FxRuntime.DesktopPlan, "plan.desktop");
        Writer(graph, FxRuntime.ResidentPlan, "plan.resident");
        Writer(graph, FxRuntime.LifePlan, life);
        Writer(graph, FxRuntime.CheckedPlan, "plan.workspace");
        Writer(graph, FxRuntime.MovedPlan, "plan.locomotion");
        Writer(graph, FxRuntime.ResolvedPlan, "plan.goal");
        Writer(graph, FxRuntime.Pose, "body.commit");

        graph.RequirePath(FxRuntime.DesktopPlan, FxRuntime.ResidentPlan);
        graph.RequirePath(FxRuntime.ResidentPlan, FxRuntime.LifePlan);
        graph.RequirePath(FxRuntime.LifePlan, FxRuntime.CheckedPlan);
        graph.RequirePath(FxRuntime.CheckedPlan, FxRuntime.MovedPlan);
        graph.RequirePath(FxRuntime.MovedPlan, FxRuntime.ResolvedPlan);
        var ids = graph.Units.Select(u => u.Id).ToArray();
        CollectionAssert.DoesNotContain(ids, "plan.follow44");
        Assert.AreEqual(projects ? 1 : 0, ids.Count(id => id == "ui.projects46"));
        if (projects)
        {
            CollectionAssert.DoesNotContain(ids, "plan.life");
            Starlight(graph, "ink.daily46");
        }
        else
        {
            Assert.IsFalse(graph.HasPort(Pose("brush39")));
            Assert.IsFalse(graph.HasPort(Pose("fixation")));
        }
    }

    [Test]
    public void BriefGapsBetweenEditsDoNotFlashTheDisplayOrOverrideRevocation()
    {
        var interest=new R46Interest();
        for(int i=0;i<5;i++)
            Assert.AreEqual(R46Interest.Action.Wait,interest.Decide(i,2,true,true,false,false,1,0));
        Assert.AreEqual(R46Interest.Action.Begin,interest.Decide(5,2,true,true,false,false,1,0));
        Assert.AreEqual(R46Interest.Action.Pause,interest.Decide(6,2,true,false,true,false,1,0));
        Assert.AreEqual(R46Interest.Action.Pause,interest.Decide(6.2,2,true,true,true,false,1,0));
        Assert.AreEqual(R46Interest.Action.Pause,interest.Decide(7,2,true,true,true,false,1,0));
        Assert.AreEqual(R46Interest.Action.Continue,interest.Decide(8,2,true,true,true,false,1,0));
        Assert.AreEqual(R46Interest.Action.End,interest.Decide(8.1,3,true,true,true,false,1,0));
        Assert.AreEqual(R46Interest.Action.Wait,interest.Decide(9,3,true,true,false,false,1,0));
    }

    [Test]
    public void SuspendedLightExpiresAndCompletedLightCannotImmediatelyRestart()
    {
        var interest=new R46Interest();
        for(int i=0;i<4;i++)
            Assert.AreEqual(R46Interest.Action.Pause,interest.Decide(i,2,true,false,true,false,1,0));
        Assert.AreEqual(R46Interest.Action.End,interest.Decide(4,2,true,false,true,false,1,0));
        Assert.AreEqual(R46Interest.Action.End,interest.Decide(5,2,true,true,true,true,1,0));
        for(int i=6;i<63;i++)
            Assert.AreEqual(R46Interest.Action.Wait,interest.Decide(i,2,true,true,false,false,1,0));
        Assert.AreEqual(R46Interest.Action.Begin,interest.Decide(63,2,true,true,false,false,1,0));
    }

    [Test]
    public void R44ResumeRemainsAnIsolatedStudy()
    {
        using var graph = FxRuntime.Compile(Profile("r44resume"), true);
        Writer(graph, FxRuntime.LifePlan, "plan.follow44");
        Writer(graph, FxRuntime.R37AttentionPort, "attention.shared37");
        Writer(graph, Pose("poise"), "pose.poise37");
        Starlight(graph, "ink.float44");
        Assert.IsFalse(graph.HasPort(FxRuntime.DesktopPlan));
        Assert.IsFalse(graph.Units.Any(u => u.Id == "ui.projects46"));
    }

    [TestCase("plan.life")]
    [TestCase("plan.follow44")]
    public void R46RejectsCompetingLifeWriters(string contender)
    {
        var yaml = Profile("r46") + "\n  - " + contender + "\n";
        var error = Assert.Throws<InvalidOperationException>(() =>
        {
            using var unexpected = FxRuntime.Compile(yaml, true);
        });
        StringAssert.Contains(FxRuntime.LifePlan.Name, error.Message);
        StringAssert.Contains(contender, error.Message);
        StringAssert.Contains("plan.starlight46", error.Message);
    }
}
#endif

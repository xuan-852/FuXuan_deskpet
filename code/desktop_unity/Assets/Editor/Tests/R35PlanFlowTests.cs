using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;

public sealed class R35PlanFlowTests
{
    static string Daily() => File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"Profiles","daily.yaml"));

    [Test]
    public void WorkspaceAndTravelRemainDownstreamRegardlessOfManifestOrder()
    {
        using var daily = FxRuntime.Compile(Daily(), true);
        // The scheduler, not YAML ordering, must put workspace before travel.
        using var reversed = new FxGraph(daily.Units.Where(u => u.Domain == FxDomain.Resolve).Reverse(), 3);
        CollectionAssert.AreEqual(new[] {
            "plan.snapshot","plan.attention","plan.reflect","plan.inquiry","plan.desktop",
            "plan.room","plan.resident","plan.life","plan.workspace","plan.locomotion","plan.goal"
        }, reversed.Units.Select(u => u.Id));
        var gate = reversed.Units.Single(u => u.Id == "plan.workspace");
        var goal = reversed.Units.Single(u => u.Id == "plan.goal");
        reversed.RequirePath(FxRuntime.PlanSnapshot, gate.Output);
        reversed.RequirePath(gate.Output, goal.Output);
    }

    [Test]
    public void ReplacementReadsAndPublishesCopiesOfThePlan()
    {
        const string id = "test.plan.reflect";
        Action<FxCatalog> register = catalog => catalog.Register(FxUnit.Provide(
            id, FxDomain.Resolve, FxRuntime.ReflectedPlan, data =>
            {
                var next = data.Read(FxRuntime.AttentionPlan);
                next.Plan.Look = M18Focus.Hand;
                next.Travel += .25f;
                return next;
            }, FxRuntime.AttentionPlan));
        FxRuntime.RegisterComponents += register;
        try
        {
            using var daily = FxRuntime.Compile(Daily().Replace("plan.reflect", id), true);
            Assert.AreEqual(id, daily.Provider(FxRuntime.ReflectedPlan));
            daily.RequirePath(FxRuntime.ReflectedPlan, FxRuntime.LifePlan);

            // Run the installed replacement alone. No Unity owner, motor,
            // input sensor or personal memory is required for this stage.
            var source = FxUnit.Provide("fixture.start", FxDomain.Resolve, FxRuntime.AttentionPlan,
                ignored => new FxRuntime.PlanDraft { Plan = new M18Plan { Look = M18Focus.Horizon }, Travel = .5f });
            using var pair = new FxGraph(new[] { daily.Units.Single(u => u.Id == id), source }, 3);
            pair.Run(FxDomain.Resolve, null);
            Assert.AreEqual(M18Focus.Hand, pair.Read(FxRuntime.ReflectedPlan).Plan.Look);
            Assert.AreEqual(.75f, pair.Read(FxRuntime.ReflectedPlan).Travel);
            Assert.AreEqual(M18Focus.Horizon, pair.Read(FxRuntime.AttentionPlan).Plan.Look);
            Assert.AreEqual(.5f, pair.Read(FxRuntime.AttentionPlan).Travel);
        }
        finally { FxRuntime.RegisterComponents -= register; }
    }

    [Test]
    public void AShorterGraphCanReplaceTheProposalChainButCannotLoseTheSnapshot()
    {
        Action<FxCatalog> register = catalog =>
        {
            catalog.Register(FxUnit.Provide("test.direct", FxDomain.Resolve, FxRuntime.LifePlan,
                x => new FxRuntime.PlanDraft { Plan = x.Read(FxRuntime.PlanSnapshot).Bid }, FxRuntime.PlanSnapshot));
            catalog.Register(FxUnit.Provide("test.stale", FxDomain.Resolve, FxRuntime.LifePlan,
                ignored => default(FxRuntime.PlanDraft)));
        };
        FxRuntime.RegisterComponents += register;
        try
        {
            // Keeping the old adapters mounted without a route to the guard
            // would let a discarded branch still affect the resident.
            Assert.Throws<InvalidOperationException>(() =>
                FxRuntime.Compile(Daily().Replace("plan.life","test.direct"), true));
            var remove = new[] { "plan.attention", "plan.reflect", "plan.inquiry", "plan.desktop",
                "plan.room", "plan.resident" };
            string shortGraph = string.Join("\n", Daily().Split('\n')
                .Where(line => !remove.Any(id => line.Trim() == "- " + id)));
            using var direct = FxRuntime.Compile(shortGraph.Replace("plan.life","test.direct"),true);
            Assert.AreEqual("test.direct", direct.Provider(FxRuntime.LifePlan));
            Assert.IsFalse(direct.Contains("plan.attention"));
            Assert.IsTrue(direct.Contains("plan.workspace"));
            Assert.Throws<InvalidOperationException>(() =>
                FxRuntime.Compile(shortGraph.Replace("plan.life","test.stale"), true));
        }
        finally { FxRuntime.RegisterComponents -= register; }
    }

    [TestCase("plan.workspace")]
    [TestCase("plan.locomotion")]
    [TestCase("plan.goal")]
    public void RemovingAnExecutionGateFailsAtAssembly(string id)
    {
        string invalid = string.Join("\n", Daily().Split('\n').Where(line => line.Trim() != "- " + id));
        Assert.Throws<InvalidOperationException>(() => FxRuntime.Compile(invalid, true));
    }
}

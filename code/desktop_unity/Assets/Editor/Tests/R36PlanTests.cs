using System;
using System.IO;
using System.Linq;
using FuXuanPet.Core.M4;
using NUnit.Framework;
using UnityEngine;
using static FxRuntime;

public sealed class R36PlanTests
{
    sealed class Boundary : IFxPlanBoundary
    {
        public WorkspacePlan Received;
        public int Admissions, Moves;
        public bool Seated, Brake;

        public WorkspacePlan Admit(PlanFrame frame, PlanDraft d)
        {
            Admissions++;
            if (Brake) d.Travel = 0;
            return new WorkspacePlan(d, new R32Workspace.Decision(Brake));
        }

        public LocomotionPlan Move(PlanFrame frame, WorkspacePlan admitted)
        {
            Moves++;
            Received = admitted;
            return new LocomotionPlan(admitted.Draft.Plan, Seated, true, admitted.Draft.PersonalDrive);
        }
    }

    static string Daily => File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"Profiles","daily.yaml"));

    static PlanFrame Frame(bool revoked = false, bool minimal = false, bool away = false)
    {
        var input = new M18Input { Free = true, Stable = true, Revoked = revoked, Away = away };
        var bid = new M18Plan { Focus = M18Focus.Hand, Side = 1, Reach = .8f, LeftRisk = 1 };
        return new PlanFrame(new PlanDraft { Plan = bid }, bid, input, input, M18Focus.None,
            default, default, default, !revoked, true, true, minimal, 0, 200, 250, 0, 7);
    }

    // Compile the complete YAML using a host with no renderer, stateful legacy
    // adapters, native motor or access to a user's desktop.
    static FxGraph Replaced(string goal = "plan.goal.conservative", Func<PlanFrame,PlanDraft> seed = null)
    {
        var ports = new[] { AttentionPlan, ReflectedPlan, InquiryPlan, DesktopPlan, RoomPlan, ResidentPlan, LifePlan };
        Action<FxCatalog> install = cat =>
        {
            cat.Register(FxPlan.Snapshot("new.snapshot", seed ?? (f =>
            {
                var initial = f.Initial;
                initial.Travel = .25f;
                return initial;
            })));
            for (int j = 0; j < ports.Length; j++)
                cat.Register(FxPlan.Stage("new." + j, j == 0 ? null : ports[j-1], ports[j],
                    (f,d) => { d.Plan.Revisions++; return d; }));
            cat.Register(FxPlan.Workspace("new.workspace", (f,d) =>
            {
                d.Travel *= 2;
                d.PersonalDrive = true; // An unsupported claim must be rejected.
                return d;
            }));
            cat.Register(FxPlan.Locomotion("new.locomotion", (f,w) => new FxPlan.Steering(.5f,1,1,1,true)));
            cat.Register(FxPlan.Goal("new.badarm", (f,m) =>
            {
                var bad = m.Plan;
                bad.Side = -bad.Side;
                return new M18Goal(bad);
            }));
        };
        RegisterComponents += install;
        try
        {
            string profile = Daily.Replace("plan.snapshot", "new.snapshot")
                .Replace("plan.workspace", "new.workspace").Replace("plan.locomotion", "new.locomotion")
                .Replace("plan.goal", goal);
            string[] names = { "attention", "reflect", "inquiry", "desktop", "room", "resident", "life" };
            for (int i = 0; i < names.Length; i++) profile = profile.Replace("plan." + names[i], "new." + i);
            return FxRuntime.Compile(profile, true);
        }
        finally { RegisterComponents -= install; }
    }

    [Test]
    public void AllElevenNodesCanRunWithoutTheLegacyRendererAndWithANewGoalExport()
    {
        using var graph = Replaced();
        var boundary = new Boundary();
        var result = FxPlan.Resolve(graph, boundary, Frame());
        Assert.AreEqual(7, result.Motion.Plan.Revisions);
        Assert.AreEqual(.4f, result.Goal.Reach);
        Assert.AreEqual(.8f, graph.Read(PlanSnapshot).Bid.Reach);
        Assert.AreEqual(.5f, graph.Read(CheckedPlan).Draft.Travel);
        Assert.AreEqual(.25f, boundary.Received.Draft.Travel);
        Assert.IsFalse(boundary.Received.Draft.PersonalDrive);
        Assert.AreEqual(1, boundary.Admissions);
        Assert.AreEqual(1, boundary.Moves);
        Assert.AreEqual(11, graph.Units.Count(u => u.Domain == FxDomain.Resolve && graph.Count(u.Id) == 1));
        Assert.IsTrue(typeof(PlanFrame).IsValueType);
        Assert.IsTrue(typeof(PlanFrame).GetFields().All(f => f.FieldType.IsValueType));
    }

    [Test]
    public void ReplacingTheGoalAlonePreservesTravelAndThePreviousPolicyRemainsAvailable()
    {
        using var original = Replaced("plan.goal");
        using var alternative = Replaced();
        var a = FxPlan.Resolve(original, new Boundary(), Frame());
        var b = FxPlan.Resolve(alternative, new Boundary(), Frame());
        Assert.AreEqual(.8f, a.Goal.Reach);
        Assert.AreEqual(.4f, b.Goal.Reach);
        Assert.AreEqual(a.Motion.Plan, b.Motion.Plan);
        Assert.IsTrue(a.CreditsWrist(Frame().Bid, true));
        Assert.IsFalse(a.CreditsWrist(Frame().Bid, false));
        Assert.IsFalse(b.CreditsWrist(Frame().Bid, true));
    }

    [Test]
    public void ReplacementsCannotReviveStaleTravelOrGrantWristAuthority()
    {
        using var graph = Replaced();
        var boundary = new Boundary { Brake = true };
        FxPlan.Resolve(graph, boundary, Frame());
        Assert.AreEqual(0, boundary.Received.Draft.Travel);
        Assert.IsTrue(boundary.Received.Decision.Brake);
        boundary.Brake = false;
        Assert.AreEqual(0, FxPlan.Resolve(graph, boundary, Frame(revoked:true)).Goal.Reach);
        Assert.AreEqual(0, boundary.Received.Draft.Travel);
        Assert.AreEqual(0, FxPlan.Resolve(graph, boundary, Frame(away:true)).Goal.Reach);
        Assert.AreEqual(0, boundary.Received.Draft.Travel);
        Assert.IsFalse(boundary.Received.Draft.PersonalDrive);
        boundary.Seated = true;
        Assert.AreEqual(0, FxPlan.Resolve(graph, boundary, Frame()).Goal.Reach);
        Assert.AreEqual(4, boundary.Moves);
    }

    [Test]
    public void MinimalReviewCannotReceiveNewPolicyEdits()
    {
        using var graph = Replaced();
        var boundary = new Boundary();
        var result = FxPlan.Resolve(graph, boundary, Frame(minimal:true));
        Assert.AreEqual(0, result.Motion.Plan.Revisions);
        Assert.AreEqual(.8f, result.Goal.Reach);
        Assert.AreEqual(0, boundary.Received.Draft.Travel);
    }

    [Test]
    public void AReplacementCannotForgeAnotherArmOrGrowAnApprovedTrip()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FxPlan.Steering(1.1f,1,1,1,true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FxPlan.Steering(1,1,float.NaN,1,true));
        using var graph = Replaced("new.badarm");
        Assert.Throws<InvalidDataException>(() => FxPlan.Resolve(graph, new Boundary(), Frame()));
        Assert.Throws<InvalidOperationException>(() => graph.Read(ResolvedPlan));
    }

    [Test]
    public void BadTravelCannotReachTheHostOrReuseTheLastGoal()
    {
        bool broken = false;
        using var graph = Replaced(seed:f =>
        {
            var d = f.Initial;
            d.Travel = broken ? float.NaN : 0;
            return d;
        });
        var host = new Boundary();
        FxPlan.Resolve(graph, host, Frame());
        broken = true;
        Assert.Throws<InvalidDataException>(() => FxPlan.Resolve(graph, host, Frame()));
        Assert.AreEqual(1, host.Admissions);
        Assert.Throws<InvalidOperationException>(() => graph.Read(ResolvedPlan));
    }

    [TestCase("gaze")]
    [TestCase("risk")]
    [TestCase("wrist")]
    [TestCase("overflow")]
    public void InvalidNumbersAreRejectedBeforeAdmission(string field)
    {
        using var graph = Replaced(seed:f =>
        {
            var d = f.Initial;
            switch (field)
            {
                case "gaze": d.Plan.X = float.NaN; break;
                case "risk": d.Plan.LeftRisk = float.NegativeInfinity; break;
                case "wrist": d.Plan.Lift = float.PositiveInfinity; break;
                case "overflow": d.Plan.Step = float.MaxValue; break;
            }
            return d;
        });
        var host = new Boundary();
        Assert.Throws<InvalidDataException>(() => FxPlan.Resolve(graph, host, Frame()));
        Assert.AreEqual(0, host.Admissions);
        Assert.AreEqual(0, host.Moves);
    }

    [Test]
    public void AQuietIndependentLookIsPreservedWithoutTravelOrAReach()
    {
        using var graph = Replaced(seed:f => new PlanDraft
        {
            Plan = new M18Plan { Look = M18Focus.Horizon, X = 1.03f, Y = .45f, FollowWithHead = true }
        });
        var result = FxPlan.Resolve(graph, new Boundary(), Frame());
        Assert.AreEqual(M18Focus.Horizon, result.Motion.Plan.Look);
        Assert.AreEqual(1.03f, result.Motion.Plan.X);
        Assert.AreEqual(0, result.Goal.Reach);
    }

    [Test]
    public void AnOrdinaryWriterCannotImpersonateTheWorkspaceGuard()
    {
        Action<FxCatalog> install = cat => cat.Register(FxUnit.Provide("new.bypass", FxDomain.Resolve,
            CheckedPlan, x => new WorkspacePlan(x.Read(LifePlan), default), LifePlan));
        RegisterComponents += install;
        try
        {
            Assert.Throws<InvalidDataException>(() =>
                FxRuntime.Compile(Daily.Replace("plan.workspace","new.bypass"), true));
        }
        finally { RegisterComponents -= install; }
    }
}

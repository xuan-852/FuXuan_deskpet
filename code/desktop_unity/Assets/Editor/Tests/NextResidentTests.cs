#if UNITY_EDITOR && FX_NEXT
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using FuXuanPet.Soul;
using NUnit.Framework;
using UnityEngine;
using Motor = Next.Contracts.MotorObservation;
using Receipt = Next.Contracts.ActivityReceipt;

public sealed class NextResidentTests
{
    static string Read(string name) => FxProfile.Read(Path.Combine(Application.streamingAssetsPath, "Profiles"), name);

    // Validate the full machine. Only start its data graph, never the Unity
    // singletons, desktop services, memory or physical presentation.
    static FxGraph Start(string name)
    {
        using var all = FxRuntime.Compile(Read(name), true);
        var graph = new FxGraph(all.Units.Where(u => !u.Output.Name.StartsWith("unity/", StringComparison.Ordinal)), 3);
        try { graph.Run(FxDomain.Startup, null); return graph; }
        catch { graph.Dispose(); throw; }
    }

    static CompanionRuntime Bind(FxGraph graph, int seed = 47)
    {
        var resident = new CompanionRuntime(seed, graph.Read(FxRuntime.Brain), 16,
            graph.Read(FxRuntime.Observer), graph.Read(FxRuntime.ContinuityFactory)());
        resident.EnterSpace(0);
        return resident;
    }

    // Editor tests live in a separate assembly. Keep the host-only sensor
    // fields and diagnostic stamp internal, and drive the public Think path.
    static FieldInfo Field(object owner, string name) =>
        owner.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new MissingFieldException(owner.GetType().FullName, name);

    static T Stamp<T>(M18Plan plan, string name)
    {
        object stamp = Field(plan, "Next").GetValue(plan);
        return (T)Field(stamp, name).GetValue(stamp);
    }

    static M18Input Sample(double time, long epoch = 42, long target = 55, Motor motor = default)
    {
        object input = new M18Input {
            Stable = true, Free = true, Drives = new CompanionDrives(0, .8f, 0, 0),
            Desktop = new DesktopDecisionSample(time, epoch, ResidentView.DesktopEmpty) {
                Valid = true, OnGround = true, Stature = 1.4f
            }
        };
        var context = Field(input, "Context47");
        object facts = context.GetValue(input);
        Field(facts, "Attentive").SetValue(facts, true);
        Field(facts, "Hands").SetValue(facts, true);
        Field(facts, "Target").SetValue(facts, target);
        Field(facts, "Salience").SetValue(facts, .96f);
        context.SetValue(input, facts);
        Field(input, "NextMotor").SetValue(input, motor);
        return (M18Input)input;
    }

    static Motor Witness(Activity47Choice prior) => new Motor {
        Epoch = 42, Ticket = prior.Ticket, Target = prior.Target,
        Admitted = true, Witnessed = true, Requested = 5, Published = 5,
        Result = new Receipt { Ticket = prior.Ticket, Progress = .4f, Information = .2f }
    };

    [TestCase("next", "planner.next", "workspace.next")]
    [TestCase("nextflow", "planner.next", "workspace.next")]
    [TestCase("nextcheck", "planner.compare", "workspace.priority37")]
    public void YamlChangesOnlyDeclaredRolesAndExecutesOneDecisionPerTick(string name, string planner, string workspace)
    {
        using var legacy = Start("r51");
        using var graph = Start(name);
        Assert.IsTrue(graph.UsesNext);
        Assert.IsFalse(legacy.UsesNext);
        var roles = new[] { "executor.phased", "live.facts", "live.project", "live.evidence", "live.policy51", "live.submit" };
        var expected = legacy.Units.Select(u => u.Id == "planner.continuous51" ? planner :
            u.Id == "workspace.priority37" ? workspace : u.Id).Concat(roles);
        if (name == "nextflow")
        {
            expected = expected.Select(id => id == "body.coordinator51" ? "body.coordinator52" :
                id == "ink.stars48" ? "ink.inertia52" : id).Concat(new[] { "surface.retained52" });
        }
        CollectionAssert.AreEquivalent(expected, graph.Units.Select(u => u.Id));
        Assert.AreEqual("planner.continuous51", legacy.Provider(FxRuntime.Brain));
        Assert.AreEqual(planner, graph.Provider(FxRuntime.Brain));
        Assert.AreEqual(workspace, graph.Provider(FxRuntime.Clearance));
        Assert.AreEqual("observer.none", graph.Provider(FxRuntime.Observer));
        using var baseline = Bind(legacy);
        using var resident = Bind(graph);
        for (int tick = 1; tick <= 16; tick++)
        {
            var input = Sample(tick * .25);
            input.Revoked = tick == 7;
            var old = FxRuntime.DecideMachine(legacy, input, baseline);
            var plan = FxRuntime.DecideMachine(graph, input, resident);
            Assert.IsFalse(Stamp<bool>(old, "Enabled"));
            Assert.IsTrue(Stamp<bool>(plan, "Enabled"));
            Assert.AreEqual(name == "nextcheck", Stamp<bool>(plan, "Shadow"));
            Assert.AreEqual(tick, Stamp<long>(plan, "Step"));
            Assert.AreEqual(tick, graph.Count("resident.decide"));
            Assert.IsEmpty(Stamp<string>(plan, "Fault"));
            Assert.IsTrue(Stamp<bool>(plan, "HasPermit"));
            var choice = plan.ActivityChoice;
            Assert.IsTrue(choice.Authoritative && choice.Continuous);
            if (tick == 1 || tick == 16) Assert.IsTrue(choice.Active);
            if (input.Revoked)
            {
                Assert.IsFalse(choice.Active);
                Assert.IsFalse(Stamp<bool>(plan, "MayTravel"));
            }
            if (name == "nextcheck") Assert.AreEqual(old.ActivityChoice, choice);
            else
            {
                Assert.AreEqual(Stamp<long>(plan, "Ticket"), choice.Ticket);
                Assert.AreEqual(Stamp<string>(plan, "Activity"), choice.Id);
            }
        }
        Assert.Zero(resident.M18Ticks);
        Assert.Zero(resident.ShadowTicks);
    }

    [Test]
    public void InvalidBodySampleSeparatesControlFromComparisonWithoutTwoWriters()
    {
        using var old = Start("r51");
        using var compare = Start("nextcheck");
        using var live = Start("next");
        using var a = Bind(old);
        using var b = Bind(compare);
        using var c = Bind(live);
        var input = Sample(1);
        input.Facing = float.NaN; // dropped by live.project, unused by the legacy planner
        var reference = FxRuntime.DecideMachine(old, input, a);
        var shadow = FxRuntime.DecideMachine(compare, input, b);
        var primary = FxRuntime.DecideMachine(live, input, c);
        Assert.IsTrue(reference.ActivityChoice.Active);
        Assert.IsTrue(Stamp<bool>(shadow, "InputDiff"));
        Assert.IsTrue(Stamp<bool>(shadow, "ChoiceDiff"));
        Assert.AreEqual(reference.ActivityChoice, shadow.ActivityChoice);
        Assert.IsTrue(primary.ActivityChoice.Authoritative);
        Assert.IsFalse(primary.ActivityChoice.Active);
        Assert.IsFalse(Stamp<bool>(primary, "MayTravel"));
    }

    [TestCase("measured", "Accepted")]
    [TestCase("pending", "Pending")]
    [TestCase("worker", "Unseen")]
    [TestCase("ticket", "TicketMismatch")]
    [TestCase("target", "TargetGone")]
    [TestCase("epoch", "OwnerMismatch")]
    public void NextChecksThePreviousIntervalBeforeCreditingMotion(string scenario, string expected)
    {
        using var graph = Start("next");
        using var resident = Bind(graph);
        var first = FxRuntime.DecideMachine(graph, Sample(1), resident).ActivityChoice;
        Assert.IsTrue(first.Active && first.Ticket > 0);
        Assert.AreEqual(55, first.Target);
        var motor = Witness(first);
        if (scenario == "worker") motor.Published--;
        if (scenario == "ticket") motor.Result.Ticket++;
        var input = Sample(1.25, scenario == "epoch" ? 43 : 42, scenario == "target" ? 56 : 55, motor);
        input.GoalPending = scenario == "pending";
        var second = FxRuntime.DecideMachine(graph, input, resident);
        Assert.AreEqual(expected, Stamp<string>(second, "Evidence"));
        if (scenario == "epoch") Assert.IsFalse(second.ActivityChoice.Active);
    }

    [Test]
    public void ReplacingAResidentDoesNotInheritItsPriorPermitOrClock()
    {
        using var graph = Start("next");
        using var old = Bind(graph);
        var first = FxRuntime.DecideMachine(graph, Sample(9), old).ActivityChoice;
        var late = Witness(first);
        Assert.Throws<InvalidOperationException>(() => FxRuntime.DecideMachine(graph, Sample(9), old));
        // A retired CompanionRuntime alone could hide a still-running graph.
        var held = (Func<M18Input, M18Plan>)Field(old, "desktopPlan").GetValue(old);
        old.Dispose();
        Assert.Throws<ObjectDisposedException>(() => FxRuntime.DecideMachine(graph, Sample(9.25), old));
        Assert.Throws<ObjectDisposedException>(() => held(Sample(9.25)));
        using var current = Bind(graph, 83);
        var plan = FxRuntime.DecideMachine(graph, Sample(1, motor: late), current);
        Assert.AreEqual(1, Stamp<long>(plan, "Step"));
        Assert.AreEqual("Absent", Stamp<string>(plan, "Evidence"));
        Assert.IsTrue(plan.ActivityChoice.Active && plan.ActivityChoice.Started);
    }

    [TestCase("planner.next", "planner.next\n  - planner.compare")]
    [TestCase("planner.next", "planner.next\n  - planner.continuous51")]
    [TestCase("  - executor.phased", "")]
    [TestCase("  - live.policy51", "")]
    [TestCase("  - live.evidence", "")]
    public void DuplicateOwnerOrMissingLiveRoleCannotBoot(string original, string replacement)
    {
        string invalid = Read("next").Replace(original, replacement);
        Assert.Throws<InvalidOperationException>(() => { using var graph = FxRuntime.Compile(invalid, true); });
    }

    [Test]
    public void WrongSkillBehindAValidExportIsRejectedBeforeTheFirstDecision()
    {
        // The Unity port still offers "quiet". The matching Next export now
        // supplies "starlight" instead. Neither graph has a duplicate key.
        using var all = FxRuntime.Compile(Read("next").Replace("  - ability.stars48", ""), true);
        var wrong = FxActivity47.Ability("ability.stars47", Activity47Offers.Quiet,
            () => throw new Exception("Must never reach the body"));
        using var graph = new FxGraph(all.Units.Where(u => !u.Output.Name.StartsWith("unity/", StringComparison.Ordinal))
            .Select(u => u.Id == "ability.quiet47" ? wrong : u), 3);
        var error = Assert.Throws<InvalidDataException>(() => graph.Run(FxDomain.Startup, null));
        StringAssert.Contains("catalog mismatch", error.Message);
        Assert.IsFalse(graph.Ready("planner.next"));
        Assert.Zero(graph.Count("resident.decide"));
    }
}
#endif

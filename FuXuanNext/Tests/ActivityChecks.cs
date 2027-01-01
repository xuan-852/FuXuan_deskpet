using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;

namespace Next.Tests;

internal static class ActivityChecks
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Run(Action<string, Action> test, Assembly[] plugins, string profiles)
    {
        var libraries = plugins.Append(typeof(ActivityChecks).Assembly).ToArray();
        Profile Read(string name) => Profile.Parse(File.ReadAllText(Path.Combine(profiles, name + ".yaml")));
        var baseline = Read("activity");

        (ActivityDecision[] Frames, GraphInfo Report) Play(Profile profile)
        {
            using var graph = RuntimeGraph.Compile(profile, libraries);
            var results = new ActivityDecision[24];
            for (int tick = 0; tick < results.Length; tick++)
            {
                graph.Step();
                results[tick] = graph.LastPublications().Select(p => p.Value).OfType<ActivityDecision>().Single();
            }
            return (results, graph.Inspect());
        }

        test("Only retained identities can regain an interrupted observation", () =>
        {
            var keep = Play(baseline).Frames;
            var gone = Play(Read("removed")).Frames;
            Require(keep[0].Choice is { Id: "observe", Target: 41 }, "Target not selected.");
            Require(keep[3].End.Reason == "interrupted" && !keep[3].Choice.Active, "No workspace interruption.");
            Require(keep[6].Choice is { Resumed: true, Target: 41 } && keep[6].Choice.Ticket != keep[0].Choice.Ticket,
                "No new lease for resumed work.");
            Require(gone.Take(4).SequenceEqual(keep.Take(4)), "The fixtures differ before disappearance.");
            Require(!gone.Skip(4).Any(d => d.Choice.Target == 41), "Resumed an absent target.");
        });

        test("Separate workshop lifetime, control preemption and renewal", () =>
        {
            var frames = Play(baseline).Frames;
            long workshop = frames[9].Workshop;
            Require(workshop != 0 && workshop == frames[9].Choice.Ticket, "Missing initial workshop.");
            Require(frames[13].End.Reason == "interrupted", "No second interruption.");
            Require(frames[16].Choice is { Id: "starlight", Resumed: true } &&
                frames[16].Workshop == workshop && frames[16].Choice.Ticket != workshop, "Lost work identity.");
            Require(frames[20].End is { Id: "starlight", Reason: "invalid" }, "Lost workshop counted as complete.");
            Require(frames[21].Choice is { Active: false, Reason: "revoked" } &&
                frames[22].Choice is { Active: false, Reason: "epoch" } &&
                frames[23].Choice is { Active: true, Resumed: false }, "Stale authority.");
        });

        test("One YAML edit replaces a single valuation component", () =>
        {
            var changed = Read("stars47");
            Require(baseline.Components.Select(n => n.Name == "creation" ? n with { Type = "ability.stars47" } : n)
                .SequenceEqual(changed.Components), "Unexpected configuration drift.");
            Require(Play(baseline).Frames[9].Choice.Id == "starlight" &&
                Play(changed).Frames[9].Choice.Id == "support", "Unchanged decision.");
        });

        test("Decision graph order and actual offer usage", () =>
        {
            var replay = Play(baseline);
            var reverse = Play(baseline with { Components = baseline.Components.Reverse().ToArray() });
            Require(replay.Frames.SequenceEqual(reverse.Frames), "YAML order changed a choice.");
            var planner = replay.Report.Order.Single(n => n.Spec.Name == "planner");
            Require(planner.Queries.Length == 8 && planner.Queries.All(q => q.Calls == 22), "Unused bid.");
            Require(replay.Report.Warnings.Length == 0, "Idle or missing channel.");
        });

        test("Extra offer from another assembly without edits to selector", () =>
        {
            var extended = baseline with { Components = baseline.Components.Append(
                new NodeSpec("fixture.novel", "novel", 1)).ToArray() };
            Require(Play(extended).Frames[9].Choice.Id == "unlisted_offer", "New activity was not usable.");
        });

        test("Missing witness and conflicting offer both fail to assemble", () =>
        {
            void Reject(NodeSpec[] specs, string hint)
            {
                try { using var graph = RuntimeGraph.Compile(baseline with { Components = specs }, libraries); }
                catch (ArgumentException err) when (err.Message.Contains(hint, StringComparison.Ordinal)) { return; }
                throw new InvalidOperationException("Invalid graph started.");
            }
            Reject(baseline.Components.Where(x => x.Name != "monitor").ToArray(), "gate.witness");
            Reject(baseline.Components.Append(new NodeSpec("ability.stars47", "another", 1)).ToArray(), "starlight");
        });

        ActivityDecision?[] Probe(string kind, string offer)
        {
            var graphSpec = new Profile(4, [new("fixture.input", kind, 1), new(offer, "only", 1),
                new("planner.continuous51", "selector", 1)], []);
            using var graph = RuntimeGraph.Compile(graphSpec, libraries);
            var frames = new ActivityDecision?[5];
            for (int i = 0; i < frames.Length; i++)
            {
                graph.Step();
                foreach (var p in graph.LastPublications())
                    if (p.Value is ActivityDecision decision) frames[i] = decision;
            }
            return frames;
        }

        test("Only the authorized quiet provider can use stationary flow permission", () =>
        {
            Require(Probe("flow", "ability.quiet47")[0]?.Choice.Id == "quiet", "Quiet flow denied.");
            Require(Probe("flow", "fixture.fakeQuiet")[0]?.Choice.Active == false, "Name acquired authority.");
        });
        test("Duplicate clock, old epoch, and immediate same-clock revocation", () =>
        {
            var frames = Probe("duplicate", "ability.quiet47");
            Require(frames[0]?.Choice.Active == true && frames[1] == null && frames[2] == null,
                "Repeated dispatch or epoch rollback.");
            Require(frames[3]?.Choice.Reason == "revoked" && frames[4]?.Choice.Reason == "epoch", "Preemption lost.");
        });
        test("Change of resident discards prior ledger", () =>
        {
            var frames = Probe("change", "ability.quiet47");
            Require(frames[2]?.Resident == 2 && frames[2]?.Choice is { Started: true, Ticket: 1 } &&
                frames[2]?.State.Engagement == 0, "Resident inherited another commitment.");
        });
    }
}

[Export("fixture.novel")]
public sealed class Novel : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Novel() : base("/activities/bids", "unlisted_offer", Evaluate) { }
    private static ActivityOffer Evaluate(ActivityQuery q) => new() { Available = q.Input.CanCreate, Appeal = 1 };
}

[Export("fixture.fakeQuiet")]
public sealed class Impostor : FunctionProvider<ActivityQuery, ActivityOffer>
{
    public Impostor() : base("/activities/bids", "quiet", Evaluate) { }
    private static ActivityOffer Evaluate(ActivityQuery q) => new() { Available = true, Appeal = 1 };
}

[Export("fixture.input")]
public sealed class SelectorProbe : Component
{
    private readonly Output<ActivityFrame> _frame;
    public SelectorProbe() => _frame = Out<ActivityFrame>("frame", "/activities/frame");
    public override void Tick(long tick)
    {
        bool duplicate = Instance == "duplicate", flow = Instance == "flow";
        var input = new ActivityInput
        {
            Epoch = duplicate ? tick switch { 2 => 1, 4 => 3, _ => 2 } : 2,
            Now = duplicate ? 0 : tick / 4.0, Revoked = duplicate && tick == 3,
            Stable = true, Allowed = !flow, Flow = flow, QuietClear51 = flow
        };
        _frame.Write(new ActivityFrame(new ActivitySample(Instance == "change" && tick >= 2 ? 2 : 1, 5, input), default));
    }
}

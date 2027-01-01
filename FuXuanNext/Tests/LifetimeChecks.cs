using System;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;

namespace Next.Tests;

// Change only observations. Keep the actual simulator live to check measured
// displacement independently of the proposal, adapter log and workspace state.
[Export("check.travel")]
public sealed class TravelFixture : Component
{
    private readonly Input<BodyFacts> _original;
    private readonly Input<RawDesktop> _desktop;
    private readonly Output<BodyFacts> _body;
    private readonly Output<RawDesktop> _view;

    public TravelFixture()
    {
        _original = In<BodyFacts>("original", "/source/body");
        _desktop = In<RawDesktop>("desktop", "/source/unreviewed");
        _body = Out<BodyFacts>("body");
        _view = Out<RawDesktop>("view");
    }

    public override void Tick(long tick)
    {
        var b = _original.Read();
        var d = _desktop.Read().Measurement;
        if (tick == 11)
            switch (Instance)
            {
                case "revoked": d.Granted = false; break;
                case "pending": b.GoalPending = true; break;
                case "command": b.HasCommand = true; break;
                case "permission": b.CanYield = false; break;
                case "denied": b.Accepted = false; break;
                case "reversed": b.WalkingDirection = -1; break;
                case "missing": return;
            }
        if (tick >= 11 && Instance == "epoch")
            b.Key = d.Key = d.Key with { Epoch = 2 };

        if (tick >= 11 && Instance is "stalled" or "slow")
        {
            // Faulty odometry can report a perpetual walk. Keep the same
            // authorized, covered zone so ordinary workspace braking won't help.
            d.HasCaret = true;
            d.InputClock = (uint)tick;
            b.Layout.Center = 640 + (Instance == "slow" ? (int)tick - 10 : 0);
            b.WalkingDirection = 1;
            b.Walking = true;
            b.Stable = b.Settled = false;
        }
        _body.Write(b);
        _view.Write(new RawDesktop(d));
    }
}

[Export("check.fail_renewal")]
public sealed class FailRenewal : Component
{
    public override void Tick(long tick)
    {
        if (tick == 11) throw new InvalidOperationException("yield interrupted by a failed group");
    }
}

internal static partial class GuardedChecks
{
    private static void RunLifetimes(Action<string, Action> test, Profile installed, Assembly[] libraries)
    {
        RuntimeGraph Interfere(string mode, Body sink)
        {
            var nodes = installed.Components.Append(new NodeSpec("check.travel", mode, 1) { Domain = "feed" }).ToList();
            if (mode == "domain")
                nodes.Add(new NodeSpec("check.fail_renewal", "zz_failure", 1) { Domain = "body" });
            var links = new[] { new LinkSpec(mode + ".body", "sensor.body"),
                new LinkSpec(mode + ".view", "review.raw"), new LinkSpec(mode + ".view", "ingress.raw") };
            var graph = RuntimeGraph.Compile(installed with { Components = nodes, Connections = links }, libraries);
            graph.BindSink("/boundary/body", sink);
            return graph;
        }

        foreach (var mode in new[] { "revoked", "pending", "command", "permission", "denied",
            "missing", "epoch", "reversed", "domain", "adapter" })
            test($"A live yield really stops on {mode} and cannot inherit its old travel grant", () =>
            {
                var sink = new Body(failRenewal: mode == "adapter");
                using var graph = Interfere(mode, sink);
                graph.Run(12);
                int Center() => ((BodyFacts)graph.LastPublications().Single(p => p.Port == "source.body").Value)
                    .Layout.Center;
                Check(sink.Sent[10] is { Kind: BodyIntentKind.Yield, YieldId: 11 } &&
                    Center() == 685 && sink.Released.Contains(11) && !sink.Sent.ContainsKey(11),
                    "Expected an accepted start followed by immediate withdrawal.");
                var report = graph.Inspect();
                Check(report.Faults.Length == (mode == "domain" ? 1 : 0) &&
                    (report.Exits.Single().Error != null) == (mode == "adapter") && !report.Exits.Single().Held,
                    "Unexpected failure or retained goal.");

                graph.Step();
                Check(Center() == 685, "Unapproved displacement after release.");
                graph.Run(8);
                Check(!sink.Sent.Any(p => p.Key > 10 && p.Value.YieldId == 11), "A retired yield came back.");
                if (mode is "permission" or "pending" or "command")
                {
                    var retry = sink.Sent.Single(p => p.Key > 11 && p.Value.Kind == BodyIntentKind.Yield);
                    var work = graph.LastPublications().Select(p => p.Value).OfType<WorkResult>().Single();
                    Check(retry.Value.YieldId == retry.Key + 1 && retry.Value.RequestPixels == 72 &&
                        Center() == 730 && work.ClearForWork && !work.Covered,
                        "Failed to re-enter with a fresh, remeasured request and confirm clearance.");
                }
            });

        foreach (var mode in new[] { "stalled", "slow" })
            test($"A {mode} walk cannot renew travel indefinitely", () =>
            {
                var sink = new Body();
                using var graph = Interfere(mode, sink);
                int expires = mode == "stalled" ? 14 : 26;
                graph.Run(29);
                var before = sink.Sent[expires - 1];
                Check(graph.Inspect().Faults.Length == 0 &&
                    before is { Kind: BodyIntentKind.ContinueYield, YieldId: 11, RequestPixels: 0 } &&
                    sink.Released.Contains(expires) && !sink.Sent.Any(p => p.Key >= expires) &&
                    sink.Sent.Count(p => p.Value.Kind == BodyIntentKind.Yield) == 1,
                    "Lease expired at the wrong tick or was reissued.");
            });

        test("A missing acknowledgement cannot repeatedly trigger a single offer", () =>
        {
            var sink = new Body();
            var nodes = installed.Components.Select(n => n.Name == "source"
                ? n with { Type = "scene.unresponsive" } : n).ToArray();
            using var graph = RuntimeGraph.Compile(installed with { Components = nodes }, libraries);
            graph.BindSink("/boundary/body", sink);
            graph.Run(24);
            Check(graph.Inspect().Faults.Length == 0 && sink.Released.Contains(11) &&
                sink.Sent.Count(p => p.Value.Kind == BodyIntentKind.Yield) == 1 &&
                !sink.Sent.Values.Any(v => v.Kind == BodyIntentKind.ContinueYield),
                "One unanswered contact produced multiple starts or unmeasured renewals.");
        });
    }
}

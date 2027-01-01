using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;

namespace Next.Tests;

[Export("check.fail_sibling")]
public sealed class FailSibling : Component
{
    public override void Tick(long tick)
    {
        if (tick == 1) throw new InvalidOperationException("synthetic fault");
    }
}

[Export("check.delay_answer")]
public sealed class ReviewFixture : Component
{
    private readonly Input<RawDesktop> _input;
    private readonly Output<RegionReview> _review;
    private RegionReview _last;

    public ReviewFixture()
    {
        _input = In<RawDesktop>("raw", "/source/unreviewed");
        _review = Out<RegionReview>("review", "/region/review");
    }

    public override void Tick(long tick)
    {
        var d = _input.Read().Measurement;
        if (tick == 26)
            _last = new RegionReview(d.Key, new StagePoint(d.Subject.X, d.Subject.Y), d.Subject.Change);
        if (tick == 27)
        {
            var key = _last.Acquired;
            var answer = Instance switch
            {
                "foreign" => _last with { Acquired = key with { Resident = 17 } },
                "old_control" => _last with { Acquired = key with { Epoch = 0 } },
                "other_time" => _last with { Acquired = key with { Now = key.Now + .01 } },
                "other_cell" => _last with { Position = new StagePoint(.15f, .5f) },
                _ => _last
            };
            _review.TryWrite(answer, Instance == "late" ? 24 : 26);
        }
    }
}

// A broken feed mirrors the winning bid and claims movement without a host.
[Export("check.false_success")]
public sealed class FalseSuccess : Component
{
    private readonly Input<BodyFacts> _body;
    private readonly Input<ActivityDecision> _prior;
    private readonly Output<BodyFacts> _claimed;
    private readonly Output<ActivityWitness> _witness;

    public FalseSuccess()
    {
        _body = In<BodyFacts>("source", "/source/body");
        _prior = In<ActivityDecision>("prior", "/activities/decision", 1, optional: true, previous: true);
        _claimed = Out<BodyFacts>("claim");
        _witness = Out<ActivityWitness>("witness");
    }

    public override void Tick(long tick)
    {
        var b = _body.Read();
        b.Accepted = true;
        if (_prior.TryRead(out var d) && d.Choice.Active)
        {
            b.PresentedTicket = d.Choice.Ticket;
            b.PresentedTarget = d.Choice.Target;
            b.WorkshopId = d.Workshop;
            _witness.Write(new ActivityWitness(d.Resident, d.Epoch, tick, d.Choice.Target, d.Workshop,
                d.Now, 1, 1, 1, true, new ActivityReceipt { Ticket = d.Choice.Ticket, Progress = .5f }));
        }
        _claimed.Write(b);
    }
}

internal static partial class GuardedChecks
{
    private sealed class Body(bool fail = false, bool failRenewal = false) : ICommitSink<BodyIntent>
    {
        internal readonly Dictionary<long, BodyIntent> Sent = new();
        internal readonly List<long> Released = new();
        public void Apply(long tick, BodyIntent intent)
        {
            if (fail || failRenewal && intent.Kind == BodyIntentKind.ContinueYield)
                throw new IOException("synthetic adapter fault");
            Sent.Add(tick, intent);
        }
        public void Withdraw(long tick) => Released.Add(tick);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run(Action<string, Action> test, Assembly[] plugins, string profiles)
    {
        const string channel = "/boundary/body";
        var installed = Profile.Parse(File.ReadAllText(Path.Combine(profiles, "guarded.yaml")));
        var libraries = plugins.Append(typeof(GuardedChecks).Assembly).ToArray();
        RunLifetimes(test, installed, libraries);

        RuntimeGraph Make(Body? adapter, string? fail = null, string? review = null, bool respond = true)
        {
            var nodes = installed.Components.Select(n => n.Name switch
            {
                "source" when !respond => n with { Type = "scene.unresponsive" },
                "review" when review != null => n with { Type = "check.delay_answer", Name = review },
                _ => n
            }).ToList();
            if (fail != null) nodes.Add(new NodeSpec("check.fail_sibling", "zz_failure", 1) { Domain = fail });
            var graph = RuntimeGraph.Compile(installed with { Components = nodes }, libraries);
            if (adapter != null) graph.BindSink(channel, adapter);
            return graph;
        }

        test("Guarded loop admits one real request, observes recovery and withdraws on loss", () =>
        {
            var body = new Body();
            using var graph = Make(body);
            int clear = -1, receipts = 0;
            for (int t = 0; t < 48; t++)
            {
                graph.Step();
                var values = graph.LastPublications().Select(p => p.Value).ToArray();
                var w = values.OfType<WorkResult>().Single();
                var f = values.OfType<ActivityFrame>().Single();
                if (w.State == ExitState.Cleared && clear < 0) clear = t;
                if (f.Prior.Status == EvidenceStatus.Accepted) receipts++;
                if (t == 1) Check(f.Prior.Status == EvidenceStatus.Accepted, "Lost previous presentation.");
                var measured = values.OfType<MeasuredBody>().Single().Facts;
                if (t == 11) Check(w.State == ExitState.Moving && measured.Accepted && measured.Layout.Center == 685,
                    "Request not accepted by simulated body.");
                if (t == 12) Check(w.State == ExitState.Settling && w.Brake && !w.Covered && !measured.Accepted &&
                    measured.Layout.Center == 730, "Incorrect brake while leaving the work zone.");
                if (t is 13 or 14) Check(measured.Settled && !measured.Walking && measured.Layout.Center == 730 &&
                    w.ClearForWork && !w.Covered, "Withdrawn movement continued or clearance was guessed.");
                if (t == 39) Check(f.Sample.Input.Revoked && !body.Sent.ContainsKey(t), "Revoked handoff.");
            }
            var info = graph.Inspect();
            Check(info.Faults.Length == 0 && info.Budgets.Length == 4 && receipts > 0 &&
                info.Exits.Single().Applied == body.Sent.Count, "Faulted or unreported egress.");
            Check(clear == 13 && body.Sent.Count(p => p.Value.Kind == BodyIntentKind.Yield) == 1 &&
                body.Sent[10] is { Kind: BodyIntentKind.Yield, RequestPixels: 117, AllowTravel: true, YieldId: 11 } &&
                body.Sent[11] is { Kind: BodyIntentKind.ContinueYield, RequestPixels: 0, AllowTravel: true, YieldId: 11 } &&
                !body.Sent.ContainsKey(12) && body.Released.Contains(12), "Did not distinguish motion and clearance.");
            Check(body.Sent[13] is { Flow: true, Choice.Target: > 0, AllowTravel: false } &&
                body.Sent[35] is { Private: true, Choice.Target: 0 }, "Private or flow privilege lost.");
            Check(body.Released.Contains(39), "Prior action remained held after revocation.");
            Console.WriteLine($"Guarded ticks=48 requests=1 clear_tick={clear} accepted_receipts={receipts} bound_exits={info.Exits.Length}");
        });

        test("False success from a replaced feed cannot reward an undispatched choice or yield", () =>
        {
            var nodes = installed.Components.Append(new NodeSpec("check.false_success", "bad", 1) { Domain = "feed" }).ToArray();
            var links = new[] { new LinkSpec("bad.witness", "gate.witness"), new LinkSpec("bad.claim", "sensor.body") };
            using var graph = RuntimeGraph.Compile(installed with { Components = nodes, Connections = links }, libraries);
            bool rejected = false, offered = false;
            for (int t = 0; t < 20; t++)
            {
                graph.Step();
                var values = graph.LastPublications().Select(p => p.Value).ToArray();
                var prior = values.OfType<ActivityFrame>().Single().Prior;
                var measured = values.OfType<MeasuredBody>().Single().Facts;
                rejected |= prior.Status == EvidenceStatus.Unseen;
                offered |= values.OfType<WorkResult>().Single().RequestPixels != 0;
                Check(prior.Status != EvidenceStatus.Accepted && !measured.Accepted && measured.PresentedTicket == 0 &&
                    values.OfType<WorkResult>().Single().State == ExitState.Idle, "Claim escaped the dispatch check.");
            }
            Check(rejected && offered && graph.Inspect().Faults.Length == 0, "Missing false claims or request.");
        });

        test("Stay nearby still allows stationary attention but never travel", () =>
        {
            var scene = Profile.Parse(File.ReadAllText(Path.Combine(profiles, "desktop.yaml")));
            var nodes = scene.Components.Select(n => n.Type == "scene.desktop"
                ? n with { Type = "checks.desktop", Name = "stay_local" } : n)
                .Append(new NodeSpec("boundary.body", "exit", 1)).ToArray();
            var sink = new Body();
            using var graph = RuntimeGraph.Compile(scene with { Components = nodes }, libraries);
            graph.BindSink(channel, sink);
            graph.Run(8);
            Check(sink.Sent.Values.Any(v => v.Choice.Target > 0) &&
                sink.Sent.Values.All(v => v.Kind == BodyIntentKind.Activity && !v.AllowTravel), "Bad stationary authority.");
        });

        foreach (string name in new[] { "dry", "inactive", "broken" })
            test($"No imaginary movement or reward when adapter is {name}", () =>
            {
                var adapter = name == "dry" ? null : new Body(name == "broken");
                using var graph = Make(adapter, respond: name != "inactive");
                int proposals = 0;
                for (int t = 0; t < 40; ++t)
                {
                    graph.Step();
                    var values = graph.LastPublications().Select(p => p.Value).ToArray();
                    if (values.OfType<BodyIntent>().Any()) proposals++;
                    Check(!values.OfType<MeasuredBody>().Any(b => b.Facts.Walking) &&
                        !values.OfType<ActivityWitness>().Any() &&
                        values.OfType<WorkResult>().Single().State == ExitState.Idle &&
                        values.OfType<ActivityFrame>().Single().Prior.Status != EvidenceStatus.Accepted,
                        "Dispatched request invented body evidence.");
                }
                Check(proposals > 0, "No proposals tested.");
                if (name == "broken")
                    Check(graph.Inspect().Exits.Single() is { Error: not null, Applied: 0, Withdrawn: 1 },
                        "Failed actuator retried or counted.");
            });

        foreach (string domain in new[] { "vision", "mind", "body", "perception", "feed", "focus" })
            test($"Whole machine isolates {domain} at a live handoff", () =>
            {
                var adapter = new Body();
                using var graph = Make(adapter, fail: domain);
                graph.Run(24);
                var info = graph.Inspect();
                Check(info.NextTick == 24 && info.Faults.Single().Domain == domain && info.State == "degraded",
                    "Expected a single isolated group.");
                if (domain == "vision")
                {
                    Check(adapter.Sent[10].Kind == BodyIntentKind.Yield && adapter.Sent[13].Choice.Target > 0,
                        "Losing region review also lost work sensing.");
                }
                else
                {
                    Check(adapter.Sent.Keys.SequenceEqual(new long[] { 0 }) &&
                        adapter.Released.SequenceEqual(new long[] { 1 }), "Leaked a proposal after dependency failure.");
                }
            });

        foreach (string name in new[] { "valid", "foreign", "old_control", "other_cell", "other_time", "late" })
            test($"Delayed review {name} requires renewed local evidence", () =>
            {
                using var graph = Make(new Body(), review: name);
                graph.Run(27);
                Check(graph.LastPublications().Select(p => p.Value).OfType<StageSense>().Single().Subject == default,
                    "Admitted a region without review.");
                graph.Step();
                var s = graph.LastPublications().Select(p => p.Value).OfType<StageSense>().Single();
                Check((s.Subject.Kind == SubjectKind.Region) == (name == "valid"), "Improper admission.");
                graph.Step();
                Check(graph.LastPublications().Select(p => p.Value).OfType<StageSense>().Single().Subject == default,
                    "Old review resurrected a vanished region.");
            });
    }
}

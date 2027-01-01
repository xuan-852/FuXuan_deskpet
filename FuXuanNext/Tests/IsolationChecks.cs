#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Next.Runtime;

namespace Next.Tests;

public static class IsolationChecks
{
    // One microsecond is ten clock units, so a budget cannot be compared to raw timestamps.
    private sealed class ManualClock : TimeProvider
    {
        private long _stamp;
        public override long TimestampFrequency => 10_000_000;
        public override long GetTimestamp() => _stamp;
        public void Advance(int microseconds) => _stamp += microseconds * 10L;
    }

    private static readonly List<string> Events = new();
    private static ManualClock _clock = new();

    private static NodeSpec Node(string name, string? domain = null, int budget = 0, string type = "relay") =>
        new("isocheck." + type, name, 1) { Domain = domain, BudgetUs = budget };

    private static LinkSpec To(string source, string target, string input = "now", string output = "value") =>
        new($"{source}.{output}", $"{target}.{input}");

    private static RuntimeGraph Build(NodeSpec[] nodes, params LinkSpec[] links) =>
        RuntimeGraph.Compile(new Profile(60, nodes, links), _clock, typeof(IsolationChecks).Assembly);

    private static void Reject(NodeSpec[] nodes, params LinkSpec[] links)
    {
        RuntimeGraph graph;
        try { graph = Build(nodes, links); }
        catch (ArgumentException) { return; }
        graph.Dispose();
        throw new InvalidOperationException("Invalid isolation plan compiled.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static int Value(RuntimeGraph graph, string node) =>
        (int)graph.LastPublications().Single(p => p.Port == node + ".value").Value;

    private static void StrictFailure(RuntimeGraph graph, Type expected)
    {
        try { graph.Step(); }
        catch (Exception error) when (error.GetBaseException().GetType() == expected)
        {
            Check(graph.Inspect().State == "faulted", "A strict fault did not stop the graph.");
            try { graph.Step(); }
            catch (ObjectDisposedException) { return; }
            throw new InvalidOperationException("A strict failure was retried.");
        }
        throw new InvalidOperationException("Expected a strict error.");
    }

    public static void Run(Action<string, Action> test)
    {
        void Case(string title, Action body) => test("Isolation " + title, () =>
        {
            Events.Clear();
            _clock = new ManualClock();
            try { body(); }
            finally { Events.Clear(); }
        });

        Case("group retreat hides current writes and retained values but honors the frozen snapshot", () =>
        {
            // Without domain grouping bProbe could run between aSource and zFailure.
            using var graph = Build([Node("zFailure", "vision"), Node("bProbe", type: "probe"),
                Node("aSource", "vision"), Node("required", type: "required"), Node("healthy", "sound")],
                To("aSource", "zFailure"), To("aSource", "bProbe"), To("aSource", "bProbe", "old"),
                To("aSource", "bProbe", "retained", "cache"), To("zFailure", "bProbe", "priorFailure"),
                To("aSource", "required"));
            var order = graph.Inspect().Order.Select(n => n.Spec.Name).ToList();
            Check(order.IndexOf("zFailure") == order.IndexOf("aSource") + 1 &&
                order.IndexOf("bProbe") > order.IndexOf("zFailure"), "Domain split in the execution plan.");

            foreach (var expected in new[] { new Snapshot(10, 90, -1, -1),
                new Snapshot(-1, -1, 10, 11), new Snapshot(-1, -1, -1, -1) })
            {
                graph.Step();
                var frame = graph.LastPublications();
                var seen = frame.Select(p => p.Value).OfType<Snapshot>().Single();
                Check(seen == expected, $"Unexpected data on tick {graph.NextTick - 1}: {seen}.");
                if (graph.NextTick > 1)
                    Check(frame.All(p => p.Port is "bProbe.seen" or "healthy.value"),
                        "Publication escaped a failed domain or its blocked required reader.");
            }
            var info = graph.Inspect();
            Check(info.State == "degraded" && info.NextTick == 3 &&
                info.Faults.Single() is { Domain: "vision", Node: "zFailure", Phase: "Tick", Tick: 1 },
                "The first fault was dropped, duplicated, or attributed to the wrong node.");
            Check(info.Order.Single(n => n.Spec.Name == "required") is { Executions: 1, Skipped: 2 } &&
                info.Order.Single(n => n.Spec.Name == "healthy").Executions == 3,
                "An unrelated domain stopped or a required reader reused the old value.");
            Check(Events.Count(e => e == "tick zFailure") == 2 && Events.Count(e => e == "tick aSource") == 2,
                "The failed domain ran again.");
        });

        Case("startup failure cleans only attempted starts, in reverse, and does not retry", () =>
        {
            using var graph = Build([Node("first", "vision"), Node("badStart", "vision"),
                Node("tail", "vision"), Node("healthy")], To("first", "badStart"), To("badStart", "tail"));
            graph.Run(3);
            Check(graph.Inspect().Faults.Single() is { Domain: "vision", Node: "badStart", Phase: "Start", Tick: 0 }
                && Value(graph, "healthy") == 12, "Start failure spread past its domain.");
            graph.Dispose();
            Check(Events.Where(e => !e.EndsWith(" healthy", StringComparison.Ordinal)).SequenceEqual(
                new[] { "start first", "start badStart", "stop badStart", "stop first" }),
                "Unstarted node touched, partial initialization leaked, or duplicate cleanup.");
        });

        Case("cleanup exceptions preserve the first error and do not stop healthy domains", () =>
        {
            using var graph = Build([Node("first", "vision"), Node("badStop", "vision"),
                Node("zFailure", "vision"), Node("healthy")], To("first", "badStop"), To("badStop", "zFailure"));
            graph.Run(4);
            var info = graph.Inspect();
            Check(info.State == "degraded" && info.Faults.Length == 2 &&
                info.Faults.Any(f => f is { Domain: "vision", Node: "zFailure", Phase: "Tick", Tick: 1 }) &&
                info.Faults.Any(f => f is { Domain: "vision", Node: "badStop", Phase: "Stop", Tick: 1 }) &&
                Value(graph, "healthy") == 13, "Missing cleanup fault or healthy continuation.");
            graph.Dispose();
            Check(Events.Where(e => e.StartsWith("stop ", StringComparison.Ordinal)).SequenceEqual(
                new[] { "stop zFailure", "stop badStop", "stop first", "stop healthy" }),
                "Unwind skipped a sibling or stopped a node twice.");
        });

        Case("an exact budget passes, one microsecond over withdraws all group writes", () =>
        {
            using var graph = Build([Node("front", "vision"), Node("timed", "vision", 100),
                Node("fallback")], To("front", "timed"), To("front", "fallback"));
            graph.Step();
            Check(Value(graph, "timed") == 11 && Value(graph, "fallback") == 11 &&
                graph.Inspect().Faults.Length == 0, "Exact budget treated as an overrun.");
            graph.Step();
            Check(graph.Inspect().Faults.Single() is
                { Domain: "vision", Node: "timed", Phase: "Tick", Tick: 1, Error: "TimeoutException" } &&
                graph.LastPublications().Single().Port == "fallback.value" && Value(graph, "fallback") == 11,
                "Timeout was ignored or published a partial frame.");
            Check(graph.Inspect().Budgets.Single() is { Node: "timed", LimitUs: 100, PeakUs: 101 },
                "Diagnostics lost the actual overrun or used raw clock units.");
            graph.Run(3);
            Check(Events.Count(e => e == "tick timed") == 2 && Value(graph, "fallback") == 14,
                "Timeout retried or disrupted later ticks.");
        });

        Case("unbudgeted work has no deadline", () =>
        {
            using var graph = Build([Node("timed", "vision")]);
            graph.Run(3);
            Check(graph.Inspect().Faults.Length == 0 && Value(graph, "timed") == 12, "Implicit budget applied.");
        });

        Case("strict node throwing still stops every group", () =>
        {
            using var graph = Build([Node("zFailure"), Node("healthy", "sound")]);
            graph.Step();
            StrictFailure(graph, typeof(ArithmeticException));
            Check(Events.Count(e => e == "stop healthy") == 1, "A strict fault leaked a live domain.");
        });

        Case("strict budget overruns still stop the graph", () =>
        {
            using var graph = Build([Node("timed", budget: 100)]);
            graph.Step();
            StrictFailure(graph, typeof(TimeoutException));
        });

        Case("a later strict failure unwinds healthy work without stopping quarantined nodes twice", () =>
        {
            using var graph = Build([Node("zFailure", "vision"), Node("strictLater"), Node("healthy", "sound")]);
            graph.Run(2);
            Check(graph.Inspect().State == "degraded", "First failure crossed a domain boundary.");
            StrictFailure(graph, typeof(ArithmeticException));
            Check(Events.Count(e => e == "stop zFailure") == 1 && Events.Count(e => e == "stop healthy") == 1,
                "Strict unwind skipped cleanup or stopped a quarantined component again.");
        });

        Case("two independent failures both reported while a strict survivor advances", () =>
        {
            using var graph = Build([Node("timed", "sound", 100), Node("zFailure", "vision"), Node("healthy")]);
            graph.Run(5);
            var faults = graph.Inspect().Faults;
            Check(faults.Length == 2 && faults.Select(f => f.Domain).Distinct().Count() == 2 &&
                Value(graph, "healthy") == 14, "Lost a same-tick domain fault or stopped healthy work.");
        });

        Case("programmatic plans cannot bypass budget or domain checks", () =>
        {
            Reject([Node("bad", budget: -1)]);
            Reject([Node("bad", "")]);
            Reject([Node("bad", "two words")]);
        });

        var path = new[] { To("a", "b"), To("b", "c") };
        var groups = new[] { Node("a", "vision"), Node("b", "sound"), Node("c", "vision") };
        Case("node DAG with an instantaneous domain cycle is rejected", () => Reject(groups, path));
        Case("a previous link breaks a domain cycle and retains its one-tick delay", () =>
        {
            using var graph = Build(groups, path[0], To("b", "c", "old"));
            graph.Step();
            Check(Value(graph, "c") == 10, "Read a same-tick observation as previous.");
            graph.Step();
            Check(Value(graph, "c") == 12, "Did not receive the previous observation across domains.");
        });
        Case("strict nodes on either side of a named group need not form one domain", () =>
        {
            using var graph = Build([Node("a"), Node("b", "sound"), Node("c")], path);
            graph.Step();
            Check(Value(graph, "c") == 12, "Strict chain around a group was reordered.");
        });

        var provider = Node("provider", "vision", type: "function");
        var caller = Node("caller", "vision", type: "caller");
        Case("a pure provider has no separate time budget", () =>
            Reject([provider with { BudgetUs = 100 }, caller]));
        Case("a query cannot cross domain boundaries", () =>
            Reject([provider, caller with { Domain = "sound" }]));
        Case("a strict caller cannot invoke an isolated provider", () =>
            Reject([provider, caller with { Domain = null }]));
        Case("all consumers must share the provider's domain", () =>
            Reject([provider, caller, caller with { Name = "strict", Domain = null }]));
        Case("a same-domain function runs only on its caller's clock", () =>
        {
            using var graph = Build([caller, provider, Node("healthy")]);
            graph.Run(3);
            Check(Value(graph, "caller") == 3 && graph.Inspect().Order.Single(n => n.QueryOnly).Executions == 3,
                "Query did not run once per consumer tick.");
        });
    }

    [Export("isocheck.relay")]
    public sealed class Relay : Component
    {
        private readonly Input<int> _now, _old;
        private readonly Output<int> _value, _cache;

        public Relay()
        {
            _now = In<int>("now", maxAge: 8, optional: true);
            _old = In<int>("old", maxAge: 8, optional: true, previous: true);
            _value = Out<int>("value");
            _cache = Out<int>("cache");
        }

        public override void Start()
        {
            Events.Add("start " + Instance);
            if (Instance == "badStart") throw new ArithmeticException("startup failure");
        }

        public override void Tick(long tick)
        {
            Events.Add("tick " + Instance);
            int result = _now.TryRead(out var n) || _old.TryRead(out n) ? n + 1 : 10 + (int)tick;
            _value.Write(result);
            if (tick == 0) _cache.Write(90);
            if (Instance == "timed") _clock.Advance(tick == 0 ? 100 : 101);
            if (Instance == "zFailure" && tick == 1) throw new ArithmeticException("tick failure");
            if (Instance == "strictLater" && tick == 2) throw new ArithmeticException("strict failure");
        }

        public override void Stop()
        {
            Events.Add("stop " + Instance);
            if (Instance == "badStop") throw new ArithmeticException("shutdown failure");
        }
    }

    private readonly record struct Snapshot(int Current, int Retained, int Previous, int PriorFailure);

    [Export("isocheck.probe")]
    public sealed class Probe : Component
    {
        private readonly Input<int> _current, _retained, _previous, _priorFailure;
        private readonly Output<Snapshot> _seen;

        public Probe()
        {
            _current = In<int>("now", maxAge: 8, optional: true);
            _retained = In<int>("retained", maxAge: 8, optional: true);
            _previous = In<int>("old", maxAge: 8, previous: true, optional: true);
            _priorFailure = In<int>("priorFailure", maxAge: 8, previous: true, optional: true);
            _seen = Out<Snapshot>("seen");
        }

        public override void Tick(long tick)
        {
            static int Read(Input<int> input) => input.TryRead(out var value) ? value : -1;
            _seen.Write(new Snapshot(Read(_current), Read(_retained), Read(_previous), Read(_priorFailure)));
        }
    }

    [Export("isocheck.required")]
    public sealed class Required : Component
    {
        private readonly Input<int> _input;
        public Required() => _input = In<int>("now", maxAge: 8);
        public override void Tick(long tick) => _input.Read();
    }

    [Export("isocheck.function")]
    public sealed class Function : FunctionProvider<int, int>
    {
        public Function() : base("/isocheck/function", "increment", Increment) { }
        private static int Increment(int value) => value + 1;
    }

    [Export("isocheck.caller")]
    public sealed class Caller : Component
    {
        private readonly IReadOnlyList<FunctionBinding<int, int>> _functions;
        private readonly Output<int> _result;
        public Caller()
        {
            _functions = Collect<int, int>("/isocheck/function");
            _result = Out<int>("value");
        }
        public override void Tick(long tick) => _result.Write(_functions.Single().Invoke((int)tick));
    }
}

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Next.Runtime;

namespace Next.Tests;

public static class CommitChecks
{
    private const string Main = "/commitcheck/main";
    private const string Spare = "/commitcheck/spare";
    private const string Signal = "/commitcheck/signal";

    private static NodeSpec Node(string kind, string name, string? domain = null) =>
        new("commitcheck." + kind, name, 1) { Domain = domain };

    private static RuntimeGraph Compile(NodeSpec[] nodes, params LinkSpec[] links) =>
        RuntimeGraph.Compile(new Profile(60, nodes, links), typeof(CommitChecks).Assembly);

    private static RuntimeGraph Build(string scenario = "source") =>
        Compile([Node("observer", "reader"), Node("producer", scenario)]);

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Feedback(RuntimeGraph graph, params int[] expected)
    {
        foreach (int value in expected)
        {
            graph.Step();
            var actual = (int)graph.LastPublications().Single(p => p.Port == "reader.seen").Value;
            Check(actual == value, $"Feedback tick {graph.NextTick - 1}: expected {value}, got {actual}.");
        }
    }

    public static void Run(Action<string, Action> test)
    {
        test("Commit unbound proposals never count as successful dispatch", () =>
        {
            using var graph = Build();
            Feedback(graph, -1, -1, -1);
            Check(graph.Inspect().Exits.Length == 0, "Graph invented an adapter.");
        });

        test("Commit dispatch is visible one tick later and stop withdraws once", () =>
        {
            using var graph = Build();
            var sink = new Sink<int>();
            graph.BindSink(Main, sink);
            Feedback(graph, -1, 0, 1);
            Check(sink.Applies.SequenceEqual(new[] { (0L, 0), (1L, 1), (2L, 2) }) &&
                graph.Inspect().Exits.Single() is { Applied: 3, Withdrawn: 0, Held: true, Source: "source.command" },
                "Wrong command, timestamp, or ownership.");
            graph.Dispose();
            graph.Dispose();
            Check(sink.Releases.SequenceEqual(new[] { 3L }) &&
                graph.Inspect().Exits.Single() is { Held: false, Withdrawn: 1, Error: null }, "Stop did not release once.");
        });

        test("Commit rejects duplicate channel, reused adapter, ordinary signal and wrong value type", () =>
        {
            using var graph = Build();
            var sink = new Sink<int>();
            Reject<ArgumentException>(() => graph.BindSink(Main, new Sink<long>()));
            Reject<ArgumentException>(() => graph.BindSink(Signal, sink));
            Reject<ArgumentException>(() => graph.BindSink("/commitcheck/missing", sink));
            graph.BindSink(Main, sink);
            Reject<ArgumentException>(() => graph.BindSink(Main, new Sink<int>()));
            Reject<ArgumentException>(() => graph.BindSink(Spare, sink));
            Check(graph.Inspect().Exits.Length == 1, "Invalid binding left a live exit.");
            graph.Step();
            Reject<InvalidOperationException>(() => graph.BindSink(Spare, new Sink<int>()));
        });

        test("Commit rejects ordinary signals remapped onto dispatch feedback", () =>
            Reject<ArgumentException>(() =>
            {
                using var graph = Compile([Node("producer", "p"), Node("observer", "r")],
                    new LinkSpec("p.signal", "r.prior"));
            }));

        foreach (string kind in new[] { "direct", "previous" })
            test($"Commit proposal cannot bypass dispatch with a {kind} input", () =>
                Reject<ArgumentException>(() =>
                {
                    using var graph = Compile([Node("producer", "p"), Node(kind, "reader")]);
                }));

        test("Commit later strict failure blocks the pending proposal and releases the old one", () =>
        {
            using var graph = Compile([Node("tail", "tail"), Node("producer", "writer")]);
            var sink = new Sink<int>();
            graph.BindSink(Main, sink);
            graph.Step();
            Reject<InvalidOperationException>(graph.Step);
            Check(graph.Inspect().State == "faulted" && sink.Applies.SequenceEqual(new[] { (0L, 0) }) &&
                sink.Releases.SequenceEqual(new[] { 1L }), "A partial strict step escaped to the adapter.");
        });

        test("Commit failed sibling retracts the group and preserves only prior dispatch", () =>
        {
            using var graph = Compile([Node("tail", "tail", "group"), Node("producer", "writer", "group"),
                Node("observer", "reader")]);
            var sink = new Sink<int>();
            graph.BindSink(Main, sink);
            Feedback(graph, -1, 0, -1, -1);
            Check(graph.Inspect().State == "degraded" && sink.Applies.SequenceEqual(new[] { (0L, 0) }) &&
                sink.Releases.SequenceEqual(new[] { 1L }), "A failed domain retained a live proposal.");
        });

        test("Commit gap releases once and a newly published old stamp never reactivates the sink", () =>
        {
            using var graph = Build("late");
            var sink = new Sink<int>();
            graph.BindSink(Main, sink);
            Feedback(graph, -1, 0, -1);
            Check(graph.LastPublications().Single(p => p.Port == "late.command") is { Tick: 2, Stamp: 1 },
                "Fixture did not actually publish an old sample.");
            Feedback(graph, -1, -1, 4);
            Check(sink.Applies.SequenceEqual(new[] { (0L, 0), (4L, 4), (5L, 5) }) &&
                sink.Releases.SequenceEqual(new[] { 1L }), "Stale delivery, repeated release or no recovery.");
        });

        test("Commit exception after partial Apply releases once, disables only that adapter", () =>
        {
            using var graph = Build();
            var broken = new Sink<int> { FailAt = 1 };
            var healthy = new Sink<int>();
            graph.BindSink(Main, broken);
            graph.BindSink(Spare, healthy);
            Feedback(graph, -1, 0, -1, -1);
            var report = graph.Inspect();
            Check(report.State == "degraded" && report.Exits.Single(x => x.Channel == Main) is
                { Applied: 1, Withdrawn: 1, Held: false, Error: "Apply/ArithmeticException" } &&
                broken.Applies.Count == 2 && broken.Releases.SequenceEqual(new[] { 1L }) &&
                healthy.Applies.Count == 4 && healthy.Releases.Count == 0, "Broken sink leaked into healthy work.");
        });

        foreach (bool failApply in new[] { false, true })
            test($"Commit failed withdrawal remains unresolved without retries, Apply fault={failApply}", () =>
            {
                using var graph = Build(failApply ? "source" : "late");
                var sink = new Sink<int> { FailAt = failApply ? 1 : -1, FailRelease = true };
                graph.BindSink(Main, sink);
                Feedback(graph, -1, 0, -1, -1, -1);
                Check(graph.Inspect().State == "degraded", "Failed withdrawal was hidden.");
                graph.Dispose();
                var exit = graph.Inspect().Exits.Single();
                Check(exit is { Applied: 1, Withdrawn: 0, Held: true, Error: not null } &&
                    exit.Error.Contains("Withdraw/", StringComparison.Ordinal) &&
                    exit.Error.Contains("Apply/", StringComparison.Ordinal) == failApply &&
                    sink.Applies.Count == (failApply ? 2 : 1) && sink.Releases.SequenceEqual(new[] { 1L }),
                    "Lost adapter fault, false success or repeated side effect.");
            });
    }

    private sealed class Sink<T> : ICommitSink<T> where T : unmanaged
    {
        internal readonly List<(long, T)> Applies = new();
        internal readonly List<long> Releases = new();
        internal long FailAt = -1;
        internal bool FailRelease;

        public void Apply(long tick, T proposal)
        {
            Applies.Add((tick, proposal));
            if (tick == FailAt) throw new ArithmeticException("Partial application.");
        }

        public void Withdraw(long tick)
        {
            Releases.Add(tick);
            if (FailRelease) throw new InvalidOperationException("Release not confirmed.");
        }
    }

    [Export("commitcheck.producer")]
    public sealed class Producer : Component
    {
        private readonly Output<int> _command, _spare, _signal;
        public Producer()
        {
            _command = Propose<int>("command", Main);
            _spare = Propose<int>("other", Spare);
            _signal = Out<int>("signal", Signal);
        }
        public override void Tick(long tick)
        {
            _signal.Write((int)tick);
            _spare.Write(100 + (int)tick);
            if (Instance == "late" && tick is >= 1 and <= 3)
            {
                if (tick == 2) Check(_command.TryWrite(55, 1), "Delayed sample rejected before commit.");
                return;
            }
            _command.Write((int)tick);
        }
    }

    [Export("commitcheck.observer")]
    public sealed class Observer : Component
    {
        private readonly Input<int> _prior;
        private readonly Output<int> _seen;
        public Observer()
        {
            _prior = Dispatched<int>("prior", Main);
            _seen = Out<int>("seen");
        }
        public override void Tick(long tick) => _seen.Write(_prior.TryRead(out int value) ? value : -1);
    }

    [Export("commitcheck.tail")]
    public sealed class Tail : Component
    {
        private readonly Input<int> _signal;
        public Tail() => _signal = In<int>("trigger", Signal);
        public override void Tick(long tick)
        {
            if (_signal.Read() == 1) throw new ArithmeticException("Fault after proposal.");
        }
    }

    [Export("commitcheck.direct")]
    public sealed class Direct : Component
    {
        public Direct() => In<int>("raw", Main);
        public override void Tick(long tick) { }
    }

    [Export("commitcheck.previous")]
    public sealed class Previous : Component
    {
        public Previous() => In<int>("raw", Main, maxAge: 1, previous: true);
        public override void Tick(long tick) { }
    }
}

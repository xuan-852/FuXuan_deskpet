using System;
using System.Collections.Generic;
using System.Linq;
using Next.Runtime;

namespace Next.Tests;

internal static class FaultChecks
{
    internal static readonly List<string> Stopped = new();

    private static RuntimeGraph Build(NodeSpec[] nodes, params LinkSpec[] links) =>
        RuntimeGraph.Compile(new Profile(60, nodes, links), typeof(FaultChecks).Assembly);
    private static NodeSpec Node(string type, string name = "test", int period = 1) =>
        new("checks." + type, name, period);
    private static void Throws<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T error) when (error.Message.Contains(message, StringComparison.OrdinalIgnoreCase)) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name} containing '{message}'.");
    }

    internal static void Run(Action<string, Action> test)
    {
        test("Start fault also cleans partially initialized instance", () =>
        {
            Stopped.Clear();
            using var graph = Build([Node("lifecycle", "a"), Node("lifecycle", "badstart"), Node("lifecycle", "z")]);
            Throws<InvalidOperationException>(graph.Step, "badstart.Start");
            if (!Stopped.SequenceEqual(new[] { "badstart", "a" })) throw new Exception("Partial startup leaked.");
            Throws<ObjectDisposedException>(graph.Step, "");
        });
        test("Stop fault cannot skip other cleanup", () =>
        {
            Stopped.Clear();
            using var graph = Build([Node("lifecycle", "a"), Node("lifecycle", "badstop"), Node("lifecycle", "z")]);
            graph.Step();
            Throws<AggregateException>(graph.Dispose, "badstop.Stop");
            if (!Stopped.SequenceEqual(new[] { "z", "badstop", "a" })) throw new Exception("Incomplete stop.");
        });
        test("Double write rolls back pending values and fault invalidates frame", () =>
        {
            using var graph = Build([Node("source", "a"), Node("double", "b")]);
            graph.Step();
            Throws<InvalidOperationException>(graph.Step, "duplicate write");
            var report = graph.Inspect();
            if (report.State != "faulted" || report.NextTick != 1 ||
                report.Order[1].Outputs.Single().Writes != 1) throw new Exception("Partial commit.");
            Throws<InvalidOperationException>(() => graph.LastPublications(), "faulted");
        });
        test("Duplicate port and post-construction port rejected", () =>
        {
            Throws<ArgumentException>(() => Build([Node("duplicate")]), "duplicate port");
            using var graph = Build([Node("dynamic")]);
            Throws<InvalidOperationException>(graph.Step, "declarations are closed");
        });
        test("Late and future stamps cannot masquerade as fresh data", () =>
        {
            using var graph = Build([Node("timestamp"), Node("slow", "reader")], new LinkSpec("test.out", "reader.value"));
            graph.Run(6);
            var report = graph.Inspect();
            if (report.Order[0].Outputs.Single() is not { Rejected: 3, Writes: 2, Stamp: 2, PublishedAt: 4 } ||
                report.Order[1].Inputs.Single() is not { Missing: 1, Expired: 3, Reads: 2 })
                throw new Exception("Lost acquisition time.");
        });
        test("Required feedback without any seed cannot boot", () =>
            Throws<ArgumentException>(() => Build([Node("unseeded")]), "lacks a seed"));
        test("Previous sample impossible under selected clock periods", () =>
            Throws<ArgumentException>(() => Build([Node("source", "src", 2), Node("snapshot", "dst", 2)],
                new LinkSpec("src.value", "dst.value"), new LinkSpec("src.value", "dst.older")), "Unreachable previous"));
        test("Mutually exclusive fresh windows are visible as a stalled node", () =>
        {
            using var graph = Build([Node("source", "src", 2), Node("join", "join")],
                new LinkSpec("src.value", "join.newer"), new LinkSpec("src.value", "join.older"));
            graph.Run(10);
            var report = graph.Inspect();
            if (report.Order[1].Skipped != 10 || !report.Warnings.Any(w => w.Contains("all scheduled")))
                throw new Exception("No stall diagnosis.");
        });
        test("Explicit remapping records the actual channel", () =>
        {
            using var graph = Build([Node("source", "src"), Node("listener", "listener"), Node("timestamp", "other")],
                new LinkSpec("other.out", "listener.time"));
            var input = graph.Inspect().Order.Single(n => n.Spec.Name == "listener").Inputs.Single();
            if (input is not { Channel: "clock", Source: "other.out", SourceChannel: "signed", Explicit: true })
                throw new Exception("Missing remapping information.");
        });
        test("Unknown ports and reversed links fail before startup", () =>
        {
            var pair = new[] { Node("source", "src"), Node("sink", "dst") };
            Throws<ArgumentException>(() => Build(pair, new LinkSpec("dst.value", "src.value")), "Unknown output");
            Throws<ArgumentException>(() => Build(pair, new LinkSpec("src.value", "dst.bad")), "Unknown input");
        });
    }
}

[Export("checks.lifecycle")]
public sealed class Lifecycle : Component
{
    public override void Start() { if (Instance == "badstart") throw new Exception("start failure"); }
    public override void Tick(long tick) { }
    public override void Stop()
    {
        FaultChecks.Stopped.Add(Instance);
        if (Instance == "badstop") throw new Exception("stop failure");
    }
}

[Export("checks.double")]
public sealed class DuplicateWrite : Component
{
    private readonly Output<int> _port;
    public DuplicateWrite() => _port = Out<int>("out");
    public override void Tick(long tick)
    {
        _port.Write(1);
        if (tick > 0) _port.Write(2);
    }
}

[Export("checks.duplicate")]
public sealed class DuplicatePort : Component
{
    public DuplicatePort() { In<int>("port"); Out<long>("port"); }
    public override void Tick(long tick) { }
}

[Export("checks.dynamic")]
public sealed class DynamicPort : Component
{
    public override void Tick(long tick) => Out<int>("newPort");
}

[Export("checks.timestamp")]
public sealed class Timestamp : Component
{
    private readonly Output<long> _port;
    public Timestamp() => _port = Out<long>("out", "signed");
    public override void Tick(long tick)
    {
        if (tick == 0) _port.TryWrite(0, 10);
        if (tick == 1) _port.Write(10);
        if (tick == 2) _port.TryWrite(42, 1);
        if (tick == 3) _port.TryWrite(42, 0);
        if (tick == 4) _port.TryWrite(20, 2);
    }
}

[Export("checks.join")]
public sealed class ImpossibleJoin : Component
{
    public ImpossibleJoin()
    {
        In<long>("newer");
        In<long>("older", maxAge: 1, previous: true);
    }
    public override void Tick(long tick) => throw new Exception("No overlapping windows.");
}

[Export("checks.unseeded")]
public sealed class Unseeded : Component
{
    public Unseeded() { In<int>("prior", "self", maxAge: 1, previous: true); Out<int>("now", "self"); }
    public override void Tick(long tick) { }
}

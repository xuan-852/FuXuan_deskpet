#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Next.Runtime;

namespace Next.Tests;

public static class ContractChecks
{
    private static NodeSpec Node(string type, string name, int period = 1) =>
        new("checks." + type, name, period);

    private static RuntimeGraph Compile(NodeSpec[] nodes, params LinkSpec[] links) =>
        RuntimeGraph.Compile(new Profile(60, nodes, links), typeof(ContractChecks).Assembly);

    private static void Reject(NodeSpec[] nodes, params LinkSpec[] links)
    {
        RuntimeGraph graph;
        try { graph = Compile(nodes, links); }
        catch (Exception) { return; }
        graph.Dispose();
        throw new InvalidOperationException("An invalid profile compiled successfully.");
    }

    private static void MustFail(Action action)
    {
        try { action(); }
        catch (Exception) { return; }
        throw new InvalidOperationException("Expected a runtime error.");
    }

    private static void Expect(params string[] entries)
    {
        if (!CheckTrace.Events.SequenceEqual(entries))
            throw new InvalidOperationException(
                $"Expected [{string.Join(", ", entries)}], got [{string.Join(", ", CheckTrace.Events)}].");
    }

    public static void Run(Action<string, Action> test)
    {
        void Case(string name, Action body) => test(name, () =>
        {
            CheckTrace.Clear();
            try { body(); }
            finally { CheckTrace.Clear(); }
        });

        var source = Node("source", "src");
        var sink = Node("sink", "dst");
        var link = new LinkSpec("src.value", "dst.value");

        Case("Reject an unknown export", () => Reject([Node("unknown", "x")]));
        Case("Reject a duplicate instance name", () => Reject([source, Node("optional", "src")]));
        Case("Reject a zero period", () => Reject([Node("source", "src", 0)]));
        Case("Port names alone cannot bind a required input", () => Reject([source, sink]));
        Case("Reject an explicit link across value types", () =>
            Reject([source, Node("incompatible", "dst")], link));
        Case("Reject two outputs on the same channel", () =>
            Reject([source, Node("source", "other"), Node("listener", "dst")]));
        Case("Reject two explicit producers on one input", () =>
            Reject([source, Node("relay", "r"), sink],
                new LinkSpec("src.value", "r.input"), link, new LinkSpec("r.result", "dst.value")));
        Case("Reject an instantaneous dependency cycle", () =>
            Reject([Node("relay", "a"), Node("relay", "b")],
                new LinkSpec("a.result", "b.input"), new LinkSpec("b.result", "a.input")));
        Case("Reject previous with zero age allowance", () =>
            Reject([source, Node("bad_previous", "dst")], link));

        Case("Explicit fan-out runs after the writer and skips stale frames", () =>
        {
            using var graph = Compile([sink, Node("sink", "second"), Node("source", "src", 2)],
                link, new LinkSpec("src.value", "second.value"));
            graph.Run(4);
            Expect("0=10", "0=10", "2=12", "2=12");
        });
        Case("Channel binding orders the producer even with a different port name", () =>
        {
            using var graph = Compile([Node("listener", "dst"), source]);
            graph.Run(3);
            Expect("0=10", "1=11", "2=12");
        });
        Case("Required age is inclusive in global ticks across different periods", () =>
        {
            using var graph = Compile([Node("source", "src", 3), Node("slow", "dst", 2)], link);
            graph.Run(9);
            Expect("0=10", "4=13", "6=16");
        });
        Case("Optional input can remain unconnected", () =>
        {
            using var graph = Compile([Node("optional", "dst")]);
            graph.Run(2);
            Expect("0=none", "1=none");
        });
        Case("Optional expiry hides stale data without skipping the consumer", () =>
        {
            using var graph = Compile([Node("optional", "dst"), Node("source", "src", 3)], link);
            graph.Run(5);
            Expect("0=10", "1=10", "2=none", "3=13", "4=13");
        });
        Case("Previous sees the last commit despite a same-tick write", () =>
        {
            using var graph = Compile([source, Node("snapshot", "dst")], link,
                new LinkSpec("src.value", "dst.older"));
            graph.Run(3);
            Expect("0=10/none", "1=11/10", "2=12/11");
        });
        Case("Delayed feedback seeds once and advances on each commit", () =>
        {
            using var graph = Compile([Node("relay", "r"), Node("feedback", "f")],
                new LinkSpec("r.result", "f.older"), new LinkSpec("f.next", "r.input"));
            graph.Run(4);
            Expect("0=2", "1=6", "2=14", "3=30");
        });
        Case("Ports reject use outside Tick and Dispose stops in reverse order", () =>
        {
            using (var graph = Compile([Node("owner", "src"), Node("client", "dst")], link))
            {
                graph.Run(1);
                Expect("start src", "start dst", "0=10");
                var read = CheckTrace.ReadAgain ?? throw new InvalidOperationException("Missing reader.");
                var write = CheckTrace.WriteAgain ?? throw new InvalidOperationException("Missing writer.");
                MustFail(read);
                MustFail(write);
            }
            Expect("start src", "start dst", "0=10", "stop dst", "stop src");
        });
        Case("Tick faults unwind immediately and Dispose never stops twice", () =>
        {
            using (var graph = Compile([Node("owner", "src"), Node("client", "dst")], link))
            {
                MustFail(() => graph.Run(4));
                Expect("start src", "start dst", "0=10", "1=11", "stop dst", "stop src");
            }
            Expect("start src", "start dst", "0=10", "1=11", "stop dst", "stop src");
        });
    }
}

internal static class CheckTrace
{
    internal static readonly List<string> Events = new();
    internal static Action? ReadAgain;
    internal static Action? WriteAgain;

    internal static void Clear()
    {
        Events.Clear();
        ReadAgain = null;
        WriteAgain = null;
    }
}

[Export("checks.source")]
public sealed class CheckSource : Component
{
    private readonly Output<long> _value;
    public CheckSource() => _value = Out<long>("value", channel: "clock");
    public override void Tick(long tick) => _value.Write(10 + tick);
}

[Export("checks.sink")]
public sealed class CheckSink : Component
{
    private readonly Input<long> _value;
    public CheckSink() => _value = In<long>("value");
    public override void Tick(long tick) => CheckTrace.Events.Add($"{tick}={_value.Read()}");
}

[Export("checks.listener")]
public sealed class CheckListener : Component
{
    private readonly Input<long> _time;
    public CheckListener() => _time = In<long>("time", channel: "clock");
    public override void Tick(long tick) => CheckTrace.Events.Add($"{tick}={_time.Read()}");
}

[Export("checks.incompatible")]
public sealed class CheckIncompatible : Component
{
    private readonly Input<double> _value;
    public CheckIncompatible() => _value = In<double>("value");
    public override void Tick(long tick) => _value.Read();
}

[Export("checks.bad_previous")]
public sealed class CheckBadPrevious : Component
{
    public CheckBadPrevious() => In<long>("value", maxAge: 0, previous: true);
    public override void Tick(long tick) { }
}

[Export("checks.slow")]
public sealed class CheckSlow : Component
{
    private readonly Input<long> _value;
    public CheckSlow() => _value = In<long>("value", maxAge: 1);
    public override void Tick(long tick) => CheckTrace.Events.Add($"{tick}={_value.Read()}");
}

[Export("checks.optional")]
public sealed class CheckOptional : Component
{
    private readonly Input<long> _value;
    public CheckOptional() => _value = In<long>("value", maxAge: 1, optional: true);
    public override void Tick(long tick) => CheckTrace.Events.Add(
        _value.TryRead(out var value) ? $"{tick}={value}" : $"{tick}=none");
}

[Export("checks.snapshot")]
public sealed class CheckSnapshot : Component
{
    private readonly Input<long> _value;
    private readonly Input<long> _older;
    public CheckSnapshot()
    {
        _value = In<long>("value");
        _older = In<long>("older", maxAge: 1, optional: true, previous: true);
    }
    public override void Tick(long tick)
    {
        var prior = _older.TryRead(out var old) ? old.ToString() : "none";
        CheckTrace.Events.Add($"{tick}={_value.Read()}/{prior}");
    }
}

[Export("checks.feedback")]
public sealed class CheckFeedback : Component
{
    private readonly Input<long> _older;
    private readonly Output<long> _next;
    public CheckFeedback()
    {
        _older = In<long>("older", maxAge: 1, optional: true, previous: true);
        _next = Out<long>("next");
    }
    public override void Tick(long tick) => _next.Write(_older.TryRead(out var old) ? old + 1 : 1);
}

[Export("checks.relay")]
public sealed class CheckRelay : Component
{
    private readonly Input<long> _input;
    private readonly Output<long> _result;
    public CheckRelay()
    {
        _input = In<long>("input");
        _result = Out<long>("result");
    }
    public override void Tick(long tick)
    {
        var doubled = _input.Read() * 2;
        _result.Write(doubled);
        CheckTrace.Events.Add($"{tick}={doubled}");
    }
}

[Export("checks.owner")]
public sealed class CheckOwner : Component
{
    private readonly Output<long> _value;
    public CheckOwner() => _value = Out<long>("value");
    public override void Start() => CheckTrace.Events.Add("start src");
    public override void Tick(long tick)
    {
        _value.Write(10 + tick);
        CheckTrace.WriteAgain = () => _value.Write(99);
    }
    public override void Stop() => CheckTrace.Events.Add("stop src");
}

[Export("checks.client")]
public sealed class CheckClient : Component
{
    private readonly Input<long> _value;
    public CheckClient() => _value = In<long>("value");
    public override void Start() => CheckTrace.Events.Add("start dst");
    public override void Tick(long tick)
    {
        CheckTrace.Events.Add($"{tick}={_value.Read()}");
        CheckTrace.ReadAgain = () => _value.Read();
        if (tick == 1) throw new InvalidOperationException("Intentional consumer fault.");
    }
    public override void Stop() => CheckTrace.Events.Add("stop dst");
}

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Next.Runtime;

namespace Next.Tests;

public static class QueryChecks
{
    private const string Group = "/checks/rules";
    private const string Other = "/checks/other";
    private static NodeSpec Node(string type, string name, int period = 1) =>
        new("querycheck." + type, name, period);

    private static RuntimeGraph Compile(params NodeSpec[] nodes) =>
        RuntimeGraph.Compile(new Profile(60, nodes, []), typeof(QueryChecks).Assembly);

    private static void Reject(string reason, params NodeSpec[] nodes)
    {
        RuntimeGraph graph;
        try { graph = Compile(nodes); }
        catch (ArgumentException ex) when (ex.Message.Contains(reason, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        graph.Dispose();
        throw new InvalidOperationException($"Expected assembly to reject {reason}.");
    }

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static void Denied(FunctionBinding<int, int> binding)
    {
        try { binding.Invoke(1); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("A query escaped its consumer's Tick.");
    }

    public static void Run(Action<string, Action> test)
    {
        var add = Node("add", "zAdder");
        var scale = Node("scale", "bScaler");
        var client = Node("fold", "aClient");

        test("Query rejects an empty group", () => Reject("missing query", client));
        test("Query rejects an orphan group even alongside a connected one", () =>
            Reject("no consumer", client, add, Node("other", "alone")));
        test("Query rejects duplicate keys under different instance names", () =>
            Reject("duplicate provider", add, client, Node("add", "another")));
        test("Query checks every request type in a group", () =>
            Reject("type mismatch", add, client, Node("wide_input", "bad")));
        test("Query checks every result type in a group", () =>
            Reject("type mismatch", client, add, Node("wide_output", "bad")));
        test("Query provider cannot have an independent clock", () =>
            Reject("period", client, add with { Period = 2 }));
        test("Query provider cannot declare a signal output", () =>
            Reject("signal ports", client, Node("mixed", "bad")));
        test("Query rejects a captured delegate", () =>
            Reject("static method", client, Node("captured", "bad")));
        test("Query rejects a multicast of static methods", () =>
            Reject("static method", client, Node("multicast", "bad")));
        test("Query cannot be collected twice by the same component", () =>
            Reject("duplicate query", add, Node("duplicate", "bad")));

        test("Query folds by ordinal key regardless of declaration or instance order", () =>
        {
            foreach (var nodes in new[] { new[] { client, scale, add }, new[] { add, scale, client } })
            {
                using var graph = Compile(nodes);
                var order = graph.Inspect().Order;
                Check(order.Length == 3 && order[^1].Spec == client &&
                    order.Take(2).All(n => n.QueryOnly && n.Executions == 0),
                    "Provider order or initial count is wrong.");
                var before = order[^1].Queries;
                Check(before.SequenceEqual(new[] { new QueryInfo(Group, "alpha", "zAdder", 0),
                    new QueryInfo(Group, "omega", "bScaler", 0) }), "Incorrect query bindings.");
                graph.Step();
                var result = graph.LastPublications().Single();
                Check(result.Port == "aClient.result" && result.Value.Equals(15),
                    "Expected (2 + 1) * 5, not 2 * 5 + 1.");
                Check(graph.Inspect().Order.All(n => n.Executions == 1) && before.All(q => q.Calls == 0),
                    "Query counts or snapshot isolation are wrong.");
            }
        });

        test("Query keys are scoped to channels", () =>
        {
            using var graph = Compile(Node("both", "client"), add, Node("other", "offset"));
            graph.Step();
            Check(graph.LastPublications().Single().Value.Equals(3 - 102), "Groups leaked into each other.");
            var queries = graph.Inspect().Order.Single(n => !n.QueryOnly).Queries;
            Check(queries.Length == 2 && queries.Contains(new QueryInfo(Group, "alpha", "zAdder", 1)) &&
                queries.Contains(new QueryInfo(Other, "alpha", "offset", 1)), "Missing channel or provider identity.");
        });

        test("Query counts calls per consumer and sums calls across different periods", () =>
        {
            using var graph = Compile(Node("twice", "slow", 2), client, add);
            graph.Run(5);
            var nodes = graph.Inspect().Order.ToDictionary(n => n.Spec.Name);
            Check(nodes["aClient"].Executions == 5 && nodes["aClient"].Queries.Single().Calls == 5,
                "Expected one invocation on every step.");
            Check(nodes["slow"].Executions == 3 && nodes["slow"].Queries.Single().Calls == 6,
                "Expected two invocations each on ticks 0, 2 and 4.");
            Check(nodes["zAdder"] is { QueryOnly: true, Executions: 11, Skipped: 0 },
                "Provider was independently scheduled or consumer counts were shared.");
        });

        test("Query invocation requires the owning Tick, including Start, Stop and peer calls", () =>
        {
            try
            {
                using var graph = Compile(add, Node("owner", "owner"), Node("peer", "peer"));
                graph.Step();
                var binding = Saved ?? throw new InvalidOperationException("No saved binding.");
                Denied(binding);
                graph.Dispose();
                Denied(binding);
                Check(binding.Calls == 1 && binding.Export == "querycheck.add" &&
                    graph.Inspect().Order.Single(n => n.QueryOnly).Executions == 1,
                    "Out-of-scope calls were counted or provider export changed.");
            }
            finally { Saved = null; }
        });

        test("Query provider cannot borrow the caller's signal port and Tick resumes after invocation", () =>
        {
            using var graph = Compile(Node("probe", "probe"), Node("guard", "caller"));
            graph.Step();
            var publication = graph.LastPublications().Single();
            Check(publication.Port == "caller.result" && publication.Value.Equals(3),
                "Provider wrote through the caller's port or the caller could not resume.");
        });

        test("Query restores caller port access after a caught evaluation error", () =>
        {
            using var graph = Compile(Node("fault", "fault"), Node("guard", "caller"));
            graph.Step();
            Check(graph.LastPublications().Single().Value.Equals(-1) &&
                graph.Inspect().Order.Single(n => n.QueryOnly).Executions == 0,
                "Fallback failed or a failed query was counted.");
        });

        test("Query faults stop the graph and never count as successful calls", () =>
        {
            using var graph = Compile(client, Node("fault", "fault"));
            try { graph.Step(); }
            catch (InvalidOperationException ex) when (ex.GetBaseException() is ArithmeticException)
            {
                var info = graph.Inspect();
                Check(info.State == "faulted" && info.Order.All(n => n.Executions == 0) &&
                    info.Order.Single(n => !n.QueryOnly).Queries.Single().Calls == 0,
                    "Failed invocation counted as a success.");
                return;
            }
            throw new InvalidOperationException("Provider error did not reach the host.");
        });
    }

    private static int Increment(int value) => value + 1;

    [Export("querycheck.add")]
    public sealed class Add : FunctionProvider<int, int>
    {
        public Add() : base(Group, "alpha", Increment) { }
    }

    [Export("querycheck.scale")]
    public sealed class Scale : FunctionProvider<int, int>
    {
        public Scale() : base(Group, "omega", Multiply) { }
        private static int Multiply(int value) => value * 5;
    }

    [Export("querycheck.other")]
    public sealed class Offset : FunctionProvider<int, int>
    {
        public Offset() : base(Other, "alpha", Shift) { }
        private static int Shift(int value) => value + 100;
    }

    [Export("querycheck.wide_input")]
    public sealed class WideInput : FunctionProvider<long, int>
    {
        public WideInput() : base(Group, "bad", Reduce) { }
        private static int Reduce(long value) => (int)value;
    }

    [Export("querycheck.wide_output")]
    public sealed class WideOutput : FunctionProvider<int, long>
    {
        public WideOutput() : base(Group, "bad", Widen) { }
        private static long Widen(int value) => value;
    }

    [Export("querycheck.mixed")]
    public sealed class Mixed : FunctionProvider<int, int>
    {
        public Mixed() : base(Group, "bad", Increment) => Out<int>("signal");
    }

    [Export("querycheck.captured")]
    public sealed class Captured : FunctionProvider<int, int>
    {
        public Captured() : base(Group, "bad", Create()) { }
        private static Func<int, int> Create()
        {
            int offset = 0;
            return value => value + offset++;
        }
    }

    [Export("querycheck.multicast")]
    public sealed class Multicast : FunctionProvider<int, int>
    {
        public Multicast() : base(Group, "bad", Create()) { }
        private static Func<int, int> Create()
        {
            Func<int, int> function = Increment;
            function += Increment;
            return function;
        }
    }

    [Export("querycheck.fault")]
    public sealed class Fault : FunctionProvider<int, int>
    {
        public Fault() : base(Group, "throw", Fail) { }
        private static int Fail(int value) => throw new ArithmeticException("Intentional query failure.");
    }

    // Simulate a broken plugin that retained the caller's output despite the value-only API.
    private static Output<int>? Borrowed;

    [Export("querycheck.probe")]
    public sealed class Probe : FunctionProvider<int, int>
    {
        public Probe() : base(Group, "probe", AttemptWrite) { }
        private static int AttemptWrite(int request)
        {
            var output = Borrowed ?? throw new InvalidOperationException("Missing borrowed port.");
            try { output.Write(99); }
            catch (InvalidOperationException) { return request + 1; }
            throw new InvalidOperationException("Query ran with the caller's port privileges.");
        }
    }

    [Export("querycheck.guard")]
    public sealed class Guard : Component
    {
        private readonly IReadOnlyList<FunctionBinding<int, int>> _rules;
        private readonly Output<int> _result;
        public Guard()
        {
            _rules = Collect<int, int>(Group);
            _result = Out<int>("result");
        }
        public override void Tick(long tick)
        {
            Borrowed = _result;
            try { _result.Write(_rules.Single().Invoke(2)); }
            catch (Exception ex) when (ex.GetBaseException() is ArithmeticException) { _result.Write(-1); }
            finally { Borrowed = null; }
        }
    }

    [Export("querycheck.duplicate")]
    public sealed class Duplicate : Component
    {
        public Duplicate()
        {
            Collect<int, int>(Group);
            Collect<int, int>(Group);
        }
        public override void Tick(long tick) { }
    }

    [Export("querycheck.fold")]
    public sealed class Fold : Component
    {
        private readonly IReadOnlyList<FunctionBinding<int, int>> _rules;
        private readonly Output<int> _result;
        public Fold()
        {
            _rules = Collect<int, int>(Group);
            _result = Out<int>("result");
        }
        public override void Tick(long tick)
        {
            int value = 2;
            foreach (var rule in _rules) value = rule.Invoke(value);
            _result.Write(value);
        }
    }

    [Export("querycheck.both")]
    public sealed class Both : Component
    {
        private readonly IReadOnlyList<FunctionBinding<int, int>> _left;
        private readonly IReadOnlyList<FunctionBinding<int, int>> _right;
        private readonly Output<int> _result;
        public Both()
        {
            _left = Collect<int, int>(Group);
            _right = Collect<int, int>(Other);
            _result = Out<int>("result");
        }
        public override void Tick(long tick) => _result.Write(_left.Single().Invoke(2) - _right.Single().Invoke(2));
    }

    [Export("querycheck.twice")]
    public sealed class Twice : Component
    {
        private readonly IReadOnlyList<FunctionBinding<int, int>> _rules;
        public Twice() => _rules = Collect<int, int>(Group);
        public override void Tick(long tick)
        {
            var rule = _rules.Single();
            Check(rule.Invoke(rule.Invoke(0)) == 2, "Second invocation failed.");
        }
    }

    // Intentionally leaked only for the lifetime of the ownership check.
    private static FunctionBinding<int, int>? Saved;

    [Export("querycheck.owner")]
    public sealed class Owner : Component
    {
        private readonly IReadOnlyList<FunctionBinding<int, int>> _rules;
        private readonly Output<int> _ready;
        public Owner()
        {
            _rules = Collect<int, int>(Group);
            _ready = Out<int>("ready", "/checks/ready");
        }
        public override void Start() => Denied(_rules.Single());
        public override void Tick(long tick)
        {
            Saved = _rules.Single();
            _ready.Write(Saved.Invoke(0));
        }
        public override void Stop() => Denied(_rules.Single());
    }

    [Export("querycheck.peer")]
    public sealed class Peer : Component
    {
        private readonly Input<int> _ready;
        public Peer() => _ready = In<int>("ready", "/checks/ready");
        public override void Tick(long tick)
        {
            Check(_ready.Read() == 1, "Owner did not finish.");
            Denied(Saved ?? throw new InvalidOperationException("Missing ownership probe."));
        }
    }
}

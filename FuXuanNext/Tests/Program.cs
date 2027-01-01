using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Next.Contracts;
using Next.Runtime;

namespace Next.Tests;

internal static class Program
{
    private static int Main(string[] args)
    {
        int passed = 0, failed = 0;
        void Test(string name, Action execute)
        {
            try { execute(); passed++; }
            catch (Exception ex) { failed++; Console.Error.WriteLine($"FAIL {name}: {ex}"); }
        }

        ProfileChecks.Run(Test);
        PhaseChecks.Run(Test);
        ContractChecks.Run(Test);
        FaultChecks.Run(Test);
        IsolationChecks.Run(Test);
        CommitChecks.Run(Test);
        SlowJobChecks.Run(Test);
        QueryChecks.Run(Test);
        var plugins = Catalog.Names.Select(name => Assembly.Load(name)).ToArray();
        EvidenceChecks.Run(Test, plugins);
        ActivityChecks.Run(Test, plugins, args[0]);
        WorkChecks.Run(Test, plugins, args[0]);
        WorldChecks.Run(Test, plugins, args[0]);
        SemanticsChecks.Run(Test, plugins, args[0]);
        GuardedChecks.Run(Test, plugins, args[0]);
        Profile Read(string name) => Profile.Parse(File.ReadAllText(Path.Combine(args[0], name + ".yaml")));
        LiveChecks.Run(Test, plugins, Read("guarded"));
        var basic = Read("base");
        var direct = Read("direct");
        var outage = Read("outage");
        RuntimeGraph Compile(Profile profile) => RuntimeGraph.Compile(profile, plugins);
        static void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException(why);
        }

        static (string Trace, GraphInfo Graph, int[] Positions) Play(RuntimeGraph graph, int count)
        {
            using (graph)
            {
                var frames = new List<Publication[]>();
                var positions = new List<int>();
                for (int i = 0; i < count; i++)
                {
                    graph.Step();
                    var frame = graph.LastPublications();
                    frames.Add(frame);
                    positions.Add(frame.Select(p => p.Value).OfType<Presented>().Single().Position);
                }
                return (JsonSerializer.Serialize(frames), graph.Inspect(), positions.ToArray());
            }
        }

        Test("Three clocks, one authority, read and publication counters", () =>
        {
            var run = Play(Compile(basic), 24);
            var order = run.Graph.Order;
            Check(order.Select(n => n.Executions).SequenceEqual(new long[] { 6, 12, 24 }), "Wrong execution rates.");
            Check(order.Select(n => n.Spec.Name).SequenceEqual(new[] { "sensor", "policy", "display" }), "Bad sort.");
            Check(order[1].Inputs[1] is { Source: "display.actual", Reads: 11, Missing: 1, Previous: true }, "No feedback.");
            Check(order[2].Outputs.Single().Writes == 24, "No display publications.");
            Check(run.Positions.Take(6).SequenceEqual(new[] { 1, 1, 2, 2, 3, 3 }), "Incorrect closed loop.");
        });

        Test("Repeat and reorder all six permutations", () =>
        {
            var first = Play(Compile(basic), 120);
            foreach (var permutation in new[] { "012", "021", "102", "120", "201", "210" })
            {
                var nodes = permutation.Select(c => basic.Components[c - '0']).ToArray();
                var next = Play(Compile(basic with { Components = nodes }), 120);
                Check(first.Trace == next.Trace, "Trace differs on " + permutation);
                Check(JsonSerializer.Serialize(first.Graph) == JsonSerializer.Serialize(next.Graph), "Read counts differ.");
            }
        });

        Test("One YAML field replaces the controller and changes actual output", () =>
        {
            var run = Play(Compile(direct), 24);
            var changed = basic.Components.Select(n => n.Name == "policy" ? n with { Type = "policy.direct" } : n);
            Check(changed.SequenceEqual(direct.Components), "Unexpected profile drift.");
            Check(run.Positions.Take(4).SequenceEqual(new[] { 2, 4, 6, 8 }), "Request reported as actual.");
            Check(run.Graph.Order[1].Inputs.Length == 1, "Old feedback input still present.");
        });

        Test("Independent sensor, outage, late delivery and recovery", () =>
        {
            var run = Play(Compile(outage), 20);
            var order = run.Graph.Order;
            Check(order[0].Outputs.Single() is { Writes: 3, Rejected: 1 }, "Late sample accepted.");
            Check(order[1].Skipped == 4 && order[1].Inputs[0].Expired == 4, "Stale goal accepted.");
            Check(order[2].Inputs.Single().Expired == 8, "Held command reissued on outage.");
            Check(run.Positions.SequenceEqual(new[] { 1,1,2,2,2,2,2,2,3,3,4,4,4,4,4,4,3,3,2,2 }), "Bad recovery.");
        });

        Test("Multiple graphs share no component state", () =>
        {
            using var left = Compile(basic);
            using var right = Compile(basic);
            left.Run(12);
            right.Step();
            Check(right.NextTick == 1 && left.NextTick == 12, "Shared clock.");
            Check(right.LastPublications().Last().Value.Equals(new Presented(1)), "Shared state.");
        });

        Test("Public dependencies remain acyclic and component families isolated", () =>
        {
            foreach (var lib in plugins.Append(typeof(Component).Assembly).Append(typeof(Goal).Assembly))
            {
                bool plugin = plugins.Contains(lib);
                foreach (var reference in lib.GetReferencedAssemblies())
                {
                    var name = reference.Name!;
                    Check(name.StartsWith("System.", StringComparison.Ordinal) ||
                        (plugin && name is "Next.Runtime" or "Next.Contracts"), $"{lib.GetName().Name} imports {name}");
                }
            }
        });

        Test("Long virtual run without trace", () =>
        {
            using var graph = Compile(basic);
            graph.Run(2_000);
            const int count = 1_000_000;
            var timer = Stopwatch.StartNew();
            long start = GC.GetAllocatedBytesForCurrentThread();
            graph.Run(count);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            timer.Stop();
            var info = graph.Inspect();
            Check(info.NextTick == count + 2_000 && info.Order.All(n => n.Skipped == 0 &&
                n.Executions == info.NextTick / n.Spec.Period), "Drift.");
            Console.WriteLine($"Virtual steps={count}, elapsed_ms={timer.ElapsedMilliseconds}, allocated_bytes={allocated}");
        });

        Console.WriteLine($"Checks: {passed} passed, {failed} failed.");
        return failed == 0 ? 0 : 1;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Next.Runtime;

// One name denotes one lifetime. Execute all its same-tick producers before
// exposing their results to any other group. Unnamed nodes keep strict semantics.
internal sealed class IsolationGroup(string name, Node[] members)
{
    internal readonly string Name = name;
    internal readonly Node[] Members = members;
    internal bool Failed;

    internal static Node[] Arrange(Node[] ordered, Dictionary<Component, Node> owner)
    {
        if (ordered.All(n => n.Spec.Domain == null)) return ordered;
        static string Key(Node n) => n.Spec.Domain ?? "$" + n.Spec.Name;
        var groups = ordered.GroupBy(Key).ToArray();
        var needs = groups.ToDictionary(g => g.Key, g => g.SelectMany(n => n.Component.Inputs)
            .Where(i => !i.Previous && i.Source != null)
            .Select(i => Key(owner[i.Source!.Owner])).Where(key => key != g.Key).ToHashSet());

        // Inline providers are already in the consumer group, except in strict mode
        // where the unnamed provider and its consumer are individual scheduling units.
        var byName = ordered.ToDictionary(n => n.Spec.Name);
        foreach (var consumer in ordered.Where(n => n.Spec.Domain == null))
            foreach (var query in consumer.Component.Queries.SelectMany(port => port.Inspect()))
                needs[Key(consumer)].Add(Key(byName[query.Provider]));

        var result = new List<Node>();
        while (needs.Count != 0)
        {
            var group = groups.FirstOrDefault(g => needs.TryGetValue(g.Key, out var incoming) && incoming.Count == 0);
            if (group == null)
                throw new ArgumentException("Current-tick domain cycle: " + string.Join(", ", needs.Keys));
            if (group.First().Spec.Domain != null)
            {
                var isolation = new IsolationGroup(group.Key, group.ToArray());
                foreach (var node in group) node.Group = isolation;
            }
            result.AddRange(group);
            needs.Remove(group.Key);
            foreach (var incoming in needs.Values) incoming.Remove(group.Key);
        }
        return result.ToArray();
    }
}

public sealed record DomainFault(string Domain, string Node, string Phase, long Tick, string Error);

public sealed partial class RuntimeGraph
{
    private readonly List<DomainFault> _faults = new();

    private void Quarantine(Node source, string phase, Exception cause)
    {
        var group = source.Group!;
        group.Failed = true;
        _faults.Add(new(group.Name, source.Spec.Name, phase, NextTick, cause.GetType().Name));
        foreach (var node in group.Members)
            foreach (var output in node.Component.Outputs) output.Retract();
        for (int i = group.Members.Length - 1; i >= 0; --i)
        {
            var node = group.Members[i];
            if (!node.Started) continue;
            node.Started = false;
            try { node.Component.Stop(); }
            catch (Exception error)
            {
                _faults.Add(new(group.Name, node.Spec.Name, "Stop", NextTick, error.GetType().Name));
            }
        }
    }

    private void Execute(Node node)
    {
        // This is a release deadline. Hard or unbounded work belongs off the tick thread.
        long start = node.Spec.BudgetUs == 0 ? 0 : _clock.GetTimestamp();
        node.Component.Execute(NextTick);
        if (node.Spec.BudgetUs > 0)
        {
            var elapsed = _clock.GetElapsedTime(start, _clock.GetTimestamp());
            double micros = elapsed.Ticks / 10d;
            node.PeakUs = Math.Max(node.PeakUs, (long)Math.Ceiling(micros));
            if (elapsed < TimeSpan.Zero || micros > node.Spec.BudgetUs)
                throw new TimeoutException($"Tick exceeded {node.Spec.BudgetUs} us budget.");
        }
        foreach (var output in node.Component.Outputs) output.Commit();
        node.Executions++;
    }
}

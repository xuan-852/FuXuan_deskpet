using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Next.Runtime;

internal sealed class Node(NodeSpec spec, Component component)
{
    internal readonly NodeSpec Spec = spec;
    internal readonly Component Component = component;
    internal long Executions, Skipped, PeakUs;
    internal IsolationGroup? Group;
    internal bool Started;
    internal readonly HashSet<Node> Dependencies = new();
}

internal static class AssemblyPlan
{
    internal static Node[] Build(Profile profile, Assembly[] libraries)
    {
        if (profile.TickHz < 1 || profile.Components.Count == 0)
            throw new ArgumentException("A positive tick_hz and at least one component are required.");

        // The host supplies trusted assemblies. A profile cannot select a DLL or CLR type by path.
        var exports = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var lib in libraries.Distinct())
        foreach (var type in lib.GetTypes())
        {
            var attr = type.GetCustomAttribute<ExportAttribute>();
            if (attr == null) continue;
            if (!Profile.IsType(attr.Id) || type.IsAbstract || type.ContainsGenericParameters ||
                !type.IsVisible || !typeof(Component).IsAssignableFrom(type) ||
                type.GetConstructor(Type.EmptyTypes) == null)
                throw new ArgumentException($"Invalid component export {attr.Id} ({type.FullName}).");
            if (!exports.TryAdd(attr.Id, type))
                throw new ArgumentException($"Duplicate export '{attr.Id}': {exports[attr.Id]} and {type}.");
        }

        var nodes = new SortedDictionary<string, Node>(StringComparer.Ordinal);
        var inputs = new Dictionary<string, InputPort>(StringComparer.Ordinal);
        var outputs = new Dictionary<string, OutputPort>(StringComparer.Ordinal);
        var channels = new Dictionary<string, string>(StringComparer.Ordinal);
        var owner = new Dictionary<Component, Node>(ReferenceEqualityComparer.Instance);

        foreach (var spec in profile.Components)
        {
            if (spec.BudgetUs < 0 || spec.Domain != null && !Profile.IsName(spec.Domain))
                throw new ArgumentException($"Invalid domain or budget for {spec.Name}.");
            if (!Profile.IsName(spec.Name) || spec.Period < 1 || nodes.ContainsKey(spec.Name))
                throw new ArgumentException($"Invalid or duplicate instance '{spec.Name}', period={spec.Period}.");
            if (!exports.TryGetValue(spec.Type, out var type))
                throw new ArgumentException($"Unknown export '{spec.Type}' on {spec.Name}.");
            Component item;
            try { item = (Component)Activator.CreateInstance(type)!; }
            catch (TargetInvocationException ex)
            {
                throw new ArgumentException($"Cannot construct {spec.Name}: {ex.InnerException?.Message}", ex);
            }
            item.Configure(spec, profile.TickHz);
            var node = new Node(spec, item);
            nodes.Add(spec.Name, node);
            owner.Add(item, node);
            foreach (var port in item.Inputs)
                inputs.Add($"{spec.Name}.{port.Name}", port);
            foreach (var port in item.Outputs)
            {
                string key = $"{spec.Name}.{port.Name}";
                outputs.Add(key, port);
                if (port.Channel is string channel && !channels.TryAdd(channel, key))
                    throw new ArgumentException($"Multiple producers of '{channel}': {channels[channel]} and {key}.");
            }
        }

        var links = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var link in profile.Connections)
        {
            if (!outputs.ContainsKey(link.From)) throw new ArgumentException($"Unknown output '{link.From}'.");
            if (!inputs.ContainsKey(link.To)) throw new ArgumentException($"Unknown input '{link.To}'.");
            if (!links.TryAdd(link.To, link.From)) throw new ArgumentException($"Duplicate link to {link.To}.");
        }

        foreach (var (key, input) in inputs)
        {
            if (!links.TryGetValue(key, out var from) &&
                (input.Channel == null || !channels.TryGetValue(input.Channel, out from)))
            {
                if (!input.RequireSource) continue;
                throw new ArgumentException($"Missing producer for {key} ({input.Channel ?? "explicit link required"}).");
            }
            var output = outputs[from];
            if (input.DispatchOnly != output.Proposal)
                throw new ArgumentException($"Proposal requires a dispatched feedback port: {from} -> {key}.");
            if (input.DataType != output.DataType)
                throw new ArgumentException($"Type mismatch: {from} ({output.DataType}) -> {key} ({input.DataType}).");
            // With all clocks phased at zero, the smallest positive tick separation
            // is gcd(periods). No schedule can supply a younger previous sample.
            var producer = owner[output.Owner].Spec;
            var consumer = owner[input.Owner].Spec;
            if (input.Previous && input.MaxAge < Gcd(producer.Period, consumer.Period))
                throw new ArgumentException($"Unreachable previous input {from} -> {key}: " +
                    $"periods {producer.Period}/{consumer.Period}, maxAge={input.MaxAge}.");
            input.Source = output;
            input.Explicit = links.ContainsKey(key);
            if (!input.Previous) owner[input.Owner].Dependencies.Add(owner[output.Owner]);
        }

        QueryAssembly.Bind(nodes.Values);
        var sorted = Order(nodes, owner);
        // A delayed loop with no initial value on any edge can never run.
        var seeded = new HashSet<Node>();
        while (true)
        {
            int before = seeded.Count;
            foreach (var node in sorted)
                if (node.Component.Inputs.All(i => i.Optional || seeded.Contains(owner[i.Source!.Owner])))
                    seeded.Add(node);
            if (seeded.Count == sorted.Length) break;
            if (seeded.Count == before)
                throw new ArgumentException("Required feedback lacks a seed: " +
                    string.Join(", ", sorted.Except(seeded).Select(n => n.Spec.Name)));
        }
        return IsolationGroup.Arrange(sorted, owner);
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }

    private static Node[] Order(SortedDictionary<string, Node> nodes, Dictionary<Component, Node> owner)
    {
        var following = nodes.Values.ToDictionary(n => n, _ => new List<Node>());
        var ready = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes.Values)
        {
            if (node.Dependencies.Count == 0) ready.Add(node.Spec.Name);
            foreach (var source in node.Dependencies) following[source].Add(node);
        }

        var order = new List<Node>(nodes.Count);
        while (ready.Count > 0)
        {
            string name = ready.Min!;
            ready.Remove(name);
            var node = nodes[name];
            order.Add(node);
            foreach (var next in following[node])
            {
                next.Dependencies.Remove(node);
                if (next.Dependencies.Count == 0) ready.Add(next.Spec.Name);
            }
        }
        if (order.Count != nodes.Count)
        {
            var blocked = from node in nodes.Values
                          from port in node.Component.Inputs
                          where !port.Previous && port.Source != null &&
                              node.Dependencies.Contains(owner[port.Source.Owner])
                          select $"{owner[port.Source!.Owner].Spec.Name}.{port.Source.Name} -> {node.Spec.Name}.{port.Name}";
            throw new ArgumentException("Cycle in current tick. Blocked links: " + string.Join(", ", blocked));
        }
        return order.ToArray();
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Next.Runtime;

// A query evaluates pure code synchronously on the consumer's clock. No services,
// mutable references or component objects are exchanged through this port.
public abstract class FunctionProvider<TRequest, TResult> : Component
    where TRequest : unmanaged where TResult : unmanaged
{
    protected FunctionProvider(string channel, string key, Func<TRequest, TResult> evaluate)
    {
        if (string.IsNullOrWhiteSpace(channel) || !Profile.IsName(key))
            throw new ArgumentException($"Invalid function binding {channel}/{key}.");
        if (evaluate.GetInvocationList().Length != 1 || evaluate.Target != null || !evaluate.Method.IsStatic)
            throw new ArgumentException("A provider needs a single static method without captured state.");
        Function = new FunctionDefinition(channel, key, evaluate);
    }

    public sealed override void Start() { }
    public sealed override void Tick(long tick) => throw new InvalidOperationException("Query-only component.");
    public sealed override void Stop() { }
}

internal sealed class FunctionDefinition(string channel, string key, Delegate evaluate)
{
    internal readonly string Channel = channel;
    internal readonly string Key = key;
    internal readonly Delegate Evaluate = evaluate;
    internal long Calls;
}

public sealed class FunctionBinding<TRequest, TResult>
    where TRequest : unmanaged where TResult : unmanaged
{
    private readonly Component _owner;
    private readonly FunctionDefinition _definition;
    private readonly Func<TRequest, TResult> _evaluate;
    public string Name { get; }
    public string Export { get; }
    public string Key => _definition.Key;
    public long Calls { get; private set; }

    internal FunctionBinding(Component owner, Node source)
    {
        _owner = owner;
        Name = source.Spec.Name;
        Export = source.Spec.Type;
        _definition = source.Component.Function!;
        _evaluate = (Func<TRequest, TResult>)_definition.Evaluate;
    }

    public TResult Invoke(TRequest request)
    {
        var result = _owner.Evaluate(_evaluate, request);
        Calls++;
        _definition.Calls++;
        return result;
    }
}

public sealed record QueryInfo(string Channel, string Key, string Provider, long Calls);

internal interface IQueryPort
{
    string Channel { get; }
    void Bind(Node source);
    IEnumerable<QueryInfo> Inspect();
}

internal sealed class QueryPort<TRequest, TResult>(Component owner, string channel) : IQueryPort
    where TRequest : unmanaged where TResult : unmanaged
{
    public string Channel => channel;
    internal readonly List<FunctionBinding<TRequest, TResult>> Items = new();

    public void Bind(Node source)
    {
        if (source.Component.Function!.Evaluate is not Func<TRequest, TResult>)
            throw new ArgumentException($"Query type mismatch on {Channel} from {source.Spec.Name}.");
        Items.Add(new FunctionBinding<TRequest, TResult>(owner, source));
    }

    public IEnumerable<QueryInfo> Inspect() =>
        Items.Select(f => new QueryInfo(Channel, f.Key, f.Name, f.Calls));
}

internal static class QueryAssembly
{
    internal static void Bind(IEnumerable<Node> nodes)
    {
        var producers = new Dictionary<string, SortedDictionary<string, Node>>(StringComparer.Ordinal);
        var attached = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            var component = node.Component;
            if (component.Function is not { } function) continue;
            if (node.Spec.BudgetUs != 0)
                throw new ArgumentException($"Query provider {node.Spec.Name} shares its consumer's budget.");
            if (node.Spec.Period != 1 || component.Inputs.Count + component.Outputs.Count + component.Queries.Count != 0)
                throw new ArgumentException($"Query provider {node.Spec.Name} cannot own a period or signal ports.");
            if (!producers.TryGetValue(function.Channel, out var group))
                producers.Add(function.Channel, group = new(StringComparer.Ordinal));
            if (!group.TryAdd(function.Key, node))
                throw new ArgumentException($"Duplicate provider for {function.Channel}/{function.Key}.");
        }

        foreach (var node in nodes)
        foreach (var port in node.Component.Queries)
        {
            if (!producers.TryGetValue(port.Channel, out var group))
                throw new ArgumentException($"Missing query providers for {node.Spec.Name} on {port.Channel}.");
            foreach (var provider in group.Values)
            {
                if (provider.Spec.Domain != node.Spec.Domain)
                    throw new ArgumentException($"Query provider {provider.Spec.Name} must share the domain of {node.Spec.Name}.");
                port.Bind(provider);
                node.Dependencies.Add(provider);
            }
            attached.Add(port.Channel);
        }
        foreach (string channel in producers.Keys)
            if (!attached.Contains(channel))
                throw new ArgumentException($"Query channel {channel} has no consumer.");
    }
}

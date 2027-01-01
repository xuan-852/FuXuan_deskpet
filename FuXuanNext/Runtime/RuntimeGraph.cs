using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Next.Runtime;

public sealed record InputInfo(string Name, string Type, string? Channel, string? Source,
    string? SourceChannel, bool Explicit, bool RequireSource, bool Optional, bool Previous, int MaxAge, long Reads, long Missing, long Expired);
public sealed record OutputInfo(string Name, string Type, string? Channel, long Stamp,
    long PublishedAt, long Writes, long Rejected);
public sealed record InstanceInfo(NodeSpec Spec, string Implementation, long Executions, long Skipped,
    InputInfo[] Inputs, OutputInfo[] Outputs, QueryInfo[] Queries, bool QueryOnly);
public sealed record GraphInfo(int TickHz, long NextTick, string State, InstanceInfo[] Order)
{
    // Observations over the measured interval. A short run may legitimately have no reads.
    public string[] Warnings
    {
        get
        {
            var warnings = new List<string>();
            foreach (var node in Order)
            {
                string name = node.Spec.Name;
                if (node.Skipped > 0 && node.Executions == 0) warnings.Add($"{name}: all scheduled ticks skipped");
                foreach (var input in node.Inputs)
                    if (node.Executions > 0 && input.Source != null && input.Reads == 0)
                        warnings.Add($"{name}.{input.Name}: connected with no successful reads");
                foreach (var output in node.Outputs)
                    if (output.Rejected > 0) warnings.Add($"{name}.{output.Name}: {output.Rejected} rejected samples");
            }
            return warnings.ToArray();
        }
    }
}
public sealed record Publication(string Port, long Tick, long Stamp, object Value);

// Single-threaded fixed-step executor. Host owns pacing. Only diagnostics allocate per snapshot.
public sealed class RuntimeGraph : IDisposable
{
    private readonly Node[] _order;
    private readonly Dictionary<Component, string> _names = new(ReferenceEqualityComparer.Instance);
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private int _started;
    private bool _busy;
    private bool _disposed;
    private bool _faulted;
    public int TickHz { get; }
    public long NextTick { get; private set; }

    private RuntimeGraph(int hz, Node[] nodes)
    {
        TickHz = hz;
        _order = nodes;
        foreach (var node in nodes) _names.Add(node.Component, node.Spec.Name);
    }

    public static RuntimeGraph Compile(Profile profile, params Assembly[] libraries) =>
        new(profile.TickHz, AssemblyPlan.Build(profile, libraries));

    private void RequireOwner()
    {
        if (Environment.CurrentManagedThreadId != _thread || _busy)
            throw new InvalidOperationException("Graph calls must be serial on the owning thread.");
    }

    public void Run(long ticks)
    {
        if (ticks < 0) throw new ArgumentOutOfRangeException(nameof(ticks));
        for (long i = 0; i < ticks; i++) Step();
    }

    public void Step()
    {
        RequireOwner();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _busy = true;
        Node? active = null;
        string phase = "Start";
        try
        {
            while (_started < _order.Length)
            {
                active = _order[_started++];
                active.Component.Start();
            }
            phase = "Tick";
            foreach (var node in _order)
                foreach (var port in node.Component.Outputs) port.Snapshot();
            foreach (var node in _order)
            {
                if (node.Component.Function != null || NextTick % node.Spec.Period != 0) continue;
                active = node;
                bool ready = true;
                foreach (var input in node.Component.Inputs)
                {
                    var state = input.StateAt(NextTick);
                    if (state == Availability.Fresh) continue;
                    if (state == Availability.Expired) input.Expirations++;
                    else input.Misses++;
                    if (!input.Optional) ready = false;
                }
                if (!ready) { node.Skipped++; continue; }
                node.Component.Execute(NextTick);
                node.Executions++;
            }
            NextTick = checked(NextTick + 1);
        }
        catch (Exception cause)
        {
            _faulted = true;
            var error = new InvalidOperationException(
                $"{active?.Spec.Name}.{phase} at tick {NextTick}: {cause.Message}", cause);
            try { Unwind(); }
            catch (AggregateException stops) { throw new AggregateException(error, stops); }
            throw error;
        }
        finally { _busy = false; }
    }

    private void Unwind()
    {
        _disposed = true;
        List<Exception>? errors = null;
        while (_started > 0)
        {
            var node = _order[--_started];
            try { node.Component.Stop(); }
            catch (Exception ex)
            {
                (errors ??= new()).Add(new InvalidOperationException($"{node.Spec.Name}.Stop: {ex.Message}", ex));
            }
        }
        if (errors == null) return;
        _faulted = true;
        throw new AggregateException(errors);
    }

    public void Dispose()
    {
        RequireOwner();
        if (_disposed) return;
        _busy = true;
        try { Unwind(); }
        finally { _busy = false; }
    }

    private string Address(Port port) => $"{_names[port.Owner]}.{port.Name}";

    public GraphInfo Inspect()
    {
        RequireOwner();
        return new GraphInfo(TickHz, NextTick, _faulted ? "faulted" : _disposed ? "stopped" : _started > 0 ? "running" : "compiled",
            _order.Select(n => new InstanceInfo(n.Spec, n.Component.GetType().FullName!,
                n.Component.Function?.Calls ?? n.Executions, n.Skipped,
                n.Component.Inputs.Select(i => new InputInfo(i.Name, i.DataType.ToString(), i.Channel,
                    i.Source == null ? null : Address(i.Source), i.Source?.Channel, i.Explicit, i.RequireSource, i.Optional, i.Previous, i.MaxAge,
                    i.Reads, i.Misses, i.Expirations)).ToArray(),
                n.Component.Outputs.Select(o => new OutputInfo(o.Name, o.DataType.ToString(), o.Channel,
                    o.Stamp, o.PublishedAt, o.Writes, o.Rejected)).ToArray(),
                n.Component.Queries.SelectMany(q => q.Inspect()).ToArray(), n.Component.Function != null)).ToArray());
    }

    // Opt-in, for synthetic replay only. Inspect never copies payloads.
    public Publication[] LastPublications()
    {
        RequireOwner();
        if (_faulted) throw new InvalidOperationException("Faulted step has no coherent frame.");
        if (NextTick == 0) return Array.Empty<Publication>();
        return (from node in _order
                from port in node.Component.Outputs
                where port.PublishedAt == NextTick - 1
                select new Publication(Address(port), port.PublishedAt, port.Stamp, port.Box())).ToArray();
    }
}

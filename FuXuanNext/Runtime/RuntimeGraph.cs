using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;

namespace Next.Runtime;

public sealed record InputInfo(string Name, string Type, string? Channel, string? Source,
    string? SourceChannel, bool Explicit, bool RequireSource, bool Optional, bool Previous, int MaxAge, long Reads, long Missing, long Expired)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DispatchOnly { get; init; }
}
public sealed record OutputInfo(string Name, string Type, string? Channel, long Stamp,
    long PublishedAt, long Writes, long Rejected)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Proposal { get; init; }
}
public sealed record InstanceInfo(NodeSpec Spec, string Implementation, long Executions, long Skipped,
    InputInfo[] Inputs, OutputInfo[] Outputs, QueryInfo[] Queries, bool QueryOnly);
public sealed record GraphInfo(int TickHz, long NextTick, string State, InstanceInfo[] Order)
{
    public DomainFault[] Faults { get; init; } = [];
    public ExitInfo[] Exits { get; init; } = [];
    public BudgetInfo[] Budgets { get; init; } = [];

    // Observations over the measured interval. A short run may legitimately have no reads.
    public string[] Warnings
    {
        get
        {
            var warnings = new List<string>();
            foreach (var fault in Faults)
                warnings.Add($"{fault.Domain}/{fault.Node}: {fault.Phase} failed at tick {fault.Tick} ({fault.Error})");
            foreach (var exit in Exits)
                if (exit.Error != null) warnings.Add($"{exit.Channel}: adapter disabled ({exit.Error})");
            foreach (var node in Order)
            {
                string name = node.Spec.Name;
                if (node.Skipped > 0 && node.Executions == 0) warnings.Add($"{name}: all scheduled ticks skipped");
                foreach (var input in node.Inputs)
                    if (node.Executions > 0 && input.Source != null && input.Reads == 0)
                        warnings.Add($"{name}.{input.Name}: connected with no successful reads");
                foreach (var output in node.Outputs)
                {
                    if (output.Proposal && !Exits.Any(x => x.Channel == output.Channel))
                        warnings.Add($"{name}.{output.Name}: unbound proposal on {output.Channel} (dry run)");
                    if (output.Rejected > 0) warnings.Add($"{name}.{output.Name}: {output.Rejected} rejected samples");
                }
            }
            return warnings.ToArray();
        }
    }
}
public sealed record Publication(string Port, long Tick, long Stamp, object Value);

// Single-threaded fixed-step executor. Host owns pacing. Only diagnostics allocate per snapshot.
public sealed partial class RuntimeGraph : IDisposable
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

    private readonly TimeProvider _clock;

    private RuntimeGraph(int hz, Node[] nodes, TimeProvider clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        TickHz = hz;
        _order = nodes;
        foreach (var node in nodes) _names.Add(node.Component, node.Spec.Name);
    }

    public static RuntimeGraph Compile(Profile profile, params Assembly[] libraries) =>
        Compile(profile, TimeProvider.System, libraries);

    public static RuntimeGraph Compile(Profile profile, TimeProvider clock, params Assembly[] libraries) =>
        new(profile.TickHz, AssemblyPlan.Build(profile, libraries), clock);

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
        if (_disposed) throw new ObjectDisposedException(nameof(RuntimeGraph));
        _busy = true;
        Node? active = null;
        string phase = "Start";
        try
        {
            while (_started < _order.Length)
            {
                active = _order[_started++];
                if (active.Group?.Failed == true) continue;
                active.Started = true;
                try { active.Component.Start(); }
                catch (Exception ex) when (active.Group != null)
                {
                    Quarantine(active, phase, ex);
                }
            }
            phase = "Tick";
            foreach (var node in _order)
                foreach (var port in node.Component.Outputs) port.Snapshot();
            foreach (var node in _order)
            {
                if (node.Component.Function != null || NextTick % node.Spec.Period != 0) continue;
                if (node.Group?.Failed == true) { node.Skipped++; continue; }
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
                try { Execute(node); }
                catch (Exception ex) when (node.Group != null)
                {
                    Quarantine(node, phase, ex);
                }
            }
            // All groups have either returned or been quarantined. No external
            // adapter can observe a proposal during component execution.
            long next = checked(NextTick + 1);
            foreach (var exit in _exits) exit.Deliver(NextTick);
            NextTick = next;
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
        foreach (var exit in _exits) exit.Release(NextTick);
        List<Exception>? errors = null;
        while (_started > 0)
        {
            var node = _order[--_started];
            if (!node.Started) continue;
            node.Started = false;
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
        return new GraphInfo(TickHz, NextTick, _faulted ? "faulted" : _disposed ? "stopped" : Degraded ? "degraded" : _started > 0 ? "running" : "compiled",
            _order.Select(n => new InstanceInfo(n.Spec, n.Component.GetType().FullName!,
                n.Component.Function?.Calls ?? n.Executions, n.Skipped,
                n.Component.Inputs.Select(i => new InputInfo(i.Name, i.DataType.ToString(), i.Channel,
                    i.Source == null ? null : Address(i.Source), i.Source?.Channel, i.Explicit, i.RequireSource, i.Optional, i.Previous, i.MaxAge,
                    i.Reads, i.Misses, i.Expirations) { DispatchOnly = i.DispatchOnly }).ToArray(),
                n.Component.Outputs.Select(o => new OutputInfo(o.Name, o.DataType.ToString(), o.Channel,
                    o.Stamp, o.PublishedAt, o.Writes, o.Rejected) { Proposal = o.Proposal }).ToArray(),
                n.Component.Queries.SelectMany(q => q.Inspect()).ToArray(), n.Component.Function != null)).ToArray())
        {
            Faults = _faults.ToArray(),
            Exits = _exits.Select(x => x.Inspect()).ToArray(),
            Budgets = _order.Where(n => n.Spec.BudgetUs != 0)
                .Select(n => new BudgetInfo(n.Spec.Name, n.Spec.BudgetUs, n.PeakUs)).ToArray()
        };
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

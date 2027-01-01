using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Next.Runtime;

// Engine clocks are not multiples of the 4 Hz resident clock. Bind the
// engine's typed ports once, then run only the phase explicitly entered.
// Adapters hold actual Unity objects. This assembly only handles topology,
// scope, execution, diagnostics and invalidation.
public readonly record struct PhasePort(string Name, Type Type, bool Optional = false);
public sealed record PhaseNode<T>(T Adapter, string Id, int Clock, PhasePort[] Inputs, PhasePort[] Outputs)
    where T : class;
public readonly record struct PhaseWire<T>(T Sink, PhasePort Input, T? Source) where T : class;
public readonly record struct PhaseMetric(int Clock, long Passes, long Completed, long PeakUs,
    long Faults, string LastFailed, bool Running);

public sealed class PhaseExecutor<T> where T : class
{
    private sealed class Phase(int clock, PhaseNode<T>[] order)
    {
        internal readonly int Clock = clock;
        internal readonly PhaseNode<T>[] Order = order;
        internal long Passes, Completed, Peak, Failures;
        internal string Failed = "";
        internal bool Active;
        internal PhaseMetric Metric => new(Clock, Passes, Completed, Peak, Failures, Failed, Active);
    }

    private readonly Action<T> _invalidate;
    private readonly Action<T,object?> _invoke;
    private readonly int _installedThrough;
    private readonly Dictionary<int,Phase> _phases;
    private bool _dynamic;
    private int _depth;
    public bool Running => _depth != 0;
    public IReadOnlyList<PhaseWire<T>> Wires { get; }
    public IReadOnlyList<PhaseNode<T>> Order { get; }
    public PhaseMetric[] Inspect() => _phases.Values.OrderBy(x=>x.Clock).Select(p=>p.Metric).ToArray();
    public long Pass(int clock) => _phases.TryGetValue(clock, out var p) ? p.Passes : 0;

    public PhaseExecutor(IEnumerable<PhaseNode<T>> selected, int installedThrough, Action<T> invalidate,
                         Action<T,object?> invoke)
    {
        _installedThrough = installedThrough;
        _invalidate = invalidate ?? throw new ArgumentNullException(nameof(invalidate));
        _invoke = invoke ?? throw new ArgumentNullException(nameof(invoke));
        var names = new HashSet<string>(StringComparer.Ordinal);
        var outputs = new Dictionary<string,(PhaseNode<T> Node, Type Value)>(StringComparer.Ordinal);
        var nodes = selected.ToArray();
        if (nodes.Length == 0) throw new InvalidOperationException("Empty machine");
        foreach (var node in nodes)
        {
            if (node.Clock < 0 || node.Adapter == null || string.IsNullOrWhiteSpace(node.Id) || !names.Add(node.Id))
                throw new InvalidOperationException("Invalid or duplicate node " + node.Id);
            foreach (var port in node.Outputs)
                if (string.IsNullOrWhiteSpace(port.Name) || port.Type == null || port.Optional ||
                    !outputs.TryAdd(port.Name,(node,port.Type)))
                    throw new InvalidOperationException("Invalid or duplicate output " + port.Name);
        }

        var wires = new List<PhaseWire<T>>();
        var ordered = new List<PhaseNode<T>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        void Visit(PhaseNode<T> node)
        {
            if (seen.Contains(node.Id)) return;
            if (!active.Add(node.Id)) throw new InvalidOperationException("Dependency cycle at " + node.Id);
            var inputs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var port in node.Inputs)
            {
                if (string.IsNullOrWhiteSpace(port.Name) || port.Type == null || !inputs.Add(port.Name))
                    throw new InvalidOperationException("Invalid or duplicate input " + node.Id + "/" + port.Name);
                if (!outputs.TryGetValue(port.Name, out var source))
                {
                    if (!port.Optional) throw new InvalidOperationException("Missing " + port.Name + " required by " + node.Id);
                    wires.Add(new(node.Adapter,port,null));
                    continue;
                }
                if (source.Value != port.Type)
                    throw new InvalidOperationException($"Type mismatch {port.Name} from {source.Node.Id} to {node.Id}");
                int producer = source.Node.Clock;
                if (producer != node.Clock && (producer > installedThrough || producer > node.Clock))
                    throw new InvalidOperationException($"Cross-clock input needs explicit snapshot: {node.Id} <- {port.Name}");
                wires.Add(new(node.Adapter,port,source.Node.Adapter));
                Visit(source.Node);
            }
            active.Remove(node.Id);
            seen.Add(node.Id);
            ordered.Add(node);
        }
        foreach (var node in nodes) Visit(node);
        Wires = wires.AsReadOnly();
        // Preserve the host's tie order for independent startup side effects.
        Order = Array.AsReadOnly(ordered.OrderBy(n=>n.Clock).ToArray());
        _phases = Order.GroupBy(x=>x.Clock).ToDictionary(g=>g.Key,g=>new Phase(g.Key,g.ToArray()));
    }

    public void Run(int clock, object? sample)
    {
        if (_dynamic) throw new InvalidOperationException("Nested update: " + clock);
        if (!_phases.TryGetValue(clock, out var phase)) return;
        if (phase.Active) throw new InvalidOperationException("Recursive phase " + clock);
        bool mounted = clock <= _installedThrough;
        if (mounted && phase.Completed > 0) return;
        if (mounted && phase.Failures != 0)
            throw new InvalidOperationException("Faulted installation requires a fresh machine");
        long started = Stopwatch.GetTimestamp();
        string current = "";
        phase.Active = true;
        _dynamic = !mounted;
        _depth++;
        phase.Passes++;
        try
        {
            foreach (var n in phase.Order) _invalidate(n.Adapter);
            foreach (var n in phase.Order)
            {
                current = n.Id;
                _invoke(n.Adapter,sample);
            }
            phase.Completed++;
        }
        catch
        {
            phase.Failed = current;
            phase.Failures++;
            // Earlier adapters may already have acted. Never expose their
            // partial values as a fresh snapshot or retry an installation.
            foreach (var n in phase.Order) _invalidate(n.Adapter);
            throw;
        }
        finally
        {
            phase.Peak = Math.Max(phase.Peak,(Stopwatch.GetTimestamp()-started)*1000000L/Stopwatch.Frequency);
            phase.Active = false;
            _dynamic = false;
            _depth--;
        }
    }
}

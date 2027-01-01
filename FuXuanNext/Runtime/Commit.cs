using System;
using System.Collections.Generic;
using System.Linq;

namespace Next.Runtime;

// The host alone holds adapter references. A release withdraws a persistent goal.
// The adapter still owns physical limits, permission rechecks and actual execution feedback.
public interface ICommitSink<T> where T : unmanaged
{
    void Apply(long tick, T proposal);
    void Withdraw(long tick);
}

public sealed record ExitInfo(string Channel, string Source, long Applied, long Withdrawn,
    bool Held, string? Error);
public sealed record BudgetInfo(string Node, int LimitUs, long PeakUs);

public sealed partial class RuntimeGraph
{
    private readonly List<IExit> _exits = new();
    private bool Degraded => _faults.Count != 0 || _exits.Any(x => x.Disabled);

    // With no host binding proposals remain inert, e.g. in CLI replays.
    public void BindSink<T>(string channel, ICommitSink<T> sink) where T : unmanaged
    {
        RequireOwner();
        if (_disposed) throw new ObjectDisposedException(nameof(RuntimeGraph));
        if (sink == null) throw new ArgumentNullException(nameof(sink));
        if (string.IsNullOrWhiteSpace(channel)) throw new ArgumentException(nameof(channel));
        if (_started != 0) throw new InvalidOperationException("Bind exits before the first step.");
        if (_exits.Any(x => x.Channel == channel || ReferenceEquals(x.Sink, sink)))
            throw new ArgumentException("Duplicate adapter or exit channel.");
        var port = _order.SelectMany(n => n.Component.Outputs).SingleOrDefault(p => p.Channel == channel);
        if (port is not Output<T> proposal || !proposal.Proposal)
            throw new ArgumentException($"No compatible proposal on {channel}.");
        _exits.Add(new Exit<T>(channel, Address(proposal), proposal, sink));
    }

    private interface IExit
    {
        string Channel { get; }
        object Sink { get; }
        bool Disabled { get; }
        void Deliver(long tick);
        void Release(long tick);
        ExitInfo Inspect();
    }

    private sealed class Exit<T>(string channel, string source, Output<T> port, ICommitSink<T> sink) : IExit
        where T : unmanaged
    {
        private bool _held, _releaseFailed;
        private long _applied, _withdrawn;
        private string? _error;
        public string Channel => channel;
        public object Sink => sink;
        public bool Disabled => _error != null;
        public ExitInfo Inspect() => new(channel, source, _applied, _withdrawn, _held, _error);

        public void Deliver(long tick)
        {
            if (Disabled) return;
            if (port.PublishedAt != tick || port.Stamp != tick)
            {
                Release(tick);
                return;
            }
            // If an adapter throws after a partial effect, request release once.
            _held = true;
            try
            {
                sink.Apply(tick, port.Value);
                port.DeliveredAt = tick;
                _applied++;
            }
            catch (Exception e)
            {
                _error = "Apply/" + e.GetType().Name;
                Release(tick);
            }
        }

        public void Release(long tick)
        {
            if (!_held || _releaseFailed) return;
            try
            {
                sink.Withdraw(tick);
                _held = false;
                _withdrawn++;
            }
            catch (Exception e)
            {
                _releaseFailed = true;
                _error = (_error == null ? "" : _error + ", ") + "Withdraw/" + e.GetType().Name;
            }
        }
    }
}

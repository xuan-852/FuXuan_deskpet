using System;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;

namespace Next.Host;

// A separate controller for each resident. All state belongs to this owner and
// all acknowledgements are delivered by the next observation, never by Apply.
public sealed class ResidentController : IDisposable
{
    private sealed class Exit : ICommitSink<ResidentPermit>
    {
        internal ResidentPermit? Current;
        public void Apply(long tick, ResidentPermit proposal) => Current = proposal;
        public void Withdraw(long tick) => Current = null;
    }

    private readonly Profile _profile;
    private readonly Assembly[] _libraries;
    private readonly Exit _sink = new();
    private readonly int _seed;
    private ResidentObservation? _input;
    private RuntimeGraph? _graph;
    private bool _closed, _handshake;
    private long _lastEpoch = -1;
    private double _lastTime = -1, _retryAt;
    public const int MaxRestarts = 2;
    public int Restarts { get; private set; }
    public long Sequence { get; private set; }
    public long Incarnation => Restarts + 1L;
    public string Status { get; private set; } = "ready";
    public string Fault { get; private set; } = "";
    public bool Locked => _graph == null && Restarts >= MaxRestarts;
    public GraphInfo? Inspect() => _graph?.Inspect();

    public ResidentController(Profile profile, int seed, params Assembly[] libraries)
    {
        if (profile.TickHz != 4) throw new ArgumentException("Expected the resident decision clock.");
        _profile = profile;
        _libraries = libraries.ToArray();
        _seed = seed;
        _graph = Assemble();
    }

    private RuntimeGraph Assemble()
    {
        var graph = RuntimeGraph.Compile(_profile, _libraries);
        try
        {
            graph.BindSource<ResidentObservation>("/host/observed", tick => _input);
            graph.BindSink("/host/permit", _sink);
            return graph;
        }
        catch { graph.Dispose(); throw; }
    }

    public ResidentPermit? Step(ResidentObservation value)
    {
        if (_closed) throw new ObjectDisposedException(nameof(ResidentController));
        var k = value.Key;
        if (!k.Valid || k.Resident != Incarnation || k.Seed != _seed || k.Epoch < _lastEpoch ||
            k.Now < _lastTime || k.Now == _lastTime && k.Epoch == _lastEpoch && !value.Revoked)
        {
            Status = "stale";
            return null;
        }
        Sequence++;
        _lastEpoch = k.Epoch;
        _lastTime = k.Now;
        if (_graph == null)
        {
            if (Locked || k.Now < _retryAt)
            {
                Status = Locked ? "exhausted" : "cooldown";
                return null;
            }
            Restarts++;
            _handshake = true;
            try { _graph = Assemble(); }
            catch (Exception ex) { return Disable(k.Now, ex.GetType().Name); }
        }
        if (_handshake)
        {
            // Never mint a Bridge epoch. A cold local instance has an independent
            // lifetime, starts revoked and cannot inherit the previous work ticket.
            value.Key = k with { Resident = Incarnation };
            value.Revoked = true;
            value.Motor = default;
            value.Workshop = 0;
            value.Target = 0;
        }
        _sink.Current = null;
        _input = value;
        try
        {
            _graph.Step();
            if (_graph.NeedsRecovery)
            {
                var report = _graph.Inspect();
                var f = report.Faults.FirstOrDefault();
                return Disable(k.Now, f != null ? $"{f.Domain}/{f.Node}/{f.Error}" : "exit");
            }
            if (_handshake)
            {
                _handshake = false;
                Status = "reset";
                return null;
            }
            var permit = _sink.Current;
            Status = !permit.HasValue ? "withdrawn" : permit.Value.Decision.Choice.Active ? "issued" :
                permit.Value.Decision.Choice.Reason ?? "idle";
            return permit;
        }
        catch (Exception ex) { return Disable(k.Now, ex.GetType().Name); }
        finally { _input = null; }
    }

    private ResidentPermit? Disable(double now, string reason)
    {
        var old = _graph;
        _graph = null;
        _sink.Current = null;
        _retryAt = now + (Restarts + 1) * 1.0;
        Fault = reason;
        Status = Locked ? "exhausted" : "fault";
        try { old?.Dispose(); }
        catch (Exception ex) { Fault += "/stop/" + ex.GetType().Name; }
        return null;
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        var graph = _graph;
        _graph = null;
        _input = null;
        _sink.Current = null;
        graph?.Dispose();
    }
}

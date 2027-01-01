using System;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;

namespace Next.WorkHost;

[Export("host.work-request")]
public sealed class RequestSource() : Ingress<WorkRequest>("sample", "/world/work-request");

[Export("host.work-phase")]
public sealed class PhaseSource() : Ingress<WorkPhase>("phase", "/host/work-phase");

[Export("host.work-commit")]
public sealed class Commit : Component
{
    private readonly Input<WorkResult> _result;
    private readonly Output<WorkResult> _decision;

    public Commit()
    {
        _result = In<WorkResult>("result", "/world/work-result");
        _decision = Propose<WorkResult>("decision", "/host/work-result");
    }

    public override void Tick(long tick) => _decision.Write(_result.Read());
}

// The host invokes this graph in event order. ObservationKey.Now remains the
// actual sample time in seconds, even if three graph steps share that time.
public sealed class Adapter : IDisposable
{
    private sealed class Receiver : ICommitSink<WorkResult>
    {
        public WorkResult? Latest;
        public void Apply(long tick, WorkResult proposal) => Latest = proposal;
        public void Withdraw(long tick) => Latest = null;
    }

    private readonly RuntimeGraph _graph;
    private readonly Receiver _receiver = new();
    private WorkPhase? _phase;
    private WorkRequest? _request;
    private bool _fromCaret;

    public Adapter(params Assembly[] assemblies)
    {
        var profile = new Profile(4, new NodeSpec[] {
            new("host.work-request", "source", 1),
            new("host.work-phase", "phase", 1),
            new("workspace.phased37", "workspace", 1),
            new("host.work-commit", "exit", 1)
        }, Array.Empty<LinkSpec>());
        _graph = RuntimeGraph.Compile(profile, assemblies);
        _graph.BindSource<WorkRequest>("/world/work-request", _ => _request);
        _graph.BindSource<WorkPhase>("/host/work-phase", _ => _phase);
        _graph.BindSink("/host/work-result", _receiver);
    }

    public long Steps => _graph.NextTick;
    public WorkResult Latest => _receiver.Latest ?? Stop(default);

    public WorkResult Reserve(WorkRequest request) => Advance(WorkPhase.Reserve, request);

    public WorkResult Evaluate(WorkRequest request)
    {
        _fromCaret = request.Sample.HasCaret;
        return Advance(WorkPhase.Evaluate, request);
    }

    public void Accepted(bool hasCaret)
    {
        var offer = Latest;
        if (offer.RequestPixels == 0) return;
        // A wrong-source receipt also retires its offer. Never keep coordinates.
        Advance(WorkPhase.Accepted, new WorkRequest(offer.Key, default, default,
            false, false, 0, 0, false, hasCaret == _fromCaret));
    }

    public void Reset()
    {
        _fromCaret = false;
        Advance(WorkPhase.Reset, default);
    }

    private static WorkResult Stop(ObservationKey key) =>
        new(key, false, false, false, false, ExitState.Idle, 0, true, false, 0);

    private WorkResult Advance(WorkPhase phase, WorkRequest request)
    {
        _phase = phase;
        _request = request;
        _receiver.Latest = null;
        try
        {
            _graph.Step();
            if (_receiver.Latest is not WorkResult result || result.Key != request.Key)
                _receiver.Latest = Stop(request.Key);
            return Latest;
        }
        finally
        {
            _phase = null;
            _request = null;
        }
    }

    public void Dispose() => _graph.Dispose();
}

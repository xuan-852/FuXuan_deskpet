using System;
using System.Linq;

namespace Next.Runtime;

// Per-graph, one-way adapters. The host supplies a copied value or a missing
// observation for this tick. No component can obtain a host or a callback.
public abstract class Ingress<T> : Component where T : unmanaged
{
    private readonly Output<T> _value;
    private Func<long, T?>? _receive;
    protected Ingress(string name, string channel) => _value = Out<T>(name, channel);

    internal void Bind(Func<long, T?> receive)
    {
        if (_receive != null) throw new InvalidOperationException("Ingress already bound.");
        _receive = receive;
    }

    public sealed override void Start()
    {
        if (_receive == null) throw new InvalidOperationException("Missing host source.");
    }

    public sealed override void Tick(long tick)
    {
        if (_receive!(tick) is T sample) _value.Write(sample);
    }

    public sealed override void Stop() => _receive = null;
}

public sealed partial class RuntimeGraph
{
    public void BindSource<T>(string channel, Func<long, T?> reader) where T : unmanaged
    {
        RequireOwner();
        if (_disposed) throw new ObjectDisposedException(nameof(RuntimeGraph));
        if (reader == null) throw new ArgumentNullException(nameof(reader));
        if (string.IsNullOrWhiteSpace(channel)) throw new ArgumentException(nameof(channel));
        if (_started != 0) throw new InvalidOperationException("Bind inputs before the first step.");
        var port = _order.SelectMany(n => n.Component.Outputs).SingleOrDefault(p => p.Channel == channel);
        if (port?.Owner is not Ingress<T> source || port is not Output<T> || port.Proposal)
            throw new ArgumentException($"No compatible ingress on {channel}.");
        source.Bind(reader);
    }

    public bool NeedsRecovery
    {
        get { RequireOwner(); return _faulted || Degraded; }
    }
}

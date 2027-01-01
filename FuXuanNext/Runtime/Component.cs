using System;
using System.Collections.Generic;

namespace Next.Runtime;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ExportAttribute(string id) : Attribute
{
    public string Id { get; } = id;
}

// Constructors only declare ports. Acquire resources in Start and release them in Stop.
public abstract class Component
{
    internal readonly List<InputPort> Inputs = new();
    internal readonly List<OutputPort> Outputs = new();
    internal readonly List<IQueryPort> Queries = new();
    internal FunctionDefinition? Function;
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    [ThreadStatic] private static Component? _active;
    internal long Now { get; private set; }
    protected string Instance { get; private set; } = "";
    protected int TickHz { get; private set; }
    protected int Period { get; private set; }

    protected IReadOnlyList<FunctionBinding<TRequest, TResult>> Collect<TRequest, TResult>(string channel)
        where TRequest : unmanaged where TResult : unmanaged
    {
        if (Instance.Length != 0 || string.IsNullOrWhiteSpace(channel) || Queries.Exists(q => q.Channel == channel))
            throw new ArgumentException($"Invalid or duplicate query channel {channel}.");
        var port = new QueryPort<TRequest, TResult>(this, channel);
        Queries.Add(port);
        return port.Items.AsReadOnly();
    }

    protected Input<T> In<T>(string name, string? channel = null, int maxAge = 0,
        bool optional = false, bool previous = false, bool requireSource = false) where T : unmanaged
    {
        Declare(name, channel);
        if (maxAge < 0 || (previous && maxAge == 0))
            throw new ArgumentException($"Invalid maxAge for {name} (previous needs at least one tick).");
        var port = new Input<T>(this, name, channel, maxAge, optional, previous);
        port.RequireSource = requireSource || !optional;
        Inputs.Add(port);
        return port;
    }

    protected Output<T> Out<T>(string name, string? channel = null) where T : unmanaged
    {
        Declare(name, channel);
        var port = new Output<T>(this, name, channel);
        Outputs.Add(port);
        return port;
    }

    // The adapter's successful handoff is visible on the following tick only.
    // It proves dispatch; presentation must still be measured separately.
    protected Input<T> Dispatched<T>(string name, string channel) where T : unmanaged
    {
        var input = In<T>(name, channel, 1, optional: true, previous: true, requireSource: true);
        input.DispatchOnly = true;
        return input;
    }

    // No adapter is reachable here. Only a host may consume the proposal after the step.
    protected Output<T> Propose<T>(string name, string channel) where T : unmanaged
    {
        if (string.IsNullOrWhiteSpace(channel)) throw new ArgumentException(nameof(channel));
        var port = Out<T>(name, channel);
        port.Proposal = true;
        return port;
    }

    private void Declare(string name, string? channel)
    {
        if (Instance.Length != 0) throw new InvalidOperationException("Port declarations are closed.");
        if (!Profile.IsName(name) || !_names.Add(name))
            throw new ArgumentException($"Invalid or duplicate port '{name}'.");
        if (channel != null && (channel.Length == 0 || Array.Exists(channel.ToCharArray(), char.IsWhiteSpace)))
            throw new ArgumentException($"Invalid channel '{channel}'.");
    }

    internal void Configure(NodeSpec spec, int tickHz) =>
        (Instance, Period, TickHz) = (spec.Name, spec.Period, tickHz);

    internal TResult Evaluate<TRequest, TResult>(Func<TRequest, TResult> evaluate, TRequest request)
    {
        RequireTick();
        _active = null;
        try { return evaluate(request); }
        finally { _active = this; }
    }

    internal void RequireTick()
    {
        if (!ReferenceEquals(_active, this))
            throw new InvalidOperationException($"Port access outside {Instance}.Tick.");
    }

    internal void Execute(long tick)
    {
        Now = tick;
        var outer = _active;
        _active = this;
        try { Tick(tick); }
        finally { _active = outer; }
        // RuntimeGraph checks the time budget before publishing these pending values.
    }

    public virtual void Start() { }
    public abstract void Tick(long tick);
    public virtual void Stop() { }
}

public enum Availability { Disconnected, Missing, Expired, Fresh }

public abstract class Port
{
    internal readonly Component Owner;
    internal readonly string Name;
    internal readonly string? Channel;
    internal readonly Type DataType;
    private protected Port(Component owner, string name, string? channel, Type dataType) =>
        (Owner, Name, Channel, DataType) = (owner, name, channel, dataType);
}

public abstract class InputPort : Port
{
    internal readonly int MaxAge;
    internal readonly bool Optional;
    internal readonly bool Previous;
    internal OutputPort? Source;
    internal bool Explicit, RequireSource, DispatchOnly;
    internal long Reads, Misses, Expirations;

    private protected InputPort(Component owner, string name, string? channel, Type type,
        int maxAge, bool optional, bool previous) : base(owner, name, channel, type) =>
        (MaxAge, Optional, Previous) = (maxAge, optional, previous);

    internal long Time => Source == null ? -1 : Previous ? Source.OlderStamp : Source.Stamp;

    internal Availability StateAt(long tick)
    {
        if (Source == null) return Availability.Disconnected;
        long time = Time;
        if (time < 0) return Availability.Missing;
        return tick - time > MaxAge ? Availability.Expired : Availability.Fresh;
    }

    public Availability Status { get { Owner.RequireTick(); return StateAt(Owner.Now); } }
}

public sealed class Input<T> : InputPort where T : unmanaged
{
    internal Input(Component owner, string name, string? channel, int age, bool optional, bool previous)
        : base(owner, name, channel, typeof(T), age, optional, previous) { }

    public bool TryRead(out T value) => TryRead(out value, out _);

    public bool TryRead(out T value, out long stamp)
    {
        if (Status == Availability.Fresh && Source is Output<T> output)
        {
            Reads++;
            stamp = Time;
            value = Previous ? output.Older : output.Value;
            return true;
        }
        stamp = -1;
        value = default;
        return false;
    }

    public T Read() => TryRead(out var value) ? value :
        throw new InvalidOperationException($"Input {Name} is {Status}.");
}

public abstract class OutputPort : Port
{
    internal long Stamp = -1, OlderStamp = -1, PublishedAt = -1;
    internal long Writes, Rejected;
    internal bool Proposal;
    internal long DeliveredAt = -1;
    internal abstract void Retract();
    private protected OutputPort(Component owner, string name, string? channel, Type type)
        : base(owner, name, channel, type) { }
    internal abstract void Snapshot();
    internal abstract void Commit();
    internal abstract object Box();
}

public sealed class Output<T> : OutputPort where T : unmanaged
{
    internal T Value, Older;
    private T _pending;
    private long _pendingStamp = -1;

    internal Output(Component owner, string name, string? channel) : base(owner, name, channel, typeof(T)) { }

    public void Write(T value)
    {
        if (!TryWrite(value, Owner.Now)) throw new InvalidOperationException($"Rejected write to {Name}.");
    }

    // Explicit acquisition tick. Never re-stamp an old sample as new on arrival.
    public bool TryWrite(T value, long stamp)
    {
        Owner.RequireTick();
        if (_pendingStamp >= 0) throw new InvalidOperationException($"Duplicate write to {Name} in one tick.");
        if (stamp <= Stamp || stamp > Owner.Now)
        {
            Rejected++;
            return false;
        }
        (_pending, _pendingStamp) = (value, stamp);
        return true;
    }

    internal override void Snapshot()
    {
        (Older, OlderStamp) = Proposal && DeliveredAt != PublishedAt ? (default, -1) : (Value, Stamp);
    }
    internal override object Box() => Value;
    internal override void Retract()
    {
        // Earlier successfully sealed ticks stay frozen for previous inputs until the
        // next snapshot, independent of which sibling group was scheduled first.
        Stamp = PublishedAt = _pendingStamp = -1;
        Value = _pending = default;
    }
    internal override void Commit()
    {
        if (_pendingStamp < 0) return;
        (Value, Stamp, PublishedAt) = (_pending, _pendingStamp, Owner.Now);
        _pendingStamp = -1;
        Writes++;
    }
}

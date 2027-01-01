using System;
using System.Collections.Generic;
using System.Linq;

// Unity owns the phase clocks. A fresh sample starts every dynamic pass.
// Only installed objects (Startup..Services) are readable in later phases.
public enum FxDomain { Startup, Window, Services, Observe, Think, Resolve, Command, Present, ServiceResult }

public abstract class FxPort
{
    public readonly string Name;
    public readonly Type Type;
    public readonly bool Optional;
    protected FxPort(string name, Type type, bool optional = false)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(nameof(name));
        Name = name;
        Type = type;
        Optional = optional;
    }
}

public sealed class FxPort<T> : FxPort
{
    public FxPort(string name, bool optional = false) : base(name, typeof(T), optional) { }
}

public sealed class FxUnit
{
    public readonly string Id;
    public readonly FxDomain Domain;
    public readonly IReadOnlyList<FxPort> Outputs;
    public FxPort Output => Outputs[0]; // original single-output API
    public readonly IReadOnlyList<FxPort> Inputs;
    internal readonly Action<FxInputs,FxOutputs> Update;
    internal readonly bool FromHost;
    internal readonly Action Shutdown;
    private FxPort boundary;
    internal Type Implementation { get; private set; }

    // Boundaries are stamped by the adapter which owns the side effect.
    // A plain node publishing an identically named output is not an adapter.
    internal FxUnit WithBoundary(FxPort port, Type implementation = null)
    {
        if (boundary != null || !Outputs.Contains(port))
            throw new InvalidOperationException("Invalid boundary on " + Id);
        boundary = port;
        Implementation = implementation;
        return this;
    }

    internal bool IsBoundary(FxPort port) => boundary != null &&
        boundary.Name == port.Name && boundary.Type == port.Type;

    private FxUnit(string id, FxDomain domain, FxPort[] outputs, Action<FxInputs,FxOutputs> update,
        FxPort[] inputs, bool fromHost, Action shutdown)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException(nameof(id));
        if (!Enum.IsDefined(typeof(FxDomain), domain)) throw new ArgumentException(nameof(domain));
        if (outputs == null || outputs.Length == 0 || outputs.Any(p => p == null || p.Optional))
            throw new ArgumentException("Declare at least one required output: " + id);
        if (inputs == null || inputs.Any(p => p == null)) throw new ArgumentException(nameof(inputs));
        Id = id;
        Domain = domain;
        Outputs = Array.AsReadOnly((FxPort[])outputs.Clone());
        Inputs = Array.AsReadOnly((FxPort[])inputs.Clone());
        Update = update ?? throw new ArgumentNullException(nameof(update));
        FromHost = fromHost;
        Shutdown = shutdown;
    }

    // Expand a typed fan-in at compile time. The resulting graph has ordinary,
    // named dependencies and the same uniqueness, cycle and clock checks.
    // A catalog factory can safely be reused across profiles.
    Func<FxPort[],FxUnit> bind;
    internal FxUnit Bind(FxPort[] ports) => bind == null ? this : bind(ports);
    public static FxUnit Collect<T>(string id, FxDomain domain, string prefix, FxPort<T[]> output)
    {
        if (string.IsNullOrEmpty(prefix)) throw new ArgumentException(nameof(prefix));
        var template = Provide(id,domain,output,_ => throw new InvalidOperationException("Unbound collector"));
        template.bind = ports =>
        {
            var sources = ports.Where(p => p.Name.StartsWith(prefix,StringComparison.Ordinal))
                .OrderBy(p => p.Name,StringComparer.Ordinal).Select(p => p as FxPort<T> ??
                    throw new InvalidOperationException("Unexpected type in " + prefix + p.Name)).ToArray();
            return Provide(id,domain,output,data =>
            {
                var values = new T[sources.Length];
                for (int i = 0; i < sources.Length; ++i) values[i] = data.Read(sources[i]);
                return values;
            },sources);
        };
        return template;
    }

    public static FxUnit Define(string id, FxDomain domain, FxPort[] inputs, FxPort[] outputs,
        Action<FxInputs,FxOutputs> update, Action shutdown = null) =>
        new FxUnit(id, domain, outputs, update, inputs, false, shutdown);

    public static FxUnit Provide<T>(string id, FxDomain domain, FxPort<T> output,
        Func<FxInputs,T> run, params FxPort[] inputs) => Single(id,domain,output,run,false,inputs);

    internal static FxUnit Capture(string id,FxDomain domain,FxPort[] outputs,Action<FxInputs,FxOutputs> update) =>
        new FxUnit(id,domain,outputs,update,Array.Empty<FxPort>(),true,null);

    // Only built-in boundary adapters may unpack a Unity clock sample.
    internal static FxUnit Ingress<T>(string id, FxDomain domain, FxPort<T> output,
        Func<FxInputs,T> run, params FxPort[] inputs) => Single(id,domain,output,run,true,inputs);

    static FxUnit Single<T>(string id,FxDomain domain,FxPort<T> output,
        Func<FxInputs,T> run,bool host,FxPort[] inputs)
    {
        if (run == null) throw new ArgumentNullException(nameof(run));
        return new FxUnit(id,domain,new FxPort[]{output},(i,o) => o.Write(output,run(i)),inputs,host,null);
    }
}

public sealed class FxInputs
{
    readonly Dictionary<string, FxGraph.Slot> inputs;
    readonly Dictionary<string,Type> absent;
    internal object Sample;
    internal bool Active;
    internal FxInputs(Dictionary<string,FxGraph.Slot> inputs,Dictionary<string,Type> absent)
    { this.inputs = inputs; this.absent = absent; }

    public T Source<T>() => Active && Sample is T item ? item :
        throw new InvalidOperationException("No host sample " + typeof(T).Name);

    public T Read<T>(FxPort<T> port)
    {
        if (!Active || !inputs.TryGetValue(port.Name,out var source) || source.Port.Type != typeof(T))
            throw new InvalidOperationException("Undeclared or inactive input " + port.Name);
        return source.Read<T>();
    }

    public bool TryRead<T>(FxPort<T> port, out T value)
    {
        if (Active && absent.TryGetValue(port.Name,out var type) && type == typeof(T))
        { value = default; return false; }
        value = Read(port);
        return true;
    }
}

public sealed class FxOutputs
{
    internal readonly Dictionary<string,FxGraph.Slot> Ports = new Dictionary<string,FxGraph.Slot>(StringComparer.Ordinal);
    internal bool Active;
    public void Write<T>(FxPort<T> port, T value)
    {
        if (!Active || !Ports.TryGetValue(port.Name,out var slot) || slot.Port.Type != typeof(T))
            throw new InvalidOperationException("Undeclared or inactive output " + port.Name);
        if (slot.Value != null) throw new InvalidOperationException("Duplicate write " + port.Name);
        slot.Value = (object)value ?? throw new InvalidOperationException("Null output " + port.Name);
    }
}

// One writer per name. Multiple outputs of one component are committed together.
// Only declared edges determine ordering. No callback runs during graph validation.
public sealed partial class FxGraph : IDisposable
{
    internal sealed class Slot
    {
        internal readonly FxPort Port;
        internal readonly Binding Owner;
        internal object Value;
        internal long Reads;
        internal Slot(FxPort port, Binding owner) { Port=port; Owner=owner; }
        internal T Read<T>()
        {
            if (!Owner.Ready || !(Value is T value)) throw new InvalidOperationException("No current output " + Port.Name);
            Reads++;
            return value;
        }
    }

    internal sealed class Binding
    {
        internal readonly FxUnit Unit;
        internal readonly Dictionary<string,Slot> Edges = new Dictionary<string,Slot>(StringComparer.Ordinal);
        internal readonly Dictionary<string,Type> Absent = new Dictionary<string,Type>(StringComparer.Ordinal);
        internal readonly FxInputs Context;
        internal readonly FxOutputs Published = new FxOutputs();
        internal long Count, Applied;
        internal bool Fault, Ready;
        internal Binding(FxUnit unit) { Unit = unit; Context = new FxInputs(Edges,Absent); }
        internal void Clear()
        {
            Ready = false;
            foreach (var slot in Published.Ports.Values) slot.Value = null;
        }
    }

    readonly Dictionary<string,Slot> outputs = new Dictionary<string,Slot>(StringComparer.Ordinal);
    readonly Dictionary<string,Binding> ids = new Dictionary<string,Binding>(StringComparer.Ordinal);
    readonly Dictionary<FxDomain,List<Binding>> order = new Dictionary<FxDomain,List<Binding>>();
    readonly HashSet<FxDomain> running = new HashSet<FxDomain>();
    readonly HashSet<FxDomain> mounted = new HashSet<FxDomain>();
    bool disposed, updating;
    public int Schema { get; }
    public IEnumerable<FxUnit> Units => order.OrderBy(p => p.Key).SelectMany(p => p.Value).Select(b => b.Unit);
    public bool Contains(string id) => ids.ContainsKey(id);
    // A factory being installed does not prove that its output ran on a body.
    public long Applied(string id) => ids[id].Applied;
    internal Action Usage(FxPort port)
    {
        var owner = Require(port,"usage").Owner;
        return () => { if (!disposed) owner.Applied++; };
    }
    public long Count(string id) => ids[id].Count;
    public bool Failed(string id) => ids[id].Fault;
    public long Reads(FxPort port) => Require(port,"report").Reads;
    public bool Ready(string id) => ids[id].Ready;

    public FxGraph(IEnumerable<FxUnit> units,int schema = 0)
    {
        Schema = schema;
        var nodes = new List<Binding>();
        var templates = units.ToArray();
        var ports = templates.SelectMany(t => t.Outputs).ToArray();
        foreach (var template in templates)
        {
            var unit = template.Bind(ports);
            if (ids.ContainsKey(unit.Id)) throw new InvalidOperationException("Duplicate component " + unit.Id);
            var binding = new Binding(unit);
            nodes.Add(binding);
            ids.Add(unit.Id,binding);
            foreach (var port in unit.Outputs)
            {
                if (outputs.TryGetValue(port.Name,out var other))
                    throw new InvalidOperationException("Duplicate output " + port.Name + " from " + other.Owner.Unit.Id + " and " + unit.Id);
                var slot = new Slot(port,binding);
                outputs.Add(port.Name,slot);
                binding.Published.Ports.Add(port.Name,slot);
            }
        }
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
        if (BindNext(nodes)) return;
#endif
        foreach (var b in nodes)
        {
            foreach (var port in b.Unit.Inputs)
            {
                if (b.Edges.ContainsKey(port.Name) || b.Absent.ContainsKey(port.Name))
                    throw new InvalidOperationException("Duplicate input " + b.Unit.Id + " / " + port.Name);
                if (port.Optional && !outputs.ContainsKey(port.Name))
                { b.Absent.Add(port.Name,port.Type); continue; }
                var upstream = Require(port,b.Unit.Id);
                var from = upstream.Owner.Unit.Domain;
                if (from != b.Unit.Domain && (from > FxDomain.Services || from > b.Unit.Domain))
                    throw new InvalidOperationException("Cross-clock input needs explicit snapshot: " + b.Unit.Id + " <- " + port.Name);
                b.Edges.Add(port.Name,upstream);
            }
        }
        var visiting = new HashSet<Binding>();
        var sorted = new HashSet<Binding>();
        foreach (var b in nodes) Visit(b,visiting,sorted);
    }

    Slot Require(FxPort port,string id)
    {
        if (!outputs.TryGetValue(port.Name,out var source))
            throw new InvalidOperationException("Missing " + port.Name + " required by " + id);
        if (source.Port.Type != port.Type)
            throw new InvalidOperationException("Type mismatch " + port.Name + " from " + source.Owner.Unit.Id + " to " + id);
        return source;
    }

    public void RequireBoundary(FxPort port)
    {
        var unit = Require(port, "boundary").Owner.Unit;
        if (!unit.IsBoundary(port))
            throw new System.IO.InvalidDataException("Missing trusted adapter for " + port.Name + " on " + unit.Id);
    }

    public bool HasPort(FxPort port) => outputs.TryGetValue(port.Name, out var slot) && slot.Port.Type == port.Type;

    public void RequireDomain(FxPort port,FxDomain domain)
    {
        if (Require(port,"profile").Owner.Unit.Domain != domain)
            throw new InvalidOperationException(port.Name + " must run in " + domain);
    }

    public void RequirePath(FxPort upstream,FxPort downstream)
    {
        var expected = Require(upstream,"path");
        var seen = new HashSet<Binding>();
        bool DependsOn(Binding node)
        {
            if (!seen.Add(node)) return false;
            foreach (var edge in node.Edges.Values)
                if (edge == expected || DependsOn(edge.Owner)) return true;
            return false;
        }
        if (!DependsOn(Require(downstream,"path").Owner))
            throw new InvalidOperationException("Missing dependency " + upstream.Name + " -> " + downstream.Name);
    }

    public string Provider(FxPort port) => Require(port,"profile").Owner.Unit.Id;
    public T Read<T>(FxPort<T> port)
    {
        if (updating) throw new InvalidOperationException("Read inside update must use declared inputs: " + port.Name);
        return Require(port,"consumer").Read<T>();
    }

    void Visit(Binding b, HashSet<Binding> visiting, HashSet<Binding> sorted)
    {
        if (sorted.Contains(b)) return;
        if (!visiting.Add(b)) throw new InvalidOperationException("Dependency cycle at " + b.Unit.Id + " / " + b.Unit.Output.Name);
        foreach (var input in b.Edges.Values) Visit(input.Owner,visiting,sorted);
        if (!order.TryGetValue(b.Unit.Domain,out var list)) order[b.Unit.Domain] = list = new List<Binding>();
        list.Add(b);
        visiting.Remove(b);
        sorted.Add(b);
    }

    void InvokeUnit(Binding b, object sample)
    {
        b.Context.Active = b.Published.Active = true;
        if (Schema < 3 || b.Unit.FromHost) b.Context.Sample = sample;
        try
        {
            foreach (var edge in b.Edges.Values)
                if (!edge.Owner.Ready)
                    throw new InvalidOperationException("Inactive input " + edge.Port.Name + " for " + b.Unit.Id);
            b.Unit.Update(b.Context,b.Published);
            foreach (var slot in b.Published.Ports.Values)
                if (slot.Value == null) throw new InvalidOperationException("Missing write " + slot.Port.Name);
            b.Count++;
            b.Fault = false;
            b.Ready = true;
        }
        catch { b.Clear(); b.Fault = true; throw; }
        finally { b.Context.Sample = null; b.Context.Active = b.Published.Active = false; }
    }

    public void Run(FxDomain domain, object sample)
    {
        if (disposed) throw new ObjectDisposedException(nameof(FxGraph));
        if (updating) throw new InvalidOperationException("Nested update: " + domain);
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
        if (UsesNext)
        {
            updating = domain > FxDomain.Services;
            try { phases.Run((int)domain,sample); }
            finally { updating = false; }
            return;
        }
#endif
        if (mounted.Contains(domain) || !order.TryGetValue(domain,out var list)) return;
        if (!running.Add(domain)) throw new InvalidOperationException("Recursive " + domain);
        updating = Schema == 3 && domain > FxDomain.Services;
        try
        {
            foreach (var b in list) b.Clear();
            foreach (var b in list) InvokeUnit(b,sample);
            if (domain <= FxDomain.Services) mounted.Add(domain);
        }
        finally { running.Remove(domain); updating = false; }
    }

    public void Dispose()
    {
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
        if (phases?.Running == true) throw new InvalidOperationException("Cannot dispose an active graph");
#endif
        if (running.Count != 0) throw new InvalidOperationException("Cannot dispose an active graph");
        if (disposed) return;
        disposed = true;
        List<Exception> errors = null;
        foreach (var unit in Units.Reverse())
        {
            ids[unit.Id].Clear();
            try { unit.Shutdown?.Invoke(); }
            catch (Exception ex) { (errors ??= new List<Exception>()).Add(ex); }
        }
        if (errors != null) throw new AggregateException(errors);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

// Domains are driven by the owning Unity or service clock. Data from an
// earlier tick must enter through an explicit sample, never an implicit edge.
public enum FxDomain { Startup, Window, Services, Observe, Think, Command, Present, ServiceResult }

public abstract class FxPort
{
    public readonly string Name;
    public readonly Type Type;
    protected FxPort(string name, Type type)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(nameof(name));
        Name = name;
        Type = type;
    }
}

public sealed class FxPort<T> : FxPort
{
    public FxPort(string name) : base(name, typeof(T)) { }
}

public sealed class FxUnit
{
    public readonly string Id;
    public readonly FxDomain Domain;
    public readonly FxPort Output;
    public readonly IReadOnlyList<FxPort> Inputs;
    internal readonly Func<FxInputs, object> Run;

    private FxUnit(string id, FxDomain domain, FxPort output, Func<FxInputs,object> run, FxPort[] inputs)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException(nameof(id));
        Id = id;
        Domain = domain;
        Output = output ?? throw new ArgumentNullException(nameof(output));
        Run = run;
        Inputs = Array.AsReadOnly((FxPort[])inputs.Clone());
    }

    public static FxUnit Provide<T>(string id, FxDomain domain, FxPort<T> output,
        Func<FxInputs,T> run, params FxPort[] inputs)
    {
        if (run == null) throw new ArgumentNullException(nameof(run));
        return new FxUnit(id, domain, output, ctx => run(ctx), inputs);
    }
}

public sealed class FxInputs
{
    private readonly Dictionary<string, FxGraph.Binding> inputs;
    internal object Sample;
    internal FxInputs(Dictionary<string, FxGraph.Binding> inputs) { this.inputs = inputs; }
    public T Source<T>() => Sample is T item ? item : throw new InvalidOperationException("Missing " + typeof(T).Name);
    public T Read<T>(FxPort<T> port)
    {
        if (!inputs.TryGetValue(port.Name, out var source) || source.Unit.Output.Type != typeof(T))
            throw new InvalidOperationException("Undeclared input " + port.Name);
        return source.Read<T>();
    }
}

// One producer per named port, arbitrary fan-out. Constructing a graph never
// invokes user code. This matters because adding a Unity component can run Awake.
public sealed class FxGraph
{
    internal sealed class Binding
    {
        internal readonly FxUnit Unit;
        internal readonly Dictionary<string, Binding> Edges = new Dictionary<string, Binding>(StringComparer.Ordinal);
        internal readonly FxInputs Context;
        internal object Value;
        internal long Count;
        internal bool Fault;
        internal Binding(FxUnit unit) { Unit = unit; Context = new FxInputs(Edges); }
        internal T Read<T>()
        {
            if (Fault || Count == 0 || !(Value is T value))
                throw new InvalidOperationException("No current output " + Unit.Output.Name);
            return value;
        }
    }

    readonly Dictionary<string,Binding> outputs = new Dictionary<string,Binding>(StringComparer.Ordinal);
    readonly Dictionary<string,Binding> ids = new Dictionary<string,Binding>(StringComparer.Ordinal);
    readonly Dictionary<FxDomain,List<Binding>> order = new Dictionary<FxDomain,List<Binding>>();
    readonly HashSet<FxDomain> running = new HashSet<FxDomain>();
    readonly HashSet<FxDomain> mounted = new HashSet<FxDomain>();
    public IEnumerable<FxUnit> Units => order.OrderBy(p => p.Key).SelectMany(p => p.Value).Select(b => b.Unit);
    public bool Contains(string id) => ids.ContainsKey(id);
    public long Count(string id) => ids[id].Count;
    public bool Failed(string id) => ids[id].Fault;

    public FxGraph(IEnumerable<FxUnit> units)
    {
        var nodes = new List<Binding>();
        foreach (var unit in units)
        {
            if (ids.ContainsKey(unit.Id)) throw new InvalidOperationException("Duplicate component " + unit.Id);
            if (outputs.TryGetValue(unit.Output.Name, out var other))
                throw new InvalidOperationException("Duplicate output " + unit.Output.Name + " from " + other.Unit.Id + " and " + unit.Id);
            var binding = new Binding(unit);
            nodes.Add(binding);
            outputs.Add(unit.Output.Name,binding);
            ids.Add(unit.Id,binding);
        }
        foreach (var b in nodes)
        {
            foreach (var port in b.Unit.Inputs)
            {
                var upstream = Require(port, b.Unit.Id);
                if (upstream.Unit.Domain != b.Unit.Domain &&
                    (upstream.Unit.Domain > FxDomain.Services || upstream.Unit.Domain > b.Unit.Domain))
                    throw new InvalidOperationException("Cross-clock input needs explicit snapshot: " + b.Unit.Id + " <- " + port.Name);
                b.Edges.Add(port.Name,upstream);
            }
        }
        var visiting = new HashSet<Binding>();
        var sorted = new HashSet<Binding>();
        foreach (var b in nodes) Visit(b,visiting,sorted);
    }

    Binding Require(FxPort port, string id)
    {
        if (!outputs.TryGetValue(port.Name,out var source))
            throw new InvalidOperationException("Missing " + port.Name + " required by " + id);
        if (source.Unit.Output.Type != port.Type)
            throw new InvalidOperationException("Type mismatch " + port.Name + " from " + source.Unit.Id + " to " + id);
        return source;
    }

    public string Provider(FxPort port) => Require(port,"profile").Unit.Id;
    public T Read<T>(FxPort<T> port) => Require(port,"consumer").Read<T>();

    void Visit(Binding b, HashSet<Binding> visiting, HashSet<Binding> sorted)
    {
        if (sorted.Contains(b)) return;
        if (!visiting.Add(b))
            throw new InvalidOperationException("Dependency cycle at " + b.Unit.Id + " / " + b.Unit.Output.Name);
        foreach (var input in b.Edges.Values) Visit(input,visiting,sorted);
        if (!order.TryGetValue(b.Unit.Domain,out var list)) order[b.Unit.Domain] = list = new List<Binding>();
        list.Add(b);
        visiting.Remove(b);
        sorted.Add(b);
    }

    public void Run(FxDomain domain, object sample)
    {
        if (mounted.Contains(domain) || !order.TryGetValue(domain,out var list)) return;
        if (!running.Add(domain)) throw new InvalidOperationException("Recursive " + domain);
        try
        {
            // Failed producers must not leave stale values available to downstream consumers.
            foreach (var b in list) b.Value = null;
            foreach (var b in list)
            {
                b.Context.Sample = sample;
                try
                {
                    foreach (var input in b.Edges.Values)
                        if (input.Value == null || input.Fault)
                            throw new InvalidOperationException("Inactive input " + input.Unit.Id + " for " + b.Unit.Id);
                    b.Value = b.Unit.Run(b.Context) ?? throw new InvalidOperationException("Null output from " + b.Unit.Id);
                    b.Count++;
                    b.Fault = false;
                }
                catch { b.Fault = true; throw; }
                finally { b.Context.Sample = null; }
            }
            if (domain <= FxDomain.Services) mounted.Add(domain);
        }
        finally { running.Remove(domain); }
    }
}

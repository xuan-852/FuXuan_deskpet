using System;
using System.Collections.Generic;
using System.Linq;

// Factories run once per registered layer on each resident. Only a pose writer
// is shared across the boundary. The rig and final Commit remain host-owned.
public static class FxPose
{
    public enum Role { Gaze, MicroLife, Synergy, Garment, Stance, Proximity, FootSupport, BoundaryLean, Soul, Seat, Reply, Reading, StarArray, Glance, FirstStar }
    public delegate Action<PoseFrame> LayerFactory(Action<PoseFrame> original);
    public delegate void SourceWriter(PoseFrame frame, IPoseSource source);
    public static readonly FxPort<SourceWriter> SourcePort = new FxPort<SourceWriter>("pose/source");
    public static FxPort<LayerFactory> Port(Role role) => new FxPort<LayerFactory>("pose/layer/" + role);
    static readonly Role[] roles = (Role[])Enum.GetValues(typeof(Role));

    public static FxUnit Layer(string id, Role role, LayerFactory create)
    {
        if (create == null) throw new ArgumentNullException(nameof(create));
        if (!Enum.IsDefined(typeof(Role),role)) throw new ArgumentException(nameof(role));
        return FxUnit.Provide(id,FxDomain.Startup,Port(role),_ => create);
    }

    public static FxUnit Source(string id, SourceWriter write)
    {
        if (write == null) throw new ArgumentNullException(nameof(write));
        return FxUnit.Provide(id,FxDomain.Startup,SourcePort,_ => write);
    }

    // New layers need no enum entry. Their stable output names prevent duplicate
    // owners. Equal-order extensions run in lexical port order.
    public static FxUnit Extra(string id, string channel, Func<IPoseLayer> create)
    {
        if (create == null) throw new ArgumentNullException(nameof(create));
        if (string.IsNullOrWhiteSpace(channel)) throw new ArgumentException(nameof(channel));
        return FxUnit.Provide(id,FxDomain.Startup,
            new FxPort<Func<IPoseLayer>>("pose/extra/" + channel), _ => create);
    }

    internal static void Register(FxCatalog catalog)
    {
        foreach (var role in roles)
            catalog.Register(Layer("pose." + role.ToString().ToLowerInvariant(),role,original => original));
        catalog.Register(Source("pose.source",(frame,source) => source?.WritePose(frame)));
    }

    internal static void Validate(FxGraph graph)
    {
        bool hasLayers = false;
        foreach (var node in graph.Units)
        foreach (var port in node.Outputs)
        {
            if (!port.Name.StartsWith("pose/", StringComparison.Ordinal)) continue;
            graph.RequireDomain(port,FxDomain.Startup);
            if (port.Name.StartsWith("pose/extra/",StringComparison.Ordinal) && port is FxPort<Func<IPoseLayer>>) continue;
            if (port.Name != SourcePort.Name && !roles.Any(r => Port(r).Name == port.Name))
                throw new InvalidOperationException("Unknown pose contract " + port.Name);
            hasLayers = true;
        }
        if (!hasLayers) return; // The complete archived R35 chain is installed directly.
        graph.RequireDomain(SourcePort,FxDomain.Startup);
        foreach (var role in roles) graph.RequireDomain(Port(role),FxDomain.Startup);
    }

    internal static IEnumerable<IPoseLayer> Extras(FxGraph graph)
    {
        if (graph == null) yield break;
        foreach (var port in graph.Units.SelectMany(u => u.Outputs).OfType<FxPort<Func<IPoseLayer>>>()
            .Where(p => p.Name.StartsWith("pose/extra/", StringComparison.Ordinal)).OrderBy(p => p.Name,StringComparer.Ordinal))
        {
#if UNITY_EDITOR || FX_DAILY
            if (graph.HasPort(FxBody51.Coordinator) && FxBody51.Managed(port.Name)) continue;
#endif
            var layer = graph.Read(port)() ?? throw new InvalidOperationException("Missing pose layer " + port.Name);
            yield return new ExtraLayer(layer,graph.Usage(port));
        }
    }

    internal sealed class ExtraLayer : IPoseLayer, IDisposable
    {
        readonly IPoseLayer layer;
        readonly Action used;
        public int Order => layer.Order;
#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
        public string TraceLabel => layer.GetType().Name;
#endif
        internal ExtraLayer(IPoseLayer layer, Action used) { this.layer = layer; this.used = used; }
        public void ApplyPose(PoseFrame frame)
        {
            if (layer is UnityEngine.Behaviour b && !b.isActiveAndEnabled) return;
            layer.ApplyPose(frame);
            used();
        }
        public void Dispose() => (layer as IDisposable)?.Dispose();
    }

    public static Action<PoseFrame> Bind(FxGraph graph, Role role, Action<PoseFrame> original)
    {
        if (graph == null || !graph.HasPort(SourcePort)) return original;
        var port = Port(role);
        var write = graph.Read(port)(original) ?? throw new InvalidOperationException("Missing pose writer " + port.Name);
        var usage = graph.Usage(port);
        return frame => { write(frame); usage(); };
    }
}

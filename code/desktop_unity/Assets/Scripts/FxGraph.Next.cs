#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
using System;
using System.Collections.Generic;
using System.Linq;
using Next.Runtime;
using Newtonsoft.Json.Linq;

// Legacy units are thin host adapters here. Next owns binding, the
// execution schedule, phase invalidation and the one-time mount boundary.
public sealed partial class FxGraph
{
    internal static readonly FxPort<bool> PhaseClock = new FxPort<bool>("machine/phase-clock");

    [FxExport("executor.phased")]
    static FxUnit Clock() => FxUnit.Provide("executor.phased",FxDomain.Startup,PhaseClock,_ => true);

    PhaseExecutor<Binding> phases;
    public bool UsesNext => phases != null;
    internal long Pass(FxDomain domain) => phases?.Pass((int)domain) ?? 0;

    bool BindNext(List<Binding> nodes)
    {
        if (!outputs.TryGetValue(PhaseClock.Name,out var clock)) return false;
        if (Schema != 3 || !ReferenceEquals(clock.Port,PhaseClock) || clock.Owner.Unit.Domain != FxDomain.Startup)
            throw new InvalidOperationException("Invalid host clock");
        PhasePort Describe(FxPort p) => new PhasePort(p.Name,p.Type,p.Optional);
        phases = new PhaseExecutor<Binding>(nodes.Select(b => new PhaseNode<Binding>(b,b.Unit.Id,
            (int)b.Unit.Domain,b.Unit.Inputs.Select(Describe).ToArray(),b.Unit.Outputs.Select(Describe).ToArray())),
            (int)FxDomain.Services,b => b.Clear(),InvokeUnit);
        foreach (var wire in phases.Wires)
        {
            var port = wire.Input;
            if (wire.Source == null) wire.Sink.Absent.Add(port.Name,port.Type);
            else wire.Sink.Edges.Add(port.Name,wire.Source.Published.Ports[port.Name]);
        }
        foreach (var group in phases.Order.GroupBy(n => (FxDomain)n.Clock))
            order.Add(group.Key,group.Select(n => n.Adapter).ToList());
        return true;
    }

    internal void DescribePhases(JObject report)
    {
        if (!UsesNext) return;
        report["executor"] = Provider(PhaseClock);
        report["kernel"] = typeof(PhasePort).Module.ModuleVersionId.ToString("N");
        report["clocks"] = new JArray(phases.Inspect().Select(s => new JObject {
            ["domain"]=((FxDomain)s.Clock).ToString(), ["passes"]=s.Passes, ["completed"]=s.Completed,
            ["peakUs"]=s.PeakUs, ["failed"]=s.Faults, ["lastFailed"]=s.LastFailed, ["running"]=s.Running }));
    }
}
#endif

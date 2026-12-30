#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using FuXuanPet.Core.M4;

// Clock adapters freeze measured data at the input boundary. The input frame
// is passed by value. No algorithm receives the renderer or a motor writer.
public static partial class FxRuntime
{
    public readonly struct BodyObservation
    {
        public readonly long Control;
        public readonly double At;
        public readonly float Left,Right,Speed,GazeX,GazeY;
        public readonly bool Stable,Walking,Declined,Pending;
        internal BodyObservation(M18Input i)
        {
            Control=i.Desktop.Control; At=i.Desktop.Now;
            Left=i.LeftProgress; Right=i.RightProgress; Speed=i.Speed;
            GazeX=i.Desktop.GazeX; GazeY=i.Desktop.GazeY;
            Stable=i.Stable; Walking=i.Walking; Declined=i.Desktop.Declined; Pending=i.GoalPending;
        }

        internal M18Input Apply(M18Input i)
        {
            if (Control != i.Desktop.Control || At != i.Desktop.Now)
                throw new InvalidOperationException("Stale body measurement");
            i.LeftProgress=Left; i.RightProgress=Right; i.Speed=Speed;
            i.Desktop.GazeX=GazeX; i.Desktop.GazeY=GazeY;
            i.Stable=Stable; i.Walking=Walking; i.Desktop.Declined=Declined; i.GoalPending=Pending;
            return i;
        }
    }

    public readonly struct DispatchReceipt
    {
        public readonly long Sequence;
        public readonly bool Submitted;
        public readonly bool Declined;
        public readonly int Requested, Published;
        internal DispatchReceipt(Request req,bool submitted)
        {
            Sequence=req.Sequence; Submitted=submitted;
            Declined=!submitted || req.Worker.Declined;
            Requested=submitted ? req.Worker.RequestedGeneration : -1;
            Published=submitted ? req.Worker.PublishedGeneration : -1;
        }
    }

    public static readonly FxPort<M18Input> SampledInput = new FxPort<M18Input>("resident/observed");
    public static readonly FxPort<BodyObservation> MeasuredBody = new FxPort<BodyObservation>("body/measured");
    public static readonly FxPort<DispatchReceipt> Dispatched = new FxPort<DispatchReceipt>("body/dispatch");
    internal static bool ResolveGraph => DailyGraph && graph.Schema == 3;

    // Expose the bound policy only to its adapter, never retain a retired
    // resident through a published value after the decision pass.
    sealed class ResidentBinding
    {
        internal CompanionRuntime Value;
    }

    static readonly FxPort<ResidentBinding> ActiveResident = new FxPort<ResidentBinding>("resident/instance");
    [FxExport("resident.sample")]
    static FxUnit ResidentSample() => FxUnit.Capture("resident.sample",FxDomain.Think,
        new FxPort[]{SampledInput,ActiveResident},(data,publish) =>
        {
            var sample = data.Source<Observation>();
            publish.Write(SampledInput,sample.Input);
            publish.Write(ActiveResident,sample.Resident);
        });

    [FxExport("body.feedback")]
    static FxUnit Measure() => FxUnit.Provide("body.feedback",FxDomain.Think,MeasuredBody,
        data => new BodyObservation(data.Read(SampledInput)),SampledInput);

    [FxExport("body.receipt")]
    static FxUnit ReadDispatch() => FxUnit.Ingress("body.receipt",FxDomain.Command,Dispatched,
        data => new DispatchReceipt(data.Source<Request>(),data.Read(Sent)),Sent);

    static void RegisterMachine(FxCatalog cat)
    {
        RegisterPlanFlow(cat);
        cat.Register(FxUnit.Provide("world.local",FxDomain.Think,World,
            data => data.Read(MeasuredBody).Apply(data.Read(SampledInput)),SampledInput,MeasuredBody));
        cat.Register(FxUnit.Provide("resident.decide",FxDomain.Think,PlanOutput,data =>
        {
            var resident = data.Read(ActiveResident).Value;
            if (resident == null || resident.Strategy != data.Read(Brain) || resident.ObservingSoul != data.Read(Observer))
                throw new InvalidOperationException("Resident does not belong to this configuration");
            return resident.ProposeDesktop(data.Read(World));
        },World,Brain,Observer,ActiveResident));
    }

    static void ValidateMachine(FxGraph compiled)
    {
        compiled.RequireDomain(SampledInput,FxDomain.Think);
        compiled.RequireDomain(MeasuredBody,FxDomain.Think);
        compiled.RequirePath(SampledInput,MeasuredBody);
        compiled.RequirePath(MeasuredBody,World);
        compiled.RequirePath(World,PlanOutput);
        compiled.RequireDomain(Dispatched,FxDomain.Command);
        compiled.RequirePath(Sent,Dispatched);
        if (compiled.Provider(Dispatched) != "body.receipt" ||
            compiled.Provider(SampledInput) != "resident.sample" || compiled.Provider(Goal) != "control.goal")
            throw new InvalidDataException("Invalid host adapter");
        ValidatePlanFlow(compiled);
        ValidateRecovery(compiled);
    }

    // Apply the same time/control checks even if a replacement subgraph takes
    // over the entire proposal rather than using the built-in strategy endpoint.
    public static M18Plan DecideMachine(FxGraph instance,M18Input input,CompanionRuntime resident)
    {
        if (resident == null || instance.Schema != 3) throw new InvalidOperationException("No machine resident");
        resident.BeginDesktopDecision(input);
        var binding = new ResidentBinding { Value=resident };
        try
        {
            instance.Run(FxDomain.Think,new Observation(input,binding));
            return instance.Read(PlanOutput);
        }
        finally { binding.Value=null; }
    }

    internal static M18Plan Plan(M18Input input,CompanionRuntime resident,Func<M18Input,M18Plan> legacy)
    {
        if (!ResolveGraph) return Plan(input,legacy);
        int before = resident.ShadowTicks;
        var plan = DecideMachine(graph,input,resident);
        var writer = graph.Provider(PlanOutput);
        var provider = writer == "resident.decide" ? graph.Provider(Brain) : writer;
        Report("observer",resident.ShadowTicks != before ? "sampled" : Shadow ? "not-sampled" : "disabled");
        Report("attention",input.Desktop.View.VisualId > 0 ? "tracked" : "no-target");
        Report("decision",provider);
        return plan;
    }
}
#endif

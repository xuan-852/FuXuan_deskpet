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
        internal bool Consulted;
    }

    static readonly FxPort<ResidentBinding> ActiveResident = new FxPort<ResidentBinding>("resident/instance");
    [FxExport("resident.sample")]
    static FxUnit ResidentSample() => SampleNode("resident.sample");

    // This narrows planner/observer input only. It never revokes or grants
    // OS access. Workspace and interruption checks retain the sensor facts.
    public static FxUnit SampleNode(string id, Func<MindObservation,bool> allowPlannerEvidence = null) =>
        FxUnit.Capture(id,FxDomain.Think,
        new FxPort[]{SampledInput,ActiveResident},(data,publish) =>
        {
            var sample = data.Source<Observation>();
            var input = sample.Input;
            if (allowPlannerEvidence != null && !allowPlannerEvidence(new MindObservation(
                    sample.Resident.Value.Epoch,input,input.Desktop.View)))
            {
                input.Sense = new M14Sense(true,0,0,input.Sense.Call);
                input.CueY = 0;
                input.Desktop = new DesktopDecisionSample(input.Desktop.Now,input.Desktop.Control,
                    ResidentView.DesktopEmpty);
            }
            publish.Write(SampledInput,input);
            publish.Write(ActiveResident,sample.Resident);
        }).WithBoundary(SampledInput);

    [FxExport("body.feedback")]
    static FxUnit Measure() => FeedbackNode("body.feedback");

    // A replacement can record or check real feedback but cannot take control.
    public static FxUnit FeedbackNode(string id, Action<BodyObservation> inspect = null) =>
        FxUnit.Provide(id,FxDomain.Think,MeasuredBody,data =>
        {
            var measured = new BodyObservation(data.Read(SampledInput));
            inspect?.Invoke(measured);
            return measured;
        },SampledInput);

    [FxExport("body.receipt")]
    static FxUnit ReadDispatch() => FxMotion.Receipt("body.receipt");

    static void RegisterMachine(FxCatalog cat)
    {
        RegisterPlanFlow(cat);
        cat.Register(WorldNode("world.local"));
        cat.Register(DecisionNode("resident.decide"));
    }

    // The graph can also use ordinary units for these two value-producing
    // steps. These factories keep the standard time/ownership checks.
    public static FxUnit WorldNode(string id, Func<M18Input,M18Input> transform = null) =>
        FxUnit.Provide(id,FxDomain.Think,World,data =>
        {
            var measured = data.Read(MeasuredBody);
            var input = data.Read(SampledInput);
            return measured.Apply(transform == null ? input : transform(input));
        },SampledInput,MeasuredBody);

    public static FxUnit DecisionNode(string id, Func<MindObservation,bool> admit = null) =>
        FxUnit.Provide(id,FxDomain.Think,PlanOutput,data =>
        {
            var binding = data.Read(ActiveResident);
            var resident = binding.Value;
            if (resident == null || resident.Strategy != data.Read(Brain) || resident.Observer != data.Read(Observer))
                throw new InvalidOperationException("Resident does not belong to this configuration");
            var input = data.Read(World);
            var source = data.Read(SampledInput);
            if (input.Desktop.Now != source.Desktop.Now || input.Desktop.Control != source.Desktop.Control ||
                !input.Desktop.View.Desktop || !source.Free && input.Free ||
                source.Revoked && !input.Revoked || source.Away && !input.Away ||
                source.Cancel && !input.Cancel || source.Sense.Flow && !input.Sense.Flow ||
                source.Sense.Call && !input.Sense.Call || !source.Desktop.Valid && input.Desktop.Valid)
                throw new InvalidOperationException("World changed a clock or relaxed a resident restriction");
            binding.Consulted = true;
            var plan = resident.ProposeDesktop(input);
            return admit == null || admit(new MindObservation(resident.Epoch,input,input.Desktop.View))
                ? plan : default;
        },World,Brain,Observer,ActiveResident,SampledInput);

    static void ValidateMachine(FxGraph compiled)
    {
        compiled.RequireDomain(SampledInput,FxDomain.Think);
        compiled.RequireDomain(MeasuredBody,FxDomain.Think);
        compiled.RequirePath(SampledInput,MeasuredBody);
        compiled.RequirePath(MeasuredBody,World);
        compiled.RequirePath(World,PlanOutput);
        compiled.RequireDomain(Dispatched,FxDomain.Command);
        compiled.RequirePath(Sent,Dispatched);
        compiled.RequireBoundary(Dispatched);
        compiled.RequireBoundary(SampledInput);
        compiled.RequireBoundary(Goal);
        ValidatePlanFlow(compiled);
        ValidateRecovery(compiled);
    }

    // Apply the same time/control checks even if a replacement subgraph takes
    // over the entire proposal rather than using the built-in strategy endpoint.
    public static M18Plan DecideMachine(FxGraph instance,M18Input input,CompanionRuntime resident) =>
        DecideMachine(instance,input,resident,out _);

    static M18Plan DecideMachine(FxGraph instance,M18Input input,CompanionRuntime resident,out bool consulted)
    {
        if (resident == null || instance.Schema != 3) throw new InvalidOperationException("No machine resident");
        resident.BeginDesktopDecision(input);
        var binding = new ResidentBinding { Value=resident };
        try
        {
            instance.Run(FxDomain.Think,new Observation(input,binding));
            consulted = binding.Consulted;
            return instance.Read(PlanOutput);
        }
        finally { binding.Value=null; }
    }

    internal static M18Plan Plan(M18Input input,CompanionRuntime resident,Func<M18Input,M18Plan> legacy)
    {
        if (!ResolveGraph) return Plan(input,legacy);
        int before = resident.ShadowTicks;
        var plan = DecideMachine(graph,input,resident,out bool consulted);
        var provider = consulted ? graph.Provider(Brain) : graph.Provider(PlanOutput);
        Report("observer-provider",graph.Provider(Observer));
        Report("observer",resident.ObserverFailed ? "fault" :
            resident.ShadowTicks != before ? "sampled" : Shadow ? "not-sampled" : "disabled");
        Report("attention",input.Desktop.View.VisualId > 0 ? "tracked" : "no-target");
        Report("decision",provider);
        return plan;
    }
}
#endif

#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using FuXuanPet.Core.M4;

// The existing M18 wire format remains behind the adapter. A new planner can
// consume World and publish PlanOutput without owning any sensors or body.
public static partial class FxRuntime
{
    public static readonly FxPort<M14Sense> Sense = new FxPort<M14Sense>("desktop/sense");
    public static readonly FxPort<M18Input> World = new FxPort<M18Input>("world/observation");
    public static readonly FxPort<M18Plan> PlanOutput = new FxPort<M18Plan>("intent/proposal");
    public static readonly FxPort<ResidentStrategy> Brain = new FxPort<ResidentStrategy>("self/strategy");
    public static readonly FxPort<bool> Observer = new FxPort<bool>("self/shadow");
    public static readonly FxPort<Func<IDesktopSense>> SensorFactory = new FxPort<Func<IDesktopSense>>("desktop/sensor-factory");
    public static readonly FxPort<Func<ILifeContinuity>> ContinuityFactory = new FxPort<Func<ILifeContinuity>>("life/continuity-factory");
    public static readonly FxPort<HandPolicy> Hands = new FxPort<HandPolicy>("body/hand-policy");
    public static readonly FxPort<WorkspaceBinding> Clearance = new FxPort<WorkspaceBinding>("desktop/clearance");
    public static readonly FxPort<MotorBinding> Worker = new FxPort<MotorBinding>("motion/worker");
    public static readonly FxPort<M18Goal> Goal = new FxPort<M18Goal>("body/goal");
    public static readonly FxPort<bool> Sent = new FxPort<bool>("body/submitted");

    static readonly bool workspaceAllowed = Environment.GetEnvironmentVariable("FX_R32_WORKSPACE") != "0";
    static bool DailyGraph => graph != null && R32Daily.Enabled && profile != "palm";
    public static ResidentStrategy Strategy => DailyGraph ? graph.Read(Brain) : ResidentStrategy.M18;
    public static ResidentPolicy Policy => Strategy.Services;
    public static bool Shadow => DailyGraph ? graph.Read(Observer) : CompanionBody.ResidentRequested;
    public static bool Workspace => workspaceAllowed && (!DailyGraph || graph.Read(Clearance).Enabled);

    // Factories are registered once, but their state is not shared across
    // residents, avatar replacements or motion backend recovery.
    public readonly struct WorkspaceBinding
    {
        readonly Func<IWorkspacePolicy> factory;
        public WorkspaceBinding(Func<IWorkspacePolicy> create) =>
            factory = create ?? throw new ArgumentNullException(nameof(create));
        public bool Enabled => factory != null;
        public IWorkspacePolicy Create() => Enabled ? NewInstance(factory) : null;
    }

    static T NewInstance<T>(Func<T> factory) where T : class =>
        factory() ?? throw new InvalidOperationException("Missing resident instance: " + typeof(T).Name);

    internal static IDesktopSense CreateSensor() =>
        DailyGraph ? NewInstance(graph.Read(SensorFactory)) : DesktopSensors.M15();
    internal static ILifeContinuity CreateContinuity() =>
        DailyGraph ? NewInstance(graph.Read(ContinuityFactory)) : ContinuityProviders.Original();
    internal static IWorkspacePolicy CreateWorkspace() =>
        !workspaceAllowed ? null : DailyGraph ? graph.Read(Clearance).Create() : WorkspaceProviders.Verified();
    internal static HandPolicy SelectHands() => DailyGraph ? graph.Read(Hands) : (HandPolicy)HandGuidance.Legacy;
    public static bool UseWorker => !DailyGraph || graph.Read(Worker).Enabled;

    // Resident motor contracts use the player's internal pose stream.
    // Alternative workers register inside the player assembly.
    public readonly struct MotorBinding
    {
        readonly ResidentMotorFactory factory;
        internal MotorBinding(ResidentMotorFactory create) =>
            factory = create ?? throw new ArgumentNullException(nameof(create));
        public bool Enabled => factory != null;
        internal IResidentMotor Create(BodyPoseCommit body,float frontYaw,UnityEngine.HumanBodyBones[] channels,
            string root, FirstStarBody review)
        {
            if (!Enabled) throw new InvalidOperationException("Profile has no resident motion worker");
            return factory(body,frontYaw,channels,root,review) ??
                throw new InvalidOperationException("Missing resident motor");
        }
    }

    internal static IResidentMotor CreateMotor(BodyPoseCommit body,float frontYaw,UnityEngine.HumanBodyBones[] channels,
        string root,FirstStarBody review)
    {
        var motor = DailyGraph ? graph.Read(Worker) : new MotorBinding(ResidentMotors.M17);
        return motor.Create(body,frontYaw,channels,root,review);
    }

    readonly struct Observation
    {
        public readonly M18Input Input;
        public readonly Func<M18Input,M18Plan> Decide;
        public readonly ResidentBinding Resident;
        public Observation(M18Input input,Func<M18Input,M18Plan> decide) { Input=input; Decide=decide; Resident=null; }
        public Observation(M18Input input,ResidentBinding resident) { Input=input; Resident=resident; Decide=null; }
    }

    internal readonly struct Request
    {
        public readonly M18Goal Goal;
        public readonly IResidentMotor Worker;
        public readonly long Sequence;
        public Request(M18Goal goal,IResidentMotor worker,long sequence) { Goal=goal; Worker=worker; Sequence=sequence; }
    }

    static void RegisterDaily(FxCatalog cat,bool machine)
    {
        const FxDomain boot = FxDomain.Startup;
        cat.Register(FxUnit.Provide("planner.m18",boot,Brain,x => ResidentStrategy.M18));
        cat.Register(FxUnit.Provide("planner.soul",boot,Brain,x => ResidentStrategy.Soul));
        cat.Register(FxUnit.Provide("planner.soul-m18",boot,Brain,x => ResidentStrategy.Hybrid));
        cat.Register(FxUnit.Provide("observer.soul",boot,Observer,x => true));
        cat.Register(FxUnit.Provide("observer.none",boot,Observer,x => false));
        cat.Register(FxUnit.Provide("sensor.m15",boot,SensorFactory,x => DesktopSensors.M15));
        cat.Register(FxUnit.Provide("sensor.off",boot,SensorFactory,x => DesktopSensors.Off));
        if (LifeReview.Empty)
            cat.Register(FxUnit.Provide("review.remote",boot,SensorFactory,x => DesktopSensors.RemoteFixture));
        cat.Register(FxUnit.Provide("continuity.r33",boot,ContinuityFactory,x => ContinuityProviders.Original));
        cat.Register(FxUnit.Provide("continuity.independent",boot,ContinuityFactory,x => ContinuityProviders.Independent));
        cat.Register(FxUnit.Provide("hands.r33",boot,Hands,x => HandGuidance.Legacy));
        cat.Register(FxUnit.Provide("hands.steady",boot,Hands,x => HandGuidance.Steady));
        cat.Register(FxUnit.Provide("workspace.r32",boot,Clearance,x => new WorkspaceBinding(WorkspaceProviders.Original)));
        cat.Register(FxUnit.Provide("workspace.verify",boot,Clearance,x => new WorkspaceBinding(WorkspaceProviders.Verified)));
        cat.Register(FxUnit.Provide("workspace.off",boot,Clearance,x => default(WorkspaceBinding)));
        cat.Register(FxUnit.Provide("motion.m17",boot,Worker,x => new MotorBinding(ResidentMotors.M17)));
        cat.Register(FxUnit.Provide("motion.m4",boot,Worker,x => default(MotorBinding)));
        cat.Register(FxUnit.Ingress("sense.desktop",FxDomain.Observe,Sense,x => x.Source<IDesktopSense>().Read(),SensorFactory));
        if (machine) RegisterMachine(cat);
        else
        {
            cat.Register(FxUnit.Provide("world.local",FxDomain.Think,World,x => x.Source<Observation>().Input));
            cat.Register(FxUnit.Provide("resident.decide",FxDomain.Think,PlanOutput,x =>
                x.Source<Observation>().Decide(x.Read(World)),World,Brain,Observer));
        }
        cat.Register(FxUnit.Ingress("control.goal",FxDomain.Command,Goal,x => x.Source<Request>().Goal));
        cat.Register(FxUnit.Ingress("body.submit",FxDomain.Command,Sent,x =>
        {
            var worker = x.Source<Request>().Worker;
            if (!x.Read(Worker).Enabled || worker == null) return false;
            worker.SetGoal(x.Read(Goal));
            return true;
        },Goal,Worker));
    }

    static void ValidateDaily(FxGraph compiled,bool daily)
    {
        if (!daily)
        {
            foreach (var unit in compiled.Units)
                if (unit.Output == Brain || unit.Output == Observer || unit.Output == Worker ||
                    unit.Output == Clearance || unit.Output == SensorFactory || unit.Output == ContinuityFactory ||
                    unit.Output == Hands || unit.Domain == FxDomain.Command ||
                    unit.Domain == FxDomain.Observe || unit.Domain == FxDomain.Think || unit.Domain == FxDomain.Resolve)
                    throw new InvalidDataException("Daily profile requires the daily shell");
            return;
        }
        compiled.RequireDomain(Sense,FxDomain.Observe);
        compiled.RequireDomain(World,FxDomain.Think);
        compiled.RequireDomain(PlanOutput,FxDomain.Think);
        foreach (var port in new FxPort[] { SensorFactory, ContinuityFactory, Hands, Clearance, Brain, Observer, Worker })
        {
            string provider = compiled.Provider(port);
            foreach (var unit in compiled.Units)
                if (unit.Id == provider && unit.Domain != FxDomain.Startup)
                    throw new InvalidDataException(provider + " must be installed at startup");
        }
        compiled.RequireDomain(Goal,FxDomain.Command);
        compiled.RequireDomain(Sent,FxDomain.Command);
        compiled.RequirePath(Goal,Sent);
        if (compiled.Provider(Sent) != "body.submit") throw new InvalidDataException("Only body.submit may dispatch");
        if (compiled.Schema == 3) ValidateMachine(compiled);
        if (compiled.Contains("observer.soul") && (compiled.Contains("planner.soul") || compiled.Contains("planner.soul-m18")))
            throw new InvalidDataException("Soul cannot be both controller and observer");
    }

    internal static M14Sense Sample(IDesktopSense sensor)
    {
        if (!DailyGraph) return sensor.Read();
        graph.Run(FxDomain.Observe,sensor);
        Report("sense",sensor.IsSuppressed ? "suppressed" : sensor.IsAway ? "away" : "sampled");
        return graph.Read(Sense);
    }

    internal static M18Plan Plan(M18Input input, Func<M18Input,M18Plan> decide)
    {
        if (!DailyGraph) return decide(input);
        return Evaluate(graph,input,decide);
    }

    public static M18Plan Evaluate(FxGraph instance,M18Input input,Func<M18Input,M18Plan> decide)
    {
        instance.Run(FxDomain.Think,new Observation(input,decide));
        return instance.Read(PlanOutput);
    }

    internal static void Submit(M18Goal goal,IResidentMotor worker)
    {
        if (!DailyGraph) { worker?.SetGoal(goal); return; }
        var request = new Request(goal,worker,graph.Count("body.submit")+1);
        graph.Run(FxDomain.Command,request);
        bool sent = graph.Read(Sent);
        if (ResolveGraph)
        {
            var receipt = graph.Read(Dispatched);
            if (receipt.Sequence != request.Sequence || receipt.Submitted != sent)
                throw new InvalidOperationException("Mismatched motor receipt");
            Report("dispatch",!sent ? "unavailable" : receipt.Declined ? "declined" :
                receipt.Requested == receipt.Published ? "published" : "pending");
        }
        Report("submission",sent ? "submitted" : "unavailable");
    }
}
#endif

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
    public static readonly FxPort<ResidentPolicy> Brain = new FxPort<ResidentPolicy>("self/strategy");
    public static readonly FxPort<bool> Observer = new FxPort<bool>("self/shadow");
    public static readonly FxPort<bool> Clearance = new FxPort<bool>("desktop/clearance");
    public static readonly FxPort<bool> Worker = new FxPort<bool>("motion/worker");
    public static readonly FxPort<M18Goal> Goal = new FxPort<M18Goal>("body/goal");
    public static readonly FxPort<bool> Sent = new FxPort<bool>("body/submitted");

    static readonly bool workspaceAllowed = Environment.GetEnvironmentVariable("FX_R32_WORKSPACE") != "0";
    static bool DailyGraph => graph != null && R32Daily.Enabled && profile != "palm";
    public static ResidentPolicy Policy => DailyGraph ? graph.Read(Brain) : ResidentPolicy.A;
    public static bool Shadow => DailyGraph ? graph.Read(Observer) : CompanionBody.ResidentRequested;
    public static bool Workspace => workspaceAllowed && (!DailyGraph || graph.Read(Clearance));
    public static bool UseWorker => !DailyGraph || graph.Read(Worker);

    readonly struct Observation
    {
        public readonly M18Input Input;
        public readonly Func<M18Input,M18Plan> Decide;
        public Observation(M18Input input,Func<M18Input,M18Plan> decide) { Input=input; Decide=decide; }
    }

    readonly struct Request
    {
        public readonly M18Goal Goal;
        public readonly M17Backend Worker;
        public Request(M18Goal goal,M17Backend worker) { Goal=goal; Worker=worker; }
    }

    static void RegisterDaily(FxCatalog cat)
    {
        const FxDomain boot = FxDomain.Startup;
        cat.Register(FxUnit.Provide("planner.m18",boot,Brain,x => ResidentPolicy.A));
        cat.Register(FxUnit.Provide("planner.soul",boot,Brain,x => ResidentPolicy.B));
        cat.Register(FxUnit.Provide("planner.soul-m18",boot,Brain,x => ResidentPolicy.C));
        cat.Register(FxUnit.Provide("observer.soul",boot,Observer,x => true));
        cat.Register(FxUnit.Provide("observer.none",boot,Observer,x => false));
        cat.Register(FxUnit.Provide("workspace.verify",boot,Clearance,x => true));
        cat.Register(FxUnit.Provide("workspace.off",boot,Clearance,x => false));
        cat.Register(FxUnit.Provide("motion.m17",boot,Worker,x => true));
        cat.Register(FxUnit.Provide("motion.m4",boot,Worker,x => false));
        cat.Register(FxUnit.Provide("sense.desktop",FxDomain.Observe,Sense,x => x.Source<M15DesktopSense>().Read()));
        cat.Register(FxUnit.Provide("world.local",FxDomain.Think,World,x => x.Source<Observation>().Input));
        cat.Register(FxUnit.Provide("resident.decide",FxDomain.Think,PlanOutput,x =>
            x.Source<Observation>().Decide(x.Read(World)),World,Brain,Observer));
        cat.Register(FxUnit.Provide("control.goal",FxDomain.Command,Goal,x => x.Source<Request>().Goal));
        cat.Register(FxUnit.Provide("body.submit",FxDomain.Command,Sent,x =>
        {
            var worker = x.Source<Request>().Worker;
            if (!x.Read(Worker) || worker == null) return false;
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
                    unit.Output == Clearance || unit.Domain == FxDomain.Command ||
                    unit.Domain == FxDomain.Observe || unit.Domain == FxDomain.Think)
                    throw new InvalidDataException("Daily profile requires the daily shell");
            return;
        }
        compiled.Provider(Sense);
        compiled.Provider(World);
        compiled.Provider(PlanOutput);
        compiled.Provider(Brain);
        compiled.Provider(Observer);
        compiled.Provider(Clearance);
        compiled.Provider(Worker);
        compiled.Provider(Goal);
        compiled.Provider(Sent);
        if (compiled.Contains("observer.soul") && (compiled.Contains("planner.soul") || compiled.Contains("planner.soul-m18")))
            throw new InvalidDataException("Soul cannot be both controller and observer");
    }

    internal static M14Sense Sample(M15DesktopSense sensor)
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

    internal static void Submit(M18Goal goal,M17Backend worker)
    {
        if (!DailyGraph) { worker?.SetGoal(goal); return; }
        graph.Run(FxDomain.Command,new Request(goal,worker));
        Report("submission",graph.Read(Sent) ? "submitted" : "unavailable");
    }
}
#endif

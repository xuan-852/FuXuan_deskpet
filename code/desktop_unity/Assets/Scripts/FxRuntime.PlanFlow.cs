#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using System.IO;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;

// Think -> Resolve is a one-shot snapshot. Proposal stages exchange value copies.
// Only the shipping adapters need access to resident-local Unity state.
public static partial class FxRuntime
{
    public struct PlanDraft
    {
        public M18Plan Plan;
        public float Travel;
        public float? RoomFacing;
        public float Approach;
    }

    public sealed class PlanFrame
    {
        public readonly M18Input Input, Observation;
        public readonly M18Focus Receipt;
        public readonly PersonalActivity Personal;
        public readonly bool Available, Room, Stable, Minimal;
        public readonly float X, Ppm, Height, Yaw;
        public readonly double Now;
        public readonly M18Plan Bid;
        internal readonly PlanDraft Initial;
        internal readonly R32Workspace.Sample Workspace;
        internal readonly DesktopStageSpace Stage;
        Model3DRenderer owner;

        internal Model3DRenderer Resident => owner != null ? owner :
            throw new InvalidOperationException("Plan snapshot has expired");

        internal PlanFrame(Model3DRenderer owner, PlanDraft initial, M18Plan bid,
            M18Input input, M18Input observation, M18Focus receipt, PersonalActivity personal,
            R32Workspace.Sample workspace, DesktopStageSpace stage, bool available,
            bool room, bool stable, bool minimal, float x, float ppm, float height, float yaw, double now)
        {
            this.owner = owner;
            Initial = initial;
            Bid = bid;
            Input = input;
            Observation = observation;
            Receipt = receipt;
            Personal = personal;
            Workspace = workspace;
            Stage = stage;
            Available = available;
            Room = room;
            Stable = stable;
            Minimal = minimal;
            X = x;
            Ppm = ppm;
            Height = height;
            Yaw = yaw;
            Now = now;
        }

        // A retained port must not keep a retired renderer alive or callable.
        internal void Detach() => owner = null;
    }

    internal readonly struct WorkspacePlan
    {
        public readonly PlanDraft Draft;
        public readonly R32Workspace.Decision Decision;
        public WorkspacePlan(PlanDraft draft, R32Workspace.Decision decision)
        { Draft = draft; Decision = decision; }
    }

    internal readonly struct LocomotionPlan
    {
        public readonly M18Plan Plan;
        public readonly bool Seated, Holding;
        public LocomotionPlan(M18Plan plan, bool seated, bool holding)
        { Plan = plan; Seated = seated; Holding = holding; }
    }

    internal readonly struct BodyPlan
    {
        public readonly LocomotionPlan Motion;
        public readonly M18Goal Goal;
        public BodyPlan(LocomotionPlan motion, M18Goal goal)
        { Motion = motion; Goal = goal; }
    }

    public static readonly FxPort<PlanFrame> PlanSnapshot = new FxPort<PlanFrame>("plan/snapshot");
    public static readonly FxPort<PlanDraft> AttentionPlan = new FxPort<PlanDraft>("plan/attention");
    public static readonly FxPort<PlanDraft> ReflectedPlan = new FxPort<PlanDraft>("plan/reflected");
    public static readonly FxPort<PlanDraft> InquiryPlan = new FxPort<PlanDraft>("plan/inquiry");
    public static readonly FxPort<PlanDraft> DesktopPlan = new FxPort<PlanDraft>("plan/desktop");
    public static readonly FxPort<PlanDraft> RoomPlan = new FxPort<PlanDraft>("plan/room");
    public static readonly FxPort<PlanDraft> ResidentPlan = new FxPort<PlanDraft>("plan/resident");
    public static readonly FxPort<PlanDraft> LifePlan = new FxPort<PlanDraft>("plan/life");
    static readonly FxPort<WorkspacePlan> CheckedPlan = new FxPort<WorkspacePlan>("plan/workspace");
    static readonly FxPort<LocomotionPlan> MovedPlan = new FxPort<LocomotionPlan>("plan/locomotion");
    static readonly FxPort<BodyPlan> ResolvedPlan = new FxPort<BodyPlan>("plan/goal");

    static FxUnit Transform(string id, FxPort<PlanDraft> input, FxPort<PlanDraft> output,
        Func<PlanFrame, PlanDraft, PlanDraft> apply)
    {
        return FxUnit.Provide(id, FxDomain.Resolve, output, x =>
        {
            var frame = x.Read(PlanSnapshot);
            var draft = x.Read(input);
            return frame.Minimal ? draft : apply(frame, draft);
        }, PlanSnapshot, input);
    }

    static IEnumerable<FxUnit> PlanFlow()
    {
        const FxDomain clock = FxDomain.Resolve;
        yield return FxUnit.Ingress("plan.snapshot", clock, PlanSnapshot, x => x.Source<PlanFrame>());
        yield return FxUnit.Provide("plan.attention", clock, AttentionPlan, x =>
        {
            var sample = x.Read(PlanSnapshot);
            return sample.Minimal ? sample.Initial : sample.Resident.PlanAttention(sample);
        }, PlanSnapshot);
        yield return Transform("plan.reflect", AttentionPlan, ReflectedPlan, (s,d) => s.Resident.PlanReflection(s,d));
        yield return Transform("plan.inquiry", ReflectedPlan, InquiryPlan, (s,d) => s.Resident.PlanInquiry(s,d));
        yield return Transform("plan.desktop", InquiryPlan, DesktopPlan, (s,d) => s.Resident.PlanDesktop(s,d));
        yield return Transform("plan.room", DesktopPlan, RoomPlan, (s,d) => s.Resident.PlanRoom(s,d));
        yield return Transform("plan.resident", RoomPlan, ResidentPlan, (s,d) => s.Resident.PlanResident(s,d));
        yield return Transform("plan.life", ResidentPlan, LifePlan, (s,d) => s.Resident.PlanLife(s,d));
        yield return FxUnit.Provide("plan.workspace", clock, CheckedPlan, x =>
        {
            var frame = x.Read(PlanSnapshot);
            // The isolated balance review owns its input unconditionally.
            var draft = frame.Minimal ? frame.Initial : x.Read(LifePlan);
            return frame.Resident.PlanWorkspace(frame, draft);
        }, PlanSnapshot, LifePlan);
        yield return FxUnit.Provide("plan.locomotion", clock, MovedPlan, x =>
        {
            var frame = x.Read(PlanSnapshot);
            return frame.Resident.PlanLocomotion(frame, x.Read(CheckedPlan));
        }, PlanSnapshot, CheckedPlan);
        yield return FxUnit.Provide("plan.goal", clock, ResolvedPlan, x =>
        {
            var frame = x.Read(PlanSnapshot);
            return frame.Resident.PlanBody(frame, x.Read(MovedPlan));
        }, PlanSnapshot, MovedPlan);
    }

    internal static void RegisterPlanFlow(FxCatalog cat)
    {
        foreach (var unit in PlanFlow()) cat.Register(unit);
    }

    internal static void ValidatePlanFlow(FxGraph compiled)
    {
        // Reserve the actuation boundary. The proposal chain leading to it may
        // be replaced by any acyclic subgraph from PlanSnapshot to LifePlan.
        void Trusted(FxPort port, string id)
        {
            compiled.RequireDomain(port, FxDomain.Resolve);
            if (compiled.Provider(port) != id)
                throw new InvalidDataException("Expected " + id + " for " + port.Name);
        }
        Trusted(PlanSnapshot, "plan.snapshot");
        Trusted(CheckedPlan, "plan.workspace");
        Trusted(MovedPlan, "plan.locomotion");
        Trusted(ResolvedPlan, "plan.goal");
        compiled.RequireDomain(LifePlan, FxDomain.Resolve);
        compiled.RequirePath(PlanSnapshot, LifePlan);
        // The original adapters also update local attention/continuity state.
        // A shorter profile must remove them instead of silently running a
        // second branch with no route to the workspace guard.
        foreach (var unit in compiled.Units)
            if (unit.Domain == FxDomain.Resolve && (unit.Output == AttentionPlan ||
                unit.Output == ReflectedPlan || unit.Output == InquiryPlan || unit.Output == DesktopPlan ||
                unit.Output == RoomPlan || unit.Output == ResidentPlan))
                compiled.RequirePath(unit.Output, LifePlan);
        compiled.RequirePath(LifePlan, CheckedPlan);
        compiled.RequirePath(CheckedPlan, MovedPlan);
        compiled.RequirePath(MovedPlan, ResolvedPlan);
    }

    // Archived JSON configurations have no Resolve list. They use the same
    // adapters and topology while keeping their historical manifest intact.
    static readonly Lazy<FxGraph> legacyPlan = new Lazy<FxGraph>(() => new FxGraph(PlanFlow()));

    internal static BodyPlan ResolvePlan(PlanFrame frame)
    {
        try
        {
            var instance = ResolveGraph ? graph : legacyPlan.Value;
            instance.Run(FxDomain.Resolve, frame);
            return instance.Read(ResolvedPlan);
        }
        finally { frame.Detach(); }
    }
}
#endif

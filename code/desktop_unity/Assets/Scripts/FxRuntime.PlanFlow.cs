#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using FuXuanPet.Core.M3;
using FuXuanPet.Core.M4;

// Think -> Resolve is a one-shot snapshot. Proposal stages exchange value copies.
// Neither the snapshot nor downstream values can invoke or retain a Unity object.
public static partial class FxRuntime
{
    public struct PlanDraft
    {
        public M18Plan Plan;
        public float Travel;
        public float? RoomFacing;
        public float Approach;
        public bool PersonalDrive;
        public bool Acquired;
    }

    public readonly struct PlanFrame
    {
        public readonly M18Input Input, Observation;
        public readonly M18Focus Receipt;
        public readonly PersonalActivity Personal;
        public readonly bool Available, Room, Stable, Minimal;
        public readonly float X, Ppm, Height, Yaw;
        public readonly double Now;
        public readonly M18Plan Bid;
        public readonly PlanDraft Initial;
        public readonly R32Workspace.Sample Workspace;
        public readonly DesktopStageSpace Stage;
        public PlanFrame(PlanDraft initial, M18Plan bid,
            M18Input input, M18Input observation, M18Focus receipt, PersonalActivity personal,
            R32Workspace.Sample workspace, DesktopStageSpace stage, bool available,
            bool room, bool stable, bool minimal, float x, float ppm, float height, float yaw, double now)
        {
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

        internal PlanFrame WithInitial(PlanDraft draft) => new PlanFrame(draft, Bid, Input,
            Observation, Receipt, Personal, Workspace, Stage, Available, Room, Stable, Minimal,
            X, Ppm, Height, Yaw, Now);
    }

    public readonly struct WorkspacePlan
    {
        public readonly PlanDraft Draft;
        public readonly R32Workspace.Decision Decision;
        public WorkspacePlan(PlanDraft draft, R32Workspace.Decision decision)
        { Draft = draft; Decision = decision; }
    }

    public readonly struct LocomotionPlan
    {
        public readonly M18Plan Plan;
        public readonly bool Seated, Holding, PersonalDrive, Vigil, Offering;
        public LocomotionPlan(M18Plan plan, bool seated, bool holding, bool personalDrive = false,
            bool vigil = false, bool offering = false)
        {
            Plan = plan; Seated = seated; Holding = holding;
            PersonalDrive = personalDrive; Vigil = vigil; Offering = offering;
        }
    }

    public readonly struct BodyPlan
    {
        public readonly LocomotionPlan Motion;
        public readonly M18Goal Goal;
        public BodyPlan(LocomotionPlan motion, M18Goal goal)
        { Motion = motion; Goal = goal; }

        // A substitutable goal or motor policy may damp or decline the bid.
        // Only the unchanged, admitted wrist proposal can earn feedback.
        public bool CreditsWrist(M18Plan bid, bool submitted)
        {
            var p = Motion.Plan;
            return submitted && !Motion.Seated && Goal.Reach > 0 && Goal.Side == p.Side &&
                Goal.Reach == p.Reach && bid.Focus == M18Focus.Hand && p.Focus == bid.Focus &&
                bid.Side == p.Side && bid.Motive == p.Motive && bid.Reach == p.Reach;
        }
    }

    public static readonly FxPort<PlanFrame> PlanSnapshot = new FxPort<PlanFrame>("plan/snapshot");
    public static readonly FxPort<PlanDraft> AttentionPlan = new FxPort<PlanDraft>("plan/attention");
    public static readonly FxPort<PlanDraft> ReflectedPlan = new FxPort<PlanDraft>("plan/reflected");
    public static readonly FxPort<PlanDraft> InquiryPlan = new FxPort<PlanDraft>("plan/inquiry");
    public static readonly FxPort<PlanDraft> DesktopPlan = new FxPort<PlanDraft>("plan/desktop");
    public static readonly FxPort<PlanDraft> RoomPlan = new FxPort<PlanDraft>("plan/room");
    public static readonly FxPort<PlanDraft> ResidentPlan = new FxPort<PlanDraft>("plan/resident");
    public static readonly FxPort<PlanDraft> LifePlan = new FxPort<PlanDraft>("plan/life");
    public static readonly FxPort<WorkspacePlan> CheckedPlan = new FxPort<WorkspacePlan>("plan/workspace");
    public static readonly FxPort<LocomotionPlan> MovedPlan = new FxPort<LocomotionPlan>("plan/locomotion");
    public static readonly FxPort<BodyPlan> ResolvedPlan = new FxPort<BodyPlan>("plan/goal");

    static IEnumerable<FxUnit> PlanFlow()
    {
        yield return FxPlan.Snapshot("plan.snapshot", f => f.Initial);
        yield return FxPlan.Legacy("plan.attention", null, AttentionPlan, (a,f,d) => a.Attention(f,d));
        yield return FxPlan.Legacy("plan.reflect", AttentionPlan, ReflectedPlan, (a,f,d) => a.Reflection(f,d));
        yield return FxPlan.Legacy("plan.inquiry", ReflectedPlan, InquiryPlan, (a,f,d) => a.Inquiry(f,d));
        yield return FxPlan.Legacy("plan.desktop", InquiryPlan, DesktopPlan, (a,f,d) => a.Desktop(f,d));
        yield return FxPlan.Legacy("plan.room", DesktopPlan, RoomPlan, (a,f,d) => a.Room(f,d));
        yield return FxPlan.Legacy("plan.resident", RoomPlan, ResidentPlan, (a,f,d) => a.Resident(f,d));
        yield return FxPlan.Legacy("plan.life", ResidentPlan, LifePlan, (a,f,d) => a.Life(f,d));
        yield return FxPlan.Workspace("plan.workspace", (f,d) => d);
        yield return FxPlan.Locomotion("plan.locomotion", (f,w) => FxPlan.Steering.Full);
        yield return FxPlan.Goal("plan.goal", (f,p) => new M18Goal(p.Plan));
    }

    internal static void RegisterPlanFlow(FxCatalog cat)
    {
        foreach (var unit in PlanFlow()) cat.Register(unit);
    }

    internal static void ValidatePlanFlow(FxGraph compiled)
    {
        // IDs are user choices. Authority belongs to a boundary factory, never a string.
        foreach (var port in new FxPort[] { PlanSnapshot, CheckedPlan, MovedPlan, ResolvedPlan })
        {
            compiled.RequireDomain(port, FxDomain.Resolve);
            compiled.RequireBoundary(port);
        }
        compiled.RequireDomain(LifePlan, FxDomain.Resolve);
        compiled.RequirePath(PlanSnapshot, LifePlan);
        // Reject orphans even if their port was re-declared by name or is the
        // second output of a multi-output replacement.
        var proposals = new HashSet<string>(StringComparer.Ordinal) {
            AttentionPlan.Name, ReflectedPlan.Name, InquiryPlan.Name, DesktopPlan.Name,
            RoomPlan.Name, ResidentPlan.Name
        };
        foreach (var unit in compiled.Units)
            foreach (var output in unit.Outputs)
                if (proposals.Contains(output.Name))
                {
                    compiled.RequireDomain(output, FxDomain.Resolve);
                    compiled.RequirePath(output, LifePlan);
                }
        compiled.RequirePath(LifePlan, CheckedPlan);
        compiled.RequirePath(CheckedPlan, MovedPlan);
        compiled.RequirePath(MovedPlan, ResolvedPlan);
    }

    // Archived JSON configurations have no Resolve list.
    static readonly Lazy<FxGraph> legacyPlan = new Lazy<FxGraph>(() => new FxGraph(PlanFlow()));

    internal static BodyPlan ResolvePlan(IFxPlanBoundary host, PlanFrame frame) =>
        FxPlan.Resolve(ResolveGraph ? graph : legacyPlan.Value, host, frame);
}
#endif

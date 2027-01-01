#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using FuXuanPet.Core.M4;
using static FxRuntime;

// The two physical operations have one owner per resident. A replacement
// receives the *values* crossing these boundaries, never this capability.
public interface IFxPlanBoundary
{
    WorkspacePlan Admit(PlanFrame frame, PlanDraft proposal);
    LocomotionPlan Move(PlanFrame frame, WorkspacePlan admitted);
}

// Compatibility only. None of these hooks are needed when the corresponding
// YAML stages are replaced. Keep resident-local state out of exported ports.
internal interface IFxPlanLegacy
{
    PlanDraft Attention(PlanFrame f, PlanDraft d);
    PlanDraft Reflection(PlanFrame f, PlanDraft d);
    PlanDraft Inquiry(PlanFrame f, PlanDraft d);
    PlanDraft Desktop(PlanFrame f, PlanDraft d);
    PlanDraft Room(PlanFrame f, PlanDraft d);
    PlanDraft Resident(PlanFrame f, PlanDraft d);
    PlanDraft Life(PlanFrame f, PlanDraft d);
}

public static partial class FxPlan
{
    const FxDomain Phase = FxDomain.Resolve;

    // Never published. FxGraph clears each ingress sample in its finally block.
    readonly struct Pass
    {
        internal readonly IFxPlanBoundary Boundary;
        internal readonly PlanFrame Frame;
        internal Pass(IFxPlanBoundary boundary, PlanFrame frame)
        {
            Boundary = boundary ?? throw new ArgumentNullException(nameof(boundary));
            Frame = frame;
        }
    }

    public static BodyPlan Resolve(FxGraph instance, IFxPlanBoundary boundary, PlanFrame frame)
    {
        instance.Run(Phase, new Pass(boundary, frame));
        return instance.Read(ResolvedPlan);
    }

    // The initial draft may change. Epoch, measured feedback, permissions,
    // workspace geometry and the original bid cannot be substituted.
    public static FxUnit Snapshot(string id, Func<PlanFrame, PlanDraft> seed)
    {
        if (seed == null) throw new ArgumentNullException(nameof(seed));
        return FxUnit.Ingress(id, Phase, PlanSnapshot, x =>
        {
            var frame = x.Source<Pass>().Frame;
            var initial = frame.Minimal ? frame.Initial : seed(frame);
            Validate(initial, frame.Height);
            return frame.WithInitial(initial);
        }).WithBoundary(PlanSnapshot);
    }

    // For the first proposal pass null as input to use the snapshot's initial draft.
    public static FxUnit Stage(string id, FxPort<PlanDraft> input, FxPort<PlanDraft> output,
        Func<PlanFrame, PlanDraft, PlanDraft> transform)
    {
        if (transform == null) throw new ArgumentNullException(nameof(transform));
        return FxUnit.Provide(id, Phase, output, x =>
        {
            var frame = x.Read(PlanSnapshot);
            var draft = input == null ? frame.Initial : x.Read(input);
            if (!frame.Minimal) draft = transform(frame, draft);
            Validate(draft, frame.Height);
            return draft;
        }, input == null ? new FxPort[]{ PlanSnapshot } : new FxPort[]{ PlanSnapshot, input });
    }

    internal static FxUnit Legacy(string id, FxPort<PlanDraft> input, FxPort<PlanDraft> output,
        Func<IFxPlanLegacy, PlanFrame, PlanDraft, PlanDraft> transform)
    {
        return FxUnit.Ingress(id, Phase, output, x =>
        {
            var frame = x.Read(PlanSnapshot);
            var draft = input == null ? frame.Initial : x.Read(input);
            if (frame.Minimal) return draft;
            if (!(x.Source<Pass>().Boundary is IFxPlanLegacy legacy))
                throw new InvalidOperationException("Missing compatibility adapter for " + id);
            return transform(legacy, frame, draft);
        }, input == null ? new FxPort[]{ PlanSnapshot } : new FxPort[]{ PlanSnapshot, input });
    }

    public static FxUnit Workspace(string id, Func<PlanFrame, PlanDraft, PlanDraft> propose)
    {
        if (propose == null) throw new ArgumentNullException(nameof(propose));
        return FxUnit.Ingress(id, Phase, CheckedPlan, x =>
        {
            var f = x.Read(PlanSnapshot);
            var draft = f.Minimal ? f.Initial : propose(f, x.Read(LifePlan));
            Validate(draft, f.Height);
            // A policy may request self-directed activity, never grant it.
            draft.PersonalDrive &= f.Personal.Independent && !f.Observation.Revoked &&
                !f.Observation.Cancel && !f.Observation.Sense.Call && !draft.Plan.Desktop &&
                (draft.Plan.Focus == M18Focus.None || draft.Plan.Focus == M18Focus.Hand) &&
                (draft.Plan.Look == M18Focus.None || PersonalActivity.CanLook(draft.Plan));
            bool stopped = !f.Observation.Free || f.Observation.Revoked || f.Observation.Cancel ||
                f.Observation.Sense.Call || (f.Observation.Away || !f.Available) && !draft.PersonalDrive;
            if (stopped)
            {
                draft.Plan.Step = draft.Plan.Turn = draft.Approach = 0;
                draft.RoomFacing = null;
                draft.Plan.HoldTravel = true;
            }
            if (stopped || !f.Room) draft.Travel = 0;
#if FX_NEXT
            // Restrict only the resident draft. The workspace exit below has
            // independent safety authority, even while a proposal is retired.
            var permit = f.Bid.Next;
            if (permit.Enabled && !permit.Shadow && (!permit.HasPermit || !permit.MayTravel))
            {
                draft.Travel = draft.Approach = draft.Plan.Step = 0;
                draft.Plan.HoldTravel = true;
            }
#endif
            return x.Source<Pass>().Boundary.Admit(f, draft);
        }, PlanSnapshot, LifePlan).WithBoundary(CheckedPlan);
    }

    static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    // Reject invalid plugin output before it is converted into pixel offsets
    // or allowed to influence a resident. A valid gaze can be off the visible
    // stage, so do not clamp it into a spurious target at the screen edge.
    static void Validate(PlanDraft d, float height)
    {
        var p = d.Plan;
        if (!Finite(d.Travel) || !Finite(d.Approach) || !Finite(d.RoomFacing ?? 0) ||
            !Finite(p.X) || !Finite(p.Y) || !Finite(p.Turn) || !Finite(p.Step) ||
            !Finite(p.Reach) || !Finite(p.Lift) || !Finite(p.Spread) || !Finite(p.Pair) ||
            !Finite(p.Offset) || !Finite(p.Depth) || !Finite(p.Bend) || !Finite(p.Incline) ||
            !Finite(p.Brace) || !Finite(p.LeftRisk) || !Finite(p.RightRisk) ||
            !Finite(p.Expectation) || !Finite(p.Surprise) || !Finite(p.ReboundValue) ||
            !Finite(p.ProbeValue) || !Finite(p.RevisionProgress))
            throw new InvalidDataException("Non-finite motion proposal");
        double distance = Math.Max(Math.Abs(d.Travel), Math.Max(Math.Abs(d.Approach), Math.Abs(p.Step)));
        if (!(distance * height <= int.MaxValue / 2) || Math.Abs(p.Turn) > 360 ||
            Math.Abs(d.RoomFacing ?? 0) > 360 || p.Reach < 0 || p.Reach > 1)
            throw new InvalidDataException("Motion proposal outside stage or body range");
    }

    // Beyond workspace clearance a controller may reduce or decline a request.
    // A different destination must be proposed upstream for fresh clearance.
    public readonly struct Steering
    {
        public readonly float Travel, Step, Turn, Approach;
        public readonly bool FaceRoom;
        public Steering(float travel, float step, float turn, float approach, bool faceRoom)
        {
            if (!Valid(travel) || !Valid(step) || !Valid(turn) || !Valid(approach))
                throw new ArgumentOutOfRangeException(nameof(travel), "Steering gains must be in [0,1]");
            Travel = travel; Step = step; Turn = turn; Approach = approach; FaceRoom = faceRoom;
        }
        static bool Valid(float x) => x >= 0 && x <= 1;
        public static Steering Full => new Steering(1, 1, 1, 1, true);
        internal WorkspacePlan Apply(WorkspacePlan approved)
        {
            var d = approved.Draft;
            d.Travel *= Travel;
            d.Plan.Step *= Step;
            d.Plan.Turn *= Turn;
            d.Approach *= Approach;
            if (!FaceRoom) d.RoomFacing = null;
            return new WorkspacePlan(d, approved.Decision);
        }
    }

    public static FxUnit Locomotion(string id, Func<PlanFrame, WorkspacePlan, Steering> select)
    {
        if (select == null) throw new ArgumentNullException(nameof(select));
        return FxUnit.Ingress(id, Phase, MovedPlan, x =>
        {
            var f = x.Read(PlanSnapshot);
            var approved = x.Read(CheckedPlan);
            var steering = f.Minimal ? Steering.Full : select(f, approved);
            return x.Source<Pass>().Boundary.Move(f, steering.Apply(approved));
        }, PlanSnapshot, CheckedPlan).WithBoundary(MovedPlan);
    }

    public static FxUnit Goal(string id, Func<PlanFrame, LocomotionPlan, M18Goal> propose)
    {
        if (propose == null) throw new ArgumentNullException(nameof(propose));
        return FxUnit.Provide(id, Phase, ResolvedPlan, x =>
        {
            var f = x.Read(PlanSnapshot);
            var motion = x.Read(MovedPlan);
            if (!AllowsGoal(f, motion)) return new BodyPlan(motion, default);
            var p = motion.Plan;
            var goal = f.Minimal ? new M18Goal(p) : propose(f, motion);
            if (goal.Reach > 0 && (goal.Side != p.Side || !(goal.Reach <= p.Reach) ||
                goal.Portable != (p.Carrying && p.Focus == M18Focus.Hand && p.Brace == 0)))
                throw new InvalidDataException("Body goal exceeds the admitted wrist proposal");
            return new BodyPlan(motion, goal);
        }, PlanSnapshot, MovedPlan).WithBoundary(ResolvedPlan);
    }

    internal static bool AllowsGoal(PlanFrame f, LocomotionPlan motion)
    {
        var s = f.Observation;
        if (motion.Seated || !s.Free || s.Revoked || s.Cancel || s.Sense.Call ||
            s.Away && !motion.PersonalDrive && !motion.Vigil) return false;
        var p = motion.Plan;
        bool portable = p.Carrying && p.Focus == M18Focus.Hand && p.Brace == 0 &&
            f.Available && !s.Away && !s.Sense.Flow;
        return portable || motion.Holding &&
            ((f.Available || motion.PersonalDrive) && (f.Stable || motion.Offering) || motion.Vigil);
    }
}
#endif

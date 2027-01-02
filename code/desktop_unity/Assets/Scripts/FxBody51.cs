#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// The graph chooses algorithms. The host creates new state for each avatar.
// A component sees a scratch proposal, never the committed pose or the rig writer.
public static class FxBody51
{
    public static readonly FxPort<Func<IPoseLayer>> Bearing = new FxPort<Func<IPoseLayer>>("pose/extra/poise");
    public static readonly FxPort<Func<IPoseLayer>> Reach = new FxPort<Func<IPoseLayer>>("pose/extra/brush39");
    public static readonly FxPort<Func<IPoseLayer>> Sight = new FxPort<Func<IPoseLayer>>("pose/extra/fixation");
    public static readonly FxPort<Recipe> Coordinator = new FxPort<Recipe>("body/coordination");
    internal static bool Managed(string name) => name == Bearing.Name || name == Reach.Name || name == Sight.Name;

    public sealed class Recipe
    {
        internal readonly Func<IPoseLayer> Bearing, Reach, Sight;
        internal readonly Func<IArmContinuity> Create;
        internal Recipe(FxInputs data, Func<IArmContinuity> create)
        {
            Bearing = data.Read(FxBody51.Bearing);
            Reach = data.Read(FxBody51.Reach);
            Sight = data.Read(FxBody51.Sight);
            Create = create;
        }
    }

    // Optional transport of already presented local joint state across motor fallback.
    public interface IArmHandoff : IArmContinuity { }

    public interface IArmContinuity
    {
        bool Following { get; }
        void Apply(PoseFrame frame, float dt);
        void Observe(PoseFrame committed);
        void Reset();
    }

    public static FxUnit Assemble(string id, Func<IArmContinuity> create)
    {
        if (create == null) throw new ArgumentNullException(nameof(create));
        return FxUnit.Provide(id, FxDomain.Startup, Coordinator,
            data => new Recipe(data, create), Bearing, Reach, Sight).WithBoundary(Coordinator);
    }

    [FxExport("body.coordinator51")]
    static FxUnit Flow() => Assemble("body.coordinator51", () => new R51ArmSolver());

    [FxExport("body.commit51")]
    static FxUnit Present() => FxUnit.Ingress("body.commit51", FxDomain.Present, FxRuntime.Pose, input =>
    {
        input.Read(Coordinator);
        return input.Source<string>();
    }, Coordinator).WithBoundary(FxRuntime.Pose);

    internal static void Validate(FxGraph graph)
    {
        if (!graph.HasPort(Coordinator)) return;
        if (graph.Schema != 3) throw new InvalidDataException("Body coordination requires schema 3");
        graph.RequireDomain(Coordinator, FxDomain.Startup);
        graph.RequireBoundary(Coordinator);
        graph.RequirePath(Coordinator, FxRuntime.Pose);
        foreach (var unit in graph.Units)
        foreach (var port in unit.Outputs)
            if (port.Name.StartsWith("pose/extra/",StringComparison.Ordinal) && !Managed(port.Name))
                throw new InvalidDataException("No authorized pose region for " + port.Name);
    }
}

// A full candidate is useful for FK and contact IK. Only the granted channels
// return to the controller. The stage root, support constraints, and target
// identity are not proposal outputs.
internal sealed class BodyCoordinator51
{
    internal enum Part { Bearing, Reach, Sight }

    public readonly PoseFrame Draft = new PoseFrame();
    readonly PoseFrame proposal = new PoseFrame();
    readonly FxBody51.IArmContinuity arms;
    readonly Action used;
    int observedAt = -1;
    long observedEpoch = -1;
    IPoseSource observedSource;
    bool measuring;
    bool? lastFollow;

    internal BodyCoordinator51(FxGraph graph, Transform root, Animator rig, PoseFrame rest,
        Action<IPoseLayer> attach)
    {
        var recipe = graph.Read(FxBody51.Coordinator);
        arms = recipe.Create() ?? throw new InvalidOperationException("Missing handoff solver");
        used = graph.Usage(FxBody51.Coordinator);
        Draft.Bind(root, rig);
        Draft.SetBaseFrame(rest);
        proposal.Bind(root, rig);
        proposal.SetBaseFrame(rest);
        attach(new Candidate(this, recipe.Bearing(), Part.Bearing, graph.Usage(FxBody51.Bearing)));
        attach(new Candidate(this, recipe.Reach(), Part.Reach, graph.Usage(FxBody51.Reach)));
        attach(new Candidate(this, recipe.Sight(), Part.Sight, graph.Usage(FxBody51.Sight)));
    }

    internal sealed class Candidate : IPoseLayer, IDisposable
    {
        readonly BodyCoordinator51 owner;
        readonly IPoseLayer source;
        readonly Part part;
        readonly Action mark;
        public int Order => source.Order;
#if FX_NEXT
        internal string TraceLabel => source.GetType().Name;
#endif
        internal Candidate(BodyCoordinator51 owner, IPoseLayer source, Part part, Action mark)
        {
            this.owner = owner;
            this.source = source ?? throw new InvalidOperationException("Missing pose proposal");
            this.part = part;
            this.mark = mark;
        }
        public void ApplyPose(PoseFrame frame)
        {
            if (source is Behaviour b && !b.isActiveAndEnabled) return;
            var sample = owner.proposal;
            sample.CopyPresentation51(frame);
            source.ApplyPose(sample);
            Merge(frame, sample, part, Time.frameCount);
            mark();
        }
        public void Dispose() => (source as IDisposable)?.Dispose();
    }

    static bool Arm(H joint) =>
        joint >= H.LeftShoulder && joint <= H.RightHand ||
        joint >= H.LeftThumbProximal && joint <= H.RightLittleDistal;

    internal static bool CanWrite(Part part, H joint, bool study, bool support, bool rest)
    {
        if (joint == H.LeftEye || joint == H.RightEye) return part == Part.Sight;
        if (joint == H.Neck || joint == H.Head) return true;
        if (part == Part.Sight) return false;
        if (Arm(joint)) return !support && (part == Part.Reach ? study : !study);
        if (joint == H.Spine || joint == H.Chest || joint == H.UpperChest) return true;
        if (part != Part.Bearing || !rest) return false;
        return joint == H.Hips || joint >= H.LeftUpperLeg && joint <= H.RightFoot;
    }

    internal static void Merge(PoseFrame dst, PoseFrame request, Part part, int tick)
    {
        bool glance = part == Part.Bearing && dst.PoiseGlance45;
        if (dst.PoiseTick37 != tick || (!dst.PoiseFree37 && !glance)) return;
        bool study = dst.Study41.Frame == tick;
        bool support = dst.LeftHandSupport.Weight > 0 || dst.RightHandSupport.Weight > 0;
        if (part != Part.Bearing && (!study || support)) return;
        if (part == Part.Sight && !dst.Study41.Look.Owns) return;
        // Keep an established two-foot weight transfer through release. Never
        // give a proposal the authority to decide when locomotion has stopped.
        bool rest = !support && (dst.PoiseRest37 || glance || dst.PoiseRelease45 ||
            (dst.Transfer51 && request.PoiseWeight37 > 0));
        for (int i=0; i<PoseFrame.BoneCount; i++)
        {
            var bone = (H)i;
            if (!dst.HasBone(bone) || !CanWrite(part, bone, study, support, rest)) continue;
            var q = request.GetRotation(bone);
            float norm = Quaternion.Dot(q,q);
            if (norm > .99f && norm < 1.01f) dst.SetRotation(bone,q);
        }
        switch (part)
        {
            case Part.Bearing:
                if (rest && (request.HipsLocalPosition-dst.HipsLocalPosition).sqrMagnitude < float.PositiveInfinity)
                    dst.HipsLocalPosition = request.HipsLocalPosition;
                dst.PoiseWeight37 = request.PoiseWeight37;
                break;
            case Part.Reach:
                dst.Study41.Rejoined = request.Study41.Rejoined;
                dst.Study41.Returning = request.Study41.Returning;
                dst.Study41.Progress44 = request.Study41.Progress44;
                dst.Touched41 = request.Touched41;
                dst.BrushSolved39 = request.BrushSolved39;
                dst.BrushCoarse39 = request.BrushCoarse39;
                dst.BrushFine39 = request.BrushFine39;
                break;
            case Part.Sight:
                dst.Study41.Before = request.Study41.Before;
                dst.Study41.After = request.Study41.After;
                dst.Study41.Applied = request.Study41.Applied;
                break;
        }
    }

    internal void Resolve(PoseFrame output, IPoseSource source, bool seed,
        Func<bool,long?> handoffEpoch = null)
    {
        int tick = Time.frameCount;
        if (!seed) output.CopyPresentation51(Draft);
        bool locomotion = source is MotionCerebellum motor && !motor.HasPhysicalControl &&
            motor.ActivePoseSourceId == PoseSourceId.Locomotion;
        bool live = !seed && locomotion && output.MotionTick51 == tick;
        // A matching-source frame can carry the same body's progress through a
        // brief M17 outage. Do not stamp it as an M17 sample or manufacture a receipt.
        long? epoch = live ? output.MotionEpoch51 : locomotion && arms is FxBody51.IArmHandoff
            ? handoffEpoch?.Invoke(seed) : null;
        measuring = epoch.HasValue;
        if (!measuring || tick != observedAt+1 || observedSource != source || observedEpoch != epoch)
            arms.Reset();
        if (!measuring)
        {
            observedSource = null;
            observedAt = -1;
            return;
        }
        if (!live) FxRuntime.Report("arm-handoff", seed ? "seed" : "fallback");
        arms.Apply(output, Time.unscaledDeltaTime);
        // BrushSolved/Touched mean that the tool is enabled. Measure41
        // tests the committed fingertip, including while the other arm moves.
        // Never revoke the tool merely because a joint is interpolating.
        observedSource = source;
        observedEpoch = epoch.Value;
        used();
    }

    internal void Committed(PoseFrame frame)
    {
        if (!measuring) return;
        arms.Observe(frame);
        observedAt = Time.frameCount;
        measuring = false;
        if (lastFollow != arms.Following)
        {
            lastFollow = arms.Following;
            FxRuntime.Report("body-transition", arms.Following ? "following" : "settled");
        }
    }
}
#endif

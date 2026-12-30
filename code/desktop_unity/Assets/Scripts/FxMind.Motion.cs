#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using UnityEngine;

// A motor owns an action chunk, never the scene rig. The model supplies
// locomotion-space root position and velocity in BodyState. The adapter keeps
// the desktop measurements and the final body writer on the host side.
public readonly struct MotorLayout
{
    public readonly float ForwardYaw;
    public readonly HumanBodyBones[] Channels;
    internal MotorLayout(float yaw, HumanBodyBones[] channels)
    {
        ForwardYaw = yaw;
        Channels = (HumanBodyBones[])channels.Clone();
    }
}

public readonly struct ArmCommand
{
    public readonly int Side;
    public readonly bool Portable;
    public readonly float Reach, Lift, Spread, Pair, Offset, Depth, Bend, Incline, Brace;
    internal ArmCommand(M18Goal goal)
    {
        Side=goal.Side; Portable=goal.Portable; Reach=goal.Reach; Lift=goal.Lift;
        Spread=goal.Spread; Pair=goal.Pair; Offset=goal.Offset; Depth=goal.Depth;
        Bend=goal.Bend; Incline=goal.Incline; Brace=goal.Brace;
    }
}

public interface IBodyMotor : IMotionBackend, IDisposable
{
    bool Warmup();
    void Suspend();
    bool TryResume(float visibleFacing);
    void Listen(long epoch,float visibleYaw);
    void SetGoal(ArmCommand command);
    bool Suspended { get; }
    bool Carrying { get; }
    bool Declined { get; }
    bool SuppressFootLock { get; set; }
    int RequestedGeneration { get; }
    int PublishedGeneration { get; }
    float RequestedHeading { get; }
    double SourceSeconds { get; }
    double InferenceMs { get; }
}

public static class FxMotion
{
    public static FxUnit Motor(string id, Func<MotorLayout,IBodyMotor> create)
    {
        if (create == null) throw new ArgumentNullException(nameof(create));
        return FxUnit.Provide(id, FxDomain.Startup, FxRuntime.Worker, _ => Bind(create));
    }

    static FxRuntime.MotorBinding Bind(Func<MotorLayout,IBodyMotor> create) =>
        new FxRuntime.MotorBinding((body,yaw,channels,root,review) =>
            new Adapter(create(new MotorLayout(yaw,channels)),channels));

    // Alternate command policies may veto an offer but never manufacture a
    // stronger request or block a host release. Receipt fields are measured.
    public static FxUnit Command(string id, Func<ArmCommand,bool> allow = null) =>
        FxUnit.Ingress(id,FxDomain.Command,FxRuntime.Goal,x =>
        {
            var goal = x.Source<FxRuntime.Request>().Goal;
            return goal.Reach > 0 && allow != null && !allow(new ArmCommand(goal)) ? default : goal;
        }).WithBoundary(FxRuntime.Goal);

    public static FxUnit Submit(string id, Func<ArmCommand,bool> accept = null) =>
        FxUnit.Ingress(id,FxDomain.Command,FxRuntime.Sent,x =>
        {
            var request = x.Source<FxRuntime.Request>();
            var worker = request.Worker;
            if (!x.Read(FxRuntime.Worker).Enabled || worker == null) return false;
            var goal = x.Read(FxRuntime.Goal);
            bool denied = request.Goal.Reach > 0 && (goal.Reach <= 0 ||
                worker is Adapter adapter && !adapter.CanPropose ||
                accept != null && !accept(new ArmCommand(goal)));
            worker.SetGoal(denied ? default : goal);
            return !denied;
        },FxRuntime.Goal,FxRuntime.Worker).WithBoundary(FxRuntime.Sent);

    public static FxUnit Receipt(string id, Action<FxRuntime.DispatchReceipt> observe = null) =>
        FxUnit.Ingress(id,FxDomain.Command,FxRuntime.Dispatched,x =>
        {
            var result = new FxRuntime.DispatchReceipt(x.Source<FxRuntime.Request>(),x.Read(FxRuntime.Sent));
            observe?.Invoke(result);
            return result;
        },FxRuntime.Sent).WithBoundary(FxRuntime.Dispatched);

    sealed class Adapter : IResidentMotor
    {
        readonly IBodyMotor source;
        readonly HumanBodyBones[] layout;
        readonly ActionChunk published;
        ControlToken control;
        bool controlled;
        MotionBodyState last;
        internal bool CanPropose => controlled && control.Authority == ControlAuthority.Autonomous &&
            source.Status == BackendStatus.Ready && !Suspended;

        internal Adapter(IBodyMotor source,HumanBodyBones[] channels)
        {
            this.source = source ?? throw new InvalidOperationException("Missing body motor");
            layout = (HumanBodyBones[])channels.Clone();
            published = new ActionChunk((HumanBodyBones[])channels.Clone());
        }

        public M14Feedback Feedback { get; } = new M14Feedback();
        public M15Balance Balance { get; } = new M15Balance();
        public IResidentGaitTrace GaitTrace => null;
        public MotionCapabilities Capabilities => source.Capabilities;
        public BackendStatus Status => source.Status;
        public LocomotionPhase Phase => source.Phase;
        public MotionBodyState BodyState => last;
        public bool Settled => source.Settled;
        public ActionChunk Current => published;
        public string Operation => Phase == LocomotionPhase.Settled ? "hold" :
            Phase == LocomotionPhase.Moving ? "walk" :
            Phase == LocomotionPhase.Aligning ? "face" : "stop";
        public Vector3 Position => BodyState.RootPosition ?? throw new InvalidOperationException("Missing root sample");
        public long ControlEpoch => Current.ControlEpoch;
        public int PlanId => source.PublishedGeneration;
        public bool Suspended => source.Suspended;
        public bool Carrying => source.Carrying;
        public bool Declined => source.Declined;
        public bool SuppressFootLock { get => source.SuppressFootLock; set => source.SuppressFootLock=value; }
        public int RequestedGeneration => source.RequestedGeneration;
        public int PublishedGeneration => source.PublishedGeneration;
        public float RequestedHeading => source.RequestedHeading;
        public double SourceSeconds => source.SourceSeconds;
        public double InferenceMs => source.InferenceMs;
        public bool Warmup() => source.Warmup();
        public void Suspend() { controlled = false; source.Suspend(); }
        public bool TryResume(float visibleFacing) => source.TryResume(visibleFacing);
        public void Listen(long epoch,float visibleYaw) => source.Listen(epoch,visibleYaw);
        public void SetGoal(M18Goal proposed) =>
            source.SetGoal(CanPropose
                ? new ArmCommand(proposed) : default);

        public void ObserveControl(ControlToken token)
        {
            if (token.Epoch < control.Epoch) throw new InvalidOperationException("Stale motor authority");
            control = token;
            controlled = true;
            source.ObserveControl(token);
        }

        // Never lend the outgoing provider's live arrays to a new model.
        // The host publishes only after checking a complete pose and sample.
        public void Seed(ActionChunk outgoing,float facing)
        {
            if (outgoing == null) throw new InvalidOperationException("Missing motor handoff");
            var handoff = new ActionChunk((HumanBodyBones[])outgoing.Bones.Clone());
            Copy(outgoing,handoff);
            source.Seed(handoff,facing);
            var pose = source.Current;
            Validate(pose);
            Copy(pose,published);
            last = default;
        }

        static void Copy(ActionChunk pose, ActionChunk into)
        {
            Array.Copy(pose.Rotations,into.Rotations,pose.Rotations.Length);
            into.Hips=pose.Hips; into.Translation=pose.Translation;
            into.Yaw=pose.Yaw; into.YawDelta=pose.YawDelta;
            into.FootContact=pose.FootContact; into.ControlEpoch=pose.ControlEpoch;
        }

        void Validate(ActionChunk pose)
        {
            if (pose == null || pose.Bones.Length != layout.Length ||
                !(pose.Hips.sqrMagnitude < float.PositiveInfinity &&
                  pose.Translation.sqrMagnitude < float.PositiveInfinity &&
                  Math.Abs(pose.Yaw) < float.PositiveInfinity &&
                  Math.Abs(pose.YawDelta) < float.PositiveInfinity))
                throw new InvalidOperationException("Invalid motor pose");
            for (int i=0; i<layout.Length; ++i)
            {
                var q=pose.Rotations[i];
                if (pose.Bones[i] != layout[i] || !(Math.Abs(Quaternion.Dot(q,q)-1) < .01f))
                    throw new InvalidOperationException("Incompatible motor channel");
            }
        }

        public bool Submit(LocomotionIntent intent) =>
            CanPropose && intent.Epoch == control.Epoch && source.Submit(intent);
        public void Advance(float dt)
        {
            source.Advance(dt);
            var pose=source.Current;
            Validate(pose);
            var measured=source.BodyState;
            if (!controlled || pose.ControlEpoch != control.Epoch || !measured.IsFresh(MotionBodyState.Now,.080) ||
                measured.Sequence <= last.Sequence || measured.Timestamp < last.Timestamp ||
                measured.Space != MotionSpace.Locomotion || !measured.RootPosition.HasValue ||
                !measured.LinearVelocity.HasValue)
                throw new InvalidOperationException("Invalid motion sample or stale generation");
            Copy(pose,published);
            last = measured;
        }

        public void Dispose() => source.Dispose();
    }
}
#endif

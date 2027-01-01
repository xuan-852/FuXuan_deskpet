#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using System.Threading.Tasks;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using UnityEngine;
using Plan = M13Link.Reply;

namespace FuXuanPet.Core.M4
{
    // Opt-in daily policy. The source clock can wait at a single branch point,
    // but the age of a prediction and the retry budget use a monotonic clock.
    internal sealed class M17Recovery
    {
        readonly Func<double> now;
        readonly ResidentRecoveryPolicy policy;
        // Optional, immutable request geometry from the same startup provider.
        // Scheduling and presentation gates remain under the resident's control.
        public IResidentResumeHeading Heading { get; }
        int branch = -1, generation;
        double submitted, nextProbe, healthySince;
        float waited;
        bool counted, missed, awaitingCommit;
        public int Late { get; private set; }
        public int Recovered { get; private set; }
        public int Attempts { get; private set; }
        public bool Degraded { get; private set; }
        public bool YieldToMatching { get; private set; }
        public bool Expired => now() - submitted > 1.25;
        public bool CanProbe => now() >= nextProbe;

        public MotorRecoveryCause LastCause { get; private set; }
        public bool Stopped { get; private set; }

        public M17Recovery(Func<double> clock, ResidentRecoveryPolicy policy)
        {
            now = clock ?? throw new ArgumentNullException(nameof(clock));
            this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
            Heading = policy.Target as IResidentResumeHeading;
        }

        public void Submitted(int at, int epoch, bool resuming)
        {
            branch = at;
            generation = epoch;
            submitted = now();
            // A changing visible heading may revoke a resume without ever
            // taking ownership. Bound even these replacement requests.
            if (resuming) nextProbe = submitted + .25;
            counted = false;
            waited = 0;
        }

        public void Miss()
        {
            if (!counted) Late++;
            counted = missed = true;
            awaitingCommit = false;
        }

        public bool WaitAtBranch(int tick, int epoch, bool quiet, float dt)
        {
            if (tick != branch || epoch != generation) return false;
            Miss();
            waited += dt;
            return waited <= (quiet ? .15f : .07f);
        }

        // Only a new, neutral request after the old job has drained can
        // reacquire the body. No extra worker, delayed task or retry loop.
        public bool TryDefer(bool handoff, MotorRecoveryCause cause)
        {
            Miss();
            Degraded = true;
            LastCause = cause;
            YieldToMatching = handoff;
            Stopped = true;
            if (Attempts >= 3) return false;
            double? delay = policy(cause, Attempts);
            // A replacement can decline recovery but cannot remove the rate
            // limit, schedule a background retry, or reset the shared budget.
            if (!delay.HasValue || !(delay.Value >= .25 && delay.Value <= 30)) return false;
            Attempts++;
            nextProbe = now() + delay.Value;
            Stopped = false;
            return true;
        }

        public void Interrupted()
        {
            YieldToMatching = awaitingCommit = false;
        }

        public void Accepted() => awaitingCommit = missed;

        // Called only after BodyPoseCommit, never on receiving a packet or
        // switching providers. A quick relapse keeps the same retry budget.
        public bool Presented()
        {
            if (!awaitingCommit)
            {
                if (!missed && Attempts > 0 && now() - healthySince >= 30) Attempts = 0;
                return false;
            }
            awaitingCommit = missed = Degraded = false;
            healthySince = now();
            Recovered++;
            return true;
        }
    }

    // Only committed pose segments can be parents. A prediction may be received
    // early, but cannot own the body until its exact branch point is reached.
    internal sealed class M17Backend : IResidentMotor, IResidentGaitTrace, IResidentMotorSetup
    {
        static M9Sample AllocateSample()
        {
            var s = new M9Sample {pos=new float[24][], quat=new float[24][],force=new float[2]};
            for(int j=0;j<24;j++) { s.pos[j]=new float[3]; s.quat[j]=new float[4]; }
            return s;
        }

        static void DecodeSample(Plan p,int i,M9Sample into)
        {
            if (i<0 || i>=p.count) throw new InvalidDataException("horizon");
            var a=p.poses;
            int k=i*174;
            into.i=i; into.calibration=p.ready;
            into.x=a[k]; into.z=a[k+1]; into.yaw=a[k+2]; into.speed=a[k+3];
            for(int j=0;j<24;j++)
            {
                Array.Copy(a,k+6+j*3,into.pos[j],0,3);
                Array.Copy(a,k+78+j*4,into.quat[j],0,4);
            }
        }

        static void Interpolate(M9Sample a,M9Sample b,float t,M9Sample output)
        {
            output.x=Mathf.Lerp(a.x,b.x,t); output.z=Mathf.Lerp(a.z,b.z,t);
            output.yaw=Mathf.LerpAngle(a.yaw*Mathf.Rad2Deg,b.yaw*Mathf.Rad2Deg,t)*Mathf.Deg2Rad;
            for (int j=0;j<24;j++)
            {
                for(int i=0;i<3;i++) output.pos[j][i]=Mathf.Lerp(a.pos[j][i],b.pos[j][i],t);
                Quaternion Q(float[] v) => new Quaternion(v[1],v[2],v[3],v[0]);
                var q=Quaternion.Slerp(Q(a.quat[j]),Q(b.quat[j]),t);
                var dst=output.quat[j];
                dst[0]=q.w; dst[1]=q.x; dst[2]=q.y; dst[3]=q.z;
            }
        }

        const int NormalLead = 3, MaxLead = 6;
        const double Rate = 30;
        readonly bool preparedRig, trialRig;
        float toWorker = 1f;
        public float RigScale => map.Scale;
        internal float ToWorker => toWorker;

        // The signed worker uses one reference stage (scripts/motion/runtime.py).
        // The sample joints are in model units. Decode once using this rig's leg
        // scale and invert that same conversion on *metric* input channels.
        internal static float MetricRatio(float measured, float reference, bool prepared)
        {
            if (!(measured >= .3f && measured <= 1.6f && reference > .3f && reference < 1.6f))
                throw new InvalidDataException("Invalid M17 calibration");
            if (!prepared)
            {
                if (Mathf.Abs(measured - reference) > 1e-5f)
                    throw new InvalidDataException("M17 rig calibration");
                return 1f;
            }
            if (Mathf.Abs(reference - .811783433f) > 1e-5f)
                throw new InvalidDataException("Unknown M17 worker stage");
            return reference / measured;
        }
        IM17Pipe worker;
        readonly Func<IM17Pipe> connect;
        readonly Func<double> startupClock;
        internal Startup50 Startup { get; set; }
        Task retiring;
        Plan startupBind;

        readonly Func<Plan> receive;
        readonly Action<M13Link.Request> submit;
        readonly Func<bool> busy;
        readonly M9Retarget map;
        readonly PoseFrame pose = new PoseFrame();
        readonly Transform hips;
        readonly float front;
        readonly M9Sample left = AllocateSample();
        readonly M9Sample right = AllocateSample();
        readonly M9Sample sample = AllocateSample();
        readonly Quaternion[] seed;
        Vector3 seedHips;
        float seedYaw, blendAge, speed, angle;
        M18Goal goal;
        Plan active, pending;
        Plan previousBranch;
        Vector2 point;
        double cursor;
        int tick, sequence, generation, lead = NormalLead, fast;
        bool dirty;
        ControlToken control;
        long published;
        FxMotor51 flow51;
        internal void EnableFlow51(PoseFrame owner, Func<int> renderFrame = null) =>
            flow51 = new FxMotor51(owner, Current, renderFrame ?? (() => Time.frameCount));
        bool CanJoin51 => control.Authority == ControlAuthority.Autonomous && !SuppressFootLock &&
            Recovery?.Degraded != true && blendAge >= Mathf.Max(.35f, firstArmDuration);

        internal void ObserveCommitted51(PoseFrame frame, bool current)
        {
            if (flow51 == null) return;
            if (current && CanJoin51 && Status == BackendStatus.Ready && Current.ControlEpoch == control.Epoch)
                flow51.Observe(frame, BodyState);
            else flow51.Reset();
        }

        public M15Balance Balance { get; } = new M15Balance();
        long IResidentMotorState.ControlEpoch => Current.ControlEpoch;
        IResidentGaitTrace IResidentMotor.GaitTrace => this;
        M15Balance.FacingGate facingGate;
        public bool DirectFacingGate { get; set; }
        public M14Feedback Feedback { get; private set; } = new M14Feedback();
        public bool Suspended { get; private set; }
        // Prediction offsets include preroll. Diagnostics and the slow drive
        // count only actual motion ticks, never a discarded forecast.
        int skipped, unsettledProbes;
        float resumePacketYaw;
        public int Tick => tick - skipped;
        public bool ExtendedHold { get; set; }
        public bool ReserveResponse { get; set; }
        public M17Recovery Recovery { get; set; }
        // Only raised by RoomSeat while feet are genuinely lifted off the floor.
        public bool SuppressFootLock { get; set; }
        public int PlanId => active?.seq ?? 0;
        // A superseded prediction is not evidence that a revision made it
        // into the displayed motion.
        public int RequestedGeneration => generation;
        public int PublishedGeneration => active?.epoch ?? -1;
        // Only the checked, committed parent can decline the current offer.
        // A late, unpublished or superseded branch carries no such authority.
        public bool Declined => active != null && active.declined &&
            active.epoch == generation && goal.Reach>0;
        public bool ConditionedFreeArm => active?.m19Motion ?? false;
        public bool MeasureChanges { get; set; }
        public float LeftDivergenceMm => ArmChange(17);
        public float RightDivergenceMm => ArmChange(22);

        // Compare overlapping source predictions at the same 30 Hz tick.
        // Never extrapolate the old continuation beyond its last pose.
        // This measures a change to the planned wrist relative to the chest,
        // before Unity's avatar retarget. It cannot prove an actual touch.
        float ArmChange(int wrist)
        {
            if (previousBranch == null || tick > previousBranch.End ||
                tick < previousBranch.at || active == null || tick < active.at || tick > active.End)
                return -1;
            Vector3 Local(Plan plan)
            {
                int k = (tick - plan.at) * 174 + 6;
                int hand = k + 3*wrist, chest = k + 3*11;
                float[] a = plan.poses;
                return new Vector3(a[hand]-a[chest], a[hand+1]-a[chest+1], a[hand+2]-a[chest+2]);
            }
            return (Local(active)-Local(previousBranch)).magnitude * (1000 * map.Scale);
        }
        public int Late { get; private set; }
        public int Stale { get; private set; }
        public double InferenceMs => worker?.LastMs ?? 0;
        public string Operation { get; private set; } = "hold";
        // Stage travel excludes the part of the shift carried by the hips.
        public Vector3 Position { get; private set; }
        Vector3 predictedPosition;
        public ActionChunk Current { get; }
        public BackendStatus Status { get; private set; }
        public MotionBodyState BodyState { get; private set; }
        public MotionCapabilities Capabilities => MotionCapabilities.RootPosition | MotionCapabilities.LinearVelocity;
        public bool Settled => Operation=="hold" && Feedback.Stable && Mathf.Abs(Current.YawDelta)<.75f;
        public LocomotionPhase Phase => Settled ? LocomotionPhase.Settled :
            Operation=="walk" ? LocomotionPhase.Moving :
            Operation=="stop" ? LocomotionPhase.StopRequested : LocomotionPhase.Aligning;

        M17Backend(BodyPoseCommit body, float frontYaw, HumanBodyBones[] channels)
        {
            // Bind before the first procedural/locomotion frame, never to an
            // arbitrary animated configuration after the cold worker starts.
            front = frontYaw;
            map = new M9Retarget(body, Vector3.zero, front);
            pose.Bind(body.transform, body.Rig);
            hips = body.Rig.GetBoneTransform(HumanBodyBones.Hips);
            seed = new Quaternion[channels.Length];
            Current = new ActionChunk((HumanBodyBones[])channels.Clone());
        }

        public M17Backend(BodyPoseCommit body, float frontYaw, HumanBodyBones[] channels, string data, bool preparedRig = false)
            : this(body, frontYaw, channels, () => new M13Link(data), () => MotionBodyState.Now)
        {
            trialRig = TrialAvatar47.IsVerifiedRig(body);
            this.preparedRig = preparedRig || trialRig;
        }

        M17Backend(BodyPoseCommit body, float frontYaw, HumanBodyBones[] channels,
            Func<IM17Pipe> connect, Func<double> clock) : this(body, frontYaw, channels)
        {
            this.connect = connect;
            startupClock = clock;
            worker = connect();
            receive = () => worker.Poll();
            submit = packet => worker.Submit(packet);
            busy = () => worker.Busy;
        }

#if UNITY_EDITOR
        internal M17Backend(BodyPoseCommit body, HumanBodyBones[] channels, M17TestChannel channel)
            : this(body, 0, channels, channel.Connect, () => channel.Now) { }
        internal bool DrainForTest() => retiring?.Wait(5000) ?? true;
#endif

        // Isolated decoded packets. Same calibration, timing, retarget and handoff.
        internal M17Backend(BodyPoseCommit body, float frontYaw, HumanBodyBones[] channels,
            FirstStarBody replay) : this(body, frontYaw, channels)
        {
            receive = replay.Receive;
            submit = replay.Submit;
            busy = () => replay.Pending;
        }

        public double SourceSeconds => cursor / Rate;

        // Opt-in for a quiet first acquisition only. Keep root, feet and all
        // subsequent handoffs on the existing clock, including a direct call.
        public bool EaseFirstArms { get; set; }
        float firstArmDuration;
        static bool IsArm(HumanBodyBones h) =>
            h == HumanBodyBones.LeftShoulder || h == HumanBodyBones.RightShoulder ||
            h == HumanBodyBones.LeftUpperArm || h == HumanBodyBones.RightUpperArm ||
            h == HumanBodyBones.LeftLowerArm || h == HumanBodyBones.RightLowerArm ||
            h == HumanBodyBones.LeftHand || h == HumanBodyBones.RightHand;

        // Only the transport can be replaced before the first handoff.
        // Bindings, pose callbacks, the resident and the R48 budget stay put.
        Plan PollStartup()
        {
            if (retiring != null)
            {
                if (!retiring.IsCompleted || !Startup.MayRestart(startupClock())) return null;
                var finished = retiring;
                retiring = null;
                finished.GetAwaiter().GetResult(); // no replacement if shutdown failed
                worker = connect();
                sequence = 0;
                Startup.Restarted();
            }
            try { return receive(); }
            catch (Exception error)
            {
                if (worker == null || !Startup.Retry(error, startupClock())) throw;
                var old = worker;
                worker = null;
                retiring = Task.Run(old.Dispose);
                return null;
            }
        }

        public bool Warmup()
        {
            if (Status == BackendStatus.Disposed) throw new ObjectDisposedException(nameof(M17Backend));
            if (Suspended) return false;
            if (active != null) return true;
            var reply = Startup == null ? receive() : PollStartup();
            if (reply == null) return false;
            DecodeSample(reply,0,sample);
            if (reply.ready)
            {
                // The rig was captured once before any M4 movement. A restarted
                // worker must supply the exact same basis to reuse that mapping.
                if (startupBind != null)
                {
                    if (startupBind.scale != reply.scale || startupBind.poses.Length != reply.poses.Length)
                        throw new InvalidDataException("M17 startup bind changed");
                    for (int i = 0; i < reply.poses.Length; ++i)
                        if (startupBind.poses[i] != reply.poses[i])
                            throw new InvalidDataException("M17 startup bind changed");
                    Predict(0);
                    Startup.Calibrated();
                    return false;
                }
                bool calibrated = map.Calibrate(sample);
                if (trialRig)
                    Debug.Log($"[Avatar47] M17 calibrated={calibrated} measured={map.Scale:R} reference={reply.scale:R}");
                if (!calibrated) throw new InvalidDataException("M17 rig calibration");
                toWorker = MetricRatio(map.Scale, reply.scale, preparedRig);
                if (trialRig) Debug.Log($"[Avatar47] M17 toWorker={toWorker:R}");
                if (Startup != null) startupBind = reply;
                Predict(0);
                Startup?.Calibrated();
                return false;
            }
            startupBind = null;
            Startup?.Ready();
            active = reply;
            predictedPosition = Position = new Vector3(sample.x,0,sample.z)*map.Scale;
            return true;
        }

        // Grab/pause can interrupt us without changing the attention token.
        // Keep the calibrated worker and its last committed parent alive, but
        // revoke this generation even when the external epoch stays the same.
        public void Suspend()
        {
            if (Suspended) return;
            if (Status != BackendStatus.Ready || active == null)
                throw new InvalidOperationException("M17 suspension without a live owner");
            Suspended = true;
            flow51?.Reset();
            Recovery?.Interrupted();
            unsettledProbes = 0;
            Status = BackendStatus.Unseeded;
            generation++;
            if (pending != null) Stale++;
            pending = previousBranch = null;
            goal = default;
            Operation = "hold";
            dirty = false;
            speed = 0;
            lead = NormalLead;
            fast = 0;
            BodyState = default;
            Balance.Reset();
            Feedback = new M14Feedback();
            facingGate = default;
        }

        // M4 still owns presentation while we drain the single in-flight job.
        // Branch at the frozen tick, with no future travel or hand target.
        // The new source is seeded from M4's visible pose by the normal bridge.
        int RestingPrefix(Plan plan, float target)
        {
            // History before the interruption can still be moving. Only
            // re-enter on a neutral stretch long enough for the visible blend.
            // Leave room for the normal renewal lead, even on a short packet.
            const int span = 11;
            int limit = plan.count - Math.Max(span + 1, 2 * NormalLead + 3);
            for (int i = 0; i <= limit; ++i)
            {
                int k = i * 174;
                float yaw = plan.poses[k+2] * Mathf.Rad2Deg;
                if (Mathf.Abs(Mathf.DeltaAngle(yaw, target)) > 15f) continue;
                bool quiet = true;
                for (int n = 1; n <= span; ++n)
                {
                    int j = k + n * 174;
                    float dx = (plan.poses[j] - plan.poses[k]) * map.Scale;
                    float dz = (plan.poses[j+1] - plan.poses[k+1]) * map.Scale;
                    float turn = Mathf.DeltaAngle(yaw, plan.poses[j+2] * Mathf.Rad2Deg);
                    if (!(dx*dx + dz*dz <= .018f*.018f && Mathf.Abs(turn) <= 7f))
                    {
                        quiet = false;
                        break;
                    }
                }
                if (quiet) return i;
            }
            return -1;
        }

        public bool TryResume(float visibleFacing)
        {
            if (!Suspended || Status != BackendStatus.Unseeded ||
                float.IsNaN(visibleFacing) || float.IsInfinity(visibleFacing))
                throw new InvalidOperationException("M17 invalid resume");
            float desired = -Mathf.DeltaAngle(0,visibleFacing);
            var reply = receive();
            if (control.Authority != ControlAuthority.Autonomous)
            {
                if (reply != null) Stale++;
                return false;
            }
            if (reply != null)
            {
                if (reply.epoch == generation && Recovery?.Expired == true)
                {
                    Stale++;
                    generation++;
                    DeferRecovery(false, MotorRecoveryCause.Expired);
                    return false;
                }
                if (reply.epoch == generation && Mathf.Abs(Mathf.DeltaAngle(resumePacketYaw,desired)) <= 1f)
                {
                    CheckBranch(reply);
                    int prefix = RestingPrefix(reply, desired);
                    if (prefix < 0)
                    {
                        // Keep M4 in control. Only a fresh neutral prediction
                        // from the frozen, committed parent may try again.
                        Stale++;
                        generation++;
                        if (Recovery != null && Recovery.TryDefer(false, MotorRecoveryCause.Unsettled))
                        {
                            unsettledProbes++;
                            return false;
                        }
                        Status = BackendStatus.Faulted;
                        throw new InvalidDataException("M17 no settled re-entry in hold prediction");
                    }
                    active = reply;
                    tick += prefix;
                    skipped += prefix;
                    cursor = tick;
                    int k = prefix * 174;
                    predictedPosition = Position = new Vector3(reply.poses[k],0,reply.poses[k+1])*map.Scale;
                    Suspended = false;
                    Recovery?.Accepted();
                    return true;
                }
                Stale++;
                if (reply.epoch == generation) generation++;
            }
            if (!busy() && (Recovery == null || Recovery.CanProbe))
            {
                int k = (tick-active.at)*174;
                point = new Vector2(active.poses[k],active.poses[k+1])*map.Scale;
                // Always validate the reply against the visible pose, never
                // against the worker's sign convention or a search offset.
                if (Mathf.Abs(Mathf.DeltaAngle(resumePacketYaw, desired)) > 1f) unsettledProbes = 0;
                resumePacketYaw = desired;
                var heading = Recovery?.Heading;
                float frozen = -active.poses[k+2] * Mathf.Rad2Deg;
                angle = heading?.Request(-desired, frozen, 0) ?? desired;
                Predict(tick, heading?.Request(-desired, frozen, unsettledProbes));
            }
            return false;
        }

        public void Seed(ActionChunk outgoing, float facing)
        {
            if (outgoing == null || active == null || Suspended ||
                Status==BackendStatus.Disposed || Status==BackendStatus.Faulted)
                throw new InvalidOperationException("M17 handoff without body");
            for (int i=0;i<seed.Length;i++)
            {
                if (i>=outgoing.Bones.Length || outgoing.Bones[i]!=Current.Bones[i])
                    throw new InvalidDataException("M17 channel mismatch");
                Current.Rotations[i] = seed[i] = outgoing.Rotations[i];
            }
            Current.Hips = seedHips = outgoing.Hips;
            Current.Yaw = seedYaw = facing;
            Current.Translation = Vector3.zero;
            Current.YawDelta = blendAge = 0;
            flow51?.Reset();
            firstArmDuration = 0;
            Current.ControlEpoch = control.Epoch;
            // Direct SOMA packets carry no measured contact forces. No foot
            // pin is requested. Support remains unknown on the state channel.
            Current.FootContact = 0;
            BodyState = default;
            Status = BackendStatus.Ready;
        }

        // One bounded physical heading may survive the local user's attention
        // transfer. Never retain a moving command, prop target or autonomous goal.
        long listeningEpoch = -1;
        float listeningYaw;
        public void Listen(long epoch,float visibleYaw)
        {
            ListenAtHeading(epoch, Mathf.Clamp(visibleYaw,-36,36));
        }

        // Physical azimuth, expressed in the worker's +Z frame. The stage
        // owner has already reserved the residual for eyes and shoulders.
        internal void ListenAtHeading(long epoch, float visibleYaw)
        {
            if (!(visibleYaw >= -180 && visibleYaw <= 180))
                throw new ArgumentOutOfRangeException(nameof(visibleYaw));
            listeningEpoch=epoch;
            listeningYaw=visibleYaw;
        }

        public void ObserveControl(ControlToken token)
        {
            if (token.Epoch < control.Epoch) throw new InvalidDataException("M17 stale authority");
            if (token.Epoch != control.Epoch || token.Authority != control.Authority)
            {
                flow51?.Reset();
                control = token;
                if (Suspended)
                {
                    generation++;
                    unsettledProbes = 0;
                }
                else
                {
                    goal=default;
                    bool local = token.Epoch==listeningEpoch && token.Authority==ControlAuthority.UserDirectCall;
                    Change("face",local ? listeningYaw : 0,0);
                }
                listeningEpoch=-1;
            }
        }

        // A new goal can discard an unpresented prediction, never rewind
        // displayed motion. The replacement branches from the moving history.
        public void SetGoal(M18Goal proposed)
        {
            if (Suspended) return;
            if (control.Authority != ControlAuthority.Autonomous) proposed = default;
            // Continue an established condition only. A new reach must wait
            // until its own stationary proposal has been accepted.
            if (Operation != "hold" && (!goal.Portable || goal.Differs(proposed)))
                proposed = default;
            if (!goal.Differs(proposed)) return;
            goal = proposed;
            generation++;
            dirty = true;
        }

        public bool Submit(LocomotionIntent intent)
        {
            if (Status!=BackendStatus.Ready || intent.Epoch!=control.Epoch) return false;
            if (control.Authority!=ControlAuthority.Autonomous) return false;
            float desired = intent.Velocity.magnitude;
            // Intent is expressed in the locomotion frame. The direct worker
            // request and the rendered avatar use its opposite sign.
            float target = -Mathf.DeltaAngle(0,intent.Facing);
            bool turn = Mathf.Abs(Mathf.DeltaAngle(target,angle))>.1f;
            if (desired>=.1f)
            {
                if (Operation!="walk" || turn || Mathf.Abs(desired-speed)>.01f)
                    Change("walk",target,desired);
            }
            else if (turn || Operation=="walk") Change(turn ? "face" : "stop",target,0);
            return true;
        }

        void Change(string op, float yaw, float velocity)
        {
            if (!goal.Portable || Declined) goal=default;
            if(ExtendedHold && (op=="walk" || op=="stop" ||
                (op=="face" && Mathf.Abs(M15Balance.FacingGate.Error(Current.Yaw,yaw,DirectFacingGate))>11f)))
                facingGate.Begin();
            angle=yaw;
            speed=velocity;
            Operation=op;
            generation++;
            dirty=true;
        }

        void Predict(int at, float? probeYaw = null)
        {
            // Changing the base motion preserves arm ownership, but does not
            // send planted stance constraints into a travelling prediction.
            M18Goal planted = Operation=="hold" ? goal : default;
            // Only the unacknowledged change of intent can ease its approach.
            // Renewals on the published plan keep the requested cruise speed.
            // angle and observed body yaw share a sign. intent.Facing does not.
            float requestSpeed = speed;
            if (EaseLaunch && Operation == "walk" && !goal.Portable && !SuppressFootLock &&
                control.Authority == ControlAuthority.Autonomous && PublishedGeneration != generation &&
                BodyState.IsValid && BodyState.LinearVelocity.HasValue)
                requestSpeed = R32Launch.Speed(speed, BodyState.LinearVelocity.Value.magnitude,
                    Current.Yaw, angle);
            LastRequestSpeed = requestSpeed;
            submit(new M13Link.Request {
                seq=++sequence, parent=PlanId, at=at, epoch=generation, op=Operation,
                x=point.x*toWorker, z=point.y*toWorker, yaw=probeYaw ?? angle,
                speed=toWorker == 1f ? requestSpeed : requestSpeed > 0 ? Mathf.Clamp(requestSpeed*toWorker,.1f,1.6f) : 0,
                stay=Operation=="hold", shiftMetres=Mathf.Clamp(Balance.GoalMetres*toWorker,-.05f,.05f),
                carry=goal.Portable,
                side=planted.Side, reach=planted.Reach, lift=planted.Lift, spread=planted.Spread, pair=planted.Pair,
                offset=planted.Offset, depth=planted.Depth, bend=planted.Bend, incline=planted.Incline, brace=planted.Brace,
                extendedHold=ExtendedHold && Operation=="hold"
            });
            Recovery?.Submitted(at, generation, Suspended);
            dirty=false;
        }

        void CheckBranch(Plan branch)
        {
            int index=(tick-active.at)*174;
            float dx=branch.poses[0]-active.poses[index], dz=branch.poses[1]-active.poses[index+1];
            if (branch.parent!=PlanId || branch.at!=tick || dx*dx+dz*dz>1e-6f)
                throw new InvalidDataException("M17 discontinuous branch");
        }

        void DeferRecovery(bool handoff, MotorRecoveryCause cause)
        {
            if (Recovery.TryDefer(handoff, cause)) return;
            Status = BackendStatus.Faulted;
            throw new TimeoutException("M17 recovery budget exhausted");
        }

        bool OutOfTime(string reason, MotorRecoveryCause cause = MotorRecoveryCause.Late)
        {
            if (Recovery == null) throw new TimeoutException(reason);
            DeferRecovery(true, cause);
            // The renderer will seed M4 from the last displayed pose this step.
            // Don't apply the previous frame's translation or publish a pose
            // that wasn't sampled, including when the seat owns locomotion.
            cursor = tick;
            Current.Translation = Vector3.zero;
            Current.YawDelta = 0;
            BodyState = default;
            return false;
        }

        bool NextTick()
        {
            if (pending!=null)
            {
                if (pending.epoch!=generation || pending.at<tick)
                {
                    if (pending.epoch!=generation) Stale++;
                    if (pending.at<tick)
                    {
                        Late++;
                        if (pending.epoch == generation) Recovery?.Miss();
                        lead=Math.Min(ExtendedHold ? 9 : MaxLead,lead+tick-pending.at+1);
                        fast=0;
                    }
                    dirty=true;
                    pending=null;
                }
                else if (pending.at==tick)
                {
                    CheckBranch(pending);
                    previousBranch = MeasureChanges && pending.epoch != active.epoch ? active : null;
                    active=pending;
                    pending=null;
                    Recovery?.Accepted();
                    if (lead>NormalLead)
                    {
                        fast=InferenceMs*Rate<1000*NormalLead ? fast+1 : 0;
                        if (fast>=(ExtendedHold ? 5 : 2)) { lead=NormalLead; fast=0; }
                    }
                    if (Operation=="face" || Operation=="stop")
                    {
                        int last=(active.count-1)*174;
                        point=map.Scale*new Vector2(active.poses[last],active.poses[last+1]);
                        Operation="hold";
                    }
                }
            }

            // A wrist target can request a second network window. Reserve
            // its measured latency only while the condition is active.
            // A normal renewal can be queued earlier than an interruption.
            // Leave sufficient history for one late inference and a fresh
            // branch. Keep consuming the old trajectory at the real tick rate.
            bool renewal=ExtendedHold && Operation=="hold" && !dirty;
            int lookahead=goal.Side!=0 ? Math.Max(6,lead) : renewal ? Math.Max(5,lead) : lead;
            int reserve=renewal ? Math.Min(active.count/2,Math.Max(16,2*lookahead+2))
                : Math.Max(10,2*lookahead+1);
            if (ReserveResponse && ExtendedHold)
            {
                // A queued renewal can be superseded by an arm request.
                // Budget for the discarded job and one fresh branch.
                if (renewal)
                {
                    lookahead=Math.Max(lookahead,11);
                    reserve=Math.Max(reserve,Math.Min(25,active.count/2));
                }
                else if (dirty && goal.Side!=0 && active.End-tick<=18)
                    lookahead=Math.Max(lookahead,Math.Min(14,active.End-tick));
            }
            int due=active.End-lookahead-reserve;
            if ((dirty || tick>=due) && !busy() && pending==null)
            {
                if (tick+NormalLead>active.End) return OutOfTime("M17 prediction late");
                Predict(Math.Min(tick+lookahead,active.End));
            }
            if (tick>=active.End) return OutOfTime("M17 prediction exhausted");
            DecodeSample(active,tick-active.at,left);
            tick++;
            DecodeSample(active,tick-active.at,right);
            return true;
        }

        public void Advance(float dt)
        {
            if (Status!=BackendStatus.Ready || !(dt>0 && dt<=.1f))
                throw new InvalidOperationException("M17 invalid clock or lifecycle");
            try
            {
                if (Recovery?.YieldToMatching == true) return;
                pending ??= receive();
                // A hidden or stalled Player can return with an old response
                // still exactly on its source tick, even before the horizon.
                if (Recovery != null && (pending != null || busy()) && Recovery.Expired)
                {
                    OutOfTime("M17 prediction expired", MotorRecoveryCause.Expired);
                    return;
                }
                double previous = cursor;
                cursor+=dt*Rate;
                while (tick<cursor-1e-5)
                {
                    if (Recovery != null && pending == null && !dirty && busy() &&
                        Recovery.WaitAtBranch(tick, generation, Operation == "hold" && goal.Side == 0 &&
                            active.epoch == generation && control.Authority == ControlAuthority.Autonomous, dt))
                    {
                        // Discard the unsampled interval. Do not extrapolate,
                        // replay a step, or catch up when the reply arrives.
                        cursor = tick;
                        if (previous < tick - 1e-5) break;
                        Current.Translation = Vector3.zero;
                        Current.YawDelta = 0;
                        BodyState = new MotionBodyState(MotionBodyState.Now, ++published,
                            MotionSpace.Locomotion, predictedPosition, Vector3.zero);
                        return;
                    }
                    if (!NextTick()) return;
                }
                Interpolate(left,right,Mathf.Clamp01((float)(cursor-tick+1)),sample);
                Publish(dt);
            }
            catch
            {
                Status=BackendStatus.Faulted;
                throw;
            }
        }

        // Optional, read-only comparison tap. It does not request a second
        // prediction or change the live balance and feedback history.
        public PoseFrame BeforeSupport { get; private set; }
        // Read the same interpolated worker sample that M9 consumed. Its
        // positions include model travel and have not been through support IK.
        public Vector3 ObservedJoint(int index) => Quaternion.Euler(0,front,0) *
            M9Retarget.Point(sample.pos[index]) * map.Scale;
        public bool ObservedPlant { get; private set; }
        public float RequestedSpeed => speed;
        public float RequestedHeading => -angle;
        // Raw consecutive 30 Hz packet angles and the interpolated input to
        // Publish, before the seed blend and conversion to Unity degrees.
        public float PacketYaw0Rad => left.yaw;
        public float PacketYaw1Rad => right.yaw;
        public float SampleYawRad => sample.yaw;
        public bool Carrying => goal.Portable;
        public bool EaseLaunch { get; set; }
        public int LastRequestId => sequence;
        public float LastRequestSpeed { get; private set; }
        public void ObserveRetarget(BodyPoseCommit metric)
        {
            BeforeSupport = new PoseFrame();
            BeforeSupport.Bind(metric.transform, metric.Rig);
        }

        void StagePelvis(PoseFrame target, Vector3 stage, Quaternion heading)
        {
            Vector3 localBody=(Vector3)target.WorldMatrix(HumanBodyBones.Hips).GetColumn(3)+stage;
            Quaternion pelvis=target.WorldRotation(HumanBodyBones.Hips);
            target.SetRootPose(Vector3.zero,heading);
            target.SetWorldPose(hips,localBody,pelvis);
        }

        void Publish(float dt)
        {
            blendAge+=dt;
            float w=Mathf.SmoothStep(0,1,Mathf.Clamp01(blendAge/.35f));
            float yaw=Mathf.LerpAngle(seedYaw,-sample.yaw*Mathf.Rad2Deg,w);
            Quaternion heading=Quaternion.Euler(0,front+yaw,0);
            pose.CaptureRestPose();
            if (!map.Write(pose,sample,1,heading))
                throw new InvalidDataException("M17 retarget rejected pose");

            // M9Retarget already included -next when solving the feet. During
            // double support keep lateral balance inside the continuous pose,
            // so rounding a desktop step cannot move both planted shoes.
            Vector3 next=new Vector3(sample.x,0,sample.z)*map.Scale;
            Vector3 step=next-predictedPosition;
            if (step.sqrMagnitude>.15f*.15f)
                throw new InvalidDataException("M17 unexpected step");
            Vector3 stage=next;
            if (Operation=="hold" && Balance.Eligible)
                stage.x-=Mathf.Clamp(next.x-Position.x,-.05f,.05f);
            else
                // Release a previous shift gradually when walking resumes.
                stage.x-=Mathf.MoveTowards(predictedPosition.x-Position.x,0f,dt*.10f);
            // M9 subtracts prediction travel; the player then applies the
            // actual stage translation. Anchor in that final coordinate system.
            bool planted=Operation=="hold" && (!ExtendedHold ||
                facingGate.Ready(M15Balance.FacingGate.Error(yaw,angle,DirectFacingGate),
                    Mathf.DeltaAngle(Current.Yaw,yaw),dt));
            if (BeforeSupport != null)
            {
                ObservedPlant = planted;
                BeforeSupport.CopyFrom(pose);
                StagePelvis(BeforeSupport,stage,heading);
            }
            Balance.Support(pose,planted && !SuppressFootLock,dt,ExtendedHold ? stage : (Vector3?)null);
            StagePelvis(pose,stage,heading);
            if (EaseFirstArms && published == 0 && Operation == "hold" &&
                control.Authority == ControlAuthority.Autonomous)
            {
                for (int i = 0; i < Current.Bones.Length; ++i)
                    if (IsArm(Current.Bones[i]))
                    {
                        float angle = Quaternion.Angle(seed[i], pose.GetRotation(Current.Bones[i]));
                        firstArmDuration = Mathf.Max(firstArmDuration, Mathf.Lerp(.35f, .62f,
                            Mathf.InverseLerp(8, 32, angle)));
                    }
            }
            float arms = firstArmDuration > blendAge
                ? Mathf.SmoothStep(0, 1, blendAge / firstArmDuration) : w;
            for (int i=0;i<Current.Bones.Length;i++)
            {
                var joint = Current.Bones[i];
                Current.Rotations[i] = Quaternion.Slerp(seed[i], pose.GetRotation(joint),
                    firstArmDuration > 0 && IsArm(joint) ? arms : w);
            }
            Current.Hips=Vector3.Lerp(seedHips,pose.HipsLocalPosition,w);
            Current.YawDelta=Mathf.DeltaAngle(Current.Yaw,yaw);
            Current.Yaw=yaw;
            Current.Translation=stage-Position;
            Current.ControlEpoch=control.Epoch;
            Position=stage;
            predictedPosition=next;
            BodyState=new MotionBodyState(MotionBodyState.Now,++published,MotionSpace.Locomotion,next,step/dt);
            if (flow51 != null)
            {
                if (CanJoin51) flow51.Publish(PlanId, BodyState, dt);
                else flow51.Reset();
            }
        }

        public void Dispose()
        {
            if (Status==BackendStatus.Disposed) return;
            Status=BackendStatus.Disposed;
            BodyState=default;
            worker?.Dispose();
            retiring?.GetAwaiter().GetResult();
        }
    }

#if UNITY_EDITOR
    // Test transport only. No surrogate clock, pose mapper or authority policy.
    public sealed class M17TestChannel : IDisposable
    {
        public static float MetricRatio(float measured, float reference, bool prepared) =>
            M17Backend.MetricRatio(measured, reference, prepared);
        public static bool VerifiedTrial(BodyPoseCommit body) => TrialAvatar47.IsVerifiedRig(body);

        readonly M17Backend source;
        M13Link.Request request;
        Plan response;
        public IMotionBackend Source => source;
        public M15Balance Balance => source.Balance;
        public M14Feedback Feedback => source.Feedback;
        public void Suspend() => source.Suspend();
        public bool TryResume(float facing) => source.TryResume(facing);
        public int PlanId => source.PlanId;
        public int Tick => source.Tick;
        public int Stale => source.Stale;
        public int RequestedAt => request.at;
        public string RequestedOperation => request.op;
        public int RequestedParent => request.parent;
        public float RequestedX => request.x;
        public float RequestedYaw => request.yaw;
        public int RequestedSide => request.side;
        public int RequestedGeneration => source.RequestedGeneration;
        public int PublishedGeneration => source.PublishedGeneration;
        public bool Declined => source.Declined;
        public bool ConditionedFreeArm => source.ConditionedFreeArm;
        public float LeftDivergenceMm => source.LeftDivergenceMm;
        public float RightDivergenceMm => source.RightDivergenceMm;
        public float RequestedReach => request.reach;
        public bool Carries => request.carry;
        public void SetGoal(M18Goal goal) => source.SetGoal(goal);
        public bool InFlight => request!=null;
        public void EnableResponseReserve() { source.ExtendedHold = source.ReserveResponse = true; }
        public void EnableFlow51(PoseFrame owner, Func<int> frame) => source.EnableFlow51(owner, frame);
        public void ObserveCommitted51(PoseFrame frame, bool current = true) => source.ObserveCommitted51(frame, current);
        double now;
        public void EnableDailyRecovery() => EnableDailyRecovery(ResidentRecovery.Bounded);
        public void EnableDailyRecovery(ResidentRecoveryPolicy policy)
        {
            EnableResponseReserve();
            source.Recovery = new M17Recovery(() => now, policy);
        }
        public int Attempts => source.Recovery.Attempts;
        public MotorRecoveryCause LastCause => source.Recovery.LastCause;
        public void Elapse(double seconds) => now += seconds;
        public bool YieldToMatching => source.Recovery.YieldToMatching;
        public bool Degraded => source.Recovery.Degraded;
        public int Late => source.Recovery.Late;
        public int Recovered => source.Recovery.Recovered;
        public bool Presented() => source.BodyState.IsValid && source.Recovery.Presented();

        readonly float[] bind;
        internal double Now => now;
        public int Connections { get; private set; }
        int closed;
        public int Closed => System.Threading.Volatile.Read(ref closed);
        public Exception FailPoll { get; set; }
        public bool Drain() => source.DrainForTest();
        public int RequestedSequence => request.seq;
        public M17TestChannel(BodyPoseCommit body, HumanBodyBones[] channels, float[] bind,
            Startup50 startup = null)
        {
            this.bind = bind;
            source = new M17Backend(body, channels, this) { MeasureChanges = true, Startup = startup };
        }
        internal IM17Pipe Connect()
        {
            if (Connections != Closed) throw new InvalidOperationException("Overlapping workers");
            Connections++;
            request = null;
            response = new Plan { ready = true, count = 1, scale = 1, poses = (float[])bind.Clone() };
            return new Pipe(this);
        }
        sealed class Pipe : IM17Pipe
        {
            readonly M17TestChannel owner;
            public Pipe(M17TestChannel channel) => owner = channel;
            public bool Busy => owner.InFlight;
            public double LastMs => 0;
            public void Submit(M13Link.Request value) => owner.Send(value);
            public Plan Poll()
            {
                var fault = owner.FailPoll;
                owner.FailPoll = null;
                if (fault != null) throw fault;
                return owner.Receive();
            }
            public void Dispose() => System.Threading.Interlocked.Increment(ref owner.closed);
        }
        public bool Warmup() => source.Warmup();
        internal void Send(M13Link.Request value)
        {
            if (InFlight) throw new InvalidOperationException("Concurrent request");
            request=value;
        }
        public void Complete(float[] packet)
        {
            response=new Plan { at=request.at, seq=request.seq, parent=request.parent, epoch=request.epoch,
                count=packet.Length/174, poses=packet };
        }
        internal Plan Receive()
        {
            var result=response;
            if (result!=null) request=null;
            response=null;
            return result;
        }
        public void Dispose() => source.Dispose();
    }
#endif
}
#endif

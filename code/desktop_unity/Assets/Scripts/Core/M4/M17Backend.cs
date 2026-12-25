#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using UnityEngine;
using Plan = M13Link.Reply;

namespace FuXuanPet.Core.M4
{
    // Only committed pose segments can be parents. A prediction may be received
    // early, but cannot own the body until its exact branch point is reached.
    internal sealed class M17Backend : IMotionBackend, IDisposable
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
        readonly M13Link worker;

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
        public readonly M15Balance Balance = new M15Balance();
        M15Balance.FacingGate facingGate;
        public M14Feedback Feedback { get; private set; } = new M14Feedback();
        public bool Suspended { get; private set; }
        // Prediction offsets include preroll. Diagnostics and the slow drive
        // count only actual motion ticks, never a discarded forecast.
        int skipped;
        public int Tick => tick - skipped;
        public bool ExtendedHold { get; set; }
        public bool ReserveResponse { get; set; }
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

        public M17Backend(BodyPoseCommit body, float frontYaw, HumanBodyBones[] channels, string data)
            : this(body,frontYaw,channels)
        {
            worker = new M13Link(data);
            receive=worker.Poll;
            submit=worker.Submit;
            busy=()=>worker.Busy;
        }

#if UNITY_EDITOR
        internal M17Backend(BodyPoseCommit body, HumanBodyBones[] channels, M17TestChannel channel)
            : this(body,0,channels)
        {
            receive=channel.Receive;
            submit=channel.Send;
            busy=()=>channel.InFlight;
        }
#endif

        public bool Warmup()
        {
            if (Suspended) return false;
            if (active != null) return true;
            var reply = receive();
            if (reply == null) return false;
            DecodeSample(reply,0,sample);
            if (reply.ready)
            {
                if (!map.Calibrate(sample) || Mathf.Abs(map.Scale-reply.scale)>1e-5f)
                    throw new InvalidDataException("M17 rig calibration");
                Predict(0);
                return false;
            }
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
            throw new InvalidDataException("M17 no settled re-entry in hold prediction");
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
                if (reply.epoch == generation && Mathf.Abs(Mathf.DeltaAngle(angle,desired)) <= 1f)
                {
                    CheckBranch(reply);
                    int prefix = RestingPrefix(reply, desired);
                    active = reply;
                    tick += prefix;
                    skipped += prefix;
                    cursor = tick;
                    int k = prefix * 174;
                    predictedPosition = Position = new Vector3(reply.poses[k],0,reply.poses[k+1])*map.Scale;
                    Suspended = false;
                    return true;
                }
                Stale++;
                if (reply.epoch == generation) generation++;
            }
            if (!busy())
            {
                int k = (tick-active.at)*174;
                point = new Vector2(active.poses[k],active.poses[k+1])*map.Scale;
                angle = desired;
                Predict(tick);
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
        internal void Listen(long epoch,float visibleYaw)
        {
            listeningEpoch=epoch;
            listeningYaw=Mathf.Clamp(visibleYaw,-36,36);
        }

        public void ObserveControl(ControlToken token)
        {
            if (token.Epoch < control.Epoch) throw new InvalidDataException("M17 stale authority");
            if (token.Epoch != control.Epoch || token.Authority != control.Authority)
            {
                control = token;
                if (Suspended) generation++;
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
            // Schema yaw is measured from +Z, while the screen-facing Unity
            // root uses a negative rotation for the same physical heading.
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
                (op=="face" && Mathf.Abs(Mathf.DeltaAngle(Current.Yaw,-yaw))>11f)))
                facingGate.Begin();
            angle=yaw;
            speed=velocity;
            Operation=op;
            generation++;
            dirty=true;
        }

        void Predict(int at)
        {
            // Changing the base motion preserves arm ownership, but does not
            // send planted stance constraints into a travelling prediction.
            M18Goal planted = Operation=="hold" ? goal : default;
            submit(new M13Link.Request {
                seq=++sequence, parent=PlanId, at=at, epoch=generation, op=Operation,
                x=point.x, z=point.y, yaw=angle, speed=speed,
                stay=Operation=="hold", shiftMetres=Balance.GoalMetres,
                carry=goal.Portable,
                side=planted.Side, reach=planted.Reach, lift=planted.Lift, spread=planted.Spread, pair=planted.Pair,
                offset=planted.Offset, depth=planted.Depth, bend=planted.Bend, incline=planted.Incline, brace=planted.Brace,
                extendedHold=ExtendedHold && Operation=="hold"
            });
            dirty=false;
        }

        void CheckBranch(Plan branch)
        {
            int index=(tick-active.at)*174;
            float dx=branch.poses[0]-active.poses[index], dz=branch.poses[1]-active.poses[index+1];
            if (branch.parent!=PlanId || branch.at!=tick || dx*dx+dz*dz>1e-6f)
                throw new InvalidDataException("M17 discontinuous branch");
        }

        void NextTick()
        {
            if (pending!=null)
            {
                if (pending.epoch!=generation || pending.at<tick)
                {
                    if (pending.epoch!=generation) Stale++;
                    if (pending.at<tick)
                    {
                        Late++;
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
                if (tick+NormalLead>active.End) throw new TimeoutException("M17 prediction late");
                Predict(Math.Min(tick+lookahead,active.End));
            }
            if (tick>=active.End) throw new TimeoutException("M17 prediction exhausted");
            DecodeSample(active,tick-active.at,left);
            tick++;
            DecodeSample(active,tick-active.at,right);
        }

        public void Advance(float dt)
        {
            if (Status!=BackendStatus.Ready || !(dt>0 && dt<=.1f))
                throw new InvalidOperationException("M17 invalid clock or lifecycle");
            try
            {
                pending ??= receive();
                cursor+=dt*Rate;
                while (tick<cursor-1e-5) NextTick();
                Interpolate(left,right,Mathf.Clamp01((float)(cursor-tick+1)),sample);
                Publish(dt);
            }
            catch
            {
                Status=BackendStatus.Faulted;
                throw;
            }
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
                facingGate.Ready(Mathf.DeltaAngle(yaw,-angle),Mathf.DeltaAngle(Current.Yaw,yaw),dt));
            Balance.Support(pose,planted && !SuppressFootLock,dt,ExtendedHold ? stage : (Vector3?)null);
            Vector3 localBody=(Vector3)pose.WorldMatrix(HumanBodyBones.Hips).GetColumn(3)+stage;
            Quaternion pelvis=pose.WorldRotation(HumanBodyBones.Hips);
            pose.SetRootPose(Vector3.zero,heading);
            pose.SetWorldPose(hips,localBody,pelvis);
            for (int i=0;i<Current.Bones.Length;i++)
                Current.Rotations[i]=Quaternion.Slerp(seed[i],pose.GetRotation(Current.Bones[i]),w);
            Current.Hips=Vector3.Lerp(seedHips,pose.HipsLocalPosition,w);
            Current.YawDelta=Mathf.DeltaAngle(Current.Yaw,yaw);
            Current.Yaw=yaw;
            Current.Translation=stage-Position;
            Current.ControlEpoch=control.Epoch;
            Position=stage;
            predictedPosition=next;
            BodyState=new MotionBodyState(MotionBodyState.Now,++published,MotionSpace.Locomotion,next,step/dt);
        }

        public void Dispose()
        {
            if (Status==BackendStatus.Disposed) return;
            Status=BackendStatus.Disposed;
            BodyState=default;
            worker?.Dispose();
        }
    }

#if UNITY_EDITOR
    // Test transport only. No surrogate clock, pose mapper or authority policy.
    public sealed class M17TestChannel : IDisposable
    {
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

        public M17TestChannel(BodyPoseCommit body, HumanBodyBones[] channels, float[] bind)
        {
            source=new M17Backend(body,channels,this);
            source.MeasureChanges = true;
            response=new Plan { ready=true, count=1, scale=1, poses=bind };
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

#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Soul;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    internal interface IOwnedResidentPlan : IDisposable { }

    // Per resident. The host owns the clock, the space and the only motor
    // writer. The controls offered here are proposals in projected body units.
    public sealed partial class CompanionRuntime : IDisposable
    {
        internal ResidentStrategy Strategy { get; }
        internal MindObserverBinding Observer { get; }
        readonly IMindPlanner planner;
        readonly IMindObserver observer;
        bool disposed;
        public bool ObserverFailed { get; private set; }
        public bool UsesPlanner => planner != null;

        // A self-initiated step is a relocation, never a request to chase
        // a cursor. The shared stage still determines the final safe point.
        public bool CanRelocate(M18Input input, M18Plan bid, M18Plan current,
            bool room, R32Workspace.Decision workspace)
        {
            return !disposed && planner != null && bid.Step != 0 && bid.Step == current.Step &&
                input.Free && !input.Away && !input.Cancel && !input.Revoked && input.Desktop.Valid &&
                input.Desktop.OnGround && input.Stable && !input.Walking && !input.GoalPending &&
                !input.Sense.Call && !input.Sense.Flow && input.Sense.Strength <= .02f &&
                !workspace.Brake && !workspace.Clearing && room;
        }
        internal int Seed { get; }
        public M18Mind Mind { get; }
        public ILifeContinuity Continuity { get; }
        public M22AttentionReceipt Attention { get; } = new M22AttentionReceipt();
        public ResidentAttention Focus { get; } = new ResidentAttention();

        readonly SoulBrain soul;
        double lastTime = -1;
        // Opt in only for a host with a real spatial view. A desktop observation
        // has no stage identity to re-bind after the same cue has gone away.
        public bool BindCueThreads { get; set; }
        public int Ticks { get; private set; }
        public int ShadowTicks { get; private set; }
        public int SpaceChanges { get; private set; }
        public long Epoch { get; private set; } = -1;
        public M18Focus Receipt { get; private set; }
        public float Curiosity => soul == null ? float.NaN : soul.Drives.Curiosity;
        public float Energy => soul == null ? float.NaN : soul.Drives.Energy;
        public string ShadowIntent => observer != null ? "external" : Policy == ResidentPolicy.A ? SoulIntent : "off";
        public string SoulIntent => soul == null ? "off" :
            soul.HasActiveOption ? soul.ActiveOption.Family.ToString() : "none";
        public string Summary => FormattableString.Invariant(
            $"M18={M18Ticks} space={Epoch} changes={SpaceChanges} receipt={Receipt} shadow={ShadowTicks}/{ShadowIntent} curiosity={Curiosity:F4} energy={Energy:F4} policy={Policy} soulTicks={SoulTicks} visual={(ObservedVisualId>0?1:0)}");

        public CompanionRuntime(int seed, bool shadow = true, ILifeContinuity continuity = null)
            : this(seed, ResidentPolicy.A, -1, shadow, continuity) { }

        readonly Func<M18Input,M18Plan> desktopPlan;
        public CompanionRuntime(int seed, ResidentPolicy policy, int hour, bool shadow = true,
            ILifeContinuity continuity = null)
            : this(seed, ResidentStrategy.Legacy(policy), hour, shadow, continuity) { }

        public CompanionRuntime(int seed, ResidentStrategy strategy, int hour, bool shadow = true,
            ILifeContinuity continuity = null)
            : this(seed,strategy,hour,shadow && strategy?.Services == ResidentPolicy.A
                ? MindObserverBinding.Soul : MindObserverBinding.None,continuity) { }

        public CompanionRuntime(int seed, ResidentStrategy strategy, int hour, MindObserverBinding shadow,
            ILifeContinuity continuity = null)
        {
            if (strategy == null) throw new ArgumentNullException(nameof(strategy));
            if (shadow == null) throw new ArgumentNullException(nameof(shadow));
            var policy = strategy.Services;
            if (shadow == MindObserverBinding.Soul && policy != ResidentPolicy.A)
                throw new InvalidOperationException("Soul cannot be both controller and observer");
            if (hour < -1 || hour > 23)
                throw new ArgumentOutOfRangeException();
            Continuity = continuity ?? ContinuityProviders.Original();
            Seed = seed;
            Policy = policy;
            worldHour = hour;
            Strategy = strategy;
            Observer = shadow;
            strategy.CreateState(seed,shadow == MindObserverBinding.Soul,out var mind,out soul);
            Mind = mind;
            var initial = new MindSeed(seed,hour);
            try
            {
                if (strategy.CreatePlanner == null) desktopPlan = strategy.Bind(this);
                else planner = strategy.CreatePlanner(initial) ??
                    throw new InvalidOperationException("Missing resident planner");
                if (shadow.Create != null)
                    observer = shadow.Create(initial) ?? throw new InvalidOperationException("Missing resident observer");
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { (observer as IDisposable)?.Dispose(); }
            finally
            {
                try { (planner as IDisposable)?.Dispose(); }
                finally { (desktopPlan?.Target as IOwnedResidentPlan)?.Dispose(); }
            }
        }

        M18Plan AskPlanner(MindObservation sample)
        {
            var proposal = FxMind.Translate(sample,planner.Decide(sample));
            Ticks++;
            return proposal;
        }

        void Watch(MindObservation sample)
        {
            // An optional observer must never interrupt a valid decision.
            // Suspend it after a fault instead of retrying on every tick.
            if (ObserverFailed) return;
            try
            {
                observer.Observe(sample);
                ShadowTicks++;
            }
            catch (Exception) { ObserverFailed = true; }
        }

        public void EnterSpace(long epoch)
        {
            if (epoch < 0 || epoch <= Epoch) throw new ArgumentOutOfRangeException(nameof(epoch));
            if (Epoch >= 0)
            {
                // Retire stale commands, not the character. Keep the same
                // arm priors, effort, handedness and internal drive state.
                if (Policy != ResidentPolicy.B) Mind.Tick(new M18Input { Revoked = true });
                Continuity.LeaveSpace();
                if (soul != null)
                {
                    soul.ClearActiveForAblationSwitch();
                    soul.OpenGoals.CancelAll("space changed", Math.Max(lastTime, 0));
                }
                SpaceChanges++;
            }
            wristPresented = false;
            VisualGoal = ObservedVisualId = 0;
            lastDesktopDecision = -1;
            lastDesktopControl = -1;
            issuedStep = -1;
            Attention.Reset();
            ray = default;
            consumedSceneTicket = offeredSceneTicket = -1;
            offeredSceneFrame = -1;
            offeredSceneTime = -1;
            Focus.EnterSpace(unchecked((int)epoch));
            Receipt = M18Focus.None;
            Epoch = epoch;
        }

        // One optional H45 sample per rendered pose. Only the host can supply
        // the previous eye ray. It does not grant recognition, progress or
        // preference. The existing 4 Hz receipt is still the sole consumer.
        struct SceneRay
        {
            public bool Enabled, Allowed, Aligned, Acknowledged, Used;
            public long Epoch, Ticket, NextTicket;
            public int Id, Frame, Committed, Read, View, Flags;
            public double Now;
            public float Dwell, Error, Strength;
            public Vector3 Direction, Point;
        }
        SceneRay ray;
        long consumedSceneTicket = -1, offeredSceneTicket = -1;
        int offeredSceneFrame = -1;
        double offeredSceneTime = -1;

        public void CommitSceneRay(long epoch, long ticket, int id, double now, int frame,
            int committedFrame, Vector3 eyes, Vector3 direction, Vector3? offered, Vector3? current,
            float committedDwell, bool permitted)
        {
            var previous = ray;
            // Always invalidate any pending sample first, including when a
            // different owner or a missing observation reaches this method.
            ray = new SceneRay {
                Enabled = true, Epoch = epoch, Ticket = ticket, NextTicket = Focus.Ticket,
                Id = id, Now = now, Frame = frame, Committed = committedFrame, Read = -1,
                Allowed = permitted, Dwell = committedDwell, Direction = direction,
                Point = offered.GetValueOrDefault(), Error = -1
            };
            if (epoch < 0 || epoch != Epoch || ticket <= 0 || ticket != Focus.Ticket - 1 ||
                ticket <= offeredSceneTicket || frame <= offeredSceneFrame ||
                !(now >= 0 && now > lastTime && now > offeredSceneTime && now < double.PositiveInfinity)) return;
            // Retire the offer even on occlusion or loss of control. A later
            // caller cannot resurrect that same ticket by changing its flags.
            offeredSceneTicket = ticket;
            offeredSceneFrame = frame;
            offeredSceneTime = now;
            if (!permitted || id < 2 || id != Focus.TargetId || id != Focus.ConfirmedId ||
                !offered.HasValue || !current.HasValue ||
                !((offered.Value-current.Value).sqrMagnitude <= 1e-8f) ||
                frame < 1 || committedFrame != frame-1 ||
                !(committedDwell > .10f && committedDwell < float.PositiveInfinity)) return;
            var target = offered.Value - eyes;
            if (!(target.sqrMagnitude > .0001f && target.sqrMagnitude < float.PositiveInfinity &&
                  Math.Abs(direction.sqrMagnitude-1) < .001f)) return;
            ray.Error = Vector3.Angle(direction,target);
            if (!(ray.Error < 5)) return;
            ray.Aligned = true;
            // A 60 Hz stream of new sample tickets is still one look. Do not
            // attenuate exploration on every brain tick of a sustained gaze.
            ray.Acknowledged = previous.Aligned && previous.Acknowledged && previous.Id == id &&
                 previous.Epoch == epoch && previous.NextTicket == ticket &&
                 previous.Frame == frame-1 && now > previous.Now && now-previous.Now <= .12 &&
                 (previous.Point-offered.Value).sqrMagnitude <= 1e-8f;
        }

        void ReceivePose(M18Input s, long epoch, double now, ResidentView view)
        {
            if (ray.Enabled)
            {
                ray.Read = 0;
                ray.Used = false;
                ray.View = view.Enabled ? view.VisualId : 0;
                ray.Strength = s.Sense.Strength;
                // Publish the raw inhibitions even when there was no valid offer.
                ray.Flags = (!s.Free ? 1 : 0) | (s.Revoked ? 2 : 0) | (s.Cancel ? 4 : 0) |
                    (s.Away ? 8 : 0) | (s.Sense.Flow ? 16 : 0) | (s.Sense.Call ? 32 : 0) |
                    (s.Activity == CompanionActivity.EngageUser ? 64 : 0);
            }
            if (!ray.Aligned)
            {
                Receive(s,epoch,now);
                return;
            }
            // Never borrow a hand, desktop cue or stale target's 2D dwell.
            Attention.Reset();
            Receipt = M18Focus.None;
            bool current = view.Enabled && view.VisualId == ray.Id &&
                ray.Epoch == epoch && ray.NextTicket == Focus.Ticket &&
                ray.Id == Focus.TargetId && ray.Id == Focus.ConfirmedId &&
                now >= ray.Now && now-ray.Now <= .12;
            bool free = ray.Flags == 0 && ray.Strength > .02f;
            if (!current || !free)
            {
                ray.Aligned = false;
                return;
            }
            ray.Read = 1;
            if (ray.Acknowledged || ray.Ticket <= consumedSceneTicket) return;
            consumedSceneTicket = ray.Ticket;
            ray.Acknowledged = ray.Used = true;
            Receipt = M18Focus.Cue;
        }

        public const string RayFields =
            ",ray45,rayEpoch45,rayTicket45,rayNext45,rayOffer45,rayFrame45,rayCommit45,rayTime45,rayDwell45" +
            ",rayX45,rayY45,rayZ45,rayPointX45,rayPointY45,rayPointZ45,rayAllowed45,rayError45,rayAligned45,rayRead45,rayUsed45" +
            ",rayView45,rayFlags45,rayStrength45";
        public string RayTrace()
        {
            var d = ray.Direction;
            var p = ray.Point;
            return FormattableString.Invariant($",{(ray.Enabled ? 1 : 0)},{ray.Epoch},{ray.Ticket},{ray.NextTicket},{ray.Id},{ray.Frame},{ray.Committed},{ray.Now:F7},{ray.Dwell:F7}") +
                FormattableString.Invariant($",{d.x:F7},{d.y:F7},{d.z:F7},{p.x:F7},{p.y:F7},{p.z:F7},{(ray.Allowed ? 1 : 0)},{ray.Error:F5},{(ray.Aligned ? 1 : 0)},{ray.Read},{(ray.Used ? 1 : 0)}") +
                FormattableString.Invariant($",{ray.View},{ray.Flags},{ray.Strength:F7}");
        }

        internal M18Focus Receive(M18Input input, long control, double now) =>
            Receipt = Attention.Consume(input, control, now);

        // The daily host also uses this after its scene-specific sensing.
        // It selects the optional active Soul policy upstream, never both.
        internal M18Plan Decide(M18Input input)
        {
            var plan = Mind.Tick(input);
            Ticks++;
            return plan;
        }

        double lastDesktopDecision = -1;
        long lastDesktopControl = -1;
        public int ObservedVisualId { get; private set; }

        public M18Plan DecideDesktop(M18Input input)
        {
            BeginDesktopDecision(input);
            return ProposeDesktop(input);
        }

        internal M18Plan ProposeDesktop(M18Input input)
        {
            var d = input.Desktop;
            var sample = planner != null || observer != null ? new MindObservation(Epoch,input,d.View) : default;
            var plan = planner == null ? desktopPlan(input) : AskPlanner(sample);
            if (observer != null) Watch(sample);
            else if (Observer == MindObserverBinding.Soul)
                ObserveShadow(input,d.Now,d.Control,d.LeftRoom,d.RightRoom,d.Offset,
                    d.GazeX,d.GazeY,d.Stature,d.OnGround,d.Valid,d.Declined,d.Operation,d.View);
            return plan;
        }

        internal void BeginDesktopDecision(M18Input input)
        {
            if (disposed) throw new ObjectDisposedException(nameof(CompanionRuntime));
            var d = input.Desktop;
            if (Epoch < 0 || !d.View.Desktop || d.Control < lastDesktopControl ||
                d.Now <= lastDesktopDecision)
                throw new InvalidOperationException("Outdated resident sample.");
            lastDesktopControl = d.Control;
            lastDesktopDecision = d.Now;
            // When a Soul provider is present the sampled stimulus below
            // records what actually reached it, rather than the host offer.
            if (soul == null)
                ObservedVisualId = d.Valid && !input.Revoked && !input.Away ? d.View.VisualId : 0;
        }

        internal M18Plan PlanM18(M18Input input) => Decide(input);

        internal M18Plan PlanSoul(M18Input input)
        {
            var d = input.Desktop;
            SampleSoul(input,d.Now,d.Control,d.LeftRoom,d.RightRoom,d.Offset,
                d.GazeX,d.GazeY,d.Stature,d.OnGround,d.Valid,d.Declined,d.Operation,d.View);
            Ticks++;
            return Dispatch(input,d.View);
        }

        // In both hosts read committed measurements, never requested effort.
        internal static void BodyReceipt(ref SoulStimulus sample, M18Input input,
            float gazeX, float gazeY)
        {
            sample.BodyStable = input.Stable;
            sample.LeftWristProgress = input.LeftProgress;
            sample.RightWristProgress = input.RightProgress;
            sample.MeasuredGazeX = Mathf.Clamp(gazeX, -1, 1);
            sample.MeasuredGazeY = Mathf.Clamp(gazeY, -1, 1);
            sample.BodySpeed = input.Speed;
            sample.Locomoting = input.Walking;
        }

        public const string SpaceFields = LifeContinuity.SpaceFields;
        public string SpaceTrace() => Continuity.SpaceTrace();

        // Local space adapter, one call per 4 Hz sample. Left/right margins
        // and signed stage offset are in body heights. Ignore a stale epoch
        // by rejecting the sample before any observation can enter the mind.
        public M18Plan Tick(M18Input input, double now, long epoch, float leftRoom, float rightRoom,
            float stageOffset, float gazeX, float gazeY, float load = 0f, ResidentView view = default,
            Vector2? ground = null)
        {
            if (disposed) throw new ObjectDisposedException(nameof(CompanionRuntime));
            if (Epoch < 0 || epoch != Epoch) throw new InvalidOperationException("Inactive resident space.");
            if (!(now >= 0 && now > lastTime && now < double.PositiveInfinity))
                throw new ArgumentOutOfRangeException(nameof(now));
            if (ground.HasValue && !(ground.Value.sqrMagnitude < float.PositiveInfinity))
                throw new ArgumentException("Invalid committed ground position.",nameof(ground));
            if (!(leftRoom >= 0 && rightRoom >= 0 && load >= 0 && load <= 1 &&
                Mathf.Abs(gazeX) < float.PositiveInfinity && Mathf.Abs(gazeY) < float.PositiveInfinity &&
                Mathf.Abs(stageOffset) < float.PositiveInfinity && leftRoom + rightRoom < float.PositiveInfinity))
                throw new ArgumentException("Invalid resident body measurement.");
            ReceivePose(input, epoch, now, view);
            MindObservation sample = default;
            if (planner != null || observer != null)
            {
                var localSample = input;
                localSample.Desktop = new DesktopDecisionSample(now,epoch,ResidentView.DesktopEmpty) {
                    LeftRoom=leftRoom, RightRoom=rightRoom, Offset=stageOffset,
                    GazeX=gazeX, GazeY=gazeY, Stature=1.47f, OnGround=true, Valid=true
                };
                sample = new MindObservation(epoch,localSample,view);
            }
            M18Plan plan;
            if (planner != null) plan = AskPlanner(sample);
            else if (Policy == ResidentPolicy.A) plan = Decide(input);
            else
            {
                SampleSoul(input,now,epoch,leftRoom,rightRoom,stageOffset,gazeX,gazeY,
                    1.47f,true,true,false,input.Walking ? "walk" : input.Stable ? "hold" : "unknown",view);
                plan = Dispatch(input,view);
                Ticks++;
            }
            if (plan.Motive == "invalid") throw new ArgumentException("Invalid M18 sample.", nameof(input));
            // One nominal tick plus at most one accepted render interval.
            // A stale ground point is not the start of a newly observed step.
            bool contiguous = lastTime >= 0 && now-lastTime <= .25 + .12;
            lastTime = now;
            if (Receipt != M18Focus.None) Continuity.Attend();
            var local = Continuity.LocalInput(input);
            bool quiet = local.Sense.Strength <= .02f && plan.Look == M18Focus.None;
            Continuity.Observe(local, leftRoom, load, quiet, rightRoom, ground, contiguous);
            if (observer != null) Watch(sample);
            else if (Policy == ResidentPolicy.A)
                ObserveShadow(input,now,epoch,leftRoom,rightRoom,stageOffset,gazeX,gazeY,
                    1.47f,true,true,false,input.Walking ? "walk" : input.Stable ? "hold" : "unknown",view);
            return plan;
        }

        internal void ObserveShadow(M18Input input, double now, long epoch, float leftRoom, float rightRoom,
            float stageOffset, float gazeX, float gazeY, float stature, bool onGround, bool validSpace,
            bool declined, string operation, ResidentView view = default)
        {
            if (Policy != ResidentPolicy.A || soul == null) return;
            SampleSoul(input, now, epoch, leftRoom, rightRoom, stageOffset, gazeX, gazeY, stature,
                onGround, validSpace, declined, operation, view);
            ShadowTicks++;
        }

        void SampleSoul(M18Input input, double now, long epoch, float leftRoom, float rightRoom,
            float stageOffset, float gazeX, float gazeY, float stature, bool onGround, bool validSpace,
            bool declined, string operation, ResidentView view = default)
        {
            if (soul != null)
            {
                bool rear = view.Desktop && view.VisualId > 0;
                float cueX = rear ? view.X : (1 - input.Sense.Cue) * .5f;
                float cueY = rear ? view.Y : input.CueY;
                float strength = rear ? view.Strength : input.Sense.Strength;
                bool visible = validSpace && !input.Away && !input.Revoked && strength > .02f;
                float horizontal = visible ? (cueX - input.ActorX) *
                    input.Aspect / Mathf.Max(.01f, input.Height) : 0;
                var sample = new SoulStimulus
                {
                    TimeSec = now, ControlEpoch = epoch, OnGround = onGround, SpaceValid = validSpace && !input.Revoked,
                    ControlAvailable = input.Free, HardInterrupt = input.Cancel || input.Sense.Call || input.Away,
                    UserFlow = input.Sense.Flow ? 1 : 0, UserEngaged = input.Sense.Call,
                    UserAbsent = view.Desktop ? input.Away : view.Enabled && !input.Sense.Call,
                    VisualOnlyCue = view.Desktop,
                    VisualId = visible ? view.VisualId : 0, VisualGain = visible ? view.Gain : 0,
                    VisualDwell = visible && Observing(view.VisualId) ? view.Dwell : 0,
                    NoveltyCue = visible ? strength : 0,
                    CueOffsetHeights = Mathf.Clamp(horizontal, -4, 4),
                    CueBearing = Mathf.Clamp(horizontal / .9f, -1, 1),
                    CueHeight = visible ? Mathf.Clamp((input.ActorY-cueY)/Mathf.Max(.01f,input.Height),-2,2) : 0,
                    StageOffsetHeights = stageOffset, RoomLeftMetres = leftRoom * stature,
                    RoomRightMetres = rightRoom * stature, HourOfDay = worldHour < 0 ? DateTime.Now.Hour : worldHour,
                    M17Operation = operation, M17Declined = declined
                };
                BodyReceipt(ref sample, input, gazeX, gazeY);
                // A shared locomotion/attention owner is not the soul's arm.
                // Yield the option before reading a different owner's wrist.
                if (Policy != ResidentPolicy.A)
                {
                    bool ownStep = soul.HasActiveOption &&
                        soul.ActiveOption.SuccessKind == SoulSuccessKind.RelocateStage && SoulGoal == issuedStep;
                    bool ownLook = Observing(sample.VisualId);
                    if ((input.Walking && !ownStep && !ownLook) || input.Sense.Flow) sample.ControlAvailable = false;
                    // The shared tracker can keep the eyes. Proposals still
                    // get the cue, but must not take credit for the tracker's
                    // arm movements or another travel owner's displacement.
                    // A visible expression alone is no evidence that an
                    // unissued communicative wrist proposal succeeded.
                    bool facialOnly = view.Enabled && soul.HasActiveOption &&
                        soul.ActiveOption.Family == SoulIntentFamily.ExpressAffect;
                    soul.ObserverOnly = facialOnly || (visible && !ownLook) || input.GoalPending || !sample.ControlAvailable ||
                        (soul.HasActiveOption && soul.ActiveOption.SuccessKind == SoulSuccessKind.RelocateStage && !ownStep);
                    soul.SuppressWristProgress = !wristPresented || input.GoalPending || visible;
                    wristPresented = false;
                }
                // Unknown subject: at most a live attempt; no archived cue.
                // Scene hosts still opt into resumption by stable scene id.
                soul.BindCueThreads = !view.Enabled || view.Desktop || BindCueThreads;
                soul.Tick(sample);
                ObservedVisualId = sample.VisualId;
                VisualGoal = CueGoal ? sample.VisualId : 0;
                SoulTicks++;
            }
        }

        readonly ResidentObservation[] desktop = new ResidentObservation[2];
        long offeredControl = -1, offeredTicket = -1;
        double lastDesktopSample = -1;
        int offered = -1;
        public int AttentionTicks { get; private set; }

        // A desktop cue and a body-relative object use separate coordinates.
        // An existing look can be witnessed, never silently replaced. Only
        // unused gaze capacity may be offered to another visible candidate.
        public void AttendDesktop(ref M18Plan plan, M18Input input, double now, long control, bool busy)
        {
            const int cue = 1, item = 2;
            var context = new RestAttentionContext {
                Revoked = input.Revoked, Occluded = input.Away,
                UserPreempted = busy || !input.Free || input.Cancel || input.Sense.Call ||
                    input.Sense.Flow || input.Walking || !input.Stable || input.GoalPending
            };
            float span = lastDesktopSample < 0 ? .25f : (float)(now - lastDesktopSample);
            lastDesktopSample = now;
            if (offeredControl != control || context.Revoked) Focus.Reset();
            float x = (1 - input.Sense.Cue) * .5f;
            float height = Mathf.Max(.01f,input.Height);
            bool cueVisible = input.Sense.Strength > .02f && input.CueY >= 0 && input.CueY <= 1;
            Vector3 offset = new Vector3((x-input.ActorX)*input.Aspect, input.ActorY-input.CueY, 0)/height;
            desktop[0] = new ResidentObservation {
                Id = cue, Visible = cueVisible, Position = offset,
                Change = input.Sense.Strength, Expense = Mathf.Clamp01(offset.magnitude * .35f)
            };
            var body = input.Item;
            desktop[1] = new ResidentObservation {
                Id = item, Visible = body.Valid && body.InSight, Position = body.Position,
                Near = 1 - Mathf.InverseLerp(.3f, 1.4f, body.Position.magnitude),
                Change = Mathf.Clamp01(body.Velocity.magnitude + body.Impulse)
            };

            // Receive checks the committed pose, subject and control epoch.
            // Merely offering a look, or publishing a rig, cannot earn credit.
            int witnessed = Receipt == M18Focus.Cue ? cue : Receipt == M18Focus.Object ? item : -1;
            var decision = Focus.Step(unchecked((int)Epoch), span, desktop, context,
                offeredControl == control && offered == witnessed ? witnessed : -1, offeredTicket);
            AttentionTicks++;
            offered = -1;
            offeredControl = control;
            offeredTicket = Focus.Ticket;
            if (decision.TargetId < 0 || decision.Mode == RestAttentionMode.None) return;
            M18Focus desired = decision.TargetId == cue ? M18Focus.Cue : M18Focus.Object;
            if (plan.Look == M18Focus.None && plan.Focus == M18Focus.None && !plan.Desktop &&
                plan.Reach <= 0 && !plan.Carrying && !plan.HoldTravel && plan.Step == 0 && plan.Turn == 0)
            {
                plan.Look = desired;
                if (desired == M18Focus.Cue) { plan.X = x; plan.Y = input.CueY; }
                plan.FollowWithHead = decision.WorthTurning;
                plan.HoldTravel = true;
            }
            if (plan.Look == desired) offered = decision.TargetId;
        }

    }
}
#endif

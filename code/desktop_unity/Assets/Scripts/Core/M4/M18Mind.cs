#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.Autonomy;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;

namespace FuXuanPet.Core.M4
{
    public enum M18Focus { None, Cue, Hand, Object, Viewer, Panel, Wing, Horizon }

    // Pose evidence only. Neither recognition nor contact follows from gaze.
    // One instance belongs to one rig and one local object's lifetime.
    public sealed class M22AttentionReceipt
    {
        M18Focus focus;
        int side;
        long epoch;
        FuXuanPet.Core.M2.GazeDwell dwell;
        Vector2 cue;
        bool knownObject, knownLeft, knownRight;

        // Lose the unfinished observation on interruption, not what was learned.
        public void Reset()
        {
            focus = M18Focus.None;
            cue = default;
            dwell = default;
        }

        // Called only from the current pose owner's commit. The two scales
        // are the eye and head excursions in FuXuanLookAtController.Step.
        public void Commit(M18Focus target, int hand, long control, double now,
            Vector2 requested, Vector2 eyesDeg, Vector2 headDeg, bool follows, Vector2 cuePosition)
        {
            if (target == M18Focus.None || target == M18Focus.Viewer || target == M18Focus.Panel || target == M18Focus.Wing ||
                target == M18Focus.Horizon ||
                target == M18Focus.Hand && hand != 1 && hand != -1)
            {
                Reset();
                return;
            }
            if (target != focus || control != epoch || target == M18Focus.Hand && hand != side ||
                target == M18Focus.Cue && (cuePosition - cue).sqrMagnitude > .0025f)
            {
                Reset();
                focus = target;
                side = hand;
                epoch = control;
                if (target == M18Focus.Cue) cue = cuePosition;
            }
            dwell.Commit(now, requested, eyesDeg, headDeg, follows);
        }

        // Read at the next 4 Hz opportunity, before the proposal is replaced.
        // Unrelated cursor motion must never stand in for the original cue.
        public M18Focus Consume(M18Input s, long control, double now)
        {
            if (focus == M18Focus.None) return M18Focus.None;
            bool valid = s.Free && !s.Revoked && !s.Cancel && !s.Sense.Flow && !s.Sense.Call &&
                control == epoch && s.Activity != CompanionActivity.EngageUser;
            if (focus == M18Focus.Cue)
            {
                var actual = new Vector2((1 - s.Sense.Cue) * .5f, s.CueY);
                valid &= !s.Away && s.Sense.Strength > .02f && (actual - cue).sqrMagnitude <= .0025f;
            }
            if (focus == M18Focus.Object) valid &= s.Item.Valid && s.Item.InSight;
            if (focus == M18Focus.Hand)
            {
                float progress = side > 0 ? s.LeftProgress : s.RightProgress;
                valid &= progress >= 0 && progress <= 1;
            }
            if (!valid) { Reset(); return M18Focus.None; }
            if (!dwell.TryConsume(now)) return M18Focus.None;
            // The same hand or orbit can repeatedly attract attention without
            // repeatedly satisfying the entire slow exploration drive.
            if (focus == M18Focus.Object)
            {
                if (knownObject) return M18Focus.None;
                knownObject = true;
            }
            if (focus == M18Focus.Hand)
            {
                if (side > 0 ? knownLeft : knownRight) return M18Focus.None;
                if (side > 0) knownLeft = true; else knownRight = true;
            }
            return focus;
        }
    }

    // One causal observation per 250 ms. Coordinates are fractions of the screen
    // from the top left. Actor is the chest, Height is projected stature/screen height.
    public partial struct M18Input
    {
        // The rear plane and pointer are distinct observations. A window
        // should never overwrite the cursor or masquerade as a hand target.
        public DesktopDecisionSample Desktop;
        public M14Sense Sense;
        public M18ObjectSense Item;
        public Vector3 Inquiry; // Optional target in chest space. No sensory evidence.
        public float ActorX, ActorY, Height, Aspect, CueY, Facing, Speed;
        public float CellX, CellY; // Normalized sensor pitch. Zero for continuous observations.
        public float LeftProgress, RightProgress; // Rest to shoulder height. Negative means unknown.
        public bool Stable, Walking, Free, Away, Revoked, Cancel;
        public int SupportSide; // Arm already recruited for the current posture.
        public bool FamiliarHands; // Do not repeatedly test a hand already used in daily life.
        public bool GoalPending; // The latest worker condition is not visible yet.
        public float GoalLeadSeconds; // Estimated request-to-presentation time, zero if unknown.
        public CompanionActivity Activity;
        public CompanionDrives Drives;
    }

    // A proposal only. The movement owner can decline every field. X/Y locate
    // a Cue, Panel or Horizon in screen space. For Hand the renderer looks at the actual wrist.
    public partial struct M18Plan
    {
        public M18Focus Focus;
        public M18Focus Look;
        public bool FollowWithHead;
        public bool Desktop; // Actual screen plane behind her, distinct from an in-front horizon.
        public bool Carrying; // Hand support survives an independent change of gaze.
        public int Side; // +1 anatomical left, -1 right
        public int ContactSide; // Measured participant, may differ from lead side.
        public float X, Y, Reach, Lift, Spread, Pair, Offset, Depth, Bend, Incline;
        public float Brace; // Help the lead arm bear its weight, [0,1].
        public float Step; // Single request in projected body heights, screen right positive.
        public float Turn; // Proposed relative view change in degrees, zero means no request.
        public bool HoldTravel; // Veto a *new* idle walk, never a user's action.
        public string Motive, Result;
        public float Expectation, Surprise; // Predicted cue renewal and signed error. Zero if unscored.
        public bool Incidental; // First measured impact during a self-inspection or its physical release.
        public float ReboundValue;
        public bool ReboundDecisive;
        public float ProbeValue; // Value of testing a local, unexpected contact again.
        public bool ProbeDecisive; // Remove only that value at this choice: no interception.
        public bool Adjusted;
        public int Revisions;
        public float RevisionProgress; // Lift above the initial wrist height at the last change.
        public string Revision; // Event on this sample only. No goal is issued on withdrawal.
        public float LeftRisk, RightRisk; // Predicted overlap with a remembered impact, [0,1].
    }

    // No action clock, bone writes or tool access. Recent evidence competes with
    // the value of finding out how each arm responds. Quiet is a valid choice.
    public sealed class M18Mind
    {
        const float Dt = .25f;
        readonly Random random;
        readonly M18Play play;
        public AstralField Reading { get; set; }
        readonly Arm left, right;
        Target target;
        SideHistory screenLeft, screenRight;
        M18Plan trial;
        M18Focus previousLook;
        bool cueReturned, incidentSeen;
        int lowering;
        float previousLift;
        float reserve = .85f, discretion, initial, peak, stall, dwell;
        public float AvailableEffort => reserve;
        float anchorX, anchorY, lastFacing;

        static float Unit(float x) => Math.Min(1, Math.Max(0, x));
        static bool Known(float x) => x >= 0 && x <= 1;
        static float Length(float x, float y) => (float)Math.Sqrt(x * x + y * y);
        float Sample() => (float)random.NextDouble();
        Arm ArmFor(int side) => side > 0 ? left : right;
        static float Progress(M18Input s, int side) => side > 0 ? s.LeftProgress : s.RightProgress;
        static float Distance(M18Input s, float x, float y)
            => Length(x * s.Aspect / s.Height, y / s.Height);

        // Two neighboring samples can differ by a cell even when the real
        // movement barely crossed a cell boundary. Discount that uncertainty
        // only when estimating motion, never when checking physical distance.
        static float Residual(M18Input s, float x, float y, float fraction)
            => Distance(s, Math.Max(0, Math.Abs(x) - fraction * s.CellX),
                Math.Max(0, Math.Abs(y) - fraction * s.CellY));

        public M18Mind(int seed) : this(seed, false) { }

        public M18Mind(int seed, bool responsive)
        {
            play = new M18Play(responsive);
            random = new Random(seed);
            left = new Arm(.24f + .24f * Sample());
            right = new Arm(.24f + .24f * Sample());
        }

        // Unknown posture gets no motor proposal. Passive changes (e.g. after
        // walking) update uncertainty, but lowering our own arm cannot retrigger it.
        sealed class Arm
        {
            public float Uncertainty, Resistance, Surprise, Gain = .68f;
            float confidence, previous = -1;
            Vector3 incident;
            float caution, unresolved;
            public float Risk { get; private set; }
            public float Question => unresolved * Risk;

            public Arm(float uncertainty) { Uncertainty = uncertainty; }

            public void FadeIncident(bool clear)
            {
                Risk = 0;
                caution *= .997f; // About a minute to half confidence at 4 Hz.
                if (clear || caution < .01f)
                {
                    caution = unresolved = 0;
                    incident = default;
                }
            }

            public void Remember(M18ObjectSense item)
            {
                // The observation is a chest-relative vicinity, not a precise
                // contact point or a judgement about who caused the collision.
                incident = item.Position;
                caution = Unit(item.Impulse / .30f);
                unresolved = 1;
            }

            // Resolving uncertainty does not erase the location or the
            // collision risk. An aborted proposal supplies no such evidence.
            public void Tested() { unresolved = 0; }

            public void PredictRisk(Vector3 forecast)
            {
                Risk = caution * Unit(1 - Vector3.Distance(forecast, incident) / .18f);
            }

            public void Observe(float position, float curiosity, bool exploring, bool recovering, float turn)
            {
                if (Known(position) && !exploring && !recovering)
                {
                    float change = Known(previous) ? Math.Abs(position - previous) : 0;
                    float evidence = Math.Max(0, change - .045f);
                    Surprise = Math.Max(.62f * Surprise, position > previous ? Unit(3.2f * evidence) : 0);
                    // A new view makes the last observation less informative.
                    // Only actual wrist movement contradicts a blocked attempt.
                    confidence *= 1 - Unit(.25f * turn + .85f * evidence);
                    Resistance *= 1 - Unit(1.6f * evidence);
                    float rate = Dt * (.014f + .072f * curiosity) + .42f * evidence + .12f * turn;
                    Uncertainty += (1 - .77f * confidence - Uncertainty) * Unit(rate);
                }
                else Surprise = 0;
                previous = position;
            }

            public void Learn(float achieved)
            {
                float error = Unit(Math.Abs(achieved - Gain) / .40f);
                Gain += .55f * (achieved - Gain);
                confidence += (1 - confidence) * (.9f - .36f * error);
                Uncertainty = 0;
            }

            public float Value(float progress, float facing)
            {
                if (!Known(progress) || progress > .42f) return -1;
                return Uncertainty + .14f * progress - .09f * facing - Resistance;
            }
        }

        // A weak second event can disambiguate an earlier one. If that keeps
        // happening the side becomes familiar. No screen point is stored here.
        struct SideHistory
        {
            float expectation, familiarity;
            public float Response;

            public void Fade()
            {
                expectation *= .955f;
                familiarity *= .989f;
                Response *= .99f;
            }

            public float Bias => .30f * expectation - 1.35f * familiarity + .55f * Response;

            public void Revisit(float strength)
            {
                familiarity += (1 - familiarity) * expectation * .62f * strength;
                expectation = Math.Max(expectation, strength);
            }
        }

        // Evidence is updated by new samples, not by the fading tail of one
        // pointer pulse. Predict one sample ahead, relative to the latest
        // observation. A large miss opens a new question instead of pursuing it.
        struct Target
        {
            public float X, Y, Vx, Vy, Strength, Confidence, Error, Habituation, Bias;
            public int Visits;
            public bool Renewed, Updated, Spent;
            bool fading;

            public bool Sample(M18Input s)
            {
                float x = (1 - s.Sense.Cue) * .5f;
                float y = s.CueY;
                float dx = x - X, dy = y - Y;
                float error = Residual(s, dx - Vx, dy - Vy, .80f);
                bool fresh = Visits == 0 || error > .23f;
                bool renewed = fresh || dx != 0 || dy != 0 || s.Sense.Strength > Strength + .025f;
                if (fresh)
                {
                    this = default;
                    Confidence = s.Sense.Strength;
                }
                else if (renewed)
                {
                    // A return after pausing or changing direction is stronger
                    // evidence than continuous motion across the desktop.
                    float alignment = dx * Vx + dy * Vy;
                    Renewed = alignment < 0 || (alignment == 0 && fading);
                    Error = error;
                    Vx = .35f * Vx + .65f * dx;
                    Vy = .35f * Vy + .65f * dy;
                    float agreement = Unit(1 - error / .23f);
                    Confidence = Unit(.92f * Confidence + agreement * (.29f + .36f * s.Sense.Strength));
                }
                else
                {
                    Vx *= .35f;
                    Vy *= .35f;
                    Confidence *= .95f;
                }
                if (renewed) Visits++;
                Updated = renewed && !fresh;
                fading = !renewed;
                X = x;
                Y = y;
                Strength = s.Sense.Strength;
                return fresh;
            }
        }

        // An outside planner can own the objective while this executor owns
        // the attempt. Never open a second trial after release for the same id.
        // Sample only after the worker has published its generation.
        int requestedId = -1, releasedId = -1;
        internal M18Plan Execute(M18Input s, int id, M18Plan request)
        {
            if (id != requestedId)
            {
                if (trial.Reach > 0) Withdraw("superseded");
                requestedId = id;
            }
            if (request.Reach <= 0 || id <= 0 || !s.Free || s.Cancel || s.Revoked || s.Away ||
                s.Sense.Call || s.Sense.Flow || s.Walking || !s.Stable || s.Speed > .13f)
            {
                if (trial.Reach > 0)
                {
                    Withdraw("interrupted");
                    releasedId = id;
                }
                if (request.Reach > 0) return Quiet("interrupted");
                return request;
            }
            if (id == releasedId) return Quiet("settled");
            if (s.GoalPending) return trial.Reach > 0 ? trial : Quiet("pending");
            int side = request.Side;
            if (s.SupportSide == side || !Known(Progress(s,side)) || (trial.Reach <= 0 && Progress(s,side) >= .99f))
            {
                releasedId = id;
                return Withdraw("unavailable");
            }
            float curiosity = Unit(s.Drives.Curiosity);
            float turn = Math.Abs(s.Facing-lastFacing);
            lastFacing = s.Facing;
            left.Observe(s.LeftProgress,curiosity,trial.Reach > 0,false,turn);
            right.Observe(s.RightProgress,curiosity,trial.Reach > 0,false,turn);
            if (trial.Reach <= 0)
            {
                Begin(s,M18Focus.Hand,side,request.Reach,request.Lift,request.Spread);
                trial = request;
                trial.Motive = "inspect";
                return trial;
            }
            var next = CheckProgress(s,curiosity);
            if (next.Reach <= 0) releasedId = id;
            return next;
        }

        public M18Plan Tick(M18Input s)
        {
            trial.Revision = null;
            left.FadeIncident(s.Revoked || s.Cancel);
            right.FadeIncident(s.Revoked || s.Cancel);
            M18Plan proposal = Choose(s, out bool incidental);
            proposal.Incidental = incidental;
            proposal.LeftRisk = left.Risk;
            proposal.RightRisk = right.Risk;
            // Competing attention may change before an arm has finished.
            // A quiet release does not force the eyes back through centre.
            float cost = proposal.Focus == M18Focus.Hand ? .64f : .34f;
            proposal.Look = !s.Revoked && !s.Cancel && s.Free && s.Item.InSight && s.Item.Valid &&
                !s.Sense.Flow && !s.Sense.Call && !s.Walking && s.Stable &&
                proposal.Focus != M18Focus.Cue && play.Salience > cost
                ? M18Focus.Object : proposal.Focus;
            if (proposal.Look == M18Focus.Object && !s.Item.InSight) proposal.Look = M18Focus.None;
            // A single peripheral observation is enough for the eyes. The
            // head follows a confirmed focus or a current physical effort.
            proposal.FollowWithHead = proposal.Look != M18Focus.None &&
                (proposal.Look == previousLook || proposal.Reach > 0 || proposal.Result == "deflected");
            previousLook = proposal.Look;
            return proposal;
        }

        M18Plan Choose(M18Input s, out bool incidental)
        {
            incidental = false;
            // Cut off the observation before reading its location. Do not carry
            // a predicted target, invitation or accumulated urgency across a veto.
            if (s.Revoked) return Withdraw("revoked");
            if (s.Cancel) return Withdraw("cancelled");
            if (!s.Free || s.Sense.Call || s.Activity == CompanionActivity.EngageUser)
                return Withdraw("interrupted");
            if (s.Sense.Flow) return Withdraw("busy");
            if (!(s.Height > .01f && s.Height < 10 && s.Aspect > .1f && s.Aspect < 20 &&
                  Known(s.ActorX) && Known(s.ActorY) && Math.Abs(s.Facing) <= 1 &&
                  s.Speed >= 0 && s.Speed < 20 &&
                  Math.Abs(s.Drives.Absorption) < 10 && Math.Abs(s.Drives.RestDrive) < 10 &&
                  Math.Abs(s.Drives.Curiosity) < 10 && Math.Abs(s.Drives.SocialDrive) < 10))
                return Withdraw("invalid");

            float curiosity = Unit(s.Drives.Curiosity);
            float rest = Unit(s.Drives.RestDrive);
            float interest = curiosity + .16f * Unit(s.Drives.SocialDrive)
                - .28f * rest - .14f * Unit(s.Drives.Absorption);
            bool probing = trial.Reach > 0;
            float turn = Math.Abs(s.Facing - lastFacing);
            lastFacing = s.Facing;
            left.Observe(s.LeftProgress, curiosity, probing, discretion > .45f, turn);
            right.Observe(s.RightProgress, curiosity, probing, discretion > .45f, turn);
            if (!s.Stable || s.Walking || s.Speed > .13f)
                return Withdraw(s.Walking ? "moving" : "unstable");

            bool visible = !s.Away && s.Sense.Strength > .02f;
            if (visible && !(Known(s.CueY) && Known(s.CellX) && Known(s.CellY)))
                return Withdraw("invalid");
            if (s.Away) screenLeft = screenRight = default;
            screenLeft.Fade();
            screenRight.Fade();
            if (!visible) target = default;
            else if (target.Sample(s))
            {
                // Read the prior before updating its evidence. Keep this a
                // separate operation on the standalone Mono player as well.
                ref SideHistory history = ref (target.X < s.ActorX ? ref screenLeft : ref screenRight);
                target.Bias = history.Bias;
                history.Revisit(target.Strength);
            }

            discretion = Math.Max(0, discretion - Dt * .19f);
            var confirmation = play.Confirm(s.Item);
            play.Observe(s.Item);
            if (confirmation.HasValue)
            {
                if (confirmation.Value.ContactSide != 0) discretion = .64f;
                return confirmation.Value;
            }
            // Releasing a neural goal does not put the wrist at rest. Keep
            // attribution only while that hand is still visibly coming down.
            int falling = 0;
            if (lowering != 0)
            {
                float position = Progress(s, lowering);
                if (!Known(position) || discretion == 0 || position > previousLift + .08f) lowering = 0;
                else
                {
                    if (previousLift - position > .02f) falling = lowering;
                    previousLift = position;
                    if (position < initial + .08f) lowering = 0;
                }
            }
            if (s.Item.Valid)
            {
                // Repeated impulses in a single sweep are one observation.
                // Neither a glance, a screen cue nor a deliberate intercept qualifies.
                int selfArm = probing && trial.Focus == M18Focus.Hand &&
                    Known(Progress(s, trial.Side)) && Progress(s, trial.Side) >= initial + .12f
                    ? trial.Side : falling;
                if (selfArm != 0 && !incidentSeen && s.Item.HitSide == selfArm &&
                    s.Item.Impulse > .001f && !float.IsInfinity(s.Item.Impulse))
                {
                    ArmFor(selfArm).Remember(s.Item);
                    lowering = 0;
                    incidentSeen = incidental = true;
                }
                // Estimate where the object will be as a new lift unfolds.
                Vector3 forecast = play.Predict(s.Item, .76f);
                left.PredictRisk(forecast);
                right.PredictRisk(forecast);
            }
            if (probing)
            {
                if (trial.Focus == M18Focus.Cue)
                {
                    if (!visible) return Finish(s.Away ? "away" : "expired");
                    if (Distance(s, target.X - anchorX, target.Y - anchorY) > .16f ||
                        Distance(s, target.X - s.ActorX, target.Y - s.ActorY) > .44f)
                        return Finish("moved");
                    trial.X = target.X;
                    trial.Y = target.Y;
                    if (trial.Expectation > 0 && target.Updated) cueReturned = true;
                }
                else if (visible && target.Strength > .5f) return Finish("distracted");
                if (trial.Focus == M18Focus.Object)
                {
                    float current = Progress(s, trial.Side);
                    string outcome = play.Measure(s.Item, Known(current) && current >= initial + .12f);
                    if (outcome != null)
                    {
                        // Contact can coincide with the largest actual lift.
                        // Only terminal outcomes skip CheckProgress below.
                        if (Known(current)) peak = Math.Max(peak, current);
                        return Finish(outcome);
                    }
                    float other = Progress(s, -trial.Side);
                    bool freeHand = Known(other) && other < .40f && ArmFor(-trial.Side).Resistance < .35f;
                    if (play.Responsive)
                    {
                        // A revised condition inherits the original effort and
                        // patience. Never revise on the same read as a release.
                        var progress = CheckProgress(s, curiosity);
                        if (progress.Reach <= 0) return progress;
                        // Count remaining observations, since only a new read
                        // can satisfy the original hold requirement.
                        float budget = Dt * (float)Math.Ceiling((RequiredDwell(curiosity) - dwell) / Dt);
                        if (play.Continue(s, current - initial, freeHand, budget, ref trial))
                            return trial;
                        var release = Finish("abandoned");
                        release.Revision = "withdraw";
                        release.RevisionProgress = current - initial;
                        return release;
                    }
                    if (Known(current)) play.Reconsider(s.Item, current - initial, freeHand, ref trial);
                }
                return CheckProgress(s, curiosity);
            }

            reserve = Unit(reserve + Dt * (.018f + .035f * curiosity) * (1 - .55f * rest));
            if (Reading != null)
            {
                M18Plan? study = Reading.Consider(s, reserve, discretion, left.Risk, right.Risk);
                if (study.HasValue)
                {
                    if (study.Value.Reach > 0) reserve = Unit(reserve - Dt * .047f);
                    else discretion = .42f;
                    return study.Value;
                }
            }
            if (visible) return WeighCue(s, interest);
            float l = left.Value(s.LeftProgress, s.Facing) - .40f * left.Risk;
            float r = right.Value(s.RightProgress, -s.Facing) - .40f * right.Risk;
            float inclination = interest + (s.Activity == CompanionActivity.SoloDivine ? .07f : 0);
            float self = Math.Max(l, r) + .29f * inclination;
            if (s.Activity != CompanionActivity.Relocate)
            {
                float alternative = reserve > .68f ? .94f * Math.Max(0, self - .62f) : 0;
                var opportunity = play.Offer(s, interest, reserve, discretion,
                    left.Resistance, right.Resistance, alternative, left.Question, right.Question);
                if (opportunity.HasValue)
                {
                    var p = opportunity.Value;
                    if (p.Reach <= 0) return p;
                    Begin(s, p.Focus, p.Side, p.Reach, p.Lift, p.Spread);
                    trial = p;
                    return trial;
                }
            }
            if (discretion > 0 || reserve < .68f || s.Activity == CompanionActivity.Relocate)
                return Quiet("wait");

            // A real, asymmetric lift can answer the question by looking alone.
            // Do not turn a small or common-mode posture change into a gesture.
            if (interest > .06f && Known(s.LeftProgress) && Known(s.RightProgress) &&
                Math.Abs(s.LeftProgress - s.RightProgress) > .12f)
            {
                int raised = s.LeftProgress > s.RightProgress ? 1 : -1;
                if (s.SupportSide!=raised && Progress(s, raised) > .19f && ArmFor(raised).Surprise > .20f)
                {
                    reserve -= .07f;
                    return new M18Plan { Focus = M18Focus.Hand, Side = raised, Motive = "notice-hand",
                        Result = "none", HoldTravel = true };
                }
            }

            if (s.FamiliarHands || inclination <= 0 || self < .76f)
                return Quiet(s.Away ? "away" : "quiet");

            int side = l >= r ? 1 : -1;
            float uncertainty = ArmFor(side).Uncertainty;
            return Begin(s, M18Focus.Hand, side, .56f + .21f * uncertainty + .05f * Sample(),
                .04f + .28f * curiosity + .27f * (Sample() - .5f),
                .32f + .52f * Sample() - .10f * s.Facing * side);
        }

        M18Plan WeighCue(M18Input s, float interest)
        {
            float dx = (target.X - s.ActorX) * s.Aspect / s.Height;
            float dy = (s.ActorY - target.Y) / s.Height;
            int side = dx > 0 ? 1 : -1;
            float distance = Length(dx, dy);
            float appeal = target.Confidence + .25f * interest + target.Bias - target.Habituation
                + (s.Activity == CompanionActivity.QuietWatch ? .09f : 0);
            if (target.Spent || distance > 1.4f || discretion > .45f || !(appeal >= .26f && appeal <= 4))
                return Quiet("ignore");

            float drift = Residual(s, target.Vx, target.Vy, .45f);
            float lead = .55f * Unit(1 - drift / .14f);
            var glance = new M18Plan
            {
                Focus = M18Focus.Cue, Motive = "notice", Result = "none", Side = side,
                X = Unit(target.X + lead * target.Vx), Y = Unit(target.Y + lead * target.Vy),
                HoldTravel = distance <= .64f
            };
            target.Habituation = Unit(target.Habituation + Dt * (.12f + .12f * target.Confidence));

            // A cue must come back near the prediction. A pass-by, a trailing
            // pulse and a cue behind the body can draw a look but never a reach.
            if (!target.Renewed || appeal < .52f || target.Error > .15f || drift > .11f ||
                reserve < .55f || discretion > 0 || interest < -.08f || s.Facing * side < -.6f ||
                Math.Abs(dx) < .035f || dy < -.23f || dy > .22f)
                return glance;

            if (distance <= .36f && ArmFor(side).Resistance < .35f &&
                Known(Progress(s, side)) && Progress(s, side) < .42f)
                return Begin(s, M18Focus.Cue, side, .64f + .21f * Unit(appeal),
                    Math.Max(-.6f, Math.Min(.6f, dy * 2.3f + .08f)), Unit(Math.Abs(dx) * 1.9f));

            // Offer at most one adjustment per sighting. Never steer the gait
            // here, renew a destination or claim a step was taken.
            if (target.Visits >= 3 && Math.Abs(dx) > .40f && Math.Abs(dx) < .70f &&
                drift < .05f && appeal > .68f && interest > .15f && reserve > .75f)
            {
                target.Spent = true;
                glance.Step = side * Math.Min(.28f, Math.Abs(dx) - .26f);
                glance.HoldTravel = false;
                glance.Motive = "approach";
                reserve -= .38f;
            }
            return glance;
        }

        M18Plan Begin(M18Input s, M18Focus focus, int side, float reach, float lift, float spread)
        {
            trial = new M18Plan
            {
                Focus = focus, Side = side, Reach = reach, Lift = lift, Spread = spread,
                Bend = focus == M18Focus.Cue ? Unit(.37f - .96f * lift + .21f * spread) : 0,
                Incline = focus == M18Focus.Cue ? Unit(.28f + .50f * spread - .32f * lift) : 0,
                X = target.X, Y = target.Y, HoldTravel = true, Result = "none",
                Motive = focus == M18Focus.Hand ? "inspect" : "investigate"
            };
            anchorX = target.X;
            anchorY = target.Y;
            initial = peak = Progress(s, side);
            cueReturned = incidentSeen = false;
            lowering = 0;
            stall = dwell = 0;
            return trial;
        }

        static float RequiredDwell(float curiosity) => .62f + .60f * curiosity;

        M18Plan CheckProgress(M18Input s, float curiosity)
        {
            float position = Progress(s, trial.Side);
            if (!Known(position)) return Finish("unmeasured");
            float expected = initial + (1 - initial) * trial.Reach *
                (.32f + .21f * ArmFor(trial.Side).Gain + .12f * trial.Lift);
            if (trial.Focus == M18Focus.Cue && trial.Expectation == 0 && position >= initial + .12f)
            {
                // Forecast only after seeing a real lift. The sample that made
                // the forecast cannot count as its answer.
                float response = trial.Side > 0 ? screenRight.Response : screenLeft.Response;
                trial.Expectation = .25f + .45f * target.Confidence + .16f * response;
            }
            // Patience is replenished by real progress. Oscillation about the
            // same high-water mark cannot keep a stalled proposal alive.
            stall = Math.Max(0, stall + Dt - 2.5f * Math.Max(0, position - peak));
            peak = Math.Max(position, peak);
            if (position >= expected)
            {
                // Confidence requires more than a peak on a single sample.
                dwell += Dt;
                trial.Motive = "consider";
                if (dwell >= RequiredDwell(curiosity)) return Finish("raised");
            }
            else dwell = 0;

            if (stall >= 1.5f && dwell == 0) return Finish("blocked");
            return trial;
        }

        M18Plan Finish(string result)
        {
            var arm = ArmFor(trial.Side);
            bool success = result == "raised";
            bool blocked = result == "blocked";
            // Evidence is of elevation only. Neither a hit nor a load is inferred.
            if (success) arm.Learn(Unit((peak - initial) / ((1 - initial) * trial.Reach)));
            if (success && trial.Focus == M18Focus.Hand && !incidentSeen && peak > initial + .12f)
            {
                lowering = trial.Side;
                previousLift = peak;
            }
            if (blocked) arm.Resistance = 1;
            float effort = success ? .62f + .18f * trial.Reach : blocked ? .83f : .28f;
            if (trial.Focus == M18Focus.Object && !blocked)
                effort = .12f + .30f * Unit(peak - initial) + .10f * trial.Pair;
            reserve = Math.Max(0, reserve - effort);
            discretion = 1;
            var release = Quiet("release", result);
            if (trial.Focus == M18Focus.Object)
            {
                if (trial.ProbeValue > 0 && (result == "deflected" || success && peak >= initial + .12f))
                    arm.Tested();
                play.End(result);
                // The wrist height alone is not evidence for an impact.
                if (success) release = Quiet("settling", "none");
                release.Revisions = trial.Revisions;
                release.RevisionProgress = trial.RevisionProgress;
                if (result == "deflected")
                {
                    release.ContactSide = play.ContactSide;
                    discretion = .64f;
                    release.Focus = M18Focus.Object;
                    release.Side = trial.Side;
                    release.Motive = "follow";
                }
            }
            if (trial.Focus == M18Focus.Cue)
            {
                target.Spent = true;
                if (trial.Expectation > 0 && (success || result == "moved" || result == "expired"))
                {
                    // Temporal evidence only. A renewed signal does not prove
                    // that a user intended to interact or that a touch occurred.
                    release.Expectation = trial.Expectation;
                    release.Surprise = (cueReturned ? 1 : 0) - trial.Expectation;
                    ref SideHistory history = ref (trial.Side > 0 ? ref screenRight : ref screenLeft);
                    history.Response = Math.Max(-1, Math.Min(1, .65f * history.Response + .9f * release.Surprise));
                }
            }
            anchorX = anchorY = 0;
            trial = default;
            return release;
        }

        M18Plan Withdraw(string reason)
        {
            Reading?.Interrupt();
            lowering = 0;
            play.Forget();
            target = default;
            screenLeft = screenRight = default;
            anchorX = anchorY = 0;
            bool hadTrial = trial.Reach > 0;
            if (hadTrial)
            {
                // The user can dismiss the question. A temporary interruption
                // leaves uncertainty in place but never stores a command to resume.
                if (reason == "cancelled") ArmFor(trial.Side).Uncertainty = 0;
                reserve = Math.Min(reserve, .45f);
            }
            trial = default;
            discretion = 1;
            return Quiet(reason, hadTrial ? reason : "none");
        }

        static M18Plan Quiet(string motive, string result = "none")
            => new M18Plan { Motive = motive, Result = result };
    }
}
#endif

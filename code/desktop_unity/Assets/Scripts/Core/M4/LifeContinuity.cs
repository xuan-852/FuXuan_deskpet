#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using FuXuanPet.Core.Autonomy;

namespace FuXuanPet.Core.M4
{
    // Per-session account of what she actually tried. No observations of the desktop
    // or control leases survive here. Keep pressure, handedness and familiarity only.
    public class LifeContinuity : ILifeContinuity
    {
        public virtual M18Input LocalInput(M18Input input) => input;

        const float Dt = .25f;
        readonly LifeSpace space = new LifeSpace();
        float leftUse, rightUse, accumulated, comfort, uncertainty, fatigue, stillness, reserve;
        float memory, residue, intent, resolve, strain, novelty, travelLoad;
        float bias, seen, confidence, amount, start, peak, outgoing, involvement;
        int arm;
        string source;
        FuXuanPet.Core.M2.GazeDwell dwell;
        bool inspected;
        public bool Inspected => inspected;
        // Looking at something successfully competes with wanting to
        // inspect a free hand. Keep earned effort and unresolved work.
        public void Attend()
        {
            intent *= .48f;
            accumulated *= .68f;
            novelty *= .50f;
        }
        public bool Same(M18Plan p) => p.Motive==source && p.Side==arm && !p.Carrying && p.Reach>.10f;
        public void Witness(double now, Vector2 requested, Vector2 eyes, Vector2 head)
        {
            if (!Occupied || !measuring || inspected) return;
            dwell.Commit(now,requested,eyes,head,true);
            if (dwell.TryConsume(now)) inspected=true;
        }
        bool measuring;
        float bid, effort, evidence;
        float leftKnown, rightKnown, oldRoom, familiarView;
        Vector2 location;
        bool anchored, planar;

        // One snapshot per 4 Hz observation, including a subsequent choice
        // (if any). All other rendered frames retain that same snapshot.
        struct GroundSample
        {
            public bool Free, Walking, Stable, Limbs, Linked, Visited;
            public float Left, Right, Moved, Known, Gain, Choice;
            public float Preference, Demand, Rest, Curiosity, Open;
            public string Decision;
        }
        GroundSample groundSample;

        internal const string SpaceFields =
            ",ground45,groundX45,groundZ45,roomLeft45,roomRight45,roomFree45,roomWalk45,roomStable45,roomLimbs45" +
            ",roomLinked45,roomMoved45,roomVisit45,roomKnown45,roomFamiliar45,roomTravel45,roomEval45,roomGain45,roomBid45" +
            ",roomPreference45,roomDemand45,roomRest45,roomCuriosity45,roomOpen45";
        public string SpaceTrace()
        {
            var m = groundSample;
            return FormattableString.Invariant($",{(planar ? 1 : 0)},{location.x:F7},{location.y:F7},{m.Left:F7},{m.Right:F7},{(m.Free ? 1 : 0)},{(m.Walking ? 1 : 0)},{(m.Stable ? 1 : 0)},{(m.Limbs ? 1 : 0)}") +
                FormattableString.Invariant($",{(m.Linked ? 1 : 0)},{m.Moved:F7},{(m.Visited ? 1 : 0)},{m.Known:F7},{familiarView:F7},{travelLoad:F7},{m.Decision ?? "idle"},{m.Gain:F7},{m.Choice:F7}") +
                FormattableString.Invariant($",{m.Preference:F7},{m.Demand:F7},{m.Rest:F7},{m.Curiosity:F7},{m.Open:F7}");
        }
        public float FamiliarView => familiarView;
        public float FamiliarHands => .5f*(leftKnown+rightKnown);
        // A second use can borrow a hand from an existing support. Only the
        // original posture may continue to compete while the hand is busy.
        public bool CanSupport(bool composed, M18Plan bid) =>
            !Occupied || composed && (bid.Look==M18Focus.None || SharesAttention(bid));
        M18Plan attempt;
        public bool Occupied => attempt.Side != 0;
        // Seeing one's own working hand is feedback, not an interruption.
        // Neither the identity of the proposer nor the action name matters.
        public bool SharesAttention(M18Plan p) => Occupied && p.Side==attempt.Side &&
            p.Look==M18Focus.Hand && (p.Focus==M18Focus.Hand || p.Focus==M18Focus.None) &&
            p.Reach==0 && p.Step==0 && p.Turn==0;
        public bool Measuring => measuring;
        public float Confidence => confidence;
        public float Doubt => uncertainty;
        public float Ease => comfort;
        public float Residue => residue;
        public float Interest => Mathf.Clamp01(residue * (.48f + .46f * uncertainty) + seen * .38f);
        public float Resolve => resolve;
        public float Prior => memory;
        public float Load => fatigue;
        public float Change => amount;
        public int LastSide { get; private set; }
        public float Tendency => bias;
        public float PreferredSide => Mathf.Clamp(bias + .6f * (rightUse - leftUse),-1,1);

        static float Fall(float value,float seconds) => value * Mathf.Exp(-Dt/seconds);

        // The geometry belongs to the outgoing space. Physical effort and
        // preferences are embodied, so don't use a full identity reset here.
        public void LeaveSpace()
        {
            Interrupt(false);
            space.Reset();
            planar = false;
            familiarView = 0;
        }

        public void Interrupt(bool revoke)
        {
            arm = 0;
            source = null;
            inspected = false;
            measuring = false;
            attempt = default;
            intent *= .72f;
            bid = seen = residue = confidence = comfort = uncertainty = resolve = 0;
            stillness = 0;
            anchored=false;
            location=default;
            groundSample=default;
            if (!revoke) return;
            familiarView = leftKnown = rightKnown = 0;
            travelLoad = memory = fatigue = leftUse = rightUse = accumulated = intent = strain = novelty = bias = reserve = 0;
            LastSide = 0;
            space.Reset();
        }

        public void Observe(M18Input s, float x, float shoulder, bool quiet, float rightRoom=float.PositiveInfinity)
            => Observe(s,x,shoulder,quiet,rightRoom,null,true);

        public virtual void Observe(M18Input s, float x, float shoulder, bool quiet, float rightRoom,
            Vector2? ground, bool contiguous)
        {
            // Never compare a stage margin to a world coordinate or carry the
            // residence map across frames of reference.
            if (planar != ground.HasValue)
            {
                planar = ground.HasValue;
                anchored = false;
                bid = stillness = familiarView = 0;
                space.Reset();
            }
            if (planar && !contiguous)
            {
                anchored = false;
                bid = stillness = 0;
            }
            comfort = Fall(comfort,4.2f);
            uncertainty = Fall(uncertainty,5.4f);
            residue = Fall(residue,2.55f + 1.8f * uncertainty);
            resolve = Fall(resolve,3.6f);
            seen = Fall(seen,.8f);
            reserve = Mathf.Max(0,reserve-Dt);
            fatigue = Fall(fatigue,27);
            memory = Fall(memory,120);
            novelty = Fall(novelty,18);
            travelLoad = Fall(travelLoad,95);
            familiarView = Fall(familiarView,215);
            leftKnown = Fall(leftKnown,155);
            rightKnown = Fall(rightKnown,155);
            bias = Fall(bias,115);
            bool still = !s.Walking && s.Stable;
            if (!s.Free || s.Revoked || s.Away || s.Sense.Call || s.Sense.Flow || s.Cancel)
            {
                Interrupt(s.Revoked || s.Away);
                return;
            }
            stillness = quiet && still ? stillness + Dt : 0;
            // A new pixel coordinate need not be a new experience. Measure
            // the actual displacement and how much the usable space changed.
            // A turn, a blocked step or a dragged avatar is not travel.
            float usable = Mathf.Clamp(x,0,1.15f)+Mathf.Clamp(rightRoom,0,1.15f);
            Vector2 here = ground ?? new Vector2(x, 0);
            groundSample = new GroundSample {
                Free = true, Walking = s.Walking, Stable = s.Stable, Linked = anchored,
                Limbs = s.LeftProgress >= 0 && s.RightProgress >= 0, Left = x, Right = rightRoom
            };
            float distance = !anchored ? 0 : planar ? Vector2.Distance(here, location) :
                s.Walking ? Mathf.Abs(x-location.x) : 0;
            float dx = s.Walking ? distance : 0;
            float change = Mathf.Abs(usable-oldRoom);
            // An obstacle moving across a sightline can change a margin by
            // metres. Credit at most the distance the body actually travelled.
            if (planar) change = Mathf.Min(dx,change);
            location = here;
            oldRoom = usable;
            anchored = true;
            if (distance > .42f || !groundSample.Limbs)
            {
                if (planar)
                {
                    // A discontinuity or missing body reading cannot seed
                    // the next step or a stationary visit.
                    anchored = false;
                    stillness = bid = 0;
                }
                return;
            }
            groundSample.Moved = dx;
            leftUse = Mathf.Lerp(leftUse,s.LeftProgress,.038f);
            rightUse = Mathf.Lerp(rightUse,s.RightProgress,.038f);
            float lifted = Mathf.Max(s.LeftProgress,s.RightProgress);
            if (still)
            {
                if (planar) space.VisitAt(here.x,here.y,Dt);
                else space.Visit(x,Dt);
                groundSample.Visited = true;
                float spent = Mathf.InverseLerp(.24f,.85f,lifted);
                strain = Mathf.Clamp01(strain + Dt*(.014f+.012f*shoulder+.008f*spent));
                if (quiet)
                {
                    bool outward = s.Activity == CompanionActivity.QuietWatch;
                    float search = outward ? 1.65f : s.Activity == CompanionActivity.PerchRest ? .72f : 1;
                    accumulated = Mathf.Clamp01(accumulated + Dt*search*(.017f+.014f*s.Drives.Curiosity));
                    // Sustained work with both hands becomes interesting even
                    // without an external target. A resting arm pays no such cost.
                    float occupied=Mathf.InverseLerp(.18f,.47f,Mathf.Min(s.LeftProgress,s.RightProgress));
                    float interest=.009f+.023f*s.Drives.Curiosity+
                        occupied*(.017f+.031f*s.Drives.Absorption)*(1-.94f*FamiliarHands);
                    intent = Mathf.Clamp01(intent + Dt*interest*(outward ? .52f : 1)*(1-.72f*fatigue));
                }
            }
            else if (s.Walking)
            {
                // Restlessness is relieved by observed displacement, not a command.
                float movement = dx*3.5f;
                float redundant = Mathf.Max(0,dx-change);
                familiarView = Mathf.Clamp01(familiarView+.84f*redundant-.35f*change);
                accumulated = Mathf.Max(0,accumulated - movement*.52f);
                strain = Mathf.Max(0,strain - movement*.34f);
                novelty = Mathf.Min(1,novelty+movement*.42f);
                travelLoad = Mathf.Min(1,travelLoad+movement*.21f);
            }
            groundSample.Known = space.Familiarity(here.x,here.y);
        }

        // Only a visible change after the worker has presented its generation is evidence.
        // The same evaluation is used for quiet study, a stretch and external experiments.
        public virtual void Measure(M18Plan p, M18Input s)
        {
            if (!s.Free || s.Revoked || s.Away || s.Sense.Flow || s.Sense.Call || s.Cancel || s.GoalPending || !s.Stable || s.Walking || s.LeftProgress < 0 || s.RightProgress < 0) return;
            if (p.Reach > .1f && p.Side != 0 && !p.Carrying && p.Brace<=0)
            {
                float actual = p.Side > 0 ? s.LeftProgress : s.RightProgress;
                if (!measuring || !Same(p))
                {
                    measuring = true;
                    source = p.Motive;
                    arm = p.Side;
                    start = actual;
                    peak = actual;
                    involvement = amount = 0;
                    outgoing = p.Reach * (.53f+.31f*p.Lift);
                }
                peak = Mathf.Max(peak,actual);
                amount = Mathf.Max(amount,peak-start);
                involvement = Mathf.Min(1,involvement+Dt * Mathf.Clamp01(actual-.10f));
                seen = Mathf.Max(seen, Mathf.Clamp01(amount*2));
            }
        }

        public void Release(float verified,float setback)
        {
            if (!measuring) return;
            measuring=false;
            if (amount < .075f || involvement < .025f) { arm=0; return; }
            float progress = Mathf.InverseLerp(.07f,Mathf.Max(.24f,outgoing),amount);
            float evidence = Mathf.Clamp01(verified);
            float doubt = Mathf.Max(Mathf.Clamp01(setback), .58f*(1-progress));
            confidence = evidence*(1-doubt);
            float unanswered = Mathf.Clamp01(.3f*(1-evidence)+doubt);
            LastSide=arm;
            comfort=confidence;
            uncertainty=unanswered;
            resolve=Mathf.Clamp01(unanswered*.65f + involvement*.28f);
            residue=Mathf.Clamp01(.40f + .39f*involvement + .29f*unanswered);
            // Success favours a familiar side. Resistance carries information
            // about the cost of repeating the same use of the same hand.
            bias=Mathf.Clamp(.37f*bias+arm*(.35f + .53f*confidence - 1.10f*doubt),-1,1);
            memory=Mathf.Clamp01(.46f*memory+.74f*unanswered);
            fatigue=Mathf.Clamp01(fatigue+.17f+.32f*involvement);
            intent=Mathf.Clamp01(intent*.28f + memory*.32f);
            if (Occupied)
            {
                // The shape can change without making a familiar inspection
                // interesting again. Learn only from verified hand use.
                if (arm>0) leftKnown=Mathf.Max(leftKnown,confidence);
                else rightKnown=Mathf.Max(rightKnown,confidence);
            }
            accumulated *= 1-.52f*confidence;
            strain *= 1-.35f*progress;
            arm=0;
        }

        public float Choose(float left,float right,float facing, M18Input s, bool needsRoom)
        {
            if (stillness<2 || reserve>0 || residue>.43f || measuring)
            {
                groundSample.Decision = stillness < 2 ? "settling" : reserve > 0 ? "reserved" :
                    residue > .43f ? "residual" : "measuring";
                return 0;
            }
            float demand = Mathf.Max(needsRoom ? .92f : 0, Mathf.Max(strain,intent));
            float curiosity = Mathf.Clamp01(.28f + s.Drives.Curiosity + .43f*accumulated - .43f*novelty);
            float rest = Mathf.Clamp01(s.Drives.RestDrive*.7f+.34f*fatigue+.43f*travelLoad);
            float preference = Mathf.Clamp(PreferredSide + .38f*facing +
                .17f*Mathf.Clamp(right-left,-1,1),-1,1);
            float constrained = Mathf.Clamp01(1-Mathf.Min(left,right));
            float outlook = s.Activity == CompanionActivity.QuietWatch ? constrained*curiosity : 0;
            float open = Mathf.Clamp01(memory + accumulated*(.60f+.30f*demand+outlook)*(1-.87f*familiarView));
            // A proposed lateral step retains world depth. It must neither
            // visit that destination nor treat clearance as a world position.
            float choice = space.ChooseAt(planar ? location.x : left, planar ? location.y : 0,
                left,right,preference,demand,rest,curiosity,open,out float net);
            groundSample.Preference = preference;
            groundSample.Demand = demand;
            groundSample.Curiosity = curiosity;
            groundSample.Rest = rest;
            groundSample.Open = open;
            groundSample.Choice = choice;
            bool possible = !float.IsNegativeInfinity(net);
            groundSample.Gain = possible ? net : 0;
            groundSample.Decision = !possible ? "no_room" : choice != 0 ? "bid" :
                net > .0001f ? "tie" : "stay";
            if (Mathf.Sign(choice) != Mathf.Sign(bid)) bid = 0;
            bid = Mathf.MoveTowards(bid,choice,Dt*.46f);
            return Mathf.Abs(bid) >= .33f && choice!=0 ? choice : 0;
        }

        public void Accepted(float offset)
        {
            if (offset == 0) return;
            bid=0;
            resolve=Mathf.Max(resolve,.46f);
            reserve = 4f;
        }

        // A changed viewpoint can make an earlier unexplained result worth
        // another look. Familiarity and accumulated effort oppose that bid.
        public float Appraisal => Mathf.Clamp01(intent*.68f + novelty*(.26f+.55f*memory) +
            memory*.37f + strain*.14f - fatigue*.43f - FamiliarHands*.35f);
        public bool NeedAttention => stillness > 1.5f && residue < .26f && Appraisal > .55f;
        public int MeasuringSide => arm;
        public float Direction => bid;
        public float StillSeconds => stillness;
        public float Strain => strain;
        public float Exploration => accumulated;
        public void Yield()
        {
            if (Occupied)
            {
                intent *= .67f;
                measuring=false;
                arm=0;
                seen=0;
            }
            attempt = default;
            bid = 0;
        }

        // When a hand feels overworked or an outcome was inconclusive, give
        // proprioception a vote. Only the destination is chosen here. The
        // observation cost is paid by time with a visible, raised wrist.
        public virtual bool Explore(ref M18Plan p, M18Input s, float left, float right, float load)
        {
            if (!s.Stable || s.Walking || !s.Free || s.Revoked || s.Cancel || s.Sense.Flow ||
                s.Sense.Call || s.Away || s.Sense.Strength > .02f || Mathf.Abs(s.Facing) > .77f)
            {
                Yield();
                return false;
            }
            if (!Occupied)
            {
                if (!NeedAttention || s.GoalPending || Mathf.Max(left,right) < .46f) return false;
                float lean = Mathf.Clamp(load*15,-1,1);
                float choice = (.31f+.52f*memory)*PreferredSide + .24f*s.Facing - .33f*lean +
                    (rightKnown-leftKnown)*(1.65f-.60f*memory);
                int side = left < .46f ? 1 : right < .46f ? -1 : choice>0 ? 1 : -1;
                float room = Mathf.InverseLerp(.42f,.95f,side>0 ? right : left);
                float open = Mathf.Clamp01((1.4f*strain+.41f*novelty-.98f*memory)*room);
                // For an already understood two-hand action, using one free
                // hand can answer the same question with less effort.
                float assistance = 1-.87f*(side>0 ? rightKnown : leftKnown);
                float pair = Mathf.Clamp01((.03f + .93f*open)*assistance + .55f*memory - .47f*Mathf.Abs(lean));
                attempt = new M18Plan {
                    Focus=M18Focus.Hand, Look=M18Focus.Hand, Side=side, FollowWithHead=true,
                    HoldTravel=true, Motive="feel", Result="none",
                    Reach=.60f+.32f*Appraisal, Lift=.11f+.52f*open+.20f*memory,
                    Spread=Mathf.Lerp(-.47f,.80f,open), Depth=Mathf.Lerp(-.61f,.60f,open),
                    Pair=pair, Offset=pair>0 ? -.42f*side*(1-open) : 0,
                    Bend=.20f+.50f*(1-open), Incline=.14f+.47f*Mathf.Abs(lean)
                };
                inspected=false;
                dwell=default;
                evidence=effort=0;
            }
            effort+=Dt;
            float height = attempt.Side>0 ? s.LeftProgress : s.RightProgress;
            if (measuring && !s.GoalPending && height>=0)
                evidence+=Dt*Mathf.Min(Mathf.InverseLerp(.09f,.42f,height-start),
                    Mathf.InverseLerp(.28f,.65f,height));
            float needed = .78f + .75f*memory + .82f*Appraisal;
            if (evidence>=needed || effort>3.75f || (attempt.Side>0 ? right : left) < .36f)
            {
                float raised=Mathf.Clamp01(evidence/needed);
                float reward=inspected && raised>=.65f ? raised : 0;
                Release(reward,1-raised);
                SpendAttention(reward);
                attempt=default;
                return false;
            }
            p=attempt;
            return true;
        }
        void SpendAttention(float reward)
        {
            intent*=.14f;
            novelty*=.24f;
            memory*=1-.52f*Mathf.Clamp01(reward);
        }
    }
}
#endif

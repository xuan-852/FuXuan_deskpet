#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M2;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // All hypotheses die with this instance. No window identity or history on disk.
    // The two loops bid for the same pair of eyes. Neither owns bones or tools.
    public sealed class LifeInquiry
    {
        struct Passage
        {
            public Vector2 Origin, Point, Direction;
            public double Start, Last;
            public float Speed;
            public M18Plan Guard;
            public float Travel;
            public bool Seen, Turned, Gone, Confirmed, Repeated;
            public bool Valid => Seen && Travel > .22f;
        }

        Passage past, current;
        double due, lastTick, surprisedUntil;
        float interest, surprise, relief, doubt;
        bool tracking, similar, expecting, predicted;
        Vector2 aim;
        GazeDwell dwell;
        bool seeing;
        int watching;
        long epoch;

        // A retained prediction may still ask for a glance while an
        // unrelated window moves elsewhere. Only the accepted pulse can
        // provide evidence for turning the body.
        public bool TrackedThisSample(double now) => tracking && !current.Gone && current.Last==now;
        public float Interest => interest;
        public float Surprise => surprise;
        public float Relief => relief;
        public float Doubt => doubt;
        public bool Handling => side != 0 || current.Guard.Reach > 0;

        // The previous goal can outlive the last frame actually submitted to the rig.
        public void Witness(double now, long owner, Vector2 requested, Vector2 eyes, Vector2 head, bool follows)
        {
            if (watching == 0) return;
            if (owner != epoch) { epoch = owner; dwell = default; seeing = false; }
            dwell.Commit(now, requested, eyes, head, follows);
            if (dwell.TryConsume(now)) seeing = true;
        }

        void Watch(int target)
        {
            if (target == watching) return;
            dwell = default;
            seeing = false;
            watching = target;
        }

        void ForgetWindows()
        {
            current = past = default;
            tracking = similar = expecting = predicted = false;
            due = surprisedUntil = 0;
            aim = default;
            if (watching > 1) Watch(0);
        }

        public void Reset()
        {
            ForgetWindows();
            Watch(0);
            lastTick = interest = relief = doubt = surprise = 0;
            left = right = default;
            EndHand();
        }

        // Input can interrupt a question without making familiar clothing
        // novel. Carry over only two scalar estimates, never a desktop trace,
        // pending offer, observed wrist position or unfinished gaze.
        public void Interrupt()
        {
            float a = left.Familiar, b = right.Familiar;
            Reset();
            left.Familiar = a;
            right.Familiar = b;
        }

        static float Distance(Vector2 delta, M18Input s) =>
            new Vector2(delta.x*s.Aspect, delta.y).magnitude / Mathf.Max(.07f,s.Height);

        bool Follow(ref M18Plan p, M18Input s, LifeWindowPulse w, double now)
        {
            // A completed pass predicts nothing by itself. Two observed, similar
            // trajectories support one prospective look. A miss spends it.
            if (tracking && watching == 2 && seeing) current.Seen = true;
            // A missed 4 Hz observation must never drop the current trajectory
            // when an app is still slowly crossing coarse sensor cells.
            if (tracking && now - current.Last > (current.Gone ? .32 : 1.12))
            {
                current.Guard = default;
                if (current.Valid) past = current;
                tracking = false;
                Watch(0);
            }
            if (past.Valid && now - past.Start > 35) past = default;
            Vector2 point = new Vector2(w.X,w.Y);
            bool moved = w.DX != 0 || w.DY != 0;
            // A nearby second box must not inherit the first one's motion.
            Vector2 from = point-new Vector2(w.DX,w.DY);
            bool same = tracking && !w.Appeared && Distance(from-current.Point,s)<.22f;
            bool near = Distance(point-new Vector2(s.ActorX,s.ActorY),s) < 2.55f;
            if (w.Strength > 0 && !w.Gone && (w.Appeared || moved) && (near || same))
            {
                if (!same || current.Gone)
                {
                    double interval = now-past.Start;
                    similar = past.Valid && interval > 2 && interval < 32 && Distance(point-past.Origin,s)<.52f;
                    predicted = similar && due > 0 && System.Math.Abs(due-now)<1.45;
                    current = new Passage { Origin=point, Point=point, Start=now };
                    tracking = true;
                    expecting = false;
                    due = surprisedUntil = 0;
                    Watch(0);
                    if (similar && !predicted && past.Repeated) current.Repeated = true;
                    if (!similar) surprise = .51f*w.Strength;
                }
                float intervalStep = Mathf.Max(.21f,(float)(now-current.Last));
                current.Last = now;
                current.Point = point;
                if (moved)
                {
                    Vector2 step = new Vector2(w.DX,w.DY);
                    Vector2 direction = new Vector2(step.x*s.Aspect,step.y).normalized;
                    float along = Vector2.Dot(direction,current.Direction);
                    bool changed = current.Travel>.19f && along<.45f;
                    if (similar && Vector2.Dot(direction,past.Direction)<.45f)
                    {
                        changed = true;
                        similar = false;
                    }
                    if (changed && !current.Turned)
                    {
                        current.Turned = true;
                        due = 0;
                        surprise = predicted ? 1 : .78f;
                        surprisedUntil = now+.96;
                        Watch(0);
                    }
                    current.Speed = Distance(step,s)/intervalStep;
                    current.Direction = direction;
                    current.Travel += Distance(step,s);
                    if (similar && current.Valid && !current.Confirmed && !current.Turned)
                    {
                        current.Confirmed = true;
                        current.Repeated = true;
                        if (predicted) relief = .47f;
                        else if (!past.Repeated) due = current.Start + (current.Start-past.Start);
                    }
                    // Extrapolate a single measured step. Never chase the cursor.
                    aim = point + step * (changed ? .3f : .82f);
                }
                else aim = point;
            }
            if (w.Gone && same) { current.Gone = true; current.Last=now; aim=point; }
            if (tracking)
            {
                bool startle = now < surprisedUntil;
                if (similar && past.Repeated && !predicted && !startle) return false;
                bool head = startle || !similar && current.Travel>.095f || predicted;
                if (similar && current.Seen && current.Travel>(predicted ? .98f : .62f) && !startle) return false;
                MakeRoom(ref p,s,now);
                Look(ref p,aim,startle ? "reconsider" : similar ? "recognize" : "follow-window",head);
                Watch(2);
                interest = Mathf.Max(interest,startle ? 1 : similar ? .44f : .78f);
                return true;
            }
            if (due <= 0 || now < due-.94) return false;
            if (now > due+.92)
            {
                if (expecting && seeing) doubt = .65f;
                due = 0;
                expecting = false;
                return false;
            }
            expecting = true;
            Watch(3);
            Look(ref p,past.Origin,"anticipate",true);
            interest = .86f;
            return true;
        }

        // Decide from projected approach in body heights, not window identity.
        // A near pass on a newly observed path can earn a tentative open hand.
        // Familiar paths cost no effort. Keep a goal stable across grid steps.
        void MakeRoom(ref M18Plan p, M18Input s, double now)
        {
            float h = Mathf.Max(.07f,s.Height);
            var offset = new Vector2((current.Point.x-s.ActorX)*s.Aspect,s.ActorY-current.Point.y)/h;
            var face = offset - Vector2.up*.28f;
            Vector2 speed = new Vector2(current.Direction.x,-current.Direction.y)*current.Speed;
            float closing = -Vector2.Dot(face.normalized,speed);
            if (current.Gone || current.Turned || now-current.Last>.92 || closing<0 || s.Sense.Strength>.02f)
            {
                current.Guard = default;
                return;
            }
            if (current.Guard.Reach==0 && !similar && current.Seen && !Handling &&
                !s.GoalPending && current.Travel>.32f && Mathf.Abs(s.Facing)<.5f && closing>.24f &&
                face.magnitude<1.10f && (face+speed*.75f).magnitude<.59f && Mathf.Abs(offset.x)>.17f)
            {
                int arm = offset.x>0 ? 1 : -1;
                float height = arm>0 ? s.LeftProgress : s.RightProgress;
                if (height<0 || height>.6f) return;
                float wide = Mathf.InverseLerp(.28f,1.08f,Mathf.Abs(offset.x));
                float high = Mathf.InverseLerp(-.18f,.42f,offset.y+speed.y*.35f);
                float cost = Mathf.Clamp01(s.Drives.RestDrive);
                current.Guard = new M18Plan
                {
                    Side=arm, Focus=M18Focus.Hand, Result="none",
                    Reach=.69f+.18f*wide-.10f*cost, Spread=.21f+.49f*wide,
                    Lift=-.22f+.85f*high, Depth=-.23f+.25f*wide, Bend=.17f+.28f*(1-wide),
                    Incline=.12f+.16f*(1-high), ProbeValue=closing
                };
            }
            if (current.Guard.Reach>0) p=current.Guard;
        }

        static void Look(ref M18Plan p, Vector2 point, string reason, bool follow)
        {
            p.Desktop=true;
            p.Look = M18Focus.Horizon;
            p.X = Mathf.Clamp01(point.x);
            p.Y = Mathf.Clamp01(point.y);
            p.Motive = reason;
            p.FollowWithHead = follow;
            p.HoldTravel = true;
        }

        struct Cuff
        {
            public float Previous, Drop, Peak, Residual, Familiar, SeenPeak;
            public double At;
            public void Read(float arm, double now)
            {
                if (!(arm >= 0 && arm <= 1)) { this=default; return; }
                float fall = Previous-arm;
                if (fall>.05f)
                {
                    if (now-At>.85) { Drop=0; Residual=0; }
                    Drop += fall;
                    At = now;
                }
                if (now-At<.85 && Drop>.18f)
                    Residual = Mathf.Max(Residual, Peak);
                else Residual = 0;
                Previous = arm;
                SeenPeak = Peak;
                Peak = 0;
                Familiar *= .998f;
            }
            public float Value => Residual * Mathf.Clamp01(Drop*1.9f) - Familiar;
        }

        Cuff left, right;
        int side;
        float origin, energy, travel, response;
        double noticed, issued, lifted;
        M18Plan offer;

        // Peak asymmetric motion through the last 4 Hz interval. A symmetric
        // settle, startup pose, or an unmoving hand is not an experiment.
        public void Cloth(float a, float b)
        {
            if (!(a>=0 && a<=1 && b>=0 && b<=1)) return;
            left.Peak = Mathf.Max(left.Peak,a-b);
            right.Peak = Mathf.Max(right.Peak,b-a);
        }

        void EndHand()
        {
            side = 0;
            issued = noticed = lifted = 0;
            origin = energy = travel = response = 0;
            offer = default;
            if (watching == 1) Watch(0);
        }

        void Hand(ref M18Plan p, M18Input s, double now, float reserve)
        {
            if (side==0)
            {
                float value = Mathf.Max(left.Value,right.Value);
                if (value < .078f || s.GoalPending || reserve < .48f ||
                    Mathf.Max(s.LeftProgress,s.RightProgress)>.24f) return;
                side = left.Value > right.Value ? 1 : -1;
                energy = side>0 ? left.Residual : right.Residual;
                noticed = now;
                Watch(1);
                surprise = Mathf.Clamp01(energy*2.9f);
            }
            ref Cuff lead = ref (side > 0 ? ref left : ref right);
            float height = side>0 ? s.LeftProgress : s.RightProgress;
            if (height < 0 || now-noticed>4.7 || now-noticed>1.45 && issued==0)
            {
                EndHand();
                return;
            }
            interest = Mathf.Clamp01(.57f+energy);
            if (issued==0)
            {
                p.Look=M18Focus.Hand;
                p.Motive="inspect-cuff";
                p.FollowWithHead=true;
                p.HoldTravel=true;
                p.Side=side;
                if (!seeing || s.GoalPending) return;
                // Curiosity alone never supplies evidence. Once familiar,
                // only a stronger or different response can earn another bid.
                float worth = Mathf.Clamp01((energy-lead.Familiar)*3.8f + .38f*s.Drives.Curiosity - .23f*s.Drives.RestDrive);
                lead.Familiar = Mathf.Max(lead.Familiar,energy+.045f);
                // There is partial transfer: after one sleeve has been tested,
                // the other needs a different enough swing to deserve effort.
                ref Cuff mate = ref (side>0 ? ref right : ref left);
                mate.Familiar = Mathf.Max(mate.Familiar,.62f*energy);
                if (worth<.32f) { EndHand(); return; }
                origin=height;
                issued=now;
                float room = (side>0 ? 1-s.ActorX : s.ActorX)*s.Aspect/Mathf.Max(.07f,s.Height);
                float open = Mathf.InverseLerp(.32f,.88f,room);
                float load = Mathf.Clamp01(lead.Drop*.74f + .32f*s.Drives.RestDrive);
                offer = new M18Plan
                {
                    Motive="try-cuff", Result="none", Side=side, Look=M18Focus.Hand, Focus=M18Focus.Hand,
                    FollowWithHead=true, HoldTravel=true, Reach=.40f+.32f*worth,
                    Lift=.04f+.47f*worth-.23f*load, Spread=.13f+.57f*open,
                    Bend=.21f+.36f*load, Depth=.12f+.52f*(1-open), Incline=.17f+.26f*worth,
                    ProbeValue=worth, Expectation=energy
                };
            }
            travel = Mathf.Max(travel,height-origin);
            if (travel>.14f && !s.GoalPending)
            {
                if (lifted==0) lifted=now;
                response=Mathf.Max(response,lead.SeenPeak);
                if (now-lifted>.43 && travel>.22f && response>=energy*.45f)
                {
                    relief = Mathf.Clamp01(.48f + response);
                    p.Result="cuff-followed";
                    p.Expectation=energy;
                    p.Surprise=response-energy;
                    // Matching evidence generalizes more than a guess. Both
                    // sleeves share the measured range, but the untested one
                    // can still surprise us if it moves considerably farther.
                    float learned = Mathf.Max(response,energy);
                    lead.Familiar = Mathf.Max(lead.Familiar,learned+.18f);
                    ref Cuff other = ref (side>0 ? ref right : ref left);
                    other.Familiar = Mathf.Max(other.Familiar,learned+.14f);
                    EndHand();
                    return;
                }
                if (now-lifted>.64 && offer.Revisions==0 && response<energy*.45f && reserve>.56f)
                {
                    offer.Spread=Mathf.Min(1,offer.Spread+.24f);
                    offer.Lift=Mathf.Min(.86f,offer.Lift+.28f);
                    offer.Reach=Mathf.Min(.83f,offer.Reach+.14f);
                    offer.Revisions=1;
                    offer.RevisionProgress=travel;
                    doubt=.54f;
                }
            }
            if (now-issued>2.8 || lifted>0 && now-lifted>1.54)
            {
                doubt=.55f;
                p.Result="cuff-inconclusive";
                EndHand();
                return;
            }
            p=offer;
            p.Revision=offer.Revisions==1 ? "widen" : null;
            p.Surprise=response-energy;
        }

        public void Propose(ref M18Plan p, M18Input s, double now, bool available,
            bool windows, LifeWindowPulse pulse, float reserve, float familiar = 0, bool orienting = false)
        {
            if (lastTick>0 && (now<=lastTick || now-lastTick>1)) Reset();
            lastTick=now;
            interest*=.70f;
            surprise*=.66f;
            relief*=.83f;
            doubt*=.79f;
            if (!s.Free || s.Revoked || s.Away || s.Sense.Flow || s.Sense.Call)
            {
                if (s.Revoked || s.Away) Reset();
                else Interrupt();
                return;
            }
            left.Read(s.LeftProgress,now);
            right.Read(s.RightProgress,now);
            if (!windows) ForgetWindows();
            // Don't let the cursor accompanying a drag erase the observed
            // trajectory. Explicit cue bids still take priority over this look.
            bool cursor = s.Sense.Strength>.02f;
            bool free = available && (orienting || !s.Walking && s.Stable) &&
                (p.Reach==0 || p.Motive=="compose") && p.Step==0 && p.Turn==0 &&
                (p.Look==M18Focus.None || p.Motive=="notice-sleeve");
            if (!free)
            {
                EndHand();
                var retained = tracking && current.Valid ? current : past;
                ForgetWindows();
                retained.Guard = default;
                if (windows && now-retained.Start<=35) past = retained;
                return;
            }
            if (cursor) due = 0;
            if (windows && (!cursor || tracking || pulse.Strength>0) && Follow(ref p,s,pulse,now))
            {
                EndHand();
                return;
            }
            if (watching>1) Watch(0);
            if (orienting || p.Reach>0 || cursor || side==0 && familiar>.20f) { EndHand(); return; }
            Hand(ref p,s,now,reserve);
        }
    }
}
#endif

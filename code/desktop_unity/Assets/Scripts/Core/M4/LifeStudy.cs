#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.Autonomy;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Goal selection on the same 4 Hz boundary as M18. No clocks for poses.
    // A question is a patch of reachable space she wants to examine. It is
    // deliberately not an observation: an empty palm has no velocity, hit or reward.
    public sealed class LifeStudy
    {
        const float Dt = .25f;
        readonly System.Random random;
        Vector3 question, unfinished;
        float quiet, appetite, patience, fatigue, busy, recall;
        float satisfaction, social, urgency, concentration, interruption, work;
        bool engaged, due, working, gathered, resumed, indicated;
        float held, waiting;
        float callLife, welcome, answered, interrupted, greeting;
        public float Interrupted => interrupted;
        public float Greeting => greeting;
        int freeHand;
        int lastSide;
        bool lastWide;
        bool gatheredArc, gatheredPoint;
        float distanceSinceFold, foldRest;
        float previousPlace;
        bool placeKnown;
        public bool FoldReady { get; private set; }

        public float Focus => concentration;
        public float Ease => satisfaction;
        public float Social => social;
        public float Weariness => fatigue;
        public float Urgency => urgency;
        public bool Active => engaged;
        public bool Pending => question.z > 0;
        public bool IsReturning => resumed && Pending;
        public bool HasMemory => recall > 0;
        public int Completed { get; private set; }
        public bool AllowDisplay { get; private set; }
        public bool WaitForUser { get; private set; }
        public Vector3 Intention => question;
        public bool Responding => callLife > 0;
        public bool WantsRoom => !working && !due && busy <= 0 && !engaged && quiet <= 0 &&
            appetite > .86f && !Pending;

        public LifeStudy(int seed)
        {
            random = new System.Random(seed ^ 0x18b7d);
            appetite = .84f + Next(.16f);
        }

        float Next(float range) => range * (float)random.NextDouble();
        static float Decay(float v, float duration) => Mathf.Max(0, v - Dt / duration);

        // Coarse proximity is used only for this observation. Never save a
        // cursor coordinate, title or the identity of an interrupted application.
        internal static float Near(M18Input s)
        {
            if (s.Away || s.Revoked || !s.Free || s.Sense.Strength <= .02f || !(s.Height > .01f)) return 0;
            float dx = ((1 - s.Sense.Cue) * .5f - s.ActorX) * s.Aspect;
            float dy = s.CueY - s.ActorY;
            return Mathf.InverseLerp(1.12f, .24f, new Vector2(dx,dy).magnitude / s.Height);
        }

        public void Pause(bool forget)
        {
            if (engaged) End(true);
            question = default;
            if (forget)
            {
                recall = callLife = distanceSinceFold = interrupted = greeting = 0;
                unfinished = default;
                gatheredArc = gatheredPoint = FoldReady = placeKnown = false;
            }
            busy = Mathf.Max(busy, 1);
            AllowDisplay = false;
        }

        // A real click/recall takes the control lease immediately. Only keep
        // the social significance during that lease. Holding a point on the
        // screen or releasing the mouse does not prolong her response.
        public void Call(bool occupied, float left, float right, int openSide, float investment = 0)
        {
            float load = Mathf.Max(Mathf.Max(0,left),Mathf.Max(0,right));
            // Interrupting an invested effort can leave a trace after the
            // hand has come down. Repeated calls are less welcome, too.
            greeting = 0;
            interrupted = Mathf.Max(engaged ? Mathf.Clamp01(.27f+.43f*work+.49f*load) : 0,
                Mathf.InverseLerp(.15f,.91f,interruption)*.76f);
            interrupted = Mathf.Max(interrupted, Mathf.Clamp01(investment));
            welcome = occupied || engaged || working || due || recall > 0 ? 0 :
                Mathf.Clamp01(1 - 1.3f*interruption - .65f*fatigue - .78f*load);
            freeHand = Mathf.Abs(left-right) <= .12f ? (openSide < 0 ? -1 : 1) : left < right ? 1 : -1;
            Pause(false);
            answered = 0;
            callLife = 4.4f;
            social = Mathf.Max(.38f,welcome);
            interruption = Mathf.Clamp01(interruption+.68f);
        }

        public bool Answer(ref M18Plan p, M18Input s)
        {
            if (!Responding || !s.Free || s.Revoked || s.Walking || !s.Stable ||
                s.Away || s.Sense.Call || due) return false;
            float lift = freeHand > 0 ? s.LeftProgress : s.RightProgress;
            bool receptive = welcome >= .49f && !working && !s.Sense.Flow && lift >= 0 && Mathf.Abs(s.Facing) < .62f;
            if (receptive && !s.GoalPending)
                greeting = Mathf.Max(greeting,welcome*Mathf.InverseLerp(.32f,.72f,lift));
            // Notice may end in a look alone. When unoccupied she can open
            // one hand towards the viewer, stopping on a real raised wrist.
            if (!receptive || lift > .56f && !s.GoalPending) answered += Dt;
            social = Mathf.Max(social, .32f + welcome*.60f);
            p = new M18Plan {
                Look = M18Focus.Viewer, FollowWithHead = true, HoldTravel = true,
                Focus = receptive ? M18Focus.Hand : M18Focus.None, Result = "none",
                Motive = receptive ? "welcome" : "listen",
                Side = receptive ? freeHand : 0,
                Reach = receptive ? .58f + .27f*welcome : 0,
                Lift = .16f + .39f*welcome, Spread = .07f + .31f*welcome,
                Depth = .39f * welcome, Incline = .23f * welcome
            };
            if (answered >= (receptive ? .8f : .52f)) callLife = 0;
            return true;
        }

        void End(bool interrupted)
        {
            bool finished = !interrupted && gathered && work >= .22f;
            FoldReady = false;
            if (finished)
            {
                ++Completed;
                if (AllowDisplay)
                {
                    gatheredPoint |= Mathf.Abs(question.x) > .19f;
                    gatheredArc |= Mathf.Abs(question.x) <= .19f;
                    // The first discovery is special. Later an arc alone
                    // or retracing the very same place is not enough.
                    FoldReady = Completed == 1 || (gatheredPoint && gatheredArc && foldRest <= 0 &&
                        (distanceSinceFold > .55f || resumed || work > .95f));
                    if (FoldReady)
                    {
                        gatheredArc = gatheredPoint = false;
                        distanceSinceFold = 0;
                        foldRest = 82 + Mathf.Min(6,Completed)*16 + fatigue*57;
                    }
                }
                satisfaction = Mathf.Clamp01(.58f + work * .37f);
                recall = 0;
                unfinished = default;
            }
            else if (interrupted && !resumed && patience > 0 && work < .82f)
            {
                // Remember the unanswered question, never the old hand pose.
                unfinished = question;
                recall = 1;
            }
            else recall = 0;
            lastSide = question.x >= 0 ? 1 : -1;
            lastWide = Mathf.Abs(question.x) > .19f;
            fatigue = Mathf.Clamp01(fatigue + (finished ? .23f : .12f));
            appetite = recall > 0 ? .72f : finished ? .12f : .3f;
            quiet = recall > 0 ? 1.6f + Next(1.5f) :
                (finished ? 4.8f : 7.2f) + fatigue * 9 + Next(4);
            engaged = gathered = resumed = false;
            question = default;
            work = 0;
        }

        Vector3 Choose(M18Input s, float leftRoom, float rightRoom)
        {
            bool left = leftRoom >= .34f, right = rightRoom >= .34f;
            resumed = recall > 0 && unfinished.z > 0 && (unfinished.x > 0 ? left : right);
            if (resumed) return unfinished;
            float spacing = Mathf.Clamp((leftRoom - rightRoom) * .22f, -.19f, .19f);
            float cost = (s.LeftProgress - s.RightProgress) * .54f;
            int side = !right ? 1 : !left ? -1 :
                (Next(1) + spacing - cost - .21f * lastSide > .5f ? 1 : -1);
            // A broad unoccupied space invites a high outward reading. After
            // a success the opposite scale is more useful than repeating it.
            bool wide = Next(1) < (lastSide == 0 ? .79f : lastWide ? .15f : .95f) - fatigue*.13f;
            if (wide && (side > 0 ? leftRoom : rightRoom) < .54f)
            {
                if ((side < 0 ? leftRoom : rightRoom) > .54f) side = -side;
                else wide = false;
            }
            float radius = wide ? .225f + Next(.074f) : .029f + Next(.099f);
            float y = wide ? .035f + Next(.14f) : -.136f + Next(.12f);
            return new Vector3(side * radius, y - .071f * fatigue,
                .19f + Next(.09f) + .03f * Mathf.Clamp01(s.Drives.Curiosity));
        }

        public void Prepare(ref M18Input s, bool luminous, bool reminder, float progress, bool panel,
            float leftRoom, float rightRoom, float reserve, bool allowStudy = true)
        {
            s.Inquiry = default;
            FoldReady = false;
            foldRest = Mathf.Max(0,foldRest-Dt);
            if (s.Revoked || !s.Free) placeKnown = false;
            else if (s.Height > .01f && s.Aspect > .1f)
            {
                if (placeKnown && s.Walking)
                    distanceSinceFold += Mathf.Min(.12f,Mathf.Abs(s.ActorX-previousPlace)*s.Aspect/s.Height);
                previousPlace = s.ActorX;
                placeKnown = true;
            }
            callLife = Mathf.Max(0,callLife-Dt);
            if (s.Revoked || panel || reminder || s.Away) interrupted = greeting = callLife = 0;
            if (s.Sense.Flow) welcome = 0;
            greeting = Decay(greeting,1.65f);
            if (callLife<=0 || answered>.01f) interrupted = Decay(interrupted,2.55f);
            satisfaction = Decay(satisfaction, 3.8f);
            social = Decay(social, 1.75f);
            urgency = Decay(urgency, 4.5f);
            concentration = Decay(concentration, 1.6f);
            interruption = Decay(interruption, 7);
            recall = Decay(recall, 40);
            quiet = Mathf.Max(quiet - Dt, 0);
            busy = Mathf.Max(0, busy - Dt);
            float near = Near(s);
            bool direct = panel || s.Sense.Call || s.Activity == CompanionActivity.EngageUser;
            bool blocked = !s.Free || s.Cancel || s.Revoked || s.Sense.Flow;
            bool freshDue = reminder && !due;
            due = reminder;
            if (freshDue)
            {
                urgency = 1;
                busy = 2;
                indicated = false;
                held = waiting = 0;
            }
            if (working && progress < 0 && !reminder) satisfaction = Mathf.Max(satisfaction,.54f);
            working = progress >= 0 && !reminder;
            float seen = direct ? 1 : near * Mathf.Clamp01(.35f + s.Sense.Strength);
            if (!s.Revoked && seen > .06f)
                social = Mathf.Max(social, seen * (1 - .66f*interruption));
            if (seen > .26f) interruption = Mathf.Min(1, interruption + .13f);
            bool request = direct || (near > .54f && s.Sense.Strength > .21f);
            bool occupied = blocked || request || reminder || working || Responding || !allowStudy;
            WaitForUser = reminder || panel;
            if (occupied) busy = Mathf.Max(busy, s.Sense.Flow || working ? 3 : 1);
            if (occupied || s.Walking || !s.Stable)
            {
                Pause(s.Revoked);
                if (!allowStudy)
                {
                    recall = 0;
                    unfinished = default;
                    appetite = Mathf.Min(appetite,.7f);
                }
                return;
            }
            // A distant movement should not wipe out her own unfinished activity.
            // The host sees the original sense for safety, movement and privacy.
            if (engaged && s.Sense.Strength > .02f && !request)
                s.Sense = new M14Sense(false,0,0);
            if (!engaged)
            {
                float rest = Mathf.Clamp01(s.Drives.RestDrive);
                float curiosity = Mathf.Clamp01(s.Drives.Curiosity);
                fatigue = Mathf.MoveTowards(fatigue, rest * .56f, Dt * .018f);
                float rate = (.050f + .049f * curiosity) * (1 - fatigue * .70f);
                if (Completed > 0)
                    rate /= 1 + Mathf.Min(8, Completed) * .75f + .76f * rest;
                appetite = Mathf.Min(1, appetite + Dt * rate);
                if (Pending)
                {
                    patience -= Dt;
                    if (patience < 0) { question = default; quiet = 2; }
                }
                if (!Pending && quiet <= 0 && busy <= 0 && s.Sense.Strength <= .02f &&
                    s.LeftProgress >= 0 && s.RightProgress >= 0 && Mathf.Abs(s.Facing) < .57f &&
                    reserve > .53f && Mathf.Max(leftRoom,rightRoom) > .38f &&
                    appetite >= (recall > 0 ? .74f : .92f) &&
                    s.Activity != CompanionActivity.Relocate)
                {
                    question = Choose(s,leftRoom,rightRoom);
                    patience = 5;
                }
            }
            if (Pending)
            {
                s.Inquiry = question;
                AllowDisplay = luminous;
            }
        }

        // A real reminder can be presented once, towards its actual visible edge.
        // The strength, orientation and release all depend on feedback. We do
        // not keep waving at someone who has already seen the reminder.
        public bool Indicate(ref M18Plan p, Vector2 edge, float facing, bool stable,
            bool panel, float left, float right, bool pending)
        {
            if (!due || indicated || !stable || urgency <= .18f) return false;
            if (panel) { indicated = true; return false; }
            if (Mathf.Abs(facing) > 50)
            {
                p.Turn = -Mathf.Sign(facing) * Mathf.Clamp(Mathf.Abs(facing)-19,30,72);
                return false;
            }
            if (!(Mathf.Abs(edge.x) > .12f && Mathf.Abs(edge.x) < .84f && Mathf.Abs(edge.y) < .48f))
                return false;
            int side = edge.x > 0 ? 1 : -1;
            float raised = side > 0 ? left : right;
            if (raised < 0 || raised > 1) return false;
            waiting += Dt;
            if (raised > .55f && !pending) held += Dt;
            if (held >= 1.2f || waiting > 3)
            {
                indicated = true;
                return false;
            }
            float distance = Mathf.InverseLerp(.18f,.55f,Mathf.Abs(edge.x));
            p = new M18Plan {
                Motive = "remind", Result = "none", Side = side, Focus = M18Focus.Hand,
                Look = held > .27f ? M18Focus.Viewer : M18Focus.Panel,
                Reach = .76f + distance*.15f,
                Spread = .37f + distance*.4f,
                Lift = Mathf.Clamp(.23f - edge.y*2.3f,-.43f,.65f),
                Depth = -.18f - .24f * distance, Incline = .16f + .1f * distance,
                HoldTravel = true, FollowWithHead = true
            };
            return true;
        }

        public void Observe(M18Plan p, bool reading, float lift, float accord, float certainty)
        {
            if (p.Reach > 0 && p.Focus != M18Focus.Cue && p.Look != M18Focus.Horizon)
                concentration = Mathf.Max(concentration, .4f + .5f * Mathf.Clamp01(lift));
            if (p.Focus == M18Focus.Cue) social = Mathf.Max(social, .5f * (1 - interruption));
            if (reading && Pending)
            {
                engaged = true;
                bool present = AllowDisplay ? accord > .26f || certainty > .10f : lift > .48f;
                gathered |= present;
                // Credit accumulated only from a presented palm, or from a real
                // high lift in a character pack that has no light effect.
                if (present) work += Dt * Mathf.Clamp01(AllowDisplay ? Mathf.Max(accord,certainty) : lift);
                fatigue = Mathf.Clamp01(fatigue + Dt * .024f * Mathf.Max(0,lift));
            }
            else if (engaged) End(p.Motive != "release");
            if (!engaged) AllowDisplay = false;
        }
    }
}
#endif

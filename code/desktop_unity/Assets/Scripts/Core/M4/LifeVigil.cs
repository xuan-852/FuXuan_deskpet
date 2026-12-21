#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.Autonomy;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Standing still takes effort. In a long, uneventful watch, one hand
    // can carry the other. Sleepiness can only change the face if both
    // wrists really arrived and the fingers are near her own cheek.
    public sealed class LifeVigil
    {
        const float Dt=.25f;
        readonly float patience, preference;
        int lead, visits;
        float ease, avoid, bearing, fatigue, wear, carried, attempt, load;
        float stillness, eyes, revised, height, narrow, pressure, shifting;
        bool settled, sleeping;
        public LifeVigil(int seed)
        {
            var rng = new System.Random(seed ^ 0xa8f01);
            preference = (float)rng.NextDouble();
            patience = .79f + .21f*(float)rng.NextDouble();
        }
        public bool Active => lead!=0;
        public int Side => lead;
        public float Ease => ease;
        public float Closing => eyes;
        public bool Settled => Active && settled;
        public int Rests { get; private set; }

        public void Leave(bool clear)
        {
            if (Active)
            {
                // A failed attempt is still familiar. A busy desk should
                // never cause a loop of starting and aborting the same offer.
                avoid = (carried > 2 ? 103f : 49f) + Mathf.Min(6,visits) * 29;
                if (!clear && carried>2)
                {
                    ease = Mathf.Clamp01(.17f + eyes*.42f + carried*.013f);
                    ++Rests;
                }
            }
            lead = 0;
            settled = sleeping = false;
            carried = load = attempt = eyes = stillness = revised = shifting = 0;
            if (clear) pressure = fatigue = ease = 0;
        }

        public void Sense(M18Input s, bool permitted, float progress, float alert, float bias,
            float leftRoom, float rightRoom)
        {
            avoid = Mathf.Max(0,avoid-Dt);
            ease = Mathf.MoveTowards(ease,0,Dt*.25f);
            bool quiet = s.Sense.Strength <= .02f || s.Sense.Flow;
            bool sharing = progress > .02f && progress < .94f;
            // An already chosen transfer of weight can briefly exceed the
            // idle threshold. A new offer always requires a quiet pelvis.
            // No tolerance for walking or another owner.
            shifting = s.Stable ? 0 : shifting+Dt;
            float upper = lead>0 ? s.LeftProgress : s.RightProgress;
            // The feedback flag trails deceleration by .28 s. Let an
            // observed high hand finish settling for that last sense tick
            // only when the hip is already quiet again.
            bool settling = shifting<=.75f && s.Speed<.105f && upper>.72f;
            bool stable = s.Stable || (Active && s.Speed>=0 && s.Speed<.15f && (shifting<=.50f || settling));
            bool observant = s.Free && !s.Revoked && !s.Cancel && !s.Walking && stable &&
                !s.Sense.Call && s.Activity!=CompanionActivity.EngageUser &&
                s.Activity!=CompanionActivity.Relocate && Mathf.Abs(s.Facing)<.62f &&
                s.LeftProgress>=0 && s.RightProgress>=0 && s.Height>.01f && s.Aspect>.1f;
            float rest = Mathf.Clamp01(s.Drives.RestDrive);
            // A distant pointer mustn't keep waking her up. A close one,
            // user control or privacy veto immediately returns both hands.
            bool calm = quiet || alert<.12f;
            pressure = Mathf.MoveTowards(pressure,s.Sense.Flow && !s.Revoked ? 1 : 0,
                Dt * (s.Sense.Flow ? .38f : .084f));
            if (!permitted || !observant || !calm || progress>=0 && !sharing)
            {
                Leave(s.Revoked || !s.Free);
                return;
            }
            if (!Active)
            {
                if (avoid>0 || s.GoalPending) return;
                float effort = Mathf.Max(s.LeftProgress,s.RightProgress);
                if (effort>.71f) { stillness = 0; return; }
                // Shared concentration and a long pause make it natural
                // to stay in one place. Ordinary work takes precedence.
                // Long solitary rests can become a reverie too. In the
                // absence of typing, let a high resting drive and the load
                // borne by both hands matter more than the passing seconds.
                float restNeed = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.31f,.74f,rest));
                float both = Mathf.InverseLerp(.15f,.38f,Mathf.Min(s.LeftProgress,s.RightProgress));
                float alone = .009f + restNeed*(.026f + .018f*both);
                float rate = sharing ? .059f : Mathf.Lerp(alone,visits==0 ? .115f : .024f,pressure);
                stillness += Dt * rate * (.72f + rest);
                if (stillness<patience || Mathf.Max(leftRoom,rightRoom)<.44f) return;
                float which = Mathf.Abs(bias)>.009f ? bias : s.Facing*.04f + (preference-.5f)*.056f;
                lead = leftRoom<.40f ? -1 : rightRoom<.40f ? 1 : which>0 ? 1 : -1;
                ++visits;
                wear = Mathf.Clamp01(.43f + rest*.56f + (1-patience)*.45f);
                height = .084f;
                narrow = -.485f;
                bearing = Mathf.Clamp(.26f*lead + s.Facing*.5f,-.42f,.42f);
            }
            attempt += Dt;
            if ((lead>0 ? leftRoom : rightRoom) < .36f) { Leave(false); return; }
            float high = lead>0 ? s.LeftProgress : s.RightProgress;
            float low = lead>0 ? s.RightProgress : s.LeftProgress;
            load = Mathf.InverseLerp(.61f,.82f,high)*Mathf.InverseLerp(.19f,.38f,low);
            if (!s.GoalPending)
            {
                carried += load*Dt;
                bool canRest = settled && quiet && load>.55f;
                fatigue = Mathf.Clamp01(fatigue + (canRest && !sleeping
                    ? .025f + rest*.089f : -.094f)*Dt);
                sleeping = canRest && (sleeping ? fatigue>.21f : fatigue>.87f);
            }
            // Let the eyelids close fully before allowing recovery. Looking
            // up and opening the eyes is faster than the onset of drowsiness.
            float want = sleeping ? 1 : settled && load>.55f && quiet ? .55f*Mathf.InverseLerp(.45f,.88f,fatigue) : 0;
            eyes = Mathf.MoveTowards(eyes,want, Dt*(want<eyes ? 1.9f : .52f));
            float limit = sharing ? 19 + wear*16 : 10 + wear*11;
            if (attempt>4.2f && carried<.61f || carried > limit || attempt > limit+5)
            {
                if (carried>limit) fatigue *= .22f;
                Leave(false);
            }
        }

        public void Observe(Vector2 cheekDelta, bool pending)
        {
            if (!Active || load<.32f) { settled=false; return; }
            if (pending || attempt<1.22f) return;
            float distance = cheekDelta.magnitude;
            settled = distance<.084f;
            if (revised>0 || !(distance<.163f)) return;
            revised = 1;
            // One body-space request with the observed projection error.
            // No accumulating per-frame servo or manufactured contact.
            if (Mathf.Abs(cheekDelta.y)>.030f)
                height=Mathf.Clamp(height+cheekDelta.y*4.7f,.084f,.235f);
            if (Mathf.Abs(cheekDelta.x)>.033f)
                narrow=Mathf.Clamp(narrow-lead*cheekDelta.x*4.6f,-.65f,-.35f);
        }

        public void Offer(ref M18Plan p, M18Input s)
        {
            if (!Active) return;
            p = new M18Plan {
                Motive="ponder", Result="none", Focus=M18Focus.Hand, Side=lead,
                Look=M18Focus.Horizon, FollowWithHead=true,
                X=Mathf.Clamp01(s.ActorX+bearing*s.Height/s.Aspect),
                Y=Mathf.Clamp01(s.ActorY + (-.17f+eyes*.42f+.05f*wear)*s.Height),
                Reach=.96f, Pair=.98f, Brace=1f, Spread=narrow, Lift=height,
                Depth=-.94f, Offset=0, Incline=.34f+.4f*wear,
                Bend=.33f+.19f*wear, HoldTravel=true
            };
        }
    }
}
#endif

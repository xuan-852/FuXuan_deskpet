#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // The visible fold is a local consequence of useful work. It has no
    // independent spawn timer, input hook, physical authority or world sensor.
    public sealed class LifeWing
    {
        // Bind once in the skull's local frame. Looking at a profile
        // collapses the projected pupil line and must never invert "up".
        public struct Mount
        {
            Vector3 point, vertical, lateral;
            public bool Bound { get; private set; }

            public bool Bind(Vector3 left, Vector3 right, Vector3 head, Quaternion rotation, int side)
            {
                if (Mathf.Abs(side)!=1 || !((left-right).sqrMagnitude>.0001f)) return false;
                Vector3 axis=(left-right).normalized;
                if (axis.x<.35f) return false;
                Vector3 up = Vector3.ProjectOnPlane(Vector3.up,axis).normalized;
                Vector3 front = Vector3.Cross(up,axis);
                Vector3 temple = (left+right)*.5f + axis*(side*.118f) + up*.107f - front*.082f;
                var inverse = Quaternion.Inverse(rotation);
                lateral = inverse * (axis*side);
                vertical = inverse * up;
                point = inverse * (temple-head);
                Bound = true;
                return true;
            }

            public Vector3 Project(Vector3 head, Quaternion rotation, int side, out float angle, out float visibility)
            {
                Vector3 up = rotation * vertical;
                Vector3 localSide = rotation * lateral;
                float face = Mathf.Max(0,localSide.x*side);
                // Keep the setting just above the hair, and let the far
                // temple disappear behind the head rather than over the face.
                visibility = 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.32f,.73f,localSide.z));
                angle = Mathf.Clamp(Mathf.Atan2(-up.x,up.y)-.48f*side,-1.3f,1.3f);
                return head + rotation*point + Vector3.back*(.036f+.082f*face);
            }
        }

        public Vector3 Point { get; private set; }
        public Vector3 Velocity { get; private set; }
        public float Wing { get; private set; }
        public float Opacity { get; private set; }
        public float Bank { get; private set; }
        public bool Flying { get; private set; }
        public bool Pinned { get; private set; }
        public float Fold { get; private set; }
        bool climbing;
        float flutter, tilt;
        bool retiring;
        Vector3? pin;
        Vector3 departure;
        float ascent;
        public bool Settled => land > .4f;
        public bool Seen => Flying && Opacity > .35f && (receiving || age < 3 && !Settled);
        public bool Receiving => Flying && receiving;
        public bool Recognized => Receiving && touched;
        public float Recognition => Receiving ? Mathf.InverseLerp(.04f,.59f,contact) : 0;
        bool receiving, touched, refused, hasFinger;
        float contact, held, lift, spread;
        Vector3 finger;
        public int Side { get; private set; }
        public bool High { get; private set; }
        public int Count { get; private set; }
        float age, land, phase, life, beat;
        Vector3 start;
        const int Samples = 19;
        readonly Vector3[] history = new Vector3[Samples];
        int top;
        public int SamplesUsed { get; private set; }
        public Vector3 Trace(int i) => history[(top-i+Samples)%Samples];

        public void Clear()
        {
            Flying = receiving = hasFinger = touched = Pinned = climbing = false;
            pin = null;
            flutter = Fold = ascent = 0;
            retiring = false;
            contact = held = Opacity = 0;
            SamplesUsed = 0;
        }

        public bool Release(Vector3 origin, Vector3 head, int side, bool high)
        {
            if (Flying || Pinned || Mathf.Abs(side)!=1 || !((origin-head).sqrMagnitude < 1.35f)) return false;
            start = Point = origin;
            refused = receiving = touched = hasFinger = false;
            contact = held = 0;
            Side = side;
            High = high;
            Velocity = new Vector3(.38f * side,.26f,-.03f);
            land = phase = Wing = Bank = age = Opacity = beat = 0;
            life = high ? 4.9f : 4.15f;
            top = 0;
            history[0] = origin;
            SamplesUsed = 1;
            Count++;
            Flying = true;
            return true;
        }

        // The outgoing hand can stay open for a small moving target. The
        // choice is available only while the arm is already in the air.
        // The paper still has to meet real fingertips on the next frames.
        public bool Offer(ref M18Plan p, M18Input s, bool room, float effort)
        {
            if (!Flying || refused) return false;
            float hand = Side>0 ? s.LeftProgress : s.RightProgress;
            if (!room || !s.Free || s.Revoked || s.Walking || s.Cancel || s.Sense.Call ||
                s.Sense.Flow || s.Sense.Strength>.02f || hand<0 || Mathf.Abs(s.Facing)>.69f ||
                (age>1.28f && hand<.39f))
            {
                refused = true;
                receiving = false;
                return false;
            }
            if (!receiving)
            {
                if (age>.35f || hand<.34f || !s.Stable || effort<.36f || !High && hand<.66f)
                    return false;
                receiving = true;
                life = Mathf.Max(life,5.8f);
                lift = Mathf.Clamp(.28f+(Point.y-start.y)*.8f + .15f*hand,.13f,.62f);
                spread = Mathf.Clamp(.51f + Mathf.Abs(Point.x)*.64f - Side*s.Facing*.62f,.21f,.84f);
            }
            p = new M18Plan {
                Motive = touched ? "cradle" : "invite", Result = "none", Focus=M18Focus.Hand,
                Look=M18Focus.Wing, FollowWithHead=true, Side=Side, Reach=.85f,
                Lift=lift, Spread=spread, Depth=-.53f, Bend=.16f, Incline=.32f,
                HoldTravel=true
            };
            return true;
        }

        public void Advance(float dt, Vector3 head, Vector3 cuff, float shift, float room, bool interrupted,
            M21Hand hand = default, Vector3? ornament = null, float roll = 0, bool retirePin = false)
        {
            if (!Flying && !Pinned) return;
            pin = (ornament.HasValue && (ornament.Value-head).sqrMagnitude < .18f &&
                Mathf.Abs(ornament.Value.x)<room-.056f && Mathf.Abs(roll)<1.57f) ? ornament : null;
            tilt = roll;
            if (Pinned)
            {
                // A worn fold follows the measured accessory. No attention
                // lease, paper trail, wandering light or further hand target.
                if (!pin.HasValue || !(dt>0 && dt<.23f)) { Clear(); return; }
                retiring |= retirePin;
                if (retiring) Opacity = Mathf.MoveTowards(Opacity,0,dt*2.25f);
                if (Opacity<=0) { Clear(); return; }
                Point = pin.Value;
                Bank = tilt;
                Wing = .23f + .71f*flutter*flutter*(.5f-.5f*Mathf.Cos(flutter*Mathf.PI*6));
                flutter = Mathf.Max(0,flutter-dt*1.12f);
                return;
            }
            if (!(dt > 0 && dt < .23f) || !(room > .27f) ||
                !(Mathf.Abs(shift) < .12f) || !((Point - head).sqrMagnitude < 2.8f))
            {
                Clear();
                return;
            }
            Vector3 translation = Vector3.right * shift;
            Point += translation;
            start += translation;
            departure += translation;
            for (int i=0;i<SamplesUsed;++i) history[(top-i+Samples)%Samples] += translation;
            if (interrupted)
            {
                life = Mathf.Min(life, age + .43f);
                climbing = false;
                receiving = false;
                refused = true;
            }
            Vector3 tip = hand.Index;
            hasFinger = receiving && hand.Active && (tip.x-head.x)*Side > .171f &&
                Mathf.Abs(tip.x)<room-.108f && tip.y-head.y > -.39f && tip.y-head.y < .10f;
            if (hasFinger) finger = tip + new Vector3(Side*.016f,.057f,-.041f);
            if (receiving && !hasFinger && age>1.9f)
            {
                receiving = false;
                refused = true;
                if (touched) life = Mathf.Min(life,age+.44f);
            }
            int steps = Mathf.CeilToInt(dt * 90);
            for (int i=0; i<steps && Flying; ++i) Step(dt / steps, head, cuff, room);
        }

        public void Stir()
        {
            if (Pinned && flutter<=0 && !retiring) flutter=1;
        }

        void Step(float dt, Vector3 head, Vector3 cuff, float room)
        {
            age += dt;
            if (age >= life) { Clear(); return; }
            float calm = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.03f,.44f,land));
            // Lift weakens as the wings settle near the headdress or silk.
            float cruise = Mathf.InverseLerp(.03f,.65f,Velocity.magnitude);
            float hz = Mathf.Lerp(2.75f + 1.23f * cruise, .68f, calm);
            phase = Mathf.Repeat(phase + dt * hz * Mathf.PI * 2,Mathf.PI*2);
            float flap = .5f + .5f * Mathf.Sin(phase);
            Wing = Mathf.Lerp(.10f,1.28f,flap) * (1 - .57f*calm);
            float extent = Mathf.Max(.12f, Mathf.Min(.52f,room-.15f));
            Vector3 crown = head + new Vector3(Side*.132f,.145f,-.12f);
            Vector3 sleeve = cuff + new Vector3(Side*.066f,.025f,-.112f);
            Vector3 landing = hasFinger ? finger : High ? crown : sleeve;
            // Favor open air on the way to a moving landmark. The relative
            // altitude and starting hand change both the length and the turn.
            float open = Mathf.SmoothStep(1,0,Mathf.InverseLerp(.38f,1.73f,age));
            float drift = Mathf.Sin(3.05f*age + .4f*Count);
            Vector3 breeze = new Vector3(Side * .055f * drift,.075f*Mathf.Cos(4*age),0);
            Vector3 approach = new Vector3(head.x + Side * extent,
                Mathf.Min(head.y + .084f, Mathf.Max(head.y-.24f,start.y+.19f)), head.z-.22f);
            Vector3 target = Vector3.Lerp(landing,approach,open) + breeze * open;
            target.x = Mathf.Clamp(target.x,-extent,extent);
            float face = Mathf.InverseLerp(.24f,.103f,
                Vector2.Distance((Vector2)Point,(Vector2)head + Vector2.up*.05f));
            target.x += Side * .073f * face * (1-calm);
            if (climbing)
            {
                if (!pin.HasValue) { Clear(); return; }
                landing = pin.Value;
                ascent += dt;
                // Rise on the hand's side before approaching the temple.
                // Preserve the velocity and room of the actual departure.
                float u = Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.68f,ascent));
                float crest = 4*u*(1-u);
                target = Vector3.Lerp(departure,landing,u) + new Vector3(
                    Side*.058f*crest, (.11f + Mathf.Abs(landing.y-departure.y)*.28f)*crest, -.04f*crest);
                target.x = Mathf.Clamp(target.x,-room+.093f,room-.093f);
                Fold = Mathf.Max(Fold,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.11f,1.03f,ascent)));
            }
            Vector3 force = climbing ? (target-Point)*82 - Velocity*15 :
                (target-Point) * Mathf.Lerp(11,28,1-open) - Velocity*Mathf.Lerp(4,9,1-open);
            force.y += (.65f - flap*1.3f) * (1-calm) * (1-Fold);
            Velocity = Vector3.ClampMagnitude(Velocity + dt*force,.76f);
            Point += Velocity*dt;
            if ((Point - landing).sqrMagnitude < .0048f && Velocity.sqrMagnitude < .0625f)
                land += dt;
            else land = Mathf.Max(0,land - dt);
            if (hasFinger)
            {
                // A lift alone never counts as landing. Losing the finger
                // takes away the smile and ends the offer.
                bool perched = (Point-finger).sqrMagnitude < .0037f && Velocity.sqrMagnitude < .066f;
                contact = Mathf.MoveTowards(contact,perched ? 1 : 0,dt*(perched ? 1 : 2.3f));
                if (perched) held += dt;
                if (contact>.35f) touched = true;
                if (perched && touched && held>1.04f && pin.HasValue && life-age>.63f)
                {
                    receiving = hasFinger = false;
                    climbing = refused = true;
                    departure = Point;
                    life = age+2.1f;
                    land = 0;
                }
                else if (held>1.36f) life = Mathf.Min(life,age+.73f);
            }
            else if (climbing && Fold>.99f && (Point-landing).sqrMagnitude<.00022f &&
                Velocity.sqrMagnitude<.017f && life-age>.61f)
            {
                Flying = climbing = false;
                Pinned = true;
                Fold = Opacity = 1;
                Point = landing;
                Wing = .23f;
                Bank = tilt;
                Velocity = Vector3.zero;
                SamplesUsed = 0;
                return;
            }
            else if (!climbing && land > .59f) life = Mathf.Min(life,age+.85f);
            Bank = Mathf.Lerp(Bank,Mathf.Clamp(-Velocity.x*1.75f,-.81f,.81f)+.13f*Side,1-Mathf.Exp(-dt*7));
            if (climbing)
            {
                Wing = Mathf.Lerp(Wing,.23f,Fold);
                Bank = Mathf.Lerp(Bank,tilt,Fold);
            }
            beat += dt;
            if (beat >= .034f)
            {
                beat -= .034f;
                top = (top+1)%Samples;
                history[top] = Point;
                SamplesUsed = Mathf.Min(Samples, SamplesUsed+1);
            }
            float margin = room-Mathf.Abs(Point.x);
            Opacity = Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.38f,age)) *
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.63f,life-age)) *
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(.05f,.14f,margin));
        }
    }
}
#endif

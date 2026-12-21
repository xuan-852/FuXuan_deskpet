#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using FuXuanPet.Core.M2;

namespace FuXuanPet.Core.M4
{
    // A point on the plane behind the character. Stores no window handles,
    // application identities, titles, pixels or user input. Memory is local
    // to this activity and is dropped when its source loses permission.
    public sealed class DesktopAttention
    {
        public struct Sample
        {
            public Vector2 Position, Size;
            public float Change;
            public bool Visible, Fresh, Visual;
        }

        Sample target;
        GazeDwell dwell;
        Vector2 familiar;
        float evidence, effort, response, familiarity, oldFacing, submitted;
        double last, changed, accepted, acquired;
        bool present, turned, seen, engaged, returning, visual;
        int side;
        float stepInterval, approach, travelled;
        public Vector2 AimPoint { get; private set; }
        public float Approach => approach;
        public float Travelled => travelled;

        public bool Engaged => engaged;
        bool settlingBack;
        public bool OwnsTurn => turned || settlingBack;
        public bool CanSupport(float yaw) => turned && !returning &&
            Mathf.Abs(Mathf.DeltaAngle(yaw,submitted))<21;
        public bool Seen => seen;
        double alignedAt;
        public bool Aligned(double now) => present && engaged && seen && now>=alignedAt && now-alignedAt<.32;
        public bool FollowHead => turned || seen || evidence>.14f+.34f*familiarity;
        public float Glance => turned || seen ? 1 : Mathf.Lerp(.46f,1,Mathf.Clamp01(evidence*2.2f));
        public bool Visual => visual;
        public bool NeedsNeutral { get; private set; }
        public void YieldFacing() => NeedsNeutral=false;
        public bool HasPoint => present;
        public Vector2 Point => target.Position;
        public Vector2 Size => target.Size;
        public float Focus => Mathf.Clamp01(response);
        public float Doubt { get; private set; }
        public float Relief { get; private set; }
        public float? RequestedFacing { get; private set; }
        public bool Returning => returning;

        public void Clear()
        {
            alignedAt=double.NegativeInfinity;
            NeedsNeutral|=turned;
            settlingBack=false;
            visual=false;
            target=default;
            familiar=default;
            dwell=default;
            evidence=effort=response=familiarity=oldFacing=submitted=0;
            last=changed=accepted=acquired=0;
            side=0;
            AimPoint=default;
            stepInterval=approach=travelled=0;
            present=turned=seen=engaged=returning=false;
            Relief=Doubt=0;
            RequestedFacing=null;
        }

        // Measured head and eyes, not just a saturated aim request. The rig
        // is allowed to look at a point inside the rectangle, not through it.
        public void Witness(double now, float remaining, Vector2 aim, Vector2 eyes, Vector2 head, bool follows)
        {
            if (!present || !engaged) return;
            if (!(Mathf.Abs(remaining)<=32f)) { alignedAt=double.NegativeInfinity; dwell=default; return; }
            dwell.Commit(now,aim,eyes,head,follows);
            if (!dwell.TryConsume(now)) return;
            alignedAt=now;
            dwell=default;
            if (seen) return;
            seen=true;
            acquired=now;
            effort=0;
            familiar=target.Position;
            familiarity=Mathf.Clamp01(familiarity+.67f);
            Relief=.63f;
        }

        public static float Bearing(float dx, float depth, float reference)
        {
            float angle=Mathf.Atan2(-dx,-Mathf.Max(.10f,depth))*Mathf.Rad2Deg;
            if (Mathf.Abs(dx)<.035f) angle=reference<0 ? -178 : 178;
            return angle;
        }

        public void Committed(float measured, float command, double now, float? priorHeading=null)
        {
            NeedsNeutral=false;
            if (returning)
            {
                turned=returning=false;
                settlingBack=true;
                evidence=0;
            }
            else
            {
                if (!turned)
                {
                    // A comfortable stance may settle a few degrees short.
                    // Never feed its bias back into every subsequent return.
                    float original=priorHeading.HasValue && Mathf.Abs(Mathf.DeltaAngle(measured,priorHeading.Value))<20 ?
                        priorHeading.Value : measured;
                    oldFacing=Mathf.Clamp(original,-70,70);
                }
                turned=true;
                side=command<0 ? -1 : 1;
            }
            submitted=command;
            accepted=now;
            RequestedFacing=null;
        }

        public void Tick(Sample next, M18Input s, float yaw, float heightMetres, float depth,
            bool allowed, bool free, bool stable, double now)
        {
            RequestedFacing=null;
            returning=false;
            if (!allowed || !s.Free || s.Cancel || s.Revoked || s.Away || s.Sense.Flow || s.Sense.Call)
            {
                Clear();
                return;
            }
            if (last>0 && (now<last || now-last>1)) Clear();
            float dt=last==0 ? .25f : Mathf.Min(.4f,(float)(now-last));
            last=now;
            Relief*=Mathf.Exp(-dt/2.4f);
            Doubt*=Mathf.Exp(-dt/1.8f);
            familiarity*=Mathf.Exp(-dt/32f);
            // A published turn may still be entirely in the future. Keep
            // ordinary posture bids from reversing the trip home before the
            // body has actually arrived. Direct control always wins above.
            if (settlingBack)
            {
                if (now-accepted<2.5 && (!stable || Mathf.Abs(Mathf.DeltaAngle(yaw,submitted))>=21))
                {
                    present=engaged=seen=false;
                    target=default;
                    AimPoint=default;
                    dwell=default;
                    return;
                }
                settlingBack=false;
            }
            float unit=Mathf.Max(.04f,s.Height);
            float aspect=Mathf.Max(.1f,s.Aspect);
            if (next.Fresh && next.Visible && free)
            {
                bool fresh = !present || next.Visual!=target.Visual ||
                    Vector2.Scale(next.Position-target.Position,new Vector2(aspect,1)).magnitude > unit*.82f;
                if (fresh)
                {
                    effort=evidence=stepInterval=approach=travelled=0;
                    dwell=default;
                    seen=false;
                    if (Vector2.Distance(familiar,next.Position)>.23f) familiarity*=.3f;
                }
                if (next.Position!=target.Position)
                {
                    dwell=default;
                    if (!fresh)
                    {
                        var scale=new Vector2(aspect,1)/unit;
                        var origin=new Vector2(s.ActorX,s.ActorY-.27f*unit);
                        var from=Vector2.Scale(target.Position-origin,scale);
                        var to=Vector2.Scale(next.Position-origin,scale);
                        travelled+=Vector2.Distance(from,to);
                        approach+=from.magnitude-to.magnitude;
                        // Coarse cells on a slowly moving window can be held
                        // across many samples. Estimate their cadence locally.
                        stepInterval=Mathf.Clamp((float)(now-changed),.25f,2.25f);
                    }
                }
                if (visual!=next.Visual)
                {
                    familiarity=0;
                    familiar=default;
                }
                visual=next.Visual;
                target=next;
                changed=now;
                present=true;
            }
            else if (present && (!next.Visible || !free))
            {
                if (engaged && free && !seen) Doubt=.63f;
                present=seen=false;
                dwell=default;
                AimPoint=default;
                stepInterval=approach=travelled=0;
                // Only the approximate location used for familiarity survives.
                target=default;
            }
            float rest=Mathf.Clamp01(s.Drives.RestDrive);
            float curiosity=Mathf.Clamp01(s.Drives.Curiosity);
            float worth=0, bearing=0;
            if (present)
            {
                float dx=(target.Position.x-s.ActorX)*aspect/unit;
                float dy=(target.Position.y-s.ActorY)/unit;
                float distance=Mathf.Sqrt(dx*dx+dy*dy);
                float area=Mathf.Clamp01(target.Size.x*target.Size.y*aspect/(unit*unit));
                // The centre can cross the shoulder faster than the body.
                // Keep looking at an interior point on the visible side, with
                // a continuous transition through the rear +/-180 seam.
                AimPoint=target.Position;
                if (turned && target.Size.x>0)
                {
                    float radius=target.Size.x*.37f;
                    float distanceToPlane=Mathf.Max(.1f,depth)/Mathf.Max(.1f,heightMetres);
                    float margin=distanceToPlane*unit/aspect*
                        Mathf.Tan(Mathf.Clamp(160-Mathf.Abs(yaw),0,55)*Mathf.Deg2Rad);
                    float offset=side*(s.ActorX-target.Position.x);
                    float shift=Mathf.Clamp(margin-offset,0,radius);
                    AimPoint=new Vector2(target.Position.x-side*shift,target.Position.y);
                }
                float aimed=(AimPoint.x-s.ActorX)*aspect/unit;
                bearing=Bearing(aimed*heightMetres,depth,turned ? side : yaw);
                // A large turn can take longer than a fleeting glance. Count
                // viewing fatigue only after the eyes have reached the point.
                float age=(float)(now-(seen ? System.Math.Max(acquired,changed) : changed));
                if (turned && seen)
                    age=Mathf.Max(0,age-stepInterval*.68f);
                float novelty=1-.84f*familiarity*(seen ? .20f : 1);
                float value=(.27f+.52f*target.Change+.38f*area+.27f*curiosity-.18f*rest)*
                    novelty/(1+.061f*distance*distance);
                // A familiar distraction also costs effort while undecided.
                effort+=dt*(seen ? .18f : turned ? .06f : .06f+.34f*familiarity);
                worth=value*Mathf.Exp(-age/(seen ? 1.55f : 2.7f))-effort*.22f;
            }
            float cost=.19f+.11f*rest+.11f*Mathf.Clamp01(s.Drives.Absorption);
            if (!turned) cost+=.19f*familiarity;
            response=Mathf.MoveTowards(response,Mathf.Clamp01(worth),dt*(worth>response ? 2.9f : 1.1f));
            engaged=free && present && worth>cost*(engaged ? .50f : 1f);
            bool settled=stable && (now-accepted>1.3 || Mathf.Abs(Mathf.DeltaAngle(yaw,submitted))<21f);
            if (engaged)
            {
                float miss=Mathf.Abs(Mathf.DeltaAngle(yaw,bearing));
                float need=Mathf.InverseLerp(24,72,miss);
                evidence=Mathf.Clamp01(evidence+dt*((worth-cost*.72f)*need-.15f*(1-need)));
                bool follow=turned && stepInterval>0 && miss>32 && now-changed<=stepInterval+.25;
                if (settled && now-accepted>1.35 &&
                    (follow || miss>42 && evidence>.38f+.16f*rest+.66f*familiarity))
                {
                    // Spend a little less rotation than the full bearing: leave
                    // room for an independent glance, including near the seam.
                    float desired=yaw+Mathf.Sign(Mathf.DeltaAngle(yaw,bearing))*Mathf.Min(miss-6,151);
                    // A correction must not turn into a spin around the back.
                    desired=Mathf.Clamp(desired,-151f,151f);
                    if (Mathf.Abs(Mathf.DeltaAngle(yaw,desired))>(follow ? 23 : 28))
                        RequestedFacing=desired;
                }
            }
            else
            {
                evidence=Mathf.Max(0,evidence-dt*.95f);
                if (!turned || !settled || now-accepted<1.15 || response>.12f) return;
                if (Mathf.Abs(Mathf.DeltaAngle(yaw,oldFacing))<27)
                {
                    turned=false;
                    return;
                }
                returning=true;
                RequestedFacing=oldFacing;
            }
        }
    }
}
#endif

#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M2;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Only an anonymous observation, committed proprioception, and a user's
    // lease enter this policy. No type, trajectory, seed, wall schedule or handle.
    public struct FieldSample
    {
        public Vector3 Point; // x/y in body heights, plus a visible scalar
        public Vector2 Relative, Left, Right;
        public float FreeLeft, FreeRight, Reserve;
    }

    public sealed class FieldMind
    {
        struct Experience
        {
            public float Merit, Cost, Peak;
            public int Tries, Hits;
            public Vector3 Direction, Outcome;
            public float Effort, Satiation;
        }
        readonly Experience[] knowledge = new Experience[FieldBody.Count];
        Vector3 last, velocity, burstAxis, outcome, aimPoint, before;
        float excursion;
        float askDistance, returned, agreement, longing;
        bool restoring;
        public float Need => longing;
        public float Gain => returned;
        public float Alignment => agreement;
        public bool Seeking => restoring;
        static Vector3 Scale(Vector3 p) => new Vector3(p.x,p.y,.40f*p.z);
        Vector2 originL, originR;
        float noise, deviation, motion, displacement, margin, bestBurst, lastBurst, baseline;
        float interest, familiarity, fatigue, desire, attention, surprise, ease, doubt, evidence;
        double previous, started, lifting, settled;
        bool haveLast, watching, seen, tested, ready;
        long epoch;
        GazeDwell dwell;
        int background, selected=-1, lastChoice=-1;
        M18Plan offer;
        public bool Engaged => watching || selected>=0;
        public float Focus => attention;
        public float Surprise => surprise;
        public float Ease => ease;
        public float Doubt => doubt;
        public float Error { get; private set; }
        public float Threshold => selected<0 ? Floor : margin;
        public float Lift => displacement;
        public float Burst => bestBurst;
        public int Choice => selected;
        public int LastChoice => lastChoice;
        public float Evidence => evidence;
        public float Demand => desire;
        public float Familiarity => familiarity;
        public int Attempts { get; private set; }
        public int Repeatable { get; private set; }
        public int Uses { get; private set; }
        float Floor => Mathf.Max(.024f, noise + 3.2f*deviation + .32f*motion);

        public void Witness(double now, long owner, Vector2 aim, Vector2 eyes, Vector2 head, bool follows)
        {
            if (!watching) return;
            if (epoch!=owner) { epoch=owner;dwell=default;seen=false; }
            dwell.Commit(now,aim,eyes,head,follows);
            if (dwell.TryConsume(now)) seen=true;
        }

        // A preemption invalidates the attempted experiment, never a failed trial.
        public void Interrupt()
        {
            watching=seen=haveLast=tested=ready=false;
            dwell=default;
            offer=default;
            interest=attention=surprise=ease=doubt=motion=desire=0;
            selected=-1;
            restoring=false;
            longing=0;
            previous=started=lifting=settled=0;
            background=0;
            noise=deviation=0;
            last=velocity=default;
        }

        public void Clear()
        {
            Interrupt();
            System.Array.Clear(knowledge,0,knowledge.Length);
            lastChoice=-1;
            familiarity=fatigue=evidence=lastBurst=0;
            Repeatable=Attempts=Uses=0;
        }

        void Perceive(Vector3 point,float dt,bool independent)
        {
            // Constant-velocity prediction with a short, bounded innovation.
            // Estimate spontaneous variability only while the body is quiet.
            var step=point-last;
            var error=step-velocity*dt;
            last=point;
            velocity=Vector3.Lerp(velocity,step/dt,.66f);
            error.z*=.40f;
            step.z*=.40f;
            Error=error.magnitude;
            float speed=step.magnitude;
            if (!independent) return;
            float prior=Floor;
            float excess=Mathf.Max(0,Error-prior);
            float rate=background<6 ? 1f/(background+1) : .13f;
            deviation=Mathf.Lerp(deviation,Mathf.Abs(noise-Error),rate);
            noise=Mathf.Lerp(noise,Error,rate);
            motion=Mathf.Lerp(motion,speed,rate);
            background++;
            float novelty=Mathf.Clamp01(excess*8f);
            float change=Mathf.Clamp01((speed+.6f*Error-.0018f)*31);
            interest=Mathf.Lerp(interest,Mathf.Max(change,.8f*novelty),.48f);
            if (background>=4 && speed>.008f)
                surprise=Mathf.Max(surprise,novelty*(1-.78f*familiarity));
        }

        // A successful effect is a hypothesis. It needs an independent
        // reproduction and a quieter resting interval before it can be reused.
        void Finish(ref M18Plan p, bool executed)
        {
            ref Experience x=ref knowledge[selected];
            x.Tries++;
            Attempts++;
            lastChoice=selected;
            float departure=Mathf.InverseLerp(1.05f,2.55f,bestBurst/Mathf.Max(.001f,margin));
            bool aboveRest=executed && excursion>.02f && departure>.21f && bestBurst>baseline+.016f;
            agreement=Vector3.Dot(x.Direction,burstAxis);
            bool confirms=aboveRest && x.Hits>0 && bestBurst>x.Peak*.32f && agreement>.45f;
            // A repeatable effect and actually reducing a perceived gap are
            // separate claims. No credit for merely issuing a familiar action.
            bool used=confirms && restoring && returned>.33f;
            if (aboveRest && (x.Hits==0 || confirms))
            {
                x.Hits=confirms ? x.Hits+1 : 1;
                x.Direction=confirms ? (x.Direction+burstAxis).normalized : burstAxis;
                x.Outcome=confirms ? Vector3.Lerp(x.Outcome,outcome,.4f) : outcome;
                x.Effort=offer.Reach;
                x.Peak=Mathf.Max(bestBurst,x.Peak*.75f);
                x.Merit=confirms ? .96f : .62f;
                if (used) x.Satiation=Mathf.Min(1,x.Satiation+.62f);
                ease=confirms ? .91f : .45f;
                if (confirms && x.Hits==2) Repeatable++;
                if (used) Uses++;
            }
            else
            {
                x.Merit*=.22f;
                x.Hits=0;
                x.Cost=Mathf.Min(1,x.Cost+.74f);
                doubt=executed ? .66f : .36f;
            }
            lastBurst=bestBurst;
            evidence=departure;
            p.Result=used ? "reuse-observed" : confirms ? "effect-repeated" :
                aboveRest && x.Hits>0 ? "possible-effect" : executed ? "unexplained" : "not-realized";
            restoring=false;
            p.Surprise=bestBurst-margin;
            p.Expectation=margin;
            familiarity=Mathf.Clamp01(familiarity+(confirms ? .77f : x.Hits>0 ? .11f : .34f));
            fatigue=Mathf.Clamp01(fatigue+.23f+(confirms ? .37f : .03f));
            selected=-1;
            watching=seen=false;
            background=0;
            ready=false;
            dwell=default;
            interest=0;
            settled=0;
        }

        void Choose(FieldSample f, M18Input s, double now)
        {
            float best=.13f;
            restoring=false;
            for(int i=0;i<knowledge.Length;i++)
            {
                Experience x=knowledge[i];
                var bid=FieldBody.Bid(i,f.Relative,Vector2.ClampMagnitude(velocity,.48f),
                    desire,s.Drives.RestDrive,s.Facing,f.FreeLeft,f.FreeRight,out float value);
                float repeat=x.Hits==1 ? .47f : 0;
                // Once a result is repeatable, only bid again if the world
                // actually departs from the remembered outcome.
                if (x.Hits>=2 && Missing(x,f.Point)<.23f) continue;
                float learn=x.Tries==0 ? .14f : 0;
                value+=learn+x.Merit+repeat-x.Cost;
                if (value<=best) continue;
                best=value;
                selected=i;
                offer=bid;
                restoring=x.Hits>=2;
                aimPoint=x.Outcome;
            }
            if (selected<0)
            {
                familiarity=1; watching=false;
                return;
            }
            Experience chosen=knowledge[selected];
            if (chosen.Hits>0)
            {
                // Test the same hypothesis through a wider or more restrained
                // spatial condition, depending on strength of the last effect.
                float strong=Mathf.InverseLerp(1.1f,3.5f,chosen.Peak/Floor);
                float demand=restoring ? Missing(chosen,f.Point) : strong;
                FieldBody.Refine(ref offer,chosen.Effort,strong,demand,restoring);
            }
            returned=agreement=0;
            askDistance=Vector3.Distance(Scale(aimPoint),Scale(f.Point));
            outcome=burstAxis=default;
            before=f.Point;
            excursion=0;
            originL=f.Left;
            originR=f.Right;
            started=now;
            lifting=0;
            displacement=bestBurst=0;
            margin=Floor;
            baseline=Mathf.Max(noise,motion*.4f);
            offer.Expectation=margin;
            offer.ProbeValue=desire;
            tested=false;
        }

        float Missing(Experience x,Vector3 view)
        {
            var missing=Scale(x.Outcome-view);
            float deficit=Vector3.Dot(missing,x.Direction);
            return (1-x.Satiation)*Mathf.InverseLerp(Floor,Mathf.Max(Floor+.04f,x.Peak),deficit);
        }

        public void Tick(ref M18Plan p,M18Input s,FieldSample f,double now,bool available)
        {
            if (s.Revoked || s.Away) { Clear(); return; }
            if (!s.Free || s.Sense.Flow || s.Sense.Call || !available || s.Walking ||
                !s.Stable || s.Sense.Strength>.02f || s.LeftProgress<0 || s.RightProgress<0 ||
                !(f.Point.sqrMagnitude<10) || !(f.Left.sqrMagnitude<9 && f.Right.sqrMagnitude<9))
            {
                Interrupt();
                return;
            }
            if (haveLast && (now<=previous || now-previous>.92)) Interrupt();
            float dt=haveLast ? (float)(now-previous) : .25f;
            previous=now;
            if (!haveLast)
            {
                last=f.Point;
                haveLast=true;
                return;
            }
            surprise*=.55f;
            ease*=.86f;
            doubt*=.76f;
            attention*=.73f;
            fatigue=Mathf.Max(0,fatigue-dt*.032f);
            bool still=!s.GoalPending && Mathf.Max(s.LeftProgress,s.RightProgress)<.25f;
            if (!still) settled=0;
            else if (settled<=0) settled=now;
            bool quiet=still && now-settled>.53;
            Perceive(f.Point,Mathf.Max(.08f,dt),selected<0 && quiet);
            if (selected>=0)
            {
                float distance=offer.Side>0 ? Vector2.Distance(originL,f.Left) : Vector2.Distance(originR,f.Right);
                if (!s.GoalPending && distance>.038f)
                {
                    if (lifting==0) lifting=now;
                    displacement=Mathf.Max(displacement,distance);
                }
                if (lifting>0)
                {
                    // Estimate the result in observation space. Prediction
                    // error has the opposite sign when a response slows down,
                    // even if the result is still on the same side of rest.
                    Vector3 delta=Scale(f.Point-before);
                    if (now-lifting<.68 && delta.magnitude>excursion)
                    {
                        excursion=delta.magnitude;
                        burstAxis=delta.normalized;
                        outcome=f.Point;
                    }
                    // Surprise measures evidence against the passive baseline,
                    // independently of how far the observation actually moved.
                    bestBurst=Mathf.Max(Error,bestBurst);
                    if (restoring && askDistance>.01f)
                        returned=Mathf.Max(returned,1-Scale(aimPoint-f.Point).magnitude/askDistance);
                    tested|=displacement>.085f;
                    if (Error>margin*1.4f) surprise=Mathf.Max(surprise,Mathf.Clamp01(Error*5));
                }
                // Never attribute motion to a request still in the inference queue.
                if (now-started>3.6 || lifting>0 && now-lifting>(tested ? 1.07 : 1.75))
                {
                    Finish(ref p,tested);
                    return;
                }
                p=offer;
                p.RevisionProgress=displacement;
                p.Surprise=bestBurst-margin;
                attention=.72f;
                return;
            }
            if (!quiet) return;
            if (familiarity>.94f && longing<.05f && !watching && background>12)
                interest*=.55f;
            float curiosity=Mathf.Clamp01(s.Drives.Curiosity);
            if (background>=5 && lastChoice>=0 && knowledge[lastChoice].Hits==1 &&
                (noise>lastBurst*.72f || Floor>lastBurst*1.2f))
            {
                // A similar event without an intervention counts against agency.
                knowledge[lastChoice].Merit=0;
                knowledge[lastChoice].Hits=0;
                knowledge[lastChoice].Cost=.68f;
                doubt=.53f;
                familiarity=Mathf.Min(1,familiarity+.24f);
            }
            ready=background>=7;
            bool promising=lastChoice>=0 && knowledge[lastChoice].Hits==1;
            float drive=interest*(1-.85f*familiarity);
            longing=0;
            foreach (Experience x in knowledge)
                if (x.Hits>=2) longing=Mathf.Max(longing,Missing(x,f.Point));
            float value=promising ? .62f : .37f*longing;
            desire=Mathf.Clamp01(drive+.28f*curiosity+value-fatigue*.66f-.14f*s.Drives.RestDrive);
            if (watching)
            {
                if (now-started>2.7 || interest<.055f && !promising && longing<.38f)
                {
                    watching=false;
                    dwell=default;
                    seen=false;
                    familiarity=Mathf.Min(1,familiarity+.22f);
                    return;
                }
                if (seen && ready && f.Reserve>.48f && desire>.25f)
                {
                    Choose(f,s,now);
                    if (selected>=0) p=offer;
                    return;
                }
            }
            else
            {
                if (background<3 || desire<.31f || interest<.12f && !promising && longing<.38f) return;
                watching=true;
                started=now;
                seen=false;
                dwell=default;
            }
            attention=.65f;
            p.Motive="attend";
            p.Look=M18Focus.Horizon;
            p.FollowWithHead=seen || desire>.65f;
            p.HoldTravel=true;
        }
    }
}
#endif

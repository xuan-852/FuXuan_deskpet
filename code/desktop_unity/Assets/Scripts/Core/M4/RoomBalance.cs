#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using FuXuanPet.Core.M2;

namespace FuXuanPet.Core.M4
{
    // A surface has no action, story, reward or schedule attached. Identity
    // only joins this observation to the costs and benefits of earlier ones.
    public sealed class RoomBalance
    {
        public struct Surface
        {
            public bool Visible, Movable, Pivot, Shifting;
            public Vector2 Offset; // from the chest, in body heights, screen y down
            public float Change;
        }

        struct Experience
        {
            public float Known, Expense, Clarity, LastState;
            public bool Seen;
        }

        readonly Experience[] past;
        public readonly Surface[] Field;
        readonly bool forget;
        public int Target { get; private set; } = -1;
        public float Focus { get; private set; }
        public float Ease { get; private set; }
        public float Fatigue { get; private set; }
        public float RestTendency { get; private set; }
        public RoomThread Questions { get; private set; }
        public int QuestionSamples { get; private set; }
        public float Travel { get; private set; }
        public float? Facing { get; private set; }
        public float Effort { get; private set; }
        public float Knowledge(int id) => past[id].Known;
        public bool Asking { get; private set; }
        public bool Tilting { get; private set; }
        public int Side { get; private set; }
        public float Surprise { get; private set; }
        public float Clarity => Target<0 ? 0 : past[Target].Clarity;

        GazeDwell gaze;
        long epoch=-1;
        float calm, pressure, strain, appetite=.34f, conflict, involvement;
        bool supported, witnessed;
        bool armed, engaged;
        int startGeneration;
        float startWrist;
        long authority;
        int restSide;
        const float Dt=.25f;

        public RoomBalance(int count,bool forgetHistory=false)
        {
            Field=new Surface[count];
            past=new Experience[count];
            forget=forgetHistory;
        }

        public void SampleQuestions(double elapsed)
        {
            if (Questions==null) Questions=new RoomThread();
            Questions.AdvanceTo(elapsed);
        }

        public void Interrupt(bool withdraw)
        {
            if (Questions!=null)
            {
                if (withdraw) Questions.CancelAll("withdrawn",Questions.Now);
                else Questions.Interrupt("control changed",Questions.Now);
            }
            if (Target>=0 && forget) past[Target]=default;
            if (withdraw) System.Array.Clear(past,0,past.Length);
            gaze=default;
            epoch=-1;
            armed=engaged=Tilting=Asking=supported=witnessed=false;
            Target=-1;
            Facing=null;
            Travel=Effort=Focus=Surprise=involvement=conflict=0;
            if (withdraw) Ease=calm=strain=pressure=0;
        }

        // Only the committed head/eyes can supply a sample. Discard samples
        // across a change of authority, including a brief direct call.
        public void Witness(double now,long control,Vector2 aim,Vector2 eyes,Vector2 head,float residual)
        {
            if (Target<0 || !(Mathf.Abs(residual)<=24)) { gaze=default; witnessed=false; return; }
            if (epoch!=control) { epoch=control; gaze=default; witnessed=false; }
            gaze.Commit(now,aim,eyes,head,true);
        }

        public bool Receipt(double now,long control)
        {
            bool valid=Target>=0 && epoch==control && gaze.TryConsume(now);
            gaze=default;
            if (!valid) witnessed=false;
            return valid;
        }

        // Do not let a wrist left high by a different action move the room.
        // The body must accept a newer pose, then actually raise this arm.
        public bool Applied(long control,int requested,int published,float wrist)
        {
            if (!Asking || !(wrist>=0 && wrist<=1)) return false;
            if (!armed || control!=authority)
            {
                armed=true;
                engaged=false;
                startGeneration=requested;
                startWrist=wrist;
                authority=control;
                return false;
            }
            startWrist=Mathf.Min(startWrist,wrist);
            if (!engaged && published>startGeneration && wrist>=.34f && wrist-startWrist>=.105f)
                engaged=true;
            return engaged;
        }

        // A changed reading invalidates earlier evidence. Low visibility can
        // justify changing the viewpoint, but cannot count as having seen it.
        public void Observe(float state,float clarity,bool stable,bool moving)
        {
            if (Target<0 || !Field[Target].Visible || !(state>=0 && state<=1) ||
                !(clarity>=0 && clarity<=1)) return;
            ref Experience e=ref past[Target];
            float mismatch=e.Seen ? Mathf.Abs(state-e.LastState) : 0;
            e.Known*=1-mismatch;
            e.Expense*=1-mismatch;
            Surprise=Mathf.Max(Surprise,mismatch);
            e.LastState=state;
            e.Seen=true;
            if (moving || !stable) { witnessed=false; return; }
            witnessed=true;
            e.Clarity=clarity;
            float gain=Mathf.Min(1-e.Known,Dt*clarity*(.19f+.24f*(1-Focus)));
            e.Known+=gain;
            if (Questions!=null) NoteObservation(state,clarity,gain,e.Known);
            if (gain>.005f)
            {
                Ease=Mathf.Clamp01(Ease+gain*.89f);
                appetite=Mathf.Max(0,appetite-gain*.61f);
                conflict=Mathf.Max(0,conflict-2*gain);
            }
        }

        // Shadow the live gaze receipts. Observe only; no retry may commandeer
        // the actor. Use the same recognition threshold as the study layer.
        void NoteObservation(float state,float clarity,float gain,float known)
        {
            var q=Questions;
            string key="surface-"+Target;
            if (q.TryGetThread(key,out var item) ? !item.IsUnresolved : known>.38f) return;
            string clue=Mathf.RoundToInt(state*10)+"/"+Mathf.RoundToInt(clarity*10);
            if (!q.Open(key,"insufficient detail",q.Now,clue)
                || !q.TryResume(key,q.Now,true,out _)) return;
            var result=known>.38f && clarity>.5f && gain>0 ? RoomAttemptOutcome.Resolved
                : gain>0 ? RoomAttemptOutcome.Progressed : RoomAttemptOutcome.NoProgress;
            if (q.RecordAttempt(key,"look",result,q.Now,gain)) QuestionSamples++;
        }

        // Compare the value of maintaining the current relationships with
        // releasing them. Quiet is a valid result, even with an empty schedule.
        public M18Plan Decide(M18Input s, float yaw,float weight, StudyLift lift, float? daylight=null)
        {
            var plan=new M18Plan { HoldTravel=true, Motive="rest", Result="none" };
            Travel=0;
            Facing=null;
            float curiosity=Mathf.Clamp01(s.Drives.Curiosity);
            float rest=Mathf.Clamp01(s.Drives.RestDrive);
            float arm=Mathf.InverseLerp(.16f,.75f,Mathf.Max(s.LeftProgress,s.RightProgress));
            float still=s.Stable && !s.Walking ? 1 : 0;
            Ease*=Mathf.Exp(-Dt*.32f);
            Surprise*=.78f;
            calm=Mathf.Clamp01(calm+Dt*(still*.47f-arm*.23f));
            // Holding an unbalanced pose or remaining still builds a need to
            // redistribute the load. A supported pose or walking relieves it.
            float imbalance=Mathf.Abs(s.LeftProgress-s.RightProgress);
            pressure=Mathf.Clamp01(pressure+Dt*(supported ? -.14f*(.38f+arm) :
                .034f*still+.15f*imbalance-.10f*(1-still)-.085f*pressure));
            strain=Mathf.Lerp(strain,s.LeftProgress-s.RightProgress,.08f);
            Fatigue=Mathf.Clamp01(Fatigue+Dt*(.105f*arm-.036f-.009f*still*(1-arm)));
            appetite=Mathf.Clamp01(appetite+Dt*(.064f+.04f*curiosity)*(1-.7f*arm));
            // Fatigue already integrates recovery above. Use the mixer instead
            // of adding another fatigue term. Legacy takes retain their baseline.
            RestTendency=daylight.HasValue
                ? RoomEnergy.Evaluate(rest,Fatigue,0,involvement,daylight.Value).RestTendency
                : rest;
            float best=.45f+(daylight.HasValue ? .30f*RestTendency : .16f*rest+.20f*Fatigue);
            int choice=-1;
            for (int i=0;i<Field.Length;i++)
            {
                ref Experience e=ref past[i];
                var a=Field[i];
                if (i!=Target)
                {
                    e.Expense*=.991f;
                    e.Known*=.9991f;
                }
                if (!a.Visible) continue;
                float distance=a.Offset.magnitude;
                float unsettled=1-e.Known;
                float value=(.57f+.48f*appetite+.18f*curiosity)*unsettled/(1+.23f*distance)
                    + a.Change*.84f - .46f*e.Expense;
                if (i==Target)
                    value+=.38f*(1-e.Known)+.15f*involvement-.51f*conflict;
                else
                    value-=.36f*(1-calm)+.09f*Mathf.Abs(Mathf.DeltaAngle(yaw,Bearing(a.Offset)))/90;
                if (value>best) { best=value; choice=i; }
            }
            if (Target>=0 && !Field[Target].Visible) Interrupt(false);
            if (choice!=Target && !s.Walking && !s.GoalPending)
            {
                Interrupt(false);
                // Let a relinquished surface return before selecting its successor.
                if (lift.Payload<0) Target=choice;
                calm=0;
            }
            float need=0;
            if (Target>=0)
            {
                ref Experience e=ref past[Target];
                var a=Field[Target];
                bool held=lift.Payload==Target;
                if (a.Shifting || s.Walking || !s.Stable || (Tilting && !a.Pivot)) witnessed=false;
                float distance=Mathf.Abs(a.Offset.x);
                float bearing=Bearing(a.Offset);
                float gap=Mathf.Abs(Mathf.DeltaAngle(yaw,bearing));
                float clarity=e.Seen ? e.Clarity : .5f;
                involvement=Mathf.MoveTowards(involvement,1,Dt*(.18f+.42f*clarity));
                Focus=Mathf.Clamp01(.32f+.62f*involvement+.28f*Surprise-.36f*e.Known);
                need=(1-clarity)*(1-e.Known)*Focus;
                plan.Look=M18Focus.Horizon;
                plan.FollowWithHead=true;
                plan.Motive="inspect";
                if (!held) Facing=Mathf.Clamp(.90f*bearing,-70,70);
                // When the benefit of moving exceeds the cost of travel,
                // change distance. Re-evaluate the view after each real step.
                float comfort=.65f+.18f*rest+.17f*Fatigue;
                float excess=distance-comfort;
                float benefit=excess*(.44f+need)-.14f*(1-Focus);
                if (!held && !Asking && witnessed && s.Stable && !s.Walking &&
                    benefit>.18f && excess>.26f && !s.GoalPending)
                    Travel=Mathf.Sign(a.Offset.x)*Mathf.Min(1.4f,excess);
                // Raising a surface costs actual wrist load. Once committed,
                // measure the improvement before giving the wrist back.
                float value=need+.13f*involvement-.29f*Fatigue;
                // A local rotation ties up less effort than sustained levitation.
                // After the surface moves, require fresh evidence before
                // escalating. Old poor visibility cannot authorise a second try.
                bool begin=witnessed && s.Stable && gap<24 && excess<.32f &&
                    value>(a.Pivot ? .18f : .33f);
                bool extend=(a.Movable || a.Pivot) && !a.Shifting && !s.Walking && Travel==0 &&
                    (Asking ? Tilting==a.Pivot : begin) && (lift.Payload<0 || held);
                if (extend && !Asking) Side=a.Offset.x>0 ? 1 : -1;
                if (!extend) armed=engaged=false;
                Asking=extend;
                Tilting=extend && a.Pivot;
                if (Asking)
                {
                    float leverage=Tilting ? .64f : 1;
                    Effort=Mathf.Clamp(.32f+.34f*leverage+.19f*Focus-.17f*Fatigue,.52f,.90f);
                    plan.Focus=M18Focus.Cue;
                    plan.Side=Side;
                    plan.Reach=Effort;
                    plan.Lift=Mathf.Clamp((Tilting ? -.11f : .33f)-a.Offset.y*.76f-.39f*Fatigue,-.44f,.57f);
                    plan.Depth=.43f+.32f*Mathf.Clamp01(distance);
                    plan.Spread=Side*Mathf.Clamp((yaw-bearing)/68,-.52f,.52f);
                    plan.Bend=.18f+.5f*e.Known;
                    plan.Incline=Mathf.Clamp01(.52f*Focus+.44f*a.Offset.y);
                    if (held && Fatigue>.09f)
                    {
                        plan.Pair=Mathf.InverseLerp(.09f,.28f,Fatigue)*.77f;
                        plan.Offset=-Side*.65f;
                    }
                }
                if (!s.Walking && !s.GoalPending)
                {
                    e.Expense=Mathf.Clamp01(e.Expense+Dt*(.022f+.05f*arm));
                    conflict=Mathf.Clamp01(conflict+Dt*(.092f+.045f*arm));
                }
            }

            // One continuous effort to unload the busier arm. The eyes may
            // still be occupied. Its duration depends on actual arm movement.
            bool spare=!Asking && lift.Payload<0 && Travel==0 && !s.Walking && s.Stable;
            if (!spare || pressure<.18f || Fatigue>.75f) supported=false;
            if (spare && !supported && pressure+.5f*Mathf.Abs(strain)>.52f && Fatigue<.4f)
            {
                supported=true;
                restSide=Mathf.Abs(strain)>.06f ? (strain>0 ? -1 : 1) : (weight>=0 ? -1 : 1);
            }
            if (supported)
            {
                float amount=Mathf.Clamp01(pressure+.4f*Fatigue+.22f*Focus);
                plan.Focus=M18Focus.Hand;
                plan.Side=restSide;
                plan.Reach=.47f+.25f*amount;
                plan.Lift=.17f+.62f*amount;
                plan.Pair=.52f+.35f*amount;
                plan.Offset=-.61f*restSide;
                plan.Depth=.22f;
                plan.Spread=-.64f;
                plan.Bend=.28f+.28f*amount;
                plan.Incline=.20f+.32f*amount;
                plan.Brace=.46f;
            }
            plan.Surprise=Surprise;
            return plan;
        }

        static float Bearing(Vector2 to) => Mathf.Atan2(-to.x,.65f)*Mathf.Rad2Deg;
    }
}
#endif

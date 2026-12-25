#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using FuXuanPet.Core.M2;

namespace FuXuanPet.Core.M4
{
    public interface IStudySurface
    {
        Vector2 Anchor(int id);
        float Sample(int id);
    }

    // A short-lived belief about an inspectable part of the local set.
    // Selection never reads the live value. Only a pose receipt may do that.
    public sealed class RoomAttention
    {
        public StudyMemory Memory { get; private set; }
        public bool Finished => Memory!=null && Memory.Complete(Target);
        public bool Investigating { get; private set; }
        public void EnableStudy() => Memory=new StudyMemory(familiar.Length);
        // A method can transfer. Knowledge of a particular surface cannot.
        // Count an improvement only when an observed poor view was replaced by
        // a steady view under the character's own control. A call is not a failure.
        float practice, firstView = -1;
        bool receipt;
        public float Relief { get; private set; }
        public float Practice => practice;
        // A competing observation may be worth a short interruption. A bookmark
        // preserves only a place in the work, never the next command or pose.
        int bookmark=-1;
        float commitment;
        public int Unfinished => bookmark >= 0 && bookmark < familiar.Length && (Memory == null || !Memory.Complete(bookmark)) ? bookmark : -1;
        public bool ReconsiderWork(float change, float curiosity, float absorption)
        {
            if (!Observed || !Investigating || Finished || Memory==null || Unfinished>=0 ||
                !(change>0 && change<=1)) return false;
            float p=Memory.Progress(Target);
            if (p<=.04f || p>=.94f || change+.25f*curiosity <
                .45f+.29f*absorption+.36f*p+.08f*Investment) return false;
            bookmark=Target;
            commitment=.74f+.26f*p;
            End(true);
            rest=.45f;
            return true;
        }
        public float ComfortableRange(float curiosity,float restDrive) =>
            1.06f + .16f*Mathf.Clamp01(curiosity) + practice*(1.24f-.18f*Mathf.Clamp01(restDrive));

        public void Examine(float dt,float clarity,bool movingObject,float absorption)
        {
            if (!receipt || !Observed || Target<0 || Memory==null || Finished || Reconsider>=.35f ||
                !(dt>0 && dt<=.35f && clarity>=0 && clarity<=1)) return;
            receipt=false;
            if (firstView<0 && !movingObject) firstView=clarity;
            if (movingObject && firstView>=0 && clarity>.5f)
            {
                float gain=Mathf.Max(0,clarity-firstView);
                practice=Mathf.MoveTowards(practice,gain,dt*.5f*gain);
            }
            if (clarity>.5f || movingObject) Memory.Study(Target,dt,clarity,absorption);
            if (Finished) Relief=Investment;
        }
        public int Target { get; private set; } = -1;
        public Vector2 Point { get; private set; }
        public float Investment { get; private set; }
        public bool Observed { get; private set; }
        public float Difference { get; private set; }
        public float Expected { get; private set; }
        // Confidence belongs to the question we asked, not to the prop.
        // Once contradicted, it cannot be rebuilt by staring at the new state.
        float confidence, recentCompany, corroboration;
        public float Interest => Observed ? confidence * Mathf.Clamp01(Investment * (.52f + Expected*.58f)) : 0;
        public float SocialBid => recentCompany * Reconsider * corroboration * (.6f+.4f*Carry.Surprise);
        public float Reconsider => known ? 1-confidence : 0;
        public readonly AttentionCarry Carry = new AttentionCarry();
        readonly float[] familiar;
        bool known, sharing;
        // Switching attention has a cost. A marginal drop in a winning
        // signal must not steal the eyes back on the next decision tick.
        public bool PreferCompany(float drive)
        {
            float advantage=SocialBid*(1+Mathf.Clamp01(drive))-.6f*Interest;
            sharing=Observed && advantage>(sharing ? .075f : .33f);
            return sharing;
        }
        float rest, patience, scrutiny, need, best;
        GazeDwell gaze;
        long epoch = -1;
        int candidate = -1;
        Vector2 candidatePoint;
        public RoomAttention(int count) { familiar = new float[count]; }

        public void Clear()
        {
            End();
            Carry.Clear();
            Memory?.Clear();
            bookmark=-1;
            commitment=0;
            practice=Relief=0;
            rest = need = recentCompany = 0;
            System.Array.Clear(familiar,0,familiar.Length);
        }

        public void Interrupt(float facing, float load, float involvement)
        {
            sharing=false;
            recentCompany=1;
            corroboration=0;
            Carry.Capture(facing,load,Mathf.Max(Investment,involvement));
            Observed = false;
            gaze = default;
            epoch = -1;
            Difference = 0;
        }

        void End(bool paused=false)
        {
            if (Target>=0 && !paused)
            {
                if (Target==bookmark) { bookmark=-1; commitment=0; }
                familiar[Target] = 1;
                Memory?.Leave(Target);
            }
            Investigating=false;
            firstView=-1;
            rest = Mathf.Lerp(1.5f,5f,1-Mathf.Abs(Difference));
            confidence=1;
            corroboration=0;
            Target = candidate = -1;
            Investment = Difference = Expected = need = scrutiny = 0;
            known = Observed = sharing = false;
            gaze = default;
            epoch = -1;
        }

        public void Begin(float dt, bool available, float curiosity,bool returning=false)
        {
            receipt=false;
            Relief*=Mathf.Exp(-dt/6);
            Memory?.Tick(dt);
            practice*=Mathf.Exp(-dt/48f);
            // 书签代表未完成的事项本身（不按 75s 常数过期作废）；commitment 仅作 urgency 调制且有下限，
            // 只有目标被实测完成、失效退休或显式撤回时才移除书签。
            if (bookmark>=0 && Memory!=null && Memory.Complete(bookmark)) { bookmark=-1; commitment=0; }
            commitment = Unfinished >= 0 ? Mathf.Max(.45f, commitment*Mathf.Exp(-dt/75f)) : 0f;
            if (Unfinished>=0 && Target<0) rest=Mathf.Min(rest,1.25f);
            best = .56f;
            urgent=false;
            recentCompany*=Mathf.Exp(-dt*.105f);
            candidate = -1;
            Carry.Step(dt,available ? 0 : .65f,Mathf.Abs(Difference));
            Difference = Mathf.MoveTowards(Difference,0,dt*.64f);
            if (!available)
            {
                gaze = default;
                sharing=Observed=false;
                corroboration=0;
                if (Target>=0 && (Investment*=Mathf.Exp(-dt*.16f))<.10f) End();
                return;
            }
            rest -= dt;
            need = Mathf.Min(1,need+dt*(.12f+.23f*Mathf.Clamp01(curiosity)));
            for(int i=0;i<familiar.Length;i++) familiar[i] *= Mathf.Exp(-dt/26f);
            if (Target<0) return;
            patience -= dt;
            if (Observed)
            {
                scrutiny += dt*(.62f+.38f*(1-Expected)+.87f*Reconsider);
                Investment = Mathf.MoveTowards(Investment,1,dt*.55f);
            }
            bool satisfied=Observed && Finished && !returning;
            bool exhausted=(!Investigating || Reconsider>.35f) && scrutiny>4.8f+Expected*1.4f;
            if (patience<=0 || satisfied || exhausted) End();
        }

        // A transient patch can disappear between the choice and the
        // committed gaze. Only retire that slot, never the rest of the room.
        public void Retire(int id)
        {
            if (id<0 || id>=familiar.Length) return;
            if (Target==id) End();
            if (bookmark==id) { bookmark=-1; commitment=0; }
            if (candidate==id) candidate=-1;
            familiar[id]=0;
            Memory?.Forget(id);
        }

        public void Bid(int id, Vector2 point, float distance, float motion)
        {
            if (Target>=0 || id<0 || id>=familiar.Length || rest>0 && motion<.5f) return;
            float value = (.33f + need) / (1+.55f*distance) + motion*.84f - .91f*familiar[id];
            if (value>best)
            {
                best=value;
                candidate=id;
                proposedDetail=false;
                candidatePoint=point;
            }
        }

        bool proposedDetail, urgent;
        // Evaluate information gained through a different vantage, independent of prop type.
        public void Consider(int id,Vector2 point,float distance,float motion,bool portable,
            float curiosity,float absorption,float restDrive,float association=0)
        {
            if (Target>=0 || id<0 || id>=familiar.Length || rest>0 && motion<.5f) return;
            float want=Memory.Want(id,curiosity,absorption,restDrive);
            float effort=1+.44f*distance;
            float value=(.12f+.84f*need)*want/effort + motion*.91f
                + (portable ? .58f*want : -.03f) - familiar[id]*.41f;
            // Previously occupied places have nearby unfinished business.
            // A settled surface has zero want, even in a familiar place.
            value+=Mathf.Clamp01(association)*want*(.74f+.45f*Memory.Progress(id))/effort;
            if (id==Unfinished && Memory.Progress(id)>.01f)
                value+=commitment*want*(1+.55f*Memory.Progress(id))/Mathf.Sqrt(effort);
            // A live interruption outranks reopening the work it displaced.
            // If the change has gone there is no reservation for it.
            bool pressing=Unfinished>=0 && id!=Unfinished && motion>=.5f && value>.56f;
            if (urgent==pressing ? value<=best : !pressing) return;
            urgent=pressing;
            best=value;
            candidate=id;
            proposedDetail=portable;
            candidatePoint=point;
        }

        public bool Choose()
        {
            if (Target<0 && candidate>=0)
            {
                Target=candidate;
                Point=candidatePoint;
                Investment=Mathf.Clamp(best*.65f,.28f,.85f);
                confidence=1;
                Investigating=Memory!=null && proposedDetail;
                patience=Investigating ? 23 : 13;
            }
            return Target>=0;
        }

        public void Witness(double now,long control,Vector2 aim,Vector2 eyes,Vector2 head,float residual)
        {
            if (Target<0 || !(Mathf.Abs(residual)<=24)) { gaze=default; return; }
            if (epoch!=control) { epoch=control; gaze=default; }
            gaze.Commit(now,aim,eyes,head,true);
        }

        public bool Observe(double now,long control,IStudySurface surface)
        {
            if (epoch!=control) gaze=default;
            if (Target<0 || epoch!=control || !gaze.TryConsume(now)) return false;
            gaze=default;
            float value=surface.Sample(Target);
            if (!(value>=0 && value<=1)) { End(); rest=0; return false; }
            Vector2 position=surface.Anchor(Target);
            float delta=known ? value-Expected : 0;
            if (Mathf.Abs(delta)>.10f)
            {
                Difference=Mathf.Clamp(Difference+delta,-1,1);
                firstView=-1;
                Investment*=1-.75f*Mathf.Abs(delta);
                confidence*=1-Mathf.Abs(delta);
                scrutiny*=.74f;
                corroboration=0;
            }
            else corroboration=Mathf.Min(1,corroboration+.25f);
            Memory?.Discover(Target,value);
            Point=position;
            Expected=Mathf.Clamp01(value);
            receipt=known=Observed=true;
            return true;
        }
    }
}
#endif

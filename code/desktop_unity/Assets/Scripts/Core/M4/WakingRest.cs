#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M2;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // A transient visuospatial working memory. Only a gain from actually
    // inspecting a local surface may write it. It never reports a new sighting.
    public sealed class WakingRest
    {
        const int Capacity=8;
        readonly Vector2[] shape=new Vector2[Capacity];
        readonly float[] arc=new float[Capacity];
        public int Count { get; private set; }
        public int Source { get; private set; }=-1;
        public int Side { get; private set; }
        public Vector2 Place { get; private set; }
        public bool Active { get; private set; }
        public float Progress { get; private set; }
        public float Ease { get; private set; }
        public float SoftEyes { get; private set; }
        public float Recall => Active ? Mathf.Clamp01(energy*2) : 0;
        public float Ink => Mathf.Clamp01(visibility);
        public int Revision { get; private set; }
        float energy,load,quiet,effort,visibility,blocked,link,confidence,travel;
        bool settled,spent,raised;
        long epoch;
        double fovealStart, fovealLast;
        int fovealSamples;
        GazeDwell gaze;
        // Restore the angular layout in the space where the surface was seen.
        // Keep a margin from the edge of the alcove and the observer's face.
        // Reserve a small span in front of the body once, not at the
        // original object or attached to the moving wrist. The projected
        // point must be identical for the eyes, the hand and the renderer.
        bool fullRoom;
        Vector2 nearBody;
        public void FrameAt(Vector2 chest,float height)
        {
            if (Count<2 || !(height>0)) return;
            fullRoom=true;
            var center=chest+new Vector2(Side*.445f*height*9f/16f,.4f*height);
            nearBody=new Vector2(Mathf.Clamp(center.x,.085f,.915f),Mathf.Clamp(center.y,.56f,.69f));
            Revision++;
        }
        // Anchor once at the seated eye line. The desk may now be behind us.
        public void FrameSeated(Vector2 head,float height,float yaw)
        {
            if (Count<2 || height<=0) return;
            fullRoom=true;
            float front=-Mathf.Sin(yaw*Mathf.Deg2Rad);
            nearBody=new Vector2(Mathf.Clamp(head.x+front*.34f*height*9f/16f,.085f,.915f),
                Mathf.Clamp(head.y-.115f*height,.15f,.86f));
            Revision++;
        }
        public Vector2 Project(float t)
        {
            if (fullRoom)
                return nearBody+Vector2.Scale(At(t),new Vector2(.094f,.16711f));
            float u=Place.x>1 ? 2-Mathf.Clamp(2-Place.x,.14f,.202f) : Mathf.Clamp(Place.x,.14f,.202f);
            return new Vector2(u,Mathf.Clamp(Place.y+.098f,.545f,.60f))+
                Vector2.Scale(At(t),new Vector2(.097f,.1724f));
        }
        public float Mark(int i) => arc[i];
        public void Clear()
        {
            Source=-1;
            Count=Side=0;
            settled=spent=raised=Active=false;
            Place=nearBody=default;
            fullRoom=false;
            Progress=energy=load=quiet=effort=visibility=blocked=link=confidence=Ease=SoftEyes=0;
            ResetLook();
        }

        public void Learn(int id,Vector2 place,Vector2[] outline,int side,float gain,float clarity,
            bool supported,bool complete,float strain)
        {
            if (id<0 || outline==null || outline.Length<2 || outline.Length>Capacity ||
                !(gain>0 && gain<=1 && clarity>.5f && clarity<=1) || Mathf.Abs(side)!=1 ||
                !(place.x>=0 && place.x<=2 && place.y>0 && place.y<1)) return;
            if (id!=Source || spent)
            {
                Clear();
                Vector2 min=outline[0],max=min;
                foreach (var v in outline)
                {
                    min=Vector2.Min(min,v);
                    max=Vector2.Max(max,v);
                }
                float size=Mathf.Max(max.x-min.x,max.y-min.y);
                if (!(size>.001f && size<5)) return;
                float length=0;
                for(int i=0;i<outline.Length;i++)
                {
                    shape[i]=(outline[i]-(min+max)*.5f)/size;
                    if (i>0) length+=Vector2.Distance(shape[i-1],shape[i]);
                    arc[i]=length;
                }
                if (!(length>0)) return;
                Count=outline.Length;
                travel=length;
                for(int i=1;i<Count;i++) arc[i]/=length;
                Source=id;
                Side=side;
                Revision++;
            }
            Place=place;
            settled=complete;
            raised|=supported;
            confidence=Mathf.Clamp01(confidence+gain*clarity);
            load=Mathf.Clamp01(load+gain*(.41f+.52f*Mathf.Clamp01(strain)));
            energy=Mathf.Clamp01(energy+gain*(.64f+.36f*clarity));
        }

        void ResetLook()
        {
            gaze=default;
            fovealSamples=0;
        }
        public void Witness(double now,long control,Vector2 aim,Vector2 eyes,Vector2 head)
        {
            if (!Active) return;
            if (epoch!=control) { ResetLook(); epoch=control; }
            gaze.Commit(now,aim,eyes,head,true);
            // A drawn line may pass exactly through the optical axis. There is
            // then no directional saccade to test. Require a stable fixation
            // in both measured channels, only for this internal trace.
            var ocular=new Vector2(eyes.x/11,eyes.y/7.5f);
            var neck=new Vector2(head.x/13.5f,head.y/8.5f);
            if (!(aim.sqrMagnitude<.12f && (ocular-aim).sqrMagnitude<.037f &&
                (neck-aim).sqrMagnitude<.09f)) { fovealSamples=0; return; }
            if (now<=fovealLast || now-fovealLast>.12) fovealSamples=0;
            if (fovealSamples++==0) fovealStart=now;
            fovealLast=now;
        }

        // Let go without credit for anything that has not yet been retraced.
        // A competing activity costs attention but does not refill this memory.
        public void Yield(bool revoke)
        {
            if (revoke) { Clear(); return; }
            if (Active) energy*=.65f;
            Active=false;
            visibility=quiet=SoftEyes=blocked=0;
            ResetLook();
        }

        public void Step(float dt,bool free,float arm,float curiosity,float fatigue,float absorption,float support=0)
        {
            if (!(dt>0 && dt<=.35f)) return;
            energy*=Mathf.Exp(-dt/52);
            link*=Mathf.Exp(-dt/6);
            Ease*=Mathf.Exp(-dt/3);
            if (!free) { Yield(false); return; }
            if (!Active) visibility=Mathf.MoveTowards(visibility,0,dt*.42f);
            if (spent || !settled || energy<.12f) { Active=false; SoftEyes=0; return; }
            // Eyes can disengage when the hold is over. Actual arm unloading
            // and competing impressions matter more than time since release.
            float still=1-Mathf.InverseLerp(.05f,.48f,arm);
            load=Mathf.MoveTowards(load,0,dt*still*(.19f+.12f*fatigue));
            float pull=energy*(.55f+.35f*absorption+.36f*curiosity);
            quiet=Mathf.Clamp01(quiet+dt*still*(.21f+.14f*curiosity));
            SoftEyes=Active ? 0 : Mathf.SmoothStep(0,1,quiet*2.5f)*Mathf.Clamp01(load*1.25f+.12f);
            // The full room hands back partial views; rehearsing a fragment
            // takes less commitment than reconstructing a completed study.
            float threshold=fullRoom ? Mathf.Lerp(.16f,.43f,confidence*confidence) : .43f;
            // A supported body lowers the effort of rehearsing an impression.
            // It cannot supply missing information or renew a spent trace.
            float relief=fullRoom ? Mathf.Clamp01(support)*still : 0;
            float cost=threshold+.32f*load+.14f*fatigue;
            if (!Active && quiet*pull>cost*Mathf.Lerp(1f,.43f,relief))
            {
                Active=true;
                SoftEyes=0;
                blocked=0;
                ResetLook();
            }
        }

        public Vector2 At(float t)
        {
            if (Count<2) return default;
            for (int i=1;i<Count;i++) if (t<=arc[i])
                return Vector2.Lerp(shape[i-1],shape[i],Mathf.InverseLerp(arc[i-1],arc[i],t));
            return shape[Count-1];
        }

        public bool Attend(double now,long control,float dt,float arm,float curiosity,bool stable)
        {
            if (!Active || !(dt>0 && dt<=.35f)) return false;
            bool looked=epoch==control && (gaze.TryConsume(now) ||
                fovealSamples>=3 && fovealLast-fovealStart>=.10 && now>=fovealLast && now-fovealLast<=.12);
            ResetLook();
            float engagement=Mathf.InverseLerp(.16f,.54f,arm);
            float work=stable && looked ? engagement : 0;
            effort+=dt*(.24f+.32f*engagement);
            blocked=work>.03f ? 0 : blocked+dt;
            if (blocked>3.5f || effort>6.8f)
            {
                spent=true;
                Active=false;
                return false;
            }
            if (work<=0) return false;
            visibility=Mathf.MoveTowards(visibility,1,dt*2.3f);
            // Larger distances in the same field take more work. Keep the
            // remembered shape legible even when its outline doubles back.
            float velocity=(.16f+.085f*curiosity+.07f*confidence)/Mathf.Clamp(travel/2.2f,1,1.42f);
            Progress=Mathf.Clamp01(Progress+dt*work*velocity);
            if (Progress<1) return false;
            Active=false;
            spent=true;
            Ease=confidence;
            link=energy;
            return true;
        }

        public float Affinity(int id,Vector2 point)
        {
            if (id==Source || Source<0) return 0;
            return link*(1-Mathf.SmoothStep(0,1,visibility))*
                (1-Mathf.SmoothStep(0,1,Vector2.Distance(Place,point)/.36f));
        }

        public void Offer(ref M18Plan p,Vector2 screenTarget)
        {
            if (!Active) return;
            var stroke=At(Progress);
            float strength=Recall;
            p=new M18Plan {
                Look=M18Focus.Horizon, FollowWithHead=true, HoldTravel=true,
                X=screenTarget.x, Y=screenTarget.y, Side=Side, Focus=M18Focus.Cue,
                Motive="recall",Result="none",
                Reach=(raised ? .79f : .68f)*(.79f+.21f*strength),
                Lift=.44f+.72f*stroke.y, Spread=.04f+.77f*Side*stroke.x,
                Depth=.41f+.4f*Side*stroke.x, Incline=.13f+.29f*(1-confidence),
                Bend=.12f+.34f*load
            };
        }
    }
}
#endif

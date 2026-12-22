#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Prefer an occupied work area to standing in a shared sightline.
    // This stores a place, not a return instruction or the previous action.
    public struct FamiliarPlace
    {
        float perch, weight;
        public void Visit(float x, bool clear, bool engaged, float dt)
        {
            if (!(x>=0 && x<=1 && dt>0 && dt<=.5f)) return;
            weight *= Mathf.Exp(-dt/42);
            if (!clear || !engaged) return;
            if (weight<.06f || Mathf.Abs(perch-x)>.08f)
            {
                perch=x;
                weight=0;
            }
            weight=Mathf.Min(1,weight+.36f*dt);
        }

        public float Prefer(float x, float overlap, float rest)
        {
            if (!(x>=0 && x<=1 && overlap>0)) return 0;
            float distance=perch-x;
            float cost=.25f+.63f*Mathf.Abs(distance)+.13f*(1-Mathf.Clamp01(rest));
            return Mathf.Abs(distance)>.077f && weight*Mathf.Clamp01(overlap)>cost ? distance : 0;
        }

        public float Association(float x,float span)
        {
            if (!(span>0 && x>=0 && x<=1)) return 0;
            return weight*(1-Mathf.SmoothStep(0,1,Mathf.Abs(perch-x)/span));
        }
        public void Depart() => weight=0;
    }

    // A short-lived question about a visible change. The source supplies
    // evidence, never an instruction to turn, walk or release a held object.
    public sealed class PassingInterest
    {
        public Vector2 Point { get; private set; }
        public bool Pending { get; private set; }
        float salience, age, quiet, fatigue;
        public bool Settled => Pending && quiet >= .43f;

        public void Clear()
        {
            Pending=false;
            Point=Vector2.zero;
            salience=age=quiet=fatigue=0;
        }

        public void Leave()
        {
            if (!Pending) return;
            Clear();
            fatigue=1;
        }

        public void Tick(float dt, bool visible)
        {
            if (!(dt>0 && dt<1)) { Clear(); return; }
            fatigue=Mathf.Max(0,fatigue-dt/22);
            if (!Pending) return;
            quiet+=dt;
            age+=dt;
            if (!visible || age>=22) Leave();
        }

        public void Notice(Vector2 point,float change)
        {
            if (!(change>0 && change<=1 && point.x>=0 && point.x<=1 && point.y>=0 && point.y<=1)) return;
            var travel=Pending ? Vector2.Distance(point,Point) : 0;
            Point=point;
            Pending=true;
            salience=Mathf.Clamp01(Mathf.Max(change,salience)+Mathf.Min(.28f,3*travel));
            quiet=age=0;
        }

        public float Value(float curiosity,float rest)
        {
            if (!Settled) return 0;
            return Mathf.Clamp01((salience+.23f*Mathf.Clamp01(curiosity)-.2f*Mathf.Clamp01(rest))*
                (1-.85f*fatigue)*Mathf.Clamp01((22-age)/14));
        }

        // Coarse desktop coordinates are top-down across the primary stage.
        // The shared opening is displayed in its original physical position.
        public static bool TryProject(Rect frame, Vector2 screen, Vector2 point, out Vector2 uv)
        {
            uv=default;
            if (!(frame.width>0 && frame.height>0 && screen.x>0 && screen.y>0)) return false;
            float x=(point.x*screen.x-frame.xMin)/frame.width;
            float y=1-(point.y*screen.y-frame.yMin)/frame.height;
            if (!(x>.34f && x<.759f && y>.305f && y<.875f)) return false;
            uv=new Vector2(x,y);
            return true;
        }
    }
}
#endif

#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Field manipulation, independent of the shape and name of its payload.
    // A request expires unless the local embodied controller renews it.
    public sealed class StudyLift
    {
        public int Payload { get; private set; } = -1;
        public float Amount { get; private set; }
        public float Intensity => Mathf.SmoothStep(0,1,Amount*3);
        public Vector2 Position { get; private set; }
        public float Turn { get; private set; }
        public float Roll { get; private set; }
        public float Stability { get; private set; }
        public int Side { get; private set; }
        int requested = -1, direction;
        float force, until, velocity, phase;
        Vector2 goal;
        public void Request(int id,int side,float strength,float now)
        {
            requested=id;
            direction=side;
            force=Mathf.Clamp01(strength);
            until=now+.48f;
        }
        public void Release() => requested=-1;
        public void Reset()
        {
            Payload=requested=-1;
            velocity=Amount=Stability=phase=Roll=Turn=0;
        }
        public void Advance(float now,float dt,Vector2 origin,Vector2 palm,Vector2 head,
            float arm,bool control)
        {
            dt=Mathf.Clamp(dt,0,.08f);
            bool want=control && requested>=0 && now<until && force>.08f &&
                (direction==1 || direction==-1);
            if (Payload<0)
            {
                if (!want || arm<.34f) return;
                Payload=requested;
                Side=direction;
                phase=0;
                goal=origin;
            }
            bool upheld=want && requested==Payload && Side==direction && arm>.24f;
            // The palm locates the reading space, but wrist tremor must not shake the page.
            if (upheld)
            {
                Vector2 to=new Vector2(head.x+Side*Mathf.Clamp((palm.x-head.x)*Side+.057f,.086f,.124f),
                    Mathf.Clamp(palm.y+.097f,head.y-.062f,head.y-.018f));
                to.x=Mathf.Clamp(to.x,.06f,.94f);
                goal=Vector2.Lerp(goal,to,Amount<.12f ? 1 : 1-Mathf.Exp(-dt*4.1f));
            }
            float span=Vector2.Scale(origin-goal,new Vector2(1.77778f,1)).magnitude;
            float rate=(upheld ? .65f+.25f*force : 1.02f)/(1.08f+1.24f*span);
            velocity=Mathf.MoveTowards(velocity,upheld ? rate : -rate,dt*3.4f);
            Amount=Mathf.Clamp01(Amount+dt*velocity);
            if (Amount>=1) velocity=Mathf.Min(0,velocity);
            if (Amount<=0 && !upheld) { Reset();return; }
            phase+=dt;
            float u=Mathf.SmoothStep(0,1,Amount);
            float arch=4*u*(1-u);
            Position=Vector2.Lerp(origin,goal,u)+Vector2.up*(arch*(.046f+span*.067f)
                +.0021f*u*Mathf.Sin(phase*2.6f));
            Turn=Mathf.Lerp(Turn,38*(.84f-force)+7*Mathf.Sin(phase*1.5f)*u,1-Mathf.Exp(-dt*4));
            Roll=Side*(11*arch+2.8f*u+1.1f*u*Mathf.Sin(phase*1.95f));
            Stability=upheld && Amount>.988f && Mathf.Abs(velocity)<.12f ?
                Mathf.MoveTowards(Stability,1,dt*3.6f) : 0;
        }
    }
}
#endif

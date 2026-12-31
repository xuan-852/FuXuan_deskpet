#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;

// World metres. A light tracks a moving rest point until displaced. Its
// subsequent velocity is independent of both the camera and the shape.
public sealed class R43Flight
{
    public struct Light
    {
        public Vector3 Position, Velocity;
        public float Freedom, Charge, Excursion, TouchDistance;
        internal bool Placed;
        internal Vector3 PreviousHome;
    }

    public struct Input
    {
        public Vector3 Tip, Velocity;
        public float Dt;
        public bool Touch;
        public Vector3 Wind;
        public float Front;

        public float GustAt(Vector3 p)
        {
            if(Wind.sqrMagnitude<.000001f) return 0;
            float s=(Vector3.Dot(p,Wind.normalized)-Front)/.68f;
            float w=Max(0,1-s*s);
            return w*w;
        }
    }

    public const float Influence=.176f;
    public struct Contact
    {
        int handle, hand, stamp;
        bool held;
        Vector3 previous;

        // Pose receipt and the original swivel must both agree. Neither
        // residual heat nor a stationary finger imparts velocity.
        public Vector3 Read(int frame,int id,int side,Vector3 tip,float dt,bool valid,bool moved)
        {
            valid &= dt>0 && dt<=.06001f && tip.sqrMagnitude<1e8f && id>=0 && side!=0;
            var delta=tip-previous;
            bool ok=valid && moved && held && frame==stamp+1 && id==handle &&
                side==hand && delta.magnitude<=1.38f*dt+.004f;
            stamp=frame;hand=side;handle=id;previous=tip;held=valid;
            return ok?Vector3.ClampMagnitude(delta/dt,1.38f):Vector3.zero;
        }
    }

    public static bool Advance(ref Light l,Vector3 home,Vector3 eddy,float mobility,
        float patience,bool pinned,in Input input,out float wind)
    {
        float dt=input.Dt;
        wind=0;
        if(!l.Placed || pinned || !(dt>0 && dt<=.061f))
        {
            l=new Light { Position=home, PreviousHome=home, Placed=true };
            return false;
        }
        // A detached light stays in world space. After recapture its
        // remaining offset decays in the moving frame of the display.
        if(l.Excursion<.0001f) l.Position=home;
        else l.Position+=(home-l.PreviousHome)*(1-SmoothStep(0,1,Clamp01(l.Freedom*3.7f)));
        l.PreviousHome=home;
        Vector3 rel=l.Position-input.Tip;
        float near=input.Touch?Clamp01(1-rel.sqrMagnitude/(Influence*Influence)):0;
        bool touched=near>.001f && input.Velocity.sqrMagnitude>.000064f;
        l.TouchDistance=touched?rel.magnitude:0;
        wind=input.GustAt(l.Position);
        if(touched)
        {
            // Transfer tangential travel to neighbours. Each light carries
            // its energy beyond contact and has its own release threshold.
            var push=input.Velocity*(1.7f+2.6f*mobility);
            push+=rel.normalized*Min(.38f,1.24f*input.Velocity.magnitude);
            float coupling=1-Exp(-dt*(10+32*mobility)*near);
            l.Velocity=Vector3.Lerp(l.Velocity,push,coupling);
            l.Charge=Max(l.Charge,Min(1,.36f+near));
            l.Freedom=Max(l.Freedom,near*(.55f+1.13f*patience)*(.45f+.70f*mobility));
        }
        if(wind>0)
        {
            // A travelling front. Dense roots lean, lighter motes break away.
            float response=wind*(.018f+mobility*mobility*mobility*1.23f);
            l.Velocity+=(input.Wind*(.36f+.28f*mobility)-l.Velocity)*(1-Exp(-dt*6*response));
            l.Freedom=Max(l.Freedom,response*(.29f+1.95f*patience));
            l.Charge=Max(l.Charge,Min(1,response));
        }
        l.Charge*=Exp(-1.32f*dt);
        l.Freedom=Max(0,l.Freedom-dt);
        if(l.Freedom<=0 && l.Excursion<.0001f && l.Velocity.sqrMagnitude<.000001f)
        {
            l.Position=home;l.Velocity=Vector3.zero;l.Excursion=0;
            return touched;
        }
        float loose=SmoothStep(0,1,Clamp01(l.Freedom*3.7f));
        Vector3 drift=eddy*(.27f+.48f*mobility)+Vector3.up*(.09f+.16f*patience);
        float k=Lerp(6+13*(1-mobility),.025f,loose);
        float drag=Lerp(1.65f*Sqrt(k)+.53f,1.43f,loose);
        float sub=dt*.5f;
        for(int j=0;j<2;j++)
        {
            l.Velocity+=sub*((home-l.Position)*k+drift*loose);
            l.Velocity=Vector3.ClampMagnitude(l.Velocity/(1+sub*drag),1.36f);
            l.Position+=sub*l.Velocity;
        }
        l.Excursion=(l.Position-home).magnitude;
        // Rejoin only after settling. Avoid inheriting an accumulated
        // camera/flower displacement when the subject is moving.
        if(l.Freedom<=0 && l.Excursion<.005f && l.Velocity.sqrMagnitude<.0025f)
        {
            l.Position=home;l.Excursion=0;l.Velocity=Vector3.zero;
        }
        return touched;
    }
}
#endif

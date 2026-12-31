#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;

// Normalised movement progress only. The destination is supplied again by
// the current world every frame. Nothing here knows the time of a gust.
public sealed class R44Arc
{
    public int Side {get; private set;}
    public bool Returning {get; private set;}
    public bool Live => Side!=0 && !Returning;
    public float Progress {get; private set;}
    public float Arrival {get; private set;}
    public float Cup {get; private set;}
    public float Gather {get; private set;}
    public Vector3 Point {get; private set;}
    public bool Start {get; private set;}
    public bool Release {get; private set;}
    public bool Rejoined {get; private set;}
    float span, gentleness;
    Vector3 velocity;
    public void Clear()
    {
        Side=0; Returning=Start=Release=Rejoined=false;
        gentleness=0;
        Progress=Arrival=Cup=Gather=span=0;
        Point=velocity=default;
    }

    public static float Ease(float t)
    {
        t=Clamp01(t);
        return t*t*t*(10+t*(6*t-15));
    }

    public void Step(int wanted,Vector3 goal,Vector3 last,Vector3 home,float scale,
        bool freeLight,bool contact,float dt,bool observing=false,bool available=true)
    {
        Start=Release=Rejoined=false;
        if(!(dt>0 && dt<=.075f && scale>.16f && scale<1f && last.sqrMagnitude<1e8f &&
             home.sqrMagnitude<1e8f))
        { Clear();return; }
        if(!(goal.sqrMagnitude<1e8f) || Abs(wanted)!=1) wanted=0;
        if(!available) wanted=0;
        // A *new*, currently authorised reach can take up the arm
        // wherever its prior return has arrived. This grants no receipt.
        Rejoined=Returning && wanted==Side && wanted!=0;
        if((Side==0 && wanted!=0) || Rejoined)
        {
            Side=wanted; Start=true; Returning=false;
            Cup=Gather=gentleness=0;
            float travel=Vector3.Distance(last,goal)/scale;
            span=Clamp(.38f+.244f*travel+.072f*Max(0,(goal.y-last.y)/scale),.48f,.89f);
            Progress=0;
            Point=goal;
            velocity=Vector3.zero;
        }
        if(Side==0) return;
        if(!Returning && wanted!=Side)
        {
            // Remove the objective immediately. Only the admitted body
            // geometry may survive the change of authority.
            Returning=Release=true;
            float travel=Vector3.Distance(last,home)/scale;
            span=Clamp(.43f+(.37f+.17f*(1-Cup)*Gather)*travel,.51f,1.21f);
            Point=velocity=default;
            Progress=0;
        }
        // A visible subject in motion sustains readiness briefly while
        // the hand keeps lowering. No goal, pad lock or perpetual hold.
        if(Returning && !available) span=Min(span,.54f);
        bool inspect=Returning && observing && available && gentleness<.68f;
        if(inspect) gentleness+=dt;
        Progress=Min(1,Progress+(inspect?.29f:1f)*dt/span);
        if(Returning)
        {
            if(Progress>=1) Clear();
            return;
        }
        Arrival=Ease(Progress);
        // A confirmed tangent is a stroke along the surface. Transport
        // the fingers along it instead of jumping to its far end.
        float pace=contact?(freeLight?.32f:.205f):1.35f;
        float lag=contact?(freeLight?.054f:.092f):.063f;
        var next=Vector3.SmoothDamp(Point,goal,ref velocity,lag,pace,dt);
        Point=Vector3.MoveTowards(Point,next,pace*dt);
        Cup=Lerp(Cup,freeLight?1:0,1-Exp(-dt/.155f));
        Gather=Lerp(Gather,contact?1:0,1-Exp(-dt/.15f));
    }
}
#endif

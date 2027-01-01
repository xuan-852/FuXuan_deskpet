#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;

// Collect with a short-range brush, then operate on a free, rigid light field.
// All distances in metres. The field receives measured poses, never desired IK.
public sealed class R40Orbit
{
    public enum Task { Gather, Approach, Stroke, Open, Show, Rest }
    public const float Small=.15f, Influence=.064f;
    const float Unit=R39Canvas.Radius/Influence;
    readonly int sign;
    readonly int supportSide, exhibitSide;
    readonly R39Canvas ink;
    readonly int samples;
    Vector3 lastTip, omega, drift;
    bool continuous;
    int lastFrame=-1;
    float arc, quality, speed, noWork, approachDistance=float.MaxValue;
    float sweepStart;
    int attempts;
    bool interrupted;
    void Reacquire()
    {
        arc=Opened=noWork=0;
        approachDistance=float.MaxValue;
        Radius=Small;
        State=++attempts>4?Task.Rest:Task.Approach;
    }
    public Task State { get; private set; }
    public Vector3 Hub { get; }
    public Vector3 Centre { get; private set; }
    public float Radius { get; private set; }=Small;
    public Quaternion Attitude { get; private set; }=Quaternion.identity;
    public Vector3 Spin => omega;
    public Vector3 Impulse { get; private set; }
    public int Count => ink.Count;
    public int Total => samples;
    public int Added { get; private set; }
    public int Retries => ink.Retries;
    public int Target => ink.Target;
    public float Angle => arc;
    public bool Contact { get; private set; }
    public float Opened { get; private set; }
    public float Travel { get; private set; }
    public float Energy => Mathf.Clamp01(.15f+.62f*Mathf.Sqrt(Count/(float)samples)+quality);
    internal bool[] Lit => ink.Mask;

    public R40Orbit(Vector3[] local,Vector3 hub,bool reverse) : this(local,hub,reverse,1,0) { }

    public R40Orbit(Vector3[] local,Vector3 hub,bool reverse,int supportSide,int exhibitSide)
    {
        if(supportSide!=1 && supportSide!=-1) throw new ArgumentOutOfRangeException(nameof(supportSide));
        if(exhibitSide < -1 || exhibitSide > 1) throw new ArgumentOutOfRangeException(nameof(exhibitSide));
        this.supportSide=supportSide;
        this.exhibitSide=exhibitSide;
        if (local==null || local.Length==0) throw new ArgumentException("Empty light volume");
        sign=reverse?-1:1;
        Centre=Hub=hub;
        samples=local.Length;
        var scaled=new Vector3[samples];
        for(int i=0;i<samples;i++)
        {
            if(!(local[i].sqrMagnitude<=1.0001f)) throw new ArgumentException("Outside unit sphere");
            scaled[i]=local[i]*(Small*Unit);
        }
        ink=new R39Canvas(scaled);
    }

    // Stroke on the pen-side meridian. The moving target depends on the
    // measured angular travel, so a missed stroke cannot run ahead in time.
    Vector3 Rim(float angle)
    {
        float a=sign*(angle-.91f);
        return Hub+new Vector3(-supportSide*.130f*Mathf.Cos(a),.133f*Mathf.Sin(a),-.076f);
    }
    public bool Working => State!=Task.Show && State!=Task.Rest;
    public bool WantsPen => Working && (State!=Task.Gather || ink.Target>=0);
    public Vector3 Goal
    {
        get
        {
            switch(State)
            {
                case Task.Gather: return Hub+ink.Goal/Unit;
                case Task.Approach: return Rim(0);
                case Task.Stroke: return Rim(Mathf.Min(2.3f,arc+1.15f));
                case Task.Open: return Hub+new Vector3(-supportSide*.54f,.04f+sign*.075f,-.135f);
                default: return Centre;
            }
        }
    }

    public void Observe(int frame,Vector3 tip,Vector3 support,bool allowed,bool solved,float dt,
        Vector3 display,float displayRadius)
    {
        if (frame<=lastFrame) return;
        lastFrame=frame;
        dt=Mathf.Clamp(dt,0,.06f);
        Contact=false;
        Added=0;
        Impulse=Vector3.zero;
        quality*=Mathf.Exp(-dt*4.3f);
        if (State==Task.Rest) return;
        if (!allowed || !(tip.sqrMagnitude<1e8f) || !(support.sqrMagnitude<1e8f))
        {
            continuous=false;
            // An interrupted outward reach is no longer a valid release.
            // The idle pose can have a larger span than the deliberate cast.
            if(!interrupted && (State==Task.Stroke || State==Task.Open)) Reacquire();
            interrupted=true;
            if(State==Task.Gather) ink.Observe(frame,Vector3.zero,false,false,dt);
            return;
        }
        interrupted=false;
        if (State==Task.Gather)
        {
            Vector3 lead=support-Hub;
            bool held=lead.y>-.23f && lead.y<-.065f && Mathf.Abs(lead.x)<.125f && Mathf.Abs(lead.z)<.13f;
            // The whole tool leaving the volume gives no evidence that any
            // individual sample is unreachable. Preserve the target and mask
            // while the arm returns, with a separate bounded abandon time.
            bool outside=(tip-Hub).sqrMagnitude>(Small+Influence)*(Small+Influence);
            noWork=outside?noWork+dt:0;
            if(noWork>12f) { State=Task.Rest; return; }
            Added=ink.Observe(frame,(tip-Hub)*Unit,held && (solved || ink.Target<0),held,outside?0:dt);
            Contact=Added>0;
            if(Contact) quality=.23f;
            if(ink.Exhausted) State=Task.Rest;
            else if(ink.Done) { State=Task.Approach; noWork=0; }
        }
        else if (State==Task.Show)
        {
            // Exhibit in the requested free space. No pose attachment and no
            // animation clock: only a validated cast releases this constraint.
            var delta=display-Hub;
            if (!(delta.sqrMagnitude < 9) || !(displayRadius>=Small && displayRadius<=.84f) ||
                exhibitSide!=0 && delta.x*exhibitSide<=0)
            { State=Task.Rest; return; }
            // Route a change of depth around the shoulder, never through
            // the head, before returning to the requested lateral position.
            var now=Centre-Hub;
            var waypoint=display;
            int outward=exhibitSide!=0?exhibitSide:1;
            if(exhibitSide!=0)
            {
                // Expand behind the advancing edge, not over the face.
                // On rigs with only one calibrated pen, the field first
                // crosses the chest as a compact, low, foreground light.
                float lateral=exhibitSide*(Centre.x-Hub.x+.173f*supportSide);
                float clear=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.25f,.84f,lateral));
                displayRadius=Mathf.Lerp(.212f,displayRadius,clear);
                if(exhibitSide!=supportSide)
                {
                    waypoint.y-=.094f*(1-clear);
                    waypoint.z-=.12f*(1-clear);
                }
            }
            if(Mathf.Abs(delta.z-now.z)>.28f && Mathf.Max(delta.z,now.z)>.48f)
            {
                waypoint.x=Hub.x+outward*.78f;
                if(now.x*outward<.59f) waypoint.z=Centre.z;
            }
            Centre=Vector3.SmoothDamp(Centre,waypoint,ref drift,.95f,.72f,dt);
            Radius=Mathf.SmoothDamp(Radius,displayRadius,ref speed,.92f,.38f,dt);
        }
        else if (solved)
        {
            noWork+=dt;
            if(State==Task.Approach)
            {
                float d=Vector3.Distance(tip,Goal);
                if(d<approachDistance-.004f) { approachDistance=d; noWork=0; }
                if(d<.032f)
                {
                    State=Task.Stroke;
                    noWork=0;
                    sweepStart=Theta(tip);
                    arc=0;
                }
            }
            else if(State==Task.Stroke && continuous && dt>.0001f)
            {
                var offset=tip-Hub;
                var move=tip-lastTip;
                float distance=offset.magnitude;
                var arm=offset.normalized;
                // Conservation of direction, not a force simulation. No torque
                // from a radial push, a teleport, an idle pen or a stale sample.
                if (Mathf.Abs(distance-Small)<.058f && move.magnitude<1.4f*dt+.002f)
                {
                    Impulse=Vector3.Cross(arm,move)*(1.05f/Small);
                    omega=Vector3.ClampMagnitude(omega+Impulse,2.1f);
                    Contact=Impulse.magnitude>.0005f;
                    if (Contact) quality=.24f;
                    float angle=sign*Mathf.DeltaAngle(sweepStart,Theta(tip))*Mathf.Deg2Rad;
                    if (angle>arc+.003f) { arc=angle; noWork=0; }
                    if(arc>1.42f && omega.magnitude>.45f) { State=Task.Open;noWork=0; }
                }
                if (noWork>2.1f && arc<1.42f) Reacquire();
            }
            else if(State==Task.Open)
            {
                float span=Vector3.Distance(support,tip);
                bool lifted=tip.y>Hub.y-.18f && tip.z<Hub.z+.055f && support.y>Hub.y-.24f;
                if(lifted && continuous)
                    Opened=Mathf.Max(Opened,Mathf.InverseLerp(.28f,.54f,span));
                Radius=Small+.062f*Opened;
                if (Opened>.96f && lifted && supportSide*(tip.x-Hub.x)<-.32f && omega.magnitude>.1f)
                    State=Task.Show;
            }
            if (noWork>7) State=Task.Rest;
        }
        continuous=solved;
        lastTip=tip;
        float turn=omega.magnitude*dt;
        if(turn>1e-7f)
        {
            Attitude=(Quaternion.AngleAxis(turn*Mathf.Rad2Deg,omega.normalized)*Attitude).normalized;
            Travel+=turn;
            omega*=Mathf.Exp(-dt*(Working?.34f:.025f));
        }
    }
    float Theta(Vector3 tip) => Mathf.Atan2(tip.y-Hub.y,supportSide*(Hub.x-tip.x))*Mathf.Rad2Deg;
}
#endif

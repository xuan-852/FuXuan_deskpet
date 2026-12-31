#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;

// A short lived, world-space subject. No scene clock, wind schedule,
// model bones, or flower indices enter the attention calculation.
public sealed class R44Follow
{
    public struct Point
    {
        public int Id;
        public Vector3 P, V;
        public float Light, Separation, Outward, Radiance;
        public bool Visible;
    }
    public struct Observer
    {
        public Vector3 Eye, Ray, Centre;
        public R42Reach.Arm Left, Right;
        public float Yaw;
        public bool Still, Owns, Eyes, Available;
        public int Hand;
        public bool Applied;
        public R42Reach.Arm Arm(int side)=>side>0?Left:Right;
    }

    public int Id { get; private set; }=-1;
    public int Side { get; private set; }
    public bool Following=>Id>=0;
    public bool Landed=>Side!=0 && landed;
    public bool Seen { get; private set; }
    public bool Departed { get; private set; }
    public Vector3 Fix { get; private set; }
    public Vector3 Goal { get; private set; }
    public Vector3 Tip { get; private set; }
    public float Dwell { get; private set; }
    public float Error { get; private set; }
    public float Distance { get; private set; }
    public float Margin { get; private set; }
    public float Hold { get; private set; }
    public int Frame { get; private set; }=-1;
    public bool Launched { get; private set; }
    public int Count {get;private set;}
    public int Landings {get;private set;}

    int aligned;
    bool landed,spent;
    float age,offer,miss,blocked,settled,occluded;
    Vector3 rest;

    public void Cancel()
    {
        if(Following) spent=true;
        Id=-1;
        Side=aligned=0;
        Dwell=Hold=miss=offer=age=blocked=occluded=0;
        Seen=landed=Launched=Departed=false;
        Error=180;Distance=9;Margin=-1;
        Goal=Tip=Fix=rest=default;
    }

    static bool Finite(Vector3 p)=>p.sqrMagnitude<1e8f;
    public static bool InView(in Point p,in Observer o,bool current)
    {
        var rel=p.P-o.Eye;
        if(!(p.Id>=0 && p.Visible && p.Light>.035f && p.Separation>(current?.055f:.118f)
            && rel.sqrMagnitude>.034f && rel.sqrMagnitude<3.25f && p.V.sqrMagnitude<3f &&
            Finite(o.Centre) && DotFront(rel,o.Yaw)>(current?.06f:.26f))) return false;
        return !o.Eyes || Vector3.Dot(rel.normalized,o.Ray.normalized)>(current?.15f:.45f);
    }
    static float DotFront(Vector3 v,float yaw)
        =>Vector3.Dot(Quaternion.Euler(0,yaw,0)*Vector3.back,v.normalized);

    // The same pad must be able to reach a short projection and the
    // present sample. A fast receding particle can still be watched.
    static float Room(R42Reach.Arm arm,Vector3 p,Vector3 v)
        =>Min(arm.Margin(p,Vector3.zero),arm.Margin(p+.44f*v,Vector3.zero));

    static float Comfort(R42Reach.Arm arm,Vector3 start,Vector3 end)
    {
        float margin=Min(arm.Margin(Vector3.Lerp(start,end,.34f),Vector3.zero),
            arm.Margin(end,Vector3.zero));
        return InverseLerp(-.05f,.109f,margin);
    }

    public static float Rate(in Point p,in Observer o)
    {
        if(!o.Eyes || !InView(in p,in o,false) || p.Outward<-.085f) return -1;
        // Compare the visible opening now and after the eyes and pad
        // could arrive. A point passing through the face is hard to read.
        float speed=p.V.magnitude;
        var d=p.P-o.Eye;
        float notice=Clamp01(Vector3.Dot(d.normalized,o.Ray.normalized));
        float ahead=Lerp(.89f,1.14f,1-notice);
        var lead=p.P+ahead*p.V;
        var rel=lead-o.Eye;
        float projected=Abs(rel.x);
        if(rel.x*d.x<=0) projected=0;
        float open=InverseLerp(.105f,.24f,projected);
        float front=InverseLerp(.14f,.63f,DotFront(rel,o.Yaw))*InverseLerp(.026f,.15f,-rel.z);
        float altitude=1-InverseLerp(.09f,.34f,Abs(rel.y+.060f));
        float spacing=new Vector2(lead.x-o.Centre.x,lead.y-o.Centre.y).magnitude;
        float clear=InverseLerp(.20f,.48f,spacing);
        float room=Max(Comfort(o.Left,p.P,lead),Comfort(o.Right,p.P,lead));
        float reachable=room*front*open*altitude;
        float motion=InverseLerp(.105f,.32f,p.Separation);
        float calm=1-InverseLerp(.12f,.54f,speed);
        return .08f*Clamp01(p.Light)+.10f*motion+.075f*notice+.09f*open+
            .06f*altitude+.19f*clear+.12f*calm+.68f*reachable+.35f*p.Radiance;
    }

    // An already visible, bright, detached subject can justify watching
    // even if its forecast has no comfortable point of interception.
    static bool WorthWatching(in Point p,in Observer o)
    {
        float rank=Rate(in p,in o);
        if(rank<0) return false;
        float detached=InverseLerp(.118f,.31f,p.Separation);
        float alignment=Clamp01(Vector3.Dot((p.P-o.Eye).normalized,o.Ray.normalized));
        return rank>=.54f || detached*Clamp01(p.Light)*alignment>.52f;
    }

    int BestHand(in Point p,in Observer o)
    {
        float best=-1;
        int arm=0;
        for(int i=-1;i<=1;i+=2)
        {
            var a=o.Arm(i);
            float room=Room(a,p.P,p.V);
            var lead=p.P+.40f*p.V;
            if(Abs(lead.x-o.Eye.x)<.117f || lead.z>o.Eye.z-.033f || p.Outward<-.12f) continue;
            var delta=lead-a.Shoulder;
            var local=Quaternion.Euler(0,-o.Yaw,0)*delta;
            if(!(room>.002f && delta.magnitude>.16f && local.z<-.08f &&
                local.x*i>-.25f && delta.y>-.30f && delta.y<.375f)) continue;
            float speed=p.V.magnitude;
            if(speed>.62f || Vector3.Dot(delta.normalized,p.V)>.26f) continue;
            float score=room-.31f*Abs(local.x)-.20f*Vector3.Distance(a.Pad,p.P);
            if(score>best) {best=score;arm=i;}
        }
        return arm;
    }

    // One identity per disturbance. Observing a settled field rearms the
    // detector. Losing permission cannot turn an old mark into a new bid.
    public void Update(int frame,float dt,in Observer o,in Point p,bool quiet)
    {
        if(frame<=Frame) return;
        bool continuous=Frame<0 || frame==Frame+1;
        Frame=frame;
        Launched=false;
        if(!continuous || !o.Owns || !(dt>0 && dt<=.10f) || !Finite(o.Eye))
        { Cancel();return; }
        // Gaze can follow a fresh sample through a slow render. The
        // tighter 60 ms hand receipt cannot be reused across such a gap.
        if(dt>.06001f)
        {
            if(Side!=0) {Cancel();return;}
            Dwell=0;aligned=0;Seen=false;
            if(!Following || p.Id!=Id || !InView(in p,in o,true) || !o.Available)
            {Cancel();return;}
            Fix=p.P;
            Error=o.Eyes?Vector3.Angle(o.Ray,p.P-o.Eye):180;
            return;
        }
        settled=quiet?settled+dt:0;
        if(quiet && settled>.21f) spent=false;
        if(!Following)
        {
            if(spent || !o.Available || !o.Still || quiet || !o.Eyes ||
                !WorthWatching(in p,in o))
            {offer=0;return;}
            // Allow the front edge to separate before comparing candidates.
            offer+=dt;
            if(offer<.39f) return;
            Id=p.Id;
            Count++;
        }
        if(p.Id!=Id || !o.Available || !InView(in p,in o,true) || (age+=dt)>5.5f)
        {Cancel();return;}
        Fix=p.P;
        Error=o.Eyes && o.Ray.sqrMagnitude>.01f?Vector3.Angle(o.Ray,p.P-o.Eye):180;
        occluded=o.Eyes?0:occluded+dt;
        if(occluded>.24f) { Cancel();return; }
        if(Error<11)
        {
            Dwell+=dt;aligned++;
            if(Dwell>=.135f && aligned>=4) Seen=true;
        }
        else {Dwell=0;aligned=0;}
        if(Departed)
        {
            Distance=9; Margin=-1; Goal=Tip=default;
            return;
        }
        if(Side==0)
        {
            if(!Seen || !o.Still || Error>=13 || Dwell<.10f || age<.235f) return;
            Side=BestHand(in p,in o);
            if(Side==0) return;
        }
        var arm=o.Arm(Side);
        Tip=arm.Pad;
        Distance=Vector3.Distance(Tip,p.P);
        Margin=arm.Margin(p.P,Vector3.zero);
        bool confirmed=o.Applied && o.Hand==Side;
        if(!o.Still || !Finite(Tip) || Margin<-.045f || (o.Hand!=0 && o.Hand!=Side))
        {Cancel();return;}
        blocked=Error>23?blocked+dt:0;
        if(blocked>.23f || (!landed && (miss+=dt)>2.05f)) {Cancel();return;}
        if(!landed)
        {
            Goal=p.P+p.V*Clamp(Distance*.58f,.048f,.27f);
            if(!confirmed || Distance>.033f || Error>13) return;
            landed=true;Landings++;
            rest=Tip;
        }
        if(!confirmed || Distance>.071f) {Cancel();return;}
        Hold+=dt;
        // Lift only as far as the current span and the gaze allow.
        var toward=o.Eye-rest;
        var buoyancy=Vector3.ClampMagnitude(.34f*toward,.12f);
        Goal=rest+buoyancy*SmoothStep(0,1,Hold/.62f);
        if(Hold>.80f)
        {
            Launched=Departed=true;
            landed=false;
            Side=0;
        }
    }
}
#endif

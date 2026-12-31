#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;

// The sensor reads the same array that will be submitted to the camera.
// One read-only snapshot goes to attention. Only the acknowledged fingertip
// can exchange momentum with a detached light.
internal sealed partial class R41Bloom
{
    internal bool HasField44=>field!=null;

    internal R44Follow.Point Choose44(int keep,in R44Follow.Observer o,bool[] lit,
        Camera camera,Vector3 shift,out bool quiet)
    {
        var result=new R44Follow.Point {Id=-1};
        quiet=true;
        if(field==null || !field.Initialized || !camera) return result;
        float highest=-1;
        int begin=keep<0?0:keep,end=keep<0?field.Lights.Length:Min(keep+1,field.Lights.Length);
        for(int i=begin;i<end;i++)
        {
            ref var light=ref field.Lights[i];
            ref var seed=ref field.Seeds[i];
            if(seed.Fixed || !lit[seed.Site] || !light.Placed || !(light.Excursion>.055f)) continue;
            quiet=false;
            if(keep<0 && (!o.Available || !o.Still || light.Excursion<.118f)) continue;
            var p=new R44Follow.Point {Id=i,P=light.Position,V=light.Velocity,
                Radiance=R44Float.Intensity(seed.Float,in light),
                Outward=Vector3.Dot(light.Velocity,(light.Position-light.PreviousHome).normalized),
                Separation=light.Excursion,Light=Max(.65f*light.Charge,seed.Light),Visible=true};
            float rank=keep<0?R44Follow.Rate(in p,in o):1;
            if(rank<=highest) continue;
            var v=camera.WorldToViewportPoint(p.P-shift);
            if(!(v.z>0 && v.x>.025f && v.x<.975f && v.y>.035f && v.y<.965f)) continue;
            highest=rank;
            result=p;
        }
        return result;
    }

    internal void Receive44(R44Follow follow,float dt)
    {
        if(field==null) return;
        bool live=follow!=null && follow.Following;
        if(live)
        {
            field.Solitary=follow.Id;
            field.Bloom=MoveTowards(field.Bloom,1,dt*4.3f);
        }
        else
        {
            field.Bloom=MoveTowards(field.Bloom,0,dt*3.4f);
            if(field.Bloom<=0) field.Solitary=-1;
        }
        if(!live || !(follow.Landed || follow.Launched)) return;
        ref var l=ref field.Lights[follow.Id];
        R44Landing.Exchange(ref l,follow.Tip,follow.Launched,dt);
    }
}

public static class R44Landing
{
    // A soft cushion around the committed pad. This cannot pull a distant
    // mote into range. Never write a point directly to a bone position.
    public static void Exchange(ref R43Flight.Light l,Vector3 pad,bool depart,float dt)
    {
        if(!(dt>0 && dt<=.06001f && (pad-l.Position).sqrMagnitude<=.071f*.071f)) return;
        var gap=pad+Vector3.up*.013f-l.Position;
        var delta=Vector3.ClampMagnitude(gap*13f,.52f);
        l.Velocity=Vector3.Lerp(l.Velocity,delta,1-Exp(-dt*26));
        l.Charge=1;
        l.Freedom=Max(l.Freedom,depart?.62f:.30f);
        if(depart)
            l.Velocity=Vector3.ClampMagnitude(.55f*l.Velocity+Vector3.up*.35f+
                Vector3.ClampMagnitude(l.PreviousHome-l.Position,.18f),.56f);
    }
}
#endif

#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using static UnityEngine.Mathf;

internal sealed partial class R41Bloom
{
    [FxExport("ink.fireflies43")]
    static FxUnit FirefliesUnit()=>FxUnit.Provide("ink.fireflies43",FxDomain.Startup,FxRuntime.Ink41,
        _=>()=>new R41Bloom().WithFireflies());

    [FxExport("ink.dew43")]
    static FxUnit DewUnit()=>FxUnit.Provide("ink.dew43",FxDomain.Startup,FxRuntime.Ink41,
        _=>()=>new R41Bloom().WithFireflies(true));

    struct Spark
    {
        public int Site;
        public Vector3 Rest;
        public Color32 Ink, Core;
        public float Size, Light, Phase, Pitch, Looseness, Patience, Wave;
        public bool Fixed, Rim;
        public float Float;
    }

    // Stable per-mote attributes. No changes of identity on redraw.
    static float Noise43(int id,int salt)
    {
        unchecked
        {
            uint x=(uint)id*747796405u+(uint)salt*2891336453u;
            x=(x^(x>>16))*0x7feb352du;
            x=(x^(x>>15))*0x846ca68bu;
            return (x^(x>>16))*(1f/4294967296f);
        }
    }

    R41Bloom WithFireflies(bool dew=false,bool integrated=false)
    {
        var cloud=new List<Spark>(2300);
        void Seed(int i,Vector3 p,Color32 hue,float value,float size,bool pin=false)
        {
            int n=cloud.Count;
            float luck=Noise43(n,13);
            float radius=pin?1:Pow(luck,4);
            var centre=Color32.Lerp(hue,RGB(0xfff8d7),pin?.94f:.24f+.74f*radius);
            cloud.Add(new Spark {
                Site=i,Rest=p,Ink=hue,Core=centre,Fixed=pin,
                Light=value*(pin?1:.59f+.50f*Noise43(n,4)),
                Size=size*(pin?1:.76f+.68f*radius),
                Phase=Noise43(n,1)*Tau,Pitch=Noise43(n,6),
                Looseness=pin?0:Pow(Noise43(n,3),1.45f),
                Patience=Noise43(n,7)
            });
        }
        bool Handle(int i)
        {
            for(int k=0;k<Details.Length;k++)
                if((Points[i]-Details[k]).sqrMagnitude<1e-9f) return true;
            return false;
        }

        // Uneven clusters along the silhouette and a dimmer population
        // inside it. There is no backing mesh, wire or filled petal.
        foreach(var petal in petals)
        {
            int layer=petal.Layer;
            float seed=petal.Phase;
            float exposure=.79f+.21f*Cos(1.71f*seed);
            var shade=layer==0?Tint(0x4daae1,0x8770ee,.44f+.41f*Sin(seed)):
                layer==1?Tint(0x7053be,0xff96b8,.5f+.42f*Sin(seed)):RGB(0xfb9854);
            var edge=RGB(layer==0?0x87f3ff:layer==1?0xffcbdd:0xffedab);
            if(dew)
            {
                shade=RGB(layer==0?0x4a81bf:layer==1?0x8764bd:0xe68c6c);
                edge=RGB(layer==0?0x95e9ed:layer==1?0xe3c2f7:0xffe69a);
            }
            Vector3 up=Tilt*Vector3.up;
            Vector3 end=Points[petal.Sample(Rows,0)];
            var across=Vector3.Cross(end,up).normalized;
            Vector3 Curl(Vector3 p,float u)
            {
                float belly=Sin(PI*u);
                return p+belly*(up*(.084f*Sin(seed)-.021f)+across*(.084f*Sin(seed*1.23f)))
                    +(!Handle(petal.Sample(Rows,0))?u*u*.083f*Cos(seed+.86f)*up:Vector3.zero);
            }
            for(int i=petal.First;i<=petal.Sample(Rows,0);i++)
            {
                int j=i-petal.First-1;
                int row=i==petal.First?0:i==petal.Sample(Rows,0)?Rows:1+j/(Columns+1);
                int col=row==0 || row==Rows?2:j%(Columns+1);
                float u=row/(float)Rows;
                bool border=col==0 || col==Columns || row==Rows;
                bool fixedPoint=Handle(i);
                var p=fixedPoint?Points[i]:Curl(Points[i],u);
                float thickness=(border?.009f:.035f)*(1-.42f*u);
                if(!fixedPoint) p+=thickness*new Vector3(2*Noise43(i,17)-1,2*Noise43(i,16)-1,2*Noise43(i,5)-1);
                float a=(.26f+.74f*SmoothStep(0,1,u))*exposure;
                var hue=Color32.Lerp(shade,edge,u*(border?.83f:.38f));
                Seed(i,p,hue,fixedPoint?.98f:a*(border?.91f:.58f),fixedPoint?1.95f:border?1.13f:1.03f,fixedPoint);
            }
            // On the second material the tight arc is also a volume of
            // independent motes. A passing gust tears holes in it.
            int knots=dew?30:27;
            for(int k=0;k<2;k++)
            for(int j=0;j<knots;j++)
            {
                int n=cloud.Count;
                float scatter=Noise43(n,24);
                float u=.045f+.95f*((j+(dew?.04f+.92f*scatter:.23f+.54f*scatter))/knots);
                float at=u*Rows*2;
                int row=FloorToInt(at),col=k*Columns*2;
                var p=Vector3.Lerp(petal.Surface[Node(row,col)],petal.Surface[Node(row+1,col)],at-row);
                float curl=.009f*Sin(seed+6*u+k);
                p=Curl(p,u)+up*curl+across*(Noise43(n,8)-.5f)*.012f;
                int i=petal.Sample(RoundToInt(u*Rows),col/2);
                float ribbon=.77f+.23f*Cos(7*u+seed+3*k);
                Seed(i,p,Color32.Lerp(shade,edge,.21f+.69f*u),exposure*ribbon*(.59f+.70f*u),1.12f);
                if(dew)
                {
                    var v=cloud[n];
                    v.Rim=true;
                    v.Wave=seed+u*(5.4f+1.27f*k)+1.6f*k;
                    v.Rest+=up*(Noise43(n,52)-.5f)*.023f;
                    v.Light*=1.28f;
                    v.Core=Color32.Lerp(v.Ink,RGB(0xfffbe3),.38f);
                    v.Size=.92f+.20f*u+.26f*Noise43(n,14);
                    cloud[n]=v;
                }
            }
        }
        for(int i=stamens;i<Points.Length;i++)
        {
            int j=(i-stamens)%9;
            bool pollen=i<companions, fixedPoint=Handle(i);
            bool bright=pollen && j==8;
            var tint=RGB(pollen?0xffb446:i<pendant?0xffda76:0x98ddff);
            Seed(i,Points[i],tint,fixedPoint?1.18f:bright?1.02f:pollen?.17f+.044f*j:.43f,
                fixedPoint?2.47f:bright?1.70f:.91f,fixedPoint);
        }

        // A small, looser group around each manipulable site. Only its
        // central light is pinned. The neighbours can leave with the finger.
        for(int id=0;id<Details.Length;id++)
        {
            int i=Array.IndexOf(Points,Details[id]);
            for(int j=0;j<13;j++)
            {
                int n=cloud.Count;
                float u=Noise43(n,41)*Tau;
                float r=.033f+.128f*Noise43(n,24);
                var p=Points[i]+new Vector3(r*Cos(u),r*Sin(u),.128f*(Noise43(n,19)-.5f));
                Seed(i,p,RGB(j%4==0?0xdeebbe:0xffc150),.21f+.36f*Noise43(n,27),1.21f);
            }
        }
        field=new FireflyField(cloud.ToArray(),dew,integrated);
        paint=Fireflies;
        return this;
    }
    FireflyField field;

    internal void AfterPose(int stamp,float t,float dt,bool valid,bool open,bool contact,
        bool moved,int handle,int side,Vector3 tip,Vector3 centre,float radius,
        Quaternion rotation,bool[] lit)
    {
        field?.Update(stamp,t,dt,valid,open,contact,moved,handle,side,tip,centre,radius,rotation,lit);
    }

    sealed class FireflyField : IDisposable
    {
        public readonly Spark[] Seeds;
        public readonly bool Dew;
        internal int Solitary=-1;
        internal float Bloom;
        public readonly R43Flight.Light[] Lights;
        public Vector3 Centre;
        public float Age;
        public bool Initialized;
        readonly StreamWriter log;
        readonly float windSign;
        readonly float frontTime=21.75f,windDepth=-.08f;
        R43Flight.Contact touch;
        int last=-1;

        public FireflyField(Spark[] seeds,bool dew,bool integrated)
        {
            Dew=dew;
            Seeds=seeds;
            Lights=new R43Flight.Light[seeds.Length];
            // Wind is an external input for the private stage only.
            // Nothing in this component selects gestures or writes bones.
            if(integrated || CeilingProbe.Mode!="C") return;
            var air=Environment.GetEnvironmentVariable("FX_AIR43");
            windSign=air=="east"?1:air=="west"?-1:0;
            // Vary only the external disturbance, never when to look or reach.
            if(float.TryParse(Environment.GetEnvironmentVariable("FX_AIR44_AT"),
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,
                out var when) && when>=15 && when<=155) frontTime=when;
            if(float.TryParse(Environment.GetEnvironmentVariable("FX_AIR44_Z"),
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,
                out var depth) && depth>=-.8f && depth<=.8f) windDepth=depth;
            log=new StreamWriter(Path.Combine(DataPathConfig.DataRoot,"fire43.csv"));
            log.WriteLine("frame,t,enabled,lights,handSpeed,pushed,windX,windY,windHits,free,far,above,dx,dy,maxDistance,peakTouchDistance,anchorError");
        }
        public void Dispose()=>log?.Dispose();

        public void Update(int stamp,float t,float dt,bool valid,bool open,bool contact,
            bool moved,int handle,int side,Vector3 tip,Vector3 centre,float radius,
            Quaternion rotation,bool[] lit)
        {
            if(stamp<=last) return;
            bool ready=valid && open && dt>0 && dt<=.06001f && stamp==last+1;
            last=stamp;
            // Loss of a pose receipt stops new forces immediately.
            // Existing motes coast through the host's short fade instead of
            // teleporting to their sites on the first preempted frame.
            var velocity=touch.Read(stamp,handle,side,tip,dt,ready && contact,moved);
            Centre=centre;
            Age+=Clamp(dt,0,.06f);
            var input=new R43Flight.Input { Dt=Clamp(dt,0,.06f),Tip=tip,Velocity=velocity,Touch=velocity.sqrMagnitude>0 };
            // Private wind tunnel. The front passes once, irrespective of
            // whether a hand reached, missed, or was never requested.
            if(ready && windSign!=0)
            {
                var direction=new Vector3(windSign,.36f,windDepth).normalized;
                input.Wind=direction*1.18f;
                input.Front=Vector3.Dot(centre,direction)+(t-frontTime)*2.17f;
            }
            int litCount=0,pushed=0,windCount=0,free=0,far=0,above=0;
            float maximum=0,dx=0,dy=0,span=0,anchor=0;
            for(int i=0;i<Seeds.Length;i++)
            {
                ref var s=ref Seeds[i];
                ref var l=ref Lights[i];
                if(!lit[s.Site]) { l=default;continue; }
                float a=s.Phase+Age*(.91f+.86f*s.Pitch);
                var air=new Vector3(Sin(a),Cos(a*1.76f+s.Phase),Sin(.74f*a+.81f));
                // Tight groups breathe. The lightest members wander farther.
                float wander=s.Fixed?0:.0042f+.091f*s.Looseness*s.Looseness*s.Looseness;
                if(s.Rim) wander*=.44f+.36f*s.Pitch;
                var home=centre+radius*(rotation*s.Rest+air*wander);
                bool touched=R43Flight.Advance(ref l,home,air,s.Looseness,s.Patience,s.Fixed,in input,out float wind);
                if(s.Float>0) R44Float.Coast(ref l,s.Float,touched,wind,input.Dt);
                if(log==null) continue;
                litCount++;
                if(touched)
                {
                    pushed++;
                    span=Max(span,l.TouchDistance);
                }
                if(wind>0) windCount++;
                if(s.Fixed) anchor=Max(anchor,(home-l.Position).magnitude);
                if(l.Freedom>.01f) free++;
                maximum=Max(maximum,l.Excursion);
                if(l.Excursion>.12f)
                {
                    far++;
                    dx+=l.Position.x-home.x;
                    dy+=l.Position.y-home.y;
                    if(l.Position.y>home.y) above++;
                }
            }
            Initialized=true;
            if(log==null) return;
            log.WriteLine(FormattableString.Invariant($"{stamp},{t:F4},{(ready?1:0)},{litCount},{velocity.magnitude:R},{pushed},{input.Wind.x:R},{input.Wind.y:R},{windCount},{free},{far},{above},{dx:R},{dy:R},{maximum:R},{span:R},{anchor:R}"));
            if(stamp%24==0) log.Flush();
        }
    }
    Camera airCamera;
    Vector3 airCentre;
    float airRadius;
    Quaternion airView;

    void Fireflies(bool[] lit,Vector3 light)
    {
        if(!field.Initialized) return;
        // At most five quads per moving mote, four per fixed point,
        // 290 for the wake. Fade at the viewport, not on a sphere.
        inWake=true;
        float pixel=Lerp(.031f,.0102f,detail);
        for(int i=0;i<field.Seeds.Length;i++)
        {
            ref var s=ref field.Seeds[i];
            if(!lit[s.Site]) continue;
            ref var l=ref field.Lights[i];
            var p=airView*(l.Position-field.Centre)/airRadius;
            float fade=1;
            if(p.sqrMagnitude>.96f)
            {
                var v=airCamera.WorldToViewportPoint(airCentre+l.Position-field.Centre);
                float margin=Min(Min(v.x,1-v.x),Min(v.y,1-v.y));
                fade=SmoothStep(0,1,Clamp01(margin*14));
                if(fade<.005f) continue;
            }
            float phase=s.Phase+field.Age*(1.39f+1.57f*s.Pitch);
            float spark=.5f+.5f*Sin(phase+.49f*Sin(.69f*phase+s.Phase));
            float pulse=spark*spark;
            float flight=Clamp01(l.Excursion*9);
            float fire=Max(l.Charge*.72f,flight*.66f);
            float z=Clamp01(.83f-.84f*p.z);
            float opacity43=fade*Lerp(.78f,1,detail);
            float value=opacity43*s.Light*(.53f+.67f*pulse)*z;
            float lamp=Clamp01((s.Looseness-.84f)*6.25f);
            if(field.Dew)
            {
                // Let the front lip occlude the back optically. Openings
                // remain empty and every rim glint can leave its address.
                float near=1-SmoothStep(0,1,InverseLerp(-.28f,.36f,p.z));
                float crest=.5f+.5f*Sin(s.Wave-field.Age*1.13f);
                float rim=s.Rim?(.26f+1.18f*near)*(.47f+.66f*crest):.29f+.58f*near;
                if(!s.Fixed && s.Site<stamens) value*=Lerp(rim,1,flight);
                lamp=Clamp01((s.Looseness-.87f)*7.70f);
                if(s.Rim) lamp*=.60f;
            }
            value=Max(value,opacity43*lamp*pulse);
            float size=pixel*s.Size*(.90f+.25f*pulse);
            if(!s.Fixed && s.Pitch>.38f && detail<.46f)
                value*=.36f+1.39f*detail;
            Color32 aura=s.Ink,core=s.Core;
            if(fire>.001f || lamp>.001f)
            {
                aura=Color32.Lerp(aura,RGB(0xffbd45),Max(lamp,fire));
                size+=pixel*lamp*(.35f+.76f*pulse);
                core=Color32.Lerp(core,RGB(0xfffee1),Clamp01(1.5f*fire));
                size*=1+.19f*fire;
                value=Max(value,opacity43*fire*(.27f+.73f*pulse));
            }
            if(s.Float>0)
            {
                float energy=R44Float.Intensity(s.Float,in l);
                size+=pixel*energy*.57f;
                value=Max(value,energy*opacity43*(.53f+.57f*pulse));
            }
            if(i==field.Solitary && field.Bloom>0)
            {
                float flare=SmoothStep(0,1,field.Bloom);
                size=Lerp(size,pixel*(2.40f+.83f*pulse),flare);
                value=Max(value,opacity43*flare*(.92f+.29f*pulse));
                aura=Color32.Lerp(aura,RGB(0xffbd49),flare);
                core=Color32.Lerp(core,RGB(0xfffee2),flare);
                Glow(p,size*5.3f,aura,value*.58f*flare);
                Glow(p,size*1.7f,core,value*.48f*flare,Brush.Pearl);
            }
            if(s.Fixed || fire>.005f || s.Size>1.35f || lamp>.4f || s.Rim)
                Glow(p,size*8,aura,value*(s.Fixed?.39f:s.Rim?.115f+.21f*lamp:.17f+.28f*lamp));
            Glow(p,size*3.7f,aura,value*((s.Rim?.37f:.54f)+.24f*lamp));
            Glow(p,size,core,value*1.23f,Brush.Pearl);
            if(s.Fixed && s.Site==companions-1) Glow(p,size*2.64f,RGB(0xfff7c9),value*(.44f+.48f*pulse),Brush.Flare);
            if(flight>.02f && l.Velocity.sqrMagnitude>.004f)
            {
                var back=(airView*l.Velocity)*(.032f/airRadius);
                Glow(p-back,size*.72f,core,value*.51f*flight,Brush.Pearl);
                Glow(p-2*back,size*.49f,aura,value*.36f*flight,Brush.Pearl);
            }
        }
        inWake=false;
    }
}
#endif

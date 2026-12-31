#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;

// Reuse the drawing lattice, real contact sites and camera-space depth sorter.
// The six manipulable petal tips are attached. Free tips and soft tissue
// between sites curl under their own weight and flex from the fingertip.
internal sealed partial class R41Bloom
{
    [FxExport("ink.pearl42")]
    static FxUnit PearlUnit()=>FxUnit.Provide("ink.pearl42",FxDomain.Startup,FxRuntime.Ink41,
        _=>()=>{ var b=new R41Bloom(); b.paint=b.Pearl;return b; });
    [FxExport("ink.mist42")]
    static FxUnit MistUnit()=>FxUnit.Provide("ink.mist42",FxDomain.Startup,FxRuntime.Ink41,
        _=>()=>{ var b=new R41Bloom(); b.paint=b.Mist;return b; });
    [FxExport("ink.night42")]
    static FxUnit NightUnit()=>FxUnit.Provide("ink.night42",FxDomain.Startup,FxRuntime.Ink41,
        _=>()=>{ var b=new R41Bloom(); b.paint=b.Night;return b; });

    readonly float[] flex=new float[17], speed=new float[17];
    float lastPetalTime;
    const int Cream=0xfff6da, PollenGold=0xffbd61, Mauve=0x944479, Mulberry=0x472450;
    static float Ease42(float a,float b,float x)=>SmoothStep(0,1,InverseLerp(a,b,x));
    void Pearl(bool[] lit,Vector3 light)=>SoftFlower(lit,false);
    void Mist(bool[] lit,Vector3 light)=>SoftFlower(lit,true);
    void SoftFlower(bool[] lit,bool mist)
    {
        float dt=Clamp(clock-lastPetalTime,0,.055f);
        lastPetalTime=clock;
        Vector3 up=facing*(Tilt*Vector3.up);
        for(int i=0;i<petals.Count;i++)
        {
            var petal=petals[i];
            int k=petal.Layer;
            // Keep the original comparison intact. Its old 3.17 radian
            // step made neighbouring blades alternate in two visible groups.
            float seed=mist?petal.Phase+.41f*k:petal.Phase+i*.73f;
            bool fixedTip=i<7?i%2==0:i==8||i==11;
            int top=petal.Sample(Rows,0);
            Vector3 tip=view[top];
            Vector3 along=Vector3.ProjectOnPlane(tip,up).normalized;
            Vector3 across=Vector3.Cross(along,up);
            // Bounded damped response, no scripted start or ambient oscillation.
            float pressure=touching?Clamp01(1-(finger-tip).sqrMagnitude/.55f):0;
            speed[i]+=dt*(pressure*116-70*flex[i]-9*speed[i]);
            flex[i]=Clamp(flex[i]+dt*speed[i],-.43f,1.4f);
            float bend=flex[i];
            float ageOfBlade=.5f+.5f*Cos(seed*1.6f);
            float sag=k==0?-.11f+.18f*Sin(seed):.04f+.14f*Sin(seed);
            float curl=.12f*Sin(seed*1.26f);
            float spread=.76f+.51f*ageOfBlade;
            if(mist)
            {
                sag=k==0?-.055f+.113f*Sin(seed):.038f+.10f*Sin(seed);
                spread=.72f+.42f*ageOfBlade;
                curl=.088f*Sin(1.26f*seed);
            }
            for(int r=0;r<=Rows*2;r++)
            {
                float u=r/(2f*Rows);
                float belly=Sin(PI*u), lid=Ease42(.65f,1,u);
                float softness=belly+(fixedTip?0:.92f*lid);
                var mid=facing*petal.Surface[Node(r,Columns)];
                var deform=up*(softness*(sag-.19f*bend))+
                    across*(softness*(curl+.12f*bend))+
                    along*(softness*(.064f*Cos(seed)-.052f*bend));
                if(mist && !fixedTip)
                    deform+=lid*(along*(.135f*Sin(seed+.81f))+up*(.073f*Cos(seed)));
                for(int c=0;c<=Columns*2;c++)
                {
                    float v=c/(float)Columns-1;
                    var offset=facing*petal.Surface[Node(r,c)]-mid;
                    var p=mid+deform+offset*(spread+.24f*lid)
                        +up*(belly*(.07f*v*v+.066f*v*Sin(seed+u*3)));
                    if(mist)
                    {
                        float edge=Sin(PI*u)*v*v;
                        p+=edge*(up*(.062f*Sin(5*u+seed+v))-
                            offset*(.14f*lid+.092f*v*Cos(seed+4*u)));
                    }
                    silk[Node(r,c)]=p;
                }
            }
            for(int r=0;r<=Rows*2;r++)
            for(int c=0;c<=Columns*2;c++)
            {
                int n=Node(r,c);
                var p=silk[n];
                int row=Clamp(r,1,Rows*2-1);
                Vector3 normal=Vector3.Cross(silk[Node(row+1,c)]-silk[Node(row-1,c)],
                    silk[Node(row,Min(c+1,Columns*2))]-silk[Node(row,Max(0,c-1))]).normalized;
                float u=r/(2f*Rows), v=c/(float)Columns-1;
                float litSide=Max(0,Vector3.Dot(normal,new Vector3(-.48f,.69f,-.54f)));
                float inner=Max(0,Vector3.Dot(normal,(up*.33f-p).normalized));
                float key=.26f+.63f*litSide+.30f*inner;
                float thickness=SmoothStep(0,1,u)+.1f*v*v;
                float tint=Clamp01(.03f+thickness*(.57f+key*.39f)+.13f*Sin(seed)+.04f*k);
                var dark=Tint(Mulberry,Mauve,.42f*key+.12f*k);
                var pink=Tint(0xe0779e,0xffbfcb,key+.16f*ageOfBlade);
                var paint=Color32.Lerp(dark,pink,Ease42(.07f,.72f,tint));
                paint=Color32.Lerp(paint,RGB(Cream),Ease42(.61f,1.08f,tint)*(.52f+.48f*litSide));
                float hot=Heat(p);
                float heart=Exp(-7.6f*(p-up*.22f).sqrMagnitude);
                if(mist)
                {
                    // Thin backlit edges transmit the seed light, but only
                    // the folds turned toward the viewer pick up a bright rim.
                    float thin=Abs(v)*u;
                    float rim=Pow(1-Abs(normal.z),3);
                    float glow=Max(0,Vector3.Dot(normal,(up*.48f-p).normalized));
                    float reflect=Clamp01(.45f*litSide+.36f*glow+.32f*rim+.21f*thin);
                    var baseInk=Tint(0x382260,0x983963,.36f*key+.16f*k);
                    var tintInk=k==0?Tint(0x7461ba,0xb392ea,reflect):
                        k==1?Tint(0xc267ac,0xffacc2,reflect):Tint(0xe57284,0xffcd94,reflect);
                    paint=Color32.Lerp(baseInk,tintInk,Ease42(.06f,.8f,tint));
                    float shine=Ease42(.48f,.98f,u)*reflect;
                    paint=Color32.Lerp(paint,RGB(Cream),shine*(.76f+.24f*ageOfBlade));
                    nightAlpha[n]=Clamp(.25f+.095f*k+.105f*Sin(seed+1.1f)+
                        .11f*rim+.10f*thin+.085f*Sin(PI*u)-.086f*p.z+.29f*hot,.17f,.84f);
                }
                colour[n]=Color32.Lerp(paint,RGB(0xffda8d),Clamp01(heart*(.46f+.55f*inner)+hot*.83f));
            }
            for(int r=0;r<Rows;r++)
            for(int c=0;c<Columns;c++)
            {
                int a=petal.Sample(r,c), b=petal.Sample(r+1,c);
                if(!lit[a] || !lit[b] || !lit[petal.Sample(r,c+1)] || !lit[petal.Sample(r+1,c+1)]) continue;
                for(int m=2*r;m<2*r+2;m++)
                for(int h=2*c;h<2*c+2;h++)
                {
                    int n=Node(m,h);
                    float alpha=.68f+.10f*Sin(seed)+.06f*k-.14f*silk[n].z;
                    if(mist) alpha=.25f*(nightAlpha[n]+nightAlpha[n+1]+
                        nightAlpha[Node(m+1,h+1)]+nightAlpha[Node(m+1,h)]);
                    Panel(n,n+1,Node(m+1,h+1),Node(m+1,h),alpha);
                }
                // A reflected edge only shows where it catches the key light.
                if((c==0 || c==Columns-1) && r>3)
                {
                    int h=c==0?0:2*Columns;
                    var a0=silk[Node(2*r,h)];
                    float sheen=Max(0,Sin(seed+1.2f*c+.47f*r))*.3f;
                    if(mist) sheen*=1.65f*Ease42(.25f,.88f,r/(float)Rows);
                    Thread(a0,silk[Node(2*r+2,h)],stroke*.39f,RGB(Cream),sheen,-1);
                }
            }
            for(int r=0;r<=Rows;r++)
            for(int c=0;c<=Columns;c++)
            {
                if((r==0 || r==Rows) && c!=0 || !lit[petal.Sample(r,c)]) continue;
                var p=silk[Node(2*r,2*c)];
                float hot=Heat(p);
                if(hot>0 || (r>0 && !lit[petal.Sample(r-1,c)]))
                {
                    Glow(p,.11f,RGB(PollenGold),.18f+.63f*hot);
                    Glow(p,.014f,RGB(Cream),.88f,Brush.Pearl);
                }
            }
            if(!lit[top]) continue;
            var end=silk[Node(2*Rows,Columns)];
            float halo=.23f+.30f*Max(0,Sin(seed+clock*.69f));
            if(mist) halo*=.45f+.36f*Cos(seed);
            Glow(end,.138f,RGB(0xffc4bd),halo);
            if(pressure>0) Glow(end,.196f,RGB(PollenGold),pressure);
        }
        if(mist)
        {
            NightHeart(lit);
            NightSpray(lit,companions,12,0xf0afff);
            NightSpray(lit,companions+13,12,0xffdf99);
            NightSpray(lit,pendant,14,0xc5a8ff);
            for(int i=drop;i<drop+4;i++)
                if(lit[i]) Glow(view[i],stroke*.73f,RGB(Cream),.24f+.42f*Heat(view[i]),Brush.Pearl);
            return;
        }
        // Focus the glow inside the flower. The wisps start at painted stamens.
        for(int i=0;i<10;i++)
        {
            int first=stamens+i*9;
            for(int j=0;j<9;j++)
            {
                int h=first+j;
                if(!lit[h]) continue;
                var p=view[h];
                if(j>0 && lit[h-1] && i!=9)
                    Thread(view[h-1],p,stroke*.41f,RGB(PollenGold),.46f);
                if(j==5 || j==8) Glow(p,j==8?.094f:.27f,RGB(PollenGold),.44f);
                if(j!=8) continue;
                Glow(p,i==9?.035f:.019f,RGB(Cream),.97f,Brush.Pearl);
                if(i==9) Glow(p,.17f,RGB(Cream),.72f);
                for(int s=0;s<4;s++)
                {
                    float phase=i*2.4f+s*1.57f;
                    float u=Repeat(.21f*clock+.376f*i+.25f*s,1);
                    var mote=p+u*(Vector3.up*(.28f+.24f*Cos(phase))+
                        facing*new Vector3(.35f*Sin(phase+u*2),.1f,.21f*Cos(phase+u)));
                    float shine=Sin(PI*u);
                    Glow(mote,.008f+.008f*shine,RGB(Cream),shine,Brush.Pearl);
                    if(s==0) Glow(mote,.062f,RGB(PollenGold),shine*.54f);
                }
            }
        }
        for(int i=companions;i<Points.Length;i++)
        {
            if(!lit[i]) continue;
            var p=view[i];float hot=Heat(p);
            float a=.5f+.5f*Sin(clock*1.52f+i*1.31f);
            if(i==companions+12 || i==companions+25 || i==pendant+14)
            {
                Glow(p,.106f,RGB(PollenGold),.6f+hot);
                Glow(p,.022f+.008f*a,RGB(Cream),.95f,Brush.Pearl);
            }
            else if(i%2==0) Glow(p,.011f,RGB(0xffd3ac),.14f+.74f*a,Brush.Pearl);
        }
    }
}
#endif

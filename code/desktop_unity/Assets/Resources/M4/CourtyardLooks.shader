Shader "Hidden/FuXuan/CourtyardLooks"
{
 Properties
 {
    _MainTex ("Live actor",2D)="black"{}
    _Back ("Setting",2D)="black"{}
    _Normals ("Visible surfaces",2D)="black"{}
    _Light ("Lighting",2D)="black"{}
    _Ink ("Paint",2D)="black"{}
    _Toon ("Set",2D)="black"{}
    _Daylight ("Daylight (-1 legacy, 0 night, 1 noon)",Float)=-1
    _Morning ("Morning (1 AM, 0 PM)",Float)=0
 }
 SubShader
 {
    Cull Off ZWrite Off ZTest Always
    Pass
    {
        CGPROGRAM
        #pragma vertex vert_img
        #pragma fragment frag
        #pragma target 3.0
        #include "UnityCG.cginc"

        sampler2D _MainTex,_Back,_Normals;
        float4 _Actor,_Place,_Soles,_Letter,_Wing;
        float4 _Recall,_Pen,_Marks[8];
        float thread(float2 p,float2 a,float2 b)
        {
            float2 v=b-a;
            return length(p-a-v*saturate(dot(p-a,v)/max(dot(v,v),.0000001)));
        }
        float3 remembered(float2 uv)
        {
            // Only local set surfaces have marks. The diagram is never drawn
            // across the transparent working area or in front of the face.
            float2 scale=float2(1.77778,1);
            float2 p=uv*scale;
            float2 tip=_Recall.xy*scale;
            float2 finger=_Pen.xy*scale;
            float d=length(p-tip);
            float wire=1, node=1, ray=1;
            [unroll] for(int k=0;k<8;k++)
            {
                float2 v=_Marks[k].xy*scale;
                if(k<_Pen.z && _Marks[k].z<=_Recall.z)
                {
                    float2 r=abs(p-v);
                    node=min(node,length(r));
                    ray=min(ray,min(r.x+6*r.y,r.y+6*r.x));
                    float4 endpt=_Marks[min(7,k+1)];
                    wire=min(wire,thread(p,v,endpt.z>_Recall.z ? tip : endpt.xy*scale));
                }
            }
            float filament=thread(p,finger,tip);
            float ink=(1-smoothstep(.00045,.0018,wire))+.33*exp2(-wire*235);
            float tether=saturate(1-length(finger-tip)*3.9)*_Pen.w;
            float3 amber=float3(1,.52,.13), pearl=float3(1,.90,.62), orchid=float3(.70,.19,.33);
            float3 light=amber*ink*.85+orchid*(.088*exp2(-wire*140)+.13*exp2(-node*113));
            light+=pearl*(1-smoothstep(.002,.0046,node)+.82*(1-smoothstep(.003,.013,ray)));
            light+=amber*(.39*exp2(-node*204)+.39*exp2(-d*115));
            light+=pearl*(1-smoothstep(.002,.007,d))+.119*orchid*exp2(-d*49);
            light+=tether*(.27*pearl*exp2(-filament*900)+orchid*exp2(-length(p-finger)*70));
            return light*_Recall.w*.84;
        }
        float _Clock,_Variant,_LampLevel,_Opening;
        float falloff(float2 p,float2 axes)
        {
            p/=axes;
            return exp2(-dot(p,p));
        }
        float4 sampleActor(float2 uv)
        {
            float2 tc=(uv-_Actor.xy)/_Actor.zw;
            if(max(abs(tc.x-.5),abs(tc.y-.5))>.5) return 0;
            return tex2Dlod(_MainTex,float4(tc,0,0))*_Place.z;
        }
        float silhouette(float2 st)
        {
            float2 c=float2(.0021,0);
            return .50*sampleActor(st).a+.25*(sampleActor(st-c).a+sampleActor(st+c).a);
        }
        float3 ground(float3 col,float2 uv)
        {
            float2 q=uv-_Place.xy;
            // Cast the actual moving silhouette into the foreground; keep the heels anchored.
            float deep=saturate(-q.y/.12);
            float2 cast=float2(uv.x-q.y*.90,_Place.y-q.y*3.85);
            float shade=silhouette(cast)*(.37-.19*deep)*smoothstep(-.004,.005,-q.y);
            float2 a=float2(uv.x-_Soles.x,q.y);
            float2 b=float2(uv.x-_Soles.z,q.y);
            float contact=max(falloff(a,float2(.014,.0048)),falloff(b,float2(.014,.0048)));
            float soft=falloff(q+float2(.005,.003),float2(.058,.011));
            float4 r=sampleActor(float2(uv.x,_Place.y-q.y*1.16));
            float amount=(_Variant<1.5?.22:(_Variant<2.5?.043:.145))*smoothstep(0,.009,-q.y)*exp2(-abs(q.y)*17);
            col=lerp(col,col*(1-r.a)+r.rgb*float3(.67,.66,.86),amount);
            return col*(1-shade*float3(.98,.90,.63))*(1-.48*soft)*(1-.61*contact);
        }
        float3 relight(float3 bg,float2 uv,float4 actor)
        {
            float2 q=uv-_Place.xy;
            float2 tc=(uv-_Actor.xy)/_Actor.zw;
            float4 ns=tex2Dlod(_Normals,float4(tc,0,0));
            float3 n=ns.a>.17 ? normalize(ns.xyz*2-1+float3(0,0,-.0001)):float3(0,0,-1);
            float face=smoothstep(.62,.95,ns.a);
            float3 src=actor.rgb/max(actor.a,.002);
            float key=dot(n,normalize(float3(.68,.80,-.25)));
            float unlit=dot(n,normalize(float3(-1,.02,-.26)));
            float rawLamp=_Variant<1.5 ? 1+.045*sin(_Clock*2)+.018*sin(_Clock*4.87)+.032*sin(_Clock*.57) : max(0,_LampLevel);
            float flicker=rawLamp/(1+.28*max(0,rawLamp-1));
            float lamp=falloff(uv-float2(.075,.423),float2(.266,.35))*flicker;
            float deskLight=falloff(uv-float2(.20,.43),float2(.46,.42))*flicker;
            float bodyLamp=_Variant<1.5 ? lamp : max(lamp,deskLight*.82);
            float post=falloff(uv-float2(.88+_Wing.x,.405),float2(.15,.245));
            float high=smoothstep(.01,.38,q.y);
            float flatness=_Variant<1.5 ? .23:.043;
            float plane=smoothstep(.29-flatness,.29+flatness,key);
            float warm=smoothstep(.20-flatness,.20+flatness,unlit);
            float3 ink=(_Variant<1.5 ? float3(.573,.578,.782):
                (_Variant<2.5 ? float3(.674,.627,.843):float3(.644,.692,.914)));
            float3 tint=lerp(ink,float3(.812,.817,.984),plane*(.60+.34*high));
            tint*=.87+.13*high;
            tint+=float3(.316,.163,.077)*(bodyLamp*warm+post*plane);
            float3 faceTint=min(float3(1.06,1.02,1.02),float3(.935,.857,.953)+max(lamp*.65,deskLight*.55)*float3(.109,.052,.016));
            tint=lerp(tint,faceTint,face*.85);
            float3 pigment=src*tint+float3(.042,.037,.096)*(1-src)*(.85-.4*face);
            // The glancing side of a turning sleeve catches moonlight. Preserve the face planes.
            float rim=pow(saturate(1-abs(n.z)),2.2)*smoothstep(.18,.88,key);
            float beam=saturate(actor.a-sampleActor(uv+float2(.0016,.0028)).a);
            float left=saturate(actor.a-sampleActor(uv-float2(.0019,.0001)).a);
            pigment+=float3(.20,.32,.435)*(rim*.51+beam*.62)*(.53+.47*high)*(1-.7*face);
            float edgeLamp=_Variant<1.5 ? lamp : max(lamp,deskLight*.88);
            pigment+=float3(.35,.184,.059)*left*edgeLamp*(1-.35*face);
            if(_Variant>=1.5)
                pigment+=float3(.22,.118,.042)*rim*deskLight*(1-.65*face);
            if(_Variant>1.5 && _Variant<2.5)
            {
                // Ink edges at the unlit silhouette and subdued violet shadows.
                float edge=actor.a-sampleActor(uv+float2(-.00077,-.0011)).a;
                pigment=lerp(pigment,float3(.186,.121,.291),saturate(edge)*.58);
                pigment=lerp(pigment,float3(.201,.172,.325),.08*(1-face));
            }
            if(_Opening>.5)
            {
                // A colder fill on the open span, feathered across both jambs.
                float sky=smoothstep(.245,.375,uv.x)*(1-smoothstep(.684+_Wing.x,.8+_Wing.x,uv.x));
                pigment*=lerp(float3(1.02,.992,.981),float3(1.018,1.08,1.128),sky);
                pigment+=sky*high*float3(.12,.166,.22)*(.13+beam*.61+.24*rim)*(1-.54*face);
            }
            return lerp(bg,saturate(pigment),actor.a);
        }
        // A pavilion opening. The interior is unpainted. Windows sees the
        // original desktop through fully zero pixels, including the hit mask.
        float sill(float2 uv)
        {
            float2 p=float2((uv.x-.546)*1.777778,uv.y-.599);
            float radius=p.y>0 ? .16 : .004;
            float2 q=abs(p)-float2(.393,.31)+radius;
            return length(max(q,0))+min(max(q.x,q.y),0)-radius;
        }
        float strip(float dist,float halfWidth)
        {
            return 1-smoothstep(halfWidth-.00075,halfWidth+.00075,abs(dist));
        }
        float3 frameWood(float3 bg,float2 uv,float d)
        {
            float warm=1-.82*smoothstep(.2,.68,uv.x);
            float3 brass=lerp(float3(.643,.419,.287),float3(1,.801,.49),warm);
            float grain=.5+.5*sin(uv.y*31+sin(uv.x*17));
            float3 wood=lerp(float3(.113,.085,.173),float3(.33,.184,.216),.20+.55*warm+.095*grain);
            float lip=strip(d-.003,.0012)+.67*strip(d-.009,.00064)+.75*strip(d-.031,.0013);
            wood*=1-.34*strip(d-.006,.002)+.32*strip(d-.028,.0024)-.18*strip(d-.034,.0018);
            float dx=abs(uv.x-.546)*1.777778;
            float along=uv.y>.77 ? dx : abs(uv.y-.506);
            float inset=abs(d-.020);
            float diamond=inset+abs(along-.055);
            float middle=strip(inset+along-.011,.0012)+strip(along+inset*.73,.0042);
            float inlay=strip(inset,.00076)*smoothstep(.009,.014,along)*(1-smoothstep(.037,.046,along));
            float crest=(middle+inlay+strip(diamond,.003))*(uv.y>.255 ? 1 : 0);
            wood=lerp(wood,brass,saturate(lip*.94+crest));
            float shadow=1-.36*exp2(-max(d-.037,0)*85);
            float3 frame=lerp(wood,bg*shadow,smoothstep(.036,.038,d));
            // Extend the sill past both uprights. Its lower reveal recedes
            // behind the walkway rather than drawing a border at foot level.
            float end=1-smoothstep(.431,.436,dx);
            float band=strip(uv.y-.269,.021)*end;
            float3 rail=float3(.117,.101,.195)*(.82+.42*smoothstep(.25,.283,uv.y));
            rail+=strip(uv.y-.284,.0016)*brass*.87+strip(uv.y-.276,.002)*brass*.22;
            rail+=strip(uv.y-.259,.002)*float3(.10,.065,.04);
            float foot=strip(dx-.41,.022)*strip(uv.y-.239,.013);
            frame=lerp(frame,wood*.83,foot);
            return lerp(frame,rail,band);
        }
        // The pavilion ends at each carved jamb. The open work area
        // remains alpha zero except where the actual actor crosses it.
        float4 alcove(float2 uv,float3 paint)
        {
            float2 p=float2(min(uv.x,2-uv.x)*1.777778,uv.y-_Wing.y);
            float2 edge=p-float2(_Wing.w*1.777778,_Wing.z-.012);
            float r=.18;
            float2 e=edge+r;
            float d=length(max(e,0))+min(max(e.x,e.y),0)-r;
            if(d>.002) return 0;
            float3 brass=lerp(float3(.99,.733,.443),float3(.853,.634,.483),saturate(uv.x));
            float3 plum=float3(.156,.102,.185)+float3(.124,.072,.068)*smoothstep(.005,.027,-d);
            plum+=.026*sin(p.y*64+p.x*19);
            float rim=strip(d+.004,.00155)+.59*strip(d+.011,.00084)+.85*strip(d+.032,.00136);
            float diamond=abs(p.y-.321)+abs(d+.021);
            float inlay=strip(diamond-.014,.0016)+strip(diamond,.005);
            plum=lerp(plum,brass,saturate(rim+inlay));
            float3 inside=paint*(1-.53*exp2(-max(-d-.036,0)*39));
            float3 frame=lerp(plum,inside,smoothstep(.035,.039,-d));
            float band=strip(p.y-.014,.014);
            frame=lerp(frame,float3(.125,.087,.15)+brass*strip(p.y-.023,.0013)*.76,band);
            float a=1-smoothstep(-.0009,.0009,d);
            return float4(frame*a,a);
        }
        float4 frag(v2f_img i):SV_Target
        {
            float2 uv=i.uv;
            if(_Wing.x>.5) uv=float2(uv.x*2,_Wing.y+uv.y*_Wing.z);
            float2 local=uv;
            if(_Wing.x>.5 && uv.x>1) local.x-=1;
            float3 c=tex2D(_Back,local).rgb;
            float2 d=local-.5;
            if (_Variant<1.5)
            {
                // Preserve the painted room, compress the brightest lights.
                c=c*(1-.165*smoothstep(.59,1,dot(c,float3(.30,.58,.12))));
                c=lerp(c,float3(.146,.166,.33),.095);
            }
            else
            {
                float2 p=(uv-_Letter.xy)*float2(1.77778,1);
                float sparkle=1-smoothstep(.159,.178,sqrt(abs(p.x))+sqrt(abs(p.y)));
                c+=_Letter.w*(float3(.98,.63,.28)*(.36*falloff(p,.059)+.87*falloff(p,.018))+sparkle*float3(1,.98,.8));
            }
            if(_Variant>1.5 && _Variant<2.5)
                c=lerp(c,float3(.217,.180,.340),.065);
            c*=1-.255*dot(d,d);
            float opacity=1;
            if (_Wing.x>.5)
            {
                float4 portal=alcove(uv,c);
                c=portal.rgb;
                opacity=portal.a;
            }
            else if (_Opening>.5)
            {
                float d=sill(uv);
                opacity=smoothstep(-.00075,.00075,d);
                c=frameWood(c,uv,d)*opacity;
            }
            [branch] if (_Recall.w>.004 && opacity>.98 &&
                abs(uv.x-_Recall.x)<.19 && abs(uv.y-_Recall.y)<.33)
                c=saturate(c+remembered(uv));
            float2 v=uv-_Place.xy;
            if(abs(v.x)<.25 && _Place.z>.5)
            {
                if(v.y<.045) c=ground(c,uv);
                float4 a=sampleActor(uv);
                if(a.a>.002)
                {
                    c=relight(c,uv,a);
                    opacity+=a.a*(1-opacity);
                }
            }
            return float4(c,opacity);
        }
        ENDCG
    }
    Pass
    {
        CGPROGRAM
        #pragma vertex vert_img
        #pragma fragment frag
        #pragma target 3.0
        #include "UnityCG.cginc"
        sampler2D _MainTex,_Light,_Ink,_Toon;
        float4 frag(v2f_img i):SV_Target
        {
            float4 t=float4(frac(i.uv*2),0,0);
            if (i.uv.y>.5)
                return i.uv.x<.5 ? tex2Dlod(_MainTex,t) : tex2Dlod(_Light,t);
            return i.uv.x<.5 ? tex2Dlod(_Ink,t) : tex2Dlod(_Toon,t);
        }
        ENDCG
    }
    Pass
    {
        CGPROGRAM
        #pragma vertex vert_img
        #pragma fragment frag
        #pragma target 3.0
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float _Variant,_Daylight,_Morning;
        float4 frag(v2f_img i):SV_Target
        {
            float2 uv=i.uv;
            float3 sky=tex2D(_MainTex,uv).rgb;
            // Tone the distant mountains before opaque objects enter the frame.
            if(_Variant>2.5)
            {
                float bright=smoothstep(.80,.98,sky.r);
                sky=lerp(sky*float3(.646,.592,.715)+float3(.050,.021,.053),sky,bright);
            }
            // Legacy path when daylight injection is inactive (_Daylight defaults to -1).
            if(_Daylight<-.5) return float4(sky,1);

            float d=saturate(_Daylight);
            float am=saturate(_Morning);
            // Smooth twilight envelope: strictly 0 at d=0 (midnight) and d>=0.95 (noon),
            // peaking at d=0.25 (08:00 dawn / 16:00 sunset) so AM/PM flips never jump.
            float lowSun=smoothstep(0,.18,d)*(1-smoothstep(.32,.95,d));
            float dayFactor=smoothstep(.06,.92,d);

            float luma=dot(sky,float3(.299,.587,.114));
            float warmLamp=smoothstep(.10,.28,sky.r-sky.b)*smoothstep(.45,.70,sky.r)*(1-smoothstep(.64,.72,uv.y));
            float2 moonDelta=(uv-float2(.710,.812))*float2(1.77778,1);
            float moonDisc=(1-smoothstep(.034,.062,length(moonDelta)))*smoothstep(.30,.52,luma);
            float skyHue=smoothstep(.14,.29,sky.b-sky.r);
            float vista=smoothstep(.295,.345,uv.y)*skyHue*(1-warmLamp)*(1-moonDisc);

            float cloud=vista*smoothstep(.355,.50,luma)*(1-smoothstep(.87,.96,uv.y));
            float mountain=vista*smoothstep(.66,.44,uv.y)*smoothstep(.45,.30,luma);
            float skyField=saturate(vista-cloud*.75-mountain*.85);
            float hDelta=(uv.y-.53)/.24;
            float horizon=exp(-hDelta*hDelta);
            float zenith=smoothstep(.55,.96,uv.y);
            float detail=saturate((luma-.22)/.34);

            // Shared midnight -> midday base (independent of _Morning for zero seam).
            float3 nightSky=lerp(float3(.10,.14,.30),float3(.17,.22,.43),(1-zenith)*.65+detail*.35);
            float3 noonSky=lerp(float3(.27,.49,.73),float3(.48,.66,.81),(1-zenith)*.70+detail*.30);
            float3 skyCol=lerp(nightSky,noonSky,dayFactor);

            float3 nightCloud=lerp(float3(.20,.23,.43),float3(.33,.34,.56),detail);
            float3 noonCloud=lerp(float3(.59,.67,.75),float3(.73,.78,.83),detail);
            float3 cloudCol=lerp(nightCloud,noonCloud,dayFactor);

            float3 nightMtn=lerp(float3(.11,.14,.29),float3(.19,.22,.41),detail);
            float3 noonMtn=lerp(float3(.26,.41,.57),float3(.41,.55,.68),detail);
            float3 mtnCol=lerp(nightMtn,noonMtn,dayFactor);

            // Distinct AM (cool celadon sky + pale rose-gold dawn mist) vs
            // PM (twilight plum zenith + amber-apricot sunset glow).
            float eastGlow=horizon*(.62+.38*(1-uv.x));
            float westGlow=horizon*(.62+.38*uv.x);

            float3 dawnSky=lerp(float3(.30,.54,.68),float3(.88,.72,.61),eastGlow*.78);
            float3 sunsetSky=lerp(float3(.26,.20,.41),float3(.87,.45,.27),westGlow*.88);
            float3 dawnCloud=lerp(float3(.58,.68,.74),float3(.87,.74,.67),.38+.48*eastGlow);
            float3 sunsetCloud=lerp(float3(.53,.32,.43),float3(.88,.54,.35),.30+.62*westGlow);
            float3 dawnMtn=lerp(float3(.24,.40,.50),float3(.46,.55,.58),detail*.65+eastGlow*.35);
            float3 sunsetMtn=lerp(float3(.28,.18,.33),float3(.51,.31,.33),detail*.60+westGlow*.40);

            skyCol=lerp(skyCol,lerp(sunsetSky,dawnSky,am),lowSun*.90);
            cloudCol=lerp(cloudCol,lerp(sunsetCloud,dawnCloud,am),lowSun*.90);
            mtnCol=lerp(mtnCol,lerp(sunsetMtn,dawnMtn,am),lowSun*.88);

            float wSum=max(skyField+cloud+mountain,.0001);
            float3 vistaCol=(skyCol*skyField+cloudCol*cloud+mtnCol*mountain)/wSum;
            vistaCol=saturate(vistaCol*(.88+.24*detail));

            // Cohesive ambient bounce on foreground pavilion wood/floor/wisteria.
            float3 fgTint=lerp(float3(.80,.82,.96),float3(1.10,1.09,1.06),dayFactor);
            fgTint=lerp(fgTint,lerp(float3(1.12,.91,.84),float3(1.02,1.04,1.04),am),lowSun*.65);
            float3 fgCol=saturate(sky*fgTint);
            float floorPool=(1-smoothstep(.28,.34,uv.y))*smoothstep(.20,.40,sky.b-sky.r);
            float3 poolWarm=lerp(float3(.96,.72,.64),float3(.92,.88,.84),am);
            fgCol=lerp(fgCol,saturate(fgCol*lerp(float3(1,1,1),poolWarm,lowSun*.72)),floorPool);

            float3 outCol=lerp(fgCol,vistaCol,vista);

            // Moon: bright at night, tinted at twilight, smoothly dissolved into midday sky.
            float3 moonTint=lerp(float3(.96,.93,.90),lerp(float3(.96,.80,.68),float3(.92,.91,.89),am),lowSun*.70);
            float moonVis=lerp(1,.06,smoothstep(.08,.70,d));
            float3 moonCol=lerp(skyCol,saturate(sky*moonTint),moonVis);
            outCol=lerp(outCol,moonCol,moonDisc);

            // Distant pavilion warm lights stay luminous at night/dusk, settle gently in daylight.
            float3 lampNight=saturate(sky*float3(1.06,1.00,.86));
            float3 lampDay=lerp(sky,mtnCol,.58);
            outCol=lerp(outCol,lerp(lampNight,lampDay,smoothstep(.30,.92,d)),warmLamp);

            return float4(saturate(outCol),1);
        }
        ENDCG
    }
 }
}

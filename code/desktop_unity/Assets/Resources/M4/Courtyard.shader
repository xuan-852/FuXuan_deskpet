Shader "Hidden/FuXuan/Courtyard"
{
 Properties {
    _MainTex ("Premultiplied actor", 2D) = "black" {}
    _Sky ("Painted distance", 2D) = "black" {}
    _Post ("Letter stand", 2D) = "black" {}
 }
 SubShader {
  Pass {
    Cull Off ZWrite Off ZTest Always
    CGPROGRAM
    #pragma vertex vert_img
    #pragma fragment frag
    #pragma target 3.0
    #include "UnityCG.cginc"
    sampler2D _Sky, _MainTex, _Post;
    float4 _Actor, _Soles, _Place, _Letter;
    float _Clock;
    float rad(float2 p, float2 axes)
    {
        p/=axes;
        return exp2(-dot(p,p));
    }
    float noise21(float2 p)
    {
        float3 h=frac(p.xyx*.1031);
        h+=dot(h,h.yzx+33.33);
        return frac((h.x+h.y)*h.z);
    }
    float mist(float2 p)
    {
        float2 b=floor(p),w=frac(p);
        w=w*w*(3-2*w);
        return lerp(lerp(noise21(b),noise21(b+float2(1,0)),w.x),
                    lerp(noise21(b+float2(0,1)),noise21(b+1),w.x),w.y);
    }
    float inside(float2 p) { return step(max(abs(p.x-.5),abs(p.y-.5)),.5); }
    float4 actor(float2 p)
    {
        float2 tc=(p-_Actor.xy)/_Actor.zw;
        return tex2Dlod(_MainTex,float4(saturate(tc),0,0))*inside(tc)*_Place.z;
    }
    float3 casket(float3 c, float2 uv)
    {
        float2 o = float2(.815,.193);
        float2 s = float2(.106,.275);
        float2 tc = (uv-o)/s;
        float2 p = uv-float2(.872,.210);
        c*=1-.59*rad(p,float2(.063,.011));
        float2 mirror = float2(tc.x, -tc.y*.9);
        float4 ghost = tex2D(_Post,saturate(mirror));
        c=lerp(c,ghost.rgb*.58,inside(mirror)*ghost.a*exp2(-mirror.y*4)*.39);
        float4 m=tex2D(_Post,saturate(tc));
        float glow = smoothstep(1.85,2.46,_Letter.z)*(1-smoothstep(2.6,7.2,_Letter.z));
        float flicker=1+.20*sin(_Clock*2.7)+.09*sin(_Clock*4.3);
        c=lerp(c,m.rgb*float3(.84,.84,.94),m.a*inside(tc));
        c+=float3(.96,.46,.18)*rad(uv-float2(.831,.386),float2(.019,.031))*(.24+.30*glow)*flicker;
        c+=float3(1,.58,.25)*rad(uv-float2(.834,.131),float2(.014,.070))*.19*flicker;
        c+=float3(.99,.66,.31)*rad(uv-float2(.877,.422),float2(.031,.021))*glow*.45;
        return c;
    }
    fixed4 frag(v2f_img i):SV_Target
    {
        float2 uv=i.uv;
        float t=_Clock;
        float3 c=tex2D(_Sky,uv).rgb;
        float2 amber=float2(.062,.44);
        float lamp=.045*sin(t*2)+.018*sin(t*4.87)+.032*sin(t*.57);
        c+=float3(1,.59,.25)*lamp*(rad(uv-amber,float2(.114,.14))+rad(uv-float2(.074,.113),float2(.067,.24)));
        // Air and drifting cloud wisps have independent time and depth.
        float haze=mist(uv*float2(12,23)+float2(.089*t,.01*t));
        float fine=mist(uv*float2(31,59)+float2(.15*t,.013*t));
        float sky=smoothstep(.41,.5,uv.y)*smoothstep(.19,.25,uv.x)*(1-smoothstep(.92,.97,uv.x));
        float altitude=rad(uv-float2(.60,.496),float2(.58,.059));
        c=lerp(c,float3(.704,.682,.892),sky*altitude*smoothstep(.29,.87,haze*.70+fine*.30)*.245);
        c+=sky*float3(.096,.104,.18)*smoothstep(.76,.99,c.b)*(.4+.5*sin(t*2.2+uv.x*84+uv.y*16))*step(.68,uv.y);
        float2 px=uv*float2(20,10);
        float2 tile=floor(px);
        float n=noise21(tile);
        float2 w=frac(px)-.5-.31*float2(sin(34*n+t*.43),sin(t*.6+92*n));
        float dust=rad(w,.019)*.73+rad(w,.072)*.105;
        c+=float3(1,.77,.45)*dust*saturate(sin(n*82+t*1.1))*smoothstep(.54,.83,n)*smoothstep(.03,.35,uv.y);
        if(uv.x>.71 && uv.y<.52) c=casket(c,uv);
        float2 base=_Place.xy;
        float2 v=uv-base;
        if(abs(v.x)<.32 && _Place.z>.5)
        {
            // Reflect the live model, fading across the lacquer grain.
            float2 reflected=float2(uv.x+.002*(fine-.5),base.y-v.y*1.17);
            float4 mirror=actor(reflected);
            float amount=smoothstep(.0,.008,-v.y)*exp2(-abs(v.y)*19)*.26;
            c=lerp(c,mirror.rgb+c*(1-mirror.a),amount);
            float2 offset=float2(v.x-.68*v.y,v.y+.008);
            c*=1-.48*rad(offset,float2(.084,.014));
            float2 feet=float2(_Soles.x,_Soles.z);
            c*=1-.57*rad(float2(uv.x-feet.x,v.y),float2(.021,.005));
            c*=1-.57*rad(float2(uv.x-feet.y,v.y),float2(.021,.005));
            float4 a=actor(uv);
            float4 behind=actor(uv+float2(.0012,.002));
            float rim=max(a.a-behind.a,0);
            float moon=smoothstep(.18,.62,uv.x);
            float3 light=lerp(float3(.99,.847,.814),float3(.86,.836,.981),moon);
            light*=.86+.14*smoothstep(.02,.33,v.y);
            float3 reflectedSky=float3(.045,.041,.092)*(1-smoothstep(.0,.45,v.y));
            float3 toned=a.rgb*light+a.a*reflectedSky*(1-a.rgb);
            c=toned+c*(1-a.a)+rim*float3(.42,.41,.53);
        }
        if(_Letter.w>0)
        {
            float2 p=(uv-_Letter.xy)*float2(1.77778,1);
            float d=sqrt(abs(p.x))+sqrt(abs(p.y));
            float star=1-smoothstep(.163,.183,d);
            c+=_Letter.w*(float3(.98,.63,.28)*(.36*rad(p,.059)+.87*rad(p,.018))+star*float3(1,.98,.8));
        }
        return fixed4(c,1);
    }
    ENDCG
  }
 }
}

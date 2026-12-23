Shader "Hidden/FuXuan/CourtyardSet"
{
    Properties
    {
        [HideInInspector] _Air ("Clock and wind", Vector) = (0,0,0,0)
    }
    SubShader
    {
        CGINCLUDE
        #include "UnityCG.cginc"
        float4x4 _Pose;
        float4 _Air;
        float _Fire;
        float _Field;
        float3 _Lantern;

        struct Vertex
        {
            float4 position : POSITION;
            float3 normal : NORMAL;
            float4 paint : COLOR;
        };
        struct Pixel
        {
            float4 position : SV_POSITION;
            float3 p : TEXCOORD0;
            float3 n : TEXCOORD1;
            float4 paint : TEXCOORD2;
        };
        Pixel vert(Vertex v)
        {
            Pixel o;
            o.p = mul(_Pose,v.position).xyz;
            // Off-axis projection straight into the shared render texture.
            float depth = 18-o.p.z;
            float2 xy = float2(8,5.826)+(o.p.xy-float2(0,4.35))*(18/depth);
            float2 ndc = xy*float2(.125,2.0/9.0)-1;
            #if UNITY_UV_STARTS_AT_TOP
                ndc.y=-ndc.y;
            #endif
            #if defined(UNITY_REVERSED_Z)
                float z=1;
            #else
                float z=depth-1;
            #endif
            o.position=float4(ndc*depth,z,depth);
            o.n = mul((float3x3)_Pose,v.normal);
            o.paint = v.paint;
            return o;
        }
        float3 display(float3 c)
        {
            #if defined(UNITY_COLORSPACE_GAMMA)
                return saturate(c);
            #else
                return GammaToLinearSpace(saturate(c));
            #endif
        }
        static const float3 amber = float3(1,.478,.168);
        static const float3 moon = float3(.572,.766,1);
        static const float3 glow = float3(5.393,1.83,-1.8);
        static const float3 eye = float3(0,4.35,18);
        float flicker(float x)
        {
            float cleanFire = max(0,_Fire);
            float softFire = cleanFire/(1+.24*max(0,cleanFire-1));
            return lerp(softFire,1+.026*sin(_Air.x*3.12),smoothstep(-1,1,x));
        }
        float wash(float2 p,float2 stretch)
        {
            p/=stretch;
            return exp2(-dot(p,p));
        }
        ENDCG

        Pass
        {
            Name "CelAndLacquer"
            ZTest LEqual
            Cull Off
            ZWrite On
            Blend Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            float hash(float2 f)
            {
                float3 h = frac(f.xyx * float3(.1071,.1031,.1093));
                h += dot(h,h.zxy+19.19);
                return frac((h.x+h.z)*h.y);
            }
            float brush(float2 p)
            {
                float2 f = frac(p);
                f = f*f*(3-2*f);
                p = floor(p);
                return lerp(lerp(hash(p),hash(p+float2(1,0)),f.x),
                            lerp(hash(p+float2(0,1)),hash(p+1),f.x),f.y);
            }
            float band(float d,float width,float aa)
            {
                return 1-smoothstep(width-aa,width+aa,abs(d));
            }
            float postShade(float2 p,float2 center,float2 spread)
            {
                float2 d = p-center;
                return wash(d,spread)*.74+wash(d,spread*1.43)*.26;
            }
            float3 polishedFloor(float2 p)
            {
                float2 aa = fwidth(p)*.72;
                float row = (p.y+6)*1.1;
                float seam = frac(row+.5)-.5;
                float joint = (p.x+8.12*hash(float2(5,floor(row))))/8.12;
                float edge = (frac(joint+.5)-.5)*8.12;
                float bevel = max(band(seam,.026,aa.y),band(edge,.010,aa.x));
                float wood = hash(float2(floor(row),floor(joint)));
                float streaks = brush(float2(.75,9.5)*p);
                float fine = brush(float2(.58,21.7)*p + streaks*.28);
                float grain = (wood-.5)*.8+(fine-.5)*.32+(streaks-.5)*.29;

                // Streaks of the moonlit sky caught on satin varnish.
                float3 floorTone = lerp(float3(.255,.192,.262),float3(.128,.103,.188),
                                        smoothstep(-6,4.9,p.y));
                float cold = wash(p-float2(3.85,-.20),float2(3.45,8.7));
                float halo = wash(p-float2(4.03,-1.4),float2(1.22,5.4));
                float sheen = smoothstep(.38,.84,fine*.58+streaks*.42);
                float3 c = floorTone + moon * (.054+.151*cold+halo*(.083+.135*sheen));
                c += float3(.034,.026,.06)*wash(p-float2(0,-3),float2(7,2));
                c *= (1+.23*grain);

                // Dedicated plank edges and twin brass perimeter inlays.
                c *= 1-.31*bevel;
                c += moon*band(seam-.053,.011,aa.y)*.047;
                float frame = max((abs(p.x)-7.7)*1.63,-p.y-5.18);
                float accent = max(band(frame,.022,aa.y),band(frame+.127,.013,aa.y));
                c = lerp(c,float3(.657,.414,.247),accent*.66);

                // The back rail projects its post shadows into the gallery.
                float dz = p.y+6;
                float col = (frac((p.x+.68*dz)/2.5+.5)-.5)*2.5;
                float bars = max(band(dz-1.34,.075,.075),band(dz-1.10,.047,.065));
                bars = max(bars,band(dz-.355,.044,.075));
                bars = max(bars,band(col,.122,.072)*(1-smoothstep(1.28,1.63,dz)));
                c *= 1-.18*bars;
                c *= 1-.35*exp2(-max(dz,0)*4.4);
                // Contact and lifted castOffset shadows are kept separate.
                float2 desk = p-float2(-7.25,-1.20);
                float2 mail = p-float2(6.41,-1.80);
                float2 pillar = p-(p.x<0?float2(-9.08,-2.58):float2(8.62,-2));
                float ao = postShade(desk,0,float2(2.2,1.07));
                ao += postShade(mail,0,float2(.78,.61));
                ao += postShade(pillar,0,float2(.75,.59));
                float2 deskFeet = abs(desk)-float2(1.70,.72);
                float2 mailFeet = abs(mail)-float2(.60,.392);
                ao += wash(deskFeet,float2(.245,.203))*.9;
                ao += wash(mailFeet,float2(.175,.125))*.86;
                c *= max(.24,1-.56*ao);
                float2 castOffset = float2(mail.x+.68*mail.y,mail.y-2.59);
                float s = band(castOffset.x,.848,.145)*band(castOffset.y,.90,.143);
                s = max(s,band(abs(castOffset.x)-.59,.072,.085)*band(mail.y,.77,.14));
                c *= 1-s*.23;
                // Warm highlights follow the exposed faces of the two lamps.
                float2 pool = p-float2(_Lantern.x+.28,1.33);
                float2 wick = p-float2(5.32,.5);
                float warmth = .16*wash(pool,float2(1.95,3.32));
                warmth += (.23+.21*sheen)*wash(pool,float2(.61,2.51));
                warmth += (.13+.09*sheen)*wash(wick,float2(.53,2.64));
                c += amber*warmth*flicker(p.x)*(1-.38*bevel);
                return c;
            }

            half4 frag(Pixel i) : SV_Target
            {
                float3 p = i.p;
                float mat = i.paint.a*255;
                if (mat>3.5) return half4(display(polishedFloor(p.xz)),1);
                float3 n = normalize(i.n);
                float brass = step(1.5,mat);
                float3 toward = normalize(eye-p);
                float3 ray = normalize(float3(.57,.86,-.76));
                float facing = dot(n,ray);
                float lift = .24 + .33*smoothstep(-.46,-.35,facing)
                                  + .43*smoothstep(.175,.25,facing);
                float3 swatch = i.paint.rgb;
                float3 c = swatch * lerp(float3(.44,.334,.57), float3(.94,.919,1.12),lift);
                c += moon * (.016+.031*lift);
                float d = saturate(dot(n,normalize(ray+toward)));
                float shine = smoothstep(.835,.893,d)*.21 + smoothstep(.97,.99,d)*.54;
                c += moon*shine*(.21+.79*brass);
                float3 toLamp = _Lantern-p;
                float3 toPost = glow-p;
                float f = flicker(p.x);
                float fPost = 1+.026*sin(_Air.x*3.12);
                float lampDist2 = dot(toLamp,toLamp);
                float bounceLamp = (.42+.62*saturate(dot(n,normalize(toLamp))))/
                               (1+1.42*lampDist2);
                float deskTopSheen = smoothstep(.35,.95,n.y)*saturate(dot(n,normalize(toLamp+toward)))/(1+1.15*lampDist2);
                float bouncePost = (.26+.36*saturate(dot(n,normalize(toPost))))/
                            (1+5.6*dot(toPost,toPost));
                c += amber * (bounceLamp*f + deskTopSheen*f*.34 + bouncePost*fPost) * (.22+.92*swatch+.30*brass);
                if (mat>2.5)
                {
                    float inside = step(0,p.x);
                    float3 lanternUV = lerp(p-_Lantern,(p-glow)/.38,inside);
                    float flame = saturate(1-dot(lanternUV.xy,lanternUV.xy)*1.99);
                    float strip = band(frac(lanternUV.y*8+.5)-.5,.035,.079);
                    float3 litGlass = lerp(float3(.945,.363,.117),float3(1.11,.925,.61),flame);
                    float3 unlitGlass = float3(.22,.18,.30);
                    float glassLevel = lerp(saturate(f),1,inside);
                    c = lerp(unlitGlass,litGlass,glassLevel);
                    c *= (.96+.05*lerp(f,fPost,inside))*(1-.077*strip);
                }
                // Darken tucked faces, lift the silhouette against deep sky.
                c *= 1-.22*(1-smoothstep(.045,.238,abs(dot(n,toward))));
                c *= .76+.24*smoothstep(0,.44,p.y);
                c = lerp(c,float3(.302,.285,.464),(1-smoothstep(-6.35,-3.12,p.z))*.248);
                // Shelves and lattice stay beneath the foreground exposure.
                if (p.z < -3.21 && p.x < -6.73)
                {
                    float upper = 1-smoothstep(.47,1.12,frac(p.y/1.16)*1.16);
                    c *= (.70+.20*upper);
                    c = lerp(c,float3(.128,.113,.225),.203);
                }
                if (p.z < -5.71)
                {
                    c = lerp(c,float3(.226,.175,.332),.31);
                    c *= .88;
                }
                // The warm interior bounce becomes visible with the raised lid.
                if (p.x>5.91 && p.x<6.92 && p.z>-1.55 && p.z<-1.407)
                    c += _Air.w*float3(.398,.284,.136)*smoothstep(2.36,2.54,p.y);
                c += _Air.w*wash(p.xy-float2(6.41,1.823),float2(.249,.18))*amber*.65;
                c += f*float3(.081,.045,.025)*wash(p.xy-float2(-6.61,1.35),float2(2.1,.84));
                c *= 1-.18*smoothstep(.16,.57,dot(c,float3(.36,.55,.09)))*step(mat,2.50);
                // Light raised by the field on the actual moving surface.
                float rim = pow(saturate(1-abs(dot(n,toward))),2);
                float bandlight = .5+.5*cos(7*p.y-3*_Air.x+2*p.x);
                c += _Field*(float3(.198,.139,.17)*swatch + float3(.52,.27,.57)*rim
                    + float3(.074,.025,.071)*bandlight);
                return half4(display(c),1);
            }
            ENDCG
        }
        Pass
        {
            Name "LightScatter"
            ZTest Always
            ZWrite Off
            Blend One One
            ColorMask RGB
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment flare
            #pragma target 3.0
            half4 flare(Pixel i) : SV_Target
            {
                float unit = step(0,i.p.x);
                float2 q = lerp(i.p.xy-_Lantern.xy,(i.p.xy-glow.xy)/.418,unit);
                float w = .17*wash(q,float2(.88,1.02))+.092*wash(q,float2(.434,.62));
                w *= 1-smoothstep(1.19,1.65,max(abs(q.x),abs(q.y)));
                return half4(display(amber*w*flicker(i.p.x)),0);
            }
            ENDCG
        }

        // The painted variant has its own floor. Leave it intact except for
        // contact shadows and the grazing pools of warm reflected light.
        Pass
        {
            Name "Contact"
            ZTest Always
            ZWrite Off
            Cull Off
            ColorMask RGB
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment contact
            #pragma target 3.0
            half4 contact(Pixel i) : SV_Target
            {
                float2 p = i.p.xz;
                float2 desk = p-float2(-7.25,-1.2);
                float2 post = p-float2(6.41,-1.8);
                float shade = .79*wash(desk,float2(2.25,1.29));
                shade += .70*wash(post,float2(.93,.73));
                shade += .46*wash(abs(post)-float2(.60,.392),float2(.182,.18));
                shade += .56*wash(abs(desk)-float2(1.70,.72),float2(.316,.242));
                float streak = .77+.16*cos(18*p.y+sin(5*p.y))+.07*sin(31*p.y);
                float2 pool = p-float2(_Lantern.x+.77,1.21);
                float3 c = amber*flicker(p.x)*(.161*wash(pool,float2(1.94,2.9))+
                    streak*(.234*wash(pool,float2(.576,2.53)) +
                        .14*wash(p-float2(5.32,.5),float2(.48,2.02))));
                c *= 1-.78*saturate(shade);
                c += moon*.032*shade;
                return half4(display(c),min(.89,shade));
            }
            ENDCG
        }
        Pass
        {
            Name "Suspension"
            ZTest Always
            ZWrite Off
            Blend One One
            ColorMask RGB
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fieldLight
            #pragma target 3.0
            float4 _AuraPoint;
            half4 fieldLight(Pixel i) : SV_Target
            {
                float2 p=i.p.xy-_AuraPoint.xy;
                float2 local=(p+float2(0,.322))*float2(1,3.7);
                float r=length(local);
                float phi=atan2(local.y,local.x+.0001);
                float beads=pow(max(0,cos(6*phi+_Air.x*1.32)),12);
                float ripples=1-smoothstep(.006,.032,abs(r-.513));
                float inside=1-smoothstep(.002,.021,abs(r-.441));
                float glint=(1-smoothstep(.01,.078,abs(r-.51)))*beads;
                float haze=exp2(-dot(p,p)*4.7);
                float3 c=float3(.146,.076,.21)*haze+
                    float3(1,.49,.77)*(.23*ripples+.20*inside+.82*glint);
                return half4(display(c*_AuraPoint.w),0);
            }
            ENDCG
        }
    }
    Fallback Off
}

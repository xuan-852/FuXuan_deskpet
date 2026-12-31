// Local white dragon atlas, with garment-specific lilac pen and two value bands.
// The mesh carries both sides of open cloth. Only the expanded hull is culled.
Shader "FuXuan/DragonInk47"
{
    Properties
    {
        _MainTex ("Painted atlas", 2D) = "white" {}
        _Color ("Fabric tint", Color) = (1,1,1,1)
        _Ink47 ("Contour", Color) = (0.25,0.20,0.36,1)
        _Shade47 ("Cool half tone", Color) = (0.80,0.75,0.93,1)
        _Stroke47 ("Pen in pixels", Range(0,3)) = 1.0
        _Porcelain47 ("Face and skin", Range(0,1)) = 0
        _Value47 ("Fabric brightness", Range(0.5,1.3)) = 1
        _Paint47 ("Vertex colour mode", Range(0,2)) = 0
        _AlphaScale ("Desktop fade", Range(0,1)) = 1
    }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex;
    half4 _Color, _Ink47, _Shade47;
    float _Stroke47, _Porcelain47, _Value47, _AlphaScale, _Paint47;
    struct Mesh47 { float4 pos:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; half4 paint:COLOR; };
    struct Out47 { float4 pos:SV_POSITION; float3 n:TEXCOORD0; float2 uv:TEXCOORD1; half4 paint:TEXCOORD2; };
    Out47 project47(Mesh47 v)
    {
        Out47 o;
        o.pos = UnityObjectToClipPos(v.pos);
        o.n = mul((float3x3)UNITY_MATRIX_V, UnityObjectToWorldNormal(v.normal));
        o.uv = v.uv;
        o.paint = v.paint;
        return o;
    }
    ENDCG
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "PAPER"
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex project47
            #pragma fragment paper47
            half4 paper47(Out47 i, float facing:VFACE) : SV_Target
            {
                float3 n = normalize(i.n) * (facing >= 0 ? 1 : -1);
                float3 albedo = tex2Dbias(_MainTex, float4(i.uv, 0, -.46)).rgb * _Color.rgb;
                // Eye pigment is painted in display colours. Face alpha is a
                // local colour mask, never the opacity of the body or garment.
                if (_Paint47 > 1.5) return half4(i.paint.rgb, _AlphaScale);
                if (_Paint47 > .5) albedo = lerp(albedo, i.paint.rgb, i.paint.a);
                // Expand the compressed dark end of the baked atlas without
                // burning the white highlights out of the dress and hair.
                float y = dot(albedo, float3(.299,.587,.114));
                float depth = 1 - smoothstep(.43,.95,y);
                float3 pigment = lerp(y.xxx, albedo, 1.14);
                pigment *= (1 - .315 * depth) * _Value47;
                float ndl = dot(n, normalize(float3(-.46,.65,.60)));
                float shadow = 1 - smoothstep(.11,.30,ndl);
                float rim = pow(1 - saturate(abs(n.z)), 3.0);
                float shade = saturate(.55 * shadow + .23 * (1 - saturate(ndl)) + .15 * rim);
                float porcelain = _Porcelain47;
                float3 tint = _Shade47.rgb, ink = _Ink47.rgb;
                if (_Paint47 > .5)
                {
                    // Smoothly separate warm skin from cool white hair on the
                    // shared atlas. Facial paint always takes priority.
                    porcelain = max(i.paint.a, smoothstep(.008, .090, albedo.r - albedo.b));
                    tint = lerp(float3(.78,.73,.90), float3(.98,.72,.77), porcelain);
                    ink = lerp(float3(.235,.19,.34), float3(.43,.25,.34), porcelain);
                }
                shade *= 1 - .76 * porcelain;
                float3 c = pigment * lerp(1.0.xxx, tint, shade);
                c = lerp(c, ink, rim * lerp(.18,.055,porcelain));
                return half4(saturate(c), _AlphaScale);
            }
            ENDCG
        }
        Pass
        {
            Name "LINE"
            Cull Front
            ZWrite On
            Offset 1.6, 3
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex lineVertex47
            #pragma fragment line47
            Out47 lineVertex47(Mesh47 v)
            {
                Out47 o = project47(v);
                float2 xy = o.n.xy;
                float2 unit = xy * rsqrt(max(.06, dot(xy,xy)));
                float width = _Stroke47 * clamp(_ScreenParams.y / 760.0, .72, 1.6);
                o.pos.xy += (2.0 * width * o.pos.w / _ScreenParams.xy) * unit;
                return o;
            }
            half4 line47(Out47 i) : SV_Target
            {
                // Reverse faces of an open sleeve or skirt are already shaded by
                // the fabric pass. Only near-tangent edges carry a pen stroke.
                clip(_Stroke47 - .001);
                clip(.44 - abs(normalize(i.n).z));
                return half4(_Ink47.rgb, _AlphaScale);
            }
            ENDCG
        }
    }
    Fallback Off
}

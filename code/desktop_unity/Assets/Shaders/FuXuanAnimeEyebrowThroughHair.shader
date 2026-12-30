Shader "FuXuan/AnimeEyebrowThroughHair"
{
    Properties
    {
        _MainTex ("脸部贴图 (脸.png)", 2D) = "white" {}
        _Color ("眉睫染色", Color) = (0.58, 0.34, 0.44, 1)
        _Saturation ("饱和度", Range(0.3, 2.0)) = 1.24
        _Warmth ("暖度", Range(-0.5, 0.5)) = 0.08
        _ValueScale ("明度", Range(0.3, 1.4)) = 0.56
        _ThroughHairAlpha ("透刘海显示不透明度 (HSR 标准)", Range(0.0, 0.9)) = 0.56
        _AlphaScale ("整体不透明度", Range(0, 1)) = 1.0
        [HideInInspector] _FXFaceFront ("Calibrated head axis", Vector) = (0,0,0,0)
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_ST;
    fixed4 _Color;
    float _Saturation;
    float _Warmth;
    float _ValueScale;
    float _ThroughHairAlpha;
    float _AlphaScale;
    float4 _FXFaceFront;

    float3 RgbToHsv(float3 c)
    {
        float4 K = float4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
        float4 p = lerp(float4(c.bg, K.wz), float4(c.gb, K.xy), step(c.b, c.g));
        float4 q = lerp(float4(p.xyw, c.r), float4(c.r, p.yzx), step(p.x, c.r));
        float d = q.x - min(q.w, q.y);
        float e = 1.0e-10;
        return float3(abs(q.z + (q.w - q.y) / (6.0 * d + e)), d / (q.x + e), q.x);
    }

    float3 HsvToRgb(float3 c)
    {
        float4 K = float4(1.0, 2.0 / 3.0, 1.0 / 3.0, 3.0);
        float3 p = abs(frac(c.xxx + K.xyz) * 6.0 - K.www);
        return c.z * lerp(K.xxx, saturate(p - K.xxx), c.y);
    }

    float3 GradeBrow(float3 rgb)
    {
        float3 hsv = RgbToHsv(max(rgb, 0.0));
        hsv.y = saturate(hsv.y * _Saturation);
        hsv.z *= _ValueScale;
        float3 graded = HsvToRgb(hsv);
        float3 warmMul = float3(1.0 + _Warmth * 0.18, 1.0 + _Warmth * 0.02, 1.0 - _Warmth * 0.20);
        return saturate(graded * warmMul * _Color.rgb);
    }

    struct appdata
    {
        float4 vertex : POSITION;
        float2 uv : TEXCOORD0;
    };

    struct v2f
    {
        float4 pos : SV_POSITION;
        float3 world : TEXCOORD1;
        float2 uv : TEXCOORD0;
    };

    v2f vert(appdata v)
    {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
        o.uv = TRANSFORM_TEX(v.uv, _MainTex);
        return o;
    }
    ENDCG

    SubShader
    {
        // 在头发 (Geometry+10, Stencil=2) 之后渲染
        Tags { "RenderType"="Opaque" "Queue"="Geometry+15" }
        LOD 100

        // Pass 1: 未被刘海遮挡的正常实色睫毛/眉毛
        Pass
        {
            Name "EYEBROW_OPAQUE"
            Cull Off
            ZWrite On
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragOpaque

            fixed4 fragOpaque(v2f i) : SV_Target
            {
                fixed4 tex = tex2D(_MainTex, i.uv);
                return fixed4(GradeBrow(tex.rgb), saturate(_AlphaScale));
            }
            ENDCG
        }

        // Pass 2: 被头发 (Stencil=2) 遮挡时以半透明穿透刘海（星穹铁道/原神标准 NPR 眉眼透发）
        Pass
        {
            Name "EYEBROW_THROUGH_HAIR"
            Cull Off
            ZWrite Off
            ZTest Greater
            Blend SrcAlpha OneMinusSrcAlpha, Zero One

            Stencil
            {
                Ref 2
                Comp Equal
            }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragThrough

            fixed4 fragThrough(v2f i) : SV_Target
            {
                fixed4 tex = tex2D(_MainTex, i.uv);
                // The hair stencil includes the back of the head. Only the
                // fringe is meant to allow an occluded brow to show through.
                float3 view = normalize(lerp(UnityWorldSpaceViewDir(i.world),
                                             UNITY_MATRIX_V[2].xyz, unity_OrthoParams.w));
                float fringe = smoothstep(.045, .52, dot(view, _FXFaceFront.xyz));
                float a = saturate(_ThroughHairAlpha * _AlphaScale) * lerp(1, fringe, _FXFaceFront.w);
                return fixed4(GradeBrow(tex.rgb), a);
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}

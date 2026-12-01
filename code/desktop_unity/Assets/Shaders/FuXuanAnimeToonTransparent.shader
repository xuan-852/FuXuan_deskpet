Shader "FuXuan/AnimeToonTransparent"
{
    Properties
    {
        [Header(Base Texture and Color Grading)]
        _MainTex ("主贴图 (Albedo RGBA)", 2D) = "white" {}
        _Color ("整体染色 (Tint Color)", Color) = (1, 1, 1, 1)
        _HueShift ("色相微调 (Hue Shift)", Range(-0.15, 0.15)) = 0.0
        _Saturation ("饱和度 (Saturation)", Range(0.5, 2.0)) = 1.20
        _Warmth ("暖度偏移 (Warmth)", Range(-0.5, 0.5)) = 0.10
        _ValueScale ("明度 (Brightness)", Range(0.5, 1.5)) = 0.98

        [Header(Anime Cel Shading)]
        _FlatFace ("脸部平坦柔光 (0=衣纱二阶明暗, 1=表情/目影平坦)", Range(0, 1)) = 1.0
        _ShadowColor ("阴影色 (Shadow Color)", Color) = (0.78, 0.68, 0.84, 1)
        _ShadowThreshold ("明暗分界阈值 (Threshold)", Range(-0.5, 0.8)) = 0.15
        _ShadowSmooth ("明暗过渡柔度 (Smoothness)", Range(0.002, 0.25)) = 0.045

        [Header(Transparency and DWM Fade)]
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("剔除模式 (0=Off, 2=Back)", Float) = 2.0
        _AlphaScale ("叠层透明乘数 (Alpha)", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        Pass
        {
            Name "ANIME_TRANSPARENT"
            Cull [_CullMode]
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _HueShift;
            float _Saturation;
            float _Warmth;
            float _ValueScale;
            float _FlatFace;
            fixed4 _ShadowColor;
            float _ShadowThreshold;
            float _ShadowSmooth;
            float _AlphaScale;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float3 worldPos : TEXCOORD2;
            };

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

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag(v2f i, fixed facing : VFACE) : SV_Target
            {
                fixed4 tex = tex2D(_MainTex, i.uv);
                float outAlpha = saturate(tex.a * _Color.a * _AlphaScale);
                if (outAlpha <= 0.002) discard;

                float3 hsv = RgbToHsv(max(tex.rgb, 0.0));
                hsv.x = frac(hsv.x + _HueShift + 1.0);
                hsv.y = saturate(hsv.y * _Saturation);
                hsv.z *= _ValueScale;
                float3 graded = HsvToRgb(hsv);
                graded *= float3(1.0 + _Warmth * 0.22, 1.0 + _Warmth * 0.02, 1.0 - _Warmth * 0.24);
                graded = saturate(graded * _Color.rgb);

                float3 n = normalize(i.worldNormal) * (facing > 0 ? 1.0 : -1.0);
                float3 worldLight = (_WorldSpaceLightPos0.w == 0.0)
                    ? normalize(_WorldSpaceLightPos0.xyz)
                    : normalize(_WorldSpaceLightPos0.xyz - i.worldPos);
                if (dot(worldLight, worldLight) < 0.0001) worldLight = normalize(float3(0.35, 0.72, -0.55));
                float3 camRight = UNITY_MATRIX_I_V._m00_m10_m20;
                float3 camUp = UNITY_MATRIX_I_V._m01_m11_m21;
                float3 camToViewer = UNITY_MATRIX_I_V._m02_m12_m22;
                float3 heroLight = normalize(camRight * 0.20 + camUp * 0.36 + camToViewer * 0.91);
                float3 l = normalize(lerp(worldLight, heroLight, 0.65));
                float celBand = smoothstep(_ShadowThreshold - _ShadowSmooth, _ShadowThreshold + _ShadowSmooth, (dot(n, l) * 0.5 + 0.5) - 0.35);
                float3 bodyLit = lerp(graded * _ShadowColor.rgb, graded, celBand);

                float3 finalCol = lerp(bodyLit, graded, saturate(_FlatFace));
                return fixed4(finalCol, outAlpha);
            }
            ENDCG
        }
    }
    FallBack "Transparent/Diffuse"
}

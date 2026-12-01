Shader "FuXuan/AnimeHair"
{
    Properties
    {
        [Header(Base Texture and Color Grading)]
        _MainTex ("头发贴图 (髪.png)", 2D) = "white" {}
        _Color ("整体染色 (Tint Color)", Color) = (1.00, 0.86, 0.93, 1)
        _HueShift ("色相微调", Range(-0.15, 0.15)) = 0.005
        _Saturation ("饱和度", Range(0.3, 2.0)) = 1.24
        _Warmth ("暖度偏移", Range(-0.5, 0.5)) = 0.12
        _ValueScale ("明度", Range(0.4, 1.4)) = 1.01

        [Header(Official HSR Hair MatCap and Toon Ramp)]
        _MatCapTex ("官方天使环贴图 (1.png)", 2D) = "black" {}
        _MatCapStrength ("天使环光带强度", Range(0, 1.5)) = 1.15
        _ToonRampTex ("官方阶调贴图 (toon2.png)", 2D) = "white" {}
        _ToonRampStrength ("阶调贴图融合度", Range(0, 1)) = 0.55
        _CameraLightBlend ("相机英雄光权重", Range(0, 1)) = 0.70
        _HairStylize ("发尾电紫柔化", Range(0, 1)) = 0.65
        _ShadowColor ("发丝阴影色 (toon2 紫粉)", Color) = (0.86, 0.65, 0.81, 1)
        _ShadowThreshold ("明暗分界阈值", Range(-0.5, 0.8)) = -0.02
        _ShadowSmooth ("明暗过渡柔度", Range(0.005, 0.25)) = 0.045
        _RimColor ("暖调边缘补光", Color) = (1.0, 0.90, 0.96, 1)
        _RimStrength ("边缘补光强度", Range(0, 1)) = 0.16

        [Header(HSR Stencil Bangs Cast Shadow on Face)]
        _FaceShadowColor ("刘海投射额头阴影色", Color) = (0.92, 0.80, 0.87, 1)
        _HairShadowOffsetY ("刘海阴影下移 (米)", Range(0.0, 0.025)) = 0.009
        _HairShadowOffsetX ("刘海阴影横偏 (米)", Range(-0.015, 0.015)) = 0.002

        [Header(Anime Ink Outline)]
        _OutlineEnable ("启用描边", Float) = 1.0
        _OutlineColor ("描边颜色", Color) = (0.46, 0.20, 0.30, 1)
        _OutlineWidth ("描边粗细", Range(0.0, 0.015)) = 0.0018

        [Header(Rendering)]
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("剔除模式", Float) = 2.0
        _AlphaScale ("整体不透明度", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+10" }
        LOD 100

        Pass
        {
            Name "HAIR_FACE_SHADOW"
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend DstColor Zero, Zero One

            Stencil
            {
                Ref 1
                Comp Equal
                Pass Zero
            }

            CGPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #include "UnityCG.cginc"

            fixed4 _FaceShadowColor;
            float _HairShadowOffsetY;
            float _HairShadowOffsetX;
            float _AlphaScale;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vertShadow(appdata v)
            {
                v2f o;
                float3 viewPos = UnityObjectToViewPos(v.vertex);
                viewPos.y -= _HairShadowOffsetY;
                viewPos.x += _HairShadowOffsetX;
                o.pos = mul(UNITY_MATRIX_P, float4(viewPos, 1.0));
                return o;
            }

            fixed4 fragShadow(v2f i) : SV_Target
            {
                fixed3 mulCol = lerp(fixed3(1, 1, 1), _FaceShadowColor.rgb, saturate(_AlphaScale));
                return fixed4(mulCol, 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "ANIME_HAIR_BASE"
            Tags { "LightMode"="ForwardBase" }
            Cull [_CullMode]
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            Stencil
            {
                Ref 2
                Comp Always
                Pass Replace
            }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            sampler2D _MatCapTex;
            float _MatCapStrength;
            sampler2D _ToonRampTex;
            float _ToonRampStrength;
            float _CameraLightBlend;

            fixed4 _Color;
            float _HueShift;
            float _Saturation;
            float _Warmth;
            float _ValueScale;
            float _HairStylize;
            fixed4 _ShadowColor;
            float _ShadowThreshold;
            float _ShadowSmooth;
            fixed4 _RimColor;
            float _RimStrength;
            float _AlphaScale;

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
                float3 viewNormal : TEXCOORD3;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.viewNormal = mul((float3x3)UNITY_MATRIX_IT_MV, v.normal);
                return o;
            }

            fixed4 frag(v2f i, fixed facing : VFACE) : SV_Target
            {
                fixed4 tex = tex2D(_MainTex, i.uv);
                float signFace = facing > 0 ? 1.0 : -1.0;
                float3 n = normalize(i.worldNormal) * signFace;
                float3 vn = normalize(i.viewNormal) * signFace;

                float3 worldLight = (_WorldSpaceLightPos0.w == 0.0)
                    ? normalize(_WorldSpaceLightPos0.xyz)
                    : normalize(_WorldSpaceLightPos0.xyz - i.worldPos);
                if (dot(worldLight, worldLight) < 0.0001) worldLight = normalize(float3(0.28, 0.36, -0.89));

                float3 camRight = UNITY_MATRIX_I_V._m00_m10_m20;
                float3 camUp = UNITY_MATRIX_I_V._m01_m11_m21;
                float3 camToViewer = UNITY_MATRIX_I_V._m02_m12_m22;
                float3 heroLight = normalize(camRight * 0.20 + camUp * 0.36 + camToViewer * 0.91);
                float3 l = normalize(lerp(worldLight, heroLight, saturate(_CameraLightBlend)));

                float3 v = UNITY_MATRIX_P[3][3] > 0.5
                    ? normalize(camToViewer)
                    : normalize(_WorldSpaceCameraPos - i.worldPos);

                float3 working = max(tex.rgb, 0.0);
                float violetTip = smoothstep(0.06, 0.28, working.b - working.g) * smoothstep(0.02, 0.20, working.b - working.r * 0.90);
                float3 softTip = float3(working.r * 1.04, working.g * 1.08 + 0.08, working.b * 0.90);
                working = lerp(working, saturate(softTip), violetTip * _HairStylize);

                float3 hsv = RgbToHsv(working);
                hsv.x = frac(hsv.x + _HueShift + 1.0);
                hsv.y = saturate(hsv.y * _Saturation);
                hsv.z *= _ValueScale;
                float3 graded = HsvToRgb(hsv);
                float3 warmMul = float3(1.0 + _Warmth * 0.18, 1.0 + _Warmth * 0.02, 1.0 - _Warmth * 0.20);
                float3 baseCol = saturate(graded * warmMul * _Color.rgb);

                float ndotl = dot(n, l);
                float halfLambert = ndotl * 0.5 + 0.5;
                float shadeShift = halfLambert - 0.35;
                float celBand = smoothstep(_ShadowThreshold - _ShadowSmooth, _ShadowThreshold + _ShadowSmooth, shadeShift);
                float rampV = clamp(lerp(0.04, 0.96, saturate(celBand * 0.78 + halfLambert * 0.22)), 0.02, 0.98);
                float3 rampTone = tex2D(_ToonRampTex, float2(0.5, rampV)).rgb;
                float3 celTone = lerp(_ShadowColor.rgb, float3(1.0, 1.0, 1.0), celBand);
                float3 shadedMul = lerp(celTone, rampTone, saturate(_ToonRampStrength) * (1.0 - celBand * 0.35));
                float termDist = (shadeShift - _ShadowThreshold) / max(_ShadowSmooth * 2.8, 0.06);
                float terminatorBand = exp(-termDist * termDist) * 0.12;
                float3 litCol = baseCol * shadedMul + baseCol * float3(0.14, 0.04, 0.08) * terminatorBand;

                float2 mcUv = saturate(vn.xy * 0.48 + 0.5);
                fixed3 angelRing = tex2D(_MatCapTex, mcUv).rgb;
                litCol = saturate(litCol + angelRing * _MatCapStrength * (0.55 + 0.45 * celBand));

                float fresnel = 1.0 - saturate(dot(n, v));
                float keyRimGate = smoothstep(-0.15, 0.45, ndotl);
                float rimStep = smoothstep(0.68, 0.77, fresnel) * keyRimGate;
                litCol = saturate(litCol + _RimColor.rgb * (rimStep * _RimStrength * (0.45 + 0.55 * celBand)));

                return fixed4(litCol, saturate(_AlphaScale));
            }
            ENDCG
        }

        Pass
        {
            Name "ANIME_OUTLINE"
            Cull Front
            ZWrite On
            Offset 1.5, 1.5
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vertOutline
            #pragma fragment fragOutline
            #include "UnityCG.cginc"

            float _OutlineEnable;
            fixed4 _OutlineColor;
            float _OutlineWidth;
            float _AlphaScale;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float3 smoothNormalTS : TEXCOORD7;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vertOutline(appdata v)
            {
                v2f o;
                float3 n = normalize(v.normal);
                float3 extrudeNormal = n;
                if (dot(v.smoothNormalTS, v.smoothNormalTS) > 0.01 && dot(v.tangent.xyz, v.tangent.xyz) > 0.01)
                {
                    float3 t = normalize(v.tangent.xyz);
                    float3 b = normalize(cross(n, t) * (v.tangent.w >= 0.0 ? 1.0 : -1.0));
                    extrudeNormal = normalize(t * v.smoothNormalTS.x + b * v.smoothNormalTS.y + n * v.smoothNormalTS.z);
                }
                float4 clipBase = UnityObjectToClipPos(v.vertex);
                float distFactor = clamp(clipBase.w / 6.0, 0.60, 1.40);
                float width = (_OutlineEnable > 0.5) ? (_OutlineWidth * distFactor) : 0.0;
                float4 posObj = v.vertex + float4(extrudeNormal * width, 0.0);
                o.pos = UnityObjectToClipPos(posObj);
                return o;
            }

            fixed4 fragOutline(v2f i) : SV_Target
            {
                if (_OutlineEnable <= 0.5 || _OutlineWidth <= 0.00001) discard;
                return fixed4(_OutlineColor.rgb, saturate(_AlphaScale * _AlphaScale * _OutlineColor.a));
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}

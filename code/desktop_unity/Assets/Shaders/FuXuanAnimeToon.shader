Shader "FuXuan/AnimeToon"
{
    Properties
    {
        [Header(Base Texture and Color Grading)]
        _MainTex ("主贴图 (Albedo)", 2D) = "white" {}
        _Color ("整体染色 (Tint Color)", Color) = (1, 1, 1, 1)
        _HueShift ("色相微调 (Hue Shift)", Range(-0.15, 0.15)) = 0.0
        _Saturation ("饱和度 (Saturation)", Range(0.3, 2.0)) = 1.14
        _Warmth ("暖度偏移 (Warmth)", Range(-0.5, 0.5)) = 0.06
        _ValueScale ("明度 (Brightness)", Range(0.4, 1.6)) = 1.02

        [Header(Official PMX MatCap)]
        _MatCapTex ("官方球面高光贴图 (MatCap)", 2D) = "black" {}
        _MatCapStrength ("MatCap 叠加强度", Range(0, 1.5)) = 0.0

        [Header(Anime Cel Shading)]
        _FlatFace ("脸部平坦柔光 (0=衣裙二阶明暗, 1=脸部柔光)", Range(0, 1)) = 0.0
        _ShadowColor ("阴影色 (Shadow Color)", Color) = (0.88, 0.78, 0.91, 1)
        _ShadowThreshold ("明暗分界阈值 (Threshold)", Range(-0.5, 0.8)) = 0.02
        _ShadowSmooth ("明暗过渡柔度 (Smoothness)", Range(0.002, 0.25)) = 0.020
        _FaceWarmShadow ("脸部微立体阴影强度", Range(0, 0.35)) = 0.06
        _FaceBlush ("面颊天然红晕 (Face Blush)", Range(0, 0.5)) = 0.0
        _RimColor ("暖调轮廓补光色 (Rim Color)", Color) = (1.0, 0.90, 0.96, 1)
        _RimStrength ("轮廓补光强度 (Rim Strength)", Range(0, 1)) = 0.18

        [Header(Anime Eye Stylization)]
        _HairStylize ("发尾电紫柔化", Range(0, 1)) = 0.0
        _HairHaloStrength ("预留参数 (兼容)", Range(0, 1)) = 0.0
        _EyeGlow ("眼眸紫霞香槟对比 (Iris Contrast)", Range(0, 1)) = 0.0

        [Header(Anime Ink Outline)]
        _OutlineEnable ("启用描边 (0=关, 1=开)", Float) = 1.0
        _OutlineColor ("描边颜色 (Outline Color)", Color) = (0.28, 0.13, 0.22, 1)
        _OutlineWidth ("描边粗细 (Outline Width)", Range(0.0, 0.015)) = 0.0022

        [Header(Stencil and Rendering)]
        _StencilRef ("Stencil 标记 (1=脸部接阴影, 2=头发)", Float) = 0.0
        _DepthBias ("前推微偏 (0=正常, 1=唇线防Z冲突)", Range(0, 1)) = 0.0
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("剔除模式 (2=Back, 0=DoubleSided)", Float) = 2.0
        _Cutoff ("Alpha 裁剪阈值 (0=不裁剪)", Range(0, 1.5)) = 0.0
        _AlphaScale ("整体不透明度 (Hybrid Fade / DWM Alpha)", Range(0, 1)) = 1.0
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_ST;
    sampler2D _MatCapTex;
    float _MatCapStrength;
    fixed4 _Color;
    float _HueShift;
    float _Saturation;
    float _Warmth;
    float _ValueScale;

    float _FlatFace;
    fixed4 _ShadowColor;
    float _ShadowThreshold;
    float _ShadowSmooth;
    float _FaceWarmShadow;
    float _FaceBlush;
    fixed4 _RimColor;
    float _RimStrength;

    float _HairStylize;
    float _HairHaloStrength;
    float _EyeGlow;

    float _OutlineEnable;
    fixed4 _OutlineColor;
    float _OutlineWidth;
    float _DepthBias;
    float _Cutoff;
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

    float3 GradeAnimeColor(float3 rgb)
    {
        float3 working = max(rgb, 0.0);

        // 仅柔化原贴图极高饱和发尾蓝紫偏色，不抹平发丝明暗笔触
        if (_HairStylize > 0.001)
        {
            float violetTip = smoothstep(0.06, 0.28, working.b - working.g) * smoothstep(0.02, 0.20, working.b - working.r * 0.90);
            float3 softSakuraTip = float3(working.r * 1.04, working.g * 1.08 + 0.08, working.b * 0.90);
            working = lerp(working, saturate(softSakuraTip), violetTip * _HairStylize);
        }

        // 符玄星穹铁道虹膜精调：保住深紫霞上虹膜，下月牙柔和偏香槟粉金（避免惨白或刺眼橘红）
        if (_EyeGlow > 0.001)
        {
            float luma = dot(working, float3(0.299, 0.587, 0.114));
            float darkMask = 1.0 - smoothstep(0.28, 0.65, luma);
            float3 deepPlum = lerp(working, float3(0.26, 0.10, 0.32) + working * 0.45, 0.62);
            float crescentMask = smoothstep(0.70, 0.92, luma) * saturate((working.r - working.b * 0.72) * 2.8);
            float3 champagneGold = lerp(working, float3(0.99, 0.82, 0.58), 0.58);
            float3 jewelIris = lerp(working, deepPlum, darkMask);
            jewelIris = lerp(jewelIris, champagneGold, crescentMask);
            working = lerp(working, jewelIris, _EyeGlow);
        }

        float3 hsv = RgbToHsv(working);
        hsv.x = frac(hsv.x + _HueShift + 1.0);
        hsv.y = saturate(hsv.y * _Saturation);
        hsv.z *= _ValueScale;
        float3 graded = HsvToRgb(hsv);

        float3 warmMul = float3(1.0 + _Warmth * 0.20, 1.0 + _Warmth * 0.02, 1.0 - _Warmth * 0.22);
        return saturate(graded * warmMul * _Color.rgb);
    }
    ENDCG

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            Name "ANIME_BASE"
            Tags { "LightMode"="ForwardBase" }
            Cull [_CullMode]
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            Stencil
            {
                Ref [_StencilRef]
                Comp Always
                Pass Replace
            }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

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
                if (_DepthBias > 0.001)
                {
                    float3 vp = UnityObjectToViewPos(v.vertex);
                    vp.z += 0.0008 * _DepthBias;
                    o.pos = mul(UNITY_MATRIX_P, float4(vp, 1.0));
                }
                else
                {
                    o.pos = UnityObjectToClipPos(v.vertex);
                }
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.viewNormal = mul((float3x3)UNITY_MATRIX_IT_MV, v.normal);
                return o;
            }

            fixed4 frag(v2f i, fixed facing : VFACE) : SV_Target
            {
                fixed4 tex = tex2D(_MainTex, i.uv);
                float baseAlpha = tex.a * _Color.a;
                if (_Cutoff > 0.001)
                {
                    clip(baseAlpha - _Cutoff);
                }

                float signFace = facing > 0 ? 1.0 : -1.0;
                float3 n = normalize(i.worldNormal) * signFace;
                float3 vn = normalize(i.viewNormal) * signFace;
                float3 l = (_WorldSpaceLightPos0.w == 0.0)
                    ? normalize(_WorldSpaceLightPos0.xyz)
                    : normalize(_WorldSpaceLightPos0.xyz - i.worldPos);
                if (dot(l, l) < 0.0001) l = normalize(float3(0.28, 0.36, -0.89));

                float3 v = UNITY_MATRIX_P[3][3] > 0.5
                    ? normalize(UNITY_MATRIX_I_V._m02_m12_m22)
                    : normalize(_WorldSpaceCameraPos - i.worldPos);

                float3 baseCol = GradeAnimeColor(tex.rgb);

                // 二次元清晰明暗分界色阶
                float ndotl = dot(n, l);
                float halfLambert = ndotl * 0.5 + 0.5;
                float celBand = smoothstep(_ShadowThreshold - _ShadowSmooth, _ShadowThreshold + _ShadowSmooth, halfLambert - 0.35);
                float3 bodyLit = lerp(baseCol * _ShadowColor.rgb, baseCol * 1.01, celBand);

                // 脸部柔光：消除生硬 3D 鼻影，同时保留极其轻微的下颌/唇瓣微立体过渡
                float chinSoft = saturate(dot(n, float3(0.0, 0.92, -0.38)) * 0.5 + 0.5);
                float lipNook = smoothstep(0.15, 0.65, saturate(-vn.y));
                float3 faceShade = lerp(float3(1.0, 1.0, 1.0), _ShadowColor.rgb, _FaceWarmShadow * (1.8 + 0.6 * lipNook));
                float3 faceLit = baseCol * lerp(faceShade, float3(1.01, 1.00, 1.00), chinSoft);
                if (_FaceBlush > 0.001)
                {
                    float cheekMask = smoothstep(0.22, 0.55, abs(vn.x)) * (1.0 - smoothstep(0.14, 0.48, abs(vn.y + 0.08))) * saturate(vn.z);
                    faceLit = lerp(faceLit, faceLit * float3(1.02, 0.90, 0.93), cheekMask * _FaceBlush);
                }

                float3 finalCol = lerp(bodyLit, faceLit, saturate(_FlatFace));

                // 官方 PMX Additive MatCap（眼睛 2342.jpg 星晶 / 金属 met5.png 等）
                if (_MatCapStrength > 0.001)
                {
                    float2 mcUv = saturate(vn.xy * 0.48 + 0.5);
                    fixed3 mc = tex2D(_MatCapTex, mcUv).rgb;
                    finalCol = saturate(finalCol + mc * _MatCapStrength);
                }

                // 阶梯式二次元边缘提亮
                float fresnel = 1.0 - saturate(dot(n, v));
                float rimStep = smoothstep(0.68, 0.76, fresnel) * (1.0 - saturate(_FlatFace));
                finalCol = saturate(finalCol + _RimColor.rgb * (rimStep * _RimStrength * (0.45 + 0.55 * celBand)));

                float outAlpha = saturate(_AlphaScale);
                return fixed4(finalCol, outAlpha);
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

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vertOutline(appdata v)
            {
                v2f o;
                float width = (_OutlineEnable > 0.5) ? _OutlineWidth : 0.0;
                float4 posObj = v.vertex + float4(normalize(v.normal) * width, 0.0);
                o.pos = UnityObjectToClipPos(posObj);
                return o;
            }

            fixed4 fragOutline(v2f i) : SV_Target
            {
                if (_OutlineEnable <= 0.5 || _OutlineWidth <= 0.00001)
                {
                    discard;
                }
                return fixed4(_OutlineColor.rgb, saturate(_AlphaScale * _AlphaScale * _OutlineColor.a));
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}

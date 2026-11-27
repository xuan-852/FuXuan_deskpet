Shader "FuXuan/AnimeHair"
{
    Properties
    {
        [Header(Base Texture and Color Grading)]
        _MainTex ("头发贴图 (髪.png)", 2D) = "white" {}
        _Color ("整体染色 (Tint Color)", Color) = (0.98, 0.80, 0.89, 1)
        _HueShift ("色相微调", Range(-0.15, 0.15)) = 0.004
        _Saturation ("饱和度", Range(0.3, 2.0)) = 1.15
        _Warmth ("暖度偏移", Range(-0.5, 0.5)) = 0.10
        _ValueScale ("明度 (防额顶过曝)", Range(0.4, 1.4)) = 0.92

        [Header(Official HSR Hair MatCap and Cel)]
        _MatCapTex ("官方天使环贴图 (1.png)", 2D) = "black" {}
        _MatCapStrength ("天使环光带强度", Range(0, 1.5)) = 0.65
        _HairStylize ("发尾电紫柔化", Range(0, 1)) = 0.65
        _ShadowColor ("发丝阴影色 (toon2 紫粉)", Color) = (0.83, 0.61, 0.78, 1)
        _ShadowThreshold ("明暗分界阈值", Range(-0.5, 0.8)) = 0.12
        _ShadowSmooth ("明暗过渡柔度", Range(0.005, 0.25)) = 0.045
        _RimColor ("暖调边缘补光", Color) = (1.0, 0.90, 0.96, 1)
        _RimStrength ("边缘补光强度", Range(0, 1)) = 0.14

        [Header(HSR Stencil Bangs Cast Shadow on Face)]
        _FaceShadowColor ("刘海投射额头阴影色", Color) = (0.91, 0.78, 0.86, 1)
        _HairShadowOffsetY ("刘海阴影下移 (米)", Range(0.0, 0.025)) = 0.009
        _HairShadowOffsetX ("刘海阴影横偏 (米)", Range(-0.015, 0.015)) = 0.002

        [Header(Anime Ink Outline)]
        _OutlineEnable ("启用描边", Float) = 1.0
        _OutlineColor ("描边颜色", Color) = (0.44, 0.19, 0.29, 1)
        _OutlineWidth ("描边粗细", Range(0.0, 0.015)) = 0.0018

        [Header(Rendering)]
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("剔除模式", Float) = 2.0
        _AlphaScale ("整体不透明度", Range(0, 1)) = 1.0
    }

    SubShader
    {
        // 在脸部 (Geometry, Stencil=1) 之后、眉眼透发层 (Geometry+15) 之前绘制
        Tags { "RenderType"="Opaque" "Queue"="Geometry+10" }
        LOD 100

        // Pass 1: HSR/Genshin 风格刘海投射额头柔影（仅作用于 Stencil=1 脸部像素，绝不污染透明背景 Alpha）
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
                // 略微贴近脸部深度但保持在脸前，避免被头发自身背面遮挡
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

        // Pass 2: 头发主着色（保留官方 髪.png 发丝线条 + 官方 1.png 分段天使环 + 写 Stencil=2 供眉眼半透）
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
                float3 l = (_WorldSpaceLightPos0.w == 0.0)
                    ? normalize(_WorldSpaceLightPos0.xyz)
                    : normalize(_WorldSpaceLightPos0.xyz - i.worldPos);
                if (dot(l, l) < 0.0001) l = normalize(float3(0.28, 0.36, -0.89));

                float3 v = UNITY_MATRIX_P[3][3] > 0.5
                    ? normalize(UNITY_MATRIX_I_V._m02_m12_m22)
                    : normalize(_WorldSpaceCameraPos - i.worldPos);

                float3 working = max(tex.rgb, 0.0);
                // 仅柔化极深蓝紫发尾，完整保留额顶与发束的精细暗线笔触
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

                // 二阶赛璐璐发丝明暗（保持立体的樱粉-紫粉暗部层次）
                float ndotl = dot(n, l);
                float halfLambert = ndotl * 0.5 + 0.5;
                float celBand = smoothstep(_ShadowThreshold - _ShadowSmooth, _ShadowThreshold + _ShadowSmooth, halfLambert - 0.35);
                float3 litCol = lerp(baseCol * _ShadowColor.rgb, baseCol, celBand);

                // 官方 1.png 分段天使环高光（基于视角法线采样，自然锯齿发丝光泽绝不过曝成白团）
                float2 mcUv = saturate(vn.xy * 0.48 + 0.5);
                fixed3 angelRing = tex2D(_MatCapTex, mcUv).rgb;
                litCol = saturate(litCol + angelRing * _MatCapStrength * (0.55 + 0.45 * celBand));

                // 轻柔边缘光
                float fresnel = 1.0 - saturate(dot(n, v));
                float rimStep = smoothstep(0.72, 0.80, fresnel);
                litCol = saturate(litCol + _RimColor.rgb * (rimStep * _RimStrength * celBand));

                return fixed4(litCol, saturate(_AlphaScale));
            }
            ENDCG
        }

        // Pass 3: 精细暖紫红发丝描边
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
                if (_OutlineEnable <= 0.5 || _OutlineWidth <= 0.00001) discard;
                return fixed4(_OutlineColor.rgb, saturate(_AlphaScale * _AlphaScale * _OutlineColor.a));
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}

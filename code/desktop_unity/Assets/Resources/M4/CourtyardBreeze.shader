Shader "FuXuan/CourtyardBreeze"
{
    Properties
    {
        [HideInInspector] _Weather ("Elapsed time and breeze", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Cull Off
        CGINCLUDE
        #include "UnityCG.cginc"
        float4 _Weather;
        float4 _Drifters[4];

        struct InputVertex
        {
            float4 position : POSITION;
            float3 normal : NORMAL;
            float4 color : COLOR;
            float2 param : TEXCOORD0;
        };

        // Palette swatches are picked in display (sRGB) space.
        half3 paint(half3 rgb)
        {
            #if defined(UNITY_COLORSPACE_GAMMA)
                return saturate(rgb);
            #else
                return GammaToLinearSpace(saturate(rgb));
            #endif
        }
        ENDCG

        Pass
        {
            Name "MetalJadeSilk"
            ZTest LEqual
            ZWrite On
            Blend Off
            CGPROGRAM
            #pragma vertex metalVertex
            #pragma fragment metalFragment
            #pragma target 3.0

            struct Surface
            {
                float4 position : SV_POSITION;
                half3 normal : TEXCOORD0;
                half4 color : COLOR;
            };

            Surface metalVertex(InputVertex source)
            {
                Surface output;
                float3 p = source.position.xyz;
                float s = source.param.x;
                float f = source.param.y;
                // The root follows the carved drop. The loose end trails it.
                float wave = _Weather.x * 3.2 - 3.8 * f + s * .45;
                p.x += f * f * (.041 * sin(wave) - .033 * _Weather.y + .01 * sin(2.4 * wave + s));
                p.z += f * f * .022 * cos(wave);
                output.position = UnityObjectToClipPos(float4(p, 1));
                output.normal = UnityObjectToWorldNormal(source.normal);
                output.color = source.color;
                return output;
            }

            half4 metalFragment(Surface i) : SV_Target
            {
                half3 n = normalize(i.normal);
                half3 moon = half3(-.74, .62, .26);
                half ndl = dot(n, moon);
                half sheen = i.color.a;
                half3 shade = i.color.rgb * half3(.38, .29, .42);
                half3 lit = i.color.rgb * half3(1.09, 1.03, .98);
                half3 rgb = lerp(shade, lit, .17 + .76 * smoothstep(-.33, .51, ndl));
                // Bevels pick up both the moon and the warm desk lamp.
                half highlight = saturate(dot(n, half3(-.47, .39, .79)));
                half reflection = saturate(dot(n, half3(-.47, -.68, .56)));
                rgb += sheen * (pow(highlight, 14) * half3(.68, .79, .91)
                        + pow(reflection, 22) * half3(.86, .48, .19));
                half edge = 1 - smoothstep(.02, .34, abs(n.z));
                rgb *= 1 - .32 * edge;
                return half4(paint(rgb), 1);
            }
            ENDCG
        }

        Pass
        {
            Name "PlumBlossom"
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex petalVertex
            #pragma fragment petalFragment
            #pragma target 3.0

            struct Blossom
            {
                float4 position : SV_POSITION;
                half4 color : COLOR;
            };

            float2 turn(float2 xy, float angle)
            {
                float s, c;
                sincos(angle, s, c);
                return float2(c * xy.x - s * xy.y, s * xy.x + c * xy.y);
            }

            Blossom petalVertex(InputVertex source)
            {
                Blossom output;
                float id = source.param.x;
                float3 seed = frac(float3(.75291, .414213, .618033) * id + float3(.19, .91, .53));
                float nearLeaf = step(20, id);
                float size = .037 + seed.y * .060 + .088 * nearLeaf;
                float duration = 11.5 + seed.y * 9 - nearLeaf * 4;
                float f = frac(_Weather.x / duration + seed.z);
                float wave = 6.2831853 * (seed.x + f * (2 + 1.9 * seed.z));
                // Start among the upper-right branches, then leave the deck clear.
                float3 center;
                center.x = 12.9 + seed.x * 3.2 - f * (4.3 + seed.z * 7.1);
                center.x += f * .37 * _Weather.y + .40 * sin(wave) * smoothstep(0, .18, f);
                center.y = 8.96 - .95 * seed.y - 6.9 * f + .22 * sin(1.76 * wave);
                center.z = -11 + 6 * nearLeaf;
                float fade = smoothstep(.015, .094, f) * (1 - smoothstep(.69, .97, f));
                if (id >= 20)
                {
                    float4 nearData = _Drifters[(int)id - 20];
                    center.xy = nearData.xy;
                    wave = nearData.z;
                    fade = nearData.w;
                }
                float tilt = 1.43 * sin(1.72 * wave);
                float3 p = source.position.xyz;
                p.xz = turn(p.xz, tilt);
                p.yz = turn(p.yz, .85 * sin(2.33 * wave));
                p.xy = turn(p.xy, 1.42 * wave + .68 * sin(wave));
                output.position = UnityObjectToClipPos(float4(center + p * size, 1));
                float alpha = fade;
                float3 rgb = lerp(float3(.78, .32, .49), float3(1, .81, .90), source.param.y);
                rgb += .075 * cos(tilt) + .12 * source.position.x;
                output.color = half4(paint(rgb), alpha * (.54 + seed.x * .25 + .12 * nearLeaf));
                return output;
            }

            half4 petalFragment(Blossom i) : SV_Target { return i.color; }
            ENDCG
        }
    }
    Fallback Off
}

Shader "Hidden/FuXuan/R40Spill"
{
    Properties
    {
        _R40Source ("Source centre and radius (m)", Vector) = (0,0,0,0)
        _R40Light ("Light tint and power", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Pass
        {
            // Match the visible base samples only. Destination alpha scales
            // the light as the desktop model fades. Preserve coverage exactly.
            Cull Back
            ZTest Equal
            ZWrite Off
            ColorMask RGB
            Blend DstAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _R40Source, _R40Light;

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 toSource : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 toEye : TEXCOORD2;
            };

            Varyings vert(appdata_base v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.toSource = _R40Source.xyz - world;
                o.toEye = _WorldSpaceCameraPos.xyz - world;
                o.normal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // A finite luminous volume has a soft centre, with a faster
                // falloff beyond its edge. Distances are measured in 3D.
                float radius = _R40Source.w;
                float d2 = dot(i.toSource, i.toSource);
                float halfRange = .205 + .65 * radius;
                float light = rcp(1 + d2 / (halfRange * halfRange));
                light *= 1 - smoothstep(radius + .16, radius + .75, sqrt(d2));

                float3 n = normalize(i.normal);
                float3 l = i.toSource * rsqrt(max(d2, 1e-6));
                float facing = saturate(.48 + .72 * dot(n, l));
                float wrap = .14 + .86 * smoothstep(0, 1, facing);
                float grazing = 1 - saturate(dot(n, normalize(i.toEye)));
                float silk = grazing * grazing * facing;
                float strength = saturate(light * (wrap + .33 * silk) * _R40Light.w);

                // Pale silk has almost no headroom for a pure additive pass.
                // Retain the underlying texture and shift highlights toward
                // the emitter hue, with a narrow brighter grazing reflection.
                float3 tint = saturate(_R40Light.rgb);
                tint = lerp(tint, tint * tint, .61);
                return half4(tint * ((.59 + .10 * silk) * strength), .47 * strength);
            }
            ENDCG
        }
    }
    Fallback Off
}

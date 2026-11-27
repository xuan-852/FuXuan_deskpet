Shader "FuXuan/AnimeOverlayResolve"
{
    Properties
    {
        _MainTex ("Supersampled Source", 2D) = "white" {}
        _Sharpen ("Crisp Detail Factor", Range(0.0, 0.45)) = 0.16
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Sharpen;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 ts = _MainTex_TexelSize.xy;
                // Sample exact 2x2 subpixel block inside the supersampled RT for clean alpha coverage
                fixed4 c00 = tex2D(_MainTex, i.uv + float2(-0.5, -0.5) * ts);
                fixed4 c10 = tex2D(_MainTex, i.uv + float2( 0.5, -0.5) * ts);
                fixed4 c01 = tex2D(_MainTex, i.uv + float2(-0.5,  0.5) * ts);
                fixed4 c11 = tex2D(_MainTex, i.uv + float2( 0.5,  0.5) * ts);
                fixed4 box = 0.25 * (c00 + c10 + c01 + c11);

                // Subtle outer ring tent-sharpen on RGB only (preserves razor eyelashes & gold details without alpha ringing)
                fixed4 o0 = tex2D(_MainTex, i.uv + float2(-1.5,  0.0) * ts);
                fixed4 o1 = tex2D(_MainTex, i.uv + float2( 1.5,  0.0) * ts);
                fixed4 o2 = tex2D(_MainTex, i.uv + float2( 0.0, -1.5) * ts);
                fixed4 o3 = tex2D(_MainTex, i.uv + float2( 0.0,  1.5) * ts);
                fixed3 outerRgb = 0.25 * (o0.rgb + o1.rgb + o2.rgb + o3.rgb);

                float solidMask = smoothstep(0.65, 0.98, box.a);
                fixed3 sharpRgb = clamp(box.rgb + (box.rgb - outerRgb) * (_Sharpen * solidMask), 0.0, box.a);
                return fixed4(sharpRgb, box.a);
            }
            ENDCG
        }
    }
}

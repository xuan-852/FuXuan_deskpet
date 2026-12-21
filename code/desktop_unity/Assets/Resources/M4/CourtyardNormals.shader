Shader "Hidden/FuXuan/CourtyardNormals"
{
 Properties
 {
    _MainTex("Surface",2D)="white"{}
    _Cut("Cutout",Float)=0.1
    _Face("Face",Float)=0
 }
 SubShader
 {
    Pass
    {
        Cull Off ZWrite On ZTest LEqual Blend Off
        CGPROGRAM
        #pragma target 3.0
        #pragma vertex vert
        #pragma fragment frag
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float _Face, _Cut;
        struct vout { float4 position:SV_POSITION; float3 n:TEXCOORD0; float2 uv:TEXCOORD1; };
        vout vert(appdata_base v)
        {
            vout o;
            o.position=UnityObjectToClipPos(v.vertex);
            o.n=UnityObjectToWorldNormal(v.normal);
            o.uv=v.texcoord.xy;
            return o;
        }
        float4 frag(vout i):SV_Target
        {
            clip(tex2D(_MainTex,i.uv).a-_Cut);
            float3 n=normalize(i.n);
            // Orthographic-like actor camera looks along world +Z. Keep both sides of silk.
            if(n.z>0) n=-n;
            return float4(n*.5+.5,.5+.5*_Face);
        }
        ENDCG
    }
 }
}

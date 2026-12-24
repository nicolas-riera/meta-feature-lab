// World-space triplanar grid. Used on scanned rooms, the VR environment and scene anchors.
Shader "MetaLab/Grid"
{
    Properties
    {
        _BaseColor("Fill", Color) = (0.05,0.1,0.2,0.25)
        _LineColor("Lines", Color) = (0.3,0.9,1,0.9)
        _Cell("Cell size (m)", Float) = 0.25
        _Fade("Fade distance (m, 0 = none)", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 0
        [Enum(Off,0,On,1)] _ZWrite("ZWrite", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-200" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite [_ZWrite] Cull [_Cull] Offset 1, 1
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial) float4 _BaseColor, _LineColor; float _Cell, _Fade, _Cull, _ZWrite; CBUFFER_END
            struct A { float4 v : POSITION; float3 n : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p : SV_POSITION; float3 w : TEXCOORD0; float3 n : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A i)
            {
                V o = (V)0; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.w = TransformObjectToWorld(i.v.xyz); o.p = TransformWorldToHClip(o.w); o.n = TransformObjectToWorldNormal(i.n); return o;
            }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n = abs(normalize(i.n));
                float2 q = (n.y > n.x && n.y > n.z) ? i.w.xz : (n.x > n.z ? i.w.zy : i.w.xy);
                q /= _Cell;
                float2 w = max(fwidth(q), 1e-4) * 1.4;
                float2 g = min(frac(q), 1 - frac(q));
                float l = 1 - min(smoothstep(0, w.x, g.x), smoothstep(0, w.y, g.y));
                half4 c = lerp(_BaseColor, _LineColor, l * _LineColor.a);
                if (_Fade > 0) c = lerp(c, _BaseColor, saturate(length(i.w - _WorldSpaceCameraPos) / _Fade));
                return c;
            }
            ENDHLSL
        }
    }
}

// Multiplies the framebuffer (colour + alpha) towards zero, revealing the passthrough underlay.
Shader "MetaLab/PassthroughHole"
{
    Properties { _Round("Round (0 = rectangle)", Float) = 0 _Soft("Edge softness", Range(0.001,0.5)) = 0.06 }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-100" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend Zero OneMinusSrcAlpha, Zero OneMinusSrcAlpha
            ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial) float _Round; float _Soft; CBUFFER_END
            struct A { float4 v : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A i) { V o = (V)0; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.p = TransformObjectToHClip(i.v.xyz); o.uv = i.uv; return o; }
            half4 frag(V i) : SV_Target
            {
                float2 q = abs(i.uv - 0.5) * 2;
                float d = _Round > 0.5 ? length(q) : max(q.x, q.y);
                return half4(0, 0, 0, 1 - smoothstep(1 - _Soft, 1, d));
            }
            ENDHLSL
        }
    }
}

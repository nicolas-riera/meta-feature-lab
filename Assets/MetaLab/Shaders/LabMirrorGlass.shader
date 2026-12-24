// Mirror background: opaque dark gradient drawn before the reflected avatar, without writing depth.
Shader "MetaLab/MirrorGlass"
{
    Properties { _Top("Top", Color) = (0.10,0.13,0.20,1) _Bottom("Bottom", Color) = (0.03,0.04,0.07,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry-50" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            ZWrite Off Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial) float4 _Top; float4 _Bottom; CBUFFER_END
            struct A { float4 v : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A i) { V o = (V)0; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.p = TransformObjectToHClip(i.v.xyz); o.uv = i.uv; return o; }
            half4 frag(V i) : SV_Target
            {
                half4 c = lerp(_Bottom, _Top, i.uv.y);
                c.rgb += 0.035 * smoothstep(0.03, 0.0, abs(frac((i.uv.x + i.uv.y) * 1.5) - 0.5) - 0.1);
                c.a = 1; return c;
            }
            ENDHLSL
        }
    }
}

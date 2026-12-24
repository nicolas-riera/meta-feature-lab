// Instanced, lightly shaded surface used by Gfx. Supports Depth API occlusion and mirror clipping.
Shader "MetaLab/Surface"
{
    Properties
    {
        _BaseColor("Color", Color) = (1,1,1,1)
        [Toggle] _MirrorClip("Clip to mirror", Float) = 0
        _EnvironmentDepthBias("Depth bias", Float) = 0.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ HARD_OCCLUSION SOFT_OCCLUSION
            #include "Packages/com.meta.xr.sdk.core/Shaders/EnvironmentDepth/URP/EnvironmentOcclusionURP.hlsl"

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BaseColor)
            UNITY_INSTANCING_BUFFER_END(Props)
            float _MirrorClip;
            float _EnvironmentDepthBias;
            float4x4 _MirrorWorldToLocal; // mirror quad spans [-0.5,0.5] in xy, faces -z

            struct A { float4 v : POSITION; float3 n : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p : SV_POSITION; float3 n : TEXCOORD0; float3 w : TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };

            V vert(A i)
            {
                V o = (V)0;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.w = TransformObjectToWorld(i.v.xyz);
                o.p = TransformWorldToHClip(o.w);
                o.n = TransformObjectToWorldNormal(i.n);
                return o;
            }

            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 cam = _WorldSpaceCameraPos;
                if (_MirrorClip > 0.5)
                {
                    float3 a = mul(_MirrorWorldToLocal, float4(cam, 1)).xyz;
                    float3 b = mul(_MirrorWorldToLocal, float4(i.w, 1)).xyz;
                    clip(b.z);            // must be behind the glass
                    clip(-a.z);           // viewer must be in front
                    float2 h = lerp(a.xy, b.xy, saturate(-a.z / max(b.z - a.z, 1e-5)));
                    clip(0.5 - abs(h.x));
                    clip(0.5 - abs(h.y));
                }
                float4 col = UNITY_ACCESS_INSTANCED_PROP(Props, _BaseColor);
                float3 view = normalize(cam - i.w);
                float3 n = normalize(i.n);
                n = dot(n, view) < 0 ? -n : n;
                float diff = saturate(dot(n, normalize(float3(0.35, 0.85, -0.3)))) * 0.6 + 0.45;
                float rim = pow(1 - saturate(dot(n, view)), 3) * 0.45;
                half4 c = half4(col.rgb * diff + rim * col.rgb + rim * 0.12, 1);
                #if defined(HARD_OCCLUSION) || defined(SOFT_OCCLUSION)
                if (_MirrorClip < 0.5)
                {
                    float occ = CalculateEnvironmentDepthOcclusion(i.w, _EnvironmentDepthBias);
                    clip(occ - 0.02);
                    c *= occ;
                }
                #endif
                return c;
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            Cull Off ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A { float4 v : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A i) { V o = (V)0; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.p = TransformObjectToHClip(i.v.xyz); return o; }
            half4 frag(V i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}

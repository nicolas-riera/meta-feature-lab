// Stands in for the controller and hand materials while Dynamic occlusion is on, so real objects in front hide them.
// The depth bias keeps the model visible although the real controller or hand sits in the same place.
Shader "MetaLab/OccludedLit"
{
    Properties
    {
        _BaseMap("Albedo", 2D) = "white" {}
        _BaseColor("Color", Color) = (1,1,1,1)
        [Normal] _BumpMap("Normal", 2D) = "bump" {}
        _EnvironmentDepthBias("Depth bias (share of the distance)", Float) = 0.2
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ HARD_OCCLUSION SOFT_OCCLUSION
            #include "Packages/com.meta.xr.sdk.core/Shaders/EnvironmentDepth/URP/EnvironmentOcclusionURP.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST; float4 _BaseColor; float _EnvironmentDepthBias;
            CBUFFER_END
            struct A { float4 v : POSITION; float3 n : NORMAL; float4 t : TANGENT; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; float3 w : TEXCOORD1; float3 n : TEXCOORD2; float4 t : TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A i)
            {
                V o = (V)0; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.w = TransformObjectToWorld(i.v.xyz);
                o.p = TransformWorldToHClip(o.w);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.n = TransformObjectToWorldNormal(i.n);
                o.t = float4(TransformObjectToWorldDir(i.t.xyz), i.t.w * GetOddNegativeScale());
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half occlusion = 1;
                #if defined(HARD_OCCLUSION) || defined(SOFT_OCCLUSION)
                occlusion = CalculateEnvironmentDepthOcclusion(i.w, _EnvironmentDepthBias);
                clip(occlusion - 0.02);
                #endif
                float3 n = normalize(i.n);
                if (dot(i.t.xyz, i.t.xyz) > 0.01)
                {
                    float3 m = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv));
                    n = normalize(m.x * i.t.xyz + m.y * cross(n, i.t.xyz) * i.t.w + m.z * n);
                }
                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                Light light = GetMainLight();
                float3 view = GetWorldSpaceNormalizeViewDir(i.w);
                half3 c = albedo * (SampleSH(n) + light.color * saturate(dot(n, light.direction)));
                c += light.color * pow(saturate(dot(n, normalize(light.direction + view))), 32) * 0.12;
                return half4(c, 1) * occlusion;
            }
            ENDHLSL
        }
    }
}

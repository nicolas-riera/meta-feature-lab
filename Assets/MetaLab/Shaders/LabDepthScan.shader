// Visualises the Depth API texture, either on a flat panel (_Panel = 1) or wrapped around the user as a scan.
Shader "MetaLab/DepthScan"
{
    Properties
    {
        _Panel("Panel mode", Float) = 0
        _MaxDepth("Max depth (m)", Float) = 5
        _Alpha("Alpha", Range(0,1)) = 0.75
        _Mode("0 heat, 1 contours, 2 pulse", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-50" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #include "Packages/com.meta.xr.sdk.core/Shaders/EnvironmentDepth/URP/EnvironmentOcclusionURP.hlsl"
            float _Panel, _MaxDepth, _Alpha, _Mode;
            struct A { float4 v : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; float3 w : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A i)
            {
                V o = (V)0; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.w = TransformObjectToWorld(i.v.xyz); o.p = TransformWorldToHClip(o.w); o.uv = i.uv; return o;
            }
            float3 turbo(float x)
            {
                x = saturate(x);
                float4 v4 = float4(1, x, x * x, x * x * x); float2 v2 = v4.zw * v4.z;
                return saturate(float3(
                    dot(v4, float4(0.13572138, 4.61539260, -42.66032258, 132.13108234)) + dot(v2, float2(-152.94239396, 59.28637943)),
                    dot(v4, float4(0.09140261, 2.19418839, 4.84296658, -14.18503333)) + dot(v2, float2(4.27729857, 2.82956604)),
                    dot(v4, float4(0.10667330, 12.64194608, -60.58204836, 110.36276771)) + dot(v2, float2(-89.90310912, 27.34824973))));
            }
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = i.uv;
                if (_Panel < 0.5)
                {
                    float4 d = mul(_EnvironmentDepthReprojectionMatrices[unity_StereoEyeIndex], float4(i.w, 1));
                    if (d.w <= 0) discard;
                    uv = (d.xy / d.w + 1) * 0.5;
                    if (any(uv < 0) || any(uv > 1)) discard;
                }
                float z = SampleEnvironmentDepthLinear(uv);
                float t = z / _MaxDepth;
                float3 c = turbo(1 - t);
                float a = _Alpha * (t < 1.5);
                if (_Mode > 1.5)
                {
                    float ring = frac(_Time.y * 0.35) * _MaxDepth * 1.2;
                    float k = smoothstep(0.35, 0, ring - z) * step(z, ring);
                    float grid = smoothstep(0.06, 0.0, abs(frac(z * 8) - 0.5) - 0.42);
                    c = float3(0.1, 0.9, 1) * (0.35 + k); a *= saturate(k + (1 - grid) * 0.25);
                }
                else if (_Mode > 0.5)
                {
                    float f = z * 10; float w = max(fwidth(f), 1e-4) * 1.5;
                    float l = 1 - smoothstep(0, w, min(frac(f), 1 - frac(f)));
                    a *= max(l, 0.12);
                }
                return half4(c, a);
            }
            ENDHLSL
        }
    }
}

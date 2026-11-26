// Helper for PointCloudSky: separable Gaussian blur of a lat-long sky image (pass 0 horizontal,
// pass 1 vertical). The horizontal kernel widens towards the poles so the blur is even in angle,
// and wraps around in longitude. Run once when the HDRI or blur amount changes, not per frame.
Shader "Hidden/ParticleWorld/SkyBlur"
{
    Properties
    {
        _MainTex ("Source", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #define TAPS 24

        TEXTURE2D(_MainTex);
        SAMPLER(sampler_MainTex);   // wrap: repeat in u, clamp in v (set on the render texture)
        float _Sigma;               // Gaussian sigma in uv units along the blurred axis (at the equator for u)

        struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

        Varyings Vert(Attributes v)
        {
            Varyings o;
            o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
            o.uv = v.uv;
            return o;
        }

        half4 Blur(float2 uv, float2 axis, float sigma)
        {
            half3 sum = 0;
            half weight = 0;
            float stepSize = 3.0 * sigma / TAPS;   // cover +-3 sigma
            for (int i = -TAPS; i <= TAPS; i++)
            {
                float t = i * stepSize;
                half w = exp(-0.5 * (t * t) / max(sigma * sigma, 1e-8));
                sum += SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + axis * t, 0).rgb * w;
                weight += w;
            }
            return half4(sum / weight, 1.0);
        }
        ENDHLSL

        Pass
        {
            Name "Horizontal"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(Varyings i) : SV_Target
            {
                float lat = (i.uv.y - 0.5) * PI;
                float sigma = min(_Sigma / max(cos(lat), 0.05), 0.5);   // same angle -> more longitude near the poles
                return Blur(i.uv, float2(1, 0), sigma);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Vertical"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(Varyings i) : SV_Target
            {
                return Blur(i.uv, float2(0, 1), _Sigma);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

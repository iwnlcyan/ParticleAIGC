// Helper for PointCloudSky: draws the sky as a lat-long image with Graphics.Blit. Used to bake
// the HDRI (any source: lat-long texture or cubemap) before blurring, and to measure the horizon
// colour so the particle fog can match it. Not a skybox.
Shader "Hidden/ParticleWorld/SkyEquirect"
{
    Properties
    {
        _SkyTex ("HDRI (lat-long)", 2D) = "grey" {}
        [NoScaleOffset] _SkyCube ("HDRI (cubemap)", Cube) = "grey" {}
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            Name "Equirect"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ _SKY_HDRI_2D _SKY_HDRI_CUBE
            #include "PointCloudSkyCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;   // Graphics.Blit quad
                float2 uv : TEXCOORD0;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);   // Blit's matrices handle render-target flips
                o.uv = v.uv;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float lon = (i.uv.x - 0.5) * 2.0 * PI;
                float lat = (i.uv.y - 0.5) * PI;
                float3 dir = float3(sin(lon) * cos(lat), sin(lat), cos(lon) * cos(lat));
                return half4(SkyColor(dir), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

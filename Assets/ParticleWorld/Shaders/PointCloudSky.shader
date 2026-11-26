// Skybox for the particle world (URP), driven by PointCloudSky:
//   gradient       - top / horizon / bottom colours (default: taken from the source video)
//   _SKY_HDRI_2D   - an equirectangular (lat-long) HDRI texture, e.g. an imported .hdr / .exr
//   _SKY_HDRI_CUBE - the same HDRI imported as a Cubemap
// Must stay single-pass: Unity draws every pass of a skybox shader (one per cube face).
Shader "ParticleWorld/Sky"
{
    Properties
    {
        _SkyTex ("HDRI (lat-long)", 2D) = "grey" {}
        [NoScaleOffset] _SkyCube ("HDRI (cubemap)", Cube) = "grey" {}
        _Exposure ("Exposure", Float) = 1
        _Rotation ("Rotation (degrees)", Float) = 0
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Blur ("Blur (mip level)", Float) = 0
        _TopColor ("Top", Color) = (0.35, 0.45, 0.55, 1)
        _HorizonColor ("Horizon", Color) = (0.4, 0.42, 0.38, 1)
        _BottomColor ("Bottom", Color) = (0.2, 0.18, 0.15, 1)
        _GradientSharpness ("Gradient sharpness", Float) = 0.6
        _Saturation ("Saturation", Float) = 1
        _Brightness ("Brightness", Float) = 1
        _Haze ("Haze", Float) = 0
        _HazeColor ("Haze colour (linear)", Vector) = (0.5, 0.5, 0.5, 1)
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "Sky"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _SKY_HDRI_2D _SKY_HDRI_CUBE
            #include "PointCloudSkyCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.direction = v.positionOS.xyz;   // skybox mesh: object position = view direction
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return half4(SkyColor(i.direction), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

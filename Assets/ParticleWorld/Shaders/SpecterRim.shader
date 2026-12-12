Shader "ParticleWorld/Specter Rim"
{
    Properties
    {
        _LeftColor ("Left Contour", Color) = (0.93, 0.55, 1, 1)
        _RightColor ("Right Contour", Color) = (0.45, 0.82, 1, 1)
        _RimWidth ("Contour Width (mm)", Range(0, 12)) = 3
        _Emission ("Contour Brightness", Range(0, 12)) = 3.8
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
        [HideInInspector] _StencilCompare ("Stencil Comparison", Float) = 6
        [HideInInspector] _StencilPass ("Stencil Operation", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Name "Silhouette"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZTest LEqual
            ZWrite Off
            Cull Back
            ColorMask [_ColorMask]
            // URP reserves the upper stencil bits. The mask marks the union of all body parts.
            Stencil { Ref 1 ReadMask 1 WriteMask 1 Comp [_StencilCompare] Pass [_StencilPass] }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _SPECTER_MASK
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _LeftColor, _RightColor;
                float _RimWidth;
                half _Emission;
            CBUFFER_END
            struct Attributes
            {
                float3 pos : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 pos : SV_POSITION;
                half side : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 viewPos = TransformWorldToView(TransformObjectToWorld(v.pos));
                #if !defined(_SPECTER_MASK)
                    float3 n = TransformWorldToViewDir(TransformObjectToWorldNormal(v.normal));
                    float pixelHeight = 2.0 * lerp(-viewPos.z, 1.0, unity_OrthoParams.w)
                        / (abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y);
                    // A small screen-space floor keeps the contour readable from the viewer spawn.
                    viewPos.xy += n.xy * max(0.001 * _RimWidth, pixelHeight * saturate(_RimWidth));
                    o.side = saturate(0.5 + 0.5 * n.x);
                #endif
                o.pos = TransformWViewToHClip(viewPos);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                #if defined(_SPECTER_MASK)
                    return 0;
                #else
                    return half4(lerp(_LeftColor.rgb, _RightColor.rgb, i.side) * _Emission, 1);
                #endif
            }
            ENDHLSL
        }
    }
    Fallback Off
}

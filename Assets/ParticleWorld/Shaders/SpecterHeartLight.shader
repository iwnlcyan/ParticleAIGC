Shader "ParticleWorld/Specter Heart Light"
{
    Properties
    {
        [ToggleUI] _CoreEnabled ("Light Core", Float) = 1
        _CoreColor ("Core Color", Color) = (1, 0.87, 0.45, 1)
        _CoreBrightness ("Core Brightness", Range(0, 16)) = 6
        _CoreRadius ("Core Radius (cm)", Range(0.5, 6)) = 3.2
        [ToggleUI] _HaloEnabled ("Bloom Halo", Float) = 1
        _HaloColor ("Halo Color", Color) = (1, 0.52, 0.085, 1)
        _HaloBrightness ("Halo Brightness", Range(0, 5)) = 2.15
        _HaloRadius ("Halo Radius (cm)", Range(4, 35)) = 27
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent"
               "Queue"="Transparent+2" "DisableBatching"="True" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            ZTest LEqual
            ZWrite Off
            Blend One One
            ColorMask RGB

            HLSLPROGRAM
            #pragma target 2.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _HaloColor;
                float _CoreEnabled, _CoreBrightness, _CoreRadius;
                float _HaloEnabled, _HaloBrightness, _HaloRadius;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 offset : TEXCOORD0;
                float2 inverseRadiusSq : TEXCOORD1;
                half2 gain : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Both eyes use the same animated world anchor. Face the quad toward each eye.
                float3 center = TransformWorldToView(TransformObjectToWorld(float3(0, 0, 0)));
                float scale = length(mul((float3x3)unity_ObjectToWorld, float3(1, 0, 0)));

                // Filter a distant core over a pixel instead of letting it blink out in one eye.
                float pixel = 2.0 * lerp(max(-center.z, 0.001), 1.0, unity_OrthoParams.w)
                              / (abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y);
                float core = 0.01 * _CoreRadius;
                float filteredCore = max(core, pixel * 0.85);
                float fade = lerp(smoothstep(0.08, 0.28, -center.z), 1.0, unity_OrthoParams.w);
                float halo = 0.01 * _HaloRadius;

                // Limit transparent overdraw to the active radii within the quad's bounds.
                float radius = max(3.0 * filteredCore * _CoreEnabled, halo * _HaloEnabled);
                o.offset = input.positionOS.xy * min(scale, 2.0 * radius);
                o.positionCS = TransformWViewToHClip(center + float3(o.offset, 0));
                o.inverseRadiusSq = rcp(float2(filteredCore * filteredCore, halo * halo));
                o.gain = half2(_CoreEnabled * _CoreBrightness * core * core / (filteredCore * filteredCore),
                               _HaloEnabled * _HaloBrightness) * fade;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 r2 = dot(i.offset, i.offset) * i.inverseRadiusSq;
                half core = exp2(-2.25 * r2.x);
                half edge = saturate(1.0 - r2.y);
                half halo = exp2(-5.35 * r2.y) * edge * edge;
                half3 glow = _CoreColor.rgb * (core * i.gain.x) + _HaloColor.rgb * (halo * i.gain.y);
                return half4(glow, 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}


Shader "ParticleWorld/Specter Moving Points"
{
    Properties
    {
        _ColorA ("Violet Points", Color) = (0.74, 0.55, 1, 1)
        _ColorB ("Ice Points", Color) = (0.52, 0.87, 1, 1)
        _Brightness ("Point Brightness", Range(0, 5)) = 1.4
        _Density ("Visible Fraction", Range(0, 1)) = 0.8
        _Diameter ("Disc Diameter (mm)", Range(1, 16)) = 4.2
        _Speed ("Motion Speed (cycles/sec)", Range(0, 2)) = 0.32
        _Travel ("Flow Distance (m)", Range(0, 0.5)) = 0.036
        _Direction ("Flow Direction (world)", Vector) = (0.35, 1, 0.1, 0)
        _Turbulence ("Swirl Radius (m)", Range(0, 0.15)) = 0.009
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+1" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            ZTest LEqual
            ZWrite Off
            Blend One One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _ColorA, _ColorB;
                float4 _Direction;
                float _Density, _Diameter, _Speed, _Travel, _Turbulence, _Brightness;
            CBUFFER_END
            struct Attributes
            {
                float3 anchor : POSITION;
                float2 corner : TEXCOORD0;
                float4 seed : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 position : SV_POSITION;
                half2 corner : TEXCOORD0;
                half3 radiance : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                if (v.seed.x >= _Density)
                {
                    o.position = float4(2, 2, 2, 1);
                    return o;
                }
                float3 p = TransformObjectToWorld(v.anchor);
                // A bounded flow around each skinned home point with a different phase per disc.
                float t = _Time.y * _Speed * lerp(0.8, 1.2, v.seed.y) * TWO_PI;
                float phase = v.seed.z * TWO_PI;
                float3 dir = _Direction.xyz * rsqrt(max(dot(_Direction.xyz, _Direction.xyz), 1e-6));
                p += dir * (0.5 * _Travel * (sin(t + phase) - sin(phase)));
                float2 swirl = float2(sin(t * 1.31 + phase), cos(t * 1.31 + phase))
                             - float2(sin(phase), cos(phase));
                p.xz += swirl * (_Turbulence * lerp(0.2, 1.0, v.seed.w));
                float3 viewPos = TransformWorldToView(p);
                float radius = _Diameter * 0.0005 * lerp(0.58, 1.35, v.seed.y);
                float pixel = 2.0 * lerp(max(-viewPos.z, 0.001), 1.0, unity_OrthoParams.w)
                              / (abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y);
                float filteredRadius = max(radius, 0.8 * pixel);
                viewPos.xy += v.corner * filteredRadius;
                o.position = TransformWViewToHClip(viewPos);
                o.corner = v.corner;
                float ratio = radius / filteredRadius;
                o.radiance = lerp(_ColorA.rgb, _ColorB.rgb, v.seed.w)
                           * (_Brightness * lerp(0.32, 1.2, v.seed.z) * ratio * ratio);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half r2 = dot(i.corner, i.corner);
                half disc = saturate((1.0h - r2) / max(fwidth(r2), 0.12h));
                return half4(i.radiance * disc, 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

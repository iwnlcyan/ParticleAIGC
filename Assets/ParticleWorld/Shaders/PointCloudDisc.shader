// Point cloud as camera-facing round discs (URP). Fed by PointCloudRenderer:
// one procedural draw of 6 vertices per point, positions/colours read from _Points.
// Discs are sized in metres (world space), never smaller than _MinPixelSize pixels,
// shrink away near the camera, and fade into the fog colour with distance.
Shader "ParticleWorld/PointCloudDisc"
{
    Properties
    {
        // All values are driven per-draw by PointCloudRenderer; listed so a material asset is valid.
        [HideInInspector] _PointSize ("Disc diameter (m)", Float) = 0.02
        [HideInInspector] _SizeJitter ("Size jitter", Float) = 0.375
        [HideInInspector] _MinPixelSize ("Min size (px)", Float) = 1
        [HideInInspector] _NearFade ("Near fade (m)", Vector) = (0.15, 0.8, 0, 0)
        [HideInInspector] _FogParams ("Fog near, far, max, enabled", Vector) = (15, 45, 0.78, 1)
        [HideInInspector] _FogColorLinear ("Fog colour (linear)", Vector) = (0.3, 0.3, 0.3, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" "IgnoreProjector" = "True" }

        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"   // SRGBToLinear

        struct PointData { float3 position; uint rgba; };
        StructuredBuffer<PointData> _Points;
        struct MotionState { float3 offset; float3 velocity; float spawnAge; float visible; uint3 swing; };   // from PointCloudMotion
        StructuredBuffer<MotionState> _MotionState;
        float _MotionEnabled;
        float4x4 _PointsObjectToWorld;
        float _PointSize;
        float _SizeJitter;
        float _MinPixelSize;
        float4 _NearFade;      // x: disc gone, y: full size (metres from the camera)
        float4 _FogParams;     // near, far, max amount, enabled
        float4 _FogColorLinear;

        static const float2 kCorners[6] =
        {
            float2(-1, -1), float2(1, -1), float2(1, 1),
            float2(-1, -1), float2(1, 1), float2(-1, 1)
        };

        float Hash01(uint n)
        {
            n = (n << 13u) ^ n;
            n = n * (n * n * 15731u + 789221u) + 1376312589u;
            return float(n & 0x7fffffffu) / 2147483647.0;
        }

        struct Attributes
        {
            uint vertexID : SV_VertexID;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 corner : TEXCOORD0;      // -1..1 across the disc
            half3 color : TEXCOORD1;
            half fog : TEXCOORD2;
            float3 positionWS : TEXCOORD3;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings Vert(Attributes v)
        {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

            uint id = v.vertexID / 6u;
            float2 corner = kCorners[v.vertexID % 6u];
            PointData p = _Points[id];

            float3 positionWS = mul(_PointsObjectToWorld, float4(p.position, 1.0)).xyz;
            float visible = 1.0;
            if (_MotionEnabled > 0.5)
            {
                MotionState m = _MotionState[id];
                positionWS += m.offset;   // flow
                positionWS += float3(f16tof32(m.swing.x & 0xffffu), f16tof32(m.swing.x >> 16), f16tof32(m.swing.y & 0xffffu));   // turbulence
                visible = m.visible;   // fades as it travels, fades in after reappearing at home
            }
            float3 positionVS = TransformWorldToView(positionWS);
            float depth = -positionVS.z;

            float radius = 0.5 * _PointSize * (1.0 + _SizeJitter * (2.0 * Hash01(id) - 1.0));
            // keep at least _MinPixelSize pixels across: pixels per metre = |P11| * H / (2 * depth)
            float minRadius = _MinPixelSize * max(depth, 1e-4) / (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y);
            radius = max(radius, minRadius);
            radius *= smoothstep(_NearFade.x, _NearFade.y, depth);   // shrink away near the eye
            radius *= visible;

            positionVS.xy += corner * radius;
            o.positionCS = TransformWViewToHClip(positionVS);
            o.corner = corner;
            o.positionWS = positionWS;

            half3 c = half3(p.rgba & 255u, (p.rgba >> 8) & 255u, (p.rgba >> 16) & 255u) / 255.0;
            #if !defined(UNITY_COLORSPACE_GAMMA)
            c = SRGBToLinear(c);
            #endif
            o.color = c;

            float dist = length(positionWS - GetCameraPositionWS());
            o.fog = _FogParams.w * _FogParams.z * smoothstep(_FogParams.x, _FogParams.y, dist);
            return o;
        }

        void ClipDisc(Varyings i)
        {
            clip(1.0 - dot(i.corner, i.corner));   // hard round edge, writes correct depth
        }

        half4 FragColor(Varyings i) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            ClipDisc(i);
            return half4(lerp(i.color, (half3)_FogColorLinear.rgb, i.fog), 1.0);
        }

        float4 FragDepth(Varyings i) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            ClipDisc(i);
            return i.positionCS.z;
        }

        half4 FragDepthNormals(Varyings i) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            ClipDisc(i);
            float3 normalWS = normalize(GetCameraPositionWS() - i.positionWS);   // discs face the camera
            #if defined(_GBUFFER_NORMALS_OCT)
            float2 octNormalWS = PackNormalOctQuadEncode(normalWS);
            float2 remapped = saturate(octNormalWS * 0.5 + 0.5);
            return half4(PackFloat2To888(remapped), 0.0);
            #else
            return half4(NormalizeNormalPerPixel(normalWS), 0.0);
            #endif
        }
        ENDHLSL

        Pass
        {
            Name "Unlit"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Off
            ZWrite On
            ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragColor
            #pragma multi_compile_instancing
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepth
            #pragma multi_compile_instancing
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode" = "DepthNormalsOnly" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepthNormals
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
    Fallback Off
}

// Shared by ParticleWorld/Sky (the skybox) and Hidden/ParticleWorld/SkyEquirect (baking / measuring).
// Keywords: _SKY_HDRI_2D (equirectangular texture), _SKY_HDRI_CUBE (cubemap), neither = gradient.
#ifndef PARTICLE_WORLD_SKY_COMMON
#define PARTICLE_WORLD_SKY_COMMON

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

TEXTURE2D(_SkyTex);
SAMPLER(sampler_SkyTex);
TEXTURECUBE(_SkyCube);
SAMPLER(sampler_SkyCube);
float _Exposure;
float _Rotation;
float _Blur;              // mip level (0 = sharp); the smooth blur is baked by PointCloudSky
float _GradientSharpness;
float _Saturation;        // 1 = original colours, 0 = grey
float _Brightness;        // 1 = original
float _Haze;              // 0 = none, 1 = flat haze colour
half4 _HazeColor;         // linear
half4 _Tint;
half4 _TopColor;
half4 _HorizonColor;
half4 _BottomColor;

float3 RotateY(float3 d, float degrees)
{
    float a = radians(degrees);
    float s = sin(a), c = cos(a);
    return float3(d.x * c - d.z * s, d.y, d.x * s + d.z * c);
}

half3 RawSkyColor(float3 dir)
{
    dir = normalize(dir);
#if defined(_SKY_HDRI_2D)
    float3 d = RotateY(dir, -_Rotation);
    float2 uv = float2(atan2(d.x, d.z) / (2.0 * PI) + 0.5, asin(clamp(d.y, -1.0, 1.0)) / PI + 0.5);
    // explicit mip level: no seam where the longitude wraps around
    half3 c = SAMPLE_TEXTURE2D_LOD(_SkyTex, sampler_SkyTex, uv, _Blur).rgb;
    return c * _Tint.rgb * _Exposure;
#elif defined(_SKY_HDRI_CUBE)
    half3 c = SAMPLE_TEXTURECUBE_LOD(_SkyCube, sampler_SkyCube, RotateY(dir, -_Rotation), _Blur).rgb;
    return c * _Tint.rgb * _Exposure;
#else
    float y = dir.y;
    half3 up = lerp(_HorizonColor.rgb, _TopColor.rgb, pow(saturate(y), _GradientSharpness));
    half3 down = lerp(_HorizonColor.rgb, _BottomColor.rgb, pow(saturate(-y), _GradientSharpness));
    return (y >= 0.0 ? up : down) * _Exposure;
#endif
}

// pushes the sky into the background so the particles stand out
half3 MuteSky(half3 c)
{
    half luma = dot(c, half3(0.2126, 0.7152, 0.0722));
    c = lerp(luma.xxx, c, _Saturation);
    c *= _Brightness;
    return lerp(c, _HazeColor.rgb, _Haze);
}

half3 SkyColor(float3 dir)
{
    return MuteSky(RawSkyColor(dir));
}

#endif

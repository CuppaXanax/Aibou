#pragma once
#include "Surface.hlsli"

// Helper functions referenced by surfaces generated from C# shader graphs.

float AibouFresnel(float3 n, float3 v, float power)
{
    return pow(1.0 - saturate(dot(normalize(n), normalize(v))), max(power, 1e-4));
}

// Interference tint of a thin dielectric film (index 1.33) over a reflective base.
// thickness is normalized so that 1.0 corresponds to 1000 nm.
float3 AibouThinFilm(float thickness, float cosTheta)
{
    const float filmIor = 1.33;
    float sinT2 = saturate(1.0 - cosTheta * cosTheta) / (filmIor * filmIor);
    float cosT = sqrt(saturate(1.0 - sinT2));
    float opticalPathNm = 2.0 * filmIor * max(thickness, 0.0) * 1000.0 * cosT;
    float3 wavelengthsNm = float3(650.0, 532.0, 450.0);
    return 0.5 + 0.5 * cos(6.28318530718 * opticalPathNm / wavelengthsNm);
}

float AibouHash31(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}

float AibouNoise3D(float3 p)
{
    float3 cell = floor(p);
    float3 f = frac(p);
    float3 u = f * f * (3.0 - 2.0 * f);
    float n000 = AibouHash31(cell);
    float n100 = AibouHash31(cell + float3(1.0, 0.0, 0.0));
    float n010 = AibouHash31(cell + float3(0.0, 1.0, 0.0));
    float n110 = AibouHash31(cell + float3(1.0, 1.0, 0.0));
    float n001 = AibouHash31(cell + float3(0.0, 0.0, 1.0));
    float n101 = AibouHash31(cell + float3(1.0, 0.0, 1.0));
    float n011 = AibouHash31(cell + float3(0.0, 1.0, 1.0));
    float n111 = AibouHash31(cell + float3(1.0, 1.0, 1.0));
    float x00 = lerp(n000, n100, u.x);
    float x10 = lerp(n010, n110, u.x);
    float x01 = lerp(n001, n101, u.x);
    float x11 = lerp(n011, n111, u.x);
    return lerp(lerp(x00, x10, u.y), lerp(x01, x11, u.y), u.z);
}

float AibouFbm3D(float3 p, int octaves)
{
    float sum = 0.0;
    float amplitude = 0.5;
    float norm = 0.0;
    [unroll]
    for (int o = 0; o < 8; o++)
    {
        if (o >= octaves)
        {
            break;
        }
        sum += amplitude * AibouNoise3D(p);
        norm += amplitude;
        p = p * 2.03 + 17.1;
        amplitude *= 0.5;
    }
    return sum / max(norm, 1e-4);
}

// Applies a tangent-space normal map texel; returns the interpolated normal when no texture is bound.
float3 AibouPerturbNormal(SurfaceInput i, uint texIdx, float4 texel, float strength)
{
    float3 N = normalize(i.WorldNormal);
    if (texIdx == 0xFFFFFFFFu)
    {
        return N;
    }
    float3 nTs = texel.xyz * 2.0 - 1.0;
    nTs.xy *= strength;
    float3 T = i.WorldTangent.xyz - N * dot(N, i.WorldTangent.xyz);
    float tLen = length(T);
    if (tLen < 1e-5)
    {
        return N;
    }
    T /= tLen;
    float3 B = cross(N, T) * (i.WorldTangent.w < 0.0 ? -1.0 : 1.0);
    return normalize(T * nTs.x + B * nTs.y + N * nTs.z);
}

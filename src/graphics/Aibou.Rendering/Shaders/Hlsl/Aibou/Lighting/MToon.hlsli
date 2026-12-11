#pragma once
#include "../Surface.hlsli"
#include "LocalLights.hlsli"

void ShadeMToonSurface(
    SurfaceOutput s,
    float3 worldPos,
    float3 V,
    float3 L,
    float shadowFactor,
    out float3 directColor,
    out float3 indirectColor)
{
    float3 N = normalize(s.Normal);
    float NdotL = dot(N, L);
    float NdotV = max(dot(N, V), 0.001);

    float shift = Npr.x;
    float toony = clamp(Npr.y, 0.01, 0.99);
    float litFactor = smoothstep(shift - (1.0 - toony), shift + (1.0 - toony), NdotL) * shadowFactor;
    float3 litCol = s.BaseColor * LightColor.rgb * (LightColor.w * 0.65);
    float3 shadeCol = s.ShadeColor * s.BaseColor * 0.72;
    float rim = pow(1.0 - NdotV, max(1.0, Npr.z));
    directColor = lerp(shadeCol, litCol, litFactor) + s.RimColor * rim * 0.35;
    directColor += EvaluateLocalLights(worldPos, N, s.BaseColor);
    directColor += s.Emissive;
    indirectColor = float3(0.0, 0.0, 0.0);
}

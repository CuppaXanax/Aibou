#pragma once
#include "../Surface.hlsli"
#include "Ibl.hlsli"
#include "ProbeGi.hlsli"
#include "LocalLights.hlsli"

void ShadePbrSurface(
    SurfaceOutput s,
    float3 worldPos,
    float3 V,
    float3 L,
    float shadowFactor,
    out float3 directColor,
    out float3 indirectColor)
{
    float3 N = normalize(s.Normal);
    float3 H = normalize(V + L);
    float NdotL = dot(N, L);
    float NdotV = max(dot(N, V), 0.001);
    float NdotH = max(dot(N, H), 0.0);

    float metallic = saturate(s.Metallic);
    float roughness = clamp(s.Roughness, 0.04, 1.0);
    float3 F0 = lerp(float3(0.04, 0.04, 0.04), s.BaseColor, metallic);
    float3 F = F0 + (1.0 - F0) * pow(1.0 - max(dot(H, V), 0.0), 5.0);

    float a = roughness * roughness;
    float a2 = a * a;
    float denom = (NdotH * NdotH * (a2 - 1.0) + 1.0);
    float D = a2 / max(3.14159265 * denom * denom, 0.0001);

    float k = (roughness + 1.0);
    k = (k * k) / 8.0;
    float G = (NdotV / (NdotV * (1.0 - k) + k)) * (max(NdotL, 0.0) / (max(NdotL, 0.0) * (1.0 - k) + k));

    float3 specular = (D * G * F) / max(4.0 * NdotV * max(NdotL, 0.001), 0.001);
    float3 kD = (1.0 - F) * (1.0 - metallic);
    directColor = (kD * s.BaseColor / 3.14159265 + specular) * LightColor.rgb * LightColor.w * max(NdotL, 0.0) * shadowFactor;
    directColor += EvaluateLocalLights(worldPos, N, s.BaseColor);
    directColor += s.Emissive;

    float3 diffuseIrr;
    if ((TexIndices.w & 2u) != 0u)
    {
        diffuseIrr = EvalSh9(N);
    }
    else
    {
        float3 skyColor = float3(0.28, 0.36, 0.52);
        float3 groundColor = float3(0.16, 0.14, 0.14);
        diffuseIrr = lerp(groundColor, skyColor, N.y * 0.5 + 0.5) * 3.14159265;
    }
    if ((TexIndices.w & 4u) != 0u)
    {
        diffuseIrr += SampleProbeGi(worldPos, N) * SkyParams.z;
    }

    float3 kDIndirect = (1.0 - F0) * (1.0 - metallic);
    float3 diffuseIndirect = kDIndirect * (s.BaseColor / 3.14159265) * diffuseIrr;

    float3 specIndirect = float3(0.0, 0.0, 0.0);
    if ((TexIndices.w & 2u) != 0u && TexIndices.y != 0xFFFFFFFFu)
    {
        float3 R = reflect(-V, N);
        float3 specEnv = SampleIblAtlas(R, roughness) * SkyParams.y;
        float2 brdf = EnvBrdfApprox(roughness, NdotV);
        specIndirect = specEnv * (F0 * brdf.x + brdf.y);
    }

    indirectColor = (diffuseIndirect + specIndirect) * s.Occlusion;
}

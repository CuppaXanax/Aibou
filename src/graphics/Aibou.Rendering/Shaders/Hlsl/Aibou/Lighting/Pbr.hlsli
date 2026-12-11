#pragma once
#include "../Surface.hlsli"
#include "Brdf.hlsli"
#include "Ibl.hlsli"
#include "ProbeGi.hlsli"
#include "LocalLights.hlsli"

// Diffuse irradiance from the sky (SH9 when baked, otherwise a sky/ground gradient) plus probe GI when enabled.
float3 EvaluateDiffuseIrradiance(float3 worldPos, float3 N)
{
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
    return diffuseIrr;
}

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
    float NdotV = max(dot(N, V), 0.001);
    float metallic = saturate(s.Metallic);
    float roughness = clamp(s.Roughness, 0.04, 1.0);
    float3 F0 = lerp(float3(0.04, 0.04, 0.04), s.BaseColor, metallic);

    directColor = EvaluateBrdf(N, V, L, s.BaseColor, metallic, roughness) * LightColor.rgb * LightColor.w * shadowFactor;
    directColor += EvaluateLocalLights(worldPos, N, V, s.BaseColor, metallic, roughness);
    directColor += s.Emissive;

    float3 diffuseIrr = EvaluateDiffuseIrradiance(worldPos, N);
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

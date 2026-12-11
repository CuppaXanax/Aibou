#pragma once

// Energy-conserving metallic-roughness BRDF: Lambert diffuse plus GGX distribution, Smith-Schlick geometry
// and Schlick Fresnel. Returns the reflected radiance per unit incident radiance, including the cosine term.
float3 EvaluateBrdf(float3 N, float3 V, float3 L, float3 baseColor, float metallic, float roughness)
{
    float NdotL = saturate(dot(N, L));
    if (NdotL <= 0.0)
    {
        return float3(0.0, 0.0, 0.0);
    }

    float3 H = normalize(V + L);
    float NdotV = max(dot(N, V), 0.001);
    float NdotH = saturate(dot(N, H));
    float VdotH = saturate(dot(V, H));
    metallic = saturate(metallic);
    roughness = clamp(roughness, 0.04, 1.0);

    float3 F0 = lerp(float3(0.04, 0.04, 0.04), baseColor, metallic);
    float3 F = F0 + (1.0 - F0) * pow(1.0 - VdotH, 5.0);

    float a = roughness * roughness;
    float a2 = a * a;
    float denom = NdotH * NdotH * (a2 - 1.0) + 1.0;
    float D = a2 / max(3.14159265 * denom * denom, 0.0001);

    float k = (roughness + 1.0) * (roughness + 1.0) / 8.0;
    float G = (NdotV / (NdotV * (1.0 - k) + k)) * (NdotL / (NdotL * (1.0 - k) + k));

    float3 specular = (D * G * F) / max(4.0 * NdotV * NdotL, 0.001);
    float3 kD = (1.0 - F) * (1.0 - metallic);
    return (kD * baseColor / 3.14159265 + specular) * NdotL;
}

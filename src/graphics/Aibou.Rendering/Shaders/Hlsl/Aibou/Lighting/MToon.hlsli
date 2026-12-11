#pragma once
#include "../Surface.hlsli"
#include "Pbr.hlsli"

// Toon shading: the terminator is remapped by the shade shift and toony factors, and the shade color fills the
// unlit side instead of black. Both the lit and the shade colors are driven by the scene light, the sky irradiance
// and probe GI, so a toon surface responds to the same lighting as physically based surfaces.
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
    float NdotV = saturate(dot(N, V));

    float shift = Npr.x;
    float toony = clamp(Npr.y, 0.01, 0.99);
    float litFactor = smoothstep(shift - (1.0 - toony), shift + (1.0 - toony), NdotL) * shadowFactor;

    float3 radiance = LightColor.rgb * LightColor.w;
    float3 toonAlbedo = lerp(s.ShadeColor, s.BaseColor, litFactor);
    directColor = toonAlbedo * radiance / 3.14159265;

    // Local lights shade the toon surface as a rough dielectric.
    directColor += EvaluateLocalLights(worldPos, N, V, s.BaseColor, 0.0, 1.0);

    float3 ambient = EvaluateDiffuseIrradiance(worldPos, N) / 3.14159265;
    float rimPower = max(Npr.z, 1.0);
    float rim = pow(1.0 - NdotV, rimPower);
    directColor += s.RimColor * rim * (radiance * litFactor / 3.14159265 + ambient);
    directColor += s.Emissive;

    indirectColor = toonAlbedo * ambient * s.Occlusion;
}

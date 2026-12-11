#pragma once
#include "../Bindings.hlsli"

float3 EvaluateLocalLights(float3 worldPos, float3 N, float3 baseColor)
{
    float3 accum = float3(0.0, 0.0, 0.0);
    uint localCount = min((uint)LocalLightCounts.x, 16u);
    for (uint li = 0u; li < localCount; li++)
    {
        LocalLightData light = LocalLights[li];
        float3 toLight = light.PositionAndRange.xyz - worldPos;
        float dist = length(toLight);
        float range = max(light.PositionAndRange.w, 0.001);
        if (dist < range)
        {
            float3 Lloc = toLight / max(dist, 0.0001);
            float ratio = dist / range;
            float att = saturate(1.0 - ratio * ratio);
            att = (att * att) / max(dist * dist + 1.0, 1.0);
            if (light.DirectionAndType.w > 0.5)
            {
                float spotCos = dot(-Lloc, normalize(light.DirectionAndType.xyz));
                att *= smoothstep(light.SpotAngles.y, light.SpotAngles.x, spotCos);
            }
            float locNdotL = max(dot(N, Lloc), 0.0);
            accum += (baseColor / 3.14159265) * light.ColorAndIntensity.rgb * light.ColorAndIntensity.w * locNdotL * att;
        }
    }
    return accum;
}

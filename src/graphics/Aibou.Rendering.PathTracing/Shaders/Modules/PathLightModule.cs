using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

/// <summary>CPU-callable local light falloff for path transport, matching raster local lighting.</summary>
[ShaderModule("Aibou/PathLight")]
internal static partial class PathLightModule
{
    internal const uint LightStride = 5u;
    internal const float ProfileSize = 64.0f;
    internal const float LegacyPoint = 0.0f;
    internal const float LegacySpot = 1.0f;
    internal const float PhysicalPoint = 2.0f;
    internal const float PhysicalSpot = 3.0f;
    internal const float RangedPhysicalPoint = 4.0f;
    internal const float RangedPhysicalSpot = 5.0f;

    /// <summary>Returns distance attenuation for a light type, or zero beyond its range.</summary>
    internal static float DistanceAttenuation(float type, float distance, float range, float sourceRadius)
    {
        if (distance >= range)
        {
            return 0.0f;
        }

        float ratio = distance / range;
        float fade = Saturate(1.0f - ratio * ratio);
        if (type < PhysicalPoint)
        {
            return fade * fade / Max(distance * distance + 1.0f, 1.0f);
        }

        float effectiveDistance = Max(distance, sourceRadius);
        float attenuation = 1.0f / (effectiveDistance * effectiveDistance);
        return type >= RangedPhysicalPoint ? attenuation * fade * fade : attenuation;
    }

    /// <summary>Returns whether light linking lets a light reach an object; a zero mask on either side matches everything.</summary>
    internal static bool Reaches(uint lightMask, uint objectMask) =>
        lightMask == 0u || objectMask == 0u || (lightMask & objectMask) != 0u;

    /// <summary>Returns whether a packed type has a cone.</summary>
    internal static bool IsSpot(float type) => type == LegacySpot || type == PhysicalSpot || type == RangedPhysicalSpot;
}
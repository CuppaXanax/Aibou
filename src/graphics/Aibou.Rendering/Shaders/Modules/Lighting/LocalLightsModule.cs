using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Declares point and spot light accumulation, published as the <c>Hlsl/Aibou/Lighting/LocalLights.hlsli</c> and
/// <c>Wgsl/Aibou/Lighting/LocalLights.wgsli</c> include files.
/// </summary>
[ShaderModule(HlslPath = "Hlsl/Aibou/Lighting/LocalLights.hlsli", WgslPath = "Wgsl/Aibou/Lighting/LocalLights.wgsli")]
internal static partial class LocalLightsModule
{
    /// <summary>The maximum number of local lights in <see cref="BindingsModule.FrameConstants.LocalLights"/>.</summary>
    internal const uint MaxLocalLights = 16u;

    /// <summary>
    /// Accumulates the point and spot light contributions with the shared GGX BRDF.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <param name="n">The unit world-space normal.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="baseColor">The linear base color.</param>
    /// <param name="metallic">The metalness.</param>
    /// <param name="roughness">The perceptual roughness.</param>
    /// <returns>The accumulated reflected radiance.</returns>
    internal static Float3 EvaluateLocalLights(Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness)
    {
        Float3 accum = new Float3(0.0f);
        uint localCount = Min((uint)frameConst.LocalLightCounts.x, MaxLocalLights);
        for (uint li = 0u; li < localCount; li++)
        {
            LocalLightData light = frameConst.LocalLights[li];
            Float3 toLight = light.PositionAndRange.xyz - worldPos;
            float dist = Length(toLight);
            float range = Max(light.PositionAndRange.w, 0.001f);
            if (dist < range)
            {
                Float3 lLoc = toLight / Max(dist, 0.0001f);
                float ratio = dist / range;
                float att = Saturate(1.0f - ratio * ratio);
                att = (att * att) / Max(dist * dist + 1.0f, 1.0f);
                if (light.DirectionAndType.w > 0.5f)
                {
                    float spotCos = Dot(-lLoc, Normalize(light.DirectionAndType.xyz));
                    att *= Smoothstep(light.SpotAngles.y, light.SpotAngles.x, spotCos);
                }

                Float3 radiance = light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att;
                accum += EvaluateBrdf(n, v, lLoc, baseColor, metallic, roughness) * radiance;
            }
        }

        return accum;
    }

    /// <summary>Accumulates stepped diffuse point and spot lighting for toon materials.</summary>
    /// <param name="worldPos">The shaded point.</param>
    /// <param name="n">The surface normal.</param>
    /// <param name="baseColor">The lit albedo.</param>
    /// <param name="shadeColor">The unlit albedo.</param>
    /// <param name="shift">The terminator shift.</param>
    /// <param name="toony">The terminator sharpness.</param>
    /// <returns>The accumulated local-light radiance.</returns>
    internal static Float3 EvaluateLocalLightsToon(Float3 worldPos, Float3 n, Float3 baseColor, Float3 shadeColor, float shift, float toony)
    {
        Float3 accum = new Float3(0.0f);
        uint count = Min((uint)frameConst.LocalLightCounts.x, MaxLocalLights);
        for (uint li = 0u; li < count; li++)
        {
            LocalLightData light = frameConst.LocalLights[li];
            Float3 delta = light.PositionAndRange.xyz - worldPos;
            float dist = Length(delta);
            float range = Max(light.PositionAndRange.w, 0.001f);
            if (dist >= range) continue;
            Float3 l = delta / Max(dist, 0.0001f);
            float ratio = dist / range;
            float att = Saturate(1.0f - ratio * ratio);
            att = att * att / Max(dist * dist + 1.0f, 1.0f);
            if (light.DirectionAndType.w > 0.5f)
                att *= Smoothstep(light.SpotAngles.y, light.SpotAngles.x,
                    Dot(-l, Normalize(light.DirectionAndType.xyz)));
            float feather = Max(1.0f - toony, 0.01f);
            float lit = Smoothstep(shift - feather, shift + feather, Dot(n, l));
            accum += Lerp(shadeColor, baseColor, lit) *
                light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att / 3.14159265f;
        }
        return accum;
    }
}
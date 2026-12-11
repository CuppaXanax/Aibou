using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.LocalLightsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.PbrModule;
using static Aibou.Rendering.Shaders.Modules.SurfaceModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Declares the MToon-style toon lighting model, published as the <c>Hlsl/Aibou/Lighting/MToon.hlsli</c> and
/// <c>Wgsl/Aibou/Lighting/MToon.wgsli</c> include files.
/// </summary>
/// <remarks>
/// The terminator is remapped by the shade shift and toony factors, and the shade color fills the unlit side instead of
/// black. Both the lit and the shade colors respond to the scene light, the sky irradiance, and probe GI.
/// </remarks>
[ShaderModule(HlslPath = "Hlsl/Aibou/Lighting/MToon.hlsli", WgslPath = "Wgsl/Aibou/Lighting/MToon.wgsli")]
internal static partial class MToonModule
{
    /// <summary>
    /// Shades a surface with the toon model, splitting the result into direct and indirect radiance.
    /// </summary>
    /// <param name="s">The surface output.</param>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="l">The unit direction toward the directional light.</param>
    /// <param name="shadowFactor">The directional light visibility.</param>
    /// <param name="directColor">When this method returns, contains the direct, rim, and emitted radiance.</param>
    /// <param name="indirectColor">When this method returns, contains the ambient radiance.</param>
    internal static void ShadeMToonSurface(SurfaceOutput s, Float3 worldPos, Float3 v, Float3 l, float shadowFactor, out Float3 directColor, out Float3 indirectColor)
    {
        Float3 n = Normalize(s.Normal);
        float nDotL = Dot(n, l);
        float nDotV = Saturate(Dot(n, v));
        float shift = drawConst.Npr.x;
        float toony = Clamp(drawConst.Npr.y, 0.01f, 0.99f);
        float litFactor = Smoothstep(shift - (1.0f - toony), shift + (1.0f - toony), nDotL) * shadowFactor;
        Float3 radiance = frameConst.LightColor.xyz * frameConst.LightColor.w;
        Float3 toonAlbedo = Lerp(s.ShadeColor, s.BaseColor, litFactor);
        Float3 direct = toonAlbedo * radiance / 3.14159265f;

        // Local lights shade the toon surface as a rough dielectric.
        direct += EvaluateLocalLights(worldPos, n, v, s.BaseColor, 0.0f, 1.0f);
        Float3 ambient = EvaluateDiffuseIrradiance(worldPos, n) / 3.14159265f;
        float rimPower = Max(drawConst.Npr.z, 1.0f);
        float rim = Pow(1.0f - nDotV, rimPower);
        direct += s.RimColor * rim * (radiance * litFactor / 3.14159265f + ambient);
        direct += s.Emissive;
        directColor = direct;
        indirectColor = toonAlbedo * ambient * s.Occlusion;
    }
}
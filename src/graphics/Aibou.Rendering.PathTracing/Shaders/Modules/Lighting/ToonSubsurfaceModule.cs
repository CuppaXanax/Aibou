using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>
/// Declares the toon subsurface approximations, published as the <c>Hlsl/Aibou/Lighting/ToonSubsurface.hlsli</c> and
/// <c>Wgsl/Aibou/Lighting/ToonSubsurface.wgsli</c> include files.
/// </summary>
/// <remarks>
/// Every function is local to the shaded pixel and reads only its parameters, so the math runs unchanged on the CPU in
/// tests. Neither mode blurs irradiance across neighbouring pixels: the wrap mode widens the toon terminator, and the
/// profile mode widens it per color channel by the diffusion radius relative to the surface's curvature, in the
/// manner of pre-integrated skin shading.
/// </remarks>
[ShaderModule("Aibou/Lighting/ToonSubsurface")]
internal static partial class ToonSubsurfaceModule
{
    /// <summary>Returns the MToon terminator step without shadowing.</summary>
    /// <param name="nDotL">The (possibly ILM- or SDF-adjusted) cosine between the normal and the light.</param>
    /// <param name="shift">The MToon shade shift.</param>
    /// <param name="toony">The MToon toony factor in (0, 1).</param>
    /// <returns>The lit amount in [0, 1].</returns>
    internal static float ToonStep(float nDotL, float shift, float toony)
    {
        float feather = Max(1.0f - toony, 0.01f);
        return Smoothstep(shift - feather, shift + feather, nDotL);
    }

    /// <summary>
    /// Returns the light scattered past the toon terminator by a wrapped terminator, zero on the fully lit side.
    /// </summary>
    /// <param name="nDotL">The cosine between the normal and the light.</param>
    /// <param name="shift">The MToon shade shift.</param>
    /// <param name="toony">The MToon toony factor.</param>
    /// <param name="wrap">The wrap width in [0, 1].</param>
    /// <returns>The scattered band in [0, 1].</returns>
    internal static float ToonScatterBand(float nDotL, float shift, float toony, float wrap)
    {
        float w = Saturate(wrap);
        float wrapped = (nDotL + w) / (1.0f + w);
        return Saturate(ToonStep(wrapped, shift, toony) - ToonStep(nDotL, shift, toony));
    }

    /// <summary>
    /// Converts diffusion radii to per-channel wrap widths relative to the radius of curvature.
    /// </summary>
    /// <param name="radiusMillimeters">The per-channel diffusion radius in millimetres.</param>
    /// <param name="curvature">The surface curvature in inverse metres.</param>
    /// <returns>The per-channel wrap width in [0, 1].</returns>
    internal static Float3 ProfileWidths(Float3 radiusMillimeters, float curvature)
    {
        return Saturate(radiusMillimeters * (0.001f * Max(curvature, 0.0f)));
    }

    /// <summary>
    /// Returns the per-channel scattered band of a diffusion profile, zero on the fully lit side.
    /// </summary>
    /// <param name="nDotL">The cosine between the normal and the light.</param>
    /// <param name="shift">The MToon shade shift.</param>
    /// <param name="toony">The MToon toony factor.</param>
    /// <param name="widths">The per-channel wrap widths from <see cref="ProfileWidths"/>.</param>
    /// <param name="falloff">The exponent sharpening the decay into shadow.</param>
    /// <returns>The per-channel scattered band.</returns>
    internal static Float3 ProfileScatterBand(float nDotL, float shift, float toony, Float3 widths, float falloff)
    {
        float hard = ToonStep(nDotL, shift, toony);
        Float3 band = new Float3(
            ToonStep((nDotL + widths.x) / (1.0f + widths.x), shift, toony),
            ToonStep((nDotL + widths.y) / (1.0f + widths.y), shift, toony),
            ToonStep((nDotL + widths.z) / (1.0f + widths.z), shift, toony)) - new Float3(hard);
        return Pow(Saturate(band), new Float3(Max(falloff, 0.25f)));
    }

    /// <summary>
    /// Returns the view-dependent lobe of light passing through the surface from behind.
    /// </summary>
    /// <param name="n">The unit surface normal.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="l">The unit direction toward the light.</param>
    /// <param name="distortion">How far the transmitted direction bends toward the normal, in [0, 1].</param>
    /// <param name="focus">The lobe exponent.</param>
    /// <returns>The transmission lobe in [0, 1].</returns>
    internal static float TransmissionLobe(Float3 n, Float3 v, Float3 l, float distortion, float focus)
    {
        Float3 h = l + n * Saturate(distortion);
        float lenH = Length(h);
        Float3 through = lenH > 0.0001f ? h / lenH : l;
        return Pow(Saturate(Dot(v, -through)), Max(focus, 1.0f));
    }

    /// <summary>Quantizes a lobe into a crisp toon band whose softness follows the toony factor.</summary>
    /// <param name="x">The continuous value in [0, 1].</param>
    /// <param name="toony">The MToon toony factor.</param>
    /// <returns>The banded value.</returns>
    internal static float ToonBand(float x, float toony)
    {
        float feather = Max(1.0f - toony, 0.01f) * 0.5f;
        return Smoothstep(0.5f - feather, 0.5f + feather, x);
    }

    /// <summary>Returns per-channel Beer-Lambert transmittance through a depth with the given diffusion radii.</summary>
    /// <param name="radiusMillimeters">The per-channel diffusion radius in millimetres.</param>
    /// <param name="depthMeters">The traversed depth in metres.</param>
    /// <returns>The per-channel transmittance in (0, 1].</returns>
    internal static Float3 ProfileTransmittance(Float3 radiusMillimeters, float depthMeters)
    {
        Float3 r = Max(radiusMillimeters * 0.001f, new Float3(0.00001f));
        float d = Max(depthMeters, 0.0f);
        return Exp(new Float3(-d / r.x, -d / r.y, -d / r.z));
    }

    /// <summary>
    /// Returns the screen-space curvature of the interpolated geometric normal in inverse metres.
    /// </summary>
    /// <param name="geometricNormal">The unit interpolated vertex normal.</param>
    /// <param name="worldPos">The world-space position.</param>
    /// <returns>The curvature; zero on the CPU and on flat surfaces.</returns>
    /// <remarks>Call only from uniform control flow, since the estimate uses derivatives.</remarks>
    internal static float EstimateCurvature(Float3 geometricNormal, Float3 worldPos)
    {
        if (ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            return 0.0f;
        }
        else
        {
            float dn = Length(Fwidth(geometricNormal));
            float dp = Length(Fwidth(worldPos));
            return dp > 0.000001f ? Min(dn / dp, 400.0f) : 0.0f;
        }
    }
}

using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Declares sky SH9 irradiance and octahedral IBL atlas sampling, published as the <c>Hlsl/Aibou/Lighting/Ibl.hlsli</c> and
/// <c>Wgsl/Aibou/Lighting/Ibl.wgsli</c> include files.
/// </summary>
[ShaderModule(HlslPath = "Hlsl/Aibou/Lighting/Ibl.hlsli", WgslPath = "Wgsl/Aibou/Lighting/Ibl.wgsli")]
internal static partial class IblModule
{
    /// <summary>
    /// Maps a direction onto the unit square with an octahedral encoding.
    /// </summary>
    /// <param name="dir">The direction to encode.</param>
    /// <returns>The octahedral texture coordinate in [0, 1].</returns>
    internal static Float2 OctEncode(Float3 dir)
    {
        Float3 n = dir / (Abs(dir.x) + Abs(dir.y) + Abs(dir.z));
        Float2 xz = n.xz;
        if (n.y < 0.0f)
        {
            Float2 s = new Float2(n.x >= 0.0f ? 1.0f : -1.0f, n.z >= 0.0f ? 1.0f : -1.0f);
            xz = (1.0f - Abs(n.zx)) * s;
        }

        return xz * 0.5f + 0.5f;
    }

    /// <summary>
    /// Evaluates the sky irradiance stored as nine spherical harmonic coefficients.
    /// </summary>
    /// <param name="n">The unit world-space normal.</param>
    /// <returns>The non-negative irradiance.</returns>
    internal static Float3 EvalSh9(Float3 n)
    {
        Float3 r = lightingConst.SkySh9[0].xyz * 0.28209479f
            + lightingConst.SkySh9[1].xyz * (0.48860251f * n.y)
            + lightingConst.SkySh9[2].xyz * (0.48860251f * n.z)
            + lightingConst.SkySh9[3].xyz * (0.48860251f * n.x)
            + lightingConst.SkySh9[4].xyz * (1.09254843f * n.x * n.y)
            + lightingConst.SkySh9[5].xyz * (1.09254843f * n.y * n.z)
            + lightingConst.SkySh9[6].xyz * (0.31539157f * (3.0f * n.z * n.z - 1.0f))
            + lightingConst.SkySh9[7].xyz * (1.09254843f * n.x * n.z)
            + lightingConst.SkySh9[8].xyz * (0.54627422f * (n.x * n.x - n.y * n.y));
        return Max(r, new Float3(0.0f));
    }

    /// <summary>
    /// Approximates the split-sum environment BRDF scale and bias.
    /// </summary>
    /// <param name="roughness">The perceptual roughness.</param>
    /// <param name="nDotV">The clamped cosine between the normal and the view direction.</param>
    /// <returns>The Fresnel scale (x) and bias (y).</returns>
    internal static Float2 EnvBrdfApprox(float roughness, float nDotV)
    {
        Float4 c0 = new Float4(-1.0f, -0.0275f, -0.572f, 0.022f);
        Float4 c1 = new Float4(1.0f, 0.0425f, 1.04f, -0.04f);
        Float4 r = c0 * roughness + c1;
        float a004 = Min(r.x * r.x, Exp2(-9.28f * nDotV)) * r.x + r.y;
        return new Float2(-1.04f, 1.04f) * a004 + r.zw;
    }

    /// <summary>
    /// Samples the prefiltered octahedral IBL atlas, interpolating between the two mips nearest to the roughness.
    /// </summary>
    /// <param name="reflDir">The reflection direction.</param>
    /// <param name="roughness">The perceptual roughness.</param>
    /// <returns>The prefiltered radiance, or black when no atlas is bound.</returns>
    internal static Float3 SampleIblAtlas(Float3 reflDir, float roughness)
    {
        if (lightingConst.TexIndices.y == InvalidTextureIndex)
        {
            return new Float3(0.0f);
        }

        Float2 octUv = OctEncode(Normalize(reflDir));
        Float2 inset = octUv * (62.0f / 64.0f) + (1.0f / 64.0f);
        float maxMip = Max(lightingConst.SkyParams.x - 1.0f, 1.0f);
        float fLevel = Clamp(roughness * maxMip, 0.0f, maxMip);
        uint l0 = (uint)Floor(fLevel);
        uint l1 = Min(l0 + 1u, (uint)maxMip);
        float fracL = fLevel - (float)l0;
        Float2 uv0 = new Float2(((float)l0 + inset.x) * 0.2f, inset.y);
        Float2 uv1 = new Float2(((float)l1 + inset.x) * 0.2f, inset.y);
        Float3 c0;
        Float3 c1;
        if (ShaderTarget.IsWgsl)
        {
            c0 = iblAtlasTex.SampleLevel(linearClamp, uv0, 0.0f).xyz;
            c1 = iblAtlasTex.SampleLevel(linearClamp, uv1, 0.0f).xyz;
        }
        else
        {
            GpuTexture2D<Float4> ibl = BindlessTextures[NonUniform(lightingConst.TexIndices.y)];
            c0 = ibl.SampleLevel(linearClamp, uv0, 0.0f).xyz;
            c1 = ibl.SampleLevel(linearClamp, uv1, 0.0f).xyz;
        }

        return Lerp(c0, c1, fracL);
    }
}
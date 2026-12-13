using System.Diagnostics.CodeAnalysis;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

[assembly: SuppressMessage("ApiDesign", "RS0016:Add public types and members to the declared API", Scope = "member", Target = "~F:Aibou.Rendering.Shaders.Modules.RetroShaderModule.Hlsl", Justification = "Source-generated multi-line HLSL shader literal cannot be tracked inline in PublicAPI.Unshipped.txt.")]
[assembly: SuppressMessage("ApiDesign", "RS0016:Add public types and members to the declared API", Scope = "member", Target = "~F:Aibou.Rendering.Shaders.Modules.RetroShaderModule.Wgsl", Justification = "Source-generated multi-line WGSL shader literal cannot be tracked inline in PublicAPI.Unshipped.txt.")]

namespace Aibou.Rendering.Shaders.Modules;

/// <summary>
/// Provides reusable three-point texture filtering and ordered color quantization.
/// </summary>
[ShaderModule("Aibou/Retro")]
public static partial class RetroShaderModule
{
    /// <summary>
    /// Filters a texel triangle at a mip level calculated from screen-space gradients.
    /// </summary>
    /// <param name="texture">The source texture.</param>
    /// <param name="pointSampler">A point-filtered sampler.</param>
    /// <param name="uv">Normalized texture coordinates.</param>
    /// <returns>The mip-filtered texel.</returns>
    public static Float4 SampleThreePoint(GpuTexture2D<Float4> texture, GpuSampler pointSampler, Float2 uv)
    {
        UInt2 dimensions = texture.GetDimensions();
        Float2 size = new Float2((float)dimensions.x, (float)dimensions.y);
        Float2 dx = Ddx(uv * size);
        Float2 dy = Ddy(uv * size);
        float rho = Max(Dot(dx, dx), Dot(dy, dy));
        return SampleThreePointLod(texture, pointSampler, uv, Max(0.0f, 0.5f * Log2(Max(rho, 1.0f))));
    }

    /// <summary>
    /// Filters the three texels of the triangle containing the sample coordinate.
    /// </summary>
    /// <param name="texture">The source texture.</param>
    /// <param name="pointSampler">A point-filtered sampler with the desired address mode.</param>
    /// <param name="uv">Normalized texture coordinates.</param>
    /// <returns>The barycentrically interpolated texel.</returns>
    /// <param name="lod">Explicit mip level selected from screen-space texture derivatives.</param>
    public static Float4 SampleThreePointLod(GpuTexture2D<Float4> texture, GpuSampler pointSampler, Float2 uv, float lod)
    {
        float mip = Min(Floor(Max(lod, 0.0f)), Max((float)texture.GetMipLevelCount() - 1.0f, 0.0f));
        UInt2 dimensions = texture.GetDimensions((int)mip);
        Float2 size = Max(new Float2((float)dimensions.x, (float)dimensions.y), new Float2(1.0f));
        Float2 position = uv * size - new Float2(0.5f);
        Float2 baseTexel = Floor(position);
        Float2 fraction = position - baseTexel;
        Float2 center = (baseTexel + new Float2(0.5f)) / size;
        Float2 dx = new Float2(1.0f / size.x, 0.0f);
        Float2 dy = new Float2(0.0f, 1.0f / size.y);
        Float4 xTexel = texture.SampleLevel(pointSampler, center + dx, mip);
        Float4 yTexel = texture.SampleLevel(pointSampler, center + dy, mip);
        if (fraction.x + fraction.y <= 1.0f)
        {
            Float4 origin = texture.SampleLevel(pointSampler, center, mip);
            return origin * (1.0f - fraction.x - fraction.y)
                + xTexel * fraction.x + yTexel * fraction.y;
        }

        Float4 corner = texture.SampleLevel(pointSampler, center + dx + dy, mip);
        return corner * (fraction.x + fraction.y - 1.0f)
            + xTexel * (1.0f - fraction.y) + yTexel * (1.0f - fraction.x);
    }

    /// <summary>Quantizes display-encoded RGB565 using a tiled 2-by-2 ordered threshold.</summary>
    /// <param name="color">Display-encoded color.</param>
    /// <param name="pixelPos">Output pixel coordinates.</param>
    /// <param name="levels">Largest integer code per channel.</param>
    /// <returns>Quantized display color.</returns>
    public static Float3 ApplyOrderedBayer2x2Dither(Float3 color, Float2 pixelPos, float levels)
    {
        uint x = (uint)Floor(pixelPos.x) & 1u;
        uint y = (uint)Floor(pixelPos.y) & 1u;
        float threshold = (float)(x * 2u + y * 3u - x * y * 4u) * 0.25f + 0.125f;
        float scale = Max(levels, 1.0f);
        Float3 rgb565 = new Float3(scale, scale * 2.0f + 1.0f, scale);
        return Saturate(Floor(Saturate(color) * rgb565 + new Float3(threshold)) / rgb565);
    }

    /// <summary>Applies a centered, edge-preserving Voodoo horizontal DAC filter.</summary>
    /// <param name="farLeft">The sample two texels to the left.</param>
    /// <param name="left">The sample one texel to the left.</param>
    /// <param name="center">The current texel.</param>
    /// <param name="right">The sample one texel to the right.</param>
    /// <param name="farRight">The sample two texels to the right.</param>
    /// <returns>The filtered display-encoded color.</returns>
    public static Float3 Apply3dfx22BitDacFilter(Float3 farLeft, Float3 left, Float3 center, Float3 right, Float3 farRight)
    {
        const float threshold = 3.0f / 31.0f;
        Float3 a = Abs(farLeft - center);
        Float3 b = Abs(left - center);
        Float3 c = Abs(right - center);
        Float3 d = Abs(farRight - center);
        return center * 0.375f
            + new Float3(a.x < threshold ? farLeft.x : center.x, a.y < threshold ? farLeft.y : center.y,
                a.z < threshold ? farLeft.z : center.z) * 0.0625f
            + new Float3(b.x < threshold ? left.x : center.x, b.y < threshold ? left.y : center.y,
                b.z < threshold ? left.z : center.z) * 0.25f
            + new Float3(c.x < threshold ? right.x : center.x, c.y < threshold ? right.y : center.y,
                c.z < threshold ? right.z : center.z) * 0.25f
            + new Float3(d.x < threshold ? farRight.x : center.x, d.y < threshold ? farRight.y : center.y,
                d.z < threshold ? farRight.z : center.z) * 0.0625f;
    }

    /// <summary>Quantizes display-encoded RGB with a tiled four-by-four Bayer threshold (31 levels for RGB555).</summary>
    /// <param name="color">The input color.</param>
    /// <param name="pixelPos">The integer-positioned output pixel.</param>
    /// <param name="levels">The largest integer color code per channel.</param>
    /// <returns>The quantized color.</returns>
    public static Float3 ApplyOrderedBayer4x4Dither(Float3 color, Float2 pixelPos, float levels)
    {
        uint x = (uint)Floor(pixelPos.x) & 3u;
        uint y = (uint)Floor(pixelPos.y) & 3u;
        uint x0 = x & 1u;
        uint y0 = y & 1u;
        uint x1 = (x >> 1) & 1u;
        uint y1 = (y >> 1) & 1u;
        float bayer = (float)(4u * (2u * x0 + 3u * y0 - 4u * x0 * y0)
            + 2u * x1 + 3u * y1 - 4u * x1 * y1);
        float threshold = (bayer + 0.5f) / 16.0f - 0.5f;
        float scale = Max(levels, 1.0f);
        return Saturate(Floor(Saturate(color) * scale + new Float3(threshold + 0.5f)) / scale);
    }
}

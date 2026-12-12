using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules;

/// <summary>Reusable console-era texture filtering and ordered color quantization.</summary>
[ShaderModule(HlslPath = "Hlsl/Aibou/Retro.hlsli", WgslPath = "Wgsl/Aibou/Retro.wgsli")]
public static partial class RetroShaderModule
{
    /// <summary>Filters the three texels of the N64 triangle containing the sample coordinate.</summary>
    /// <param name="texture">The source texture.</param>
    /// <param name="pointSampler">A point-filtered sampler with the desired address mode.</param>
    /// <param name="uv">Normalized texture coordinates.</param>
    /// <returns>The barycentrically interpolated texel.</returns>
    public static Float4 SampleN64ThreePoint(GpuTexture2D<Float4> texture, GpuSampler pointSampler, Float2 uv)
    {
        UInt2 dimensions = texture.GetDimensions();
        Float2 size = new Float2((float)dimensions.x, (float)dimensions.y);
        Float2 position = uv * size - new Float2(0.5f);
        Float2 baseTexel = Floor(position);
        Float2 fraction = position - baseTexel;
        Float2 center = (baseTexel + new Float2(0.5f)) / size;
        Float2 dx = new Float2(1.0f / size.x, 0.0f);
        Float2 dy = new Float2(0.0f, 1.0f / size.y);
        Float4 xTexel = texture.SampleLevel(pointSampler, center + dx, 0.0f);
        Float4 yTexel = texture.SampleLevel(pointSampler, center + dy, 0.0f);
        if (fraction.x + fraction.y <= 1.0f)
        {
            Float4 origin = texture.SampleLevel(pointSampler, center, 0.0f);
            return origin * (1.0f - fraction.x - fraction.y)
                + xTexel * fraction.x + yTexel * fraction.y;
        }

        Float4 corner = texture.SampleLevel(pointSampler, center + dx + dy, 0.0f);
        return corner * (fraction.x + fraction.y - 1.0f)
            + xTexel * (1.0f - fraction.y) + yTexel * (1.0f - fraction.x);
    }

    /// <summary>Quantizes linear RGB with a tiled four-by-four Bayer threshold (31 levels for RGB555).</summary>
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

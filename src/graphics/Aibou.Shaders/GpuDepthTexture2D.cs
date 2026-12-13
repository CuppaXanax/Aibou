using System.Diagnostics.CodeAnalysis;

namespace Aibou.Shaders;

/// <summary>
/// Represents a two-dimensional depth texture (HLSL <c>Texture2D&lt;float&gt;</c>, WGSL <c>texture_depth_2d</c>) bound to an Aibou shader.
/// </summary>
/// <remarks>
/// The CPU implementation has no texel data: sampling returns 0 and depth comparisons return 1 (fully lit).
/// </remarks>
[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Shader DSL stub methods model GPU texture instance syntax for HLSL/WGSL translation.")]
public readonly struct GpuDepthTexture2D
{
    /// <summary>
    /// Samples the depth texture at the specified normalized coordinates.
    /// </summary>
    /// <param name="sampler">The sampler that defines filtering and addressing.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <returns>The sampled depth. Always 0 on the CPU.</returns>
    /// <remarks>Translated to HLSL <c>texture.Sample(sampler, uv)</c> and WGSL <c>textureSample(texture, sampler, uv)</c>.</remarks>
    public float Sample(GpuSampler sampler, Float2 uv) => 0.0f;

    /// <summary>
    /// Samples the depth texture and compares the result against a reference value.
    /// </summary>
    /// <param name="sampler">The comparison sampler.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <param name="compareValue">The reference depth.</param>
    /// <returns>The filtered comparison result in the range [0, 1]. Always 1 on the CPU.</returns>
    /// <remarks>Translated to HLSL <c>texture.SampleCmp(sampler, uv, compareValue)</c> and WGSL <c>textureSampleCompare(texture, sampler, uv, compareValue)</c>.</remarks>
    public float SampleCmp(GpuComparisonSampler sampler, Float2 uv, float compareValue) => 1.0f;

    /// <summary>
    /// Samples mipmap level 0 of the depth texture and compares the result against a reference value.
    /// </summary>
    /// <param name="sampler">The comparison sampler.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <param name="compareValue">The reference depth.</param>
    /// <returns>The filtered comparison result in the range [0, 1]. Always 1 on the CPU.</returns>
    /// <remarks>Translated to HLSL <c>texture.SampleCmpLevelZero(sampler, uv, compareValue)</c> and WGSL <c>textureSampleCompareLevel(texture, sampler, uv, compareValue)</c>.</remarks>
    public float SampleCmpLevelZero(GpuComparisonSampler sampler, Float2 uv, float compareValue) => 1.0f;

    /// <summary>
    /// Reads a single depth value without filtering.
    /// </summary>
    /// <param name="location">The texel coordinates in <c>xy</c> and the mipmap level in <c>z</c>.</param>
    /// <returns>The depth value. Always 0 on the CPU.</returns>
    /// <remarks>Translated to HLSL <c>texture.Load(location)</c> and WGSL <c>textureLoad(texture, location.xy, location.z)</c>.</remarks>
    public float Load(Int3 location) => 0.0f;

    /// <summary>
    /// Gathers the four depth values that bilinear filtering would use at the specified coordinates.
    /// </summary>
    /// <param name="sampler">The sampler that defines addressing.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <returns>The four depth values in the order defined by the target API. Always zero on the CPU.</returns>
    /// <remarks>Translated to HLSL <c>texture.GatherRed(sampler, uv)</c> and WGSL <c>textureGather(texture, sampler, uv)</c>.</remarks>
    public Float4 GatherRed(GpuSampler sampler, Float2 uv) => default;
}

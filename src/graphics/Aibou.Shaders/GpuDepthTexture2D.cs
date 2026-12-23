using System.Diagnostics.CodeAnalysis;

namespace Aibou.Shaders;

/// <summary>
/// Represents a read-only, sampled two-dimensional depth texture declared in an Aibou shader.
/// </summary>
/// <remarks>
/// This is distinct from <see cref="GpuTexture2D{T}"/>: it represents depth-format data and supports depth comparison sampling
/// with <see cref="GpuComparisonSampler"/>. It is a shader declaration, not the allocated GPU resource; runtime allocation and
/// binding use the RHI. The CPU implementation has no texel data: sampling returns 0 and depth comparisons return 1 (fully lit).
/// </remarks>
[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Shader methods model sampling a particular texture instance.")]
public readonly struct GpuDepthTexture2D
{
    /// <summary>
    /// Samples the depth texture at the specified normalized coordinates.
    /// </summary>
    /// <param name="sampler">The sampler that defines filtering and addressing.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <returns>The sampled depth. Always 0 on the CPU.</returns>
    public float Sample(GpuSampler sampler, Float2 uv) => 0.0f;

    /// <summary>
    /// Samples the depth texture and compares the result against a reference value.
    /// </summary>
    /// <param name="sampler">The comparison sampler.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <param name="compareValue">The reference depth.</param>
    /// <returns>The filtered comparison result in the range [0, 1]. Always 1 on the CPU.</returns>
    public float SampleCmp(GpuComparisonSampler sampler, Float2 uv, float compareValue) => 1.0f;

    /// <summary>
    /// Samples mipmap level 0 of the depth texture and compares the result against a reference value.
    /// </summary>
    /// <param name="sampler">The comparison sampler.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <param name="compareValue">The reference depth.</param>
    /// <returns>The filtered comparison result in the range [0, 1]. Always 1 on the CPU.</returns>
    public float SampleCmpLevelZero(GpuComparisonSampler sampler, Float2 uv, float compareValue) => 1.0f;

    /// <summary>
    /// Reads a single depth value without filtering.
    /// </summary>
    /// <param name="location">The texel coordinates in <c>xy</c> and the mipmap level in <c>z</c>.</param>
    /// <returns>The depth value. Always 0 on the CPU.</returns>
    public float Load(Int3 location) => 0.0f;

    /// <summary>
    /// Gathers the four depth values that bilinear filtering would use at the specified coordinates.
    /// </summary>
    /// <param name="sampler">The sampler that defines addressing.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <returns>The four depth values in the order defined by the target API. Always zero on the CPU.</returns>
    public Float4 GatherRed(GpuSampler sampler, Float2 uv) => default;
}

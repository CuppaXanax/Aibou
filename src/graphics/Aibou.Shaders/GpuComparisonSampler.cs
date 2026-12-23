namespace Aibou.Shaders;

/// <summary>
/// Represents a comparison sampler state bound to an Aibou shader.
/// </summary>
/// <remarks>
/// Comparison samplers are used with <see cref="GpuDepthTexture2D.SampleCmp(GpuComparisonSampler, Float2, float)"/> to perform
/// hardware depth comparisons, for example for shadow mapping.
/// </remarks>
public readonly struct GpuComparisonSampler
{
}

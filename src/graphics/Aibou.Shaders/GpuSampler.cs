namespace Aibou.Shaders;

/// <summary>
/// Represents a sampler state (HLSL <c>SamplerState</c>, WGSL <c>sampler</c>) bound to an Aibou shader.
/// </summary>
/// <remarks>
/// Declare samplers as <see langword="static"/> fields of a shader class with <see cref="HlslBindingAttribute"/> and
/// <see cref="WgslBindingAttribute"/>. The filtering and addressing modes are defined by the host when it creates the sampler.
/// </remarks>
public readonly struct GpuSampler
{
}

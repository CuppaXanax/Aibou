namespace Aibou.Shaders;

/// <summary>
/// Represents a filtering or non-filtering sampler state bound to an Aibou shader.
/// </summary>
/// <remarks>
/// Declare samplers as <see langword="static"/> fields of a shader class with <see cref="ShaderBindingAttribute"/>.
/// The filtering and addressing modes are defined by the host when it creates the sampler.
/// </remarks>
public readonly struct GpuSampler
{
}

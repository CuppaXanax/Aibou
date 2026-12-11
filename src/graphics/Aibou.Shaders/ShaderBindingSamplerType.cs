namespace Aibou.Shaders;

/// <summary>
/// Identifies the WebGPU sampler binding type of a shader sampler resource.
/// </summary>
public enum ShaderBindingSamplerType
{
    /// <summary>Not applicable (non-sampler binding).</summary>
    None = 0,

    /// <summary>Standard filtering sampler (<c>filtering</c>).</summary>
    Filtering = 1,

    /// <summary>Non-filtering / nearest sampler (<c>non-filtering</c>).</summary>
    NonFiltering = 2,

    /// <summary>Comparison sampler (<c>comparison</c>).</summary>
    Comparison = 3,
}

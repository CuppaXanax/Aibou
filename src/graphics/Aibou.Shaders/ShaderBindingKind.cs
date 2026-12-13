namespace Aibou.Shaders;

/// <summary>
/// Identifies the resource binding kind of a shader binding declared with <see cref="ShaderBindingAttribute"/>.
/// </summary>
public enum ShaderBindingKind
{
    /// <summary>A uniform (constant) buffer binding.</summary>
    UniformBuffer = 0,

    /// <summary>A read-only storage buffer binding.</summary>
    ReadOnlyStorageBuffer = 1,

    /// <summary>A read-write storage buffer binding.</summary>
    ReadWriteStorageBuffer = 2,

    /// <summary>A sampled 2D texture binding.</summary>
    Texture2D = 3,

    /// <summary>A sampled 2D depth texture binding.</summary>
    DepthTexture2D = 4,

    /// <summary>A filtering sampler binding.</summary>
    Sampler = 5,

    /// <summary>A comparison sampler binding.</summary>
    ComparisonSampler = 6,
}

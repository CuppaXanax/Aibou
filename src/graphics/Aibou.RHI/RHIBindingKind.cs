namespace Aibou.RHI;

/// <summary>
/// Identifies the kind of shader resource bound at an explicit bind-group slot.
/// </summary>
public enum RHIBindingKind : byte
{
    /// <summary>
    /// A uniform (constant) buffer.
    /// </summary>
    UniformBuffer = 0,

    /// <summary>
    /// A read-only storage (structured) buffer.
    /// </summary>
    ReadOnlyStorageBuffer = 1,

    /// <summary>
    /// A read-write storage (RW structured) buffer.
    /// </summary>
    ReadWriteStorageBuffer = 2,

    /// <summary>
    /// A sampled 2D texture.
    /// </summary>
    Texture2D = 3,

    /// <summary>
    /// A sampled 2D depth texture.
    /// </summary>
    DepthTexture2D = 4,

    /// <summary>
    /// A filtering or non-filtering texture sampler.
    /// </summary>
    Sampler = 5,

    /// <summary>
    /// A depth comparison sampler.
    /// </summary>
    ComparisonSampler = 6,

    /// <summary>A writable two-dimensional texture.</summary>
    StorageTexture2D = 7
}

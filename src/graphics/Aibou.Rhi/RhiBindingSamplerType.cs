namespace Aibou.Rhi;

/// <summary>
/// Describes the expected sampler type for a sampler binding in an explicit bind-group layout.
/// </summary>
public enum RhiBindingSamplerType : byte
{
    /// <summary>
    /// Not applicable (non-sampler resource).
    /// </summary>
    None = 0,

    /// <summary>
    /// Standard filtering sampler.
    /// </summary>
    Filtering = 1,

    /// <summary>
    /// Non-filtering (point/nearest) sampler.
    /// </summary>
    NonFiltering = 2,

    /// <summary>
    /// Depth comparison sampler.
    /// </summary>
    Comparison = 3
}

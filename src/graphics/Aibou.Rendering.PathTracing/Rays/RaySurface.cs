namespace Aibou.Rendering.Rays;

/// <summary>Material identity and cutout coverage. A zero cutoff disables alpha rejection.</summary>
public readonly record struct RaySurface(
    uint MaterialId,
    float Alpha = 1f,
    float AlphaCutoff = 0f,
    bool TwoSided = false,
    RayAlphaTexture? Texture = null)
{
    /// <summary>Gets whether alpha is partial coverage that attenuates rays instead of a cutout test.</summary>
    internal bool Blended { get; init; }

    /// <summary>Gets the receiver mask matched against linked lights; zero receives every light.</summary>
    internal ushort LightLinkMask { get; init; }

    /// <summary>Gets whether authored shading or deformation was replaced by its closest stock equivalent.</summary>
    internal bool Approximate { get; init; }
}

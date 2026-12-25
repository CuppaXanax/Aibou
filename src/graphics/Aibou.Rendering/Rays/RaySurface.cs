namespace Aibou.Rendering.Rays;

/// <summary>Material identity and cutout coverage. A zero cutoff disables alpha rejection.</summary>
public readonly record struct RaySurface(
    uint MaterialId,
    float Alpha = 1f,
    float AlphaCutoff = 0f,
    bool TwoSided = false,
    RayAlphaTexture? Texture = null);

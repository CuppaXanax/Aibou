namespace Aibou.VFX;

/// <summary>Opt-in screen-space scene-depth collision response for a GPU particle pool.</summary>
public sealed class VFXDepthCollisionSettings
{
    /// <summary>Coefficient of normal velocity retained after impact, from zero to one.</summary>
    public float Restitution { get; set; } = 0.5f;

    /// <summary>Fraction of tangential velocity removed at impact, from zero to one.</summary>
    public float Friction { get; set; } = 0.1f;

    /// <summary>World-space contact thickness added to the scene depth surface.</summary>
    public float SurfaceThickness { get; set; } = 0.02f;
}

namespace Aibou.Rendering.PostProcess;

/// <summary>A per-view profile override that can be animated by updating its blend weight.</summary>
public sealed class PostProcessCameraOverride
{
    /// <summary>Profile blended over the volume stack.</summary>
    public PostProcessProfile? Profile { get; set; }
    /// <summary>Blend weight, clamped to [0, 1] during evaluation.</summary>
    public float Weight { get; set; } = 1f;
    /// <summary>Enables or disables this override without removing it.</summary>
    public bool Enabled { get; set; } = true;
}

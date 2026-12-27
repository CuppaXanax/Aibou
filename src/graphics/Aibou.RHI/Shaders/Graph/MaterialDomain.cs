namespace Aibou.RHI.Shaders.Graph;

/// <summary>Specifies the intended rendering context of a shader graph.</summary>
public enum MaterialDomain
{
    /// <summary>A shaded three-dimensional surface.</summary>
    Surface = 0,
    /// <summary>A full-screen post-processing operation.</summary>
    PostProcess = 1,
    /// <summary>A projected surface decal.</summary>
    Decal = 2,
    /// <summary>A volumetric material.</summary>
    Volume = 3,
    /// <summary>A two-dimensional canvas material.</summary>
    Canvas = 4,
    /// <summary>A particle material.</summary>
    Particle = 5
}

namespace Aibou.Shaders;

/// <summary>Identifies one pass in a standard material surface family.</summary>
#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderSurfacePass
{
    /// <summary>Opaque/cutout forward rendering.</summary>
    ForwardMain = 0,
    /// <summary>Alpha-blended forward rendering.</summary>
    Transparent = 1,
    /// <summary>Directional shadow casting.</summary>
    ShadowCaster = 2,
    /// <summary>Reflective shadow-map casting.</summary>
    RsmCaster = 3,
    /// <summary>Meshlet forward rendering.</summary>
    MeshletForward = 4,
    /// <summary>Inverted-hull outline rendering.</summary>
    Outline = 5,
    /// <summary>Pre-shading linear depth.</summary>
    DepthPrePass = 6,
}

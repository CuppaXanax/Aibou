using System.Numerics;

namespace Aibou.Rendering.Reference;

/// <summary>Scene-linear reference outputs. Surface channels are coverage weighted; misses contribute zero.</summary>
public struct PathLayers
{
    /// <summary>All paths, before display encoding.</summary>
    public Vector3 Beauty;
    /// <summary>All paths ending on the selected emissive material, including indirect paths.</summary>
    public Vector3 LightGroup;
    /// <summary>All radiance not attributed to the selected light group.</summary>
    public readonly Vector3 OtherLights => Beauty - LightGroup;
    /// <summary>First-hit base reflectance.</summary>
    public Vector3 Albedo;
    /// <summary>First-hit world-space shading normal.</summary>
    public Vector3 Normal;
    /// <summary>First-hit distance in metres.</summary>
    public float Depth;
    /// <summary>Fraction of samples whose first material is in the selected inclusive ID range.</summary>
    public float Mask;
}

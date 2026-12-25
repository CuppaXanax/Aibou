namespace Aibou.Rendering;

/// <summary>
/// Defines well-known root signature parameter slots used by the built-in rendering passes.
/// </summary>
public static class RootSlots
{
    /// <summary>
    /// Root constant buffer slot for per-frame lighting and global illumination parameters (<c>b2, space0</c>).
    /// </summary>
    public const uint LightingCb = 8;

    /// <summary>
    /// Structured buffer slot for per-vertex morph position and normal deltas (<c>t2, space0</c>).
    /// </summary>
    public const uint MorphDeltas = 9;

    /// <summary>Smoothed normals for the inverted outline hull (<c>t3, space0</c>).</summary>
    public const uint SmoothedNormals = 10;

    /// <summary>Compact per-vertex range and packed auxiliary skin influence data (<c>t5, space0</c>).</summary>
    public const uint SkinInfluences = 17;

    /// <summary>Structured buffer slot for per-frame object transforms, custom material data, morph weights, and NPR parameters (<c>t4, space0</c>).</summary>
    public const uint ObjectData = 12;

}

using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Root-constant payload for the fullscreen specular IBL octahedral strip bake pass (8 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IblBakeRootConstants
{
    /// <summary>Roughness mip level index (0 to 4).</summary>
    public uint Level;

    /// <summary>Tile width and height in texels (64).</summary>
    public uint TileSize;

    /// <summary>GGX importance sample count (64).</summary>
    public uint SampleCount;

    /// <summary>Reserved padding.</summary>
    public uint Pad0;

    /// <summary>Linear perceptual roughness for this tile (<c>Level / 4.0</c>).</summary>
    public float Roughness;

    /// <summary>Reciprocal tile size (<c>1.0 / TileSize</c>).</summary>
    public float InvTileSize;

    /// <summary>Reserved padding.</summary>
    public float Pad1;

    /// <summary>Reserved padding.</summary>
    public float Pad2;
}

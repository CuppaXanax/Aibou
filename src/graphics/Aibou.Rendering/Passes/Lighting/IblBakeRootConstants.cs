using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root-constant payload for the fullscreen specular IBL octahedral strip bake pass (28 DWORDs).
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

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad3;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad4;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad5;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad6;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad7;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad8;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad9;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad10;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad11;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad12;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad13;

    /// <summary>Padding through root-constant register 4.</summary>
    public uint Pad14;

    /// <summary>Bindless environment structured-buffer index, or <see cref="uint.MaxValue"/> when absent.</summary>
    public uint EnvironmentBufferIndex;

    /// <summary>Environment width in pixels.</summary>
    public uint EnvironmentWidth;

    /// <summary>Environment height in pixels.</summary>
    public uint EnvironmentHeight;

    /// <summary>Environment rotation around world +Y in radians.</summary>
    public float EnvironmentRotation;

    /// <summary>Environment radiance scale.</summary>
    public float EnvironmentScale;

    /// <summary>Register padding.</summary>
    public uint Pad15;

    /// <summary>Register padding.</summary>
    public uint Pad16;

    /// <summary>Register padding.</summary>
    public uint Pad17;
}

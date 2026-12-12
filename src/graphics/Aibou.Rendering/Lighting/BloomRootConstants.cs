using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>Four-DWORD payload for an individual bloom pyramid draw.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct BloomRootConstants
{
    /// <summary>The source texture bindless index.</summary>
    public uint SourceTextureIndex;
    /// <summary>The HDR bright-pass threshold.</summary>
    public float Threshold;
    /// <summary>Zero for downsample, one for additive tent upsample.</summary>
    public uint Mode;
    /// <summary>Constant buffer padding.</summary>
    public uint Pad;
}

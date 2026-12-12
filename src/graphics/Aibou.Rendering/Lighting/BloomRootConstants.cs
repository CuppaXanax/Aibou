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
    /// <summary>Zero for the first downsample, one for upsample, two for later downsample levels.</summary>
    public uint Mode;
    /// <summary>Width of the soft bloom knee.</summary>
    public float SoftKnee;
}

using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>Four-DWORD retro post-process constant payload.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RetroPostRootConstants
{
    /// <summary>The HDR source bindless index.</summary>
    public uint SceneTextureIndex;
    /// <summary>The previous frame bindless index.</summary>
    public uint HistoryTextureIndex;
    /// <summary>Color quantization levels (31 for RGB555).</summary>
    public float DitherLevels;
    /// <summary>The temporal history blend strength.</summary>
    public float FeedbackStrength;
}

using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>Eight-DWORD retro post-process constant payload.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RetroPostRootConstants
{
    /// <summary>The HDR source bindless index.</summary>
    public uint SceneTextureIndex;
    /// <summary>The previous frame bindless index.</summary>
    public uint HistoryTextureIndex;
    /// <summary>Bright-pass luminance threshold.</summary>
    public float DitherLevels;
    /// <summary>The temporal history blend strength.</summary>
    public float FeedbackStrength;

    /// <summary>The current frame index.</summary>
    public uint FrameIndex;
    /// <summary>Constant buffer padding.</summary>
    public uint Padding0;
    /// <summary>Constant buffer padding.</summary>
    public uint Padding1;
    /// <summary>Constant buffer padding.</summary>
    public uint Padding2;
}

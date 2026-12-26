using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>Sixteen-DWORD payload for temporal anti-aliasing and temporal upscaling.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct TaaRootConstants
{
    /// <summary>Current HDR color texture bindless index.</summary>
    public uint ColorTextureIndex;
    /// <summary>Previous temporal history texture bindless index.</summary>
    public uint HistoryTextureIndex;
    /// <summary>Screen-space motion vector texture bindless index.</summary>
    public uint MotionTextureIndex;
    /// <summary>Linear normal-depth texture bindless index.</summary>
    public uint DepthTextureIndex;
    /// <summary>Temporal history blend weight.</summary>
    public float HistoryWeight;
    /// <summary>Subtle contrast-adaptive sharpening strength.</summary>
    public float Sharpening;
    /// <summary>Horizontal sub-pixel jitter delta between current and previous frames.</summary>
    public float JitterDeltaX;
    /// <summary>Vertical sub-pixel jitter delta between current and previous frames.</summary>
    public float JitterDeltaY;
    /// <summary>Reciprocal internal render width.</summary>
    public float InvColorWidth;
    /// <summary>Reciprocal internal render height.</summary>
    public float InvColorHeight;
    /// <summary>Reciprocal output width.</summary>
    public float InvOutputWidth;
    /// <summary>Reciprocal output height.</summary>
    public float InvOutputHeight;
    /// <summary>1.0 when temporal history is valid, 0.0 on first frame or after resize.</summary>
    public float HistoryValid;
    /// <summary>Current horizontal projection jitter in normalized units.</summary>
    public float JitterX;
    /// <summary>Current vertical projection jitter in normalized units.</summary>
    public float JitterY;
    /// <summary>Relative depth mismatch tolerance for rejecting stale history.</summary>
    public float DepthRejectionThreshold;
}

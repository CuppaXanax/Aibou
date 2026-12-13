using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>Twelve-DWORD payload for per-object directional motion blur.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MotionBlurRootConstants
{
    /// <summary>HDR color texture bindless index.</summary>
    public uint ColorTextureIndex;
    /// <summary>Motion vector texture bindless index.</summary>
    public uint MotionTextureIndex;
    /// <summary>Linear normal-depth texture bindless index.</summary>
    public uint DepthTextureIndex;
    /// <summary>Velocity scale multiplier.</summary>
    public float Intensity;
    /// <summary>Maximum blur velocity in UV units.</summary>
    public float MaxVelocity;
    /// <summary>Horizontal sub-pixel jitter delta.</summary>
    public float JitterDeltaX;
    /// <summary>Vertical sub-pixel jitter delta.</summary>
    public float JitterDeltaY;
    /// <summary>Reciprocal output width.</summary>
    public float InvWidth;
    /// <summary>Reciprocal output height.</summary>
    public float InvHeight;
    /// <summary>Uniform alignment padding.</summary>
    public float Padding0;
    /// <summary>Uniform alignment padding.</summary>
    public float Padding1;
    /// <summary>Uniform alignment padding.</summary>
    public float Padding2;
}

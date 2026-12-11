using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Root-constant payload for the half-resolution Ground Truth Ambient Occlusion pass (24 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GtaoRootConstants
{
    /// <summary>Bindless texture index of the full-resolution NormalDepth buffer.</summary>
    public uint NormalDepthIdx;

    /// <summary>Current frame index for temporal/spatial rotation.</summary>
    public uint FrameIndex;

    /// <summary>Reciprocal half-resolution target dimensions.</summary>
    public Vector2 InvHalfRes;

    /// <summary>Projection reconstruction info: x=1/P00, y=1/P11, z=P00*0.5*fullW, w=unused.</summary>
    public Vector4 ProjInfo;

    /// <summary>World-to-view rotation matrix row 0.</summary>
    public Vector4 ViewRow0;

    /// <summary>World-to-view rotation matrix row 1.</summary>
    public Vector4 ViewRow1;

    /// <summary>World-to-view rotation matrix row 2.</summary>
    public Vector4 ViewRow2;

    /// <summary>GTAO parameters: x=world radius, y=intensity, z=max distance, w=falloff fraction.</summary>
    public Vector4 Params;
}

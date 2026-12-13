using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Stores per-slot spot-light shadow projection, atlas tile rectangle, and linear depth bias parameters uploaded to the GPU (96 bytes).
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 96)]
internal struct LocalShadowGpuData
{
    /// <summary>Transposed light-space view-projection matrix for the spot light.</summary>
    public Matrix4x4 ViewProj;

    /// <summary>Shadow atlas tile rectangle: xy=uvOffset, zw=uvScale.</summary>
    public Vector4 AtlasRect;

    /// <summary>Linear depth and world-unit bias parameters: x=near, y=far, z=2*tan(fov/2)/tileSize, w=worldBias.</summary>
    public Vector4 DepthParams;
}

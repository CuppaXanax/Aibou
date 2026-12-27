using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Vfx;

/// <summary>GPU-ready per-instance transform, tint, and metallic-roughness values for mesh particles.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VfxMeshParticleInstance
{
    /// <summary>World transform including velocity alignment and particle scale.</summary>
    public Matrix4x4 World;
    /// <summary>Linear RGBA particle tint.</summary>
    public Vector4 Color;
    /// <summary>Metallic factor.</summary>
    public float Metallic;
    /// <summary>Perceptual roughness factor.</summary>
    public float Roughness;
    /// <summary>Reserved padding.</summary>
    public Vector2 Padding;
}


using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.VFX;

/// <summary>
/// Blittable vertex layout emitted by <see cref="RibbonTrail"/> for camera-facing trail strips.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct RibbonVertex
{
    /// <summary>World-space vertex position.</summary>
    public Vector3 Position;

    /// <summary>Camera-facing unit surface normal.</summary>
    public Vector3 Normal;

    /// <summary>Texture coordinates where <c>X</c> runs along trail length and <c>Y</c> runs across trail width.</summary>
    public Vector2 Uv;

    /// <summary>Interpolated RGBA vertex color.</summary>
    public Vector4 Color;
}

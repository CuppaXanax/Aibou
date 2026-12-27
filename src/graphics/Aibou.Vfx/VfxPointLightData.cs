using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Vfx;

/// <summary>World-space point-light position, range and emitted color.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VfxPointLightData
{
    /// <summary>Creates a packed point-light record.</summary>
    public VfxPointLightData(Vector3 position, float range, Vector3 color)
    {
        Position = position;
        Range = range;
        Color = color;
        Padding = 0f;
    }

    /// <summary>Light position.</summary>
    public Vector3 Position;
    /// <summary>Light range.</summary>
    public float Range;
    /// <summary>Linear emitted RGB.</summary>
    public Vector3 Color;
    /// <summary>Padding.</summary>
    public float Padding;
}

using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering;

[StructLayout(LayoutKind.Sequential)]
internal struct LocalLightGpuData
{
    /// <summary>World position (xyz) and range (w).</summary>
    public Vector4 PositionAndRange;

    /// <summary>Linear color (rgb) and intensity (w).</summary>
    public Vector4 ColorAndIntensity;

    /// <summary>Spot direction or area normal (xyz), or point source radius (x); local-light type (w).</summary>
    public Vector4 DirectionAndType;

    /// <summary>
    /// For spots: inner and outer cone cosines, shadow atlas slot, and bias. For points: cube-shadow base slot in z.
    /// For areas: tangent in xyz and minimum distance in w.
    /// </summary>
    public Vector4 SpotAngles;

    /// <summary>
    /// The light-link mask (x); for area lights, rectangle patch dimensions (y, z) and the LTC flag (w);
    /// for other lights, 1-based cookie and IES slots (y, z), with w reserved.
    /// </summary>
    public Vector4 Controls;
}

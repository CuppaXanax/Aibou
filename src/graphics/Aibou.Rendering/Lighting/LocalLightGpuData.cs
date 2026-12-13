using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering;

[StructLayout(LayoutKind.Sequential)]
internal struct LocalLightGpuData
{
    public Vector4 PositionAndRange;   // xyz=position, w=range
    public Vector4 ColorAndIntensity;  // xyz=color, w=intensity
    public Vector4 DirectionAndType;   // xyz=direction, w=0 for point, 1 for spot
    public Vector4 SpotAngles;         // x=innerCos, y=outerCos, z=shadowSlot (-1=none), w=shadowBias
}

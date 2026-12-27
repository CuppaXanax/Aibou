using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Vfx;

[StructLayout(LayoutKind.Sequential)]
internal struct VfxDepthCollisionFrame
{
    public Float4 ViewX, ViewY, ViewZ, ViewW;
    public Float4 CameraPositionThickness;
    public Float4 CameraForwardRestitution;
    public Float4 FrictionAndPad;
    public UInt4 DimensionsCount;
}

using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root constants pushed to the hardware ray-traced shadow compute pass (40 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RayTracedShadowsRootConstants
{
    public Matrix4x4 InvViewProj;
    public Vector4 CameraPosAndBias;
    public Vector4 CameraForwardAndMaxDist;
    public Vector4 ToLight;
    public uint NormalDepthIndex;
    public uint HdrColorUavIndex;
    public uint TlasSrvIndex;
    public uint Width;
    public uint Height;
    public float NearPlane;
    public uint RecordIndex;
    public uint IsOrthographic;
    public uint IndirectColorIndex;
    public uint OpaqueShadowCastersOnly;
    public uint Pad1;
    public uint Pad2;
}

using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root constants pushed to the hardware ray-traced reflection compute pass (36 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RayTracedReflectionsRootConstants
{
    public Matrix4x4 InvViewProj;
    public Vector4 CameraPosAndBias;
    public Vector4 CameraForwardAndMaxDist;
    public uint NormalDepthIndex;
    public uint HdrColorUavIndex;
    public uint TlasSrvIndex;
    public uint Width;
    public uint Height;
    public float NearPlane;
    public uint RecordIndex;
    public uint IsOrthographic;
    public uint SunShadows;
    public float Intensity;
    public uint Pad0;
    public uint Pad1;
}

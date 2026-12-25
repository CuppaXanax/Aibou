using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root constants pushed to the hardware ray-traced reflection compute pass (40 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RayTracedReflectionsRootConstants
{
    public Matrix4x4 InvViewProj;
    public Vector4 CameraPosAndBias;
    public Vector4 CameraForwardAndMaxDist;
    public Vector4 SkyZenithAndIntensity;
    public Vector4 ToSunAndSunIntensity;
    public uint NormalDepthIndex;
    public uint HdrColorUavIndex;
    public uint TlasSrvIndex;
    public uint Width;
    public uint Height;
    public float NearPlane;
    public uint Pad1;
    public uint IsOrthographic;
}

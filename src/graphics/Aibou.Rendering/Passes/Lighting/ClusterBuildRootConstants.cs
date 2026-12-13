using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Lighting;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root constants uploaded to the cluster AABB generation compute shader (28 32-bit values).
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 112)]
internal struct ClusterBuildRootConstants
{
    public Matrix4x4 InvProj;
    public Vector4 ZParams;
    public UInt4 Dims;
    public float CameraNear;
    public float CameraFar;
    public float Pad0;
    public float Pad1;
}

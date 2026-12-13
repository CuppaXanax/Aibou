using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Lighting;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root constants uploaded to the cluster light-culling compute shader (20 32-bit values).
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 80)]
internal struct ClusterCullRootConstants
{
    public Matrix4x4 View;
    public UInt4 Dims;
}

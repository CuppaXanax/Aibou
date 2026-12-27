using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>
/// Describes a single bottom-level acceleration structure instance placed into a top-level acceleration structure.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct RHIRayTracingInstance
{
    /// <summary>The world-space transform matrix for this instance.</summary>
    public Matrix4x4 Transform;

    /// <summary>The 24-bit user-defined instance identifier visible to inline ray queries.</summary>
    public uint InstanceId;

    /// <summary>The 8-bit visibility mask tested against ray query instance masks.</summary>
    public byte InstanceMask;

    /// <summary>The handle of the bottom-level acceleration structure referenced by this instance.</summary>
    public RHIAccelerationStructureHandle BlasHandle;
}
